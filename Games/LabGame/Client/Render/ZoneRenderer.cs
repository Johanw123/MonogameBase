using System;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// Draws zones on the ground (ground batch, world units). The language:
/// <list type="bullet">
/// <item>Hostile and not yet triggered: red outline that blinks faster as it nears, a faint
/// red base and a brighter fill that grows to the edge as <c>TimeToTrigger</c> runs out.
/// Drawn again over the units (<see cref="DrawEcho"/>) so a crowd never hides it.</item>
/// <item>Hostile and lasting: filled and animated by visual (fire, frost, or a generic hazard
/// hatching), always with a red edge.</item>
/// <item>Friendly: teal edges; pending friendly zones fill like telegraphs but calmly.</item>
/// <item>Traps: a thin dashed ring, visible but quiet.</item>
/// </list>
/// Unknown visuals fall back to the team's generic look.
/// </summary>
public static class ZoneRenderer
{
  private static readonly Color HazardGeneric = new(210, 50, 110);
  private static readonly Color Poison = new(130, 200, 60);

  public static bool IsPending(in ZoneView z) => z.TimeToTrigger > 0f && z.S.TotalDelay > 0f;

  public static float Progress(in ZoneView z) =>
    z.S.TotalDelay > 0f ? Math.Clamp(1f - z.TimeToTrigger / z.S.TotalDelay, 0f, 1f) : 1f;

  // Light the floor before the crowd pass. Red danger outlines and countdowns are drawn separately.
  internal static void Light(QuadBatch batch, in ZoneView z)
  {
    bool pending = IsPending(z);
    if (!pending && z.S.DurationLeft <= 0f && z.S.Visual != ZoneVisual.SpawnPortal) return;
    bool hostile = z.S.Team == Team.Enemies;
    float alpha = pending ? (0.13f + Progress(z) * 0.24f) : 0.54f * MathF.Min(1, z.S.DurationLeft / 0.3f);
    var pos = Pawns.ToXna(z.Pos);
    Color team = hostile ? Palette.Hostile : Palette.Friendly;
    float angle = z.S.Angle;
    if (z.S.Shape == ZoneShape.Line)
    {
      float half = z.S.Width * 0.5f;
      bool fire = z.S.Visual == ZoneVisual.FireGround;
      batch.AddRotated(pos, 0, -half, z.S.Length, half, MathF.Cos(angle), MathF.Sin(angle),
        UvRect.Light(SpellLight.Ribbon), (fire && !hostile ? Palette.Fire : team) * alpha);
      return;
    }
    if (z.S.Shape == ZoneShape.Cone)
    {
      float extent = z.S.Radius / 0.83f;
      batch.AddRotated(pos, -extent, -extent, extent, extent, MathF.Cos(angle), MathF.Sin(angle),
        UvRect.Light(SpellLight.Slash), team * alpha, z.S.HalfAngle);
      return;
    }
    if (z.S.Shape == ZoneShape.Ring)
    {
      // Only illuminate the boundary of the safe centre, never the room-sized outer disc.
      if (z.S.InnerRadius > 0 && z.S.InnerRadius < SafeCircleRadius)
        batch.Light(pos, z.S.InnerRadius / 0.83f, SpellLight.Mark, team * alpha);
      return;
    }
    if (z.S.Radius <= 0f) return;
    var (kind, color) = z.S.Visual switch
    {
      ZoneVisual.FireGround or ZoneVisual.Meteor => (SpellLight.Embers, new Color(255, 75, 12)),
      ZoneVisual.Eruption => (SpellLight.Fracture, new Color(255, 136, 34)),
      ZoneVisual.HealingGround => (SpellLight.Seal, new Color(48, 254, 157)),
      ZoneVisual.PoisonGround => (SpellLight.Embers, Poison),
      ZoneVisual.Thicket or ZoneVisual.Trap => (SpellLight.Briars, new Color(176, 236, 58)),
      ZoneVisual.SpawnPortal => (SpellLight.Vortex, Palette.Portal),
      ZoneVisual.FrostGround or ZoneVisual.FrostNova => (SpellLight.Shards, Palette.Frost),
      ZoneVisual.ObjectiveArea => (SpellLight.Seal, Palette.Gold),
      ZoneVisual.StormCloud => (SpellLight.Storm, new Color(98, 116, 255)),
      ZoneVisual.ArrowRain => (SpellLight.Mark, new Color(40, 232, 150)),
      ZoneVisual.Telegraph => (SpellLight.Mark, team),
      _ => (SpellLight.Seal, FriendlyColor(z.S.Visual))
    };
    if (z.S.Visual == ZoneVisual.SpawnPortal) alpha = 0.47f;
    else if (hostile) color = Color.Lerp(color, Palette.Hostile, 0.7f);
    if (z.S.Trap || z.S.Visual == ZoneVisual.Aura) alpha *= 0.55f;
    batch.Light(pos, z.S.Radius / 0.83f, kind, color * alpha);
  }

