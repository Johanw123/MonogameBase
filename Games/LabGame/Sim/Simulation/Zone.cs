using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Optional behaviour hooks of a zone. Share one instance per ability.</summary>
public sealed class ZoneHooks
{
  /// <summary>When the delay ends (or a trap is set off), after the trigger hit.</summary>
  public Action<World, Zone>? OnTrigger;
  /// <summary>Every tick interval while lingering, after the tick hit.</summary>
  public Action<World, Zone>? OnTick;
  public Action<World, Zone>? OnExpire;
}

/// <summary>
/// A ground area. It waits <see cref="Delay"/> seconds (a telegraph when <see cref="Telegraph"/>),
/// triggers once (<see cref="TriggerHit"/>), then lingers for <see cref="Duration"/> seconds
/// applying <see cref="TickHit"/> / healing every <see cref="TickInterval"/>.
/// Build with <see cref="CastContext.MakeZone"/> or <see cref="RoomContext.MakeHazard"/>.
/// </summary>
public struct ZoneSpec
{
  public ZoneShape Shape;
  public ZoneVisual Visual;
  public Vector2 Position;
  public Vector2 Direction;
  public float Radius;
  public float InnerRadius;
  public float Length;
  public float Width;
  public float HalfAngle;
  public float Delay;
  public float Duration;
  public float TickInterval;
  /// <summary>Warn players (and bots) while waiting: the dodge window.</summary>
  public bool Telegraph;
  /// <summary>Trap: after <see cref="Delay"/> (arming) it waits up to <see cref="Duration"/> for a hostile to enter, then triggers and ends.</summary>
  public bool TriggerOnEnter;
  /// <summary>Removed before it triggers if its owner dies or is stunned (enemy attacks a stun can stop).</summary>
  public bool Interruptible;
  public bool HasTriggerHit;
  public HitSpec TriggerHit;
  public bool HasTickHit;
  public HitSpec TickHit;
  /// <summary>Healing per tick interval for allies inside.</summary>
  public float HealPerTick;
  /// <summary>Zone moves with this unit while it is alive.</summary>
  public int FollowUnitId;
  public Team Team;
  public int OwnerId;
  public int OwnerPlayer;
  public int AbilityId;
  public ZoneHooks? Hooks;
  public SlotStats? Slot;
}

public sealed class Zone
{
  public int Id { get; internal set; }
  public bool Alive { get; internal set; }
  public ZoneShape Shape;
  public ZoneVisual Visual;
  public Vector2 Position;
  public Vector2 Direction = Vector2.UnitX;
  public float Radius, InnerRadius, Length, Width, HalfAngle;
  /// <summary>Seconds until it triggers (0 once triggered).</summary>
  public float Delay;
  public float TotalDelay;
  /// <summary>Seconds of lingering left after triggering (or of arming time left for traps).</summary>
  public float Duration;
  public float TotalDuration;
  public float TickInterval;
  internal float TickTimer;
  public bool Triggered;
  public bool Telegraph;
  public bool TriggerOnEnter;
  public bool Interruptible;
  public bool HasTriggerHit;
  public HitSpec TriggerHit;
  public bool HasTickHit;
  public HitSpec TickHit;
  public float HealPerTick;
  public int FollowUnitId;
  public Team Team;
  public int OwnerId;
  public int OwnerPlayer;
  public int AbilityId = -1;
  public ZoneHooks? Hooks;
  public SlotStats? Slot;
  public int UserInt;
  public float UserFloat;
  /// <summary>Spawn portals: the enemy that arrives when the zone triggers.</summary>
  internal EnemyDef? SpawnEnemy;
  internal int SpawnSummoner;

  public bool Contains(Vector2 point, float pointRadius) =>
    ZoneGeometry.Contains(Shape, Position, Direction, Radius, InnerRadius, Length, Width, HalfAngle, point, pointRadius);

  /// <summary>Largest distance from <see cref="Position"/> covered by the shape.</summary>
  public float Extent => ZoneGeometry.Extent(Shape, Radius, Length, Width);
}

