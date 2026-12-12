using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace LabGame.Sim;

public struct UnitState
{
  public int Id;
  /// <summary>Hero def id for heroes, enemy def id otherwise (see <see cref="Kind"/>).</summary>
  public int DefId;
  public UnitKind Kind;
  public Team Team;
  public UnitRank Rank;
  public Vector2 Position;
  /// <summary>Facing angle in radians.</summary>
  public float Facing;
  public float Hp;
  public float MaxHp;
  public float Shield;
  public float Radius;
  public StatusFlags Statuses;
  public UnitAction Action;
  /// <summary>Ability being wound up or held (-1 none), for animation.</summary>
  public int ActionAbilityId;
  /// <summary>0..1 progress of the wind-up or hold.</summary>
  public float ActionProgress;
  public EliteAffix Affixes;
  /// <summary>Controlling or owning player (-1 none).</summary>
  public int OwnerPlayer;

  public readonly Vector2 FacingVector => MathX.FromAngle(Facing);
  public readonly bool Has(StatusFlags flag) => (Statuses & flag) != 0;
}

public struct ProjectileState
{
  public int Id;
  public Vector2 Position;
  public float Angle;
  public ProjectileVisual Visual;
  public Team Team;
  public int AbilityId;
  public float Radius;
}

/// <summary>A ground area. While <see cref="TimeToTrigger"/> &gt; 0 it is a warning (if <see cref="Telegraph"/>), then it lingers for <see cref="DurationLeft"/>.</summary>
public struct ZoneState
{
  public int Id;
  public ZoneShape Shape;
  public ZoneVisual Visual;
  public Team Team;
  /// <summary>Dangerous warning: dodge it.</summary>
  public bool Telegraph;
  /// <summary>Armed trap waiting for an enemy to step in.</summary>
  public bool Trap;
  public Vector2 Position;
  public float Angle;
  public float Radius;
  public float InnerRadius;
  public float Length;
  public float Width;
  public float HalfAngle;
  public float TimeToTrigger;
  public float TotalDelay;
  public float DurationLeft;
  public int AbilityId;

  public readonly Vector2 Direction => MathX.FromAngle(Angle);
  public readonly bool Contains(Vector2 point, float pointRadius) =>
    ZoneGeometry.Contains(Shape, Position, Direction, Radius, InnerRadius, Length, Width, HalfAngle, point, pointRadius);
}

/// <summary>Six floats, one per ability slot.</summary>
[InlineArray(SimConst.AbilitySlots)]
public struct SlotFloats
{
  private float element;
}

public struct HeroState
{
  public int PlayerId;
  public int UnitId;
  public HeroLife Life;
  public float RespawnTime;
  /// <summary>Current move speed (0 while stunned, rooted or dashing) for <see cref="HeroMotion"/> prediction.</summary>
  public float MoveSpeed;
  public SlotFloats Cooldowns;
  public SlotFloats CooldownTotals;
}

/// <summary>
/// The fast-changing state, built every tick by <see cref="GameHost.WriteSnapshot"/>. Reuse
/// instances: arrays grow as needed and are never shrunk. Binary form is quantized (positions
/// to 1/4 unit, angles to 1/256 turn, times to ticks, hp to whole numbers).
/// </summary>
public sealed class Snapshot
{
  public int Tick;
  public RunPhase Phase;
  public RoomKind RoomKind;
  public int RunViewVersion;
  /// <summary>Seconds since the room started.</summary>
  public float RoomTime;
  /// <summary>Hook objective value (e.g. seconds left in a holdout), -1 when none.</summary>
  public float Objective;
  public int EnemiesRemaining;
  /// <summary>Seconds until the party goes through the chosen door, -1 when no lock-in is running.</summary>
  public float VoteCountdown;

