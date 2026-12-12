using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>
/// Bots in real rooms: door votes, shooting round cover, room objectives, beams and closing rings.
/// The room tests play a one-bot run up to its first combat room and swap that room's encounter
/// for the one under test, so the bot sees exactly what a player would.
/// </summary>
public static class BotTests
{
  public static void Register(TestRunner t)
  {
    t.Add("bot: door votes settle on one door (more votes wins, ties go to the lowest player id)", DoorVotes);
    t.Add("bot: steps out from behind cover for a clear shot instead of jittering (mage, marksman, support)", ShootsRoundCover);
    t.Add("bot: holds the sigil until it is charged", HoldsSigil);
    t.Add("bot: guards the wardstone", GuardsWardstone);
    t.Add("bot: chases the hoarders", ChasesHoarders);
    t.Add("bot: stops powder carriers before the gate", StopsCarriers);
    t.Add("bot: keeps out of sweeping beams", AvoidsBeams);
    t.Add("bot: stays inside a closing ring", StaysInsideRing);
    t.Add("bot: reaches the final verdict's safe circle in time", ReachesVerdictCircle);
    t.Add("bot horde: ranged heroes kite a stream of fodder without being swarmed (marksman, mage, support)", KitesHorde);
    t.Add("bot horde: breaks out of a closing ring with its movement ability (or roots it and walks out)", BreaksOutOfRing);
    t.Add("bot horde: aims areas at the thickest crowd and holds them while they would hit almost nothing", AimsAreas);
    t.Add("bot horde: the vanguard wades in and swings into the crowd", VanguardWadesIn);
    t.Add("horde: a hero who falls in a crowd stands up away from it", StandsUpClear);
    t.Add("bot horde: crowd map counts, nearest and sectors match a brute-force count", CrowdMapQueries);
  }

  // ---- harness ----

  private sealed class BotRun
  {
    public required LocalSession Session;
    public required BotController Bot;
    public GameHost Host => Session.Host;
    public Unit Hero => Host.HeroOf(0)!;
    public T Hook<T>() where T : EncounterHook => (T)Host.World.Director.Hook!;
  }

  /// <summary>An encounter with no waves: the room lasts while anything the test spawns lives.</summary>
  private static readonly EncounterDef Empty = new("test.empty", "Empty Room");

  /// <summary>
  /// A one-bot run of <paramref name="heroKey"/> standing in its first combat room, now running
  /// <paramref name="encounter"/>. Seeds from <paramref name="seed"/> are tried until the first
  /// room is a plain one (no hook of its own) in a layout <paramref name="layoutOk"/> accepts.
  /// </summary>
  private static BotRun Start(string heroKey, EncounterDef encounter, ulong seed = 3, Func<RoomLayoutDef, bool>? layoutOk = null)
  {
    for (ulong s = seed; s < seed + 60; s++)
    {
      var session = new LocalSession(s, "Bot");
      var bot = new BotController(session, Content.Heroes.Require(heroKey).Id, s);
      session.BeforeTick += _ => bot.Update();
      var host = session.Host;
      for (int i = 0; i < 30 * 90 && !(host.Phase == RunPhase.Combat && host.RoomNumber >= 1); i++) session.Step();
      if (host.Phase != RunPhase.Combat || host.Encounter?.Hook != null || (layoutOk != null && !layoutOk(host.Layout!))) continue;
      // The encounter starts this tick; nobody has read the run view since, so its objective text is the new one.
      host.World.Director.Begin(encounter, host.Act, 1);
      return new BotRun { Session = session, Bot = bot };
    }
    throw new InvalidOperationException("no seed reached a plain first combat room");
  }

  private static EncounterDef Encounter(string key) => Content.Encounters.Require(key);

