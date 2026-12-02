using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Xna.Framework;

namespace UntitledGemGame;

/// <summary>
/// Persistent index for loose gems. Structural changes run on the game thread;
/// fleet workers may query and atomically claim against that stable structure.
/// Claimed slots stay allocated for their animation, but leave the query lists.
/// </summary>
public sealed class GemSpatialIndex
{
  public readonly GemData[] Gems;
  private readonly float[] _collectionRadii;
  private readonly float[] _availableAt;
  // A conservative high-water mark keeps queries cheap when gems shrink or leave.
  private float _maxCollectionRadius;
  public readonly int[] _nextIndices;
  private readonly int[] _previousIndices;
  private readonly int[] _gemBuckets;
  private readonly int[] _freeIndices;
  private readonly bool[] _allocated;
  private int _freeCount;
  private int _nextSlot;
  private readonly float _cellSize, _inverseCellSize;
  // Int64's default hash XORs the two halves: regular (x,y) grids then collide
  // heavily along diagonals. Mix each coordinate before combining instead.
  private sealed class CellComparer : IEqualityComparer<long>
  {
    public bool Equals(long a, long b) => a == b;
    public int GetHashCode(long key) => unchecked((int)(key >> 32) * 73856093 ^ (int)key * 19349663);
  }
  private readonly Dictionary<long, int> _cells = new(new CellComparer());
  public int[] _bucketHeads;
  public int[] _bucketCounts;
  private double[] _sumX, _sumY;
  private ulong[] _bucketValues;
  private int[] _inboundHarvesters;
  private int[] _occupiedBuckets, _occupiedPositions;
  private int _occupiedCount;
  private int _cellCount;
  private readonly int[] _availableIndices, _availablePositions;
  public int AvailableCount { get; private set; }
  public int NumActiveGems { get; private set; }
  public int MaxCapacity => Gems.Length;
  public int AllocatedSlotCount => _nextSlot;
  private readonly int[] _slotVersions;
  public int SlotVersion(int index) => _slotVersions[index];
  public int _tableSize => _cellCount;
  public ReadOnlySpan<int> AvailableIndices => _availableIndices.AsSpan(0, AvailableCount);

  private int[] _weightedBuckets;
  private long[] _weights;
  private int _weightedCount;
  private long _totalWeight;
  private bool _weightsDirty = true;

  public GemSpatialIndex(int maxCapacity, float cellSize, int tableSize = 16384)
  {
    ArgumentOutOfRangeException.ThrowIfNegative(maxCapacity);
    if (!float.IsFinite(cellSize) || cellSize <= 0) throw new ArgumentOutOfRangeException(nameof(cellSize));
    _cellSize = cellSize;
    _inverseCellSize = 1f / cellSize;
    Gems = new GemData[maxCapacity];
    _slotVersions = new int[maxCapacity];
    _collectionRadii = new float[maxCapacity];
    _availableAt = new float[maxCapacity];
    _nextIndices = new int[maxCapacity];
    _previousIndices = new int[maxCapacity];
    _gemBuckets = new int[maxCapacity];
    _freeIndices = new int[maxCapacity];
    _allocated = new bool[maxCapacity];
    _availableIndices = new int[maxCapacity];
    _availablePositions = new int[maxCapacity];
    Array.Fill(_gemBuckets, -1);
    int size = Math.Max(4, tableSize);
    _bucketHeads = new int[size];
    Array.Fill(_bucketHeads, -1);
    _bucketCounts = new int[size];
    _sumX = new double[size];
    _sumY = new double[size];
    _bucketValues = new ulong[size];
    _inboundHarvesters = new int[size];
    _occupiedBuckets = new int[size];
    _occupiedPositions = new int[size];
    _weightedBuckets = new int[size];
    _weights = new long[size];
  }

  private static long CellKey(int x, int y) => ((long)x << 32) | (uint)y;
  private int Cell(float coordinate) => (int)MathF.Floor(coordinate * _inverseCellSize);

  private int GetOrAddBucket(float x, float y)
  {
    long key = CellKey(Cell(x), Cell(y));
    if (_cells.TryGetValue(key, out int bucket)) return bucket;
    bucket = _cellCount++;
    if (bucket == _bucketHeads.Length)
    {
      int size = checked(bucket * 2);
      Array.Resize(ref _bucketHeads, size);
      Array.Fill(_bucketHeads, -1, bucket, size - bucket);
      Array.Resize(ref _bucketCounts, size);
      Array.Resize(ref _sumX, size);
      Array.Resize(ref _sumY, size);
      Array.Resize(ref _bucketValues, size);
      Array.Resize(ref _inboundHarvesters, size);
      Array.Resize(ref _occupiedBuckets, size);
      Array.Resize(ref _occupiedPositions, size);
      Array.Resize(ref _weightedBuckets, size);
      Array.Resize(ref _weights, size);
    }
    _cells.Add(key, bucket);
    return bucket;
  }