  public UnitState[] Units = new UnitState[64];
  public int UnitCount;
  public ProjectileState[] Projectiles = new ProjectileState[64];
  public int ProjectileCount;
  public ZoneState[] Zones = new ZoneState[32];
  public int ZoneCount;
  public HeroState[] Heroes = new HeroState[SimConst.MaxPlayers];
  public int HeroCount;

  /// <summary>
  /// <see cref="Write"/> puts the fodder at the end of <see cref="Units"/> (ids ascending from
  /// <see cref="SimConst.FodderIdBase"/>, as <see cref="GameHost.WriteSnapshot"/> orders them) in a
  /// compact trailing block instead of the unit block. Off by default: the block changes the byte
  /// layout of horde snapshots, so turn it on once every reader of the bytes knows it.
  /// <see cref="Read"/> handles both forms and sets this when it met the block.
  /// </summary>
  public bool CompactFodder;

  private readonly Dictionary<int, int> unitIndex = new();
  private int indexedTick = -1;
  private int fodderIndexStart;

  public void Clear()
  {
    UnitCount = ProjectileCount = ZoneCount = HeroCount = 0;
    indexedTick = -1;
  }

  public ref UnitState AddUnit()
  {
    if (UnitCount == Units.Length) Array.Resize(ref Units, Units.Length * 2);
    Units[UnitCount] = default;
    return ref Units[UnitCount++];
  }

  /// <summary>Grows <see cref="Units"/> to hold at least <paramref name="count"/> units.</summary>
  public void EnsureUnitCapacity(int count)
  {
    if (Units.Length < count) Array.Resize(ref Units, Math.Max(count, Units.Length * 2));
  }

  public ref ProjectileState AddProjectile()
  {
    if (ProjectileCount == Projectiles.Length) Array.Resize(ref Projectiles, Projectiles.Length * 2);
    Projectiles[ProjectileCount] = default;
    return ref Projectiles[ProjectileCount++];
  }

  public ref ZoneState AddZone()
  {
    if (ZoneCount == Zones.Length) Array.Resize(ref Zones, Zones.Length * 2);
    Zones[ZoneCount] = default;
    return ref Zones[ZoneCount++];
  }

  public ref HeroState AddHero()
  {
    if (HeroCount == Heroes.Length) Array.Resize(ref Heroes, Heroes.Length * 2);
    Heroes[HeroCount] = default;
    return ref Heroes[HeroCount++];
  }

  /// <summary>
  /// Index of a unit by id, or -1 (builds a lookup on first use per tick). Fodder in the sorted
  /// tail of <see cref="Units"/> are found by binary search, so the lookup stays cheap with thousands.
  /// </summary>
  public int IndexOfUnit(int id)
  {
    if (indexedTick != Tick)
    {
      unitIndex.Clear();
      int start = FodderTailStart(eligibleOnly: false);
      for (int i = 0; i < start; i++) unitIndex[Units[i].Id] = i;
      fodderIndexStart = start;
      indexedTick = Tick;
    }
    if (id >= SimConst.FodderIdBase && fodderIndexStart < UnitCount)
    {
      int lo = fodderIndexStart, hi = UnitCount - 1;
      while (lo <= hi)
      {
        int mid = (lo + hi) >> 1;
        int at = Units[mid].Id;
        if (at == id) return mid;
        if (at < id) lo = mid + 1;
        else hi = mid - 1;
      }
    }
    return unitIndex.TryGetValue(id, out int index) ? index : -1;
  }

  /// <summary>
  /// Start of the longest tail of <see cref="Units"/> with strictly ascending fodder ids (and,
  /// for the compact block, only units it can represent exactly).
  /// </summary>
  private int FodderTailStart(bool eligibleOnly)
  {
    int start = UnitCount;
    while (start > 0)
    {
      ref readonly var u = ref Units[start - 1];
      if (u.Id < SimConst.FodderIdBase || (start < UnitCount && u.Id >= Units[start].Id)) break;
      if (eligibleOnly && !CompactEligible(in u)) break;
      start--;
    }
    return start;
  }