  /// <summary>A one-bot run started straight in the horde arena, playing <paramref name="encounter"/> (fresh build).</summary>
  private static BotRun Arena(string heroKey, EncounterDef encounter, ulong seed = 5)
  {
    var session = new LocalSession(seed, new DirectStart { Encounter = encounter, Layout = TestHordes.Arena, Act = 1, RoomInAct = 1, Players = 1 }, "Bot");
    var bot = new BotController(session, Content.Heroes.Require(heroKey).Id, seed);
    session.BeforeTick += _ => bot.Update();
    for (int i = 0; i < 30 * 10 && session.Host.Phase != RunPhase.Combat; i++) session.Step();
    Check.Equal(RunPhase.Combat, session.Host.Phase, "direct start reached combat");
    return new BotRun { Session = session, Bot = bot };
  }

  /// <summary>An endless stream of shamblers (and a few scurriers) at a steady pace.</summary>
  private static EncounterDef Stream(float rate, int alive) => new("test.botstream", "Bot stream")
  {
    InDoorPools = false,
    Horde = new HordeDef
    {
      Total = 100_000,
      Delay = 0.5f,
      StartRate = rate,
      PeakRate = rate,
      RampSeconds = 0f,
      MaxAlive = alive,
      ClusterSize = 8,
      TotalPerExtraPlayer = 0f,
      RatePerExtraPlayer = 0f,
      AlivePerExtraPlayer = 0f,
    }.Add(HordeEnemies.Shambler, 4f).Add(HordeEnemies.Scurrier, 1f),
  };

  private static Unit Fodder(World w, Vector2 at, bool stunned = false, float hp = 0f)
  {
    var u = w.SpawnEnemy(HordeEnemies.Shambler, at, applyRoomAffixes: false);
    if (hp > 0f) u.MaxHp = u.Hp = hp;
    if (stunned) w.ApplyStatus(u, StatusType.Stun, 1000f, 1f, 0);
    return u;
  }

  /// <summary>Steps until the room is over or <paramref name="seconds"/> pass; returns the ticks played.</summary>
  private static int Play(BotRun run, float seconds, Action<Snapshot>? each = null)
  {
    int ticks = 0;
    for (; ticks < seconds * SimConst.TicksPerSecond && run.Host.Phase == RunPhase.Combat; ticks++)
    {
      run.Session.Step();
      each?.Invoke(run.Session.CurrentSnapshot);
    }
    return ticks;
  }

  private static Unit StunnedDummy(World w, Vector2 at, EnemyDef? def = null)
  {
    var u = w.SpawnEnemy(def ?? TrashEnemies.Gnawer, at, applyRoomAffixes: false);
    u.MaxHp = u.Hp = 100000f;
    w.ApplyStatus(u, StatusType.Stun, 1000f, 1f, 0);
    return u;
  }

  // ---- hordes ----

  private static void KitesHorde()
  {
    var report = new List<string>();
    foreach (var key in new[] { "marksman", "mage", "support" })
    {
      var run = Arena(key, Stream(6f, 140));
      int swarmed = 0, ticks = 0, deaths = 0;
      bool wasDead = false;
      Play(run, 45f, _ =>
      {
        ticks++;
        if (run.Hero.Dead != wasDead && run.Hero.Dead) deaths++;
        wasDead = run.Hero.Dead;
        if (!run.Hero.Dead && run.Hero.Hero!.CrowdCount >= 3) swarmed++;
      });
      report.Add($"{key} swarmed {swarmed * 100 / Math.Max(1, ticks)}%, killed {run.Host.World.Director.HordeKilled}, deaths {deaths}");
      Check.Equal(0, deaths, $"{key} survives a steady stream: {string.Join("; ", report)}");
      Check.True(swarmed < ticks * 0.15f, $"{key} rarely has 3+ biters on it: {string.Join("; ", report)}");
      Check.True(run.Host.World.Director.HordeKilled > 120, $"{key} keeps killing: {string.Join("; ", report)}");
    }
  }

