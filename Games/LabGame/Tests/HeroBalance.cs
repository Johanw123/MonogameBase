using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>
/// Hero balance sweep: plays every hero solo (or in a party of one hero type) over a seed range
/// with the bots and prints one line per hero plus its damage split by ability. Damage dealt by a
/// hero's summons counts for the ability that summoned them (the host credits it).
/// <c>heroes --seeds 1-10 --players 1 --heroes vanguard,marksman,mage,support --acts 3</c>
/// </summary>
public static class HeroBalance
{
  public static int Run(string[] args)
  {
    var seeds = new List<ulong>();
    int players = 1;
    int acts = SimConst.Acts;
    var heroes = Content.Heroes.All.Select(h => h.Key).ToList();
    bool diagnose = false, deaths = false, horde = false, rooms = false, trace = false;
    var parties = new List<int> { 1, 2, 4 };
    var actList = new List<int> { 1, 2, 3 };
    var fodder = new List<string>();
    for (int i = 0; i < args.Length; i++)
    {
      string? next = i + 1 < args.Length ? args[i + 1] : null;
      switch (args[i])
      {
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
          players = int.Parse(next, CultureInfo.InvariantCulture);
          i++;
          break;
        case "--heroes" when next != null:
          heroes = next.Split(',').ToList();
          i++;
          break;
        case "--diagnose":
          diagnose = true;
          break;
        case "--deaths":
          deaths = true;
          break;
        case "--horde":
          horde = true;
          break;
        case "--horde-rooms":
          rooms = true;
          break;
        case "--room-trace":
          trace = true;
          break;
        case "--party" when next != null:
          parties = next.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList();
          i++;
          break;
        case "--horde-acts" when next != null:
          actList = next.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToList();
          i++;
          break;
        case "--template":
          fodder = new List<string> { "template" };
          break;
        case "--fodder" when next != null:
          fodder = next.Split(',').ToList();
          i++;
          break;
        case "--trace" when next != null:
          return Trace(ulong.Parse(next, CultureInfo.InvariantCulture), heroes[0]);
        case "--pull-probe":
          return PullProbe();
        case "--fits":
          PrintFits();
          return 0;
        case "--acts" when next != null:
          acts = int.Parse(next, CultureInfo.InvariantCulture);
          i++;
          break;
      }
    }
    if (rooms) return HordeRooms(heroes, parties, actList, seeds.Count > 0 ? seeds : new List<ulong> { 1 }, trace);
    if (horde) return Horde(heroes, parties, actList, fodder);
    if (seeds.Count == 0) seeds.AddRange(Enumerable.Range(1, 10).Select(x => (ulong)x));
    if (deaths)
    {
      foreach (var key in heroes)
      foreach (var seed in seeds)
        Deaths(seed, key, acts);
      return 0;
    }

    int failures = 0;
    Console.WriteLine($"{"hero",-9} {"wins",5} {"rooms",6} {"deaths",6} {"reached",-22} {"clear s",7} {"dealt/min",9} {"taken/min",9}");
    var splits = new List<string>();
    foreach (var key in heroes)
    {
      var def = Content.Heroes.Require(key);
      var results = new List<Autoplay.Result>();
      foreach (var seed in seeds) results.Add(Autoplay.Play(seed, players, key, acts));
      failures += results.Count(r => r.Failure.StartsWith("EXCEPTION", StringComparison.Ordinal));
      var byAbility = new Dictionary<string, double>();
      double dealt = 0, taken = 0, minutes = 0;
      foreach (var r in results)
      {
        foreach (var kv in r.Host.Stats.DamageByAbility)
        {
          string name = Content.Abilities.Get(kv.Key.Ability)?.Name ?? "relics/other";
          byAbility[name] = byAbility.GetValueOrDefault(name) + kv.Value;
        }
        for (int p = 0; p < players; p++)
        {
          dealt += r.Host.Stats.Players[p].DamageDealt;
          taken += r.Host.Stats.Players[p].DamageTaken;
        }
        minutes += r.Ticks / (float)SimConst.TicksPerSecond / 60f;
      }
      var combat = results.SelectMany(r => r.Host.Stats.Rooms).Where(x => x.Cleared && x.Kind == RoomKind.Combat).Select(x => x.Seconds).ToList();
      string reached = string.Join(" ", results.Select(r => r.Outcome == RunPhase.Victory ? "W" : r.Reached));
      Console.WriteLine($"{key,-9} {results.Count(r => r.Outcome == RunPhase.Victory),2}/{results.Count,-2} {results.Average(r => r.RoomsCleared),6:0.0} {results.Average(r => r.Deaths),6:0.0} {reached,-22} {(combat.Count > 0 ? combat.Average() : 0),7:0.0} {dealt / Math.Max(1e-6, minutes) / players,9:0} {taken / Math.Max(1e-6, minutes) / players,9:0}");
      double total = byAbility.Values.Sum();
      if (total > 0)
        splits.Add($"  {key}: " + string.Join(", ", byAbility.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value / total * 100:0}%")));
      foreach (var r in results.Where(r => r.Failure.Length > 0))
      {
        splits.Add($"  {key} seed {r.Seed}: {r.Failure}");
        if (diagnose) splits.Add(Describe(r.Host.World));
      }
    }
    Console.WriteLine();
    Console.WriteLine("Damage by ability (summons count for the ability that summoned them):");
    foreach (var line in splits) Console.WriteLine(line);
    return failures == 0 ? 0 : 1;
  }

  /// <summary>Plays one solo run and, once a combat room drags past 200s, prints the hero and enemies every 2s.</summary>
  private static int Trace(ulong seed, string heroKey)
  {
    var session = new LocalSession(seed, "Bot 1");
    var bot = new BotController(session, Content.Heroes.Require(heroKey).Id, seed * 31) { HordeTactics = !NaiveBots };
    session.BeforeTick += _ => bot.Update();
    var host = session.Host;
    int roomStart = 0, lastRoom = -1;
    var events = new List<SimEvent>(1024);
    float after = float.TryParse(Environment.GetEnvironmentVariable("TRACE_AFTER"), CultureInfo.InvariantCulture, out float ta) ? ta : 0f;
    while (host.Phase is not (RunPhase.Victory or RunPhase.Defeat))
    {
      session.Step();
      events.Clear();
      session.DrainEvents(events);
      if (host.RoomNumber != lastRoom)
      {
        lastRoom = host.RoomNumber;
        roomStart = host.TickNumber;
      }
      float inRoom = (host.TickNumber - roomStart) * SimConst.TickSeconds;
      // TRACE_AFTER=s: a compact line every 5 s once a room has run that long (default: full dumps after 200 s).
      if (after > 0f)
      {
        if (host.Phase == RunPhase.Combat && inRoom > after && host.TickNumber % 150 == 0 && host.HeroOf(0) is { } h)
          Console.WriteLine($"t={inRoom:0} room {host.Act}-{host.RoomNumber} ({host.Encounter?.Key}) alive {host.World.FodderCount} killed {host.World.Director.HordeKilled}/{host.World.Director.HordeTotal} hero {(h.Dead ? "dead" : $"hp {h.Hp:0}/{h.MaxHp:0}")} {NearestOther(session.CurrentSnapshot, h.Position)}");
        continue;
      }
      if (host.Phase == RunPhase.Combat && inRoom > 200f && host.TickNumber % 15 == 0)
      {
        var input = host.World.Heroes.Count > 0 ? host.World.Heroes[0].Hero!.Input : default;
        Console.WriteLine($"t={inRoom:0} room {host.RoomNumber} ({host.Encounter?.Key}) move ({input.Move.X:0.00},{input.Move.Y:0.00}) aim ({input.Aim.X:0},{input.Aim.Y:0}) buttons {input.Buttons}");
        Console.WriteLine(Describe(host.World));
      }
      if (inRoom > 206f) break;
    }
    return 0;
  }

  /// <summary>
  /// Plays one solo run and prints every time the hero went down: the room, the killing blow and
  /// what dealt the damage in the 4 s before it.
  /// </summary>
  private static void Deaths(ulong seed, string heroKey, int acts)
  {
    var session = new LocalSession(seed, "Bot 1");
    var bot = new BotController(session, Content.Heroes.Require(heroKey).Id, seed * 31) { HordeTactics = !NaiveBots };
    session.BeforeTick += _ => bot.Update();
    var host = session.Host;
    var events = new List<SimEvent>(1024);
    var recent = new List<(int Tick, string Source, float Amount)>();
    int limit = 30 * 60 * 40;
    while (host.Phase is not (RunPhase.Victory or RunPhase.Defeat) && host.Act <= acts && host.TickNumber < limit)
    {
      session.Step();
      events.Clear();
      session.DrainEvents(events);
      int heroId = host.HeroOf(0)?.Id ?? 0;
      foreach (var e in events)
      {
        if (e.Type == SimEventType.Damage && e.Target == heroId && e.Amount > 0f)
        {
          var src = host.World.GetUnit(e.Source);
          string who = src?.EnemyDef?.Key ?? (e.Source == 0 ? "room" : "?");
          string what = Content.Abilities.Get(e.Def)?.Key ?? ((e.Flags & SimEventFlags.DoT) != 0 ? "dot" : "hazard");
          recent.Add((e.Tick, $"{who}:{what}", e.Amount));
        }
        else if (e.Type == SimEventType.HeroDowned && e.Target == heroId)
        {
          recent.RemoveAll(r => r.Tick < e.Tick - 4 * SimConst.TicksPerSecond);
          var top = recent.GroupBy(r => r.Source).Select(g => (g.Key, Sum: g.Sum(r => r.Amount))).OrderByDescending(g => g.Sum).Take(4);
          string last = recent.Count > 0 ? recent[^1].Source : "?";
          Console.WriteLine($"{heroKey} seed {seed}: down in act {host.Act} room {host.RoomNumber} {host.RoomKind} ({host.Encounter?.Key}) at {(host.TickNumber - host.Stats.Rooms[^1].StartTick) / 30f:0}s; last {last}; 4s: {string.Join(", ", top.Select(t => $"{t.Key} {t.Sum:0}"))}");
        }
      }
      recent.RemoveAll(r => r.Tick < host.TickNumber - 4 * SimConst.TicksPerSecond);
    }
    Console.WriteLine($"{heroKey} seed {seed}: {host.Phase} at act {host.Act} room {host.RoomNumber}");
  }

  // ---- Horde measures ----

  /// <summary>The fodder templates every horde roster is built from.</summary>
  private static EnemyDef[] TemplateFodder() => new[] { HordeEnemies.Shambler, HordeEnemies.Scurrier, HordeEnemies.Lumberer };

  /// <summary>The five horde roles of an act's roster (walker, swarmer, bruiser, sprinter, striker).</summary>
  private static EnemyDef[] RosterFodder(int act)
  {
    var f = FodderEnemies.For(act);
    return new[] { f.Walker, f.Swarmer, f.Bruiser, f.Sprinter, f.Striker };
  }

  /// <summary>The act and room a build from the end of <paramref name="act"/> fights next (act 0: a fresh hero in act 1).</summary>
  private static (int Act, int Room) NextRoom(int act) => act >= SimConst.Acts ? (SimConst.Acts, SimConst.CombatRoomsPerAct) : (act + 1, 1);

  /// <summary>Who plays in a party of <paramref name="size"/>: every hero alone; for 2 and 4 the mixed parties.</summary>
  private static List<string[]> Parties(int size, List<string> heroes) => size switch
  {
    1 => heroes.Select(h => new[] { h }).ToList(),
    2 => new List<string[]> { new[] { "vanguard", "marksman" }, new[] { "mage", "support" } },
    _ => new List<string[]> { new[] { "vanguard", "marksman", "mage", "support" } },
  };

  /// <summary>
  /// Room-independent horde measures, per party at the typical build for the end of each act
  /// (captured from bot runs; act 0 = fresh) against an endless stream of one fodder type in the
  /// horde arena. By default the five roles of the roster the build meets next, scaled as that
  /// room (act N's build: act N + 1 room 1; act 3's build: act 3's last room); <c>--fodder</c>
  /// picks enemies, <c>--template</c> the old test templates (shambler, scurrier, lumberer):
  /// kills/s = kill capacity with a crowd kept on hand around the party (heroes cannot fall);
  /// hold s = time until the party is wiped (no lives) when the stream comes at 1.5x that rate.
  /// <c>heroes --horde [--party 1,2,4] [--horde-acts 0,1,2,3] [--fodder key,...|--template] [--heroes ...]</c>
  /// </summary>
  private static int Horde(List<string> heroes, List<int> parties, List<int> acts, List<string> fodderKeys)
  {
    Console.WriteLine($"{"party",-34} {"act",3} {"vs",5} {"fodder",-17} {"kills/s",7} {"alive",5} {"hold s",6} {"downs at",-18} {"wall s",6}");
    foreach (int act in acts)
    foreach (int size in parties)
    foreach (var party in Parties(size, heroes))
    {
      var builds = party.Select(h => TypicalBuild(h, act)).ToArray();
      var (roomAct, room) = NextRoom(act);
      var fodder = fodderKeys.Count == 1 && fodderKeys[0] == "template" ? TemplateFodder()
        : fodderKeys.Count > 0 ? fodderKeys.Select(k => Content.Enemies.Require(k)).ToArray()
        : RosterFodder(roomAct);
      foreach (var f in fodder)
      {
        var watch = Stopwatch.StartNew();
        var kill = KillTrial(party, builds, roomAct, room, f);
        var hold = HoldTrial(party, builds, roomAct, room, f, MathF.Max(5f, kill.Rate * 1.5f));
        Console.WriteLine($"{string.Join("+", party),-34} {act,3} {roomAct + "-" + room,5} {f.Name,-17} {kill.Rate,7:0.0} {kill.Alive,5:0} {hold.Seconds,6:0} {string.Join(",", hold.Downs.Select(d => d.ToString("0", CultureInfo.InvariantCulture))),-18} {watch.Elapsed.TotalSeconds,6:0.0}");
      }
    }
    Console.WriteLine();
    foreach (var key in typicalBuilds.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2))
      Console.WriteLine($"  build {key.Item1} end of act {key.Item2}: {DescribeBuild(typicalBuilds[key])}");
    return 0;
  }

