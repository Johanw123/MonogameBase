using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// Bytes per second both ways in a typical 4-player fight and in the bench's stress scene
/// (300 enemies, 300 projectiles), checked against a replica of the relay's rate limits.
/// </summary>
public static class BandwidthTests
{
  public static void Register(TestRunner t)
  {
    t.Add("bandwidth typical 4-player combat", Typical);
    t.Add("bandwidth stress 300 enemies 300 projectiles", Stress);
  }

  private static void Typical()
  {
    using var rig = new Rig(21, 60, 15);
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    Check.True(rig.RunUntil(() => rig.Host.Game.Phase == RunPhase.Combat, 60), "reached combat");
    Measure(rig, "typical combat (4 players, bots fighting)", 45, () => rig.Host.Game.Phase == RunPhase.Combat);
  }

  private static void Stress()
  {
    using var rig = new Rig(22, 60, 15);
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: false);
    var game = rig.Host.Game;
    int room = game.RunView.RoomNumber;
    Scenes.MakeInvulnerable(game);
    Scenes.SpawnStressEnemies(game, 300);
    var rng = new Rng(7);
    var center = game.World.Room.Center;
    for (int p = 0; p < SimConst.MaxPlayers; p++)
      if (game.HeroOf(p) is { } h) game.World.Teleport(h, center + new Vector2(-150 + 100 * p, 0));
    rig.Host.BeforeTick += _ => Scenes.FeedProjectiles(game, 300, rng);
    rig.BeforeClients = () =>
    {
      rig.Host.SetLocalInput(Scenes.StressInput(rig.Time, 0, center));
      for (int i = 0; i < rig.Clients.Count; i++) rig.Clients[i].SetLocalInput(Scenes.StressInput(rig.Time, i + 1, center));
    };
    rig.Run((int)(2 / Rig.Dt));
    var snap = rig.Host.CurrentSnapshot;
    Measure(rig, $"stress ({snap.UnitCount} units, {snap.ProjectileCount} projectiles, {snap.ZoneCount} zones)", 20, () => true);
    Check.AtLeast(300, rig.Host.CurrentSnapshot.UnitCount);
    Check.AtLeast(200, rig.Host.CurrentSnapshot.ProjectileCount);
    Check.Equal(room, game.RunView.RoomNumber, "stayed in the room");
  }

  private static void Measure(Rig rig, string title, double seconds, Func<bool> counting)
  {
    var meters = rig.Net.Clients;
    var host = new Traffic(() => rig.Clock.Seconds);
    var downs = new List<Traffic>();
    var ups = new List<Traffic>();
    foreach (var _ in meters)
    {
      downs.Add(new Traffic(() => rig.Clock.Seconds));
      ups.Add(new Traffic(() => rig.Clock.Seconds));
    }
    // Fresh meters for the measured stretch, fed from the rig's.
    long hostBytes = rig.HostUp.Bytes, hostMsgs = rig.HostUp.Messages;
    var downBytes = new long[meters.Count];
    var downMsgs = new long[meters.Count];
    var upBytes = new long[meters.Count];
    var upMsgs = new long[meters.Count];
    void Snapshot()
    {
      hostBytes = rig.HostUp.Bytes;
      hostMsgs = rig.HostUp.Messages;
      for (int i = 0; i < meters.Count; i++)
      {
        downBytes[i] = meters[i].Down.Bytes;
        downMsgs[i] = meters[i].Down.Messages;
        upBytes[i] = meters[i].Up.Bytes;
        upMsgs[i] = meters[i].Up.Messages;
      }
    }
    static void Feed(Traffic t, long bytes, long messages)
    {
      if (messages > 0) t.Add(bytes, messages);
    }

    Snapshot();
    double counted = 0;
    var intervals = new SortedDictionary<int, int>();
    double end = rig.Time + seconds;
    while (rig.Time < end)
    {
      bool on = counting();
      rig.Frame();
      host.Enabled = on;
      for (int i = 0; i < meters.Count; i++) downs[i].Enabled = ups[i].Enabled = on;
      if (on)
      {
        Feed(host, rig.HostUp.Bytes - hostBytes, rig.HostUp.Messages - hostMsgs);
        for (int i = 0; i < meters.Count; i++)
        {
          Feed(downs[i], meters[i].Down.Bytes - downBytes[i], meters[i].Down.Messages - downMsgs[i]);
          Feed(ups[i], meters[i].Up.Bytes - upBytes[i], meters[i].Up.Messages - upMsgs[i]);
        }
        counted += Rig.Dt;
        intervals[rig.Host.SendInterval] = intervals.GetValueOrDefault(rig.Host.SendInterval) + 1;
      }
      host.Tick();
      foreach (var d in downs) d.Tick();
      foreach (var u in ups) u.Tick();
      Snapshot();
    }
    Check.AtLeast(seconds * 0.3, counted, "time measured");

    var rows = new List<string[]>
    {
      new[]
      {
        "host upstream (broadcast counted once)", Scenes.Fmt(host.BytesPerSecond / 1024.0, "0.0"), Scenes.Fmt(host.PeakBytesPerSecond / 1024.0, "0.0"),
        Scenes.Fmt(host.MessagesPerSecond, "0.0"), host.PeakMessagesPerSecond.ToString(), "240 msg/s, 512 KB/s", rig.HostLimit.Violations.ToString(),
        $"{rig.HostLimit.MinMessageHeadroom * 100:0}% / {rig.HostLimit.MinByteHeadroom * 100:0}%",
      },
    };
    for (int i = 0; i < meters.Count; i++)
      rows.Add(new[]
      {
        $"host -> client {i}", Scenes.Fmt(downs[i].BytesPerSecond / 1024.0, "0.0"), Scenes.Fmt(downs[i].PeakBytesPerSecond / 1024.0, "0.0"),
        Scenes.Fmt(downs[i].MessagesPerSecond, "0.0"), downs[i].PeakMessagesPerSecond.ToString(), "", "", "",
      });
    for (int i = 0; i < meters.Count; i++)
      rows.Add(new[]
      {
        $"client {i} -> host", Scenes.Fmt(ups[i].BytesPerSecond / 1024.0, "0.00"), Scenes.Fmt(ups[i].PeakBytesPerSecond / 1024.0, "0.00"),
        Scenes.Fmt(ups[i].MessagesPerSecond, "0.0"), ups[i].PeakMessagesPerSecond.ToString(), "120 msg/s, 64 KB/s", meters[i].Limit.Violations.ToString(),
        $"{meters[i].Limit.MinMessageHeadroom * 100:0}% / {meters[i].Limit.MinByteHeadroom * 100:0}%",
      });
    var parts = new List<string>();
    foreach (var kv in intervals) parts.Add($"{kv.Key}: {100.0 * kv.Value / Math.Max(1, counted / Rig.Dt):0}%");
    Scenes.Table($"Bandwidth, {title}, {counted:0} s measured, 60 ms +- 15 ms; state send interval in ticks {string.Join(", ", parts)}",
      new[] { "direction", "mean KB/s", "peak KB/s (1 s)", "msg/s", "peak msg/s", "relay limit", "limit hits", "min burst left (msgs / bytes)" }, rows);

    for (int i = 0; i < rig.Clients.Count; i++)
    {
      var c = rig.Clients[i];
      var k = rig.Checks[i];
      Console.WriteLine($"  client {i}: interpolation delay {c.Timeline.TargetDelayTicks * 1000.0 / SimConst.TicksPerSecond:0} ms, frames without next state {100.0 * k.StarvedFrames / Math.Max(1, k.Frames):0.00}%, prediction error mean {c.Prediction.ErrorSum / Math.Max(1, c.Prediction.ErrorCount):0.00} max {c.Prediction.ErrorMax:0.0}");
    }
    Check.Equal(0, rig.HostLimit.Violations, "host never trips the relay limit");
    foreach (var m in meters) Check.Equal(0, m.Limit.Violations, "clients never trip the relay limit");
    foreach (var c in rig.Clients) Check.Equal(OnlineState.Connected, c.State);
  }
}
