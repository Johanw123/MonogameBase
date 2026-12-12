using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Act 2 boss: Rootmaw, the Hollow Wyrm. Phase 1 breaches under heroes, runs geyser lines,
/// sweeps its tail behind it and spews bile. At 55% it sinks (phase 2): untargetable, it
/// breaches under heroes while three Grasping Roots fight for it; every root cut wounds it,
/// and when the roots are gone (or after a while) it surfaces exposed. Phase 3 doubles the
/// geyser lines. The room hook (<see cref="BossEncounters.RootmawHook"/>) runs the sinking,
/// the roots and the rising mire enrage.
/// </summary>
public static class RootmawBoss
{
  public static EnemyDef Rootmaw = null!;
  public static EnemyDef GraspingRoot = null!;

  internal static void Register()
  {
    GraspingRoot = new EnemyDef("root", "Grasping Root")
    {
      Description = "A root of Rootmaw. Slams the ground around it and flings thorns. Every root cut wounds the wyrm.",
      MaxHp = 700f,
      MoveSpeed = 0f,
      Radius = 52f,
      Mass = 50f,
      CcResist = 0.6f,
      Color = 0x6B4F2AFF,
      Shape = ShapeHint.Pentagon,
      SpawnSeconds = 1.0f,
      DieWithSummoner = false,
      Brain = new StandardBrain { Style = MoveStyle.Stationary },
    };
    GraspingRoot.Use(EnemyAbilities.Nova("root.slam", "Root Slam", 40f, 270f, 1.1f, DamageType.Physical, knockback: 220f), 4.5f, 220f, EnemyAim.Self);
    var thorns = GraspingRoot.Use(EnemyAbilities.Shot("root.thorns", "Thorn Fling", 16f, 560f, 1100f, 16f, ProjectileVisual.Shard, 0.55f, 3, 28f), 3.2f, 1000f);
    thorns.InitialDelayMin = 1f;
    Content.AddEnemy(GraspingRoot);

    Rootmaw = new EnemyDef("rootmaw", "Rootmaw, the Hollow Wyrm")
    {
      Description = "Boss. Breaches under heroes, sends lines of spore geysers, sweeps everything behind it with its tail and spews bile that lingers. At half health it sinks and lets its roots fight: cut them to drag it back up.",
      Rank = UnitRank.Boss,
      MaxHp = 6000f,
      MoveSpeed = 185f,
      Radius = 95f,
      Mass = 100f,
      CcResist = 0.85f,
      Color = 0x7A9A3AFF,
      Shape = ShapeHint.Blob,
      SpawnSeconds = 1.5f,
      EnrageBelowHp = 0.2f,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 70f },
    };

    var sink = Rootmaw.Use(BossEnemies.PhaseShift("rootmaw.sink", "Sink", 2, 1.4f,
      "Rootmaw sinks into the mire. Its roots tear out of the ground: cut them to drag it back up."), 1f, 5000f, EnemyAim.Self);
    sink.HpBelow = 0.55f;
    sink.Once = true;
    sink.RequiresLineOfSight = false;
    var brood = Rootmaw.Use(BossEnemies.CallAdds("rootmaw.brood", "Call the Brood", (MireEnemies.Pouncer, 4), (MireEnemies.BloatOoze, 1)), 1f, 5000f, EnemyAim.Self);
    brood.HpBelow = 0.8f;
    brood.Once = true;
    brood.RequiresLineOfSight = false;
    var brood2 = Rootmaw.Use(BossEnemies.CallAdds("rootmaw.brood2", "Call the Deep Brood", (MireEnemies.Tunneler, 2), (MireEnemies.Pouncer, 2)), 1f, 5000f, EnemyAim.Self);
    brood2.HpBelow = 0.3f;
    brood2.Once = true;
    brood2.RequiresLineOfSight = false;

