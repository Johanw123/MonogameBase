using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// Hordes through the session layer: a host and three clients on the loopback relay. Client 0
/// wades through the crowd on a script (straight walks, attack held); the host and the other
/// clients are bots. Every state a client gets is checked against the host's tick: everything but
/// the fodder exactly, the fodder by membership, kind and look exactly and by position within the
/// accuracy targets near the client's hero. Measures bandwidth against the relay limits,
/// prediction while wading, CPU and allocations.
/// </summary>
public static class HordeTests
{
  public static void Register(TestRunner t)
  {
    foreach (var (lat, jit) in new[] { (0.0, 0.0), (60.0, 10.0), (150.0, 25.0) })
      foreach (var key in new[] { "test.horde1500", "test.horde5000" })
        t.Add($"horde {key} {lat:0}ms", () => Encounter(key, lat, jit));
    foreach (int n in new[] { 1000, 3000, 5000 })
      t.Add($"horde held {n} at 60ms", () => Held(n, 60, 10, 25));
    t.Add("horde held 1000 elites at 60ms", () => Held(1000, 60, 10, 25, EliteAffix.Shielded | EliteAffix.Hasted | EliteAffix.Juggernaut));
    t.Add("codec fodder channel: membership, id reuse, resets, malformed sections", FodderCodec);
  }

