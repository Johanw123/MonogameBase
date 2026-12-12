using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Sela, a mobile ranged marksman with sustained damage.</summary>
public static class MarksmanHero
{
  public const int MaxSnares = 3;
  public static HeroDef Def = null!;
  public static LegendaryDef SplinteringShot = null!;
  public static LegendaryDef PartingGift = null!;
  public static LegendaryDef RicochetVolley = null!;
  public static LegendaryDef HuntersRain = null!;
  public static LegendaryDef GatheringThorns = null!;

  /// <summary>How far from the target point Hunter's Rain looks for an enemy to follow.</summary>
  public const float HuntersRainPick = 300f;

  // Shared by Briar Snare and the Parting Gift legendary.
  private static int snareDamage, snareRoot, snareTrigger, snareRadius, snareLifetime;
  private static AbilityDef snare = null!;

  internal static void Register()
  {
    var hero = new HeroDef("marksman", "Sela")
    {
      Title = "the Thornshot",
      Description = "A nimble archer who keeps her distance, rains arrows on packs and pins down anything that gets close.",
      Color = 0x6CC76AFF,
      Radius = 38f,
      PreferredRange = 600f,
    };
    hero.SetStat(StatId.MaxHp, 780f);
    hero.SetStat(StatId.HpRegen, 4f);
    hero.SetStat(StatId.MoveSpeed, 410f);
    hero.SetStat(StatId.CritChance, 0.1f);
    hero.SetStat(StatId.CritMultiplier, 1.75f);

    SplinteringShot = hero.Legendary(new LegendaryDef("marksman.splintering", "Splintering Shot", 1)
    {
      Description = "Lancing Shot splits into three on its first hit; the splinters keep piercing.",
    });
    HuntersRain = hero.Legendary(new LegendaryDef("marksman.huntersrain", "Hunter's Rain", 2)
    {
      Description = "Hailfall locks onto the enemy nearest the target point and follows it, lasting 1s longer.",
    });
    GatheringThorns = hero.Legendary(new LegendaryDef("marksman.gathering", "Gathering Thorns", 4)
    {
      Description = "A sprung Briar Snare drags enemies within nearly twice its radius to its centre, then snaps shut on everything within 30% more than its radius.",
    });
    PartingGift = hero.Legendary(new LegendaryDef("marksman.partinggift", "Parting Gift", 3)
    {
      Description = "Evasive Roll leaves a primed Briar Snare where you started.",
    });
    RicochetVolley = hero.Legendary(new LegendaryDef("marksman.ricochet", "Ricochet Volley", 5)
    {
      Description = "Relentless Volley arrows chain to 2 more enemies and fire 25% faster.",
      ModifyCast = static (AbilityDef _, ref CastStats s) => s.Chain += 2,
    });

    snare = Snare();
    hero.Abilities[0] = Quickdraw();
    hero.Abilities[1] = LancingShot();
    hero.Abilities[2] = Hailfall();
    hero.Abilities[3] = Roll();
    hero.Abilities[4] = snare;
    hero.Abilities[5] = Volley();
    Def = Content.AddHero(hero);
  }

