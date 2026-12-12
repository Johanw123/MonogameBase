using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>Horde (rank Fodder) enemies: the lean path, contact attacks, crowds, streams, the event budget and snapshots.</summary>
public static class HordeTests
{
  public static void Register(TestRunner t)
  {
    t.Add("fodder ids: slot based, lowest first, quarantined before reuse, found by GetUnit", FodderIds);
    t.Add("fodder take every damage primitive: hits, projectiles (pierce, chain), zones, shapes, burns", DamagePrimitives);
    t.Add("statuses on fodder: stun, root, slow, chill, shock, taunt, knockback, invulnerable", Statuses);
    t.Add("fodder kills: credit, on-kill explosions, burns, enemy counts", KillCredit);
    t.Add("contact attacks: own cooldown, no telegraph, root still bites, bounded per target", ContactAttacks);
    t.Add("crowd slow: touching fodder slow a hero up to the cap; motion prediction still matches", CrowdSlow);
    t.Add("a crowd wraps around a hero without stacking or pushing it", CrowdWraps);
    t.Add("a crowd finds its way around a wall", CrowdAroundWalls);
    t.Add("dashes pass through a crowd", DashThrough);
    t.Add("horde stream: delay, ramp, alive cap, no bursts, specials, completion, objective, party scaling", Stream);
    t.Add("horde entry points keep away from heroes, and the stream waits when there is no room", EntryPoints);
    t.Add("event budget: capped per tick, largest hits kept, totals preserved in summaries", EventBudgetCaps);
    t.Add("snapshots with 3,000 fodder round-trip in the standard and the compact form", SnapshotRoundTrip);
    t.Add("direct start into a test horde: scaling, objective, replicated speed predicts motion, room clears", DirectStartHorde);
    t.Add("test hordes stay out of the door pools", OutOfDoorPools);
    t.Add("no allocations per tick with 2,000 fodder and four casting heroes; events stay bounded", ZeroAllocation);
  }

  // ---- helpers ----

  private static Unit Hero(World w, Vector2 pos, string key = "marksman", int player = 0)
  {
    var def = Content.Heroes.Require(key);
    var hero = w.SpawnHero(player, def, pos);
    BuildCalc.ApplyToHero(hero, new PlayerBuild { HeroId = def.Id });
    return hero;
  }

  private static Unit Fodder(World w, Vector2 pos, EnemyDef? def = null, float hp = 0f)
  {
    var u = w.SpawnEnemy(def ?? HordeEnemies.Shambler, pos, applyRoomAffixes: false);
    if (hp > 0f) u.MaxHp = u.Hp = hp;
    return u;
  }

  private static int Ticks(float seconds) => (int)MathF.Ceiling(seconds * SimConst.TicksPerSecond);

  private static void Run(World w, float seconds, Action? each = null)
  {
    for (int i = 0, n = Ticks(seconds); i < n; i++)
    {
      each?.Invoke();
      w.Events.Clear();
      w.Step();
    }
  }

  private static HitSpec PlayerHit(float damage, int sourceId = 0) => new()
  {
    Damage = damage,
    Type = DamageType.Physical,
    Flags = HitFlags.NoCrit,
    SourceId = sourceId,
    SourcePlayer = 0,
    SourceTeam = Team.Players,
    AbilityId = -1,
  };

  private static ProjectileSpec Shot(int pierce = 0, int chain = 0) => new()
  {
    Speed = 1200f,
    Range = 3000f,
    Radius = 10f,
    Visual = ProjectileVisual.Arrow,
    Hit = PlayerHit(10f),
    Pierce = pierce,
    Chain = chain,
  };

  private static int Damaged(List<Unit> units)
  {
    int n = 0;
    foreach (var u in units)
      if (u.Hp < u.MaxHp) n++;
    return n;
  }

  private static List<Unit> LiveFodder(World w)
  {
    var list = new List<Unit>();
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
      if (units[i].IsFodder && units[i].Active && !units[i].Dead) list.Add(units[i]);
    return list;
  }

