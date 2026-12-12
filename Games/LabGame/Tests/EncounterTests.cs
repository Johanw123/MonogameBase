using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Sim;
using static LabGame.Tests.CombatTests;
using SovereignHook0 = LabGame.Sim.BossEncounters.SovereignHook;

namespace LabGame.Tests;

/// <summary>Enemy behaviours, encounter hooks, bosses, party scaling and door generation.</summary>
public static class EncounterTests
{
  public static void Register(TestRunner t)
  {
    t.Add("bulwark: frontal guard blocks projectiles and front hits, not hits from behind or while stunned", FrontalGuard);
    t.Add("warded affix: far attacks are weakened, near ones are not", Warded);
    t.Add("bloat ooze splits into droplets on death, within the split caps", SplitOnDeath);
    t.Add("lashvine pair: tether beam hurts a hero on the line and breaks when a vine dies", Tether);
    t.Add("party scaling for 1-4 players", PartyScaling);
    t.Add("doors: distinct encounters, at most one hook room, no repeats in an act", Doors);
    t.Add("every act has 8+ standard encounters and 6+ new hook rooms", ActPoolsSize);
    t.Add("every combat and boss room finishes for 1 and 4 players, first and last room of the act (no dead-locks, caps hold, specials arrive)", NoDeadlocks);
    t.Add("horde curve: totals, alive caps and act ceilings grow with depth and party", HordeCurve);
    t.Add("horde alive caps hold when nobody kills anything (act ceilings included)", HordeCapsHold);
    t.Add("fodder rosters: five roles per act, distinct silhouettes, resistances work", FodderRosters);
    t.Add("ranged enemies are rare: marked shots only, a few per room, in few rooms", RangedRare);
    t.Add("one-sided and pincer hordes enter from their sides; pulses surge and ebb", HordeEntrySides);
    t.Add("boss rooms stream fodder in phases, under their caps, and stop with the boss", BossStreams);
    t.Add("holdout ends on time", HoldoutTimer);
    t.Add("treasure: caught hoarders pay gold; the rest escape on time", Treasure);
    t.Add("sigil: charges while held; fails safely at the deadline", Sigil);
    t.Add("wardstone: enemies go for it; losing it forfeits the reward but the room still ends", Wardstone);
    t.Add("sweeping beams: telegraphed, then turning beams that hurt", SweepingBeams);
    t.Add("revenant: reforms after death; the room ends without killing it", Revenant);
    t.Add("powder carriers: arrivals breach the gate, kills burst, room ends when all are dealt with", Carriers);
    t.Add("closing ring shrinks to its floor and stops", ClosingRing);
    t.Add("a cleared room's hook gets no more ticks", FinishStopsHook);
    t.Add("ash regent: crown at half health burns the edges; time enrage pulls the fire in", RegentPhases);
    t.Add("rootmaw: sinks at 55%, roots wound it, surfaces stunned; timeout surfaces anyway; mire enrage", RootmawPhases);
    t.Add("sovereign: mirror court shields it, collapse at a third, final verdict enrage", SovereignPhases);
    t.Add("a boss's death ends the room even with adds alive", BossDeathEndsRoom);
    t.Add("mender heals are capped on big targets", MenderCap);
    t.Add("shield bearers and banner carriers never park behind a corner", NoParking);
    t.Add("no allocations per tick with the new enemies, bosses and hooks", ZeroAllocation);
  }

  // ---- helpers ----

  private static Unit Hero(World w, Vector2 pos, string key = "marksman", int player = 0)
  {
    var def = Content.Heroes.Require(key);
    var hero = w.SpawnHero(player, def, pos);
    BuildCalc.ApplyToHero(hero, new PlayerBuild { HeroId = def.Id });
    return hero;
  }

  /// <summary>A room running <paramref name="e"/> with harmless enemies and idle heroes at the starts.</summary>
  private static World Room(EncounterDef e, int players, out List<Unit> heroes, ulong seed = 7, int act = 0, RoomLayoutDef? layout = null, int depth = 1)
  {
    if (act == 0) act = e.MinAct;
    var w = new World(seed);
    var lay = layout ?? (e.Layouts is { Length: > 0 } l ? l[0] : RoomLayouts.OpenCourt);
    w.LoadRoom(lay);
    heroes = new List<Unit>();
    for (int i = 0; i < players; i++)
      heroes.Add(Hero(w, lay.PlayerStarts[i % lay.PlayerStarts.Length], i % 2 == 0 ? "marksman" : "vanguard", i));
    w.EnemyHpMult = GameHost.EnemyHpScale(act, depth, players);
    w.EnemyDamageMult = 0f;
    w.Director.Begin(e, act, players, depth);
    return w;
  }

