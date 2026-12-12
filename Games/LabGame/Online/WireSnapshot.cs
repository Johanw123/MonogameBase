using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using LabGame.Sim;

namespace LabGame.Online;

// The official snapshot bytes (Snapshot.Write) parsed into integer records, so two snapshots
// can be compared field by field without float round trips. Parse + Write reproduce the
// official bytes exactly; the delta codec below only ever transforms these records. The client
// turns records back into official bytes and lets Snapshot.Read build the floats, so a delta
// decodes to exactly what a keyframe of the same snapshot would.

internal struct WUnit
{
  public const byte BitAction = 1, BitShield = 2, BitStatuses = 4, BitAffixes = 8, BitOwner = 16, KnownBits = 31;

  public int Id;
  public int Def;
  public byte Packed;
  public byte Bits;
  public byte Action;
  public short X, Y;
  public byte Angle;
  public uint Hp, MaxHp;
  public byte Radius;
  public int ActAbility;
  public byte ActProgress;
  public uint Shield;
  public uint Statuses;
  public byte Affixes;
  public byte Owner;
  // Codec state, not on the wire: velocity in 1/16 quanta per tick, for position prediction.
  public int VX, VY;
}

internal struct WProjectile
{
  public int Id;
  public short X, Y;
  public byte Angle;
  public byte Packed;
  public int Ability;
  public byte Radius;
  public int VX, VY;
}

internal struct WZone
{
  public const int Ring = 1, Cone = 2, Line = 3;

  public int Id;
  public byte Packed;
  public byte Visual;
  public short X, Y;
  public byte Angle;
  public uint Radius, Inner, Length, Width;
  public byte HalfAngle;
  public uint ToTrigger, TotalDelay, DurationLeft;
  public int Ability;

  public readonly int Shape => Packed & 7;
}

[InlineArray(SimConst.AbilitySlots * 2)]
internal struct CooldownTicks
{
  private uint element;
}

internal struct WHero
{
  public byte Player;
  public uint UnitId;
  public byte Life;
  public uint Respawn;
  public uint MoveSpeed;
  /// <summary>Per slot: cooldown left, cooldown total (ticks).</summary>
  public CooldownTicks Cooldowns;
}

internal sealed class WireSnapshot
{
  public uint Tick;
  public byte Phase;
  public byte RoomKind;
  public uint RunViewVersion;
  public uint RoomTime;
  public float Objective;
  public uint EnemiesRemaining;
  public uint Vote;

  public WUnit[] Units = new WUnit[64];
  public int UnitCount;
  public WProjectile[] Projectiles = new WProjectile[64];
  public int ProjectileCount;
  public WZone[] Zones = new WZone[32];
  public int ZoneCount;
  public WHero[] Heroes = new WHero[SimConst.MaxPlayers];
  public int HeroCount;

  private readonly Dictionary<int, int> unitIndex = new();
  private readonly Dictionary<int, int> projectileIndex = new();
  private readonly Dictionary<int, int> zoneIndex = new();
  private bool indexed;

  public void Clear()
  {
    UnitCount = ProjectileCount = ZoneCount = HeroCount = 0;
    indexed = false;
  }

  public ref WUnit AddUnit()
  {
    if (UnitCount == Units.Length) Array.Resize(ref Units, Units.Length * 2);
    Units[UnitCount] = default;
    return ref Units[UnitCount++];
  }

  public ref WProjectile AddProjectile()
  {
    if (ProjectileCount == Projectiles.Length) Array.Resize(ref Projectiles, Projectiles.Length * 2);
    Projectiles[ProjectileCount] = default;
    return ref Projectiles[ProjectileCount++];
  }

  public ref WZone AddZone()
  {
    if (ZoneCount == Zones.Length) Array.Resize(ref Zones, Zones.Length * 2);
    Zones[ZoneCount] = default;
    return ref Zones[ZoneCount++];
  }

  public ref WHero AddHero()
  {
    if (HeroCount == Heroes.Length) Array.Resize(ref Heroes, Heroes.Length * 2);
    Heroes[HeroCount] = default;
    return ref Heroes[HeroCount++];
  }

