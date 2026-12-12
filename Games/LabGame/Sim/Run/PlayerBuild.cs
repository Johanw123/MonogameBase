using System;
using System.Collections.Generic;
using System.Globalization;

namespace LabGame.Sim;

/// <summary>A support gem the player owns.</summary>
public sealed class GemItem
{
  public int Uid;
  public int GemId;
  public int Level = 1;

  public GemDef? Def => Content.Gems.Get(GemId);
  public GemItem Clone() => new() { Uid = Uid, GemId = GemId, Level = Level };
}

public enum ShardKind : byte
{
  /// <summary>+Amount (fraction, or whole units for Count values) to one named value of one ability.</summary>
  AbilityValue,
  /// <summary>-Amount (fraction) cooldown of one ability.</summary>
  AbilityCooldown,
  /// <summary>A hero stat modifier.</summary>
  Stat,
}

/// <summary>A minor upgrade, generated from an ability's named values or from hero stats.</summary>
public struct Shard : IEquatable<Shard>
{
  public ShardKind Kind;
  public int Slot;
  public int ValueIndex;
  public StatId Stat;
  public ModKind Mod;
  public float Amount;

  public readonly string Describe(HeroDef? hero)
  {
    var inv = CultureInfo.InvariantCulture;
    switch (Kind)
    {
      case ShardKind.AbilityValue:
      {
        var ability = hero != null && (uint)Slot < SimConst.AbilitySlots ? hero.Abilities[Slot] : null;
        if (ability == null || (uint)ValueIndex >= (uint)ability.Values.Count) return "Ability upgrade";
        var v = ability.Values[ValueIndex];
        string amount = v.Kind == ValueKind.Count ? "+" + Amount.ToString("0", inv) : "+" + (Amount * 100f).ToString("0", inv) + "%";
        return $"{ability.Name}: {amount} {v.Label.ToLowerInvariant()}";
      }
      case ShardKind.AbilityCooldown:
      {
        var ability = hero != null && (uint)Slot < SimConst.AbilitySlots ? hero.Abilities[Slot] : null;
        return $"{ability?.Name ?? "Ability"}: -{(Amount * 100f).ToString("0", inv)}% cooldown";
      }
      default:
      {
        bool percent = Mod != ModKind.Flat || Stat is StatId.CritChance or StatId.DamageReduction or StatId.Lifesteal or StatId.CooldownReduction or StatId.AreaBonus or StatId.DurationBonus;
        string amount = percent ? (Amount * 100f).ToString("0", inv) + "%" : Amount.ToString("0.#", inv);
        return $"+{amount} {StatBlock.Label(Stat).ToLowerInvariant()}";
      }
    }
  }

  public readonly void Write(ByteWriter w)
  {
    w.Byte((byte)Kind);
    w.Byte((byte)Slot);
    w.Byte((byte)ValueIndex);
    w.Byte((byte)Stat);
    w.Byte((byte)Mod);
    w.Float(Amount);
  }

  public static Shard Read(ref ByteReader r) => new()
  {
    Kind = (ShardKind)r.Byte(),
    Slot = r.Byte(),
    ValueIndex = r.Byte(),
    Stat = (StatId)r.Byte(),
    Mod = (ModKind)r.Byte(),
    Amount = r.Float(),
  };

  public readonly bool Equals(Shard o) => Kind == o.Kind && Slot == o.Slot && ValueIndex == o.ValueIndex && Stat == o.Stat && Mod == o.Mod && Amount == o.Amount;
  public override readonly bool Equals(object? obj) => obj is Shard o && Equals(o);
  public override readonly int GetHashCode() => HashCode.Combine(Kind, Slot, ValueIndex, Stat, Mod, Amount);
}

/// <summary>
/// A player's persistent build for the run: hero, gold, lives, gems and sockets, relics, shards
/// and legendaries. The host owns the authoritative copy; <see cref="RunView"/> carries clones.
/// <see cref="BuildCalc"/> turns it into numbers.
/// </summary>
public sealed class PlayerBuild
{
  public int HeroId = -1;
  public int Gold;
  public int Lives = SimConst.StartingLives;
  public readonly List<GemItem> Gems = new();
  public readonly int[] SocketCounts = new int[SimConst.AbilitySlots];
  /// <summary>Gem uid per [slot * MaxSockets + socket]; 0 = empty.</summary>
  public readonly int[] Sockets = new int[SimConst.AbilitySlots * SimConst.MaxSockets];
  public readonly List<int> Relics = new();
  public readonly List<Shard> Shards = new();
  public readonly List<int> Legendaries = new();
  public int NextGemUid = 1;

