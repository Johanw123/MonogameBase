using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>Stress scene timing (ms per tick, allocations) and snapshot sizes.</summary>
public static class Bench
{
  public static int Run(string[] args)
  {
    if (Array.IndexOf(args, "--horde") >= 0) return HordeBench.Run(args);
    int enemies = 300, projectiles = 300, ticks = 900;
    bool mixed = false;
    for (int i = 0; i + 1 < args.Length; i++)
    {
      switch (args[i])
      {
        case "--enemies": enemies = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--projectiles": projectiles = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--ticks": ticks = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--kinds": mixed = args[++i] == "mixed"; break;
      }
    }
    Console.WriteLine($"Stress: 4 heroes, {enemies} enemies ({(mixed ? "act 1-3 families: shields, tethers, snipers, banners, burrowers" : "mixed trash")}), ~{projectiles} live projectiles, pillared room, {ticks} ticks");
    Stress(enemies, projectiles, ticks, mixed);
    Console.WriteLine();
    SnapshotSizes();
    return 0;
  }

  /// <summary>Builds the stress scene directly on a <see cref="World"/>.</summary>
  public static World BuildStress(int enemyCount, out List<Unit> heroes, bool mixed = false)
  {
    var world = new World(42);
    world.LoadRoom(RoomLayouts.PillaredHall);
    heroes = new List<Unit>();
    var center = world.Room.Center;
    for (int i = 0; i < 4; i++)
    {
      var def = Content.Heroes.All[i % Content.Heroes.Count];
      var hero = world.SpawnHero(i, def, center + new Vector2(-150 + 100 * i, 0));
      BuildCalc.ApplyToHero(hero, new PlayerBuild { HeroId = def.Id });
      // Invulnerable heroes keep the scene full for the whole measurement.
      world.ApplyStatus(hero, StatusType.Invulnerable, 1e6f, 1f, hero.Id);
      heroes.Add(hero);
    }
    var kinds = mixed
      ? new[]
      {
        TrashEnemies.Gnawer, MireEnemies.Lashvine, BastionEnemies.Bulwark, TrashEnemies.BileLobber, BastionEnemies.Longshot, MireEnemies.Lashvine,
        MireEnemies.BloatOoze, MireEnemies.Tunneler, MireEnemies.SporeMortar, MireEnemies.Pouncer, BastionEnemies.Veilblade, BastionEnemies.StandardBearer,
      }
      : new[] { TrashEnemies.Gnawer, TrashEnemies.Skitterling, TrashEnemies.BileLobber, TrashEnemies.StonehideBrute, TrashEnemies.ShardSentinel, TrashEnemies.MenderWisp };
    for (int i = 0; i < enemyCount; i++)
    {
      var pos = new Vector2(world.Rng.Range(100f, world.Room.Width - 100f), world.Rng.Range(100f, world.Room.Height - 100f));
      pos = world.Room.NearestFree(pos, 40f);
      var e = world.SpawnEnemy(kinds[i % kinds.Length], pos, applyRoomAffixes: false);
      e.MaxHp = e.Hp = 1e7f;
    }
    return world;
  }

