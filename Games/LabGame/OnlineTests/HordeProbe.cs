using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// Design input, not pass/fail: the fodder channel's encoder and replica run directly against a
/// held horde (no transport, a state every tick), for three clients following players 1-3.
/// "probe fodder" sweeps budgets and tunables; "probe horde churn" shows churn and event volume.
/// </summary>
public static class HordeProbe
{
  public static void Register(TestRunner t)
  {
    t.Add("probe horde churn", () =>
    {
      foreach (int n in new[] { 1000, 3000, 5000 }) Churn(n);
    });
    t.Add("probe fodder budget", () =>
    {
      foreach (int n in new[] { 1000, 3000, 5000 })
        foreach (int kb in new[] { 12, 16, 24, 32, 48 })
          Channel(n, kb, 300, "");
    });
    t.Add("probe fodder tunables", () =>
    {
      foreach (int n in new[] { 3000, 5000 })
      {
        Channel(n, 24, 300, "defaults");
        Channel(n, 24, 300, "smoothing 0", () => smoothing = 0f);
        Channel(n, 24, 300, "smoothing 0.4", () => smoothing = 0.4f);
        Channel(n, 24, 300, "velocity a 0.15", () => FodderTrack.VelocitySmoothing = 0.15f);
        Channel(n, 24, 300, "velocity a 0.2", () => FodderTrack.VelocitySmoothing = 0.2f);
        Channel(n, 24, 300, "velocity a 0.5", () => FodderTrack.VelocitySmoothing = 0.5f);
        Channel(n, 24, 300, "smoothing 0.7", () => smoothing = 0.7f);
        Channel(n, 24, 300, "min error 3", () => FodderEncoder.MinError = 3f);
        Channel(n, 24, 300, "min weight 0.15", () => FodderEncoder.MinWeight = 0.15f);
        Channel(n, 24, 300, "near 800", () => FodderEncoder.NearRadius = 800f);
      }
    });
  }

  private static float smoothing = 0.5f;

  private static void Defaults()
  {
    smoothing = 0.5f;
    FodderTrack.VelocitySmoothing = 0.3f;
    FodderEncoder.MinError = 1.5f;
    FodderEncoder.MinWeight = 0.04f;
    FodderEncoder.NearRadius = 1200f;
  }

