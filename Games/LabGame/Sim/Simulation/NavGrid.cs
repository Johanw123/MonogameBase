using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Coarse walkability grid of a room, for flow fields around obstacles.</summary>
public sealed class NavGrid
{
  public const float CellSize = 50f;
  public readonly int Columns;
  public readonly int Rows;
  public readonly bool HasObstacles;
  private readonly bool[] blocked;

  public NavGrid(RoomGeometry room, float clearance)
  {
    Columns = Math.Max(1, (int)MathF.Ceiling(room.Width / CellSize));
    Rows = Math.Max(1, (int)MathF.Ceiling(room.Height / CellSize));
    blocked = new bool[Columns * Rows];
    HasObstacles = room.Obstacles.Length > 0;
    for (int y = 0; y < Rows; y++)
      for (int x = 0; x < Columns; x++)
        blocked[y * Columns + x] = room.IsBlocked(CellCenter(x, y), clearance);
  }

  public int CellCount => blocked.Length;
  public bool IsBlocked(int cell) => blocked[cell];

  public int CellOf(Vector2 p)
  {
    int x = Math.Clamp((int)(p.X / CellSize), 0, Columns - 1);
    int y = Math.Clamp((int)(p.Y / CellSize), 0, Rows - 1);
    return y * Columns + x;
  }

  public static Vector2 CellCenter(int x, int y) => new((x + 0.5f) * CellSize, (y + 0.5f) * CellSize);
  public Vector2 CellCenter(int cell) => CellCenter(cell % Columns, cell / Columns);
}

/// <summary>Distances from every walkable cell to one target, rebuilt as the target moves.</summary>
public sealed class FlowField
{
  private static readonly int[] Dx = { 1, -1, 0, 0, 1, 1, -1, -1 };
  private static readonly int[] Dy = { 0, 0, 1, -1, 1, -1, 1, -1 };
  private static readonly float[] Cost = { 1f, 1f, 1f, 1f, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

  public NavGrid Grid { get; private set; }
  private float[] dist = Array.Empty<float>();
  private int[] heap = Array.Empty<int>();
  private float[] heapKey = Array.Empty<float>();
  private int heapCount;
  public int TargetCell { get; private set; } = -1;

  public FlowField(NavGrid grid)
  {
    Grid = grid;
    Rebind(grid);
  }

  /// <summary>Switches to another room's grid, reusing the buffers when they are big enough.</summary>
  public void Rebind(NavGrid grid)
  {
    Grid = grid;
    TargetCell = -1;
    if (dist.Length < grid.CellCount) dist = new float[grid.CellCount];
    if (heap.Length < grid.CellCount * 8 + 8)
    {
      heap = new int[grid.CellCount * 8 + 8];
      heapKey = new float[heap.Length];
    }
  }

  public void Build(Vector2 target)
  {
    int start = Grid.CellOf(target);
    TargetCell = start;
    Array.Fill(dist, float.MaxValue, 0, Grid.CellCount);
    heapCount = 0;
    dist[start] = 0f;
    Push(start, 0f);
    int cols = Grid.Columns, rows = Grid.Rows;
    while (heapCount > 0)
    {
      Pop(out int cell, out float d);
      if (d > dist[cell]) continue;
      int cx = cell % cols, cy = cell / cols;
      for (int k = 0; k < 8; k++)
      {
        int nx = cx + Dx[k], ny = cy + Dy[k];
        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
        int n = ny * cols + nx;
        if (Grid.IsBlocked(n)) continue;
        // No corner cutting past blocked cells.
        if (k >= 4 && (Grid.IsBlocked(cy * cols + nx) || Grid.IsBlocked(ny * cols + cx))) continue;
        float nd = d + Cost[k];
        if (nd >= dist[n]) continue;
        dist[n] = nd;
        if (heapCount < heap.Length) Push(n, nd);
      }
    }
  }

  public float DistanceAt(Vector2 p) => dist[Grid.CellOf(p)];

  /// <summary>Direction to walk from <paramref name="p"/> to get closer to the target (zero if unknown).</summary>
  public Vector2 Direction(Vector2 p)
  {
    int cols = Grid.Columns, rows = Grid.Rows;
    int cell = Grid.CellOf(p);
    int cx = cell % cols, cy = cell / cols;
    float best = dist[cell];
    int bestCell = -1;
    for (int k = 0; k < 8; k++)
    {
      int nx = cx + Dx[k], ny = cy + Dy[k];
      if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
      int n = ny * cols + nx;
      if (Grid.IsBlocked(n) || dist[n] >= best) continue;
      if (k >= 4 && (Grid.IsBlocked(cy * cols + nx) || Grid.IsBlocked(ny * cols + cx))) continue;
      best = dist[n];
      bestCell = n;
    }
    if (bestCell < 0) return Vector2.Zero;
    return MathX.SafeNormalize(Grid.CellCenter(bestCell) - p, Vector2.Zero);
  }

  private void Push(int cell, float key)
  {
    int i = heapCount++;
    heap[i] = cell;
    heapKey[i] = key;
    while (i > 0)
    {
      int parent = (i - 1) >> 1;
      if (heapKey[parent] <= heapKey[i]) break;
      (heap[parent], heap[i]) = (heap[i], heap[parent]);
      (heapKey[parent], heapKey[i]) = (heapKey[i], heapKey[parent]);
      i = parent;
    }
  }

  private void Pop(out int cell, out float key)
  {
    cell = heap[0];
    key = heapKey[0];
    heapCount--;
    heap[0] = heap[heapCount];
    heapKey[0] = heapKey[heapCount];
    int i = 0;
    while (true)
    {
      int l = i * 2 + 1, r = l + 1, m = i;
      if (l < heapCount && heapKey[l] < heapKey[m]) m = l;
      if (r < heapCount && heapKey[r] < heapKey[m]) m = r;
      if (m == i) break;
      (heap[m], heap[i]) = (heap[i], heap[m]);
      (heapKey[m], heapKey[i]) = (heapKey[i], heapKey[m]);
      i = m;
    }
  }
}