  /// <summary>
  /// The fodder channel alone against a held horde of 1,000: every tick the replica holds exactly
  /// the host's fodder (ids, kinds, looks, and for reused ids the new enemy), through resets of
  /// the client; damaged sections are refused.
  /// </summary>
  private static void FodderCodec()
  {
    var session = HordeProbe.Scene(1000);
    var host = session.Host;
    // Elites from here on (shielded, so health records start at once).
    host.World.RoomAffixes = EliteAffix.Shielded | EliteAffix.Hasted;
    var track = new FodderTrack();
    var enc = new FodderEncoder();
    var rep = new FodderReplica();
    var snap = new Snapshot();
    var shown = new Snapshot();
    var w = new ByteWriter(1 << 16);
    int resets = 0, reused = 0, refused = 0, elites = 0, elitesHurt = 0;
    var lastBorn = new Dictionary<int, int>();
    for (int t = 0; t < 450; t++)
    {
      session.Step();
      host.WriteSnapshot(snap);
      track.Update(snap);
      if (t % 150 == 149)
      {
        enc.Reset();
        resets++;
      }
      var hero = HordeProbe.HeroPosition(snap, 1, out bool has);
      w.Reset();
      enc.Encode(w, track, snap.Tick, hero, has, 1200);
      enc.Commit(track);
      var section = w.WrittenSpan;
      if (t % 50 == 7 && section.Length > 8)
      {
        // A damaged (truncated) copy is refused.
        var cut = new FodderReplica();
        var cr = new ByteReader(section.Slice(0, section.Length / 2));
        if (!cut.Read(ref cr, snap.Tick) || !cr.AtEnd) refused++;
      }
      var r = new ByteReader(section);
      Check.True(rep.Read(ref r, snap.Tick) && r.AtEnd, $"section reads back at tick {snap.Tick}");
      shown.Clear();
      rep.AppendTo(shown, snap.Tick);
      int start = FodderModel.TailStart(snap);
      Check.Equal(snap.UnitCount - start, shown.UnitCount, $"fodder count at tick {snap.Tick}");
      for (int i = 0; i < shown.UnitCount; i++)
      {
        ref var a = ref snap.Units[start + i];
        ref var b = ref shown.Units[i];
        Check.Equal(a.Id, b.Id);
        Check.Equal(a.DefId, b.DefId);
        Check.Equal(a.MaxHp, b.MaxHp);
        Check.Equal(a.Radius, b.Radius);
        Check.Equal(FodderModel.PackLook(a.Action, a.Statuses), FodderModel.PackLook(b.Action, b.Statuses));
        Check.Equal(a.Affixes, b.Affixes);
        if (a.Affixes != EliteAffix.None)
        {
          elites++;
          if (a.Hp < a.MaxHp || a.Shield > 0f) elitesHurt++;
          Check.Equal(FodderModel.PackHealth(a.Hp, a.Shield, a.MaxHp), FodderModel.PackHealth(b.Hp, b.Shield, b.MaxHp), $"elite {a.Id} health");
        }
        else Check.True(b.Hp == b.MaxHp && b.Shield == 0f, "ordinary fodder read full");
        int slot = a.Id - SimConst.FodderIdBase;
        Check.True(rep.BornTick(slot) >= track.Born[slot], $"slot {slot} shows the enemy born at {track.Born[slot]}");
        if (lastBorn.TryGetValue(slot, out int before) && before != track.Born[slot]) reused++;
        lastBorn[slot] = track.Born[slot];
      }
    }
    Check.Equal(3, resets);
    Check.AtLeast(20, reused);
    Check.AtLeast(8, refused);
    Check.AtLeast(1, elites, "the scene has elites");

    // Velocities: two bytes, or (knockbacks) a marker and two shorts.
    foreach (var (vx, vy, size) in new[] { (0, 0, 2), (127, -127, 2), (128, 0, 5), (-128, 3, 5), (0, -128, 5), (320, -320, 5), (-32000, 32000, 5) })
    {
      w.Reset();
      FodderModel.WriteVelocity(w, vx, vy);
      Check.Equal(size, w.WrittenSpan.Length, $"velocity {vx},{vy} size");
      var vr = new ByteReader(w.WrittenSpan);
      FodderModel.ReadVelocity(ref vr, out int rx, out int ry);
      Check.True(vr.Ok && vr.AtEnd && rx == vx && ry == vy, $"velocity {vx},{vy} reads back ({rx},{ry})");
    }
    Check.Equal(320, FodderModel.WireVelocity(40f), "a 1,200 units/s knockback fits");

    // Elite health: full reads full, hurt rounds down (never full), shields in 32nds of max hp.
    Check.Equal(63u, FodderModel.PackHealth(100f, 0f, 100f));
    Check.Equal(62u, FodderModel.PackHealth(99.9f, 0f, 100f));
    Check.Equal(0u, FodderModel.PackHealth(0.5f, 0f, 100f));
    Check.Equal(100f, FodderModel.HealthHp(FodderModel.PackHealth(100f, 0f, 100f), 100f));
    Check.True(MathF.Abs(FodderModel.HealthHp(FodderModel.PackHealth(50f, 0f, 100f), 100f) - 50f) <= 100f / 63f, "half health reads about half");
    Check.True(FodderModel.HealthHp(FodderModel.PackHealth(99.9f, 0f, 100f), 100f) < 100f, "hurt never reads full");
    Check.True(FodderModel.HealthHp(FodderModel.PackHealth(0.1f, 0f, 100f), 100f) > 0f, "alive never reads empty");
    uint shielded = FodderModel.PackHealth(100f, 150f, 100f);
    Check.True(MathF.Abs(FodderModel.HealthShield(shielded, 100f) - 150f) <= 100f / 32f, "a shield reads back to 1/32 of max hp");
    for (int h = 0; h < 4096; h++)
      Check.Equal((uint)h, FodderModel.PackHealth(FodderModel.HealthHp((uint)h, 37.3f), FodderModel.HealthShield((uint)h, 37.3f), 37.3f), "packed health reads back and packs the same");
    Check.True(FodderModel.HealthShield(FodderModel.PackHealth(100f, 0.01f, 100f), 100f) > 0f, "any shield shows");
    Check.Equal(0f, FodderModel.HealthShield(FodderModel.PackHealth(100f, 0f, 100f), 100f));
    Console.WriteLine($"  450 ticks: {reused} slot reuses followed, {resets} resets, {refused} damaged sections refused, {elites} elite views ({elitesHurt} hurt or shielded); replica spawns {rep.Spawns}, removals {rep.Removals}, corrections {rep.Corrections}");
  }

  private static void Encounter(string key, double latencyMs, double jitterMs)
  {
    var start = new DirectStart { EncounterKey = key, Act = 1, RoomInAct = 1, Players = 4 };
    using var rig = new Rig(31, latencyMs, jitterMs, start: start) { Verify = true };
    var run = Begin(rig);
    // Until the horde is spent (the room is cleared) or 80 s.
    while (rig.Host.Game.Phase == RunPhase.Combat && rig.Time - run.Started < 80) run.Frame();
    run.Finish($"{key} at {latencyMs:0} ms +- {jitterMs:0} ms");
    int expectedPeak = key == "test.horde5000" ? 3000 : 450;
    Check.AtLeast(expectedPeak, run.PeakAlive, "the horde reached its peak");
    run.AssertAll(maxMeanKBps: 100);
  }