  /// <summary>Airborne details use screen space so height isn't foreshortened twice.</summary>
  internal static void DrawAir(QuadBatch batch, in ZoneView z, Camera camera, float time)
  {
    float scale = camera.PixelsPerUnit;
    if (z.S.Visual == ZoneVisual.Meteor && IsPending(z))
    {
      float fall = 1f - Math.Clamp(z.TimeToTrigger / 0.56f, 0f, 1f);
      if (fall == 0f) return;
      var dir = new Vector2(-0.385f, 0.923f);
      float r = MathF.Min(120f, z.S.Radius * 0.4f) * scale;
      var head = camera.WorldToScreen(z.Pos) - dir * ((1f - fall * fall) * 950f * scale);
      var color = new Color(255, 68, 11) * MathF.Min(1, fall * 4f);
      batch.AddRotated(head, -r * 4.5f, -r, r * 1.5f, r, dir.X, dir.Y, UvRect.Light(SpellLight.Comet), color);
      batch.Light(head, r * 1.6f, SpellLight.Glint, color * 0.68f);
    }
    else if (z.S.Visual == ZoneVisual.ArrowRain && !IsPending(z) && z.S.DurationLeft > 0)
    {
      int n = DetailCount(z);
      var dir = new Vector2(0.316f, 0.949f);
      var color = z.S.Team == Team.Enemies ? Palette.Hostile : new Color(66, 255, 176);
      float fade = MathF.Min(1f, z.S.DurationLeft * 4f);
      for (int i = 0; i < n; i++)
      {
        float age = time * 2.7f + Hash(i, z.S.Id);
        var spot = RandomInside(z, Vector2.Zero, i, z.S.Id * 13 + (int)age);
        var target = camera.WorldToScreen(z.Pos + new System.Numerics.Vector2(spot.X, spot.Y));
        float t = age % 1f;
        if (t < 0.8f)
        {
          var head = target - dir * ((0.8f - t) * 315f * scale);
          float w = 12f * scale;
          batch.AddRotated(head, -6f*w, -w, 2f*w, w, dir.X, dir.Y, UvRect.Light(SpellLight.Tracer),
            color * (fade * MathF.Min(0.71f, 3f*t)));
        }
        else batch.Light(target, 32f * scale, SpellLight.Glint, color * (fade * 4f * (1f - t)));
      }
    }
  }

