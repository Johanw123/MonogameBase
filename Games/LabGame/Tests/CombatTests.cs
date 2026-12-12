using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>World-level mechanics: projectiles, zones, statuses, shields, determinism.</summary>
public static class CombatTests
{
  public static void Register(TestRunner t)
  {
    t.Add("projectile pierce hits 1 + pierce enemies in a line", ProjectilePierce);
    t.Add("projectile chain hits 1 + chain distinct enemies", ProjectileChain);
    t.Add("projectile fork splits into two on hit", ProjectileFork);
    t.Add("projectile order: pierce before fork", ProjectilePierceThenFork);
    t.Add("projectiles stop at walls", ProjectileWall);
    t.Add("zone telegraph triggers exactly after its delay", ZoneTelegraphTiming);
    t.Add("lingering zone ticks while units stand in it", ZoneLingering);
    t.Add("trap zone waits for an enemy to step in", ZoneTrap);
    t.Add("status: slow keeps max duration and max magnitude", SlowStacking);
    t.Add("status: slow and chill do not add, cap at 75%", SlowChillCap);
    t.Add("status: burn keeps four strongest stacks", BurnStacks);
    t.Add("status: invulnerable blocks damage and harmful statuses", Invulnerable);
    t.Add("status: crowd-control resist shortens stuns", CcResist);
    t.Add("status: stun interrupts an enemy wind-up", StunInterrupts);
    t.Add("shields add up, cap at max hp and absorb first", Shields);
    t.Add("hero motion matches the sim's movement (prediction)", HeroMotionPrediction);
    t.Add("same seed and inputs give the same game", Determinism);
    t.Add("toolbox covers future kits: chain bolt, blink, healing ground, totem, wolves, root, ally shield", FutureKits);
  }

  // ---- helpers ----

  public static World EmptyWorld(float width = 4000f, float height = 2000f, params Obstacle[] obstacles)
  {
    var w = new World(1);
    w.LoadRoom(new RoomGeometry(width, height, obstacles));
    return w;
  }

  /// <summary>A sturdy enemy that has finished spawning and will not move without heroes.</summary>
  public static Unit Dummy(World w, Vector2 pos, EnemyDef? def = null)
  {
    var u = w.SpawnEnemy(def ?? TrashEnemies.ShardSentinel, pos, applyRoomAffixes: false);
    u.MaxHp = u.Hp = 100000f;
    return u;
  }

  public static void Settle(World w, int ticks = 25)
  {
    for (int i = 0; i < ticks; i++) w.Step();
  }

  private static ProjectileSpec Shot(int pierce = 0, int chain = 0, int fork = 0) => new()
  {
    Speed = 1200f,
    Range = 3000f,
    Radius = 10f,
    Visual = ProjectileVisual.Arrow,
    Hit = new HitSpec { Damage = 10f, Type = DamageType.Physical, SourcePlayer = 0, SourceTeam = Team.Players, AbilityId = -1 },
    Pierce = pierce,
    Chain = chain,
    Fork = fork,
  };

  private static int Damaged(IEnumerable<Unit> units)
  {
    int n = 0;
    foreach (var u in units)
      if (u.Hp < u.MaxHp) n++;
    return n;
  }

  private static void Fly(World w, int ticks = 90)
  {
    for (int i = 0; i < ticks; i++) w.Step();
  }

  // ---- projectiles ----

  private static void ProjectilePierce()
  {
    var w = EmptyWorld();
    var line = new List<Unit>();
    for (int i = 0; i < 5; i++) line.Add(Dummy(w, new Vector2(700 + 300 * i, 1000)));
    Settle(w);
    w.SpawnProjectile(Shot(pierce: 2), new Vector2(300, 1000), Vector2.UnitX);
    Fly(w);
    Check.Equal(3, Damaged(line));
    Check.True(line[0].Hp < line[0].MaxHp && line[2].Hp < line[2].MaxHp && line[3].Hp == line[3].MaxHp);
  }

