using System;
using System.Collections.Generic;

namespace LabGame.Sim;

public enum RewardOptionKind : byte
{
  Gem,
  Shard,
  Relic,
  /// <summary>+1 socket on ability <see cref="RewardOption.Slot"/>.</summary>
  Socket,
  Legendary,
  Gold,
}

/// <summary>One choice inside a <see cref="RewardOffer"/>.</summary>
public struct RewardOption : IEquatable<RewardOption>
{
  public RewardOptionKind Kind;
  /// <summary>Gem, relic or legendary def id.</summary>
  public int DefId;
  public int Level;
  public int Slot;
  public Shard Shard;
  public int Gold;

  public readonly string Describe(HeroDef? hero) => Kind switch
  {
    RewardOptionKind.Gem => $"{Content.Gems.Get(DefId)?.Name ?? "Gem"} (level {Level})",
    RewardOptionKind.Relic => Content.Relics.Get(DefId)?.Name ?? "Relic",
    RewardOptionKind.Legendary => Content.Legendaries.Get(DefId)?.Name ?? "Legendary",
    RewardOptionKind.Socket => $"+1 socket: {(hero != null && (uint)Slot < SimConst.AbilitySlots ? hero.Abilities[Slot].Name : "ability")}",
    RewardOptionKind.Shard => Shard.Describe(hero),
    RewardOptionKind.Gold => $"{Gold} gold",
    _ => Kind.ToString(),
  };

  public readonly void Write(ByteWriter w)
  {
    w.Byte((byte)Kind);
    w.VarInt(DefId);
    w.Byte((byte)Level);
    w.Byte((byte)Slot);
    Shard.Write(w);
    w.VarInt(Gold);
  }

  public static RewardOption Read(ref ByteReader r) => new()
  {
    Kind = (RewardOptionKind)r.Byte(),
    DefId = r.VarInt(),
    Level = r.Byte(),
    Slot = r.Byte(),
    Shard = Shard.Read(ref r),
    Gold = r.VarInt(),
  };

  public readonly bool Equals(RewardOption o) =>
    Kind == o.Kind && DefId == o.DefId && Level == o.Level && Slot == o.Slot && Shard.Equals(o.Shard) && Gold == o.Gold;
  public override readonly bool Equals(object? obj) => obj is RewardOption o && Equals(o);
  public override readonly int GetHashCode() => HashCode.Combine(Kind, DefId, Level, Slot, Gold);
}

/// <summary>A pending "pick one" reward for one player. Never blocks the party.</summary>
public sealed class RewardOffer
{
  public int OfferId;
  public RewardType Type;
  public bool Elite;
  public readonly List<RewardOption> Options = new();

  public RewardOffer Clone()
  {
    var c = new RewardOffer { OfferId = OfferId, Type = Type, Elite = Elite };
    c.Options.AddRange(Options);
    return c;
  }

  public void Write(ByteWriter w)
  {
    w.VarInt(OfferId);
    w.Byte((byte)Type);
    w.Bool(Elite);
    w.VarUInt((uint)Options.Count);
    foreach (var o in Options) o.Write(w);
  }

  public static RewardOffer Read(ref ByteReader r)
  {
    var offer = new RewardOffer { OfferId = r.VarInt(), Type = (RewardType)r.Byte(), Elite = r.Bool() };
    int n = r.Count(16);
    for (int i = 0; i < n; i++) offer.Options.Add(RewardOption.Read(ref r));
    return offer;
  }
}

public enum ShopItemKind : byte
{
  Gem,
  Relic,
  /// <summary>Restores half of max HP.</summary>
  Heal,
  ExtraLife,
  /// <summary>Gives a socket offer (pick the ability).</summary>
  Socket,
  Shard,
}

public struct ShopItem : IEquatable<ShopItem>
{
  public ShopItemKind Kind;
  public int DefId;
  public int Level;
  public int Price;
  public bool Sold;
  public Shard Shard;

  public readonly string Describe(HeroDef? hero) => Kind switch
  {
    ShopItemKind.Gem => $"{Content.Gems.Get(DefId)?.Name ?? "Gem"} (level {Level})",
    ShopItemKind.Relic => Content.Relics.Get(DefId)?.Name ?? "Relic",
    ShopItemKind.Heal => "Restore 50% HP",
    ShopItemKind.ExtraLife => "Extra life",
    ShopItemKind.Socket => "+1 socket",
    ShopItemKind.Shard => Shard.Describe(hero),
    _ => Kind.ToString(),
  };