  private static bool CompactEligible(in UnitState u) =>
    u.Rank == UnitRank.Fodder && u.Kind == UnitKind.Enemy && u.Team == Team.Enemies && u.OwnerPlayer < 0 &&
    u.ActionAbilityId < 0 && u.ActionProgress == 0f && (int)u.Action < 8;

  public bool TryGetUnit(int id, out UnitState unit)
  {
    int i = IndexOfUnit(id);
    unit = i >= 0 ? Units[i] : default;
    return i >= 0;
  }

  public bool TryGetHero(int playerId, out HeroState hero)
  {
    for (int i = 0; i < HeroCount; i++)
    {
      if (Heroes[i].PlayerId != playerId) continue;
      hero = Heroes[i];
      return true;
    }
    hero = default;
    return false;
  }

  public void CopyFrom(Snapshot o)
  {
    Tick = o.Tick;
    Phase = o.Phase;
    RoomKind = o.RoomKind;
    RunViewVersion = o.RunViewVersion;
    RoomTime = o.RoomTime;
    Objective = o.Objective;
    EnemiesRemaining = o.EnemiesRemaining;
    VoteCountdown = o.VoteCountdown;
    if (Units.Length < o.UnitCount) Units = new UnitState[o.Units.Length];
    Array.Copy(o.Units, Units, o.UnitCount);
    UnitCount = o.UnitCount;
    if (Projectiles.Length < o.ProjectileCount) Projectiles = new ProjectileState[o.Projectiles.Length];
    Array.Copy(o.Projectiles, Projectiles, o.ProjectileCount);
    ProjectileCount = o.ProjectileCount;
    if (Zones.Length < o.ZoneCount) Zones = new ZoneState[o.Zones.Length];
    Array.Copy(o.Zones, Zones, o.ZoneCount);
    ZoneCount = o.ZoneCount;
    if (Heroes.Length < o.HeroCount) Heroes = new HeroState[o.Heroes.Length];
    Array.Copy(o.Heroes, Heroes, o.HeroCount);
    HeroCount = o.HeroCount;
    CompactFodder = o.CompactFodder;
    indexedTick = -1;
  }

  // ---- Binary form ----

  [Flags]
  private enum UnitBits : byte
  {
    None = 0,
    Action = 1,
    Shield = 2,
    Statuses = 4,
    Affixes = 8,
    Owner = 16,
  }

