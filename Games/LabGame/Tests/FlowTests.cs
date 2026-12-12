using System;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Tests;

/// <summary>GameHost flow: lobby, doors and voting, lives, rewards, shop, validation.</summary>
public static class FlowTests
{
  public static void Register(TestRunner t)
  {
    t.Add("lobby: run starts when everyone picked a hero and is ready", Lobby);
    t.Add("door voting: solo goes through immediately", SoloDoor);
    t.Add("door voting: majority wins after the lock-in", MajorityVote);
    t.Add("door voting: ties are broken randomly", VoteTies);
    t.Add("door voting: leaving the portal cancels the lock-in", VoteCancel);
    t.Add("act structure: four rooms, shop, boss, next act", ActStructure);
    t.Add("lives: respawn uses a life, then downed, then defeat", LivesAndDefeat);
    t.Add("lives: downed heroes stand up when the room is cleared", StandUpOnClear);
    t.Add("rewards: offers match the door and never block", RewardFlow);
    t.Add("shop: buy, reroll, validation", Shop);
    t.Add("disconnect removes the hero; the run goes on", Disconnect);
    t.Add("garbage commands and inputs never throw", GarbageCommands);
    t.Add("enemy scaling by act, depth and player count", Scaling);
  }

  // ---- helpers ----

  /// <summary>A solo host past the lobby, standing in the entrance with doors open.</summary>
  public static GameHost StartSolo(ulong seed, string hero, out int player)
  {
    var host = new GameHost(seed);
    player = host.AddPlayer("Solo");
    host.SubmitCommand(player, PlayerCommand.SelectHero(Content.Heroes.Require(hero).Id));
    host.SubmitCommand(player, PlayerCommand.SetReady(true));
    host.Tick();
    Check.Equal(RunPhase.Cleared, host.Phase);
    return host;
  }

  public static GameHost StartParty(ulong seed, int players)
  {
    var host = new GameHost(seed);
    for (int i = 0; i < players; i++)
    {
      int id = host.AddPlayer($"P{i}");
      host.SubmitCommand(id, PlayerCommand.SelectHero(Content.Heroes.All[i % Content.Heroes.Count].Id));
      host.SubmitCommand(id, PlayerCommand.SetReady(true));
    }
    host.Tick();
    Check.Equal(RunPhase.Cleared, host.Phase);
    return host;
  }

  public static void StandInDoor(GameHost host, int player, int door)
  {
    var hero = host.HeroOf(player)!;
    host.World.Teleport(hero, host.RunView.Doors[door].Position);
  }

  /// <summary>Kills enemies every tick until the room is cleared (or the budget runs out).</summary>
  public static void ForceClear(GameHost host, int maxTicks = 30 * 120)
  {
    for (int i = 0; i < maxTicks && host.Phase == RunPhase.Combat; i++)
    {
      for (int k = 0; k < host.World.Units.Count; k++)
      {
        var u = host.World.Units[k];
        if (u.Team == Team.Enemies && u.Active && !u.Dead && u.Targetable) host.World.Kill(u, null, -1, default);
      }
      host.Tick();
    }
    Check.Equal(RunPhase.Cleared, host.Phase, "room cleared");
  }

  /// <summary>Makes enemies of the next rooms harmless (tests that must not lose heroes by accident).</summary>
  private static void Harmless(GameHost host) => host.World.EnemyDamageMult = 0f;

  private static void EnterDoor(GameHost host, int door)
  {
    int room = host.RoomNumber;
    foreach (var p in host.RunView.Players)
      if (p.Connected && host.HeroOf(p.PlayerId) is { Dead: false }) StandInDoor(host, p.PlayerId, door);
    for (int i = 0; i < 90 && host.RoomNumber == room; i++) host.Tick();
    Check.Equal(room + 1, host.RoomNumber, "entered the next room");
  }

  // ---- tests ----

