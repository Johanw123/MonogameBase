using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Factories for common enemy abilities. Anything dangerous goes through a telegraphed zone
/// (players see the warning shape and how long until it triggers); light melee swipes use a
/// visible wind-up instead. Damage values are scaled by the caster's damage scale.
/// </summary>
public static class EnemyAbilities
{
  /// <summary>Wind-up, then a cone in front of the caster (reach measured from its edge).</summary>
  public static AbilityDef Swipe(string key, string name, float damage, float reach, float halfAngleDeg, float windUp)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "A melee swipe for {damage} damage.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Physical,
      WindUp = windUp,
      Range = reach,
      Cooldown = 0f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = halfAngleDeg,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      c.DamageCone(c.Caster.Position, c.Dir, c.Caster.Radius + reach, halfAngleDeg, c.MakeHit(c.Damage(dmg)));
    };
    return a;
  }

  /// <summary>Wind-up, then <paramref name="count"/> projectiles fanned over <paramref name="spreadDeg"/>.</summary>
  public static AbilityDef Shot(string key, string name, float damage, float speed, float range, float radius, ProjectileVisual visual, float windUp,
    int count = 1, float spreadDeg = 0f, DamageType type = DamageType.Physical)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Fires {damage} damage projectiles.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Projectile | AbilityTags.Spell | TagFor(type),
      DamageType = type,
      WindUp = windUp,
      Range = range,
      Cooldown = 0f,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    a.OnCast = c =>
    {
      var spec = c.MakeProjectile(c.Damage(dmg), speed, range, radius, visual);
      spec.Count = count;
      spec.SpreadDeg = spreadDeg;
      c.FireProjectiles(in spec, c.Origin, c.Dir);
    };
    return a;
  }

  /// <summary>Telegraphed circle around the caster; the caster holds still until it triggers.</summary>
  public static AbilityDef Nova(string key, string name, float damage, float radius, float delay, DamageType type,
    float slow = 0f, float knockback = 0f, float stun = 0f, ZoneHooks? hooks = null)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "After {delay}, deals {damage} damage within {radius} of the caster.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Area | AbilityTags.Spell | TagFor(type),
      DamageType = type,
      CastLock = delay + 0.1f,
      Cooldown = 0f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Circle, c.Origin, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      var hit = c.MakeHit(c.Damage(dmg));
      if (slow > 0f) hit = hit.WithSlow(slow, 2f);
      if (knockback > 0f) hit = hit.WithKnockback(knockback, c.Origin);
      if (stun > 0f) hit = hit.WithStun(stun);
      z.TriggerHit = hit;
      z.Hooks = hooks;
      c.SpawnZone(in z);
    };
    return a;
  }

  /// <summary>Telegraphed cone towards the target; the caster holds still until it triggers.</summary>
  public static AbilityDef Cleave(string key, string name, float damage, float radius, float halfAngleDeg, float delay, float knockback)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "After {delay}, deals {damage} damage in a {radius} cone and knocks back.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Area | AbilityTags.Physical,
      CastLock = delay + 0.15f,
      Cooldown = 0f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = halfAngleDeg,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Cone, c.Origin, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HalfAngle = halfAngleDeg * MathX.Deg2Rad;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(knockback, c.Origin);
      c.SpawnZone(in z);
    };
    return a;
  }

  /// <summary>
  /// Telegraphed line towards the target, then the caster dashes along it hitting everything
  /// it touches. <paramref name="rush"/> is the (registered) dash ability run when the line triggers.
  /// </summary>
  public static AbilityDef Charge(string key, string name, float length, float width, float delay, AbilityDef rush)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Marks a {length} line, then charges along it.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Movement | AbilityTags.Melee | AbilityTags.Physical,
      CastLock = delay + 0.05f,
      Cooldown = 0f,
      Aim = AimShape.Line,
    };
    int len = a.Value("length", "Length", length, ValueKind.Range);
    a.AimRadiusValue = len;
    var hooks = new ZoneHooks
    {
      OnTrigger = (w, z) =>
      {
        var owner = w.GetUnit(z.OwnerId);
        if (owner == null || owner.Dead || owner.IsStunned) return;
        w.CastNow(owner, rush, owner.Position + z.Direction * z.Length);
      },
    };
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, delay, 0f, ZoneVisual.Telegraph);
      z.Length = c.V(len);
      z.Width = width;
      z.Hooks = hooks;
      c.SpawnZone(in z);
    };
    return a;
  }

  /// <summary>The dash half of <see cref="Charge"/>: touch damage plus a sideways knock.</summary>
  public static AbilityDef Rush(string key, string name, float damage, float speed, float knockback)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Charges, dealing {damage} damage to anything in the way.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Movement | AbilityTags.Melee | AbilityTags.Physical,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    a.OnCast = c =>
    {
      var hit = c.MakeHit(c.Damage(dmg)).WithKnockback(knockback, c.Origin);
      c.Dash(c.Dir, Vector2.Distance(c.Origin, c.Aim), speed, new DashSpec { HasHit = true, Hit = hit, HitReach = 30f });
    };
    return a;
  }

  /// <summary>Telegraphed circles under heroes (plus extras nearby) that leave burning ground.</summary>
  public static AbilityDef FireCircles(string key, string name, float damage, float radius, float delay, int extra, float groundSeconds, float groundDps) =>
    GroundCircles(key, name, damage, radius, delay, extra, groundSeconds, groundDps, DamageType.Fire, FireGroundHooks,
      "Calls fire under every hero: {damage} damage within {radius} after {delay}, then burning ground.");

  /// <summary>Telegraphed circles under heroes (plus extras nearby) that leave poison clouds.</summary>
  public static AbilityDef PoisonCircles(string key, string name, float damage, float radius, float delay, int extra, float groundSeconds, float groundDps) =>
    GroundCircles(key, name, damage, radius, delay, extra, groundSeconds, groundDps, DamageType.Arcane, PoisonGroundHooks,
      "Lobs spores at every hero: {damage} damage within {radius} after {delay}, then a lingering poison cloud.");

  private static AbilityDef GroundCircles(string key, string name, float damage, float radius, float delay, int extra, float groundSeconds, float groundDps,
    DamageType type, ZoneHooks groundHooks, string description)
  {
    var a = new AbilityDef(key, name)
    {
      Description = description,
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | TagFor(type),
      DamageType = type,
      CastLock = 0.6f,
      Range = 1400f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var heroes = c.World.Heroes;
      int extras = extra + (c.CasterAlive && c.Caster.Enraged ? 3 : 0);
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i];
        if (h.Dead) continue;
        Place(c, h.Position);
        for (int k = 0; k < extras; k++) Place(c, h.Position + c.Rng.InsideCircle(radius * 3.2f));
      }
    };
    return a;

    void Place(CastContext c, Vector2 at)
    {
      var z = c.MakeZone(ZoneShape.Circle, c.World.Room.ClampToBounds(at, 40f), c.V(rad), delay, groundSeconds, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      if (groundSeconds > 0f)
      {
        z.HasTickHit = true;
        z.TickInterval = 0.5f;
        z.TickHit = c.MakeHit(c.Damage(dmg) * groundDps / damage * 0.5f);
        z.Hooks = groundHooks;
      }
      c.SpawnZone(in z);
    }
  }

  /// <summary>Switches a telegraph to the burning-ground look once it has triggered.</summary>
  public static readonly ZoneHooks FireGroundHooks = new()
  {
    OnTrigger = static (_, z) => z.Visual = ZoneVisual.FireGround,
  };

  /// <summary>Summons <paramref name="count"/> units around the caster (up to <paramref name="cap"/> alive summons).</summary>
  public static AbilityDef SummonPack(string key, string name, Func<EnemyDef> enemy, int count, int cap, float windUp)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Calls {count} minions.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Summon | AbilityTags.Spell,
      WindUp = windUp,
      Aim = AimShape.None,
    };
    int n = a.Value("count", "Count", count, ValueKind.Count);
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      int alive = 0;
      var units = c.World.Units;
      for (int i = 0; i < units.Count; i++)
        if (units[i].SummonerId == c.CasterId && !units[i].Dead) alive++;
      int spawn = Math.Min(c.Count(n), cap - alive);
      var def = enemy();
      for (int i = 0; i < spawn; i++)
      {
        var at = c.Caster.Position + MathX.FromAngle(MathF.Tau * i / Math.Max(1, spawn)) * (c.Caster.Radius + def.Radius + 40f);
        c.Summon(def, at, 0f);
      }
    };
    return a;
  }

  /// <summary>Switches a telegraph to the poison-cloud look once it has triggered.</summary>
  public static readonly ZoneHooks PoisonGroundHooks = new()
  {
    OnTrigger = static (_, z) => z.Visual = ZoneVisual.PoisonGround,
  };

  /// <summary>Switches a telegraph to the live-beam look once it has triggered.</summary>
  public static readonly ZoneHooks BeamHooks = new()
  {
    OnTrigger = static (_, z) => z.Visual = ZoneVisual.Beam,
  };

  /// <summary>The live zone with this id, or null (zones are pooled; never keep references across ticks).</summary>
  public static Zone? FindZone(World w, int id)
  {
    if (id == 0) return null;
    var zones = w.Zones;
    for (int i = 0; i < zones.Count; i++)
      if (zones[i].Id == id && zones[i].Alive) return zones[i];
    return null;
  }

  /// <summary>Marks a circle at the target (within <paramref name="reach"/>) and leaps onto it, landing as the warning ends.</summary>
  public static AbilityDef Leap(string key, string name, float damage, float radius, float delay, float reach)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Leaps onto a marked spot: {damage} damage within {radius} after {delay}.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Attack | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Physical,
      CastLock = delay + 0.15f,
      Range = reach,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var room = c.World.Room;
      var to = c.Aim - c.Origin;
      var dir = MathX.SafeNormalize(to, c.Caster.Facing);
      var land = room.NearestFree(room.ClampToBounds(c.Origin + dir * MathF.Min(to.Length(), reach), c.Caster.Radius + 10f), c.Caster.Radius);
      var z = c.MakeZone(ZoneShape.Circle, land, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      c.SpawnZone(in z);
      float travel = Vector2.Distance(c.Origin, land);
      if (travel > 4f) c.Dash(land - c.Origin, travel, travel / delay, default);
    };
    return a;
  }

  /// <summary>
  /// After a visible wind-up, blinks behind the target and holds still while a circle around
  /// it fills: a strike on arrival that the target escapes by stepping away.
  /// </summary>
  public static AbilityDef BlinkStrike(string key, string name, float damage, float radius, float delay, float windUp, float behind = 30f)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Blinks behind its target, then strikes everything within {radius} for {damage} after {delay}.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Physical,
      WindUp = windUp,
      CastLock = delay + 0.1f,
      Range = 900f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var u = c.Caster;
      var t = c.Target;
      var spot = c.Aim;
      if (t != null && t.Targetable) spot = t.Position - t.Facing * (t.Radius + u.Radius + behind);
      var room = c.World.Room;
      spot = room.NearestFree(room.ClampToBounds(spot, u.Radius + 10f), u.Radius);
      c.World.Emit(new SimEvent { Type = SimEventType.Dash, Source = u.Id, Pos = spot });
      c.Teleport(spot);
      if (t != null) u.Facing = MathX.SafeNormalize(t.Position - u.Position, u.Facing);
      var z = c.MakeZone(ZoneShape.Circle, u.Position, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      c.SpawnZone(in z);
    };
    return a;
  }

  /// <summary>
  /// A long line that follows the target for <paramref name="track"/> seconds (turning at most
  /// <paramref name="turnRate"/> rad/s), then holds still for <paramref name="hold"/> before firing.
  /// </summary>
  public static AbilityDef AimedShot(string key, string name, float damage, float length, float width, float track, float hold, float turnRate)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Aims a {length} line at its target, locks it {hold} before firing, then hits everything on it for {damage}.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Projectile | AbilityTags.Physical,
      CastLock = track + hold + 0.1f,
      Range = length,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int len = a.Value("length", "Length", length, ValueKind.Range);
    a.Value("hold", "Lock", hold, ValueKind.Plain, false);
    a.AimRadiusValue = len;
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, track + hold, 0f, ZoneVisual.Telegraph);
      z.Length = c.V(len);
      z.Width = width;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      var zone = c.SpawnZone(in z);
      ClipToCover(c.World, zone, z.Length);
      var e = c.StartEffect(track, 0f, TrackLine);
      e.IntA = zone.Id;
      e.FloatA = turnRate;
      e.FloatB = z.Length;
    };
    return a;
  }

  private static readonly Action<Effect> TrackLine = static e =>
  {
    var z = FindZone(e.World, e.IntA);
    if (z == null)
    {
      e.End();
      return;
    }
    var t = e.Target;
    if (t == null || !t.Targetable) return;
    var want = MathX.SafeNormalize(t.Position - z.Position, z.Direction);
    z.Direction = MathX.RotateTowards(z.Direction, want, e.FloatA * SimConst.TickSeconds);
    if (e.CasterAlive) e.Caster.Facing = z.Direction;
    ClipToCover(e.World, z, e.FloatB);
  };

  /// <summary>Shortens a line zone to the first projectile-blocking obstacle: cover works against aimed shots.</summary>
  private static void ClipToCover(World w, Zone z, float fullLength)
  {
    var end = z.Position + z.Direction * fullLength;
    z.Length = w.Room.Obstacles.Length > 0 && w.Room.SweepHitsObstacle(z.Position, end, 0f, true, out float t) ? fullLength * t : fullLength;
  }

  /// <summary>Lobs <paramref name="count"/> shells: one at the target, the rest scattered around it. Shells in the air still land if the caster dies.</summary>
  public static AbilityDef Mortar(string key, string name, float damage, float radius, float delay, int count, float scatter)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Lobs {count} shells around its target: {damage} damage within {radius} after {delay}.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Physical,
      CastLock = 0.35f,
      Range = 1600f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    int n = a.Value("count", "Shells", count, ValueKind.Count);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      int shells = c.Count(n);
      for (int i = 0; i < shells; i++)
      {
        var at = i == 0 ? c.Aim : c.Aim + c.Rng.InsideCircle(scatter);
        // Later shells land a little later, so the pattern reads as a volley.
        var z = c.MakeZone(ZoneShape.Circle, c.World.Room.ClampToBounds(at, 40f), c.V(rad), delay + 0.15f * i, 0f, ZoneVisual.Telegraph);
        z.Interruptible = false;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    };
    return a;
  }

  /// <summary>Marks a circle under the target, tunnels there (invulnerable) and erupts as the warning ends.</summary>
  public static AbilityDef Burrow(string key, string name, float damage, float radius, float delay, float knockback)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Tunnels under its target and erupts: {damage} damage within {radius} after {delay}.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Attack | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Physical,
      WindUp = 0.35f,
      CastLock = delay + 0.3f,
      Range = 1400f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var room = c.World.Room;
      var spot = room.NearestFree(room.ClampToBounds(c.Aim, c.Caster.Radius + 10f), c.Caster.Radius);
      var z = c.MakeZone(ZoneShape.Circle, spot, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.Interruptible = false;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(knockback, spot);
      c.SpawnZone(in z);
      float travel = Vector2.Distance(c.Origin, spot);
      if (travel > 4f) c.Dash(spot - c.Origin, travel, MathF.Max(travel / delay, 150f), new DashSpec { Invulnerable = true });
      else c.ApplyStatus(c.Caster, StatusType.Invulnerable, delay);
    };
    return a;
  }

  /// <summary>
  /// Plants a banner: allies inside the radius are fortified and hastened while the bearer
  /// lives. The aura is a zone that follows the bearer (drawn with <see cref="ZoneVisual.Aura"/>).
  /// </summary>
  public static AbilityDef RaiseBanner(string key, string name, float radius, float fortify, float haste)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Allies within {radius} take {fortify} less damage and move {haste} faster while the bearer stands.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Buff | AbilityTags.Area | AbilityTags.Spell,
      WindUp = 0.6f,
      Aim = AimShape.Circle,
    };
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("fortify", "Damage taken", fortify, ValueKind.Percent, false);
    a.Value("haste", "Haste", haste, ValueKind.Percent, false);
    a.AimRadiusValue = rad;
    var hooks = new ZoneHooks
    {
      OnTick = (w, z) =>
      {
        var owner = w.GetUnit(z.OwnerId);
        if (owner == null || owner.Dead)
        {
          w.DestroyZone(z);
          return;
        }
        var allies = w.RentUnitList();
        w.FindUnits(z.Position, z.Radius, Team.Enemies, hostile: false, allies);
        foreach (var ally in allies)
        {
          w.ApplyStatus(ally, StatusType.Fortify, 0.7f, fortify, owner.Id);
          w.ApplyStatus(ally, StatusType.Haste, 0.7f, haste, owner.Id);
        }
        w.ReturnUnitList(allies);
      },
    };
    a.OnCast = c =>
    {
      if (!c.CasterAlive || FindZone(c.World, c.Caster.AiState) != null) return;
      var z = c.MakeZone(ZoneShape.Circle, c.Origin, c.V(rad), 0f, 3600f, ZoneVisual.Aura);
      z.FollowUnitId = c.CasterId;
      z.TickInterval = 0.5f;
      z.Hooks = hooks;
      c.Caster.AiState = c.SpawnZone(in z).Id;
    };
    return a;
  }

  /// <summary>
  /// A beam between the caster and its target unit (an ally): after an <paramref name="arm"/>
  /// warning it hurts heroes touching it every 0.25 s for as long as both ends live.
  /// Cast with <see cref="World.CastNow"/> passing the partner as the target.
  /// </summary>
  public static AbilityDef Tether(string key, string name, float damagePerSecond, float width, float arm)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "A thorned beam joins the pair: {dps} damage per second to heroes touching it.",
      Targeting = TargetingType.UnitAlly,
      Tags = AbilityTags.Spell | AbilityTags.Duration | AbilityTags.Physical,
      Aim = AimShape.Line,
    };
    int dps = a.Value("dps", "Damage per second", damagePerSecond, ValueKind.Damage);
    a.OnCast = c =>
    {
      var partner = c.Target;
      if (!c.CasterAlive || partner == null || partner.Dead) return;
      var d = partner.Position - c.Origin;
      var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, arm, 3600f, ZoneVisual.Telegraph);
      z.Direction = MathX.SafeNormalize(d, Vector2.UnitX);
      z.Length = d.Length();
      z.Width = width;
      z.Interruptible = false;
      z.TickInterval = 0.25f;
      z.HasTickHit = true;
      z.TickHit = c.MakeHit(c.Damage(dps) * 0.25f);
      z.Hooks = BeamHooks;
      var zone = c.SpawnZone(in z);
      c.Caster.AiState = zone.Id;
      var e = c.StartEffect(3600f, 0f, BeamTick);
      e.SurvivesCaster = true;
      e.IntA = zone.Id;
      e.IntB = partner.Id;
    };
    return a;
  }

  private static readonly Action<Effect> BeamTick = static e =>
  {
    var w = e.World;
    var z = FindZone(w, e.IntA);
    var b = w.GetUnit(e.IntB);
    if (z == null || !e.CasterAlive || b == null || b.Dead)
    {
      if (z != null) w.DestroyZone(z);
      e.End();
      return;
    }
    var start = e.Caster.Position;
    var d = b.Position - start;
    float len = d.Length();
    z.Position = start;
    if (len > 1f) z.Direction = d / len;
    z.Length = len;
  };

  /// <summary>A ring around the caster (safe in the middle) that pulls heroes inward when it erupts.</summary>
  public static AbilityDef RingNova(string key, string name, float damage, float inner, float outer, float delay, float pull)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "After {delay}, everything between {inner} and {radius} of the caster takes {damage} and is dragged inward. Stand close.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Area | AbilityTags.Spell | AbilityTags.Physical,
      CastLock = delay + 0.1f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", outer, ValueKind.Area);
    a.Value("inner", "Safe radius", inner, ValueKind.Plain, false);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Ring, c.Origin, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.InnerRadius = inner;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithPull(pull, c.Origin);
      c.SpawnZone(in z);
    };
    return a;
  }

  /// <summary><paramref name="count"/> circles stepping forward along the aim, each <paramref name="step"/> seconds after the last.</summary>
  public static AbilityDef SteppingSlams(string key, string name, float damage, float radius, int count, float spacing, float firstDelay, float step)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Slams {count} times in a line towards its target: {damage} within {radius} each. Step sideways.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Area | AbilityTags.Physical,
      CastLock = firstDelay + step * (count - 1) + 0.1f,
      Range = spacing * count,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("count", "Slams", count, ValueKind.Plain, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      for (int i = 0; i < count; i++)
      {
        var at = c.World.Room.ClampToBounds(c.Origin + c.Dir * (c.Caster.Radius * 0.5f + spacing * (i + 1)), 30f);
        var z = c.MakeZone(ZoneShape.Circle, at, c.V(rad), firstDelay + step * i, 0f, ZoneVisual.Telegraph);
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(140f, at);
        c.SpawnZone(in z);
      }
    };
    return a;
  }

  /// <summary>Scatters mines around the target that arm after <paramref name="arm"/> and blow up when a hero steps on them.</summary>
  public static AbilityDef MineField(string key, string name, float damage, float radius, int count, float ring, float arm, float life)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Seeds {count} spore mines around its target: {damage} damage within {radius} when stepped on.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Trap | AbilityTags.Area | AbilityTags.Spell | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      CastLock = 0.4f,
      Range = 1400f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    int n = a.Value("count", "Mines", count, ValueKind.Count);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      int mines = c.Count(n);
      float start = c.Rng.NextFloat() * MathF.Tau;
      for (int i = 0; i < mines; i++)
      {
        var at = c.Aim + MathX.FromAngle(start + MathF.Tau * i / mines) * (ring * c.Rng.Range(0.55f, 1f));
        var z = c.MakeZone(ZoneShape.Circle, c.World.Room.ClampToBounds(at, 50f), c.V(rad), arm, life, ZoneVisual.Trap);
        z.TriggerOnEnter = true;
        z.Interruptible = false;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    };
    return a;
  }

  /// <summary>
  /// A circle that follows the target for <paramref name="follow"/> seconds, then stays put for
  /// <paramref name="hold"/> and detonates: keep moving, and leave it once it stops.
  /// </summary>
  public static AbilityDef DeathMark(string key, string name, float damage, float radius, float follow, float hold)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Marks a hero; the mark follows for {follow}, stops, and detonates {hold} later for {damage}.",
      Targeting = TargetingType.UnitEnemy,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      WindUp = 0.3f,
      CastLock = 0.4f,
      Range = 1600f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.Value("follow", "Follows", follow, ValueKind.Duration, false);
    a.Value("hold", "Locked", hold, ValueKind.Duration, false);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      var t = c.Target;
      if (t == null || !t.Targetable) return;
      var z = c.MakeZone(ZoneShape.Circle, t.Position, c.V(rad), follow + hold, 0f, ZoneVisual.Telegraph);
      z.FollowUnitId = t.Id;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      var zone = c.SpawnZone(in z);
      var e = c.StartEffect(follow, 0f, null, StopFollowing);
      e.SurvivesCaster = true;
      e.IntA = zone.Id;
    };
    return a;
  }

  private static readonly Action<Effect> StopFollowing = static e =>
  {
    var z = FindZone(e.World, e.IntA);
    if (z != null) z.FollowUnitId = 0;
  };

  /// <summary>Stops every zone listed in the effect's <see cref="Effect.HitIds"/> from following its unit.</summary>
  public static readonly Action<Effect> StopFollowingAll = static e =>
  {
    for (int i = 0; i < e.HitIds.Count; i++)
    {
      var z = FindZone(e.World, e.HitIds[i]);
      if (z != null) z.FollowUnitId = 0;
    }
  };

  /// <summary>Blinks beside the target and slashes two crossing lines through where it stands.</summary>
  public static AbilityDef CrossSlash(string key, string name, float damage, float length, float width, float delay, float windUp)
  {
    var a = new AbilityDef(key, name)
    {
      Description = "Blinks beside its target and cuts an X through it: {damage} on each line after {delay}. Step out diagonally.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Physical,
      WindUp = windUp,
      CastLock = delay + 0.1f,
      Range = 1200f,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", damage, ValueKind.Damage);
    int len = a.Value("length", "Length", length, ValueKind.Range);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.AimRadiusValue = len;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var u = c.Caster;
      var t = c.Target;
      var centre = t != null && t.Targetable ? t.Position : c.Aim;
      var side = MathX.Perp(MathX.SafeNormalize(centre - c.Origin, u.Facing));
      var room = c.World.Room;
      var spot = room.NearestFree(room.ClampToBounds(centre + side * (u.Radius + 160f), u.Radius + 10f), u.Radius);
      c.World.Emit(new SimEvent { Type = SimEventType.Dash, Source = u.Id, Pos = spot });
      c.Teleport(spot);
      u.Facing = MathX.SafeNormalize(centre - u.Position, u.Facing);
      float l = c.V(len);
      for (int k = -1; k <= 1; k += 2)
      {
        var dir = MathX.Rotate(u.Facing, k * MathF.PI * 0.25f);
        var z = c.MakeZone(ZoneShape.Line, centre - dir * (l * 0.5f), 0f, delay, 0f, ZoneVisual.Telegraph);
        z.Direction = dir;
        z.Length = l;
        z.Width = width;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    };
    return a;
  }

  /// <summary>Hard caps for <see cref="SplitInto"/>: living children of one kind, and living enemies in the room.</summary>
  public const int MaxSplitChildren = 18, MaxEnemiesForSplits = 60;

  /// <summary>On death, splits into <paramref name="count"/> smaller enemies (no elite affixes, current room scaling), within the caps above.</summary>

  public static Action<World, Unit> SplitInto(Func<EnemyDef> child, int count) => (w, u) =>
  {
    var def = child();
    int alive = 0, enemies = 0;
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var o = units[i];
      if (o.Team != Team.Enemies || o.Dead || !o.Active) continue;
      enemies++;
      if (o.EnemyDef == def) alive++;
    }
    int spawn = Math.Min(count, Math.Min(MaxSplitChildren - alive, MaxEnemiesForSplits - enemies));
    float start = w.Rng.NextFloat() * MathF.Tau;
    for (int i = 0; i < spawn; i++)
    {
      var at = u.Position + MathX.FromAngle(start + MathF.Tau * i / count) * (u.Radius * 0.6f + def.Radius);
      var s = w.Director.Context.SpawnNow(def, at, applyRoomAffixes: false);
      // Pop out instead of arriving through a portal; still a short beat before they act.
      s.SpawnTime = 0.35f;
    }
  };

  public static AbilityTags TagFor(DamageType type) => type switch
  {
    DamageType.Fire => AbilityTags.Fire,
    DamageType.Cold => AbilityTags.Cold,
    DamageType.Lightning => AbilityTags.Lightning,
    DamageType.Arcane => AbilityTags.Arcane,
    _ => AbilityTags.Physical,
  };
}