  private static void Stress(int enemyCount, int projectileTarget, int ticks, bool mixed)
  {
    var world = BuildStress(enemyCount, out var heroes, mixed);
    var shot = new ProjectileSpec
    {
      Speed = 900f,
      Range = 2400f,
      Radius = 12f,
      Visual = ProjectileVisual.Arrow,
      Hit = new HitSpec { Damage = 1f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1 },
      Pierce = 2,
    };
    var snapshot = new Snapshot();
    var writer = new ByteWriter();
    var rng = new Rng(7);

    void Feed()
    {
      // Top up projectiles from the heroes so the count stays near the target.
      int live = 0;
      foreach (var p in world.Projectiles)
        if (p.Alive) live++;
      for (int i = live; i < projectileTarget; i++)
      {
        var hero = heroes[i % heroes.Count];
        var spec = shot;
        spec.Hit.SourceId = hero.Id;
        var p = world.SpawnProjectile(spec, hero.Position, rng.UnitVector());
        p.Team = Team.Players;
        p.OwnerId = hero.Id;
      }
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i].Hero!;
        h.Input = new PlayerInput(MathX.FromAngle(world.Time + i), world.Room.Center, InputButtons.Attack);
      }
    }

    // Warm up (JIT tiering, pools, grids). The host clears events every tick; so does the bench.
    for (int i = 0; i < 600; i++)
    {
      Feed();
      world.Events.Clear();
      world.Step();
    }

    var times = new double[ticks];
    long allocated = 0;
    int gcBefore = GC.CollectionCount(0);
    int unitSum = 0, projectileSum = 0, zoneSum = 0;
    var total = Stopwatch.StartNew();
    for (int i = 0; i < ticks; i++)
    {
      Feed();
      world.Events.Clear();
      long a0 = GC.GetAllocatedBytesForCurrentThread();
      long t0 = Stopwatch.GetTimestamp();
      world.Step();
      times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
      allocated += GC.GetAllocatedBytesForCurrentThread() - a0;
      unitSum += world.Units.Count;
      foreach (var p in world.Projectiles)
        if (p.Alive) projectileSum++;
      zoneSum += world.Zones.Count;
    }
    total.Stop();
    Array.Sort(times);
    double mean = 0;
    foreach (double t in times) mean += t;
    mean /= ticks;
    Console.WriteLine($"  avg units {unitSum / (float)ticks:0}, avg live projectiles {projectileSum / (float)ticks:0}, avg zones {zoneSum / (float)ticks:0}");
    Console.WriteLine($"  World.Step: mean {mean:0.000} ms, median {times[ticks / 2]:0.000} ms, p95 {times[ticks * 95 / 100]:0.000} ms, p99 {times[ticks * 99 / 100]:0.000} ms, max {times[ticks - 1]:0.000} ms");
    Console.WriteLine($"  allocations: {allocated / (double)ticks:0} bytes/tick inside World.Step, gen0 GCs during the run {GC.CollectionCount(0) - gcBefore}");

    FillFromWorld(world, snapshot);
    writer.Reset();
    snapshot.Write(writer);
    Console.WriteLine($"  stress snapshot: {snapshot.UnitCount} units, {snapshot.ProjectileCount} projectiles, {snapshot.ZoneCount} zones = {writer.Length} bytes");
  }

  /// <summary>Snapshot of a bare world (the bench has no host); mirrors <see cref="GameHost.WriteSnapshot"/>.</summary>
  private static void FillFromWorld(World world, Snapshot s)
  {
    s.Clear();
    s.Tick = world.Tick;
    foreach (var u in EnumerateUnits(world))
    {
      ref var st = ref s.AddUnit();
      st.Id = u.Id;
      st.DefId = u.DefId;
      st.Kind = u.Kind;
      st.Team = u.Team;
      st.Rank = u.Rank;
      st.Position = u.Position;
      st.Facing = MathX.Angle(u.Facing);
      st.Hp = u.Hp;
      st.MaxHp = u.MaxHp;
      st.Shield = u.Shield;
      st.Radius = u.Radius;
      st.Statuses = u.StatusFlags;
      st.Action = u.Action;
      st.ActionAbilityId = u.ActionAbilityId;
      st.ActionProgress = u.ActionProgress;
      st.OwnerPlayer = u.OwnerPlayer;
    }
    foreach (var p in world.Projectiles)
    {
      if (!p.Alive) continue;
      ref var st = ref s.AddProjectile();
      st.Id = p.Id;
      st.Position = p.Position;
      st.Angle = MathX.Angle(p.Velocity);
      st.Visual = p.Visual;
      st.Team = p.Team;
      st.AbilityId = p.AbilityId;
      st.Radius = p.Radius;
    }
    foreach (var z in world.Zones)
    {
      if (!z.Alive) continue;
      ref var st = ref s.AddZone();
      st.Id = z.Id;
      st.Shape = z.Shape;
      st.Position = z.Position;
      st.Radius = z.Radius;
      st.TimeToTrigger = z.Delay;
      st.DurationLeft = z.Duration;
    }
  }

  private static IEnumerable<Unit> EnumerateUnits(World world)
  {
    var units = world.Units;
    for (int i = 0; i < units.Count; i++)
      if (units[i].Active && !units[i].Dead) yield return units[i];
  }

  /// <summary>Snapshot and run view sizes from real autoplay rooms (1 and 4 players).</summary>
  private static void SnapshotSizes()
  {
    Console.WriteLine("Snapshot sizes during bot play (bytes, uncompressed, no delta):");
    foreach (int players in new[] { 1, 4 })
    {
      var session = new LocalSession(11, "Bot 1");
      var seats = new List<ISession> { session };
      for (int i = 1; i < players; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
      var bots = new List<BotController>();
      for (int i = 0; i < seats.Count; i++) bots.Add(new BotController(seats[i], Content.Heroes.All[i % 2].Id, (ulong)i + 5));
      long botAlloc = 0;
      session.BeforeTick += _ =>
      {
        long a = GC.GetAllocatedBytesForCurrentThread();
        foreach (var b in bots) b.Update();
        botAlloc += GC.GetAllocatedBytesForCurrentThread() - a;
      };
      var writer = new ByteWriter();
      int samples = 0, max = 0, maxUnits = 0;
      long stepAlloc = 0, steps = 0, steadyAlloc = 0, steadyTicks = 0;
      var drained = new List<SimEvent>(4096);
      double stepMs = 0;
      long sum = 0;
      int maxRunView = 0, versions = 0;
      int lastVersion = -1;
      for (int t = 0; t < 30 * 60 * 6 && session.Host.Phase is not (RunPhase.Victory or RunPhase.Defeat); t++)
      {
        int roomBefore = session.Host.RoomNumber, versionBefore = session.Host.RunViewVersion;
        bool combatBefore = session.Host.Phase == RunPhase.Combat;
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        long botBefore = botAlloc;
        long t0 = Stopwatch.GetTimestamp();
        session.Step();
        session.DrainEvents(drained);
        drained.Clear();
        stepMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long hostBytes = GC.GetAllocatedBytesForCurrentThread() - a0 - (botAlloc - botBefore);
        if (t > 300)
        {
          stepAlloc += hostBytes;
          steps++;
          if (combatBefore && session.Host.Phase == RunPhase.Combat && roomBefore == session.Host.RoomNumber && versionBefore == session.Host.RunViewVersion)
          {
            steadyAlloc += hostBytes;
            steadyTicks++;
          }
        }
        if (session.Host.Phase != RunPhase.Combat) continue;
        writer.Reset();
        session.CurrentSnapshot.Write(writer);
        samples++;
        sum += writer.Length;
        if (writer.Length > max)
        {
          max = writer.Length;
          maxUnits = session.CurrentSnapshot.UnitCount;
        }
        if (session.RunView.Version != lastVersion)
        {
          versions++;
          lastVersion = session.RunView.Version;
          writer.Reset();
          session.RunView.Write(writer);
          maxRunView = Math.Max(maxRunView, writer.Length);
        }
      }
      Console.WriteLine($"  {players} player(s): {samples} combat ticks, mean {(samples > 0 ? sum / samples : 0)} B, max {max} B ({maxUnits} units); run view max {maxRunView} B, {versions} run view versions in combat");
      Console.WriteLine($"    session step incl. bots {stepMs / Math.Max(1, steps):0.000} ms/tick; host+snapshot allocations: {steadyAlloc / (double)Math.Max(1, steadyTicks):0} B/tick in steady combat, {stepAlloc / (double)Math.Max(1, steps):0} B/tick amortized over room loads and run view rebuilds");
    }
  }
}