  /// <summary>A held horde with four bots, warmed up to its cap.</summary>
  internal static LocalSession Scene(int alive)
  {
    var session = new LocalSession(78, HordeScenes.Held(alive), "Bot 1");
    var seats = new List<ISession> { session };
    for (int i = 1; i < 4; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
    var bots = new List<BotController>();
    for (int i = 0; i < seats.Count; i++) bots.Add(new BotController(seats[i], Content.Heroes.All[i % Content.Heroes.Count].Id, (ulong)i + 9));
    session.BeforeTick += _ =>
    {
      foreach (var b in bots) b.Update();
    };
    var host = session.Host;
    for (int i = 0; i < 30 * 5 && host.Phase != RunPhase.Combat; i++) session.Step();
    HordeScenes.Toughen(host);
    for (int i = 0; i < 30 * 20 && host.World.FodderCount < alive * 0.95; i++) session.Step();
    for (int i = 0; i < 60; i++) session.Step();
    return session;
  }

  private static void Channel(int alive, int kbPerSecond, int ticks, string label, Action? tweak = null)
  {
    Defaults();
    tweak?.Invoke();
    try
    {
      var session = Scene(alive);
      var host = session.Host;
      var track = new FodderTrack();
      var enc = new FodderEncoder[3];
      var rep = new FodderReplica[3];
      for (int c = 0; c < 3; c++)
      {
        enc[c] = new FodderEncoder();
        rep[c] = new FodderReplica { Smoothing = smoothing };
      }
      var snap = new Snapshot();
      var shown = new Snapshot();
      var w = new ByteWriter(1 << 16);
      var near = new ErrorStats();
      var far = new ErrorStats();
      int budget = kbPerSecond * 1024 / SimConst.TicksPerSecond;
      long bytes = 0, encodeTicks = 0, decodeTicks = 0, readAlloc = 0, appendAlloc = 0;
      int mismatched = 0, measured = 0, peak = 0;
      for (int t = -30; t < ticks; t++)
      {
        session.Step();
        host.WriteSnapshot(snap);
        int tick = snap.Tick;
        long t0 = Stopwatch.GetTimestamp();
        track.Update(snap);
        if (t >= 0) encodeTicks += Stopwatch.GetTimestamp() - t0;
        int start = FodderModel.TailStart(snap);
        for (int c = 0; c < 3; c++)
        {
          var hero = HeroPosition(snap, c + 1, out bool has);
          long e0 = Stopwatch.GetTimestamp();
          w.Reset();
          enc[c].Encode(w, track, tick, hero, has, budget);
          enc[c].Commit(track);
          long e1 = Stopwatch.GetTimestamp();
          long a0 = GC.GetAllocatedBytesForCurrentThread();
          var r = new ByteReader(w.WrittenSpan);
          if (!rep[c].Read(ref r, tick) || !r.AtEnd) throw new AssertFailed($"section did not read back at tick {tick}");
          long a1 = GC.GetAllocatedBytesForCurrentThread();
          shown.Clear();
          rep[c].AppendTo(shown, tick);
          long e2 = Stopwatch.GetTimestamp();
          if (t >= 0)
          {
            readAlloc += a1 - a0;
            appendAlloc += GC.GetAllocatedBytesForCurrentThread() - a1;
          }
          if (t < 0) continue;
          encodeTicks += e1 - e0;
          decodeTicks += e2 - e1;
          bytes += w.Length;
          peak = Math.Max(peak, w.Length);
          if (shown.UnitCount != snap.UnitCount - start)
          {
            mismatched++;
            continue;
          }
          for (int i = 0; i < shown.UnitCount; i++)
          {
            ref var a = ref snap.Units[start + i];
            ref var b = ref shown.Units[i];
            if (a.Id != b.Id || a.DefId != b.DefId || a.Statuses != b.Statuses)
            {
              mismatched++;
              break;
            }
            float e = Vector2.Distance(a.Position, b.Position);
            if (has && Vector2.Distance(a.Position, hero) > 1200f) far.Add(e);
            else near.Add(e);
          }
        }
        if (t >= 0) measured++;
      }
      double secs = measured / 30.0;
      Console.WriteLine($"  {alive,5} alive {kbPerSecond,3} KB/s budget {label,-16}: {bytes / 3.0 / secs / 1024,5:0.0} KB/s per client (peak {peak / 1024.0:0.0} KB/tick), " +
        $"near {near}, far {far}, mismatched {mismatched}, host {encodeTicks * 1000.0 / Stopwatch.Frequency / measured:0.000} ms/tick (3 clients), " +
        $"client {decodeTicks * 1000.0 / Stopwatch.Frequency / measured / 3:0.000} ms/tick, alloc read {readAlloc / measured / 3} append {appendAlloc / measured / 3} B/tick");
    }
    finally
    {
      Defaults();
    }
  }

  internal static Vector2 HeroPosition(Snapshot s, int player, out bool has)
  {
    has = false;
    if (!s.TryGetHero(player, out var hero) || !s.TryGetUnit(hero.UnitId, out var unit)) return Vector2.Zero;
    has = true;
    return unit.Position;
  }

  private static void Churn(int alive)
  {
    var session = Scene(alive);
    var host = session.Host;
    var snap = new Snapshot();
    var w = new ByteWriter(1 << 16);
    long eventBytes = 0, nonFodderBytes = 0;
    int ticks = 300, maxEventBytes = 0;
    var track = new FodderTrack();
    long births0 = 0, deaths0 = 0;
    long lookChanges = 0;
    var lastLook = new ulong[1 << 16];
    for (int t = 0; t < ticks; t++)
    {
      session.Step();
      host.WriteSnapshot(snap);
      track.Update(snap);
      if (t == 0)
      {
        births0 = track.Births;
        deaths0 = track.Deaths;
      }
      for (int s = 0; s < track.SlotCount; s++)
      {
        if (!track.Alive[s]) continue;
        if (t > 0 && lastLook[s] != track.Look[s]) lookChanges++;
        lastLook[s] = track.Look[s];
      }
      w.Reset();
      SimEvent.WriteBlock(w, snap.Tick, host.TickEvents);
      eventBytes += w.Length;
      maxEventBytes = Math.Max(maxEventBytes, w.Length);
      int saved = snap.UnitCount;
      snap.UnitCount = FodderModel.TailStart(snap);
      w.Reset();
      snap.Write(w);
      nonFodderBytes += w.Length;
      snap.UnitCount = saved;
    }
    double secs = ticks / 30.0;
    Console.WriteLine($"  held {alive}: alive {track.Count}, births {(track.Births - births0) / secs:0}/s, deaths {(track.Deaths - deaths0) / secs:0}/s, look changes {lookChanges / secs:0}/s, " +
      $"events {eventBytes / secs / 1024:0.0} KB/s (max {maxEventBytes} B/tick), non-fodder snapshot {nonFodderBytes / (double)ticks:0} B/tick");
  }
}

/// <summary>Error distribution in quarter-unit bins (mean exact; percentiles to a quarter unit).</summary>
public sealed class ErrorStats
{
  private const float BinsPerUnit = 4f;
  private readonly long[] bins = new long[8192];
  public long Count;
  public double Sum;
  public float Max;