  private static readonly Dictionary<(string, int), PlayerBuild> typicalBuilds = new();

  /// <summary>
  /// The build a bot has after beating the boss of <paramref name="act"/> (first seed whose solo run
  /// gets there; act 0 = a fresh hero). Cached.
  /// </summary>
  public static PlayerBuild TypicalBuild(string heroKey, int act)
  {
    var def = Content.Heroes.Require(heroKey);
    if (act <= 0) return new PlayerBuild { HeroId = def.Id };
    if (typicalBuilds.TryGetValue((heroKey, act), out var cached)) return cached;
    for (ulong seed = 1; seed <= 12 && !typicalBuilds.ContainsKey((heroKey, act)); seed++)
    {
      var session = new LocalSession(seed, "Bot 1");
      var bot = new BotController(session, def.Id, seed * 31);
      session.BeforeTick += _ => bot.Update();
      var host = session.Host;
      for (int t = 0; t < 30 * 60 * 30 && host.Phase is not (RunPhase.Victory or RunPhase.Defeat); t++)
      {
        session.Step();
        session.DrainEvents(drainScratch);
        drainScratch.Clear();
        if (host.RoomKind != RoomKind.Boss || host.Phase is not (RunPhase.Cleared or RunPhase.Victory)) continue;
        if (typicalBuilds.ContainsKey((heroKey, host.Act))) continue;
        if (host.Phase == RunPhase.Cleared && session.RunView.Player(0) is not { Offers.Count: 0 }) continue;
        typicalBuilds[(heroKey, host.Act)] = host.BuildOf(0)!.Clone();
        if (host.Act >= act) break;
      }
    }
    if (!typicalBuilds.TryGetValue((heroKey, act), out var build))
    {
      // No run got that far: the furthest build there is.
      build = Enumerable.Range(1, act - 1).Reverse().Select(a => typicalBuilds.GetValueOrDefault((heroKey, a))).FirstOrDefault(b => b != null) ?? new PlayerBuild { HeroId = def.Id };
      typicalBuilds[(heroKey, act)] = build;
    }
    return build;
  }

