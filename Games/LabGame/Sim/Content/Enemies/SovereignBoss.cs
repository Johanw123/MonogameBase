using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Act 3 boss: the Gilded Sovereign. Phase 1: lance grids, judgement marks on every hero, a
/// triple charge and a frontal decree. Phase 2 (66%): the Mirror Court, two reflections that
/// copy its lances and shield it while they stand, plus blades of light orbiting it. Phase 3
/// (33%): the throne collapses (the arena edge burns inwards), lances come in both directions
/// and the decree strikes front then back. The hook (<see cref="BossEncounters.SovereignHook"/>)
/// runs the court, the collapse and the Final Verdict enrage.
/// </summary>
public static class SovereignBoss
{
  public static EnemyDef Sovereign = null!;
  public static EnemyDef Reflection = null!;

  internal static void Register()
  {
    var mirrorLance = Content.AddAbility(MirrorLance());
    Reflection = new EnemyDef("reflection", "Gilded Reflection")
    {
      Description = "A mirror image of the Sovereign. While any reflection stands, the Sovereign takes half damage. Throws lances and issues small decrees.",
      Rank = UnitRank.Captain,
      MaxHp = 1100f,
      MoveSpeed = 190f,
      Radius = 62f,
      Mass = 20f,
      CcResist = 0.4f,
      Color = 0xFFF1B0C0,
      Shape = ShapeHint.Diamond,
      SpawnSeconds = 1.2f,
      DieWithSummoner = false,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 320f, KeepMax = 600f },
    };
    var lance = Reflection.Use(mirrorLance, 5f, 1300f);
    lance.InitialDelayMin = 1.5f;
    lance.InitialDelayMax = 3f;
    Reflection.Use(EnemyAbilities.Cleave("reflection.decree", "Lesser Decree", 40f, 380f, 50f, 1.0f, 200f), 6f, 360f);
    Content.AddEnemy(Reflection);

