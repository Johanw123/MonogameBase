using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>The shop: the player's stock with prices, buy buttons (greyed when sold or unaffordable) and reroll.</summary>
public sealed class ShopPanel
{
  private const float CardWidth = 446f;
  private const float CardHeight = 256f;
  private const float Gap = 18f;

  private readonly List<CardText> cards = new();
  private readonly List<string> ids = new();
  private int cardsRevision = -1;
  private string rerollLabel = "";
  private int rerollCost = -1;

  /// <summary>Draws the shop. Returns false when it should close.</summary>
  public bool Draw(Ui ui, BuildCache build, ISession session, Scene scene, Bindings bindings)
  {
    var player = build.Player;
    var view = session.RunView;
    if (player == null || view.RoomKind != RoomKind.Shop || view.Phase != RunPhase.Cleared) return false;
    var stock = player.Shop;
    if (build.Revision != cardsRevision || cards.Count != stock.Count)
    {
      cardsRevision = build.Revision;
      cards.Clear();
      for (int i = 0; i < stock.Count; i++) cards.Add(Cards.ForShopItem(stock[i], build));
      while (ids.Count < stock.Count) ids.Add("shop:" + ids.Count);
    }
    if (rerollCost != player.RerollCost)
    {
      rerollCost = player.RerollCost;
      rerollLabel = "Reroll stock  ·  " + Fmt.Int(rerollCost);
    }

    if (cards.Count == 0) return false;
    int perRow = Math.Min(3, cards.Count);
    int rows = (cards.Count + perRow - 1) / perRow;
    float top = 96;
    float available = ui.Size.Y - Hud.BottomClearance - top - 84;
    float cw = CardWidth, ch = MathF.Min(CardHeight, (available - (rows - 1) * Gap) / rows);
    float width = perRow * cw + (perRow - 1) * Gap;
    float x0 = (ui.Size.X - width) * 0.5f;
    var backdrop = new UiRect(x0 - 28f, top - 74f, width + 56f, rows * ch + (rows - 1) * Gap + 74f + 84f);
    ui.Box(new UiRect(0, 0, ui.Size.X, ui.Size.Y), new Color(3, 5, 16, 95));
    ui.Panel(backdrop);
    ui.Text("Shop", new Vector2(backdrop.X + 24f, top - 60f), 32f, Palette.Gold);
    Icons.Coin(ui, new Vector2(backdrop.Right - 150f, top - 42f), 11f);
    ui.Text(Fmt.Int(player.Build.Gold), new Vector2(backdrop.Right - 132f, top - 58f), 28f, Palette.Gold);

    bool healthFull = scene.LocalHeroIndex >= 0 && scene.Units[scene.LocalHeroIndex].S.Hp >= scene.Units[scene.LocalHeroIndex].S.MaxHp - 0.5f;
    for (int i = 0; i < cards.Count; i++)
    {
      int row = i / perRow, col = i % perRow;
      var rect = new UiRect(x0 + col * (cw + Gap), top + row * (ch + Gap), cw, ch);
      var item = stock[i];
      bool affordable = player.Build.Gold >= item.Price;
      bool usable = !(item.Kind == ShopItemKind.Heal && healthFull)
        && !(item.Kind == ShopItemKind.Relic && player.Build.Relics.Contains(item.DefId));
      bool enabled = !item.Sold && affordable && usable;
      string label = item.Sold ? "Sold" : !usable ? (item.Kind == ShopItemKind.Heal ? "Full health" : "Owned") : "Buy";
      ui.Anchor(ids[i], rect);
      if (RewardPanel.DrawCard(ui, cards[i], rect, build.Hero, ids[i], label, enabled, item.Sold ? null : Fmt.Int(item.Price), affordable))
        session.SendCommand(PlayerCommand.BuyShopItem(i));
    }

    float by = backdrop.Bottom - 64f;
    var reroll = new UiRect(backdrop.X + 24f, by, 260f, 44f);
    if (ui.Button(rerollLabel, reroll, 18f, player.Build.Gold >= player.RerollCost, "shop.reroll", Palette.Gold))
      session.SendCommand(PlayerCommand.RerollShop());
    string closeLabel = bindings.Bracket("Close", GameAction.Shop);
    var close = new UiRect(backdrop.Right - 24f - 200f, by, 200f, 44f);
    return !ui.Button(closeLabel, close, 18f, true, "shop.close");
  }
}
