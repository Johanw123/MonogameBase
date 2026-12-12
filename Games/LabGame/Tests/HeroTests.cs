using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>The mage and support kits, every legendary, the newer gems and relics, and the bot's new skills.</summary>
public static class HeroTests
{
  public static void Register(TestRunner t)
  {
    t.Add("heroes: four kits, a legendary for every ability slot 1-5, readable descriptions", ContentCoverage);
    t.Add("casts: buffer through cooldown and dash, reject early presses, latest request wins", BufferedInput);
    t.Add("new gems fit the abilities their tags say", GemFit);
    t.Add("new gems edit the cast bundle as described", GemBundles);
    t.Add("arc lash: 4 leaps losing 10% each; arcing, conduit and echoing extend it", ArcLash);
    t.Add("flicker: clamped to range, never lands in an obstacle, blocked by root, bursts at the origin", Flicker);
    t.Add("rewind: blink back within the window; cooldown counts from the first blink, also when the mage dies in it", Rewind);
    t.Add("kindred ward: ally target, self fallback, range check", WardTargeting);
    t.Add("healing: spirit bolt mends the most wounded, verdant circle heals allies and hurts enemies, never over max", Healing);
    t.Add("hearth totem: shoots, one at a time (swarmcall adds one), expires", Totem);
    t.Add("summon damage counts for the ability that summoned them (totem, hounds)", SummonCredit);
    t.Add("call the pack: hounds bite (also summoned on top of the target), replace on recast, expire; frostbound bursts; horn and swarmcall add hounds", Pack);
    t.Add("mage legendaries change their abilities and compose with gems", MageLegendaries);
    t.Add("support legendaries change their abilities", SupportLegendaries);
    t.Add("vanguard: vengeful bellow and fault line", VanguardLegendaries);
    t.Add("marksman: hunter's rain and gathering thorns", MarksmanLegendaries);
    t.Add("aftershock: a kill recasts the spell at the fallen enemy, one pending at a time", Aftershock);
    t.Add("catalyst, tailwind and quickpulse in play", GemsInPlay);
    t.Add("triggered relics: pyre, rime, storm, wayfarer, chalice, covenant", TriggeredRelics);
    t.Add("horde caps: lifesteal, kill blasts and carrion feast heal or burst at a bounded rate; fodder knockback is capped, pulls gather without piling", HordeCaps);
    t.Add("horde caps: one aftershock per cast (lingering ground too); one mend per spirit bolt, pierced or not", RecastAndMendCaps);
    t.Add("crowd kit: quickdraw pierces, the volley's mark moves on, totem bolts pass through two", CrowdKit);
    t.Add("bot: sidesteps incoming projectiles, swaps in clearly better gems", BotSkills);
    t.Add("determinism with all four heroes played by bots", Determinism);
    t.Add("no allocations per tick with every hero casting everything", ZeroAllocation);
  }

  // ---- helpers ----

  private static Unit MakeHero(World w, Vector2 pos, string key, int player = 0, Action<PlayerBuild>? setup = null)
  {
    var def = Content.Heroes.Require(key);
    var hero = w.SpawnHero(player, def, pos);
    var b = new PlayerBuild { HeroId = def.Id };
    setup?.Invoke(b);
    BuildCalc.ApplyToHero(hero, b);
    hero.Regen = 0f;
    return hero;
  }

  private static void Socket(PlayerBuild b, int slot, GemDef gem, int level = 1)
  {
    var g = b.AddGem(gem.Id, level);
    int s = 0;
    while (s < SimConst.MaxSockets && b.Sockets[slot * SimConst.MaxSockets + s] != 0) s++;
    b.SocketCounts[slot] = Math.Max(b.SocketCounts[slot], s + 1);
    b.Sockets[slot * SimConst.MaxSockets + s] = g.Uid;
  }

  /// <summary>A sturdy enemy that stays put: stunned for the whole test.</summary>
  private static Unit Dummy(World w, Vector2 pos, float hp = 100000f)
  {
    var u = CombatTests.Dummy(w, pos, TrashEnemies.Gnawer);
    u.MaxHp = u.Hp = hp;
    w.ApplyStatus(u, StatusType.Stun, 1000f, 1f, 0);
    return u;
  }

  private static void Run(World w, int ticks, List<SimEvent>? events = null)
  {
    for (int i = 0; i < ticks; i++)
    {
      w.Step();
      events?.AddRange(w.Events);
      w.Events.Clear();
    }
  }

  private static void Cast(World w, Unit hero, int slot, Vector2 aim, int targetId = 0, int ticks = 15, List<SimEvent>? events = null)
  {
    hero.Hero!.Cooldowns[slot] = 0f;
    w.HeroCastCommand(hero, slot, aim, targetId);
    Run(w, ticks, events);
  }

  private static int Damaged(IEnumerable<Unit> units) => units.Count(u => u.Hp < u.MaxHp);
  private static int Ability(string key) => Content.Abilities.Require(key).Id;
  private static int CountZones(World w, ZoneVisual visual) => w.Zones.Count(z => z.Alive && z.Visual == visual);
  private static List<Unit> Summons(World w, EnemyDef def) => AllUnits(w).Where(u => !u.Dead && u.Active && u.EnemyDef == def).ToList();

  private static IEnumerable<Unit> AllUnits(World w)
  {
    for (int i = 0; i < w.Units.Count; i++) yield return w.Units[i];
  }

  // ---- content ----

  private static void BufferedInput()
  {
    var w = CombatTests.EmptyWorld();
    var hero = MakeHero(w, new Vector2(500, 500), "vanguard");
    var aim = new Vector2(1600, 500);
    var h = hero.Hero!;
    var events = new List<SimEvent>();
    h.Cooldowns[2] = 0.3f;
    w.HeroCastCommand(hero, 2, aim, 0);
    Run(w, 6, events);
    Check.True(events.Any(e => e.Type == SimEventType.CastFailed && e.Sub == (byte)CastFailReason.OnCooldown));
    events.Clear();
    w.HeroCastCommand(hero, 2, aim, 0);
    Run(w, 2, events);
    Check.True(h.Cooldowns[2] < 0.1f, "never cast early");
    Run(w, 12, events);
    Check.Equal(1, events.Count(e => e.Type == SimEventType.Cast && e.Def == Ability("vanguard.stomp")));

    w.HeroCastCommand(hero, 1, aim, 0);
    Run(w, 8);
    Check.Equal(UnitAction.Dashing, hero.Action);
    events.Clear();
    w.HeroCastCommand(hero, 4, aim, 0);
    w.HeroCastCommand(hero, 3, aim, 0);
    Run(w, 14, events);
    Check.Equal(1, events.Count(e => e.Type == SimEventType.Cast));
    Check.True(events.Any(e => e.Type == SimEventType.Cast && e.Def == Ability("vanguard.spear") && e.Pos == aim));
    Check.True(!events.Any(e => e.Type == SimEventType.CastFailed));
  }

  private static void ContentCoverage()
  {
    Check.True(Content.Heroes.Count >= 4);
    foreach (var key in new[] { "vanguard", "marksman", "mage", "support" })
    {
      var hero = Content.Heroes.Require(key);
      for (int slot = 1; slot <= 5; slot++)
        Check.True(hero.Legendaries.Any(l => l.Slot == slot), $"{hero.Name} has a legendary for slot {slot}");
      foreach (var l in hero.Legendaries) Check.True(l.Description.Length > 30, l.Name);
      for (int s = 0; s < SimConst.AbilitySlots; s++)
      {
        var a = hero.Abilities[s];
        string text = a.Describe();
        Check.False(text.Contains('{'), $"{a.Name}: {text}");
        Check.True(a.Icon.Length > 0 && a.Color != 0, a.Name);
      }
      Check.True(hero.Abilities[5].IsUltimate, hero.Name);
    }
    Check.True(MageHero.Def.Abilities[2].Describe().Contains("100"), "arc lash shows its damage");
    Check.Equal(TargetingType.UnitEnemy, MageHero.Def.Abilities[2].Targeting);
    Check.Equal(TargetingType.UnitAlly, SupportHero.Def.Abilities[4].Targeting);
    Check.Equal(UnitRank.Summon, SupportHero.Totem.Rank);
    Check.Equal(UnitRank.Summon, SupportHero.Duskhound.Rank);
  }