/// <summary>Shape tests shared by the sim, the bot and clients.</summary>
public static class ZoneGeometry
{
  public static bool Contains(ZoneShape shape, Vector2 pos, Vector2 dir, float radius, float inner, float length, float width, float halfAngle, Vector2 point, float pointRadius)
  {
    var d = point - pos;
    switch (shape)
    {
      case ZoneShape.Circle:
      {
        float r = radius + pointRadius;
        return d.LengthSquared() <= r * r;
      }
      case ZoneShape.Ring:
      {
        float dist = d.Length();
        return dist <= radius + pointRadius && dist >= inner - pointRadius;
      }
      case ZoneShape.Cone:
      {
        float dist = d.Length();
        if (dist > radius + pointRadius) return false;
        if (dist <= pointRadius + 1f) return true;
        float cos = Vector2.Dot(d / dist, dir);
        float angle = MathF.Acos(Math.Clamp(cos, -1f, 1f));
        return angle <= halfAngle + MathF.Atan2(pointRadius, dist);
      }
      case ZoneShape.Line:
      {
        float along = Vector2.Dot(d, dir);
        if (along < -pointRadius || along > length + pointRadius) return false;
        float across = MathF.Abs(Vector2.Dot(d, MathX.Perp(dir)));
        return across <= width * 0.5f + pointRadius;
      }
    }
    return false;
  }

  public static float Extent(ZoneShape shape, float radius, float length, float width) =>
    shape == ZoneShape.Line ? MathF.Sqrt(length * length + width * width * 0.25f) : radius;

  /// <summary>
  /// Direction out of the shape for a point inside it (towards the nearest edge), or zero.
  /// Used by bots to dodge telegraphs.
  /// </summary>
  public static Vector2 EscapeDirection(ZoneShape shape, Vector2 pos, Vector2 dir, float radius, float inner, float length, float width, float halfAngle, Vector2 point)
  {
    var d = point - pos;
    switch (shape)
    {
      case ZoneShape.Circle:
        return MathX.SafeNormalize(d, Vector2.UnitX);
      case ZoneShape.Ring:
      {
        float dist = d.Length();
        var outward = MathX.SafeNormalize(d, Vector2.UnitX);
        return radius - dist < dist - inner ? outward : -outward;
      }
      case ZoneShape.Cone:
      {
        // Sideways out of the cone is usually shorter than backing off its whole radius.
        var side = MathX.Perp(dir);
        float s = Vector2.Dot(d, side);
        var lateral = s >= 0f ? side : -side;
        float dist = d.Length();
        return dist > radius * 0.6f ? MathX.SafeNormalize(d, lateral) : lateral;
      }
      case ZoneShape.Line:
      {
        var side = MathX.Perp(dir);
        float s = Vector2.Dot(d, side);
        return s >= 0f ? side : -side;
      }
    }
    return Vector2.Zero;
  }
}

public sealed partial class World
{
  private readonly List<Zone> zones = new(128);
  private readonly Stack<Zone> zonePool = new();
  private int nextZoneId = 1;

  public IReadOnlyList<Zone> Zones => zones;

  public Zone SpawnZone(in ZoneSpec spec)
  {
    var z = zonePool.Count > 0 ? zonePool.Pop() : new Zone();
    z.Id = nextZoneId++;
    z.Alive = true;
    z.Shape = spec.Shape;
    z.Visual = spec.Visual;
    z.Position = spec.Position;
    z.Direction = MathX.SafeNormalize(spec.Direction, Vector2.UnitX);
    z.Radius = spec.Radius;
    z.InnerRadius = spec.InnerRadius;
    z.Length = spec.Length;
    z.Width = spec.Width;
    z.HalfAngle = spec.HalfAngle;
    z.Delay = MathF.Max(0f, spec.Delay);
    z.TotalDelay = z.Delay;
    z.Duration = MathF.Max(0f, spec.Duration);
    z.TotalDuration = z.Duration;
    z.TickInterval = spec.TickInterval > 0f ? spec.TickInterval : 0.5f;
    z.TickTimer = 0f;
    z.Triggered = false;
    z.Telegraph = spec.Telegraph;
    z.TriggerOnEnter = spec.TriggerOnEnter;
    z.Interruptible = spec.Interruptible;
    z.HasTriggerHit = spec.HasTriggerHit;
    z.TriggerHit = spec.TriggerHit;
    z.HasTickHit = spec.HasTickHit;
    z.TickHit = spec.TickHit;
    z.HealPerTick = spec.HealPerTick;
    z.FollowUnitId = spec.FollowUnitId;
    z.Team = spec.Team;
    z.OwnerId = spec.OwnerId;
    z.OwnerPlayer = spec.OwnerPlayer;
    z.AbilityId = spec.AbilityId;
    z.Hooks = spec.Hooks;
    z.Slot = spec.Slot;
    z.UserInt = 0;
    z.UserFloat = 0f;
    z.SpawnEnemy = null;
    z.SpawnSummoner = 0;
    zones.Add(z);
    return z;
  }

  public void DestroyZone(Zone z) => z.Alive = false;

  internal const float TimeEpsilon = 1e-4f;