  private static void BreaksOutOfRing()
  {
    foreach (var (key, slot) in new[] { ("marksman", 3), ("mage", 3), ("vanguard", 1), ("support", 3) })
    {
      var run = Arena(key, Empty);
      var w = run.Host.World;
      var hero = run.Hero;
      var centre = new Vector2(2400f, 1700f);
      hero.Position = centre;
      // Low on health, a ring of shamblers closing in from every side (and more behind them).
      hero.Hp = hero.MaxHp * (key == "vanguard" ? 0.25f : 0.45f);
      for (int ring = 0; ring < 2; ring++)
        for (int i = 0; i < 24; i++)
          Fodder(w, centre + MathX.FromAngle(i * MathF.Tau / 24f + ring * 0.13f) * (170f + 60f * ring));
      Play(run, 2.5f);
      float cooldown = hero.Hero!.Cooldowns[slot];
      float away = Vector2.Distance(hero.Position, centre);
      Check.True(cooldown > 0f, $"{key}: used {hero.Hero.Def.Abilities[slot].Name} to get out");
      Check.True(hero.Dead || away > 260f || key == "support", $"{key}: got out of the ring ({away:0} from its centre)");
      Check.False(hero.Dead, $"{key}: survived the ring");
    }
  }

  private static void AimsAreas()
  {
    // A thick crowd to the north, a few stragglers close to the east: the meteor goes on the crowd.
    var run = Arena("mage", Empty);
    var w = run.Host.World;
    var hero = run.Hero;
    var at = new Vector2(2400f, 1900f);
    hero.Position = at;
    for (int i = 0; i < 3; i++) Fodder(w, at + new Vector2(380f, -40f + 40f * i), stunned: true, hp: 1e6f);
    var crowd = at + new Vector2(0f, -720f);
    for (int i = 0; i < 30; i++) Fodder(w, crowd + new Vector2((i % 6 - 2.5f) * 45f, (i / 6 - 2f) * 45f), stunned: true, hp: 1e6f);
    for (int s = 1; s < SimConst.AbilitySlots; s++) hero.Hero!.Cooldowns[s] = s == 5 ? 0f : 99f;
    Vector2? meteor = null;
    Play(run, 3f, _ =>
    {
      for (int i = 0; i < w.Zones.Count && meteor == null; i++)
        if (w.Zones[i].Alive && w.Zones[i].Visual == ZoneVisual.Meteor) meteor = w.Zones[i].Position;
    });
    Check.True(meteor != null, "skyfall was cast at the crowd");
    if (meteor != null) Check.True(Vector2.Distance(meteor.Value, crowd) < 200f, $"on the thick of it ({Vector2.Distance(meteor.Value, crowd):0} from its middle)");

    // Only scattered single enemies around: the ultimate waits.
    var run2 = Arena("mage", Empty);
    var w2 = run2.Host.World;
    run2.Hero.Position = at;
    for (int i = 0; i < 14; i++) Fodder(w2, at + MathX.FromAngle(i * MathF.Tau / 14f) * 700f, stunned: true, hp: 1e6f);
    for (int s = 1; s < SimConst.AbilitySlots; s++) run2.Hero.Hero!.Cooldowns[s] = s == 5 ? 0f : 99f;
    Play(run2, 3f);
    Check.Near(0f, run2.Hero.Hero!.Cooldowns[5], 0.001f, "skyfall held while it would hit one enemy");
  }

  private static void VanguardWadesIn()
  {
    var run = Arena("vanguard", Stream(10f, 160));
    int swinging = 0, ticks = 0;
    float minHp = 1f;
    Play(run, 40f, snap =>
    {
      ticks++;
      if (!run.Hero.Dead) minHp = MathF.Min(minHp, run.Hero.HpFraction);
      if (snap.TryGetUnit(run.Hero.Id, out var u) && u.ActionAbilityId == run.Hero.Hero!.Slots[0].Def.Id) swinging++;
    });
    int killed = run.Host.World.Director.HordeKilled;
    Check.True(killed > 200, $"cleaves through the stream (killed {killed})");
    Check.True(minHp > 0.2f, $"without being worn down (lowest {minHp:0.00})");
  }