  private static HashSet<string> Fits(GemDef gem)
  {
    var set = new HashSet<string>();
    foreach (var hero in Content.Heroes.All)
      foreach (var a in hero.Abilities)
        if (gem.Fits(a.Tags)) set.Add(a.Key);
    return set;
  }

  private static void GemFit()
  {
    Check.True(Fits(SupportGems.Swarmcall).SetEquals(new[] { "support.totem", "support.pack" }), string.Join(",", Fits(SupportGems.Swarmcall)));
    Check.True(Fits(SupportGems.Wellspring).SetEquals(new[] { "support.spiritbolt", "support.verdant", "support.ward" }), string.Join(",", Fits(SupportGems.Wellspring)));
    Check.True(Fits(SupportGems.Conduit).SetEquals(new[] { "mage.arclash" }), string.Join(",", Fits(SupportGems.Conduit)));
    var pulse = Fits(SupportGems.Quickpulse);
    foreach (var k in new[] { "marksman.hailfall", "marksman.volley", "mage.skyfall", "support.verdant", "support.totem" }) Check.True(pulse.Contains(k), k);
    var tail = Fits(SupportGems.Tailwind);
    foreach (var k in new[] { "vanguard.bellow", "marksman.roll", "mage.flicker", "support.ward" }) Check.True(tail.Contains(k), k);
    var after = Fits(SupportGems.Aftershock);
    foreach (var k in new[] { "mage.tide", "mage.arclash", "mage.rimenova", "mage.skyfall", "support.hex" }) Check.True(after.Contains(k), k);
    foreach (var k in new[] { "mage.flicker", "support.pack", "support.totem", "mage.cinderbolt", "vanguard.bellow" }) Check.False(after.Contains(k), k);
    Check.True(Fits(SupportGems.Catalyst).Contains("mage.cinderbolt"));
    Check.False(Fits(SupportGems.Catalyst).Contains("vanguard.bellow"));
    var echo = Fits(SupportGems.Echoing);
    Check.True(echo.Contains("mage.arclash") && echo.Contains("mage.skyfall"));
    Check.False(echo.Contains("mage.flicker") || echo.Contains("support.pack") || echo.Contains("support.totem"));
  }

  private static CastStats Applied(GemDef gem, int level)
  {
    var s = CastStats.Default;
    gem.ApplyLevel(ref s, level);
    return s;
  }

  private static void GemBundles()
  {
    var s = Applied(SupportGems.Swarmcall, 1);
    Check.Equal(1, s.ExtraSummons);
    Check.Near(0.8f, s.DamageMult, 0.001f);
    Check.Equal(2, Applied(SupportGems.Swarmcall, 3).ExtraSummons);
    s = Applied(SupportGems.Wellspring, 2);
    Check.Near(1.4f, s.HealMult, 0.001f);
    Check.Near(0.9f, s.DamageMult, 0.001f);
    s = Applied(SupportGems.Quickpulse, 1);
    Check.Near(1.3f, s.TickRateMult, 0.001f);
    Check.Near(0.8f, s.DurationMult, 0.001f);
    s = Applied(SupportGems.Conduit, 1);
    Check.Equal(1, s.Chain);
    Check.Near(1.35f, s.RangeMult, 0.001f);
    Check.Near(0.9f, s.DamageMult, 0.001f);
    s = Applied(SupportGems.Aftershock, 3);
    Check.Near(0.7f, s.RecastOnKill, 0.001f);
    Check.Near(0.8f, s.RecastDamageMult, 0.001f);
    Check.Near(1.1f, s.CooldownMult, 0.001f);
    s = Applied(SupportGems.Catalyst, 1);
    Check.Near(0.15f, s.StatusBonus, 0.001f);
    Check.Near(0.2f, s.NoStatusPenalty, 0.001f);
    s = Applied(SupportGems.Tailwind, 2);
    Check.Near(0.25f, s.HasteOnCast, 0.001f);
    Check.Near(3f, s.HasteOnCastDuration, 0.001f);
    Check.Near(1.1f, s.CooldownMult, 0.001f);
    foreach (var gem in new[] { SupportGems.Swarmcall, SupportGems.Wellspring, SupportGems.Quickpulse, SupportGems.Conduit, SupportGems.Aftershock, SupportGems.Catalyst, SupportGems.Tailwind })
      Check.False(gem.Describe(2).Contains('{'), gem.Name);

    // Through the build: Wellspring raises the circle's healing, Conduit the leap reach.
    var build = new PlayerBuild { HeroId = SupportHero.Def.Id };
    Socket(build, 1, SupportGems.Wellspring);
    var stats = new StatBlock();
    BuildCalc.ComputeHeroStats(SupportHero.Def, build, stats);
    var verdant = BuildCalc.ComputeSlot(SupportHero.Def, build, stats, 1);
    Check.Near(14f * 1.3f, verdant.V(verdant.Def.IndexOf("heal")), 0.01f);
    var mageBuild = new PlayerBuild { HeroId = MageHero.Def.Id };
    Socket(mageBuild, 2, SupportGems.Conduit);
    BuildCalc.ComputeHeroStats(MageHero.Def, mageBuild, stats);
    var lash = BuildCalc.ComputeSlot(MageHero.Def, mageBuild, stats, 2);
    Check.Near(450f * 1.35f, lash.V(lash.Def.IndexOf("reach")), 0.5f);
    Check.Equal(1, lash.Cast.Chain);
  }

  // ---- mage ----

  private static List<Unit> Row(World w, Vector2 start, Vector2 step, int count, float hp = 100000f)
  {
    var list = new List<Unit>();
    for (int i = 0; i < count; i++) list.Add(Dummy(w, start + step * i, hp));
    return list;
  }

  private static int LashHits(Action<PlayerBuild>? setup, float spacing, out List<SimEvent> events)
  {
    var w = CombatTests.EmptyWorld(6000f, 2000f);
    var mage = MakeHero(w, new Vector2(300, 1000), "mage", setup: setup);
    var row = Row(w, new Vector2(800, 1000), new Vector2(spacing, 0), 9);
    Run(w, 25);
    events = new List<SimEvent>();
    Cast(w, mage, 2, row[0].Position, row[0].Id, ticks: 90, events: events);
    return Damaged(row);
  }

  private static void ArcLash()
  {
    Check.Equal(5, LashHits(null, 300f, out var events), "first target plus 4 leaps");
    // Falloff: each leap deals 10% less than the one before (compare a pair of non-critical hits).
    int lash = Ability("mage.arclash");
    var hits = events.Where(e => e.Type == SimEventType.Damage && e.Def == lash && (e.Flags & SimEventFlags.DoT) == 0).ToList();
    Check.Equal(5, hits.Count);
    bool compared = false;
    for (int i = 0; i + 1 < hits.Count && !compared; i++)
    {
      if (hits[i].IsCrit || hits[i + 1].IsCrit) continue;
      Check.Near(0.9f, hits[i + 1].Amount / hits[i].Amount, 0.02f, $"leap {i + 1}");
      compared = true;
    }
    Check.True(compared, "found two plain hits");

    Check.Equal(6, LashHits(b => Socket(b, 2, SupportGems.Arcing), 300f, out _), "arcing adds a leap");
    Check.Equal(1, LashHits(null, 520f, out _), "enemies 520 apart are out of leap reach");
    Check.Equal(6, LashHits(b => Socket(b, 2, SupportGems.Conduit), 520f, out _), "conduit reaches them and adds a leap");
    LashHits(b => Socket(b, 2, SupportGems.Echoing), 300f, out var echoed);
    Check.Equal(10, echoed.Count(e => e.Type == SimEventType.Damage && e.Def == lash && (e.Flags & SimEventFlags.DoT) == 0), "echo casts the whole chain again");
  }

