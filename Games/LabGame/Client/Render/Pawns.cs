using System;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Directional miniature sprites with separate combat and status cues.
/// Ground marks go through the ground batch (world units), bodies through the screen batch.
/// </summary>
public static class Pawns
{
  private static readonly Color Outline = new(14, 16, 22);
  private static readonly Color StunStar = new(255, 236, 90);
  private static readonly Color BurnColor = new(255, 130, 30);
  private static readonly Color ShockColor = new(255, 240, 120);
  private static readonly Color RootColor = new(150, 105, 55);
  private static readonly Color SlowColor = new(120, 150, 220);
  private static readonly Color InvulnColor = new(255, 220, 120);
  private static readonly Color FortifyColor = new(170, 190, 220);
  private static readonly Color MarkColor = new(255, 70, 60);
  private static readonly Color SpawnColor = new(170, 110, 255);

  /// <summary>Width of the body in world units.</summary>
  public static float BodyWidth(in UnitState s) => BodyWidth(s.Radius, s.Kind);

  public static float BodyWidth(float radius, UnitKind kind) => kind == UnitKind.Hero ? radius * 1.45f : radius * 2.05f;

  /// <summary>Screen pixels from the ground point to the top of the unit (for bars and labels).</summary>
  public static float TopOffset(in UnitView u, Camera camera)
  {
    if (u.S.Action == UnitAction.Downed) return camera.ScreenLength(u.S.Radius * 0.8f);
    return camera.ScreenLength(SpriteSize(u) * (u.Look.Hero != null ? 0.78f : 0.73f));
  }

  private static float SpriteSize(in UnitView u) => u.S.Radius * (u.Look.Hero != null ? 5.2f :
    u.S.Rank is UnitRank.Captain or UnitRank.Boss ? 3.95f : 3.17f);

  // ---- Ground marks (ground batch, world units) ----

