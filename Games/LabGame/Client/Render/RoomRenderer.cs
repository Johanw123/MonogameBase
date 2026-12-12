using System;
using Apos.Shapes;
using MonoGame.Extended;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Draws a room layout: engraved stone floor, the walls around its bounds, obstacles
/// (boxes as blocks, round ones as pillars, round ones that let projectiles over as pits) and
/// the portals at the layout's door positions.
/// </summary>
public static class RoomRenderer
{
  public const float WallThickness = 70f;
  public const float WallHeight = 60f;
  private static readonly Color MoatColor = new(14, 22, 34);
  public const float BlockHeight = 70f;
  public const float PillarHeight = 120f;
  private const float FrontWallOpacity = 0.55f;

  private static readonly Color WallTop = new(50, 64, 90);
  private static readonly Color WallFace = new(23, 31, 51);
  private static readonly Color WallEdge = new(9, 15, 28);
  private static readonly Color BlockTop = new(70, 86, 108);
  private static readonly Color BlockFace = new(36, 44, 69);
  private static readonly Color PitColor = new(8, 9, 12);

  public static void DrawFloor(ShapeBatch g, RoomLayoutDef layout, float px, int act)
  {
    var floor = new Color(44, 64, 84);
    float w = layout.Width, h = layout.Height;
    // The distant skyline only needs to cover the exposed margins of the board.
    var night = new Color(83, 98, 137);
    g.Draw(Art.Citadel, new RectangleF(-1400, -1800, w + 2800, 1800), new RectangleF(0, 0, 1920, 735), night);
    g.Draw(Art.Citadel, new RectangleF(-1400, h, w + 2800, 1800), new RectangleF(0, 675, 1920, 405), night);
    g.Draw(Art.Citadel, new RectangleF(-1400, 0, 1400, h), new RectangleF(0, 388, 660, 692), night);
    g.Draw(Art.Citadel, new RectangleF(w, 0, 1400, h), new RectangleF(1510, 388, 410, 692), night);
    g.Draw(Art.Court(act), new RectangleF(0, 0, w, h), Color.White);
    foreach (var o in layout.Obstacles)
    {
      if (o.BlocksProjectiles)
      {
        var offset = new Vector2(o.Center.X + 32, o.Center.Y + 52);
        if (o.Shape == ObstacleShape.Box)
        {
          var half = new Vector2(o.HalfSize.X, o.HalfSize.Y);
          g.FillRectangle(offset - half, 2 * half, Gfx.A(WallEdge, 0.62f), 12f);
        }
        else g.FillCircle(offset, o.Radius * 1.18f, Gfx.A(WallEdge, 0.74f), aaSize: 14f / px);
        continue;
      }
      if (o.Shape == ObstacleShape.Box)
      {
        // A moat or chasm: flat and dark, lit along its banks; shots fly over it.
        var min = new Vector2(o.Center.X - o.HalfSize.X, o.Center.Y - o.HalfSize.Y);
        var size = new Vector2(o.HalfSize.X * 2f, o.HalfSize.Y * 2f);
        g.FillRectangle(min - new Vector2(10f), size + new Vector2(20f), Gfx.Darken(floor, 0.35f));
        g.FillRectangle(min, size, MoatColor);
        for (float y = min.Y + 40f; y < min.Y + size.Y - 20f; y += 60f)
          g.FillLine(new Vector2(min.X + 30f, y), new Vector2(min.X + size.X - 30f, y), 1.2f * px, Gfx.A(Color.White, 0.06f));
        g.BorderRectangle(min, size, Gfx.Lighten(floor, 0.25f), 3f * px);
        continue;
      }
      // A pit: dark hole with a lit rim.
      var c = new Vector2(o.Center.X, o.Center.Y);
      g.FillCircle(c, o.Radius + 14f, Gfx.Darken(floor, 0.35f));
      g.FillCircle(c, o.Radius, PitColor);
      g.BorderCircle(c, o.Radius + 2f, Gfx.Lighten(floor, 0.25f), 3f * px);
      g.FillCircle(c + new Vector2(0f, -o.Radius * 0.12f), o.Radius * 0.8f, new Color(4, 4, 6));
    }
  }

