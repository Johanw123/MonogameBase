using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Shield bearers: turn slowly towards the target and walk where they face, so a second hero
/// (or a quick one) can get round the guarded front. Abilities only fire at targets in front.
/// </summary>
public sealed class GuardBrain : EnemyBrain
{
  /// <summary>Radians per second.</summary>
  public float TurnRate = 1.2f;
  public float StopDistance = 10f;
  /// <summary>Abilities are used only on targets within this half angle of the facing.</summary>
  public float AttackArcDeg = 55f;

  public override void Think(World w, Unit u, float dt)
  {
    if (u.GuardWindow > 0f) u.GuardWindow -= dt;
    var target = AcquireRoomTarget(w, u, dt);
    if (target == null) return;
    var to = target.Position - u.Position;
    float dist = to.Length();
    var dir = dist > 1f ? to / dist : u.Facing;
    float edge = dist - u.Radius - target.Radius;
    // In the open it squares its shield up to the target; around an obstacle it turns to follow
    // the path instead (turning towards both at once used to freeze it against a corner).
    var desired = edge > StopDistance ? w.PathDirection(u, target) : dir;
    bool detour = Vector2.DistanceSquared(desired, dir) > 0.01f;
    TurnTowards(u, detour ? desired : dir, TurnRate * dt);
    bool inFront = dist <= 1f || Vector2.Dot(dir, u.Facing) >= MathF.Cos(AttackArcDeg * MathX.Deg2Rad);
    if (inFront && TryAbilities(w, u, target)) return;
    if (FollowRally(w, u, target, dt)) return;
    if (edge <= StopDistance) return;
    float align = Vector2.Dot(desired, u.Facing);
    // Walks along its facing; slows to a shuffle while it turns.
    if (align > 0.1f) w.MoveUnit(u, u.Facing * MathF.Max(0.35f, align), dt);
    else w.MoveUnit(u, desired * 0.35f, dt);
  }
}

/// <summary>
/// Tether pairs: each unit finds a partner of the same kind; the lower id raises the beam
/// (<see cref="Tether"/>). Both then try to stand on opposite sides of their target so the
/// beam cuts through it.
/// </summary>
public sealed class TetherBrain : EnemyBrain
{
  public AbilityDef Tether = null!;
  public float PairRange = 1500f;
  /// <summary>Distance from the target each end tries to keep.</summary>
  public float Spread = 320f;
  /// <summary>Seconds between re-picking a flanking spot.</summary>
  public float Reposition = 1.6f;

  public override void Think(World w, Unit u, float dt)
  {
    var partner = w.GetUnit(u.AiLink);
    if (partner == null || partner.Dead || partner.AiLink != u.Id)
    {
      u.AiLink = 0;
      partner = FindPartner(w, u);
      if (partner != null)
      {
        u.AiLink = partner.Id;
        partner.AiLink = u.Id;
      }
    }
    if (partner != null && u.Id < partner.Id && EnemyAbilities.FindZone(w, u.AiState) == null)
    {
      u.AiTimer2 -= dt;
      if (u.AiTimer2 <= 0f)
      {
        u.AiTimer2 = 2.5f;
        w.CastNow(u, Tether, partner.Position, partner.Id);
      }
    }
    var target = AcquireRoomTarget(w, u, dt);
    if (TryAbilities(w, u, target)) return;
    if (target == null) return;
    if (FollowRally(w, u, target, dt)) return;
    u.AiTimer -= dt;
    if (u.AiTimer <= 0f || u.AiPoint == Vector2.Zero)
    {
      u.AiTimer = Reposition * (0.8f + 0.4f * w.Rng.NextFloat());
      var side = partner != null
        ? MathX.SafeNormalize(target.Position - partner.Position, MathX.Perp(u.Facing))
        : MathX.SafeNormalize(u.Position - target.Position, Vector2.UnitX);
      u.AiPoint = w.Room.ClampToBounds(target.Position + side * Spread, u.Radius + 40f);
    }
    var go = u.AiPoint - u.Position;
    if (go.LengthSquared() > 50f * 50f) w.MoveUnit(u, MathX.SafeNormalize(go, u.Facing), dt);
    else u.Facing = MathX.SafeNormalize(target.Position - u.Position, u.Facing);
  }