  public readonly void Write(ByteWriter w)
  {
    w.Byte((byte)Kind);
    w.VarInt(DefId);
    w.Byte((byte)Level);
    w.VarInt(Price);
    w.Bool(Sold);
    Shard.Write(w);
  }

  public static ShopItem Read(ref ByteReader r) => new()
  {
    Kind = (ShopItemKind)r.Byte(),
    DefId = r.VarInt(),
    Level = r.Byte(),
    Price = r.VarInt(),
    Sold = r.Bool(),
    Shard = Shard.Read(ref r),
  };

  public readonly bool Equals(ShopItem o) =>
    Kind == o.Kind && DefId == o.DefId && Level == o.Level && Price == o.Price && Sold == o.Sold && Shard.Equals(o.Shard);
  public override readonly bool Equals(object? obj) => obj is ShopItem o && Equals(o);
  public override readonly int GetHashCode() => HashCode.Combine(Kind, DefId, Level, Price, Sold);
}

/// <summary>Rolls reward offers and shop stock from the run's RNG.</summary>
public static class RewardRoller
{
  public static RewardOffer Gems(Rng rng, PlayerBuild build, int count, int level)
  {
    var offer = new RewardOffer { Type = RewardType.Gem };
    var hero = build.Hero;
    var candidates = new List<GemDef>();
    foreach (var g in Content.Gems.All)
      if (hero == null || FitsAny(g, hero)) candidates.Add(g);
    for (int i = 0; i < count && candidates.Count > 0; i++)
    {
      var gem = PickWeighted(rng, candidates, static g => g.Weight);
      candidates.Remove(gem);
      offer.Options.Add(new RewardOption { Kind = RewardOptionKind.Gem, DefId = gem.Id, Level = level });
    }
    return offer;
  }

  public static bool FitsAny(GemDef gem, HeroDef hero)
  {
    foreach (var a in hero.Abilities)
      if (gem.Fits(a.Tags)) return true;
    return false;
  }

  public static RewardOffer Relics(Rng rng, PlayerBuild build, int count)
  {
    var offer = new RewardOffer { Type = RewardType.Relic };
    var candidates = new List<RelicDef>();
    foreach (var r in Content.Relics.All)
      if (!build.Relics.Contains(r.Id)) candidates.Add(r);
    for (int i = 0; i < count && candidates.Count > 0; i++)
    {
      var relic = PickWeighted(rng, candidates, static r => r.Weight);
      candidates.Remove(relic);
      offer.Options.Add(new RewardOption { Kind = RewardOptionKind.Relic, DefId = relic.Id });
    }
    return offer;
  }

  public static RewardOffer Shards(Rng rng, PlayerBuild build, int count, bool elite)
  {
    var offer = new RewardOffer { Type = RewardType.Shard, Elite = elite };
    var hero = build.Hero;
    for (int i = 0; i < count; i++)
    {
      Shard shard = default;
      bool unique = false;
      for (int attempt = 0; attempt < 8 && !unique; attempt++)
      {
        shard = (i == count - 1 || hero == null) ? StatShard(rng, elite) : AbilityShard(rng, hero, elite);
        unique = true;
        foreach (var o in offer.Options)
          if (o.Shard.Kind == shard.Kind && o.Shard.Slot == shard.Slot && o.Shard.ValueIndex == shard.ValueIndex && o.Shard.Stat == shard.Stat) unique = false;
      }
      offer.Options.Add(new RewardOption { Kind = RewardOptionKind.Shard, Shard = shard });
    }
    return offer;
  }

  /// <summary>A shard for a random named value (or the cooldown) of a random ability.</summary>
  public static Shard AbilityShard(Rng rng, HeroDef hero, bool elite)
  {
    float bonus = elite ? 1.6f : 1f;
    int slot = rng.Next(10) < 2 ? 0 : 1 + rng.Next(SimConst.AbilitySlots - 1);
    var ability = hero.Abilities[slot];
    int shardable = 0;
    foreach (var v in ability.Values)
      if (v.Shardable) shardable++;
    if (shardable == 0 || (ability.Cooldown >= 2f && rng.Next(shardable + 1) == 0))
      return new Shard { Kind = ShardKind.AbilityCooldown, Slot = slot, Amount = 0.08f * bonus };
    int pick = rng.Next(shardable);
    for (int i = 0; i < ability.Values.Count; i++)
    {
      var v = ability.Values[i];
      if (!v.Shardable || pick-- != 0) continue;
      float amount = v.Kind switch
      {
        ValueKind.Damage => 0.12f,
        ValueKind.Heal => 0.12f,
        ValueKind.Area => 0.1f,
        ValueKind.Duration => 0.15f,
        ValueKind.Count => 1f,
        _ => 0.1f,
      };
      if (v.Kind != ValueKind.Count) amount *= bonus;
      return new Shard { Kind = ShardKind.AbilityValue, Slot = slot, ValueIndex = i, Amount = amount };
    }
    return new Shard { Kind = ShardKind.AbilityCooldown, Slot = slot, Amount = 0.08f * bonus };
  }