  private static void StandsUpClear()
  {
    var run = Arena("marksman", Empty);
    var w = run.Host.World;
    var hero = run.Hero;
    var at = new Vector2(1200f, 1600f);
    hero.Position = at;
    for (int i = 0; i < 60; i++) Fodder(w, at + MathX.FromAngle(i * 2.4f) * (80f + 4f * i), stunned: true, hp: 1e6f);
    run.Bot.Fights = false;
    Play(run, 1.5f);
    hero.Position = at;
    Play(run, 0.1f);
    int before = w.CountUnits(at, 350f, Team.Players, hostile: true);
    Check.True(before > 20, $"a crowd around the fallen hero ({before})");
    w.Kill(hero, null, -1, default);
    Play(run, SimConst.RespawnSeconds + 1f);
    Check.False(hero.Dead, "stood up again");
    int after = w.CountUnits(hero.Position, 350f, Team.Players, hostile: true);
    Check.True(after < before / 3, $"away from the crowd ({after} enemies near, {before} where it fell)");
  }

  private static void CrowdMapQueries()
  {
    var snap = new Snapshot();
    var rng = new Rng(11);
    for (int i = 0; i < 3000; i++)
    {
      ref var u = ref snap.AddUnit();
      u.Id = SimConst.FodderIdBase + i;
      u.Team = Team.Enemies;
      u.Rank = i % 50 == 0 ? UnitRank.Trash : UnitRank.Fodder;
      u.Radius = 18f;
      u.Position = new Vector2(rng.Range(0f, 4800f), rng.Range(0f, 3200f));
      u.Action = UnitAction.Moving;
    }
    var map = new CrowdMap();
    map.Build(snap, 4800f, 3200f);
    Check.Equal(3000, map.Enemies);
    Check.Equal(60, map.OtherCount);
    var probe = new Vector2(2000f, 1500f);
    int brute = 0, nearest = -1;
    float best = float.MaxValue;
    Span<int> sectors = stackalloc int[8];
    int[] bruteSectors = new int[8];
    for (int i = 0; i < snap.UnitCount; i++)
    {
      var d = snap.Units[i].Position - probe;
      float len = d.Length();
      if (len <= 300f)
      {
        brute++;
        float a = MathF.Atan2(d.Y, d.X);
        if (a < 0f) a += MathF.Tau;
        bruteSectors[Math.Min(7, (int)(a / MathF.Tau * 8f))]++;
      }
      if (len - 18f < best)
      {
        best = len - 18f;
        nearest = i;
      }
    }
    Check.Equal(brute, map.CountCircle(snap, probe, 300f));
    Check.Equal(brute, map.Sectors(snap, probe, 300f, sectors));
    for (int k = 0; k < 8; k++) Check.Equal(bruteSectors[k], sectors[k], $"sector {k}");
    Check.Equal(nearest, map.Nearest(snap, probe, 5000f, out _));
    // Box counts cover whole cells: never fewer than the enemies inside the box.
    int inBox = 0;
    for (int i = 0; i < snap.UnitCount; i++)
      if (MathF.Abs(snap.Units[i].Position.X - probe.X) <= 200f && MathF.Abs(snap.Units[i].Position.Y - probe.Y) <= 200f) inBox++;
    Check.True(map.CountBox(probe, 200f) >= inBox, "box count covers the box");
  }

  // ---- doors ----

