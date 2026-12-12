using System;
using System.Text;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>What a reward or shop card shows; built once per offer and build revision.</summary>
public sealed class CardText
{
  public string Kind = "";
  public string Title = "";
  public string Body = "";
  public string? Footer;
  public Color Accent = Color.White;
  public CardIcon Icon;
  public int DefId = -1;
  public int Level;
  public int Slot = -1;
  /// <summary>The card fits none of the hero's abilities (gems) or is otherwise of no use.</summary>
  public bool Useless;
}

public enum CardIcon : byte
{
  None,
  Stat,
  Gem,
  Relic,
  Ability,
  Gold,
  Heal,
  Life,
}

/// <summary>Builds <see cref="CardText"/> for reward options and shop items from the defs and the player's build.</summary>
public static class Cards
{
  private static readonly StringBuilder Builder = new();

  public static CardText ForOption(in RewardOption option, BuildCache cache)
  {
    var hero = cache.Hero;
    var card = new CardText { Title = option.Describe(hero) };
    switch (option.Kind)
    {
      case RewardOptionKind.Gem:
        Gem(card, option.DefId, option.Level, hero);
        break;
      case RewardOptionKind.Relic:
        Relic(card, option.DefId);
        break;
      case RewardOptionKind.Shard:
        Shard(card, option.Shard, cache);
        break;
      case RewardOptionKind.Socket:
      {
        card.Kind = "Socket";
        card.Icon = CardIcon.Ability;
        card.Slot = option.Slot;
        card.Accent = new Color(150, 200, 255);
        var ability = hero != null && (uint)option.Slot < SimConst.AbilitySlots ? hero.Abilities[option.Slot] : null;
        int now = cache.Build != null && (uint)option.Slot < SimConst.AbilitySlots ? cache.Build.SocketCounts[option.Slot] : 0;
        card.Title = ability?.Name ?? "Ability";
        card.Body = $"One more support gem socket.\nSockets: {now} » {Math.Min(now + 1, SimConst.MaxSockets)}";
        break;
      }
      case RewardOptionKind.Legendary:
      {
        var legendary = Content.Legendaries.Get(option.DefId);
        card.Kind = "Legendary";
        card.Icon = CardIcon.Ability;
        card.Accent = Palette.Legendary;
        card.Slot = legendary?.Slot ?? -1;
        var ability = hero != null && legendary != null && (uint)legendary.Slot < SimConst.AbilitySlots ? hero.Abilities[legendary.Slot] : null;
        card.Body = (legendary?.Description ?? "");
        card.Footer = ability != null ? "Reworks " + ability.Name : null;
        break;
      }
      case RewardOptionKind.Gold:
        card.Kind = "Gold";
        card.Icon = CardIcon.Gold;
        card.Accent = Palette.Gold;
        card.Body = "Spend it in shops on gems, relics and lives.";
        break;
      default:
        card.Kind = option.Kind.ToString();
        break;
    }
    return card;
  }

  public static CardText ForShopItem(in ShopItem item, BuildCache cache)
  {
    var hero = cache.Hero;
    var card = new CardText { Title = item.Describe(hero) };
    switch (item.Kind)
    {
      case ShopItemKind.Gem:
        Gem(card, item.DefId, item.Level, hero);
        break;
      case ShopItemKind.Relic:
        Relic(card, item.DefId);
        break;
      case ShopItemKind.Shard:
        Shard(card, item.Shard, cache);
        break;
      case ShopItemKind.Heal:
        card.Kind = "Healing";
        card.Icon = CardIcon.Heal;
        card.Accent = Palette.Heal;
        card.Body = "Restores half of your max HP right away.";
        break;
      case ShopItemKind.ExtraLife:
        card.Kind = "Life";
        card.Icon = CardIcon.Life;
        card.Accent = new Color(240, 90, 110);
        card.Body = "One more respawn this run.";
        break;
      case ShopItemKind.Socket:
        card.Kind = "Socket";
        card.Icon = CardIcon.Ability;
        card.Accent = new Color(150, 200, 255);
        card.Body = "Choose one of your abilities to get another support gem socket.";
        break;
      default:
        card.Kind = item.Kind.ToString();
        break;
    }
    return card;
  }

  private static void Gem(CardText card, int defId, int level, HeroDef? hero)
  {
    var gem = Content.Gems.Get(defId);
    card.Kind = "Support gem";
    card.Icon = CardIcon.Gem;
    card.DefId = defId;
    card.Level = level;
    if (gem == null)
    {
      card.Body = "Unknown gem.";
      return;
    }
    card.Title = gem.Name + " " + Texts.Level(level);
    card.Accent = Gfx.Rgba(gem.Color);
    card.Body = Texts.GemBody(gem, level);
    card.Footer = Texts.GemFitsLine(gem, hero);
    card.Useless = hero != null && !Texts.GemFitsAny(gem, hero);
  }

  private static void Relic(CardText card, int defId)
  {
    var relic = Content.Relics.Get(defId);
    card.Kind = "Relic";
    card.Icon = CardIcon.Relic;
    card.DefId = defId;
    card.Accent = relic != null ? Gfx.Rgba(relic.Color) : Color.White;
    card.Body = relic?.Description ?? "Unknown relic.";
  }

