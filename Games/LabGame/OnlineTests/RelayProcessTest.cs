using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using LabGame.Net;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// End to end through the real relay over WebSockets, in real time: 1 host and 3 clients, all
/// bots. "relay end-to-end": until a combat room is cleared and the party has voted its way
/// through a door after it. "relay hordes": straight into a horde (LABGAME_RELAY_HORDE: an
/// encounter key, default test.horde5000, or held:N for a horde held at N alive) until it is
/// spent or 90 s. Every state is checked against the host like the loopback tests do. The relay
/// must already run; pass its URL in LABGAME_RELAY_URL (see Program.cs).
/// </summary>
public static class RelayProcessTest
{
  private const double MaxSeconds = 240;
  private const double HordeSeconds = 90;

  public static void Register(TestRunner t)
  {
    t.Add("relay end-to-end over WebSockets", () => Run(null));
    t.Add("relay hordes over WebSockets", () => Run(Environment.GetEnvironmentVariable("LABGAME_RELAY_HORDE") ?? "test.horde5000"));
  }

  private static DirectStart HordeStart(string key)
  {
    if (key.StartsWith("held:", StringComparison.Ordinal)) return HordeScenes.Held(int.Parse(key.AsSpan(5), System.Globalization.CultureInfo.InvariantCulture));
    return new DirectStart { EncounterKey = key, Act = 1, RoomInAct = 1, Players = 4 };
  }