  private static readonly List<SimEvent> drainScratch = new(4096);

  private static string DescribeBuild(PlayerBuild b)
  {
    var gems = new List<string>();
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
      for (int s = 0; s < SimConst.MaxSockets; s++)
        if (b.FindGem(b.SocketedGem(slot, s)) is { } g) gems.Add($"{slot}:{g.Def?.Name} {g.Level}");
    return $"gems [{string.Join(", ", gems)}] relics [{string.Join(", ", b.Relics.Select(r => Content.Relics.Get(r)?.Name))}] legendaries [{string.Join(", ", b.Legendaries.Select(l => Content.Legendaries.Get(l)?.Name))}] shards {b.Shards.Count}";
  }

  private static void CopyBuild(PlayerBuild from, PlayerBuild into)
  {
    into.HeroId = from.HeroId;
    into.Gold = 0;
    into.Lives = from.Lives;
    into.NextGemUid = from.NextGemUid;
    into.Gems.Clear();
    foreach (var g in from.Gems) into.Gems.Add(g.Clone());
    Array.Copy(from.SocketCounts, into.SocketCounts, from.SocketCounts.Length);
    Array.Copy(from.Sockets, into.Sockets, from.Sockets.Length);
    into.Relics.Clear();
    into.Relics.AddRange(from.Relics);
    into.Shards.Clear();
    into.Shards.AddRange(from.Shards);
    into.Legendaries.Clear();
    into.Legendaries.AddRange(from.Legendaries);
  }

