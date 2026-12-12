using System;
using Apos.Shapes;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// Projectiles fly at a fixed height over a small ground shadow. The visual picks the shape;
/// the ability's colour hint fills it; hostile ones always carry a red halo so they read as
/// danger whatever their colour. Unknown visuals draw as a ball. These shapes are baked into
/// <see cref="SpriteAtlas"/> once per look and drawn as rotated sprites by <see cref="WorldRenderer"/>.
/// </summary>
public static class ProjectileRenderer
{
  public const float FlightHeight = 50f;
  private static readonly Color Dark = new(16, 16, 20);

  // The icon colours include several dark pigments. Emission needs a brighter palette.
  internal static Color Emission(AbilityDef ability) => ability.Key switch
  {
    "mage.cinderbolt" or "mage.tide" or "mage.skyfall" => new Color(255, 74, 12),
    "mage.arclash" => new Color(65, 138, 255),
    "mage.flicker" => new Color(165, 72, 255),
    "mage.rimenova" => new Color(74, 198, 255),
    "marksman.lance" => new Color(46, 255, 165),
    "marksman.roll" => new Color(54, 236, 199),
    "marksman.quickdraw" => new Color(135, 255, 192),
    "marksman.hailfall" or "marksman.volley" => new Color(39, 242, 154),
    "marksman.snare" or "support.hex" => new Color(168, 237, 58),
    "vanguard.sweep" or "vanguard.spear" => new Color(98, 188, 255),
    "vanguard.rush" => new Color(51, 135, 255),
    "vanguard.rift" or "vanguard.stomp" => new Color(255, 143, 42),
    "vanguard.bellow" => new Color(255, 189, 47),
    "support.spiritbolt" or "support.verdant" => new Color(45, 255, 164),
    "support.ward" => new Color(68, 229, 255),
    "support.pack" or "support.duskhound.bite" => new Color(80, 153, 255),
    "support.totem" or "support.totem.bolt" => new Color(255, 196, 74),
    _ => Gfx.Opaque(Gfx.Rgba(ability.Color))
  };

  public static Color ColorOf(in ProjectileState p)
  {
    var ability = Content.Abilities.Get(p.AbilityId);
    var hint = ability != null ? Emission(ability) : Color.White;
    if (ability != null && hint.R > 235 && hint.G > 235 && hint.B > 235) hint = Palette.Damage(ability.DamageType);
    return p.Visual switch
    {
      ProjectileVisual.Fireball => Gfx.Lerp(hint, Palette.Fire, 0.17f),
      ProjectileVisual.Spit => Gfx.Lerp(hint, new Color(150, 220, 70), 0.5f),
      ProjectileVisual.Orb => Gfx.Lerp(hint, new Color(190, 120, 255), 0.5f),
      ProjectileVisual.FlameWave => Gfx.Lerp(hint, Palette.Fire, 0.17f),
      ProjectileVisual.Lightning => Gfx.Lerp(hint, new Color(90, 165, 255), 0.3f),
      ProjectileVisual.IceShard => Gfx.Lerp(hint, Palette.Frost, 0.6f),
      ProjectileVisual.Spirit => hint,
      _ => hint,
    };
  }

  /// <summary>Screen direction of a projectile's flight (unit length).</summary>
  public static Vector2 ScreenDirection(in ProjectileState p, float squash)
  {
    var dir = new Vector2(MathF.Cos(p.Angle), MathF.Sin(p.Angle) * squash);
    if (dir.LengthSquared() < 1e-6f) return Vector2.UnitX;
    dir.Normalize();
    return dir;
  }

