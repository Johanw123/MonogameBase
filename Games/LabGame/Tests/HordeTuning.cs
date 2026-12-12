using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>
/// Horde tuning tables (enemies/encounters owner's tool).
/// <list type="bullet">
/// <item><c>hordes --curve</c>: the curve itself, per act, room and party size (no simulation).</item>
/// <item><c>hordes --runs [--seeds 1-4] [--players 1,4] [--acts 3]</c>: full bot runs; per act and room
/// position: horde size, peak alive, kills/s, room time, hero deaths, clears; then run outcomes.</item>
/// <item><c>hordes --underbuilt [--players 1,4] [--seeds 1-2]</c>: a fresh (no gems, no relics) party dropped
/// into later rooms: how fast the crowd builds up and kills it.</item>
/// </list>
/// Bots are provisional (the hero agent is teaching them crowds); treat deaths and clears as a floor.
/// </summary>
public static class HordeTuning
{
  public static int Run(string[] args)
  {
    var seeds = new List<ulong>();
    var players = new List<int> { 1, 4 };
    int acts = SimConst.Acts;
    string mode = "curve";
    string hero = "mixed";
    for (int i = 0; i < args.Length; i++)
    {
      string? next = i + 1 < args.Length ? args[i + 1] : null;
      switch (args[i])
      {
        case "--curve": mode = "curve"; break;
        case "--runs": mode = "runs"; break;
        case "--underbuilt": mode = "under"; break;
        case "--seeds" when next != null:
          foreach (var part in next.Split(','))
          {
            int dash = part.IndexOf('-');
            ulong from = ulong.Parse(dash > 0 ? part[..dash] : part, CultureInfo.InvariantCulture);
            ulong to = dash > 0 ? ulong.Parse(part[(dash + 1)..], CultureInfo.InvariantCulture) : from;
            for (ulong s = from; s <= to; s++) seeds.Add(s);
          }
          i++;
          break;
        case "--players" when next != null:
          players = next.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList();
          i++;
          break;
        case "--acts" when next != null:
          acts = int.Parse(next, CultureInfo.InvariantCulture);
          i++;
          break;
        case "--hero" when next != null:
          hero = next;
          i++;
          break;
      }
    }
    if (seeds.Count == 0) seeds.AddRange(new ulong[] { 1, 2 });
    return mode switch
    {
      "runs" => Runs(seeds, players, acts, hero),
      "under" => Underbuilt(seeds, players),
      _ => Curve(),
    };
  }

  // ---- the curve ----

