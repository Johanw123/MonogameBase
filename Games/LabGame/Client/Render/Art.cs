using System;
using System.Collections.Generic;
using System.IO;
using Apos.Shapes;
using JapeFramework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended;

namespace LabGame.Client;

/// <summary>Shared by every screen for the lifetime of the graphics device. Source PNGs have straight alpha.</summary>
internal static class Art
{
  private static readonly List<Texture2D> pages = new();
  private static readonly Dictionary<string, int> beasts = new();
  private static readonly Dictionary<string, int> symbols = new();
  private static Texture2D sheet = null!;
  private static Texture2D heroes = null!, enemies = null!, portraits = null!;

  private static Texture2D[] courts = [];
  public static Texture2D Court(int act) => courts[Math.Clamp(act - 1, 0, courts.Length - 1)];
  public static Texture2D Citadel { get; private set; } = null!;
  public static Texture2D Columns { get; private set; } = null!;

  public static void Load(GraphicsDevice device)
  {
    sheet = Page(device, "symbols");
    ReadIndex(symbols, "symbols");
    courts = [Page(device, "court"), Page(device, "mire"), Page(device, "bastion")];
    Citadel = Page(device, "citadel");
    Columns = Page(device, "columns");
    heroes = Page(device, "heroes");
    enemies = Page(device, "beasts");
    portraits = Page(device, "party");
    ReadIndex(beasts, "cast");
  }

  private static Texture2D Page(GraphicsDevice device, string name)
  {
    using var stream = TitleFiles.OpenStream($"Content/Art/{name}.png");
    var texture = Texture2D.FromStream(device, stream);
    pages.Add(texture);
    return texture;
  }

  private static void ReadIndex(Dictionary<string, int> map, string name)
  {
    map.Clear();
    using var reader = new StreamReader(TitleFiles.OpenStream($"Content/Art/{name}.txt"));
    while (reader.ReadLine() is { } key) map.Add(key, map.Count);
  }

  public static void Symbol(Ui ui, string key, UiRect rect, Color tint)
  {
    if (!symbols.TryGetValue(key, out int index)) index = symbols["socket"];
    var at = rect.Position * ui.Scale;
    var size = rect.Size * ui.Scale;
    ui.Shapes.Draw(sheet, new RectangleF(at.X, at.Y, size.X, size.Y),
      new RectangleF(index % 9 * 128 + 0.5f, index / 9 * 128 + 0.5f, 127, 127), tint);
  }

  public static void Backdrop(Ui ui, bool dim)
  {
    var frame = ui.Size * ui.Scale;
    float scale = MathF.Max(frame.X / Citadel.Width, frame.Y / Citadel.Height);
    var size = new Vector2(Citadel.Width, Citadel.Height) * scale;
    var pos = (frame - size) * 0.5f;
    ui.Shapes.Draw(Citadel, new RectangleF(pos.X, pos.Y, size.X, size.Y), dim ? new Color(80, 90, 117) : Color.White);
    for (int i = 0; i < 54; i++)
    {
      float t = (ui.Time * 0.09f + i * 0.618f) % 1;
      float x = 1380 + 408 * MathF.Sin(i * 42f) + 32 * MathF.Sin(7 * t + i);
      var p = pos + new Vector2(x, 1060 - t * 490) * scale;
      float alpha = MathF.Sin(t * MathF.PI);
      ui.Shapes.FillCircle(p, scale * (1.3f + i % 3), Gfx.A(Palette.Gold, alpha * (dim ? 0.35f : 0.82f)), aaSize: 2);
    }
  }

  public static void Unload()
  {
    foreach (var page in pages) page.Dispose();
    pages.Clear();
  }

  private static int Hero(string key) => key switch { "marksman" => 1, "mage" => 2, "support" => 3, _ => 0 };

  public static void Portrait(Ui ui, HeroDef hero, Vector2 center, float size)
  {
    float w = size * ui.Scale;
    var c = center * ui.Scale;
    ui.Shapes.Draw(portraits, new RectangleF(c.X - w / 2, c.Y - w / 2, w, w),
      new RectangleF(Hero(hero.Key) * 384, 0, 384, 384), Color.White);
  }

  // A zero-alpha white mask tells the shape shader to use just the silhouette.
  public static Color Flash(float opacity) => new Color(opacity, opacity, opacity, 0f);

  public static void Figure(ShapeBatch s, UnitLook look, int dir, int pose, Vector2 feet, float size, Color tint)
  {
    bool player = look.Hero != null;
    int index = player ? Hero(look.Hero!.Key) * 6 + pose : beasts.GetValueOrDefault(look.Enemy?.Key ?? "");
    int cell = player ? 144 : 112;
    var src = new RectangleF((dir + 8 * (index % 2)) * cell, index / 2 * cell, cell, cell);
    s.Draw(player ? heroes : enemies,
      new RectangleF(feet.X - size * 0.5f, feet.Y - size * (player ? 0.809f : 0.772f), size, size), src, tint);
  }
}