  public void Write(ByteWriter w)
  {
    w.VarUInt((uint)Tick);
    w.Byte((byte)Phase);
    w.Byte((byte)RoomKind);
    w.VarUInt((uint)RunViewVersion);
    w.Ticks(RoomTime);
    w.Float(Objective);
    w.VarUInt((uint)EnemiesRemaining);
    w.VarUInt(VoteCountdown < 0f ? 0u : Quant.SecondsToTicks(VoteCountdown) + 1u);

    int standardUnits = CompactFodder ? FodderTailStart(eligibleOnly: true) : UnitCount;
    if (standardUnits < UnitCount && !PrepareFodderTypes(standardUnits)) standardUnits = UnitCount;
    w.VarUInt((uint)standardUnits);
    int prevId = 0;
    for (int i = 0; i < standardUnits; i++)
    {
      ref readonly var u = ref Units[i];
      w.VarInt(u.Id - prevId);
      prevId = u.Id;
      w.VarInt(u.DefId);
      w.Byte((byte)((int)u.Kind | ((int)u.Team << 2) | ((int)u.Rank << 3)));
      var bits = UnitBits.None;
      if (u.Action is UnitAction.WindUp or UnitAction.Casting) bits |= UnitBits.Action;
      if (u.Shield > 0f) bits |= UnitBits.Shield;
      if (u.Statuses != StatusFlags.None) bits |= UnitBits.Statuses;
      if (u.Affixes != EliteAffix.None) bits |= UnitBits.Affixes;
      if (u.OwnerPlayer >= 0) bits |= UnitBits.Owner;
      w.Byte((byte)bits);
      w.Byte((byte)u.Action);
      w.Pos(u.Position);
      w.Angle(u.Facing);
      w.Amount(u.Hp);
      w.Amount(u.MaxHp);
      w.Byte((byte)Math.Clamp((int)MathF.Round(u.Radius), 0, 255));
      if ((bits & UnitBits.Action) != 0)
      {
        w.VarInt(u.ActionAbilityId);
        w.Byte((byte)Math.Clamp((int)MathF.Round(u.ActionProgress * 255f), 0, 255));
      }
      if ((bits & UnitBits.Shield) != 0) w.Amount(u.Shield);
      if ((bits & UnitBits.Statuses) != 0) w.VarUInt((uint)u.Statuses);
      if ((bits & UnitBits.Affixes) != 0) w.Byte((byte)u.Affixes);
      if ((bits & UnitBits.Owner) != 0) w.Byte((byte)u.OwnerPlayer);
    }

    w.VarUInt((uint)ProjectileCount);
    prevId = 0;
    for (int i = 0; i < ProjectileCount; i++)
    {
      ref readonly var p = ref Projectiles[i];
      w.VarInt(p.Id - prevId);
      prevId = p.Id;
      w.Pos(p.Position);
      w.Angle(p.Angle);
      w.Byte((byte)((int)p.Visual | ((int)p.Team << 7)));
      w.VarInt(p.AbilityId);
      w.Byte((byte)Math.Clamp((int)MathF.Round(p.Radius), 0, 255));
    }

    w.VarUInt((uint)ZoneCount);
    prevId = 0;
    for (int i = 0; i < ZoneCount; i++)
    {
      ref readonly var z = ref Zones[i];
      w.VarInt(z.Id - prevId);
      prevId = z.Id;
      w.Byte((byte)((int)z.Shape | ((int)z.Team << 3) | (z.Telegraph ? 16 : 0) | (z.Trap ? 32 : 0)));
      w.Byte((byte)z.Visual);
      w.Pos(z.Position);
      w.Angle(z.Angle);
      w.VarUInt((uint)MathF.Round(z.Radius));
      if (z.Shape == ZoneShape.Ring) w.VarUInt((uint)MathF.Round(z.InnerRadius));
      if (z.Shape == ZoneShape.Line)
      {
        w.VarUInt((uint)MathF.Round(z.Length));
        w.VarUInt((uint)MathF.Round(z.Width));
      }
      if (z.Shape == ZoneShape.Cone) w.Angle(z.HalfAngle);
      w.Ticks(z.TimeToTrigger);
      w.Ticks(z.TotalDelay);
      w.Ticks(z.DurationLeft);
      w.VarInt(z.AbilityId);
    }

    w.VarUInt((uint)HeroCount);
    for (int i = 0; i < HeroCount; i++)
    {
      ref readonly var h = ref Heroes[i];
      w.Byte((byte)h.PlayerId);
      w.VarUInt((uint)h.UnitId);
      w.Byte((byte)h.Life);
      w.Ticks(h.RespawnTime);
      w.VarUInt((uint)MathF.Round(h.MoveSpeed));
      for (int s = 0; s < SimConst.AbilitySlots; s++)
      {
        w.Ticks(h.Cooldowns[s]);
        w.Ticks(h.CooldownTotals[s]);
      }
    }

    if (standardUnits < UnitCount) WriteFodderBlock(w, standardUnits);
  }

