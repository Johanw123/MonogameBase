using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Static collision geometry of a room: the walls of the bounds rectangle (0,0)-(Width,Height)
/// and the obstacles. Pure and read-only, so clients can use it for prediction.
/// </summary>
public sealed class RoomGeometry
{
  public readonly float Width;
  public readonly float Height;
  public readonly Obstacle[] Obstacles;
  private NavGrid? nav;

  public RoomGeometry(float width, float height, Obstacle[] obstacles)
  {
    Width = width;
    Height = height;
    Obstacles = obstacles;
  }

  public Vector2 Size => new(Width, Height);
  public Vector2 Center => new(Width * 0.5f, Height * 0.5f);

  /// <summary>Navigation grid for units of up to ~40 radius, built on first use.</summary>
  public NavGrid Nav => nav ??= new NavGrid(this, 36f);

  public Vector2 ClampToBounds(Vector2 p, float radius) =>
    new(Math.Clamp(p.X, radius, MathF.Max(radius, Width - radius)), Math.Clamp(p.Y, radius, MathF.Max(radius, Height - radius)));

  /// <summary>Pushes a circle out of every obstacle and inside the bounds.</summary>
  public Vector2 Resolve(Vector2 p, float radius)
  {
    if (!MathX.IsFinite(p)) p = Center;
    p = ClampToBounds(p, radius);
    if (Obstacles.Length == 0) return p;
    for (int iteration = 0; iteration < 3; iteration++)
    {
      bool moved = false;
      for (int i = 0; i < Obstacles.Length; i++)
        moved |= PushOut(in Obstacles[i], ref p, radius);
      p = ClampToBounds(p, radius);
      if (!moved) break;
    }
    return p;
  }

  private static bool PushOut(in Obstacle o, ref Vector2 p, float radius)
  {
    if (o.Shape == ObstacleShape.Circle)
    {
      var d = p - o.Center;
      float min = o.Radius + radius;
      float d2 = d.LengthSquared();
      if (d2 >= min * min) return false;
      float len = MathF.Sqrt(d2);
      p = o.Center + (len > 1e-4f ? d / len : Vector2.UnitX) * min;
      return true;
    }
    var lo = o.Center - o.HalfSize;
    var hi = o.Center + o.HalfSize;
    var q = Vector2.Clamp(p, lo, hi);
    var off = p - q;
    float off2 = off.LengthSquared();
    if (off2 > 1e-8f)
    {
      if (off2 >= radius * radius) return false;
      p = q + off / MathF.Sqrt(off2) * radius;
      return true;
    }
    // Centre inside the box: leave through the nearest face.
    float left = p.X - lo.X, right = hi.X - p.X, top = p.Y - lo.Y, bottom = hi.Y - p.Y;
    float best = MathF.Min(MathF.Min(left, right), MathF.Min(top, bottom));
    if (best == left) p.X = lo.X - radius;
    else if (best == right) p.X = hi.X + radius;
    else if (best == top) p.Y = lo.Y - radius;
    else p.Y = hi.Y + radius;
    return true;
  }

  /// <summary>True when a circle at <paramref name="p"/> overlaps an obstacle or leaves the bounds.</summary>
  public bool IsBlocked(Vector2 p, float radius)
  {
    if (p.X < radius || p.Y < radius || p.X > Width - radius || p.Y > Height - radius) return true;
    for (int i = 0; i < Obstacles.Length; i++)
    {
      ref readonly var o = ref Obstacles[i];
      if (o.Shape == ObstacleShape.Circle)
      {
        float r = o.Radius + radius;
        if (Vector2.DistanceSquared(p, o.Center) < r * r) return true;
      }
      else
      {
        var q = Vector2.Clamp(p, o.Center - o.HalfSize, o.Center + o.HalfSize);
        if (Vector2.DistanceSquared(p, q) < radius * radius) return true;
      }
    }
    return false;
  }