  private void UpdateZones(float dt)
  {
    for (int i = 0; i < zones.Count; i++)
    {
      var z = zones[i];
      if (!z.Alive) continue;
      if (z.FollowUnitId != 0)
      {
        var follow = GetUnit(z.FollowUnitId);
        if (follow != null && follow.Active && !follow.Dead) z.Position = follow.Position;
      }
      if (!z.Triggered)
      {
        if (z.Interruptible && GetUnit(z.OwnerId) is not { Dead: false, IsStunned: false })
        {
          z.Alive = false;
          continue;
        }
        z.Delay -= dt;
        // Epsilon so a delay of N ticks fires on exactly the Nth tick despite float rounding.
        if (z.Delay > TimeEpsilon) continue;
        z.Delay = 0f;
        if (z.TriggerOnEnter)
        {
          z.Duration -= dt;
          if (AnyHostileInside(z)) TriggerZone(z);
          else if (z.Duration <= 0f) ExpireZone(z);
          if (z.Triggered && z.Alive) ExpireZone(z);
          continue;
        }
        TriggerZone(z);
        if (!z.Alive) continue;
        if (z.Duration <= 0f)
        {
          ExpireZone(z);
          continue;
        }
        z.TickTimer = 0f;
      }
      z.TickTimer -= dt;
      if (z.TickTimer <= TimeEpsilon)
      {
        z.TickTimer += z.TickInterval;
        TickZone(z);
        if (!z.Alive) continue;
      }
      z.Duration -= dt;
      if (z.Duration <= TimeEpsilon) ExpireZone(z);
    }
    int write = 0;
    for (int i = 0; i < zones.Count; i++)
    {
      var z = zones[i];
      if (z.Alive) zones[write++] = z;
      else zonePool.Push(z);
    }
    zones.RemoveRange(write, zones.Count - write);
  }

  private bool AnyHostileInside(Zone z)
  {
    int mark = scratch.Count;
    grid.Query(z.Position, z.Extent, scratch);
    bool any = false;
    for (int i = mark; i < scratch.Count && !any; i++)
    {
      var u = scratch[i];
      any = u.Team != z.Team && u.Targetable && z.Contains(u.Position, u.Radius);
    }
    scratch.Truncate(mark);
    return any;
  }

  private void TriggerZone(Zone z)
  {
    z.Triggered = true;
    // Enemy zones (telegraphs going off, portals) always reach clients; player bursts are budgeted.
    var e = new SimEvent { Type = SimEventType.ZoneTriggered, Source = z.Id, Def = z.AbilityId, Pos = z.Position, Sub = (byte)z.Visual, Amount = z.Extent };
    if (z.Team == Team.Enemies) EmitAlways(e);
    else Emit(e);
    if (z.SpawnEnemy != null)
    {
      Director.SpawnFromPortal(z);
    }
    if (z.HasTriggerHit) HitUnitsInZone(z, in z.TriggerHit);
    z.Hooks?.OnTrigger?.Invoke(this, z);
  }

  private void TickZone(Zone z)
  {
    if (z.HasTickHit) HitUnitsInZone(z, in z.TickHit);
    if (z.HealPerTick > 0f)
    {
      int mark = scratch.Count;
      grid.Query(z.Position, z.Extent, scratch);
      var owner = GetUnit(z.OwnerId);
      for (int i = mark; i < scratch.Count; i++)
      {
        var u = scratch[i];
        if (u.Team == z.Team && u.Targetable && z.Contains(u.Position, u.Radius)) Heal(u, z.HealPerTick, owner, z.AbilityId);
      }
      scratch.Truncate(mark);
    }
    z.Hooks?.OnTick?.Invoke(this, z);
  }

  private void ExpireZone(Zone z)
  {
    if (!z.Alive) return;
    z.Hooks?.OnExpire?.Invoke(this, z);
    z.Alive = false;
  }

  private void HitUnitsInZone(Zone z, in HitSpec hit)
  {
    int mark = scratch.Count;
    grid.Query(z.Position, z.Extent, scratch);
    var owner = GetUnit(z.OwnerId);
    var h = hit;
    h.KnockOrigin = z.Position;
    if ((h.Flags & HitFlags.KnockAlongDir) != 0) h.KnockDir = z.Direction;
    for (int i = mark; i < scratch.Count; i++)
    {
      var u = scratch[i];
      if (u.Team == z.Team || !u.Targetable || !z.Contains(u.Position, u.Radius)) continue;
      ApplyHit(u, in h, owner);
    }
    scratch.Truncate(mark);
  }
}
