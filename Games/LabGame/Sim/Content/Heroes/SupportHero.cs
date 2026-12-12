using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Mireth, a spirit-caller who keeps the party alive and fights through a totem and a pack of spirit hounds.</summary>
public static class SupportHero
{
  public static HeroDef Def = null!;
  /// <summary>Player summon: the Hearth Totem (stationary, shoots).</summary>
  public static EnemyDef Totem = null!;
  /// <summary>Player summon: a spirit hound from Call the Pack.</summary>
  public static EnemyDef Duskhound = null!;
  public static LegendaryDef WanderingGrove = null!;
  public static LegendaryDef AncestralVoice = null!;
  public static LegendaryDef ThicketHex = null!;
  public static LegendaryDef WardOfThorns = null!;
  public static LegendaryDef FrostboundPack = null!;

  public const int TotemSlot = 2;
  /// <summary>Spirit Bolt mends a hero (and its totem) can make a second.</summary>
  public const float MendsPerSecond = 4f;
  /// <summary>Enemies a totem bolt passes through.</summary>
  public const int TotemPierce = 2;
  public const int PackSlot = 5;
  // Base damage of the summons' own abilities; the summoning cast scales them to its numbers.
  private const float TotemShotBase = 34f;
  private const float BiteBase = 32f;

  internal static void Register()
  {
    var hero = new HeroDef("support", "Mireth")
    {
      Title = "the Hearthwarden",
      Description = "A spirit-caller who mends and wards her allies, roots her foes in brambles and fights through a totem and a pack of spirit hounds.",
      Color = 0x8FD694FF,
      Radius = 38f,
      PreferredRange = 520f,
    };
    hero.SetStat(StatId.MaxHp, 760f);
    hero.SetStat(StatId.HpRegen, 4.5f);
    hero.SetStat(StatId.MoveSpeed, 395f);

    WanderingGrove = hero.Legendary(new LegendaryDef("support.wanderinggrove", "Wandering Grove", 1)
    {
      Description = "Verdant Circle forms around you instead and moves with you; it lasts 30% longer.",
    });
    AncestralVoice = hero.Legendary(new LegendaryDef("support.ancestralvoice", "Ancestral Voice", 2)
    {
      Description = "Your Hearth Totem fires your Spirit Bolt, with Spirit Bolt's gems, healing included.",
    });
    ThicketHex = hero.Legendary(new LegendaryDef("support.thickethex", "Thicket Hex", 3)
    {
      Description = "Thornbind Hex leaves a thicket for 4s that roots enemies inside it again every second.",
    });
    WardOfThorns = hero.Legendary(new LegendaryDef("support.wardofthorns", "Ward of Thorns", 4)
    {
      Description = "When Kindred Ward's shield breaks, it bursts into thorns around the ally: 150% of the shield as arcane damage within 250, rooting for 1s.",
    });
    FrostboundPack = hero.Legendary(new LegendaryDef("support.frostboundpack", "Frostbound Pack", 5)
    {
      Description = "Your hounds' bites chill, and when the pack's time runs out each hound still standing bursts in frost: 3x its bite as cold damage within 220, rooting for 1s.",
    });

    RegisterSummons();
    hero.Abilities[0] = SpiritBolt();
    hero.Abilities[1] = VerdantCircle();
    hero.Abilities[TotemSlot] = HearthTotem();
    hero.Abilities[3] = ThornbindHex();
    hero.Abilities[4] = KindredWard();
    hero.Abilities[PackSlot] = CallThePack();
    Def = Content.AddHero(hero);
  }

  // ---- Summons ----

