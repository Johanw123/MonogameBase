using System;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>Gems, stat blocks, shards, legendaries and the content tables.</summary>
public static class BuildTests
{
  public static void Register(TestRunner t)
  {
    t.Add("content tables are populated and ids are consistent", ContentTables);
    t.Add("gem tag validation", GemTags);
    t.Add("socket rules: fit, socket count, one copy per ability", SocketRules);
    t.Add("gem bundle maths: additive counts, multiplicative damage", GemBundleMaths);
    t.Add("quickening shortens the basic attack interval once", QuickeningBasic);
    t.Add("stat block: (base + flat) x (1 + increased) x more, with caps", StatBlockMaths);
    t.Add("shards raise ability values and cooldowns", Shards);
    t.Add("legendaries modify their ability", Legendaries);
    t.Add("descriptions show current numbers", Descriptions);
    t.Add("combine two identical gems into the next level", Combine);
  }

  private static PlayerBuild Build(string hero)
  {
    var b = new PlayerBuild { HeroId = Content.Heroes.Require(hero).Id };
    return b;
  }

  private static AbilityDef Ability(string hero, int slot) => Content.Heroes.Require(hero).Abilities[slot];

  private static void ContentTables()
  {
    Check.True(Content.Heroes.Count >= 2);
    Check.True(Content.Gems.Count >= 14);
    Check.True(Content.Relics.Count >= 8);
    Check.True(Content.Layouts.Count >= 3);
    int normal = 0, hook = 0, boss = 0;
    foreach (var e in Content.Encounters.All)
    {
      if (e.Kind == RoomKind.Boss) boss++;
      else if (e.Hook != null) hook++;
      else normal++;
    }
    Check.True(normal >= 8 && hook >= 2 && boss >= 1, $"{normal} normal, {hook} hook, {boss} boss");
    int trash = 0, captains = 0;
    foreach (var e in Content.Enemies.All)
    {
      if (e.Rank == UnitRank.Trash) trash++;
      if (e.Rank == UnitRank.Captain) captains++;
    }
    Check.True(trash >= 6 && captains >= 3);
    foreach (var h in Content.Heroes.All)
    {
      Check.Equal(SimConst.AbilitySlots, h.Abilities.Length);
      Check.True(h.Legendaries.Count >= 2, h.Name);
      Check.True(h.Abilities[0].IsBasicAttack && h.Abilities[5].IsUltimate);
    }
    for (int i = 0; i < Content.Abilities.Count; i++)
    {
      Check.Equal(i, Content.Abilities[i].Id);
      Check.True(ReferenceEquals(Content.Abilities[i], Content.Abilities.Find(Content.Abilities[i].Key)));
    }
    Check.True(Content.Heroes.Get(-1) == null && Content.Heroes.Get(9999) == null, "bad ids give null");
  }

  private static void GemTags()
  {
    var quickdraw = Ability("marksman", 0);
    var stomp = Ability("vanguard", 2);
    var rush = Ability("vanguard", 1);
    var snare = Ability("marksman", 4);
    var roll = Ability("marksman", 3);
    Check.True(SupportGems.Splitshot.Fits(quickdraw.Tags));
    Check.False(SupportGems.Splitshot.Fits(stomp.Tags), "stomp has no projectiles");
    Check.True(SupportGems.Arcing.Fits(quickdraw.Tags), "requires any of projectile/chain");
    Check.False(SupportGems.Arcing.Fits(stomp.Tags));
    Check.True(SupportGems.Echoing.Fits(stomp.Tags), "spell");
    Check.True(SupportGems.Echoing.Fits(snare.Tags));
    Check.False(SupportGems.Echoing.Fits(rush.Tags), "not a spell");
    Check.False(SupportGems.Echoing.Fits(quickdraw.Tags), "attacks are not spells");
    Check.True(SupportGems.Widening.Fits(stomp.Tags));
    Check.False(SupportGems.Widening.Fits(quickdraw.Tags));
    Check.False(SupportGems.Overcharge.Fits(roll.Tags), "no damage type on a pure movement skill");
    Check.True(SupportGems.Quickening.Fits(roll.Tags), "no requirements");
  }