  private static void DoorVotes()
  {
    var doors = Enumerable.Range(0, 4).Select(_ => new DoorView()).ToList();
    // Two bots on different doors: the lower id keeps its door, the other joins it.
    doors[1].VoteMask = 1 << 0;
    doors[2].VoteMask = 1 << 1;
    Check.Equal(1, BotController.ConvergeDoor(doors, 0, 1));
    Check.Equal(1, BotController.ConvergeDoor(doors, 1, 2));
    // More votes beat a lower id.
    doors[2].VoteMask = (1 << 1) | (1 << 2);
    Check.Equal(2, BotController.ConvergeDoor(doors, 0, 1));
    Check.Equal(2, BotController.ConvergeDoor(doors, 1, 2));
    // Not standing in any door yet: counts itself for its own pick, joins a door with more.
    doors[1].VoteMask = 0;
    Check.Equal(2, BotController.ConvergeDoor(doors, 3, 0));

    // Every starting spread of 2-4 players over 2-4 doors settles on one door within two rounds,
    // with everyone deciding at once from the same votes (as bots do).
    for (int players = 2; players <= 4; players++)
    for (int doorCount = 2; doorCount <= 4; doorCount++)
    {
      int combos = (int)Math.Pow(doorCount, players);
      for (int combo = 0; combo < combos; combo++)
      {
        var choice = new int[players];
        for (int p = 0, c = combo; p < players; p++, c /= doorCount) choice[p] = c % doorCount;
        var view = Enumerable.Range(0, doorCount).Select(_ => new DoorView()).ToList();
        for (int round = 0; round < 3; round++)
        {
          foreach (var d in view) d.VoteMask = 0;
          for (int p = 0; p < players; p++) view[choice[p]].VoteMask |= 1 << p;
          var next = new int[players];
          for (int p = 0; p < players; p++) next[p] = BotController.ConvergeDoor(view, p, choice[p]);
          choice = next;
        }
        Check.True(choice.All(c => c == choice[0]), $"{players} players over {doorCount} doors, start {combo}: settled on one door");
      }
    }
  }

  // ---- cover ----

  /// <summary>
  /// A box corner with the hero alongside one face and a spot just round the corner (in range,
  /// no line of sight): the target the bot used to jitter at.
  /// </summary>
  private static bool FindCorner(RoomLayoutDef layout, out Vector2 heroAt, out Vector2 targetAt)
  {
    var geo = layout.Geometry;
    foreach (var o in layout.Obstacles)
    {
      if (o.Shape != ObstacleShape.Box || !o.BlocksProjectiles) continue;
      for (int corner = 0; corner < 4; corner++)
      for (int swap = 0; swap < 2; swap++)
      {
        float sx = (corner & 1) == 0 ? -1f : 1f, sy = (corner & 2) == 0 ? -1f : 1f;
        var tip = o.Center + new Vector2(sx * o.HalfSize.X, sy * o.HalfSize.Y);
        // u points out of the box past the face the hero stands beside, v along that face out past the corner.
        var u = swap == 0 ? new Vector2(sx, 0f) : new Vector2(0f, sy);
        var v = swap == 0 ? new Vector2(0f, sy) : new Vector2(sx, 0f);
        float faceLength = 2f * (swap == 0 ? o.HalfSize.Y : o.HalfSize.X), depth = 2f * (swap == 0 ? o.HalfSize.X : o.HalfSize.Y);
        if (faceLength < 280f || depth < 120f) continue;
        heroAt = tip + u * 260f - v * 220f;
        targetAt = tip - u * 80f + v * 75f;
        if (geo.IsBlocked(heroAt, 50f) || geo.IsBlocked(targetAt, 45f) || geo.IsBlocked(tip + (u + v) * 160f, 60f)) continue;
        if (geo.LineOfSight(heroAt, targetAt, 10f)) continue;
        return true;
      }
    }
    heroAt = targetAt = Vector2.Zero;
    return false;
  }

  private static void ShootsRoundCover()
  {
    foreach (var key in new[] { "mage", "marksman", "support" })
    {
      var run = Start(key, Empty, 3, l => FindCorner(l, out _, out _));
      FindCorner(run.Host.Layout!, out var heroAt, out var targetAt);
      var w = run.Host.World;
      w.Teleport(run.Hero, heroAt);
      var dummy = StunnedDummy(w, targetAt);
      int basic = Content.Heroes.Require(key).Abilities[0].Id;
      var events = new List<SimEvent>();
      run.Session.DrainEvents(events);
      events.Clear();
      Play(run, 4f);
      run.Session.DrainEvents(events);
      int hits = events.Count(e => e.Type == SimEventType.Damage && e.Target == dummy.Id && e.Def == basic);
      Check.True(hits >= 3, $"{key}: {hits} basic attacks landed in 4 s from behind the corner");
    }
  }

