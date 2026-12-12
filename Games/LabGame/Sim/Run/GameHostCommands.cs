using System;

namespace LabGame.Sim;

// Command validation and application. Every branch checks phase, ids and indices and
// silently ignores anything invalid.
public sealed partial class GameHost
{
  private void HandleCommand(PlayerSlot p, in PlayerCommand cmd)
  {
    switch (cmd.Type)
    {
      case CommandType.SelectHero:
        if (Phase != RunPhase.Lobby || Content.Heroes.Get(cmd.A) == null) return;
        p.Build.HeroId = cmd.A;
        dirty = true;
        return;
      case CommandType.SetReady:
        if (Phase != RunPhase.Lobby) return;
        if (cmd.A != 0 && p.Build.Hero == null) return;
        p.Ready = cmd.A != 0;
        dirty = true;
        return;
      case CommandType.CastAbility:
        if (Phase is not (RunPhase.Combat or RunPhase.Cleared) || p.Hero == null) return;
        if (!MathX.IsFinite(cmd.Point)) return;
        World.HeroCastCommand(p.Hero, cmd.Slot, cmd.Point, cmd.A);
        return;
      case CommandType.ChooseReward:
        ChooseReward(p, cmd.A, cmd.Index);
        return;
      case CommandType.SocketGem:
        SocketGem(p, cmd.A, cmd.Slot, cmd.Index);
        return;
      case CommandType.UnsocketGem:
        UnsocketGem(p, cmd.Slot, cmd.Index);
        return;
      case CommandType.CombineGems:
        CombineGems(p, cmd.A, cmd.B);
        return;
      case CommandType.BuyShopItem:
        BuyShopItem(p, cmd.Index);
        return;
      case CommandType.RerollShop:
        RerollShop(p);
        return;
    }
  }

  private bool InRun => Phase is RunPhase.Combat or RunPhase.Cleared;

  private void Rebuild(PlayerSlot p)
  {
    if (p.Hero != null) BuildCalc.ApplyToHero(p.Hero, p.Build);
    dirty = true;
  }

  private void ChooseReward(PlayerSlot p, int offerId, int optionIndex)
  {
    if (!InRun) return;
    int index = p.Offers.FindIndex(o => o.OfferId == offerId);
    if (index < 0) return;
    var offer = p.Offers[index];
    if (optionIndex < -1 || optionIndex >= offer.Options.Count) return;
    p.Offers.RemoveAt(index);
    if (optionIndex >= 0)
    {
      var option = offer.Options[optionIndex];
      switch (option.Kind)
      {
        case RewardOptionKind.Gem:
          if (Content.Gems.Get(option.DefId) != null) p.Build.AddGem(option.DefId, option.Level);
          break;
        case RewardOptionKind.Relic:
          if (Content.Relics.Get(option.DefId) != null && !p.Build.Relics.Contains(option.DefId)) p.Build.Relics.Add(option.DefId);
          break;
        case RewardOptionKind.Shard:
          p.Build.Shards.Add(option.Shard);
          break;
        case RewardOptionKind.Socket:
          if ((uint)option.Slot < SimConst.AbilitySlots && p.Build.SocketCounts[option.Slot] < SimConst.MaxSockets)
            p.Build.SocketCounts[option.Slot]++;
          break;
        case RewardOptionKind.Legendary:
        {
          var l = Content.Legendaries.Get(option.DefId);
          if (l != null && l.Hero == p.Build.Hero && p.Build.LegendaryForSlot(l.Slot) == null) p.Build.Legendaries.Add(l.Id);
          break;
        }
        case RewardOptionKind.Gold:
          p.Build.Gold += Math.Max(0, option.Gold);
          break;
      }
    }
    World.Emit(new SimEvent { Type = SimEventType.RewardChosen, Target = p.Id, Def = offerId, Sub = (byte)offer.Type });
    Rebuild(p);
  }

