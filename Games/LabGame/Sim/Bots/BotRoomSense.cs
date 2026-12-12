using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Room awareness for bots: room objectives (read from the objective text), rings that close in
/// on the party, spots to shoot from around cover, and door votes that settle. Everything here
/// comes from what a player sees: the snapshot, the run view and the definition tables.
/// </summary>
public sealed partial class BotController
{
  /// <summary>What a room asks of the party besides beating everything.</summary>
  public enum RoomGoal : byte
  {
    None,
    /// <summary>Stand on the sigil while fighting.</summary>
    Sigil,
    /// <summary>Stay by the friendly wardstone and kill what attacks it.</summary>
    Wardstone,
    /// <summary>Catch the fleeing hoarders.</summary>
    Hoard,
    /// <summary>Stop the powder carriers before they reach the gate.</summary>
    Carriers,
  }

  /// <summary>Clearance a shot needs past cover; larger than the check before firing so a spot that passes keeps passing.</summary>
  public const float FireClearance = 18f;

  private static readonly string SigilLabel = new HookEncounters.SigilHook().ObjectiveLabel;
  private static readonly string WardstoneLabel = new HookEncounters.WardstoneHook().ObjectiveLabel;
  private static readonly string HoardLabel = new HookEncounters.TreasureHook().ObjectiveLabel;
  private static readonly string CarriersLabel = new HookEncounters.CarrierHook().ObjectiveLabel;

  private RoomGoal goal;
  private bool hasAnchor;
  private Vector2 anchor;
  private float anchorRadius;
  private bool hasGate;
  private Vector2 gate;
  private bool hasStone;
  private Vector2 stone;
  private bool hasSafe;
  private Vector2 safeCenter;
  private float safeRadius;
  private Vector2 safePoint;
  private bool urgent;
  private bool hasFiringSpot;
  private Vector2 firingSpot;
  private int firingSpotTarget;
  private int firingSpotUntil;

  /// <summary>Plays room objectives (on by default; off to measure what they are worth).</summary>
  public bool UsesObjectives { get; set; } = true;

  /// <summary>The goal a room's objective text asks for.</summary>
  public static RoomGoal GoalFor(string label)
  {
    if (string.IsNullOrEmpty(label)) return RoomGoal.None;
    if (label == SigilLabel) return RoomGoal.Sigil;
    if (label == WardstoneLabel) return RoomGoal.Wardstone;
    if (label == HoardLabel) return RoomGoal.Hoard;
    if (label == CarriersLabel) return RoomGoal.Carriers;
    return RoomGoal.None;
  }

  /// <summary>Reads the room: objective, the ground to hold and the safe circle of closing rings.</summary>
  private void PlanRoom(RunView view, Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, float speed, bool melee)
  {
    goal = UsesObjectives ? GoalFor(view.ObjectiveLabel) : RoomGoal.None;
    hasAnchor = hasGate = hasStone = false;
    if (goal is RoomGoal.Sigil or RoomGoal.Carriers)
    {
      for (int i = 0; i < snap.ZoneCount; i++)
      {
        ref readonly var z = ref snap.Zones[i];
        if (z.Team != Team.Players || z.Visual != ZoneVisual.ObjectiveArea || z.Shape != ZoneShape.Circle) continue;
        hasGate = true;
        gate = z.Position;
        if (goal == RoomGoal.Sigil)
        {
          hasAnchor = true;
          anchor = z.Position;
          anchorRadius = MathF.Max(60f, z.Radius * 0.8f - radius);
        }
        break;
      }
    }
    else if (goal == RoomGoal.Wardstone)
    {
      int stoneDef = HookEnemies.Wardstone.Id;
      for (int i = 0; i < snap.UnitCount; i++)
      {
        ref readonly var u = ref snap.Units[i];
        if (u.Rank == UnitRank.Fodder) break;
        if (u.Team != Team.Players || u.DefId != stoneDef || u.Hp <= 0f) continue;
        hasStone = true;
        stone = anchor = u.Position;
        anchorRadius = melee ? 460f : 380f;
        break;
      }
      // Hold by the stone (far enough out to reach whatever attacks it) while enemies keep coming
      // (the room says for how long) or anything is at it; enemies that hang back (turrets,
      // stragglers) get hunted down once the stone is safe.
      if (hasStone)
      {
        hasAnchor = snap.RoomTime < HookEncounters.WardstoneHook.SpawnFor + 5f;
        float reach = anchorRadius;
        // Fodder at the stone are fought at the stone; the few others (turrets, stragglers) widen the ground.
        if (crowd.CountBox(stone, anchorRadius + 300f) > 0) hasAnchor = true;
        for (int k = 0; k < crowd.OtherCount; k++)
        {
          ref readonly var u = ref snap.Units[crowd.Other(k)];
          float d = Vector2.Distance(u.Position, stone);
          if (d >= anchorRadius + 450f) continue;
          hasAnchor = true;
          reach = MathF.Max(reach, d + 60f);
        }
        anchorRadius = reach;
      }
    }
    PlanSafeGround(snap, layout, pos, radius, speed);
  }

