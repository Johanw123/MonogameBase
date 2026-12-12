using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Passive relics: stat ones, cast-modifying ones and triggered ones.</summary>
public static class Relics
{
  public static RelicDef IronbarkCharm = null!;
  public static RelicDef HourglassSigil = null!;
  public static RelicDef DuelistsGauntlet = null!;
  public static RelicDef SagesPrism = null!;
  public static RelicDef SwiftstrideAnklet = null!;
  public static RelicDef LuckyCoin = null!;
  public static RelicDef FangedChalice = null!;
  public static RelicDef Stoneplate = null!;
  public static RelicDef SplittingLens = null!;
  public static RelicDef EmberHeart = null!;
  public static RelicDef StormCharm = null!;
  public static RelicDef SecondWind = null!;
  public static RelicDef CarrionFeast = null!;
  public static RelicDef PyreLantern = null!;
  public static RelicDef RimeLocket = null!;
  public static RelicDef StormcallerCoil = null!;
  public static RelicDef WayfarersCinders = null!;
  public static RelicDef PackmastersHorn = null!;
  public static RelicDef OverflowingChalice = null!;
  public static RelicDef WardensCovenant = null!;

  internal static void Register()
  {
    RegisterOriginal();
    RegisterTriggered();
  }

  private static void RegisterOriginal()
  {
    IronbarkCharm = Content.AddRelic(new RelicDef("relic.ironbark", "Ironbark Charm")
    {
      Description = "+18% max HP and +2 HP regen.",
      Color = 0x8CB369FF,
      Modifiers = new[] { StatModifier.Inc(StatId.MaxHp, 0.18f), StatModifier.Flat(StatId.HpRegen, 2f) },
    });
    HourglassSigil = Content.AddRelic(new RelicDef("relic.hourglass", "Hourglass Sigil")
    {
      Description = "+12% cooldown reduction.",
      Color = 0x9DB4FFFF,
      Modifiers = new[] { StatModifier.Flat(StatId.CooldownReduction, 0.12f) },
    });
    DuelistsGauntlet = Content.AddRelic(new RelicDef("relic.gauntlet", "Duelist's Gauntlet")
    {
      Description = "+18% attack speed and +10% attack damage.",
      Color = 0xD98C5FFF,
      Modifiers = new[] { StatModifier.Inc(StatId.AttackSpeed, 0.18f), StatModifier.Inc(StatId.AttackDamage, 0.1f) },
    });
    SagesPrism = Content.AddRelic(new RelicDef("relic.prism", "Sage's Prism")
    {
      Description = "+22% ability power.",
      Color = 0xB48CFFFF,
      Modifiers = new[] { StatModifier.Inc(StatId.AbilityPower, 0.22f) },
    });
    SwiftstrideAnklet = Content.AddRelic(new RelicDef("relic.anklet", "Swiftstride Anklet")
    {
      Description = "+8% move speed and 4% damage reduction.",
      Color = 0x7FE0D0FF,
      Modifiers = new[] { StatModifier.Inc(StatId.MoveSpeed, 0.08f), StatModifier.Flat(StatId.DamageReduction, 0.04f) },
    });
    LuckyCoin = Content.AddRelic(new RelicDef("relic.coin", "Lucky Coin")
    {
      Description = "+8% crit chance and 25% more gold.",
      Color = 0xF2C94CFF,
      Price = 120,
      Modifiers = new[] { StatModifier.Flat(StatId.CritChance, 0.08f), StatModifier.Inc(StatId.GoldFind, 0.25f) },
    });
    FangedChalice = Content.AddRelic(new RelicDef("relic.chalice", "Fanged Chalice")
    {
      Description = "Heal for 5% of all damage you deal (lifesteal heals at most 5% of your max HP a second).",
      Color = 0xC0392BFF,
      Modifiers = new[] { StatModifier.Flat(StatId.Lifesteal, 0.05f) },
    });
    Stoneplate = Content.AddRelic(new RelicDef("relic.stoneplate", "Stoneplate")
    {
      Description = "+8% damage reduction and +80 max HP, but 4% slower.",
      Color = 0x95A5A6FF,
      Modifiers = new[]
      {
        StatModifier.Flat(StatId.DamageReduction, 0.08f),
        StatModifier.Flat(StatId.MaxHp, 80f),
        StatModifier.Inc(StatId.MoveSpeed, -0.04f),
      },
    });
    SplittingLens = Content.AddRelic(new RelicDef("relic.lens", "Splitting Lens")
    {
      Description = "Projectile abilities fire 1 extra projectile. 10% less damage.",
      Color = 0x5DADE2FF,
      Price = 190,
      Modifiers = new[]
      {
        StatModifier.Flat(StatId.ExtraProjectiles, 1f),
        StatModifier.More(StatId.AttackDamage, -0.1f),
        StatModifier.More(StatId.AbilityPower, -0.1f),
      },
    });
    EmberHeart = Content.AddRelic(new RelicDef("relic.emberheart", "Ember Heart")
    {
      Description = "Damaging abilities have a 15% chance to ignite for 40% of the hit per second. Fire abilities deal 15% more damage.",
      Color = 0xFF7F27FF,
      ModifyCast = static (AbilityDef ability, ref CastStats s) =>
      {
        if ((ability.Tags & AbilityTags.AnyDamage) == 0) return;
        s.AddBurn(0.15f, 0.4f);
        if ((ability.Tags & AbilityTags.Fire) != 0) s.DamageMult *= 1.15f;
      },
    });
    StormCharm = Content.AddRelic(new RelicDef("relic.storm", "Storm Charm")
    {
      Description = "Every 4th ability you cast releases a lightning nova: 90 damage around you and shocks.",
      Color = 0xF4F1A1FF,
      Price = 180,
      Hooks = new StormCharmHooks(),
    });
    SecondWind = Content.AddRelic(new RelicDef("relic.secondwind", "Second Wind")
    {
      Description = "Dropping below 35% HP grants a shield of 30% max HP for 5s (40s cooldown).",
      Color = 0xA3E4D7FF,
      Hooks = new SecondWindHooks(),
    });
    CarrionFeast = Content.AddRelic(new RelicDef("relic.carrion", "Carrion Feast")
    {
      Description = "Killing an enemy heals 2% of your max HP, up to 5% a second (captains and bosses: 15%).",
      Color = 0x7D3C98FF,
      Hooks = new CarrionFeastHooks(),
    });
  }