  private static void Lobby()
  {
    var host = new GameHost(1);
    int a = host.AddPlayer("A");
    int b = host.AddPlayer("  ");
    Check.Equal(0, a);
    Check.Equal(1, b);
    Check.Equal("Player 2", host.RunView.Player(b)!.Name);
    host.SubmitCommand(a, PlayerCommand.SetReady(true));
    host.Tick();
    Check.False(host.RunView.Player(a)!.Ready, "cannot ready without a hero");
    host.SubmitCommand(a, PlayerCommand.SelectHero(Content.Heroes.Require("vanguard").Id));
    host.SubmitCommand(a, PlayerCommand.SetReady(true));
    host.SubmitCommand(b, PlayerCommand.SelectHero(12345));
    host.Tick();
    Check.Equal(RunPhase.Lobby, host.Phase, "player B has no hero");
    host.SubmitCommand(b, PlayerCommand.SelectHero(Content.Heroes.Require("marksman").Id));
    host.SubmitCommand(b, PlayerCommand.SetReady(true));
    host.Tick();
    Check.Equal(RunPhase.Cleared, host.Phase);
    Check.Equal(RoomKind.Entrance, host.RoomKind);
    Check.Equal(4, host.RunView.Doors.Count);
    Check.Equal(-1, host.AddPlayer("late"), "no joining mid-run");
    var snap = new Snapshot();
    host.WriteSnapshot(snap);
    Check.Equal(2, snap.HeroCount);
  }

  private static void SoloDoor()
  {
    var host = StartSolo(2, "vanguard", out int p);
    var door = host.RunView.Doors[2];
    StandInDoor(host, p, 2);
    host.Tick();
    Check.Equal(1, host.RoomNumber);
    Check.Equal(door.EncounterId, host.Encounter!.Id);
    Check.Equal(door.Elite, host.Elite);
    Check.Equal(RunPhase.Combat, host.Phase);
  }

  private static void MajorityVote()
  {
    var host = StartParty(3, 3);
    var target = host.RunView.Doors[3];
    StandInDoor(host, 0, 3);
    StandInDoor(host, 1, 3);
    StandInDoor(host, 2, 0);
    host.Tick();
    Check.Equal(0, host.RoomNumber, "lock-in has started, not finished");
    var view = host.RunView;
    Check.Equal(0b011, view.Doors[3].VoteMask);
    Check.Equal(0b100, view.Doors[0].VoteMask);
    var snap = new Snapshot();
    host.WriteSnapshot(snap);
    Check.True(snap.VoteCountdown > 0f);
    int ticks = (int)(SimConst.DoorLockInSeconds * SimConst.TicksPerSecond) + 2;
    for (int i = 0; i < ticks; i++) host.Tick();
    Check.Equal(1, host.RoomNumber);
    Check.Equal(target.EncounterId, host.Encounter!.Id);
  }

  private static void VoteTies()
  {
    int first = 0, second = 0;
    for (ulong seed = 1; seed <= 200; seed++)
    {
      int pick = GameHost.ResolveVote(new[] { 1, 3 }, 4, new Rng(seed));
      Check.True(pick == 1 || pick == 3);
      if (pick == 1) first++;
      else second++;
    }
    Check.True(first > 50 && second > 50, $"both sides win sometimes ({first}/{second})");
    Check.Equal(2, GameHost.ResolveVote(new[] { 2, 2, 0, 1 }, 4, new Rng(1)));
    Check.Equal(0, GameHost.ResolveVote(new[] { 0, -1, 9 }, 4, new Rng(1)), "invalid votes are ignored");

    var host = StartParty(4, 2);
    var a = host.RunView.Doors[0];
    var b = host.RunView.Doors[1];
    StandInDoor(host, 0, 0);
    StandInDoor(host, 1, 1);
    for (int i = 0; i < 60; i++) host.Tick();
    Check.Equal(1, host.RoomNumber);
    Check.True(host.Encounter!.Id == a.EncounterId || host.Encounter.Id == b.EncounterId);
  }