  private static AbilityDef Quickdraw()
  {
    var a = new AbilityDef("marksman.quickdraw", "Quickdraw")
    {
      Description = "Looses an arrow for {damage} physical damage that pierces {pierce} enemies and slows what it hits by {slow} for 1s. Empowered arrows deal double damage and pierce 3 more.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Physical,
      Range = 1000f,
      Cooldown = 0.42f,
      WindUp = 0.06f,
      Aim = AimShape.Line,
      Icon = "quickdraw",
      Color = 0xA9DFBFFF,
    };
    int damage = a.Value("damage", "Damage", 31f, ValueKind.Damage);
    int range = a.Value("range", "Range", 1000f, ValueKind.Range);
    int pierce = a.Value("pierce", "Pierce", 2f, ValueKind.Count);
    int slow = a.Value("slow", "Slow", 0.25f, ValueKind.Percent, false);
    a.AimRadiusValue = range;
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(damage), 2100f, c.V(range), 14f, ProjectileVisual.Arrow, c.Count(pierce));
      // Pinning arrows: what chases the marksman is slowed, so she can keep her distance.
      spec.Hit = spec.Hit.WithSlow(c.V(slow), 1f);
      if (c.Empowered)
      {
        spec.Pierce += 3;
        spec.Radius = 22f;
        spec.Visual = ProjectileVisual.HeavyArrow;
      }
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  private static AbilityDef LancingShot()
  {
    var a = new AbilityDef("marksman.lance", "Lancing Shot")
    {
      Description = "Draws a heavy arrow that flies {range} through every enemy, dealing {damage} damage, {falloff} less per enemy pierced.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Physical,
      Range = 1700f,
      Cooldown = 6.5f,
      WindUp = 0.2f,
      Aim = AimShape.Line,
      Icon = "lance",
      Color = 0x27AE60FF,
    };
    int damage = a.Value("damage", "Damage", 200f, ValueKind.Damage);
    int range = a.Value("range", "Range", 1700f, ValueKind.Range);
    int falloff = a.Value("falloff", "Falloff", 0.15f, ValueKind.Percent, false);
    a.AimRadiusValue = range;
    var splinter = new ProjectileHooks
    {
      OnHit = static (w, p, _) =>
      {
        if (p.UserInt != 0) return;
        p.UserInt = 1;
        var dir = p.Direction;
        for (int side = -1; side <= 1; side += 2)
        {
          var child = w.CloneProjectile(p, MathX.Rotate(dir, side * 0.38f));
          child.UserInt = 1;
          child.DamageMult *= 0.7f;
        }
      },
    };
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(damage), 2600f, c.V(range), 30f, ProjectileVisual.HeavyArrow, 99);
      spec.Falloff = c.V(falloff);
      spec.MinDamageMult = 0.3f;
      spec.PassThroughWalls = false;
      if (c.Has(SplinteringShot)) spec.Hooks = splinter;
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  private static AbilityDef Hailfall()
  {
    var a = new AbilityDef("marksman.hailfall", "Hailfall")
    {
      Description = "Rains arrows on an area of {radius} for {duration}: {damage} damage every 0.35s and {slow} slow.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Attack | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Periodic | AbilityTags.Physical,
      Range = 1000f,
      Cooldown = 7.5f,
      WindUp = 0.1f,
      Aim = AimShape.Circle,
      Icon = "hailfall",
      Color = 0x52BE80FF,
    };
    int damage = a.Value("damage", "Damage per volley", 24f, ValueKind.Damage);
    int radius = a.Value("radius", "Radius", 270f, ValueKind.Area);
    int duration = a.Value("duration", "Duration", 3.5f, ValueKind.Duration);
    int slow = a.Value("slow", "Slow", 0.3f, ValueKind.Percent, false);
    a.AimRadiusValue = radius;
    a.OnCast = c =>
    {
      bool hunt = c.Has(HuntersRain);
      var prey = hunt ? c.World.NearestUnit(c.Aim, HuntersRainPick, c.Team, hostile: true, 0) : null;
      var z = c.MakeZone(ZoneShape.Circle, prey?.Position ?? c.Aim, c.V(radius), 0.3f, c.V(duration) + (hunt ? 1f : 0f), ZoneVisual.ArrowRain);
      if (prey != null) z.FollowUnitId = prey.Id;
      z.HasTickHit = true;
      z.TickInterval = c.TickEvery(0.35f);
      z.TickHit = c.MakeHit(c.Damage(damage)).WithSlow(c.V(slow), 0.6f);
      c.SpawnZone(in z);
    };
    return a;
  }