  private static void Held(int alive, double latencyMs, double jitterMs, double seconds, EliteAffix affixes = EliteAffix.None)
  {
    using var rig = new Rig(33, latencyMs, jitterMs, start: HordeScenes.Held(alive)) { Verify = true };
    var run = Begin(rig);
    // Elites: every fodder spawned from here carries the affixes (and its health goes to clients).
    if (affixes != EliteAffix.None) rig.Host.Game.World.RoomAffixes = affixes;
    bool full = rig.RunUntil(() => rig.Host.Fodder.Count >= alive * 0.95, 30);
    Check.True(full, $"horde filled ({rig.Host.Fodder.Count} of {alive})");
    run.Restart();
    double end = rig.Time + seconds;
    while (rig.Time < end) run.Frame();
    run.Finish($"held {alive}{(affixes != EliteAffix.None ? $" ({affixes})" : "")} at {latencyMs:0} ms +- {jitterMs:0} ms");
    // The targets: 3,000 alive within 60 KB/s a client, 5,000 within 100 KB/s.
    run.AssertAll(maxMeanKBps: alive <= 3000 ? 60 : 100);
    if (affixes != EliteAffix.None)
    {
      long hurt = 0;
      foreach (var ch in rig.Checks) hurt += ch.FodderElitesHurt;
      Check.AtLeast(1000, hurt, "clients saw hurt or shielded elites (their health checked against the host)");
    }
  }