  private static void RegisterSummons()
  {
    var shot = new AbilityDef("support.totem.bolt", "Totem Bolt")
    {
      Description = "Fires a spirit bolt for {damage} arcane damage that passes through 2 enemies.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      Range = 750f,
      WindUp = 0.1f,
      Cooldown = 0f,
      Aim = AimShape.Line,
      Icon = "totembolt",
      Color = 0xE9D29AFF,
    };
    int shotDamage = shot.Value("damage", "Damage", TotemShotBase, ValueKind.Damage);
    shot.OnCast = c => TotemFire(c, shotDamage);
    Totem = new EnemyDef("support.totem", "Hearth Totem")
    {
      Description = "A spirit totem that shoots the nearest enemy.",
      Rank = UnitRank.Summon,
      MaxHp = 250f,
      MoveSpeed = 0f,
      Radius = 28f,
      Mass = 50f,
      CcResist = 1f,
      Color = 0xD9B26BFF,
      Shape = ShapeHint.Hexagon,
      Brain = new StandardBrain { Style = MoveStyle.Stationary },
      CountsForClear = false,
    };
    var use = Totem.Use(shot, 0.7f, 750f);
    use.InitialDelayMin = 0.15f;
    use.InitialDelayMax = 0.3f;
    Content.AddEnemy(Totem);

    var bite = new AbilityDef("support.duskhound.bite", "Spirit Bite")
    {
      Description = "Bites for {damage} physical damage.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Physical,
      Range = 55f,
      WindUp = 0.2f,
      Cooldown = 0f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = 50f,
      Icon = "spiritbite",
      Color = 0x8FB7E6FF,
    };
    int biteDamage = bite.Value("damage", "Damage", BiteBase, ValueKind.Damage);
    bite.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var packSlot = SummonerSlot(c, PackSlot);
      if (packSlot != null) UseBundle(c, packSlot);
      var hit = c.MakeHit(c.Damage(biteDamage));
      if (packSlot?.Legendary == FrostboundPack)
      {
        hit.ChillChance = MathF.Max(hit.ChillChance, 0.6f);
        hit.ChillSlow = MathF.Max(hit.ChillSlow, 0.3f);
      }
      c.DamageCone(c.Caster.Position, c.Dir, c.Caster.Radius + 55f, 50f, in hit);
    };
    Duskhound = new EnemyDef("support.duskhound", "Duskhound")
    {
      Description = "A spirit hound that hunts the nearest enemy.",
      Rank = UnitRank.Summon,
      MaxHp = 280f,
      MoveSpeed = 390f,
      Radius = 26f,
      Mass = 1.5f,
      Color = 0x7AA7D9FF,
      Shape = ShapeHint.Triangle,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.35f, StopDistance = 5f },
      CountsForClear = false,
    };
    var biteUse = Duskhound.Use(bite, 0.9f, 35f);
    biteUse.InitialDelayMin = 0.1f;
    biteUse.InitialDelayMax = 0.3f;
    Content.AddEnemy(Duskhound);
  }

  /// <summary>The summoning hero's slot (gems, legendary) for a summon's cast, or null.</summary>
  private static SlotStats? SummonerSlot(CastContext c, int slot) =>
    c.World.GetUnit(c.Caster.SummonerId)?.Hero?.Slots[slot];

  /// <summary>Summons carry the on-hit part of their summoning slot's bundle (crit, statuses, lifesteal...).</summary>
  private static void UseBundle(CastContext c, SlotStats slot)
  {
    c.Stats = slot.Cast;
    c.Stats.Repeats = 0;
    c.Stats.RecastOnKill = 0f;
  }

  private static void TotemFire(CastContext c, int damage)
  {
    var summoner = c.World.GetUnit(c.Caster.SummonerId);
    var h = summoner?.Hero;
    var totemSlot = h?.Slots[TotemSlot];
    if (totemSlot != null && totemSlot.Legendary == AncestralVoice && h!.Slots[0] != null)
    {
      // Fire the hero's basic attack from the totem with the basic attack's numbers and gems.
      var basic = h.Slots[0];
      c.Slot = basic;
      UseBundle(c, basic);
      c.DamageScale = summoner!.DamageScale;
      c.Empowered = false;
      basic.Def.OnCast?.Invoke(c);
      return;
    }
    if (totemSlot != null) UseBundle(c, totemSlot);
    var spec = c.MakeProjectile(c.Damage(damage), 1500f, 950f, 14f, ProjectileVisual.Spirit, TotemPierce);
    spec.Homing = MathF.Max(spec.Homing, 5f);
    c.FireProjectiles(in spec, c.Origin, c.Dir);
  }

  /// <summary>Kills (quietly) the oldest of this caster's summons of <paramref name="def"/> until at most <paramref name="keep"/> remain.</summary>
  public static void CullSummons(World w, int casterId, EnemyDef def, int keep)
  {
    var units = w.Units;
    while (true)
    {
      int count = 0;
      Unit? oldest = null;
      for (int i = 0; i < units.Count; i++)
      {
        var u = units[i];
        if (u.Dead || !u.Active || u.EnemyDef != def || u.SummonerId != casterId) continue;
        count++;
        if (oldest == null || u.Id < oldest.Id) oldest = u;
      }
      if (count <= keep || oldest == null) return;
      w.Kill(oldest, null, -1, default, quiet: true);
    }
  }

  /// <summary>Living summons of <paramref name="def"/> owned by a caster.</summary>
  public static int CountSummons(World w, int casterId, EnemyDef def)
  {
    int count = 0;
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (!u.Dead && u.Active && u.EnemyDef == def && u.SummonerId == casterId) count++;
    }
    return count;
  }

  private static Unit Spawn(CastContext c, EnemyDef def, Vector2 at, float lifetime, float lifeFraction, float damageScale)
  {
    var u = c.Summon(def, at, lifetime);
    float baseHp = c.CasterAlive ? c.Caster.MaxHp : def.MaxHp / MathF.Max(0.05f, lifeFraction);
    u.MaxHp = u.Hp = MathF.Max(40f, baseHp * lifeFraction);
    u.DamageScale = damageScale;
    u.CooldownScale = 1f / MathF.Max(0.1f, c.Stats.TickRateMult);
    u.CreditAbilityId = c.Ability.Id;
    return u;
  }

  private static Unit? MostWoundedHero(World w, Vector2 near, float range, Team team)
  {
    Unit? best = null;
    float lowest = 0.999f;
    var heroes = w.Heroes;
    for (int i = 0; i < heroes.Count; i++)
    {
      var h = heroes[i];
      if (h.Team != team || !h.Targetable || h.HpFraction >= lowest) continue;
      if (Vector2.Distance(h.Position, near) > range + h.Radius) continue;
      lowest = h.HpFraction;
      best = h;
    }
    return best;
  }

  // ---- Abilities ----

  private static AbilityDef SpiritBolt()
  {
    var a = new AbilityDef("support.spiritbolt", "Spirit Bolt")
    {
      Description = "Looses a spirit bolt for {damage} arcane damage. Its first hit mends the most wounded hero within {mendrange} of the shooter (you included) for {heal}, up to 4 mends a second.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Heal | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      Range = 900f,
      Cooldown = 0.46f,
      WindUp = 0.065f,
      Aim = AimShape.Line,
      Icon = "spiritbolt",
      Color = 0xB7F0C8FF,
    };
    int damage = a.Value("damage", "Damage", 30f, ValueKind.Damage);
    int heal = a.Value("heal", "Mend", 7f, ValueKind.Heal);
    int range = a.Value("range", "Range", 900f, ValueKind.Range);
    int mendRange = a.Value("mendrange", "Mend range", 600f, ValueKind.Plain, false);
    a.AimRadiusValue = range;
    var hooks = new ProjectileHooks
    {
      OnHit = (w, p, _) =>
      {
        // One mend per bolt (pierces, chains and forks of it included), and a hero's bolts share
        // a budget: a crowd must not turn every hit into healing.
        if (p.UserInt != 0) return;
        p.UserInt = 1;
        var shooter = w.GetUnit(p.OwnerId);
        if (shooter == null || p.Slot == null) return;
        var ally = MostWoundedHero(w, shooter.Position, p.Slot.V(mendRange), p.Team);
        if (ally == null) return;
        var hero = shooter.Hero ?? w.GetUnit(shooter.SummonerId)?.Hero;
        if (hero != null && !hero.Budgets[(int)HeroBudget.Mend].TryTakeOne(w.Time, MendsPerSecond, MendsPerSecond)) return;
        w.Heal(ally, p.Slot.V(heal), shooter, p.AbilityId);
      },
    };
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(damage), 1400f, c.V(range), 14f, ProjectileVisual.Spirit);
      spec.Hooks = hooks;
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  private static AbilityDef VerdantCircle()
  {
    var a = new AbilityDef("support.verdant", "Verdant Circle")
    {
      Description = "Blesses the ground within {radius} for {duration}: every 0.5s allies inside heal {heal} and enemies inside take {damage} arcane damage.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Heal | AbilityTags.Periodic | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      Range = 800f,
      Cooldown = 10f,
      WindUp = 0.1f,
      Aim = AimShape.Circle,
      Icon = "verdant",
      Color = 0x6BD98AFF,
    };
    int heal = a.Value("heal", "Heal per tick", 14f, ValueKind.Heal);
    int damage = a.Value("damage", "Damage per tick", 20f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 260f, ValueKind.Area);
    int duration = a.Value("duration", "Duration", 5f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      bool follow = c.Has(WanderingGrove) && c.CasterAlive;
      var at = follow ? c.Caster.Position : c.Aim;
      var z = c.MakeZone(ZoneShape.Circle, at, c.V(radius), 0f, c.V(duration) * (follow ? 1.3f : 1f), ZoneVisual.HealingGround);
      z.HasTickHit = true;
      z.TickInterval = c.TickEvery(0.5f);
      z.TickHit = c.MakeHit(c.Damage(damage));
      z.HealPerTick = c.V(heal);
      if (follow) z.FollowUnitId = c.CasterId;
      c.SpawnZone(in z);
    };
    return a;
  }

  private static AbilityDef HearthTotem()
  {
    var a = new AbilityDef("support.totem", "Hearth Totem")
    {
      Description = "Raises {count} spirit totem(s) for {duration}, each with {life} of your max HP (casting again replaces them). A totem shoots the nearest enemy within {reach} every {interval}s for {damage} arcane damage, passing through 2 enemies.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Summon | AbilityTags.Projectile | AbilityTags.Duration | AbilityTags.Periodic | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      Range = 700f,
      Cooldown = 9.5f,
      WindUp = 0.14f,
      Aim = AimShape.Circle,
      Icon = "totem",
      Color = 0xD9B26BFF,
    };
    int damage = a.Value("damage", "Damage", TotemShotBase, ValueKind.Damage);
    int duration = a.Value("duration", "Duration", 10f, ValueKind.Duration);
    int count = a.Value("count", "Totems", 1f, ValueKind.Count);
    int life = a.Value("life", "Life", 0.35f, ValueKind.Percent, false);
    int interval = a.Value("interval", "Interval", 0.7f, ValueKind.Plain, false);
    int reach = a.Value("reach", "Reach", 750f, ValueKind.Plain, false);
    a.AimRadiusValue = reach;
    a.OnCast = c =>
    {
      int n = c.SummonCount(count);
      CullSummons(c.World, c.CasterId, Totem, 0);
      float scale = c.Damage(damage) / TotemShotBase;
      for (int i = 0; i < n; i++)
      {
        var at = n == 1 ? c.Aim : c.Aim + MathX.FromAngle(MathF.Tau * i / n) * 90f;
        Spawn(c, Totem, at, c.V(duration), c.V(life), scale);
      }
    };
    return a;
  }

  private static AbilityDef ThornbindHex()
  {
    var a = new AbilityDef("support.hex", "Thornbind Hex")
    {
      Description = "Brambles burst from the ground within {radius}: {damage} physical damage, enemies are rooted for {root}, then slowed by {slow} for 2s more.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Physical,
      Range = 850f,
      Cooldown = 7.5f,
      WindUp = 0.1f,
      Aim = AimShape.Circle,
      Icon = "hex",
      Color = 0x5E8C3AFF,
    };
    int damage = a.Value("damage", "Damage", 70f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 230f, ValueKind.Area);
    int root = a.Value("root", "Root", 1.8f, ValueKind.Duration);
    int slow = a.Value("slow", "Slow", 0.3f, ValueKind.Percent, false);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      var hit = c.MakeHit(c.Damage(damage)).WithRoot(c.V(root)).WithSlow(c.V(slow), c.V(root) + 2f);
      hit.KnockOrigin = c.Aim;
      c.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = c.CasterId, Def = c.Ability.Id, Pos = c.Aim, Sub = (byte)ZoneVisual.Thicket, Amount = c.V(radius) });
      c.DamageCircle(c.Aim, c.V(radius), in hit);
      if (!c.Has(ThicketHex)) return;
      var z = c.MakeZone(ZoneShape.Circle, c.Aim, c.V(radius), 0f, 4f * c.Stats.DurationMult, ZoneVisual.Thicket);
      z.HasTickHit = true;
      z.TickInterval = c.TickEvery(1f);
      z.TickHit = c.MakeHit(c.Damage(damage) * 0.2f).WithRoot(0.7f).WithSlow(c.V(slow), 1.5f);
      c.SpawnZone(in z);
    };
    return a;
  }

  private static AbilityDef KindredWard()
  {
    var a = new AbilityDef("support.ward", "Kindred Ward")
    {
      Description = "Wards an ally (yourself when no ally is near the cursor) with a {shield} shield for {duration} and {haste} move speed for {hastetime}.",
      Targeting = TargetingType.UnitAlly,
      Tags = AbilityTags.Spell | AbilityTags.Buff | AbilityTags.Heal | AbilityTags.Duration,
      DamageType = DamageType.Arcane,
      Range = 750f,
      Cooldown = 7.5f,
      WindUp = 0.07f,
      Aim = AimShape.Circle,
      Icon = "ward",
      Color = 0x9FE8E0FF,
    };
    int shield = a.Value("shield", "Shield", 130f, ValueKind.Heal);
    int duration = a.Value("duration", "Duration", 4f, ValueKind.Duration);
    int haste = a.Value("haste", "Haste", 0.25f, ValueKind.Percent, false);
    int hasteTime = a.Value("hastetime", "Haste duration", 3f, ValueKind.Duration);
    a.AimRadiusValue = -1;
    a.OnCast = c =>
    {
      var t = c.Target;
      if (t == null) return;
      c.GiveShield(t, c.V(shield), c.V(duration));
      c.ApplyStatus(t, StatusType.Haste, c.V(hasteTime), c.V(haste));
      if (!c.Has(WardOfThorns)) return;
      var e = c.StartEffect(c.V(duration), 0f, WatchWard);
      e.SurvivesCaster = true;
      e.IntA = t.Id;
      e.FloatA = c.V(shield);
    };
    return a;
  }

  private static readonly Action<Effect> WatchWard = static e =>
  {
    var t = e.World.GetUnit(e.IntA);
    if (t == null || t.Dead)
    {
      e.End();
      return;
    }
    if (t.Shield >= 1f) return;
    float radius = 250f * e.Stats.AreaMult;
    var hit = e.MakeHit(e.FloatA * 1.5f * e.DamageScale, DamageType.Arcane).WithRoot(1f);
    hit.KnockOrigin = t.Position;
    e.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = e.CasterId, Def = e.Ability.Id, Pos = t.Position, Sub = (byte)ZoneVisual.Thicket, Amount = radius });
    e.DamageCircle(t.Position, radius, in hit);
    e.End();
  };

  private static AbilityDef CallThePack()
  {
    var a = new AbilityDef("support.pack", "Call the Pack")
    {
      Description = "Calls {count} spirit hounds at the target point for {duration} (calling again replaces the pack). Each has {life} of your max HP and bites for {damage} physical damage.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Summon | AbilityTags.Duration | AbilityTags.Physical,
      Range = 700f,
      Cooldown = 28f,
      WindUp = 0.2f,
      Aim = AimShape.Circle,
      Icon = "pack",
      Color = 0x6F9BD1FF,
    };
    int count = a.Value("count", "Hounds", 3f, ValueKind.Count);
    int duration = a.Value("duration", "Duration", 15f, ValueKind.Duration);
    int life = a.Value("life", "Life", 0.4f, ValueKind.Percent, false);
    int damage = a.Value("damage", "Bite damage", BiteBase, ValueKind.Damage);
    a.AimRadiusValue = -1;
    a.OnCast = c =>
    {
      int n = c.SummonCount(count);
      CullSummons(c.World, c.CasterId, Duskhound, 0);
      bool frost = c.Has(FrostboundPack);
      float time = c.V(duration);
      Effect? watch = null;
      if (frost)
      {
        watch = c.StartEffect(time, 0f, null, FrostBurst);
        watch.SurvivesCaster = true;
        watch.FloatA = c.Damage(damage) * 3f;
      }
      float scale = c.Damage(damage) / BiteBase;
      for (int i = 0; i < n; i++)
      {
        var at = c.Aim + MathX.FromAngle(MathF.Tau * i / n) * 80f;
        // With Frostbound the watcher ends the pack (and bursts it) just before the hounds would expire.
        var hound = Spawn(c, Duskhound, at, frost ? time + 1f : time, c.V(life), scale);
        watch?.HitIds.Add(hound.Id);
      }
    };
    return a;
  }

  private static readonly Action<Effect> FrostBurst = static e =>
  {
    var w = e.World;
    float radius = 220f * e.Stats.AreaMult;
    for (int i = 0; i < e.HitIds.Count; i++)
    {
      var hound = w.GetUnit(e.HitIds[i]);
      if (hound == null || hound.Dead) continue;
      var hit = e.MakeHit(e.FloatA, DamageType.Cold).WithRoot(1f);
      hit.ChillChance = 1f;
      hit.ChillSlow = MathF.Max(hit.ChillSlow, 0.4f);
      hit.ChillDuration = MathF.Max(hit.ChillDuration, 2.5f);
      hit.KnockOrigin = hound.Position;
      w.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = hound.Id, Def = e.Ability.Id, Pos = hound.Position, Sub = (byte)ZoneVisual.FrostNova, Amount = radius });
      w.HitShape(ZoneShape.Circle, hound.Position, Vector2.UnitX, radius, 0f, 0f, 0f, 0f, in hit, e.CasterAlive ? e.Caster : null, null);
      w.Kill(hound, null, -1, default, quiet: true);
    }
  };
}