  public static void Draw(ShapeBatch g, in ZoneView z, float px, float time)
  {
    bool hostile = z.S.Team == Team.Enemies;
    var pos = new Vector2(z.Pos.X, z.Pos.Y);

    if (z.S.Visual == ZoneVisual.SpawnPortal)
    {
      float spin = time * 2.5f;
      Fill(g, z, pos, Gfx.A(Palette.Portal, 0.25f), 1f);
      Pawns.DashedCircle(g, pos, z.S.Radius * 0.85f, Gfx.A(Palette.Portal, 0.9f), 3f * px, 8, spin);
      Outline(g, z, pos, Gfx.A(Palette.Portal, 0.9f), 2.5f * px);
      return;
    }

    // "Everything but this circle": a ring reaching past the room. Dim the deadly floor, light the safe circle.
    if (hostile && z.S.Shape == ZoneShape.Ring && z.S.Radius > SafeCircleRadius)
    {
      DrawSafeCircle(g, z, pos, px, time);
      return;
    }

    if (z.S.Trap && !IsPending(z))
    {
      var color = hostile ? Palette.Hostile : Palette.Friendly;
      Fill(g, z, pos, Gfx.A(color, 0.06f), 1f);
      Pawns.DashedCircle(g, pos, z.S.Radius, Gfx.A(color, 0.6f), 2f * px, 14, time * 0.3f);
      g.FillCircle(pos, MathF.Min(16f, z.S.Radius * 0.2f), Gfx.A(color, 0.55f));
      return;
    }

    if (IsPending(z))
    {
      float p = Progress(z);
      if (hostile)
      {
        float blinkPeriod = 0.55f - 0.42f * p;
        float blink = Gfx.Pulse(time, blinkPeriod);
        Fill(g, z, pos, Gfx.A(Palette.Telegraph, 0.14f), 1f);
        Fill(g, z, pos, Gfx.A(Palette.TelegraphCore, 0.3f + 0.15f * p), p);
        Outline(g, z, pos, Gfx.A(Palette.Telegraph, 0.75f + 0.25f * blink), (4.5f + 1.5f * p) * px);
      }
      else
      {
        // Ours: the zone's own colour fills in, under a calm dashed teal edge (never the
        // solid blinking red of a hostile warning).
        var color = FriendlyColor(z.S.Visual);
        Fill(g, z, pos, Gfx.A(color, 0.08f), 1f);
        Fill(g, z, pos, Gfx.A(color, 0.22f), p);
        DashedOutline(g, z, pos, Gfx.A(Palette.Friendly, 0.9f), 3f * px, time);
      }
      return;
    }

    if (z.S.DurationLeft <= 0f) return;
    float fade = Math.Clamp(z.S.DurationLeft / 0.3f, 0f, 1f);

    // Zones that do no harm by themselves: auras around a unit and objective areas.
    if (z.S.Visual == ZoneVisual.Aura)
    {
      var color = hostile ? new Color(200, 130, 255) : Palette.Friendly;
      Fill(g, z, pos, Gfx.A(color, 0.07f * fade), 1f);
      if (z.S.Shape == ZoneShape.Circle) Pawns.DashedCircle(g, pos, z.S.Radius, Gfx.A(color, 0.7f * fade), 2.5f * px, 18, time * 0.4f);
      else Outline(g, z, pos, Gfx.A(color, 0.6f * fade), 2f * px);
      return;
    }
    if (z.S.Visual == ZoneVisual.ObjectiveArea)
    {
      Fill(g, z, pos, Gfx.A(Palette.Gold, (0.08f + 0.04f * Gfx.Pulse(time, 1.6f)) * fade), 1f);
      if (z.S.Shape == ZoneShape.Circle) Pawns.DashedCircle(g, pos, z.S.Radius, Gfx.A(Palette.Gold, 0.85f * fade), 3f * px, 20, time * 0.25f);
      else Outline(g, z, pos, Gfx.A(Palette.Gold, 0.85f * fade), 3f * px);
      return;
    }

    switch (z.S.Visual)
    {
      case ZoneVisual.PoisonGround:
        Fill(g, z, pos, Gfx.A(Poison, (hostile ? 0.34f : 0.22f) * fade), 1f);
        Flicker(g, z, pos, Gfx.A(Gfx.Lighten(Poison, 0.4f), 0.4f * fade), time);
        break;
      case ZoneVisual.Meteor:
      case ZoneVisual.Eruption:
        Fill(g, z, pos, Gfx.A(Palette.Fire, (hostile ? 0.38f : 0.26f) * fade), 1f);
        Flicker(g, z, pos, Gfx.A(Palette.Gold, 0.4f * fade), time);
        break;
      case ZoneVisual.FrostNova:
        Fill(g, z, pos, Gfx.A(Palette.Frost, 0.3f * fade), 1f);
        break;
      case ZoneVisual.StormCloud:
        Fill(g, z, pos, Gfx.A(new Color(70, 80, 120), 0.4f * fade), 1f);
        Flicker(g, z, pos, Gfx.A(new Color(255, 236, 110), 0.5f * fade * Gfx.Pulse(time, 0.3f)), time * 2f);
        break;
      case ZoneVisual.Thicket:
        Fill(g, z, pos, Gfx.A(new Color(60, 120, 50), 0.35f * fade), 1f);
        Flicker(g, z, pos, Gfx.A(new Color(110, 170, 70), 0.45f * fade), time * 0.3f);
        break;
      case ZoneVisual.Beam:
        Fill(g, z, pos, Gfx.A(hostile ? Palette.Hostile : Palette.Friendly, 0.42f * fade), 1f);
        if (z.S.Shape == ZoneShape.Line)
        {
          var dir = new Vector2(MathF.Cos(z.S.Angle), MathF.Sin(z.S.Angle));
          g.FillLine(pos, pos + dir * z.S.Length, MathF.Max(2f * px, z.S.Width * 0.12f), Gfx.A(Color.White, 0.55f * fade));
        }
        break;
      case ZoneVisual.FireGround:
        Fill(g, z, pos, Gfx.A(Palette.Fire, (hostile ? 0.34f : 0.24f) * fade), 1f);
        Flicker(g, z, pos, Gfx.A(Palette.Gold, 0.35f * fade), time);
        break;
      case ZoneVisual.FrostGround:
        Fill(g, z, pos, Gfx.A(Palette.Frost, 0.28f * fade), 1f);
        break;
      case ZoneVisual.HealingGround:
        Fill(g, z, pos, Gfx.A(Palette.Heal, 0.2f * fade), 1f);
        Rising(g, z, pos, Gfx.A(Palette.Heal, 0.7f * fade), time, px);
        break;
      case ZoneVisual.ArrowRain:
        Fill(g, z, pos, Gfx.A(hostile ? Palette.Hostile : Palette.Friendly, 0.14f * fade), 1f);
        break;
      default:
        Fill(g, z, pos, Gfx.A(hostile ? HazardGeneric : FriendlyColor(z.S.Visual), (hostile ? 0.3f : 0.18f) * fade), 1f);
        break;
    }
    if (hostile) Outline(g, z, pos, Gfx.A(Palette.Hostile, 0.85f * fade), 3f * px);
    else DashedOutline(g, z, pos, Gfx.A(Palette.Friendly, 0.8f * fade), 2.5f * px, time);
  }

