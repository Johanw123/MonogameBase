using System;

namespace LabGame.Sim;

public enum StatId : byte
{
  MaxHp,
  HpRegen,
  MoveSpeed,
  /// <summary>Damage multiplier for Attack-tagged abilities (base 1).</summary>
  AttackDamage,
  /// <summary>Basic attack rate multiplier (base 1).</summary>
  AttackSpeed,
  /// <summary>Damage multiplier for non-attack abilities (base 1).</summary>
  AbilityPower,
  /// <summary>Fraction, capped at <see cref="StatBlock.MaxCooldownReduction"/>.</summary>
  CooldownReduction,
  CritChance,
  CritMultiplier,
  /// <summary>Fraction of incoming damage removed, capped at <see cref="StatBlock.MaxDamageReduction"/>.</summary>
  DamageReduction,
  Lifesteal,
  /// <summary>Added to the area (radius) multiplier.</summary>
  AreaBonus,
  /// <summary>Added to the duration multiplier.</summary>
  DurationBonus,
  /// <summary>Projectile speed multiplier (base 1).</summary>
  ProjectileSpeed,
  /// <summary>Whole extra projectiles for every projectile ability.</summary>
  ExtraProjectiles,
  /// <summary>Gold gained multiplier (base 1).</summary>
  GoldFind,
  /// <summary>Healing received multiplier (base 1).</summary>
  HealingReceived,
  Count,
}

public enum ModKind : byte
{
  /// <summary>Added to the base value.</summary>
  Flat,
  /// <summary>Summed with other increases, then applied once: x(1 + sum).</summary>
  Increased,
  /// <summary>Multiplied with every other "more" modifier: x(1 + v).</summary>
  More,
}

public readonly record struct StatModifier(StatId Stat, ModKind Kind, float Value)
{
  public static StatModifier Flat(StatId stat, float v) => new(stat, ModKind.Flat, v);
  public static StatModifier Inc(StatId stat, float v) => new(stat, ModKind.Increased, v);
  public static StatModifier More(StatId stat, float v) => new(stat, ModKind.More, v);
}

/// <summary>
/// A hero's stats: final = (base + flat) x (1 + increased) x product(1 + more). Fractions such as
/// crit chance or damage reduction are usually given as Flat modifiers.
/// </summary>
public sealed class StatBlock
{
  public const float MaxCooldownReduction = 0.6f;
  public const float MaxDamageReduction = 0.75f;

  private readonly float[] baseValues = new float[(int)StatId.Count];
  private readonly float[] flat = new float[(int)StatId.Count];
  private readonly float[] increased = new float[(int)StatId.Count];
  private readonly float[] more = new float[(int)StatId.Count];
  private readonly float[] final = new float[(int)StatId.Count];

  public StatBlock() => Reset();

  public float this[StatId id] => final[(int)id];

  public float Base(StatId id) => baseValues[(int)id];

  public void SetBase(StatId id, float value) => baseValues[(int)id] = value;

  public void CopyBaseFrom(StatBlock other) => Array.Copy(other.baseValues, baseValues, baseValues.Length);

  /// <summary>Clears every modifier (bases stay) and recomputes.</summary>
  public void Reset()
  {
    Array.Clear(flat);
    Array.Clear(increased);
    Array.Fill(more, 1f);
    Recompute();
  }

  public void Add(in StatModifier mod)
  {
    int i = (int)mod.Stat;
    if ((uint)i >= (uint)StatId.Count) return;
    switch (mod.Kind)
    {
      case ModKind.Flat: flat[i] += mod.Value; break;
      case ModKind.Increased: increased[i] += mod.Value; break;
      case ModKind.More: more[i] *= 1f + mod.Value; break;
    }
  }

  public void Recompute()
  {
    for (int i = 0; i < final.Length; i++)
      final[i] = (baseValues[i] + flat[i]) * MathF.Max(0f, 1f + increased[i]) * more[i];
    Clamp(StatId.CooldownReduction, 0f, MaxCooldownReduction);
    Clamp(StatId.DamageReduction, 0f, MaxDamageReduction);
    Clamp(StatId.CritChance, 0f, 1f);
    Clamp(StatId.Lifesteal, 0f, 1f);
    Clamp(StatId.MaxHp, 1f, 1_000_000f);
    Clamp(StatId.MoveSpeed, 50f, 1000f);
    Clamp(StatId.AttackSpeed, 0.2f, 5f);
  }

  private void Clamp(StatId id, float min, float max) => final[(int)id] = Math.Clamp(final[(int)id], min, max);

  public static string Label(StatId id) => id switch
  {
    StatId.MaxHp => "Max HP",
    StatId.HpRegen => "HP regen",
    StatId.MoveSpeed => "Move speed",
    StatId.AttackDamage => "Attack damage",
    StatId.AttackSpeed => "Attack speed",
    StatId.AbilityPower => "Ability power",
    StatId.CooldownReduction => "Cooldown reduction",
    StatId.CritChance => "Crit chance",
    StatId.CritMultiplier => "Crit multiplier",
    StatId.DamageReduction => "Damage reduction",
    StatId.Lifesteal => "Lifesteal",
    StatId.AreaBonus => "Area",
    StatId.DurationBonus => "Duration",
    StatId.ProjectileSpeed => "Projectile speed",
    StatId.ExtraProjectiles => "Extra projectiles",
    StatId.GoldFind => "Gold found",
    StatId.HealingReceived => "Healing received",
    _ => id.ToString(),
  };
}