  private static void Flicker()
  {
    var box = Obstacle.Box(new Vector2(1100, 800), new Vector2(1400, 1200));
    var w = CombatTests.EmptyWorld(4000f, 2000f, box);
    var mage = MakeHero(w, new Vector2(800, 1600), "mage");
    var near = Dummy(w, new Vector2(800, 1780));
    Run(w, 25);
    Cast(w, mage, 3, new Vector2(3000, 1600));
    Check.Near(1250f, mage.Position.X, 3f, "clamped to 450");
    Check.True(near.Hp < near.MaxHp && near.Has(StatusType.Shock), "burst at the origin");

    // Aimed into the box: lands short of it on the way back, never inside.
    mage.Position = new Vector2(800, 1000);
    Cast(w, mage, 3, new Vector2(1250, 1000));
    Check.False(w.Room.IsBlocked(mage.Position, mage.Radius));
    Check.InRange(900f, 1100f - mage.Radius + 1f, mage.Position.X);

    // Through the box to open ground beyond it is fine.
    mage.Position = new Vector2(1000, 1000);
    Cast(w, mage, 3, new Vector2(1450, 1000));
    Check.Near(1450f, mage.Position.X, 3f, "blinks pass over obstacles");

    // Rooted: no blink, no cooldown spent.
    w.ApplyStatus(mage, StatusType.Root, 2f, 1f, 0);
    var before = mage.Position;
    Cast(w, mage, 3, before + new Vector2(0, -300));
    Check.Near(0f, Vector2.Distance(before, mage.Position), 0.5f);
    Check.Near(0f, mage.Hero!.Cooldowns[3], 0.001f);

    // Out of the room: clamped inside the walls.
    var end = MageHero.BlinkDestination(w.Room, new Vector2(3900, 1000), new Vector2(4400, 1000), 36f);
    Check.True(end.X <= 4000f - 36f + 0.01f);
  }

  private static void Rewind()
  {
    var w = CombatTests.EmptyWorld();
    var mage = MakeHero(w, new Vector2(800, 1500), "mage", setup: b => b.Legendaries.Add(MageHero.Rewind.Id));
    Run(w, 25);
    Cast(w, mage, 3, new Vector2(1200, 1500));
    Check.Near(1200f, mage.Position.X, 3f);
    Check.True(mage.Hero!.Cooldowns[3] < MageHero.RewindLockout, "short lockout, not the full cooldown");
    Run(w, 6);
    w.HeroCastCommand(mage, 3, new Vector2(1500, 1500), 0);
    Run(w, 3);
    Check.Near(800f, mage.Position.X, 3f, "back where it started");
    Check.InRange(6f, 6.8f, mage.Hero.Cooldowns[3]);

    // Unused window: the cooldown resumes counting from the first blink.
    Cast(w, mage, 3, new Vector2(1200, 1500), ticks: 1);
    Run(w, (int)(MageHero.RewindWindow * SimConst.TicksPerSecond) + 3);
    Check.InRange(3.6f, 4.05f, mage.Hero.Cooldowns[3]);

    var plain = MakeHero(w, new Vector2(800, 400), "mage", player: 1);
    Run(w, 25);
    Cast(w, plain, 3, new Vector2(1200, 400), ticks: 1);
    Check.InRange(6.9f, 7.01f, plain.Hero!.Cooldowns[3]);

    // Dying inside the window closes it with the full cooldown, not the recast lockout.
    var doomed = MakeHero(w, new Vector2(800, 1000), "mage", player: 2, setup: b => b.Legendaries.Add(MageHero.Rewind.Id));
    Run(w, 25);
    Cast(w, doomed, 3, new Vector2(1200, 1000), ticks: 10);
    Check.True(doomed.Hero!.Cooldowns[3] < MageHero.RewindLockout, "window open");
    var lethal = new HitSpec { Damage = 1e6f, Type = DamageType.Physical, SourceTeam = Team.Enemies, SourcePlayer = -1, AbilityId = -1, Flags = HitFlags.NoCrit };
    w.ApplyHit(doomed, in lethal, null);
    Check.True(doomed.Dead, "died in the window");
    Run(w, (int)(MageHero.RewindWindow * SimConst.TicksPerSecond) + 3);
    Check.True(doomed.Hero.Cooldowns[3] > 5.5f, $"full cooldown less the time since the blink: {doomed.Hero.Cooldowns[3]:0.00}");
    Check.Near(7f, doomed.Hero.CooldownTotals[3], 0.01f);
  }

  /// <summary>Collects damage per ability the way the host's stats do.</summary>
  private sealed class DamageLedger : IWorldListener
  {
    public readonly Dictionary<int, float> ByAbility = new();
    public void OnUnitKilled(Unit victim, Unit? killer, int killerPlayer) { }
    public void OnDamageDealt(int sourcePlayer, int abilityId, Unit target, float amount) =>
      ByAbility[abilityId] = ByAbility.GetValueOrDefault(abilityId) + amount;
  }

  private static void SummonCredit()
  {
    var w = CombatTests.EmptyWorld();
    var ledger = new DamageLedger();
    w.Listener = ledger;
    var support = MakeHero(w, new Vector2(800, 1000), "support");
    var dummy = Dummy(w, new Vector2(1300, 1000));
    Run(w, 25);
    var events = new List<SimEvent>();
    Cast(w, support, SupportHero.TotemSlot, new Vector2(1000, 1000), ticks: 75, events: events);
    Cast(w, support, SupportHero.PackSlot, new Vector2(1100, 1000), ticks: 120, events: events);
    int totem = SupportHero.Def.Abilities[SupportHero.TotemSlot].Id, pack = SupportHero.Def.Abilities[SupportHero.PackSlot].Id;
    Check.True(ledger.ByAbility.GetValueOrDefault(totem) > 50f, "totem damage counts for Hearth Totem");
    Check.True(ledger.ByAbility.GetValueOrDefault(pack) > 50f, "hound damage counts for Call the Pack");
    foreach (var use in SupportHero.Totem.Abilities) Check.Equal(0f, ledger.ByAbility.GetValueOrDefault(use.Ability.Id), "nothing left on the totem's own bolt");
    foreach (var use in SupportHero.Duskhound.Abilities) Check.Equal(0f, ledger.ByAbility.GetValueOrDefault(use.Ability.Id), "nothing left on the hounds' bite");
    var fromTotem = events.Where(e => e.Type == SimEventType.Damage && e.Target == dummy.Id && Summons(w, SupportHero.Totem).Any(t => t.Id == e.Source)).ToList();
    Check.True(fromTotem.Count > 0 && fromTotem.All(e => e.Def == totem), "damage events name the summoning ability too");
    Check.True(ledger.ByAbility.Count(kv => kv.Key >= 0 && kv.Value > 0f) >= 2);
  }

  // ---- support ----

  private static void WardTargeting()
  {
    var w = CombatTests.EmptyWorld();
    var support = MakeHero(w, new Vector2(800, 1000), "support");
    var ally = MakeHero(w, new Vector2(1100, 1000), "vanguard", player: 1);
    var far = MakeHero(w, new Vector2(3500, 1800), "marksman", player: 2);
    Run(w, 25);
    Cast(w, support, 4, ally.Position);
    Check.Near(130f, ally.Shield, 0.5f, "aimed at the ally");
    Check.True(ally.Has(StatusType.Haste));
    Check.Near(0f, support.Shield, 0.01f);

    Cast(w, support, 4, new Vector2(2400, 300));
    Check.Near(130f, support.Shield, 0.5f, "nobody near the cursor: wards yourself");

    Cast(w, support, 4, far.Position, far.Id);
    Check.Near(0f, far.Shield, 0.01f, "out of range");
    Check.Near(0f, support.Hero!.Cooldowns[4], 0.001f, "a failed cast costs no cooldown");
  }