  private static void Shard(CardText card, in Shard shard, BuildCache cache)
  {
    card.Kind = "Upgrade";
    card.Icon = CardIcon.Stat;
    card.DefId = (int)shard.Stat;
    card.Accent = new Color(120, 230, 200);
    var hero = cache.Hero;
    var build = cache.Build;
    if (shard.Kind != ShardKind.Stat && hero != null && (uint)shard.Slot < SimConst.AbilitySlots)
    {
      card.Icon = CardIcon.Ability;
      card.Slot = shard.Slot;
    }
    card.Body = Preview(shard, cache) ?? "";
    if (build == null || hero == null) return;
  }

  /// <summary>"Damage: 40 » 46" for a shard on this build, or null when it cannot be computed.</summary>
  public static string? Preview(in Shard shard, BuildCache cache)
  {
    var hero = cache.Hero;
    var build = cache.Build;
    if (hero == null || build == null) return null;
    var after = build.Clone();
    after.Shards.Add(shard);
    switch (shard.Kind)
    {
      case ShardKind.AbilityValue:
      {
        var def = (uint)shard.Slot < SimConst.AbilitySlots ? hero.Abilities[shard.Slot] : null;
        if (def == null || (uint)shard.ValueIndex >= (uint)def.Values.Count) return null;
        var value = def.Values[shard.ValueIndex];
        float before = cache.Slot(shard.Slot)?.V(shard.ValueIndex) ?? value.Base;
        var stats = new StatBlock();
        BuildCalc.ComputeHeroStats(hero, after, stats);
        float next = BuildCalc.ComputeSlot(hero, after, stats, shard.Slot).V(shard.ValueIndex);
        return Builder.Clear().Append(value.Label).Append(": ")
          .Append(AbilityText.FormatValue(value.Kind, before)).Append(" » ").Append(AbilityText.FormatValue(value.Kind, next)).ToString();
      }
      case ShardKind.AbilityCooldown:
      {
        var def = (uint)shard.Slot < SimConst.AbilitySlots ? hero.Abilities[shard.Slot] : null;
        if (def == null) return null;
        float before = cache.Slot(shard.Slot)?.Cooldown ?? def.Cooldown;
        var stats = new StatBlock();
        BuildCalc.ComputeHeroStats(hero, after, stats);
        float next = BuildCalc.ComputeSlot(hero, after, stats, shard.Slot).Cooldown;
        return Builder.Clear().Append("Cooldown: ")
          .Append(AbilityText.Seconds(before)).Append(" » ").Append(AbilityText.Seconds(next)).ToString();
      }
      default:
      {
        var stats = new StatBlock();
        BuildCalc.ComputeHeroStats(hero, after, stats);
        float before = cache.Stats[shard.Stat];
        float next = stats[shard.Stat];
        return Builder.Clear().Append(StatBlock.Label(shard.Stat)).Append(": ")
          .Append(Texts.Stat(shard.Stat, before)).Append(" » ").Append(Texts.Stat(shard.Stat, next)).ToString();
      }
    }
  }

  /// <summary>Draws a card's icon centred at <paramref name="center"/>.</summary>
  public static void DrawIcon(Ui ui, CardText card, Vector2 center, float size, HeroDef? hero)
  {
    switch (card.Icon)
    {
      case CardIcon.Gem:
        Icons.Gem(ui, center, size * 0.5f, Content.Gems.Get(card.DefId), card.Level);
        break;
      case CardIcon.Relic:
        Icons.Relic(ui, center, size * 0.5f, Content.Relics.Get(card.DefId));
        break;
      case CardIcon.Ability:
        if (hero != null && (uint)card.Slot < SimConst.AbilitySlots && hero.Abilities[card.Slot] is { } ability)
          Icons.Ability(ui, UiRect.Centered(center, size, size), ability);
        else Art.Symbol(ui, "socket", UiRect.Centered(center, size, size), Color.White);
        break;
      case CardIcon.Stat:
        var key = (StatId)card.DefId switch
        {
          StatId.MaxHp => "life",
          StatId.HpRegen or StatId.HealingReceived => "heal",
          StatId.MoveSpeed => "gem.tailwind",
          StatId.AttackDamage => "gem.keen",
          StatId.AttackSpeed => "gem.quickening",
          StatId.CooldownReduction or StatId.DurationBonus => "gem.lingering",
          StatId.CritChance or StatId.CritMultiplier => "gem.impact",
          StatId.Lifesteal => "gem.siphon",
          StatId.DamageReduction => "relic.stoneplate",
          StatId.AreaBonus => "gem.widening",
          StatId.ProjectileSpeed => "gem.piercing",
          StatId.ExtraProjectiles => "gem.splitshot",
          StatId.GoldFind => "relic.coin",
          _ => "gem.overcharge"
        };
        Art.Symbol(ui, key, UiRect.Centered(center, size, size), Color.White);
        break;
      case CardIcon.Gold:
        Icons.Coin(ui, center, size * 0.4f);
        break;
      case CardIcon.Heal:
        Art.Symbol(ui, "heal", UiRect.Centered(center, size, size), Color.White);
        break;
      case CardIcon.Life:
        Icons.Life(ui, center, size * 0.8f, true);
        break;
    }
  }
}