  // ---- objectives ----

  private static void HoldsSigil()
  {
    var run = Start("mage", Encounter("sigil"));
    var hook = run.Hook<HookEncounters.SigilHook>();
    int inside = 0, ticks = Play(run, HookEncounters.SigilHook.Deadline + 2f, snap =>
    {
      if (Vector2.Distance(run.Hero.Position, hook.Point) <= HookEncounters.SigilHook.Radius) inside++;
    });
    Check.True(hook.Done && !hook.Failed, $"charged in time ({hook.Progress:P0} after {ticks / 30f:0} s, {inside * 100 / Math.Max(1, ticks)}% of it on the sigil)");
  }

  private static void GuardsWardstone()
  {
    var report = new List<string>();
    int near = 0, attacked = 0, blindNear = 0, blindAttacked = 0;
    foreach (var key in new[] { "vanguard", "marksman", "mage", "support" })
    {
      (int Near, int Attacked) Run(bool objectives)
      {
        var run = Start(key, Encounter("wardstone"));
        run.Bot.UsesObjectives = objectives;
        var hook = run.Hook<HookEncounters.WardstoneHook>();
        var stone = run.Host.World.GetUnit(hook.StoneId)!;
        int by = 0, under = 0;
        // While something is at the stone, is the hero there too?
        Play(run, 120f, snap =>
        {
          if (hook.Lost) return;
          bool attackers = false;
          for (int i = 0; i < snap.UnitCount && !attackers; i++)
            attackers = snap.Units[i].Team == Team.Enemies && Vector2.Distance(snap.Units[i].Position, stone.Position) < 350f;
          if (!attackers) return;
          under++;
          if (Vector2.Distance(run.Hero.Position, stone.Position) < 600f) by++;
        });
        Check.True(run.Host.Phase != RunPhase.Combat, $"{key}: the room ends (stragglers hunted down)");
        if (objectives) Check.True(!hook.Lost, $"{key}: the wardstone stands");
        return (by, under);
      }
      var with = Run(true);
      var without = Run(false);
      near += with.Near;
      attacked += with.Attacked;
      blindNear += without.Near;
      blindAttacked += without.Attacked;
      report.Add($"{key} {with.Near * 100 / Math.Max(1, with.Attacked)}% (blind {without.Near * 100 / Math.Max(1, without.Attacked)}%)");
    }
    string summary = "by the stone while it is attacked: " + string.Join(", ", report);
    Check.True(near > attacked * 0.85f, summary);
    Check.True(near * blindAttacked > blindNear * attacked, "more than without the objective: " + summary);
  }

  private static void ChasesHoarders()
  {
    foreach (var key in new[] { "vanguard", "marksman", "mage", "support" })
    {
      var run = Start(key, Encounter("hoard"));
      var hook = run.Hook<HookEncounters.TreasureHook>();
      Play(run, HookEncounters.TreasureHook.Duration + 1f);
      Check.True(hook.Caught >= 3, $"{key}: caught {hook.Caught} of {HookEncounters.TreasureHook.Hoarders} before they escaped");
    }
  }

  private static void StopsCarriers()
  {
    int breaches = 0, blind = 0, total = 0;
    var report = new List<string>();
    foreach (var key in new[] { "vanguard", "marksman", "mage", "support" })
    {
      int Run(bool objectives)
      {
        var run = Start(key, Encounter("carriers"));
        run.Bot.UsesObjectives = objectives;
        var hook = run.Hook<HookEncounters.CarrierHook>();
        Play(run, 150f);
        Check.True(hook.Spawned == hook.Total, $"{key}: all carriers came");
        if (objectives) total += hook.Total;
        return hook.Breaches;
      }
      int with = Run(true), without = Run(false);
      breaches += with;
      blind += without;
      report.Add($"{key} {with} (blind {without})");
    }
    string summary = string.Join(", ", report);
    Check.True(breaches * 2 <= blind, $"going for the carriers at least halves the breaches: {summary}");
    Check.True(breaches * 4 <= total, $"at most a quarter of {total} carriers get through: {summary}");
  }