  private static void Healing()
  {
    var w = CombatTests.EmptyWorld();
    var support = MakeHero(w, new Vector2(800, 1000), "support");
    var ally = MakeHero(w, new Vector2(900, 1300), "vanguard", player: 1);
    var dummy = Dummy(w, new Vector2(1300, 1000));
    Run(w, 25);
    ally.Hp = ally.MaxHp * 0.5f;
    support.Hp = support.MaxHp * 0.9f;
    float allyBefore = ally.Hp, selfBefore = support.Hp;
    Cast(w, support, 0, dummy.Position, ticks: 20);
    Check.True(dummy.Hp < dummy.MaxHp, "bolt hit");
    Check.Near(7f, ally.Hp - allyBefore, 0.3f, "mends the most wounded");
    Check.Near(selfBefore, support.Hp, 0.01f);
    support.Hp = support.MaxHp * 0.2f;
    selfBefore = support.Hp;
    Cast(w, support, 0, dummy.Position, ticks: 20);
    Check.Near(7f, support.Hp - selfBefore, 0.3f, "now the support is the most wounded");

    // Verdant Circle: allies inside heal every 0.5s, enemies inside take damage, nobody overheals.
    var inside = Dummy(w, ally.Position + new Vector2(120, 0));
    support.Hp = support.MaxHp;
    support.Position = ally.Position + new Vector2(-100, 0);
    allyBefore = ally.Hp;
    Cast(w, support, 1, ally.Position, ticks: 60);
    float healed = ally.Hp - allyBefore;
    Check.InRange(14f * 3.5f, 14f * 5.5f, healed, "about four ticks of 14");
    Check.True(inside.Hp < inside.MaxHp, "enemies inside are hurt");
    Check.Near(support.MaxHp, support.Hp, 0.01f, "no overheal");

    var w2 = CombatTests.EmptyWorld();
    var s2 = MakeHero(w2, new Vector2(800, 1000), "support", setup: b => Socket(b, 1, SupportGems.Wellspring));
    var a2 = MakeHero(w2, new Vector2(900, 1300), "vanguard", player: 1);
    Run(w2, 25);
    a2.Hp = a2.MaxHp * 0.5f;
    s2.Position = a2.Position + new Vector2(-100, 0);
    float before2 = a2.Hp;
    Cast(w2, s2, 1, a2.Position, ticks: 60);
    Check.Near(1.3f, (a2.Hp - before2) / healed, 0.05f, "wellspring heals 30% more");
  }

  private static void Totem()
  {
    var w = CombatTests.EmptyWorld();
    var support = MakeHero(w, new Vector2(800, 1000), "support");
    var dummy = Dummy(w, new Vector2(1400, 1000));
    Run(w, 25);
    var events = new List<SimEvent>();
    Cast(w, support, 2, new Vector2(1000, 1000), events: events);
    var totems = Summons(w, SupportHero.Totem);
    Check.Equal(1, totems.Count);
    Check.Near(support.MaxHp * 0.35f, totems[0].MaxHp, 1f);
    Check.Equal(Team.Players, totems[0].Team);
    Run(w, 90, events);
    Check.True(events.Count(e => e.Type == SimEventType.Damage && e.Source == totems[0].Id && e.Target == dummy.Id) >= 3, "shoots about every 0.7s");
    int first = totems[0].Id;
    Cast(w, support, 2, new Vector2(1000, 1100));
    totems = Summons(w, SupportHero.Totem);
    Check.Equal(1, totems.Count, "recasting replaces the totem");
    Check.True(totems[0].Id != first);
    Run(w, 10 * SimConst.TicksPerSecond + 15);
    Check.Equal(0, Summons(w, SupportHero.Totem).Count, "expired");

    var w2 = CombatTests.EmptyWorld();
    var s2 = MakeHero(w2, new Vector2(800, 1000), "support", setup: b => Socket(b, 2, SupportGems.Swarmcall));
    Run(w2, 25);
    Cast(w2, s2, 2, new Vector2(1000, 1000));
    Check.Equal(2, Summons(w2, SupportHero.Totem).Count, "swarmcall adds a totem");
  }

  private static void Pack()
  {
    var w = CombatTests.EmptyWorld();
    var support = MakeHero(w, new Vector2(800, 1000), "support");
    var dummy = Dummy(w, new Vector2(1300, 1000));
    Run(w, 25);
    var events = new List<SimEvent>();
    Cast(w, support, 5, new Vector2(1100, 1000), events: events);
    var hounds = Summons(w, SupportHero.Duskhound);
    Check.Equal(3, hounds.Count);
    Run(w, 120, events);
    var ids = hounds.Select(h => h.Id).ToHashSet();
    Check.True(events.Count(e => e.Type == SimEventType.Damage && ids.Contains(e.Source) && e.Target == dummy.Id) >= 4, "hounds bite");
    Cast(w, support, 5, new Vector2(1100, 1000));
    Check.Equal(3, Summons(w, SupportHero.Duskhound).Count, "a new pack replaces the old one");
    Run(w, 15 * SimConst.TicksPerSecond + 10);
    Check.Equal(0, Summons(w, SupportHero.Duskhound).Count, "expired");

    // Summoned right on top of an enemy (overlapping it): still in reach, they bite.
    var wTop = CombatTests.EmptyWorld();
    var sTop = MakeHero(wTop, new Vector2(800, 1000), "support");
    var dTop = Dummy(wTop, new Vector2(1300, 1000));
    Run(wTop, 25);
    var bites = new List<SimEvent>();
    Cast(wTop, sTop, 5, dTop.Position, ticks: 90, events: bites);
    Check.True(bites.Count(e => e.Type == SimEventType.Damage && e.Target == dTop.Id) >= 3, "hounds on top of their target bite");

    // Frostbound: hounds still standing at the end burst in frost.
    var w2 = CombatTests.EmptyWorld();
    var s2 = MakeHero(w2, new Vector2(800, 1000), "support", setup: b => b.Legendaries.Add(SupportHero.FrostboundPack.Id));
    var d2 = Dummy(w2, new Vector2(1300, 1000));
    Run(w2, 25);
    Cast(w2, s2, 5, new Vector2(1100, 1000));
    Run(w2, 15 * SimConst.TicksPerSecond - 20);
    Check.Equal(3, Summons(w2, SupportHero.Duskhound).Count);
    var burst = new List<SimEvent>();
    Run(w2, 25, burst);
    Check.Equal(0, Summons(w2, SupportHero.Duskhound).Count);
    Check.Equal(3, burst.Count(e => e.Type == SimEventType.ZoneTriggered && e.Sub == (byte)ZoneVisual.FrostNova));
    Check.True(d2.Has(StatusType.Root) && d2.Has(StatusType.Chill), "frozen by the burst");

    // More hounds: Packmaster's Horn and Swarmcall stack.
    var w3 = CombatTests.EmptyWorld();
    var s3 = MakeHero(w3, new Vector2(800, 1000), "support", setup: b =>
    {
      b.Relics.Add(Relics.PackmastersHorn.Id);
      Socket(b, 5, SupportGems.Swarmcall);
    });
    Run(w3, 25);
    Cast(w3, s3, 5, new Vector2(1100, 1000));
    Check.Equal(5, Summons(w3, SupportHero.Duskhound).Count, "3 + horn + swarmcall");
  }

  // ---- legendaries ----

  private static void MageLegendaries()
  {
    // Scorched Path: the wave burns the ground it crossed; Splitshot's extra waves each burn their own path.
    int Path(Action<PlayerBuild>? setup)
    {
      var w = CombatTests.EmptyWorld();
      var mage = MakeHero(w, new Vector2(500, 1000), "mage", setup: setup);
      Run(w, 25);
      Cast(w, mage, 1, new Vector2(2500, 1000), ticks: 45);
      return w.Zones.Count(z => z.Alive && z.Visual == ZoneVisual.FireGround && z.Shape == ZoneShape.Line);
    }
    Check.Equal(0, Path(null));
    Check.Equal(1, Path(b => b.Legendaries.Add(MageHero.ScorchedPath.Id)));
    Check.Equal(3, Path(b =>
    {
      b.Legendaries.Add(MageHero.ScorchedPath.Id);
      Socket(b, 1, SupportGems.Splitshot);
    }));

    // Stormweaver: a storm cloud at every enemy the lash strikes.
    {
      var w = CombatTests.EmptyWorld(6000f, 2000f);
      var mage = MakeHero(w, new Vector2(300, 1000), "mage", setup: b => b.Legendaries.Add(MageHero.Stormweaver.Id));
      var row = Row(w, new Vector2(800, 1000), new Vector2(300, 0), 6);
      Run(w, 25);
      Cast(w, mage, 2, row[0].Position, row[0].Id, ticks: 60);
      Check.Equal(5, CountZones(w, ZoneVisual.StormCloud));
    }

    // Glacial Spikes: the nova flings 8 shards.
    int Shards(Action<PlayerBuild>? setup)
    {
      var w = CombatTests.EmptyWorld();
      var mage = MakeHero(w, new Vector2(1500, 1000), "mage", setup: setup);
      Run(w, 25);
      Cast(w, mage, 4, mage.Position, ticks: 5);
      return w.Projectiles.Count(p => p.Alive && p.Visual == ProjectileVisual.IceShard);
    }
    Check.Equal(0, Shards(null));
    Check.Equal(8, Shards(b => b.Legendaries.Add(MageHero.GlacialSpikes.Id)));

    // Shattered Star: three meteors; Echoing calls the whole shower again.
    int Meteors(Action<PlayerBuild>? setup)
    {
      var w = CombatTests.EmptyWorld();
      var mage = MakeHero(w, new Vector2(800, 1000), "mage", setup: setup);
      Run(w, 25);
      Cast(w, mage, 5, new Vector2(1600, 1000), ticks: 20);
      return CountZones(w, ZoneVisual.Meteor);
    }
    Check.Equal(1, Meteors(null));
    Check.Equal(3, Meteors(b => b.Legendaries.Add(MageHero.ShatteredStar.Id)));
    Check.Equal(6, Meteors(b =>
    {
      b.Legendaries.Add(MageHero.ShatteredStar.Id);
      Socket(b, 5, SupportGems.Echoing);
    }));
  }

