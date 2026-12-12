using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>Binary round trips of everything that goes over the wire.</summary>
public static class SerializationTests
{
  public static void Register(TestRunner t)
  {
    t.Add("PlayerInput round trip", InputRoundTrip);
    t.Add("PlayerCommand round trip (every type)", CommandRoundTrip);
    t.Add("Snapshot round trip from live play", SnapshotRoundTrip);
    t.Add("RunView round trip with builds, offers and shop", RunViewRoundTrip);
    t.Add("SimEvent block round trip", EventRoundTrip);
    t.Add("LocalSession interpolation and event draining", SessionBasics);
  }

  private static void InputRoundTrip()
  {
    var input = new PlayerInput(new Vector2(0.6f, -0.8f), new Vector2(1234.25f, 777.5f), InputButtons.Attack | InputButtons.Ability3);
    var w = new ByteWriter();
    input.Write(w);
    Check.Equal(7, w.Length, "compact");
    var r = new ByteReader(w.WrittenSpan);
    var back = PlayerInput.Read(ref r);
    Check.True(r.Ok);
    Check.Near(0.6f, back.Move.X, 0.01f);
    Check.Near(-0.8f, back.Move.Y, 0.01f);
    Check.Equal(input.Aim, back.Aim);
    Check.Equal(input.Buttons, back.Buttons);
    var w2 = new ByteWriter();
    back.Write(w2);
    Check.True(w.WrittenSpan.SequenceEqual(w2.WrittenSpan), "stable");
  }

  private static void CommandRoundTrip()
  {
    var commands = new[]
    {
      PlayerCommand.SelectHero(1),
      PlayerCommand.SetReady(true),
      PlayerCommand.SetReady(false),
      PlayerCommand.CastAbility(3, new Vector2(1500.25f, 900.75f), 42),
      PlayerCommand.ChooseReward(17, -1),
      PlayerCommand.ChooseReward(5, 2),
      PlayerCommand.SocketGem(9, 4, 2),
      PlayerCommand.UnsocketGem(5, 1),
      PlayerCommand.CombineGems(3, 8),
      PlayerCommand.BuyShopItem(6),
      PlayerCommand.RerollShop(),
    };
    var w = new ByteWriter();
    foreach (var c in commands) c.Write(w);
    var r = new ByteReader(w.WrittenSpan);
    foreach (var c in commands)
    {
      Check.True(PlayerCommand.TryRead(ref r, out var back), c.Type.ToString());
      Check.Equal(c, back);
    }
    Check.Equal(0, r.Remaining);
  }

  private static LocalSession PlayFor(ulong seed, int players, int ticks, out List<BotController> bots)
  {
    var session = new LocalSession(seed, "A");
    var seats = new List<ISession> { session };
    for (int i = 1; i < players; i++) seats.Add(session.AddLocalPlayer($"P{i}"));
    var list = new List<BotController>();
    for (int i = 0; i < seats.Count; i++) list.Add(new BotController(seats[i], Content.Heroes.All[i % 2].Id, (ulong)i));
    session.BeforeTick += _ =>
    {
      foreach (var b in list) b.Update();
    };
    for (int i = 0; i < ticks; i++) session.Step();
    bots = list;
    return session;
  }

  private static void SnapshotRoundTrip()
  {
    var session = PlayFor(31, 4, 30 * 50, out var bots);
    int checkedSnapshots = 0;
    var w = new ByteWriter();
    var w2 = new ByteWriter();
    var back = new Snapshot();
    for (int i = 0; i < 30 * 20; i++)
    {
      session.Step();
      var snap = session.CurrentSnapshot;
      w.Reset();
      snap.Write(w);
      var r = new ByteReader(w.WrittenSpan);
      Check.True(Snapshot.Read(ref r, back));
      Check.Equal(0, r.Remaining);
      Check.Equal(snap.Tick, back.Tick);
      Check.Equal(snap.UnitCount, back.UnitCount);
      Check.Equal(snap.ProjectileCount, back.ProjectileCount);
      Check.Equal(snap.ZoneCount, back.ZoneCount);
      Check.Equal(snap.HeroCount, back.HeroCount);
      for (int u = 0; u < snap.UnitCount; u++)
      {
        Check.Equal(snap.Units[u].Id, back.Units[u].Id);
        Check.Equal(snap.Units[u].Statuses, back.Units[u].Statuses);
        Check.Near(0f, Vector2.Distance(snap.Units[u].Position, back.Units[u].Position), 0.2f);
        Check.Near(snap.Units[u].Hp, back.Units[u].Hp, 1f);
      }
      for (int z = 0; z < snap.ZoneCount; z++)
      {
        Check.Equal(snap.Zones[z].Shape, back.Zones[z].Shape);
        Check.Near(snap.Zones[z].TimeToTrigger, back.Zones[z].TimeToTrigger, SimConst.TickSeconds);
        Check.Equal(snap.Zones[z].Telegraph, back.Zones[z].Telegraph);
      }
      for (int h = 0; h < snap.HeroCount; h++)
        for (int s = 0; s < SimConst.AbilitySlots; s++)
          Check.Near(snap.Heroes[h].Cooldowns[s], back.Heroes[h].Cooldowns[s], SimConst.TickSeconds);
      // Quantized values must survive a second trip unchanged.
      w2.Reset();
      back.Write(w2);
      Check.True(w.WrittenSpan.SequenceEqual(w2.WrittenSpan), $"stable bytes at tick {snap.Tick}");
      checkedSnapshots++;
    }
    Check.True(checkedSnapshots > 0);
    GC.KeepAlive(bots);
  }

