using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Ondrel, a fragile elementalist: fire, lightning and frost bursts that reward aim and positioning.</summary>
public static class MageHero
{
  public static HeroDef Def = null!;
  public static LegendaryDef ScorchedPath = null!;
  public static LegendaryDef Stormweaver = null!;
  public static LegendaryDef Rewind = null!;
  public static LegendaryDef GlacialSpikes = null!;
  public static LegendaryDef ShatteredStar = null!;

  /// <summary>Seconds after Flicker during which Rewind can blink back.</summary>
  public const float RewindWindow = 3f;
  /// <summary>Lockout before the Rewind recast is possible.</summary>
  public const float RewindLockout = 0.35f;
  private const int RewindMarker = 0x52574E44;

  internal static void Register()
  {
    var hero = new HeroDef("mage", "Ondrel")
    {
      Title = "the Stormwright",
      Description = "A fragile elementalist who burns, shocks and freezes whole packs, then blinks away before they reach him.",
      Color = 0xE0613AFF,
      Radius = 36f,
      PreferredRange = 560f,
    };
    hero.SetStat(StatId.MaxHp, 660f);
    hero.SetStat(StatId.HpRegen, 3f);
    hero.SetStat(StatId.MoveSpeed, 400f);
    hero.SetStat(StatId.CritChance, 0.06f);

    ScorchedPath = hero.Legendary(new LegendaryDef("mage.scorchedpath", "Scorched Path", 1)
    {
      Description = "Searing Tide leaves burning ground along its whole path for 3s.",
    });
    Stormweaver = hero.Legendary(new LegendaryDef("mage.stormweaver", "Stormweaver", 2)
    {
      Description = "Arc Lash leaves a storm cloud wherever it strikes; the cloud shocks and damages enemies beneath it for 2.5s.",
    });
    Rewind = hero.Legendary(new LegendaryDef("mage.rewind", "Rewind", 3)
    {
      Description = "For 3s after Flicker, cast it again to blink back to where you started. Both blinks leave a burst; the cooldown counts from the first.",
    });
    GlacialSpikes = hero.Legendary(new LegendaryDef("mage.glacialspikes", "Glacial Spikes", 4)
    {
      Description = "Rime Nova also flings 8 ice shards outwards that pierce 2 enemies and chill.",
    });
    ShatteredStar = hero.Legendary(new LegendaryDef("mage.shatteredstar", "Shattered Star", 5)
    {
      Description = "Skyfall splits into three smaller meteors (60% of the radius, 55% of the damage and burning ground each) that land one after another around the target.",
    });

    hero.Abilities[0] = CinderBolt();
    hero.Abilities[1] = SearingTide();
    hero.Abilities[2] = ArcLash();
    hero.Abilities[3] = Flicker();
    hero.Abilities[4] = RimeNova();
    hero.Abilities[5] = Skyfall();
    Def = Content.AddHero(hero);
  }

