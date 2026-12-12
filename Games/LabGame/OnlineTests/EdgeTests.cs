using System;
using System.Collections.Generic;
using LabGame.Net;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>Joining wrong, joining late, too many players, people leaving, frozen and stalled sides.</summary>
public static class EdgeTests
{
  public static void Register(TestRunner t)
  {
    t.Add("edge wrong room code", WrongCode);
    t.Add("edge join after the run started", JoinAfterStart);
    t.Add("edge fifth player (relay room full)", FifthPlayerRelay);
    t.Add("edge fifth player (host full)", FifthPlayerHost);
    t.Add("edge client leaves mid-combat", ClientLeaves);
    t.Add("edge host leaves", HostLeaves);
    t.Add("edge host freezes and times out", HostFreezes);
    t.Add("edge host freezes briefly and recovers", HostHiccup);
    t.Add("edge client stalls 3 s and catches up", ClientStalls);
  }

  private static void WrongCode()
  {
    using var rig = new Rig(1);
    var c = rig.Join("Lost", code: "ZZZZ");
    rig.RunUntil(() => c.State == OnlineState.Disconnected, 5);
    Check.Equal(OnlineState.Disconnected, c.State);
    Check.Equal("There is no game with the code ZZZZ.", c.StatusText);
    Check.Equal(-1, c.LocalPlayerId);
    Check.Equal(0, c.CurrentSnapshot.UnitCount);
    // Further updates are harmless.
    rig.Run(10);
    Check.Equal(0, rig.Host.Peers.Count);
  }

