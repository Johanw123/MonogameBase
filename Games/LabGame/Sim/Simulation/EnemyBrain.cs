using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// AI for a non-hero unit (enemies, bosses, player summons). Brains are shared, stateless
/// objects configured by their fields; per-unit state lives on the <see cref="Unit"/>.
/// <see cref="Think"/> is only called while the unit is free to act (not stunned, winding up,
/// locked or displaced).
/// </summary>
public abstract class EnemyBrain
{
  public abstract void Think(World world, Unit self, float dt);

  /// <summary>Starts the first ready ability whose conditions hold. Returns true if one started.</summary>
  protected static bool TryAbilities(World w, Unit u, Unit? target)
  {
    var def = u.EnemyDef!;
    for (int i = 0; i < def.Abilities.Count; i++)
    {
      if (u.AbilityCooldowns[i] > 0f) continue;
      var use = def.Abilities[i];
      if (!Allowed(u, i, use)) continue;
      Vector2 aim;
      int targetId = 0;
      switch (use.Aim)
      {
        case EnemyAim.Target:
        {
          if (target == null || !InRange(u, target, use)) continue;
          if (use.RequiresLineOfSight && !w.Room.LineOfSight(u.Position, target.Position)) continue;
          aim = target.Position;
          targetId = target.Id;
          break;
        }
        case EnemyAim.Self:
          if (target == null || !InRange(u, target, use)) continue;
          aim = u.Position;
          break;
        case EnemyAim.LowestAlly:
        {
          var ally = w.LowestHpAlly(u, use.MaxRange, 0.85f);
          if (ally == null) continue;
          aim = ally.Position;
          targetId = ally.Id;
          break;
        }
        case EnemyAim.RandomHostile:
        {
          var pick = w.RandomHostile(u, use.MaxRange);
          if (pick == null) continue;
          aim = pick.Position;
          targetId = pick.Id;
          break;
        }
        default:
          continue;
      }
      Cast(w, u, i, aim, targetId);
      return true;
    }
    return false;
  }

  /// <summary>Hp window, phase and once-only checks of an ability use (not range or cooldown).</summary>
  protected static bool Allowed(Unit u, int index, EnemyAbilityUse use)
  {
    if (use.Once && u.AbilityUsed[index]) return false;
    float hp = u.HpFraction;
    if (hp >= use.HpBelow || hp < use.HpAtLeast) return false;
    return use.Phases == 0 || (use.Phases & (1 << Math.Clamp(u.Phase, 1, 7))) != 0;
  }

  /// <summary>Starts ability use <paramref name="index"/>; party size shortens the cooldown (never the wind-up).</summary>
  protected static void Cast(World w, Unit u, int index, Vector2 aim, int targetId)
  {
    w.EnemyCast(u, index, aim, targetId);
    if (u.Team == Team.Enemies) u.AbilityCooldowns[index] *= w.Director.EnemyCooldownMult;
  }

  protected static bool InRange(Unit u, Unit target, EnemyAbilityUse use)
  {
    float edge = Vector2.Distance(u.Position, target.Position) - u.Radius - target.Radius;
    // A player's summon overlapping its target (summoned on top of it) is in reach unless the use needs a minimum distance.
    if (u.Team == Team.Players && use.MinRange <= 0f) return edge <= use.MaxRange;
    return edge >= use.MinRange && edge <= use.MaxRange;
  }

  /// <summary>
  /// The target, honouring the room's priority target (objects to defend): enemies go for it
  /// unless taunted or a hero is close enough to peel them off.
  /// </summary>
  protected static Unit? AcquireRoomTarget(World w, Unit u, float dt)
  {
    var target = w.AcquireTarget(u, dt, u.EnemyDef!.AggroRange);
    if (u.Team != Team.Enemies || u.Has(StatusType.Taunt)) return target;
    var director = w.Director;
    var priority = w.GetUnit(director.PriorityTargetId);
    if (priority == null || !priority.Targetable || priority == target) return target;
    if (target != null && Vector2.Distance(u.Position, target.Position) - u.Radius - target.Radius <= director.PeelRange) return target;
    u.TargetId = priority.Id;
    return priority;
  }

  /// <summary>Turns the facing towards <paramref name="dir"/> by at most <paramref name="maxRadians"/>.</summary>
  protected static void TurnTowards(Unit u, Vector2 dir, float maxRadians)
  {
    if (dir.LengthSquared() < 1e-6f) return;
    u.Facing = MathX.RotateTowards(u.Facing, Vector2.Normalize(dir), maxRadians);
  }