  // ---- Compact fodder block ----
  //
  // Present only when CompactFodder is set and the snapshot has fodder; it follows the hero
  // block, so snapshots without it keep the original layout byte for byte.
  //   varuint count
  //   varuint kinds; per kind: varint defId, varuint maxHp (whole), byte radius, byte affixes
  //   per fodder, slot ascending (slot = id - SimConst.FodderIdBase):
  //     varuint slot - previous slot - 1   (previous starts at -1; dense crowds write 0)
  //     byte    flags: bits 0-2 action, 8 hp below max, 16 statuses, 32 shield, 64 kind changes
  //     [byte   kind index]                (flag 64; otherwise the previous record's kind)
  //     pos (2 x int16, 1/4 unit), byte facing
  //     [varuint hp] [varuint statuses] [varuint shield]
  // Kind, max hp, radius, affixes, team (enemies), rank (fodder), owner (-1) and action ability
  // (-1) are implied. A typical record is 8 bytes against 13-15 in the unit block.

  private const int MaxFodderKinds = 255;
  private int[] fodderKindDef = new int[16];
  private uint[] fodderKindHp = new uint[16];
  private byte[] fodderKindRadius = new byte[16];
  private byte[] fodderKindAffixes = new byte[16];
  private int fodderKindCount;
  private byte[] fodderKindOf = new byte[64];

  /// <summary>Builds the kind table for the fodder tail; false when it needs more than 255 kinds.</summary>
  private bool PrepareFodderTypes(int start)
  {
    fodderKindCount = 0;
    if (fodderKindOf.Length < UnitCount) fodderKindOf = new byte[Math.Max(UnitCount, fodderKindOf.Length * 2)];
    int last = -1;
    for (int i = start; i < UnitCount; i++)
    {
      ref readonly var u = ref Units[i];
      uint hp = Quant.CeilAmount(u.MaxHp);
      byte radius = RadiusByte(u.Radius);
      byte affixes = (byte)u.Affixes;
      int kind = -1;
      if (last >= 0 && fodderKindDef[last] == u.DefId && fodderKindHp[last] == hp && fodderKindRadius[last] == radius && fodderKindAffixes[last] == affixes) kind = last;
      else
      {
        for (int k = 0; k < fodderKindCount; k++)
        {
          if (fodderKindDef[k] != u.DefId || fodderKindHp[k] != hp || fodderKindRadius[k] != radius || fodderKindAffixes[k] != affixes) continue;
          kind = k;
          break;
        }
      }
      if (kind < 0)
      {
        if (fodderKindCount == MaxFodderKinds) return false;
        if (fodderKindCount == fodderKindDef.Length)
        {
          int size = fodderKindDef.Length * 2;
          Array.Resize(ref fodderKindDef, size);
          Array.Resize(ref fodderKindHp, size);
          Array.Resize(ref fodderKindRadius, size);
          Array.Resize(ref fodderKindAffixes, size);
        }
        kind = fodderKindCount++;
        fodderKindDef[kind] = u.DefId;
        fodderKindHp[kind] = hp;
        fodderKindRadius[kind] = radius;
        fodderKindAffixes[kind] = affixes;
      }
      fodderKindOf[i] = (byte)kind;
      last = kind;
    }
    return true;
  }

  private static byte RadiusByte(float radius) => (byte)Math.Clamp((int)MathF.Round(radius), 0, 255);

  private void WriteFodderBlock(ByteWriter w, int start)
  {
    w.VarUInt((uint)(UnitCount - start));
    w.VarUInt((uint)fodderKindCount);
    for (int k = 0; k < fodderKindCount; k++)
    {
      w.VarInt(fodderKindDef[k]);
      w.VarUInt(fodderKindHp[k]);
      w.Byte(fodderKindRadius[k]);
      w.Byte(fodderKindAffixes[k]);
    }
    int prevSlot = -1;
    int prevKind = -1;
    for (int i = start; i < UnitCount; i++)
    {
      ref readonly var u = ref Units[i];
      int slot = u.Id - SimConst.FodderIdBase;
      w.VarUInt((uint)(slot - prevSlot - 1));
      prevSlot = slot;
      int kind = fodderKindOf[i];
      uint hp = Quant.CeilAmount(u.Hp);
      uint shield = Quant.CeilAmount(u.Shield);
      int flags = (int)u.Action & 7;
      if (hp != fodderKindHp[kind]) flags |= 8;
      if (u.Statuses != StatusFlags.None) flags |= 16;
      if (shield > 0) flags |= 32;
      if (kind != prevKind) flags |= 64;
      w.Byte((byte)flags);
      if (kind != prevKind) w.Byte((byte)kind);
      prevKind = kind;
      w.Pos(u.Position);
      w.Angle(u.Facing);
      if ((flags & 8) != 0) w.VarUInt(hp);
      if ((flags & 16) != 0) w.VarUInt((uint)u.Statuses);
      if ((flags & 32) != 0) w.VarUInt(shield);
    }
  }