  private void BuildIndex()
  {
    if (indexed) return;
    unitIndex.Clear();
    projectileIndex.Clear();
    zoneIndex.Clear();
    for (int i = 0; i < UnitCount; i++) unitIndex[Units[i].Id] = i;
    for (int i = 0; i < ProjectileCount; i++) projectileIndex[Projectiles[i].Id] = i;
    for (int i = 0; i < ZoneCount; i++) zoneIndex[Zones[i].Id] = i;
    indexed = true;
  }

  public int IndexOfUnit(int id)
  {
    BuildIndex();
    return unitIndex.TryGetValue(id, out int i) ? i : -1;
  }

  public int IndexOfProjectile(int id)
  {
    BuildIndex();
    return projectileIndex.TryGetValue(id, out int i) ? i : -1;
  }

  public int IndexOfZone(int id)
  {
    BuildIndex();
    return zoneIndex.TryGetValue(id, out int i) ? i : -1;
  }

  public int IndexOfHero(int player)
  {
    for (int i = 0; i < HeroCount; i++)
      if (Heroes[i].Player == player) return i;
    return -1;
  }

  /// <summary>Velocities are codec state: zero them when this snapshot goes out (or arrives) as a keyframe.</summary>
  public void ClearVelocities()
  {
    for (int i = 0; i < UnitCount; i++) Units[i].VX = Units[i].VY = 0;
    for (int i = 0; i < ProjectileCount; i++) Projectiles[i].VX = Projectiles[i].VY = 0;
  }

  public void CopyFrom(WireSnapshot o)
  {
    Tick = o.Tick;
    Phase = o.Phase;
    RoomKind = o.RoomKind;
    RunViewVersion = o.RunViewVersion;
    RoomTime = o.RoomTime;
    Objective = o.Objective;
    EnemiesRemaining = o.EnemiesRemaining;
    Vote = o.Vote;
    if (Units.Length < o.UnitCount) Units = new WUnit[o.Units.Length];
    Array.Copy(o.Units, Units, o.UnitCount);
    UnitCount = o.UnitCount;
    if (Projectiles.Length < o.ProjectileCount) Projectiles = new WProjectile[o.Projectiles.Length];
    Array.Copy(o.Projectiles, Projectiles, o.ProjectileCount);
    ProjectileCount = o.ProjectileCount;
    if (Zones.Length < o.ZoneCount) Zones = new WZone[o.Zones.Length];
    Array.Copy(o.Zones, Zones, o.ZoneCount);
    ZoneCount = o.ZoneCount;
    if (Heroes.Length < o.HeroCount) Heroes = new WHero[o.Heroes.Length];
    Array.Copy(o.Heroes, Heroes, o.HeroCount);
    HeroCount = o.HeroCount;
    indexed = false;
  }

  // ---- Official format ----

  /// <summary>
  /// Parses <see cref="Snapshot.Write"/> output. False when the bytes are malformed or do not
  /// match the layout this codec knows (the sim's format changed): the host then sends keyframes only.
  /// </summary>
  public bool Parse(ReadOnlySpan<byte> bytes)
  {
    Clear();
    var r = new ByteReader(bytes);
    Tick = r.VarUInt();
    Phase = r.Byte();
    RoomKind = r.Byte();
    RunViewVersion = r.VarUInt();
    RoomTime = r.VarUInt();
    Objective = r.Float();
    EnemiesRemaining = r.VarUInt();
    Vote = r.VarUInt();

    int units = r.Count(20_000);
    int prevId = 0;
    for (int i = 0; i < units && r.Ok; i++)
    {
      ref var u = ref AddUnit();
      u.Id = prevId + r.VarInt();
      prevId = u.Id;
      ReadUnitBody(ref r, ref u);
      if ((u.Bits & ~WUnit.KnownBits) != 0) return false;
    }

    int projectiles = r.Count(50_000);
    prevId = 0;
    for (int i = 0; i < projectiles && r.Ok; i++)
    {
      ref var p = ref AddProjectile();
      p.Id = prevId + r.VarInt();
      prevId = p.Id;
      ReadProjectileBody(ref r, ref p);
    }

    int zones = r.Count(20_000);
    prevId = 0;
    for (int i = 0; i < zones && r.Ok; i++)
    {
      ref var z = ref AddZone();
      z.Id = prevId + r.VarInt();
      prevId = z.Id;
      ReadZoneBody(ref r, ref z);
    }

    int heroes = r.Count(SimConst.MaxPlayers);
    for (int i = 0; i < heroes && r.Ok; i++)
    {
      ref var h = ref AddHero();
      h.Player = r.Byte();
      ReadHeroBody(ref r, ref h);
    }
    return r.Ok && r.AtEnd;
  }

