using System;
using System.Collections.Generic;
using System.Diagnostics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// A whole run, 1 host and 3 clients, every seat a bot, at a given latency: it must end in
/// victory or defeat without a stuck room, every client's commands must take effect, and every
/// client must decode exactly the host's states and hand out its events once each.
/// </summary>
public static class FullRunTests
{
  /// <summary>Simulated minutes before giving up on a run.</summary>
  private const double MaxRunSeconds = 75 * 60;
  private const double MaxCombatRoomSeconds = 300;
  private const double MaxIdleRoomSeconds = 90;

  public static void Register(TestRunner t)
  {
    foreach (var (lat, jit) in new[] { (0.0, 0.0), (60.0, 15.0), (150.0, 30.0) })
      t.Add($"fullrun {lat:0}ms", () => Run(lat, jit));
  }

  private sealed class Seat
  {
    public readonly Dictionary<CommandType, int> Applied = new();
    public readonly Dictionary<CommandType, int> Effective = new();
    public int Casts;
    public int Rewards;
    public int Votes;
    public bool Voting;
  }

  private static void Run(double latencyMs, double jitterMs)
  {
    var clock = Stopwatch.StartNew();
    using var rig = new Rig(31, latencyMs, jitterMs) { Verify = true };
    for (int i = 0; i < 3; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    var game = rig.Host.Game;
    var seats = new Seat[SimConst.MaxPlayers];
    for (int i = 0; i < seats.Length; i++) seats[i] = new Seat();

    var pending = new List<(int Player, CommandType Type, ulong Before)>();
    rig.Host.OnRemoteCommand = (player, cmd) =>
    {
      var s = seats[player];
      s.Applied[cmd.Type] = s.Applied.GetValueOrDefault(cmd.Type) + 1;
      if (cmd.Type != CommandType.CastAbility) pending.Add((player, cmd.Type, Fingerprint(game, player)));
    };
    int doorsChosen = 0;
    int lastRoom = -1;
    double roomStart = 0;
    string stuck = "";
    rig.Host.BeforeTick += _ =>
    {
      // Effects of last tick's commands, casts and votes (TickEvents are still last tick's).
      foreach (var (player, type, before) in pending)
        if (Fingerprint(game, player) != before) seats[player].Effective[type] = seats[player].Effective.GetValueOrDefault(type) + 1;
      pending.Clear();
      foreach (var e in game.TickEvents)
      {
        if (e.Type == SimEventType.Cast)
        {
          for (int p = 0; p < seats.Length; p++)
            if (game.HeroOf(p) is { } h && h.Id == e.Source) seats[p].Casts++;
        }
        else if (e.Type == SimEventType.RewardChosen && (uint)e.Target < (uint)seats.Length) seats[e.Target].Rewards++;
        else if (e.Type == SimEventType.DoorChosen) doorsChosen++;
      }
      if (game.Phase == RunPhase.Cleared && game.RunView.Doors.Count > 0)
      {
        int mask = 0;
        foreach (var d in game.RunView.Doors) mask |= d.VoteMask;
        for (int p = 0; p < seats.Length; p++)
        {
          bool voting = (mask & (1 << p)) != 0;
          if (voting && !seats[p].Voting) seats[p].Votes++;
          seats[p].Voting = voting;
        }
      }
      int room = game.RunView.RoomNumber;
      if (room != lastRoom)
      {
        lastRoom = room;
        roomStart = rig.Time;
      }
      double inRoom = rig.Time - roomStart;
      if (stuck.Length == 0 && game.Phase == RunPhase.Combat && inRoom > MaxCombatRoomSeconds) stuck = $"room {room} still in combat after {inRoom:0} s";
      if (stuck.Length == 0 && game.Phase == RunPhase.Cleared && inRoom > MaxIdleRoomSeconds + MaxCombatRoomSeconds) stuck = $"room {room} not left after {inRoom:0} s";
    };

    Scenes.StartRun(rig, fights: true);
    bool ended = rig.RunUntil(() => game.Phase is RunPhase.Victory or RunPhase.Defeat || stuck.Length > 0, MaxRunSeconds);
    Check.True(stuck.Length == 0, stuck);
    Check.True(ended, $"run did not end in {MaxRunSeconds / 60:0} simulated minutes (room {game.RunView.RoomNumber}, phase {game.Phase})");
    // Let the clients display the end.
    rig.Run((int)(3 / Rig.Dt));

    var rows = new List<string[]>();
    for (int p = 0; p < SimConst.MaxPlayers; p++)
    {
      var s = seats[p];
      int ci = rig.Clients.FindIndex(c => c.LocalPlayerId == p);
      var c = ci >= 0 ? rig.Clients[ci] : null;
      var check = ci >= 0 ? rig.Checks[ci] : null;
      string Cmd(CommandType t) => $"{s.Effective.GetValueOrDefault(t)}/{s.Applied.GetValueOrDefault(t)}";
      var (_, bad, _) = check?.CompareEvents() ?? (0, 0, "");
      var pred = c?.Prediction;
      rows.Add(new[]
      {
        c == null ? $"host (player {p})" : $"client {ci} (player {p})",
        c == null ? "" : Cmd(CommandType.SelectHero) + ", " + Cmd(CommandType.SetReady),
        s.Casts.ToString(),
        c == null ? s.Rewards.ToString() : $"{s.Rewards} ({Cmd(CommandType.ChooseReward)})",
        c == null ? "" : $"{Cmd(CommandType.SocketGem)}, {Cmd(CommandType.CombineGems)}",
        c == null ? "" : Cmd(CommandType.BuyShopItem),
        s.Votes.ToString(),
        check == null ? "" : $"{check.StatesChecked} / {check.Mismatches}" + (check.FodderChecked > 0 ? $" (fodder near {check.FodderNear.Mean:0.0}/{check.FodderNear.Percentile(0.99):0}, far {check.FodderFar.Mean:0.0}/{check.FodderFar.Percentile(0.99):0})" : ""),
        check == null ? "" : $"{check.EventsReceived} / {bad}",
        pred == null || pred.ErrorCount == 0 ? "" : $"{pred.ErrorSum / pred.ErrorCount:0.00} / {pred.ErrorMax:0.0}",
        pred == null ? "" : pred.Snaps.ToString(),
        check == null ? "" : $"{100.0 * check.StarvedFrames / Math.Max(1, check.Frames):0.00}%",
      });
      if (c == null) continue;
      Check.Equal(OnlineState.Connected, c.State, $"client {ci}");
      Check.Equal(0, check!.Mismatches, check.FirstMismatch);
      check.AssertFodder();
      var (_, bad2, firstBad) = check.CompareEvents();
      Check.Equal(0, bad2, firstBad);
      Check.Equal(0, check.EventsEarly);
      Check.Equal(game.Phase, c.RunView.Phase, $"client {ci} shows the end of the run");
      Check.AtLeast(1, s.Effective.GetValueOrDefault(CommandType.SelectHero), "hero select took effect");
      Check.AtLeast(1, s.Effective.GetValueOrDefault(CommandType.SetReady), "ready took effect");
      Check.AtLeast(1, s.Casts, $"client {ci} cast abilities");
      if (s.Applied.GetValueOrDefault(CommandType.ChooseReward) > 0) Check.AtLeast(1, s.Rewards, $"client {ci} reward picks");
      if (s.Applied.GetValueOrDefault(CommandType.SocketGem) > 0) Check.AtLeast(1, s.Effective.GetValueOrDefault(CommandType.SocketGem), "socketing took effect");
      if (s.Applied.GetValueOrDefault(CommandType.BuyShopItem) > 0) Check.AtLeast(1, s.Effective.GetValueOrDefault(CommandType.BuyShopItem), "shop purchase took effect");
      if (doorsChosen > 0) Check.AtLeast(1, s.Votes, $"client {ci} voted for doors");
    }
    var hostRtt = new List<string>();
    foreach (var peer in rig.Host.Peers) hostRtt.Add($"{peer.RttMs:0}");
    Scenes.Table($"Full run at {latencyMs} ms +- {jitterMs} ms: {game.Phase} in room {game.RunView.RoomNumber} (act {game.RunView.Act}), {doorsChosen} doors chosen, {rig.Time / 60:0.0} simulated minutes in {clock.Elapsed.TotalSeconds:0} s; RTT seen by host {string.Join("/", hostRtt)} ms; relay limit hits host {rig.HostLimit.Violations}",
      new[] { "seat", "select, ready (took effect/sent)", "casts", "rewards (took effect/sent)", "socket, combine", "shop", "door votes", "states checked / mismatched", "events / ticks differing", "pred err mean / max", "snaps", "frames without next state" }, rows);
    Check.Equal(0, rig.HostLimit.Violations);
  }

  /// <summary>Changes whenever anything a menu command can change does.</summary>
  private static ulong Fingerprint(GameHost game, int player)
  {
    ulong h = 14695981039346656037UL;
    void Mix(long v) => h = (h ^ (ulong)v) * 1099511628211UL;
    var view = game.RunView.Player(player);
    var b = game.BuildOf(player);
    if (view == null || b == null) return 0;
    Mix(b.HeroId);
    Mix(view.Ready ? 1 : 0);
    Mix(view.Offers.Count);
    Mix(view.Shop.Count);
    Mix(b.Gold);
    Mix(b.Gems.Count);
    foreach (var g in b.Gems)
    {
      Mix(g.Uid);
      Mix(g.Level);
    }
    foreach (int s in b.Sockets) Mix(s);
    foreach (int s in b.SocketCounts) Mix(s);
    Mix(b.Relics.Count);
    Mix(b.Shards.Count);
    Mix(b.Legendaries.Count);
    return h;
  }
}