  /// <summary>Whether a ring covers the whole room outside its inner circle (closing rings, a verdict with one safe circle).</summary>
  public static bool Encloses(RoomLayoutDef layout, in ZoneState z)
  {
    if (z.Shape != ZoneShape.Ring) return false;
    float fx = MathF.Max(z.Position.X, layout.Width - z.Position.X);
    float fy = MathF.Max(z.Position.Y, layout.Height - z.Position.Y);
    return fx * fx + fy * fy <= z.Radius * z.Radius;
  }

  /// <summary>
  /// Rings that enclose the room leave one safe circle: a pending one (about to strike) wins over
  /// one already burning. A shrinking ring's edge is read as it moves between snapshots.
  /// </summary>
  private void PlanSafeGround(Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, float speed)
  {
    hasSafe = urgent = false;
    var prev = session.PreviousSnapshot;
    float gap = (snap.Tick - prev.Tick) * SimConst.TickSeconds;
    int pending = -1, burning = -1;
    float pendingR = 0f, burningR = 0f;
    for (int i = 0; i < snap.ZoneCount; i++)
    {
      ref readonly var z = ref snap.Zones[i];
      if (z.Team != Team.Enemies || !Encloses(layout, z)) continue;
      bool telegraph = z.Telegraph && z.TimeToTrigger > 0f;
      if (!telegraph && z.DurationLeft <= 0f) continue;
      float shrink = 0f;
      if (gap > 0f)
      {
        for (int k = 0; k < prev.ZoneCount; k++)
        {
          if (prev.Zones[k].Id != z.Id) continue;
          shrink = MathF.Max(0f, (prev.Zones[k].InnerRadius - z.InnerRadius) / gap);
          break;
        }
      }
      // Allow for a few steps of steering at the hero's actual speed.
      float margin = MathF.Max(35f, speed * 0.15f);
      float r = MathF.Max(z.InnerRadius - radius - margin - shrink * 1.2f, MathF.Min(60f, z.InnerRadius * 0.5f));
      if (telegraph)
      {
        if (pending < 0 || z.TimeToTrigger < snap.Zones[pending].TimeToTrigger)
        {
          pending = i;
          pendingR = r;
        }
      }
      else if (burning < 0 || r < burningR)
      {
        burning = i;
        burningR = r;
      }
    }
    if (pending < 0 && burning < 0) return;
    hasSafe = true;
    int main = pending >= 0 ? pending : burning;
    ref readonly var ring = ref snap.Zones[main];
    safeCenter = ring.Position;
    safeRadius = pending >= 0 ? pendingR : burningR;
    safePoint = safeCenter;
    // Inside a verdict's circle, lean towards the middle of a burning ring as well.
    if (pending >= 0 && burning >= 0)
    {
      var toOther = snap.Zones[burning].Position - safeCenter;
      float len = toOther.Length();
      float room = safeRadius * 0.6f;
      if (len > room) toOther *= room / len;
      safePoint = safeCenter + toOther;
    }
    var geometry = layout.Geometry;
    if (geometry.IsBlocked(safePoint, radius)) safePoint = geometry.NearestFree(safePoint, radius);

    float outside = Vector2.Distance(pos, safeCenter) - safeRadius;
    if (outside <= 0f) return;
    // Late for a pending strike, or standing in the fire: use a movement skill to get in.
    urgent = pending >= 0 ? outside / MathF.Max(100f, speed) > ring.TimeToTrigger - 0.8f : outside > 60f;
  }

