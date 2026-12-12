using System;
using System.Numerics;

namespace LabGame.Sim;

// Movement for non-hero units, forced movement (dashes, knockbacks), soft separation and
// flow fields around obstacles.
public sealed partial class World
{
  private const int MaxFlowFields = SimConst.MaxPlayers;
  private readonly FlowField?[] flowFields = new FlowField?[MaxFlowFields];
  private readonly int[] flowUnit = new int[MaxFlowFields];
  private readonly int[] flowCell = new int[MaxFlowFields];
  private readonly int[] flowAge = new int[MaxFlowFields];
  // Fields are scheduled at the start of the tick but built on first use (a horde room may never
  // ask for one): the position the field is built from is the one of the scheduling moment.
  private readonly Vector2[] flowFrom = new Vector2[MaxFlowFields];
  private readonly bool[] flowPending = new bool[MaxFlowFields];
  private NavGrid? flowGrid;

  /// <summary>Walks a unit along <paramref name="dir"/> at its current speed (obstacles block).</summary>
  public void MoveUnit(Unit u, Vector2 dir, float dt, float speedMult = 1f)
  {
    dir = MathX.ClampLength(dir, 1f);
    if (dir == Vector2.Zero) return;
    u.Facing = MathX.SafeNormalize(dir, u.Facing);
    if (u.Has(StatusType.Root)) return;
    float speed = EffectiveMoveSpeed(u) * speedMult;
    u.Position = Room.Resolve(u.Position + dir * (speed * dt), u.Radius);
    u.Moving = true;
  }

  /// <summary>Direction to walk towards a unit: straight when in sight, else along the target hero's flow field.</summary>
  public Vector2 PathDirection(Unit u, Unit target)
  {
    var straight = MathX.SafeNormalize(target.Position - u.Position, u.Facing);
    if (!Room.Nav.HasObstacles) return straight;
    if (Room.LineOfSight(u.Position, target.Position, u.Radius * 0.8f)) return straight;
    var field = FlowFor(target);
    if (field == null) return straight;
    var d = field.Direction(u.Position);
    return d == Vector2.Zero ? straight : d;
  }

  /// <summary>Direction to walk towards a point (straight, or via the nearest hero's field when blocked).</summary>
  public Vector2 PathDirection(Unit u, Vector2 point)
  {
    var straight = MathX.SafeNormalize(point - u.Position, u.Facing);
    return straight;
  }

  private void ResetFlowFields()
  {
    if (flowGrid != Room.Nav)
    {
      flowGrid = Room.Nav;
      foreach (var f in flowFields) f?.Rebind(flowGrid);
    }
    Array.Clear(flowUnit);
    Array.Fill(flowCell, -1);
    Array.Clear(flowAge);
    Array.Clear(flowPending);
  }

  private FlowField? FlowFor(Unit target)
  {
    for (int i = 0; i < MaxFlowFields; i++)
    {
      if (flowUnit[i] != target.Id || flowCell[i] < 0) continue;
      if (flowPending[i])
      {
        flowFields[i] ??= new FlowField(Room.Nav);
        flowFields[i]!.Build(flowFrom[i]);
        flowPending[i] = false;
      }
      return flowFields[i];
    }
    return null;
  }

  private void UpdateFlowFields()
  {
    if (!Room.Nav.HasObstacles) return;
    if (flowGrid != Room.Nav) ResetFlowFields();
    int n = Math.Min(heroes.Count, MaxFlowFields);
    for (int i = 0; i < n; i++)
    {
      var hero = heroes[i];
      flowAge[i]++;
      int cell = Room.Nav.CellOf(hero.Position);
      if (flowUnit[i] == hero.Id && (cell == flowCell[i] || flowAge[i] < 4)) continue;
      flowFrom[i] = hero.Position;
      flowPending[i] = true;
      flowUnit[i] = hero.Id;
      flowCell[i] = cell;
      flowAge[i] = 0;
    }
  }

  private void UpdateForcedMovement(Unit u, float dt)
  {
    if (u.ForcedTime <= 0f) return;
    float step = MathF.Min(dt, u.ForcedTime);
    var want = u.Position + u.ForcedVel * step;
    var got = Room.Resolve(want, u.Radius);
    float expected = u.ForcedVel.Length() * step;
    u.Position = got;
    u.ForcedTime -= dt;
    if (Vector2.DistanceSquared(want, got) > expected * expected * 0.25f) u.ForcedTime = 0f;
    if (u.ForcedTime <= 0f)
    {
      u.ForcedTime = 0f;
      u.ForcedIsDash = false;
      u.ForcedVel = Vector2.Zero;
    }
  }

