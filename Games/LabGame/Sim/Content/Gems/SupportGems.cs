using System;

namespace LabGame.Sim;

/// <summary>
/// Support gems. Each only edits the <see cref="CastStats"/> bundle, so it works on any ability
/// whose tags it fits. A/B are the per-level numbers (level 1, 2, 3).
/// </summary>
public static class SupportGems
{
  public static GemDef Splitshot = null!;
  public static GemDef PiercingTip = null!;
  public static GemDef Arcing = null!;
  public static GemDef Forking = null!;
  public static GemDef Seeking = null!;
  public static GemDef Widening = null!;
  public static GemDef Condensing = null!;
  public static GemDef Lingering = null!;
  public static GemDef Quickening = null!;
  public static GemDef Echoing = null!;
  public static GemDef Overcharge = null!;
  public static GemDef Kindling = null!;
  public static GemDef Frostbite = null!;
  public static GemDef Static = null!;
  public static GemDef KeenEdge = null!;
  public static GemDef Siphon = null!;
  public static GemDef Impact = null!;
  public static GemDef Detonating = null!;
  public static GemDef Swarmcall = null!;
  public static GemDef Wellspring = null!;
  public static GemDef Quickpulse = null!;
  public static GemDef Conduit = null!;
  public static GemDef Aftershock = null!;
  public static GemDef Catalyst = null!;
  public static GemDef Tailwind = null!;

  private const uint ProjectileColor = 0x7BD88FFF;
  private const uint AreaColor = 0x6FA8FFFF;
  private const uint DamageColor = 0xFF6B5BFF;
  private const uint UtilityColor = 0xE8D36AFF;
  private const uint SupportColor = 0x9BE7A0FF;

