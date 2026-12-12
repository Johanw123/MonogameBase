using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Options for <see cref="CastContext.Dash"/>.</summary>
public struct DashSpec
{
  /// <summary>Hit each hostile touched along the way once.</summary>
  public bool HasHit;
  public HitSpec Hit;
  /// <summary>Extra reach beyond the caster's radius for touch hits.</summary>
  public float HitReach;
  public bool Invulnerable;
  /// <summary>Every tick while dashing (trails).</summary>
  public Action<Effect>? OnTick;
  /// <summary>When the dash ends (arrival or blocked).</summary>
  public Action<Effect>? OnEnd;
}

/// <summary>
/// Everything an ability behaviour sees while it runs, plus the toolbox of primitives it is
/// written against. Primitives read the computed stat bundle (<see cref="Stats"/>), which is
/// how support gems change any ability whose tags they fit.
/// </summary>
public class CastContext
{
  public World World { get; internal set; } = null!;
  /// <summary>The caster. For effects that outlive it, check <see cref="CasterAlive"/>.</summary>
  public Unit Caster { get; internal set; } = null!;
  public int CasterId { get; internal set; }
  public Team Team { get; internal set; }
  public int CasterPlayer { get; internal set; } = -1;
  public SlotStats Slot { get; internal set; } = null!;
  /// <summary>Ability slot 0-5 for heroes, -1 otherwise.</summary>
  public int SlotIndex { get; internal set; } = -1;
  /// <summary>Copy of the slot's bundle for this cast; behaviours may adjust it.</summary>
  public CastStats Stats;
  public Vector2 Origin;
  public Vector2 Aim;
  public Vector2 Dir;
  public int TargetId;
  /// <summary>0 for the cast, 1.. for echo repeats.</summary>
  public int RepeatIndex;
  /// <summary>Multiplies every damage value (enemy scaling, echo, empowered attacks).</summary>
  public float DamageScale = 1f;
  /// <summary>Basic attack consumed an <see cref="StatusType.Empower"/> buff.</summary>
  public bool Empowered;

  public AbilityDef Ability => Slot.Def;
  public Rng Rng => World.Rng;
  public bool CasterAlive => Caster.Active && Caster.Id == CasterId && !Caster.Dead;
  public Unit? Target => World.GetUnit(TargetId);
  public bool Has(LegendaryDef? legendary) => legendary != null && Slot.Legendary == legendary;

  internal void CopyFrom(CastContext o)
  {
    World = o.World;
    Caster = o.Caster;
    CasterId = o.CasterId;
    Team = o.Team;
    CasterPlayer = o.CasterPlayer;
    Slot = o.Slot;
    SlotIndex = o.SlotIndex;
    Stats = o.Stats;
    Origin = o.Origin;
    Aim = o.Aim;
    Dir = o.Dir;
    TargetId = o.TargetId;
    RepeatIndex = o.RepeatIndex;
    DamageScale = o.DamageScale;
    Empowered = o.Empowered;
  }

  // ---- Named values ----

  /// <summary>Final value (shards and bundle already applied).</summary>
  public float V(int index) => Slot.V(index);
  /// <summary>Final damage value times this cast's damage scale.</summary>
  public float Damage(int index) => Slot.V(index) * DamageScale;
  public int Count(int index) => Math.Max(0, (int)MathF.Round(Slot.V(index)));
  public float Range => Slot.Range;

  /// <summary>A count value plus the bundle's extra summons (at least 1).</summary>
  public int SummonCount(int index) => Math.Max(1, Count(index) + Stats.ExtraSummons);

  /// <summary>Seconds between periodic actions (zone ticks, totem shots, barrage shots) after the bundle's tick rate.</summary>
  public float TickEvery(float seconds) => seconds / MathF.Max(0.1f, Stats.TickRateMult);

  // ---- Hits ----

  /// <summary>A hit of this ability's damage type carrying the bundle's on-hit effects.</summary>
  public HitSpec MakeHit(float damage) => MakeHit(damage, Ability.DamageType);

  public HitSpec MakeHit(float damage, DamageType type)
  {
    var flags = (Ability.Tags & AbilityTags.Attack) != 0 ? HitFlags.Attack : HitFlags.None;
    var h = HitSpec.FromStats(in Stats, damage, type, Ability.Id, CasterId, Team, flags);
    h.SourcePlayer = CasterPlayer;
    h.AddedDamage *= DamageScale;
    h.KnockOrigin = Origin;
    h.KnockDir = Dir;
    return h;
  }

  public float ApplyHit(Unit target, in HitSpec hit) => World.ApplyHit(target, in hit, CasterAlive ? Caster : null);

  // ---- Projectiles ----

  /// <summary>
  /// A projectile spec from the bundle: pierce, chain, fork and homing are added to the given
  /// base values; <paramref name="speed"/> is scaled by projectile speed. Damage and range are final.
  /// </summary>
  public ProjectileSpec MakeProjectile(float damage, float speed, float range, float radius, ProjectileVisual visual, int basePierce = 0)
  {
    return new ProjectileSpec
    {
      Speed = speed * Stats.ProjectileSpeedMult,
      Range = range,
      Radius = radius,
      Count = 1,
      Hit = MakeHit(damage),
      Visual = visual,
      Pierce = basePierce + Stats.Pierce,
      Chain = Stats.Chain,
      Fork = Stats.Fork,
      Homing = Stats.Homing,
      Slot = Slot,
    };
  }