  /// <summary>Light spilling onto the tiles from the lit columns, and motes drifting through it.</summary>
  internal static void LightFloor(QuadBatch batch, RoomLayoutDef layout, int act, float time)
  {
    float w = layout.Width, h = layout.Height;
    var color = act == 1 ? Palette.Fire : act == 2 ? Palette.Friendly : Palette.Gold;
    for (int i = 0; i <= 6; i++)
    {
      float light = 0.21f + 0.025f * MathF.Sin(5f * time + i * 7f);
      if (i % 2 == 0)
      {
        batch.Light(new Vector2(0, i * h / 6), 325, SpellLight.Glow, color * light);
        batch.Light(new Vector2(w, i * h / 6), 325, SpellLight.Glow, color * light);
      }
      else batch.Light(new Vector2(w * i / 6, 0), 400, SpellLight.Glow, color * light);
    }

    for (int i = 0; i < 80; i++)
    {
      float t = (time * (0.18f + i % 4 * 0.04f) + i * 0.618f) % 1;
      var p = new Vector2((i * 0.75488f % 1) * w + 27f * MathF.Sin(i + 4f * t), (i * 0.56984f % 1) * h - t * 144);
      float alpha = MathF.Sin(MathF.PI * t);
      batch.Light(p, 6 + i % 7, SpellLight.Glint, color * (0.54f * alpha * alpha));
    }
  }

  /// <summary>Wall parts behind everything (screen batch).</summary>
  public static void DrawBackWalls(ShapeBatch s, Camera camera, RoomLayoutDef layout, int act, float time)
  {
    float t = WallThickness, h = WallHeight, w = layout.Width, d = layout.Height;
    var rim = new Color(95, 119, 142);
    int nx = (int)MathF.Ceiling(w / 162f), ny = (int)MathF.Ceiling(d / 158f);
    for (int i = 0; i < nx; i++)
    {
      float x0 = w * i / nx, x1 = w * (i + 1) / nx;
      float rise = h + (i % 3 == 0 ? 14 : 0);
      var left = camera.WorldToScreen(new NVector2(x0, 0), rise);
      FillScreenRect(s, left, camera.WorldToScreen(new NVector2(x1, 0)), WallFace);
      FillGroundRect(s, camera, new NVector2(x0, -t), new NVector2(x1 - 4, 0), rise, WallTop);
      s.FillLine(left, camera.WorldToScreen(new NVector2(x1 - 5, 0), rise), 1f, rim);
      s.FillLine(left, camera.WorldToScreen(new NVector2(x0, 0)), 1f, WallEdge);
    }
    for (int i = 0; i < ny; i++)
    {
      float y0 = d * i / ny, y1 = d * (i + 1) / ny - 5;
      FillGroundRect(s, camera, new NVector2(-t, y0), new NVector2(0, y1), h, WallTop);
      FillGroundRect(s, camera, new NVector2(w, y0), new NVector2(w + t, y1), h, WallTop);
    }
    var edge = camera.WorldToScreen(new NVector2(0f, 0f), h);
    s.FillLine(edge, camera.WorldToScreen(new NVector2(w, 0f), h), 1f, WallEdge);
    s.FillLine(edge, camera.WorldToScreen(new NVector2(0f, d), h), 1f, WallEdge);
    s.FillLine(camera.WorldToScreen(new NVector2(w, 0f), h), camera.WorldToScreen(new NVector2(w, d), h), 1f, WallEdge);
    // The side walls' inner faces are edge-on in this projection; a shade line marks them.
    s.FillLine(camera.WorldToScreen(new NVector2(0f, 0f)), camera.WorldToScreen(new NVector2(0f, d)), 2f, Gfx.A(Color.Black, 0.35f));
    s.FillLine(camera.WorldToScreen(new NVector2(w, 0f)), camera.WorldToScreen(new NVector2(w, d)), 2f, Gfx.A(Color.Black, 0.35f));
    for (int i = 0; i <= 6; i++)
    {
      int light = i % 2 == 0 ? act : 0;
      Column(s, camera, new NVector2(-t / 2, i * d / 6), light == 0 ? 46 : 56, light, time);
      Column(s, camera, new NVector2(w + t / 2, i * d / 6), light == 0 ? 46 : 56, light, time);
      if (i is > 0 and < 6) Column(s, camera, new NVector2(w * i / 6, -t / 2), i % 2 == 0 ? 48 : 63, i % 2 == 0 ? 0 : act, time);
    }

  }