  public static void DrawGround(ShapeBatch g, in UnitView u, float px, bool local, float time)
  {
    var pos = ToXna(u.Pos);
    float r = u.S.Radius;
    float a = u.Alpha;
    float spawn = SpawnProgress(u);
    g.FillCircle(pos + new Vector2(r * 0.18f), r, Gfx.A(Color.Black, 0.62f * a * (0.3f + 0.7f * spawn)), aaSize: 0.5f * r / px);

    if (IsSubmerged(u))
    {
      // Ripples where it went under.
      for (int k = 0; k < 2; k++)
      {
        float phase = (time * 0.8f + k * 0.5f) % 1f;
        g.BorderCircle(pos, r * (0.6f + 0.9f * phase), Gfx.A(new Color(170, 180, 200), 0.5f * (1f - phase) * a), 2.5f * px);
      }
    }
    else if (u.S.Action == UnitAction.Spawning)
    {
      float ring = r * (2.2f - 1.2f * spawn);
      g.BorderCircle(pos, ring, Gfx.A(SpawnColor, 0.9f * a), 3f * px);
      g.FillCircle(pos, ring, Gfx.A(SpawnColor, 0.18f * a));
    }
    if (u.S.Action == UnitAction.Downed) return;

    bool hostile = u.S.Team == Team.Enemies;
    if (u.S.Kind == UnitKind.Hero)
    {
      var player = Palette.Player(u.S.OwnerPlayer);
      g.BorderCircle(pos, r + 10f, Gfx.A(player, (local ? 1f : 0.8f) * a), (local ? 4f : 2.5f) * px);
      if (local) g.FillCircle(pos, r + 10f, Gfx.A(player, 0.12f * a));
    }
    else if (IsObjective(u))
    {
      // Something to protect (no owner): a gold double ring.
      g.BorderCircle(pos, r + 12f, Gfx.A(Palette.Gold, 0.9f * a), 3.5f * px);
      g.BorderCircle(pos, r + 22f, Gfx.A(Palette.Gold, (0.35f + 0.25f * Gfx.Pulse(time, 1.4f)) * a), 2f * px);
    }
    else if (!hostile)
    {
      // Summons: a disc and a turning dashed ring in the owner's colour (heroes get a solid ring).
      var owner = Palette.Player(u.S.OwnerPlayer);
      g.FillCircle(pos, r + 8f, Gfx.A(owner, 0.22f * a));
      DashedCircle(g, pos, r + 8f, Gfx.A(owner, 0.95f * a), 3.5f * px, 10, time * 0.8f);
    }
    else
    {
      g.BorderCircle(pos, r + 6f, Gfx.A(Palette.Hostile, 0.55f * a), 1.6f * px);
    }

    // A frontal guard: the covered arc in front of the unit (gone while it is staggered).
    if (u.Look.Enemy is { GuardHalfAngleDeg: > 0f } guarded && !u.S.Has(StatusFlags.Stun) && u.S.Action != UnitAction.Spawning)
    {
      float half = guarded.GuardHalfAngleDeg * MathF.PI / 180f;
      // A thick pale band with a dark edge, so it reads on any floor.
      g.FillRing(pos, u.Facing - half - 0.04f, u.Facing + half + 0.04f, r + 14f, 18f, Gfx.A(Color.Black, 0.45f * a));
      g.FillRing(pos, u.Facing - half, u.Facing + half, r + 14f, 13f, Gfx.A(GuardColor, 0.95f * a));
    }

    if ((u.S.Affixes != EliteAffix.None || u.S.Has(StatusFlags.Elite)) && hostile)
    {
      float pulse = 0.6f + 0.4f * Gfx.Pulse(time, 1.2f);
      g.BorderCircle(pos, r + 14f, Gfx.A(Palette.Elite, 0.9f * pulse * a), 3f * px);
    }
    if (u.S.Rank == UnitRank.Boss)
    {
      float pulse = Gfx.Pulse(time, 1.6f);
      g.BorderCircle(pos, r * (1.25f + 0.1f * pulse), Gfx.A(Palette.Boss, 0.8f * a), 4f * px);
    }
    if (u.S.Has(StatusFlags.Enraged))
      g.FillCircle(pos, r * (1.4f + 0.15f * Gfx.Pulse(time, 0.5f)), Gfx.A(Palette.Hostile, 0.22f * a));
    if (u.S.Has(StatusFlags.Root))
    {
      g.BorderCircle(pos, r + 4f, Gfx.A(RootColor, a), 7f * px);
      for (int i = 0; i < 6; i++)
      {
        float ang = i * MathF.Tau / 6f + 0.3f;
        var dir = new Vector2(MathF.Cos(ang), MathF.Sin(ang));
        g.FillLine(pos + dir * (r - 4f), pos + dir * (r + 16f), 3f * px, Gfx.A(RootColor, a));
      }
    }
    else if (u.S.Has(StatusFlags.Slow) || u.S.Has(StatusFlags.Chill))
    {
      g.BorderCircle(pos, r + 3f, Gfx.A(u.S.Has(StatusFlags.Chill) ? Palette.Frost : SlowColor, 0.85f * a), 4f * px);
    }
    if (u.S.Has(StatusFlags.Taunt))
      g.BorderCircle(pos, r + 20f, Gfx.A(Palette.Hostile, (0.5f + 0.5f * Gfx.Pulse(time, 0.6f)) * a), 2.5f * px);

    // Facing wedge on the ground.
    var facing = new Vector2(MathF.Cos(u.Facing), MathF.Sin(u.Facing));
    var side = new Vector2(-facing.Y, facing.X);
    float size = u.S.Kind == UnitKind.Hero ? 1f : 0.7f + 0.3f * MathF.Min(2f, r / 40f);
    var color = u.S.Kind == UnitKind.Hero ? Palette.Player(u.S.OwnerPlayer) : hostile ? Palette.Hostile : Palette.Friendly;
    var tip = pos + facing * (r + 30f * size);
    var left = pos + facing * (r + 6f) + side * 13f * size;
    var right = pos + facing * (r + 6f) - side * 13f * size;
    g.FillTriangle(tip, left, right, Gfx.A(color, 0.85f * a));
  }

  public static void DashedCircle(ShapeBatch g, Vector2 center, float radius, Color color, float thickness, int dashes, float phase)
  {
    float step = MathF.Tau / dashes;
    for (int i = 0; i < dashes; i++)
    {
      float a0 = phase + i * step;
      float a1 = a0 + step * 0.55f;
      g.FillLine(center + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * radius, center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * radius, thickness * 0.5f, color);
    }
  }

  // ---- Bodies (screen batch) ----