  private static void RunViewRoundTrip()
  {
    var session = PlayFor(32, 2, 30 * 120, out _);
    var view = session.RunView;
    var build = session.Host.BuildOf(0)!;
    build.AddGem(SupportGems.Echoing.Id, 2);
    build.Shards.Add(new Shard { Kind = ShardKind.Stat, Stat = StatId.CritChance, Mod = ModKind.Flat, Amount = 0.04f });
    session.Step();
    view = session.RunView;
    var w = new ByteWriter();
    view.Write(w);
    var r = new ByteReader(w.WrittenSpan);
    var back = RunView.Read(ref r);
    Check.True(back != null);
    Check.Equal(0, r.Remaining);
    Check.Equal(view.Version, back!.Version);
    Check.Equal(view.Phase, back.Phase);
    Check.Equal(view.Doors.Count, back.Doors.Count);
    Check.Equal(view.Players.Count, back.Players.Count);
    for (int i = 0; i < view.Players.Count; i++)
    {
      var a = view.Players[i];
      var b = back.Players[i];
      Check.Equal(a.Name, b.Name);
      Check.Equal(a.Build.Gems.Count, b.Build.Gems.Count);
      Check.Equal(a.Build.Shards.Count, b.Build.Shards.Count);
      Check.Equal(a.Build.Gold, b.Build.Gold);
      Check.Equal(a.Offers.Count, b.Offers.Count);
      Check.Equal(a.Shop.Count, b.Shop.Count);
    }
    var w2 = new ByteWriter();
    back.Write(w2);
    Check.True(w.WrittenSpan.SequenceEqual(w2.WrittenSpan), "stable bytes");
  }

  private static void EventRoundTrip()
  {
    var session = PlayFor(33, 1, 30 * 30, out _);
    var all = new List<SimEvent>();
    for (int i = 0; i < 300; i++)
    {
      session.Step();
      var events = session.Host.TickEvents;
      var w = new ByteWriter();
      SimEvent.WriteBlock(w, session.Host.TickNumber, events);
      var r = new ByteReader(w.WrittenSpan);
      var back = new List<SimEvent>();
      Check.True(SimEvent.ReadBlock(ref r, back));
      Check.Equal(events.Count, back.Count);
      for (int k = 0; k < events.Count; k++)
      {
        Check.Equal(events[k].Type, back[k].Type);
        Check.Equal(events[k].Target, back[k].Target);
        Check.Equal(events[k].Tick, back[k].Tick);
        Check.Near(events[k].Amount, back[k].Amount, 1f);
      }
      all.AddRange(events);
    }
    Check.True(all.Exists(e => e.Type == SimEventType.Damage), "damage events happen");
  }

  private static void SessionBasics()
  {
    var session = new LocalSession(40, "A");
    var other = session.AddLocalPlayer("B", collectEvents: true);
    Check.Equal(0, session.LocalPlayerId);
    Check.Equal(1, other.LocalPlayerId);
    session.SendCommand(PlayerCommand.SelectHero(0));
    session.SendCommand(PlayerCommand.SetReady(true));
    other.SendCommand(PlayerCommand.SelectHero(1));
    other.SendCommand(PlayerCommand.SetReady(true));
    session.Update(SimConst.TickSeconds * 2.5f);
    Check.Equal(2, session.CurrentSnapshot.Tick);
    Check.Equal(1, session.PreviousSnapshot.Tick);
    Check.Near(0.5f, session.InterpolationAlpha, 0.01f);
    Check.Equal(RunPhase.Cleared, session.RunView.Phase);
    var events = new List<SimEvent>();
    Check.True(session.DrainEvents(events) > 0);
    Check.Equal(0, session.DrainEvents(new List<SimEvent>()), "drained");
    Check.True(other.DrainEvents(events) > 0, "local seat collects its own copy");
    session.Update(10f);
    Check.True(session.CurrentSnapshot.Tick <= 2 + LocalSession.MaxTicksPerUpdate, "a long hitch does not spiral");
    session.Update(float.NaN);
    session.Update(-1f);
  }
}