  public int AddGem(int id, float x, float y, uint value, float collectionRadius = 0f, float availableAt = 0f)
  {
    if (_freeCount == 0 && _nextSlot == MaxCapacity) return -1;
    int index = _freeCount > 0 ? _freeIndices[--_freeCount] : _nextSlot++;
    ++_slotVersions[index];
    Gems[index] = new GemData { EntityId = id, X = x, Y = y, BaseValue = value, IsActive = true };
    _availableAt[index] = availableAt;
    SetCollectionRadius(index, collectionRadius);
    _allocated[index] = true;
    ++NumActiveGems;
    AddToQueries(index);
    return index;
  }

  private void AddToQueries(int index)
  {
    ref var gem = ref Gems[index];
    int bucket = GetOrAddBucket(gem.X, gem.Y);
    _gemBuckets[index] = bucket;
    _previousIndices[index] = -1;
    _nextIndices[index] = _bucketHeads[bucket];
    if (_bucketHeads[bucket] >= 0) _previousIndices[_bucketHeads[bucket]] = index;
    _bucketHeads[bucket] = index;
    if (_bucketCounts[bucket]++ == 0)
    {
      _occupiedPositions[bucket] = _occupiedCount;
      _occupiedBuckets[_occupiedCount++] = bucket;
    }
    _sumX[bucket] += gem.X;
    _sumY[bucket] += gem.Y;
    _bucketValues[bucket] += gem.BaseValue;
    _availablePositions[index] = AvailableCount;
    _availableIndices[AvailableCount++] = index;
    _weightsDirty = true;
  }

  public void RemoveFromQueries(int index)
  {
    if ((uint)index >= (uint)MaxCapacity) return;
    int bucket = _gemBuckets[index];
    if (bucket < 0) return;
    int previous = _previousIndices[index], next = _nextIndices[index];
    if (previous < 0) _bucketHeads[bucket] = next;
    else _nextIndices[previous] = next;
    if (next >= 0) _previousIndices[next] = previous;
    _gemBuckets[index] = -1;
    _sumX[bucket] -= Gems[index].X;
    _sumY[bucket] -= Gems[index].Y;
    _bucketValues[bucket] -= Gems[index].BaseValue;
    if (--_bucketCounts[bucket] == 0)
    {
      int movedBucket = _occupiedBuckets[--_occupiedCount];
      _occupiedBuckets[_occupiedPositions[bucket]] = movedBucket;
      _occupiedPositions[movedBucket] = _occupiedPositions[bucket];
      _sumX[bucket] = _sumY[bucket] = 0;
    }
    int movedIndex = _availableIndices[--AvailableCount];
    _availableIndices[_availablePositions[index]] = movedIndex;
    _availablePositions[movedIndex] = _availablePositions[index];
    _weightsDirty = true;
  }

  public void SetGemValue(int index, uint value)
  {
    ref var gem = ref Gems[index];
    int bucket = _gemBuckets[index];
    if (bucket >= 0)
      _bucketValues[bucket] = _bucketValues[bucket] - gem.BaseValue + value;
    gem.BaseValue = value;
  }

  public void RecycleIndex(int index)
  {
    if ((uint)index >= (uint)MaxCapacity || !_allocated[index]) return;
    RemoveFromQueries(index);
    Gems[index].IsActive = false;
    _availableAt[index] = 0f;
    _allocated[index] = false;
    _freeIndices[_freeCount++] = index;
    --NumActiveGems;
  }

  public void MoveGem(int index, float x, float y)
  {
    _availableAt[index] = 0f;
    ref var gem = ref Gems[index];
    if (gem.X == x && gem.Y == y) return;
    int bucket = _gemBuckets[index];
    bool indexed = bucket >= 0;
    // Most moves stay inside the gem's cell; compare cells before looking the bucket up.
    if (indexed && (Cell(x) == Cell(gem.X) && Cell(y) == Cell(gem.Y) || GetOrAddBucket(x, y) == bucket))
    {
      _sumX[bucket] += (double)x - gem.X;
      _sumY[bucket] += (double)y - gem.Y;
      gem.X = x;
      gem.Y = y;
      return;
    }
    if (indexed) RemoveFromQueries(index);
    gem.X = x;
    gem.Y = y;
    if (indexed) AddToQueries(index);
  }