  /// <summary>Outer radius beyond which a hostile ring means "only the inner circle is safe".</summary>
  private const float SafeCircleRadius = 2500f;

  private static void DrawSafeCircle(ShapeBatch g, in ZoneView z, Vector2 pos, float px, float time)
  {
    bool pending = IsPending(z);
    if (!pending && z.S.DurationLeft <= 0f) return;
    float p = pending ? Progress(z) : 1f;
    float blink = Gfx.Pulse(time, pending ? 0.55f - 0.42f * p : 0.4f);
    Fill(g, z, pos, Gfx.A(Palette.Telegraph, pending ? 0.2f + 0.25f * p : 0.45f), 1f);
    g.FillCircle(pos, z.S.InnerRadius, Gfx.A(Palette.Friendly, 0.1f + 0.06f * blink));
    g.BorderCircle(pos, z.S.InnerRadius, Gfx.A(Color.White, 0.75f + 0.25f * blink), 7f * px);
    g.BorderCircle(pos, z.S.InnerRadius + 14f * px, Gfx.A(Palette.Telegraph, 0.8f), 4f * px);
  }

  /// <summary>Hostile pending zones once more, over the units: they must never hide.</summary>
  public static void DrawEcho(ShapeBatch g, in ZoneView z, float px, float time, bool crowd)
  {
    if (z.S.Visual == ZoneVisual.SpawnPortal) return;
    var pos = new Vector2(z.Pos.X, z.Pos.Y);
    if (z.S.Team != Team.Enemies)
    {
      // Ours stay on the floor under a crowd; only a faint edge shows where they reach.
      if (!crowd || (!IsPending(z) && z.S.DurationLeft <= 0f) || z.S.Visual == ZoneVisual.Aura) return;
      DashedOutline(g, z, pos, Gfx.A(FriendlyColor(z.S.Visual), 0.5f), 2f * px, time);
      return;
    }
    if (z.S.Shape == ZoneShape.Ring && z.S.Radius > SafeCircleRadius)
    {
      // The edge of the safe circle (closing rings): over a crowd it must stay visible.
      if (!crowd || (!IsPending(z) && z.S.DurationLeft <= 0f)) return;
      float pulse = Gfx.Pulse(time, IsPending(z) ? 0.55f - 0.42f * Progress(z) : 0.4f);
      g.BorderCircle(pos, z.S.InnerRadius, Gfx.A(Color.White, 0.55f + 0.25f * pulse), 5f * px);
      g.BorderCircle(pos, z.S.InnerRadius + 12f * px, Gfx.A(Palette.Telegraph, 0.75f), 3.5f * px);
      return;
    }
    if (!IsPending(z)) return;
    float p = Progress(z);
    float blink = Gfx.Pulse(time, 0.55f - 0.42f * p);
    Outline(g, z, pos, Gfx.A(Palette.Telegraph, (crowd ? 0.7f : 0.45f) + 0.25f * blink), (crowd ? 4f : 3f) * px);
    // The countdown edge: where the growing fill has reached (it lands when the edge meets the outline).
    if (p > 0.02f && p < 0.995f) Edge(g, z, pos, p, Gfx.A(Palette.TelegraphCore, crowd ? 0.95f : 0.7f), (crowd ? 3.5f : 2.5f) * px);
  }

