using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// One unit model for heroes, enemies, summons and bosses. Units are pooled by the
/// <see cref="World"/>: keep an id, not a reference, across ticks (<see cref="World.GetUnit"/>).
/// </summary>
public sealed class Unit
{
  public const int MaxBurnStacks = 4;

  public int Id { get; internal set; }
  public UnitKind Kind { get; internal set; }
  public Team Team { get; internal set; }
  public UnitRank Rank { get; internal set; }
  public HeroDef? HeroDef { get; internal set; }
  public EnemyDef? EnemyDef { get; internal set; }
  /// <summary>Hero-only state (abilities, input, lives).</summary>
  public HeroRuntime? Hero { get; internal set; }
  /// <summary>Player that controls this hero or owns this summon (-1 none).</summary>
  public int OwnerPlayer { get; internal set; } = -1;
  public int DefId => HeroDef?.Id ?? EnemyDef?.Id ?? -1;

  /// <summary>In the world (not yet removed).</summary>
  public bool Active { get; internal set; }
  /// <summary>Reached zero hp. Enemies are removed at the end of the tick; heroes stay downed.</summary>
  public bool Dead { get; internal set; }
  public bool Targetable => Active && !Dead && SpawnTime <= 0f;

  public Vector2 Position;
  public Vector2 Facing = Vector2.UnitX;
  public float Radius;
  public float Mass = 1f;

  public float Hp;
  public float MaxHp;
  public float Shield;
  internal float ShieldTime;
  public float HpFraction => MaxHp > 0f ? Hp / MaxHp : 0f;

  public float BaseMoveSpeed;
  /// <summary>Multiplies the damage of this unit's abilities (enemy scaling, elite affixes).</summary>
  public float DamageScale = 1f;
  public float CcResist;
  public float Regen;
  public float Lifesteal;
  public EliteAffix Affixes { get; internal set; }
  public bool Enraged { get; internal set; }
  /// <summary>Cooldown multiplier for enemy abilities (hasted, enraged).</summary>
  internal float CooldownScale = 1f;

  internal readonly float[] StatusTime = new float[(int)StatusType.Count];
  internal readonly float[] StatusMag = new float[(int)StatusType.Count];
  internal readonly int[] StatusSource = new int[(int)StatusType.Count];
  internal uint StatusMask;
  internal readonly BurnStack[] Burns = new BurnStack[MaxBurnStacks];
  internal float BurnTickTimer;

  // Casting: wind-up, then the effect, then an optional lock.
  internal SlotStats? CastSlot;
  internal int CastSlotIndex = -1;
  internal float CastTime;
  internal float CastTotal;
  internal Vector2 CastAim;
  internal int CastTargetId;
  internal float LockTime;
  internal float LockTotal;
  internal int LockAbilityId = -1;

  internal Vector2 ForcedVel;
  internal float ForcedTime;
  internal bool ForcedIsDash;

  internal float SpawnTime;
  internal float LifeLeft;
  internal int SummonerId;
  /// <summary>Player summons: damage they deal counts for this ability (the one that summoned them) in events and stats; -1 = their own ability.</summary>
  internal int CreditAbilityId = -1;
  internal bool Moving;

  // Enemy brain state.
  internal int TargetId;
  internal float RetargetTimer;
  internal float[] AbilityCooldowns = new float[8];
  internal bool[] AbilityUsed = new bool[8];
  internal float AiTimer;
  internal Vector2 AiPoint;
  internal int AiState;
  internal float StrafeSign = 1f;
  /// <summary>Another unit this one is bound to (tether partner, objective), 0 = none.</summary>
  internal int AiLink;
  internal float AiTimer2;
  /// <summary>Guarded hits taken in the current strain window (see EnemyTraits.Strain).</summary>
  internal int GuardHits;
  internal float GuardWindow;
  /// <summary>Boss phase (1-based; 0 for everything else). Gates <see cref="EnemyAbilityUse.Phases"/>.</summary>
  internal int Phase;
  // Elite affix state (molten trails).
  internal float AffixTimer;
  internal Vector2 AffixPoint;

  /// <summary>Horde slot of a rank-Fodder enemy (its id is <see cref="SimConst.FodderIdBase"/> + slot), -1 for every other unit.</summary>
  public int FodderSlot { get; internal set; } = -1;
  /// <summary>Takes the lean horde path (no brain, contact attacks, crowd separation).</summary>
  public bool IsFodder => FodderSlot >= 0;
  /// <summary>Spawned by the room's horde stream (counts against its alive cap).</summary>
  internal bool HordeMember;
  /// <summary>Has summoned units at some point (death then kills them; skipped otherwise).</summary>
  internal bool HasSummons;
  /// <summary>Contact-hit token bucket of a unit that fodder attack (see World.ContactSlots).</summary>
  internal float ContactTokens;
  internal int ContactTick = -1;
  /// <summary>Fodder: direction to the neighbours ahead found by last tick's separation (its next step does not walk into them).</summary>
  internal Vector2 CrowdBlock;

