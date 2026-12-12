using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Halvard, a durable melee bruiser with crowd control.</summary>
public static class VanguardHero
{
  public static HeroDef Def = null!;
  public static LegendaryDef Cinderpath = null!;
  public static LegendaryDef GravityWell = null!;
  public static LegendaryDef HomewardSpear = null!;
  public static LegendaryDef VengefulBellow = null!;
  public static LegendaryDef FaultLine = null!;
  /// <summary>Enemies a Sundering Sweep mends the vanguard for (the rest of a big crowd adds nothing).</summary>
  public const int SweepMendCap = 6;

  internal static void Register()
  {
    var hero = new HeroDef("vanguard", "Halvard")
    {
      Title = "the Bulwark",
      Description = "A shield-bearing vanguard who charges into the thick of the fight, pins enemies in place and draws their attention.",
      Color = 0x5B8DD9FF,
      Radius = 42f,
      PreferredRange = 120f,
    };
    hero.SetStat(StatId.MaxHp, 980f);
    hero.SetStat(StatId.HpRegen, 6f);
    hero.SetStat(StatId.MoveSpeed, 385f);
    hero.SetStat(StatId.DamageReduction, 0.12f);

    Cinderpath = hero.Legendary(new LegendaryDef("vanguard.cinderpath", "Cinderpath", 1)
    {
      Description = "Bulwark Rush leaves a trail of fire that burns enemies standing in it for 4s.",
    });
    GravityWell = hero.Legendary(new LegendaryDef("vanguard.gravitywell", "Gravity Well", 2)
    {
      Description = "Tremor Stomp first drags enemies in a wider area towards you, then stuns everything it hits for 1s.",
      ModifyCast = static (AbilityDef _, ref CastStats s) => s.AreaMult *= 1.1f,
    });
    HomewardSpear = hero.Legendary(new LegendaryDef("vanguard.homeward", "Homeward Spear", 3)
    {
      Description = "Longreach Spear flies back to you after reaching its range, hitting enemies again, and pierces 2 more.",
      ModifyCast = static (AbilityDef _, ref CastStats s) => s.Pierce += 2,
    });
    VengefulBellow = hero.Legendary(new LegendaryDef("vanguard.vengeful", "Vengeful Bellow", 4)
    {
      Description = "While Rallying Bellow fortifies you, the damage you take is stored (up to your max HP). When it ends you release it: a shockwave of 150% of the stored damage (at least 60) within the bellow's radius, stunning for 0.6s.",
    });
    FaultLine = hero.Legendary(new LegendaryDef("vanguard.faultline", "Fault Line", 5)
    {
      Description = "Sundering Rift tears open a line of 5 eruptions from you towards the target, one after another; each has 60% of the radius and 70% of the damage.",
    });

    hero.Abilities[0] = Sweep();
    hero.Abilities[1] = Rush();
    hero.Abilities[2] = Stomp();
    hero.Abilities[3] = Spear();
    hero.Abilities[4] = Bellow();
    hero.Abilities[5] = Rift();
    Def = Content.AddHero(hero);
  }

  private static AbilityDef Sweep()
  {
    var a = new AbilityDef("vanguard.sweep", "Sundering Sweep")
    {
      Description = "Sweeps in a wide arc, dealing {damage} physical damage to enemies within {reach}. Each enemy hit mends you for {mend}, up to 6 enemies a sweep.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Area | AbilityTags.Physical,
      Range = 220f,
      Cooldown = 0.62f,
      WindUp = 0.085f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = 65f,
      Icon = "sweep",
      Color = 0xB0C4DEFF,
    };
    int damage = a.Value("damage", "Damage", 44f, ValueKind.Damage);
    int reach = a.Value("reach", "Reach", 220f, ValueKind.Area);
    int mend = a.Value("mend", "Mend per enemy", 2f, ValueKind.Heal);
    a.AimRadiusValue = reach;
    a.OnCast = c =>
    {
      int hits = c.DamageCone(c.Origin, c.Dir, c.V(reach), 65f, c.MakeHit(c.Damage(damage)));
      if (hits > 0 && c.CasterAlive) c.Heal(c.Caster, Math.Min(hits, SweepMendCap) * c.V(mend));
    };
    return a;
  }