  private static HordeRun Begin(Rig rig)
  {
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true, maxSeconds: 30);
    Check.True(rig.RunUntil(() => rig.Host.Game.Phase == RunPhase.Combat, 30), "reached the horde");
    HordeScenes.Toughen(rig.Host.Game);
    // Client 0's bot picked the hero and readied up; from here a script walks it through the crowd.
    rig.ClientBots[0] = null;
    var run = new HordeRun(rig);
    rig.BeforeClients = run.Wader.Input;
    run.Restart();
    return run;
  }

  /// <summary>Walks client 0's hero in straight lines across the middle of the room, attacking, and watches the display for rubber-banding.</summary>
  private sealed class Wader
  {
    private readonly Rig rig;
    private readonly ClientSession c;
    private readonly Random rng = new(5);
    private Vector2 dir = Vector2.UnitX;
    private int framesLeft;
    private int settle;
    private Vector2 last;
    private bool haveLast;
    private int lastTick = -1;
    private float lastSpeed = -1f;

    public float MaxReversal;
    public string WorstContext = "";
    public int Jumps, Measured;
    public int SpeedChanges, SlowedTicks, Ticks;
    public float MinSpeed = float.MaxValue, MaxSpeed;

    public Wader(Rig rig)
    {
      this.rig = rig;
      c = rig.Clients[0];
    }

    private bool Display(out Vector2 pos)
    {
      pos = default;
      var snap = c.CurrentSnapshot;
      if (!snap.TryGetHero(c.LocalPlayerId, out var h) || !snap.TryGetUnit(h.UnitId, out var u)) return false;
      pos = u.Position;
      return true;
    }

    public void Input()
    {
      if (!Display(out var pos)) return;
      if (--framesLeft <= 0)
      {
        var center = rig.Host.Game.World.Room.Center;
        var target = center + new Vector2((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1)) * 600f;
        dir = MathX.SafeNormalize(target - pos, Vector2.UnitX);
        framesLeft = 60 + rng.Next(60);
        settle = 6;
      }
      c.SetLocalInput(new PlayerInput(dir, pos + dir * 200f, InputButtons.Attack));
    }

    public void Observe()
    {
      // The replicated move speed (crowd slow included) as the host has it, once per tick.
      var host = rig.Host.CurrentSnapshot;
      if (host.Tick != lastTick && host.TryGetHero(c.LocalPlayerId, out var h))
      {
        lastTick = host.Tick;
        Ticks++;
        if (lastSpeed >= 0f && h.MoveSpeed != lastSpeed) SpeedChanges++;
        if (lastSpeed >= 0f && h.MoveSpeed < MaxSpeed) SlowedTicks++;
        lastSpeed = h.MoveSpeed;
        MinSpeed = MathF.Min(MinSpeed, h.MoveSpeed);
        MaxSpeed = MathF.Max(MaxSpeed, h.MoveSpeed);
      }
      if (!Display(out var pos) || !c.Prediction.Free)
      {
        haveLast = false;
        return;
      }
      if (haveLast && settle <= 0)
      {
        var d = pos - last;
        float back = -Vector2.Dot(d, dir);
        if (back > MaxReversal)
        {
          MaxReversal = back;
          var hu = rig.Host.Game.HeroOf(c.LocalPlayerId);
          WorstContext = $"at {rig.Time:0.0} s: offset {c.Prediction.Offset.Length():0.0}, last error {c.Prediction.LastError:0.0}, host speed {lastSpeed:0} (range so far {MinSpeed:0}-{MaxSpeed:0}), host action {hu?.Action}, statuses {hu?.StatusFlags}";
        }
        if (d.Length() > 60f) Jumps++;
        Measured++;
      }
      if (settle > 0) settle--;
      last = pos;
      haveLast = true;
    }
  }

  private sealed class HordeRun
  {
    private readonly Rig rig;
    public readonly Wader Wader;
    public double Started;
    public int PeakAlive;
    private long aliveSum;
    private int aliveTicks, lastTick = -1;
    private long replicationTime0, replicationAlloc0;
    private int replicationTicks0;
    private int hostTick0, runView0;
    private readonly long[] clientTime0 = new long[3];
    private readonly long[,] clientAlloc0 = new long[3, 2];
    private readonly List<double> hostMsPerSecond = new();
    // Per second: bytes allocated by the host's replication and by client 0's session code (decode, present).
    private readonly List<long> hostAllocPerSecond = new(), clientAllocPerSecond = new();
    private long lastHostAlloc, lastClientAlloc;
    private long windowTime;
    private int windowTicks;
    private int frames;
    private readonly long[] summaries = new long[3];
    private readonly long[] clientSummaries = new long[3];
    private readonly List<string[]> rows = new();
    private readonly List<double> clientMeanKBps = new();
    private readonly double[] delaySum = new double[3];

    public HordeRun(Rig rig)
    {
      this.rig = rig;
      Wader = new Wader(rig);
      rig.Checks[1].OnEvent = e =>
      {
        int k = SummaryIndex(e.Type);
        if (k >= 0) clientSummaries[k]++;
      };
    }

    private static int SummaryIndex(SimEventType t) => t switch
    {
      SimEventType.DamageSummary => 0,
      SimEventType.DeathSummary => 1,
      SimEventType.EventsDropped => 2,
      _ => -1,
    };

    public void Restart()
    {
      Started = rig.Time;
      PeakAlive = 0;
      aliveSum = 0;
      aliveTicks = 0;
      frames = 0;
      var h = rig.Host;
      replicationTime0 = h.ReplicationTime;
      replicationAlloc0 = h.ReplicationAllocated;
      replicationTicks0 = h.ReplicationTicks;
      hostTick0 = h.Game.TickNumber;
      runView0 = h.Game.RunViewVersion;
      windowTime = h.ReplicationTime;
      windowTicks = h.ReplicationTicks;
      hostMsPerSecond.Clear();
      hostAllocPerSecond.Clear();
      clientAllocPerSecond.Clear();
      lastHostAlloc = h.ReplicationAllocated;
      lastClientAlloc = rig.Clients[0].DecodeAllocated + rig.Clients[0].PresentAllocated;
      rig.HostUp.Reset();
      for (int i = 0; i < rig.Clients.Count; i++)
      {
        rig.Meter(i).Down.Reset();
        rig.Checks[i].ResetFodderStats();
        rig.Checks[i].Allocated = 0;
        clientTime0[i] = rig.Clients[i].DecodeTime + rig.Clients[i].PresentTime;
        clientAlloc0[i, 0] = rig.Clients[i].DecodeAllocated;
        clientAlloc0[i, 1] = rig.Clients[i].PresentAllocated;
        delaySum[i] = 0;
      }
      rig.Clients[0].Prediction.ResetErrorTotals();
      Array.Clear(summaries);
      Array.Clear(clientSummaries);
    }

    public void Frame()
    {
      rig.Frame();
      frames++;
      Wader.Observe();
      var h = rig.Host;
      if (h.Game.TickNumber != lastTick)
      {
        lastTick = h.Game.TickNumber;
        int alive = h.Fodder.Count;
        PeakAlive = Math.Max(PeakAlive, alive);
        aliveSum += alive;
        aliveTicks++;
        foreach (var e in h.Game.TickEvents)
        {
          int k = SummaryIndex(e.Type);
          if (k >= 0) summaries[k]++;
        }
      }
      for (int i = 0; i < rig.Clients.Count; i++) delaySum[i] += rig.Clients[i].Stats.InterpolationDelayMs;
      if (h.ReplicationTicks - windowTicks >= 30)
      {
        hostMsPerSecond.Add((h.ReplicationTime - windowTime) * 1000.0 / Stopwatch.Frequency / (h.ReplicationTicks - windowTicks));
        windowTime = h.ReplicationTime;
        windowTicks = h.ReplicationTicks;
        hostAllocPerSecond.Add(h.ReplicationAllocated - lastHostAlloc);
        lastHostAlloc = h.ReplicationAllocated;
        long client = rig.Clients[0].DecodeAllocated + rig.Clients[0].PresentAllocated;
        clientAllocPerSecond.Add(client - lastClientAlloc);
        lastClientAlloc = client;
      }
    }

    /// <summary>Bytes per second allocated over the second half of the run (growth to the peak is over by then).</summary>
    private static double SecondHalf(List<long> perSecond)
    {
      if (perSecond.Count < 2) return 0;
      long sum = 0;
      int from = perSecond.Count / 2;
      for (int i = from; i < perSecond.Count; i++) sum += perSecond[i];
      return sum / (double)(perSecond.Count - from);
    }

    public double HostSteadyAllocPerSecond => SecondHalf(hostAllocPerSecond);
    public double ClientSteadyAllocPerSecond => SecondHalf(clientAllocPerSecond);

    private double HostMsPerTick => (rig.Host.ReplicationTime - replicationTime0) * 1000.0 / Stopwatch.Frequency / Math.Max(1, rig.Host.ReplicationTicks - replicationTicks0);

    private double HostMsMedian
    {
      get
      {
        if (hostMsPerSecond.Count == 0) return HostMsPerTick;
        var sorted = new List<double>(hostMsPerSecond);
        sorted.Sort();
        return sorted[sorted.Count / 2];
      }
    }

    private int Ticks => Math.Max(1, rig.Host.Game.TickNumber - hostTick0);

    public void Finish(string title)
    {
      double seconds = rig.Time - Started;
      var up = rig.HostUp;
      rows.Clear();
      clientMeanKBps.Clear();
      rows.Add(new[]
      {
        "host (3 clients)", Scenes.Fmt(up.BytesPerSecond / 1024), Scenes.Fmt(up.PeakBytesPerSecond / 1024.0), Scenes.Fmt(up.MessagesPerSecond, "0"), up.PeakMessagesPerSecond.ToString(),
        "", "", "", "",
        $"{HostMsPerTick:0.000} (median s {HostMsMedian:0.000})",
        $"{(rig.Host.ReplicationAllocated - replicationAlloc0) / (double)Math.Max(1, rig.Host.ReplicationTicks - replicationTicks0):0} B/tick, 2nd half {HostSteadyAllocPerSecond:0} B/s",
      });
      for (int i = 0; i < rig.Clients.Count; i++)
      {
        var c = rig.Clients[i];
        var check = rig.Checks[i];
        var down = rig.Meter(i).Down;
        clientMeanKBps.Add(down.BytesPerSecond / 1024);
        double clientMs = (c.DecodeTime + c.PresentTime - clientTime0[i]) * 1000.0 / Stopwatch.Frequency / Ticks;
        rows.Add(new[]
        {
          $"client {i}" + (i == 0 ? " (wading)" : ""),
          Scenes.Fmt(down.BytesPerSecond / 1024), Scenes.Fmt(down.PeakBytesPerSecond / 1024.0), Scenes.Fmt(down.MessagesPerSecond, "0"), down.PeakMessagesPerSecond.ToString(),
          $"{check.FodderNear.Mean:0.0} / {check.FodderNear.Percentile(0.99):0.0} / {check.FodderNear.Max:0}",
          $"{check.FodderFar.Mean:0.0} / {check.FodderFar.Percentile(0.99):0.0} / {check.FodderFar.Max:0}",
          check.SpawnLagCount == 0 ? "-" : $"{check.SpawnLagSum / (double)check.SpawnLagCount:0.00} / {check.SpawnLagMax}",
          Scenes.Fmt(delaySum[i] / Math.Max(1, frames), "0"),
          $"{clientMs:0.000}",
          $"{check.Allocated / (double)Math.Max(1, frames):0} B/frame (session {(c.DecodeAllocated - clientAlloc0[i, 0] + c.PresentAllocated - clientAlloc0[i, 1]) / (double)Math.Max(1, frames):0})" + (i == 0 ? $", 2nd half {ClientSteadyAllocPerSecond:0} B/s" : ""),
        });
      }
      Scenes.Table($"Horde {title}: {seconds:0} s measured, fodder alive mean {aliveSum / (double)Math.Max(1, aliveTicks):0}, peak {PeakAlive}",
        new[] { "", "KB/s mean", "KB/s peak", "msg/s mean", "msg/s peak", "fodder near mean/p99/max", "far mean/p99/max", "spawn lag ticks mean/max", "interp delay ms", "replication ms/tick", "allocations" },
        rows);
      var c0 = rig.Clients[0];
      var pred = c0.Prediction;
      Console.WriteLine($"  wading client: prediction error mean {(pred.ErrorCount > 0 ? pred.ErrorSum / pred.ErrorCount : 0):0.00} max {pred.ErrorMax:0.0} over {pred.ErrorCount} acks, snaps {pred.Snaps}; " +
        $"display reversal max {Wader.MaxReversal:0.00} units/frame ({Wader.WorstContext}), jumps {Wader.Jumps} over {Wader.Measured} frames; " +
        $"host move speed {Wader.MinSpeed:0}-{Wader.MaxSpeed:0}, changed on {100.0 * Wader.SpeedChanges / Math.Max(1, Wader.Ticks):0}% of ticks, below top speed {100.0 * Wader.SlowedTicks / Math.Max(1, Wader.Ticks):0}%");
      long checkedFodder = 0, exactProblems = 0, states = 0, elites = 0, elitesHurt = 0;
      foreach (var ch in rig.Checks)
      {
        checkedFodder += ch.FodderChecked;
        exactProblems += ch.FodderMissing + ch.FodderExtra + ch.FodderKindWrong + ch.FodderLookWrong + ch.FodderStale + ch.FodderHealthWrong;
        states += ch.FodderStates;
        elites += ch.FodderElites;
        elitesHurt += ch.FodderElitesHurt;
      }
      Console.WriteLine($"  run view versions {rig.Host.Game.RunViewVersion - runView0} in {Ticks} ticks; client 0 keyframes {rig.Clients[0].KeyframesReceived}, deltas {rig.Clients[0].DeltasReceived}");
      Console.WriteLine($"  fodder checked {checkedFodder} in {states} client states: missing/extra/kind/look/stale/elite health {exactProblems} (elites {elites}, hurt or shielded {elitesHurt}); " +
        $"host summaries damage/death/dropped {summaries[0]}/{summaries[1]}/{summaries[2]}, client 1 handed out {clientSummaries[0]}/{clientSummaries[1]}/{clientSummaries[2]}; " +
        $"relay limits: host violations {rig.HostLimit.Violations}, min headroom {100 * rig.HostLimit.MinMessageHeadroom:0}% msgs / {100 * rig.HostLimit.MinByteHeadroom:0}% bytes");
    }

    public void AssertAll(double maxMeanKBps)
    {
      Check.Equal(0, rig.HostLimit.Violations, "host within the relay's limits");
      for (int i = 0; i < rig.Clients.Count; i++)
      {
        var c = rig.Clients[i];
        var check = rig.Checks[i];
        Check.Equal(OnlineState.Connected, c.State, $"client {i}");
        Check.Equal(0, check.Mismatches, check.FirstMismatch);
        check.AssertFodder();
        var (_, bad, firstBad) = check.CompareEvents();
        Check.Equal(0, bad, firstBad);
        Check.Equal(0, check.EventsEarly);
        Check.Equal(0, c.EventsDropped);
        Check.Equal(0, c.FodderResyncs);
        Check.AtMost(maxMeanKBps, clientMeanKBps[i], $"client {i} mean KB/s");
        Check.AtMost(1, check.SpawnLagMax, "spawns arrive with the first state after them");
      }
      Check.Equal(0, Wader.Jumps, "no jumps while wading");
      Check.AtMost(3.0, Wader.MaxReversal, "no rubber-banding while wading");
      Check.AtMost(1.0, HostMsMedian, "host replication within 1 ms a tick (median second)");
    }
  }
}