  private static void RegisterTriggered()
  {
    PyreLantern = Content.AddRelic(new RelicDef("relic.pyrelantern", "Pyre Lantern")
    {
      Description = "Burning enemies you kill burst into flame: 6% of their max HP (at least 20) as fire damage within 200, igniting what it hits. At most 4 bursts a second.",
      Color = 0xFF9A3CFF,
      Price = 170,
      Hooks = new PyreLanternHooks(),
    });
    RimeLocket = Content.AddRelic(new RelicDef("relic.rimelocket", "Rime Locket")
    {
      Description = "Your hits on chilled enemies have a 20% chance to freeze them in place for 1.2s (at most 5 a second).",
      Color = 0x9FD8F5FF,
      Price = 160,
      Hooks = new RimeLocketHooks(),
    });
    StormcallerCoil = Content.AddRelic(new RelicDef("relic.stormcoil", "Stormcaller Coil")
    {
      Description = "Every 6th hit you land on shocked enemies calls lightning onto the target: 70 damage within 160 (scales with ability power; at most 4 a second).",
      Color = 0xE8E46AFF,
      Price = 170,
      Hooks = new StormcallerHooks(),
    });
    WayfarersCinders = Content.AddRelic(new RelicDef("relic.wayfarer", "Wayfarer's Cinders")
    {
      Description = "Using a movement ability leaves a burst of embers where you stood: 60 fire damage within 220 that ignites (scales with ability power).",
      Color = 0xE5743BFF,
      Price = 150,
      Hooks = new WayfarerHooks(),
    });
    PackmastersHorn = Content.AddRelic(new RelicDef("relic.packhorn", "Packmaster's Horn")
    {
      Description = "Summon abilities call 1 more summon. Summons deal 10% less damage.",
      Color = 0xB08D57FF,
      Price = 180,
      ModifyCast = static (AbilityDef ability, ref CastStats s) =>
      {
        if ((ability.Tags & AbilityTags.Summon) == 0) return;
        s.ExtraSummons += 1;
        s.DamageMult *= 0.9f;
      },
    });
    OverflowingChalice = Content.AddRelic(new RelicDef("relic.overflow", "Overflowing Chalice")
    {
      Description = "Healing you give beyond full health becomes a shield: half the excess, up to 15% of the target's max HP, for 4s.",
      Color = 0x7FE0B0FF,
      Price = 150,
      Hooks = new OverflowHooks(),
    });
    WardensCovenant = Content.AddRelic(new RelicDef("relic.covenant", "Warden's Covenant")
    {
      Description = "When you heal or shield an ally or summon, you gain a shield of 30% of that amount (up to 8% of your max HP every 2s).",
      Color = 0xC9E6FFFF,
      Price = 150,
      Hooks = new CovenantHooks(),
    });
  }