  public PlayerBuild()
  {
    Array.Fill(SocketCounts, 1);
  }

  public HeroDef? Hero => Content.Heroes.Get(HeroId);

  public int SocketedGem(int slot, int socket) =>
    (uint)slot < SimConst.AbilitySlots && (uint)socket < SimConst.MaxSockets ? Sockets[slot * SimConst.MaxSockets + socket] : 0;

  public GemItem? FindGem(int uid)
  {
    if (uid == 0) return null;
    foreach (var g in Gems)
      if (g.Uid == uid) return g;
    return null;
  }

  /// <summary>Where a gem is socketed, or false.</summary>
  public bool FindSocket(int uid, out int slot, out int socket)
  {
    for (int i = 0; i < Sockets.Length; i++)
    {
      if (Sockets[i] != uid || uid == 0) continue;
      slot = i / SimConst.MaxSockets;
      socket = i % SimConst.MaxSockets;
      return true;
    }
    slot = socket = -1;
    return false;
  }

  public GemItem AddGem(int gemId, int level)
  {
    var gem = new GemItem { Uid = NextGemUid++, GemId = gemId, Level = Math.Clamp(level, 1, SimConst.MaxGemLevel) };
    Gems.Add(gem);
    return gem;
  }

  public LegendaryDef? LegendaryForSlot(int slot)
  {
    foreach (int id in Legendaries)
    {
      var l = Content.Legendaries.Get(id);
      if (l != null && l.Slot == slot) return l;
    }
    return null;
  }

  public PlayerBuild Clone()
  {
    var c = new PlayerBuild { HeroId = HeroId, Gold = Gold, Lives = Lives, NextGemUid = NextGemUid };
    foreach (var g in Gems) c.Gems.Add(g.Clone());
    Array.Copy(SocketCounts, c.SocketCounts, SocketCounts.Length);
    Array.Copy(Sockets, c.Sockets, Sockets.Length);
    c.Relics.AddRange(Relics);
    c.Shards.AddRange(Shards);
    c.Legendaries.AddRange(Legendaries);
    return c;
  }

  public void Write(ByteWriter w)
  {
    w.VarInt(HeroId);
    w.VarInt(Gold);
    w.VarInt(Lives);
    w.VarInt(NextGemUid);
    w.VarUInt((uint)Gems.Count);
    foreach (var g in Gems)
    {
      w.VarInt(g.Uid);
      w.VarInt(g.GemId);
      w.Byte((byte)g.Level);
    }
    for (int i = 0; i < SocketCounts.Length; i++) w.Byte((byte)SocketCounts[i]);
    for (int i = 0; i < Sockets.Length; i++) w.VarInt(Sockets[i]);
    w.VarUInt((uint)Relics.Count);
    foreach (int r in Relics) w.VarInt(r);
    w.VarUInt((uint)Shards.Count);
    foreach (var s in Shards) s.Write(w);
    w.VarUInt((uint)Legendaries.Count);
    foreach (int l in Legendaries) w.VarInt(l);
  }

  public static PlayerBuild Read(ref ByteReader r)
  {
    var b = new PlayerBuild
    {
      HeroId = r.VarInt(),
      Gold = r.VarInt(),
      Lives = r.VarInt(),
      NextGemUid = r.VarInt(),
    };
    int gems = r.Count(1024);
    for (int i = 0; i < gems; i++) b.Gems.Add(new GemItem { Uid = r.VarInt(), GemId = r.VarInt(), Level = r.Byte() });
    for (int i = 0; i < b.SocketCounts.Length; i++) b.SocketCounts[i] = r.Byte();
    for (int i = 0; i < b.Sockets.Length; i++) b.Sockets[i] = r.VarInt();
    int relics = r.Count(1024);
    for (int i = 0; i < relics; i++) b.Relics.Add(r.VarInt());
    int shards = r.Count(4096);
    for (int i = 0; i < shards; i++) b.Shards.Add(Shard.Read(ref r));
    int legendaries = r.Count(64);
    for (int i = 0; i < legendaries; i++) b.Legendaries.Add(r.VarInt());
    return b;
  }
}