  public static void DrawBody(ShapeBatch s, Camera camera, in UnitView u, float time)
  {
    if (u.S.Action == UnitAction.Downed)
    {
      DrawDowned(s, camera, u);
      return;
    }
    float alpha = u.Alpha * (0.25f + 0.75f * SpawnProgress(u));
    // Burrowed or submerged (back in the spawning state long after arriving): a faint shape sunk into the floor.
    if (IsSubmerged(u)) alpha = u.Alpha * 0.3f;
    if (u.S.Kind == UnitKind.Summon && u.S.Team == Team.Players) alpha *= 0.8f;

    // Dash afterimages.
    if (u.S.Action == UnitAction.Dashing && NVector2.DistanceSquared(u.PrevPos, u.Pos) > 25f)
    {
      for (int i = 1; i <= 2; i++)
      {
        var ghost = u;
        ghost.Pos = NVector2.Lerp(u.Pos, u.PrevPos, i * 0.4f);
        DrawShape(s, camera, ghost, time, alpha * (0.35f - i * 0.1f), afterimage: true);
      }
    }
    if (u.S.Has(StatusFlags.Haste) && u.S.Action == UnitAction.Moving) DrawSpeedLines(s, camera, u, alpha);
    DrawShape(s, camera, u, time, alpha, afterimage: false);
    DrawStatuses(s, camera, u, time, alpha);
  }

  private static void DrawShape(ShapeBatch s, Camera camera, in UnitView u, float time, float alpha, bool afterimage)
  {
    var ground = camera.WorldToScreen(u.Pos);
    float size = camera.ScreenLength(SpriteSize(u));
    bool walking = u.S.Action == UnitAction.Moving;
    bool casting = u.S.Action is UnitAction.Casting or UnitAction.WindUp;
    bool recovery = u.Recoil.LengthSquared() > 2.25f;
    if (recovery)
    {
      ground = camera.WorldToScreen(u.Pos + u.Recoil);
      size *= 1f + 0.006f * u.Recoil.Length();
    }
    int dir = SpriteAtlas.FacingBucket(u.Facing);
    float phase = time * 14f + u.S.Id;
    int pose = casting || recovery || u.S.Action == UnitAction.Dashing ? 5 : walking ? 1 + ((int)(time * 13f) & 3) : 0;
    if (u.Look.Hero == null && walking) ground.Y -= size * 0.05f * MathF.Abs(MathF.Sin(phase));
    if (walking && u.Look.Hero != null)
      ground.Y -= size * 0.027f * MathF.Abs(MathF.Sin(time * 20.42f));
    if (casting)
    {
      float pull = u.S.ActionProgress * size * (u.Look.Hero != null ? -0.05f : 0.06f);
      ground += new Vector2(MathF.Cos(u.Facing), MathF.Sin(u.Facing) * camera.GroundSquash) * pull;
    }
    var tint = Color.White;
    if (u.S.Has(StatusFlags.Chill)) tint = new Color(120, 195, 255);
    else if (u.S.Has(StatusFlags.Slow)) tint = new Color(195, 205, 255);
    if (u.S.Has(StatusFlags.Burn) || u.S.Has(StatusFlags.Enraged)) tint = new Color(255, 156, 112);
    if (u.S.Has(StatusFlags.Stun)) tint = Gfx.Darken(tint, 0.3f);
    if (afterimage) tint = Palette.Friendly;
    if (u.S.Has(StatusFlags.Empower) || u.S.Shield > 0f || u.S.Has(StatusFlags.Shielded))
    {
      Color aura = u.S.Has(StatusFlags.Empower) ? Palette.Gold : Palette.Shield;
      float radius = size * 0.39f;
      s.BorderCircle(ground - Vector2.UnitY * radius * 0.84f, radius, Gfx.A(aura, alpha * 0.7f), 1.8f);
    }
    Art.Figure(s, u.Look, dir, pose, ground, size, Gfx.A(tint, alpha));
    float flash = MathF.Max(u.Flash * (u.S.Rank == UnitRank.Boss ? 0.48f : 0.85f),
      casting && u.S.Team == Team.Enemies ? 0.36f * u.S.ActionProgress : 0f);
    if (flash > 0.02f) Art.Figure(s, u.Look, dir, pose, ground, size, Art.Flash(flash * alpha));
  }