  internal static void Register()
  {
    Splitshot = Content.AddGem(new GemDef("gem.splitshot", "Splitshot")
    {
      Description = "Fires {a} additional projectiles. {b%} less damage.",
      Color = ProjectileColor,
      RequiresAll = AbilityTags.Projectile,
      A = new[] { 2f, 2f, 3f },
      B = new[] { 0.25f, 0.18f, 0.15f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.ExtraProjectiles += (int)a;
        s.DamageMult *= 1f - b;
      },
    });
    PiercingTip = Content.AddGem(new GemDef("gem.piercing", "Piercing Tip")
    {
      Description = "Projectiles pierce {a} more enemies. {b%} less damage.",
      Color = ProjectileColor,
      RequiresAll = AbilityTags.Projectile,
      A = new[] { 2f, 3f, 5f },
      B = new[] { 0.1f, 0.05f, 0f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Pierce += (int)a;
        s.DamageMult *= 1f - b;
      },
    });
    Arcing = Content.AddGem(new GemDef("gem.arcing", "Arcing")
    {
      Description = "Projectiles chain to {a} more nearby enemies. {b%} less damage.",
      Color = ProjectileColor,
      RequiresAny = AbilityTags.Projectile | AbilityTags.Chain,
      A = new[] { 1f, 2f, 3f },
      B = new[] { 0.2f, 0.15f, 0.1f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Chain += (int)a;
        s.DamageMult *= 1f - b;
      },
    });
    Forking = Content.AddGem(new GemDef("gem.forking", "Forking")
    {
      Description = "Projectiles split in two when they hit ({a} times). {b%} less damage.",
      Color = ProjectileColor,
      RequiresAll = AbilityTags.Projectile,
      A = new[] { 1f, 1f, 2f },
      B = new[] { 0.15f, 0.1f, 0.1f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Fork += (int)a;
        s.DamageMult *= 1f - b;
      },
    });
    Seeking = Content.AddGem(new GemDef("gem.seeking", "Seeking")
    {
      Description = "Projectiles curve towards enemies. {b%} slower projectiles.",
      Color = ProjectileColor,
      RequiresAll = AbilityTags.Projectile,
      A = new[] { 3f, 4.5f, 6.5f },
      B = new[] { 0.15f, 0.1f, 0f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        if (a > s.Homing) s.Homing = a;
        s.ProjectileSpeedMult *= 1f - b;
      },
    });
    Widening = Content.AddGem(new GemDef("gem.widening", "Widening")
    {
      Description = "{a%} larger area.",
      Color = AreaColor,
      RequiresAll = AbilityTags.Area,
      A = new[] { 0.25f, 0.35f, 0.45f },
      Apply = static (ref CastStats s, float a, float _) => s.AreaMult *= 1f + a,
    });
    Condensing = Content.AddGem(new GemDef("gem.condensing", "Condensing")
    {
      Description = "{a%} more damage, {b%} smaller area.",
      Color = AreaColor,
      RequiresAll = AbilityTags.Area,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.3f, 0.38f, 0.46f },
      B = new[] { 0.25f, 0.22f, 0.2f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.DamageMult *= 1f + a;
        s.AreaMult *= 1f - b;
      },
    });
    Lingering = Content.AddGem(new GemDef("gem.lingering", "Lingering")
    {
      Description = "{a%} longer durations.",
      Color = AreaColor,
      RequiresAll = AbilityTags.Duration,
      A = new[] { 0.3f, 0.45f, 0.6f },
      Apply = static (ref CastStats s, float a, float _) => s.DurationMult *= 1f + a,
    });
    Quickening = Content.AddGem(new GemDef("gem.quickening", "Quickening")
    {
      Description = "{a%} shorter cooldown. {b%} less damage.",
      Color = UtilityColor,
      A = new[] { 0.15f, 0.2f, 0.25f },
      B = new[] { 0.1f, 0.08f, 0.05f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        // On a basic attack the cooldown is the attack interval, so this is attack speed.
        s.CooldownMult *= 1f - a;
        s.DamageMult *= 1f - b;
      },
    });
    Echoing = Content.AddGem(new GemDef("gem.echoing", "Echoing")
    {
      Description = "The spell repeats {a} time(s) at {b%} damage.",
      Color = UtilityColor,
      RequiresAll = AbilityTags.Spell,
      Excludes = AbilityTags.Movement | AbilityTags.Summon | AbilityTags.Channel,
      A = new[] { 1f, 1f, 2f },
      B = new[] { 0.6f, 0.75f, 0.7f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Repeats += (int)a;
        s.RepeatDamageMult = b;
      },
    });
    Overcharge = Content.AddGem(new GemDef("gem.overcharge", "Overcharge")
    {
      Description = "{a%} more damage.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.25f, 0.35f, 0.45f },
      Apply = static (ref CastStats s, float a, float _) => s.DamageMult *= 1f + a,
    });
    Kindling = Content.AddGem(new GemDef("gem.kindling", "Kindling")
    {
      Description = "{a%} chance to ignite: burns for {b%} of the hit's damage per second.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.4f, 0.55f, 0.75f },
      B = new[] { 0.25f, 0.32f, 0.4f },
      Apply = static (ref CastStats s, float a, float b) => s.AddBurn(a, b),
    });
    Frostbite = Content.AddGem(new GemDef("gem.frostbite", "Frostbite")
    {
      Description = "{a%} chance to chill, slowing by {b%}. 10% of damage added as cold.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.5f, 0.7f, 0.9f },
      B = new[] { 0.25f, 0.3f, 0.35f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.AddChill(a, b);
        s.DamageMult *= 1.1f;
      },
    });
    Static = Content.AddGem(new GemDef("gem.static", "Static")
    {
      Description = "{a%} chance to shock: shocked enemies take {b%} more damage.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.35f, 0.5f, 0.65f },
      B = new[] { 0.15f, 0.2f, 0.25f },
      Apply = static (ref CastStats s, float a, float b) => s.AddShock(a, b),
    });
    KeenEdge = Content.AddGem(new GemDef("gem.keen", "Keen Edge")
    {
      Description = "+{a%} crit chance and +{b%} crit damage.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.12f, 0.18f, 0.25f },
      B = new[] { 0.4f, 0.6f, 0.8f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.CritChance += a;
        s.CritMult += b;
      },
    });
    Siphon = Content.AddGem(new GemDef("gem.siphon", "Siphon")
    {
      Description = "Heals you for {a%} of damage dealt (lifesteal heals at most 5% of your max HP a second). {b%} less damage.",
      Color = UtilityColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.06f, 0.09f, 0.12f },
      B = new[] { 0.05f, 0.03f, 0f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Lifesteal += a;
        s.DamageMult *= 1f - b;
      },
    });
    Impact = Content.AddGem(new GemDef("gem.impact", "Impact")
    {
      Description = "Hits knock enemies back by {a}. {b%} more damage.",
      Color = UtilityColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 120f, 170f, 220f },
      B = new[] { 0f, 0.05f, 0.1f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Knockback += a;
        s.DamageMult *= 1f + b;
      },
    });
    Detonating = Content.AddGem(new GemDef("gem.detonating", "Detonating")
    {
      Description = "Enemies killed explode for {a%} of their max HP as fire damage in a {b} radius (at most 6 explosions a second).",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.15f, 0.2f, 0.25f },
      B = new[] { 200f, 240f, 280f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        if (a > s.ExplodeOnKill) s.ExplodeOnKill = a;
        if (b > s.ExplodeRadius) s.ExplodeRadius = b;
      },
    });

    // ---- Summons, healing, periodic effects, chains, kills, elements, speed ----

    Swarmcall = Content.AddGem(new GemDef("gem.swarmcall", "Swarmcall")
    {
      Description = "Calls {a} more summon(s). Summons deal {b%} less damage.",
      Color = SupportColor,
      RequiresAll = AbilityTags.Summon,
      A = new[] { 1f, 1f, 2f },
      B = new[] { 0.2f, 0.12f, 0.15f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.ExtraSummons += (int)a;
        s.DamageMult *= 1f - b;
      },
    });
    Wellspring = Content.AddGem(new GemDef("gem.wellspring", "Wellspring")
    {
      Description = "{a%} more healing and shielding. {b%} less damage.",
      Color = SupportColor,
      RequiresAll = AbilityTags.Heal,
      A = new[] { 0.3f, 0.4f, 0.5f },
      B = new[] { 0.15f, 0.1f, 0.05f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.HealMult *= 1f + a;
        s.DamageMult *= 1f - b;
      },
    });
    Quickpulse = Content.AddGem(new GemDef("gem.quickpulse", "Quickpulse")
    {
      Description = "Zones, totems and barrages act {a%} more often but last {b%} shorter.",
      Color = UtilityColor,
      RequiresAll = AbilityTags.Periodic,
      A = new[] { 0.3f, 0.4f, 0.5f },
      B = new[] { 0.2f, 0.15f, 0.1f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.TickRateMult *= 1f + a;
        s.DurationMult *= 1f - b;
      },
    });
    Conduit = Content.AddGem(new GemDef("gem.conduit", "Conduit")
    {
      Description = "Chains {a} more time(s) and reaches {b%} farther (cast range and bounce reach). 10% less damage.",
      Color = ProjectileColor,
      RequiresAll = AbilityTags.Chain,
      A = new[] { 1f, 1f, 2f },
      B = new[] { 0.35f, 0.5f, 0.6f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.Chain += (int)a;
        s.RangeMult *= 1f + b;
        s.DamageMult *= 0.9f;
      },
    });
    Aftershock = Content.AddGem(new GemDef("gem.aftershock", "Aftershock")
    {
      Description = "Kills have a {a%} chance to recast the spell at the fallen enemy for {b%} damage (at most once per cast; recasts never recast). 10% longer cooldown.",
      Color = UtilityColor,
      RequiresAll = AbilityTags.Spell,
      RequiresAny = AbilityTags.AnyDamage,
      Excludes = AbilityTags.Movement | AbilityTags.Summon | AbilityTags.Channel,
      A = new[] { 0.4f, 0.55f, 0.7f },
      B = new[] { 0.6f, 0.7f, 0.8f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.RecastOnKill = MathF.Min(1f, s.RecastOnKill + a);
        s.RecastDamageMult = b;
        s.CooldownMult *= 1.1f;
      },
    });
    Catalyst = Content.AddGem(new GemDef("gem.catalyst", "Catalyst")
    {
      Description = "{a%} more damage for each of burn, chill and shock on the target; {b%} less against targets with none.",
      Color = DamageColor,
      RequiresAny = AbilityTags.AnyDamage,
      A = new[] { 0.15f, 0.2f, 0.25f },
      B = new[] { 0.2f, 0.15f, 0.1f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.StatusBonus += a;
        s.NoStatusPenalty = MathF.Max(s.NoStatusPenalty, b);
      },
    });
    Tailwind = Content.AddGem(new GemDef("gem.tailwind", "Tailwind")
    {
      Description = "After casting, you and allies near you move {a%} faster for {b}s. 10% longer cooldown.",
      Color = UtilityColor,
      RequiresAny = AbilityTags.Movement | AbilityTags.Buff,
      A = new[] { 0.2f, 0.25f, 0.3f },
      B = new[] { 2.5f, 3f, 3.5f },
      Apply = static (ref CastStats s, float a, float b) =>
      {
        s.HasteOnCast = MathF.Max(s.HasteOnCast, a);
        s.HasteOnCastDuration = MathF.Max(s.HasteOnCastDuration, b);
        s.CooldownMult *= 1.1f;
      },
    });
  }
}