  private static AbilityDef Roll()
  {
    var a = new AbilityDef("marksman.roll", "Evasive Roll")
    {
      Description = "Rolls {distance}, untouchable on the way. Your next Quickdraw within {window} deals +{empower} damage and pierces.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Movement | AbilityTags.Buff,
      Range = 400f,
      Cooldown = 3.5f,
      Aim = AimShape.Line,
      Icon = "roll",
      Color = 0xF7DC6FFF,
    };
    int distance = a.Value("distance", "Distance", 400f, ValueKind.Range);
    int empower = a.Value("empower", "Empower", 1f, ValueKind.Percent, false);
    int window = a.Value("window", "Window", 4f, ValueKind.Duration);
    a.AimRadiusValue = distance;
    a.OnCast = c =>
    {
      var start = c.Origin;
      c.Dash(c.Dir, c.V(distance), 1600f, new DashSpec { Invulnerable = true });
      c.ApplyStatus(c.Caster, StatusType.Empower, c.V(window), c.V(empower));
      if (c.Has(PartingGift)) PlaceSnare(c, start, c.Caster.Hero?.Slots[4] ?? SlotStats.Default(snare), armDelay: 0.2f);
    };
    return a;
  }

  private static AbilityDef Snare()
  {
    var a = new AbilityDef("marksman.snare", "Briar Snare")
    {
      Description = "Sets a hidden snare (up to 3). When an enemy steps on it, enemies within {radius} take {damage} damage and are rooted for {root}.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Trap | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Physical,
      Range = 750f,
      Cooldown = 6f,
      WindUp = 0.07f,
      Aim = AimShape.Circle,
      Icon = "snare",
      Color = 0x873600FF,
    };
    snareDamage = a.Value("damage", "Damage", 60f, ValueKind.Damage);
    snareRoot = a.Value("root", "Root", 2f, ValueKind.Duration);
    snareTrigger = a.Value("trigger", "Trigger radius", 90f, ValueKind.Area);
    snareRadius = a.Value("radius", "Radius", 230f, ValueKind.Area);
    snareLifetime = a.Value("lifetime", "Lifetime", 20f, ValueKind.Plain, false);
    a.AimRadiusValue = snareRadius;
    a.OnCast = c => PlaceSnare(c, c.Aim, c.Slot, armDelay: 0.6f);
    return a;
  }