  public static void BakeFigure(ShapeBatch s, UnitLook look, float radius, float facing, Vector2 ground, float scale, float squash, bool silhouette)
  {
    float r = radius * scale;
    if (!silhouette) s.FillEllipse(ground, r, r * squash, Gfx.A(Color.Black, 0.52f));
    Art.Figure(s, look, SpriteAtlas.FacingBucket(facing), 0, ground, 3.08f * r, silhouette ? Art.Flash(1f) : Color.White);
  }

  private static void DrawDowned(ShapeBatch s, Camera camera, in UnitView u)
  {
    var ground = camera.WorldToScreen(u.Pos);
    float r = camera.ScreenLength(u.S.Radius);
    s.FillEllipse(ground, r, r * 0.6f, Gfx.A(Outline, u.Alpha));
    s.FillRectangle(ground - new Vector2(r * 0.55f, r * 0.2f), new Vector2(r * 1.1f, r * 0.4f), Gfx.A(Palette.Hostile, u.Alpha));
    s.FillRectangle(ground - new Vector2(r * 0.2f, r * 0.55f), new Vector2(r * 0.4f, r * 1.1f), Gfx.A(Palette.Hostile, u.Alpha));
  }

  private static void DrawSpeedLines(ShapeBatch s, Camera camera, in UnitView u, float alpha)
  {
    var ground = camera.WorldToScreen(u.Pos);
    float width = camera.ScreenLength(BodyWidth(u.S));
    var back = new Vector2(-MathF.Cos(u.Facing), -MathF.Sin(u.Facing) * camera.GroundSquash);
    for (int i = 0; i < 3; i++)
    {
      var from = ground + new Vector2(0f, -width * (0.4f + i * 0.35f)) + back * width * 0.6f;
      s.FillLine(from, from + back * width * 0.8f, 1.2f, Gfx.A(Color.White, 0.45f * alpha));
    }
  }