  /// <summary>
  /// Plays the test hordes (300, 1500, 5000) with bot parties at the typical build of each act:
  /// cleared or not, time, deaths and the lowest hp.
  /// <c>heroes --horde-rooms [--party 1,4] [--horde-acts 1,2,3] [--seeds 1-3] [--room-trace]</c>
  /// </summary>
  private static int HordeRooms(List<string> heroes, List<int> parties, List<int> acts, List<ulong> seeds, bool trace)
  {
    string[] keys = { "test.horde300", "test.horde1500", "test.horde5000" };
    int traceEvery = int.TryParse(Environment.GetEnvironmentVariable("ROOM_TRACE_TICKS"), out int every) ? every : 60;
    if (Environment.GetEnvironmentVariable("ROOM_KEYS") is { Length: > 0 } only) keys = only.Split(',');
    Console.WriteLine($"{"party",-34} {"act",3} {"horde",-15} {"won",4} {"time s",7} {"deaths",6} {"min hp",6} {"wall s",6}");
    // ROOM_KEYS=pool: every door and hook room of the act the build meets (ROOM_NEXT=1: the build
    // at the end of act N meets act N + 1; ROOM_DEPTH: room in act, default the last).
    bool pool = keys.Length == 1 && keys[0] == "pool";
    bool nextAct = Environment.GetEnvironmentVariable("ROOM_NEXT") == "1";
    int depth = int.TryParse(Environment.GetEnvironmentVariable("ROOM_DEPTH"), out int rd) ? rd : SimConst.CombatRoomsPerAct;
    foreach (int act in acts)
    foreach (int size in parties)
    foreach (var party in Parties(size, heroes))
    {
      var builds = party.Select(h => TypicalBuild(h, act)).ToArray();
      int poolAct = int.TryParse(Environment.GetEnvironmentVariable("ROOM_ACT"), out int pa) ? pa : nextAct ? act + 1 : act;
      if (pool)
      {
        var list = new List<EncounterDef>();
        Content.EncountersFor(RoomKind.Combat, poolAct, list);
        keys = list.Select(e => e.Key).ToArray();
      }
      foreach (var key in keys)
      {
        int won = 0, deaths = 0, breaches = 0;
        double time = 0, wall = 0;
        float minHp = 1f;
        foreach (ulong seed in seeds)
        {
          var watch = Stopwatch.StartNew();
          // The build at the end of act N meets the rooms of act N + 1 (ROOM_ACT overrides).
          int roomAct = poolAct;
          var (session, bots) = HordeParty(party, builds, Content.Encounters.Require(key), roomAct, seed, SimConst.StartingLives, arena: false, roomInAct: depth);
          var host = session.Host;
          int start = host.TickNumber;
          int lastTrace = start, lastBreaches = 0;
          while (host.Phase == RunPhase.Combat && host.TickNumber - start < 30 * 240)
          {
            Step(session);
            for (int p = 0; p < party.Length; p++)
              if (host.HeroOf(p) is { Dead: false } h && h.MaxHp > 0f) minHp = MathF.Min(minHp, h.Hp / h.MaxHp);
            if (trace && host.World.Director.Hook is HookEncounters.CarrierHook ch && ch.Breaches != lastBreaches)
            {
              lastBreaches = ch.Breaches;
              var h0 = host.HeroOf(0);
              Console.WriteLine($"    t {(host.TickNumber - start) / 30f,5:0.0} BREACH {ch.Breaches}: hero {(h0 == null ? 0 : Vector2.Distance(h0.Position, ch.Gate)):0} from the gate");
            }
            if (trace && host.TickNumber - lastTrace >= traceEvery)
            {
              lastTrace = host.TickNumber;
              var parts = new List<string>();
              for (int p = 0; p < party.Length; p++)
              {
                var h = host.HeroOf(p);
                if (h == null) continue;
                var b = bots[p];
                parts.Add(h.Dead ? $"{party[p]} dead" : $"{party[p]} hp {h.Hp:0}/{h.MaxHp:0} at ({h.Position.X:0},{h.Position.Y:0}) crowd {h.Hero?.CrowdCount} touch {b.Contacts} out {(b.BreakingOut ? 1 : 0)} head ({b.Heading.X:0.0},{b.Heading.Y:0.0}) move ({b.LastMove.X:0.0},{b.LastMove.Y:0.0}) act {(session.CurrentSnapshot.TryGetUnit(h.Id, out var st) ? st.Action.ToString() : "?")} {NearestOther(session.CurrentSnapshot, h.Position)} threat {b.Crowd.Threat(h.Position):0}");
              }
              Console.WriteLine($"    t {(host.TickNumber - start) / 30f,5:0} alive {host.World.FodderCount,4} killed {host.World.Director.HordeKilled,5}: {string.Join("; ", parts)}");
            }
          }
          if (host.Phase is RunPhase.Cleared or RunPhase.Victory) won++;
          if (host.World.Director.Hook is HookEncounters.CarrierHook carriers) breaches += carriers.Breaches;
          time += (host.TickNumber - start) * SimConst.TickSeconds;
          deaths += host.Stats.Rooms.Sum(r => r.Deaths);
          wall += watch.Elapsed.TotalSeconds;
        }
        Console.WriteLine($"{string.Join("+", party),-34} {act + ">" + poolAct + "-" + depth,5} {key,-15} {won,2}/{seeds.Count} {time / seeds.Count,7:0} {deaths / (float)seeds.Count,6:0.0} {minHp,6:0.00} {wall / seeds.Count,6:0.0}{(breaches > 0 ? $" breaches {breaches}" : "")}");
      }
    }
    return 0;
  }