  private static void JoinAfterStart()
  {
    using var rig = new Rig(2);
    rig.Join("Early");
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: false);
    var late = rig.Join("Late");
    rig.RunUntil(() => late.State == OnlineState.Disconnected, 10);
    Check.Equal(OnlineState.Disconnected, late.State);
    Check.Equal("The run has already started.", late.StatusText);
    // The host drops the rejected connection; the game still has two players.
    rig.Run((int)(4 / Rig.Dt));
    Check.Equal(1, rig.Host.Peers.Count);
    Check.Equal(OnlineState.Connected, rig.Clients[0].State);
  }

  private static void FifthPlayerRelay()
  {
    using var rig = new Rig(3);
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    var fifth = rig.Join("Fifth");
    rig.RunUntil(() => fifth.State == OnlineState.Disconnected, 5);
    Check.Equal(OnlineState.Disconnected, fifth.State);
    Check.Equal("That game is full.", fifth.StatusText);
    foreach (var c in rig.Clients.GetRange(0, 3)) Check.Equal(OnlineState.Connected, c.State);
  }

  /// <summary>A relay that lets more peers in than the game has seats: the host itself refuses.</summary>
  private static void FifthPlayerHost()
  {
    var relay = new LoopbackRelay(maxPeersPerRoom: 6);
    var host = OnlineSessions.Host(relay, "Host", 4);
    host.Update(Rig.Dt);
    var clients = new List<IOnlineSession>();
    for (int i = 0; i < 4; i++) clients.Add(OnlineSessions.Join(relay, host.RoomCode!, "C" + i));
    for (int f = 0; f < 120; f++)
    {
      host.Update(Rig.Dt);
      foreach (var c in clients) c.Update(Rig.Dt);
    }
    int connected = 0, refused = 0;
    foreach (var c in clients)
    {
      if (c.State == OnlineState.Connected) connected++;
      else if (c.State == OnlineState.Disconnected && c.StatusText == "The game is full.") refused++;
    }
    Check.Equal(3, connected);
    Check.Equal(1, refused);
    foreach (var c in clients) c.Dispose();
    host.Dispose();
  }

  private static void ClientLeaves()
  {
    using var rig = new Rig(5, 40, 10);
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    bool combat = rig.RunUntil(() => rig.Host.Game.Phase == RunPhase.Combat && rig.Host.Game.World.Units.Count > 8, 120);
    Check.True(combat, "reached a fight");
    rig.Run(60);
    int leaving = rig.Clients[1].LocalPlayerId;
    rig.Clients[1].Dispose();
    rig.ClientBots[1] = null;
    rig.Frozen.Add(1);
    rig.Run(30);
    Check.True(rig.Host.Game.RunView.Player(leaving) is null or { Connected: false }, "host dropped the player");
    Check.Equal(2, rig.Host.Peers.Count);
    // The others keep playing and see the player gone.
    rig.Run((int)(10 / Rig.Dt));
    foreach (int i in new[] { 0, 2 })
    {
      var c = rig.Clients[i];
      Check.Equal(OnlineState.Connected, c.State);
      Check.True(c.RunView.Player(leaving) is null or { Connected: false }, $"client {i} sees the player gone");
    }
    Check.Equal(OnlineState.Disconnected, rig.Clients[1].State);
    Check.Equal("You left the game.", rig.Clients[1].StatusText);
  }

  private static void HostLeaves()
  {
    using var rig = new Rig(6, 30, 5);
    for (int i = 0; i < 2; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    rig.Host.Dispose();
    rig.HostFrozen = true;
    rig.RunUntil(() => rig.Clients.TrueForAll(c => c.State == OnlineState.Disconnected), 5);
    foreach (var c in rig.Clients)
    {
      Check.Equal(OnlineState.Disconnected, c.State);
      Check.Equal("The host left the game.", c.StatusText);
    }
    Check.Equal("You closed the room.", rig.Host.StatusText);
  }

  /// <summary>The host stops sending (its tab is frozen) but the connection stays open.</summary>
  private static void HostFreezes()
  {
    var options = new OnlineOptions { StallSeconds = 1.5f, HostTimeoutSeconds = 6f };
    using var rig = new Rig(7, 50, 10);
    var c = rig.Join("C", options);
    rig.JoinAllConnected();
    rig.Run(60);
    rig.HostFrozen = true;
    double frozeAt = rig.Time;
    rig.RunUntil(() => c.Stalled, 5);
    Check.True(c.Stalled, "stalled");
    double stalledAfter = rig.Time - frozeAt;
    Check.True(stalledAfter > 1.4 && stalledAfter < 1.9, $"stalled after {stalledAfter:0.00} s");
    Check.Equal(OnlineState.Connected, c.State);
    Check.True(c.StatusText.StartsWith("Waiting for the host", StringComparison.Ordinal), c.StatusText);
    rig.RunUntil(() => c.State == OnlineState.Disconnected, 10);
    double gone = rig.Time - frozeAt;
    Check.Equal(OnlineState.Disconnected, c.State);
    Check.Equal("The host stopped responding.", c.StatusText);
    Check.True(gone > 5.9 && gone < 6.5, $"disconnected after {gone:0.00} s");
    Console.WriteLine($"  stalled after {stalledAfter:0.00} s, disconnected after {gone:0.00} s");
  }

  private static void HostHiccup()
  {
    using var rig = new Rig(8, 50, 10) { Verify = true };
    var c = rig.Join("C");
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    rig.Run(120);
    rig.HostFrozen = true;
    rig.Run((int)(2.5 / Rig.Dt));
    Check.True(c.Stalled);
    rig.HostFrozen = false;
    // The host only gets one long frame (its tab woke up).
    double resumed = rig.Time;
    bool smooth = rig.RunUntil(() => !c.Stalled && c.Timeline.NewestTick - c.Timeline.RenderTick > 0.5, 6);
    Check.True(smooth, $"interpolating again (newest {c.Timeline.NewestTick}, render {c.Timeline.RenderTick:0.0})");
    double recovered = rig.Time - resumed;
    rig.Run(120);
    Check.Equal(OnlineState.Connected, c.State);
    Check.Equal(0, rig.Checks[0].Mismatches, rig.Checks[0].FirstMismatch);
    rig.Checks[0].AssertFodder();
    var (_, bad, first) = rig.Checks[0].CompareEvents();
    Check.Equal(0, bad, first);
    Check.AtMost(2.0, recovered);
    Console.WriteLine($"  interpolating again {recovered:0.00} s after the host resumed; delay now {c.Stats.InterpolationDelayMs:0} ms");
  }

  /// <summary>A client's tab freezes for 3 s: one long frame, then it must be back to normal quickly, with nothing lost or doubled.</summary>
  private static void ClientStalls()
  {
    using var rig = new Rig(9, 60, 15) { Verify = true };
    for (int i = 0; i < 2; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true);
    rig.Run((int)(10 / Rig.Dt));
    var c = rig.Clients[0];
    var peer = rig.Host.Peers[0];
    int skippedBefore = peer.Inputs.Skipped;
    rig.FrameWithStall(0, 3f);
    double after = rig.Time;
    bool back = rig.RunUntil(() => c.Timeline.NewestTick - c.Timeline.RenderTick > 0.5
      && c.Timeline.NewestTick - c.Timeline.RenderTick < c.Timeline.TargetDelayTicks + 3, 5);
    double recovered = rig.Time - after;
    Check.True(back, "render clock back to normal");
    int maxDepth = 0;
    for (int f = 0; f < 300; f++)
    {
      rig.Frame();
      maxDepth = Math.Max(maxDepth, peer.Inputs.Depth);
    }
    Check.Equal(OnlineState.Connected, c.State);
    Check.True(!c.Stalled);
    Check.AtMost(6, maxDepth, "host input buffer stays shallow after the stall");
    Check.AtMost(1.0, recovered);
    var check = rig.Checks[0];
    Check.Equal(0, check.Mismatches, check.FirstMismatch);
    check.AssertFodder();
    var (_, bad, first) = check.CompareEvents();
    Check.Equal(0, bad, first);
    Check.Equal(0, check.EventsEarly);
    Check.AtMost(45, c.Stats.MessagesOutPerSecond, "no message spiral");
    Console.WriteLine($"  back to normal {recovered:0.00} s after the stall; late events {check.EventsLate}; host input buffer depth max {maxDepth}, inputs skipped {peer.Inputs.Skipped - skippedBefore}, starves {peer.Inputs.Starves}");
  }
}