  private static void SocketRules()
  {
    var b = Build("marksman");
    var split = b.AddGem(SupportGems.Splitshot.Id, 1);
    var split2 = b.AddGem(SupportGems.Splitshot.Id, 2);
    var widen = b.AddGem(SupportGems.Widening.Id, 1);
    Check.True(GameHost.CanSocket(b, split.Uid, 0, 0));
    Check.False(GameHost.CanSocket(b, split.Uid, 0, 1), "only one socket at start");
    Check.False(GameHost.CanSocket(b, widen.Uid, 0, 0), "tag mismatch");
    Check.False(GameHost.CanSocket(b, 999, 0, 0), "unknown gem");
    Check.False(GameHost.CanSocket(b, split.Uid, 6, 0), "bad slot");
    b.SocketCounts[0] = 2;
    b.Sockets[0] = split.Uid;
    Check.False(GameHost.CanSocket(b, split2.Uid, 0, 1), "one copy of a gem type per ability");
    Check.True(GameHost.CanSocket(b, split2.Uid, 0, 0), "replacing the same socket is fine");
  }

  private static void GemBundleMaths()
  {
    var b = Build("marksman");
    var hero = b.Hero!;
    var stats = new StatBlock();
    BuildCalc.ComputeHeroStats(hero, b, stats);
    var plain = BuildCalc.ComputeSlot(hero, b, stats, 1);
    b.SocketCounts[1] = 3;
    b.Sockets[1 * SimConst.MaxSockets + 0] = b.AddGem(SupportGems.Splitshot.Id, 1).Uid;
    b.Sockets[1 * SimConst.MaxSockets + 1] = b.AddGem(SupportGems.PiercingTip.Id, 1).Uid;
    b.Sockets[1 * SimConst.MaxSockets + 2] = b.AddGem(SupportGems.Overcharge.Id, 2).Uid;
    var s = BuildCalc.ComputeSlot(hero, b, stats, 1);
    Check.Equal(2, s.Cast.ExtraProjectiles);
    Check.Equal(2, s.Cast.Pierce);
    float expected = plain.Cast.DamageMult * (1f - 0.25f) * (1f - 0.1f) * (1f + 0.35f);
    Check.Near(expected, s.Cast.DamageMult, 1e-4f);
    int dmg = s.Def.IndexOf("damage");
    Check.True(dmg >= 0, "lance has a damage value");
    Check.Near(plain.V(dmg) * (expected / plain.Cast.DamageMult), s.V(dmg), 0.01f);
    // A gem that does not fit is ignored even if forced into a socket.
    b.Sockets[1 * SimConst.MaxSockets + 2] = b.AddGem(SupportGems.Widening.Id, 3).Uid;
    var s2 = BuildCalc.ComputeSlot(hero, b, stats, 1);
    Check.Near(plain.Cast.AreaMult, s2.Cast.AreaMult, 1e-5f);
  }

  private static void QuickeningBasic()
  {
    var b = Build("marksman");
    var hero = b.Hero!;
    var stats = new StatBlock();
    BuildCalc.ComputeHeroStats(hero, b, stats);
    var plain = BuildCalc.ComputeSlot(hero, b, stats, 0);
    b.Sockets[0] = b.AddGem(SupportGems.Quickening.Id, 1).Uid;
    var quick = BuildCalc.ComputeSlot(hero, b, stats, 0);
    Check.Near(plain.Cooldown * 0.85f, quick.Cooldown, 1e-4f);
    Check.Near(plain.WindUp, quick.WindUp, 1e-5f, "wind-up follows attack speed only");
  }

  private static void StatBlockMaths()
  {
    var s = new StatBlock();
    s.SetBase(StatId.MaxHp, 500f);
    s.Add(StatModifier.Flat(StatId.MaxHp, 100f));
    s.Add(StatModifier.Inc(StatId.MaxHp, 0.2f));
    s.Add(StatModifier.Inc(StatId.MaxHp, 0.3f));
    s.Add(StatModifier.More(StatId.MaxHp, 0.1f));
    s.Add(StatModifier.More(StatId.MaxHp, 0.1f));
    s.Recompute();
    Check.Near(600f * 1.5f * 1.1f * 1.1f, s[StatId.MaxHp], 0.01f);
    s.Add(StatModifier.Flat(StatId.DamageReduction, 2f));
    s.Add(StatModifier.Flat(StatId.CooldownReduction, 5f));
    s.Recompute();
    Check.Near(0.75f, s[StatId.DamageReduction], 1e-5f);
    Check.Near(0.6f, s[StatId.CooldownReduction], 1e-5f);
  }

