using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>Handshake, the placeholder state before connecting, and convergence with the host.</summary>
public static class SessionTests
{
  public static void Register(TestRunner t)
  {
    t.Add("session placeholder before connect", Placeholder);
    t.Add("session convergence and events, 3 clients at 60 ms", () => Convergence(60, 15, 90));
    t.Add("session allocations in steady state", Allocations);
  }

  /// <summary>
  /// Bytes allocated per frame by the host's and a client's Update in a fight, no latency
  /// simulator (it allocates per message itself). Includes the loopback relay's own copies.
  /// </summary>
  private static void Allocations()
  {
    using var rig = new Rig(12);
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    Check.True(rig.RunUntil(() => rig.Host.Game.Phase == RunPhase.Combat, 60), "reached combat");
    rig.Run(300);
    // Measure the sessions alone: drive the frames by hand.
    long hostBytes = 0, clientBytes = 0;
    int frames = 0, runViews = 0, lastVersion = rig.Clients[0].RunView.Version;
    for (int f = 0; f < 1800; f++)
    {
      rig.Clock.Advance(Rig.Dt);
      rig.HostBot!.Update();
      long a0 = GC.GetAllocatedBytesForCurrentThread();
      rig.Host.Update(Rig.Dt);
      long a1 = GC.GetAllocatedBytesForCurrentThread();
      hostBytes += a1 - a0;
      for (int i = 0; i < rig.Clients.Count; i++)
      {
        rig.ClientBots[i]!.Update();
        long b0 = GC.GetAllocatedBytesForCurrentThread();
        rig.Clients[i].Update(Rig.Dt);
        long b1 = GC.GetAllocatedBytesForCurrentThread();
        if (i == 0) clientBytes += b1 - b0;
        rig.Checks[i].AfterUpdate();
      }
      if (rig.Clients[0].RunView.Version != lastVersion)
      {
        lastVersion = rig.Clients[0].RunView.Version;
        runViews++;
      }
      frames++;
    }
    Check.AtLeast(600, frames);
    Console.WriteLine($"  over {frames} frames of play (room {rig.Host.RunView.RoomNumber} at the end): host Update {hostBytes / (double)frames:0} B/frame, client Update {clientBytes / (double)frames:0} B/frame ({runViews} new run views)");
    // Run views (replaced whole, by design) and the relay's payload copies are most of it.
    Check.AtMost(4096, clientBytes / (double)frames);
    Check.AtMost(8192, hostBytes / (double)frames);
  }

  private static void Placeholder()
  {
    using var rig = new Rig(1);
    var c = rig.Join("Early");
    // Nothing processed yet.
    void Safe()
    {
      Check.Equal(-1, c.LocalPlayerId);
      Check.Equal(0, c.CurrentSnapshot.UnitCount);
      Check.Equal(0, c.PreviousSnapshot.UnitCount);
      Check.Equal(RunPhase.Lobby, c.RunView.Phase);
      Check.Equal(0, c.RunView.Players.Count);
      Check.True(c.InterpolationAlpha >= 0f && c.InterpolationAlpha <= 1f);
      var events = new List<SimEvent>();
      Check.Equal(0, c.DrainEvents(events));
      c.SetLocalInput(new PlayerInput(Vector2.UnitX, Vector2.Zero, InputButtons.Attack));
      c.SendCommand(PlayerCommand.SetReady(true));
      _ = c.Stats;
      Check.Equal(OnlineState.Connecting, c.State);
      Check.True(c.StatusText.Length > 0);
    }
    Safe();
    // A bot driving a session that has nothing yet must not do anything either.
    var bot = new BotController(c, Content.Heroes.All[0].Id, 1);
    bot.Update();
    c.Update(Rig.Dt);
    rig.JoinAllConnected();
    Check.Equal(1, c.LocalPlayerId);
    Check.True(c.RunView.Player(1) != null, "own player in the run view");
    Check.True(c.RunView.Player(0) != null, "host in the run view");
    Check.Equal($"Connected to room {rig.Code}.", c.StatusText);
    Check.Equal(rig.Code, c.RoomCode);
    Check.True(!c.IsHost && rig.Host.IsHost);
  }

  /// <summary>Clients decode exactly the host's state for every tick they get, and hand out the host's events once each.</summary>
  private static void Convergence(double latencyMs, double jitterMs, double seconds)
  {
    using var rig = new Rig(11, latencyMs, jitterMs) { Verify = true };
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    rig.Run((int)(seconds / Rig.Dt));

    var rows = new List<string[]>();
    foreach (var check in rig.Checks)
    {
      var c = rig.Clients[check.Index];
      var (compared, bad, firstBad) = check.CompareEvents();
      rows.Add(new[]
      {
        "client " + check.Index, check.StatesChecked.ToString(), c.KeyframesReceived.ToString(), c.DeltasReceived.ToString(),
        check.Mismatches.ToString(), check.EventsReceived.ToString(), compared.ToString(), bad.ToString(), check.EventsEarly.ToString(),
        Scenes.Fmt(c.Timeline.TargetDelayTicks * 1000.0 / SimConst.TicksPerSecond, "0"), Scenes.Fmt(c.Stats.PingMs, "0"),
        Scenes.Fmt(100.0 * check.StarvedFrames / Math.Max(1, check.Frames), "0.00") + "%",
        check.FodderChecked == 0 ? "-" : $"{check.FodderNear} / {check.FodderFar}",
      });
      Check.Equal(0, check.Mismatches, check.FirstMismatch);
      check.AssertFodder();
      Check.Equal(0, bad, firstBad);
      Check.Equal(0, check.EventsEarly);
      Check.AtLeast(seconds * 30 / 4 * 0.8, check.StatesChecked);
      Check.AtLeast(1, check.EventsReceived);
      Check.Equal(0, c.EventsDropped);
    }
    Scenes.Table($"Convergence over {seconds} s at {latencyMs} ms +- {jitterMs} ms (room {rig.Host.RunView.RoomNumber}, host phase {rig.Host.Game.Phase})",
      new[] { "", "states checked", "keyframes", "deltas", "mismatches", "events", "ticks compared", "ticks differing", "early", "interp delay ms", "ping ms", "frames without next state", "fodder error near / far" }, rows);
  }
}