  private static HitSpec RelicHit(Unit hero, float damage, DamageType type) => new()
  {
    Damage = damage,
    Type = type,
    SourceId = hero.Id,
    SourcePlayer = hero.OwnerPlayer,
    SourceTeam = hero.Team,
    AbilityId = -1,
    Flags = HitFlags.NoOnKill,
  };

  private static float Power(Unit hero) => hero.Hero?.Stats[StatId.AbilityPower] ?? 1f;

  /// <summary>Carrion Feast: share of max HP a second that kills of ordinary enemies can heal.</summary>
  public const float CarrionPerSecond = 0.05f;
  /// <summary>Pyre Lantern bursts a second (and at once).</summary>
  public const float PyreBurstsPerSecond = 4f;
  /// <summary>Rime Locket freezes a second (and at once).</summary>
  public const float FreezesPerSecond = 5f;

  private sealed class PyreLanternHooks : RelicHooks
  {
    public override void OnKill(World world, Unit hero, RelicState state, Unit victim)
    {
      // Counter guards against bursts setting off bursts inside the same hit.
      if (!victim.Has(StatusType.Burn) || state.Counter > 0) return;
      if (hero.Hero != null && !hero.Hero.Budgets[(int)HeroBudget.KillBurst].TryTakeOne(world.Time, PyreBurstsPerSecond, PyreBurstsPerSecond)) return;
      state.Counter++;
      var hit = RelicHit(hero, MathF.Max(20f * Power(hero), victim.MaxHp * 0.06f), DamageType.Fire);
      hit.BurnChance = 1f;
      hit.BurnDpsFraction = 0.4f;
      hit.BurnDuration = 3f;
      world.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = hero.Id, Def = -1, Pos = victim.Position, Sub = (byte)ZoneVisual.Eruption, Amount = 200f });
      world.HitShape(ZoneShape.Circle, victim.Position, Vector2.UnitX, 200f, 0f, 0f, 0f, 0f, in hit, hero, null);
      state.Counter--;
    }
  }

  private sealed class RimeLocketHooks : RelicHooks
  {
    public override void OnHit(World world, Unit hero, RelicState state, Unit target, float damage, in HitSpec hit)
    {
      if (target.Dead || !target.Has(StatusType.Chill) || target.Has(StatusType.Root)) return;
      if (!world.Rng.Chance(0.2f)) return;
      if (hero.Hero != null && !hero.Hero.Budgets[(int)HeroBudget.Freeze].TryTakeOne(world.Time, FreezesPerSecond, FreezesPerSecond)) return;
      world.ApplyStatus(target, StatusType.Root, 1.2f, 1f, hero.Id);
    }
  }

  private sealed class StormcallerHooks : RelicHooks
  {
    public override void OnTick(World world, Unit hero, RelicState state, float dt)
    {
      if (state.Timer > 0f) state.Timer -= dt;
    }

    public override void OnHit(World world, Unit hero, RelicState state, Unit target, float damage, in HitSpec hit)
    {
      if (!target.Has(StatusType.Shock) || ++state.Counter < 6 || state.Timer > 0f) return;
      state.Counter = 0;
      // The short lockout also stops strikes from setting off strikes.
      state.Timer = 0.25f;
      var strike = RelicHit(hero, 70f * Power(hero), DamageType.Lightning);
      world.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = hero.Id, Def = -1, Pos = target.Position, Sub = (byte)ZoneVisual.StormCloud, Amount = 160f });
      world.HitShape(ZoneShape.Circle, target.Position, Vector2.UnitX, 160f, 0f, 0f, 0f, 0f, in strike, hero, null);
    }
  }

  private sealed class WayfarerHooks : RelicHooks
  {
    public override void OnCast(World world, Unit hero, RelicState state, AbilityDef ability)
    {
      if ((ability.Tags & AbilityTags.Movement) == 0) return;
      var hit = RelicHit(hero, 60f * Power(hero), DamageType.Fire);
      hit.BurnChance = 1f;
      hit.BurnDpsFraction = 0.4f;
      hit.BurnDuration = 3f;
      world.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = hero.Id, Def = -1, Pos = hero.Position, Sub = (byte)ZoneVisual.Eruption, Amount = 220f });
      world.HitShape(ZoneShape.Circle, hero.Position, Vector2.UnitX, 220f, 0f, 0f, 0f, 0f, in hit, hero, null);
    }
  }

  private sealed class OverflowHooks : RelicHooks
  {
    public override void OnSupport(World world, Unit hero, RelicState state, Unit target, float amount, float overflow, bool shield)
    {
      if (shield || overflow <= 0f) return;
      float room = target.MaxHp * 0.15f - target.Shield;
      float add = MathF.Min(overflow * 0.5f, room);
      if (add >= 1f) world.GiveShield(target, add, 4f, hero.Id);
    }
  }

  private sealed class CovenantHooks : RelicHooks
  {
    public override void OnTick(World world, Unit hero, RelicState state, float dt)
    {
      if (state.Timer > 0f) state.Timer -= dt;
    }

    public override void OnSupport(World world, Unit hero, RelicState state, Unit target, float amount, float overflow, bool shield)
    {
      if (target == hero || amount <= 0f || hero.Dead) return;
      if (state.Timer <= 0f)
      {
        // Budget in whole hp for the next two seconds.
        state.Timer = 2f;
        state.Counter = (int)(hero.MaxHp * 0.08f);
      }
      float gain = MathF.Min(amount * 0.3f, state.Counter);
      if (gain < 1f) return;
      state.Counter -= (int)MathF.Ceiling(gain);
      world.GiveShield(hero, gain, 4f, hero.Id);
    }
  }

  private sealed class StormCharmHooks : RelicHooks
  {
    public override void OnCast(World world, Unit hero, RelicState state, AbilityDef ability)
    {
      if (ability.IsBasicAttack) return;
      if (++state.Counter < 4) return;
      state.Counter = 0;
      float power = hero.Hero?.Stats[StatId.AbilityPower] ?? 1f;
      var hit = new HitSpec
      {
        Damage = 90f * power,
        Type = DamageType.Lightning,
        ShockChance = 1f,
        ShockAmp = 0.2f,
        ShockDuration = 3f,
        SourceId = hero.Id,
        SourcePlayer = hero.OwnerPlayer,
        SourceTeam = hero.Team,
        AbilityId = -1,
      };
      world.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = hero.Id, Def = -1, Pos = hero.Position, Sub = (byte)ZoneVisual.Shockwave, Amount = 380f });
      world.HitShape(ZoneShape.Circle, hero.Position, Vector2.UnitX, 380f, 0f, 0f, 0f, 0f, in hit, hero, null);
    }
  }

  private sealed class SecondWindHooks : RelicHooks
  {
    public override void OnTick(World world, Unit hero, RelicState state, float dt)
    {
      if (state.Timer > 0f) state.Timer -= dt;
    }

    public override void OnDamaged(World world, Unit hero, RelicState state, float damage)
    {
      if (state.Timer > 0f || hero.Dead || hero.Hp > hero.MaxHp * 0.35f) return;
      state.Timer = 40f;
      world.GiveShield(hero, hero.MaxHp * 0.3f, 5f, hero.Id);
    }
  }

  private sealed class CarrionFeastHooks : RelicHooks
  {
    public override void OnKill(World world, Unit hero, RelicState state, Unit victim)
    {
      if (victim.IsBossOrCaptain)
      {
        world.Heal(hero, hero.MaxHp * 0.15f, hero, -1);
        return;
      }
      // A horde dies dozens at a time: the small heals share a budget of 5% max HP a second.
      float amount = hero.MaxHp * 0.02f;
      if (hero.Hero != null) amount = hero.Hero.Budgets[(int)HeroBudget.KillHeal].Take(world.Time, amount, hero.MaxHp * CarrionPerSecond, hero.MaxHp * CarrionPerSecond);
      if (amount > 0f) world.Heal(hero, amount, hero, -1, quiet: true);
    }
  }
}