    var breach = Rootmaw.Use(Breach(), 9f, 1600f);
    breach.MinRange = 250f;
    breach.InitialDelayMin = 3f;
    breach.InitialDelayMax = 5f;
    breach.RequiresLineOfSight = false;
    var tail = Rootmaw.Use(TailSweep(), 6f, 260f, EnemyAim.Self);
    tail.InitialDelayMin = 2f;
    var geysers = Rootmaw.Use(GeyserLines(), 7f, 1400f);
    geysers.InitialDelayMin = 1.5f;
    geysers.InitialDelayMax = 3f;
    geysers.RequiresLineOfSight = false;
    var torrent = Rootmaw.Use(BileTorrent(), 10f, 1300f);
    torrent.InitialDelayMin = 6f;
    torrent.InitialDelayMax = 8f;
    Rootmaw.Use(EnemyAbilities.Swipe("rootmaw.bite", "Maw", 32f, 140f, 55f, 0.6f), 2f, 90f);
    Content.AddEnemy(Rootmaw);
  }

  /// <summary>Tunnels under the target and erupts; a shockwave ring follows, so don't step straight back in.</summary>
  private static AbilityDef Breach()
  {
    const float radius = 240f, delay = 1.5f, ringOuter = 560f;
    var a = new AbilityDef("rootmaw.breach", "Breach")
    {
      Description = "Tunnels under a hero and erupts for {damage} within {radius}; a shockwave ring rolls out right after.",
      Targeting = TargetingType.Ground,
      Tags = AbilityTags.Attack | AbilityTags.Movement | AbilityTags.Area | AbilityTags.Physical,
      WindUp = 0.4f,
      CastLock = delay + 0.8f,
      Range = 1600f,
      Aim = AimShape.Circle,
    };
    int dmg = a.Value("damage", "Damage", 60f, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      if (!c.CasterAlive) return;
      var room = c.World.Room;
      var spot = room.NearestFree(room.ClampToBounds(c.Aim, c.Caster.Radius + 20f), c.Caster.Radius);
      var z = c.MakeZone(ZoneShape.Circle, spot, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(260f, spot);
      c.SpawnZone(in z);
      var ring = c.MakeZone(ZoneShape.Ring, spot, ringOuter, delay + 0.6f, 0f, ZoneVisual.Telegraph);
      ring.InnerRadius = c.V(rad);
      ring.HasTriggerHit = true;
      ring.TriggerHit = c.MakeHit(c.Damage(dmg) * 0.6f);
      c.SpawnZone(in ring);
      float travel = Vector2.Distance(c.Origin, spot);
      if (travel > 4f) c.Dash(spot - c.Origin, travel, MathF.Max(travel / delay, 200f), new DashSpec { Invulnerable = true });
    };
    return a;
  }

  /// <summary>A wide sweep behind and beside the wyrm: the safe place is in front of its face.</summary>
  private static AbilityDef TailSweep()
  {
    const float radius = 430f, delay = 1.2f, halfAngleDeg = 125f;
    var a = new AbilityDef("rootmaw.tail", "Tail Sweep")
    {
      Description = "Sweeps everything behind and beside it within {radius} for {damage}. Stand in front of its face.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Attack | AbilityTags.Melee | AbilityTags.Area | AbilityTags.Physical,
      CastLock = delay + 0.15f,
      Aim = AimShape.Cone,
      AimHalfAngleDeg = halfAngleDeg,
    };
    int dmg = a.Value("damage", "Damage", 55f, ValueKind.Damage);
    int rad = a.Value("radius", "Radius", radius, ValueKind.Area);
    a.AimRadiusValue = rad;
    a.OnCast = c =>
    {
      // Aimed at its own position (Self aim): sweep away from the current target.
      var face = c.CasterAlive ? c.Caster.Facing : c.Dir;
      var t = c.CasterAlive ? c.World.GetUnit(c.Caster.TargetId) : null;
      if (t != null) face = MathX.SafeNormalize(t.Position - c.Origin, face);
      var z = c.MakeZone(ZoneShape.Cone, c.Origin, c.V(rad), delay, 0f, ZoneVisual.Telegraph);
      z.Direction = -face;
      z.HalfAngle = halfAngleDeg * MathX.Deg2Rad;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg)).WithKnockback(240f, c.Origin);
      c.SpawnZone(in z);
      if (c.CasterAlive) c.Caster.Facing = face;
    };
    return a;
  }

  /// <summary>Lines of geysers erupting in sequence from the wyrm towards the target; phase 3 adds two more lines fanned out.</summary>
  private static AbilityDef GeyserLines()
  {
    const int count = 7;
    const float radius = 130f, spacing = 175f, first = 1.0f, step = 0.16f;
    var a = new AbilityDef("rootmaw.geysers", "Spore Geysers")
    {
      Description = "Geysers burst one after another in a line towards a hero, {damage} each. Sidestep the line.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      CastLock = 0.6f,
      Range = spacing * count,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", 45f, ValueKind.Damage);
    a.OnCast = c =>
    {
      int lines = c.CasterAlive && c.Caster.Phase >= 3 ? 3 : 1;
      for (int l = 0; l < lines; l++)
      {
        var dir = MathX.Rotate(c.Dir, (l - (lines - 1) * 0.5f) * 0.45f);
        for (int i = 0; i < count; i++)
        {
          var at = c.Origin + dir * (c.Caster.Radius + spacing * (i + 0.5f));
          if (at.X < 0f || at.Y < 0f || at.X > c.World.Room.Width || at.Y > c.World.Room.Height) break;
          var z = c.MakeZone(ZoneShape.Circle, at, radius, first + step * i, 0f, ZoneVisual.Telegraph);
          z.Interruptible = false;
          z.HasTriggerHit = true;
          z.TriggerHit = c.MakeHit(c.Damage(dmg));
          c.SpawnZone(in z);
        }
      }
    };
    return a;
  }

  /// <summary>A broad line of bile that leaves a poison slick.</summary>
  private static AbilityDef BileTorrent()
  {
    const float length = 1600f, width = 230f, delay = 1.3f;
    var a = new AbilityDef("rootmaw.torrent", "Bile Torrent")
    {
      Description = "Spews a broad line of bile: {damage} after {delay}, then a poison slick for a few seconds.",
      Targeting = TargetingType.Direction,
      Tags = AbilityTags.Spell | AbilityTags.Area | AbilityTags.Duration | AbilityTags.Arcane,
      DamageType = DamageType.Arcane,
      CastLock = delay + 0.2f,
      Range = length,
      Aim = AimShape.Line,
    };
    int dmg = a.Value("damage", "Damage", 55f, ValueKind.Damage);
    a.Value("delay", "Delay", delay, ValueKind.Plain, false);
    a.OnCast = c =>
    {
      var z = c.MakeZone(ZoneShape.Line, c.Origin, 0f, delay, 4f, ZoneVisual.Telegraph);
      z.Length = length;
      z.Width = width;
      z.Interruptible = false;
      z.HasTriggerHit = true;
      z.TriggerHit = c.MakeHit(c.Damage(dmg));
      z.HasTickHit = true;
      z.TickInterval = 0.5f;
      z.TickHit = c.MakeHit(c.Damage(dmg) * 0.18f);
      z.Hooks = EnemyAbilities.PoisonGroundHooks;
      c.SpawnZone(in z);
    };
    return a;
  }
}