  /// <summary>The south wall, nearer the viewer than every unit, see-through (screen batch).</summary>
  public static void DrawFrontWall(ShapeBatch s, Camera camera, RoomLayoutDef layout)
  {
    float t = WallThickness, h = WallHeight, w = layout.Width, d = layout.Height, o = FrontWallOpacity;
    FillGroundRect(s, camera, new NVector2(-t, d), new NVector2(w + t, d + t), h, Gfx.A(WallTop, o));
    FillScreenRect(s, camera.WorldToScreen(new NVector2(-t, d + t), h), camera.WorldToScreen(new NVector2(w + t, d + t)), Gfx.A(WallFace, o));
    s.FillLine(camera.WorldToScreen(new NVector2(0f, d), h), camera.WorldToScreen(new NVector2(w, d), h), 1f, Gfx.A(WallEdge, o));
  }

  /// <summary>Depth key of an obstacle: its southern edge.</summary>
  public static float DepthOf(in Obstacle o) => o.Shape == ObstacleShape.Box ? o.Center.Y + o.HalfSize.Y : o.Center.Y + o.Radius * 0.5f;

  /// <summary>Whether the obstacle stands up (pits lie in the floor).</summary>
  public static bool IsUpright(in Obstacle o) => o.BlocksProjectiles;

  /// <summary>One standing obstacle (screen batch, in depth order with units).</summary>
  public static void DrawObstacle(ShapeBatch s, Camera camera, in Obstacle o)
  {
    if (!o.BlocksProjectiles) return;
    if (o.Shape == ObstacleShape.Box)
    {
      float h = BlockHeight;
      var min = new NVector2(o.Center.X - o.HalfSize.X, o.Center.Y - o.HalfSize.Y);
      var max = new NVector2(o.Center.X + o.HalfSize.X, o.Center.Y + o.HalfSize.Y);
      // Front (south) face, then the top.
      FillScreenRect(s, camera.WorldToScreen(new NVector2(min.X, max.Y), h), camera.WorldToScreen(max), BlockFace);
      FillGroundRect(s, camera, min, max, h, BlockTop);
      var tl = camera.WorldToScreen(min, h);
      var br = camera.WorldToScreen(max, h);
      s.BorderRectangle(tl, br - tl, WallEdge, 1.2f);
      s.BorderRectangle(tl + new Vector2(4), br - tl - new Vector2(8), new Color(121, 127, 125), 1f);
      float step = camera.ScreenLength(103);
      for (float x = tl.X + step; x < br.X - 5; x += step)
        s.FillLine(new Vector2(x, tl.Y), new Vector2(x, br.Y + camera.ScreenHeight(h)), 0.8f, WallFace);
      for (float y = tl.Y + step * 0.64f; y < br.Y - 5; y += step * 0.64f)
        s.FillLine(new Vector2(tl.X, y), new Vector2(br.X, y), 0.8f, WallFace);
      return;
    }
    Column(s, camera, o.Center, o.Radius, 0, 0);
  }

  private static void Column(ShapeBatch s, Camera camera, NVector2 pos, float radius, int act, float time)
  {
    int index = Math.Clamp(act, 0, 3);
    var foot = camera.WorldToScreen(pos);
    float size = camera.ScreenLength(radius * 2.93f);
    s.Draw(Art.Columns, new RectangleF(foot.X - size / 2, foot.Y - size * 0.748f, size, size),
      new RectangleF(index * 256, 0, 256, 256), Color.White);
    if (index == 0) return;
    var glow = index == 1 ? Palette.Fire : index == 2 ? Palette.Friendly : Palette.Gold;
    float pulse = MathF.Sin(time * 4f + pos.X + pos.Y);
    var light = foot - Vector2.UnitY * size * 0.49f;
    s.FillCircle(light, size * 0.29f, Gfx.A(glow, 0.28f + 0.045f * pulse), aaSize: size * 0.33f);
    for (int i = 0; i < 4; i++)
    {
      float t = (time * .72f + i * .25f + (pos.X + pos.Y) * .05f) % 1;
      if (t < 0) t += 1;
      float drift = .076f * MathF.Sin(i * 42 + t * 5 + pos.Y);
      var ember = light + new Vector2(drift, -.32f * t) * size;
      s.FillCircle(ember, size * .019f * (1 - t), Gfx.A(glow, 1 - t), aaSize: 1.1f);
    }
    s.FillCircle(light, size * 0.095f, Gfx.A(Color.White, 0.58f), aaSize: size * 0.1f);
  }

