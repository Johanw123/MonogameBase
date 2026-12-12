using System;
using System.Collections.Generic;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LabGame.Client;

/// <summary>
/// Caches miniature renders and projectile geometry together for the crowd pass.
/// Each horde enemy in eight facings with its shadow baked in, a white silhouette of each (hit
/// flash, death pop), every projectile look, and a soft dot (particles, shadows). One
/// 2048-pixel page, baked lazily the first frame a sprite is needed, at the scale of the
/// closest zoom (<see cref="BakeScale"/>), and rebaked when the frame size changes.
/// </summary>
public sealed class SpriteAtlas : IDisposable
{
  public const int PageSize = 2048;
  public const int Facings = 8;
  private const int Padding = 2;
  /// <summary>World units across the frame at the closest zoom: sprites are baked at that scale.</summary>
  private const float ClosestZoom = ClientSettings.MinZoom;

  /// <summary>A sprite: where it is in the page and its extent around its pivot in baked pixels.</summary>
  public struct Cell
  {
    public UvRect Uv;
    public float Left, Top, Right, Bottom;
    /// <summary>Baked pixels per world unit.</summary>
    public float Scale;
  }

  private enum BakeKind : byte { Figure, Silhouette, Projectile, Dot }

  private struct BakeJob
  {
    public BakeKind Kind;
    public int Cell;
    public int DefId;
    public int Facing;
    public ProjectileState Projectile;
    public float X, Y;
  }

  private readonly GraphicsDevice device;
  private RenderTarget2D? page;
  private Cell[] cells = new Cell[256];
  private int cellCount;
  private int shelfX, shelfY, shelfHeight;
  private readonly List<BakeJob> pending = new();
  private int[] figureCells = Array.Empty<int>();
  private readonly Dictionary<long, int> projectileCells = new();
  /// <summary>Per ability id (+1): the projectile key last seen and its cell, so the dictionary is rarely touched.</summary>
  private long[] projectileKeyByAbility = Array.Empty<long>();
  private int[] projectileCellByAbility = Array.Empty<int>();
  private bool full;
  /// <summary>Below 1 after the page ran out of room: everything bakes that much smaller.</summary>
  private float limit = 1f;
  private float squash = 0.65f;

  public SpriteAtlas(GraphicsDevice device) => this.device = device;

  public Texture2D? Texture => page;

  /// <summary>Baked pixels per world unit.</summary>
  public float BakeScale { get; private set; }

  /// <summary>The soft round dot (particles, shadows), or -1 before the first bake.</summary>
  public int Dot { get; private set; } = -1;

  public ref readonly Cell this[int index] => ref cells[index];

  /// <summary>
  /// Called once per frame before drawing: follows the frame size (rebaking when it changes much).
  /// A full page is first rebaked at the same scale, which drops sprites nothing has asked for
  /// since (earlier rooms' and acts' enemies); only a page that fills again soon after bakes smaller.
  /// </summary>
  public void Prepare(Camera camera)
  {
    squash = camera.GroundSquash;
    if (full && framesSinceClear < RefillFrames) limit *= 0.8f;
    framesSinceClear++;
    float scale = MathF.Min(1.25f, camera.ViewportSize.X / ClosestZoom) * limit;
    if (page == null || full || MathF.Abs(scale - BakeScale) > BakeScale * 0.1f) Clear(scale);
    if (Dot < 0) Dot = Reserve(BakeKind.Dot, 64, 64, 32, 32, 0, 0, default, 0.5f);
  }

  /// <summary>A page that fills within this many frames of its last clear bakes smaller.</summary>
  private const int RefillFrames = 600;
  private int framesSinceClear;

  /// <summary>Sprites in the page and the share of its height used (diagnostics).</summary>
  public int SpriteCount => cellCount;
  public float UsedFraction => (shelfY + shelfHeight) / (float)PageSize;

