using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// The one flow field every fodder enemy shares: a multi-source Dijkstra over the room's
/// <see cref="NavGrid"/> from all units fodder may attack (heroes, summons, objects to defend).
/// Each cell knows its nearest target by path, the direction to walk, and whether the straight
/// line is as short as the path ("direct": fodder then steer at the target's exact position).
/// Costs are integer octile steps (10 straight, 14 diagonal), so a bucket queue (Dial's
/// algorithm) replaces the binary heap. Rebuilt when the set of targets changes, and every few
/// ticks while a target has moved to another cell; no allocations after the first build in a
/// room of a given size.
/// </summary>
internal sealed class HordeField
{
  public const int MaxSources = 64;
  public const byte NoSource = 255;

  private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
  private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };
  private const int StraightCost = 10;
  private const int DiagonalCost = 14;
  private const int Unreached = int.MaxValue;

  public NavGrid? Grid { get; private set; }
  private int[] dist = Array.Empty<int>();
  private byte[] src = Array.Empty<byte>();
  private bool[] direct = Array.Empty<bool>();
  private bool[] nearObstacle = Array.Empty<bool>();
  private Vector2[] dir = Array.Empty<Vector2>();
  // Bucket queue: entries in singly linked lists, one per distance modulo the ring size.
  private int[] entryCell = Array.Empty<int>();
  private int[] entryNext = Array.Empty<int>();
  private int entryCount;
  private int[] bucketHead = new int[512];

  public readonly Unit[] Sources = new Unit[MaxSources];
  private readonly int[] sourceIds = new int[MaxSources];
  private readonly int[] seedCost = new int[MaxSources];
  private readonly int[] sourceCell = new int[MaxSources];
  private readonly int[] sourceX = new int[MaxSources];
  private readonly int[] sourceY = new int[MaxSources];
  public int SourceCount { get; private set; }
  /// <summary>Ticks since the last build; -1 when the field has never been built in this room.</summary>
  public int Age = -1;

  /// <summary>Binds to a room: sizes buffers and marks the cells where obstacles are close enough to need collision.</summary>
  public void Bind(RoomGeometry room)
  {
    var grid = room.Nav;
    Age = -1;
    SourceCount = 0;
    if (Grid == grid) return;
    Grid = grid;
    int n = grid.CellCount;
    if (dist.Length < n)
    {
      dist = new int[n];
      src = new byte[n];
      direct = new bool[n];
      nearObstacle = new bool[n];
      dir = new Vector2[n];
      entryCell = new int[n * 8 + 8];
      entryNext = new int[entryCell.Length];
    }
    // A fodder in a cell can reach this far from the cell centre: half diagonal, its radius and a
    // tick's movement plus crowd push. Cells further from every obstacle only clamp to the bounds.
    float reach = NavGrid.CellSize * 0.7072f + SimConst.MaxFodderRadius + 24f;
    for (int c = 0; c < n; c++)
    {
      var p = grid.CellCenter(c);
      bool near = false;
      foreach (ref readonly var o in room.Obstacles.AsSpan())
      {
        if (o.Shape == ObstacleShape.Circle)
        {
          float r = o.Radius + reach;
          near = Vector2.DistanceSquared(p, o.Center) < r * r;
        }
        else
        {
          var q = Vector2.Clamp(p, o.Center - o.HalfSize, o.Center + o.HalfSize);
          near = Vector2.DistanceSquared(p, q) < reach * reach;
        }
        if (near) break;
      }
      nearObstacle[c] = near;
    }
  }

  public bool NearObstacle(int cell) => nearObstacle[cell];
  public bool DirectAt(int cell) => direct[cell];
  public Vector2 DirectionAt(int cell) => dir[cell];
  /// <summary>Index into <see cref="Sources"/> of the cell's target, or -1.</summary>
  public int SourceAt(int cell) => src[cell] == NoSource ? -1 : src[cell];

  /// <summary>
  /// Whether the targets differ from the last build (one died, spawned, became untargetable, or
  /// the room's priority target changed). Fills the candidate list used by <see cref="Build"/>.
  /// <paramref name="priorityBias"/> is in cells: the priority target counts as that much closer.
  /// </summary>
  public bool SourcesChanged(System.Collections.Generic.List<Unit> playerSide, int priorityId, float priorityBias)
  {
    int count = 0;
    bool changed = false;
    int bias = (int)MathF.Round(Math.Clamp(priorityBias, 0f, 400f) * StraightCost);
    for (int i = 0; i < playerSide.Count && count < MaxSources; i++)
    {
      var u = playerSide[i];
      if (!u.Targetable) continue;
      int seed = u.Id == priorityId ? -bias : 0;
      if (count >= SourceCount || sourceIds[count] != u.Id || seedCost[count] != seed) changed = true;
      Sources[count] = u;
      sourceIds[count] = u.Id;
      seedCost[count] = seed;
      count++;
    }
    if (count != SourceCount) changed = true;
    for (int i = count; i < SourceCount; i++) Sources[i] = null!;
    SourceCount = count;
    return changed;
  }

  /// <summary>Whether a target stands in another cell than at the last build.</summary>
  public bool SourcesMoved()
  {
    var grid = Grid!;
    for (int i = 0; i < SourceCount; i++)
      if (grid.CellOf(Sources[i].Position) != sourceCell[i]) return true;
    return false;
  }

  public void Build()
  {
    var grid = Grid!;
    int n = grid.CellCount, cols = grid.Columns, rows = grid.Rows;
    Age = 0;
    Array.Fill(dist, Unreached, 0, n);
    Array.Fill(src, NoSource, 0, n);

    // Seeds shifted to start at 0 (the priority target's head start is a negative seed).
    int minSeed = 0, maxSeed = 0;
    for (int i = 0; i < SourceCount; i++)
    {
      minSeed = Math.Min(minSeed, seedCost[i]);
      maxSeed = Math.Max(maxSeed, seedCost[i]);
    }
    int ring = 32;
    while (ring < maxSeed - minSeed + DiagonalCost + 2) ring <<= 1;
    if (bucketHead.Length < ring) bucketHead = new int[ring];
    int mask = ring - 1;
    Array.Fill(bucketHead, -1, 0, ring);
    entryCount = 0;
    int queued = 0;
    for (int i = 0; i < SourceCount; i++)
    {
      int cell = grid.CellOf(Sources[i].Position);
      sourceCell[i] = cell;
      sourceX[i] = cell % cols;
      sourceY[i] = cell / cols;
      int seed = seedCost[i] - minSeed;
      if (seed >= dist[cell]) continue;
      dist[cell] = seed;
      src[cell] = (byte)i;
      Enqueue(cell, seed, mask);
      queued++;
    }
    int cur = 0;
    while (queued > 0)
    {
      int head = bucketHead[cur & mask];
      if (head < 0)
      {
        cur++;
        continue;
      }
      bucketHead[cur & mask] = entryNext[head];
      queued--;
      int cell = entryCell[head];
      if (dist[cell] != cur) continue;
      int cx = cell % cols, cy = cell / cols;
      byte s = src[cell];
      for (int k = 0; k < 8; k++)
      {
        int nx = cx + Dx[k], ny = cy + Dy[k];
        if ((uint)nx >= (uint)cols || (uint)ny >= (uint)rows) continue;
        int nb = ny * cols + nx;
        if (grid.IsBlocked(nb)) continue;
        if (k >= 4 && (grid.IsBlocked(cy * cols + nx) || grid.IsBlocked(ny * cols + cx))) continue;
        int nd = cur + (k >= 4 ? DiagonalCost : StraightCost);
        if (nd >= dist[nb]) continue;
        dist[nb] = nd;
        src[nb] = s;
        if (entryCount == entryCell.Length) continue;
        Enqueue(nb, nd, mask);
        queued++;
      }
    }

    for (int c = 0; c < n; c++)
    {
      int cx = c % cols, cy = c / cols;
      if (grid.IsBlocked(c))
      {
        // Fodder pressed into an obstacle's margin: step towards the best open neighbour.
        direct[c] = false;
        int best = -1;
        int bestD = Unreached;
        for (int k = 0; k < 8; k++)
        {
          int nx = cx + Dx[k], ny = cy + Dy[k];
          if ((uint)nx >= (uint)cols || (uint)ny >= (uint)rows) continue;
          int nb = ny * cols + nx;
          if (grid.IsBlocked(nb) || dist[nb] >= bestD) continue;
          bestD = dist[nb];
          best = nb;
        }
        if (best >= 0 && src[c] == NoSource) src[c] = src[best];
        dir[c] = best >= 0 ? Vector2.Normalize(new Vector2(best % cols - cx, best / cols - cy)) : Vector2.Zero;
        continue;
      }
      byte s = src[c];
      if (s == NoSource)
      {
        direct[c] = false;
        dir[c] = Vector2.Zero;
        continue;
      }
      int dx = Math.Abs(cx - sourceX[s]), dy = Math.Abs(cy - sourceY[s]);
      int octile = StraightCost * Math.Max(dx, dy) + (DiagonalCost - StraightCost) * Math.Min(dx, dy);
      bool straight = dist[c] - (seedCost[s] - minSeed) <= octile;
      direct[c] = straight;
      dir[c] = straight ? Vector2.Zero : Gradient(c, cx, cy, cols, rows, grid);
    }
  }

  /// <summary>Downhill direction: neighbours weighted by how much closer they are, per unit of step.</summary>
  private Vector2 Gradient(int c, int cx, int cy, int cols, int rows, NavGrid grid)
  {
    int here = dist[c];
    var g = Vector2.Zero;
    for (int k = 0; k < 8; k++)
    {
      int nx = cx + Dx[k], ny = cy + Dy[k];
      if ((uint)nx >= (uint)cols || (uint)ny >= (uint)rows) continue;
      int nb = ny * cols + nx;
      if (grid.IsBlocked(nb) || dist[nb] >= here) continue;
      if (k >= 4 && (grid.IsBlocked(cy * cols + nx) || grid.IsBlocked(ny * cols + cx))) continue;
      float step = k >= 4 ? DiagonalCost : StraightCost;
      float w = (here - dist[nb]) / step;
      g += new Vector2(Dx[k], Dy[k]) * (w / step);
    }
    float len = g.Length();
    return len > 1e-5f ? g / len : Vector2.Zero;
  }

  private void Enqueue(int cell, int key, int mask)
  {
    int e = entryCount++;
    entryCell[e] = cell;
    int b = key & mask;
    entryNext[e] = bucketHead[b];
    bucketHead[b] = e;
  }
}
