using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// The reward pick: the first pending offer as cards (gems with the abilities they fit,
/// upgrades with before and after numbers, relics, sockets, legendaries), a skip button and
/// "later" to keep it queued. The world keeps running underneath.
/// </summary>
public sealed class RewardPanel
{
  public const float CardWidth = 340f;
  public const float CardHeight = 430f;
  public const float CardGap = 26f;

  private readonly List<CardText> cards = new();
  private readonly string[] cardIds = ["reward:0", "reward:1", "reward:2", "reward:3", "reward:4", "reward:5"];
  private int cardsOffer = -1;
  private int cardsRevision = -1;
  private string header = "";

  /// <summary>Draws the panel. Returns false when it should close (nothing pending or "later").</summary>
  public bool Draw(Ui ui, BuildCache build, ISession session, Bindings bindings)
  {
    var player = build.Player;
    if (player == null || player.Offers.Count == 0) return false;
    var offer = player.Offers[0];
    if (offer.OfferId != cardsOffer || build.Revision != cardsRevision)
    {
      cardsOffer = offer.OfferId;
      cardsRevision = build.Revision;
      cards.Clear();
      foreach (var option in offer.Options) cards.Add(Cards.ForOption(option, build));
      header = "Choose " + Palette.RewardName(offer.Type).ToLowerInvariant()
        + (player.Offers.Count > 1 ? $"  ·  1 of {player.Offers.Count}" : "")
        + (offer.Elite ? "  ·  elite" : "");
    }

    int count = Math.Max(1, cards.Count);
    float width = count * CardWidth + (count - 1) * CardGap;
    float x0 = (ui.Size.X - width) * 0.5f;
    float top = Math.Max(150f, (ui.Size.Y - Hud.BottomClearance - CardHeight - 130f) * 0.5f + 40f);
    var backdrop = new UiRect(x0 - 30f, top - 76f, width + 60f, CardHeight + 76f + 90f);
    ui.Box(new UiRect(0, 0, ui.Size.X, ui.Size.Y), new Color(3, 5, 16, 95));
    ui.Panel(backdrop);
    ui.TextCenteredShadow(header, ui.Size.X * 0.5f, top - 60f, 30f, Palette.Reward(offer.Type));

    bool keep = true;
    for (int i = 0; i < cards.Count; i++)
    {
      var rect = new UiRect(x0 + i * (CardWidth + CardGap), top, CardWidth, CardHeight);
      if (i < cardIds.Length) ui.Anchor(cardIds[i], rect);
      if (DrawCard(ui, cards[i], rect, build.Hero, i < cardIds.Length ? cardIds[i] : "reward:x"))
        session.SendCommand(PlayerCommand.ChooseReward(offer.OfferId, i));
    }

    float by = top + CardHeight + 22f;
    var skip = new UiRect(ui.Size.X * 0.5f - 210f, by, 200f, 44f);
    var later = new UiRect(ui.Size.X * 0.5f + 10f, by, 200f, 44f);
    if (ui.Button("Skip", skip, 18f, true, "reward.skip")) session.SendCommand(PlayerCommand.ChooseReward(offer.OfferId, -1));
    if (ui.Button(bindings.Bracket("Later", GameAction.Rewards), later, 18f, true, "reward.later")) keep = false;
    return keep;
  }