  /// <summary>Writes the official bytes (identical to <see cref="Snapshot.Write"/> of the snapshot these records came from).</summary>
  public void Write(ByteWriter w)
  {
    w.VarUInt(Tick);
    w.Byte(Phase);
    w.Byte(RoomKind);
    w.VarUInt(RunViewVersion);
    w.VarUInt(RoomTime);
    w.Float(Objective);
    w.VarUInt(EnemiesRemaining);
    w.VarUInt(Vote);

    w.VarUInt((uint)UnitCount);
    int prevId = 0;
    for (int i = 0; i < UnitCount; i++)
    {
      ref readonly var u = ref Units[i];
      w.VarInt(u.Id - prevId);
      prevId = u.Id;
      WriteUnitBody(w, in u);
    }

    w.VarUInt((uint)ProjectileCount);
    prevId = 0;
    for (int i = 0; i < ProjectileCount; i++)
    {
      ref readonly var p = ref Projectiles[i];
      w.VarInt(p.Id - prevId);
      prevId = p.Id;
      WriteProjectileBody(w, in p);
    }

    w.VarUInt((uint)ZoneCount);
    prevId = 0;
    for (int i = 0; i < ZoneCount; i++)
    {
      ref readonly var z = ref Zones[i];
      w.VarInt(z.Id - prevId);
      prevId = z.Id;
      WriteZoneBody(w, in z);
    }

    w.VarUInt((uint)HeroCount);
    for (int i = 0; i < HeroCount; i++)
    {
      ref readonly var h = ref Heroes[i];
      w.Byte(h.Player);
      WriteHeroBody(w, in h);
    }
  }

  internal static void ReadUnitBody(ref ByteReader r, ref WUnit u)
  {
    u.Def = r.VarInt();
    u.Packed = r.Byte();
    u.Bits = r.Byte();
    u.Action = r.Byte();
    u.X = r.Short();
    u.Y = r.Short();
    u.Angle = r.Byte();
    u.Hp = r.VarUInt();
    u.MaxHp = r.VarUInt();
    u.Radius = r.Byte();
    u.ActAbility = 0;
    u.ActProgress = 0;
    u.Shield = u.Statuses = 0;
    u.Affixes = u.Owner = 0;
    if ((u.Bits & WUnit.BitAction) != 0)
    {
      u.ActAbility = r.VarInt();
      u.ActProgress = r.Byte();
    }
    if ((u.Bits & WUnit.BitShield) != 0) u.Shield = r.VarUInt();
    if ((u.Bits & WUnit.BitStatuses) != 0) u.Statuses = r.VarUInt();
    if ((u.Bits & WUnit.BitAffixes) != 0) u.Affixes = r.Byte();
    if ((u.Bits & WUnit.BitOwner) != 0) u.Owner = r.Byte();
  }

  internal static void WriteUnitBody(ByteWriter w, in WUnit u)
  {
    w.VarInt(u.Def);
    w.Byte(u.Packed);
    w.Byte(u.Bits);
    w.Byte(u.Action);
    w.Short(u.X);
    w.Short(u.Y);
    w.Byte(u.Angle);
    w.VarUInt(u.Hp);
    w.VarUInt(u.MaxHp);
    w.Byte(u.Radius);
    if ((u.Bits & WUnit.BitAction) != 0)
    {
      w.VarInt(u.ActAbility);
      w.Byte(u.ActProgress);
    }
    if ((u.Bits & WUnit.BitShield) != 0) w.VarUInt(u.Shield);
    if ((u.Bits & WUnit.BitStatuses) != 0) w.VarUInt(u.Statuses);
    if ((u.Bits & WUnit.BitAffixes) != 0) w.Byte(u.Affixes);
    if ((u.Bits & WUnit.BitOwner) != 0) w.Byte(u.Owner);
  }

  internal static void ReadProjectileBody(ref ByteReader r, ref WProjectile p)
  {
    p.X = r.Short();
    p.Y = r.Short();
    p.Angle = r.Byte();
    p.Packed = r.Byte();
    p.Ability = r.VarInt();
    p.Radius = r.Byte();
  }