  // Soft separation: overlapping units move apart by half the overlap per tick, split by mass.
  // Heroes are only pushed by heavy units (mass 4+), so their own movement stays predictable.
  // Fodder pairs are left to SeparateFodder; here other units push the fodder they overlap.
  private void Separate()
  {
    bool obstacles = Room.Obstacles.Length > 0;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (!u.Active || u.Dead || u.Hero != null || u.FodderSlot >= 0) continue;
      int mark = scratch.Count;
      grid.Query(u.Position, u.Radius, scratch);
      bool moved = false;
      for (int k = mark; k < scratch.Count; k++)
      {
        var v = scratch[k];
        if (v == u || v.Dead) continue;
        bool hero = v.Hero != null;
        if (!hero && v.FodderSlot < 0 && v.Id < u.Id) continue;
        var d = u.Position - v.Position;
        float min = u.Radius + v.Radius;
        float d2 = d.LengthSquared();
        if (d2 >= min * min) continue;
        float dist = MathF.Sqrt(d2);
        var n = dist > 1e-3f ? d / dist : MathX.FromAngle((u.Id * 2.399f) % MathF.Tau);
        float overlap = min - dist;
        if (hero)
        {
          if (u.Mass >= 4f)
          {
            v.Position = Room.Resolve(v.Position - n * (overlap * 0.4f), v.Radius);
            u.Position += n * (overlap * 0.3f);
          }
          else u.Position += n * (overlap * 0.8f);
          moved = true;
          continue;
        }
        float total = u.Mass + v.Mass;
        float pushU = overlap * 0.5f * (v.Mass / total);
        float pushV = overlap * 0.5f * (u.Mass / total);
        u.Position += n * pushU;
        v.Position -= n * pushV;
        if (obstacles) v.Position = Room.Resolve(v.Position, v.Radius);
        else v.Position = Room.ClampToBounds(v.Position, v.Radius);
        moved = true;
      }
      scratch.Truncate(mark);
      if (moved) u.Position = obstacles ? Room.Resolve(u.Position, u.Radius) : Room.ClampToBounds(u.Position, u.Radius);
    }
  }

  // ---- Targeting helpers for brains ----

  /// <summary>
  /// Current target of an AI unit: the taunter if taunted, else a sticky nearest hostile that is
  /// re-evaluated about once a second.
  /// </summary>
  public Unit? AcquireTarget(Unit u, float dt, float aggroRange)
  {
    if (u.Has(StatusType.Taunt))
    {
      var taunter = GetUnit(u.StatusSource[(int)StatusType.Taunt]);
      if (taunter != null && taunter.Targetable)
      {
        u.TargetId = taunter.Id;
        return taunter;
      }
    }
    var current = GetUnit(u.TargetId);
    u.RetargetTimer -= dt;
    if (current == null || !current.Targetable || u.RetargetTimer <= 0f)
    {
      current = NearestUnit(u.Position, aggroRange, u.Team, hostile: true, 0);
      u.TargetId = current?.Id ?? 0;
      u.RetargetTimer = 0.9f + Rng.NextFloat() * 0.6f;
    }
    return current;
  }

  /// <summary>The most wounded ally (hp fraction below <paramref name="below"/>) within range, excluding summons' summoner logic.</summary>
  public Unit? LowestHpAlly(Unit u, float range, float below)
  {
    int mark = scratch.Count;
    grid.Query(u.Position, range, scratch);
    Unit? best = null;
    float bestFraction = below;
    for (int i = mark; i < scratch.Count; i++)
    {
      var v = scratch[i];
      if (v.Team != u.Team || !v.Targetable) continue;
      if (Vector2.Distance(v.Position, u.Position) - v.Radius > range) continue;
      float f = v.HpFraction;
      if (f >= bestFraction) continue;
      bestFraction = f;
      best = v;
    }
    scratch.Truncate(mark);
    return best;
  }

  /// <summary>A random hostile within range of <paramref name="u"/> (or null).</summary>
  public Unit? RandomHostile(Unit u, float range)
  {
    int count = 0;
    Unit? pick = null;
    if (u.Team == Team.Enemies)
    {
      for (int i = 0; i < playerSide.Count; i++)
      {
        var v = playerSide[i];
        if (!v.Targetable || Vector2.Distance(v.Position, u.Position) - v.Radius > range) continue;
        count++;
        if (Rng.Next(count) == 0) pick = v;
      }
      return pick;
    }
    return NearestUnit(u.Position, range, u.Team, hostile: true, 0);
  }
}