  private static AbilityDef Rush()
  {
    var a = new AbilityDef("vanguard.rush", "Bulwark Rush")
    {
      Description = "Charges {distance} behind your shield. Enemies in the way take {damage} damage, are knocked aside and stunned for {stun}.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Movement | AbilityTags.Melee | AbilityTags.Duration | AbilityTags.Physical,
      Range = 520f,
      Cooldown = 6.5f,
      Aim = AimShape.Line,
      Icon = "rush",
      Color = 0x5B8DD9FF,
    };
    int damage = a.Value("damage", "Damage", 65f, ValueKind.Damage);
    int distance = a.Value("distance", "Distance", 520f, ValueKind.Range);
    int stun = a.Value("stun", "Stun", 0.7f, ValueKind.Duration);
    int knock = a.Value("knockback", "Knockback", 220f, ValueKind.Plain, false);
    a.AimRadiusValue = distance;
    Action<Effect> dropFire = DropFire;
    a.OnCast = c =>
    {
      var hit = c.MakeHit(c.Damage(damage)).WithStun(c.V(stun)).WithKnockback(c.V(knock), c.Origin);
      var spec = new DashSpec { HasHit = true, Hit = hit, HitReach = 40f };
      if (c.Has(Cinderpath)) spec.OnTick = dropFire;
      c.Dash(c.Dir, c.V(distance), 1500f, in spec);
    };
    return a;

    void DropFire(Effect e)
    {
      if (e.TickCount % 3 != 0) return;
      var z = e.MakeZone(ZoneShape.Circle, e.Caster.Position, 110f * e.Stats.AreaMult, 0f, 4f * e.Stats.DurationMult, ZoneVisual.FireGround);
      z.HasTickHit = true;
      z.TickInterval = 0.5f;
      z.TickHit = e.MakeHit(e.Damage(damage) * 0.18f, DamageType.Fire);
      e.SpawnZone(in z);
    }
  }

