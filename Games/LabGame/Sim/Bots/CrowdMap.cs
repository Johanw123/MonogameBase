using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// A bot's picture of the enemy crowd in one snapshot: enemies bucketed into a coarse grid
/// (counting sort, O(n) to build), a summed-area table for O(1) box counts, and the few enemies
/// that are not fodder listed apart. Built once per snapshot; every query after that touches
/// only the cells it needs, so nothing a bot asks scales with the horde squared.
/// </summary>
public sealed class CrowdMap
{
  /// <summary>Cell size in world units (a little over two shambler widths).</summary>
  public const float Cell = 80f;

  private int cols, rows;
  private int[] cellCount = Array.Empty<int>();
  private int[] cellStart = Array.Empty<int>();
  private int[] items = Array.Empty<int>();
  private int[] unitCell = Array.Empty<int>();
  private int[] summed = Array.Empty<int>();
  // Bite weight per cell (contact damage per second, a plain walker = 1) and its summed-area table.
  private float[] cellBite = Array.Empty<float>();
  private float[] summedBite = Array.Empty<float>();
  private float[] defBite = Array.Empty<float>();
  private float[] defSpeed = Array.Empty<float>();
  private int[] others = new int[64];

  /// <summary>Snapshot tick the map was built from (-1 = never).</summary>
  public int Tick { get; private set; } = -1;
  /// <summary>Living enemies in the map (fodder and others; downed ones are left out).</summary>
  public int Enemies { get; private set; }
  public int Fodder { get; private set; }
  /// <summary>Indices into <see cref="Snapshot.Units"/> of living enemies that are not fodder.</summary>
  public int OtherCount { get; private set; }
  public int Other(int i) => others[i];