  public float CollectionRadius(int index) => _collectionRadii[index];

  public bool IsAvailable(int index) => Gems[index].IsActive && Gems[index].ClaimState == 0
    && (float)Entities.Gem.FlightClock >= _availableAt[index];

  // Claim on a worker, unlink on the main thread after workers have joined.
  public bool TryClaim(int index) => IsAvailable(index)
    && Interlocked.CompareExchange(ref Gems[index].ClaimState, 1, 0) == 0;

  public void ReleaseClaim(int index)
  {
    if (!_allocated[index] || !Gems[index].IsActive) return;
    Gems[index].ClaimState = 0;
    if (_gemBuckets[index] < 0) AddToQueries(index);
  }

  public void ReserveBucket(int bucket)
  {
    if ((uint)bucket < (uint)_cellCount) Interlocked.Increment(ref _inboundHarvesters[bucket]);
  }

  public void ReleaseBucket(int bucket)
  {
    if ((uint)bucket >= (uint)_cellCount) return;
    int count;
    do { count = Volatile.Read(ref _inboundHarvesters[bucket]); }
    while (count > 0 && Interlocked.CompareExchange(ref _inboundHarvesters[bucket], count - 1, count) != count);
  }

  public int GetRandomActiveGemIndex(Random random)
  {
    if (AvailableCount == 0) return -1;
    int start = random.Next(AvailableCount);
    for (int i = 0; i < AvailableCount; ++i)
    {
      int index = _availableIndices[(start + i) % AvailableCount];
      if (IsAvailable(index)) return index;
    }
    return -1;
  }

  public void GetActiveGems(int maxGems, int[] buffer, out int count)
  {
    count = 0;
    int limit = Math.Min(maxGems, buffer.Length);
    for (int i = 0; i < AvailableCount && count < limit; ++i)
    {
      int index = _availableIndices[i];
      if (IsAvailable(index)) buffer[count++] = index;
    }
  }

  // Fills buffer with different available gems picked evenly from the whole index, wherever
  // they lie, and returns how many it found. A partial shuffle of the available list, so the
  // cost follows the number asked for. Game thread only: it reorders that list.
  public int SampleAvailable(Random random, Span<int> buffer)
  {
    int found = 0;
    for (int i = 0; i < AvailableCount && found < buffer.Length; ++i)
    {
      int j = random.Next(i, AvailableCount);
      int index = _availableIndices[j], displaced = _availableIndices[i];
      _availableIndices[j] = displaced;
      _availablePositions[displaced] = j;
      _availableIndices[i] = index;
      _availablePositions[index] = i;
      if (IsAvailable(index)) buffer[found++] = index;
    }
    return found;
  }

  // Allocation-free rectangle traversal, with no fixed candidate buffer or density limit.
  public QueryEnumerator Query(float x, float y, float halfWidth, float halfHeight)
    => new(this, x - halfWidth, y - halfHeight, x + halfWidth, y + halfHeight);

  // Cursor overlap needs candidates beyond the ring's center range. The stored
  // radius bounds each sprite half-extent; sqrt(2) also covers rotated quads.
  // The caller then tests the actual visible sprite bounds.
  public QueryEnumerator QueryClickCandidates(float x, float y, float radius)
  {
    float reach = radius + _maxCollectionRadius * MathF.Sqrt(2f);
    return Query(x, y, reach, reach);
  }

