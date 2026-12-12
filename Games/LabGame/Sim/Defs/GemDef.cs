using System;
using System.Globalization;
using System.Text;

namespace LabGame.Sim;

public delegate void GemApply(ref CastStats stats, float a, float b);

/// <summary>
/// A support gem. It fits an ability when the ability has every tag in <see cref="RequiresAll"/>,
/// at least one in <see cref="RequiresAny"/> (if any) and none in <see cref="Excludes"/>.
/// <see cref="A"/> and <see cref="B"/> hold its numbers per level (index 0 = level 1);
/// <see cref="Apply"/> receives the numbers of the socketed level.
/// </summary>
public sealed class GemDef : Def
{
  /// <summary>Template: <c>{a}</c>, <c>{b}</c> raw, <c>{a%}</c>, <c>{b%}</c> as percentages.</summary>
  public string Description = "";
  public uint Color = 0xFFFFFFFF;
  public AbilityTags RequiresAll;
  public AbilityTags RequiresAny;
  public AbilityTags Excludes;
  public float[] A = new float[SimConst.MaxGemLevel];
  public float[] B = new float[SimConst.MaxGemLevel];
  public GemApply Apply = static (ref CastStats _, float _, float _) => { };
  /// <summary>Relative chance to appear in offers and shops.</summary>
  public float Weight = 1f;

  public GemDef(string key, string name) : base(key, name) { }

  public bool Fits(AbilityTags tags) =>
    (tags & RequiresAll) == RequiresAll &&
    (RequiresAny == AbilityTags.None || (tags & RequiresAny) != 0) &&
    (tags & Excludes) == 0;

  public void ApplyLevel(ref CastStats stats, int level)
  {
    int i = Math.Clamp(level, 1, SimConst.MaxGemLevel) - 1;
    Apply(ref stats, A[i], B[i]);
  }

  public string Describe(int level)
  {
    int i = Math.Clamp(level, 1, SimConst.MaxGemLevel) - 1;
    var sb = new StringBuilder(Description.Length + 16);
    for (int c = 0; c < Description.Length; c++)
    {
      if (Description[c] == '{')
      {
        int end = Description.IndexOf('}', c + 1);
        if (end > c)
        {
          string token = Description.Substring(c + 1, end - c - 1);
          float v = token.StartsWith('a') ? A[i] : B[i];
          sb.Append(token.EndsWith('%')
            ? (v * 100f).ToString("0", CultureInfo.InvariantCulture) + "%"
            : v.ToString("0.##", CultureInfo.InvariantCulture));
          c = end;
          continue;
        }
      }
      sb.Append(Description[c]);
    }
    return sb.ToString();
  }

  /// <summary>Human-readable requirement, e.g. "Projectile" or "Spell or Attack".</summary>
  public string RequirementText()
  {
    var sb = new StringBuilder();
    if (RequiresAll != AbilityTags.None) sb.Append(TagNames(RequiresAll, " + "));
    if (RequiresAny != AbilityTags.None)
    {
      if (sb.Length > 0) sb.Append(", ");
      sb.Append(TagNames(RequiresAny, " or "));
    }
    if (Excludes != AbilityTags.None)
    {
      if (sb.Length > 0) sb.Append(", ");
      sb.Append("not ").Append(TagNames(Excludes, "/"));
    }
    return sb.Length == 0 ? "Any" : sb.ToString();
  }

  public static string TagNames(AbilityTags tags, string separator)
  {
    var sb = new StringBuilder();
    if ((tags & AbilityTags.AnyDamage) == AbilityTags.AnyDamage)
    {
      sb.Append("Damaging");
      tags &= ~AbilityTags.AnyDamage;
    }
    for (int bit = 0; bit < 32; bit++)
    {
      var t = (AbilityTags)(1u << bit);
      if ((tags & t) == 0) continue;
      if (sb.Length > 0) sb.Append(separator);
      sb.Append(t.ToString());
    }
    return sb.ToString();
  }
}

/// <summary>A passive relic: stat modifiers, optional per-tag cast edits and optional triggers.</summary>
public sealed class RelicDef : Def
{
  public string Description = "";
  public uint Color = 0xFFFFFFFF;
  public int Price = 150;
  public float Weight = 1f;
  public StatModifier[] Modifiers = Array.Empty<StatModifier>();
  public CastModifier? ModifyCast;
  public RelicHooks? Hooks;

  public RelicDef(string key, string name) : base(key, name) { }
}

/// <summary>Per-hero state of a triggered relic.</summary>
public sealed class RelicState
{
  public RelicDef Def = null!;
  public int Counter;
  public float Timer;
}

/// <summary>Triggers for relics. One shared instance per relic; keep state in <see cref="RelicState"/>.</summary>
public abstract class RelicHooks
{
  public virtual void OnRoomStart(World world, Unit hero, RelicState state) { }
  public virtual void OnTick(World world, Unit hero, RelicState state, float dt) { }
  public virtual void OnCast(World world, Unit hero, RelicState state, AbilityDef ability) { }
  public virtual void OnHit(World world, Unit hero, RelicState state, Unit target, float damage, in HitSpec hit) { }
  public virtual void OnKill(World world, Unit hero, RelicState state, Unit victim) { }
  public virtual void OnDamaged(World world, Unit hero, RelicState state, float damage) { }
  /// <summary>
  /// The hero healed or shielded <paramref name="target"/> (which may be the hero itself).
  /// <paramref name="amount"/> is what was restored or added; <paramref name="overflow"/> is healing
  /// lost to full health (always 0 for shields).
  /// </summary>
  public virtual void OnSupport(World world, Unit hero, RelicState state, Unit target, float amount, float overflow, bool shield) { }
}