  private static void KillAllEnemies(World w)
  {
    var units = w.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (u.Team == Team.Enemies && u.Active && !u.Dead && u.Targetable) w.Kill(u, null, -1, default);
    }
  }

  private static HordeDef PlainHorde(int total, float startRate, float peakRate, float ramp, int maxAlive, int cluster, float delay = 0f) => new()
  {
    Total = total,
    Delay = delay,
    StartRate = startRate,
    PeakRate = peakRate,
    RampSeconds = ramp,
    MaxAlive = maxAlive,
    ClusterSize = cluster,
    TotalPerExtraPlayer = 0f,
    RatePerExtraPlayer = 0f,
    AlivePerExtraPlayer = 0f,
  };

  private static int SlotOf(Unit hero, string abilityKey)
  {
    var abilities = hero.Hero!.Def.Abilities;
    for (int i = 0; i < abilities.Length; i++)
      if (abilities[i]?.Key == abilityKey) return i;
    throw new InvalidOperationException($"no ability {abilityKey}");
  }

  private sealed class KillLog : IWorldListener
  {
    public int Kills;
    public int LastKillerPlayer = -2;
    public Unit? LastKiller;

    public void OnUnitKilled(Unit victim, Unit? killer, int killerPlayer)
    {
      if (victim.Team != Team.Enemies) return;
      Kills++;
      LastKillerPlayer = killerPlayer;
      LastKiller = killer;
    }

    public void OnDamageDealt(int sourcePlayer, int abilityId, Unit target, float amount) { }
  }

  // ---- identity ----

  private static void FodderIds()
  {
    var w = CombatTests.EmptyWorld();
    var a = Fodder(w, new Vector2(500, 500));
    var b = Fodder(w, new Vector2(600, 500));
    var c = Fodder(w, new Vector2(700, 500));
    Check.Equal(SimConst.FodderIdBase, a.Id);
    Check.Equal(SimConst.FodderIdBase + 1, b.Id);
    Check.Equal(SimConst.FodderIdBase + 2, c.Id);
    Check.True(a.IsFodder && w.GetUnit(b.Id) == b && w.FodderInSlot(2) == c);
    Check.Equal(UnitRank.Fodder, a.Rank);
    Check.Equal(3, w.FodderCount);

    int bId = b.Id;
    w.Kill(b, null, -1, default);
    w.Step();
    Check.True(w.GetUnit(bId) == null, "dead fodder leave the id lookup");
    Check.Equal(2, w.FodderCount);
    var d = Fodder(w, new Vector2(800, 500));
    Check.Equal(SimConst.FodderIdBase + 3, d.Id, "a freed slot waits out its quarantine");
    for (int i = 0; i < SimConst.FodderIdQuarantineTicks; i++) w.Step();
    var e = Fodder(w, new Vector2(900, 500));
    Check.Equal(bId, e.Id, "lowest free slot after the quarantine");
    var f = Fodder(w, new Vector2(1000, 500));
    Check.Equal(SimConst.FodderIdBase + 4, f.Id);
    Check.True(w.GetUnit(e.Id) == e);

    var g = w.SpawnEnemy(TrashEnemies.Gnawer, new Vector2(1500, 500), applyRoomAffixes: false);
    Check.True(g.Id < SimConst.FodderIdBase && !g.IsFodder && w.GetUnit(g.Id) == g, "other enemies keep small ids");
    Check.True(w.GetUnit(SimConst.FodderIdBase + 1000) == null);
  }

  // ---- damage, statuses, kills ----

  private static void DamagePrimitives()
  {
    // No heroes: the fodder stand still.
    var w = CombatTests.EmptyWorld();
    var line = new List<Unit>();
    for (int i = 0; i < 6; i++) line.Add(Fodder(w, new Vector2(700 + 150 * i, 400), hp: 1000f));
    var chain = new List<Unit>
    {
      Fodder(w, new Vector2(700, 1000), hp: 1000f),
      Fodder(w, new Vector2(700, 1300), hp: 1000f),
      Fodder(w, new Vector2(950, 1450), hp: 1000f),
      Fodder(w, new Vector2(1200, 1600), hp: 1000f),
    };
    var cluster = new List<Unit>();
    for (int i = 0; i < 12; i++) cluster.Add(Fodder(w, new Vector2(2600 + 50 * (i % 4), 1000 + 50 * (i / 4)), hp: 1000f));
    var lone = Fodder(w, new Vector2(3600, 400), hp: 1000f);
    Run(w, 0.5f);

    // Projectiles: pierce 3 hits four in a row; chain 3 jumps across four.
    var p = w.SpawnProjectile(Shot(pierce: 3), new Vector2(300, 400), Vector2.UnitX);
    p.Team = Team.Players;
    Run(w, 2f);
    Check.Equal(4, Damaged(line), "pierce");
    Check.True(line[4].Hp == line[4].MaxHp && line[5].Hp == line[5].MaxHp);
    var q = w.SpawnProjectile(Shot(chain: 3), new Vector2(300, 1000), Vector2.UnitX);
    q.Team = Team.Players;
    Run(w, 2f);
    Check.Equal(4, Damaged(chain), "chain");

    // A direct hit, reported under the fodder's id.
    w.Events.Clear();
    float dealt = w.ApplyHit(line[5], PlayerHit(25f), null);
    w.FlushEvents();
    Check.Near(25f, dealt, 0.01f);
    Check.Near(975f, line[5].Hp, 0.01f);
    bool reported = false;
    foreach (var ev in w.Events)
      if (ev.Type == SimEventType.Damage && ev.Target == line[5].Id) reported = true;
    Check.True(reported, "damage event names the fodder id");

    // A shape hits the whole cluster; a lingering zone keeps hurting it.
    int hit = w.HitShape(ZoneShape.Circle, new Vector2(2675, 1050), Vector2.UnitX, 220f, 0f, 0f, 0f, 0f, PlayerHit(10f), null, null);
    Check.Equal(cluster.Count, hit, "shape");
    w.SpawnZone(new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.FireGround,
      Position = new Vector2(2675, 1050),
      Radius = 220f,
      Duration = 1.2f,
      TickInterval = 0.5f,
      HasTickHit = true,
      TickHit = PlayerHit(10f),
      Team = Team.Players,
      OwnerPlayer = 0,
      AbilityId = -1,
    });
    Run(w, 1.5f);
    foreach (var u in cluster) Check.True(u.MaxHp - u.Hp >= 30f - 0.01f, $"zone ticks on {u.Id}: {u.MaxHp - u.Hp}");

    // Burns.
    w.AddBurn(lone, 40f, 1f, 0, 0, -1);
    Run(w, 1.2f);
    Check.InRange(30f, 50f, lone.MaxHp - lone.Hp, "burn");

    // Lethal damage: dead, gone from the world next tick.
    int before = w.FodderCount;
    w.ApplyHit(lone, PlayerHit(5000f), null);
    Check.True(lone.Dead);
    w.Step();
    Check.Equal(before - 1, w.FodderCount);
    Check.False(lone.Active);
  }

  private static void Statuses()
  {
    var w = CombatTests.EmptyWorld();
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(2600, 1000));
    var free = Fodder(w, new Vector2(1000, 500), hp: 1000f);
    var stunned = Fodder(w, new Vector2(1000, 750), hp: 1000f);
    var rooted = Fodder(w, new Vector2(1000, 1000), hp: 1000f);
    var slowed = Fodder(w, new Vector2(1000, 1250), hp: 1000f);
    var chilled = Fodder(w, new Vector2(1000, 1500), hp: 1000f);
    Run(w, 0.4f);
    w.ApplyStatus(stunned, StatusType.Stun, 5f, 1f, hero.Id);
    w.ApplyStatus(rooted, StatusType.Root, 5f, 1f, hero.Id);
    w.ApplyStatus(slowed, StatusType.Slow, 5f, 0.5f, hero.Id);
    w.ApplyStatus(chilled, StatusType.Chill, 5f, 0.5f, hero.Id);
    Check.True((stunned.StatusFlags & StatusFlags.Stun) != 0 && (rooted.StatusFlags & StatusFlags.Root) != 0, "statuses show in the replicated flags");
    var start = new[] { free.Position, stunned.Position, rooted.Position, slowed.Position, chilled.Position };
    Run(w, 1f);
    float moved = Vector2.Distance(start[0], free.Position);
    Check.InRange(HordeEnemies.Shambler.MoveSpeed * 0.9f, HordeEnemies.Shambler.MoveSpeed * 1.05f, moved, "free fodder walk at their speed");
    Check.Near(0f, Vector2.Distance(start[1], stunned.Position), 0.01f, "stunned");
    Check.Near(0f, Vector2.Distance(start[2], rooted.Position), 0.01f, "rooted");
    Check.InRange(0.4f * moved, 0.6f * moved, Vector2.Distance(start[3], slowed.Position), "slowed by half");
    Check.InRange(0.4f * moved, 0.6f * moved, Vector2.Distance(start[4], chilled.Position), "chilled by half");

    // Shock amplifies, invulnerability blocks.
    w.ApplyStatus(free, StatusType.Shock, 3f, 0.5f, hero.Id);
    Check.Near(30f, w.ApplyHit(free, PlayerHit(20f), null), 0.01f, "shocked");
    w.ApplyStatus(slowed, StatusType.Invulnerable, 3f, 1f, 0);
    Check.Near(0f, w.ApplyHit(slowed, PlayerHit(20f), null), 0.01f, "invulnerable");

    // Knockback pushes a fodder away from the origin.
    var at = chilled.Position;
    var knock = PlayerHit(1f);
    knock.Knockback = 300f;
    knock.KnockOrigin = at - new Vector2(60f, 0f);
    w.ApplyHit(chilled, in knock, null);
    Run(w, 0.25f);
    Check.True(chilled.Position.X - at.X > 200f, $"knocked back {chilled.Position.X - at.X}");

    // Taunt: a fodder next to one hero goes for the taunter instead.
    var w2 = CombatTests.EmptyWorld();
    w2.EnemyDamageMult = 0f;
    var near = Hero(w2, new Vector2(2000, 500));
    var taunter = Hero(w2, new Vector2(2000, 1600), "vanguard", 1);
    var f = Fodder(w2, new Vector2(1600, 520), hp: 1000f);
    Run(w2, 0.4f);
    w2.ApplyStatus(f, StatusType.Taunt, 3f, 1f, taunter.Id);
    float before = Vector2.Distance(f.Position, taunter.Position);
    Run(w2, 2f);
    Check.True(Vector2.Distance(f.Position, taunter.Position) < before - 200f, "taunted fodder close on the taunter");
    Check.True(Vector2.Distance(f.Position, near.Position) > 400f - 1f, "and leave the nearer hero");
  }

  private static void KillCredit()
  {
    var w = CombatTests.EmptyWorld();
    var log = new KillLog();
    w.Listener = log;
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(3500, 1800));
    w.ApplyStatus(hero, StatusType.Stun, 100f, 1f, 0);
    var a = Fodder(w, new Vector2(1000, 1000), hp: 10f);
    var b = Fodder(w, new Vector2(1070, 1000), hp: 1000f);
    var c = Fodder(w, new Vector2(1500, 600), hp: 5f);
    var d = Fodder(w, new Vector2(400, 300), hp: 5f);
    var gnawer = w.SpawnEnemy(TrashEnemies.Gnawer, new Vector2(2000, 300), applyRoomAffixes: false);
    Run(w, 0.5f);
    Check.Equal(5, w.AliveEnemyCount(false));

    // The hero's hit kills, with an on-kill explosion that hurts the neighbour.
    w.Events.Clear();
    var hit = PlayerHit(50f, hero.Id);
    hit.ExplodeOnKill = 1f;
    hit.ExplodeRadius = 150f;
    w.ApplyHit(a, in hit, hero);
    w.FlushEvents();
    Check.True(a.Dead);
    Check.Equal(1, log.Kills);
    Check.Equal(0, log.LastKillerPlayer);
    Check.True(log.LastKiller == hero);
    Check.Near(10f, b.MaxHp - b.Hp, 0.01f, "explosion of the dead fodder's max hp");
    bool death = false;
    foreach (var e in w.Events)
      if (e.Type == SimEventType.Death && e.Target == a.Id && e.Source == hero.Id) death = true;
    Check.True(death, "death event credits the killer");

    // A burn kill is credited to its player.
    w.AddBurn(c, 40f, 2f, hero.Id, 0, -1);
    Run(w, 0.6f);
    Check.True(c.Dead);
    Check.Equal(2, log.Kills);
    Check.Equal(0, log.LastKillerPlayer);

    // A projectile kill too.
    var shot = Shot();
    shot.Hit.SourceId = hero.Id;
    var p = w.SpawnProjectile(shot, d.Position + new Vector2(-300, 0), Vector2.UnitX);
    p.Team = Team.Players;
    p.OwnerId = hero.Id;
    Run(w, 0.6f);
    Check.True(d.Dead);
    Check.Equal(3, log.Kills);
    Check.Equal(0, log.LastKillerPlayer);
    Check.Equal(2, w.AliveEnemyCount(false), "counters follow kills");
    w.Kill(gnawer, null, -1, default);
    w.Kill(b, null, -1, default);
    Check.Equal(0, w.AliveEnemyCount(false));
    Check.Equal(0, w.AliveEnemyCount(true));
  }

  // ---- contact ----

  private static void ContactAttacks()
  {
    var w = CombatTests.EmptyWorld();
    var hero = Hero(w, new Vector2(1000, 1000));
    float touch = hero.Radius + HordeEnemies.Shambler.Radius + 2f;
    var f = Fodder(w, hero.Position + new Vector2(touch, 0f));
    int first = -1, hits = 0;
    for (int i = 0; i < Ticks(5.3f); i++)
    {
      w.Events.Clear();
      w.Step();
      foreach (var e in w.Events)
      {
        if (e.Type != SimEventType.Damage || e.Target != hero.Id) continue;
        Check.Equal(f.Id, e.Source, "contact hit credited to the fodder");
        Check.Equal(-1, e.Def);
        hits++;
        if (first < 0) first = i;
      }
    }
    float firstAt = first * SimConst.TickSeconds;
    Check.True(first >= 0 && firstAt <= HordeEnemies.Shambler.SpawnSeconds + 0.5f * HordeEnemies.Shambler.ContactCooldown + 0.1f, $"first bite at {firstAt} s, no wind-up");
    Check.InRange(4f, 6f, hits, "one bite per cooldown");

    // Rooted fodder still bite; stunned ones do not.
    w.ApplyStatus(f, StatusType.Root, 10f, 1f, hero.Id);
    float hp = hero.Hp;
    Run(w, 2.1f);
    Check.True(hero.Hp < hp, "rooted fodder bite");
    w.ApplyStatus(f, StatusType.Stun, 10f, 1f, hero.Id);
    hp = hero.Hp;
    Run(w, 2.1f);
    Check.True(hero.Hp >= hp, "stunned fodder do not");
    w.Kill(f, null, -1, default);

    // A swarm: contact hits on one hero never beat the token bucket.
    hero.MaxHp = hero.Hp = 1e7f;
    var rng = new Rng(4);
    for (int i = 0; i < 90; i++)
    {
      var u = Fodder(w, hero.Position + rng.UnitVector() * rng.Range(90f, 320f), HordeEnemies.Scurrier);
      u.MaxHp = u.Hp = 1e6f;
    }
    int slots = World.ContactSlots(hero.Radius);
    var perTick = new List<int>();
    for (int i = 0; i < Ticks(10f); i++)
    {
      w.Events.Clear();
      w.Step();
      int n = 0;
      foreach (var e in w.Events)
        if (e.Type == SimEventType.Damage && e.Target == hero.Id) n++;
      perTick.Add(n);
    }
    int total = 0;
    foreach (int n in perTick) total += n;
    Check.True(total <= slots * (1 + 10f / World.ContactRefillSeconds), $"{total} hits in 10 s, bound {slots * 11}");
    Check.True(total >= slots * 4, $"a swarm bites hard: {total}");
    int window = Ticks(1f);
    for (int s = 0; s + window <= perTick.Count; s++)
    {
      int sum = 0;
      for (int k = s; k < s + window; k++) sum += perTick[k];
      Check.True(sum <= 2 * slots, $"{sum} hits in one second from tick {s}, bound {2 * slots}");
    }
  }

  // ---- crowds ----

  private static void CrowdSlow()
  {
    var w = CombatTests.EmptyWorld();
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(1500, 1000));
    var h = hero.Hero!;
    var rng = new Rng(8);
    for (int i = 0; i < 60; i++) Fodder(w, hero.Position + rng.UnitVector() * rng.Range(150f, 400f), hp: 1e6f);
    Run(w, 4f);
    Check.True(h.CrowdCount >= 10, $"surrounded by {h.CrowdCount}");
    Check.Near(MathF.Min(World.CrowdSlowCap, World.CrowdSlowPerFodder * h.CrowdCount), h.CrowdSlow, 1e-5f);
    Check.Near(World.CrowdSlowCap, h.CrowdSlow, 1e-5f, "a full ring hits the cap");

    // Wading out: the move speed carries the slow, and HeroMotion with that speed is exact.
    var predicted = hero.Position;
    var startPos = hero.Position;
    float baseSpeed = w.EffectiveMoveSpeed(hero);
    bool slowedSome = false;
    for (int i = 0; i < Ticks(3f); i++)
    {
      float slow = h.CrowdSlow;
      h.Input = new PlayerInput(Vector2.UnitX, hero.Position + Vector2.UnitX * 100f, InputButtons.None);
      w.Events.Clear();
      w.Step();
      Check.Near(w.EffectiveMoveSpeed(hero) * (1f - slow), h.CurrentMoveSpeed, 0.01f, $"tick {i}");
      if (h.CurrentMoveSpeed < baseSpeed - 1f) slowedSome = true;
      predicted = HeroMotion.Step(predicted, Vector2.UnitX, h.CurrentMoveSpeed, hero.Radius, SimConst.TickSeconds, w.Room);
      Check.Near(0f, Vector2.Distance(predicted, hero.Position), 0.01f, $"prediction at tick {i}");
    }
    Check.True(slowedSome, "the crowd slowed the hero");
    Check.True(hero.Position.X - startPos.X > baseSpeed * 3f * (1f - World.CrowdSlowCap) * 0.95f, "never blocked");

    // Out in the open the slow is gone.
    var w2 = CombatTests.EmptyWorld();
    var lone = Hero(w2, new Vector2(1500, 1000));
    w2.Step();
    Check.Equal(0, lone.Hero!.CrowdCount);
    Check.Near(0f, lone.Hero.CrowdSlow, 1e-6f);
  }

  private static void CrowdWraps()
  {
    var w = CombatTests.EmptyWorld();
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(2000, 1000));
    var at = hero.Position;
    var rng = new Rng(12);
    for (int i = 0; i < 250; i++) Fodder(w, at + rng.UnitVector() * rng.Range(500f, 900f), hp: 1e6f);
    Run(w, 12f);
    Check.Near(0f, Vector2.Distance(at, hero.Position), 0.01f, "the crowd never moves the hero");

    var crowd = LiveFodder(w);
    var angles = new List<float>();
    float minToHero = float.MaxValue;
    foreach (var u in crowd)
    {
      float d = Vector2.Distance(u.Position, at);
      minToHero = MathF.Min(minToHero, d - hero.Radius - u.Radius);
      if (d <= hero.Radius + u.Radius + u.EnemyDef!.ContactReach) angles.Add(MathF.Atan2(u.Position.Y - at.Y, u.Position.X - at.X));
    }
    Check.True(angles.Count >= 9, $"{angles.Count} fodder in reach");
    angles.Sort();
    float gap = angles[0] + MathF.Tau - angles[^1];
    for (int i = 1; i < angles.Count; i++) gap = MathF.Max(gap, angles[i] - angles[i - 1]);
    Check.True(gap < MathF.PI / 2f, $"the ring closes around the hero (largest gap {gap * 180f / MathF.PI:0} degrees)");
    Check.True(minToHero > -0.5f * HordeEnemies.Shambler.Radius, $"no fodder deep inside the hero ({minToHero})");

    // No stacking: deep overlaps are rare.
    int deep = 0;
    for (int i = 0; i < crowd.Count; i++)
      for (int j = i + 1; j < crowd.Count; j++)
        if (Vector2.Distance(crowd[i].Position, crowd[j].Position) < 0.5f * (crowd[i].Radius + crowd[j].Radius)) deep++;
    Check.True(deep <= crowd.Count / 50, $"{deep} deeply overlapping pairs in {crowd.Count}");
  }

  private static void CrowdAroundWalls()
  {
    var w = CombatTests.EmptyWorld(3000f, 2000f, Obstacle.Box(new Vector2(1400, 0), new Vector2(1600, 1500)));
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(2400, 500));
    var rng = new Rng(3);
    var crowd = new List<Unit>();
    for (int i = 0; i < 120; i++) crowd.Add(Fodder(w, new Vector2(rng.Range(400f, 900f), rng.Range(250f, 750f)), HordeEnemies.Scurrier, 1e6f));
    Run(w, 20f);
    int arrived = 0;
    foreach (var u in crowd)
    {
      Check.False(w.Room.IsBlocked(u.Position, u.Radius * 0.5f), $"fodder {u.Id} inside a wall at {u.Position}");
      if (Vector2.Distance(u.Position, hero.Position) < 500f) arrived++;
    }
    Check.True(arrived >= crowd.Count * 9 / 10, $"{arrived}/{crowd.Count} reached the hero around the wall");
  }

  private static void DashThrough()
  {
    var w = CombatTests.EmptyWorld();
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, new Vector2(1500, 1000));
    var rng = new Rng(5);
    for (int i = 0; i < 160; i++) Fodder(w, hero.Position + rng.UnitVector() * rng.Range(150f, 450f), hp: 1e6f);
    Run(w, 4f);
    Check.True(hero.Hero!.CrowdCount >= 10, "packed in");
    int slot = SlotOf(hero, "marksman.roll");
    hero.Hero.Cooldowns[slot] = 0f;
    var from = hero.Position;
    w.HeroCastCommand(hero, slot, from + new Vector2(400f, 0f), 0);
    Run(w, 0.6f);
    Check.True(hero.Position.X - from.X > 300f, $"rolled {hero.Position.X - from.X} through the crowd");
  }

  // ---- stream ----

  private static void Stream()
  {
    var horde = new HordeDef
    {
      Total = 600,
      Delay = 1f,
      StartRate = 10f,
      PeakRate = 40f,
      RampSeconds = 20f,
      MaxAlive = 250,
      ClusterSize = 5,
    }
      .Add(HordeEnemies.Shambler, 3f)
      .Add(HordeEnemies.Scurrier, 1f)
      .Special(CaptainEnemies.IronhornCharger, 0.5f);
    var encounter = new EncounterDef("test.stream", "Stream test") { InDoorPools = false, Horde = horde };

    var w = new World(21);
    w.LoadRoom(TestHordes.Arena);
    w.EnemyDamageMult = 0f;
    var hero = Hero(w, TestHordes.Arena.PlayerStarts[0]);
    w.ApplyStatus(hero, StatusType.Invulnerable, 1e6f, 1f, hero.Id);
    w.Director.Begin(encounter, 1, 1);
    var d = w.Director;
    Check.Equal(600, d.HordeTotal);
    Check.Equal(RoomDirector.HordeLabel, d.ObjectiveLabel);
    Check.Equal(600, d.ObjectiveTotal);
    Check.Near(0f, d.Objective, 0.001f);

    float t = 0f;
    int peakAlive = 0;
    bool captainCame = false;
    void Until(float seconds, Action? each = null)
    {
      while (t < seconds - 1e-4f)
      {
        each?.Invoke();
        w.Events.Clear();
        w.Step();
        t += SimConst.TickSeconds;
        peakAlive = Math.Max(peakAlive, d.HordeAlive);
        Check.True(d.HordeAlive <= 250, $"alive {d.HordeAlive} over the cap at {t:0.00} s");
        Check.Equal(d.HordeAlive, w.FodderCount);
        foreach (var e in w.Events)
          if (e.Type == SimEventType.Spawned && e.Def == CaptainEnemies.IronhornCharger.Id) captainCame = true;
      }
    }

    Until(0.95f);
    Check.Equal(0, d.HordeSpawned, "nothing before the delay");
    Until(3f);
    int at3 = d.HordeSpawned;
    Check.InRange(15f, 32f, at3, "about 10-13 a second at first");
    Until(10f);
    int at10 = d.HordeSpawned;
    Until(12f);
    int ramped = d.HordeSpawned - at10;
    Check.InRange(40f, 62f, ramped, "about 25 a second halfway up the ramp");
    Check.True(ramped > at3 * 1.6f, "the pace ramps up without any kills");

    Until(22f);
    Check.Equal(250, d.HordeAlive, "parked at the alive cap");
    Check.Equal(250, d.HordeSpawned);
    Check.False(captainCame, "the special waits for its share of the horde");

    // Freeing room does not release a saved-up burst.
    int killed = 0;
    foreach (var u in LiveFodder(w))
    {
      if (killed == 100) break;
      w.Kill(u, null, -1, default);
      killed++;
    }
    Check.Equal(100, d.HordeKilled);
    Check.Near(100f, d.Objective, 0.001f);
    int beforeStep = d.HordeSpawned;
    Until(t + SimConst.TickSeconds);
    Check.True(d.HordeSpawned - beforeStep <= 21, $"{d.HordeSpawned - beforeStep} entered in one tick after a pause");

    // Kill everything as it comes: the room ends only when all 600 entered and died.
    for (int i = 0; i < Ticks(120f) && !d.IsComplete; i++)
    {
      Check.True(d.HordeSpawned == d.HordeTotal || !d.IsComplete);
      KillAllEnemies(w);
      Until(t + SimConst.TickSeconds);
    }
    Check.True(d.IsComplete, "complete");
    Check.Equal(600, d.HordeSpawned);
    Check.Equal(600, d.HordeKilled);
    Check.Equal(0, d.HordeAlive);
    Check.Near(600f, d.Objective, 0.001f);
    Check.True(captainCame, "the special came through a portal");
    Check.True(peakAlive == 250);

    // Party scaling of total, pace and cap.
    var scaled = new HordeDef { Total = 600, MaxAlive = 250, TotalPerExtraPlayer = 0.5f, RatePerExtraPlayer = 0.4f, AlivePerExtraPlayer = 0.25f }.Add(HordeEnemies.Shambler);
    var w4 = new World(22);
    w4.LoadRoom(TestHordes.Arena);
    w4.Director.Begin(new EncounterDef("test.scaled", "Scaled") { InDoorPools = false, Horde = scaled }, 1, 4);
    Check.Equal(1500, w4.Director.HordeTotal);
    Check.Equal(scaled.MaxAliveFor(4), w4.Director.HordeMaxAlive);
    Check.Near(2.2f, scaled.RateMultFor(4), 1e-5f);
  }

  private static void EntryPoints()
  {
    var horde = PlainHorde(900, 90f, 90f, 0f, 900, 12).Add(HordeEnemies.Shambler).Add(HordeEnemies.Scurrier);
    var encounter = new EncounterDef("test.entries", "Entry test") { InDoorPools = false, Horde = horde };
    var w = new World(31);
    w.LoadRoom(TestHordes.Arena);
    w.EnemyDamageMult = 0f;
    var heroes = new List<Unit>
    {
      Hero(w, new Vector2(2400, 150)),
      Hero(w, new Vector2(2400, 3050), "vanguard", 1),
      Hero(w, new Vector2(150, 1600), "mage", 2),
      Hero(w, new Vector2(4650, 1600), "marksman", 3),
    };
    foreach (var h in heroes) w.ApplyStatus(h, StatusType.Root, 1e6f, 1f, h.Id);
    w.Director.Begin(encounter, 1, 4);
    float spread = 24f + 18f * MathF.Sqrt(horde.ClusterSize);
    float hardMin = RoomDirector.HordeEntryHardMin - spread - SimConst.MaxFodderRadius;
    var seen = new Unit?[8192];
    int checkedCount = 0, far = 0;
    float closest = float.MaxValue;
    for (int i = 0; i < Ticks(12f); i++)
    {
      w.Events.Clear();
      w.Step();
      for (int s = 0; s < w.FodderSlotCount; s++)
      {
        var u = w.FodderInSlot(s);
        if (u == null || seen[s] == u) continue;
        seen[s] = u;
        float min = float.MaxValue;
        foreach (var h in heroes) min = MathF.Min(min, Vector2.Distance(u.Position, h.Position) - h.Radius);
        closest = MathF.Min(closest, min);
        checkedCount++;
        if (min >= RoomDirector.HordeEntryDistance - spread - SimConst.MaxFodderRadius) far++;
      }
    }
    Check.True(checkedCount >= 800, $"{checkedCount} spawns checked");
    Check.True(closest >= hardMin, $"a fodder entered {closest} from a hero (min {hardMin})");
    Check.True(far >= checkedCount * 9 / 10, $"{far}/{checkedCount} entered at the preferred distance");

    // A room too small to keep away from the hero: the stream waits until there is room.
    var small = new World(32);
    small.LoadRoom(new RoomGeometry(800f, 600f, Array.Empty<Obstacle>()));
    small.EnemyDamageMult = 0f;
    var lone = Hero(small, new Vector2(400, 300));
    small.ApplyStatus(lone, StatusType.Root, 1e6f, 1f, lone.Id);
    small.Director.Begin(encounter, 1, 1);
    Run(small, 4f);
    Check.Equal(0, small.Director.HordeSpawned, "no entry point far enough from the hero");
    small.Teleport(lone, new Vector2(110, 110));
    Array.Clear(seen);
    for (int i = 0; i < Ticks(2f); i++)
    {
      small.Events.Clear();
      small.Step();
      for (int s = 0; s < small.FodderSlotCount; s++)
      {
        var u = small.FodderInSlot(s);
        if (u == null || seen[s] == u) continue;
        seen[s] = u;
        Check.True(Vector2.Distance(u.Position, lone.Position) - lone.Radius >= hardMin, $"entered at {u.Position}");
      }
    }
    Check.True(small.Director.HordeSpawned > 0, "spawns once the hero stands in a corner");
  }

  // ---- event budget ----

  private static void EventBudgetCaps()
  {
    var w = CombatTests.EmptyWorld(4000f, 2000f);
    var crowd = new List<Unit>();
    for (int i = 0; i < 2000; i++) crowd.Add(Fodder(w, new Vector2(100 + (i % 50) * 60, 100 + (i / 50) * 45), hp: 1000f));
    Run(w, 0.5f);

    // 2,000 hits of 1-100 in one tick: the 64 largest go out one by one, the rest as summaries.
    w.Events.Clear();
    double total = 0;
    for (int i = 0; i < crowd.Count; i++)
    {
      float dmg = 1 + i % 100;
      w.ApplyHit(crowd[i], PlayerHit(dmg), null);
      total += dmg;
    }
    w.FlushEvents();
    int kept = 0, summarized = 0;
    double keptSum = 0, summarySum = 0;
    float minKept = float.MaxValue;
    foreach (var e in w.Events)
    {
      if (e.Type == SimEventType.Damage)
      {
        kept++;
        keptSum += e.Amount;
        minKept = MathF.Min(minKept, e.Amount);
      }
      else if (e.Type == SimEventType.DamageSummary)
      {
        summarized += e.Target;
        summarySum += e.Amount;
      }
    }
    Check.Equal(EventBudget.EnemyDamageEvents, kept);
    Check.True(minKept >= 97f, $"largest hits kept (smallest kept {minKept})");
    Check.Equal(crowd.Count, kept + summarized, "every hit counted once");
    Check.Near((float)total, (float)(keptSum + summarySum), 0.5f, "damage totals preserved");

    // 1,000 deaths at once.
    w.Step();
    w.Events.Clear();
    for (int i = 0; i < 1000; i++) w.Kill(crowd[i], null, -1, default);
    w.FlushEvents();
    int deaths = 0, summarizedDeaths = 0;
    foreach (var e in w.Events)
    {
      if (e.Type == SimEventType.Death) deaths++;
      else if (e.Type == SimEventType.DeathSummary) summarizedDeaths += (int)e.Amount;
    }
    Check.Equal(EventBudget.PerTypeEvents, deaths);
    Check.Equal(1000, deaths + summarizedDeaths);

    // Other enemies' deaths are never dropped.
    w.Step();
    var gnawers = new List<Unit>();
    for (int i = 0; i < 80; i++) gnawers.Add(w.SpawnEnemy(TrashEnemies.Gnawer, new Vector2(3300 + (i % 8) * 70, 200 + (i / 8) * 70), applyRoomAffixes: false));
    Run(w, 1f);
    w.Events.Clear();
    foreach (var g in gnawers) w.Kill(g, null, -1, default);
    w.FlushEvents();
    int gnawerDeaths = 0;
    foreach (var e in w.Events)
      if (e.Type == SimEventType.Death && e.Def == TrashEnemies.Gnawer.Id) gnawerDeaths++;
    Check.Equal(80, gnawerDeaths);

    // A cleared list mid-tick leaves the budget consistent.
    w.Step();
    for (int i = 1000; i < 1100; i++) w.ApplyHit(crowd[i], PlayerHit(5f), null);
    w.Events.Clear();
    for (int i = 1100; i < 1200; i++) w.ApplyHit(crowd[i], PlayerHit(7f), null);
    w.FlushEvents();
    foreach (var e in w.Events) Check.True(e.Type is SimEventType.Damage or SimEventType.DamageSummary, $"stray {e.Type}");
  }

  // ---- snapshots ----

  private static GameHost HordeHost(HordeDef horde, RoomLayoutDef layout, ulong seed, int players, out List<int> ids)
  {
    var start = new DirectStart
    {
      Encounter = new EncounterDef("bench.horde", "Horde") { InDoorPools = false, Horde = horde },
      Layout = layout,
      Players = players,
    };
    var host = new GameHost(seed, start);
    ids = new List<int>();
    string[] kinds = { "marksman", "vanguard", "mage", "support" };
    for (int i = 0; i < players; i++)
    {
      int id = host.AddPlayer($"P{i}");
      host.SubmitCommand(id, PlayerCommand.SelectHero(Content.Heroes.Require(kinds[i % kinds.Length]).Id));
      host.SubmitCommand(id, PlayerCommand.SetReady(true));
      ids.Add(id);
    }
    host.Tick();
    return host;
  }

  private static void SnapshotRoundTrip()
  {
    var horde = PlainHorde(100_000, 600f, 600f, 0f, 3000, 25).Add(HordeEnemies.Shambler, 3f).Add(HordeEnemies.Scurrier, 2f).Add(HordeEnemies.Lumberer, 1f);
    var host = HordeHost(horde, TestHordes.Arena, 5, 1, out var ids);
    Check.Equal(RunPhase.Combat, host.Phase);
    var w = host.World;
    w.EnemyDamageMult = 0f;
    var hero = host.HeroOf(ids[0])!;
    w.ApplyStatus(hero, StatusType.Invulnerable, 1e6f, 1f, hero.Id);
    for (int i = 0; i < 30 * 12 && w.FodderCount < 3000; i++) host.Tick();
    Check.Equal(3000, w.FodderCount);

    // Gaps, wounds, shields and statuses.
    var crowd = LiveFodder(w);
    for (int i = 0; i < crowd.Count; i += 7) w.Kill(crowd[i], null, -1, default);
    for (int i = 1; i < crowd.Count; i += 5) w.ApplyHit(crowd[i], PlayerHit(3.5f), null);
    for (int i = 2; i < crowd.Count; i += 11) w.ApplyStatus(crowd[i], StatusType.Slow, 5f, 0.3f, hero.Id);
    for (int i = 3; i < crowd.Count; i += 13) w.GiveShield(crowd[i], 12.5f, 5f, hero.Id);
    host.Tick();

    var snap = new Snapshot();
    host.WriteSnapshot(snap);
    int fodder = 0, firstFodder = -1;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      if (snap.Units[i].Rank != UnitRank.Fodder) continue;
      if (firstFodder < 0) firstFodder = i;
      fodder++;
      if (i > firstFodder) Check.True(snap.Units[i].Id > snap.Units[i - 1].Id, "fodder ids ascend");
    }
    Check.Equal(w.FodderCount, fodder);
    Check.Equal(snap.UnitCount - fodder, firstFodder, "fodder last");
    for (int i = 0; i < snap.UnitCount; i += 97) Check.Equal(i, snap.IndexOfUnit(snap.Units[i].Id));
    Check.True(snap.IndexOfUnit(hero.Id) >= 0 && snap.IndexOfUnit(SimConst.FodderIdBase + 99_999) < 0);

    var standard = new ByteWriter();
    snap.Write(standard);
    var compact = new ByteWriter();
    snap.CompactFodder = true;
    snap.Write(compact);
    Check.True(compact.Length < standard.Length * 0.7f, $"compact {compact.Length} B vs standard {standard.Length} B");

    var a = new Snapshot();
    var r1 = new ByteReader(standard.WrittenSpan);
    Check.True(Snapshot.Read(ref r1, a));
    Check.Equal(0, r1.Remaining);
    Check.False(a.CompactFodder);
    var b = new Snapshot();
    var r2 = new ByteReader(compact.WrittenSpan);
    Check.True(Snapshot.Read(ref r2, b));
    Check.Equal(0, r2.Remaining);
    Check.True(b.CompactFodder);
    Check.Equal(snap.UnitCount, a.UnitCount);
    Check.Equal(snap.UnitCount, b.UnitCount);
    for (int i = 0; i < a.UnitCount; i++)
    {
      ref var x = ref a.Units[i];
      ref var y = ref b.Units[i];
      bool same = x.Id == y.Id && x.DefId == y.DefId && x.Kind == y.Kind && x.Team == y.Team && x.Rank == y.Rank && x.Action == y.Action &&
        x.Position == y.Position && x.Facing == y.Facing && x.Hp == y.Hp && x.MaxHp == y.MaxHp && x.Shield == y.Shield && x.Radius == y.Radius &&
        x.Statuses == y.Statuses && x.Affixes == y.Affixes && x.ActionAbilityId == y.ActionAbilityId && x.ActionProgress == y.ActionProgress &&
        x.OwnerPlayer == y.OwnerPlayer;
      Check.True(same, $"unit {i} (id {x.Id}) decodes the same from both forms");
      Check.Near(0f, Vector2.Distance(snap.Units[i].Position, y.Position), 0.2f);
    }
    Check.Equal(a.HeroCount, b.HeroCount);
    Check.Equal(a.ProjectileCount, b.ProjectileCount);
    Check.Equal(a.ZoneCount, b.ZoneCount);

    // Decoded snapshots write the same bytes again, in either form.
    var again = new ByteWriter();
    b.Write(again);
    Check.True(again.WrittenSpan.SequenceEqual(compact.WrittenSpan), "compact re-encodes identically");
    again.Reset();
    a.CompactFodder = true;
    a.Write(again);
    Check.True(again.WrittenSpan.SequenceEqual(compact.WrittenSpan), "standard decode, compact encode");
    again.Reset();
    b.CompactFodder = false;
    b.Write(again);
    Check.True(again.WrittenSpan.SequenceEqual(standard.WrittenSpan), "compact decode, standard encode");

    // Copies keep the lookup working.
    var c = new Snapshot();
    c.CopyFrom(b);
    Check.Equal(b.UnitCount, c.UnitCount);
    for (int i = 0; i < c.UnitCount; i += 131) Check.Equal(i, c.IndexOfUnit(c.Units[i].Id));

    // Truncated compact bytes fail safely.
    var bytes = compact.WrittenSpan.ToArray();
    var rng = new Rng(2);
    for (int k = 0; k < 40; k++)
    {
      int len = bytes.Length - 1 - rng.Next(Math.Min(bytes.Length - 1, 20000));
      var r = new ByteReader(bytes.AsSpan(0, len));
      Snapshot.Read(ref r, c);
    }
  }

  // ---- direct start ----

  private static void DirectStartHorde()
  {
    var session = new LocalSession(3, new DirectStart { EncounterKey = "test.horde300", Act = 2, RoomInAct = 3, Players = 4 }, "Solo");
    session.SendCommand(PlayerCommand.SelectHero(Content.Heroes.Require("vanguard").Id));
    session.SendCommand(PlayerCommand.SetReady(true));
    session.Step();
    var host = session.Host;
    Check.Equal(RunPhase.Combat, host.Phase);
    Check.True(host.Encounter == TestHordes.Horde300);
    Check.Equal(2, host.Act);
    Check.Equal(3, host.RoomInAct);
    Check.True(host.Layout == RoomLayouts.PillaredHall);
    Check.Equal(4, host.World.Director.PlayerCount, "scaled for the forced party size");
    Check.Equal(RoomDirector.HordeLabel, session.RunView.ObjectiveLabel);
    Check.Equal(300, session.RunView.ObjectiveTotal);
    Check.Equal(300, session.CurrentSnapshot.EnemiesRemaining);
    var rvw = new ByteWriter();
    session.RunView.Write(rvw);
    var rvr = new ByteReader(rvw.WrittenSpan);
    var view = RunView.Read(ref rvr)!;
    Check.Equal(300, view.ObjectiveTotal);
    Check.Equal(RoomDirector.HordeLabel, view.ObjectiveLabel);

    host.World.EnemyDamageMult = 0f;
    var hero = host.HeroOf(session.LocalPlayerId)!;
    host.World.ApplyStatus(hero, StatusType.Invulnerable, 1e6f, 1f, hero.Id);

    // Let the horde arrive, then walk circles through it: the replicated speed predicts the motion.
    for (int i = 0; i < 30 * 10; i++) session.Step();
    int slowedTicks = 0;
    for (int i = 0; i < 30 * 6; i++)
    {
      // Heavy units may shove heroes; keep the check to the horde.
      var units = host.World.Units;
      for (int k = 0; k < units.Count; k++)
        if (units[k].Team == Team.Enemies && !units[k].IsFodder && units[k].Active && !units[k].Dead) host.World.Kill(units[k], null, -1, default);
      var move = MathX.FromAngle(i * 0.03f);
      var prev = hero.Position;
      session.SetLocalInput(new PlayerInput(move, hero.Position + move * 200f, InputButtons.None));
      session.Step();
      var snap = session.CurrentSnapshot;
      float speed = -1f;
      for (int k = 0; k < snap.HeroCount; k++)
        if (snap.Heroes[k].UnitId == hero.Id) speed = snap.Heroes[k].MoveSpeed;
      if (speed < host.World.EffectiveMoveSpeed(hero) - 1f) slowedTicks++;
      var predicted = HeroMotion.Step(prev, move, speed, hero.Radius, SimConst.TickSeconds, host.World.Room);
      Check.Near(0f, Vector2.Distance(predicted, hero.Position), 0.01f, $"prediction at tick {i}");
    }
    Check.True(slowedTicks > 0, "the horde slowed the hero at times");

    // Kill everything until the room clears.
    for (int i = 0; i < 30 * 120 && host.Phase == RunPhase.Combat; i++)
    {
      KillAllEnemies(host.World);
      session.Step();
    }
    Check.Equal(RunPhase.Cleared, host.Phase, "the horde room clears");
    Check.Equal(300, host.World.Director.HordeKilled);
  }

  private static void OutOfDoorPools()
  {
    var pool = new List<EncounterDef>();
    for (int act = 1; act <= SimConst.Acts; act++)
    {
      foreach (var kind in new[] { RoomKind.Combat, RoomKind.Boss })
      {
        pool.Clear();
        Content.EncountersFor(kind, act, pool);
        foreach (var e in pool) Check.True(e.Horde == null || e.InDoorPools, $"{e.Key} in a door pool");
        Check.False(pool.Contains(TestHordes.Horde300) || pool.Contains(TestHordes.Horde1500) || pool.Contains(TestHordes.Horde5000));
      }
    }
    Check.True(Content.Layouts.Find("horde.arena") is { ForCombat: false });
    Check.Equal(5000, TestHordes.Horde5000.Horde!.Total);
  }

  // ---- allocation ----

  private static void ZeroAllocation()
  {
    var horde = PlainHorde(1_000_000, 400f, 400f, 0f, 2000, 20).Add(HordeEnemies.Shambler, 3f).Add(HordeEnemies.Scurrier, 2f).Add(HordeEnemies.Lumberer, 1f);
    var w = new World(41);
    w.LoadRoom(TestHordes.Arena);
    w.EnemyDamageMult = 0f;
    w.RoomAffixes = EliteAffix.Shielded | EliteAffix.Hasted;
    var heroes = new List<Unit>();
    string[] kinds = { "marksman", "vanguard", "mage", "support" };
    for (int i = 0; i < 4; i++)
    {
      var h = Hero(w, TestHordes.Arena.PlayerStarts[i], kinds[i], i);
      w.ApplyStatus(h, StatusType.Invulnerable, 1e6f, 1f, h.Id);
      heroes.Add(h);
    }
    w.Director.Begin(new EncounterDef("alloc.horde", "Allocation horde") { InDoorPools = false, Horde = horde }, 1, 4);

    void Drive()
    {
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i];
        var target = w.NearestUnit(h.Position, 1200f, Team.Players, true, 0);
        var aim = target?.Position ?? w.Room.Center;
        var move = MathX.FromAngle(w.Time * 0.5f + i * 1.6f) * 0.6f;
        h.Hero!.Input = new PlayerInput(move, aim, InputButtons.Attack);
        int slot = 1 + (w.Tick / 20 + i) % (SimConst.AbilitySlots - 1);
        if (w.Tick % 20 == i * 5 && h.Hero.Cooldowns[slot] <= 0f) w.HeroCastCommand(h, slot, aim, target?.Id ?? 0);
      }
    }

    // Warm up to the scene's peak: pools and hit lists grow to the largest crowd an ability has
    // met, and the slot high-water mark to the most fodder alive or quarantined at once.
    int maxEvents = 0;
    for (int i = 0; i < 30 * 70; i++)
    {
      Drive();
      w.Events.Clear();
      w.Step();
    }
    Check.True(w.FodderCount > 1500, $"{w.FodderCount} fodder alive");
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 30 * 10; i++)
    {
      Drive();
      w.Events.Clear();
      w.Step();
      maxEvents = Math.Max(maxEvents, w.Events.Count);
    }
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Check.Equal(0L, allocated, "bytes allocated in 300 ticks");
    Check.True(maxEvents <= 640, $"{maxEvents} events in one tick");
    Check.True(w.Director.HordeKilled > 100, $"the heroes killed {w.Director.HordeKilled}");
  }
}