  // The available gems nearest a point, nearest first, among those centered within radius:
  // fills indices and distancesSquared with up to count of them and returns how many. Cells
  // are walked in square rings outward from the point's own, and the walk ends once nothing
  // unvisited can be nearer, so the cost follows the count asked for, not the radius or how
  // many gems lie in it. Each gem looked at spends one of budget; when it runs out the walk
  // stops with the nearest found so far, which come from the nearest cells.
  public int QueryNearest(float x, float y, float radius, int[] indices, float[] distancesSquared, int count,
    ref int budget)
  {
    count = Math.Min(count, Math.Min(indices.Length, distancesSquared.Length));
    if (count <= 0 || !(radius >= 0)) return 0;
    int centerX = Cell(x), centerY = Cell(y);
    // From the point to the nearest edge of its own cell: whatever lies outside the rings
    // walked so far is at least this far away, plus a cell for every ring past the first.
    float inset = Math.Max(0f, MathF.Min(
      MathF.Min(x - centerX * _cellSize, (centerX + 1) * _cellSize - x),
      MathF.Min(y - centerY * _cellSize, (centerY + 1) * _cellSize - y)));
    float radiusSquared = radius * radius;
    int found = 0;
    for (int ring = 0; budget > 0; ++ring)
    {
      if (ring > 0)
      {
        float clear = inset + (ring - 1) * _cellSize;
        if (clear > radius || (found == count && distancesSquared[found - 1] <= clear * clear)) break;
      }
      for (int cellY = centerY - ring; cellY <= centerY + ring; ++cellY)
      {
        // The ring's top and bottom rows are whole; between them only its two sides.
        int step = ring == 0 || cellY == centerY - ring || cellY == centerY + ring ? 1 : ring * 2;
        float gapY = Math.Max(0f, Math.Max(cellY * _cellSize - y, y - (cellY + 1) * _cellSize));
        for (int cellX = centerX - ring; cellX <= centerX + ring; cellX += step)
        {
          float gapX = Math.Max(0f, Math.Max(cellX * _cellSize - x, x - (cellX + 1) * _cellSize));
          float cellDistance = gapX * gapX + gapY * gapY;
          if (cellDistance > radiusSquared || (found == count && cellDistance >= distancesSquared[found - 1])
            || !_cells.TryGetValue(CellKey(cellX, cellY), out int bucket)) continue;
          for (int index = _bucketHeads[bucket]; index >= 0; index = _nextIndices[index])
          {
            if (--budget < 0) return found;
            if (!IsAvailable(index)) continue;
            float dx = Gems[index].X - x, dy = Gems[index].Y - y;
            float distance = dx * dx + dy * dy;
            if (distance > radiusSquared || (found == count && distance >= distancesSquared[found - 1])) continue;
            int at = Math.Min(found, count - 1);
            for (; at > 0 && distancesSquared[at - 1] > distance; --at)
            {
              indices[at] = indices[at - 1];
              distancesSquared[at] = distancesSquared[at - 1];
            }
            indices[at] = index;
            distancesSquared[at] = distance;
            if (found < count) ++found;
          }
        }
      }
    }
    return found;
  }

  // Update on the game thread before fleet workers query the index.
  public void SetCollectionRadius(int index, float radius)
  {
    _collectionRadii[index] = radius;
    _maxCollectionRadius = MathF.Max(_maxCollectionRadius, radius);
  }

  public CollectionQueryEnumerator QueryCollection(float x, float y, float radius)
    => new(this, x, y, radius);

  public struct CollectionQueryEnumerator
  {
    private readonly GemSpatialIndex _grid;
    private readonly float _x, _y, _radius;
    private QueryEnumerator _candidates;
    public int Current => _candidates.Current;

    internal CollectionQueryEnumerator(GemSpatialIndex grid, float x, float y, float radius)
    {
      _grid = grid;
      _x = x; _y = y; _radius = radius;
      float searchRadius = radius + grid._maxCollectionRadius;
      _candidates = grid.Query(x, y, searchRadius, searchRadius);
    }

    public CollectionQueryEnumerator GetEnumerator() => this;

    public bool MoveNext()
    {
      while (_candidates.MoveNext())
      {
        ref var gem = ref _grid.Gems[Current];
        float dx = gem.X - _x, dy = gem.Y - _y;
        float reach = _radius + _grid._collectionRadii[Current];
        if (dx * dx + dy * dy <= reach * reach) return true;
      }
      return false;
    }
  }

  public struct QueryEnumerator
  {
    private readonly GemSpatialIndex _grid;
    private readonly float _minX, _minY, _maxX, _maxY;
    private readonly int _firstX, _lastX, _lastY;
    private int _x, _y, _next;
    public int Current { get; private set; }
    internal QueryEnumerator(GemSpatialIndex grid, float minX, float minY, float maxX, float maxY)
    {
      _grid = grid;
      _minX = minX; _minY = minY; _maxX = maxX; _maxY = maxY;
      _firstX = grid.Cell(minX); _lastX = grid.Cell(maxX); _lastY = grid.Cell(maxY);
      _x = _firstX; _y = grid.Cell(minY); _next = -1;
      Current = -1;
    }
    public QueryEnumerator GetEnumerator() => this;
    public bool MoveNext()
    {
      while (true)
      {
        while (_next >= 0)
        {
          int index = _next;
          _next = _grid._nextIndices[index];
          ref var gem = ref _grid.Gems[index];
          if (_grid.IsAvailable(index)
            && gem.X >= _minX && gem.X <= _maxX && gem.Y >= _minY && gem.Y <= _maxY)
          { Current = index; return true; }
        }
        if (_y > _lastY) return false;
        if (_grid._cells.TryGetValue(CellKey(_x, _y), out int bucket)) _next = _grid._bucketHeads[bucket];
        if (++_x > _lastX) { _x = _firstX; ++_y; }
      }
    }
  }