  private static void KillEnemies(World w, Func<Unit, bool>? keep = null)
  {
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (u.Team != Team.Enemies || !u.Active || u.Dead || !u.Targetable) continue;
      if (keep != null && keep(u)) continue;
      w.Kill(u, null, -1, default);
    }
  }

  private static int Alive(World w, EnemyDef def)
  {
    int n = 0;
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
      if (units[i].EnemyDef == def && units[i].Active && !units[i].Dead) n++;
    return n;
  }

  private static Unit? First(World w, EnemyDef def)
  {
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
      if (units[i].EnemyDef == def && units[i].Active && !units[i].Dead) return units[i];
    return null;
  }

  private static int Ticks(float seconds) => (int)MathF.Ceiling(seconds * SimConst.TicksPerSecond);

  private static void Run(World w, float seconds)
  {
    for (int i = 0, n = Ticks(seconds); i < n; i++) w.Step();
  }

  /// <summary>Steps until <paramref name="done"/> or the time runs out; returns the seconds taken (or -1).</summary>
  private static float RunUntil(World w, float seconds, Func<bool> done, Action? each = null)
  {
    for (int i = 0, n = Ticks(seconds); i < n; i++)
    {
      each?.Invoke();
      w.Step();
      if (done()) return (i + 1) * SimConst.TickSeconds;
    }
    return -1f;
  }

  private static HitSpec PlayerHit(float damage, Vector2 origin) => new()
  {
    Damage = damage,
    Type = DamageType.Physical,
    Flags = HitFlags.NoCrit,
    SourcePlayer = 0,
    SourceTeam = Team.Players,
    AbilityId = -1,
    KnockOrigin = origin,
  };

  private static ProjectileSpec Arrow() => new()
  {
    Speed = 1200f,
    Range = 3000f,
    Radius = 10f,
    Visual = ProjectileVisual.Arrow,
    Hit = new HitSpec { Damage = 10f, Type = DamageType.Physical, Flags = HitFlags.NoCrit, SourcePlayer = 0, SourceTeam = Team.Players, AbilityId = -1 },
  };

  // ---- enemy behaviours ----

  private static void FrontalGuard()
  {
    var w = EmptyWorld();
    var b = w.SpawnEnemy(BastionEnemies.Bulwark, new Vector2(2000, 1000), applyRoomAffixes: false);
    b.MaxHp = b.Hp = 10000f;
    Settle(w, 60);
    var front = -Vector2.UnitX;

    bool absorbed = false;
    b.Facing = front;
    w.SpawnProjectile(Arrow(), new Vector2(1500, 1000), Vector2.UnitX);
    for (int i = 0; i < 40; i++)
    {
      b.Facing = front;
      w.Step();
      foreach (var e in w.Events)
        if (e.Type == SimEventType.ProjectileHit && e.Target == b.Id && (e.Flags & SimEventFlags.Absorbed) != 0) absorbed = true;
    }
    Check.True(absorbed, "a projectile into the shield is absorbed");
    Check.Equal(b.MaxHp, b.Hp, "no damage through the shield");

    w.SpawnProjectile(Arrow(), new Vector2(2500, 1000), -Vector2.UnitX);
    for (int i = 0; i < 40; i++)
    {
      b.Facing = front;
      w.Step();
    }
    Check.True(b.Hp < b.MaxHp, "a projectile from behind hurts");

    b.Hp = b.MaxHp;
    float fromFront = w.ApplyHit(b, PlayerHit(100f, b.Position + front * 300f), null);
    float fromBack = w.ApplyHit(b, PlayerHit(100f, b.Position - front * 300f), null);
    Check.Near(100f * (1f - BastionEnemies.Bulwark.GuardReduction), fromFront, 0.5f, "front hits are reduced");
    Check.Near(100f, fromBack, 0.5f, "back hits are not");
    float centred = w.ApplyHit(b, PlayerHit(100f, b.Position + front * 10f), null);
    Check.Near(100f, centred, 0.5f, "an area centred on it is not blocked");

    w.ApplyStatus(b, StatusType.Stun, 2f, 1f, 0);
    float stunned = w.ApplyHit(b, PlayerHit(100f, b.Position + front * 300f), null);
    Check.Near(100f, stunned, 0.5f, "a stunned bulwark drops its guard");

    // Enough guarded hits in a row stagger it: the guard drops for a moment.
    var w2 = EmptyWorld();
    var c = w2.SpawnEnemy(BastionEnemies.Bulwark, new Vector2(2000, 1000), applyRoomAffixes: false);
    c.MaxHp = c.Hp = 10000f;
    Settle(w2, 60);
    c.Facing = front;
    for (int i = 0; i < BastionEnemies.Bulwark.GuardBreakHits - 1; i++) w2.ApplyHit(c, PlayerHit(10f, c.Position + front * 300f), null);
    Check.False(c.IsStunned, "holds until the last straw");
    w2.ApplyHit(c, PlayerHit(10f, c.Position + front * 300f), null);
    Check.True(c.IsStunned, "buckles");
    Check.Near(100f, w2.ApplyHit(c, PlayerHit(100f, c.Position + front * 300f), null), 0.5f, "open while staggered");
  }

  private static void Warded()
  {
    var w = EmptyWorld();
    w.RoomAffixes = EliteAffix.Warded;
    var u = w.SpawnEnemy(TrashEnemies.StonehideBrute, new Vector2(2000, 1000), applyRoomAffixes: true);
    u.MaxHp = u.Hp = 10000f;
    Settle(w, 40);
    Check.True((u.Affixes & EliteAffix.Warded) != 0);
    float far = w.ApplyHit(u, PlayerHit(100f, u.Position + new Vector2(-900f, 0f)), null);
    float near = w.ApplyHit(u, PlayerHit(100f, u.Position + new Vector2(-200f, 0f)), null);
    Check.True(far < 60f, $"far hit weakened ({far})");
    Check.True(near > 95f, $"near hit full ({near})");
  }

  private static void SplitOnDeath()
  {
    var w = EmptyWorld();
    var ooze = w.SpawnEnemy(MireEnemies.BloatOoze, new Vector2(2000, 1000), applyRoomAffixes: false);
    Settle(w, 40);
    w.Kill(ooze, null, -1, default);
    Check.Equal(3, Alive(w, MireEnemies.OozeDroplet), "three droplets");
    var quiet = w.SpawnEnemy(MireEnemies.BloatOoze, new Vector2(1000, 1000), applyRoomAffixes: false);
    Settle(w, 40);
    w.Kill(quiet, null, -1, default, quiet: true);
    Check.Equal(3, Alive(w, MireEnemies.OozeDroplet), "a quiet removal does not split");

    // Children cap.
    for (int i = Alive(w, MireEnemies.OozeDroplet); i < EnemyAbilities.MaxSplitChildren - 1; i++)
      w.SpawnEnemy(MireEnemies.OozeDroplet, new Vector2(300 + 50 * i, 300), applyRoomAffixes: false);
    var capped = w.SpawnEnemy(MireEnemies.BloatOoze, new Vector2(2000, 1500), applyRoomAffixes: false);
    Settle(w, 40);
    w.Kill(capped, null, -1, default);
    Check.Equal(EnemyAbilities.MaxSplitChildren, Alive(w, MireEnemies.OozeDroplet), "split stops at the children cap");

    // Room cap.
    var w2 = EmptyWorld();
    for (int i = 0; i < EnemyAbilities.MaxEnemiesForSplits; i++)
      w2.SpawnEnemy(TrashEnemies.ShardSentinel, new Vector2(200 + 60 * (i % 50), 200 + 300 * (i / 50)), applyRoomAffixes: false);
    var last = w2.SpawnEnemy(MireEnemies.BloatOoze, new Vector2(2000, 1500), applyRoomAffixes: false);
    Settle(w2, 40);
    w2.Kill(last, null, -1, default);
    Check.Equal(0, Alive(w2, MireEnemies.OozeDroplet), "no split in a full room");
  }

  private static void Tether()
  {
    var w = EmptyWorld();
    var hero = Hero(w, new Vector2(2000, 1000));
    var a = w.SpawnEnemy(MireEnemies.Lashvine, new Vector2(1600, 1000), applyRoomAffixes: false);
    var b = w.SpawnEnemy(MireEnemies.Lashvine, new Vector2(2400, 1000), applyRoomAffixes: false);
    a.MaxHp = a.Hp = b.MaxHp = b.Hp = 5000f;
    a.BaseMoveSpeed = b.BaseMoveSpeed = 0f;
    int tether = Content.Abilities.Require("lashvine.tether").Id;
    Zone? beam = null;
    float hp0 = hero.Hp;
    RunUntil(w, 6f, () =>
    {
      beam = null;
      foreach (var z in w.Zones)
        if (z.Alive && z.AbilityId == tether && z.Visual == ZoneVisual.Beam) beam = z;
      return beam != null;
    });
    Check.True(beam != null, "the pair links a live beam");
    hp0 = hero.Hp;
    Run(w, 1f);
    Check.True(hero.Hp < hp0, "a hero on the line is hurt");
    w.Kill(b, null, -1, default);
    Run(w, 0.2f);
    bool any = false;
    foreach (var z in w.Zones)
      if (z.Alive && z.AbilityId == tether) any = true;
    Check.False(any, "the beam breaks when a vine dies");
  }

  // ---- scaling and doors ----

  private static void PartyScaling()
  {
    Check.Near(1f, EnemyScaling.PlayerHp(UnitRank.Trash, 1), 1e-6f);
    Check.True(EnemyScaling.PlayerHp(UnitRank.Boss, 1) < 1f, "bosses are trimmed for a solo hero");
    Check.Near(4.3f, EnemyScaling.PlayerHp(UnitRank.Boss, 4), 0.01f);
    Check.True(EnemyScaling.PlayerHp(UnitRank.Captain, 1) < 1f, "captains are trimmed for a solo hero");
    Check.Near(3.7f, EnemyScaling.PlayerHp(UnitRank.Captain, 4), 0.01f);
    for (int n = 2; n <= 4; n++)
    {
      Check.True(EnemyScaling.PlayerHp(UnitRank.Trash, n) > EnemyScaling.PlayerHp(UnitRank.Trash, n - 1));
      Check.True(EnemyScaling.PlayerHp(UnitRank.Captain, n) >= EnemyScaling.PlayerHp(UnitRank.Trash, n), "captains scale at least like trash");
      Check.True(EnemyScaling.PlayerHp(UnitRank.Boss, n) >= EnemyScaling.PlayerHp(UnitRank.Captain, n), "bosses scale most");
      Check.True(EnemyScaling.TrashCount(10, n) > EnemyScaling.TrashCount(10, n - 1));
      Check.True(EnemyScaling.PlayerCooldown(n) < EnemyScaling.PlayerCooldown(n - 1));
      Check.True(EnemyScaling.PlayerDamage(n) > EnemyScaling.PlayerDamage(n - 1));
      Check.Near(EnemyScaling.PlayerHp(UnitRank.Trash, n), GameHost.EnemyHpScale(1, 1, n), 1e-5f);
      // Trash hp to chew through per hero rises gently with party size (a party's damage stacks
      // and it loses less time to dodging and dying), but never runs away from solo.
      float perHero = EnemyScaling.PlayerHp(UnitRank.Trash, n) * EnemyScaling.TrashCount(100, n) / 100f / n;
      Check.InRange(0.85f, 1.3f, perHero, $"trash work per hero at {n} players");
      Check.True(EnemyScaling.PlayerDamage(n) >= 1f, "a party takes full-strength hits (solo is discounted)");
    }
    Check.True(EnemyScaling.PlayerDamage(1) < 1f, "solo is discounted: it takes every hit");
    Check.False(EnemyScaling.AffixFits(EliteAffix.Juggernaut, EliteAffix.Shielded), "two bulk affixes never stack");
    Check.False(EnemyScaling.AffixFits(EliteAffix.Warded, EliteAffix.Juggernaut));
    Check.False(EnemyScaling.AffixFits(EliteAffix.Hasted, EliteAffix.Hasted));
    Check.True(EnemyScaling.AffixFits(EliteAffix.Juggernaut, EliteAffix.Hasted));
    Check.True(EnemyScaling.AffixFits(EliteAffix.None, EliteAffix.Shielded));
    Check.Equal(10, EnemyScaling.TrashCount(10, 1));
    Check.Equal(10 + (int)MathF.Round(10 * EnemyScaling.TrashPerExtraPlayer * 3), EnemyScaling.TrashCount(10, 4));

    // Captains and bosses get their extra party hp on arrival.
    var w = new World(3);
    w.LoadRoom(RoomLayouts.OpenCourt);
    w.EnemyHpMult = GameHost.EnemyHpScale(1, 1, 4);
    w.Director.Begin(StandardEncounters0(), 1, 4);
    var trash = w.Director.Context.SpawnNow(TrashEnemies.Gnawer, new Vector2(500, 500));
    var captain = w.Director.Context.SpawnNow(CaptainEnemies.Emberseer, new Vector2(900, 500));
    Check.Near(TrashEnemies.Gnawer.MaxHp * w.EnemyHpMult, trash.MaxHp, 0.5f);
    Check.Near(CaptainEnemies.Emberseer.MaxHp * EnemyScaling.ActHp(1) * EnemyScaling.PlayerHp(UnitRank.Captain, 4), captain.MaxHp, 0.5f);
    Check.Near(1f / EnemyScaling.PlayerCooldown(1), 1f, 1e-6f);
    Check.Near(EnemyScaling.PlayerCooldown(4), w.Director.EnemyCooldownMult, 1e-6f);
  }

  private static EncounterDef StandardEncounters0() => Content.Encounters.Require("ashtide");

  private static void Doors()
  {
    var picks = new List<EncounterDef>();
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      var pool = new List<EncounterDef>();
      Content.EncountersFor(RoomKind.Combat, act, pool);
      var rng = new Rng((ulong)(100 + act));
      for (int trial = 0; trial < 300; trial++)
      {
        DoorRules.PickEncounters(rng, pool, null, 4, picks);
        Check.Equal(4, picks.Count);
        int hooks = 0;
        for (int i = 0; i < picks.Count; i++)
        {
          if (picks[i].Hook != null) hooks++;
          Check.True(picks[i].MinAct <= act && act <= picks[i].MaxAct, "act-appropriate");
          for (int j = 0; j < i; j++) Check.True(picks[i] != picks[j], $"duplicate door {picks[i].Key}");
        }
        Check.True(hooks <= DoorRules.MaxHookDoors, "at most one hook room");
      }
      // Rooms already played this act are not offered again while enough others remain.
      var played = new List<string>();
      for (int i = 0; i < 6; i++) played.Add(pool[i].Key);
      for (int trial = 0; trial < 100; trial++)
      {
        DoorRules.PickEncounters(rng, pool, played, 4, picks);
        foreach (var p in picks) Check.False(played.Contains(p.Key), $"replayed {p.Key}");
      }
    }
    // A pool smaller than the door count repeats only what it must.
    var small = new List<EncounterDef> { Content.Encounters.Require("ashtide"), Content.Encounters.Require("mitestorm"), Content.Encounters.Require("slagwall") };
    DoorRules.PickEncounters(new Rng(1), small, null, 4, picks);
    Check.Equal(4, picks.Count);
    foreach (var e in small) Check.True(picks.Contains(e), "every encounter of a small pool is offered");

    // In a live run.
    for (ulong seed = 1; seed <= 5; seed++)
    {
      var host = FlowTests.StartSolo(seed, "vanguard", out _);
      var doors = host.RunView.Doors;
      for (int i = 0; i < doors.Count; i++)
        for (int j = 0; j < i; j++) Check.True(doors[i].EncounterId != doors[j].EncounterId, "live doors are distinct");
    }
  }

  private static void ActPoolsSize()
  {
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      var pool = new List<EncounterDef>();
      Content.EncountersFor(RoomKind.Combat, act, pool);
      int standard = 0, hooks = 0;
      foreach (var e in pool)
      {
        if (e.Hook == null) standard++;
        else hooks++;
      }
      Check.True(standard >= 8, $"act {act}: {standard} standard encounters");
      Check.True(hooks >= 8, $"act {act}: {hooks} hook encounters (holdout, hazard + 6 new)");
      var bosses = new List<EncounterDef>();
      Content.EncountersFor(RoomKind.Boss, act, bosses);
      Check.Equal(1, bosses.Count, $"act {act} boss");
    }
  }

  // ---- hooks ----

  private static void NoDeadlocks()
  {
    var seen = new HashSet<EnemyDef>();
    foreach (var e in Content.Encounters.All)
    {
      // Test hordes (out of the door pools) have their own tests in HordeTests.
      if (e.Kind is not (RoomKind.Combat or RoomKind.Boss) || !e.InDoorPools) continue;
      foreach (int players in new[] { 1, 4 })
      {
        // Solo in the act's first room, four players in its last.
        int depth = players == 1 ? 1 : 4;
        var w = Room(e, players, out _, seed: (ulong)(e.Id * 13 + players), depth: depth);
        bool timed = w.Director.Hook is HookEncounters.HoldoutHook or HookEncounters.SigilHook;
        int peakFodder = 0, peakOthers = 0, tick = 0;
        seen.Clear();
        float t = RunUntil(w, 240f, () => w.Director.IsComplete, () =>
        {
          if (++tick % 8 == 0)
          {
            var units = w.Units;
            for (int i = 0; i < units.Count; i++)
              if (units[i].EnemyDef != null && units[i].Active) seen.Add(units[i].EnemyDef!);
            KillEnemies(w);
          }
          peakFodder = Math.Max(peakFodder, w.FodderCount);
          peakOthers = Math.Max(peakOthers, w.AliveEnemyCount(false) - w.FodderCount);
        });
        string what = $"{e.Key} with {players} players in room {depth}";
        Check.True(t >= 0f, $"{what} never finished");
        Check.True(peakOthers <= 30, $"{what} peaked at {peakOthers} non-horde enemies");
        Check.True(peakFodder <= EnemyScaling.HordeAliveCeiling(e.MinAct), $"{what} peaked at {peakFodder} horde enemies");
        if (e.Horde == null) continue;
        Check.True(w.Director.HordeMaxAlive <= EnemyScaling.HordeAliveCeiling(e.MinAct), $"{what}: alive cap {w.Director.HordeMaxAlive}");
        // The timed hooks (holdout, sigil) end before the stream does; everything else spawns all of it.
        if (!timed)
          Check.Equal(w.Director.HordeTotal, w.Director.HordeSpawned, $"{what}: the whole horde came");
        foreach (var s in e.Horde.Specials)
          if (!timed)
            Check.True(seen.Contains(s.Enemy), $"{what}: special {s.Enemy.Key} arrived");
        // Every kind the door promises in numbers shows up.
        foreach (var r in e.Roster)
          if (!timed && r.Enemy.Rank == UnitRank.Fodder && r.Count >= 10) Check.True(seen.Contains(r.Enemy), $"{what}: {r.Enemy.Key} in the crowd");
      }
    }
  }

  private static void HordeCurve()
  {
    var w = new World(3);
    w.LoadRoom(RoomLayouts.Ashfield);
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      var e = Content.Encounters.Require(act == 1 ? "ashtide" : act == 2 ? "boghorde" : "legion");
      Check.Equal(EnemyScaling.HordeBaseTotal(act), e.Horde!.Total, $"act {act} base total");
      int previous = 0, previousCap = 0;
      for (int depth = 1; depth <= 4; depth++)
      {
        w.Director.Begin(e, act, 1, depth);
        int total = w.Director.HordeTotal, cap = w.Director.HordeMaxAlive;
        Check.True(total > previous && cap >= previousCap, $"act {act} room {depth}: grows ({total}, {cap})");
        Check.True(cap <= EnemyScaling.HordeAliveCeiling(act));
        previous = total;
        previousCap = cap;
        w.Director.Begin(e, act, 4, depth);
        Check.True(w.Director.HordeTotal > total * 2, $"act {act} room {depth}: four players meet a much bigger crowd");
        Check.True(w.Director.HordeMaxAlive >= cap && w.Director.HordeMaxAlive <= EnemyScaling.HordeAliveCeiling(act));
      }
      w.Director.Begin(e, act, 1, 4);
      int last = w.Director.HordeTotal;
      int[] lo = { 0, 500, 1100, 2050 }, hi = { 0, 600, 1300, 2450 };
      Check.InRange(lo[act], hi[act], last, $"act {act} last room total");
    }
    // Fixed test hordes ignore the curve.
    w.Director.Begin(Content.Encounters.Require("test.horde300"), 3, 1, 4);
    Check.Equal(300, w.Director.HordeTotal);
    // Fodder hp does not grow with the party; other ranks do. Fodder hp grows far less with the act than other enemies'.
    Check.Near(1f, EnemyScaling.PlayerHp(UnitRank.Fodder, 4), 1e-6f);
    for (int act = 2; act <= SimConst.Acts; act++)
      Check.True(EnemyScaling.FodderHp(act, 4) < EnemyScaling.ActHp(act) * EnemyScaling.DepthHp(4) * 0.75f, $"act {act}: fodder stay soft");
    Check.True(EnemyScaling.PlayerHp(UnitRank.Trash, 4) > 1.5f);
  }

  private static void HordeCapsHold()
  {
    // The biggest crowd of each act, last room, four players, nobody fighting back.
    foreach (var key in new[] { "rabble", "risingmire", "fallenbastion" })
    {
      var e = Content.Encounters.Require(key);
      var w = Room(e, 4, out var heroes, depth: 4);
      foreach (var h in heroes) w.ApplyStatus(h, StatusType.Invulnerable, 1000f, 1f, h.Id);
      int cap = w.Director.HordeMaxAlive, peak = 0;
      Check.True(cap <= EnemyScaling.HordeAliveCeiling(e.MinAct), $"{key}: cap {cap}");
      float t = RunUntil(w, 120f, () => w.Director.HordeAlive >= cap, () => peak = Math.Max(peak, w.Director.HordeAlive));
      Check.True(t >= 0f, $"{key}: the crowd reaches its cap ({w.Director.HordeAlive}/{cap})");
      Run(w, 3f);
      Check.True(w.Director.HordeAlive <= cap && w.FodderCount <= EnemyScaling.HordeAliveCeiling(e.MinAct) + 40,
        $"{key}: {w.Director.HordeAlive} alive, cap {cap}");
      Check.True(w.Director.HordeSpawned < w.Director.HordeTotal, $"{key}: the rest waits");
    }
  }

  /// <summary>Contrast ratio of two RGBA colours by relative luminance (1 = same, 21 = black on white).</summary>
  private static float Contrast(uint a, uint b)
  {
    static float Lin(uint c)
    {
      float v = c / 255f;
      return v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
    }
    static float Lum(uint rgba) => 0.2126f * Lin((rgba >> 24) & 0xFF) + 0.7152f * Lin((rgba >> 16) & 0xFF) + 0.0722f * Lin((rgba >> 8) & 0xFF);
    float la = Lum(a), lb = Lum(b);
    return (MathF.Max(la, lb) + 0.05f) / (MathF.Min(la, lb) + 0.05f);
  }

  private static void FodderRosters()
  {
    var shapes = new HashSet<(ShapeHint, uint)>();
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      var f = FodderEnemies.For(act);
      var all = new[] { f.Walker, f.Swarmer, f.Bruiser, f.Sprinter, f.Striker };
      foreach (var d in all)
      {
        Check.Equal(UnitRank.Fodder, d.Rank, d.Key);
        Check.True(shapes.Add((d.Shape, d.Color)), $"{d.Key} looks like another fodder");
        // Every body reads against every floor by its fill, not only its outline (2:1 contrast or better).
        foreach (var layout in Content.Layouts.All)
          Check.True(Contrast(d.Color, layout.FloorColor) >= 2f, $"{d.Key} on {layout.Key}: contrast {Contrast(d.Color, layout.FloorColor):0.00}");
      }
      Check.True(f.Swarmer.MoveSpeed > f.Walker.MoveSpeed + 80f && f.Swarmer.MaxHp < f.Walker.MaxHp * 0.5f, $"act {act} swarmer");
      Check.True(f.Bruiser.MaxHp >= f.Walker.MaxHp * 3.5f && f.Bruiser.Mass >= 1.8f && f.Bruiser.MoveSpeed < f.Walker.MoveSpeed, $"act {act} bruiser");
      Check.True(f.Bruiser.Radius >= f.Walker.Radius + 8f, $"act {act} bruiser silhouette");
      Check.True(f.Sprinter.MaxHp <= 1f && f.Sprinter.MoveSpeed >= 330f, $"act {act} sprinter");
      Check.True(f.Striker.ContactDamage >= 2.5f * f.Walker.ContactDamage && f.Striker.ContactCooldown >= 2.5f, $"act {act} striker");
      // Every door horde of the act uses its own act's bodies.
      foreach (var e in Content.Encounters.All)
        if (e.InDoorPools && e.MinAct == act && e.Horde != null)
          foreach (var m in e.Horde.Mix) Check.True(Array.IndexOf(all, m.Enemy) >= 0, $"{e.Key} uses {m.Enemy.Key}");
    }
    // Resistances: the resisted type is cut by the enemy's Resist, the others are not.
    var w = new World(4);
    w.LoadRoom(RoomLayouts.OpenCourt);
    var peat = w.SpawnEnemy(FodderEnemies.Mire.Bruiser, new Vector2(1500, 1000), applyRoomAffixes: false);
    Run(w, 0.5f);
    var hit = PlayerHit(40f, new Vector2(1400, 1000));
    hit.Type = DamageType.Fire;
    float hp = peat.Hp;
    w.ApplyHit(peat, hit, null);
    Check.Near(40f * (1f - FodderEnemies.Mire.Bruiser.Resist), hp - peat.Hp, 0.01f, "fire is cut on a peat hulk");
    hit.Type = DamageType.Cold;
    hp = peat.Hp;
    w.ApplyHit(peat, hit, null);
    Check.Near(40f, hp - peat.Hp, 0.01f, "cold is not");
    var ironclad = w.SpawnEnemy(FodderEnemies.Gilded.Bruiser, new Vector2(1700, 1000), applyRoomAffixes: false);
    Run(w, 0.5f);
    hit.Type = DamageType.Physical;
    hp = ironclad.Hp;
    w.ApplyHit(ironclad, hit, null);
    Check.Near(40f * (1f - FodderEnemies.Gilded.Bruiser.Resist), hp - ironclad.Hp, 0.01f, "physical is cut on an ironclad");
  }

  private static void RangedRare()
  {
    var shooters = new HashSet<EnemyDef> { MireEnemies.SporeMortar, BastionEnemies.Longshot, CaptainEnemies.Emberseer, CaptainEnemies.Sporemother };
    var cut = new[] { TrashEnemies.BileLobber, TrashEnemies.ShardSentinel, TrashEnemies.MenderWisp };
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      int rooms = 0;
      foreach (var e in Content.Encounters.All)
      {
        if (!e.InDoorPools || e.MinAct != act || e.Kind != RoomKind.Combat) continue;
        foreach (var c in cut)
          foreach (var r in e.Roster) Check.True(r.Enemy != c, $"{e.Key} still has {c.Key}");
        int n = 0;
        foreach (var r in e.Roster)
          if (shooters.Contains(r.Enemy)) n += r.Count;
        Check.True(n <= 3, $"{e.Key}: {n} shooters");
        if (n > 0) rooms++;
      }
      Check.True(rooms <= 2, $"act {act}: shooters in {rooms} rooms");
    }
  }

  private static void HordeEntrySides()
  {
    var e = Content.Encounters.Require("cindersurge");
    Check.Equal(HordeEntry.OneSide, e.Horde!.Entry);
    var w = Room(e, 1, out var heroes);
    float minX = float.MaxValue, maxX = 0f, minY = float.MaxValue, maxY = 0f;
    int tick = 0;
    RunUntil(w, 20f, () => false, () =>
    {
      if (++tick % 4 != 0) return;
      var units = w.Units;
      for (int i = 0; i < units.Count; i++)
      {
        var u = units[i];
        if (u.Rank != UnitRank.Fodder || !u.Active || u.Dead || u.Action != UnitAction.Spawning) continue;
        minX = MathF.Min(minX, u.Position.X);
        maxX = MathF.Max(maxX, u.Position.X);
        minY = MathF.Min(minY, u.Position.Y);
        maxY = MathF.Max(maxY, u.Position.Y);
      }
      KillEnemies(w);
    });
    // Fresh arrivals all along one wall: a thin band in x or in y.
    Check.True(maxX - minX < 400f || maxY - minY < 400f, $"one side ({minX:0}-{maxX:0}, {minY:0}-{maxY:0})");

    // Pulses: average pace about the same, but surging and ebbing.
    var h = new HordeDef { StartRate = 10f, PeakRate = 10f, PulseSeconds = 10f };
    Check.Near(10f * HordeDef.PulseSurge, h.RateAt(1f), 1e-4f);
    Check.Near(10f * h.PulseQuiet, h.RateAt(8f), 1e-4f);
    float avg = HordeDef.PulseSurgeShare * HordeDef.PulseSurge + (1f - HordeDef.PulseSurgeShare) * h.PulseQuiet;
    Check.InRange(0.9f, 1.1f, avg, "pulses keep about the same average pace");
  }

  private static void BossStreams()
  {
    foreach (var e in new[] { BossEncounters.ThroneOfAsh, BossEncounters.RootmawHollow, BossEncounters.GildedThrone })
    {
      int act = e.MinAct;
      var w = Room(e, 2, out var heroes);
      foreach (var h in heroes) w.ApplyStatus(h, StatusType.Invulnerable, 1000f, 1f, h.Id);
      var hook = (BossEncounters.BossHook)w.Director.Hook!;
      Run(w, BossEncounters.BossHook.StreamDelay - 1f);
      Check.Equal(0, w.FodderCount, $"{e.Key}: no stream at first");
      Run(w, 25f);
      var boss = w.GetUnit(hook.BossId)!;
      int cap1 = BossEncounters.BossHook.StreamCap(act, 2, boss);
      Check.True(w.FodderCount > 0 && w.FodderCount <= cap1, $"{e.Key}: phase 1 stream {w.FodderCount}/{cap1}");
      boss.Hp = boss.MaxHp * 0.3f;
      Run(w, 1f);
      int cap3 = BossEncounters.BossHook.StreamCap(act, 2, boss);
      Check.True(cap3 > cap1, $"{e.Key}: later phases stream more");
      int peak = 0, capMax = cap3;
      RunUntil(w, 40f, () => false, () =>
      {
        peak = Math.Max(peak, w.FodderCount);
        capMax = Math.Max(capMax, BossEncounters.BossHook.StreamCap(act, 2, boss));
      });
      Check.True(peak > cap1 && peak <= capMax, $"{e.Key}: later stream {peak} (caps {cap1}, {capMax})");
      w.Kill(boss, null, -1, default);
      float t = RunUntil(w, 3f, () => w.Director.IsComplete);
      Check.True(t >= 0f && w.FodderCount == 0, $"{e.Key}: the stream ends with the boss");
    }
  }

  private static void HoldoutTimer()
  {
    var w = Room(HookEncounters.Holdout, 2, out _);
    int total = w.Director.HordeTotal;
    float t = RunUntil(w, 60f, () => w.Director.IsComplete);
    Check.InRange(HookEncounters.HoldoutHook.Duration - 0.1f, HookEncounters.HoldoutHook.Duration + 0.2f, t);
    Check.True(w.FodderCount == 0, "the rest vanish");
    Check.True(w.Director.HordeSpawned < total, $"the timer ends the room, not the crowd ({w.Director.HordeSpawned}/{total})");
  }

  private static void Treasure()
  {
    var w = Room(HookEncounters.Hoard, 1, out _);
    var hook = (HookEncounters.TreasureHook)w.Director.Hook!;
    Run(w, 2f);
    Check.Equal(HookEncounters.TreasureHook.Hoarders, Alive(w, HookEnemies.Hoarder));
    float t = RunUntil(w, 90f, () => w.Director.IsComplete, () => KillEnemies(w));
    Check.True(t >= 0f && t < 45f, $"cleared with the crowd ({t:0} s)");
    Check.Equal(HookEncounters.TreasureHook.Hoarders, hook.Caught);
    Check.Equal(HookEncounters.TreasureHook.Hoarders * HookEncounters.TreasureHook.GoldPerHoarder(1), w.Director.BonusGold);

    w = Room(HookEncounters.Hoard, 1, out _);
    hook = (HookEncounters.TreasureHook)w.Director.Hook!;
    Run(w, HookEncounters.TreasureHook.Duration + 0.5f);
    Check.True(hook.Escaped);
    Check.Equal(0, Alive(w, HookEnemies.Hoarder), "the hoarders got away");
    t = RunUntil(w, 30f, () => w.Director.IsComplete, () => KillEnemies(w));
    Check.True(t >= 0f, "guards still end the room");
    Check.Equal(0, w.Director.BonusGold);
  }

  private static void Sigil()
  {
    var w = Room(HookEncounters.Sigil, 1, out var heroes);
    var hook = (HookEncounters.SigilHook)w.Director.Hook!;
    float t = RunUntil(w, 120f, () => w.Director.IsComplete, () =>
    {
      w.Teleport(heroes[0], hook.Point);
      KillEnemies(w);
    });
    Check.InRange(HookEncounters.SigilHook.FillSeconds - 1f, HookEncounters.SigilHook.FillSeconds + 2f, t, "fills in about the fill time");
    Check.False(hook.Failed);
    Check.False(w.Director.RewardForfeited);

    w = Room(HookEncounters.Sigil, 4, out _);
    hook = (HookEncounters.SigilHook)w.Director.Hook!;
    t = RunUntil(w, 200f, () => w.Director.IsComplete, () => KillEnemies(w));
    Check.InRange(HookEncounters.SigilHook.Deadline - 0.1f, HookEncounters.SigilHook.Deadline + 0.2f, t, "ends at the deadline");
    Check.True(hook.Failed);
    Check.True(w.Director.RewardForfeited);
    Check.False(w.Director.HasRally, "rally cleared");

    // Summons and objects on the circle don't charge it: only heroes do.
    w = Room(HookEncounters.Sigil, 1, out heroes);
    hook = (HookEncounters.SigilHook)w.Director.Hook!;
    w.Teleport(heroes[0], hook.Point + new Vector2(HookEncounters.SigilHook.Radius + 600f, 0f));
    var pet = w.SpawnSummon(HookEnemies.Wardstone, hook.Point, Team.Players, heroes[0].Id, 0, 1000f, 1f);
    Check.Equal(0, w.Director.Context.CountHeroesIn(hook.Point, HookEncounters.SigilHook.Radius));
    Run(w, 5f);
    Check.True(pet.Active && !pet.Dead);
    Check.True(hook.Progress <= 0.001f, $"a summon alone does not charge the sigil ({hook.Progress:0.000})");
  }

  private static void MenderCap()
  {
    // A mender's heal is capped in absolute terms: it can't keep a big captain topped up.
    var w = Room(Content.Encounters.Require("legion"), 1, out var heroes, act: 3);
    KillEnemies(w);
    w.Director.Finish();
    w.Teleport(heroes[0], new Vector2(200, 200));
    var captain = w.Director.Context.SpawnNow(CaptainEnemies.BastionWarden, w.Room.Center);
    var mender = w.Director.Context.SpawnNow(TrashEnemies.MenderWisp, w.Room.Center + new Vector2(250f, 0f));
    Check.True(captain.MaxHp * 0.18f > TrashEnemies.MendHealCap * w.EnemyHpMult, "the captain is big enough for the cap to matter");
    captain.Hp = captain.MaxHp * 0.5f;
    float before = captain.Hp;
    float t = RunUntil(w, 12f, () => captain.Hp > before + 0.5f);
    Check.True(t < 12f, "the mender heals the captain");
    Check.True(mender.Active && !mender.Dead);
    Check.True(captain.Hp - before <= TrashEnemies.MendHealCap * w.EnemyHpMult + 0.5f, $"heal capped ({captain.Hp - before:0} hp)");
    Check.True(captain.Shield <= TrashEnemies.MendShieldCap * w.EnemyHpMult + 0.5f, $"shield capped ({captain.Shield:0})");
  }

  private static void Wardstone()
  {
    var w = Room(HookEncounters.Ward, 2, out _);
    var hook = (HookEncounters.WardstoneHook)w.Director.Hook!;
    var stone = w.GetUnit(hook.StoneId)!;
    Check.True(stone.Team == Team.Players && stone.MaxHp > 0f);
    Check.Equal(stone.Id, w.Director.PriorityTargetId);
    float t = RunUntil(w, 120f, () => w.Director.IsComplete, () => KillEnemies(w));
    Check.True(t > 10f && t < HookEncounters.WardstoneHook.SpawnFor, $"ends with the crowd ({t:0} s)");
    Check.True(hook.SpawningOver);
    Check.False(hook.Lost);
    Check.False(w.Director.RewardForfeited);
    w.Director.Finish();
    Check.True(w.GetUnit(hook.StoneId) is null or { Dead: true }, "the stone is removed when the room ends");

    // Enemies really go for it: with nobody defending, a stone left alone gets hit.
    w = Room(HookEncounters.Ward, 1, out var heroes);
    hook = (HookEncounters.WardstoneHook)w.Director.Hook!;
    w.EnemyDamageMult = 1f;
    w.Teleport(heroes[0], new Vector2(150, 1850));
    w.ApplyStatus(heroes[0], StatusType.Invulnerable, 120f, 1f, heroes[0].Id);
    stone = w.GetUnit(hook.StoneId)!;
    Run(w, 25f);
    Check.True(stone.Dead || stone.Hp < stone.MaxHp, "enemies attack the stone");

    // Losing it forfeits the reward; the room still ends.
    w = Room(HookEncounters.Ward, 1, out _);
    hook = (HookEncounters.WardstoneHook)w.Director.Hook!;
    Run(w, 3f);
    w.Kill(w.GetUnit(hook.StoneId)!, null, -1, default);
    Run(w, 0.2f);
    Check.True(hook.Lost && w.Director.RewardForfeited);
    Check.Equal(0, w.Director.PriorityTargetId);
    t = RunUntil(w, 90f, () => w.Director.IsComplete, () => KillEnemies(w));
    Check.True(t >= 0f, "the room still ends once the stone is lost");
  }

  private static void SweepingBeams()
  {
    var w = Room(HookEncounters.Beams, 1, out var heroes);
    w.EnemyDamageMult = 1f;
    var hero = heroes[0];
    w.ApplyStatus(hero, StatusType.Invulnerable, 0.1f, 1f, hero.Id);
    Zone? beam = null;
    float warned = RunUntil(w, 6f, () =>
    {
      foreach (var z in w.Zones)
        if (z.Alive && z.Team == Team.Enemies && z.Shape == ZoneShape.Line && z.Telegraph && !z.Triggered && z.Width == HookEncounters.BeamsHook.Width) beam = z;
      return beam != null;
    }, () => KillEnemies(w));
    Check.True(warned >= 0f, "beams are telegraphed first");
    int id = beam!.Id;
    Run(w, HookEncounters.BeamsHook.Warning + 0.1f);
    var live = EnemyAbilities.FindZone(w, id);
    Check.True(live != null && live.Visual == ZoneVisual.Beam, "then switch on");
    var d0 = live!.Direction;
    Run(w, 1f);
    Check.True(Vector2.Dot(d0, live.Direction) < 0.9999f, "and turn");
    // A hero standing on the pivot is crossed by both beams.
    var pivot = live.Position + live.Direction * (live.Length * 0.5f);
    float hp = hero.Hp;
    for (int i = 0; i < 15; i++)
    {
      w.Teleport(hero, pivot);
      w.Step();
    }
    Check.True(hero.Hp < hp, "a hero in a beam is hurt");
  }

  private static void Revenant()
  {
    var w = Room(HookEncounters.Pursuer, 1, out _);
    var hook = (HookEncounters.RevenantHook)w.Director.Hook!;
    float t = RunUntil(w, 10f, () => hook.RevenantId != 0 && w.GetUnit(hook.RevenantId)!.Targetable);
    Check.True(t >= 0f, "the revenant arrives");
    w.Kill(w.GetUnit(hook.RevenantId)!, null, -1, default);
    Run(w, 0.1f);
    Check.Equal(1, hook.Kills);
    Check.True(w.Director.Objective > 0f, "objective counts down to its return");
    Run(w, HookEncounters.RevenantHook.Reform - 1f);
    Check.Equal(0, hook.RevenantId);
    t = RunUntil(w, 3f, () => hook.RevenantId != 0);
    Check.True(t >= 0f, "it reforms");
    Check.Equal(1, Alive(w, HookEnemies.Revenant), "only one at a time");
    // Clear everything else: the room ends with the revenant still up.
    t = RunUntil(w, 90f, () => w.Director.IsComplete, () => KillEnemies(w, u => u.EnemyDef == HookEnemies.Revenant));
    Check.True(t >= 0f, "room ends without killing the revenant");
  }

  private static void Carriers()
  {
    var w = Room(HookEncounters.Carriers, 2, out _);
    var hook = (HookEncounters.CarrierHook)w.Director.Hook!;
    float t = RunUntil(w, 200f, () => w.Director.IsComplete, () => KillEnemies(w, u => u.EnemyDef == HookEnemies.PowderCarrier));
    Check.True(t >= 0f, "room ends when carriers walk in");
    Check.Equal(hook.Total, hook.Spawned);
    Check.Equal(hook.Total, hook.Resolved);
    Check.Equal(hook.Total, hook.Breaches);

    w = Room(HookEncounters.Carriers, 1, out _);
    hook = (HookEncounters.CarrierHook)w.Director.Hook!;
    int bursts = 0;
    t = RunUntil(w, 120f, () => w.Director.IsComplete, () =>
    {
      KillEnemies(w);
      foreach (var z in w.Zones)
        if (z.Alive && !z.Triggered && z.Team == Team.Enemies && MathF.Abs(z.Radius - HookEnemies.CarrierBurstRadius) < 0.1f) bursts++;
    });
    Check.True(t >= 0f);
    Check.Equal(0, hook.Breaches);
    Check.Equal(hook.Total, hook.Resolved);
    Check.True(bursts > 0, "killed carriers burst");
  }

  private static void ClosingRing()
  {
    var w = Room(HookEncounters.Closing, 1, out _);
    var hook = (HookEncounters.ClosingRingHook)w.Director.Hook!;
    Run(w, 5f);
    var ring = EnemyAbilities.FindZone(w, hook.RingId)!;
    float r0 = ring.InnerRadius;
    Run(w, 5f);
    Check.True(ring.InnerRadius < r0, "it closes in");
    Run(w, HookEncounters.ClosingRingHook.ShrinkSeconds);
    Check.Near(HookEncounters.ClosingRingHook.FinalInner, ring.InnerRadius, 0.01f, "and stops at its floor");
  }

  private static void FinishStopsHook()
  {
    var w = Room(HookEncounters.BurningFloor, 1, out _);
    Run(w, 6f);
    w.Director.Finish();
    w.ClearHostiles();
    Run(w, 12f);
    int zones = 0;
    foreach (var z in w.Zones)
      if (z.Alive && z.Team == Team.Enemies) zones++;
    Check.Equal(0, zones, "no fire after the room is cleared");
    Check.Equal(0, w.AliveEnemyCount(false), "no more waves");
  }

  // ---- bosses ----

  private static Unit SpawnedBoss(World w, EnemyDef def)
  {
    RunUntil(w, 5f, () => First(w, def) is { Targetable: true });
    var boss = First(w, def);
    Check.True(boss != null, "boss arrived");
    return boss!;
  }

  private static void RegentPhases()
  {
    var w = Room(BossEncounters.ThroneOfAsh, 1, out _);
    var hook = (BossEncounters.RegentHook)w.Director.Hook!;
    var boss = SpawnedBoss(w, BossEnemies.AshRegent);
    Run(w, 5f);
    Check.Equal(0, hook.RingId, "no fire ring before the crown");
    boss.Hp = boss.MaxHp * 0.45f;
    float t = RunUntil(w, 10f, () => hook.RingId != 0);
    Check.True(t >= 0f, "crowned at half health: the edges burn");
    Check.False(hook.TimeEnraged);
    RunUntil(w, 160f, () => hook.TimeEnraged);
    Check.True(hook.TimeEnraged && boss.Enraged, $"enraged at {hook.EnrageAt}s");
    var ring = EnemyAbilities.FindZone(w, hook.RingId)!;
    float before = ring.InnerRadius;
    Run(w, 3f);
    Check.True(ring.InnerRadius < before, "the fire closes in once enraged");
  }

  private static void RootmawPhases()
  {
    var w = Room(BossEncounters.RootmawHollow, 2, out _);
    var hook = (BossEncounters.RootmawHook)w.Director.Hook!;
    var boss = SpawnedBoss(w, RootmawBoss.Rootmaw);
    Run(w, 3f);
    Check.Equal(BossEncounters.RootmawHook.Stage.Surface, hook.Current);
    boss.Hp = boss.MaxHp * 0.5f;
    float t = RunUntil(w, 12f, () => hook.Current == BossEncounters.RootmawHook.Stage.Submerged);
    Check.True(t >= 0f, "sinks below 55%");
    Check.False(boss.Targetable, "untargetable while submerged");
    Check.Equal(BossEncounters.RootmawHook.Roots, hook.CountRoots(w.Director.Context));
    Run(w, 1.2f);
    float hp = boss.Hp;
    KillEnemies(w, u => u.EnemyDef != RootmawBoss.GraspingRoot);
    Check.Near(hp - boss.MaxHp * BossEncounters.RootmawHook.RootWound * BossEncounters.RootmawHook.Roots, boss.Hp, 1f, "each root cut wounds it");
    t = RunUntil(w, 3f, () => hook.Current == BossEncounters.RootmawHook.Stage.Done);
    Check.True(t >= 0f, "surfaces when the roots are cut");
    Check.True(boss.Targetable && boss.IsStunned, "exposed and stunned");

    w = Room(BossEncounters.RootmawHollow, 1, out _);
    hook = (BossEncounters.RootmawHook)w.Director.Hook!;
    boss = SpawnedBoss(w, RootmawBoss.Rootmaw);
    boss.Hp = boss.MaxHp * 0.5f;
    RunUntil(w, 12f, () => hook.Current == BossEncounters.RootmawHook.Stage.Submerged);
    t = RunUntil(w, BossEncounters.RootmawHook.MaxSubmerged + 3f, () => hook.Current == BossEncounters.RootmawHook.Stage.Done);
    Check.True(t >= BossEncounters.RootmawHook.MaxSubmerged - 0.5f, "surfaces on its own after the timeout");
    Check.True(boss.Targetable && !boss.IsStunned, "not exposed when the roots stand");
    RunUntil(w, 200f, () => hook.TimeEnraged);
    Check.True(hook.TimeEnraged && boss.Enraged, "time enrage");
    Run(w, 3f);
    bool mire = false;
    foreach (var z in w.Zones)
      if (z.Alive && z.Shape == ZoneShape.Ring && z.Visual == ZoneVisual.PoisonGround) mire = true;
    Check.True(mire, "the mire rises from the edges");
  }

  private static void SovereignPhases()
  {
    var w = Room(BossEncounters.GildedThrone, 3, out _);
    var hook = (BossEncounters.SovereignHook)w.Director.Hook!;
    var boss = SpawnedBoss(w, SovereignBoss.Sovereign);
    Run(w, 3f);
    Check.False(hook.CourtCalled);
    boss.Hp = boss.MaxHp * 0.6f;
    float t = RunUntil(w, 12f, () => hook.ReflectionsAlive(w.Director.Context) == SovereignHook0.ReflectionsFor(3));
    Check.True(t >= 0f, "the mirror court arrives");
    Check.Equal(2, SovereignHook0.ReflectionsFor(3));
    Check.Equal(1, SovereignHook0.ReflectionsFor(1), "a solo hero faces one reflection");
    Run(w, 2f);
    Check.True(boss.Has(StatusType.Fortify), "shielded while reflections stand");
    float hp = boss.Hp;
    float dealt = w.ApplyHit(boss, PlayerHit(1000f, boss.Position + new Vector2(300, 0)), null);
    Check.Near(1000f * (1f - SovereignHook0.CourtShield), dealt, 1f, "half damage");
    KillEnemies(w, u => u.EnemyDef != SovereignBoss.Reflection);
    Run(w, 1.5f);
    Check.False(boss.Has(StatusType.Fortify), "shield drops with the court");
    boss.Hp = boss.MaxHp * 0.3f;
    t = RunUntil(w, 12f, () => hook.Collapsed);
    Check.True(t >= 0f, "the throne collapses at a third");
    Run(w, 40f);
    bool atFloor = false;
    foreach (var z in w.Zones)
      if (z.Alive && z.Shape == ZoneShape.Ring && MathF.Abs(z.InnerRadius - SovereignHook0.CollapseFinal) < 0.5f) atFloor = true;
    Check.True(atFloor, "the collapse stops at its floor");
    RunUntil(w, 200f, () => hook.TimeEnraged);
    Check.True(hook.TimeEnraged);
    var verdicts = new HashSet<int>();
    RunUntil(w, SovereignHook0.VerdictEvery * 2f + 1f, () => false, () =>
    {
      foreach (var z in w.Zones)
        if (z.Alive && !z.Triggered && z.Shape == ZoneShape.Ring && z.InnerRadius <= SovereignHook0.VerdictSafeRadius + 0.5f && z.InnerRadius >= SovereignHook0.VerdictMinRadius - 0.5f && z.Radius > 5000f) verdicts.Add(z.Id);
    });
    Check.True(verdicts.Count >= 2, $"final verdict repeats ({verdicts.Count})");
    Check.True(hook.Verdicts >= 2);
    float last = 0f;
    foreach (var z in w.Zones)
      if (z.Alive && z.Radius > 5000f) last = z.InnerRadius;
    Check.True(last == 0f || last < SovereignHook0.VerdictSafeRadius, "the safe circle shrinks");
  }

  private static void BossDeathEndsRoom()
  {
    var w = Room(BossEncounters.GildedThrone, 1, out _);
    var boss = SpawnedBoss(w, SovereignBoss.Sovereign);
    w.Director.Context.SpawnNow(BastionEnemies.Bulwark, new Vector2(800, 800));
    w.Director.Context.SpawnNow(BastionEnemies.Longshot, new Vector2(2800, 800));
    Run(w, 2f);
    w.Kill(boss, null, -1, default);
    float t = RunUntil(w, 2f, () => w.Director.IsComplete);
    Check.True(t >= 0f, "room ends when the boss dies");
  }

  // ---- performance ----

  private static void NoParking()
  {
    // A solo mage once sat for 300 s under a Crossroads block while a Bulwark froze against the
    // block's corner on the other side (turning to the hero and along its path at once) and the
    // banner carrier, with nobody to hide behind, stood out of sight. Both must come round.
    var w = new World(5);
    w.LoadRoom(RoomLayouts.Crossroads);
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(2500, 1086));
    var bulwark = w.SpawnEnemy(BastionEnemies.Bulwark, new Vector2(2796, 955));
    bulwark.Facing = Vector2.Normalize(new Vector2(-0.49f, 0.87f));
    float t = RunUntil(w, 12f, () => Vector2.Distance(bulwark.Position, hero.Position) < bulwark.Radius + hero.Radius + 120f);
    Check.True(t < 12f, $"the bulwark walks round the corner ({bulwark.Position})");

    w = new World(5);
    w.LoadRoom(RoomLayouts.Crossroads);
    w.EnemyDamageMult = 0f;
    hero = Hero(w, new Vector2(2500, 1086));
    var bearer = w.SpawnEnemy(BastionEnemies.StandardBearer, new Vector2(2908, 940));
    Check.False(w.Room.LineOfSight(bearer.Position, hero.Position), "starts out of sight");
    t = RunUntil(w, 10f, () => w.Room.LineOfSight(bearer.Position, hero.Position));
    Check.True(t < 10f, $"a lone banner carrier comes into sight ({bearer.Position})");
  }

  private static void ZeroAllocation()
  {
    var w = new World(11);
    w.LoadRoom(RoomLayouts.GrandCourt);
    var heroes = new List<Unit>();
    for (int i = 0; i < 4; i++)
    {
      var h = Hero(w, new Vector2(1600 + 250 * i, 1700), i % 2 == 0 ? "marksman" : "vanguard", i);
      w.ApplyStatus(h, StatusType.Invulnerable, 1000f, 1f, h.Id);
      heroes.Add(h);
    }
    // The beams hook without its waves: no spawns during the measurement.
    w.Director.Begin(new EncounterDef("alloc", "Allocation test") { Hook = static () => new HookEncounters.BeamsHook() }, 3, 4);
    var kinds = new[]
    {
      MireEnemies.BloatOoze, MireEnemies.Tunneler, MireEnemies.SporeMortar, MireEnemies.Lashvine, MireEnemies.Lashvine, MireEnemies.Pouncer,
      BastionEnemies.Bulwark, BastionEnemies.Longshot, BastionEnemies.StandardBearer, BastionEnemies.Veilblade,
      CaptainEnemies.Mirefather, CaptainEnemies.Sporemother, CaptainEnemies.BastionWarden, CaptainEnemies.VeilDuelist,
      SovereignBoss.Sovereign, RootmawBoss.Rootmaw, HookEnemies.Revenant, HookEnemies.PowderCarrier,
    };
    var rng = new Rng(9);
    foreach (var def in kinds)
    {
      var u = w.Director.Context.SpawnNow(def, new Vector2(400 + rng.NextFloat() * 3200, 300 + rng.NextFloat() * 1000));
      u.MaxHp = u.Hp = 1e7f;
    }
    // Warm up: every ability gets cast and every pool grows to its working size (the effect pool
    // can still grow once between 40 and 60 s, when two long boss patterns first overlap).
    for (int i = 0; i < 30 * 70; i++)
    {
      w.Events.Clear();
      w.Step();
    }
    long before = GC.GetAllocatedBytesForCurrentThread();
    // Longer than the beam cycle and the slowest boss cooldowns. The host clears events every tick.
    for (int i = 0; i < 30 * 20; i++)
    {
      w.Events.Clear();
      w.Step();
    }
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Check.Equal(0L, allocated, "bytes allocated in 600 ticks");
  }
}