  /// <summary>Moves that override the fight: into the safe circle, then onto the ground to hold.</summary>
  private bool ForcedMove(RoomLayoutDef layout, Vector2 pos, out Vector2 move)
  {
    if (hasSafe && Vector2.Distance(pos, safeCenter) > safeRadius)
    {
      move = PathTo(layout, pos, safePoint);
      return true;
    }
    if (hasAnchor && Vector2.Distance(pos, anchor) > anchorRadius && (!hasSafe || Vector2.Distance(anchor, safeCenter) < safeRadius))
    {
      move = PathTo(layout, pos, anchor);
      return true;
    }
    move = Vector2.Zero;
    return false;
  }

  /// <summary>Keeps a combat move inside the safe circle and the ground to hold.</summary>
  private Vector2 Contain(Vector2 pos, Vector2 move)
  {
    if (hasAnchor) move = StayInside(pos, move, anchor, anchorRadius);
    if (hasSafe) move = StayInside(pos, move, safeCenter, safeRadius);
    return move;
  }

  /// <summary>Drops the outward part of a move that would carry <paramref name="pos"/> out of a circle.</summary>
  public static Vector2 StayInside(Vector2 pos, Vector2 move, Vector2 center, float radius, float lookahead = 70f)
  {
    if (move == Vector2.Zero || Vector2.DistanceSquared(pos + move * lookahead, center) <= radius * radius) return move;
    var outward = MathX.SafeNormalize(pos - center, Vector2.Zero);
    float o = Vector2.Dot(move, outward);
    return o > 0f ? move - outward * o : move;
  }

  /// <summary>Whether a point is somewhere the bot means to be (inside the safe circle and the ground to hold).</summary>
  private bool Allowed(Vector2 p)
  {
    if (hasSafe && Vector2.Distance(p, safeCenter) > safeRadius) return false;
    if (hasAnchor && Vector2.Distance(p, anchor) > anchorRadius + 120f) return false;
    return true;
  }

  /// <summary>The enemy type the room's goal says to go for first (-1: none).</summary>
  private int PriorityDef => goal switch
  {
    RoomGoal.Carriers => HookEnemies.PowderCarrier.Id,
    RoomGoal.Hoard => HookEnemies.Hoarder.Id,
    _ => -1,
  };

  /// <summary>Whether the unit is what the room's goal says to go for first.</summary>
  private bool IsPriority(in UnitState u) => u.Team == Team.Enemies && u.DefId == PriorityDef && u.Action != UnitAction.Spawning;

