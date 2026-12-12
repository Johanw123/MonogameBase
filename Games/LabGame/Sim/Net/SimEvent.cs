using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Kinds of feedback events. Field use per type (unused fields are zero):
/// <list type="bullet">
/// <item>Damage: Source unit, Target unit, Def ability (-1 none), Amount, Sub damage type, Flags Crit/DoT/Absorbed.</item>
/// <item>Heal: Source unit, Target unit, Def ability, Amount.</item>
/// <item>ShieldGained: Source unit, Target unit, Amount.</item>
/// <item>Death: Target unit, Source killer unit (0 none), Def enemy/hero def id, Pos.</item>
/// <item>Cast: Source caster, Target unit (0 none), Def ability, Pos aim point.</item>
/// <item>CastFailed: Source caster, Def ability, Sub <see cref="CastFailReason"/>.</item>
/// <item>ProjectileHit: Source projectile id, Target unit, Def ability, Pos; Flags Absorbed when a frontal guard blocked it.</item>
/// <item>ZoneTriggered: Source zone id, Def ability (-1 none), Pos, Sub zone visual, Amount radius.</item>
/// <item>StatusApplied: Source unit, Target unit, Sub status, Amount duration.</item>
/// <item>Spawned: Target unit, Def enemy def id, Pos.</item>
/// <item>Dash: Source unit, Pos destination.</item>
/// <item>GoldGained: Target player id, Amount.</item>
/// <item>RoomEntered: Def encounter id (-1 none), Amount room number, Sub room kind.</item>
/// <item>RoomCleared: Amount room number.</item>
/// <item>HeroDowned: Target hero unit, Source player id, Flags HasRespawn.</item>
/// <item>HeroRevived: Target hero unit, Source player id.</item>
/// <item>RewardOffered: Target player id, Def offer id, Sub reward type.</item>
/// <item>RewardChosen: Target player id, Def offer id, Sub reward type.</item>
/// <item>DoorChosen: Def door index.</item>
/// <item>WaveSpawned: Amount wave index.</item>
/// <item>BossEnraged: Target unit.</item>
/// <item>RunEnded: Sub 1 victory, 0 defeat.</item>
/// <item>DamageSummary: damage hits not sent one by one this tick, per source and ability: Source unit, Def ability, Amount total damage, Target number of hits, Sub damage type of the first, Flags Crit if any crit, Pos average position.</item>
/// <item>DeathSummary: horde deaths not sent one by one this tick, per killer and enemy kind: Source killer unit (0 none), Def enemy def id, Amount number of deaths, Pos average position.</item>
/// <item>EventsDropped: other events not sent this tick: Sub the <see cref="SimEventType"/>, Amount how many, Pos average position.</item>
/// </list>
/// <para>
/// Per-tick budget (see <see cref="EventBudget"/>): whatever the horde size, a tick carries at
/// most <see cref="EventBudget.EnemyDamageEvents"/> damage events on enemies (the largest hits),
/// <see cref="EventBudget.AllyDamageEvents"/> on heroes and summons (in order), and
/// <see cref="EventBudget.PerTypeEvents"/> each of horde (fodder) deaths, spawns and affix
/// flashes (BossEnraged), of projectile hits, statuses, heals and shields on enemies, and of
/// player zone triggers. The rest is folded into the summary events above (at most
/// <see cref="EventBudget.MaxSummaries"/> of each kind), appended at the end of the tick.
/// Everything else is never dropped: deaths and spawns of non-fodder units, events on heroes and
/// summons other than damage, enemy zone triggers, and every other type.
/// </para>
/// </summary>
public enum SimEventType : byte
{
  Damage,
  Heal,
  ShieldGained,
  Death,
  Cast,
  CastFailed,
  ProjectileHit,
  ZoneTriggered,
  StatusApplied,
  Spawned,
  Dash,
  GoldGained,
  RoomEntered,
  RoomCleared,
  HeroDowned,
  HeroRevived,
  RewardOffered,
  RewardChosen,
  DoorChosen,
  WaveSpawned,
  BossEnraged,
  RunEnded,
  DamageSummary,
  DeathSummary,
  EventsDropped,
}

public enum CastFailReason : byte
{
  OnCooldown,
  NoTarget,
  OutOfRange,
  Disabled,
  Rooted,
}

[Flags]
public enum SimEventFlags : byte
{
  None = 0,
  Crit = 1 << 0,
  DoT = 1 << 1,
  /// <summary>Fully absorbed by a shield.</summary>
  Absorbed = 1 << 2,
  HasRespawn = 1 << 3,
}

/// <summary>One feedback event. A plain struct; see <see cref="SimEventType"/> for field use.</summary>
public struct SimEvent
{
  public SimEventType Type;
  public byte Sub;
  public SimEventFlags Flags;
  public int Tick;
  public int Source;
  public int Target;
  public int Def;
  public float Amount;
  public Vector2 Pos;

  public readonly DamageType DamageType => (DamageType)Sub;
  public readonly bool IsCrit => (Flags & SimEventFlags.Crit) != 0;

  public readonly void Write(ByteWriter w)
  {
    w.Byte((byte)Type);
    w.Byte(Sub);
    w.Byte((byte)Flags);
    w.VarInt(Source);
    w.VarInt(Target);
    w.VarInt(Def);
    w.VarUInt(Quant.CeilAmount(Amount));
    w.Pos(Pos);
  }

  public static SimEvent Read(ref ByteReader r, int tick) => new()
  {
    Type = (SimEventType)r.Byte(),
    Sub = r.Byte(),
    Flags = (SimEventFlags)r.Byte(),
    Tick = tick,
    Source = r.VarInt(),
    Target = r.VarInt(),
    Def = r.VarInt(),
    Amount = r.VarUInt(),
    Pos = r.Pos(),
  };

  /// <summary>Writes one tick's events as a block: tick, count, events.</summary>
  public static void WriteBlock(ByteWriter w, int tick, IReadOnlyList<SimEvent> events, int start = 0)
  {
    w.VarUInt((uint)tick);
    w.VarUInt((uint)(events.Count - start));
    for (int i = start; i < events.Count; i++) events[i].Write(w);
  }

  /// <summary>Reads a block written by <see cref="WriteBlock"/>; returns false for malformed bytes.</summary>
  public static bool ReadBlock(ref ByteReader r, List<SimEvent> into)
  {
    int tick = (int)r.VarUInt();
    int count = r.Count(100_000);
    for (int i = 0; i < count && r.Ok; i++) into.Add(Read(ref r, tick));
    return r.Ok;
  }

  public override readonly string ToString() => $"{Type}[t{Tick}] src {Source} tgt {Target} def {Def} amt {Amount:0.#} sub {Sub}";
}