  /// <summary>The front of a fill grown to <paramref name="grow"/> (see <see cref="Fill(ShapeBatch, in ZoneView, Vector2, Color, float)"/>).</summary>
  private static void Edge(ShapeBatch g, in ZoneView z, Vector2 pos, float grow, Color color, float thickness)
  {
    switch (z.S.Shape)
    {
      case ZoneShape.Circle:
        g.BorderCircle(pos, z.S.Radius * grow, color, thickness);
        break;
      case ZoneShape.Ring:
        g.BorderCircle(pos, z.S.InnerRadius + (z.S.Radius - z.S.InnerRadius) * grow, color, thickness);
        break;
      case ZoneShape.Cone:
        g.FillRing(pos, z.S.Angle - z.S.HalfAngle, z.S.Angle + z.S.HalfAngle, z.S.Radius * grow + 1f, thickness * 0.5f, color);
        break;
      case ZoneShape.Line:
      {
        var dir = new Vector2(MathF.Cos(z.S.Angle), MathF.Sin(z.S.Angle));
        var side = new Vector2(-dir.Y, dir.X) * z.S.Width * 0.5f;
        var at = pos + dir * z.S.Length * grow;
        g.FillLine(at - side, at + side, thickness * 0.5f, color);
        break;
      }
    }
  }

  public static Color FriendlyColor(ZoneVisual visual) => visual switch
  {
    ZoneVisual.FireGround => Palette.Fire,
    ZoneVisual.FrostGround => Palette.Frost,
    ZoneVisual.HealingGround => Palette.Heal,
    ZoneVisual.Eruption or ZoneVisual.Meteor => new Color(255, 170, 90),
    ZoneVisual.FrostNova => Palette.Frost,
    ZoneVisual.PoisonGround => Poison,
    _ => Palette.Friendly,
  };

  // ---- Shapes ----

  /// <summary>Fills the zone; <paramref name="grow"/> &lt; 1 fills only that much (outward, or along a line).</summary>
  public static void Fill(ShapeBatch g, in ZoneView z, Vector2 pos, Color color, float grow) =>
    Fill(g, z.S.Shape, pos, z.S.Angle, z.S.Radius, z.S.InnerRadius, z.S.Length, z.S.Width, z.S.HalfAngle, color, grow);

  public static void Fill(ShapeBatch g, ZoneShape shape, Vector2 pos, float angle, float radius, float inner, float length, float width, float halfAngle, Color color, float grow)
  {
    if (grow <= 0.001f) return;
    grow = MathF.Min(1f, grow);
    switch (shape)
    {
      case ZoneShape.Circle:
        g.FillCircle(pos, radius * grow, color);
        break;
      case ZoneShape.Ring:
      {
        float outer = inner + (radius - inner) * grow;
        float band = outer - inner;
        if (band > 0.5f) g.FillRing(pos, 0f, MathF.Tau, inner + band * 0.5f + 1f, band, color);
        break;
      }
      case ZoneShape.Cone:
      {
        float r = radius * grow;
        g.FillRing(pos, angle - halfAngle, angle + halfAngle, r * 0.5f + 1f, r, color);
        break;
      }
      case ZoneShape.Line:
      {
        float l = length * grow;
        var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var center = pos + dir * l * 0.5f;
        g.FillRectangle(center - new Vector2(l * 0.5f, width * 0.5f), new Vector2(l, width), color, 0f, angle);
        break;
      }
    }
  }

  public static void Outline(ShapeBatch g, in ZoneView z, Vector2 pos, Color color, float thickness) =>
    Outline(g, z.S.Shape, pos, z.S.Angle, z.S.Radius, z.S.InnerRadius, z.S.Length, z.S.Width, z.S.HalfAngle, color, thickness);