  public void QueryNearbyIndices(float x, float y, float radius, int[] buffer, out int count)
  {
    count = 0;
    foreach (int index in Query(x, y, radius, radius))
    {
      if (count == buffer.Length) break;
      buffer[count++] = index;
    }
  }

  public void GetDenseBuckets(int minimum, int[] buffer, out int count)
  {
    count = 0;
    for (int i = 0; i < _occupiedCount && count < buffer.Length; ++i)
    {
      int bucket = _occupiedBuckets[i];
      if (_bucketCounts[bucket] >= minimum) buffer[count++] = bucket;
    }
  }

  // Called on the main thread before fleet queries. No gem scan or rebuild.
  public void PrepareQueries()
  {
    if (!_weightsDirty) return;
    _weightedCount = 0;
    _totalWeight = 0;
    for (int i = 0; i < _occupiedCount; ++i)
    {
      int bucket = _occupiedBuckets[i], count = _bucketCounts[bucket];
      if (count < 3) continue;
      _totalWeight += (long)count * count;
      _weightedBuckets[_weightedCount] = bucket;
      _weights[_weightedCount++] = _totalWeight;
    }
    _weightsDirty = false;
  }

  private Vector2 Centroid(int bucket) => new((float)(_sumX[bucket] / _bucketCounts[bucket]),
    (float)(_sumY[bucket] / _bucketCounts[bucket]));

  public bool TryGetWeightedClusterPosition(Random random, out Vector2 target, int minGems = 3)
  {
    target = Vector2.Zero;
    if (_totalWeight == 0) return false;
    long roll = random.NextInt64(_totalWeight);
    int low = 0, high = _weightedCount - 1;
    while (low < high)
    {
      int mid = (low + high) / 2;
      if (_weights[mid] <= roll) low = mid + 1;
      else high = mid;
    }
    int bucket = _weightedBuckets[low];
    if (_bucketCounts[bucket] < minGems) return false;
    target = Centroid(bucket);
    return true;
  }

  public bool TryGetBestScoringClusterPosition(Vector2 position, out Vector2 target,
    out int selectedBucket, int minGems = 3, float minSearchRadius = 40f)
  {
    target = Vector2.Zero;
    selectedBucket = -1;
    double bestScore = -1;
    float minSquared = minSearchRadius * minSearchRadius;
    for (int i = 0; i < _occupiedCount; ++i)
    {
      int bucket = _occupiedBuckets[i], count = _bucketCounts[bucket];
      if (count < minGems) continue;
      float distanceSquared = Vector2.DistanceSquared(position, Centroid(bucket));
      if (distanceSquared < minSquared) continue;
      // Compare squared scores to avoid a square root/division for every cell.
      // Values are promoted before multiplying, including maximum-value piles.
      double value = _bucketValues[bucket];
      double valueSquared = value * value;
      double reservation = 1.0 + Volatile.Read(ref _inboundHarvesters[bucket]);
      double denominator = Math.Max(1, distanceSquared) * reservation * reservation;
      double numerator = valueSquared * valueSquared;
      if (numerator > bestScore * denominator && HasAvailableGem(bucket))
      {
        bestScore = numerator / denominator;
        selectedBucket = bucket;
      }
    }
    if (selectedBucket < 0)
      return minSearchRadius > 0 && TryGetBestScoringClusterPosition(position, out target,
        out selectedBucket, minGems, 0);
    float closest = float.MaxValue;
    for (int index = _bucketHeads[selectedBucket]; index >= 0; index = _nextIndices[index])
    {
      if (!IsAvailable(index)) continue;
      ref var gem = ref Gems[index];
      var candidate = new Vector2(gem.X, gem.Y);
      float distance = Vector2.DistanceSquared(position, candidate);
      if (distance < closest) { closest = distance; target = candidate; }
    }
    return closest < float.MaxValue;
  }

  private bool HasAvailableGem(int bucket)
  {
    for (int index = _bucketHeads[bucket]; index >= 0; index = _nextIndices[index])
      if (IsAvailable(index)) return true;
    return false;
  }
}