  /// <summary>
  /// Fires <c>spec.Count + ExtraProjectiles</c> projectiles fanned around <paramref name="dir"/>.
  /// Returns how many were fired.
  /// </summary>
  public int FireProjectiles(in ProjectileSpec spec, Vector2 origin, Vector2 dir)
  {
    int count = Math.Max(1, spec.Count + Stats.ExtraProjectiles);
    dir = MathX.SafeNormalize(dir, Caster.Facing);
    if (count == 1)
    {
      World.SpawnProjectile(in spec, origin, dir);
      return 1;
    }
    float spread = MathF.Max(spec.SpreadDeg, Stats.SpreadDeg);
    if (spread <= 0f) spread = MathF.Min(70f, 10f * (count - 1));
    float step = spread / (count - 1) * MathX.Deg2Rad;
    float start = -spread * 0.5f * MathX.Deg2Rad;
    for (int i = 0; i < count; i++) World.SpawnProjectile(in spec, origin, MathX.Rotate(dir, start + step * i));
    return count;
  }

  // ---- Instant areas ----

  public int DamageCircle(Vector2 center, float radius, in HitSpec hit) =>
    World.HitShape(ZoneShape.Circle, center, Vector2.UnitX, radius, 0f, 0f, 0f, 0f, in hit, CasterAlive ? Caster : null, null);

  public int DamageCone(Vector2 center, Vector2 dir, float radius, float halfAngleDeg, in HitSpec hit) =>
    World.HitShape(ZoneShape.Cone, center, dir, radius, 0f, 0f, 0f, halfAngleDeg * MathX.Deg2Rad, in hit, CasterAlive ? Caster : null, null);

  public int DamageLine(Vector2 start, Vector2 dir, float length, float width, in HitSpec hit) =>
    World.HitShape(ZoneShape.Line, start, dir, 0f, 0f, length, width, 0f, in hit, CasterAlive ? Caster : null, null);

  /// <summary>Hostile units inside a circle, appended to <paramref name="into"/>.</summary>
  public void FindHostiles(Vector2 center, float radius, List<Unit> into) => World.FindUnits(center, radius, Team, hostile: true, into);

  public Unit? NearestHostile(Vector2 point, float range) => World.NearestUnit(point, range, Team, hostile: true, 0);

  // ---- Zones ----

  /// <summary>A zone owned by this cast. Set the hits, tick interval, shape details as needed, then <see cref="SpawnZone"/>.</summary>
  public ZoneSpec MakeZone(ZoneShape shape, Vector2 position, float radius, float delay, float duration, ZoneVisual visual)
  {
    return new ZoneSpec
    {
      Shape = shape,
      Visual = visual,
      Position = position,
      Direction = Dir,
      Radius = radius,
      Delay = delay,
      Duration = duration,
      TickInterval = TickEvery(0.5f),
      Team = Team,
      OwnerId = CasterId,
      OwnerPlayer = CasterPlayer,
      AbilityId = Ability.Id,
      Slot = Slot,
      Telegraph = Team == Team.Enemies && delay > 0f,
      Interruptible = Team == Team.Enemies && delay > 0f && Caster.Rank is UnitRank.Trash or UnitRank.Captain,
    };
  }

  public Zone SpawnZone(in ZoneSpec spec) => World.SpawnZone(in spec);

  // ---- Support ----

  public void ApplyStatus(Unit target, StatusType status, float duration, float magnitude = 1f) =>
    World.ApplyStatus(target, status, duration, magnitude, CasterId);

  public void Heal(Unit target, float amount) => World.Heal(target, amount, CasterAlive ? Caster : null, Ability.Id);

  public void GiveShield(Unit target, float amount, float duration) => World.GiveShield(target, amount, duration, CasterId);

  /// <summary>Summons a unit on the caster's team. The summon's brain is the def's brain.</summary>
  public Unit Summon(EnemyDef def, Vector2 position, float lifetime) =>
    World.SpawnSummon(def, position, Team, CasterId, CasterPlayer, lifetime, DamageScale);

  // ---- Movement ----

  /// <summary>Moves the caster along <paramref name="dir"/>; stops at walls. Hits and callbacks per <paramref name="spec"/>.</summary>
  public Effect Dash(Vector2 dir, float distance, float speed, in DashSpec spec) => World.StartDash(this, dir, distance, speed, in spec);

  /// <summary>Moves the caster instantly (pushed out of obstacles).</summary>
  public void Teleport(Vector2 position) => World.Teleport(Caster, position);

  // ---- Ongoing ----

  /// <summary>
  /// Runs <paramref name="onTick"/> every <paramref name="interval"/> seconds (0 = every tick)
  /// for <paramref name="duration"/> seconds, with a copy of this context.
  /// The effect ends early when the caster dies unless <see cref="Effect.SurvivesCaster"/> is set.
  /// </summary>
  public Effect StartEffect(float duration, float interval, Action<Effect>? onTick, Action<Effect>? onEnd = null) =>
    World.StartEffect(this, duration, interval, onTick, onEnd);
}

/// <summary>An ongoing piece of an ability (dashes, barrages, delayed repeats) with scratch fields.</summary>
public sealed class Effect : CastContext
{
  public int Id { get; internal set; }
  public bool Alive { get; internal set; }
  public float TimeLeft;
  public float Interval;
  internal float Timer;
  public int TickCount;
  public bool SurvivesCaster;
  public Action<Effect>? OnTick;
  public Action<Effect>? OnEnd;
  /// <summary>Units already hit by this effect (dash touches and similar).</summary>
  public readonly List<int> HitIds = new(512);
  public int IntA, IntB;
  public float FloatA, FloatB;
  public Vector2 VecA;
  internal bool IsDash;
  internal DashSpec DashData;

  /// <summary>Ends the effect after this tick (runs <see cref="OnEnd"/>).</summary>
  public void End() => TimeLeft = 0f;
}
