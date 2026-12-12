using System;
using System.Collections.Generic;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>The delta codec and fragmenter against real snapshots.</summary>
public static class CodecTests
{
  public static void Register(TestRunner t)
  {
    t.Add("codec delta round trip, 4 bots playing", () => RoundTrip(stress: false));
    t.Add("codec delta round trip, stress scene", () => RoundTrip(stress: true));
    t.Add("codec fragmenter", Fragments);
  }

  /// <summary>
  /// Every tick: the official bytes parse into wire records that write back the same bytes, and
  /// a delta against a state 1 to 4 ticks older decodes to the same bytes again.
  /// </summary>
  private static void RoundTrip(bool stress)
  {
    var local = new LocalSession(stress ? 9UL : 3UL, "P0");
    var seats = new List<ISession> { local };
    for (int i = 1; i < 4; i++) seats.Add(local.AddLocalPlayer("P" + i));
    var bots = new List<BotController>();
    for (int i = 0; i < seats.Count; i++)
    {
      var bot = new BotController(seats[i], Content.Heroes.All[Scenes.HeroIndex(i)].Id, 50 + (ulong)i);
      bot.Fights = !stress;
      bots.Add(bot);
    }
    var game = local.Host;
    var rng = new Rng(5);
    bool spawned = false;
    local.BeforeTick += _ =>
    {
      foreach (var b in bots) b.Update();
      if (!stress || game.Phase == RunPhase.Lobby) return;
      if (!spawned)
      {
        spawned = true;
        Scenes.MakeInvulnerable(game);
        Scenes.SpawnStressEnemies(game, 300);
      }
      Scenes.FeedProjectiles(game, 300, rng);
      var center = game.World.Room.Center;
      for (int p = 0; p < 4; p++) game.SetInput(p, Scenes.StressInput(game.TickNumber / 30.0, p, center));
    };

    var snap = new Snapshot();
    var official = new ByteWriter(16384);
    var rewritten = new ByteWriter(16384);
    var delta = new ByteWriter(16384);
    var history = new WireSnapshot[5];
    for (int i = 0; i < history.Length; i++) history[i] = new WireSnapshot();
    var decoded = new WireSnapshot();
    int ticks = stress ? 900 : 4500, checkedDeltas = 0;
    long fullBytes = 0, deltaBytes = 0;
    int maxFull = 0;
    for (int t = 0; t < ticks; t++)
    {
      local.Update(SimConst.TickSeconds);
      game.WriteSnapshot(snap);
      official.Reset();
      snap.Write(official);
      var cur = history[t % history.Length];
      Check.True(cur.Parse(official.WrittenSpan), $"tick {game.TickNumber}: parse failed");
      rewritten.Reset();
      cur.Write(rewritten);
      Check.True(rewritten.WrittenSpan.SequenceEqual(official.WrittenSpan), $"tick {game.TickNumber}: parse/write changed the bytes");
      int back = 1 + t % 4;
      if (t >= back)
      {
        var baseline = history[(t - back) % history.Length];
        delta.Reset();
        SnapshotDelta.Encode(cur, baseline, delta);
        var r = new ByteReader(delta.WrittenSpan);
        Check.True(SnapshotDelta.Decode(ref r, baseline, decoded) && r.AtEnd, $"tick {game.TickNumber}: delta did not decode");
        rewritten.Reset();
        decoded.Write(rewritten);
        if (!rewritten.WrittenSpan.SequenceEqual(official.WrittenSpan))
          throw new AssertFailed($"tick {game.TickNumber}: delta decodes to different bytes ({rewritten.Length} vs {official.Length})");
        // Velocities for the next prediction come from the decoder; the encoder's own copy must agree.
        cur.CopyFrom(decoded);
        checkedDeltas++;
        fullBytes += official.Length;
        deltaBytes += delta.Length;
        maxFull = Math.Max(maxFull, official.Length);
      }
    }
    Check.AtLeast(ticks - 10, checkedDeltas);
    Console.WriteLine($"  {checkedDeltas} deltas checked; mean full snapshot {fullBytes / (double)checkedDeltas:0} B (max {maxFull}), mean delta {deltaBytes / (double)checkedDeltas:0} B ({100.0 * deltaBytes / fullBytes:0.0} %); final room {game.RunView.RoomNumber}, units {snap.UnitCount}, projectiles {snap.ProjectileCount}");
  }

  private static void Fragments()
  {
    var rng = new Random(3);
    foreach (int size in new[] { 1, 100, Protocol.MaxSingleMessage, Protocol.MaxSingleMessage + 1, 200_000 })
    {
      var msg = new byte[size];
      rng.NextBytes(msg);
      msg[0] = 18; // anything but the fragment type
      var sender = new Fragmenter();
      var receiver = new Fragmenter();
      int parts = Fragmenter.PartCount(size);
      Check.Equal((size + Protocol.MaxSingleMessage - 1) / Protocol.MaxSingleMessage, parts, $"size {size}", "parts");
      byte[]? whole = null;
      int wire = 0;
      for (int i = 0; i < parts; i++)
      {
        var part = sender.Part(msg, i);
        Check.AtMost(65536, part.Length);
        wire += part.Length + 2;
        int got = receiver.Accept(part, out var span);
        if (i < parts - 1) Check.Equal(0, got, $"part {i}/{parts}");
        else
        {
          Check.Equal(1, got);
          whole = span.ToArray();
        }
      }
      Check.Equal(Fragmenter.WireBytes(size), wire, $"size {size}");
      Check.True(whole != null && whole.AsSpan().SequenceEqual(msg), $"size {size} did not reassemble");
    }
    // A whole message in the middle of a fragmented one is malformed.
    var bad = new Fragmenter();
    Check.Equal(0, bad.Accept(new byte[] { (byte)MsgType.Fragment, 0, 2, 3 }, out _));
    Check.Equal(-1, bad.Accept(new byte[] { (byte)MsgType.State, 0 }, out _));
  }
}
