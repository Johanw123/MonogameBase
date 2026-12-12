using System;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// Colour helpers. Apos.Shapes premultiplies in its shader, so shapes take straight alpha:
/// fade a shape with <see cref="A"/>. FontStashSharp text takes premultiplied colours: fade text
/// with <c>color * alpha</c>.
/// </summary>
public static class Gfx
{
  /// <summary>A colour from a definition's 0xRRGGBBAA hint.</summary>
  public static Color Rgba(uint rgba) => new((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);

  /// <summary>The same colour at <paramref name="alpha"/> of its opacity, for shapes.</summary>
  public static Color A(Color c, float alpha) => new(c.R, c.G, c.B, (byte)Math.Clamp((int)(c.A * alpha + 0.5f), 0, 255));

  /// <summary>Text colour at <paramref name="alpha"/> opacity (premultiplied).</summary>
  public static Color TextA(Color c, float alpha) => c * Math.Clamp(alpha, 0f, 1f);

  public static Color Lerp(Color a, Color b, float t) => Color.Lerp(a, b, Math.Clamp(t, 0f, 1f));

  /// <summary>Towards white by <paramref name="t"/>, keeping alpha.</summary>
  public static Color Lighten(Color c, float t) => new(Lerp(c, Color.White, t).ToVector3()) { A = c.A };

  /// <summary>Towards black by <paramref name="t"/>, keeping alpha.</summary>
  public static Color Darken(Color c, float t) => new(Lerp(c, Color.Black, t).ToVector3()) { A = c.A };

  /// <summary>Opaque version of a colour.</summary>
  public static Color Opaque(Color c) => new(c.R, c.G, c.B, (byte)255);

  /// <summary>0..1 triangle wave with the given period, for pulsing.</summary>
  public static float Pulse(float time, float period)
  {
    float t = time / period;
    t -= MathF.Floor(t);
    return t < 0.5f ? t * 2f : 2f - t * 2f;
  }
}