  public bool Has(StatusType status) => (StatusMask & (1u << (int)status)) != 0;
  public float StatusMagnitude(StatusType status) => StatusMag[(int)status];
  public float StatusTimeLeft(StatusType status) => StatusTime[(int)status];
  public int StatusSourceId(StatusType status) => StatusSource[(int)status];
  public bool IsStunned => Has(StatusType.Stun);
  public bool IsCasting => CastSlot != null;
  public bool IsLocked => LockTime > 0f;
  public bool IsDisplaced => ForcedTime > 0f;
  public bool IsHero => Kind == UnitKind.Hero;
  public bool IsBossOrCaptain => Rank is UnitRank.Boss or UnitRank.Captain;

  public StatusFlags StatusFlags
  {
    get
    {
      var flags = (StatusFlags)StatusMask;
      if (Shield > 0f) flags |= StatusFlags.Shielded;
      if (Enraged) flags |= StatusFlags.Enraged;
      if (Affixes != EliteAffix.None) flags |= StatusFlags.Elite;
      return flags;
    }
  }

  public UnitAction Action
  {
    get
    {
      if (SpawnTime > 0f) return UnitAction.Spawning;
      if (Dead) return UnitAction.Downed;
      if (Has(StatusType.Stun)) return UnitAction.Stunned;
      if (ForcedTime > 0f && ForcedIsDash) return UnitAction.Dashing;
      if (CastSlot != null) return UnitAction.WindUp;
      if (LockTime > 0f) return UnitAction.Casting;
      return Moving ? UnitAction.Moving : UnitAction.Idle;
    }
  }

  /// <summary>Ability shown by the current action (wind-up or lock), -1 for none.</summary>
  public int ActionAbilityId => CastSlot != null ? CastSlot.Def.Id : LockTime > 0f ? LockAbilityId : -1;

  /// <summary>0..1 progress of the current wind-up or lock.</summary>
  public float ActionProgress =>
    CastSlot != null ? (CastTotal > 0f ? 1f - CastTime / CastTotal : 1f)
    : LockTime > 0f ? (LockTotal > 0f ? 1f - LockTime / LockTotal : 1f) : 0f;

  internal void Reset()
  {
    Id = 0;
    Kind = UnitKind.Enemy;
    Team = Team.Enemies;
    Rank = UnitRank.Trash;
    HeroDef = null;
    EnemyDef = null;
    Hero = null;
    OwnerPlayer = -1;
    Active = false;
    Dead = false;
    Position = Vector2.Zero;
    Facing = Vector2.UnitX;
    Radius = 30f;
    Mass = 1f;
    Hp = MaxHp = 1f;
    Shield = ShieldTime = 0f;
    BaseMoveSpeed = 0f;
    DamageScale = 1f;
    CcResist = 0f;
    Regen = 0f;
    Lifesteal = 0f;
    Affixes = EliteAffix.None;
    Enraged = false;
    CooldownScale = 1f;
    ClearStatuses();
    ClearCast();
    LockTime = LockTotal = 0f;
    LockAbilityId = -1;
    ForcedVel = Vector2.Zero;
    ForcedTime = 0f;
    ForcedIsDash = false;
    SpawnTime = 0f;
    LifeLeft = 0f;
    SummonerId = 0;
    CreditAbilityId = -1;
    Moving = false;
    TargetId = 0;
    RetargetTimer = 0f;
    Array.Clear(AbilityCooldowns);
    Array.Clear(AbilityUsed);
    AiTimer = 0f;
    AiPoint = Vector2.Zero;
    AiState = 0;
    StrafeSign = 1f;
    AiLink = 0;
    AiTimer2 = 0f;
    GuardHits = 0;
    GuardWindow = 0f;
    Phase = 0;
    AffixTimer = 0f;
    AffixPoint = Vector2.Zero;
    FodderSlot = -1;
    HordeMember = false;
    HasSummons = false;
    ContactTokens = 0f;
    ContactTick = -1;
    CrowdBlock = Vector2.Zero;
  }

  internal void ClearStatuses()
  {
    Array.Clear(StatusTime);
    Array.Clear(StatusMag);
    Array.Clear(StatusSource);
    StatusMask = 0;
    Array.Clear(Burns);
    BurnTickTimer = 0f;
  }

  internal void ClearCast()
  {
    CastSlot = null;
    CastSlotIndex = -1;
    CastTime = CastTotal = 0f;
    CastAim = Vector2.Zero;
    CastTargetId = 0;
  }

  internal void EnsureAbilityCapacity(int count)
  {
    if (AbilityCooldowns.Length >= count) return;
    AbilityCooldowns = new float[count];
    AbilityUsed = new bool[count];
  }

  public override string ToString() => $"Unit#{Id}({HeroDef?.Key ?? EnemyDef?.Key}, {Team}, hp {Hp:0}/{MaxHp:0})";
}

internal struct BurnStack
{
  public float Dps;
  public float Time;
  public int SourceId;
  public int SourcePlayer;
  public int AbilityId;
}

