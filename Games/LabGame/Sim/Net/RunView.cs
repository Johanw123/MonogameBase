using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>One of the (up to) four portals that open after a room.</summary>
public sealed class DoorView
{
  public RoomKind Kind;
  /// <summary>-1 for the shop.</summary>
  public int EncounterId = -1;
  public int LayoutId = -1;
  public bool Elite;
  public EliteAffix Affixes;
  public RewardType Reward;
  /// <summary>Portal position in the current room.</summary>
  public Vector2 Position;
  /// <summary>Bit per player id standing in this portal.</summary>
  public int VoteMask;

  public DoorView Clone() => (DoorView)MemberwiseClone();

  public void Write(ByteWriter w)
  {
    w.Byte((byte)Kind);
    w.VarInt(EncounterId);
    w.VarInt(LayoutId);
    w.Bool(Elite);
    w.Byte((byte)Affixes);
    w.Byte((byte)Reward);
    w.Pos(Position);
    w.Byte((byte)VoteMask);
  }

  public static DoorView Read(ref ByteReader r) => new()
  {
    Kind = (RoomKind)r.Byte(),
    EncounterId = r.VarInt(),
    LayoutId = r.VarInt(),
    Elite = r.Bool(),
    Affixes = (EliteAffix)r.Byte(),
    Reward = (RewardType)r.Byte(),
    Position = r.Pos(),
    VoteMask = r.Byte(),
  };
}

/// <summary>Per-player run totals, updated when rooms end.</summary>
public struct PlayerStats
{
  public float DamageDealt;
  public float DamageTaken;
  public int Kills;
  public int Deaths;
}

public sealed class PlayerView
{
  public int PlayerId;
  public string Name = "";
  public bool Connected = true;
  public bool Ready;
  /// <summary>The hero's unit id in snapshots (0 when none).</summary>
  public int HeroUnitId;
  /// <summary>Hero, gold, lives, gems and sockets, relics, shards, legendaries.</summary>
  public PlayerBuild Build = new();
  /// <summary>Pending "pick one" rewards, oldest first.</summary>
  public readonly List<RewardOffer> Offers = new();
  /// <summary>This player's shop stock (shop rooms only).</summary>
  public readonly List<ShopItem> Shop = new();
  public int RerollCost;
  public PlayerStats Stats;

  /// <summary>Computes current ability numbers for tooltips (same code as the sim).</summary>
  public SlotStats[]? ComputeSlots() => Build.Hero != null ? BuildCalc.ComputeAll(Build) : null;
}

/// <summary>
/// The slow-changing run state. The host builds a new instance whenever something changes and
/// bumps <see cref="Version"/>; snapshots carry the current version so clients know when to
/// fetch or apply a new one. Instances are immutable once published.
/// </summary>
public sealed class RunView
{
  public int Version;
  public ulong Seed;
  public RunPhase Phase;
  public RoomKind RoomKind;
  public int Act;
  /// <summary>1-4 for combat rooms of the act, 0 for the entrance.</summary>
  public int RoomInAct;
  /// <summary>Rooms entered so far in the run.</summary>
  public int RoomNumber;
  public int LayoutId = -1;
  public int EncounterId = -1;
  public bool Elite;
  public EliteAffix Affixes;
  public RewardType RoomReward;
  /// <summary>Label for the snapshot's objective value (hook rooms, "Horde"), empty when none.</summary>
  public string ObjectiveLabel = "";
  /// <summary>What the objective value counts up to (horde rooms: "Horde 312/900" has 900), 0 when it is not a count of a known total.</summary>
  public int ObjectiveTotal;
  public readonly List<DoorView> Doors = new();
  public readonly List<PlayerView> Players = new();

  public PlayerView? Player(int playerId)
  {
    foreach (var p in Players)
      if (p.PlayerId == playerId) return p;
    return null;
  }

  public RoomLayoutDef? Layout => Content.Layouts.Get(LayoutId);
  public EncounterDef? Encounter => Content.Encounters.Get(EncounterId);

  public void Write(ByteWriter w)
  {
    w.VarUInt((uint)Version);
    w.ULong(Seed);
    w.Byte((byte)Phase);
    w.Byte((byte)RoomKind);
    w.VarInt(Act);
    w.VarInt(RoomInAct);
    w.VarInt(RoomNumber);
    w.VarInt(LayoutId);
    w.VarInt(EncounterId);
    w.Bool(Elite);
    w.Byte((byte)Affixes);
    w.Byte((byte)RoomReward);
    w.String(ObjectiveLabel);
    w.VarUInt((uint)Math.Max(0, ObjectiveTotal));
    w.VarUInt((uint)Doors.Count);
    foreach (var d in Doors) d.Write(w);
    w.VarUInt((uint)Players.Count);
    foreach (var p in Players)
    {
      w.Byte((byte)p.PlayerId);
      w.String(p.Name);
      w.Bool(p.Connected);
      w.Bool(p.Ready);
      w.VarUInt((uint)p.HeroUnitId);
      p.Build.Write(w);
      w.VarUInt((uint)p.Offers.Count);
      foreach (var o in p.Offers) o.Write(w);
      w.VarUInt((uint)p.Shop.Count);
      foreach (var s in p.Shop) s.Write(w);
      w.VarInt(p.RerollCost);
      w.Float(p.Stats.DamageDealt);
      w.Float(p.Stats.DamageTaken);
      w.VarInt(p.Stats.Kills);
      w.VarInt(p.Stats.Deaths);
    }
  }

  /// <summary>Reads a run view; null for malformed bytes.</summary>
  public static RunView? Read(ref ByteReader r)
  {
    var v = new RunView
    {
      Version = (int)r.VarUInt(),
      Seed = r.ULong(),
      Phase = (RunPhase)r.Byte(),
      RoomKind = (RoomKind)r.Byte(),
      Act = r.VarInt(),
      RoomInAct = r.VarInt(),
      RoomNumber = r.VarInt(),
      LayoutId = r.VarInt(),
      EncounterId = r.VarInt(),
      Elite = r.Bool(),
      Affixes = (EliteAffix)r.Byte(),
      RoomReward = (RewardType)r.Byte(),
      ObjectiveLabel = r.String(),
      ObjectiveTotal = (int)Math.Min(r.VarUInt(), int.MaxValue),
    };
    int doors = r.Count(8);
    for (int i = 0; i < doors; i++) v.Doors.Add(DoorView.Read(ref r));
    int players = r.Count(SimConst.MaxPlayers);
    for (int i = 0; i < players && r.Ok; i++)
    {
      var p = new PlayerView
      {
        PlayerId = r.Byte(),
        Name = r.String(64),
        Connected = r.Bool(),
        Ready = r.Bool(),
        HeroUnitId = (int)r.VarUInt(),
      };
      p.Build = PlayerBuild.Read(ref r);
      int offers = r.Count(64);
      for (int k = 0; k < offers; k++) p.Offers.Add(RewardOffer.Read(ref r));
      int shop = r.Count(32);
      for (int k = 0; k < shop; k++) p.Shop.Add(ShopItem.Read(ref r));
      p.RerollCost = r.VarInt();
      p.Stats.DamageDealt = r.Float();
      p.Stats.DamageTaken = r.Float();
      p.Stats.Kills = r.VarInt();
      p.Stats.Deaths = r.VarInt();
      v.Players.Add(p);
    }
    return r.Ok ? v : null;
  }
}