  /// <summary>
  /// Rally rooms: an enemy with no hero within <paramref name="engage"/> walks into the rally
  /// circle (or waits in it). Returns true when it took over this tick's movement.
  /// </summary>
  protected static bool FollowRally(World w, Unit u, Unit? target, float dt, float engage = 420f)
  {
    var d = w.Director;
    if (!d.HasRally || u.Team != Team.Enemies) return false;
    if (target != null && target.Hero != null && Vector2.Distance(u.Position, target.Position) - u.Radius - target.Radius <= engage) return false;
    var to = d.RallyPoint - u.Position;
    float inside = MathF.Max(30f, d.RallyRadius * 0.6f);
    if (to.LengthSquared() > inside * inside) w.MoveUnit(u, MathX.SafeNormalize(to, u.Facing), dt);
    else if (target != null) TurnTowards(u, target.Position - u.Position, MathF.PI * dt);
    return true;
  }
}

public enum MoveStyle : byte
{
  /// <summary>Walk to the target and stay in contact.</summary>
  Chase,
  /// <summary>Keep the target's edge between <see cref="StandardBrain.KeepMin"/> and <see cref="StandardBrain.KeepMax"/>.</summary>
  Kite,
  /// <summary>Stay behind nearby allies, away from heroes (healers, buffers).</summary>
  Support,
  /// <summary>Never moves (totems, turrets).</summary>
  Stationary,
}

/// <summary>The reusable archetype brain: a movement style plus the def's ability list.</summary>
public sealed class StandardBrain : EnemyBrain
{
  public MoveStyle Style = MoveStyle.Chase;
  public float KeepMin;
  public float KeepMax;
  /// <summary>0..1 sideways bias while approaching from afar, so packs spread and flank.</summary>
  public float Flank;
  /// <summary>Chase stops when the edge distance is below this.</summary>
  public float StopDistance = 10f;

  public static readonly StandardBrain Chaser = new() { Style = MoveStyle.Chase };

  public override void Think(World w, Unit u, float dt)
  {
    var target = AcquireRoomTarget(w, u, dt);
    if (TryAbilities(w, u, target)) return;
    if (target == null) return;
    if (Style != MoveStyle.Stationary && FollowRally(w, u, target, dt)) return;
    var to = target.Position - u.Position;
    float dist = to.Length();
    float edge = dist - u.Radius - target.Radius;
    var away = MathX.SafeNormalize(-to, u.Facing);
    Vector2 move = Vector2.Zero;
    switch (Style)
    {
      case MoveStyle.Chase:
        if (edge > StopDistance)
        {
          move = w.PathDirection(u, target);
          if (Flank > 0f && edge > 260f) move = MathX.SafeNormalize(move + MathX.Perp(move) * (Flank * u.StrafeSign), move);
        }
        break;
      case MoveStyle.Kite:
      {
        bool sight = w.Room.LineOfSight(u.Position, target.Position);
        if (edge < KeepMin) move = MathX.SafeNormalize(away + MathX.Perp(away) * (0.4f * u.StrafeSign), away);
        else if (edge > KeepMax || !sight) move = w.PathDirection(u, target);
        else
        {
          u.AiTimer -= dt;
          if (u.AiTimer <= 0f)
          {
            u.AiTimer = 1.5f + w.Rng.NextFloat() * 1.5f;
            u.StrafeSign = w.Rng.Chance(0.5f) ? 1f : -1f;
          }
          move = MathX.Perp(away) * (0.5f * u.StrafeSign);
        }
        break;
      }
      case MoveStyle.Support:
      {
        if (edge < KeepMin)
        {
          move = away;
          break;
        }
        var anchor = AllyAnchor(w, u);
        if (anchor.HasValue)
        {
          var desired = anchor.Value + MathX.SafeNormalize(anchor.Value - target.Position, away) * 180f;
          if (Vector2.DistanceSquared(desired, u.Position) > 90f * 90f) move = MathX.SafeNormalize(desired - u.Position, Vector2.Zero);
        }
        // Alone, it closes in until it can see its target (it never parks behind a wall).
        else if (edge > KeepMax || !w.Room.LineOfSight(u.Position, target.Position)) move = w.PathDirection(u, target);
        break;
      }
      case MoveStyle.Stationary:
        break;
    }
    if (move != Vector2.Zero) w.MoveUnit(u, move, dt, Style == MoveStyle.Kite && edge >= KeepMin && edge <= KeepMax ? 0.6f : 1f);
    else if (dist > 1f) u.Facing = to / dist;
  }

  internal static Vector2? AllyAnchor(World w, Unit u)
  {
    var sum = Vector2.Zero;
    int count = 0;
    int mark = w.scratch.Count;
    w.grid.Query(u.Position, 700f, w.scratch);
    for (int i = mark; i < w.scratch.Count; i++)
    {
      var v = w.scratch[i];
      if (v == u || v.Team != u.Team || !v.Targetable || v.EnemyDef?.Brain is StandardBrain { Style: MoveStyle.Support }) continue;
      sum += v.Position;
      count++;
    }
    w.scratch.Truncate(mark);
    return count > 0 ? sum / count : null;
  }
}