  private static bool ReadFodderBlock(ref ByteReader r, Snapshot into)
  {
    int count = r.Count(1 << 16);
    int kinds = r.Count(MaxFodderKinds);
    Span<int> kindDef = stackalloc int[MaxFodderKinds];
    Span<uint> kindHp = stackalloc uint[MaxFodderKinds];
    Span<byte> kindRadius = stackalloc byte[MaxFodderKinds];
    Span<byte> kindAffixes = stackalloc byte[MaxFodderKinds];
    for (int k = 0; k < kinds && r.Ok; k++)
    {
      kindDef[k] = r.VarInt();
      kindHp[k] = r.VarUInt();
      kindRadius[k] = r.Byte();
      kindAffixes[k] = r.Byte();
    }
    if (!r.Ok) return false;
    // A record is at least 6 bytes: never trust the count further than the bytes can back it.
    into.EnsureUnitCapacity(into.UnitCount + Math.Min(count, r.Remaining / 6));
    int slot = -1;
    int kind = -1;
    for (int i = 0; i < count && r.Ok; i++)
    {
      uint step = r.VarUInt();
      if (step >= SimConst.FodderIdBase) return false;
      slot += (int)step + 1;
      if (slot >= SimConst.FodderIdBase) return false;
      int flags = r.Byte();
      if ((flags & 64) != 0) kind = r.Byte();
      if ((uint)kind >= (uint)kinds) return false;
      ref var u = ref into.AddUnit();
      u.Id = SimConst.FodderIdBase + slot;
      u.DefId = kindDef[kind];
      u.Kind = UnitKind.Enemy;
      u.Team = Team.Enemies;
      u.Rank = UnitRank.Fodder;
      u.Action = (UnitAction)(flags & 7);
      u.Position = r.Pos();
      u.Facing = r.Angle();
      u.MaxHp = kindHp[kind];
      u.Hp = (flags & 8) != 0 ? r.VarUInt() : kindHp[kind];
      if ((flags & 16) != 0) u.Statuses = (StatusFlags)r.VarUInt();
      if ((flags & 32) != 0) u.Shield = r.VarUInt();
      u.Radius = kindRadius[kind];
      u.Affixes = (EliteAffix)kindAffixes[kind];
      u.ActionAbilityId = -1;
      u.OwnerPlayer = -1;
    }
    into.CompactFodder = true;
    return r.Ok;
  }

