using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>
/// Horde scenes: a host held at N fodder alive (the stream refills what the heroes kill), four
/// heroes attacking and casting every ability as it comes off cooldown. Reports the host tick,
/// snapshot costs and sizes, and the session step with four bots driving.
/// </summary>
public static class HordeBench
{
  private static readonly string[] HeroKeys = { "marksman", "vanguard", "mage", "support" };

  public static int Run(string[] args)
  {
    var counts = new List<int> { 1000, 3000, 5000 };
    int ticks = 900;
    bool bots = true;
    for (int i = 0; i < args.Length; i++)
    {
      switch (args[i])
      {
        case "--horde" when i + 1 < args.Length:
          counts.Clear();
          foreach (var part in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries)) counts.Add(int.Parse(part, CultureInfo.InvariantCulture));
          break;
        case "--ticks" when i + 1 < args.Length: ticks = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--no-bots": bots = false; break;
      }
    }
    Console.WriteLine($"Horde bench: 4 heroes (attack held, every ability cast when ready), horde arena 4800x3200, {ticks} measured ticks after warm-up");
    foreach (int n in counts) Scene(n, ticks);
    if (bots)
    {
      Console.WriteLine();
      Console.WriteLine("Session step with 4 bots (LocalSession.Step: bots + host tick + snapshot):");
      foreach (int n in counts) BotSession(n, Math.Max(150, ticks / 3));
    }
    return 0;
  }

  private static EncounterDef BenchEncounter(int alive) => new("bench.horde", $"Bench horde ({alive})")
  {
    InDoorPools = false,
    Horde = new HordeDef
    {
      Total = 100_000_000,
      Delay = 0f,
      StartRate = alive,
      PeakRate = alive,
      RampSeconds = 0f,
      MaxAlive = alive,
      ClusterSize = 25,
      TotalPerExtraPlayer = 0f,
      RatePerExtraPlayer = 0f,
      AlivePerExtraPlayer = 0f,
    }
      .Add(HordeEnemies.Shambler, 5f)
      .Add(HordeEnemies.Scurrier, 3f)
      .Add(HordeEnemies.Lumberer, 1f),
  };

  private static DirectStart Start(int alive) => new() { Encounter = BenchEncounter(alive), Layout = TestHordes.Arena, Players = 4 };

  private static void Toughen(GameHost host)
  {
    // Heroes take every hit (contact damage and its events stay in the measurement) but never fall.
    for (int id = 0; id < SimConst.MaxPlayers; id++)
    {
      var hero = host.HeroOf(id);
      if (hero == null) continue;
      hero.MaxHp = hero.Hp = 1e9f;
    }
  }

  private static void Drive(GameHost host, List<int> players)
  {
    var w = host.World;
    var center = w.Room.Center;
    for (int i = 0; i < players.Count; i++)
    {
      var hero = host.HeroOf(players[i]);
      if (hero?.Hero == null) continue;
      var target = w.NearestUnit(hero.Position, 1500f, Team.Players, true, 0);
      var aim = target?.Position ?? center;
      var spot = center + MathX.FromAngle(w.Time * 0.25f + i * MathF.PI * 0.5f) * 450f;
      var move = MathX.SafeNormalize(spot - hero.Position, Vector2.Zero);
      host.SetInput(players[i], new PlayerInput(move, aim, InputButtons.Attack));
      var h = hero.Hero;
      for (int slot = 1; slot < SimConst.AbilitySlots; slot++)
      {
        if (h.Cooldowns[slot] > 0f || (w.Tick + i + slot) % 7 != 0) continue;
        host.SubmitCommand(players[i], PlayerCommand.CastAbility(slot, aim, target?.Id ?? 0));
        break;
      }
    }
  }

  private static void Scene(int alive, int ticks)
  {
    var host = new GameHost(77, Start(alive));
    var players = new List<int>();
    for (int i = 0; i < 4; i++)
    {
      int id = host.AddPlayer($"P{i}");
      host.SubmitCommand(id, PlayerCommand.SelectHero(Content.Heroes.Require(HeroKeys[i]).Id));
      host.SubmitCommand(id, PlayerCommand.SetReady(true));
      players.Add(id);
    }
    host.Tick();
    Toughen(host);
    var w = host.World;

    // Fill to the cap, then warm up (JIT tiers, pools grown to the crowd's peak).
    int fill = 0;
    while (w.FodderCount < alive * 0.98f && fill < 30 * 60)
    {
      Drive(host, players);
      host.Tick();
      fill++;
    }
    var snap = new Snapshot();
    var back = new Snapshot();
    var copy = new Snapshot();
    var writer = new ByteWriter(1 << 16);
    for (int i = 0; i < 30 * 40; i++)
    {
      Drive(host, players);
      host.Tick();
      // The snapshot buffers grow to the crowd once, outside the measurement.
      host.WriteSnapshot(snap);
      writer.Reset();
      snap.CompactFodder = i % 2 == 0;
      snap.Write(writer);
      var warm = new ByteReader(writer.WrittenSpan);
      Snapshot.Read(ref warm, back);
      copy.CopyFrom(back);
    }
    var times = new double[ticks];
    double writeSnap = 0, encodeStd = 0, encodeCompact = 0, decode = 0, copyTime = 0;
    long bytesStd = 0, bytesCompact = 0, allocated = 0, allocatedSnapshot = 0, eventsTotal = 0;
    int maxEvents = 0, units = 0, killsBefore = w.Director.HordeKilled, gcBefore = GC.CollectionCount(0);
    for (int i = 0; i < ticks; i++)
    {
      Drive(host, players);
      long a0 = GC.GetAllocatedBytesForCurrentThread();
      long t0 = Stopwatch.GetTimestamp();
      host.Tick();
      times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
      long a1 = GC.GetAllocatedBytesForCurrentThread();
      allocated += a1 - a0;
      long t1 = Stopwatch.GetTimestamp();
      host.WriteSnapshot(snap);
      writeSnap += Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
      allocatedSnapshot += GC.GetAllocatedBytesForCurrentThread() - a1;
      eventsTotal += host.TickEvents.Count;
      maxEvents = Math.Max(maxEvents, host.TickEvents.Count);
      units += snap.UnitCount;

      writer.Reset();
      snap.CompactFodder = false;
      long t2 = Stopwatch.GetTimestamp();
      snap.Write(writer);
      encodeStd += Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
      bytesStd += writer.Length;
      writer.Reset();
      snap.CompactFodder = true;
      long t3 = Stopwatch.GetTimestamp();
      snap.Write(writer);
      encodeCompact += Stopwatch.GetElapsedTime(t3).TotalMilliseconds;
      bytesCompact += writer.Length;
      long t4 = Stopwatch.GetTimestamp();
      var r = new ByteReader(writer.WrittenSpan);
      Snapshot.Read(ref r, back);
      decode += Stopwatch.GetElapsedTime(t4).TotalMilliseconds;
      long t5 = Stopwatch.GetTimestamp();
      copy.CopyFrom(back);
      copyTime += Stopwatch.GetElapsedTime(t5).TotalMilliseconds;
    }
    Array.Sort(times);
    double mean = 0;
    foreach (double t in times) mean += t;
    mean /= ticks;
    float seconds = ticks * SimConst.TickSeconds;
    Console.WriteLine($"  {alive,5} alive (avg {units / (float)ticks:0} units in snapshot, {(w.Director.HordeKilled - killsBefore) / seconds:0} kills/s):");
    Console.WriteLine($"    host tick: mean {mean:0.000} ms, median {times[ticks / 2]:0.000}, p99 {times[ticks * 99 / 100]:0.000}, max {times[ticks - 1]:0.000}; " +
      $"allocations {allocated / (double)ticks:0.#} B/tick (+{allocatedSnapshot / (double)ticks:0.#} in WriteSnapshot; gen0 GCs {GC.CollectionCount(0) - gcBefore}); events avg {eventsTotal / (double)ticks:0}, max {maxEvents}");
    Console.WriteLine($"    WriteSnapshot {writeSnap / ticks:0.000} ms; encode standard {encodeStd / ticks:0.000} ms = {bytesStd / ticks / 1024.0:0.0} KB, " +
      $"compact {encodeCompact / ticks:0.000} ms = {bytesCompact / ticks / 1024.0:0.0} KB; decode compact {decode / ticks:0.000} ms; CopyFrom {copyTime / ticks:0.000} ms");
  }

  private static void BotSession(int alive, int ticks)
  {
    var session = new LocalSession(78, Start(alive), "Bot 1");
    var seats = new List<ISession> { session };
    for (int i = 1; i < 4; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
    var bots = new List<BotController>();
    for (int i = 0; i < seats.Count; i++) bots.Add(new BotController(seats[i], Content.Heroes.Require(HeroKeys[i]).Id, (ulong)i + 9));
    double botMs = 0;
    bool measuring = false;
    session.BeforeTick += _ =>
    {
      long t = Stopwatch.GetTimestamp();
      foreach (var b in bots) b.Update();
      if (measuring) botMs += Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    };
    var host = session.Host;
    for (int i = 0; i < 30 * 5 && host.Phase != RunPhase.Combat; i++) session.Step();
    Toughen(host);
    var w = host.World;
    for (int i = 0; i < 30 * 30 && w.FodderCount < alive * 0.98f; i++) session.Step();
    for (int i = 0; i < 30 * 10; i++) session.Step();
    measuring = true;
    var times = new double[ticks];
    long allocated = 0;
    for (int i = 0; i < ticks; i++)
    {
      long a0 = GC.GetAllocatedBytesForCurrentThread();
      long t0 = Stopwatch.GetTimestamp();
      session.Step();
      times[i] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
      allocated += GC.GetAllocatedBytesForCurrentThread() - a0;
      session.DrainEvents(drained);
      drained.Clear();
    }
    Array.Sort(times);
    double mean = 0;
    foreach (double t in times) mean += t;
    mean /= ticks;
    Console.WriteLine($"  {alive,5} alive ({w.FodderCount} now): session step mean {mean:0.000} ms, p99 {times[ticks * 99 / 100]:0.000} ms, of which bots {botMs / ticks:0.000} ms; allocations {allocated / (double)ticks:0} B/tick");
  }

  private static readonly List<SimEvent> drained = new(4096);
}