  internal static void WriteProjectileBody(ByteWriter w, in WProjectile p)
  {
    w.Short(p.X);
    w.Short(p.Y);
    w.Byte(p.Angle);
    w.Byte(p.Packed);
    w.VarInt(p.Ability);
    w.Byte(p.Radius);
  }

  internal static void ReadZoneBody(ref ByteReader r, ref WZone z)
  {
    z.Packed = r.Byte();
    z.Visual = r.Byte();
    z.X = r.Short();
    z.Y = r.Short();
    z.Angle = r.Byte();
    z.Radius = r.VarUInt();
    z.Inner = z.Length = z.Width = 0;
    z.HalfAngle = 0;
    int shape = z.Shape;
    if (shape == WZone.Ring) z.Inner = r.VarUInt();
    if (shape == WZone.Line)
    {
      z.Length = r.VarUInt();
      z.Width = r.VarUInt();
    }
    if (shape == WZone.Cone) z.HalfAngle = r.Byte();
    z.ToTrigger = r.VarUInt();
    z.TotalDelay = r.VarUInt();
    z.DurationLeft = r.VarUInt();
    z.Ability = r.VarInt();
  }

  internal static void WriteZoneBody(ByteWriter w, in WZone z)
  {
    w.Byte(z.Packed);
    w.Byte(z.Visual);
    w.Short(z.X);
    w.Short(z.Y);
    w.Byte(z.Angle);
    w.VarUInt(z.Radius);
    int shape = z.Shape;
    if (shape == WZone.Ring) w.VarUInt(z.Inner);
    if (shape == WZone.Line)
    {
      w.VarUInt(z.Length);
      w.VarUInt(z.Width);
    }
    if (shape == WZone.Cone) w.Byte(z.HalfAngle);
    w.VarUInt(z.ToTrigger);
    w.VarUInt(z.TotalDelay);
    w.VarUInt(z.DurationLeft);
    w.VarInt(z.Ability);
  }

  internal static void ReadHeroBody(ref ByteReader r, ref WHero h)
  {
    h.UnitId = r.VarUInt();
    h.Life = r.Byte();
    h.Respawn = r.VarUInt();
    h.MoveSpeed = r.VarUInt();
    for (int s = 0; s < SimConst.AbilitySlots * 2; s++) h.Cooldowns[s] = r.VarUInt();
  }

  internal static void WriteHeroBody(ByteWriter w, in WHero h)
  {
    w.VarUInt(h.UnitId);
    w.Byte(h.Life);
    w.VarUInt(h.Respawn);
    w.VarUInt(h.MoveSpeed);
    for (int s = 0; s < SimConst.AbilitySlots * 2; s++) w.VarUInt(h.Cooldowns[s]);
  }
}

/// <summary>
/// Delta coding of <see cref="WireSnapshot"/> records against the previous state message.
/// Records are matched by id (heroes by player); a missing record is new and goes in full, a
/// record absent from the new snapshot is gone. Positions are predicted from each record's
/// last velocity and only the residual is sent; timers are predicted to count down. All
/// arithmetic is integer, so host and client agree bit for bit.
/// </summary>
internal static class SnapshotDelta
{
  // Header mask.
  private const int HPhase = 1, HVersion = 2, HRoomTime = 4, HObjective = 8, HEnemies = 16, HVote = 32;

  // Unit mask (varuint; the common bits fit in the first byte).
  private const uint UNew = 1, UPos = 2, UAngle = 4, UHp = 8, UAction = 16, UProgress = 32, UStatuses = 64,
    UShield = 128, UMaxHp = 256, URare = 512;

  // Projectile mask.
  private const int PNew = 1, PPos = 2, PAngle = 4, PRare = 8;

  // Zone mask.
  private const int ZNew = 1, ZPos = 2, ZAngle = 4, ZTimers = 8, ZRare = 16;

  // Hero mask.
  private const int HNew = 1, HIdent = 2, HRespawn = 4, HSpeed = 8, HCooldowns = 16;

  private static short Predict(short from, int velocity, int dt)
  {
    long p = from + (long)velocity * dt / 16;
    return (short)Math.Clamp(p, short.MinValue, short.MaxValue);
  }

  private static int Velocity(short to, short from, int dt) => (to - from) * 16 / dt;

  private static uint Sat(uint v, int dt) => v > (uint)dt ? v - (uint)dt : 0u;