  /// <summary>
  /// The projectile's look with its head at <paramref name="at"/>, flying along
  /// <paramref name="dir"/>, <paramref name="px"/> pixels per world unit (also bakes the
  /// atlas sprites, pointing along +X).
  /// </summary>
  public static void DrawShape(ShapeBatch s, Vector2 at, Vector2 dir, float px, in ProjectileState state, Color baseColor, float alpha, float time)
  {
    var p = new ProjectileView { S = state, Alpha = alpha };
    var side = new Vector2(-dir.Y, dir.X);
    bool hostile = p.S.Team == Team.Enemies;
    var color = Gfx.A(baseColor, p.Alpha);
    float r = MathF.Max(4f, p.S.Radius * px);

    if (hostile && p.S.Visual != ProjectileVisual.FlameWave) s.FillCircle(at, MathF.Min(r, 30f) * 2.1f, Gfx.A(Palette.Hostile, 0.3f * p.Alpha));

    switch (p.S.Visual)
    {
      case ProjectileVisual.Arrow:
      case ProjectileVisual.HeavyArrow:
      {
        bool heavy = p.S.Visual == ProjectileVisual.HeavyArrow;
        float length = (heavy ? 78f : 56f) * px;
        float width = heavy ? MathF.Max(2.2f, 3.2f * px) : MathF.Max(1.4f, 2f * px);
        var tail = at - dir * length;
        if (heavy) s.FillLine(tail, at, width * 2.6f, Gfx.A(color, 0.3f * p.Alpha));
        s.FillLine(tail, at, width, color);
        float head = MathF.Max(4f, (heavy ? 14f : 10f) * px);
        s.FillTriangle(at + dir * head, at - dir * head * 0.3f + side * head * 0.55f, at - dir * head * 0.3f - side * head * 0.55f, color);
        s.FillLine(tail, tail + dir * head * 0.8f + side * head * 0.5f, width * 0.6f, Gfx.A(Color.White, 0.8f * p.Alpha));
        s.FillLine(tail, tail + dir * head * 0.8f - side * head * 0.5f, width * 0.6f, Gfx.A(Color.White, 0.8f * p.Alpha));
        break;
      }
      case ProjectileVisual.Spear:
      {
        float length = 110f * px;
        var tail = at - dir * length;
        s.FillLine(tail, at, MathF.Max(2f, 3f * px), Gfx.A(new Color(170, 120, 70), p.Alpha));
        float head = MathF.Max(6f, 20f * px);
        s.DrawTriangle(at + dir * head, at - dir * head * 0.2f + side * head * 0.45f, at - dir * head * 0.2f - side * head * 0.45f, color, Gfx.A(Dark, p.Alpha), 1.2f);
        break;
      }
      case ProjectileVisual.Bolt:
      case ProjectileVisual.Lightning:
      {
        float length = 46f * px;
        s.FillLine(at - dir * length, at, r * 0.9f, Gfx.A(color, 0.35f * p.Alpha));
        s.FillLine(at - dir * length, at, r * 0.35f, Gfx.A(Color.White, p.Alpha));
        break;
      }
      case ProjectileVisual.Shard:
      case ProjectileVisual.IceShard:
      {
        float w = r * 1.4f;
        s.DrawRectangle(at - new Vector2(w * 0.5f), new Vector2(w), color, Gfx.A(Dark, p.Alpha), 1.2f, 0f, MathF.Atan2(dir.Y, dir.X) + MathF.PI * 0.25f);
        break;
      }
      case ProjectileVisual.FlameWave:
      {
        // A wall of fire as wide as the projectile (its radius is the half-width), across its path.
        float half = MathF.Max(p.S.Radius * px, 10f);
        float thick = MathF.Max(6f, 26f * px);
        s.FillLine(at - side * half - dir * thick, at + side * half - dir * thick, thick * 1.1f, Gfx.A(color, 0.3f * p.Alpha));
        s.FillLine(at - side * half, at + side * half, thick, color);
        s.FillLine(at - side * half * 0.8f + dir * thick * 0.25f, at + side * half * 0.8f + dir * thick * 0.25f, thick * 0.35f, Gfx.A(new Color(255, 230, 150), 0.85f * p.Alpha));
        break;
      }
      default:
      {
        // Spit, fireball, orb, spirit and anything new: a ball with a short trail.
        for (int i = 2; i >= 1; i--)
          s.FillCircle(at - dir * r * 1.3f * i, r * (1f - 0.28f * i), Gfx.A(color, (0.5f - 0.15f * i) * p.Alpha));
        s.DrawCircle(at, r, color, Gfx.A(Dark, 0.8f * p.Alpha), 1.2f);
        float pulse = Gfx.Pulse(time * 3f, 1f);
        s.FillCircle(at - new Vector2(r * 0.25f, r * 0.25f), r * (0.35f + 0.1f * pulse), Gfx.A(Color.White, 0.75f * p.Alpha));
        break;
      }
    }
  }
}