  private static void Run(string? horde)
  {
    string url = Environment.GetEnvironmentVariable("LABGAME_RELAY_URL")
      ?? throw new AssertFailed("set LABGAME_RELAY_URL to the running relay, e.g. ws://127.0.0.1:5199");
    var factory = new RelayTransport(RelayTransport.ParseUrl(url), new RelayTransportOptions { GameVersion = "labgame-online-test" });
    // Clients through a meter (no latency added: the relay is the network).
    var net = new TestNetwork(factory, null, 0, 0);
    var clock = Stopwatch.StartNew();
    double Now() => clock.Elapsed.TotalSeconds;
    double last = 0;
    var host = horde == null
      ? (HostSession)OnlineSessions.Host(factory, "Host", 41)
      : (HostSession)OnlineSessions.Host(factory, "Host", 41, HordeStart(horde));
    var hostLimit = RelayLimit.Host(Now);
    var hostUp = new Traffic(Now);
    host.OnSent = (frames, wire) =>
    {
      hostLimit.Take(frames, wire);
      hostUp.Add(wire);
    };
    var clients = new List<ClientSession>();
    var checks = new List<ClientCheck>();
    var bots = new List<BotController>();
    BotController? hostBot = null;
    var recorder = new HostRecorder();
    int roomsCleared = 0, doorsAfterClear = 0, doors = 0, peakAlive = 0;
    host.BeforeTick += _ =>
    {
      recorder.Record(host);
      hostBot?.Update();
      peakAlive = Math.Max(peakAlive, host.Fodder.Count);
      foreach (var e in host.Game.TickEvents)
      {
        if (e.Type == SimEventType.RoomCleared) roomsCleared++;
        if (e.Type == SimEventType.DoorChosen)
        {
          doors++;
          if (roomsCleared > 0) doorsAfterClear++;
        }
      }
    };

    void Frame()
    {
      double now = Now();
      float dt = (float)(now - last);
      last = now;
      host.Update(dt);
      recorder.Record(host);
      for (int i = 0; i < clients.Count; i++)
      {
        if (i < bots.Count) bots[i].Update();
        clients[i].Update(dt);
        checks[i].AfterUpdate();
      }
      hostUp.Tick();
      foreach (var m in net.Clients) m.Down.Tick();
      double spent = Now() - now;
      int sleep = (int)((1.0 / 60 - spent) * 1000);
      if (sleep > 0) Thread.Sleep(sleep);
    }
    bool Until(Func<bool> done, double seconds)
    {
      double end = Now() + seconds;
      while (Now() < end)
      {
        if (done()) return true;
        if (host.State == OnlineState.Disconnected) throw new AssertFailed("host lost the relay: " + host.StatusText);
        Frame();
      }
      return done();
    }

    try
    {
      Check.True(Until(() => host.State == OnlineState.Connected, 10), "host connected: " + host.StatusText);
      Console.WriteLine($"  room {host.RoomCode} on {factory.RelayUrl}" + (horde != null ? $", horde {horde}" : ""));
      for (int i = 0; i < 3; i++)
      {
        var c = (ClientSession)OnlineSessions.Join(net, host.RoomCode!, "Bot" + i);
        clients.Add(c);
        checks.Add(new ClientCheck(recorder, () => true, c, i));
      }
      Check.True(Until(() => clients.TrueForAll(c => c.State is OnlineState.Connected or OnlineState.Disconnected), 15), "clients connected");
      foreach (var c in clients) Check.Equal(OnlineState.Connected, c.State, c.StatusText);
      hostBot = new BotController(host, Content.Heroes.All[0].Id, 1);
      for (int i = 0; i < clients.Count; i++) bots.Add(new BotController(clients[i], Content.Heroes.All[Scenes.HeroIndex(i + 1)].Id, 2 + (ulong)i));

      bool done;
      double measuredFrom = Now();
      long replicationTime0 = 0;
      int replicationTicks0 = 0;
      if (horde == null)
        done = Until(() => (roomsCleared >= 1 && doorsAfterClear >= 1) || host.Game.Phase is RunPhase.Victory or RunPhase.Defeat, MaxSeconds);
      else
      {
        Check.True(Until(() => host.Game.Phase == RunPhase.Combat, 30), "reached the horde");
        HordeScenes.Toughen(host.Game);
        // Measure the fight only.
        measuredFrom = Now();
        hostUp.Reset();
        foreach (var m in net.Clients) m.Down.Reset();
        foreach (var ch in checks) ch.ResetFodderStats();
        replicationTime0 = host.ReplicationTime;
        replicationTicks0 = host.ReplicationTicks;
        Until(() => host.Game.Phase != RunPhase.Combat, HordeSeconds);
        done = true;
      }
      foreach (var c in clients) Check.Equal(OnlineState.Connected, c.State, c.StatusText);

      var rows = new List<string[]>();
      var hs = host.Stats;
      double replicationMs = (host.ReplicationTime - replicationTime0) * 1000.0 / Stopwatch.Frequency / Math.Max(1, host.ReplicationTicks - replicationTicks0);
      rows.Add(new[]
      {
        "host", "", Scenes.Fmt(hostUp.BytesPerSecond / 1024.0), Scenes.Fmt(hostUp.PeakBytesPerSecond / 1024.0), Scenes.Fmt(hostUp.MessagesPerSecond, "0"), hostUp.PeakMessagesPerSecond.ToString(),
        "", "", "", "", $"interval {hs.SendIntervalTicks}, replication {replicationMs:0.000} ms/tick",
      });
      int states = 0, mismatches = 0;
      for (int i = 0; i < clients.Count; i++)
      {
        var c = clients[i];
        var check = checks[i];
        var down = net.Clients[i].Down;
        var s = c.Stats;
        var p = c.Prediction;
        states += check.StatesChecked;
        mismatches += check.Mismatches;
        rows.Add(new[]
        {
          "client " + c.LocalPlayerId, Scenes.Fmt(s.PingMs, "0"),
          Scenes.Fmt(down.BytesPerSecond / 1024.0), Scenes.Fmt(down.PeakBytesPerSecond / 1024.0), Scenes.Fmt(down.MessagesPerSecond, "0"), down.PeakMessagesPerSecond.ToString(),
          check.FodderChecked == 0 ? "-" : $"{check.FodderNear.Mean:0.0} / {check.FodderNear.Percentile(0.99):0.0} / {check.FodderNear.Max:0}",
          check.FodderChecked == 0 ? "-" : $"{check.FodderFar.Mean:0.0} / {check.FodderFar.Percentile(0.99):0.0} / {check.FodderFar.Max:0}",
          Scenes.Fmt(s.InterpolationDelayMs, "0"),
          p.ErrorCount > 0 ? $"{p.ErrorSum / p.ErrorCount:0.00} / {p.ErrorMax:0.0}" : "-",
          $"{check.StatesChecked} states, {check.Mismatches} mismatched, spawn lag max {check.SpawnLagMax}",
        });
      }
      string what = horde == null ? $"rooms cleared {roomsCleared}, doors taken {doors}" : $"horde {horde}, fodder peak {peakAlive}";
      Scenes.Table($"Real relay: {Now():0} s ({Now() - measuredFrom:0} s measured), {what}, phase {host.Game.Phase}; host relay limit violations {hostLimit.Violations}, min headroom {100 * hostLimit.MinMessageHeadroom:0}% msgs / {100 * hostLimit.MinByteHeadroom:0}% bytes",
        new[] { "seat", "ping ms", "KB/s mean", "KB/s peak", "msg/s mean", "msg/s peak", "fodder near mean/p99/max", "far mean/p99/max", "interp ms", "pred err mean / max", "checks" }, rows);
      Check.True(done, $"cleared a room and went through a door within {MaxSeconds} s (cleared {roomsCleared}, doors {doors})");
      Check.Equal(0, mismatches);
      Check.AtLeast(100, states);
      Check.Equal(0, hostLimit.Violations, "host within the relay's limits");
      foreach (var check in checks)
      {
        check.AssertFodder();
        var (_, bad, firstBad) = check.CompareEvents();
        Check.Equal(0, bad, firstBad);
      }
    }
    finally
    {
      foreach (var c in clients) c.Dispose();
      host.Dispose();
      // Let the close frames go out.
      for (int i = 0; i < 10; i++) Thread.Sleep(20);
    }
  }
}
