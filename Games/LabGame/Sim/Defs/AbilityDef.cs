using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LabGame.Sim;

/// <summary>How an ability's named value scales with the cast stat bundle and with shards.</summary>
public enum ValueKind : byte
{
  /// <summary>x DamageMult. Shards: +% damage.</summary>
  Damage,
  /// <summary>x HealMult. Shards: +% healing.</summary>
  Heal,
  /// <summary>Radius / width: x AreaMult. Shards: +% area.</summary>
  Area,
  /// <summary>Seconds: x DurationMult. Shards: +% duration.</summary>
  Duration,
  /// <summary>Whole number. Shards: +1.</summary>
  Count,
  /// <summary>Distance: x RangeMult.</summary>
  Range,
  /// <summary>A fraction shown as a percentage; not scaled by the bundle.</summary>
  Percent,
  /// <summary>Shown as is; not scaled.</summary>
  Plain,
}

public sealed class AbilityValue
{
  public string Key = "";
  public string Label = "";
  public float Base;
  public ValueKind Kind;
  /// <summary>Whether minor upgrades (shards) may target this value.</summary>
  public bool Shardable;
}

/// <summary>
/// An ability: targeting, tags, named base values and behaviour code. Used by heroes, enemies
/// and summons alike. Behaviours are written against the toolbox on <see cref="CastContext"/>.
/// </summary>
public sealed class AbilityDef : Def
{
  /// <summary>Description template; <c>{key}</c> is replaced with the current value, plus <c>{cooldown}</c> and <c>{range}</c>.</summary>
  public string Description = "";
  public TargetingType Targeting = TargetingType.Direction;
  public AbilityTags Tags;
  public DamageType DamageType = DamageType.Physical;
  /// <summary>Cast range (ground and unit targets) or reach used by the indicator.</summary>
  public float Range = 600f;
  public float Cooldown = 5f;
  /// <summary>Seconds between pressing and the effect. Heroes keep moving; enemies stand still.</summary>
  public float WindUp;
  /// <summary>Seconds the caster is locked in place after the effect (enemies holding a telegraph).</summary>
  public float CastLock;
  public bool IsBasicAttack;
  public bool IsUltimate;

  public AimShape Aim = AimShape.Line;
  /// <summary>Value index whose current number is the indicator radius / length (-1 = use Range).</summary>
  public int AimRadiusValue = -1;
  /// <summary>Value index whose current number is the indicator width (Line) (-1 = 60).</summary>
  public int AimWidthValue = -1;
  /// <summary>Half angle for Cone indicators, degrees.</summary>
  public float AimHalfAngleDeg = 45f;

  public string Icon = "";
  /// <summary>RGBA colour hint for icons and effects.</summary>
  public uint Color = 0xFFFFFFFF;

  public readonly List<AbilityValue> Values = new();

  /// <summary>
  /// Called when the ability takes effect (after the wind-up), once per repeat. Never keep the
  /// context: it is reused. Use <see cref="CastContext.StartEffect"/> for anything ongoing.
  /// </summary>
  public Action<CastContext>? OnCast;

  public AbilityDef(string key, string name) : base(key, name) { }

  /// <summary>Declares a named value and returns its index for the behaviour code.</summary>
  public int Value(string key, string label, float baseValue, ValueKind kind, bool? shardable = null)
  {
    Values.Add(new AbilityValue
    {
      Key = key,
      Label = label,
      Base = baseValue,
      Kind = kind,
      Shardable = shardable ?? kind is ValueKind.Damage or ValueKind.Heal or ValueKind.Area or ValueKind.Duration or ValueKind.Count,
    });
    return Values.Count - 1;
  }

  public int IndexOf(string key)
  {
    for (int i = 0; i < Values.Count; i++)
      if (Values[i].Key == key) return i;
    return -1;
  }

  /// <summary>Description with base numbers.</summary>
  public string Describe() => AbilityText.Format(this, null);

  /// <summary>Description with the numbers of a computed slot.</summary>
  public string Describe(SlotStats? slot) => AbilityText.Format(this, slot);
}

public static class AbilityText
{
  private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

  public static string Format(AbilityDef def, SlotStats? slot)
  {
    var sb = new StringBuilder(def.Description.Length + 32);
    var text = def.Description;
    for (int i = 0; i < text.Length; i++)
    {
      char c = text[i];
      if (c != '{')
      {
        sb.Append(c);
        continue;
      }
      int end = text.IndexOf('}', i + 1);
      if (end < 0)
      {
        sb.Append(text, i, text.Length - i);
        break;
      }
      sb.Append(Token(def, slot, text.Substring(i + 1, end - i - 1)));
      i = end;
    }
    return sb.ToString();
  }

  private static string Token(AbilityDef def, SlotStats? slot, string key)
  {
    if (key == "cooldown") return Seconds(slot?.Cooldown ?? def.Cooldown);
    if (key == "range") return Whole(slot?.Range ?? def.Range);
    int index = def.IndexOf(key);
    if (index < 0) return "{" + key + "}";
    var v = def.Values[index];
    float value = slot != null && index < slot.Values.Length ? slot.Values[index] : v.Base;
    return FormatValue(v.Kind, value);
  }

  public static string FormatValue(ValueKind kind, float value) => kind switch
  {
    ValueKind.Duration => Seconds(value),
    ValueKind.Percent => (value * 100f).ToString("0", Inv) + "%",
    ValueKind.Plain => value.ToString("0.##", Inv),
    _ => Whole(value),
  };

  public static string Seconds(float s) => s.ToString("0.#", Inv) + "s";
  public static string Whole(float v) => MathF.Round(v).ToString("0", Inv);
}