  private static void ProjectileChain()
  {
    var w = EmptyWorld();
    var units = new List<Unit>
    {
      Dummy(w, new Vector2(700, 1000)),
      Dummy(w, new Vector2(700, 1400)),
      Dummy(w, new Vector2(1000, 1650)),
      Dummy(w, new Vector2(1300, 1800)),
      Dummy(w, new Vector2(3500, 300)),
    };
    Settle(w);
    w.SpawnProjectile(Shot(chain: 2), new Vector2(300, 1000), Vector2.UnitX);
    Fly(w);
    Check.Equal(3, Damaged(units));
    Check.True(units[4].Hp == units[4].MaxHp, "far unit is out of chain range");
  }

  private static void ProjectileFork()
  {
    var w = EmptyWorld();
    var a = Dummy(w, new Vector2(700, 1000));
    var b = Dummy(w, new Vector2(1150, 1220));
    var c = Dummy(w, new Vector2(1150, 780));
    var ahead = Dummy(w, new Vector2(1500, 1000));
    Settle(w);
    w.SpawnProjectile(Shot(fork: 1), new Vector2(300, 1000), Vector2.UnitX);
    Fly(w);
    Check.True(a.Hp < a.MaxHp && b.Hp < b.MaxHp && c.Hp < c.MaxHp, "first target and both forks hit");
    Check.True(ahead.Hp == ahead.MaxHp, "the original projectile is consumed by the fork");
  }

  private static void ProjectilePierceThenFork()
  {
    var w = EmptyWorld();
    var first = Dummy(w, new Vector2(700, 1000));
    var second = Dummy(w, new Vector2(1000, 1000));
    var b = Dummy(w, new Vector2(1450, 1220));
    var c = Dummy(w, new Vector2(1450, 780));
    var ahead = Dummy(w, new Vector2(1800, 1000));
    Settle(w);
    w.SpawnProjectile(Shot(pierce: 1, fork: 1), new Vector2(300, 1000), Vector2.UnitX);
    Fly(w);
    Check.True(first.Hp < first.MaxHp && second.Hp < second.MaxHp, "pierces the first, forks on the second");
    Check.True(b.Hp < b.MaxHp && c.Hp < c.MaxHp, "forks hit");
    Check.True(ahead.Hp == ahead.MaxHp);
  }

  private static void ProjectileWall()
  {
    var w = EmptyWorld(4000f, 2000f, Obstacle.Box(new Vector2(900, 800), new Vector2(1000, 1200), true));
    var behind = Dummy(w, new Vector2(1300, 1000));
    Settle(w);
    w.SpawnProjectile(Shot(pierce: 5), new Vector2(300, 1000), Vector2.UnitX);
    Fly(w);
    Check.True(behind.Hp == behind.MaxHp);
    int alive = 0;
    foreach (var p in w.Projectiles)
      if (p.Alive) alive++;
    Check.Equal(0, alive);
  }

  // ---- zones ----

  private static Unit Hero(World w, Vector2 pos, string key = "marksman", int player = 0)
  {
    var def = Content.Heroes.Require(key);
    var hero = w.SpawnHero(player, def, pos);
    BuildCalc.ApplyToHero(hero, new PlayerBuild { HeroId = def.Id });
    return hero;
  }

  private static ZoneSpec EnemyBlast(Vector2 pos, float delay, float damage) => new()
  {
    Shape = ZoneShape.Circle,
    Visual = ZoneVisual.Telegraph,
    Position = pos,
    Radius = 200f,
    Delay = delay,
    Telegraph = true,
    HasTriggerHit = true,
    TriggerHit = new HitSpec { Damage = damage, Type = DamageType.Fire, SourceTeam = Team.Enemies, SourcePlayer = -1, AbilityId = -1 },
    Team = Team.Enemies,
    OwnerPlayer = -1,
  };

  private static void ZoneTelegraphTiming()
  {
    var w = EmptyWorld();
    var inside = Hero(w, new Vector2(1000, 1000));
    var outside = Hero(w, new Vector2(1500, 1000), player: 1);
    float hp = inside.Hp;
    var zone = w.SpawnZone(EnemyBlast(new Vector2(1000, 1000), 1f, 100f));
    Check.True(zone.Telegraph && !zone.Triggered);
    int delayTicks = (int)Quant.SecondsToTicks(1f);
    for (int i = 0; i < delayTicks - 1; i++) w.Step();
    Check.Equal(hp, inside.Hp, "no damage before the delay ends");
    Check.True(zone.Delay > 0f, "still telegraphing one tick before");
    w.Step();
    Check.Near(hp - 100f, inside.Hp, 0.01f, "damage on the trigger tick");
    Check.Equal(outside.MaxHp, outside.Hp, "units outside are not hit");
  }