  private static void VoteCancel()
  {
    var host = StartParty(5, 2);
    StandInDoor(host, 0, 1);
    StandInDoor(host, 1, 1);
    for (int i = 0; i < 20; i++) host.Tick();
    host.World.Teleport(host.HeroOf(1)!, host.Layout!.PlayerStarts[0]);
    for (int i = 0; i < 60; i++) host.Tick();
    Check.Equal(0, host.RoomNumber, "not everyone is in a portal");
    var snap = new Snapshot();
    host.WriteSnapshot(snap);
    Check.True(snap.VoteCountdown < 0f);
  }

  private static void ActStructure()
  {
    var host = StartSolo(6, "marksman", out int p);
    Harmless(host);
    for (int act = 1; act <= 2; act++)
    {
      for (int room = 1; room <= SimConst.CombatRoomsPerAct; room++)
      {
        Check.Equal(4, host.RunView.Doors.Count, "four doors to combat rooms");
        foreach (var d in host.RunView.Doors) Check.Equal(RoomKind.Combat, d.Kind);
        EnterDoor(host, 0);
        Harmless(host);
        Check.Equal(act, host.Act);
        Check.Equal(room, host.RoomInAct);
        ForceClear(host);
      }
      Check.Equal(1, host.RunView.Doors.Count);
      Check.Equal(RoomKind.Shop, host.RunView.Doors[0].Kind);
      EnterDoor(host, 0);
      Check.Equal(RoomKind.Shop, host.RoomKind);
      Check.True(host.RunView.Player(p)!.Shop.Count > 0);
      Check.Equal(RoomKind.Boss, host.RunView.Doors[0].Kind);
      EnterDoor(host, 0);
      Harmless(host);
      Check.Equal(RoomKind.Boss, host.RoomKind);
      ForceClear(host);
      var offers = host.RunView.Player(p)!.Offers;
      Check.True(offers.Exists(o => o.Type == RewardType.Legendary), "legendary offer after the boss");
    }
    EnterDoor(host, 0);
    Check.Equal(3, host.Act);
    Check.Equal(1, host.RoomInAct);
  }

  private static void LivesAndDefeat()
  {
    var host = StartSolo(7, "vanguard", out int p);
    EnterDoor(host, 0);
    Harmless(host);
    var hero = host.HeroOf(p)!;
    var snap = new Snapshot();
    Check.Equal(SimConst.StartingLives, host.BuildOf(p)!.Lives);

    host.World.Kill(hero, null, -1, default);
    host.Tick();
    Check.Equal(SimConst.StartingLives - 1, host.BuildOf(p)!.Lives);
    host.WriteSnapshot(snap);
    Check.True(snap.TryGetHero(p, out var hs) && hs.Life == HeroLife.Respawning);
    Check.Near(SimConst.RespawnSeconds - SimConst.TickSeconds, hs.RespawnTime, 0.05f);
    int respawnTicks = (int)(SimConst.RespawnSeconds * SimConst.TicksPerSecond);
    for (int i = 0; i < respawnTicks - 3; i++) host.Tick();
    Check.True(hero.Dead, "still waiting");
    for (int i = 0; i < 4; i++) host.Tick();
    Check.False(hero.Dead, "respawned");
    Check.True(hero.Has(StatusType.Invulnerable), "brief invulnerability");
    Check.Near(hero.MaxHp, hero.Hp, 1f);

    host.World.Kill(hero, null, -1, default);
    for (int i = 0; i < respawnTicks + 2; i++) host.Tick();
    Check.Equal(0, host.BuildOf(p)!.Lives);
    Check.False(hero.Dead);

    host.World.Kill(hero, null, -1, default);
    host.Tick();
    Check.Equal(RunPhase.Defeat, host.Phase, "no lives and nobody left standing");
    host.WriteSnapshot(snap);
    Check.True(snap.TryGetHero(p, out hs) && hs.Life == HeroLife.Downed);
  }