  // ---- hazards ----

  private static void AvoidsBeams()
  {
    foreach (var key in new[] { "marksman", "vanguard" })
    {
      var run = Start(key, Encounter("beams"));
      int inBeam = 0, beamTicks = 0;
      int ticks = Play(run, 60f, snap =>
      {
        bool any = false;
        for (int i = 0; i < snap.ZoneCount; i++)
        {
          ref readonly var z = ref snap.Zones[i];
          if (z.Team != Team.Enemies || z.Visual != ZoneVisual.Beam || z.TimeToTrigger > 0f) continue;
          any = true;
          if (z.Contains(run.Hero.Position, run.Hero.Radius)) inBeam++;
        }
        if (any) beamTicks++;
      });
      Check.True(beamTicks > 30 * 10, $"{key}: beams were live for {beamTicks / 30f:0} s");
      Check.True(inBeam < beamTicks * 0.04f, $"{key}: in a live beam {inBeam / 30f:0.0} s of {beamTicks / 30f:0} s");
    }
  }

  private static void StaysInsideRing()
  {
    foreach (var key in new[] { "vanguard", "mage" })
    {
      var run = Start(key, Encounter("closing"));
      var hook = run.Hook<HookEncounters.ClosingRingHook>();
      int inFire = 0, burning = 0;
      Play(run, 100f, snap =>
      {
        for (int i = 0; i < snap.ZoneCount; i++)
        {
          ref readonly var z = ref snap.Zones[i];
          if (z.Id != hook.RingId || z.TimeToTrigger > 0f) continue;
          burning++;
          if (z.Contains(run.Hero.Position, 0f)) inFire++;
        }
      });
      Check.True(burning > 30 * 20, $"{key}: the ring burned for {burning / 30f:0} s");
      Check.True(inFire < 30, $"{key}: stood in the fire for {inFire / 30f:0.0} s");
    }
  }

  private static void ReachesVerdictCircle()
  {
    foreach (var key in new[] { "mage", "vanguard", "support" })
    {
      var run = Start(key, Empty);
      var w = run.Host.World;
      var geo = run.Host.Layout!.Geometry;
      StunnedDummy(w, geo.NearestFree(run.Hero.Position + new Vector2(0f, 500f), 40f));
      for (int verdict = 0; verdict < 3 && run.Host.Phase == RunPhase.Combat; verdict++)
      {
        // Like the Gilded Sovereign's Final Verdict: everything but one circle 700-950 away is struck after 3.2 s.
        var hero = run.Hero;
        float radius = 300f - 50f * verdict;
        Vector2 safe = hero.Position;
        for (int attempt = 0; attempt < 32; attempt++)
        {
          var dir = MathX.FromAngle(attempt * 2.4f + verdict);
          var p = geo.NearestFree(geo.ClampToBounds(hero.Position + dir * (950f - 120f * (attempt % 3)), radius + 60f), 60f);
          if (Vector2.Distance(p, hero.Position) < 650f) continue;
          safe = p;
          break;
        }
        var room = w.Director.Context;
        var z = room.MakeHazard(ZoneShape.Ring, safe, Vector2.UnitX, 6000f, 3.2f, 150f, DamageType.Lightning);
        z.InnerRadius = radius;
        w.SpawnZone(in z);
        float hpBefore = hero.Hp;
        Play(run, 3.4f);
        Check.True(Vector2.Distance(hero.Position, safe) < radius, $"{key}: verdict {verdict + 1} found it {Vector2.Distance(hero.Position, safe):0} from the circle's centre (radius {radius:0})");
        Check.True(hero.Hp >= hpBefore - 1f, $"{key}: verdict {verdict + 1} missed ({hpBefore:0} -> {hero.Hp:0})");
        Play(run, 1.5f);
      }
    }
  }
}
