using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>Runs whole games with bots through <see cref="LocalSession"/> and prints what happened.</summary>
public static class Autoplay
{
  /// <summary>Any single room taking longer than this (game time) counts as stuck.</summary>
  public const float RoomBudgetSeconds = 300f;
  /// <summary>Non-combat rooms (entrance, shop, cleared rooms) must be left within this.</summary>
  public const float IdleBudgetSeconds = 90f;

  public sealed class Result
  {
    public ulong Seed;
    public int Players;
    public string Heroes = "";
    public RunPhase Outcome;
    public string Failure = "";
    public int Ticks;
    public double WallSeconds;
    public GameHost Host = null!;
    /// <summary>Enemy casts by ability name in boss rooms, plus "(enraged)" counts.</summary>
    public readonly Dictionary<string, int> BossCasts = new();
    public int RoomsCleared => Host.Stats.Rooms.Count(r => r.Cleared && r.Kind != RoomKind.Shop);
    public int Deaths => Host.Stats.Rooms.Sum(r => r.Deaths);
    public string Reached
    {
      get
      {
        var last = Host.Stats.Rooms.LastOrDefault();
        return last == null ? "-" : last.Kind == RoomKind.Boss ? $"{last.Act}-boss" : last.Kind == RoomKind.Shop ? $"{last.Act}-shop" : $"{last.Act}-{last.RoomInAct}";
      }
    }
  }

  public static int Run(string[] args)
  {
    var playerCounts = new List<int> { 1, 4 };
    var seeds = new List<ulong> { 1, 2, 3, 4, 5, 6 };
    string hero = "mixed";
    bool verbose = false;
    int acts = SimConst.Acts;
    for (int i = 0; i < args.Length; i++)
    {
      string a = args[i];
      string? next = i + 1 < args.Length ? args[i + 1] : null;
      switch (a)
      {
        case "--players" when next != null:
          playerCounts = next.Split(',').Select(int.Parse).ToList();
          i++;
          break;
        case "--seeds" when next != null:
          seeds = ParseSeeds(next);
          i++;
          break;
        case "--hero" when next != null:
          hero = next;
          i++;
          break;
        case "--acts" when next != null:
          acts = int.Parse(next, CultureInfo.InvariantCulture);
          i++;
          break;
        case "--verbose":
          verbose = true;
          break;
      }
    }

    var results = new List<Result>();
    foreach (int players in playerCounts)
      foreach (ulong seed in seeds)
      {
        var r = Play(seed, players, hero, acts);
        results.Add(r);
        PrintRun(r, verbose);
      }

    Console.WriteLine();
    Console.WriteLine("Summary");
    Console.WriteLine($"{"players",7} {"seed",5} {"heroes",-28} {"outcome",-8} {"reached",-8} {"rooms",5} {"deaths",6} {"avg clear",9} {"game min",8} {"wall s",7}  failure");
    foreach (var r in results)
    {
      var combat = r.Host.Stats.Rooms.Where(x => x.Cleared && x.Kind == RoomKind.Combat).ToList();
      string avg = combat.Count > 0 ? combat.Average(x => x.Seconds).ToString("0.0", CultureInfo.InvariantCulture) : "-";
      Console.WriteLine($"{r.Players,7} {r.Seed,5} {r.Heroes,-28} {r.Outcome,-8} {r.Reached,-8} {r.RoomsCleared,5} {r.Deaths,6} {avg,9} {r.Ticks / 30f / 60f,8:0.0} {r.WallSeconds,7:0.0}  {r.Failure}");
    }
    var allCombat = results.SelectMany(r => r.Host.Stats.Rooms).Where(x => x.Cleared && x.Kind == RoomKind.Combat).ToList();
    if (allCombat.Count > 0)
    {
      var times = allCombat.Select(x => x.Seconds).OrderBy(x => x).ToList();
      Console.WriteLine();
      Console.WriteLine($"Combat rooms cleared: {times.Count}, clear time median {times[times.Count / 2]:0.0}s, p10 {times[times.Count / 10]:0.0}s, p90 {times[times.Count * 9 / 10]:0.0}s");
      foreach (int act in new[] { 1, 2, 3 })
      {
        var byAct = allCombat.Where(x => x.Act == act).Select(x => x.Seconds).ToList();
        if (byAct.Count > 0) Console.WriteLine($"  act {act}: {byAct.Count} rooms, mean {byAct.Average():0.0}s");
      }
    }
    foreach (int players in playerCounts)
    {
      var set = results.Where(r => r.Players == players).ToList();
      int act1 = set.Count(r => r.Host.Stats.Rooms.Any(x => x.Act == 1 && x.Kind == RoomKind.Boss && x.Cleared));
      Console.WriteLine($"{players} player(s): {set.Count(r => r.Outcome == RunPhase.Victory)}/{set.Count} victories, act 1 cleared in {act1}/{set.Count}");
    }
    int failures = results.Count(r => r.Failure.Length > 0);
    Console.WriteLine(failures == 0 ? "No exceptions, no stuck rooms." : $"{failures} run(s) FAILED");
    return failures == 0 ? 0 : 1;
  }

