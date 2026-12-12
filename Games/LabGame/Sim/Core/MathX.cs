using System;
using System.Numerics;

namespace LabGame.Sim;

public static class MathX
{
  public const float Deg2Rad = MathF.PI / 180f;

  public static bool IsFinite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

  /// <summary>Normalizes, returning <paramref name="fallback"/> for (near) zero or non-finite vectors.</summary>
  public static Vector2 SafeNormalize(Vector2 v, Vector2 fallback)
  {
    float l2 = v.LengthSquared();
    if (!(l2 > 1e-8f) || !float.IsFinite(l2)) return fallback;
    return v / MathF.Sqrt(l2);
  }

  /// <summary>Clamps the length to at most <paramref name="max"/>.</summary>
  public static Vector2 ClampLength(Vector2 v, float max)
  {
    float l2 = v.LengthSquared();
    if (l2 <= max * max) return v;
    return v * (max / MathF.Sqrt(l2));
  }

  public static Vector2 Rotate(Vector2 v, float radians)
  {
    float c = MathF.Cos(radians), s = MathF.Sin(radians);
    return new Vector2(v.X * c - v.Y * s, v.X * s + v.Y * c);
  }

  public static float Angle(Vector2 dir) => MathF.Atan2(dir.Y, dir.X);

  public static Vector2 FromAngle(float radians) => new(MathF.Cos(radians), MathF.Sin(radians));

  public static Vector2 Perp(Vector2 v) => new(-v.Y, v.X);

  /// <summary>Wraps an angle to (-PI, PI].</summary>
  public static float WrapAngle(float a)
  {
    a %= MathF.Tau;
    if (a <= -MathF.PI) a += MathF.Tau;
    else if (a > MathF.PI) a -= MathF.Tau;
    return a;
  }

  /// <summary>Turns <paramref name="from"/> towards <paramref name="to"/> by at most <paramref name="maxRadians"/>.</summary>
  public static Vector2 RotateTowards(Vector2 from, Vector2 to, float maxRadians)
  {
    float a = Angle(from);
    float diff = WrapAngle(Angle(to) - a);
    if (MathF.Abs(diff) <= maxRadians) return to;
    return FromAngle(a + MathF.Sign(diff) * maxRadians);
  }

  /// <summary>Squared distance from <paramref name="p"/> to the segment a-b, and the segment parameter.</summary>
  public static float DistanceToSegmentSq(Vector2 p, Vector2 a, Vector2 b, out float t)
  {
    var ab = b - a;
    float len2 = ab.LengthSquared();
    t = len2 > 1e-8f ? Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
    return Vector2.DistanceSquared(p, a + ab * t);
  }

  public static float Approach(float value, float target, float step) =>
    value < target ? MathF.Min(value + step, target) : MathF.Max(value - step, target);
}
