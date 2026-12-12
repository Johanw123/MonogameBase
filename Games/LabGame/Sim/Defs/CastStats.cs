using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// The per-cast stat bundle. Every ability behaviour reads it through the toolbox primitives
/// (<see cref="CastContext"/>), and support gems, relics and legendaries only edit it. That is
/// what makes gems combinatorial: a gem never special-cases an ability.
/// </summary>
public struct CastStats
{
  /// <summary>Multiplies every damage value (hero attack damage or ability power times gems).</summary>
  public float DamageMult;
  /// <summary>Multiplies healing and shielding values (hero ability power).</summary>
  public float HealMult;
  /// <summary>Flat damage added to every damaging hit.</summary>
  public float AddedDamage;
  public DamageType AddedDamageType;
  public float CritChance;
  public float CritMult;

  public int ExtraProjectiles;
  /// <summary>Total fan angle in degrees for multiple projectiles (0 = default for the count).</summary>
  public float SpreadDeg;
  public float ProjectileSpeedMult;
  public int Pierce;
  public int Chain;
  public int Fork;
  /// <summary>Turn rate in radians per second towards the nearest hostile (0 = straight).</summary>
  public float Homing;

  /// <summary>Radius multiplier for areas and zones.</summary>
  public float AreaMult;
  public float DurationMult;
  public float RangeMult;
  public float CooldownMult;
  /// <summary>Extra repeats of the whole cast (echo).</summary>
  public int Repeats;
  public float RepeatDamageMult;

  public float BurnChance;
  /// <summary>Burn damage per second as a fraction of the hit's damage.</summary>
  public float BurnDpsFraction;
  public float BurnDuration;
  public float ChillChance;
  public float ChillSlow;
  public float ChillDuration;
  public float ShockChance;
  /// <summary>Increased damage taken by a shocked target.</summary>
  public float ShockAmp;
  public float ShockDuration;

  public float Lifesteal;
  /// <summary>Extra knockback distance on every hit.</summary>
  public float Knockback;
  /// <summary>Killed enemies explode for this fraction of their max hp as fire damage (0 = off).</summary>
  public float ExplodeOnKill;
  public float ExplodeRadius;

  /// <summary>Multiplies the attack rate of basic attacks (base 1).</summary>
  public float AttackSpeedMult;

  /// <summary>Extra units for summon abilities (added to the ability's own count).</summary>
  public int ExtraSummons;
  /// <summary>How often periodic effects act: zone ticks, totem shots, barrages (base 1; 1.25 = 25% more often).</summary>
  public float TickRateMult;
  /// <summary>Chance that a kill by this ability recasts it at the fallen enemy. Recasts never recast.</summary>
  public float RecastOnKill;
  /// <summary>Damage multiplier of those recasts.</summary>
  public float RecastDamageMult;
  /// <summary>More damage per elemental status (burn, chill, shock) on the target.</summary>
  public float StatusBonus;
  /// <summary>Less damage against targets with none of those statuses.</summary>
  public float NoStatusPenalty;
  /// <summary>After the cast, the caster and allies within <see cref="World.HasteOnCastRadius"/> gain this much haste.</summary>
  public float HasteOnCast;
  public float HasteOnCastDuration;

  public static CastStats Default => new()
  {
    DamageMult = 1f,
    HealMult = 1f,
    CritMult = 1.5f,
    ProjectileSpeedMult = 1f,
    AreaMult = 1f,
    DurationMult = 1f,
    RangeMult = 1f,
    CooldownMult = 1f,
    RepeatDamageMult = 1f,
    BurnDuration = 3f,
    ChillDuration = 2f,
    ChillSlow = 0.2f,
    ShockDuration = 3f,
    ShockAmp = 0.15f,
    ExplodeRadius = 200f,
    AttackSpeedMult = 1f,
    TickRateMult = 1f,
    RecastDamageMult = 1f,
  };

  /// <summary>Adds a status chance and keeps the strongest magnitude (shared by gems and relics).</summary>
  public void AddBurn(float chance, float dpsFraction)
  {
    BurnChance = MathF.Min(1f, BurnChance + chance);
    BurnDpsFraction = MathF.Max(BurnDpsFraction, dpsFraction);
  }

  public void AddChill(float chance, float slow)
  {
    ChillChance = MathF.Min(1f, ChillChance + chance);
    ChillSlow = MathF.Max(ChillSlow, slow);
  }

  public void AddShock(float chance, float amp)
  {
    ShockChance = MathF.Min(1f, ShockChance + chance);
    ShockAmp = MathF.Max(ShockAmp, amp);
  }
}

