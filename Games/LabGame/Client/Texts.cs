using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LabGame.Client;

/// <summary>
/// Player-facing text built from the defs, cached so menus that redraw every frame do not
/// allocate. Everything here is derived from data; nothing names a particular hero or gem.
/// </summary>
public static class Texts
{
  private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
  private static readonly StringBuilder Builder = new();
  private static readonly Dictionary<(int Ability, int Revision, int Key), string> AbilityLines = new();
  private static readonly Dictionary<(int Ability, int Revision), string> AbilityBodies = new();
  private static readonly Dictionary<(int Gem, int Level), string> GemBodies = new();
  private static readonly Dictionary<(int Gem, int Hero), string> GemFits = new();
  private static readonly Dictionary<AbilityTags, string> TagLines = new();

  /// <summary>Clears caches keyed on a build revision (called when the cache grows large).</summary>
  private static void Trim<TKey, TValue>(Dictionary<TKey, TValue> cache) where TKey : notnull
  {
    if (cache.Count > 512) cache.Clear();
  }

  public static string Targeting(TargetingType targeting) => targeting switch
  {
    TargetingType.Self => "Self",
    TargetingType.Direction => "Aimed",
    TargetingType.Ground => "Ground target",
    TargetingType.UnitEnemy => "Target enemy",
    TargetingType.UnitAlly => "Target ally",
    _ => targeting.ToString(),
  };

  /// <summary>"Spell · Area · Fire" (cached per tag set).</summary>
  public static string Tags(AbilityTags tags)
  {
    if (TagLines.TryGetValue(tags, out var s)) return s;
    s = GemDef.TagNames(tags, " · ");
    TagLines[tags] = s;
    return s;
  }

  /// <summary>"Key 2 · Ground target · 8s cooldown · range 650" for an ability as the build makes it.</summary>
  public static string AbilityLine(AbilityDef def, SlotStats? slot, int revision, string key)
  {
    var cacheKey = (def.Id, revision, key.GetHashCode());
    if (AbilityLines.TryGetValue(cacheKey, out var s)) return s;
    Trim(AbilityLines);
    var b = Builder.Clear();
    if (key.Length > 0) b.Append(key).Append(" · ");
    b.Append(Targeting(def.Targeting));
    float cooldown = slot?.Cooldown ?? def.Cooldown;
    if (def.IsBasicAttack) b.Append(" · basic attack");
    else if (cooldown > 0f) b.Append(" · ").Append(AbilityText.Seconds(cooldown)).Append(" cooldown");
    if (def.Targeting != TargetingType.Self) b.Append(" · range ").Append(AbilityText.Whole(slot?.Range ?? def.Range));
    float windUp = slot?.WindUp ?? def.WindUp;
    if (windUp > 0.05f) b.Append(" · ").Append(AbilityText.Seconds(windUp)).Append(" wind-up");
    s = b.ToString();
    AbilityLines[cacheKey] = s;
    return s;
  }

  /// <summary>The ability description with the build's numbers.</summary>
  public static string AbilityBody(AbilityDef def, SlotStats? slot, int revision)
  {
    var cacheKey = (def.Id, slot == null ? -1 : revision);
    if (AbilityBodies.TryGetValue(cacheKey, out var s)) return s;
    Trim(AbilityBodies);
    s = def.Describe(slot);
    if (slot?.Legendary is { } legendary) s += "\n\n" + legendary.Name + ": " + legendary.Description;
    AbilityBodies[cacheKey] = s;
    return s;
  }

  public static string GemBody(GemDef gem, int level)
  {
    if (GemBodies.TryGetValue((gem.Id, level), out var s)) return s;
    s = gem.Describe(level);
    GemBodies[(gem.Id, level)] = s;
    return s;
  }

  /// <summary>"Fits: Cleave, Shield Bash" or "Fits none of your abilities" for a hero.</summary>
  public static string GemFitsLine(GemDef gem, HeroDef? hero)
  {
    if (hero == null) return "Needs: " + gem.RequirementText();
    if (GemFits.TryGetValue((gem.Id, hero.Id), out var s)) return s;
    var b = Builder.Clear();
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
    {
      var ability = hero.Abilities[slot];
      if (ability == null || !gem.Fits(ability.Tags)) continue;
      b.Append(b.Length == 0 ? "Fits: " : ", ").Append(ability.Name);
    }
    if (b.Length == 0) b.Append("Fits none of your abilities");
    b.Append("\nNeeds: ").Append(gem.RequirementText());
    s = b.ToString();
    GemFits[(gem.Id, hero.Id)] = s;
    return s;
  }

  public static bool GemFitsAny(GemDef gem, HeroDef? hero)
  {
    if (hero == null) return false;
    foreach (var ability in hero.Abilities)
      if (ability != null && gem.Fits(ability.Tags)) return true;
    return false;
  }

  /// <summary>A hero stat as players read it: "620", "12%", "x1.25".</summary>
  public static string Stat(StatId id, float value) => id switch
  {
    StatId.CritChance or StatId.DamageReduction or StatId.Lifesteal or StatId.CooldownReduction => (value * 100f).ToString("0.#", Inv) + "%",
    StatId.AreaBonus or StatId.DurationBonus => "+" + (value * 100f).ToString("0", Inv) + "%",
    StatId.AttackDamage or StatId.AttackSpeed or StatId.AbilityPower or StatId.CritMultiplier or StatId.ProjectileSpeed
      or StatId.GoldFind or StatId.HealingReceived => "x" + value.ToString("0.##", Inv),
    StatId.HpRegen => value.ToString("0.#", Inv) + "/s",
    _ => MathF.Round(value).ToString("0", Inv),
  };

  /// <summary>A gem's level as pips: "I", "II", "III".</summary>
  public static string Level(int level) => level switch
  {
    1 => "I",
    2 => "II",
    3 => "III",
    _ => level.ToString(Inv),
  };
}
