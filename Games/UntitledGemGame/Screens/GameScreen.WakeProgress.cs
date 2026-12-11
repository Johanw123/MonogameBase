using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using UntitledGemGame.Systems;

namespace UntitledGemGame.Screens;

public partial class UntitledGemGameGameScreen
{
  private void DrawWakeProgress()
  {
    if (!GameStarted || m_prestiging || m_postPrestige || GameMain.IsPaused
      || RenderGuiSystem.Instance.IsOverlayVisible || m_homeBaseEntity == null) return;
    bool shell = !PlanetShell.Broken(m_gameState.ShellDamage);
    double core = fractureActive ? 1 : shell ? PlanetShell.Wear(m_gameState.ShellDamage)
      : DamagePerMinute / CoreFracture.Threshold(m_gameState.CoreFractures);
    double prestige = m_gameState.PrestigeEcho + m_gameState.PrestigeProgress;
    // The hull grows with collection range and the camera zooms, so the bars hang off the
    // hull's left edge, not at a set distance from its centre: they never cover the ship.
    var center = new Vector2(
      HudLayout.FromWorld(m_camera, new Vector2(HullLeft(), 0f)).X - WakeBarGap - WakeBarWidth * 0.5f,
      HudLayout.FromWorld(m_camera, HullCenter()).Y);
    // No captions: the colours match the fracture and the prestige points they count toward.
    DrawWakeBar(center + new Vector2(0, -16), core, FractureColor);
    DrawWakeBar(center + new Vector2(0, 16), prestige, PrestigePointColor);
  }

  // The leftmost point of the hull in the field: its sprite's box at the size and angle drawn.
  private float HullLeft()
  {
    var fleet = TextureCache.Fleet;
    var size = fleet.Region(FleetAtlas.PrerenderHomeBase).Bounds.Size.ToVector2() * PrerenderedShips.HomeBaseScale;
    var pivot = fleet.Pivot(FleetAtlas.PrerenderHomeBase) * PrerenderedShips.HomeBaseScale;
    float left = float.MaxValue;
    for (int corner = 0; corner < 4; corner++)
      left = Math.Min(left, HullMount((corner & 1) == 0 ? -pivot.X : size.X - pivot.X,
        (corner & 2) == 0 ? -pivot.Y : size.Y - pivot.Y).X);
    return left;
  }

  private const float WakeBarWidth = 180f;
  // HUD units between the hull's left edge and the bars: clear of the glow around the hull.
  private const float WakeBarGap = 40f;

  // The empty part of a bar: a little lighter than space, so the bar's full length shows.
  private static readonly Color WakeTrackColor = new(26, 29, 40);

  private void DrawWakeBar(Vector2 center, double progress, Color color)
  {
    float fill = (float)Math.Clamp(progress, 0, 1);
    var viewport = GraphicsDevice.Viewport;
    m_shapeBatch.Begin(HudLayout.RenderTransform,
      Matrix.CreateOrthographicOffCenter(0, viewport.Width, viewport.Height, 0, 0, 1),
      blendState: BlendState.AlphaBlend);
    const float width = WakeBarWidth;
    const float height = 14f;
    var start = center - new Vector2(width * 0.5f, height * 0.5f);
    m_shapeBatch.FillRectangle(start - new Vector2(2), new Vector2(width + 4, height + 4),
      Color.Black * 0.5f);
    m_shapeBatch.FillRectangle(start, new Vector2(width, height), Color.Lerp(WakeTrackColor, color, 0.1f));
    if (fill > 0)
      m_shapeBatch.FillRectangle(start, new Vector2(width * fill, height), color * 0.85f);
    m_shapeBatch.End();
  }
}