  // ---- Portals ----

  /// <summary>Ground ring of a portal (ground batch). Dormant pads show where doors will open.</summary>
  public static void DrawPortalGround(ShapeBatch g, NVector2 position, Color color, bool active, int voters, float px, float time)
  {
    var c = new Vector2(position.X, position.Y);
    float r = SimConst.DoorRadius;
    if (!active)
    {
      g.FillCircle(c, r * 0.78f, Gfx.A(WallEdge, 0.38f));
      g.BorderCircle(c, r * 0.8f, Gfx.A(Palette.Gold, 0.21f), 1.5f * px);
      Pawns.DashedCircle(g, c, r * 0.65f, Gfx.A(Palette.Friendly, 0.26f), 2f * px, 12, 0);
      return;
    }
    g.FillCircle(c, r, Gfx.A(color, 0.18f + 0.06f * Gfx.Pulse(time, 1.4f)));
    g.BorderCircle(c, r, Gfx.A(color, 0.95f), 3.5f * px);
    Pawns.DashedCircle(g, c, r * 0.78f, Gfx.A(color, 0.7f), 2.5f * px, 12, time * 0.9f);
    if (voters > 0) g.BorderCircle(c, r + 12f, Gfx.A(Color.White, 0.85f), 3f * px);
  }

  /// <summary>Upright arch of an open portal (screen batch, depth sorted).</summary>
  public static void DrawPortalArch(ShapeBatch s, Camera camera, NVector2 position, Color color, float time)
  {
    var ground = camera.WorldToScreen(position);
    float w = camera.ScreenLength(SimConst.DoorRadius * 1.3f);
    float h = camera.ScreenHeight(230f);
    var center = new Vector2(ground.X, ground.Y - h * 0.5f);
    float glow = 0.5f + 0.5f * Gfx.Pulse(time, 1.4f);
    s.FillCircle(center, h * 0.56f, Gfx.A(color, 0.33f), aaSize: h * 0.5f);
    s.BorderEllipse(center, w * 0.5f, h * 0.5f, WallEdge, 12f);
    s.BorderEllipse(center, w * 0.5f, h * 0.5f, new Color(193, 145, 80), 8f);
    for (int i = 0; i < 12; i++)
    {
      float a = i * MathF.Tau / 12;
      var at = center + new Vector2(w * MathF.Cos(a), h * MathF.Sin(a)) * 0.545f;
      float gem = w * (i % 3 == 0 ? 0.096f : 0.054f);
      s.DrawRectangle(at - new Vector2(gem/2), new Vector2(gem), color, Palette.Gold, 1.5f, 0, MathF.PI / 4);
    }
    s.FillEllipse(center, w * 0.5f, h * 0.5f, Gfx.A(color, 0.22f + 0.1f * glow));
    s.FillEllipse(center, w * 0.34f, h * 0.38f, Gfx.A(Gfx.Lighten(color, 0.5f), 0.25f + 0.15f * glow));
    s.BorderEllipse(center, w * 0.5f, h * 0.5f, Gfx.A(color, 1f), 4f);
    s.BorderEllipse(center, w * 0.5f + 4f, h * 0.5f + 4f, Gfx.A(WallEdge, 0.9f), 2f);
  }

  private static void FillGroundRect(ShapeBatch s, Camera camera, NVector2 min, NVector2 max, float height, Color color) =>
    FillScreenRect(s, camera.WorldToScreen(min, height), camera.WorldToScreen(max, height), color);

  private static void FillScreenRect(ShapeBatch s, Vector2 a, Vector2 b, Color color)
  {
    var topLeft = Vector2.Min(a, b);
    s.FillRectangle(topLeft, Vector2.Max(a, b) - topLeft, color);
  }
}