  /// <summary>
  /// First obstacle hit by a circle of <paramref name="radius"/> moving from a to b.
  /// <paramref name="projectilesOnly"/> skips obstacles that projectiles fly over.
  /// </summary>
  public bool SweepHitsObstacle(Vector2 a, Vector2 b, float radius, bool projectilesOnly, out float t)
  {
    t = 1f;
    bool hit = false;
    var d = b - a;
    for (int i = 0; i < Obstacles.Length; i++)
    {
      ref readonly var o = ref Obstacles[i];
      if (projectilesOnly && !o.BlocksProjectiles) continue;
      float ti;
      if (o.Shape == ObstacleShape.Circle)
      {
        if (!RayCircle(a, d, o.Center, o.Radius + radius, out ti)) continue;
      }
      else if (!RayBox(a, d, o.Center - o.HalfSize - new Vector2(radius), o.Center + o.HalfSize + new Vector2(radius), out ti))
      {
        continue;
      }
      if (ti < t)
      {
        t = ti;
        hit = true;
      }
    }
    return hit;
  }

  /// <summary>Whether a unit of <paramref name="radius"/> could walk straight from a to b.</summary>
  public bool LineOfSight(Vector2 a, Vector2 b, float radius = 0f) => !SweepHitsObstacle(a, b, radius, false, out _);

  private static bool RayCircle(Vector2 a, Vector2 d, Vector2 c, float r, out float t)
  {
    t = 0f;
    var m = a - c;
    float cc = Vector2.Dot(m, m) - r * r;
    if (cc <= 0f) return true;
    float aa = Vector2.Dot(d, d);
    if (aa < 1e-8f) return false;
    float bb = Vector2.Dot(m, d);
    float disc = bb * bb - aa * cc;
    if (disc < 0f) return false;
    t = (-bb - MathF.Sqrt(disc)) / aa;
    return t >= 0f && t <= 1f;
  }

  private static bool RayBox(Vector2 a, Vector2 d, Vector2 lo, Vector2 hi, out float t)
  {
    float tmin = 0f, tmax = 1f;
    t = 0f;
    for (int axis = 0; axis < 2; axis++)
    {
      float origin = axis == 0 ? a.X : a.Y;
      float dir = axis == 0 ? d.X : d.Y;
      float min = axis == 0 ? lo.X : lo.Y;
      float max = axis == 0 ? hi.X : hi.Y;
      if (MathF.Abs(dir) < 1e-8f)
      {
        if (origin < min || origin > max) return false;
        continue;
      }
      float inv = 1f / dir;
      float t1 = (min - origin) * inv, t2 = (max - origin) * inv;
      if (t1 > t2) (t1, t2) = (t2, t1);
      tmin = MathF.Max(tmin, t1);
      tmax = MathF.Min(tmax, t2);
      if (tmin > tmax) return false;
    }
    t = tmin;
    return true;
  }

  /// <summary>A free spot for a circle near <paramref name="p"/> (spirals outwards), or the resolved point.</summary>
  public Vector2 NearestFree(Vector2 p, float radius)
  {
    p = ClampToBounds(p, radius);
    if (!IsBlocked(p, radius)) return p;
    for (int ring = 1; ring <= 12; ring++)
    {
      float dist = ring * radius;
      for (int k = 0; k < 12; k++)
      {
        var c = p + MathX.FromAngle(k * MathF.Tau / 12f) * dist;
        if (!IsBlocked(c, radius)) return c;
      }
    }
    return Resolve(p, radius);
  }
}

/// <summary>
/// The hero's ground movement as a standalone function of position, input and room geometry.
/// The host runs exactly this for heroes, so a client can use it to predict its own hero.
/// </summary>
public static class HeroMotion
{
  /// <param name="move">Desired direction; longer than 1 is treated as 1, non-finite as zero.</param>
  /// <param name="moveSpeed">Current move speed (the snapshot's per-hero move speed includes slows and hastes).</param>
  public static Vector2 Step(Vector2 position, Vector2 move, float moveSpeed, float radius, float dt, RoomGeometry room)
  {
    if (!MathX.IsFinite(move)) move = Vector2.Zero;
    move = MathX.ClampLength(move, 1f);
    if (move == Vector2.Zero) return position;
    return room.Resolve(position + move * (moveSpeed * dt), radius);
  }
}