    Sovereign = new EnemyDef("sovereign", "The Gilded Sovereign")
    {
      Description = "Boss. Lance grids, judgement marks on every hero, a triple charge and a frontal decree. At two thirds it summons a mirror court that shields it; at one third its throne collapses around you.",
      Rank = UnitRank.Boss,
      MaxHp = 6500f,
      MoveSpeed = 200f,
      Radius = 92f,
      Mass = 100f,
      CcResist = 0.9f,
      Color = 0xFFC83DFF,
      Shape = ShapeHint.Diamond,
      SpawnSeconds = 1.5f,
      EnrageBelowHp = 0.12f,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 70f },
    };

    var court = Sovereign.Use(BossEnemies.PhaseShift("sovereign.court", "Mirror Court", 2, 1.6f,
      "The Sovereign calls its mirror court: two reflections shield it until they are broken."), 1f, 5000f, EnemyAim.Self);
    court.HpBelow = 0.66f;
    court.Once = true;
    court.RequiresLineOfSight = false;
    var collapse = Sovereign.Use(BossEnemies.PhaseShift("sovereign.collapse", "Collapse the Throne", 3, 1.8f,
      "The throne room collapses: the edge of the hall burns inwards for the rest of the fight."), 1f, 5000f, EnemyAim.Self);
    collapse.HpBelow = 0.33f;
    collapse.Once = true;
    collapse.RequiresLineOfSight = false;
    var guard = Sovereign.Use(BossEnemies.CallAdds("sovereign.guard", "Honor Guard", (BastionEnemies.Bulwark, 1), (BastionEnemies.Veilblade, 2)), 1f, 5000f, EnemyAim.Self);
    guard.HpBelow = 0.5f;
    guard.Once = true;
    guard.RequiresLineOfSight = false;

    var judgement = Sovereign.Use(Judgement(), 12f, 5000f, EnemyAim.Self);
    judgement.InitialDelayMin = 5f;
    judgement.InitialDelayMax = 7f;
    judgement.RequiresLineOfSight = false;
    var blades = Sovereign.Use(OrbitingBlades(), 14f, 5000f, EnemyAim.Self);
    blades.Phases = BossEnemies.Phase2 | BossEnemies.Phase3;
    blades.InitialDelayMin = 2f;
    blades.InitialDelayMax = 3f;
    blades.RequiresLineOfSight = false;
    var lances = Sovereign.Use(RoyalLances(), 9f, 5000f, EnemyAim.Self);
    lances.InitialDelayMin = 2f;
    lances.InitialDelayMax = 3.5f;
    lances.RequiresLineOfSight = false;
    var advance = Sovereign.Use(GildedAdvance(), 11f, 1500f);
    advance.MinRange = 280f;
    advance.InitialDelayMin = 7f;
    advance.InitialDelayMax = 9f;
    var decree = Sovereign.Use(Decree(), 6f, 650f);
    decree.InitialDelayMin = 1f;
    Sovereign.Use(EnemyAbilities.Swipe("sovereign.scepter", "Scepter", 34f, 150f, 60f, 0.55f), 2f, 90f);
    Content.AddEnemy(Sovereign);
  }

  /// <summary>Parallel lances across the whole hall with gaps between them; phase 3 adds a crossing set.</summary>
  private static AbilityDef RoyalLances()
  {
    const float width = 170f, gap = 300f, first = 1.4f, second = 2.4f;
    var a = new AbilityDef("sovereign.lances", "Royal Lances")
    {
      Description = "Lances of light cross the hall in parallel rows: {damage} each after {delay}. Stand between them. In the last phase a crossing set follows.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      CastLock = 1.0f,
      Aim = AimShape.None,
    };
    int dmg = a.Value("damage", "Damage", 58f, ValueKind.Damage);
    a.Value("delay", "Delay", first, ValueKind.Plain, false);
    a.OnCast = c =>
    {
      bool vertical = c.Rng.Chance(0.5f);
      Rows(c, vertical, c.Rng.Range(0f, width + gap), first);
      if (c.CasterAlive && c.Caster.Phase >= 3) Rows(c, !vertical, c.Rng.Range(0f, width + gap), second);
    };
    return a;

    void Rows(CastContext c, bool vertical, float offset, float delay)
    {
      var room = c.World.Room;
      float span = vertical ? room.Width : room.Height;
      float along = vertical ? room.Height : room.Width;
      for (float p = offset + width * 0.5f; p < span; p += width + gap)
      {
        var start = vertical ? new Vector2(p, 0f) : new Vector2(0f, p);
        var z = c.MakeZone(ZoneShape.Line, start, 0f, delay, 0f, ZoneVisual.Telegraph);
        z.Direction = vertical ? Vector2.UnitY : Vector2.UnitX;
        z.Length = along;
        z.Width = width;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        c.SpawnZone(in z);
      }
    }
  }

  /// <summary>A mark follows every hero, stops, then detonates: spread out so the marks don't overlap.</summary>
  private static AbilityDef Judgement()
  {
    const float radius = 175f, follow = 1.6f, hold = 0.9f;
    var a = new AbilityDef("sovereign.judgement", "Judgement")
    {
      Description = "Marks every hero; each mark follows for {follow}, stops and detonates {hold} later for {damage}. Spread out and step off your mark.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      WindUp = 0.3f,
      CastLock = 0.5f,
      Aim = AimShape.None,
    };
    int dmg = a.Value("damage", "Damage", 54f, ValueKind.Damage);
    a.Value("follow", "Follows", follow, ValueKind.Duration, false);
    a.Value("hold", "Locked", hold, ValueKind.Duration, false);
    a.OnCast = c =>
    {
      var heroes = c.World.Heroes;
      var e = c.StartEffect(follow, 0f, null, EnemyAbilities.StopFollowingAll);
      e.SurvivesCaster = true;
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i];
        if (h.Dead || !h.Targetable) continue;
        var z = c.MakeZone(ZoneShape.Circle, h.Position, radius, follow + hold, 0f, ZoneVisual.Telegraph);
        z.FollowUnitId = h.Id;
        z.HasTriggerHit = true;
        z.TriggerHit = c.MakeHit(c.Damage(dmg));
        e.HitIds.Add(c.SpawnZone(in z).Id);
      }
    };
    return a;
  }

  /// <summary>Three charges in a row; each new leg is marked from the end of the last one towards the nearest hero.</summary>
  private static AbilityDef GildedAdvance()
  {
    const float length = 850f, width = 170f, firstDelay = 1.1f, nextDelay = 0.85f, speed = 1700f;
    const int legs = 3;
    var a = new AbilityDef("sovereign.advance", "Gilded Advance")
    {
      Description = "Charges three times in a row along marked lines, {damage} to anything in the way. Each new line is marked from the end of the last.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Movement | AbilityTags.Melee | AbilityTags.Physical,
      CastLock = firstDelay + legs * (length / speed + nextDelay),
      Range = length,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", 62f, ValueKind.Damage);
    Action<Effect> step = Step;
    a.OnCast = c =>
    {
      var end = Mark(c, c.Origin, c.Dir, firstDelay);
      var e = c.StartEffect(a.CastLock + 0.5f, 0f, step, null);
      e.FloatA = firstDelay;
      e.VecA = end;
      e.IntA = 0;
    };
    return a;

    Vector2 Mark(CastContext c, Vector2 from, Vector2 dir, float delay)
    {
      var room = c.World.Room;
      var end = room.ClampToBounds(from + dir * length, c.Caster.Radius + 10f);
      float len = Vector2.Distance(from, end);
      var z = c.MakeZone(ZoneShape.Line, from, 0f, delay, 0f, ZoneVisual.Telegraph);
      z.Direction = MathX.SafeNormalize(end - from, dir);
      z.Length = MathF.Max(len, 1f) + c.Caster.Radius;
      z.Width = width;
      c.SpawnZone(in z);
      return end;
    }

    void Step(Effect e)
    {
      e.FloatA -= SimConst.TickSeconds;
      if (e.FloatA > 0f) return;
      var boss = e.Caster;
      if (boss.Dead || boss.IsStunned)
      {
        e.End();
        return;
      }
      var target = e.VecA;
      float dist = Vector2.Distance(boss.Position, target);
      var hit = e.MakeHit(e.Damage(dmg)).WithKnockback(260f, boss.Position);
      e.Dash(target - boss.Position, dist, speed, new DashSpec { HasHit = true, Hit = hit, HitReach = 40f });
      e.IntA++;
      if (e.IntA >= legs)
      {
        e.End();
        return;
      }
      var nearest = NearestHero(e.World, target);
      var dir = nearest != null ? MathX.SafeNormalize(nearest.Position - target, boss.Facing) : boss.Facing;
      float travel = dist / speed;
      e.VecA = Mark(e, target, dir, travel + nextDelay);
      e.FloatA = travel + nextDelay;
    }
  }

  private static Unit? NearestHero(World w, Vector2 from)
  {
    Unit? best = null;
    float bestDist = float.MaxValue;
    var heroes = w.Heroes;
    for (int i = 0; i < heroes.Count; i++)
    {
      var h = heroes[i];
      if (h.Dead || !h.Targetable) continue;
      float d = Vector2.DistanceSquared(h.Position, from);
      if (d < bestDist)
      {
        bestDist = d;
        best = h;
      }
    }
    return best;
  }

  /// <summary>A wide cone in front; in the last phase a second cone strikes behind right after.</summary>
  private static AbilityDef Decree()
  {
    const float radius = 760f, halfAngleDeg = 55f, delay = 1.35f, backDelay = 2.2f;
    var a = new AbilityDef("sovereign.decree", "Decree")
    {
      Description = "A wide cone in front of the Sovereign: {damage} after {delay}. In the last phase a second cone strikes behind it.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Physical,
      CastLock = delay + 0.15f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = halfAngleDeg,
    };
    int dmg = a.Value("damage", "Damage", 67f, ValueKind.Damage);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.OnCast = c =>
    {
      Cone(c, c.Dir, delay);
      if (c.CasterAlive && c.Caster.Phase >= 3) Cone(c, -c.Dir, backDelay);
    };
    return a;

    void Cone(CastContext c, Vector2 dir, float wait)
    {
      var z = c.MakeZone(ZoneShape.Cone, c.Origin, radius, wait, 0f, ZoneVisual.Telegraph);
      z.Direction = dir;
      z.HalfAngle = halfAngleDeg * MathX.Deg2Rad;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(280f, c.Origin);
      c.SpawnZone(in z);
    }
  }

  /// <summary>Phase 2+: two (phase 3: three) blades of light turn slowly around the Sovereign. Cross them, or stay ahead of them.</summary>
  private static AbilityDef OrbitingBlades()
  {
    const float length = 1500f, width = 70f, arm = 1.3f, duration = 6.5f, turn = 0.42f;
    var a = new AbilityDef("sovereign.blades", "Orbiting Blades")
    {
      Description = "Blades of light sweep slowly around the Sovereign for {duration}, {dps} damage per second to anyone they touch.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      CastLock = 0.6f,
      Aim = AimShape.None,
    };
    int dps = a.Value("dps", "Damage per second", 40f, ValueKind.Damage);
    a.Value("duration", "Duration", duration, ValueKind.Duration, false);
    Action<Effect> spin = Spin;
    a.OnCast = c =>
    {
      int count = c.CasterAlive && c.Caster.Phase >= 3 ? 3 : 2;
      float rate = c.Rng.Chance(0.5f) ? turn : -turn;
      float start = c.Rng.NextFloat() * MathF.Tau;
      var e = c.StartEffect(arm + duration, 0f, spin, null);
      e.FloatA = rate;
      e.FloatB = arm;
      for (int i = 0; i < count; i++)
      {
        var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, arm, duration, ZoneVisual.Telegraph);
        z.Direction = MathX.FromAngle(start + MathF.Tau * i / count);
        z.Length = length;
        z.Width = width;
        z.FollowUnitId = c.CasterId;
        z.HasTickHit = true;
        z.TickInterval = 0.25f;
        z.TickHit = c.MakeHit(c.Damage(dps) * 0.25f);
        z.Hooks = EnemyAbilities.BeamHooks;
        e.HitIds.Add(c.SpawnZone(in z).Id);
      }
    };
    return a;

    static void Spin(Effect e)
    {
      if (e.FloatB > 0f)
      {
        e.FloatB -= SimConst.TickSeconds;
        return;
      }
      float step = e.FloatA * SimConst.TickSeconds;
      for (int i = 0; i < e.HitIds.Count; i++)
      {
        var z = EnemyAbilities.FindZone(e.World, e.HitIds[i]);
        if (z != null) z.Direction = MathX.Rotate(z.Direction, step);
      }
    }
  }

  /// <summary>The reflections' attack: a single marked lance towards a hero.</summary>
  private static AbilityDef MirrorLance()
  {
    const float length = 1500f, width = 120f, delay = 1.2f;
    var a = new AbilityDef("reflection.lance", "Mirror Lance")
    {
      Description = "A marked lance towards a hero: {damage} after {delay}.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Lightning,
      DamageType = DamageType.Lightning,
      CastLock = delay + 0.1f,
      Range = length,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", 50f, ValueKind.Damage);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, delay, 0f, ZoneVisual.Telegraph);
      z.Length = length;
      z.Width = width;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      c.SpawnZone(in z);
    };
    return a;
  }
}