  /// <summary>One card; true when clicked.</summary>
  public static bool DrawCard(Ui ui, CardText card, UiRect rect, HeroDef? hero, string id, string? button = "Take", bool enabled = true, string? price = null, bool affordable = true)
  {
    bool clicked = ui.Clickable(rect, id, out bool hovered, out bool held) && enabled;
    var fill = !enabled ? new Color(20, 22, 28, 245) : held ? new Color(30, 44, 60, 250) : hovered ? ui.Theme.CardHover : ui.Theme.CardFill;
    ui.Box(rect, fill, null, 3);
    ui.Frame(rect, hovered && enabled ? ui.Theme.Text : Gfx.A(card.Accent, enabled ? 0.82f : 0.25f));

    float pad = 20f;
    float cx = rect.Center.X;
    float y = rect.Y + 16f;
    bool compact = rect.Height < 320;
    var heading = enabled ? ui.Theme.Text : ui.Theme.TextDim;
    if (compact)
    {
      var center = new Vector2(rect.X + 55, rect.Y + 50);
      ui.Shapes.FillCircle(center * ui.Scale, 28 * ui.Scale, Gfx.A(card.Accent, .24f), aaSize: 28 * ui.Scale);
      Cards.DrawIcon(ui, card, center, 68, hero);
      ui.Text(card.Kind.ToUpperInvariant(), new Vector2(rect.X + 105, y), 15, card.Accent);
      float titleSize = ui.MeasureText(card.Title, 23).X > rect.Width - 125 ? 19 : 23;
      ui.Paragraph(card.Title, new Vector2(rect.X + 105, y + 22), rect.Width - 125, titleSize, heading);
      y = rect.Y + 104;
    }
    else
    {
      ui.TextCentered(card.Kind.ToUpperInvariant(), new UiRect(rect.X, y, rect.Width, 20f), 15f, Gfx.A(card.Accent, 0.9f));
      var center = new Vector2(cx, y + 72);
      ui.Shapes.FillCircle(center * ui.Scale, 47 * ui.Scale, Gfx.A(card.Accent, 0.34f), aaSize: 64 * ui.Scale);
      ui.Flourish(center, rect.Width * 0.75f, ui.Theme.Brass);
      Cards.DrawIcon(ui, card, center, hovered && enabled ? 98 : 90, hero);
      y += 137;
      float titleHeight = ui.ParagraphHeight(card.Title, rect.Width - pad * 2, 23f);
      DrawCentered(ui, card.Title, new Vector2(cx, y), rect.Width - pad * 2, 23f, heading);
      y += titleHeight + 12;
    }
    ui.Line(new Vector2(rect.X + pad, y - 6f), new Vector2(rect.Right - pad, y - 6f), 1f, new Color(60, 70, 90));
    float bodyBottom = rect.Bottom - (button != null ? 64f : 16f);
    float inner = rect.Width - 2 * pad;
    float bodySize = compact ? 16 : 17;
    while (bodySize > 14 && y + ui.ParagraphHeight(card.Body, inner, bodySize) > bodyBottom) bodySize--;
    var body = ui.Wrap(card.Body, inner, bodySize);
    float step = ui.LineHeight(bodySize);
    int visible = Math.Max(0, (int)((bodyBottom - y) / step));
    bool clipped = body.Length > visible;
    for (int i = 0; i < body.Length && i < visible; i++, y += step)
      ui.Text(clipped && i == visible - 1 ? "Hover for details" : body[i], new Vector2(rect.X + pad, y), bodySize, heading);
    y += 5;
    if (card.Footer != null)
    {
      // Preserve the gem compatibility warning even on the shortest shop cards.
      var footerColor = card.Useless ? ui.Theme.Bad : ui.Theme.TextDim;
      var lines = ui.Wrap(card.Footer, rect.Width - pad * 2, 15f);
      float line = MathF.Round(15f * 1.3f);
      int fit = Math.Max(0, (int)((bodyBottom - y) / line));
      clipped |= lines.Length > fit;
      for (int i = 0; i < lines.Length && i < fit; i++)
      {
        bool cut = i == fit - 1 && i < lines.Length - 1;
        ui.Text(cut ? (card.Useless ? "No compatible abilities" : "Hover for details") : lines[i], new Vector2(rect.X + pad, y + i * line), 15f, footerColor);
      }
    }

    if (hovered && clipped) ui.Tooltip(rect, card.Title, card.Body, card.Accent, card.Kind, card.Footer);
    if (button != null)
    {
      var b = new UiRect(rect.X + pad, rect.Bottom - 54f, rect.Width - pad * 2, 40f);
      var bfill = !enabled ? ui.Theme.ButtonDisabled : hovered ? Gfx.Lerp(ui.Theme.ButtonHover, card.Accent, 0.25f) : ui.Theme.ButtonFill;
      ui.Box(b, bfill, enabled ? card.Accent : ui.Theme.ButtonBorder, 6f, 1.5f);
      if (price != null)
      {
        var label = ui.MeasureText(button, 18f);
        var priceSize = ui.MeasureText(price, 18f);
        float total = label.X + 18f + 22f + priceSize.X;
        float bx = b.Center.X - total * 0.5f;
        ui.Text(button, new Vector2(bx, b.Center.Y - label.Y * 0.5f), 18f, enabled ? ui.Theme.Text : ui.Theme.TextFaint);
        bx += label.X + 18f;
        Icons.Coin(ui, new Vector2(bx + 8f, b.Center.Y), 8f);
        ui.Text(price, new Vector2(bx + 22f, b.Center.Y - priceSize.Y * 0.5f), 18f, affordable ? Palette.Gold : ui.Theme.Bad);
      }
      else ui.TextCentered(button, b, 18f, enabled ? ui.Theme.Text : ui.Theme.TextFaint);
    }
    return clicked;
  }

  private static void DrawCentered(Ui ui, string text, Vector2 top, float width, float size, Color color)
  {
    var lines = ui.Wrap(text, width, size);
    float line = MathF.Round(size * 1.3f);
    for (int i = 0; i < lines.Length; i++)
    {
      var m = ui.MeasureText(lines[i], size);
      ui.Text(lines[i], new Vector2(top.X - m.X * 0.5f, top.Y + i * line), size, color);
    }
  }
}