  public static void Encode(WireSnapshot cur, WireSnapshot b, ByteWriter w)
  {
    int dt = Math.Max(1, (int)(cur.Tick - b.Tick));
    w.VarUInt(cur.Tick - b.Tick);
    int hm = 0;
    if (cur.Phase != b.Phase || cur.RoomKind != b.RoomKind) hm |= HPhase;
    if (cur.RunViewVersion != b.RunViewVersion) hm |= HVersion;
    if (cur.RoomTime != b.RoomTime + (uint)dt) hm |= HRoomTime;
    if (BitConverter.SingleToUInt32Bits(cur.Objective) != BitConverter.SingleToUInt32Bits(b.Objective)) hm |= HObjective;
    if (cur.EnemiesRemaining != b.EnemiesRemaining) hm |= HEnemies;
    if (cur.Vote != b.Vote) hm |= HVote;
    w.Byte((byte)hm);
    if ((hm & HPhase) != 0)
    {
      w.Byte(cur.Phase);
      w.Byte(cur.RoomKind);
    }
    if ((hm & HVersion) != 0) w.VarUInt(cur.RunViewVersion);
    if ((hm & HRoomTime) != 0) w.VarUInt(cur.RoomTime);
    if ((hm & HObjective) != 0) w.Float(cur.Objective);
    if ((hm & HEnemies) != 0) w.VarUInt(cur.EnemiesRemaining);
    if ((hm & HVote) != 0) w.VarUInt(cur.Vote);

    w.VarUInt((uint)cur.UnitCount);
    int prevId = 0;
    for (int i = 0; i < cur.UnitCount; i++)
    {
      ref var u = ref cur.Units[i];
      w.VarInt(u.Id - prevId);
      prevId = u.Id;
      int bi = b.IndexOfUnit(u.Id);
      if (bi < 0)
      {
        w.VarUInt(UNew);
        WireSnapshot.WriteUnitBody(w, in u);
        u.VX = u.VY = 0;
        continue;
      }
      ref readonly var o = ref b.Units[bi];
      short px = Predict(o.X, o.VX, dt), py = Predict(o.Y, o.VY, dt);
      uint m = 0;
      if (u.X != px || u.Y != py) m |= UPos;
      if (u.Angle != o.Angle) m |= UAngle;
      if (u.Hp != o.Hp) m |= UHp;
      if (u.Action != o.Action || u.Bits != o.Bits) m |= UAction;
      if ((u.Bits & WUnit.BitAction) != 0 && (u.ActAbility != o.ActAbility || u.ActProgress != o.ActProgress)) m |= UProgress;
      if ((u.Bits & WUnit.BitStatuses) != 0 && u.Statuses != o.Statuses) m |= UStatuses;
      if ((u.Bits & WUnit.BitShield) != 0 && u.Shield != o.Shield) m |= UShield;
      if (u.MaxHp != o.MaxHp) m |= UMaxHp;
      if (u.Def != o.Def || u.Packed != o.Packed || u.Radius != o.Radius || u.Affixes != o.Affixes || u.Owner != o.Owner) m |= URare;
      w.VarUInt(m);
      if ((m & UPos) != 0)
      {
        w.VarInt(u.X - px);
        w.VarInt(u.Y - py);
      }
      if ((m & UAngle) != 0) w.Byte(u.Angle);
      if ((m & UHp) != 0) w.VarUInt(u.Hp);
      if ((m & UAction) != 0)
      {
        w.Byte(u.Action);
        w.Byte(u.Bits);
      }
      if ((m & UProgress) != 0)
      {
        w.VarInt(u.ActAbility);
        w.Byte(u.ActProgress);
      }
      if ((m & UStatuses) != 0) w.VarUInt(u.Statuses);
      if ((m & UShield) != 0) w.VarUInt(u.Shield);
      if ((m & UMaxHp) != 0) w.VarUInt(u.MaxHp);
      if ((m & URare) != 0)
      {
        w.VarInt(u.Def);
        w.Byte(u.Packed);
        w.Byte(u.Radius);
        w.Byte(u.Affixes);
        w.Byte(u.Owner);
      }
      u.VX = Velocity(u.X, o.X, dt);
      u.VY = Velocity(u.Y, o.Y, dt);
    }

    w.VarUInt((uint)cur.ProjectileCount);
    prevId = 0;
    for (int i = 0; i < cur.ProjectileCount; i++)
    {
      ref var p = ref cur.Projectiles[i];
      w.VarInt(p.Id - prevId);
      prevId = p.Id;
      int bi = b.IndexOfProjectile(p.Id);
      if (bi < 0)
      {
        w.Byte(PNew);
        WireSnapshot.WriteProjectileBody(w, in p);
        p.VX = p.VY = 0;
        continue;
      }
      ref readonly var o = ref b.Projectiles[bi];
      short px = Predict(o.X, o.VX, dt), py = Predict(o.Y, o.VY, dt);
      int m = 0;
      if (p.X != px || p.Y != py) m |= PPos;
      if (p.Angle != o.Angle) m |= PAngle;
      if (p.Packed != o.Packed || p.Ability != o.Ability || p.Radius != o.Radius) m |= PRare;
      w.Byte((byte)m);
      if ((m & PPos) != 0)
      {
        w.VarInt(p.X - px);
        w.VarInt(p.Y - py);
      }
      if ((m & PAngle) != 0) w.Byte(p.Angle);
      if ((m & PRare) != 0)
      {
        w.Byte(p.Packed);
        w.VarInt(p.Ability);
        w.Byte(p.Radius);
      }
      p.VX = Velocity(p.X, o.X, dt);
      p.VY = Velocity(p.Y, o.Y, dt);
    }

    w.VarUInt((uint)cur.ZoneCount);
    prevId = 0;
    for (int i = 0; i < cur.ZoneCount; i++)
    {
      ref readonly var z = ref cur.Zones[i];
      w.VarInt(z.Id - prevId);
      prevId = z.Id;
      int bi = b.IndexOfZone(z.Id);
      if (bi < 0)
      {
        w.Byte(ZNew);
        WireSnapshot.WriteZoneBody(w, in z);
        continue;
      }
      ref readonly var o = ref b.Zones[bi];
      PredictZoneTimers(in o, dt, out uint toTrigger, out uint duration);
      int m = 0;
      if (z.X != o.X || z.Y != o.Y) m |= ZPos;
      if (z.Angle != o.Angle) m |= ZAngle;
      if (z.ToTrigger != toTrigger || z.DurationLeft != duration || z.TotalDelay != o.TotalDelay) m |= ZTimers;
      if (z.Packed != o.Packed || z.Visual != o.Visual || z.Radius != o.Radius || z.Inner != o.Inner || z.Length != o.Length
          || z.Width != o.Width || z.HalfAngle != o.HalfAngle || z.Ability != o.Ability) m |= ZRare;
      w.Byte((byte)m);
      if ((m & ZPos) != 0)
      {
        w.VarInt(z.X - o.X);
        w.VarInt(z.Y - o.Y);
      }
      if ((m & ZAngle) != 0) w.Byte(z.Angle);
      if ((m & ZTimers) != 0)
      {
        w.VarUInt(z.ToTrigger);
        w.VarUInt(z.TotalDelay);
        w.VarUInt(z.DurationLeft);
      }
      if ((m & ZRare) != 0)
      {
        w.Byte(z.Packed);
        w.Byte(z.Visual);
        w.VarUInt(z.Radius);
        w.VarUInt(z.Inner);
        w.VarUInt(z.Length);
        w.VarUInt(z.Width);
        w.Byte(z.HalfAngle);
        w.VarInt(z.Ability);
      }
    }

    w.VarUInt((uint)cur.HeroCount);
    for (int i = 0; i < cur.HeroCount; i++)
    {
      ref readonly var h = ref cur.Heroes[i];
      w.Byte(h.Player);
      int bi = b.IndexOfHero(h.Player);
      if (bi < 0)
      {
        w.Byte(HNew);
        WireSnapshot.WriteHeroBody(w, in h);
        continue;
      }
      ref readonly var o = ref b.Heroes[bi];
      int m = 0;
      if (h.UnitId != o.UnitId || h.Life != o.Life) m |= HIdent;
      if (h.Respawn != Sat(o.Respawn, dt)) m |= HRespawn;
      if (h.MoveSpeed != o.MoveSpeed) m |= HSpeed;
      for (int s = 0; s < SimConst.AbilitySlots; s++)
        if (h.Cooldowns[2 * s] != Sat(o.Cooldowns[2 * s], dt) || h.Cooldowns[2 * s + 1] != o.Cooldowns[2 * s + 1]) m |= HCooldowns;
      w.Byte((byte)m);
      if ((m & HIdent) != 0)
      {
        w.VarUInt(h.UnitId);
        w.Byte(h.Life);
      }
      if ((m & HRespawn) != 0) w.VarUInt(h.Respawn);
      if ((m & HSpeed) != 0) w.VarUInt(h.MoveSpeed);
      if ((m & HCooldowns) != 0)
        for (int s = 0; s < SimConst.AbilitySlots * 2; s++) w.VarUInt(h.Cooldowns[s]);
    }
  }