  /// <summary>Target preference from the room's goal: lower is better (added to the distance score).</summary>
  private float GoalScore(in UnitState u, Vector2 pos)
  {
    float score = 0f;
    switch (goal)
    {
      case RoomGoal.Hoard when u.DefId == HookEnemies.Hoarder.Id:
        score -= 700f;
        break;
      case RoomGoal.Carriers when u.DefId == HookEnemies.PowderCarrier.Id:
        // Before anything else, the one nearest the gate first (distance from us counts half).
        score -= 2500f + 0.5f * Vector2.Distance(pos, u.Position);
        if (hasGate) score += Vector2.Distance(u.Position, gate);
        break;
      case RoomGoal.Sigil when hasAnchor:
      {
        float d = Vector2.Distance(u.Position, anchor);
        if (d < anchorRadius + 200f) score -= 250f;
        else if (d > anchorRadius + 700f) score += 300f;
        break;
      }
    }
    if (hasStone)
    {
      float d = Vector2.Distance(u.Position, stone);
      score += d * 0.8f - (d < 400f ? 250f : 0f);
    }
    if (hasSafe && Vector2.Distance(u.Position, safeCenter) > safeRadius + 250f) score += 250f;
    return score;
  }

  /// <summary>
  /// The closest spot within a straight walk from which <paramref name="target"/> can be shot
  /// (clear of cover by <see cref="FireClearance"/>, within <paramref name="range"/>).
  /// </summary>
  public static bool FiringSpot(RoomGeometry geometry, Vector2 pos, float radius, Vector2 target, float range, out Vector2 spot)
  {
    spot = pos;
    float best = float.MaxValue;
    for (int ring = 1; ring <= 5; ring++)
    {
      float step = 60f * ring;
      for (int k = 0; k < 16; k++)
      {
        var p = pos + MathX.FromAngle(k * MathF.Tau / 16f) * step;
        if (geometry.IsBlocked(p, radius + 4f) || !geometry.LineOfSight(pos, p, radius * 0.8f)) continue;
        float d = Vector2.Distance(p, target);
        if (d > range || !geometry.LineOfSight(p, target, FireClearance)) continue;
        float cost = Vector2.Distance(pos, p) + MathF.Abs(d - range * 0.7f) * 0.15f;
        if (cost < best)
        {
          best = cost;
          spot = p;
        }
      }
      if (best < float.MaxValue) return true;
    }
    return false;
  }

  /// <summary>Walks to (and holds for a moment) a spot with a clear shot at the target; null when there is none close by.</summary>
  private Vector2? SeekFiringSpot(RoomLayoutDef layout, Vector2 pos, float radius, in UnitState target, float range, int tick)
  {
    var geometry = layout.Geometry;
    bool keep = hasFiringSpot && firingSpotTarget == target.Id && tick < firingSpotUntil
      && Vector2.Distance(firingSpot, target.Position) <= range && geometry.LineOfSight(firingSpot, target.Position, FireClearance);
    if (!keep)
    {
      hasFiringSpot = FiringSpot(geometry, pos, radius, target.Position, range, out firingSpot) && Allowed(firingSpot);
      firingSpotTarget = target.Id;
      firingSpotUntil = tick + 45;
      if (!hasFiringSpot) return null;
    }
    var to = firingSpot - pos;
    return to.LengthSquared() < 10f * 10f ? Vector2.Zero : Vector2.Normalize(to);
  }

  /// <summary>
  /// Door votes that settle: keep your door unless another has more votes than yours (counting
  /// yourself), or as many with a lower-numbered player on it. Returns the door to head for.
  /// </summary>
  public static int ConvergeDoor(IReadOnlyList<DoorView> doors, int playerId, int choice)
  {
    int me = 1 << playerId;
    int mine = doors[choice].VoteMask | me;
    int bestVotes = System.Numerics.BitOperations.PopCount((uint)mine);
    int bestLead = System.Numerics.BitOperations.TrailingZeroCount(mine);
    int best = choice;
    for (int i = 0; i < doors.Count; i++)
    {
      if (i == choice) continue;
      int mask = doors[i].VoteMask & ~me;
      if (mask == 0) continue;
      int votes = System.Numerics.BitOperations.PopCount((uint)mask);
      int lead = System.Numerics.BitOperations.TrailingZeroCount(mask);
      if (votes > bestVotes || (votes == bestVotes && lead < bestLead))
      {
        bestVotes = votes;
        bestLead = lead;
        best = i;
      }
    }
    return best;
  }
}