  private static List<ulong> ParseSeeds(string s)
  {
    var list = new List<ulong>();
    foreach (var part in s.Split(','))
    {
      int dash = part.IndexOf('-');
      if (dash > 0)
      {
        ulong from = ulong.Parse(part[..dash], CultureInfo.InvariantCulture), to = ulong.Parse(part[(dash + 1)..], CultureInfo.InvariantCulture);
        for (ulong x = from; x <= to; x++) list.Add(x);
      }
      else list.Add(ulong.Parse(part, CultureInfo.InvariantCulture));
    }
    return list;
  }

  public static Result Play(ulong seed, int players, string heroChoice, int acts = SimConst.Acts)
  {
    var session = new LocalSession(seed, "Bot 1");
    var seats = new List<ISession> { session };
    for (int i = 1; i < players; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
    var bots = new List<BotController>();
    var heroNames = new List<string>();
    for (int i = 0; i < seats.Count; i++)
    {
      // Any registered hero key (vanguard, marksman, mage, support); "mixed" cycles through all of them.
      string key = Content.Heroes.Find(heroChoice) != null
        ? heroChoice
        : Content.Heroes.All[(int)((seed + (ulong)i) % (ulong)Content.Heroes.Count)].Key;
      var def = Content.Heroes.Require(key);
      bots.Add(new BotController(seats[i], def.Id, seed * 31 + (ulong)i));
      heroNames.Add(key);
    }
    session.BeforeTick += _ =>
    {
      foreach (var b in bots) b.Update();
    };

    var result = new Result { Seed = seed, Players = players, Heroes = string.Join(",", heroNames), Host = session.Host };
    var host = session.Host;
    var watch = Stopwatch.StartNew();
    int roomStart = 0;
    int lastRoomNumber = -1;
    var lastPhase = RunPhase.Lobby;
    var events = new List<SimEvent>(1024);
    try
    {
      while (true)
      {
        session.Step();
        events.Clear();
        session.DrainEvents(events);
        if (host.RoomKind == RoomKind.Boss)
          foreach (var e in events)
          {
            string? key = e.Type switch
            {
              SimEventType.Cast when host.World.GetUnit(e.Source) is { Team: Team.Enemies } => Content.Abilities.Get(e.Def)?.Name,
              SimEventType.BossEnraged => "(enraged)",
              _ => null,
            };
            if (key != null) result.BossCasts[key] = result.BossCasts.TryGetValue(key, out int n) ? n + 1 : 1;
          }
        if (host.Phase is RunPhase.Victory or RunPhase.Defeat) break;
        if (host.Act > acts) break;
        if (host.RoomNumber != lastRoomNumber || host.Phase != lastPhase)
        {
          lastRoomNumber = host.RoomNumber;
          lastPhase = host.Phase;
          roomStart = host.TickNumber;
        }
        float inRoom = (host.TickNumber - roomStart) * SimConst.TickSeconds;
        if (host.Phase == RunPhase.Combat && inRoom > RoomBudgetSeconds)
        {
          result.Failure = $"stuck in combat room {host.RoomNumber} ({host.Encounter?.Key}) with {host.World.AliveEnemyCount(true)} enemies: {Survivors(host)}";
          break;
        }
        if (host.Phase != RunPhase.Combat && inRoom > IdleBudgetSeconds)
        {
          result.Failure = $"stuck out of combat in room {host.RoomNumber} ({host.Phase}, {host.RoomKind})";
          break;
        }
        if (host.Phase == RunPhase.Lobby && host.TickNumber > 300)
        {
          result.Failure = "never left the lobby";
          break;
        }
      }
    }
    catch (Exception e)
    {
      result.Failure = "EXCEPTION " + e;
    }
    result.Outcome = host.Phase;
    result.Ticks = host.TickNumber;
    result.WallSeconds = watch.Elapsed.TotalSeconds;
    return result;
  }

  /// <summary>Living enemies with hp and position, for stuck-room reports.</summary>
  private static string Survivors(GameHost host)
  {
    var parts = new List<string>();
    var units = host.World.Units;
    for (int i = 0; i < units.Count; i++)
      if (units[i] is { Team: Team.Enemies, Active: true, Dead: false } u)
        parts.Add($"{u.EnemyDef?.Key ?? "?"} {u.Hp:0}/{u.MaxHp:0} at ({u.Position.X:0},{u.Position.Y:0}){(u.Targetable ? "" : " untargetable")}");
    return string.Join("; ", parts);
  }

  private static void PrintRun(Result r, bool verbose)
  {
    var host = r.Host;
    Console.WriteLine();
    Console.WriteLine($"== seed {r.Seed}, {r.Players} player(s) [{r.Heroes}]: {r.Outcome} at {r.Reached}, {r.Ticks / 30f / 60f:0.0} game min, {r.WallSeconds:0.0} s wall {(r.Failure.Length > 0 ? "FAIL: " + r.Failure : "")}");
    Console.WriteLine($"   {"room",4} {"act-room",8} {"encounter",-14} {"elite",5} {"clear s",7} {"deaths",6}");
    foreach (var room in host.Stats.Rooms)
    {
      if (room.Kind == RoomKind.Shop) continue;
      string where = room.Kind == RoomKind.Boss ? $"{room.Act}-boss" : $"{room.Act}-{room.RoomInAct}";
      string clear = room.Cleared ? room.Seconds.ToString("0.0", CultureInfo.InvariantCulture) : $"({room.Seconds:0}) lost";
      Console.WriteLine($"   {room.RoomNumber,4} {where,8} {room.Encounter,-14} {(room.Elite ? "yes" : ""),5} {clear,7} {room.Deaths,6}");
    }
    if (verbose && r.BossCasts.Count > 0)
      Console.WriteLine($"   boss-room enemy casts: {string.Join(", ", r.BossCasts.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}"))}");
    var view = host.RunView;
    foreach (var p in view.Players)
    {
      var hero = p.Build.Hero;
      Console.WriteLine($"   player {p.PlayerId} {hero?.Name}: dealt {p.Stats.DamageDealt:0}, taken {p.Stats.DamageTaken:0}, kills {p.Stats.Kills}, deaths {p.Stats.Deaths}, gold {p.Build.Gold}, lives {p.Build.Lives}, gems {p.Build.Gems.Count}, relics {p.Build.Relics.Count}, shards {p.Build.Shards.Count}, legendaries {p.Build.Legendaries.Count}");
      var dmg = host.Stats.DamageByAbility.Where(kv => kv.Key.Player == p.PlayerId).OrderByDescending(kv => kv.Value).ToList();
      double total = dmg.Sum(kv => kv.Value);
      if (total <= 0) continue;
      var parts = dmg.Select(kv => $"{(Content.Abilities.Get(kv.Key.Ability)?.Name ?? "other")} {kv.Value / total * 100:0}%");
      Console.WriteLine($"     damage by ability: {string.Join(", ", parts)}");
      if (verbose)
      {
        foreach (var gem in p.Build.Gems)
        {
          string where = p.Build.FindSocket(gem.Uid, out int slot, out _) ? hero?.Abilities[slot].Name ?? "?" : "loose";
          Console.WriteLine($"     gem {gem.Def?.Name} L{gem.Level} -> {where}");
        }
        foreach (int relic in p.Build.Relics) Console.WriteLine($"     relic {Content.Relics.Get(relic)?.Name}");
        foreach (int leg in p.Build.Legendaries) Console.WriteLine($"     legendary {Content.Legendaries.Get(leg)?.Name}");
      }
    }
  }
}