  private static Unit? FindPartner(World w, Unit u)
  {
    Unit? best = null;
    float bestD = float.MaxValue;
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var v = units[i];
      if (v == u || v.EnemyDef != u.EnemyDef || v.Team != u.Team || !v.Targetable || v.AiLink != 0) continue;
      float d = Vector2.DistanceSquared(v.Position, u.Position);
      if (d >= bestD || d > 1500f * 1500f) continue;
      bestD = d;
      best = v;
    }
    return best;
  }
}

/// <summary>Runs from the nearest hero, sliding along walls rather than cornering itself (treasure carriers).</summary>
public sealed class FleeBrain : EnemyBrain
{
  /// <summary>Heroes closer than this make it run at full speed.</summary>
  public float Panic = 700f;

  public override void Think(World w, Unit u, float dt)
  {
    var threat = w.NearestUnit(u.Position, 5000f, u.Team, hostile: true, 0);
    var room = w.Room;
    Vector2 move;
    float speed = 1f;
    if (threat != null && Vector2.DistanceSquared(threat.Position, u.Position) < Panic * Panic)
    {
      var away = MathX.SafeNormalize(u.Position - threat.Position, MathX.FromAngle(u.Id));
      move = away + MathX.Perp(away) * (0.35f * u.StrafeSign);
    }
    else
    {
      u.AiTimer -= dt;
      if (u.AiTimer <= 0f || Vector2.DistanceSquared(u.AiPoint, u.Position) < 80f * 80f)
      {
        u.AiTimer = 2f + w.Rng.NextFloat() * 2f;
        u.AiPoint = new Vector2(w.Rng.Range(300f, room.Width - 300f), w.Rng.Range(300f, room.Height - 300f));
      }
      move = MathX.SafeNormalize(u.AiPoint - u.Position, u.Facing);
      speed = 0.55f;
    }
    // Walls push the run back towards open ground; flip the sidestep when squeezed.
    const float margin = 320f;
    var p = u.Position;
    var push = Vector2.Zero;
    if (p.X < margin) push.X += 1f - p.X / margin;
    if (p.X > room.Width - margin) push.X -= 1f - (room.Width - p.X) / margin;
    if (p.Y < margin) push.Y += 1f - p.Y / margin;
    if (p.Y > room.Height - margin) push.Y -= 1f - (room.Height - p.Y) / margin;
    if (push != Vector2.Zero)
    {
      move += push * 2.2f;
      if (push.LengthSquared() > 0.5f) u.StrafeSign = -u.StrafeSign;
    }
    w.MoveUnit(u, MathX.SafeNormalize(move, u.Facing), dt, speed);
  }
}

/// <summary>Walks to <see cref="Unit.AiPoint"/> (set by the room's hook) and ignores heroes (bomb carriers).</summary>
public sealed class MarchBrain : EnemyBrain
{
  public override void Think(World w, Unit u, float dt)
  {
    var goal = u.AiPoint == Vector2.Zero ? w.Room.Center : u.AiPoint;
    var to = goal - u.Position;
    if (to.LengthSquared() < 20f * 20f) return;
    var dir = MathX.SafeNormalize(to, u.Facing);
    if (w.Room.Nav.HasObstacles && !w.Room.LineOfSight(u.Position, goal, u.Radius * 0.8f))
    {
      // Slide round obstacles: try the direct way, then either side.
      var probe = u.Position + dir * (u.Radius + 60f);
      if (w.Room.IsBlocked(probe, u.Radius)) dir = MathX.SafeNormalize(dir + MathX.Perp(dir) * (1.2f * u.StrafeSign), dir);
    }
    w.MoveUnit(u, dir, dt);
  }
}
