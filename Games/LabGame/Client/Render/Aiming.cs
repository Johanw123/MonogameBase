using System;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Client-side targeting: which unit a unit-targeted cast would pick (the same rule as the
/// host: the nearest valid unit within <see cref="SimConst.UnitTargetTolerance"/> of the aim
/// point, allies preferring the caster when the point is on it), and the aim indicator drawn
/// from the ability definition while its key is held.
/// </summary>
public static class Aiming
{
  private static readonly Color AimColor = new(90, 230, 255);
  private static readonly Color AllyColor = new(110, 235, 130);
  private static readonly Color TargetColor = new(255, 214, 90);
  private static readonly Color Invalid = new(255, 80, 70);

  /// <summary>Index in the scene of the unit a cast would target, or -1.</summary>
  public static int FindTarget(Scene scene, int casterIndex, NVector2 aim, bool hostile)
  {
    if (casterIndex < 0) return -1;
    ref readonly var caster = ref scene.Units[casterIndex];
    var team = caster.S.Team;
    float tolerance = SimConst.UnitTargetTolerance;
    if (!hostile && NVector2.Distance(caster.Pos, aim) <= tolerance + caster.S.Radius)
    {
      int other = Nearest(scene, aim, tolerance, team, hostile: false, exclude: caster.S.Id);
      if (other < 0) return casterIndex;
      ref readonly var o = ref scene.Units[other];
      return NVector2.Distance(o.Pos, aim) - o.S.Radius > NVector2.Distance(caster.Pos, aim) - caster.S.Radius ? casterIndex : other;
    }
    return Nearest(scene, aim, tolerance, team, hostile, exclude: 0);
  }

  /// <summary>How much closer a summon or objective must be than a hero to be picked by an ally-targeted cast.</summary>
  private const float AllyNonHeroPenalty = 90f;

  private static int Nearest(Scene scene, NVector2 point, float range, Team team, bool hostile, int exclude)
  {
    int best = -1;
    float bestD = float.MaxValue;
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref scene.Units[i];
      if (u.Ghost || u.S.Id == exclude || u.S.Action is UnitAction.Downed or UnitAction.Spawning) continue;
      if ((u.S.Team != team) != hostile) continue;
      float d = NVector2.Distance(u.Pos, point) - u.S.Radius;
      if (d > range) continue;
      // Allies: heroes win over summons and objectives (totems, hounds, a wardstone) unless those
      // are clearly closer to the aim. The sim accepts any living ally it is sent, so this only
      // decides which one the indicator (and the cast) picks.
      if (!hostile && u.S.Kind != UnitKind.Hero) d += AllyNonHeroPenalty;
      if (d >= bestD) continue;
      bestD = d;
      best = i;
    }
    return best;
  }

  /// <summary>A value of the ability as the build makes it (indicator sizes), or <paramref name="fallback"/>.</summary>
  public static float Value(AbilityDef def, SlotStats? slot, int index, float fallback)
  {
    if (index < 0 || index >= def.Values.Count) return fallback;
    return slot != null && index < slot.Values.Length ? slot.Values[index] : def.Values[index].Base;
  }

  // Keep the targeting outline and validity colours independent of the spell's light.
  internal static void Light(QuadBatch batch, Scene scene, in AimInfo aim, NVector2 hero)
  {
    var def = aim.Ability!;
    float range = aim.Slot?.Range ?? def.Range;
    float radius = Value(def, aim.Slot, def.AimRadiusValue, 150);
    var color = Color.Lerp(ProjectileRenderer.Emission(def), AimColor, 0.36f);
    var at = hero;
    switch (def.Targeting)
    {
      case TargetingType.UnitAlly:
      case TargetingType.UnitEnemy:
        if (aim.TargetIndex < 0) return;
        ref readonly var target = ref scene.Units[aim.TargetIndex];
        if (NVector2.Distance(hero, target.Pos) - target.S.Radius > range + 60) return;
        at = target.Pos;
        radius = target.S.Radius + 24;
        break;
      case TargetingType.Ground:
        at += MathX.ClampLength(aim.Point - hero, range);
        break;
      case TargetingType.Direction:
        if (def.Aim != AimShape.Line) return;
        float width = Value(def, aim.Slot, def.AimWidthValue, 60) * 0.5f;
        var dir = MathX.SafeNormalize(aim.Point - hero, NVector2.UnitX);
        batch.AddRotated(Pawns.ToXna(hero), 0, -width, Value(def, aim.Slot, def.AimRadiusValue, range),
          width, dir.X, dir.Y, UvRect.Light(SpellLight.Ribbon), color * 0.4f);
        return;
    }
    batch.Light(Pawns.ToXna(at), radius / 0.83f, SpellLight.Mark, color * 0.42f);
  }

  /// <summary>
  /// The indicator for an ability being aimed (ground batch, drawn over the units).
  /// <paramref name="targetIndex"/> is the unit a unit-targeted cast would pick (-1 none).
  /// </summary>
  public static void DrawIndicator(ShapeBatch g, Scene scene, AbilityDef def, SlotStats? slot, NVector2 hero, NVector2 aim, int targetIndex, float px, float time)
  {
    float range = slot?.Range ?? def.Range;
    float radius = Value(def, slot, def.AimRadiusValue, def.Targeting is TargetingType.Ground or TargetingType.Self ? 150f : range);
    var color = def.Targeting == TargetingType.UnitAlly ? AllyColor : AimColor;
    var h = new Vector2(hero.X, hero.Y);
    var toAim = aim - hero;
    float angle = toAim.LengthSquared() > 1f ? MathF.Atan2(toAim.Y, toAim.X) : 0f;
    var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));

    if (def.Targeting is TargetingType.Ground or TargetingType.UnitEnemy or TargetingType.UnitAlly)
      Pawns.DashedCircle(g, h, range, Gfx.A(color, 0.55f), 2f * px, Math.Clamp((int)(range / 30f), 12, 48), time * 0.25f);

    switch (def.Targeting)
    {
      case TargetingType.Self:
        if (def.Aim == AimShape.Cone) DrawCone(g, h, angle, radius, def.AimHalfAngleDeg * MathX.Deg2Rad, color, px);
        else
        {
          g.FillCircle(h, radius, Gfx.A(color, 0.14f));
          g.BorderCircle(h, radius, Gfx.A(color, 0.9f), 3f * px);
        }
        break;
      case TargetingType.Ground:
      {
        var at = hero + MathX.ClampLength(aim - hero, range);
        var c = new Vector2(at.X, at.Y);
        g.FillLine(h, c, 1.5f * px, Gfx.A(color, 0.5f));
        g.FillCircle(c, radius, Gfx.A(color, 0.16f));
        g.BorderCircle(c, radius, Gfx.A(color, 0.95f), 3.5f * px);
        g.FillCircle(c, 8f, Gfx.A(color, 0.9f));
        break;
      }
      case TargetingType.UnitEnemy:
      case TargetingType.UnitAlly:
      {
        if (targetIndex < 0)
        {
          var c = new Vector2(aim.X, aim.Y);
          g.FillLine(c - new Vector2(26f, 26f), c + new Vector2(26f, 26f), 2.5f * px, Gfx.A(Invalid, 0.9f));
          g.FillLine(c - new Vector2(26f, -26f), c + new Vector2(26f, -26f), 2.5f * px, Gfx.A(Invalid, 0.9f));
          g.BorderCircle(c, SimConst.UnitTargetTolerance, Gfx.A(Invalid, 0.35f), 1.5f * px);
          break;
        }
        ref readonly var target = ref scene.Units[targetIndex];
        bool inRange = targetIndex == scene.LocalHeroIndex || NVector2.Distance(hero, target.Pos) - target.S.Radius <= range + 60f;
        var ring = inRange ? (def.Targeting == TargetingType.UnitAlly ? AllyColor : TargetColor) : Invalid;
        var t = new Vector2(target.Pos.X, target.Pos.Y);
        g.FillLine(h, t, 1.5f * px, Gfx.A(ring, 0.5f));
        float r = target.S.Radius + 18f + 4f * Gfx.Pulse(time, 0.6f);
        g.BorderCircle(t, r, Gfx.A(ring, 1f), 4f * px);
        g.FillCircle(t, r, Gfx.A(ring, 0.15f));
        if (def.Aim == AimShape.Circle && def.AimRadiusValue >= 0) g.BorderCircle(t, radius, Gfx.A(color, 0.6f), 2f * px);
        break;
      }
      default:
      {
        switch (def.Aim)
        {
          case AimShape.Cone:
            DrawCone(g, h, angle, radius, def.AimHalfAngleDeg * MathX.Deg2Rad, color, px);
            break;
          case AimShape.Circle:
          {
            var c = h + dir * MathF.Min(range, toAim.Length());
            g.FillCircle(c, radius, Gfx.A(color, 0.14f));
            g.BorderCircle(c, radius, Gfx.A(color, 0.9f), 3f * px);
            break;
          }
          default:
          {
            float length = Value(def, slot, def.AimRadiusValue, range);
            float width = Value(def, slot, def.AimWidthValue, 60f);
            var center = h + dir * length * 0.5f;
            g.FillRectangle(center - new Vector2(length * 0.5f, width * 0.5f), new Vector2(length, width), Gfx.A(color, 0.16f), 0f, angle);
            g.BorderRectangle(center - new Vector2(length * 0.5f, width * 0.5f), new Vector2(length, width), Gfx.A(color, 0.9f), 2.5f * px, 0f, angle);
            var tip = h + dir * length;
            var side = new Vector2(-dir.Y, dir.X);
            float head = MathF.Max(40f, width * 0.9f);
            g.FillTriangle(tip + dir * head * 0.6f, tip + side * head * 0.6f, tip - side * head * 0.6f, Gfx.A(color, 0.8f));
            break;
          }
        }
        break;
      }
    }
  }

  private static void DrawCone(ShapeBatch g, Vector2 at, float angle, float radius, float half, Color color, float px)
  {
    g.FillRing(at, angle - half, angle + half, radius * 0.5f + 1f, radius, Gfx.A(color, 0.16f));
    g.BorderRing(at, angle - half, angle + half, radius * 0.5f + 1f, radius, Gfx.A(color, 0.9f), 3f * px);
  }
}