  /// <summary>Whether a gem can go into a socket: the socket exists, the ability has the gem's tags and no other socket of that ability holds the same gem type. Same rule the host enforces (UI helper).</summary>
  public static bool CanSocket(PlayerBuild build, int gemUid, int slot, int socket)
  {
    var hero = build.Hero;
    var gem = build.FindGem(gemUid);
    if (hero == null || gem?.Def == null) return false;
    if ((uint)slot >= SimConst.AbilitySlots || socket < 0 || socket >= build.SocketCounts[slot]) return false;
    if (!gem.Def.Fits(hero.Abilities[slot].Tags)) return false;
    // One copy of a gem type per ability.
    for (int s = 0; s < build.SocketCounts[slot]; s++)
    {
      if (s == socket) continue;
      int other = build.SocketedGem(slot, s);
      if (other != 0 && other != gemUid && build.FindGem(other)?.GemId == gem.GemId) return false;
    }
    return true;
  }

  private void SocketGem(PlayerSlot p, int gemUid, int slot, int socket)
  {
    if (Phase == RunPhase.Lobby || !CanSocket(p.Build, gemUid, slot, socket)) return;
    var sockets = p.Build.Sockets;
    if (p.Build.FindSocket(gemUid, out int oldSlot, out int oldSocket))
      sockets[oldSlot * SimConst.MaxSockets + oldSocket] = 0;
    sockets[slot * SimConst.MaxSockets + socket] = gemUid;
    Rebuild(p);
  }

  private void UnsocketGem(PlayerSlot p, int slot, int socket)
  {
    if (Phase == RunPhase.Lobby || (uint)slot >= SimConst.AbilitySlots || (uint)socket >= SimConst.MaxSockets) return;
    int i = slot * SimConst.MaxSockets + socket;
    if (p.Build.Sockets[i] == 0) return;
    p.Build.Sockets[i] = 0;
    Rebuild(p);
  }

  private void CombineGems(PlayerSlot p, int uidA, int uidB)
  {
    if (Phase == RunPhase.Lobby || uidA == uidB) return;
    var a = p.Build.FindGem(uidA);
    var b = p.Build.FindGem(uidB);
    if (a == null || b == null || a.GemId != b.GemId || a.Level != b.Level || a.Level >= SimConst.MaxGemLevel) return;
    if (p.Build.FindSocket(uidB, out int slot, out int socket))
    {
      p.Build.Sockets[slot * SimConst.MaxSockets + socket] = 0;
      // Keep the upgraded gem socketed where B was if A was loose.
      if (!p.Build.FindSocket(uidA, out _, out _)) p.Build.Sockets[slot * SimConst.MaxSockets + socket] = uidA;
    }
    p.Build.Gems.Remove(b);
    a.Level++;
    Rebuild(p);
  }

  private void BuyShopItem(PlayerSlot p, int index)
  {
    if (Phase != RunPhase.Cleared || RoomKind != RoomKind.Shop || (uint)index >= (uint)p.Shop.Count) return;
    var item = p.Shop[index];
    if (item.Sold || p.Build.Gold < item.Price) return;
    switch (item.Kind)
    {
      case ShopItemKind.Gem:
        if (Content.Gems.Get(item.DefId) == null) return;
        p.Build.AddGem(item.DefId, item.Level);
        break;
      case ShopItemKind.Relic:
        if (Content.Relics.Get(item.DefId) == null || p.Build.Relics.Contains(item.DefId)) return;
        p.Build.Relics.Add(item.DefId);
        break;
      case ShopItemKind.Heal:
        if (p.Hero == null || p.Hero.Dead || p.Hero.Hp >= p.Hero.MaxHp) return;
        World.Heal(p.Hero, p.Hero.MaxHp * 0.5f, null, -1);
        break;
      case ShopItemKind.ExtraLife:
        p.Build.Lives++;
        break;
      case ShopItemKind.Socket:
      {
        var offer = RewardRoller.Sockets(p.Build);
        if (offer.Options.Count == 0) return;
        AddOffer(p, offer);
        break;
      }
      case ShopItemKind.Shard:
        p.Build.Shards.Add(item.Shard);
        break;
    }
    p.Build.Gold -= item.Price;
    item.Sold = true;
    p.Shop[index] = item;
    Rebuild(p);
  }

  private void RerollShop(PlayerSlot p)
  {
    if (Phase != RunPhase.Cleared || RoomKind != RoomKind.Shop || p.Build.Gold < p.RerollCost) return;
    p.Build.Gold -= p.RerollCost;
    p.RerollCost += 20;
    RewardRoller.RollShop(runRng, p.Build, p.Shop);
    dirty = true;
  }
}