  public void Add(float e)
  {
    Count++;
    Sum += e;
    if (e > Max) Max = e;
    int b = (int)(e * BinsPerUnit);
    bins[Math.Clamp(b, 0, bins.Length - 1)]++;
  }

  public void Clear()
  {
    Count = 0;
    Sum = 0;
    Max = 0;
    Array.Clear(bins);
  }

  public void Add(ErrorStats o)
  {
    Count += o.Count;
    Sum += o.Sum;
    Max = MathF.Max(Max, o.Max);
    for (int i = 0; i < bins.Length; i++) bins[i] += o.bins[i];
  }

  public double Mean => Count > 0 ? Sum / Count : 0;

  public float Percentile(double p)
  {
    if (Count == 0) return 0f;
    long target = (long)Math.Ceiling(Count * p);
    long acc = 0;
    for (int i = 0; i < bins.Length; i++)
    {
      acc += bins[i];
      if (acc >= target) return (i + 1) / BinsPerUnit;
    }
    return Max;
  }

  public override string ToString() => Count == 0 ? "-" : $"mean {Mean:0.0} p99 {Percentile(0.99):0.0} max {Max:0}";
}

/// <summary>Horde encounters for the online tests.</summary>
public static class HordeScenes
{
  private static EnemyDef Fodder(string key) => Content.Enemies.Find(key) ?? throw new AssertFailed($"no enemy {key}");

  /// <summary>A horde held at <paramref name="alive"/> (the stream refills what the heroes kill), in the test arena.</summary>
  public static DirectStart Held(int alive) => new()
  {
    Encounter = new EncounterDef("online.horde", $"Online horde ({alive})")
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
        .Add(Fodder("fodder.shambler"), 5f)
        .Add(Fodder("fodder.scurrier"), 3f)
        .Add(Fodder("fodder.lumberer"), 1f),
    },
    LayoutKey = "horde.arena",
    Players = 4,
  };

  /// <summary>Heroes take every hit but never fall, so the crowd stays at its peak.</summary>
  public static void Toughen(GameHost host)
  {
    for (int id = 0; id < SimConst.MaxPlayers; id++)
    {
      var hero = host.HeroOf(id);
      if (hero == null) continue;
      hero.MaxHp = hero.Hp = 1e9f;
    }
  }
}