[Flags]
public enum HitFlags : byte
{
  None = 0,
  /// <summary>From an Attack-tagged ability.</summary>
  Attack = 1 << 0,
  /// <summary>Damage over time tick: no crit, no on-hit effects, no lifesteal.</summary>
  DoT = 1 << 1,
  NoCrit = 1 << 2,
  /// <summary>Kills from this hit never trigger explode-on-kill (stops chain reactions).</summary>
  NoOnKill = 1 << 3,
  NoLifesteal = 1 << 4,
  /// <summary>Knockback pushes along <see cref="HitSpec.KnockDir"/> instead of away from the origin.</summary>
  KnockAlongDir = 1 << 5,
  /// <summary>Pull towards the knock origin instead of pushing away.</summary>
  Pull = 1 << 6,
}

/// <summary>One application of damage and effects to one unit, built from a cast's <see cref="CastStats"/>.</summary>
public struct HitSpec
{
  public float Damage;
  public DamageType Type;
  public float CritChance;
  public float CritMult;
  public float AddedDamage;
  public DamageType AddedDamageType;

  public float BurnChance, BurnDpsFraction, BurnDuration;
  public float ChillChance, ChillSlow, ChillDuration;
  public float ShockChance, ShockAmp, ShockDuration;

  public float StunDuration;
  public float RootDuration;
  public float SlowAmount, SlowDuration;
  public float Knockback;
  public Vector2 KnockOrigin;
  public Vector2 KnockDir;

  public float Lifesteal;
  public float ExplodeOnKill, ExplodeRadius;
  /// <summary>See <see cref="CastStats.RecastOnKill"/>.</summary>
  public float RecastOnKill, RecastDamageMult;
  /// <summary>See <see cref="CastStats.StatusBonus"/>.</summary>
  public float StatusBonus, NoStatusPenalty;

  public HitFlags Flags;
  public int AbilityId;
  public int SourceId;
  /// <summary>Player credited for the damage (-1 for enemies and hazards).</summary>
  public int SourcePlayer;
  public Team SourceTeam;

  public static HitSpec FromStats(in CastStats s, float damage, DamageType type, int abilityId, int sourceId, Team team, HitFlags flags)
  {
    return new HitSpec
    {
      Damage = damage,
      Type = type,
      CritChance = s.CritChance,
      CritMult = s.CritMult,
      AddedDamage = s.AddedDamage,
      AddedDamageType = s.AddedDamageType,
      BurnChance = s.BurnChance,
      BurnDpsFraction = s.BurnDpsFraction,
      BurnDuration = s.BurnDuration * s.DurationMult,
      ChillChance = s.ChillChance,
      ChillSlow = s.ChillSlow,
      ChillDuration = s.ChillDuration * s.DurationMult,
      ShockChance = s.ShockChance,
      ShockAmp = s.ShockAmp,
      ShockDuration = s.ShockDuration * s.DurationMult,
      Knockback = s.Knockback,
      Lifesteal = s.Lifesteal,
      ExplodeOnKill = s.ExplodeOnKill,
      ExplodeRadius = s.ExplodeRadius * s.AreaMult,
      RecastOnKill = s.RecastOnKill,
      RecastDamageMult = s.RecastDamageMult,
      StatusBonus = s.StatusBonus,
      NoStatusPenalty = s.NoStatusPenalty,
      Flags = flags,
      AbilityId = abilityId,
      SourceId = sourceId,
      SourcePlayer = -1,
      SourceTeam = team,
    };
  }

  public HitSpec WithStun(float seconds) { var h = this; h.StunDuration = MathF.Max(h.StunDuration, seconds); return h; }
  public HitSpec WithRoot(float seconds) { var h = this; h.RootDuration = MathF.Max(h.RootDuration, seconds); return h; }
  public HitSpec WithSlow(float amount, float seconds) { var h = this; h.SlowAmount = MathF.Max(h.SlowAmount, amount); h.SlowDuration = MathF.Max(h.SlowDuration, seconds); return h; }
  public HitSpec WithDamage(float damage) { var h = this; h.Damage = damage; return h; }

  /// <summary>Knock away from <paramref name="origin"/> by <paramref name="distance"/> (added to the stats' knockback).</summary>
  public HitSpec WithKnockback(float distance, Vector2 origin)
  {
    var h = this;
    h.Knockback += distance;
    h.KnockOrigin = origin;
    h.Flags &= ~(HitFlags.KnockAlongDir | HitFlags.Pull);
    return h;
  }

  /// <summary>Knock along a fixed direction (charges, line attacks).</summary>
  public HitSpec WithKnockDir(float distance, Vector2 dir)
  {
    var h = this;
    h.Knockback += distance;
    h.KnockDir = dir;
    h.Flags |= HitFlags.KnockAlongDir;
    return h;
  }

  /// <summary>Pull towards <paramref name="origin"/> by up to <paramref name="distance"/>.</summary>
  public HitSpec WithPull(float distance, Vector2 origin)
  {
    var h = this;
    h.Knockback = distance;
    h.KnockOrigin = origin;
    h.Flags |= HitFlags.Pull;
    return h;
  }

  public HitSpec WithFlags(HitFlags add) { var h = this; h.Flags |= add; return h; }
}