  private static void DrawStatuses(ShapeBatch s, Camera camera, in UnitView u, float time, float alpha)
  {
    var ground = camera.WorldToScreen(u.Pos);
    float top = TopOffset(u, camera);
    float width = camera.ScreenLength(BodyWidth(u.S));
    var head = new Vector2(ground.X, ground.Y - top);

    if (u.S.Has(StatusFlags.Stun) || u.S.Action == UnitAction.Stunned)
    {
      for (int i = 0; i < 3; i++)
      {
        float a = time * 5f + i * MathF.Tau / 3f;
        var at = head + new Vector2(MathF.Cos(a) * width * 0.5f, MathF.Sin(a) * width * 0.16f - width * 0.15f);
        float r = MathF.Max(2.5f, width * 0.11f);
        s.DrawRectangle(at - new Vector2(r), new Vector2(r * 2f), Gfx.A(StunStar, alpha), Gfx.A(Outline, alpha), 1f, 0f, MathF.PI * 0.25f);
      }
    }
    if (u.S.Has(StatusFlags.Burn))
    {
      for (int i = 0; i < 2; i++)
      {
        float flicker = 0.7f + 0.3f * Gfx.Pulse(time + i * 0.17f, 0.25f);
        var at = new Vector2(ground.X + (i == 0 ? -0.28f : 0.3f) * width, ground.Y - top * (0.35f + i * 0.2f));
        float h = width * 0.38f * flicker;
        s.FillTriangle(at + new Vector2(-h * 0.35f, 0f), at + new Vector2(h * 0.35f, 0f), at + new Vector2(0f, -h), Gfx.A(BurnColor, 0.95f * alpha));
        s.FillTriangle(at + new Vector2(-h * 0.18f, 0f), at + new Vector2(h * 0.18f, 0f), at + new Vector2(0f, -h * 0.6f), Gfx.A(Palette.Gold, alpha));
      }
    }
    if (u.S.Has(StatusFlags.Shock))
    {
      int seed = (int)(time * 12f) + u.S.Id;
      for (int i = 0; i < 2; i++)
      {
        float side = i == 0 ? -1f : 1f;
        var a = new Vector2(ground.X + side * width * 0.55f, ground.Y - top * 0.8f);
        var b = a + new Vector2(side * width * 0.18f, top * 0.18f + ((seed + i) % 3) * 2f);
        var c = b + new Vector2(-side * width * 0.16f, top * 0.16f);
        var d = c + new Vector2(side * width * 0.2f, top * 0.2f);
        var color = Gfx.A(ShockColor, alpha);
        s.FillLine(a, b, 1.3f, color);
        s.FillLine(b, c, 1.3f, color);
        s.FillLine(c, d, 1.3f, color);
      }
    }
    if (u.S.Has(StatusFlags.Chill))
    {
      for (int i = 0; i < 3; i++)
      {
        float a = i * 2.1f + time * 0.6f;
        var at = new Vector2(ground.X + MathF.Cos(a) * width * 0.55f, ground.Y - top * (0.3f + 0.2f * i));
        float r = MathF.Max(1.8f, width * 0.07f);
        s.FillRectangle(at - new Vector2(r), new Vector2(r * 2f), Gfx.A(Color.White, 0.9f * alpha), 0f, MathF.PI * 0.25f);
      }
    }
    if (u.S.Has(StatusFlags.Invulnerable))
    {
      var center = new Vector2(ground.X, ground.Y - top * 0.5f);
      float r = MathF.Max(width * 0.85f, top * 0.62f);
      s.DrawCircle(center, r, Gfx.A(InvulnColor, 0.16f * alpha), Gfx.A(InvulnColor, 0.7f * alpha), 2f);
    }
    if (u.S.Has(StatusFlags.Fortify))
    {
      var at = new Vector2(ground.X + width * 0.75f, ground.Y - top * 0.55f);
      float w = MathF.Max(6f, width * 0.34f);
      s.DrawRectangle(at - new Vector2(w * 0.5f, w * 0.6f), new Vector2(w, w * 1.2f), Gfx.A(FortifyColor, 0.9f * alpha), Gfx.A(Outline, alpha), 1.2f, w * 0.35f);
    }
    if (u.S.Has(StatusFlags.Marked))
    {
      var at = head - new Vector2(0f, width * 0.35f);
      float r = MathF.Max(5f, width * 0.22f);
      var color = Gfx.A(MarkColor, alpha);
      s.BorderCircle(at, r, color, 1.6f);
      s.FillLine(at - new Vector2(r * 1.4f, 0f), at + new Vector2(r * 1.4f, 0f), 0.8f, color);
      s.FillLine(at - new Vector2(0f, r * 1.4f), at + new Vector2(0f, r * 1.4f), 0.8f, color);
    }

    // Enemy wind-up: a filling clock over the head says "something is coming".
    if (u.S.Team == Team.Enemies && u.S.Action is UnitAction.WindUp or UnitAction.Casting && u.S.ActionAbilityId >= 0)
    {
      var at = head - new Vector2(0f, width * 0.45f + 6f);
      float r = MathF.Max(6f, MathF.Min(14f, width * 0.28f));
      s.FillCircle(at, r + 2f, Gfx.A(Outline, 0.85f * alpha));
      float p = u.S.Action == UnitAction.Casting ? 1f : Math.Clamp(u.S.ActionProgress, 0f, 1f);
      float r1 = r * 0.5f + 1f;
      if (p >= 0.999f) s.FillCircle(at, r, Gfx.A(Palette.Telegraph, alpha));
      else if (p > 0.01f) s.FillRing(at, -MathF.PI * 0.5f, -MathF.PI * 0.5f + MathF.Tau * p, r1, r, Gfx.A(Palette.Telegraph, alpha));
      s.FillRectangle(at - new Vector2(1.2f, r * 0.62f), new Vector2(2.4f, r * 0.8f), Gfx.A(Color.White, alpha));
      s.FillCircle(at + new Vector2(0f, r * 0.45f), 1.4f, Gfx.A(Color.White, alpha));
    }
  }

  private static readonly Color GuardColor = new(200, 214, 232);

  /// <summary>A unit on the players' side that nobody owns: an objective to protect (not a hero, not a summon).</summary>
  public static bool IsObjective(in UnitView u) => u.S.Team == Team.Players && u.S.Kind != UnitKind.Hero && u.S.OwnerPlayer < 0;

  /// <summary>Back in the spawning state well after it arrived: submerged or burrowed, cannot be hit.</summary>
  public static bool IsSubmerged(in UnitView u) => u.S.Action == UnitAction.Spawning && u.Age > u.Look.SpawnSeconds + 0.3f;

  private static float SpawnProgress(in UnitView u) =>
    u.S.Action == UnitAction.Spawning ? Math.Clamp(u.Age / u.Look.SpawnSeconds, 0f, 1f) : 1f;

  public static Vector2 ToXna(NVector2 v) => new(v.X, v.Y);
}