  private static void PredictZoneTimers(in WZone o, int dt, out uint toTrigger, out uint duration)
  {
    if (o.ToTrigger >= (uint)dt)
    {
      toTrigger = o.ToTrigger - (uint)dt;
      duration = o.DurationLeft;
    }
    else
    {
      toTrigger = 0;
      duration = Sat(o.DurationLeft, dt - (int)o.ToTrigger);
    }
  }

  /// <summary>Decodes a delta written by <see cref="Encode"/> against the same baseline. False for malformed bytes.</summary>
  public static bool Decode(ref ByteReader r, WireSnapshot b, WireSnapshot cur)
  {
    cur.Clear();
    uint tickDelta = r.VarUInt();
    cur.Tick = b.Tick + tickDelta;
    int dt = Math.Max(1, (int)tickDelta);
    int hm = r.Byte();
    cur.Phase = b.Phase;
    cur.RoomKind = b.RoomKind;
    cur.RunViewVersion = b.RunViewVersion;
    cur.RoomTime = b.RoomTime + (uint)dt;
    cur.Objective = b.Objective;
    cur.EnemiesRemaining = b.EnemiesRemaining;
    cur.Vote = b.Vote;
    if ((hm & HPhase) != 0)
    {
      cur.Phase = r.Byte();
      cur.RoomKind = r.Byte();
    }
    if ((hm & HVersion) != 0) cur.RunViewVersion = r.VarUInt();
    if ((hm & HRoomTime) != 0) cur.RoomTime = r.VarUInt();
    if ((hm & HObjective) != 0) cur.Objective = r.Float();
    if ((hm & HEnemies) != 0) cur.EnemiesRemaining = r.VarUInt();
    if ((hm & HVote) != 0) cur.Vote = r.VarUInt();

    int units = r.Count(20_000);
    int prevId = 0;
    for (int i = 0; i < units && r.Ok; i++)
    {
      ref var u = ref cur.AddUnit();
      u.Id = prevId + r.VarInt();
      prevId = u.Id;
      uint m = r.VarUInt();
      if ((m & UNew) != 0)
      {
        WireSnapshot.ReadUnitBody(ref r, ref u);
        u.VX = u.VY = 0;
        continue;
      }
      int bi = b.IndexOfUnit(u.Id);
      if (bi < 0) return false;
      ref readonly var o = ref b.Units[bi];
      u = o;
      u.Id = prevId;
      u.X = Predict(o.X, o.VX, dt);
      u.Y = Predict(o.Y, o.VY, dt);
      if ((m & UPos) != 0)
      {
        u.X = (short)(u.X + r.VarInt());
        u.Y = (short)(u.Y + r.VarInt());
      }
      if ((m & UAngle) != 0) u.Angle = r.Byte();
      if ((m & UHp) != 0) u.Hp = r.VarUInt();
      if ((m & UAction) != 0)
      {
        u.Action = r.Byte();
        u.Bits = r.Byte();
      }
      if ((m & UProgress) != 0)
      {
        u.ActAbility = r.VarInt();
        u.ActProgress = r.Byte();
      }
      if ((m & UStatuses) != 0) u.Statuses = r.VarUInt();
      if ((m & UShield) != 0) u.Shield = r.VarUInt();
      if ((m & UMaxHp) != 0) u.MaxHp = r.VarUInt();
      if ((m & URare) != 0)
      {
        u.Def = r.VarInt();
        u.Packed = r.Byte();
        u.Radius = r.Byte();
        u.Affixes = r.Byte();
        u.Owner = r.Byte();
      }
      // Optional fields the bits say are absent read as zero, as after Parse.
      if ((u.Bits & WUnit.BitAction) == 0)
      {
        u.ActAbility = 0;
        u.ActProgress = 0;
      }
      if ((u.Bits & WUnit.BitShield) == 0) u.Shield = 0;
      if ((u.Bits & WUnit.BitStatuses) == 0) u.Statuses = 0;
      if ((u.Bits & WUnit.BitAffixes) == 0) u.Affixes = 0;
      if ((u.Bits & WUnit.BitOwner) == 0) u.Owner = 0;
      u.VX = Velocity(u.X, o.X, dt);
      u.VY = Velocity(u.Y, o.Y, dt);
    }

    int projectiles = r.Count(50_000);
    prevId = 0;
    for (int i = 0; i < projectiles && r.Ok; i++)
    {
      ref var p = ref cur.AddProjectile();
      p.Id = prevId + r.VarInt();
      prevId = p.Id;
      int m = r.Byte();
      if ((m & PNew) != 0)
      {
        WireSnapshot.ReadProjectileBody(ref r, ref p);
        p.VX = p.VY = 0;
        continue;
      }
      int bi = b.IndexOfProjectile(p.Id);
      if (bi < 0) return false;
      ref readonly var o = ref b.Projectiles[bi];
      p = o;
      p.Id = prevId;
      p.X = Predict(o.X, o.VX, dt);
      p.Y = Predict(o.Y, o.VY, dt);
      if ((m & PPos) != 0)
      {
        p.X = (short)(p.X + r.VarInt());
        p.Y = (short)(p.Y + r.VarInt());
      }
      if ((m & PAngle) != 0) p.Angle = r.Byte();
      if ((m & PRare) != 0)
      {
        p.Packed = r.Byte();
        p.Ability = r.VarInt();
        p.Radius = r.Byte();
      }
      p.VX = Velocity(p.X, o.X, dt);
      p.VY = Velocity(p.Y, o.Y, dt);
    }

    int zones = r.Count(20_000);
    prevId = 0;
    for (int i = 0; i < zones && r.Ok; i++)
    {
      ref var z = ref cur.AddZone();
      z.Id = prevId + r.VarInt();
      prevId = z.Id;
      int m = r.Byte();
      if ((m & ZNew) != 0)
      {
        WireSnapshot.ReadZoneBody(ref r, ref z);
        continue;
      }
      int bi = b.IndexOfZone(z.Id);
      if (bi < 0) return false;
      ref readonly var o = ref b.Zones[bi];
      z = o;
      z.Id = prevId;
      PredictZoneTimers(in o, dt, out z.ToTrigger, out z.DurationLeft);
      if ((m & ZPos) != 0)
      {
        z.X = (short)(o.X + r.VarInt());
        z.Y = (short)(o.Y + r.VarInt());
      }
      if ((m & ZAngle) != 0) z.Angle = r.Byte();
      if ((m & ZTimers) != 0)
      {
        z.ToTrigger = r.VarUInt();
        z.TotalDelay = r.VarUInt();
        z.DurationLeft = r.VarUInt();
      }
      if ((m & ZRare) != 0)
      {
        z.Packed = r.Byte();
        z.Visual = r.Byte();
        z.Radius = r.VarUInt();
        z.Inner = r.VarUInt();
        z.Length = r.VarUInt();
        z.Width = r.VarUInt();
        z.HalfAngle = r.Byte();
        z.Ability = r.VarInt();
      }
    }

    int heroes = r.Count(SimConst.MaxPlayers);
    for (int i = 0; i < heroes && r.Ok; i++)
    {
      ref var h = ref cur.AddHero();
      byte player = r.Byte();
      int m = r.Byte();
      if ((m & HNew) != 0)
      {
        h.Player = player;
        WireSnapshot.ReadHeroBody(ref r, ref h);
        continue;
      }
      int bi = b.IndexOfHero(player);
      if (bi < 0) return false;
      ref readonly var o = ref b.Heroes[bi];
      h = o;
      h.Respawn = Sat(o.Respawn, dt);
      for (int s = 0; s < SimConst.AbilitySlots; s++) h.Cooldowns[2 * s] = Sat(o.Cooldowns[2 * s], dt);
      if ((m & HIdent) != 0)
      {
        h.UnitId = r.VarUInt();
        h.Life = r.Byte();
      }
      if ((m & HRespawn) != 0) h.Respawn = r.VarUInt();
      if ((m & HSpeed) != 0) h.MoveSpeed = r.VarUInt();
      if ((m & HCooldowns) != 0)
        for (int s = 0; s < SimConst.AbilitySlots * 2; s++) h.Cooldowns[s] = r.VarUInt();
    }
    return r.Ok;
  }
}