  /// <summary>Reads into <paramref name="into"/>; false for malformed bytes (contents then undefined).</summary>
  public static bool Read(ref ByteReader r, Snapshot into)
  {
    into.Clear();
    into.Tick = (int)r.VarUInt();
    into.Phase = (RunPhase)r.Byte();
    into.RoomKind = (RoomKind)r.Byte();
    into.RunViewVersion = (int)r.VarUInt();
    into.RoomTime = r.Ticks();
    into.Objective = r.Float();
    into.EnemiesRemaining = (int)r.VarUInt();
    uint vote = r.VarUInt();
    into.VoteCountdown = vote == 0 ? -1f : (vote - 1) * SimConst.TickSeconds;

    int units = r.Count(20_000);
    int prevId = 0;
    for (int i = 0; i < units && r.Ok; i++)
    {
      ref var u = ref into.AddUnit();
      u.Id = prevId + r.VarInt();
      prevId = u.Id;
      u.DefId = r.VarInt();
      int packed = r.Byte();
      u.Kind = (UnitKind)(packed & 3);
      u.Team = (Team)((packed >> 2) & 1);
      u.Rank = (UnitRank)((packed >> 3) & 7);
      var bits = (UnitBits)r.Byte();
      u.Action = (UnitAction)r.Byte();
      u.Position = r.Pos();
      u.Facing = r.Angle();
      u.Hp = r.Amount();
      u.MaxHp = r.Amount();
      u.Radius = r.Byte();
      u.ActionAbilityId = -1;
      u.OwnerPlayer = -1;
      if ((bits & UnitBits.Action) != 0)
      {
        u.ActionAbilityId = r.VarInt();
        u.ActionProgress = r.Byte() / 255f;
      }
      if ((bits & UnitBits.Shield) != 0) u.Shield = r.Amount();
      if ((bits & UnitBits.Statuses) != 0) u.Statuses = (StatusFlags)r.VarUInt();
      if ((bits & UnitBits.Affixes) != 0) u.Affixes = (EliteAffix)r.Byte();
      if ((bits & UnitBits.Owner) != 0) u.OwnerPlayer = r.Byte();
    }

    int projectiles = r.Count(50_000);
    prevId = 0;
    for (int i = 0; i < projectiles && r.Ok; i++)
    {
      ref var p = ref into.AddProjectile();
      p.Id = prevId + r.VarInt();
      prevId = p.Id;
      p.Position = r.Pos();
      p.Angle = r.Angle();
      int packed = r.Byte();
      p.Visual = (ProjectileVisual)(packed & 0x7F);
      p.Team = (Team)(packed >> 7);
      p.AbilityId = r.VarInt();
      p.Radius = r.Byte();
    }

    int zones = r.Count(20_000);
    prevId = 0;
    for (int i = 0; i < zones && r.Ok; i++)
    {
      ref var z = ref into.AddZone();
      z.Id = prevId + r.VarInt();
      prevId = z.Id;
      int packed = r.Byte();
      z.Shape = (ZoneShape)(packed & 7);
      z.Team = (Team)((packed >> 3) & 1);
      z.Telegraph = (packed & 16) != 0;
      z.Trap = (packed & 32) != 0;
      z.Visual = (ZoneVisual)r.Byte();
      z.Position = r.Pos();
      z.Angle = r.Angle();
      z.Radius = r.VarUInt();
      if (z.Shape == ZoneShape.Ring) z.InnerRadius = r.VarUInt();
      if (z.Shape == ZoneShape.Line)
      {
        z.Length = r.VarUInt();
        z.Width = r.VarUInt();
      }
      if (z.Shape == ZoneShape.Cone) z.HalfAngle = MathF.Abs(r.Angle());
      z.TimeToTrigger = r.Ticks();
      z.TotalDelay = r.Ticks();
      z.DurationLeft = r.Ticks();
      z.AbilityId = r.VarInt();
    }

    int heroes = r.Count(SimConst.MaxPlayers);
    for (int i = 0; i < heroes && r.Ok; i++)
    {
      ref var h = ref into.AddHero();
      h.PlayerId = r.Byte();
      h.UnitId = (int)r.VarUInt();
      h.Life = (HeroLife)r.Byte();
      h.RespawnTime = r.Ticks();
      h.MoveSpeed = r.VarUInt();
      for (int s = 0; s < SimConst.AbilitySlots; s++)
      {
        h.Cooldowns[s] = r.Ticks();
        h.CooldownTotals[s] = r.Ticks();
      }
    }
    if (r.Ok && !r.AtEnd && !ReadFodderBlock(ref r, into)) return false;
    return r.Ok;
  }
}