  private static void ZoneLingering()
  {
    var w = EmptyWorld();
    var enemy = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    float before = enemy.Hp;
    w.SpawnZone(new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.FireGround,
      Position = new Vector2(1000, 1000),
      Radius = 250f,
      Duration = 2f,
      TickInterval = 0.5f,
      HasTickHit = true,
      TickHit = new HitSpec { Damage = 10f, Type = DamageType.Fire, SourceTeam = Team.Players, SourcePlayer = 0, AbilityId = -1 },
      Team = Team.Players,
      OwnerPlayer = 0,
    });
    for (int i = 0; i < 75; i++) w.Step();
    float taken = before - enemy.Hp;
    Check.InRange(30f, 50f, taken, "3-5 ticks of 10 over 2 s");
    int zones = 0;
    foreach (var z in w.Zones)
      if (z.Alive) zones++;
    Check.Equal(0, zones, "expired");
  }

  private static void ZoneTrap()
  {
    var w = EmptyWorld();
    var enemy = Dummy(w, new Vector2(2000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    var trap = w.SpawnZone(new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.Trap,
      Position = new Vector2(1000, 1000),
      Radius = 90f,
      Delay = 0.3f,
      Duration = 20f,
      TriggerOnEnter = true,
      HasTriggerHit = true,
      TriggerHit = new HitSpec { Damage = 50f, Type = DamageType.Physical, SourceTeam = Team.Players, SourcePlayer = 0, AbilityId = -1 },
      Team = Team.Players,
      OwnerPlayer = 0,
    });
    for (int i = 0; i < 30; i++) w.Step();
    Check.True(trap.Alive && !trap.Triggered, "armed trap waits");
    Check.Equal(enemy.MaxHp, enemy.Hp);
    w.Teleport(enemy, new Vector2(1000, 1000));
    for (int i = 0; i < 3; i++) w.Step();
    Check.True(trap.Triggered || !trap.Alive, "triggered by the enemy");
    Check.True(enemy.Hp < enemy.MaxHp);
  }

  // ---- statuses ----

  private static void SlowStacking()
  {
    var w = EmptyWorld();
    var u = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    w.ApplyStatus(u, StatusType.Slow, 2f, 0.3f, 0);
    w.ApplyStatus(u, StatusType.Slow, 1f, 0.5f, 0);
    Check.Near(0.5f, u.StatusMagnitude(StatusType.Slow), 0.001f);
    Check.Near(2f, u.StatusTimeLeft(StatusType.Slow), 0.001f);
    Check.Near(u.BaseMoveSpeed * 0.5f, w.EffectiveMoveSpeed(u), 0.5f);
    w.ApplyStatus(u, StatusType.Haste, 2f, 0.2f, 0);
    Check.True(w.EffectiveMoveSpeed(u) > u.BaseMoveSpeed * 0.5f, "haste offsets slow");
  }

  private static void SlowChillCap()
  {
    var w = EmptyWorld();
    var u = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    w.ApplyStatus(u, StatusType.Slow, 2f, 0.4f, 0);
    w.ApplyStatus(u, StatusType.Chill, 2f, 0.3f, 0);
    Check.Near(u.BaseMoveSpeed * 0.6f, w.EffectiveMoveSpeed(u), 0.5f, "strongest of slow and chill");
    w.ApplyStatus(u, StatusType.Slow, 2f, 0.95f, 0);
    Check.Near(u.BaseMoveSpeed * 0.25f, w.EffectiveMoveSpeed(u), 0.5f, "capped at 75%");
  }

  private static void BurnStacks()
  {
    var w = EmptyWorld();
    var u = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    float hp = u.Hp;
    for (int i = 0; i < 4; i++) w.AddBurn(u, 10f, 5f, 0, -1, -1);
    w.AddBurn(u, 30f, 5f, 0, -1, -1);
    w.AddBurn(u, 1f, 5f, 0, -1, -1);
    for (int i = 0; i < 30; i++) w.Step();
    Check.Near(60f, hp - u.Hp, 0.5f, "10+10+10+30 per second; the weakest is dropped");
    Check.True(u.Has(StatusType.Burn));
  }

  private static void Invulnerable()
  {
    var w = EmptyWorld();
    var u = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    w.ApplyStatus(u, StatusType.Invulnerable, 2f, 1f, u.Id);
    float hp = u.Hp;
    w.ApplyHit(u, new HitSpec { Damage = 500f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1 }.WithStun(2f), null);
    Check.Equal(hp, u.Hp);
    Check.False(u.Has(StatusType.Stun));
    w.ApplyStatus(u, StatusType.Haste, 2f, 0.3f, 0);
    Check.True(u.Has(StatusType.Haste), "beneficial statuses still apply");
  }

  private static void CcResist()
  {
    var w = EmptyWorld();
    var boss = Dummy(w, new Vector2(1500, 1000), BossEnemies.AshRegent);
    var gnawer = Dummy(w, new Vector2(500, 1000), TrashEnemies.Gnawer);
    Settle(w, 50);
    w.ApplyStatus(boss, StatusType.Stun, 2f, 1f, 0);
    w.ApplyStatus(gnawer, StatusType.Stun, 2f, 1f, 0);
    Check.Near(2f, gnawer.StatusTimeLeft(StatusType.Stun), 0.001f);
    Check.Near(2f * (1f - BossEnemies.AshRegent.CcResist), boss.StatusTimeLeft(StatusType.Stun), 0.001f);
  }

  private static void StunInterrupts()
  {
    var w = EmptyWorld();
    var hero = Hero(w, new Vector2(1000, 1000), "vanguard");
    hero.MaxHp = hero.Hp = 100000f;
    var brute = w.SpawnEnemy(TrashEnemies.StonehideBrute, new Vector2(1150, 1000), applyRoomAffixes: false);
    Zone? telegraph = null;
    for (int i = 0; i < 300 && telegraph == null; i++)
    {
      w.Step();
      foreach (var z in w.Zones)
        if (z.Alive && z.OwnerId == brute.Id && z.Telegraph && !z.Triggered) telegraph = z;
    }
    Check.True(telegraph != null, "brute starts a telegraphed cleave");
    Check.True(brute.Action == UnitAction.Casting, $"stands still while it winds up, got {brute.Action}");
    float hp = hero.Hp;
    w.ApplyStatus(brute, StatusType.Stun, 1f, 1f, hero.Id);
    w.Step();
    Check.False(telegraph!.Alive, "stunning the owner cancels its telegraph");
    for (int i = 0; i < 25; i++) w.Step();
    Check.Equal(hp, hero.Hp, "the cleave never lands");

    // Boss patterns are not interruptible.
    var w2 = EmptyWorld();
    var hero2 = Hero(w2, new Vector2(1000, 1000), "vanguard");
    hero2.MaxHp = hero2.Hp = 100000f;
    var boss = w2.SpawnEnemy(BossEnemies.AshRegent, new Vector2(1400, 1000), applyRoomAffixes: false);
    Zone? bossZone = null;
    for (int i = 0; i < 600 && bossZone == null; i++)
    {
      w2.Step();
      foreach (var z in w2.Zones)
        if (z.Alive && z.OwnerId == boss.Id && z.Telegraph && !z.Triggered && z.Delay > 0.3f) bossZone = z;
    }
    Check.True(bossZone != null, "boss uses a telegraphed pattern");
    w2.ApplyStatus(boss, StatusType.Stun, 1f, 1f, hero2.Id);
    w2.Step();
    Check.True(bossZone!.Alive, "boss telegraph survives a stun");
  }

  private static void Shields()
  {
    var w = EmptyWorld();
    var u = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    Settle(w);
    u.MaxHp = u.Hp = 300f;
    w.GiveShield(u, 100f, 5f, 0);
    w.GiveShield(u, 100f, 2f, 0);
    Check.Near(200f, u.Shield, 0.01f);
    w.GiveShield(u, 500f, 1f, 0);
    Check.Near(300f, u.Shield, 0.01f, "capped at max hp");
    w.ApplyHit(u, new HitSpec { Damage = 250f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1 }, null);
    Check.Near(50f, u.Shield, 0.01f);
    Check.Near(300f, u.Hp, 0.01f);
    w.ApplyHit(u, new HitSpec { Damage = 100f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1 }, null);
    Check.Near(0f, u.Shield, 0.01f);
    Check.Near(250f, u.Hp, 0.01f);
  }

  private static void HeroMotionPrediction()
  {
    var layout = RoomLayouts.PillaredHall;
    var w = new World(3);
    w.LoadRoom(layout);
    var hero = Hero(w, layout.PlayerStarts[0]);
    var predicted = hero.Position;
    var rng = new Rng(9);
    for (int i = 0; i < 300; i++)
    {
      var move = rng.UnitVector();
      hero.Hero!.Input = new PlayerInput(move, hero.Position + move * 100f, InputButtons.None);
      w.Step();
      predicted = HeroMotion.Step(predicted, move, hero.Hero.CurrentMoveSpeed, hero.Radius, SimConst.TickSeconds, layout.Geometry);
      Check.Near(0f, Vector2.Distance(predicted, hero.Position), 0.01f, $"tick {i}");
    }
  }

  private static void Determinism()
  {
    static (ulong, int, byte[]) RunOnce()
    {
      var session = new LocalSession(77, "A");
      var second = session.AddLocalPlayer("B");
      var bots = new[] { new BotController(session, Content.Heroes.Require("vanguard").Id, 1), new BotController(second, Content.Heroes.Require("marksman").Id, 2) };
      session.BeforeTick += _ =>
      {
        foreach (var b in bots) b.Update();
      };
      for (int i = 0; i < 30 * 90; i++) session.Step();
      var writer = new ByteWriter();
      session.CurrentSnapshot.Write(writer);
      return (session.Host.World.StateHash(), session.Host.RoomNumber, writer.ToArray());
    }
    var a = RunOnce();
    var b = RunOnce();
    Check.True(a.Item2 >= 2, "made progress");
    Check.Equal(a.Item1, b.Item1);
    Check.True(a.Item3.AsSpan().SequenceEqual(b.Item3), "identical snapshots");
  }

  private static void FutureKits()
  {
    var w = EmptyWorld();
    var caster = Hero(w, new Vector2(400, 1000));
    var ally = Hero(w, new Vector2(500, 700), "vanguard", player: 1);
    var a = Dummy(w, new Vector2(1000, 1000), TrashEnemies.Gnawer);
    var b = Dummy(w, new Vector2(1300, 1000), TrashEnemies.Gnawer);
    var c2 = Dummy(w, new Vector2(1300, 1300), TrashEnemies.Gnawer);
    var d = Dummy(w, new Vector2(1000, 1300), TrashEnemies.Gnawer);
    foreach (var u in new[] { a, b, c2, d }) w.ApplyStatus(u, StatusType.Stun, 100f, 1f, 0);
    Settle(w);

    // Unit-targeted chain bolt: one homing projectile that chains three times.
    var bolt = new AbilityDef("test.bolt", "Test Bolt") { Targeting = TargetingType.UnitEnemy, Tags = AbilityTags.Spell | AbilityTags.Chain | AbilityTags.Lightning, Range = 900f };
    int boltDamage = bolt.Value("damage", "Damage", 50f, ValueKind.Damage);
    bolt.OnCast = c =>
    {
      var target = c.Target;
      if (target == null) return;
      var spec = c.MakeProjectile(c.Damage(boltDamage), 2500f, 1200f, 16f, ProjectileVisual.Bolt);
      spec.Chain += 3;
      spec.Homing = 25f;
      spec.HomingTargetId = target.Id;
      c.FireProjectiles(spec, c.Origin, target.Position - c.Origin);
    };
    var resolved = w.ResolveUnitTarget(caster, 0, a.Position + new Vector2(60, 0), hostile: true);
    Check.True(resolved == a, "aim near a unit picks it");
    w.CastNow(caster, bolt, a.Position, a.Id);
    Fly(w, 60);
    Check.Equal(4, Damaged(new[] { a, b, c2, d }));

    // Blink.
    var blink = new AbilityDef("test.blink", "Test Blink") { Targeting = TargetingType.Ground, Tags = AbilityTags.Spell | AbilityTags.Movement, Range = 800f };
    blink.OnCast = c => c.Teleport(c.Aim);
    w.CastNow(caster, blink, new Vector2(700, 500));
    Check.Near(0f, Vector2.Distance(new Vector2(700, 500), caster.Position), 0.5f);

    // Healing ground for allies.
    ally.Hp = ally.MaxHp * 0.5f;
    var grove = new AbilityDef("test.grove", "Test Grove") { Targeting = TargetingType.Ground, Tags = AbilityTags.Spell | AbilityTags.Heal | AbilityTags.Area, Range = 800f };
    int heal = grove.Value("heal", "Heal per tick", 30f, ValueKind.Heal);
    grove.OnCast = c =>
    {
      var zone = c.MakeZone(ZoneShape.Circle, c.Aim, 300f, 0f, 2f, ZoneVisual.HealingGround);
      zone.HealPerTick = c.V(heal);
      c.SpawnZone(zone);
    };
    float before = ally.Hp;
    w.CastNow(caster, grove, ally.Position);
    Fly(w, 45);
    Check.True(ally.Hp >= before + 60f, $"healed {ally.Hp - before}");

    // Ally-targeted shield.
    var ward = new AbilityDef("test.ward", "Test Ward") { Targeting = TargetingType.UnitAlly, Tags = AbilityTags.Spell | AbilityTags.Buff, Range = 800f };
    ward.OnCast = c =>
    {
      if (c.Target is { } t) c.GiveShield(t, 150f, 4f);
    };
    var allyTarget = w.ResolveUnitTarget(caster, 0, ally.Position + new Vector2(30, 30), hostile: false);
    Check.True(allyTarget == ally);
    w.CastNow(caster, ward, ally.Position, ally.Id);
    Check.Near(150f, ally.Shield, 0.01f);

    // Stationary totem and wolves: player-side summons that fight enemies.
    var w2 = EmptyWorld();
    var summoner = Hero(w2, new Vector2(400, 1000));
    var foe = Dummy(w2, new Vector2(1100, 1000), TrashEnemies.StonehideBrute);
    var foe2 = Dummy(w2, new Vector2(1100, 1600), TrashEnemies.Gnawer);
    Settle(w2);
    var call = new AbilityDef("test.call", "Test Call") { Targeting = TargetingType.Ground, Tags = AbilityTags.Spell | AbilityTags.Summon, Range = 900f };
    call.OnCast = c =>
    {
      c.Summon(TrashEnemies.ShardSentinel, c.Aim, 8f);
      c.Summon(TrashEnemies.Gnawer, c.Aim + new Vector2(0, 200), 8f);
    };
    w2.CastNow(summoner, call, new Vector2(800, 1000));
    int summons = 0;
    for (int i = 0; i < w2.Units.Count; i++)
      if (w2.Units[i].Kind == UnitKind.Summon && w2.Units[i].Team == Team.Players) summons++;
    Check.Equal(2, summons);
    for (int i = 0; i < 30 * 6; i++) w2.Step();
    Check.True(foe.Hp < foe.MaxHp || foe2.Hp < foe2.MaxHp, "summons attack enemies");

    // Root holds a chasing enemy in place.
    var w3 = EmptyWorld();
    Hero(w3, new Vector2(400, 1000));
    var chaser = w3.SpawnEnemy(TrashEnemies.Gnawer, new Vector2(1500, 1000), applyRoomAffixes: false);
    Settle(w3);
    w3.ApplyStatus(chaser, StatusType.Root, 2f, 1f, 0);
    var held = chaser.Position;
    for (int i = 0; i < 45; i++) w3.Step();
    Check.Near(0f, Vector2.Distance(held, chaser.Position), 1f, "rooted");
    for (int i = 0; i < 45; i++) w3.Step();
    Check.True(Vector2.Distance(held, chaser.Position) > 50f, "moves again after the root");
  }
}