  private static void Shards()
  {
    var b = Build("vanguard");
    var hero = b.Hero!;
    var stats = new StatBlock();
    BuildCalc.ComputeHeroStats(hero, b, stats);
    var plain = BuildCalc.ComputeSlot(hero, b, stats, 2);
    int radius = plain.Def.IndexOf("radius");
    Check.True(radius >= 0);
    b.Shards.Add(new Shard { Kind = ShardKind.AbilityValue, Slot = 2, ValueIndex = radius, Amount = 0.1f });
    b.Shards.Add(new Shard { Kind = ShardKind.AbilityCooldown, Slot = 2, Amount = 0.08f });
    b.Shards.Add(new Shard { Kind = ShardKind.Stat, Stat = StatId.MaxHp, Mod = ModKind.Flat, Amount = 60f });
    BuildCalc.ComputeHeroStats(hero, b, stats);
    var s = BuildCalc.ComputeSlot(hero, b, stats, 2);
    Check.Near(plain.V(radius) * 1.1f, s.V(radius), 0.01f);
    Check.Near(plain.Cooldown * 0.92f, s.Cooldown, 1e-4f);
    Check.Near(hero.BaseStats[StatId.MaxHp] + 60f, stats[StatId.MaxHp], 0.01f);
    var rng = new Rng(3);
    for (int i = 0; i < 200; i++)
    {
      var shard = RewardRoller.AbilityShard(rng, hero, i % 2 == 0);
      Check.True(shard.Slot >= 0 && shard.Slot < SimConst.AbilitySlots);
      if (shard.Kind == ShardKind.AbilityValue) Check.True(hero.Abilities[shard.Slot].Values[shard.ValueIndex].Shardable);
      Check.True(shard.Describe(hero).Length > 0);
    }
  }

  private static void Legendaries()
  {
    var b = Build("marksman");
    var hero = b.Hero!;
    var stats = new StatBlock();
    BuildCalc.ComputeHeroStats(hero, b, stats);
    var volley = BuildCalc.ComputeSlot(hero, b, stats, 5);
    LegendaryDef? ricochet = null;
    foreach (var l in hero.Legendaries)
      if (l.Slot == 5) ricochet = l;
    Check.True(ricochet != null, "marksman has an ultimate legendary");
    b.Legendaries.Add(ricochet!.Id);
    var withLegendary = BuildCalc.ComputeSlot(hero, b, stats, 5);
    Check.True(withLegendary.Legendary == ricochet);
    Check.True(withLegendary.Cast.Chain > volley.Cast.Chain, "ricochet adds chains");
    Check.True(b.LegendaryForSlot(5) == ricochet);
  }

  private static void Descriptions()
  {
    var b = Build("vanguard");
    var slots = BuildCalc.ComputeAll(b);
    foreach (var s in slots)
    {
      string text = s.Def.Describe(s);
      Check.False(text.Contains('{'), $"unfilled placeholder in {s.Def.Name}: {text}");
    }
    int damage = slots[2].Def.IndexOf("damage");
    string before = slots[2].Def.Describe(slots[2]);
    b.Relics.Add(Content.Relics.Require("relic.prism").Id);
    var boosted = BuildCalc.ComputeAll(b);
    Check.True(boosted[2].V(damage) > slots[2].V(damage), "relic raises ability power");
    Check.False(before == boosted[2].Def.Describe(boosted[2]), "text follows the numbers");
    foreach (var g in Content.Gems.All)
      for (int level = 1; level <= SimConst.MaxGemLevel; level++)
        Check.False(g.Describe(level).Contains('{'), g.Name);
  }

  private static void Combine()
  {
    var host = FlowTests.StartSolo(21, "marksman", out int p);
    var build = host.BuildOf(p)!;
    int before = build.Gems.Count;
    var a = build.AddGem(SupportGems.Splitshot.Id, 1);
    var b = build.AddGem(SupportGems.Splitshot.Id, 1);
    var c = build.AddGem(SupportGems.Splitshot.Id, 2);
    host.SubmitCommand(p, PlayerCommand.SocketGem(b.Uid, 0, 0));
    host.Tick();
    Check.Equal(b.Uid, build.SocketedGem(0, 0));
    host.SubmitCommand(p, PlayerCommand.CombineGems(a.Uid, c.Uid));
    host.Tick();
    Check.Equal(1, a.Level, "different levels do not combine");
    host.SubmitCommand(p, PlayerCommand.CombineGems(a.Uid, b.Uid));
    host.Tick();
    Check.Equal(2, a.Level);
    Check.True(build.FindGem(b.Uid) == null, "second gem consumed");
    Check.Equal(a.Uid, build.SocketedGem(0, 0), "upgraded gem takes the consumed gem's socket");
    host.SubmitCommand(p, PlayerCommand.CombineGems(a.Uid, c.Uid));
    host.Tick();
    Check.Equal(3, a.Level);
    Check.Equal(before + 1, build.Gems.Count);
    var d = build.AddGem(SupportGems.Splitshot.Id, 3);
    host.SubmitCommand(p, PlayerCommand.CombineGems(a.Uid, d.Uid));
    host.Tick();
    Check.Equal(3, a.Level, "max level");
    Check.True(build.FindGem(d.Uid) != null);
  }
}