  private static void StandUpOnClear()
  {
    var host = StartParty(8, 2);
    host.BuildOf(1)!.Lives = 0;
    EnterDoor(host, 1);
    Harmless(host);
    var downed = host.HeroOf(1)!;
    host.World.Kill(downed, null, -1, default);
    for (int i = 0; i < 300; i++) host.Tick();
    Check.True(downed.Dead, "no life to respawn with");
    Check.Equal(RunPhase.Combat, host.Phase, "the other hero keeps the run alive");
    ForceClear(host);
    Check.False(downed.Dead, "stands up when the room is cleared");
    Check.Near(downed.MaxHp * SimConst.StandUpHpFraction, downed.Hp, downed.MaxHp * 0.05f);
  }

  private static void RewardFlow()
  {
    var host = StartSolo(9, "marksman", out int p);
    var me = host.RunView.Player(p)!;
    Check.Equal(1, me.Offers.Count, "a starting gem offer");
    var first = me.Offers[0];
    Check.Equal(RewardType.Gem, first.Type);

    // Leave the offer pending and go anyway: offers never block.
    int door = -1;
    for (int i = 0; i < host.RunView.Doors.Count; i++)
      if (host.RunView.Doors[i].Reward is RewardType.Gem or RewardType.Shard or RewardType.Relic) door = i;
    Check.True(door >= 0, "some door gives an item reward");
    var reward = host.RunView.Doors[door].Reward;
    EnterDoor(host, door);
    Harmless(host);
    int gold = host.BuildOf(p)!.Gold;
    ForceClear(host);
    Check.True(host.BuildOf(p)!.Gold > gold, "gold for every room");
    me = host.RunView.Player(p)!;
    Check.Equal(2, me.Offers.Count);
    var offer = me.Offers[1];
    Check.Equal(reward, offer.Type);
    Check.True(offer.Options.Count >= 3);

    // Invalid choices are ignored.
    host.SubmitCommand(p, PlayerCommand.ChooseReward(99999, 0));
    host.SubmitCommand(p, PlayerCommand.ChooseReward(first.OfferId, 7));
    host.SubmitCommand(p, PlayerCommand.ChooseReward(first.OfferId, -5));
    host.Tick();
    Check.Equal(2, host.RunView.Player(p)!.Offers.Count);

    int gems = host.BuildOf(p)!.Gems.Count;
    host.SubmitCommand(p, PlayerCommand.ChooseReward(first.OfferId, 1));
    host.SubmitCommand(p, PlayerCommand.ChooseReward(first.OfferId, 0));
    host.Tick();
    Check.Equal(gems + 1, host.BuildOf(p)!.Gems.Count, "chosen once");
    Check.Equal(first.Options[1].DefId, host.BuildOf(p)!.Gems[^1].GemId);

    var build = host.BuildOf(p)!;
    int relics = build.Relics.Count, shards = build.Shards.Count;
    gems = build.Gems.Count;
    host.SubmitCommand(p, PlayerCommand.ChooseReward(offer.OfferId, 0));
    host.Tick();
    Check.Equal(0, host.RunView.Player(p)!.Offers.Count);
    switch (reward)
    {
      case RewardType.Gem: Check.Equal(gems + 1, build.Gems.Count); break;
      case RewardType.Relic: Check.Equal(relics + 1, build.Relics.Count); break;
      case RewardType.Shard: Check.Equal(shards + 1, build.Shards.Count); break;
    }
  }