  private void Clear(float scale)
  {
    framesSinceClear = 0;
    BakeScale = MathF.Max(0.2f, scale);
    page ??= new RenderTarget2D(device, PageSize, PageSize, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
    cellCount = 0;
    shelfX = shelfY = shelfHeight = 0;
    pending.Clear();
    Array.Fill(figureCells, -1);
    projectileCells.Clear();
    Array.Fill(projectileCellByAbility, -1);
    Dot = -1;
    full = false;
    clearPage = true;
  }

  private bool clearPage;

  // ---- Figures (horde enemies) ----

  public static int FacingBucket(float facing)
  {
    float t = facing / MathF.Tau * Facings;
    int bucket = (int)MathF.Round(t) % Facings;
    return bucket < 0 ? bucket + Facings : bucket;
  }

  /// <summary>The sprite of an enemy definition facing a bucket (or its white silhouette); baked on first use.</summary>
  public int Figure(int defId, int facing, bool silhouette)
  {
    int index = (defId * Facings + facing) * 2 + (silhouette ? 1 : 0);
    if ((uint)index < (uint)figureCells.Length)
    {
      int cell = figureCells[index];
      if (cell >= 0) return cell;
    }
    else if (defId >= 0 && defId < 1 << 16)
    {
      int old = figureCells.Length;
      Array.Resize(ref figureCells, Math.Max(index + 1, old * 2));
      Array.Fill(figureCells, -1, old, figureCells.Length - old);
    }
    else return -1;
    return figureCells[index] = BakeFigure(defId, facing, silhouette);
  }

  private int BakeFigure(int defId, int facing, bool silhouette)
  {
    var look = UnitLook.For(UnitKind.Enemy, defId);
    float radius = look.Enemy?.Radius ?? 24f;
    float w = Pawns.BodyWidth(radius, UnitKind.Enemy) * BakeScale;
    float left = -0.78f * w, right = 0.78f * w, top = -1.22f * w, bottom = 0.44f * w;
    return Reserve(silhouette ? BakeKind.Silhouette : BakeKind.Figure, right - left, bottom - top, -left, -top, defId, facing, default, BakeScale);
  }

  // ---- Projectiles ----

  /// <summary>The sprite of a projectile look (pointing along +X, pivot at its head); baked on first use.</summary>
  public int Projectile(in ProjectileState p)
  {
    int radius = Math.Clamp((int)MathF.Round(p.Radius / 4f) * 4, 0, 1020);
    long key = ((long)(uint)p.AbilityId << 32) | ((long)p.Visual << 16) | ((long)p.Team << 12) | (uint)(radius / 4);
    int slot = p.AbilityId + 1;
    if ((uint)slot < (uint)projectileKeyByAbility.Length && projectileKeyByAbility[slot] == key && projectileCellByAbility[slot] >= 0)
      return projectileCellByAbility[slot];
    if (!projectileCells.TryGetValue(key, out int cell))
    {
      var shape = p;
      shape.Radius = radius;
      cell = BakeProjectile(shape);
      projectileCells[key] = cell;
    }
    if (slot >= 0 && slot < 1 << 16)
    {
      if (slot >= projectileKeyByAbility.Length)
      {
        int old = projectileKeyByAbility.Length;
        int size = Math.Max(slot + 1, Math.Max(64, old * 2));
        Array.Resize(ref projectileKeyByAbility, size);
        Array.Resize(ref projectileCellByAbility, size);
        Array.Fill(projectileCellByAbility, -1, old, size - old);
      }
      projectileKeyByAbility[slot] = key;
      projectileCellByAbility[slot] = cell;
    }
    return cell;
  }

  private int BakeProjectile(in ProjectileState p)
  {
    float s = BakeScale;
    float r = MathF.Max(4f, p.Radius * s);
    float ahead = MathF.Max(r * 2.4f, 16f * s + 6f);
    float behind = MathF.Max(r * 4.6f, 128f * s);
    float side = MathF.Max(MathF.Max(r * 2.4f, 18f * s + 6f), p.Visual == ProjectileVisual.FlameWave ? MathF.Max(p.Radius * s, 10f) + 10f : 0f);
    // Keep it to a reasonable patch of the page; very big ones bake at a lower scale.
    float shrink = MathF.Min(1f, 360f / MathF.Max(ahead + behind, side * 2f));
    float scale = s * shrink;
    if (shrink < 1f)
    {
      r = MathF.Max(4f, p.Radius * scale);
      ahead *= shrink;
      behind *= shrink;
      side *= shrink;
    }
    return Reserve(BakeKind.Projectile, ahead + behind, side * 2f, behind, side, 0, 0, p, scale);
  }

  // ---- Packing and baking ----

  private int Reserve(BakeKind kind, float width, float height, float pivotX, float pivotY, int defId, int facing, ProjectileState projectile, float scale)
  {
    int w = (int)MathF.Ceiling(width) + Padding * 2;
    int h = (int)MathF.Ceiling(height) + Padding * 2;
    if (shelfX + w > PageSize)
    {
      shelfX = 0;
      shelfY += shelfHeight;
      shelfHeight = 0;
    }
    if (shelfY + h > PageSize || w > PageSize)
    {
      // Out of room: rebake everything smaller next frame; until then this sprite is the dot.
      full = true;
      return Math.Max(0, Dot);
    }
    int x = shelfX + Padding, y = shelfY + Padding;
    shelfX += w;
    shelfHeight = Math.Max(shelfHeight, h);
    if (cellCount == cells.Length) Array.Resize(ref cells, cells.Length * 2);
    int index = cellCount++;
    float inv = 1f / PageSize;
    cells[index] = new Cell
    {
      // Half a pixel in on every side, so bilinear filtering never reaches a neighbour.
      Uv = new UvRect((x - 0.5f) * inv, (y - 0.5f) * inv, (x + width + 0.5f) * inv, (y + height + 0.5f) * inv),
      Left = -pivotX - 0.5f,
      Top = -pivotY - 0.5f,
      Right = width - pivotX + 0.5f,
      Bottom = height - pivotY + 0.5f,
      Scale = scale,
    };
    pending.Add(new BakeJob { Kind = kind, Cell = index, DefId = defId, Facing = facing, Projectile = projectile, X = x + pivotX, Y = y + pivotY });
    return index;
  }

  /// <summary>Draws the sprites asked for since the last call into the page. Call outside any batch, before the frame's drawing starts.</summary>
  public void Bake(ShapeBatch shapes)
  {
    if (page == null || (pending.Count == 0 && !clearPage)) return;
    var saved = device.GetRenderTargets();
    device.SetRenderTarget(page);
    if (clearPage)
    {
      device.Clear(Color.Transparent);
      clearPage = false;
    }
    shapes.Begin();
    foreach (var job in pending)
    {
      var at = new Vector2(job.X, job.Y);
      ref readonly var cell = ref cells[job.Cell];
      switch (job.Kind)
      {
        case BakeKind.Dot:
          shapes.FillCircle(at, 24f, Color.White, aaSize: 8f);
          break;
        case BakeKind.Figure:
        case BakeKind.Silhouette:
        {
          var look = UnitLook.For(UnitKind.Enemy, job.DefId);
          float radius = look.Enemy?.Radius ?? 24f;
          float facing = job.Facing * MathF.Tau / Facings;
          Pawns.BakeFigure(shapes, look, radius, facing, at, cell.Scale, squash, job.Kind == BakeKind.Silhouette);
          break;
        }
        case BakeKind.Projectile:
          ProjectileRenderer.DrawShape(shapes, at, Vector2.UnitX, cell.Scale, job.Projectile, ProjectileRenderer.ColorOf(job.Projectile), 1f, 0f);
          break;
      }
    }
    shapes.End();
    pending.Clear();
    device.SetRenderTargets(saved);
  }

  public void Dispose() => page?.Dispose();
}
