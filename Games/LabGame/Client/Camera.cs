using System;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// The view onto the world, and the only place that knows how world space maps to the
/// screen. Swap the projection here and every caller (renderer, input, HUD) follows.
/// </summary>
/// <remarks>
/// Projection: "tilted top-down", like an orthographic camera pitched toward the ground
/// (Dota, Hades). World X maps to screen X; world Y maps to screen Y squashed by
/// <see cref="GroundSquash"/>; height above the ground draws upward on screen. There is no
/// rotation, so walking "up" on the screen is walking toward -Y in the world.
/// Screen positions are pixels of the frame being drawn (origin top left).
/// </remarks>
public sealed class Camera
{
  /// <summary>World units that fit across the width of the frame.</summary>
  public float VisibleWorldWidth { get; set; } = 2200f;

  /// <summary>Screen length of one world unit along Y, relative to one along X.</summary>
  public float GroundSquash { get; set; } = 0.65f;

  /// <summary>
  /// Screen length of one world unit of height, relative to one along X. An orthographic
  /// camera pitched to give <see cref="GroundSquash"/> would draw height at
  /// sqrt(1 - squash²); this follows that.
  /// </summary>
  public float HeightScale => MathF.Sqrt(MathF.Max(0f, 1f - GroundSquash * GroundSquash));

  /// <summary>How fast <see cref="Follow"/> catches up: the gap shrinks by e every 1/value seconds.</summary>
  public float FollowSharpness { get; set; } = 9f;

  /// <summary>The ground point shown at the centre of the frame (before shake).</summary>
  public NVector2 Focus { get; private set; }

  /// <summary>Temporary offset of the view in world units (screen shake).</summary>
  public NVector2 Shake { get; set; }

  /// <summary>Size of the frame in pixels.</summary>
  public Vector2 ViewportSize { get; private set; } = new(1920, 1080);

  public float PixelsPerUnit => ViewportSize.X / VisibleWorldWidth;

  private Vector2 Center => ViewportSize * 0.5f;

  private NVector2 View => Focus + Shake;

  public void SetViewport(Point size) => ViewportSize = new Vector2(Math.Max(1, size.X), Math.Max(1, size.Y));

  public void SnapTo(NVector2 focus) => Focus = focus;

  /// <summary>Moves the focus smoothly toward <paramref name="target"/>; frame-rate independent.</summary>
  public void Follow(NVector2 target, float seconds)
  {
    float t = 1f - MathF.Exp(-FollowSharpness * MathF.Max(0f, seconds));
    Focus = NVector2.Lerp(Focus, target, t);
  }

  /// <summary>Half the visible ground, in world units.</summary>
  public NVector2 HalfExtent => new(VisibleWorldWidth * 0.5f, ViewportSize.Y * 0.5f / (PixelsPerUnit * GroundSquash));

  /// <summary>
  /// The focus that keeps the view inside [<paramref name="min"/>, <paramref name="max"/>]
  /// grown by the margins; centred on an axis where the area is smaller than the view.
  /// </summary>
  public NVector2 Clamp(NVector2 focus, NVector2 min, NVector2 max, float sideMargin, float topMargin, float bottomMargin)
  {
    var half = HalfExtent;
    float x = ClampAxis(focus.X, min.X - sideMargin, max.X + sideMargin, half.X);
    float y = ClampAxis(focus.Y, min.Y - topMargin, max.Y + bottomMargin, half.Y);
    return new NVector2(x, y);
  }

  private static float ClampAxis(float value, float low, float high, float half)
  {
    if (high - low <= half * 2f) return (low + high) * 0.5f;
    return Math.Clamp(value, low + half, high - half);
  }