  public static void Outline(ShapeBatch g, ZoneShape shape, Vector2 pos, float angle, float radius, float inner, float length, float width, float halfAngle, Color color, float thickness)
  {
    switch (shape)
    {
      case ZoneShape.Circle:
        g.BorderCircle(pos, radius, color, thickness);
        break;
      case ZoneShape.Ring:
        g.BorderCircle(pos, radius, color, thickness);
        if (inner > 1f) g.BorderCircle(pos, inner, color, thickness);
        break;
      case ZoneShape.Cone:
        g.BorderRing(pos, angle - halfAngle, angle + halfAngle, radius * 0.5f + 1f, radius, color, thickness);
        break;
      case ZoneShape.Line:
      {
        var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var center = pos + dir * length * 0.5f;
        g.BorderRectangle(center - new Vector2(length * 0.5f, width * 0.5f), new Vector2(length, width), color, thickness, 0f, angle);
        break;
      }
    }
  }

  private static void DashedOutline(ShapeBatch g, in ZoneView z, Vector2 pos, Color color, float thickness, float time)
  {
    if (z.S.Shape == ZoneShape.Circle) Pawns.DashedCircle(g, pos, z.S.Radius, color, thickness, Math.Clamp((int)(z.S.Radius / 25f), 8, 40), time * 0.4f);
    else Outline(g, z, pos, color, thickness);
  }

  // ---- Animated details ----

  private static float Hash(int a, int b)
  {
    uint h = (uint)(a * 374761393 + b * 668265263);
    h = (h ^ (h >> 13)) * 1274126177u;
    return (h & 0xFFFF) / 65535f;
  }

  private static Vector2 RandomInside(in ZoneView z, Vector2 pos, int i, int seed)
  {
    float a = Hash(i, seed) * MathF.Tau;
    float d = MathF.Sqrt(Hash(i + 7, seed)) * 0.85f;
    switch (z.S.Shape)
    {
      case ZoneShape.Line:
      {
        var dir = new Vector2(MathF.Cos(z.S.Angle), MathF.Sin(z.S.Angle));
        var side = new Vector2(-dir.Y, dir.X);
        return pos + dir * z.S.Length * Hash(i + 3, seed) + side * z.S.Width * (Hash(i + 5, seed) - 0.5f) * 0.9f;
      }
      case ZoneShape.Cone:
      {
        float ang = z.S.Angle + (Hash(i + 3, seed) * 2f - 1f) * z.S.HalfAngle;
        return pos + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * z.S.Radius * d;
      }
      default:
        return pos + new Vector2(MathF.Cos(a), MathF.Sin(a)) * z.S.Radius * d;
    }
  }

  private static int DetailCount(in ZoneView z)
  {
    float area = z.S.Shape == ZoneShape.Line ? z.S.Length * z.S.Width : z.S.Radius * z.S.Radius * 3f;
    return Math.Clamp((int)(area / 9000f), 3, 24);
  }

  private static void Flicker(ShapeBatch g, in ZoneView z, Vector2 pos, Color color, float time)
  {
    int n = DetailCount(z);
    int seed = z.S.Id * 31;
    for (int i = 0; i < n; i++)
    {
      float phase = Gfx.Pulse(time + Hash(i, seed) * 2f, 0.6f + Hash(i + 1, seed) * 0.5f);
      var at = RandomInside(z, pos, i, seed);
      g.FillCircle(at, 14f + 22f * phase, Gfx.A(color, phase));
    }
  }

  private static void Rising(ShapeBatch g, in ZoneView z, Vector2 pos, Color color, float time, float px)
  {
    int n = DetailCount(z);
    int seed = z.S.Id * 17;
    for (int i = 0; i < n; i++)
    {
      float t = (time * 0.7f + Hash(i, seed)) % 1f;
      var at = RandomInside(z, pos, i, seed) - new Vector2(0f, t * 60f);
      float s = 9f;
      var c = Gfx.A(color, 1f - t);
      g.FillLine(at - new Vector2(s, 0f), at + new Vector2(s, 0f), 2.2f * px, c);
      g.FillLine(at - new Vector2(0f, s), at + new Vector2(0f, s), 2.2f * px, c);
    }
  }
}