  private static readonly (StatId Stat, ModKind Mod, float Amount)[] StatShards =
  {
    (StatId.MaxHp, ModKind.Flat, 60f),
    (StatId.HpRegen, ModKind.Flat, 1.5f),
    (StatId.MoveSpeed, ModKind.Increased, 0.04f),
    (StatId.AttackSpeed, ModKind.Increased, 0.07f),
    (StatId.AttackDamage, ModKind.Increased, 0.07f),
    (StatId.AbilityPower, ModKind.Increased, 0.07f),
    (StatId.CritChance, ModKind.Flat, 0.04f),
    (StatId.DamageReduction, ModKind.Flat, 0.03f),
    (StatId.CooldownReduction, ModKind.Flat, 0.04f),
    (StatId.Lifesteal, ModKind.Flat, 0.02f),
    (StatId.AreaBonus, ModKind.Flat, 0.08f),
  };

  public static Shard StatShard(Rng rng, bool elite)
  {
    var s = StatShards[rng.Next(StatShards.Length)];
    return new Shard { Kind = ShardKind.Stat, Stat = s.Stat, Mod = s.Mod, Amount = s.Amount * (elite ? 1.6f : 1f) };
  }

  public static RewardOffer Sockets(PlayerBuild build)
  {
    var offer = new RewardOffer { Type = RewardType.Socket };
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
      if (build.SocketCounts[slot] < SimConst.MaxSockets)
        offer.Options.Add(new RewardOption { Kind = RewardOptionKind.Socket, Slot = slot });
    return offer;
  }

  public static RewardOffer Legendaries(Rng rng, PlayerBuild build, int count)
  {
    var offer = new RewardOffer { Type = RewardType.Legendary };
    var hero = build.Hero;
    if (hero == null) return offer;
    var candidates = new List<LegendaryDef>();
    foreach (var l in hero.Legendaries)
      if (!build.Legendaries.Contains(l.Id) && build.LegendaryForSlot(l.Slot) == null) candidates.Add(l);
    for (int i = 0; i < count && candidates.Count > 0; i++)
    {
      var l = candidates[rng.Next(candidates.Count)];
      candidates.Remove(l);
      offer.Options.Add(new RewardOption { Kind = RewardOptionKind.Legendary, DefId = l.Id, Slot = l.Slot });
    }
    return offer;
  }

  public static void RollShop(Rng rng, PlayerBuild build, List<ShopItem> into)
  {
    into.Clear();
    var gems = Gems(rng, build, 3, 1);
    foreach (var o in gems.Options)
    {
      int level = rng.Chance(0.2f) ? 2 : 1;
      into.Add(new ShopItem { Kind = ShopItemKind.Gem, DefId = o.DefId, Level = level, Price = level == 1 ? 90 : 170 });
    }
    var relics = Relics(rng, build, 2);
    foreach (var o in relics.Options)
      into.Add(new ShopItem { Kind = ShopItemKind.Relic, DefId = o.DefId, Price = Content.Relics[o.DefId].Price });
    var hero = build.Hero;
    into.Add(new ShopItem { Kind = ShopItemKind.Shard, Shard = hero != null ? AbilityShard(rng, hero, true) : StatShard(rng, true), Price = 80 });
    into.Add(new ShopItem { Kind = ShopItemKind.Heal, Price = 60 });
    into.Add(new ShopItem { Kind = ShopItemKind.ExtraLife, Price = 160 });
    into.Add(new ShopItem { Kind = ShopItemKind.Socket, Price = 120 });
  }

  public static T PickWeighted<T>(Rng rng, List<T> items, Func<T, float> weight)
  {
    float total = 0f;
    foreach (var item in items) total += MathF.Max(0f, weight(item));
    float roll = rng.NextFloat() * total;
    foreach (var item in items)
    {
      roll -= MathF.Max(0f, weight(item));
      if (roll < 0f) return item;
    }
    return items[items.Count - 1];
  }
}