  private static string NearestOther(Snapshot snap, System.Numerics.Vector2 pos)
  {
    string best = "";
    float bestD = Environment.GetEnvironmentVariable("ROOM_TRACE_OTHERS") == "far" ? 1e9f : 400f;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      ref readonly var u = ref snap.Units[i];
      if (u.Team != Team.Enemies || u.Rank == UnitRank.Fodder) continue;
      float d = System.Numerics.Vector2.Distance(u.Position, pos) - u.Radius;
      if (d >= bestD) continue;
      bestD = d;
      best = $"{Content.Enemies.Get(u.DefId)?.Name} {d:0} hp {u.Hp:0}";
    }
    return best;
  }

  /// <summary>
  /// Cost of a pull on a dense crowd: 3,000 shamblers packed round a vanguard with Gravity Well,
  /// step times before and after the stomp drags them in, and the fullest 64 px cell.
  /// </summary>
  private static int PullProbe()
  {
    var w = CombatTests.EmptyWorld(4800f, 3200f);
    var def = Content.Heroes.Require("vanguard");
    var hero = w.SpawnHero(0, def, new Vector2(2400f, 1600f));
    var build = new PlayerBuild { HeroId = def.Id };
    build.Legendaries.Add(VanguardHero.GravityWell.Id);
    BuildCalc.ApplyToHero(hero, build);
    hero.MaxHp = hero.Hp = 1e9f;
    for (int i = 0; i < 3000; i++)
    {
      float a = i * 2.39996f, r = 90f + 9f * MathF.Sqrt(i) * 3.2f;
      var u = w.SpawnEnemy(HordeEnemies.Shambler, hero.Position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, applyRoomAffixes: false);
      u.MaxHp = u.Hp = 1e7f;
    }
    double Steps(int n, out double max)
    {
      max = 0;
      double total = 0;
      for (int i = 0; i < n; i++)
      {
        long t = Stopwatch.GetTimestamp();
        w.Step();
        w.Events.Clear();
        double ms = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        total += ms;
        max = Math.Max(max, ms);
      }
      return total / n;
    }
    int Fullest()
    {
      var counts = new Dictionary<int, int>();
      int best = 0;
      for (int i = 0; i < w.Units.Count; i++)
      {
        var u = w.Units[i];
        if (!u.IsFodder || u.Dead) continue;
        int key = (int)(u.Position.X / 64f) * 1000 + (int)(u.Position.Y / 64f);
        int c = counts[key] = counts.GetValueOrDefault(key) + 1;
        best = Math.Max(best, c);
      }
      return best;
    }
    Steps(90, out _);
    double before = Steps(60, out double beforeMax);
    Console.WriteLine($"packed crowd: step mean {before:0.000} ms, max {beforeMax:0.000}; fullest cell {Fullest()}");
    hero.Hero!.Cooldowns[2] = 0f;
    w.HeroCastCommand(hero, 2, hero.Position, 0);
    double pulled = Steps(12, out double pulledMax);
    Console.WriteLine($"after the pull (0.4 s): step mean {pulled:0.000} ms, max {pulledMax:0.000}; fullest cell {Fullest()}");
    double later = Steps(30, out double laterMax);
    Console.WriteLine($"1 s later: step mean {later:0.000} ms, max {laterMax:0.000}; fullest cell {Fullest()}");
    return 0;
  }

  /// <summary>NAIVE_BOTS=1: bots fight hordes like any other room (to compare against the horde tactics).</summary>
  private static bool NaiveBots => Environment.GetEnvironmentVariable("NAIVE_BOTS") == "1";

  /// <summary>An endless stream of one fodder type (no party scaling of the stream).</summary>
  private static EncounterDef Stream(EnemyDef fodder, float rate, int maxAlive) => new($"trial.{fodder.Key}", $"Trial ({fodder.Name})")
  {
    InDoorPools = false,
    Horde = new HordeDef
    {
      Total = 100_000_000,
      Delay = 0.5f,
      StartRate = rate,
      PeakRate = rate,
      RampSeconds = 0f,
      MaxAlive = maxAlive,
      ClusterSize = 10,
      TotalPerExtraPlayer = 0f,
      RatePerExtraPlayer = 0f,
      AlivePerExtraPlayer = 0f,
    }.Add(fodder),
  };

  /// <summary>A bot party in the horde arena with the given builds, already in combat.</summary>
  public static (LocalSession Session, List<BotController> Bots) HordeParty(string[] party, PlayerBuild[] builds, EncounterDef encounter, int act, ulong seed, int lives, bool arena = true, int roomInAct = SimConst.CombatRoomsPerAct)
  {
    var direct = new DirectStart { Encounter = encounter, Layout = arena ? TestHordes.Arena : null, Act = act, RoomInAct = roomInAct, Players = party.Length };
    var session = new LocalSession(seed, direct, "Bot 1");
    var seats = new List<ISession> { session };
    for (int i = 1; i < party.Length; i++) seats.Add(session.AddLocalPlayer($"Bot {i + 1}"));
    var bots = new List<BotController>();
    for (int i = 0; i < party.Length; i++)
    {
      var build = session.Host.BuildOf(seats[i].LocalPlayerId)!;
      CopyBuild(builds[i], build);
      build.Lives = lives;
      bots.Add(new BotController(seats[i], build.HeroId, seed * 31 + (ulong)i) { HordeTactics = !NaiveBots });
    }
    session.BeforeTick += _ =>
    {
      foreach (var b in bots) b.Update();
    };
    for (int t = 0; t < 30 * 10 && session.Host.Phase != RunPhase.Combat; t++) session.Step();
    return (session, bots);
  }

  /// <summary>
  /// Kill capacity: a crowd of 300 (+85% per extra hero, as the game's alive caps grow) is kept
  /// on hand 450-800 px around the party, so the measure is how fast the party kills, not how fast
  /// the crowd walks in. Heroes cannot fall. 10 s warm-up, 30 s measured.
  /// </summary>
  private static (float Rate, float Alive) KillTrial(string[] party, PlayerBuild[] builds, int act, int room, EnemyDef fodder)
  {
    var (session, _) = HordeParty(party, builds, Stream(fodder, 0.01f, 1), act, 5, SimConst.StartingLives, roomInAct: room);
    var host = session.Host;
    var w = host.World;
    int cap = (int)(300 * (1f + 0.85f * (party.Length - 1)));
    var rng = new Rng(17);
    int spawned = 0;
    void Toughen()
    {
      for (int p = 0; p < party.Length; p++)
        if (host.HeroOf(p) is { } h)
          h.MaxHp = h.Hp = 1e9f;
    }
    void TopUp()
    {
      var centre = Vector2.Zero;
      int n = 0;
      for (int p = 0; p < party.Length; p++)
        if (host.HeroOf(p) is { Dead: false } h)
        {
          centre += h.Position;
          n++;
        }
      if (n == 0) return;
      centre /= n;
      int alive = w.FodderCount;
      for (int k = 0; alive < cap && k < 40; k++, alive++)
      {
        var at = w.Room.ClampToBounds(centre + MathX.FromAngle(rng.Range(0f, MathF.Tau)) * rng.Range(450f, 800f), 40f);
        w.Director.Context.SpawnNow(fodder, at, false);
        spawned++;
      }
    }
    Toughen();
    for (int t = 0; t < 30 * 10; t++)
    {
      TopUp();
      Step(session);
    }
    int spawnedBefore = spawned, aliveBefore = w.FodderCount;
    double alive = 0;
    const int measure = 30 * 30;
    for (int t = 0; t < measure; t++)
    {
      TopUp();
      Step(session);
      alive += w.FodderCount;
    }
    int kills = (spawned - spawnedBefore) - (w.FodderCount - aliveBefore);
    return (kills / 30f, (float)(alive / measure));
  }

  private static (float Seconds, List<float> Downs) HoldTrial(string[] party, PlayerBuild[] builds, int act, int room, EnemyDef fodder, float rate)
  {
    var (session, _) = HordeParty(party, builds, Stream(fodder, rate, 3000), act, 7, 0, roomInAct: room);
    var host = session.Host;
    var downs = new List<float>();
    var down = new bool[party.Length];
    int start = host.TickNumber;
    const int limit = 30 * 180;
    while (host.Phase == RunPhase.Combat && host.TickNumber - start < limit)
    {
      Step(session);
      for (int p = 0; p < party.Length; p++)
      {
        bool isDown = host.HeroOf(p) is not { Dead: false };
        if (isDown && !down[p]) downs.Add((host.TickNumber - start) * SimConst.TickSeconds);
        down[p] = isDown;
      }
    }
    return ((host.TickNumber - start) * SimConst.TickSeconds, downs);
  }

  private static void Step(LocalSession session)
  {
    session.Step();
    session.DrainEvents(drainScratch);
    drainScratch.Clear();
  }

  /// <summary>Which support gems fit which ability, one line per ability.</summary>
  private static void PrintFits()
  {
    foreach (var hero in Content.Heroes.All)
    {
      Console.WriteLine($"{hero.Name} ({hero.Key})");
      foreach (var l in hero.Legendaries) Console.WriteLine($"  legendary {l.Slot} {l.Name}: {l.Description}");
      for (int s = 0; s < SimConst.AbilitySlots; s++)
      {
        var a = hero.Abilities[s];
        var gems = Content.Gems.All.Where(g => g.Fits(a.Tags)).Select(g => g.Name);
        Console.WriteLine($"  {s} {a.Name,-18} [{a.Tags}] {string.Join(", ", gems)}");
        Console.WriteLine($"      {a.Describe()}");
      }
    }
  }

  /// <summary>Where everyone is and what state they are in, for stuck rooms.</summary>
  private static string Describe(World w)
  {
    var lines = new List<string>();
    for (int i = 0; i < w.Units.Count; i++)
    {
      var u = w.Units[i];
      if (u.Dead || !u.Active) continue;
      string name = u.Hero != null ? u.Hero.Def.Name : u.EnemyDef?.Key ?? "?";
      lines.Add($"    {u.Team,-8} {name,-24} hp {u.Hp,6:0}/{u.MaxHp,-6:0} at ({u.Position.X,5:0},{u.Position.Y,5:0}) facing ({u.Facing.X:0.00},{u.Facing.Y:0.00}) {u.Action}");
    }
    return string.Join("\n", lines);
  }
}