  public void Build(Snapshot snap, float width, float height)
  {
    Tick = snap.Tick;
    int c = Math.Max(1, (int)MathF.Ceiling(width / Cell));
    int r = Math.Max(1, (int)MathF.Ceiling(height / Cell));
    if (c != cols || r != rows || cellCount.Length < c * r)
    {
      cols = c;
      rows = r;
      cellCount = new int[c * r];
      cellStart = new int[c * r + 1];
      summed = new int[(c + 1) * (r + 1)];
      cellBite = new float[c * r];
      summedBite = new float[(c + 1) * (r + 1)];
    }
    else
    {
      Array.Clear(cellCount, 0, cols * rows);
      Array.Clear(cellBite, 0, cols * rows);
    }
    if (unitCell.Length < snap.UnitCount)
    {
      unitCell = new int[Math.Max(snap.UnitCount, unitCell.Length * 2)];
      items = new int[unitCell.Length];
    }
    int enemies = 0, fodder = 0, otherCount = 0;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      ref readonly var u = ref snap.Units[i];
      if (u.Team != Team.Enemies || u.Action == UnitAction.Downed)
      {
        unitCell[i] = -1;
        continue;
      }
      int cell = CellOf(u.Position);
      unitCell[i] = cell;
      cellCount[cell]++;
      cellBite[cell] += u.Rank == UnitRank.Fodder ? Bite(u.DefId) : 2.5f;
      enemies++;
      if (u.Rank == UnitRank.Fodder) fodder++;
      else
      {
        if (otherCount == others.Length) Array.Resize(ref others, others.Length * 2);
        others[otherCount++] = i;
      }
    }
    Enemies = enemies;
    Fodder = fodder;
    OtherCount = otherCount;
    // Counting sort into the buckets.
    int run = 0;
    for (int k = 0; k < cols * rows; k++)
    {
      cellStart[k] = run;
      run += cellCount[k];
    }
    cellStart[cols * rows] = run;
    for (int k = 0; k < cols * rows; k++) cellCount[k] = 0;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      int cell = unitCell[i];
      if (cell < 0) continue;
      items[cellStart[cell] + cellCount[cell]++] = i;
    }
    // Summed-area tables: summed[(y + 1) * (cols + 1) + x + 1] = enemies in cells [0..x] x [0..y].
    int stride = cols + 1;
    for (int x = 0; x <= cols; x++)
    {
      summed[x] = 0;
      summedBite[x] = 0f;
    }
    for (int y = 0; y < rows; y++)
    {
      int rowSum = 0;
      float rowBite = 0f;
      summed[(y + 1) * stride] = 0;
      summedBite[(y + 1) * stride] = 0f;
      for (int x = 0; x < cols; x++)
      {
        rowSum += cellCount[y * cols + x];
        rowBite += cellBite[y * cols + x];
        summed[(y + 1) * stride + x + 1] = summed[y * stride + x + 1] + rowSum;
        summedBite[(y + 1) * stride + x + 1] = summedBite[y * stride + x + 1] + rowBite;
      }
    }
  }

  /// <summary>How hard a fodder kind bites, a plain walker being 1 (0.4 to 3).</summary>
  private float Bite(int defId)
  {
    if (defId < 0) return 1f;
    if (defId >= defBite.Length) CacheDefs(defId);
    return defBite[defId];
  }

  /// <summary>Move speed of an enemy kind (from the definition table).</summary>
  public float SpeedOf(int defId)
  {
    if (defId < 0) return 200f;
    if (defId >= defSpeed.Length) CacheDefs(defId);
    return defSpeed[defId];
  }

  private void CacheDefs(int defId)
  {
    int n = Math.Max(defId + 1, Content.Enemies.Count);
    int old = defBite.Length;
    Array.Resize(ref defBite, n);
    Array.Resize(ref defSpeed, n);
    for (int i = old; i < n; i++)
    {
      var def = Content.Enemies.Get(i);
      // Relative to a plain walker (6 a second before the roster's bite scale).
      const float walker = 6f * FodderEnemies.BiteScale;
      float dps = def != null && def.ContactCooldown > 0f ? def.ContactDamage / def.ContactCooldown : walker;
      defBite[i] = Math.Clamp(dps / walker, 0.4f, 3f);
      defSpeed[i] = def?.MoveSpeed ?? 200f;
    }
  }

  private int CellOf(Vector2 p)
  {
    int x = Math.Clamp((int)(p.X / Cell), 0, cols - 1);
    int y = Math.Clamp((int)(p.Y / Cell), 0, rows - 1);
    return y * cols + x;
  }

  /// <summary>Enemies in the cells overlapping the square of half size <paramref name="half"/> around <paramref name="center"/> (O(1), cell resolution).</summary>
  public int CountBox(Vector2 center, float half)
  {
    if (Tick < 0) return 0;
    int x0 = Math.Clamp((int)((center.X - half) / Cell), 0, cols - 1);
    int x1 = Math.Clamp((int)((center.X + half) / Cell), 0, cols - 1);
    int y0 = Math.Clamp((int)((center.Y - half) / Cell), 0, rows - 1);
    int y1 = Math.Clamp((int)((center.Y + half) / Cell), 0, rows - 1);
    if (center.X + half < 0f || center.Y + half < 0f || center.X - half > cols * Cell || center.Y - half > rows * Cell) return 0;
    int stride = cols + 1;
    return summed[(y1 + 1) * stride + x1 + 1] - summed[y0 * stride + x1 + 1] - summed[(y1 + 1) * stride + x0] + summed[y0 * stride + x0];
  }

  /// <summary>Box count scaled to a circle's area: a quick estimate of the enemies within <paramref name="radius"/>.</summary>
  public float EstimateCircle(Vector2 center, float radius)
  {
    // Snap the box to whole cells so the estimate does not jump as the centre slides.
    float half = MathF.Max(radius, Cell * 0.5f);
    int count = CountBox(center, half * 0.886f);
    return count;
  }

  /// <summary>
  /// Visits every enemy whose centre lies within <paramref name="radius"/> of <paramref name="center"/>
  /// (exact; cost = cells under the circle plus their enemies). Returns the count and their mean position.
  /// </summary>
  public int CountCircle(Snapshot snap, Vector2 center, float radius, out Vector2 mean, bool skipSpawning = false)
  {
    mean = center;
    if (Tick < 0) return 0;
    int x0 = Math.Clamp((int)((center.X - radius) / Cell), 0, cols - 1);
    int x1 = Math.Clamp((int)((center.X + radius) / Cell), 0, cols - 1);
    int y0 = Math.Clamp((int)((center.Y - radius) / Cell), 0, rows - 1);
    int y1 = Math.Clamp((int)((center.Y + radius) / Cell), 0, rows - 1);
    float r2 = radius * radius;
    int n = 0;
    Vector2 sum = Vector2.Zero;
    for (int y = y0; y <= y1; y++)
      for (int x = x0; x <= x1; x++)
      {
        int cell = y * cols + x;
        for (int k = cellStart[cell]; k < cellStart[cell + 1]; k++)
        {
          ref readonly var u = ref snap.Units[items[k]];
          if (skipSpawning && u.Action == UnitAction.Spawning) continue;
          if (Vector2.DistanceSquared(u.Position, center) > r2) continue;
          n++;
          sum += u.Position;
        }
      }
    if (n > 0) mean = sum / n;
    return n;
  }

  public int CountCircle(Snapshot snap, Vector2 center, float radius) => CountCircle(snap, center, radius, out _);

  /// <summary>
  /// Enemies within <paramref name="radius"/> of <paramref name="center"/> counted per sector
  /// (<paramref name="sectors"/> equal slices starting along +X). Returns the total.
  /// </summary>
  public int Sectors(Snapshot snap, Vector2 center, float radius, Span<int> sectors)
  {
    sectors.Clear();
    if (Tick < 0) return 0;
    int x0 = Math.Clamp((int)((center.X - radius) / Cell), 0, cols - 1);
    int x1 = Math.Clamp((int)((center.X + radius) / Cell), 0, cols - 1);
    int y0 = Math.Clamp((int)((center.Y - radius) / Cell), 0, rows - 1);
    int y1 = Math.Clamp((int)((center.Y + radius) / Cell), 0, rows - 1);
    float r2 = radius * radius;
    int n = 0;
    float scale = sectors.Length / MathF.Tau;
    for (int y = y0; y <= y1; y++)
      for (int x = x0; x <= x1; x++)
      {
        int cell = y * cols + x;
        for (int k = cellStart[cell]; k < cellStart[cell + 1]; k++)
        {
          ref readonly var u = ref snap.Units[items[k]];
          var d = u.Position - center;
          if (d.LengthSquared() > r2) continue;
          float a = MathF.Atan2(d.Y, d.X);
          if (a < 0f) a += MathF.Tau;
          int s = Math.Min(sectors.Length - 1, (int)(a * scale));
          sectors[s]++;
          n++;
        }
      }
    return n;
  }

  /// <summary>
  /// The enemy whose edge is nearest <paramref name="p"/> within <paramref name="maxDistance"/>
  /// (ring search outwards over the cells). Returns its index or -1; <paramref name="distance"/>
  /// is centre distance minus radius.
  /// </summary>
  public int Nearest(Snapshot snap, Vector2 p, float maxDistance, out float distance, bool skipSpawning = true)
  {
    distance = float.MaxValue;
    if (Tick < 0 || Enemies == 0) return -1;
    int best = -1;
    int cx = Math.Clamp((int)(p.X / Cell), 0, cols - 1);
    int cy = Math.Clamp((int)(p.Y / Cell), 0, rows - 1);
    int maxRing = Math.Min(Math.Max(cols, rows), (int)(maxDistance / Cell) + 2);
    for (int ring = 0; ring <= maxRing; ring++)
    {
      // Everything in later rings is at least (ring - 1) cells away (minus the biggest radius).
      if (best >= 0 && (ring - 1) * Cell - SimConst.MaxFodderRadius * 2f > distance) break;
      for (int y = cy - ring; y <= cy + ring; y++)
      {
        if (y < 0 || y >= rows) continue;
        bool edgeRow = y == cy - ring || y == cy + ring;
        int step = edgeRow ? 1 : Math.Max(1, ring * 2);
        for (int x = cx - ring; x <= cx + ring; x += step)
        {
          if (x < 0 || x >= cols) continue;
          int cell = y * cols + x;
          for (int k = cellStart[cell]; k < cellStart[cell + 1]; k++)
          {
            int index = items[k];
            ref readonly var u = ref snap.Units[index];
            if (skipSpawning && u.Action == UnitAction.Spawning) continue;
            float d = Vector2.Distance(p, u.Position) - u.Radius;
            if (d >= distance) continue;
            distance = d;
            best = index;
          }
        }
      }
    }
    if (distance > maxDistance) return -1;
    return best;
  }

  /// <summary>
  /// How much crowd presses on a point: nested box counts weighted by closeness (cheap, O(1)).
  /// About 1 per enemy in contact reach, falling off to ~0.1 per enemy 450 away.
  /// </summary>
  public float Threat(Vector2 p)
  {
    if (Tick < 0 || Enemies == 0) return 0f;
    return BiteBox(p, 110f) * 1f + BiteBox(p, 250f) * 0.35f + BiteBox(p, 450f) * 0.1f;
  }

  /// <summary>Bite weight in the cells overlapping a square (like <see cref="CountBox"/>, weighted by how hard each enemy bites).</summary>
  public float BiteBox(Vector2 center, float half)
  {
    if (center.X + half < 0f || center.Y + half < 0f || center.X - half > cols * Cell || center.Y - half > rows * Cell) return 0f;
    int x0 = Math.Clamp((int)((center.X - half) / Cell), 0, cols - 1);
    int x1 = Math.Clamp((int)((center.X + half) / Cell), 0, cols - 1);
    int y0 = Math.Clamp((int)((center.Y - half) / Cell), 0, rows - 1);
    int y1 = Math.Clamp((int)((center.Y + half) / Cell), 0, rows - 1);
    int stride = cols + 1;
    return summedBite[(y1 + 1) * stride + x1 + 1] - summedBite[y0 * stride + x1 + 1] - summedBite[(y1 + 1) * stride + x0] + summedBite[y0 * stride + x0];
  }
}