  private static AbilityDef CinderBolt()
  {
    var a = new AbilityDef("mage.cinderbolt", "Cinder Bolt")
    {
      Description = "Hurls a bolt of fire for {damage} fire damage that bursts for {splash} fire damage on enemies within {radius}.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Area | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      Range = 950f,
      Cooldown = 0.46f,
      WindUp = 0.065f,
      Aim = AimShape.Line,
      Icon = "cinderbolt",
      Color = 0xFF8C42FF,
    };
    int damage = a.Value("damage", "Damage", 27f, ValueKind.Damage);
    int splash = a.Value("splash", "Splash damage", 24f, ValueKind.Damage);
    int radius = a.Value("radius", "Splash radius", 115f, ValueKind.Area);
    int range = a.Value("range", "Range", 950f, ValueKind.Range);
    a.AimRadiusValue = range;
    var hooks = new ProjectileHooks
    {
      OnHit = (w, p, target) =>
      {
        var slot = p.Slot;
        if (slot == null) return;
        float direct = slot.V(damage);
        // Same scaling as the direct hit (empowered casts, enemy scaling) via the ratio.
        float amount = direct > 0f ? p.Hit.Damage * p.DamageMult * slot.V(splash) / direct : 0f;
        var hit = p.Hit;
        hit.Damage = amount;
        hit.KnockOrigin = target.Position;
        hit.Flags &= ~HitFlags.KnockAlongDir;
        float r = slot.V(radius);
        w.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = p.Id, Def = p.AbilityId, Pos = target.Position, Sub = (byte)ZoneVisual.Eruption, Amount = r });
        w.HitShape(ZoneShape.Circle, target.Position, Vector2.UnitX, r, 0f, 0f, 0f, 0f, in hit, w.GetUnit(p.OwnerId), p.HitIds);
      },
    };
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(damage), 1500f, c.V(range), 16f, ProjectileVisual.Fireball);
      spec.Hooks = hooks;
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  private static AbilityDef SearingTide()
  {
    var a = new AbilityDef("mage.tide", "Searing Tide")
    {
      Description = "Sends a wall of flame {width} wide across {range}, dealing {damage} fire damage to everything it passes and igniting it for {burn} of the hit per second.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Spell | AbilityTags.Projectile | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      Range = 800f,
      Cooldown = 6f,
      WindUp = 0.14f,
      Aim = AimShape.Line,
      Icon = "tide",
      Color = 0xFF5A1FFF,
    };
    int damage = a.Value("damage", "Damage", 105f, ValueKind.Damage);
    int width = a.Value("width", "Width", 220f, ValueKind.Area);
    int range = a.Value("range", "Range", 800f, ValueKind.Range);
    int burn = a.Value("burn", "Burn per second", 0.35f, ValueKind.Percent, false);
    a.AimRadiusValue = range;
    a.AimWidthValue = width;
    a.OnCast = c =>
    {
      float length = c.V(range);
      var spec = c.MakeProjectile(c.Damage(damage), 950f, length, c.V(width) * 0.5f, ProjectileVisual.FlameWave, 999);
      spec.SpreadDeg = 50f;
      spec.Hit.BurnChance = 1f;
      spec.Hit.BurnDpsFraction = MathF.Max(spec.Hit.BurnDpsFraction, c.V(burn));
      if (c.Has(ScorchedPath))
      {
        spec.Hooks = ScorchedPathHooks;
        spec.UserInt = (int)length;
      }
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  /// <summary>Each wave (Splitshot fans included) burns the ground it covered, up to a wall.</summary>
  private static readonly ProjectileHooks ScorchedPathHooks = new()
  {
    OnExpire = static (w, p) =>
    {
      float travelled = p.UserInt - MathF.Max(0f, p.RangeLeft);
      if (travelled < 40f) return;
      var dir = p.Direction;
      var cast = p.Slot?.Cast ?? CastStats.Default;
      var spec = new ZoneSpec
      {
        Shape = ZoneShape.Line,
        Visual = ZoneVisual.FireGround,
        Position = p.Position - dir * travelled,
        Direction = dir,
        Length = travelled,
        Width = p.Radius * 1.6f,
        Duration = 3f * cast.DurationMult,
        TickInterval = 0.5f / MathF.Max(0.1f, cast.TickRateMult),
        HasTickHit = true,
        TickHit = p.Hit.WithDamage(p.Hit.Damage * 0.16f),
        Team = p.Team,
        OwnerId = p.OwnerId,
        OwnerPlayer = p.OwnerPlayer,
        AbilityId = p.AbilityId,
        Slot = p.Slot,
      };
      spec.TickHit.Flags &= ~HitFlags.KnockAlongDir;
      spec.TickHit.Knockback = 0f;
      w.SpawnZone(in spec);
    },
  };

  private static AbilityDef ArcLash()
  {
    var a = new AbilityDef("mage.arclash", "Arc Lash")
    {
      Description = "Looses lightning at an enemy: {damage} lightning damage, then it leaps to {bounces} more enemies within {reach} of each other, losing {falloff} per leap. Every target is shocked and takes {shock} more damage for 3s.",
      Targeting = TargetingType.UnitEnemy,
      Tags = AbilityTags.Spell | AbilityTags.Chain | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      Range = 850f,
      Cooldown = 4.6f,
      WindUp = 0.1f,
      Aim = AimShape.Circle,
      Icon = "arclash",
      Color = 0x8FB8FFFF,
    };
    int damage = a.Value("damage", "Damage", 100f, ValueKind.Damage);
    int bounces = a.Value("bounces", "Leaps", 4f, ValueKind.Count);
    int reach = a.Value("reach", "Leap reach", 450f, ValueKind.Range);
    int falloff = a.Value("falloff", "Loss per leap", 0.1f, ValueKind.Percent, false);
    int shock = a.Value("shock", "Shock", 0.15f, ValueKind.Percent, false);
    a.AimRadiusValue = -1;
    var hooks = new ProjectileHooks
    {
      OnHit = (w, p, target) =>
      {
        var slot = p.Slot;
        if (slot == null) return;
        if (slot.Legendary == Stormweaver) SpawnCloud(w, p, target.Position);
        p.DamageMult *= 1f - slot.V(falloff);
      },
    };
    a.OnCast = c =>
    {
      var target = c.Target;
      if (target == null) return;
      var spec = c.MakeProjectile(c.Damage(damage), 2600f, c.Range + 300f, 18f, ProjectileVisual.Lightning);
      spec.Chain += c.Count(bounces);
      spec.ChainRange = c.V(reach);
      spec.Homing = MathF.Max(spec.Homing, 30f);
      spec.HomingTargetId = target.Id;
      spec.PassThroughWalls = true;
      spec.Hit.ShockChance = 1f;
      spec.Hit.ShockAmp = MathF.Max(spec.Hit.ShockAmp, c.V(shock));
      spec.Hooks = hooks;
      c.FireProjectiles(in spec, c.Origin, target.Position - c.Origin);
    };
    return a;
  }

  private static void SpawnCloud(World w, Projectile p, Vector2 at)
  {
    var cast = p.Slot?.Cast ?? CastStats.Default;
    var spec = new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.StormCloud,
      Position = at,
      Direction = Vector2.UnitX,
      Radius = 150f * cast.AreaMult,
      Duration = 2.5f * cast.DurationMult,
      TickInterval = 0.5f / MathF.Max(0.1f, cast.TickRateMult),
      HasTickHit = true,
      TickHit = p.Hit.WithDamage(p.Hit.Damage * p.DamageMult * 0.22f),
      Team = p.Team,
      OwnerId = p.OwnerId,
      OwnerPlayer = p.OwnerPlayer,
      AbilityId = p.AbilityId,
      Slot = p.Slot,
    };
    spec.TickHit.Flags &= ~HitFlags.KnockAlongDir;
    spec.TickHit.Knockback = 0f;
    w.SpawnZone(in spec);
  }

  private static AbilityDef Flicker()
  {
    var a = new AbilityDef("mage.flicker", "Flicker")
    {
      Description = "Blinks up to {range} to the target point. Where you stood, a static burst deals {damage} lightning damage within {radius} and shocks.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      Range = 450f,
      Cooldown = 7f,
      Aim = AimShape.Circle,
      Icon = "flicker",
      Color = 0xB89CFFFF,
    };
    int damage = a.Value("damage", "Damage", 60f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 220f, ValueKind.Area);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var hero = c.Caster;
      if (c.Has(Rewind) && TryRewind(c, damage, radius)) return;
      var from = hero.Position;
      Burst(c, from, damage, radius);
      BlinkTo(c, BlinkDestination(c.World.Room, from, c.Aim, hero.Radius));
      if (c.Has(Rewind)) OpenRewindWindow(c, from);
    };
    return a;
  }

  /// <summary>
  /// Where a blink from <paramref name="from"/> towards <paramref name="to"/> lands: the target if
  /// free, else the free spot closest to it on the way back towards the caster (never inside an
  /// obstacle or out of the room). Blinks pass over obstacles.
  /// </summary>
  public static Vector2 BlinkDestination(RoomGeometry room, Vector2 from, Vector2 to, float radius)
  {
    to = room.ClampToBounds(to, radius);
    if (!room.IsBlocked(to, radius)) return to;
    var back = from - to;
    float length = back.Length();
    if (length > 1f)
    {
      var dir = back / length;
      float step = MathF.Max(8f, radius * 0.5f);
      for (float d = step; d < length; d += step)
      {
        var p = to + dir * d;
        if (!room.IsBlocked(p, radius)) return p;
      }
    }
    return room.NearestFree(from, radius);
  }

  private static void BlinkTo(CastContext c, Vector2 to)
  {
    c.Teleport(to);
    c.World.Emit(new SimEvent { Type = SimEventType.Dash, Source = c.CasterId, Pos = c.Caster.Position });
  }

  private static void Burst(CastContext c, Vector2 at, int damage, int radius)
  {
    var hit = c.MakeHit(c.Damage(damage));
    hit.ShockChance = 1f;
    hit.KnockOrigin = at;
    c.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = c.CasterId, Def = c.Ability.Id, Pos = at, Sub = (byte)ZoneVisual.Shockwave, Amount = c.V(radius) });
    c.DamageCircle(at, c.V(radius), in hit);
  }

  private static bool TryRewind(CastContext c, int damage, int radius)
  {
    var effects = c.World.Effects;
    for (int i = 0; i < effects.Count; i++)
    {
      var e = effects[i];
      if (!e.Alive || e.IntA != RewindMarker || e.CasterId != c.CasterId) continue;
      Burst(c, c.Caster.Position, damage, radius);
      BlinkTo(c, e.VecA);
      var h = c.Caster.Hero;
      if (h != null && c.SlotIndex >= 0)
      {
        h.Cooldowns[c.SlotIndex] = MathF.Max(0f, c.Slot.Cooldown - (c.World.Time - e.FloatA));
        h.CooldownTotals[c.SlotIndex] = c.Slot.Cooldown;
      }
      e.End();
      return true;
    }
    return false;
  }

  private static void OpenRewindWindow(CastContext c, Vector2 from)
  {
    var e = c.StartEffect(RewindWindow, 0f, RewindWatch, RewindClosed);
    // Survives death so the window still closes with the full cooldown.
    e.SurvivesCaster = true;
    e.IntA = RewindMarker;
    e.VecA = from;
    e.FloatA = c.World.Time;
    var h = c.Caster.Hero;
    if (h != null && c.SlotIndex >= 0)
    {
      h.Cooldowns[c.SlotIndex] = RewindLockout;
      h.CooldownTotals[c.SlotIndex] = RewindLockout;
    }
  }

  /// <summary>Dying closes the window.</summary>
  private static readonly Action<Effect> RewindWatch = static e =>
  {
    if (!e.CasterAlive) e.End();
  };

  /// <summary>The window closed unused: the rest of the cooldown, counted from the first blink.</summary>
  private static readonly Action<Effect> RewindClosed = static e =>
  {
    var h = e.Caster.Hero;
    if (h == null || e.SlotIndex < 0 || e.Caster.Id != e.CasterId) return;
    float left = e.Slot.Cooldown - (e.World.Time - e.FloatA);
    h.Cooldowns[e.SlotIndex] = MathF.Max(h.Cooldowns[e.SlotIndex], left);
    h.CooldownTotals[e.SlotIndex] = e.Slot.Cooldown;
  };

  private static AbilityDef RimeNova()
  {
    var a = new AbilityDef("mage.rimenova", "Rime Nova")
    {
      Description = "Frost bursts from you: {damage} cold damage within {radius}, rooting enemies for {root} and chilling them by {chill} for {chilltime}.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Cold,
      DamageType = DamageType.Cold,
      Range = 300f,
      Cooldown = 8f,
      WindUp = 0.07f,
      Aim = AimShape.Circle,
      Icon = "rimenova",
      Color = 0x7FD4FFFF,
    };
    int damage = a.Value("damage", "Damage", 75f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 300f, ValueKind.Area);
    int root = a.Value("root", "Root", 1.1f, ValueKind.Duration);
    int chill = a.Value("chill", "Chill", 0.35f, ValueKind.Percent, false);
    int chillTime = a.Value("chilltime", "Chill duration", 3f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      var origin = c.CasterAlive ? c.Caster.Position : c.Origin;
      var hit = c.MakeHit(c.Damage(damage)).WithRoot(c.V(root));
      hit.ChillChance = 1f;
      hit.ChillSlow = MathF.Max(hit.ChillSlow, c.V(chill));
      hit.ChillDuration = MathF.Max(hit.ChillDuration, c.V(chillTime));
      hit.KnockOrigin = origin;
      c.World.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = c.CasterId, Def = c.Ability.Id, Pos = origin, Sub = (byte)ZoneVisual.FrostNova, Amount = c.V(radius) });
      c.DamageCircle(origin, c.V(radius), in hit);
      if (!c.Has(GlacialSpikes)) return;
      var spec = c.MakeProjectile(c.Damage(damage) * 0.45f, 1300f, 750f, 14f, ProjectileVisual.IceShard, 2);
      spec.Hit.ChillChance = 1f;
      spec.Hit.ChillSlow = hit.ChillSlow;
      spec.Hit.ChillDuration = hit.ChillDuration;
      // Offset each echo so repeated rings fill the gaps.
      float offset = c.RepeatIndex * 0.2f;
      for (int i = 0; i < 8; i++) c.World.SpawnProjectile(in spec, origin, MathX.FromAngle(offset + i * MathF.Tau / 8f));
    };
    return a;
  }

  private static AbilityDef Skyfall()
  {
    var a = new AbilityDef("mage.skyfall", "Skyfall")
    {
      Description = "Calls a meteor onto the target area: after {delay}s it strikes for {damage} fire damage within {radius}, then the ground burns for {duration}, dealing {burn} fire damage every 0.5s.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Periodic | AbilityTags.Fire,
      DamageType = DamageType.Fire,
      Range = 1000f,
      Cooldown = 35f,
      WindUp = 0.18f,
      Aim = AimShape.Circle,
      Icon = "skyfall",
      Color = 0xFF3B1FFF,
    };
    int damage = a.Value("damage", "Damage", 380f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 300f, ValueKind.Area);
    int delay = a.Value("delay", "Delay", 1f, ValueKind.Plain, false);
    int burn = a.Value("burn", "Burn per tick", 28f, ValueKind.Damage);
    int duration = a.Value("duration", "Burning ground", 4f, ValueKind.Duration);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      float wait = c.V(delay);
      if (!c.Has(ShatteredStar))
      {
        Meteor(c, c.Aim, wait, 1f, 1f);
        return;
      }
      // Three smaller meteors in a triangle around the target, one after another.
      float spacing = c.V(radius) * 0.65f;
      for (int i = 0; i < 3; i++)
      {
        var offset = MathX.Rotate(c.Dir, MathF.PI + i * MathF.Tau / 3f) * spacing;
        Meteor(c, c.Aim + offset, wait + 0.2f * i, 0.6f, 0.55f);
      }
    };
    return a;

    void Meteor(CastContext c, Vector2 at, float wait, float size, float power)
    {
      at = c.World.Room.ClampToBounds(at, 20f);
      var z = c.MakeZone(ZoneShape.Circle, at, c.V(radius) * size, wait, c.V(duration), ZoneVisual.Meteor);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(damage) * power).WithKnockback(60f, at);
      z.HasTickHit = true;
      z.TickInterval = c.TickEvery(0.5f);
      z.TickHit = c.MakeHit(c.Damage(burn) * power);
      z.Hooks = EnemyAbilities.FireGroundHooks;
      c.SpawnZone(in z);
    }
  }
}
