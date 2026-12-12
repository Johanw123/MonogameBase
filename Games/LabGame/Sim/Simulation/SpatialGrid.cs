using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Uniform grid over the room, rebuilt every tick with a counting sort (no allocations once
/// warmed up). Queries return candidates by cell; callers do the exact shape test.
/// </summary>
internal sealed class SpatialGrid
{
  public const float CellSize = 160f;
  private int columns = 1, rows = 1;
  private int[] cellStart = new int[2];
  private int[] cellCount = new int[1];
  private Unit[] items = new Unit[64];
  private int itemCount;
  public float MaxRadius { get; private set; }

  /// <summary>Room for at least <paramref name="units"/> units without growing in <see cref="Build"/>.</summary>
  public void EnsureCapacity(int units)
  {
    if (items.Length < units) Array.Resize(ref items, units);
  }

  public void Build(UnitList units, float width, float height)
  {
    columns = Math.Max(1, (int)MathF.Ceiling(width / CellSize));
    rows = Math.Max(1, (int)MathF.Ceiling(height / CellSize));
    int cells = columns * rows;
    if (cellCount.Length < cells)
    {
      cellCount = new int[cells];
      cellStart = new int[cells + 1];
    }
    Array.Clear(cellCount, 0, cells);
    if (items.Length < units.Count) items = new Unit[Math.Max(units.Count, items.Length * 2)];
    float maxRadius = 0f;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (!u.Active || u.Dead) continue;
      cellCount[CellOf(u.Position)]++;
      if (u.Radius > maxRadius) maxRadius = u.Radius;
    }
    MaxRadius = maxRadius;
    int sum = 0;
    for (int c = 0; c < cells; c++)
    {
      cellStart[c] = sum;
      sum += cellCount[c];
      cellCount[c] = 0;
    }
    cellStart[cells] = sum;
    itemCount = sum;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (!u.Active || u.Dead) continue;
      int c = CellOf(u.Position);
      items[cellStart[c] + cellCount[c]++] = u;
    }
  }

  private int CellOf(Vector2 p)
  {
    int x = Math.Clamp((int)(p.X / CellSize), 0, columns - 1);
    int y = Math.Clamp((int)(p.Y / CellSize), 0, rows - 1);
    return y * columns + x;
  }

  /// <summary>Appends every unit whose cell overlaps the square around <paramref name="center"/> (plus the largest unit radius).</summary>
  public void Query(Vector2 center, float radius, UnitList output)
  {
    float r = radius + MaxRadius;
    int x0 = Math.Clamp((int)((center.X - r) / CellSize), 0, columns - 1);
    int x1 = Math.Clamp((int)((center.X + r) / CellSize), 0, columns - 1);
    int y0 = Math.Clamp((int)((center.Y - r) / CellSize), 0, rows - 1);
    int y1 = Math.Clamp((int)((center.Y + r) / CellSize), 0, rows - 1);
    for (int y = y0; y <= y1; y++)
    {
      int row = y * columns;
      for (int x = x0; x <= x1; x++)
      {
        int c = row + x;
        int end = cellStart[c] + cellCount[c];
        for (int i = cellStart[c]; i < end; i++) output.Add(items[i]);
      }
    }
  }

  public int ItemCount => itemCount;
  public int Columns => columns;
  public int Rows => rows;
  public int CellX(float x) => Math.Clamp((int)(x / CellSize), 0, columns - 1);
  public int CellY(float y) => Math.Clamp((int)(y / CellSize), 0, rows - 1);

  /// <summary>Appends the units of the cells exactly <paramref name="ring"/> cells (Chebyshev) from cell (cx, cy).</summary>
  public void QueryRing(int cx, int cy, int ring, UnitList output)
  {
    if (ring == 0)
    {
      AppendCell(cx, cy, output);
      return;
    }
    for (int x = cx - ring; x <= cx + ring; x++)
    {
      AppendCell(x, cy - ring, output);
      AppendCell(x, cy + ring, output);
    }
    for (int y = cy - ring + 1; y <= cy + ring - 1; y++)
    {
      AppendCell(cx - ring, y, output);
      AppendCell(cx + ring, y, output);
    }
  }

  private void AppendCell(int x, int y, UnitList output)
  {
    if ((uint)x >= (uint)columns || (uint)y >= (uint)rows) return;
    int c = y * columns + x;
    int end = cellStart[c] + cellCount[c];
    for (int i = cellStart[c]; i < end; i++) output.Add(items[i]);
  }
}

/// <summary>Growable unit array used as a stack of scratch query results (nesting-safe via <see cref="Count"/> marks).</summary>
public sealed class UnitList
{
  private Unit[] items = new Unit[64];
  public int Count;

  public Unit this[int index] => items[index];

  public void Add(Unit u)
  {
    if (Count == items.Length) Array.Resize(ref items, items.Length * 2);
    items[Count++] = u;
  }

  public void RemoveAt(int index)
  {
    Count--;
    if (index < Count) Array.Copy(items, index + 1, items, index, Count - index);
    items[Count] = null!;
  }

  /// <summary>Truncates to <paramref name="count"/> (pops scratch results).</summary>
  public void Truncate(int count)
  {
    if (count < Count) Array.Clear(items, count, Count - count);
    Count = count;
  }

  public void Clear() => Truncate(0);

  public void Swap(int a, int b) => (items[a], items[b]) = (items[b], items[a]);

  /// <summary>Grows the backing array to hold at least <paramref name="capacity"/> units.</summary>
  public void EnsureCapacity(int capacity)
  {
    if (items.Length < capacity) Array.Resize(ref items, Math.Max(capacity, items.Length * 2));
  }
}