  /// <summary>
  /// <see cref="WorldToScreen"/> as plain coefficients, for loops over thousands of things:
  /// screen x = X * <see cref="ScreenMap.Scale"/> + <see cref="ScreenMap.OffsetX"/>, screen y =
  /// Y * <see cref="ScreenMap.ScaleY"/> + <see cref="ScreenMap.OffsetY"/> - height * <see cref="ScreenMap.Rise"/>.
  /// Valid until the camera moves (take it once per frame).
  /// </summary>
  public ScreenMap Map
  {
    get
    {
      float scale = PixelsPerUnit;
      var view = View;
      var center = Center;
      return new ScreenMap
      {
        Scale = scale,
        ScaleY = scale * GroundSquash,
        Rise = HeightScale * scale,
        OffsetX = center.X - view.X * scale,
        OffsetY = center.Y - view.Y * scale * GroundSquash,
      };
    }
  }

  /// <summary>Screen position of a world point <paramref name="height"/> units above the ground.</summary>
  public Vector2 WorldToScreen(NVector2 ground, float height = 0f)
  {
    float scale = PixelsPerUnit;
    var view = View;
    return new Vector2(
      Center.X + (ground.X - view.X) * scale,
      Center.Y + ((ground.Y - view.Y) * GroundSquash - height * HeightScale) * scale);
  }

  /// <summary>The ground point (height 0) under a screen position.</summary>
  public NVector2 ScreenToWorld(Vector2 screen)
  {
    float scale = PixelsPerUnit;
    var view = View;
    return new NVector2(
      view.X + (screen.X - Center.X) / scale,
      view.Y + (screen.Y - Center.Y) / (scale * GroundSquash));
  }

  /// <summary>
  /// Matrix that maps ground coordinates (world units, height 0) to frame pixels, for drawing
  /// shapes that lie on the ground: circles become the right ellipses, cones and lanes the
  /// right slants.
  /// </summary>
  public Matrix GroundMatrix
  {
    get
    {
      float scale = PixelsPerUnit;
      var view = View;
      return Matrix.CreateTranslation(-view.X, -view.Y, 0f)
        * Matrix.CreateScale(scale, scale * GroundSquash, 1f)
        * Matrix.CreateTranslation(Center.X, Center.Y, 0f);
    }
  }

  /// <summary>
  /// Camera-relative movement: the screen's right and down axes map to the ground
  /// directions under them, and a diagonal combines the two, as in 3D games. Returns a unit
  /// vector, or zero for a zero input. With this projection right is +X and down is +Y, so
  /// W/S/A/D move along world -Y/+Y/-X/+X and diagonals at 45° in the world.
  /// </summary>
  public NVector2 ScreenDirectionToGround(Vector2 screenDirection)
  {
    if (screenDirection == Vector2.Zero) return NVector2.Zero;
    var origin = ScreenToWorld(Center);
    var right = NVector2.Normalize(ScreenToWorld(Center + Vector2.UnitX) - origin);
    var down = NVector2.Normalize(ScreenToWorld(Center + Vector2.UnitY) - origin);
    var direction = right * screenDirection.X + down * screenDirection.Y;
    return direction.LengthSquared() > 1e-12f ? NVector2.Normalize(direction) : NVector2.Zero;
  }

  /// <summary>Screen radii of a circle of <paramref name="radius"/> world units lying on the ground.</summary>
  public Vector2 GroundRadii(float radius) => new(radius * PixelsPerUnit, radius * PixelsPerUnit * GroundSquash);

  /// <summary>Screen length of a world length measured along X (widths of upright things).</summary>
  public float ScreenLength(float worldLength) => worldLength * PixelsPerUnit;

  /// <summary>Screen length of a height of <paramref name="worldHeight"/> units.</summary>
  public float ScreenHeight(float worldHeight) => worldHeight * HeightScale * PixelsPerUnit;

  /// <summary>Draw-order key: things with a smaller key are farther away and draw first.</summary>
  public static float DepthOf(NVector2 ground) => ground.Y;
}

/// <summary>World to screen as coefficients (see <see cref="Camera.Map"/>).</summary>
public struct ScreenMap
{
  public float Scale, ScaleY, Rise, OffsetX, OffsetY;
}