/// <summary>Hero-only runtime: computed slots, cooldowns, input and relic state.</summary>
public sealed class HeroRuntime
{
  public int PlayerId { get; internal set; }
  public HeroDef Def { get; internal set; } = null!;
  /// <summary>Computed per-slot numbers (cooldown, values, stat bundle) for the current build.</summary>
  public readonly SlotStats[] Slots = new SlotStats[SimConst.AbilitySlots];
  public readonly float[] Cooldowns = new float[SimConst.AbilitySlots];
  public readonly float[] CooldownTotals = new float[SimConst.AbilitySlots];
  public readonly StatBlock Stats = new();
  public readonly List<RelicState> Relics = new();
  public PlayerInput Input;
  public HeroLife Life = HeroLife.Alive;
  public float RespawnTimer;

  internal bool HasQueued;
  internal int QueuedSlot;
  internal Vector2 QueuedAim;
  internal int QueuedTarget;
  internal float QueuedAge;

  /// <summary>Move speed including slows and hastes, as used by <see cref="HeroMotion"/>.</summary>
  public float CurrentMoveSpeed { get; internal set; }

  /// <summary>
  /// Fraction of move speed lost to wading through fodder (0 to <see cref="World.CrowdSlowCap"/>),
  /// from the fodder within biting reach of the hero at the end of the previous tick. Already folded into
  /// <see cref="CurrentMoveSpeed"/>.
  /// </summary>
  public float CrowdSlow { get; internal set; }
  /// <summary>Fodder enemies within biting reach of the hero at the end of the last tick.</summary>
  public int CrowdCount { get; internal set; }

  /// <summary>Rate limits for this hero's per-hit and per-kill effects, by <see cref="HeroBudget"/>.</summary>
  public readonly RateBudget[] Budgets = new RateBudget[(int)HeroBudget.Count];
  /// <summary>World time each slot last queued a recast on kill (one per cast at most).</summary>
  internal readonly float[] RecastQueuedAt = NeverTimes();

  private static float[] NeverTimes()
  {
    var times = new float[SimConst.AbilitySlots];
    Array.Fill(times, -1e9f);
    return times;
  }
}

/// <summary>
/// The computed numbers of one ability for one build: stat bundle, final named values,
/// cooldown and range. The sim and the UI compute it with the same code (<see cref="BuildCalc"/>).
/// </summary>
public sealed class SlotStats
{
  public AbilityDef Def = null!;
  public CastStats Cast = CastStats.Default;
  /// <summary>Final named values, indexed like <see cref="AbilityDef.Values"/>.</summary>
  public float[] Values = Array.Empty<float>();
  public float Cooldown;
  public float Range;
  public float WindUp;
  public LegendaryDef? Legendary;

  public float V(int index) => (uint)index < (uint)Values.Length ? Values[index] : 0f;

  /// <summary>
  /// Computes final values. <paramref name="shards"/> holds the minor-upgrade bonus per value
  /// (a fraction, or whole extra units for Count values); <paramref name="cooldownShard"/> is a
  /// fraction of cooldown removed.
  /// </summary>
  public static SlotStats Compute(AbilityDef def, in CastStats cast, ReadOnlySpan<float> shards, float cooldownShard, LegendaryDef? legendary, SlotStats? into = null)
  {
    var s = into ?? new SlotStats();
    s.Def = def;
    s.Cast = cast;
    s.Legendary = legendary;
    if (s.Values.Length != def.Values.Count) s.Values = new float[def.Values.Count];
    for (int i = 0; i < def.Values.Count; i++)
    {
      var v = def.Values[i];
      float bonus = i < shards.Length ? shards[i] : 0f;
      float m = 1f + bonus;
      s.Values[i] = v.Kind switch
      {
        ValueKind.Damage => v.Base * m * cast.DamageMult,
        ValueKind.Heal => v.Base * m * cast.HealMult,
        ValueKind.Area => v.Base * m * cast.AreaMult,
        ValueKind.Duration => v.Base * m * cast.DurationMult,
        ValueKind.Count => MathF.Round(v.Base + bonus),
        ValueKind.Range => v.Base * m * cast.RangeMult,
        _ => v.Base * m,
      };
    }
    float rate = def.IsBasicAttack ? MathF.Max(0.1f, cast.AttackSpeedMult) : 1f;
    s.Cooldown = MathF.Max(0f, def.Cooldown * (1f - Math.Clamp(cooldownShard, 0f, 0.8f)) * cast.CooldownMult / rate);
    s.WindUp = def.WindUp / rate;
    s.Range = def.Range * cast.RangeMult;
    return s;
  }

  private static readonly Dictionary<AbilityDef, SlotStats> defaults = new();

  /// <summary>Stats of an ability with no build modifiers (enemies, summons).</summary>
  public static SlotStats Default(AbilityDef def)
  {
    if (!defaults.TryGetValue(def, out var s))
    {
      s = Compute(def, CastStats.Default, ReadOnlySpan<float>.Empty, 0f, null);
      defaults[def] = s;
    }
    return s;
  }
}