  private static AbilityDef Stomp()
  {
    var a = new AbilityDef("vanguard.stomp", "Tremor Stomp")
    {
      Description = "Slams the ground, dealing {damage} physical damage within {radius} and slowing enemies by {slow} for {slowtime}.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Physical,
      Range = 320f,
      Cooldown = 6f,
      WindUp = 0.14f,
      Aim = AimShape.Circle,
      Icon = "stomp",
      Color = 0xC9A66BFF,
    };
    int damage = a.Value("damage", "Damage", 90f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 320f, ValueKind.Area);
    int slow = a.Value("slow", "Slow", 0.4f, ValueKind.Percent, false);
    int slowTime = a.Value("slowtime", "Slow duration", 2.5f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    Action<Effect> delayedSlam = e => Slam(e, true);
    a.OnCast = c =>
    {
      if (c.Has(GravityWell))
      {
        var pull = c.MakeHit(0f).WithPull(260f, c.Origin);
        pull.AddedDamage = 0f;
        pull.BurnChance = pull.ChillChance = pull.ShockChance = 0f;
        c.DamageCircle(c.Origin, c.V(radius) * 1.6f, in pull);
        c.StartEffect(0.25f, 0f, null, delayedSlam);
        return;
      }
      Slam(c, false);
    };
    return a;

    void Slam(CastContext c, bool stun)
    {
      var origin = c.CasterAlive ? c.Caster.Position : c.Origin;
      var hit = c.MakeHit(c.Damage(damage)).WithSlow(c.V(slow), c.V(slowTime));
      if (stun) hit = hit.WithStun(1f);
      c.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = c.CasterId, Def = c.Ability.Id, Pos = origin, Sub = (byte)ZoneVisual.Shockwave, Amount = c.V(radius) });
      c.DamageCircle(origin, c.V(radius), in hit);
    }
  }

  private static AbilityDef Spear()
  {
    var a = new AbilityDef("vanguard.spear", "Longreach Spear")
    {
      Description = "Hurls a spear up to {range}, dealing {damage} physical damage and piercing {pierce} enemies.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Physical,
      Range = 1100f,
      Cooldown = 5f,
      WindUp = 0.1f,
      Aim = AimShape.Line,
      Icon = "spear",
      Color = 0xD5DBDBFF,
    };
    int damage = a.Value("damage", "Damage", 115f, ValueKind.Damage);
    int pierce = a.Value("pierce", "Pierce", 3f, ValueKind.Count);
    int range = a.Value("range", "Range", 1100f, ValueKind.Range);
    a.AimRadiusValue = range;
    a.AimWidthValue = -1;
    var homeward = new ProjectileHooks
    {
      OnExpire = static (w, p) =>
      {
        if (p.UserInt != 0) return;
        var owner = w.GetUnit(p.OwnerId);
        if (owner == null || owner.Dead) return;
        var back = new ProjectileSpec
        {
          Speed = p.Speed,
          Range = Vector2.Distance(p.Position, owner.Position) + 50f,
          Radius = p.Radius,
          Hit = p.Hit,
          Visual = p.Visual,
          Pierce = 99,
          Homing = 8f,
          HomingTargetId = 0,
          PassThroughWalls = true,
          Slot = p.Slot,
          UserInt = 1,
        };
        w.SpawnProjectile(in back, p.Position, owner.Position - p.Position);
      },
    };
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(damage), 1700f, c.V(range), 28f, ProjectileVisual.Spear, c.Count(pierce));
      spec.Hit = spec.Hit.WithKnockDir(60f, c.Dir);
      if (c.Has(HomewardSpear)) spec.Hooks = homeward;
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  private static AbilityDef Bellow()
  {
    var a = new AbilityDef("vanguard.bellow", "Rallying Bellow")
    {
      Description = "Taunts enemies within {radius} for {taunt}. You take {selfdr} less damage and nearby allies {allydr} less, for {duration}.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Buff | AbilityTags.Area | AbilityTags.Duration,
      Range = 480f,
      Cooldown = 13f,
      WindUp = 0.07f,
      Aim = AimShape.Circle,
      Icon = "bellow",
      Color = 0xE67E22FF,
    };
    int radius = a.Value("radius", "Radius", 480f, ValueKind.Area);
    int taunt = a.Value("taunt", "Taunt", 2.5f, ValueKind.Duration);
    int selfDr = a.Value("selfdr", "Damage reduction", 0.4f, ValueKind.Percent, false);
    int allyDr = a.Value("allydr", "Ally damage reduction", 0.15f, ValueKind.Percent, false);
    int duration = a.Value("duration", "Duration", 5f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      var w = c.World;
      w.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = c.CasterId, Def = c.Ability.Id, Pos = c.Origin, Sub = (byte)ZoneVisual.Shockwave, Amount = c.V(radius) });
      var hostiles = w.RentUnitList();
      c.FindHostiles(c.Origin, c.V(radius), hostiles);
      foreach (var e in hostiles) c.ApplyStatus(e, StatusType.Taunt, c.V(taunt));
      w.ReturnUnitList(hostiles);
      c.ApplyStatus(c.Caster, StatusType.Fortify, c.V(duration), c.V(selfDr));
      var heroes = w.Heroes;
      for (int i = 0; i < heroes.Count; i++)
        if (heroes[i] is var ally && ally != c.Caster && !ally.Dead && Vector2.Distance(ally.Position, c.Origin) <= c.V(radius) + ally.Radius)
          c.ApplyStatus(ally, StatusType.Fortify, c.V(duration), c.V(allyDr));
      if (!c.Has(VengefulBellow) || !c.CasterAlive) return;
      // Recasting while a release is pending releases the old one first.
      var effects = w.Effects;
      for (int i = 0; i < effects.Count; i++)
        if (effects[i].Alive && effects[i].IntA == VengeanceMarker && effects[i].CasterId == c.CasterId) effects[i].End();
      var fx = c.StartEffect(c.V(duration), 0f, StoreVengeance, ReleaseVengeance);
      fx.IntA = VengeanceMarker;
      fx.FloatB = c.Caster.Hp + c.Caster.Shield;
      fx.VecA = new Vector2(c.V(radius), 0f);
    };
    return a;
  }

  private const int VengeanceMarker = 0x56454E47;

  /// <summary>Damage stored so far by a Vengeful Bellow effect.</summary>
  public static float StoredVengeance(Effect e) => e.FloatA;

  /// <summary>Counts every drop of life and shield as stored damage; healing doesn't subtract.</summary>
  private static readonly Action<Effect> StoreVengeance = static e =>
  {
    float now = e.Caster.Hp + e.Caster.Shield;
    // A horde's bites add up fast: the store is capped at max HP.
    if (now < e.FloatB) e.FloatA = MathF.Min(e.Caster.MaxHp, e.FloatA + e.FloatB - now);
    e.FloatB = now;
  };

  private static readonly Action<Effect> ReleaseVengeance = static e =>
  {
    if (!e.CasterAlive) return;
    StoreVengeance(e);
    var at = e.Caster.Position;
    float radius = e.VecA.X;
    float damage = MathF.Max(60f * e.DamageScale, e.FloatA * 1.5f) * e.Stats.DamageMult;
    var hit = e.MakeHit(damage, DamageType.Physical).WithStun(0.6f).WithKnockback(80f, at);
    e.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = e.CasterId, Def = e.Ability.Id, Pos = at, Sub = (byte)ZoneVisual.Shockwave, Amount = radius });
    e.DamageCircle(at, radius, in hit);
  };

  private static AbilityDef Rift()
  {
    var a = new AbilityDef("vanguard.rift", "Sundering Rift")
    {
      Description = "Splits the earth at a point: after {delay} it erupts for {damage} physical damage within {radius}, stunning for {stun}.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Physical,
      Range = 900f,
      Cooldown = 32f,
      WindUp = 0.18f,
      Aim = AimShape.Circle,
      Icon = "rift",
      Color = 0xA04000FF,
    };
    int damage = a.Value("damage", "Damage", 340f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 360f, ValueKind.Area);
    int delay = a.Value("delay", "Delay", 0.9f, ValueKind.Plain, false);
    int stun = a.Value("stun", "Stun", 1.6f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      if (!c.Has(FaultLine))
      {
        Erupt(c, c.Aim, c.V(delay), 1f, 1f);
        return;
      }
      // Five eruptions from just in front of the caster to the target point.
      var start = c.Origin + c.Dir * (c.Caster.Radius + 60f);
      var end = c.Aim;
      if (Vector2.Dot(end - start, c.Dir) < 300f) end = start + c.Dir * 300f;
      for (int i = 0; i < FaultLineEruptions; i++)
      {
        var at = Vector2.Lerp(start, end, i / (float)(FaultLineEruptions - 1));
        Erupt(c, at, c.V(delay) * 0.6f + 0.12f * i, 0.6f, 0.7f);
      }
    };
    return a;

    void Erupt(CastContext c, Vector2 at, float wait, float size, float power)
    {
      at = c.World.Room.ClampToBounds(at, 20f);
      var z = c.MakeZone(ZoneShape.Circle, at, c.V(radius) * size, wait, 0f, ZoneVisual.Eruption);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(damage) * power).WithStun(c.V(stun)).WithKnockback(90f, at);
      c.SpawnZone(in z);
    }
  }

  public const int FaultLineEruptions = 5;
}