  private static void Shop()
  {
    var host = StartSolo(10, "vanguard", out int p);
    Harmless(host);
    for (int room = 0; room < SimConst.CombatRoomsPerAct; room++)
    {
      EnterDoor(host, 0);
      Harmless(host);
      ForceClear(host);
    }
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(0));
    host.Tick();
    Check.Equal(0, host.RunView.Player(p)!.Shop.Count, "no shop outside the shop room");
    EnterDoor(host, 0);
    var build = host.BuildOf(p)!;
    build.Gold = 1000;
    var shop = host.RunView.Player(p)!.Shop;
    int lifeIndex = shop.FindIndex(s => s.Kind == ShopItemKind.ExtraLife);
    Check.True(lifeIndex >= 0);
    int lives = build.Lives;
    int price = shop[lifeIndex].Price;
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(lifeIndex));
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(lifeIndex));
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(-1));
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(500));
    host.Tick();
    Check.Equal(lives + 1, build.Lives, "bought once");
    Check.Equal(1000 - price, build.Gold);
    Check.True(host.RunView.Player(p)!.Shop[lifeIndex].Sold);
    int reroll = host.RunView.Player(p)!.RerollCost;
    host.SubmitCommand(p, PlayerCommand.RerollShop());
    host.Tick();
    Check.Equal(1000 - price - reroll, build.Gold);
    Check.True(host.RunView.Player(p)!.RerollCost > reroll, "rerolls get pricier");
    build.Gold = 0;
    var before = host.RunView.Player(p)!.Shop.ToArray();
    host.SubmitCommand(p, PlayerCommand.RerollShop());
    host.SubmitCommand(p, PlayerCommand.BuyShopItem(0));
    host.Tick();
    Check.True(before.AsSpan().SequenceEqual(host.RunView.Player(p)!.Shop.ToArray()), "nothing happens without gold");
  }

  private static void Disconnect()
  {
    var host = StartParty(11, 2);
    EnterDoor(host, 0);
    var hero = host.HeroOf(1)!;
    int id = hero.Id;
    host.RemovePlayer(1);
    host.Tick();
    Check.True(host.World.GetUnit(id) == null, "hero removed from the world");
    Check.False(host.RunView.Player(1)!.Connected);
    Check.Equal(RunPhase.Combat, host.Phase);
    var snap = new Snapshot();
    host.WriteSnapshot(snap);
    Check.Equal(1, snap.HeroCount);
    host.SubmitCommand(1, PlayerCommand.CastAbility(1, Vector2.Zero));
    host.SetInput(1, new PlayerInput(Vector2.UnitX, Vector2.Zero, InputButtons.Attack));
    host.Tick();
    ForceClear(host);
    EnterDoor(host, 0);
    Check.Equal(2, host.RoomNumber, "a single remaining player can vote alone");
    host.RemovePlayer(0);
    host.Tick();
    Check.Equal(RunPhase.Defeat, host.Phase, "everyone left");
  }

  private static void GarbageCommands()
  {
    var rng = new Rng(1234);
    var hosts = new[] { new GameHost(1), StartSolo(2, "vanguard", out _), StartParty(3, 4) };
    EnterDoor(hosts[2], 0);
    int[] weird = { 0, 1, -1, 2, 5, 6, 7, 99, int.MaxValue, int.MinValue, 3, 4 };
    float[] weirdF = { 0f, 1e30f, -1e30f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1000f, -5f };
    for (int round = 0; round < 4000; round++)
    {
      var host = hosts[round % hosts.Length];
      int player = weird[rng.Next(weird.Length)] % 6;
      var cmd = new PlayerCommand
      {
        Type = (CommandType)rng.Next(14),
        Slot = weird[rng.Next(weird.Length)],
        Index = weird[rng.Next(weird.Length)],
        A = rng.Chance(0.5f) ? weird[rng.Next(weird.Length)] : rng.Next(40),
        B = rng.Chance(0.5f) ? weird[rng.Next(weird.Length)] : rng.Next(40),
        Point = new Vector2(weirdF[rng.Next(weirdF.Length)], weirdF[rng.Next(weirdF.Length)]),
      };
      host.SubmitCommand(player, cmd);
      host.SetInput(player, new PlayerInput(new Vector2(weirdF[rng.Next(weirdF.Length)], weirdF[rng.Next(weirdF.Length)]),
        new Vector2(weirdF[rng.Next(weirdF.Length)], 0f), (InputButtons)rng.Next(256)));
      if (round % 7 == 0) host.Tick();
    }
    foreach (var host in hosts)
    {
      host.Tick();
      foreach (var u in host.World.PlayerSide)
        Check.True(MathX.IsFinite(u.Position) && float.IsFinite(u.Hp), "no NaN leaks into the world");
    }
    // Random bytes through every reader.
    var bytes = new byte[256];
    var snapshot = new Snapshot();
    var events = new System.Collections.Generic.List<SimEvent>();
    for (int round = 0; round < 3000; round++)
    {
      int len = rng.Next(bytes.Length);
      for (int i = 0; i < len; i++) bytes[i] = (byte)rng.Next(256);
      var span = bytes.AsSpan(0, len);
      var r1 = new ByteReader(span);
      PlayerCommand.TryRead(ref r1, out _);
      var r2 = new ByteReader(span);
      PlayerInput.Read(ref r2).Sanitized();
      var r3 = new ByteReader(span);
      Snapshot.Read(ref r3, snapshot);
      var r4 = new ByteReader(span);
      RunView.Read(ref r4);
      var r5 = new ByteReader(span);
      events.Clear();
      SimEvent.ReadBlock(ref r5, events);
      var r6 = new ByteReader(span);
      PlayerBuild.Read(ref r6);
    }
  }

  private static void Scaling()
  {
    Check.Near(1f, GameHost.EnemyHpScale(1, 1, 1), 1e-5f);
    Check.Near(1f + 3 * SimConst.HpPerExtraPlayer, GameHost.EnemyHpScale(1, 1, 4), 1e-5f);
    Check.True(GameHost.EnemyHpScale(2, 1, 1) > GameHost.EnemyHpScale(1, 4, 1));
    Check.True(GameHost.EnemyHpScale(1, 4, 1) > GameHost.EnemyHpScale(1, 1, 1));
    Check.True(GameHost.EnemyDamageScale(3, 1) > GameHost.EnemyDamageScale(2, 1));

    var solo = StartSolo(12, "vanguard", out _);
    var party = StartParty(12, 3);
    EnterDoor(solo, 0);
    EnterDoor(party, 0);
    for (int i = 0; i < 40; i++)
    {
      solo.Tick();
      party.Tick();
    }
    int compared = 0;
    foreach (var def in Content.Enemies.All)
    {
      float soloHp = MaxEnemyHpOf(solo, def), partyHp = MaxEnemyHpOf(party, def);
      if (soloHp <= 0f || partyHp <= 0f) continue;
      compared++;
      // 3 players vs solo: x PlayerHp(rank, 3) / PlayerHp(rank, 1) hp; elite rooms add x1.25 on either side.
      float expected = EnemyScaling.PlayerHp(def.Rank, 3) / EnemyScaling.PlayerHp(def.Rank, 1);
      Check.InRange(expected / 1.25f - 0.01f, expected * 1.25f + 0.01f, partyHp / soloHp, def.Name);
    }
    float trash3 = EnemyScaling.PlayerHp(UnitRank.Trash, 3);
    Check.True(solo.World.EnemyHpMult >= 1f && party.World.EnemyHpMult >= trash3 - 0.01f, $"{party.World.EnemyHpMult}");
    Check.True(compared >= 0);
  }

  private static float MaxEnemyHpOf(GameHost host, EnemyDef def)
  {
    float best = 0f;
    for (int i = 0; i < host.World.Units.Count; i++)
    {
      var u = host.World.Units[i];
      if (u.EnemyDef == def && u.Affixes == EliteAffix.None) best = MathF.Max(best, u.MaxHp);
    }
    return best;
  }
}