  private static int Curve()
  {
    var w = new World(1);
    w.LoadRoom(RoomLayouts.Ashfield);
    Console.WriteLine($"{"act",3} {"room",4} {"players",7} {"total",6} {"alive cap",9} {"stream s",8}   (ordinary crowd of the act: ashtide / boghorde / legion)");
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      var e = Content.Encounters.Require(act == 1 ? "ashtide" : act == 2 ? "boghorde" : "legion");
      foreach (int n in new[] { 1, 4 })
        for (int room = 1; room <= SimConst.CombatRoomsPerAct; room++)
        {
          w.Director.Begin(e, act, n, room);
          var h = e.Horde!;
          float rate = h.PeakRate * h.RateMultFor(n) * EnemyScaling.HordePaceDepth(act, room);
          float seconds = h.Delay + h.RampSeconds * 0.5f + w.Director.HordeTotal / rate;
          Console.WriteLine($"{act,3} {room,4} {n,7} {w.Director.HordeTotal,6} {w.Director.HordeMaxAlive,9} {seconds,8:0}");
        }
      Console.WriteLine($"    act {act} ceiling {EnemyScaling.HordeAliveCeiling(act)}");
    }
    Console.WriteLine();
    Console.WriteLine("Door-pool hordes, room 1, one hero (total / alive cap):");
    foreach (var e in Content.Encounters.All.Where(x => x.InDoorPools && x.Horde != null && x.Kind == RoomKind.Combat).OrderBy(x => x.MinAct))
    {
      w.Director.Begin(e, e.MinAct, 1, 1);
      string specials = string.Join(", ", e.Horde!.Specials.Select(s => $"{s.Count}x {s.Enemy.Key}@{s.At:0.00}"));
      Console.WriteLine($"  act {e.MinAct} {e.Key,-15} {w.Director.HordeTotal,5} / {w.Director.HordeMaxAlive,-4} {e.Horde.Entry,-13} {(e.Horde.PulseSeconds > 0 ? $"pulse {e.Horde.PulseSeconds:0}s" : ""),-9} {specials}");
    }
    return 0;
  }

  // ---- full bot runs ----

  private sealed class RoomSample
  {
    public int Act, Room, Players, Total, Peak, Kills, Deaths;
    public float Seconds;
    public bool Cleared;
    public string Key = "";
    public double Wall;
  }

  private static int Runs(List<ulong> seeds, List<int> parties, int acts, string heroChoice)
  {
    var samples = new List<RoomSample>();
    var outcomes = new List<string>();
    foreach (int n in parties)
    foreach (ulong seed in seeds)
    {
      var watch = Stopwatch.StartNew();
      var session = new LocalSession(seed, "Bot 1");
      var seats = new List<ISession> { session };
      for (int i = 1; i < n; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
      var bots = new List<BotController>();
      var names = new List<string>();
      for (int i = 0; i < n; i++)
      {
        string key = Content.Heroes.Find(heroChoice) != null ? heroChoice : Content.Heroes.All[(int)((seed + (ulong)i) % (ulong)Content.Heroes.Count)].Key;
        names.Add(key);
        bots.Add(new BotController(seats[i], Content.Heroes.Require(key).Id, seed * 31 + (ulong)i));
      }
      session.BeforeTick += _ =>
      {
        foreach (var b in bots) b.Update();
      };
      var host = session.Host;
      var events = new List<SimEvent>(1024);
      RoomSample? cur = null;
      int sampledRoom = -1, lastRoom = -1, phaseTicks = 0;
      var lastPhase = RunPhase.Lobby;
      string failure = "";
      var roomWatch = Stopwatch.StartNew();
      var byNumber = new Dictionary<int, RoomSample>();
      // Boss fights: bodies on the field 20 s in and at the most, by act.
      var bossAt20 = new Dictionary<int, int>();
      var bossPeak = new Dictionary<int, int>();
      while (host.Phase is not (RunPhase.Victory or RunPhase.Defeat) && host.Act <= acts)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
        if (host.RoomNumber != lastRoom || host.Phase != lastPhase)
        {
          lastRoom = host.RoomNumber;
          lastPhase = host.Phase;
          phaseTicks = 0;
        }
        phaseTicks++;
        if (host.Phase == RunPhase.Combat && host.RoomKind == RoomKind.Combat && host.RoomNumber != sampledRoom)
        {
          sampledRoom = host.RoomNumber;
          cur = new RoomSample { Act = host.Act, Room = host.RoomInAct, Players = n, Key = host.Encounter?.Key ?? "?" };
          byNumber[host.RoomNumber] = cur;
          samples.Add(cur);
          roomWatch.Restart();
        }
        if (cur != null && host.Phase == RunPhase.Combat && host.RoomKind == RoomKind.Combat)
        {
          cur.Peak = Math.Max(cur.Peak, host.World.FodderCount);
          cur.Total = Math.Max(cur.Total, host.World.Director.HordeSpawned);
          cur.Kills = host.World.Director.HordeKilled;
          cur.Wall = roomWatch.Elapsed.TotalSeconds;
        }
        if (host.Phase == RunPhase.Combat && host.RoomKind == RoomKind.Boss)
        {
          bossPeak[host.Act] = Math.Max(bossPeak.GetValueOrDefault(host.Act), host.World.FodderCount);
          if (phaseTicks == 30 * 20) bossAt20[host.Act] = host.World.FodderCount;
        }
        if (host.Phase == RunPhase.Combat && phaseTicks > 30 * 300)
        {
          var left = new Dictionary<string, int>();
          var units = host.World.Units;
          for (int i = 0; i < units.Count; i++)
            if (units[i] is { Team: Team.Enemies, Active: true, Dead: false } u)
              left[u.EnemyDef?.Key ?? "?"] = left.GetValueOrDefault(u.EnemyDef?.Key ?? "?") + 1;
          failure = $"stuck in {host.Encounter?.Key} ({host.World.AliveEnemyCount(true)} left: {string.Join(", ", left.Select(kv => $"{kv.Value} {kv.Key}"))}; horde {host.World.Director.HordeSpawned}/{host.World.Director.HordeTotal})";
          break;
        }
        if (host.Phase != RunPhase.Combat && phaseTicks > 30 * 90)
        {
          failure = $"stuck out of combat ({host.Phase})";
          break;
        }
      }
      foreach (var rec in host.Stats.Rooms)
        if (byNumber.TryGetValue(rec.RoomNumber, out var s))
        {
          s.Cleared = rec.Cleared;
          s.Deaths = rec.Deaths;
          s.Seconds = rec.EndTick < 0 ? (host.TickNumber - rec.StartTick) * SimConst.TickSeconds : rec.Seconds;
        }
      string reached = $"{host.Act}-{(host.RoomKind == RoomKind.Boss ? "boss" : host.RoomInAct.ToString(CultureInfo.InvariantCulture))}";
      outcomes.Add($"  {n}p seed {seed} [{string.Join(",", names)}]: {host.Phase} at {reached}, deaths {host.Stats.Rooms.Sum(r => r.Deaths)}, {host.TickNumber / 30f / 60f:0.0} game min, {watch.Elapsed.TotalSeconds:0} s wall {failure}");
      Console.WriteLine(outcomes[^1]);
      foreach (var r in host.Stats.Rooms.Where(r => r.Kind == RoomKind.Boss))
        Console.WriteLine($"     boss act {r.Act}: {(r.Cleared ? "cleared" : "lost")} in {r.Seconds:0} s, deaths {r.Deaths}, bodies {bossAt20.GetValueOrDefault(r.Act)} at 20 s, peak {bossPeak.GetValueOrDefault(r.Act)}");
    }

    Console.WriteLine();
    Console.WriteLine($"{"players",7} {"act",3} {"room",4} {"n",3} {"spawned",8} {"peak alive",10} {"kills/s",7} {"room s",6} {"deaths",6} {"cleared",7} {"wall s",6}");
    foreach (var g in samples.GroupBy(s => (s.Players, s.Act, s.Room)).OrderBy(g => g.Key.Players).ThenBy(g => g.Key.Act).ThenBy(g => g.Key.Room))
    {
      var list = g.ToList();
      Console.WriteLine($"{g.Key.Players,7} {g.Key.Act,3} {g.Key.Room,4} {list.Count,3} {list.Average(s => s.Total),8:0} {list.Average(s => s.Peak),10:0} {list.Average(s => s.Kills / Math.Max(1f, s.Seconds)),7:0.0} {list.Average(s => s.Seconds),6:0} {list.Average(s => s.Deaths),6:0.00} {list.Count(s => s.Cleared),3}/{list.Count,-3} {list.Average(s => s.Wall),6:0.0}");
    }
    Console.WriteLine();
    Console.WriteLine("Rooms:");
    foreach (var s in samples)
      Console.WriteLine($"  {s.Players}p {s.Act}-{s.Room} {s.Key,-15} spawned {s.Total,5} peak {s.Peak,5} kills {s.Kills,5} in {s.Seconds,4:0} s, deaths {s.Deaths}{(s.Cleared ? "" : " LOST")}");
    return 0;
  }

  // ---- under-built party ----

  private static int Underbuilt(List<ulong> seeds, List<int> parties)
  {
    Console.WriteLine("Idle party (no input, typical-room crowd): seconds until the first hero goes down and until all are down.");
    Console.WriteLine($"{"players",7} {"act-room",8} {"encounter",-12} {"first down s",12} {"all down s",10} {"fodder at first",15} {"first bite->down s",18} {"most biting",11}");
    foreach (int n in parties)
    foreach (var (act, room, key) in new[] { (1, 1, "ashtide"), (1, 4, "ashtide"), (2, 1, "boghorde"), (2, 4, "boghorde"), (3, 1, "legion"), (3, 4, "legion") })
    {
      var session = new LocalSession(1, new DirectStart { EncounterKey = key, Act = act, RoomInAct = room, Players = n }, "Idle 1");
      var seats = new List<ISession> { session };
      for (int i = 1; i < n; i++) seats.Add(session.AddLocalPlayer($"Idle {i + 1}"));
      for (int i = 0; i < n; i++)
      {
        seats[i].SendCommand(PlayerCommand.SelectHero(Content.Heroes.All[i % Content.Heroes.Count].Id));
        seats[i].SendCommand(PlayerCommand.SetReady(true));
      }
      var host = session.Host;
      var events = new List<SimEvent>(1024);
      for (int t = 0; t < 30 * 10 && host.Phase != RunPhase.Combat; t++)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
      }
      int start = host.TickNumber, downs = 0, atFirst = -1;
      float first = -1f, all = -1f, surroundedAt = -1f, surroundToDown = -1f;
      int maxCrowd = 0;
      var downed = new HashSet<int>();
      while (host.Phase == RunPhase.Combat && host.TickNumber - start < 30 * 120 && all < 0f)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
        var h0 = host.HeroOf(0);
        if (h0 is { Dead: false, Hero: { } hh }) maxCrowd = Math.Max(maxCrowd, hh.CrowdCount);
        if (surroundedAt < 0f && h0 is { Dead: false } && h0.Hp < h0.MaxHp - 1f) surroundedAt = (host.TickNumber - start) * SimConst.TickSeconds;
        foreach (var e in events)
          if (e.Type == SimEventType.HeroDowned && downed.Add(e.Target))
          {
            if (h0 != null && e.Target == h0.Id && surroundedAt >= 0f) surroundToDown = (host.TickNumber - start) * SimConst.TickSeconds - surroundedAt;
            downs++;
            if (first < 0f)
            {
              first = (host.TickNumber - start) * SimConst.TickSeconds;
              atFirst = host.World.FodderCount;
            }
            if (downs >= n) all = (host.TickNumber - start) * SimConst.TickSeconds;
          }
      }
      Console.WriteLine($"{n,7} {act + "-" + room,8} {key,-12} {first,12:0} {all,10:0} {atFirst,15} {surroundToDown,18:0.0} {maxCrowd,11}");
    }
    Console.WriteLine();
    Console.WriteLine("A fresh party (no gems, relics or levels) dropped into later rooms (bots provisional).");
    Console.WriteLine($"{"players",7} {"act-room",8} {"encounter",-12} {"first death s",13} {"defeat s",8} {"deaths",6} {"peak alive",10} {"kills",6} {"alive at 1st death",18} {"room s",6}");
    var cases = new[] { (2, 1, "boghorde"), (2, 3, "boghorde"), (3, 1, "legion"), (3, 3, "legion") };
    foreach (int n in parties)
    foreach (var (act, room, key) in cases)
    foreach (ulong seed in seeds)
    {
      var direct = new DirectStart { EncounterKey = key, Act = act, RoomInAct = room, Players = n };
      var session = new LocalSession(seed, direct, "Bot 1");
      var seats = new List<ISession> { session };
      for (int i = 1; i < n; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
      var bots = new List<BotController>();
      for (int i = 0; i < n; i++)
      {
        var heroDef = Content.Heroes.All[(int)((seed + (ulong)i) % (ulong)Content.Heroes.Count)];
        var build = session.Host.BuildOf(seats[i].LocalPlayerId)!;
        build.HeroId = heroDef.Id;
        bots.Add(new BotController(seats[i], heroDef.Id, seed * 31 + (ulong)i));
      }
      session.BeforeTick += _ =>
      {
        foreach (var b in bots) b.Update();
      };
      var host = session.Host;
      var events = new List<SimEvent>(1024);
      for (int t = 0; t < 30 * 10 && host.Phase != RunPhase.Combat; t++)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
      }
      int start = host.TickNumber, peak = 0, aliveAtFirst = -1;
      float firstDeath = -1f, defeat = -1f;
      int deaths = 0;
      while (host.Phase == RunPhase.Combat && host.TickNumber - start < 30 * 180)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
        peak = Math.Max(peak, host.World.FodderCount);
        foreach (var e in events)
          if (e.Type == SimEventType.HeroDowned)
          {
            deaths++;
            if (firstDeath < 0f)
            {
              firstDeath = (host.TickNumber - start) * SimConst.TickSeconds;
              aliveAtFirst = host.World.FodderCount;
            }
          }
      }
      if (host.Phase == RunPhase.Defeat) defeat = (host.TickNumber - start) * SimConst.TickSeconds;
      Console.WriteLine($"{n,7} {act + "-" + room,8} {key,-12} {(firstDeath < 0 ? "-" : firstDeath.ToString("0", CultureInfo.InvariantCulture)),13} {(defeat < 0 ? (host.Phase == RunPhase.Combat ? "alive" : host.Phase.ToString()) : defeat.ToString("0", CultureInfo.InvariantCulture)),8} {deaths,6} {peak,10} {host.World.Director.HordeKilled,6} {aliveAtFirst,18} {(host.TickNumber - start) * SimConst.TickSeconds,6:0}");
    }
    return 0;
  }
}