  private static readonly ZoneHooks SnareHooks = new()
  {
    OnTrigger = static (w, z) =>
    {
      var owner = w.GetUnit(z.OwnerId);
      float radius = z.UserFloat;
      if (owner?.Hero?.Slots[4]?.Legendary == GatheringThorns)
      {
        var pull = z.TriggerHit.WithDamage(0f);
        pull.AddedDamage = 0f;
        pull.RootDuration = 0f;
        pull.BurnChance = pull.ChillChance = pull.ShockChance = 0f;
        pull = pull.WithPull(radius * 1.8f, z.Position);
        w.HitShape(ZoneShape.Circle, z.Position, Vector2.UnitX, radius * 1.8f, 0f, 0f, 0f, 0f, in pull, owner, null);
        w.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = z.Id, Def = z.AbilityId, Pos = z.Position, Sub = (byte)ZoneVisual.Trap, Amount = radius * 1.8f });
        // The thorns snap shut once the drag (0.2s of forced movement) has brought them in.
        var snap = new ZoneSpec
        {
          Shape = ZoneShape.Circle,
          Visual = ZoneVisual.Thicket,
          Position = z.Position,
          Direction = Vector2.UnitX,
          Radius = radius * 1.3f,
          Delay = 0.25f,
          HasTriggerHit = true,
          TriggerHit = z.TriggerHit,
          Team = z.Team,
          OwnerId = z.OwnerId,
          OwnerPlayer = z.OwnerPlayer,
          AbilityId = z.AbilityId,
          Slot = z.Slot,
        };
        w.SpawnZone(in snap);
        return;
      }
      w.HitShape(ZoneShape.Circle, z.Position, Vector2.UnitX, radius, 0f, 0f, 0f, 0f, in z.TriggerHit, owner, null);
      w.Emit(new SimEvent { Type = SimEventType.ZoneTriggered, Source = z.Id, Def = z.AbilityId, Pos = z.Position, Sub = (byte)ZoneVisual.Trap, Amount = radius });
    },
  };

  /// <summary>Places a snare using the given slot's numbers (the Briar Snare slot or its defaults).</summary>
  private static void PlaceSnare(CastContext c, Vector2 at, SlotStats slot, float armDelay)
  {
    var w = c.World;
    // Keep at most MaxSnares of this caster's snares: remove the oldest.
    int count = 0;
    Zone? oldest = null;
    var zones = w.Zones;
    for (int i = 0; i < zones.Count; i++)
    {
      var existing = zones[i];
      if (!existing.Alive || existing.AbilityId != snare.Id || existing.OwnerId != c.CasterId) continue;
      count++;
      if (oldest == null || existing.Id < oldest.Id) oldest = existing;
    }
    if (count >= MaxSnares && oldest != null) w.DestroyZone(oldest);

    var z = c.MakeZone(ZoneShape.Circle, at, slot.V(snareTrigger), armDelay, slot.V(snareLifetime), ZoneVisual.Trap);
    z.AbilityId = snare.Id;
    z.TriggerOnEnter = true;
    z.TriggerHit = c.MakeHit(slot.V(snareDamage) * c.DamageScale).WithRoot(slot.V(snareRoot));
    z.Hooks = SnareHooks;
    var zone = c.SpawnZone(in z);
    zone.UserFloat = slot.V(snareRadius);
  }

  private static AbilityDef Volley()
  {
    var a = new AbilityDef("marksman.volley", "Relentless Volley")
    {
      Description = "Marks an enemy for {duration}. While you keep moving, you automatically fire {rate} seeking arrows per second at it, each dealing {damage} damage. If it falls, the mark passes to the nearest enemy within {pass}.",
      Targeting = TargetingType.UnitEnemy,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Physical | AbilityTags.Duration | AbilityTags.Periodic,
      Range = 1100f,
      Cooldown = 35f,
      WindUp = 0.07f,
      Aim = AimShape.Circle,
      Icon = "volley",
      Color = 0x1E8449FF,
    };
    int damage = a.Value("damage", "Damage per arrow", 26f, ValueKind.Damage);
    int duration = a.Value("duration", "Duration", 5f, ValueKind.Duration);
    int rate = a.Value("rate", "Arrows per second", 8f, ValueKind.Plain, false);
    int pass = a.Value("pass", "Mark passes within", 450f, ValueKind.Plain, false);
    a.AimRadiusValue = -1;
    Action<Effect> shoot = e =>
    {
      var target = e.Target;
      if (target == null || !target.Targetable)
      {
        // In a crowd the volley is not wasted on the first body: the mark moves on.
        var fell = target?.Position ?? e.VecA;
        var next = e.World.NearestUnit(fell, e.Slot.V(pass), e.Team, hostile: true, 0);
        if (next == null || !e.CasterAlive)
        {
          e.End();
          return;
        }
        e.TargetId = next.Id;
        e.World.ApplyStatus(next, StatusType.Marked, e.TimeLeft, 1f, e.CasterId);
        target = next;
      }
      e.VecA = target.Position;
      var from = e.Caster.Position;
      var spec = e.MakeProjectile(e.Damage(damage), 1900f, 1600f, 14f, ProjectileVisual.Arrow);
      spec.Homing = MathF.Max(spec.Homing, 12f);
      spec.HomingTargetId = target.Id;
      e.FireProjectiles(in spec, from, target.Position - from);
    };
    a.OnCast = c =>
    {
      var target = c.Target;
      if (target == null) return;
      float time = c.V(duration);
      float perSecond = c.V(rate) * (c.Has(RicochetVolley) ? 1.25f : 1f);
      c.ApplyStatus(target, StatusType.Marked, time, 1f);
      var fx = c.StartEffect(time, c.TickEvery(1f / MathF.Max(1f, perSecond)), shoot);
      fx.VecA = target.Position;
    };
    return a;
  }
}
