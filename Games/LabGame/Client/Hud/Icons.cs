using System;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>Shared by the HUD, lobby, shop and build panels. The atlas index uses stable definition keys.</summary>
public static class Icons
{
  public static void Ability(Ui ui, UiRect rect, AbilityDef def, bool dim = false)
  {
    var color = Gfx.Rgba(def.Color);
    ui.Box(rect, new Color(9, 15, 26), Gfx.Lerp(color, ui.Theme.Brass, 0.4f), 2f, 1.6f);
    Art.Symbol(ui, def.Key, rect.Inset(2), dim ? new Color(184, 197, 211) : Color.White);
    if (rect.Width >= 68)
    {
      // Retain the aim type on large slots, separate from the ability illustration.
      var c = new Vector2(rect.Right - 8, rect.Y + 8);
      ui.Diamond(c, 11, new Color(10, 21, 33), ui.Theme.Brass);
      var ink = ui.Theme.Text;
      switch (def.Targeting)
      {
        case TargetingType.Self: ui.Ring(c, 4, ink); break;
        case TargetingType.Direction:
          ui.Line(c + new Vector2(-4, 4), c + new Vector2(3, -3), 2, ink);
          ui.Line(c + new Vector2(3, -3), c + new Vector2(-2, -3), 2, ink);
          ui.Line(c + new Vector2(3, -3), c + new Vector2(3, 2), 2, ink);
          break;
        case TargetingType.Ground: ui.Circle(c, 4, ink); break;
        default:
          ui.Ring(c, 3.5f, ink);
          ui.Line(c - Vector2.UnitX * 6f, c + Vector2.UnitX * 6f, 1.5f, ink);
          ui.Line(c - Vector2.UnitY * 6f, c + Vector2.UnitY * 6f, 1.5f, ink);
          break;
      }
    }
  }

  public static void Gem(Ui ui, Vector2 center, float radius, GemDef? def, int level, bool dim = false)
  {
    Art.Symbol(ui, def?.Key ?? "socket", UiRect.Centered(center, radius * 2, radius * 2),
      dim ? new Color(112, 121, 135) : Color.White);
    float pip = MathF.Max(2.5f, radius * 0.15f);
    for (int i = 0; i < level; i++)
      ui.Diamond(center + new Vector2((i - (level - 1) * 0.5f) * pip * 2.8f, radius + pip + 2), pip, ui.Theme.Text, Color.Black);
  }

  public static void Relic(Ui ui, Vector2 center, float radius, RelicDef? def) =>
    Art.Symbol(ui, def?.Key ?? "relic.prism", UiRect.Centered(center, radius * 2, radius * 2), Color.White);

  public static void Coin(Ui ui, Vector2 center, float radius) =>
    Art.Symbol(ui, "relic.coin", UiRect.Centered(center, radius * 2.4f, radius * 2.4f), Color.White);

  public static void Life(Ui ui, Vector2 center, float size, bool filled) =>
    Art.Symbol(ui, "life", UiRect.Centered(center, size, size), filled ? Color.White : Color.DarkGray);
}
