using System;
using System.Collections.Generic;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>What the local player is aiming this frame.</summary>
public readonly record struct AimInfo(AbilityDef? Ability, SlotStats? Slot, NVector2 Point, int TargetIndex, bool Reticle);

/// <summary>
/// Draws the world. Passes, back to front:
/// <list type="number">
/// <item>The ground: floor, zones, unit ground marks, projectile shadows.</item>
/// <item>Upright things sorted by depth: walls, obstacles, portals, units and projectiles.
/// Horde enemies (<see cref="UnitRank.Fodder"/>) and projectiles use sprites from
/// <see cref="SpriteAtlas"/> through <see cref="QuadBatch"/>; major figures draw directly from their miniature sheets. The sort is a counting sort on depth (linear), and anything off screen is skipped.</item>
/// <item>With a crowd on screen: captains, elites and bosses, then heroes, lifted over it with
/// a dark backing and a coloured ring so they read through any number of bodies; then hostile
/// projectiles, so no shot hides behind the crowd.</item>
/// <item>The ground again, over the units: swipes, particles, death pops and airborne effects.</item>
/// <item>Telegraph outlines, countdown edges and the aim indicator.</item>
/// </list>
/// Text and bars go in the UI pass (<see cref="WorldOverlay"/>).
/// </summary>
public sealed class WorldRenderer
{
  private enum ItemKind : byte { Unit, Fodder, Obstacle, Projectile, Portal }

  private struct Item
  {
    public float Depth;
    public int Index;
    public ItemKind Kind;
  }

  private static readonly Color ReticleColor = new(220, 240, 255);
  private static readonly Color Backing = new(8, 9, 14);
  private readonly ShapeBatch shapes;
  private readonly QuadBatch quads;
  private readonly SpriteAtlas atlas;
  private Item[] items = new Item[512];
  private Item[] sorted = new Item[512];
  private int[] keys = new int[512];
  private int[] counts = new int[4097];
  private int itemCount;
  private float minDepth, maxDepth;
  private readonly List<int> elevated = new();
  private readonly List<int> heroes = new();
  private bool shapesOpen, quadsOpen;

  // The visible ground this frame (world units), with margins for things that rise above their ground point.
  private float viewLeft, viewRight, viewTop, viewBottom;

  public WorldRenderer(ShapeBatch shapes, QuadBatch quads, SpriteAtlas atlas)
  {
    this.shapes = shapes;
    this.quads = quads;
    this.atlas = atlas;
  }

  /// <summary>Sprites drawn last frame (stress report).</summary>
  public int SpritesDrawn => quads.QuadsDrawn;

  /// <summary>Sprite draw calls last frame, and how many times the upright pass switched between sprites and shapes.</summary>
  public int SpriteDrawCalls => quads.DrawCalls;
  public int BatchSwitches { get; private set; }

