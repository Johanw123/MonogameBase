using System;
using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>Whom an enemy ability is aimed at.</summary>
public enum EnemyAim : byte
{
  /// <summary>The current target's position.</summary>
  Target,
  /// <summary>The caster's own position (novas, summons).</summary>
  Self,
  /// <summary>The most wounded ally within range (healers).</summary>
  LowestAlly,
  /// <summary>A random hostile within range.</summary>
  RandomHostile,
}

/// <summary>When and how an enemy brain uses one of its abilities.</summary>
public sealed class EnemyAbilityUse
{
  public AbilityDef Ability = null!;
  public float Cooldown = 4f;
  /// <summary>First use is delayed by a random time in [min, max] after the enemy becomes active.</summary>
  public float InitialDelayMin = 0.5f;
  public float InitialDelayMax = 2.5f;
  /// <summary>Distance from the caster's edge to the target's edge that allows the use.</summary>
  public float MinRange;
  public float MaxRange = 150f;
  public EnemyAim Aim = EnemyAim.Target;
  /// <summary>Only usable while the caster's hp fraction is below this.</summary>
  public float HpBelow = 2f;
  /// <summary>Usable once per unit (phase triggers).</summary>
  public bool Once;
  public bool RequiresLineOfSight = true;
  /// <summary>Only usable while the caster's hp fraction is at least this (patterns that stop in later phases).</summary>
  public float HpAtLeast;
  /// <summary>Bit per boss phase (bit 1 = phase 1...) in which the use is allowed; 0 = every phase.</summary>
  public byte Phases;
}

public sealed class EnemyDef : Def
{
  public string Description = "";
  public UnitRank Rank = UnitRank.Trash;
  public float Radius = 32f;
  public float MaxHp = 100f;
  public float MoveSpeed = 220f;
  /// <summary>Knockback taken is divided by this. Bosses use a very large mass.</summary>
  public float Mass = 1f;
  /// <summary>Fraction removed from stun, root, slow and taunt durations.</summary>
  public float CcResist;
  public uint Color = 0xFFFFFFFF;
  public ShapeHint Shape = ShapeHint.Circle;
  public EnemyBrain Brain = StandardBrain.Chaser;
  /// <summary>In priority order; the brain uses the first one that is ready and in range.</summary>
  public readonly List<EnemyAbilityUse> Abilities = new();
  /// <summary>Seconds a summon lasts (0 = until killed).</summary>
  public float Lifetime;
  /// <summary>Dies when its summoner dies.</summary>
  public bool DieWithSummoner = true;
  /// <summary>Must die for the room to clear.</summary>
  public bool CountsForClear = true;
  /// <summary>Seconds between appearing and becoming active (invulnerable meanwhile).</summary>
  public float SpawnSeconds = 0.7f;
  /// <summary>Enrages below this hp fraction (0 = never): faster, and abilities can check <see cref="Unit.Enraged"/>.</summary>
  public float EnrageBelowHp;
  /// <summary>Distance at which the enemy notices heroes; beyond it, it holds position.</summary>
  public float AggroRange = 4000f;
  /// <summary>
  /// Frontal guard (0 = none): projectiles arriving within this half angle (degrees) of the
  /// unit's facing are blocked outright, and other hits from in front lose <see cref="GuardReduction"/>.
  /// Hits from the sides, from behind or centred on the unit go through.
  /// </summary>
  public float GuardHalfAngleDeg;
  public float GuardReduction = 0.75f;
  /// <summary>Guarded hits within a few seconds that make the guard buckle (0 = never): the unit is staggered for <see cref="GuardBreakStun"/> seconds with its guard down.</summary>
  public int GuardBreakHits;
  public float GuardBreakStun = 1.8f;
  /// <summary>Runs when the enemy is killed (not for quiet removals such as room clears): splitting, death throes.</summary>
  public Action<World, Unit>? OnDeath;

  // ---- Horde enemies (Rank = Fodder) ----
  // Fodder have no brain and no abilities: they walk the shared horde field towards the nearest
  // hero or summon and hurt what they touch. Radius must be within SimConst.Min/MaxFodderRadius
  // and Mass below 4 (they never shove heroes); checked at registration.

  /// <summary>Damage of one touch (no telegraph), times the room's enemy damage scaling.</summary>
  public float ContactDamage = 6f;
  /// <summary>Seconds between touches of one fodder enemy (at least 0.5).</summary>
  public float ContactCooldown = 1f;
  /// <summary>Gap between the two edges at which a touch lands.</summary>
  public float ContactReach = 8f;
  public DamageType ContactDamageType = DamageType.Physical;

  /// <summary>Direct hits of <see cref="ResistType"/> lose this fraction (0 = no resistance). Burns still hurt in full.</summary>
  public float Resist;
  public DamageType ResistType;

  public EnemyDef(string key, string name) : base(key, name) { }

  public EnemyAbilityUse Use(AbilityDef ability, float cooldown, float maxRange, EnemyAim aim = EnemyAim.Target)
  {
    var use = new EnemyAbilityUse { Ability = ability, Cooldown = cooldown, MaxRange = maxRange, Aim = aim };
    Abilities.Add(use);
    return use;
  }
}