  private static void SupportLegendaries()
  {
    // Wandering Grove: the circle forms on you and follows you, lasting 30% longer.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => b.Legendaries.Add(SupportHero.WanderingGrove.Id));
      Run(w, 25);
      Cast(w, support, 1, new Vector2(1500, 1000));
      var zone = w.Zones.Single(z => z.Alive && z.Visual == ZoneVisual.HealingGround);
      Check.Near(0f, Vector2.Distance(zone.Position, support.Position), 1f);
      Check.Near(6.5f, zone.TotalDuration, 0.01f);
      support.Position = new Vector2(1200, 1400);
      Run(w, 2);
      Check.Near(0f, Vector2.Distance(zone.Position, support.Position), 1f, "moves with you");
    }

    // Ancestral Voice: the totem fires your Spirit Bolt, and its bolts mend you.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => b.Legendaries.Add(SupportHero.AncestralVoice.Id));
      var dummy = Dummy(w, new Vector2(1400, 1000));
      Run(w, 25);
      var events = new List<SimEvent>();
      Cast(w, support, 2, new Vector2(1000, 1000), events: events);
      var totem = Summons(w, SupportHero.Totem).Single();
      support.Hp = support.MaxHp * 0.5f;
      float before = support.Hp;
      Run(w, 90, events);
      // Its damage counts for Hearth Totem (the summoning ability); the mending shows they are Spirit Bolts.
      int hearth = Ability("support.totem");
      Check.True(events.Count(e => e.Type == SimEventType.Damage && e.Source == totem.Id && e.Def == hearth) >= 3, "totem shoots");
      Check.True(support.Hp > before + 14f, "spirit bolts: they mend you");
      Check.True(dummy.Hp < dummy.MaxHp);
    }

    // Thicket Hex: the thicket roots again after the first root has worn off.
    bool RootedLate(Action<PlayerBuild>? setup)
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: setup);
      var dummy = Dummy(w, new Vector2(1300, 1000));
      Run(w, 25);
      Cast(w, support, 3, dummy.Position, ticks: 1);
      Run(w, (int)(2.5f * SimConst.TicksPerSecond));
      return dummy.Has(StatusType.Root);
    }
    Check.False(RootedLate(null));
    Check.True(RootedLate(b => b.Legendaries.Add(SupportHero.ThicketHex.Id)));

    // Ward of Thorns: breaking the ward bursts thorns around the ally.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => b.Legendaries.Add(SupportHero.WardOfThorns.Id));
      var ally = MakeHero(w, new Vector2(1100, 1000), "vanguard", player: 1);
      var dummy = Dummy(w, new Vector2(1250, 1000));
      Run(w, 25);
      Cast(w, support, 4, ally.Position, ally.Id);
      Check.True(ally.Shield > 100f);
      Run(w, 10);
      Check.Near(dummy.MaxHp, dummy.Hp, 0.01f, "nothing until the shield breaks");
      w.ApplyHit(ally, new HitSpec { Damage = 400f, Type = DamageType.Physical, SourceId = dummy.Id, SourceTeam = Team.Enemies, SourcePlayer = -1, AbilityId = -1 }, dummy);
      Run(w, 3);
      Check.True(dummy.Hp < dummy.MaxHp - 100f, "thorns burst");
      Check.True(dummy.Has(StatusType.Root));
    }
  }

  private static void VanguardLegendaries()
  {
    float Release(bool legendary, float incoming)
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(800, 1000), "vanguard", setup: b =>
      {
        if (legendary) b.Legendaries.Add(VanguardHero.VengefulBellow.Id);
      });
      var dummy = Dummy(w, new Vector2(1000, 1000));
      Run(w, 25);
      var events = new List<SimEvent>();
      Cast(w, hero, 4, hero.Position, ticks: 5, events: events);
      for (int i = 0; i < 4 && incoming > 0f; i++)
      {
        w.ApplyHit(hero, new HitSpec { Damage = incoming / 4f, Type = DamageType.Physical, SourceId = dummy.Id, SourceTeam = Team.Enemies, SourcePlayer = -1, AbilityId = -1 }, dummy);
        Run(w, 10, events);
      }
      Run(w, 6 * SimConst.TicksPerSecond, events);
      int bellow = Ability("vanguard.bellow");
      return events.Where(e => e.Type == SimEventType.Damage && e.Def == bellow && e.Target == dummy.Id).Sum(e => e.Amount);
    }
    Check.Near(0f, Release(false, 400f), 0.01f, "plain bellow deals no damage");
    float idle = Release(true, 0f);
    float hurt = Release(true, 400f);
    Check.True(idle > 30f, "at least the minimum");
    Check.True(hurt > idle * 2.5f, $"stored damage released ({idle:0} vs {hurt:0})");

    int Eruptions(bool legendary)
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(800, 1000), "vanguard", setup: b =>
      {
        if (legendary) b.Legendaries.Add(VanguardHero.FaultLine.Id);
      });
      Run(w, 25);
      Cast(w, hero, 5, new Vector2(1500, 1000), ticks: 10);
      int rift = Ability("vanguard.rift");
      return w.Zones.Count(z => z.Alive && z.AbilityId == rift);
    }
    Check.Equal(1, Eruptions(false));
    Check.Equal(VanguardHero.FaultLineEruptions, Eruptions(true));
  }

  private static void MarksmanLegendaries()
  {
    // Hunter's Rain: the arrow rain follows the enemy nearest the target point.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(800, 1000), "marksman", setup: b => b.Legendaries.Add(MarksmanHero.HuntersRain.Id));
      var prey = Dummy(w, new Vector2(1500, 1000));
      Run(w, 25);
      Cast(w, hero, 2, new Vector2(1600, 1050), ticks: 8);
      var zone = w.Zones.Single(z => z.Alive && z.Visual == ZoneVisual.ArrowRain);
      Check.Equal(prey.Id, zone.FollowUnitId);
      Check.Near(3.5f + 1f, zone.TotalDuration, 0.01f);
      prey.Position = new Vector2(1700, 1300);
      Run(w, 2);
      Check.Near(0f, Vector2.Distance(zone.Position, prey.Position), 1f);
    }

    // Gathering Thorns: a sprung snare drags in enemies from outside its radius and hits them.
    float Gathered(bool legendary, out bool hit)
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(800, 1000), "marksman", setup: b =>
      {
        if (legendary) b.Legendaries.Add(MarksmanHero.GatheringThorns.Id);
      });
      Run(w, 25);
      var center = new Vector2(1400, 1000);
      Cast(w, hero, 4, center, ticks: 30);
      var outside = Dummy(w, center + new Vector2(0, 320));
      Run(w, 30);
      Dummy(w, center + new Vector2(10, 0));
      Run(w, 60);
      hit = outside.Hp < outside.MaxHp;
      return Vector2.Distance(outside.Position, center);
    }
    float plain = Gathered(false, out bool plainHit);
    float pulled = Gathered(true, out bool pulledHit);
    Check.False(plainHit);
    Check.True(pulledHit, "caught by the wider snap");
    Check.True(pulled < plain - 100f, $"dragged towards the centre ({plain:0} -> {pulled:0})");
  }

  // ---- gems and relics in play ----

  private static void Aftershock()
  {
    var w = CombatTests.EmptyWorld();
    var mage = MakeHero(w, new Vector2(500, 1000), "mage", setup: b => Socket(b, 1, SupportGems.Aftershock, 3));
    var column = Row(w, new Vector2(1000, 920), new Vector2(0, 40), 5, hp: 5f);
    Run(w, 25);
    var events = new List<SimEvent>();
    Cast(w, mage, 1, new Vector2(1500, 1000), ticks: 60, events: events);
    Check.Equal(5, column.Count(u => u.Dead));
    int tide = Ability("mage.tide");
    Check.Equal(2, events.Count(e => e.Type == SimEventType.Cast && e.Def == tide), "one recast for five kills at once");
  }

  private static void GemsInPlay()
  {
    // Catalyst: more damage per elemental status on the target, less against clean targets.
    var w = CombatTests.EmptyWorld();
    var clean = Dummy(w, new Vector2(1000, 600));
    var marked = Dummy(w, new Vector2(1000, 1400));
    Run(w, 25);
    w.ApplyStatus(marked, StatusType.Chill, 10f, 0.1f, 0);
    w.ApplyStatus(marked, StatusType.Burn, 10f, 1f, 0);
    var hit = new HitSpec { Damage = 100f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1, StatusBonus = 0.2f, NoStatusPenalty = 0.2f };
    Check.Near(1.4f, World.StatusDamageMult(marked, in hit), 0.001f);
    Check.Near(0.8f, World.StatusDamageMult(clean, in hit), 0.001f);
    float a = w.ApplyHit(marked, in hit, null);
    float b = w.ApplyHit(clean, in hit, null);
    Check.Near(1.75f, a / b, 0.01f);

    // Tailwind: casting a buff hastes you and allies close by.
    var w2 = CombatTests.EmptyWorld();
    var hero = MakeHero(w2, new Vector2(800, 1000), "vanguard", setup: bb => Socket(bb, 4, SupportGems.Tailwind));
    var near = MakeHero(w2, new Vector2(1100, 1000), "marksman", player: 1);
    var far = MakeHero(w2, new Vector2(2500, 1000), "mage", player: 2);
    Run(w2, 25);
    Cast(w2, hero, 4, hero.Position, ticks: 5);
    Check.True(hero.Has(StatusType.Haste) && near.Has(StatusType.Haste));
    Check.False(far.Has(StatusType.Haste));

    // Quickpulse: periodic zones tick faster but end sooner.
    var w3 = CombatTests.EmptyWorld();
    var support = MakeHero(w3, new Vector2(800, 1000), "support", setup: bb => Socket(bb, 1, SupportGems.Quickpulse));
    var archer = MakeHero(w3, new Vector2(800, 400), "marksman", player: 1, setup: bb => Socket(bb, 2, SupportGems.Quickpulse));
    Run(w3, 25);
    Cast(w3, support, 1, new Vector2(1200, 1000), ticks: 5);
    Cast(w3, archer, 2, new Vector2(1200, 400), ticks: 5);
    var circle = w3.Zones.Single(z => z.Alive && z.Visual == ZoneVisual.HealingGround);
    Check.Near(0.5f / 1.3f, circle.TickInterval, 0.001f);
    Check.Near(5f * 0.8f, circle.TotalDuration, 0.001f);
    var rain = w3.Zones.Single(z => z.Alive && z.Visual == ZoneVisual.ArrowRain);
    Check.Near(0.35f / 1.3f, rain.TickInterval, 0.001f);
  }

  private static HitSpec From(Unit hero, float damage) => new()
  {
    Damage = damage,
    Type = DamageType.Physical,
    SourceId = hero.Id,
    SourcePlayer = hero.OwnerPlayer,
    SourceTeam = hero.Team,
    AbilityId = -1,
  };

  private static Unit Weak(World w, Vector2 pos, float hp = 5f)
  {
    var u = w.SpawnEnemy(HordeEnemies.Shambler, pos, applyRoomAffixes: false);
    u.MaxHp = u.Hp = hp;
    w.ApplyStatus(u, StatusType.Stun, 1000f, 1f, 0);
    return u;
  }

  private static void HordeCaps()
  {
    // Lifesteal: a burst of 30 big hits heals at most two seconds' worth (2 x 5% of max HP), then 5% a second.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman");
      var dummy = Dummy(w, new Vector2(800, 1000), hp: 1e9f);
      Run(w, 25);
      hero.Hp = hero.MaxHp * 0.2f;
      var hit = From(hero, 1000f);
      hit.Lifesteal = 0.5f;
      float before = hero.Hp;
      for (int i = 0; i < 30; i++) w.ApplyHit(dummy, in hit, hero);
      Check.Near(hero.MaxHp * World.LifestealCapPerSecond * 2f, hero.Hp - before, 1f, "burst capped");
      Run(w, SimConst.TicksPerSecond);
      before = hero.Hp;
      for (int i = 0; i < 30; i++) w.ApplyHit(dummy, in hit, hero);
      Check.Near(hero.MaxHp * World.LifestealCapPerSecond, hero.Hp - before, 2f, "then 5% a second");
    }

    // Kill blasts (Detonating): 20 kills in one moment set off at most 6 blasts.
    {
      var w = CombatTests.EmptyWorld(6000f, 2000f);
      var hero = MakeHero(w, new Vector2(300, 1000), "vanguard");
      var victims = new List<Unit>();
      for (int i = 0; i < 20; i++) victims.Add(Weak(w, new Vector2(600 + 250 * i, 1000)));
      Run(w, 25);
      w.Events.Clear();
      var hit = From(hero, 100f);
      hit.ExplodeOnKill = 0.5f;
      foreach (var v in victims) w.ApplyHit(v, in hit, hero);
      Check.True(victims.All(v => v.Dead));
      int blasts = w.Events.Count(e => e.Type == SimEventType.ZoneTriggered && e.Sub == (byte)ZoneVisual.Eruption);
      Check.Equal((int)World.KillBlastsPerSecond, blasts, "blasts capped");
    }

    // Carrion Feast: 60 fodder kills at once heal 5% of max HP; a captain still heals 15%.
    {
      var w = CombatTests.EmptyWorld(6000f, 2000f);
      var hero = MakeHero(w, new Vector2(300, 1000), "vanguard", setup: b => b.Relics.Add(Relics.CarrionFeast.Id));
      var victims = new List<Unit>();
      for (int i = 0; i < 60; i++) victims.Add(Weak(w, new Vector2(600 + 40 * (i % 30), 900 + 200 * (i / 30))));
      var captain = w.SpawnEnemy(CaptainEnemies.BastionWarden, new Vector2(900, 1600), applyRoomAffixes: false);
      w.ApplyStatus(captain, StatusType.Stun, 1000f, 1f, 0);
      Run(w, 45);
      hero.Hp = hero.MaxHp * 0.2f;
      float before = hero.Hp;
      foreach (var v in victims) w.ApplyHit(v, From(hero, 100f), hero);
      Check.Near(hero.MaxHp * Relics.CarrionPerSecond, hero.Hp - before, 1f, "fodder kills: bounded");
      captain.Hp = 1f;
      before = hero.Hp;
      w.ApplyHit(captain, From(hero, 100f), hero);
      Check.True(captain.Dead);
      Check.True(hero.Hp - before >= hero.MaxHp * 0.15f - 1f, $"a captain still feeds well ({(hero.Hp - before) / hero.MaxHp:0.00})");
    }

    // Knockback never throws fodder further than the cap, however strong the hit.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(300, 1000), "vanguard");
      var fodder = Weak(w, new Vector2(800, 1000), hp: 1e6f);
      Run(w, 25);
      var start = fodder.Position;
      var hit = From(hero, 1f);
      hit.Knockback = 3000f;
      hit.KnockOrigin = start - new Vector2(50f, 0f);
      w.ApplyHit(fodder, in hit, hero);
      Run(w, 30);
      float moved = Vector2.Distance(start, fodder.Position);
      Check.True(moved > 100f && moved <= World.FodderKnockCap + 160f, $"thrown {moved:0}");

      // A pull drags fodder part of the way in: the crowd is gathered, not piled on one point.
      var centre = new Vector2(2000f, 1000f);
      var far = Weak(w, centre + new Vector2(500f, 0f), hp: 1e6f);
      Run(w, 25);
      var pull = From(hero, 0f).WithPull(2000f, centre);
      w.ApplyHit(far, in pull, hero);
      Run(w, 15);
      float left = Vector2.Distance(far.Position, centre);
      Check.True(left < 300f && left > 150f, $"pulled to {left:0} from the centre");
    }
  }

  private static void RecastAndMendCaps()
  {
    // Skyfall with Aftershock, its burning ground killing enemies walked in one by one: one recast in all.
    {
      var w = CombatTests.EmptyWorld();
      var mage = MakeHero(w, new Vector2(500, 1000), "mage", setup: b => Socket(b, 5, SupportGems.Aftershock, 3));
      Run(w, 25);
      var events = new List<SimEvent>();
      var at = new Vector2(1100, 1000);
      mage.Hero!.Cooldowns[5] = 0f;
      w.HeroCastCommand(mage, 5, at, 0);
      for (int t = 0; t < 8 * SimConst.TicksPerSecond; t++)
      {
        if (t % 8 == 0) Weak(w, at + new Vector2((t % 3 - 1) * 40f, (t % 5 - 2) * 30f), hp: 1f);
        w.Step();
        events.AddRange(w.Events);
        w.Events.Clear();
      }
      int skyfall = Ability("mage.skyfall");
      int kills = events.Count(e => e.Type == SimEventType.Death);
      Check.True(kills >= 20, $"the ground kept killing ({kills})");
      Check.Equal(2, events.Count(e => e.Type == SimEventType.Cast && e.Def == skyfall), "the cast and one recast");
    }

    // Spirit Bolt with Piercing Tip through three enemies: one mend.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => Socket(b, 0, SupportGems.PiercingTip, 3));
      var ally = MakeHero(w, new Vector2(800, 1400), "vanguard", player: 1);
      var row = Row(w, new Vector2(1100, 1000), new Vector2(60, 0), 3);
      Run(w, 25);
      ally.Hp = ally.MaxHp * 0.5f;
      float before = ally.Hp;
      Cast(w, support, 0, row[2].Position, ticks: 25);
      Check.Equal(3, Damaged(row), "pierced all three");
      Check.Near(7f, ally.Hp - before, 0.3f, "mended once");
    }
  }

  private static void CrowdKit()
  {
    // Quickdraw pierces two enemies: the second and third in line are hit too, the fourth is not.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman");
      var row = Row(w, new Vector2(800, 1000), new Vector2(60, 0), 4);
      Run(w, 25);
      Cast(w, hero, 0, row[3].Position, ticks: 20);
      Check.True(row[0].Hp < row[0].MaxHp && row[1].Hp < row[1].MaxHp && row[2].Hp < row[2].MaxHp, "pierces two");
      Check.Near(row[3].MaxHp, row[3].Hp, 0.01f, "stops at the third");
    }

    // Relentless Volley: when the mark falls the arrows move on to the nearest enemy.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman");
      var first = Weak(w, new Vector2(1000, 1000), hp: 40f);
      var next = Dummy(w, new Vector2(1250, 1000));
      Run(w, 25);
      Cast(w, hero, 5, first.Position, targetId: first.Id, ticks: 3 * SimConst.TicksPerSecond);
      Check.True(first.Dead, "the first mark fell");
      Check.True(next.Hp < next.MaxHp && next.Has(StatusType.Marked), "the mark moved on");
    }

    // Hearth Totem: each bolt passes through two enemies (three in a row are hit by one bolt).
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(400, 1000), "support");
      var row = Row(w, new Vector2(1100, 1000), new Vector2(50, 0), 4);
      Run(w, 25);
      var events = new List<SimEvent>();
      Cast(w, support, 2, new Vector2(800, 1000), ticks: 40, events: events);
      var totem = Summons(w, SupportHero.Totem)[0];
      var hitTargets = events.Where(e => e.Type == SimEventType.Damage && e.Source == totem.Id).Select(e => e.Target).Distinct().ToList();
      Check.True(hitTargets.Contains(row[0].Id) && hitTargets.Contains(row[1].Id) && hitTargets.Contains(row[2].Id), "through two");
      Check.False(hitTargets.Contains(row[3].Id), "not three");
    }
  }

  private static void TriggeredRelics()
  {
    // Pyre Lantern: a burning enemy you kill bursts and ignites its neighbours.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman", setup: b => b.Relics.Add(Relics.PyreLantern.Id));
      var victim = Dummy(w, new Vector2(1000, 1000), hp: 2000f);
      var neighbour = Dummy(w, new Vector2(1150, 1000));
      Run(w, 25);
      w.ApplyStatus(victim, StatusType.Burn, 5f, 1f, hero.Id);
      w.ApplyHit(victim, From(hero, 5000f), hero);
      Check.True(victim.Dead);
      Check.True(neighbour.Hp < neighbour.MaxHp && neighbour.Has(StatusType.Burn));
    }

    // Rime Locket: hits on chilled enemies sometimes freeze them.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman", setup: b => b.Relics.Add(Relics.RimeLocket.Id));
      var target = Dummy(w, new Vector2(1000, 1000));
      Run(w, 25);
      bool rooted = false;
      for (int i = 0; i < 40 && !rooted; i++)
      {
        w.ApplyStatus(target, StatusType.Chill, 2f, 0.2f, hero.Id);
        w.ApplyHit(target, From(hero, 1f), hero);
        rooted = target.Has(StatusType.Root);
      }
      Check.True(rooted);
    }

    // Stormcaller Coil: every 6th hit on a shocked enemy calls lightning around it.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(500, 1000), "marksman", setup: b => b.Relics.Add(Relics.StormcallerCoil.Id));
      var target = Dummy(w, new Vector2(1000, 1000));
      var neighbour = Dummy(w, new Vector2(1100, 1000));
      Run(w, 25);
      w.ApplyStatus(target, StatusType.Shock, 10f, 0.1f, hero.Id);
      for (int i = 0; i < 5; i++) w.ApplyHit(target, From(hero, 1f), hero);
      Check.Near(neighbour.MaxHp, neighbour.Hp, 0.01f);
      w.ApplyHit(target, From(hero, 1f), hero);
      Check.True(neighbour.Hp < neighbour.MaxHp - 40f, "struck on the 6th hit");
    }

    // Wayfarer's Cinders: a movement ability leaves embers where you stood.
    {
      var w = CombatTests.EmptyWorld();
      var hero = MakeHero(w, new Vector2(800, 1000), "marksman", setup: b => b.Relics.Add(Relics.WayfarersCinders.Id));
      var dummy = Dummy(w, new Vector2(800, 1150));
      Run(w, 25);
      Cast(w, hero, 3, new Vector2(800, 400), ticks: 15);
      Check.True(dummy.Hp < dummy.MaxHp && dummy.Has(StatusType.Burn));
    }

    // Overflowing Chalice: overhealing becomes a shield, capped.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => b.Relics.Add(Relics.OverflowingChalice.Id));
      var ally = MakeHero(w, new Vector2(1000, 1000), "vanguard", player: 1);
      Run(w, 25);
      w.Heal(ally, 60f, support, -1);
      Check.Near(30f, ally.Shield, 0.5f, "half of 60 overflow");
      w.Heal(ally, 1000f, support, -1);
      Check.Near(ally.MaxHp * 0.15f, ally.Shield, 0.5f, "capped at 15% max hp");
    }

    // Warden's Covenant: warding an ally shields you too.
    {
      var w = CombatTests.EmptyWorld();
      var support = MakeHero(w, new Vector2(800, 1000), "support", setup: b => b.Relics.Add(Relics.WardensCovenant.Id));
      var ally = MakeHero(w, new Vector2(1000, 1000), "vanguard", player: 1);
      Run(w, 25);
      Cast(w, support, 4, ally.Position, ally.Id);
      Check.Near(130f * 0.3f, support.Shield, 1f);
    }
  }

  // ---- bots ----

  private static void BotSkills()
  {
    var prev = new Snapshot { Tick = 10 };
    var now = new Snapshot { Tick = 11 };
    void Shot(int id, Vector2 from, Vector2 to, Team team)
    {
      ref var a = ref prev.AddProjectile();
      a.Id = id;
      a.Position = from;
      a.Team = team;
      a.Radius = 12f;
      a.Angle = MathF.Atan2(to.Y - from.Y, to.X - from.X);
      ref var b = ref now.AddProjectile();
      b = a;
      b.Position = to;
    }
    Shot(1, new Vector2(500, 1000), new Vector2(520, 1000), Team.Enemies);
    var trail = new Dictionary<int, Vector2> { [1] = new Vector2(500, 1000) };
    var dodge = BotController.DodgeVector(now, prev.Tick, trail, new Vector2(900, 1010), 38f, 1);
    Check.True(MathF.Abs(dodge.Y) > 1f && MathF.Abs(dodge.X) < 0.01f, $"sidesteps across the path: {dodge}");
    Check.True(dodge.Y > 0f, "away from the line it is already off");
    Check.Equal(Vector2.Zero, BotController.DodgeVector(now, prev.Tick, trail, new Vector2(900, 1200), 38f, 1), "will miss");
    Check.Equal(Vector2.Zero, BotController.DodgeVector(now, prev.Tick, trail, new Vector2(300, 1000), 38f, 1), "flying away");
    Check.Equal(Vector2.Zero, BotController.DodgeVector(now, prev.Tick, trail, new Vector2(2000, 1000), 38f, 1), "too far to matter yet");

    // Gem swaps: a higher level of the same gem, or a clearly better gem, replaces the socketed one.
    var build = new PlayerBuild { HeroId = MarksmanHero.Def.Id };
    Socket(build, 0, SupportGems.Splitshot, 1);
    var order = new List<int> { 0 };
    var better = build.AddGem(SupportGems.Splitshot.Id, 2);
    Check.Equal(0, BotController.UpgradeSocketFor(build, better.Def!, better.Level, order, out int socket));
    Check.Equal(0, socket);
    var same = build.AddGem(SupportGems.PiercingTip.Id, 1);
    Check.Equal(-1, BotController.UpgradeSocketFor(build, same.Def!, same.Level, order, out _), "no sideways swaps");
    var strong = build.AddGem(SupportGems.KeenEdge.Id, 3);
    Check.Equal(0, BotController.UpgradeSocketFor(build, strong.Def!, strong.Level, order, out _));
  }

  private static (ulong, int, byte[]) PlayAllFour()
  {
    var session = new LocalSession(91, "A");
    var seats = new List<ISession> { session, session.AddLocalPlayer("B"), session.AddLocalPlayer("C"), session.AddLocalPlayer("D") };
    string[] keys = { "vanguard", "marksman", "mage", "support" };
    var bots = seats.Select((s, i) => new BotController(s, Content.Heroes.Require(keys[i]).Id, (ulong)(i + 1))).ToList();
    session.BeforeTick += _ =>
    {
      foreach (var b in bots) b.Update();
    };
    for (int i = 0; i < 30 * 120; i++) session.Step();
    var writer = new ByteWriter();
    session.CurrentSnapshot.Write(writer);
    return (session.Host.World.StateHash(), session.Host.RoomNumber, writer.ToArray());
  }

  private static void Determinism()
  {
    var a = PlayAllFour();
    var b = PlayAllFour();
    Check.True(a.Item2 >= 2, "made progress");
    Check.Equal(a.Item1, b.Item1);
    Check.True(a.Item3.AsSpan().SequenceEqual(b.Item3), "identical snapshots");
  }

  private static void ZeroAllocation()
  {
    var w = CombatTests.EmptyWorld();
    var heroes = new[]
    {
      MakeHero(w, new Vector2(600, 600), "vanguard", 0, b =>
      {
        b.Legendaries.Add(VanguardHero.VengefulBellow.Id);
        b.Legendaries.Add(VanguardHero.FaultLine.Id);
        Socket(b, 4, SupportGems.Tailwind);
      }),
      MakeHero(w, new Vector2(600, 1400), "marksman", 1, b =>
      {
        b.Legendaries.Add(MarksmanHero.HuntersRain.Id);
        b.Legendaries.Add(MarksmanHero.GatheringThorns.Id);
        Socket(b, 2, SupportGems.Quickpulse);
        b.Relics.Add(Relics.StormcallerCoil.Id);
      }),
      MakeHero(w, new Vector2(500, 1000), "mage", 2, b =>
      {
        b.Legendaries.Add(MageHero.ScorchedPath.Id);
        b.Legendaries.Add(MageHero.Stormweaver.Id);
        b.Legendaries.Add(MageHero.Rewind.Id);
        b.Legendaries.Add(MageHero.GlacialSpikes.Id);
        b.Legendaries.Add(MageHero.ShatteredStar.Id);
        Socket(b, 1, SupportGems.Aftershock, 3);
        Socket(b, 2, SupportGems.Echoing);
        Socket(b, 2, SupportGems.Conduit);
        Socket(b, 5, SupportGems.Echoing);
        b.Relics.Add(Relics.PyreLantern.Id);
        b.Relics.Add(Relics.WayfarersCinders.Id);
      }),
      MakeHero(w, new Vector2(800, 1000), "support", 3, b =>
      {
        b.Legendaries.Add(SupportHero.AncestralVoice.Id);
        b.Legendaries.Add(SupportHero.ThicketHex.Id);
        b.Legendaries.Add(SupportHero.WardOfThorns.Id);
        b.Legendaries.Add(SupportHero.FrostboundPack.Id);
        Socket(b, 5, SupportGems.Swarmcall);
        b.Relics.Add(Relics.OverflowingChalice.Id);
        b.Relics.Add(Relics.WardensCovenant.Id);
      }),
    };
    var rng = new Rng(5);
    var enemies = new List<Unit>();
    for (int i = 0; i < 24; i++) enemies.Add(Dummy(w, new Vector2(1300 + rng.NextFloat() * 1500, 300 + rng.NextFloat() * 1400), hp: 400f));
    Run(w, 25);

    int round = 0;
    void Tick()
    {
      if (w.Tick % 7 == 0)
      {
        var hero = heroes[round % heroes.Length];
        int slot = (round / heroes.Length) % SimConst.AbilitySlots;
        round++;
        var target = enemies[round % enemies.Count];
        hero.Hero!.Cooldowns[slot] = 0f;
        var ally = heroes[(round + 1) % heroes.Length];
        bool allySpell = hero.Hero.Slots[slot].Def.Targeting == TargetingType.UnitAlly;
        w.HeroCastCommand(hero, slot, allySpell ? ally.Position : target.Position, allySpell ? ally.Id : target.Id);
      }
      // Keep a full room: revive the dead dummies where they fell.
      foreach (var e in enemies)
        if (e.Hp < 50f) e.Hp = e.MaxHp;
      foreach (var h in heroes)
        if (h.Hp < h.MaxHp * 0.5f) h.Hp = h.MaxHp;
      w.Step();
      w.Events.Clear();
    }
    for (int i = 0; i < 1200; i++) Tick();
    long allocated = 0;
    var where = new List<string>();
    for (int i = 0; i < 900; i++)
    {
      long t0 = GC.GetAllocatedBytesForCurrentThread();
      Tick();
      long bytes = GC.GetAllocatedBytesForCurrentThread() - t0;
      if (bytes > 0) where.Add($"tick {i} round {round}: {bytes}B (units {w.Units.Count}, zones {w.Zones.Count}, projectiles {w.Projectiles.Count}, effects {w.Effects.Count})");
      allocated += bytes;
    }
    if (allocated > 0) Console.WriteLine("    " + string.Join("\n    ", where));
    Check.True(round > 200, "cast a lot");
    Check.Equal(0L, allocated, "bytes allocated over 900 ticks");
  }
}