  /// <summary>
  /// Before the frame is cleared: follows the frame size and bakes the sprites the visible
  /// crowd and projectiles need that are not in the atlas yet (switches render targets).
  /// </summary>
  public void Prepare(Scene scene, Camera camera)
  {
    atlas.Prepare(camera);
    ComputeView(camera);
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref scene.Units[i];
      if (u.S.Rank != UnitRank.Fodder || !Visible(u.Pos)) continue;
      int facing = SpriteAtlas.FacingBucket(u.Facing);
      atlas.Figure(u.S.DefId, facing, false);
      if (u.Flash > 0f) atlas.Figure(u.S.DefId, facing, true);
    }
    for (int i = 0; i < scene.ProjectileCount; i++)
      if (Visible(scene.Projectiles[i].Pos)) atlas.Projectile(scene.Projectiles[i].S);
    atlas.Bake(shapes);
  }

  private void ComputeView(Camera camera)
  {
    var topLeft = camera.ScreenToWorld(Vector2.Zero);
    var bottomRight = camera.ScreenToWorld(camera.ViewportSize);
    viewLeft = topLeft.X - 260f;
    viewRight = bottomRight.X + 260f;
    viewTop = topLeft.Y - 200f;
    // Tall things stand above their ground point: keep those whose feet are a little below the frame.
    viewBottom = bottomRight.Y + 420f;
  }

  private bool Visible(NVector2 p) => p.X >= viewLeft && p.X <= viewRight && p.Y >= viewTop && p.Y <= viewBottom;

  /// <summary>Captains, elites and bosses: lifted over a crowd.</summary>
  /// <summary>
  /// Enemies drawn over a crowd: everything that is not a plain horde body (specials, shooters,
  /// hook targets, captains, bosses) and elite horde bodies. They are few, and each matters.
  /// </summary>
  private static bool IsLeader(in UnitView u) =>
    u.S.Team == Team.Enemies && (u.S.Rank != UnitRank.Fodder || u.S.Affixes != EliteAffix.None || u.S.Has(StatusFlags.Elite));

  public void Draw(Scene scene, Effects effects, Camera camera, RunView view, in AimInfo aim, float time)
  {
    FrameProfile.Begin(FrameDetail.World);
    DrawPasses(scene, effects, camera, view, aim, time);
    FrameProfile.End(FrameDetail.World);
  }

  private void DrawPasses(Scene scene, Effects effects, Camera camera, RunView view, in AimInfo aim, float time)
  {
    quads.ResetStats();
    quads.SetTime(time);
    BatchSwitches = 0;
    ComputeView(camera);
    var layout = view.Layout;
    float px = 1f / camera.PixelsPerUnit;
    bool doorsOpen = view.Doors.Count > 0;
    bool crowd = scene.FodderCount > 0;
    // Keep individual spell heads legible when hundreds of friendly trails overlap.
    float trailScale = Math.Clamp(1.13f - scene.ProjectileCount * .0016f, .43f, 1f);
    var texture = atlas.Texture;

    // 1. Ground.
    shapes.Begin(view: camera.GroundMatrix);
    if (layout != null)
    {
      RoomRenderer.DrawFloor(shapes, layout, px, view.Act);
      if (doorsOpen)
      {
        foreach (var door in view.Doors)
          RoomRenderer.DrawPortalGround(shapes, door.Position, Palette.Room(door.Kind, door.Elite), true, door.VoteMask, px, time);
      }
      else
      {
        foreach (var pad in layout.Doors) RoomRenderer.DrawPortalGround(shapes, pad, Color.White, false, 0, px, time);
      }
    }
    for (int i = 0; i < scene.ZoneCount; i++) ZoneRenderer.Draw(shapes, scene.Zones[i], px, time);
    // Under a crowd, our own zones' bursts stay on the floor (over it they would wash the crowd out).
    if (crowd) effects.DrawZoneFlashes(shapes, px, friendly: true);
    if (texture != null)
    {
      EndShapes();
      quads.Begin(texture, camera.GroundMatrix);
      if (layout != null) RoomRenderer.LightFloor(quads, layout, view.Act, time);
      for (int i = 0; i < scene.ZoneCount; i++) ZoneRenderer.Light(quads, scene.Zones[i]);
      effects.DrawLights(quads);
      for (int i = 0; i < scene.Current.HeroCount; i++)
      {
        int index = scene.IndexOf(scene.Current.Heroes[i].UnitId);
        if (index < 0 || !scene.Units[index].Alive) continue;
        ref readonly var u = ref scene.Units[index];
        float strength = index == scene.LocalHeroIndex ? 0.3f : 0.15f;
        quads.Light(Pawns.ToXna(u.Pos), 184f, SpellLight.Glow, Palette.Player(u.S.OwnerPlayer) * strength);
      }
      quads.End();
      shapes.Begin(view: camera.GroundMatrix);
    }
    elevated.Clear();
    heroes.Clear();
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref scene.Units[i];
      if (u.S.Rank == UnitRank.Fodder && !IsLeader(u)) continue;
      if (!Visible(u.Pos)) continue;
      if (crowd && u.S.Kind == UnitKind.Hero) { heroes.Add(i); continue; }
      if (crowd && IsLeader(u)) { elevated.Add(i); continue; }
      Pawns.DrawGround(shapes, u, px, i == scene.LocalHeroIndex, time);
    }
    EndShapes();
    if (texture != null && atlas.Dot >= 0 && scene.ProjectileCount > 0)
    {
      quads.Begin(texture);
      DrawProjectileShadows(scene, camera, trailScale);
      quads.End();
    }

    // 2. Upright, back to front.
    CollectItems(scene, view, layout, crowd);
    SortItems();
    BeginShapes();
    if (layout != null) RoomRenderer.DrawBackWalls(shapes, camera, layout, view.Act, time);
    for (int i = 0; i < itemCount; i++)
    {
      ref var item = ref sorted[i];
      switch (item.Kind)
      {
        case ItemKind.Fodder:
          if (texture == null) break;
          BeginQuads(texture);
          i = DrawFodderRun(camera, scene, i, time) - 1;
          break;
        case ItemKind.Projectile:
          if (texture == null) break;
          BeginQuads(texture);
          DrawProjectile(camera, scene.Projectiles[item.Index], trailScale);
          break;
        case ItemKind.Unit:
          BeginShapes();
          Pawns.DrawBody(shapes, camera, scene.Units[item.Index], time);
          break;
        case ItemKind.Obstacle:
          BeginShapes();
          RoomRenderer.DrawObstacle(shapes, camera, layout!.Obstacles[item.Index]);
          break;
        case ItemKind.Portal:
        {
          BeginShapes();
          var door = view.Doors[item.Index];
          RoomRenderer.DrawPortalArch(shapes, camera, door.Position, Palette.Room(door.Kind, door.Elite), time);
          break;
        }
      }
    }
    BeginShapes();
    if (layout != null) RoomRenderer.DrawFrontWall(shapes, camera, layout);
    EndAll();

    // 3. Over the crowd: leaders, then heroes, then hostile shots.
    if (crowd)
    {
      SortByDepth(scene, elevated);
      SortByDepth(scene, heroes);
      DrawLifted(scene, camera, elevated, px, time, heroesPass: false);
      DrawLifted(scene, camera, heroes, px, time, heroesPass: true);
      if (texture != null)
      {
        quads.Begin(texture);
        for (int i = 0; i < scene.ProjectileCount; i++)
        {
          ref readonly var p = ref scene.Projectiles[i];
          if (p.S.Team == Team.Enemies && Visible(p.Pos)) DrawProjectile(camera, p, 1);
        }
        quads.End();
      }
    }

    // 4. Attacks cross the crowd. Aim and the boundaries of danger stay on top.
    if (texture != null && atlas.Dot >= 0)
    {
      quads.Begin(texture, camera.GroundMatrix);
      effects.DrawAttacks(quads, camera);
      if (aim.Ability != null && scene.LocalHeroIndex >= 0)
        Aiming.Light(quads, scene, aim, scene.Units[scene.LocalHeroIndex].Pos);
      quads.End();
      quads.Begin(texture);
      foreach (var door in view.Doors)
      {
        var p = camera.WorldToScreen(door.Position, 115f);
        float x = camera.ScreenLength(SimConst.DoorRadius * 0.78f), y = camera.ScreenHeight(138f);
        quads.Add(p.X - x, p.Y - y, p.X + x, p.Y + y, UvRect.Light(SpellLight.Vortex), Palette.Room(door.Kind, door.Elite) * 0.82f);
      }
      for (int i = 0; i < scene.ZoneCount; i++) ZoneRenderer.DrawAir(quads, scene.Zones[i], camera, time);
      for (int i = 0; i < scene.Current.HeroCount; i++)
      {
        int index = scene.IndexOf(scene.Current.Heroes[i].UnitId);
        if (index >= 0 && scene.Units[index].Alive) DrawHeroMagic(scene.Units[index], camera);
      }
      effects.DrawSprites(quads, atlas, camera);
      quads.End();
    }

    // 5. Ground again, over the units.
    shapes.Begin(view: camera.GroundMatrix);
    effects.DrawGround(shapes, px, crowd);
    for (int i = 0; i < scene.ZoneCount; i++) ZoneRenderer.DrawEcho(shapes, scene.Zones[i], px, time, crowd);
    if (scene.LocalHeroIndex >= 0 && scene.Units[scene.LocalHeroIndex].Alive)
    {
      var hero = scene.Units[scene.LocalHeroIndex].Pos;
      if (aim.Ability != null) Aiming.DrawIndicator(shapes, scene, aim.Ability, aim.Slot, hero, aim.Point, aim.TargetIndex, px, time);
      else if (aim.Reticle)
      {
        var at = new Vector2(aim.Point.X, aim.Point.Y);
        shapes.BorderCircle(at, 26f, Gfx.A(ReticleColor, 0.7f), 2f * px);
        shapes.FillCircle(at, 5f, Gfx.A(ReticleColor, 0.8f));
      }
    }
    EndShapes();
  }

  private void DrawHeroMagic(in UnitView u, Camera camera)
  {
    float size = Pawns.TopOffset(u, camera);
    var center = camera.WorldToScreen(u.Pos) - Vector2.UnitY * (size * 0.45f);
    if (u.S.Shield > 0f || u.S.Has(StatusFlags.Fortify) || u.S.Has(StatusFlags.Invulnerable))
    {
      var color = u.S.Shield > 0 ? Palette.Shield : Palette.Gold;
      quads.Light(center, size * 0.78f, SpellLight.Ward, color * (u.S.Shield > 0 ? 0.68f : 0.44f));
    }
    if (u.S.Action != UnitAction.WindUp || Content.Abilities.Get(u.S.ActionAbilityId) is not { } ability) return;
    float progress = u.S.ActionProgress;
    var hand = camera.WorldToScreen(u.Pos + MathX.FromAngle(u.Facing) * (u.S.Radius + 12), 68);
    var light = ProjectileRenderer.Emission(ability);
    quads.Light(hand, size * (0.53f - 0.32f * progress), SpellLight.Mark, light * (0.32f + 0.42f * progress));
    quads.Light(hand, size * 0.34f, SpellLight.Glint, light * progress);
  }

  // ---- Batches ----

  private void EndShapes()
  {
    FrameProfile.Begin(FrameDetail.ShapeSubmit);
    shapes.End();
    FrameProfile.End(FrameDetail.ShapeSubmit);
  }

  private void BeginShapes()
  {
    if (shapesOpen) return;
    BatchSwitches++;
    if (quadsOpen)
    {
      quads.End();
      quadsOpen = false;
    }
    shapes.Begin();
    shapesOpen = true;
  }

  private void BeginQuads(Microsoft.Xna.Framework.Graphics.Texture2D texture)
  {
    if (quadsOpen) return;
    BatchSwitches++;
    if (shapesOpen)
    {
      EndShapes();
      shapesOpen = false;
    }
    quads.Begin(texture);
    quadsOpen = true;
  }

  private void EndAll()
  {
    if (shapesOpen) EndShapes();
    if (quadsOpen) quads.End();
    shapesOpen = quadsOpen = false;
  }

  // ---- Sorting ----

  private void CollectItems(Scene scene, RunView view, RoomLayoutDef? layout, bool crowd)
  {
    itemCount = 0;
    minDepth = float.MaxValue;
    maxDepth = float.MinValue;
    int needed = scene.UnitCount + scene.ProjectileCount + 64 + (layout?.Obstacles.Count ?? 0) + view.Doors.Count;
    if (items.Length < needed)
    {
      int size = items.Length;
      while (size < needed) size *= 2;
      items = new Item[size];
      sorted = new Item[size];
      keys = new int[size];
    }
    // Units and projectiles inline (thousands a frame): cull to the view, note the depth range.
    float left = viewLeft, right = viewRight, top = viewTop, bottom = viewBottom;
    float low = float.MaxValue, high = float.MinValue;
    int n = 0;
    var units = scene.Units;
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref units[i];
      float x = u.Pos.X, y = u.Pos.Y;
      if (x < left || x > right || y < top || y > bottom) continue;
      ItemKind kind;
      if (u.S.Rank == UnitRank.Fodder && u.S.Affixes == EliteAffix.None && (u.S.Statuses & StatusFlags.Elite) == 0) kind = ItemKind.Fodder;
      else if (crowd && (u.S.Kind == UnitKind.Hero || IsLeader(u))) continue;
      else kind = ItemKind.Unit;
      ref var item = ref items[n++];
      item.Depth = y;
      item.Index = i;
      item.Kind = kind;
      if (y < low) low = y;
      if (y > high) high = y;
    }
    var projectiles = scene.Projectiles;
    for (int i = 0; i < scene.ProjectileCount; i++)
    {
      float x = projectiles[i].Pos.X, y = projectiles[i].Pos.Y + 1f;
      if (x < left || x > right || y < top || y > bottom) continue;
      // In a crowd, hostile shots fly over it (drawn after the lifted units): never hidden.
      if (crowd && projectiles[i].S.Team == Team.Enemies) continue;
      ref var item = ref items[n++];
      item.Depth = y;
      item.Index = i;
      item.Kind = ItemKind.Projectile;
      if (y < low) low = y;
      if (y > high) high = y;
    }
    itemCount = n;
    minDepth = low;
    maxDepth = high;
    if (layout != null)
    {
      var obstacles = layout.Obstacles;
      for (int i = 0; i < obstacles.Count; i++)
      {
        var o = obstacles[i];
        if (!RoomRenderer.IsUpright(o)) continue;
        // Off screen: skipped (each one drawn in the crowd splits the sprite batch).
        float extentX = o.Shape == ObstacleShape.Box ? o.HalfSize.X : o.Radius;
        float extentY = o.Shape == ObstacleShape.Box ? o.HalfSize.Y : o.Radius;
        if (o.Center.X + extentX < viewLeft || o.Center.X - extentX > viewRight || o.Center.Y + extentY < viewTop || o.Center.Y - extentY > viewBottom) continue;
        AddItem(RoomRenderer.DepthOf(o), ItemKind.Obstacle, i);
      }
      for (int i = 0; i < view.Doors.Count; i++) AddItem(view.Doors[i].Position.Y - 20f, ItemKind.Portal, i);
    }
  }

  private void AddItem(float depth, ItemKind kind, int index)
  {
    items[itemCount++] = new Item { Depth = depth, Kind = kind, Index = index };
    if (depth < minDepth) minDepth = depth;
    if (depth > maxDepth) maxDepth = depth;
  }

  /// <summary>Counting sort on depth into <see cref="sorted"/>: linear, stable, ties within a sliver of a world unit.</summary>
  private void SortItems()
  {
    int n = itemCount;
    if (n == 0) return;
    int buckets = Math.Clamp(n * 2, 64, 4096);
    float range = maxDepth - minDepth;
    float scale = range > 1e-3f ? (buckets - 1) / range : 0f;
    Array.Clear(counts, 0, buckets + 1);
    for (int i = 0; i < n; i++)
    {
      int key = (int)((items[i].Depth - minDepth) * scale);
      keys[i] = key;
      counts[key + 1]++;
    }
    for (int b = 0; b < buckets; b++) counts[b + 1] += counts[b];
    for (int i = 0; i < n; i++) sorted[counts[keys[i]]++] = items[i];
  }

  /// <summary>Insertion sort for the handful of lifted units.</summary>
  private static void SortByDepth(Scene scene, List<int> list)
  {
    for (int i = 1; i < list.Count; i++)
    {
      int value = list[i];
      float depth = scene.Units[value].Pos.Y;
      int j = i - 1;
      while (j >= 0 && scene.Units[list[j]].Pos.Y > depth)
      {
        list[j + 1] = list[j];
        j--;
      }
      list[j + 1] = value;
    }
  }

  // ---- Sprites ----

  private static readonly Color ChillTint = new(170, 212, 255);
  private static readonly Color SlowTint = new(205, 215, 255);
  private static readonly Color BurnTint = new(255, 178, 130);
  private static readonly Color ShockTint = new(255, 250, 160);
  private static readonly Color StunTint = new(150, 150, 160);
  private static readonly Color RootTint = new(215, 185, 150);
  private static readonly Color RageTint = new(255, 160, 150);

  /// <summary>
  /// The horde enemies from <paramref name="start"/> up to the next item of another kind in the
  /// sorted list: each its sprite, tinted by its statuses, plus a white overlay while it flashes
  /// from a hit. One tight loop (this is the per-frame cost that scales with the crowd).
  /// </summary>
  /// <returns>The index of the first item not drawn.</returns>
  private int DrawFodderRun(Camera camera, Scene scene, int start, float time)
  {
    var map = camera.Map;
    var units = scene.Units;
    var shade = Premultiply(CrowdShade, 1f);
    float stride = time * 14f;
    int i = start;
    for (; i < itemCount; i++)
    {
      ref readonly var item = ref sorted[i];
      if (item.Kind != ItemKind.Fodder) break;
      ref readonly var u = ref units[item.Index];
      // Nearest of eight facings (any angle, negative too).
      int facing = (int)(u.Facing * (SpriteAtlas.Facings / MathF.Tau) + (SpriteAtlas.Facings + 0.5f)) & (SpriteAtlas.Facings - 1);
      int index = atlas.Figure(u.S.DefId, facing, false);
      if (index < 0) continue;
      ref readonly var cell = ref atlas[index];
      float k = map.Scale / cell.Scale;
      float gx = u.Pos.X * map.Scale + map.OffsetX;
      float gy = u.Pos.Y * map.ScaleY + map.OffsetY;

      float alpha = u.Alpha;
      if (u.S.Action == UnitAction.Spawning) alpha *= 0.2f + 0.8f * Math.Clamp(u.Age / u.Look.SpawnSeconds, 0f, 1f);
      // A little stride: walkers stretch and squash in step.
      float stretch = 0f;
      float dx = u.Pos.X - u.PrevPos.X, dy = u.Pos.Y - u.PrevPos.Y;
      if (dx * dx + dy * dy > 0.5f) stretch = 0.07f * MathF.Sin(stride + (u.S.Id & 63) * 0.7f);

      var color = u.S.Statuses == StatusFlags.None && alpha >= 1f ? shade : Premultiply(StatusTint(u.S, time), alpha);
      float x0 = gx + cell.Left * k, x1 = gx + cell.Right * k;
      float y0 = gy + cell.Top * k * (1f + stretch), y1 = gy + cell.Bottom * k * (1f - stretch);
      quads.Add(x0, y0, x1, y1, cell.Uv, color);
      if (u.Flash > 0.02f)
      {
        int white = atlas.Figure(u.S.DefId, facing, true);
        if (white >= 0) quads.Add(x0, y0, x1, y1, atlas[white].Uv, Premultiply(Color.White, u.Flash * 0.75f * alpha));
      }
    }
    return i;
  }

  /// <summary>The crowd sits a shade darker than everything else, so heroes, leaders and telegraphs stand out from it.</summary>
  private static readonly Color CrowdShade = new(228, 228, 228);

  private static Color StatusTint(in UnitState s, float time)
  {
    if (s.Statuses == StatusFlags.None) return CrowdShade;
    var c = CrowdShade;
    if (s.Has(StatusFlags.Chill)) c = Multiply(c, ChillTint);
    else if (s.Has(StatusFlags.Slow)) c = Multiply(c, SlowTint);
    if (s.Has(StatusFlags.Burn)) c = Multiply(c, Gfx.Lerp(BurnTint, Color.White, 0.35f * Gfx.Pulse(time, 0.3f)));
    if (s.Has(StatusFlags.Shock)) c = Multiply(c, ShockTint);
    if (s.Has(StatusFlags.Root)) c = Multiply(c, RootTint);
    if (s.Has(StatusFlags.Enraged)) c = Multiply(c, RageTint);
    if (s.Has(StatusFlags.Stun)) c = Multiply(c, StunTint);
    return c;
  }

  private static Color Multiply(Color a, Color b) => new((byte)(a.R * b.R / 255), (byte)(a.G * b.G / 255), (byte)(a.B * b.B / 255), (byte)255);

  /// <summary>A straight colour at an opacity, premultiplied for the quad batch.</summary>
  public static Color Premultiply(Color c, float alpha)
  {
    alpha = Math.Clamp(alpha, 0f, 1f);
    return new Color((byte)(c.R * alpha), (byte)(c.G * alpha), (byte)(c.B * alpha), (byte)(255 * alpha));
  }

  private void DrawProjectile(Camera camera, in ProjectileView p, float trailScale)
  {
    int index = atlas.Projectile(p.S);
    if (index < 0) return;
    ref readonly var cell = ref atlas[index];
    var map = camera.Map;
    float k = map.Scale / cell.Scale;
    var at = new Vector2(p.Pos.X * map.Scale + map.OffsetX, p.Pos.Y * map.ScaleY + map.OffsetY - ProjectileRenderer.FlightHeight * map.Rise);
    var dir = ProjectileRenderer.ScreenDirection(p.S, camera.GroundSquash);
    var visual = p.S.Visual;
    bool hostile = p.S.Team == Team.Enemies;
    float r = MathF.Max(4f, p.S.Radius * map.Scale);
    var tint = hostile ? new Color(255, 65, 40) : ProjectileRenderer.ColorOf(p.S);
    if (visual == ProjectileVisual.FlameWave)
    {
      float depth = MathF.Max(16, 95f * map.Scale);
      quads.AddRotated(at, -depth, -r, depth, r, dir.X, dir.Y, UvRect.Light(SpellLight.Flame), tint * p.Alpha);
      return;
    }
    var light = visual switch
    {
      ProjectileVisual.Arrow or ProjectileVisual.Spear or ProjectileVisual.HeavyArrow
        or ProjectileVisual.IceShard or ProjectileVisual.Shard => SpellLight.Tracer,
      ProjectileVisual.Spirit or ProjectileVisual.Orb => SpellLight.Wisp,
      ProjectileVisual.Lightning => SpellLight.Arc,
      _ => SpellLight.Comet,
    };
    float scale = hostile ? 1f : trailScale;
    float width = MathF.Min(48f, MathF.Max(35f * map.Scale, r * 3.2f)) * scale;
    float length = MathF.Max(120f * map.Scale, width * 3.8f) * scale;
    if (light == SpellLight.Tracer)
    {
      width *= 0.66f;
      length *= visual is ProjectileVisual.HeavyArrow or ProjectileVisual.Spear ? 1.65f : 1.25f;
    }
    bool arc = light == SpellLight.Arc;
    quads.AddRotated(at, -length, -width, arc ? 0f : length / 3f, width, dir.X, dir.Y,
      UvRect.Light(light), tint * (p.Alpha * (0.32f + 0.58f * scale)), p.S.Id % 47);
    if (arc || visual == ProjectileVisual.HeavyArrow)
      quads.Light(at, width * 1.3f, SpellLight.Glint, tint * (p.Alpha * 0.76f));
    if (!hostile && visual is ProjectileVisual.Fireball or ProjectileVisual.Spirit or ProjectileVisual.Orb or ProjectileVisual.Bolt or ProjectileVisual.Lightning) return;
    quads.AddRotated(at, cell.Left * k, cell.Top * k, cell.Right * k, cell.Bottom * k, dir.X, dir.Y, cell.Uv, Premultiply(Color.White, p.Alpha));
  }

  private void DrawProjectileShadows(Scene scene, Camera camera, float trailScale)
  {
    ref readonly var dot = ref atlas[atlas.Dot];
    var map = camera.Map;
    float ppu = map.Scale;
    float squash = camera.GroundSquash;
    // The dot's visible disc is 24 of its 32-pixel half size.
    float unit = 32f / 24f;
    for (int i = 0; i < scene.ProjectileCount; i++)
    {
      ref readonly var p = ref scene.Projectiles[i];
      if (!Visible(p.Pos)) continue;
      var at = new Vector2(p.Pos.X * map.Scale + map.OffsetX, p.Pos.Y * map.ScaleY + map.OffsetY);
      if (trailScale > 0.7f && p.S.Visual is not (ProjectileVisual.Arrow or ProjectileVisual.Spear))
      {
        float pool = Math.Clamp(p.S.Radius * 5f, 64f, 180f) * ppu;
        var light = p.S.Team == Team.Enemies ? Palette.Hostile : ProjectileRenderer.ColorOf(p.S);
        quads.Add(at.X - pool, at.Y - pool * squash, at.X + pool, at.Y + pool * squash,
          UvRect.Light(SpellLight.Glow), light * (0.38f * p.Alpha));
        continue;
      }
      float rx = MathF.Max(8f, p.S.Radius * 0.8f) * ppu * unit;
      float ry = rx * squash;
      quads.Add(at.X - rx, at.Y - ry, at.X + rx, at.Y + ry, dot.Uv, Premultiply(Color.Black, 0.3f * p.Alpha));
    }
  }

  // ---- Lifted units ----

  private void DrawLifted(Scene scene, Camera camera, List<int> list, float px, float time, bool heroesPass)
  {
    if (list.Count == 0) return;
    // Their ground marks (rings, guard arcs, statuses) over the crowd, each on a dark backing.
    shapes.Begin(view: camera.GroundMatrix);
    foreach (int i in list)
    {
      ref readonly var u = ref scene.Units[i];
      var pos = new Vector2(u.Pos.X, u.Pos.Y);
      float r = u.S.Radius;
      bool local = i == scene.LocalHeroIndex;
      // Burrowed or still arriving: no backing or ring (it would give a hidden enemy away).
      bool hidden = !heroesPass && u.S.Action == UnitAction.Spawning;
      if (!hidden)
      {
        shapes.FillCircle(pos, r + 18f, Gfx.A(Backing, 0.55f * u.Alpha));
        Color ring;
        float width = local ? 5f : 3.5f;
        if (heroesPass) ring = Palette.Player(u.S.OwnerPlayer);
        else if (u.S.Rank == UnitRank.Boss) ring = Palette.Boss;
        else if (u.S.Affixes != EliteAffix.None || u.S.Has(StatusFlags.Elite)) ring = Palette.Elite;
        else if (u.S.Rank == UnitRank.Captain) ring = Palette.Gold;
        else
        {
          // Specials and shooters: a thinner red ring.
          ring = Palette.Hostile;
          width = 2.5f;
        }
        if (u.S.Action != UnitAction.Downed)
        {
          shapes.BorderCircle(pos, r + 18f, Gfx.A(ring, 0.95f * u.Alpha), width * px);
          if (heroesPass) shapes.FillCircle(pos, r + 16f, Gfx.A(ring, (local ? 0.22f : 0.14f) * u.Alpha));
        }
      }
      Pawns.DrawGround(shapes, u, px, local, time);
    }
    EndShapes();
    shapes.Begin();
    foreach (int i in list)
    {
      ref readonly var u = ref scene.Units[i];
      if (heroesPass && u.S.Action != UnitAction.Downed)
      {
        // A soft glow in the player's colour behind the body.
        var ground = camera.WorldToScreen(u.Pos);
        float top = Pawns.TopOffset(u, camera);
        var center = new Vector2(ground.X, ground.Y - top * 0.5f);
        float radius = MathF.Max(top * 0.62f, 18f);
        shapes.FillCircle(center, radius, Gfx.A(Palette.Player(u.S.OwnerPlayer), 0.16f * u.Alpha), aaSize: radius * 0.6f);
      }
      Pawns.DrawBody(shapes, camera, u, time);
    }
    EndShapes();
  }
}
