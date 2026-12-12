using System;
using System.Numerics;

namespace LabGame.Sim;

// The lean path of rank-Fodder enemies (hordes).
//
// Fodder are ordinary Units (every way of hurting, slowing, killing or crediting works on them
// unchanged) with their own per-tick update instead of a brain:
//  * Ids are SimConst.FodderIdBase + slot. Slots are dense, handed out lowest first, and a freed
//    slot is quarantined for SimConst.FodderIdQuarantineTicks before reuse, so an id never names
//    two different enemies within two seconds.
//  * Steering comes from one shared HordeField (nearest hero or summon by path, direct line when
//    nothing is in the way, the field's downhill direction otherwise); taunts override it.
//  * Touching the target hits it on the fodder's own cooldown (no telegraph). Every unit fodder
//    attack has a token bucket of ContactSlots(radius) hits that refills in ContactRefillSeconds,
//    which bounds incoming contact hits by geometry (see ContactSlots).
//  * Crowd separation runs on a fine grid over packed arrays, each overlapping pair once. A
//    fodder's next step loses its component toward the neighbours ahead of it, so a blocked
//    crowd stops pressing (no pile-up) and the rest flows around it.
//  * Heroes are never pushed: overlapping fodder are put back on their edge, and the number
//    within biting reach slows the hero (CrowdSlow, folded into its replicated move speed).
//    Dashes and blinks pass through.
public sealed partial class World
{
  /// <summary>Move speed lost per fodder within biting reach of a hero, and the most a crowd can take.</summary>
  public const float CrowdSlowPerFodder = 0.04f;
  public const float CrowdSlowCap = 0.4f;
  /// <summary>Seconds for a target's contact token bucket to refill completely.</summary>
  public const float ContactRefillSeconds = 1f;
  /// <summary>Least ticks between rebuilds of the horde field while targets move (at once when the set of targets changes).</summary>
  public const int HordeFieldRebuildTicks = 3;
  private const float FodderCell = 2f * SimConst.MaxFodderRadius;
  /// <summary>Fodder this far beyond a hero's edge (or their contact reach, if shorter) hold it back.</summary>
  private const float MaxHoldReach = 16f;

  // Slot bookkeeping, all sized alike: free and quarantined slots never outnumber the slots, so
  // nothing grows except when the horde reaches a new peak size.
  private Unit?[] fodderSlots = new Unit?[256];
  private int fodderHigh;
  private int fodderLive;
  private int[] freeSlots = new int[256];
  private int freeSlotCount;
  private int[] quarantineSlot = new int[256];
  private int[] quarantineTick = new int[256];
  private int quarantineHead, quarantineCount;
  private readonly HordeField hordeField = new();

  // Separation scratch (packed per tick).
  private Unit[] sepUnit = new Unit[256];
  private float[] sepX = new float[256], sepY = new float[256], sepR = new float[256], sepM = new float[256];
  private float[] sepPx = new float[256], sepPy = new float[256];
  private float[] sepFx = new float[256], sepFy = new float[256], sepBx = new float[256], sepBy = new float[256];
  private int[] sepOrder = new int[256];
  private int[] sepCellStart = new int[1], sepCellCount = new int[1];
  private int[] sepCellOf = new int[256];

  /// <summary>Living fodder enemies (removed at the end of the tick they die in).</summary>
  public int FodderCount => fodderLive;
  /// <summary>Fodder slots in use or quarantined so far (an upper bound for <see cref="FodderInSlot"/>).</summary>
  public int FodderSlotCount => fodderHigh;
  /// <summary>The fodder enemy in a slot (id = <see cref="SimConst.FodderIdBase"/> + slot), or null.</summary>
  public Unit? FodderInSlot(int slot) => (uint)slot < (uint)fodderHigh ? fodderSlots[slot] : null;

  /// <summary>
  /// Contact hits a unit of this radius can take per <see cref="ContactRefillSeconds"/>: the number
  /// of the smallest fodder that fit side by side around it, floor(pi (r + r_min) / r_min).
  /// Over any T seconds it takes at most slots * (1 + T / ContactRefillSeconds) contact hits.
  /// </summary>
  public static int ContactSlots(float radius) =>
    Math.Max(1, (int)(MathF.PI * (radius + SimConst.MinFodderRadius) / SimConst.MinFodderRadius));

  // ---- Slots ----

  private Unit AllocateFodder()
  {
    // Quarantined slots that have waited long enough become free again.
    while (quarantineCount > 0 && Tick - quarantineTick[quarantineHead] >= SimConst.FodderIdQuarantineTicks)
    {
      PushFreeSlot(quarantineSlot[quarantineHead]);
      quarantineHead = (quarantineHead + 1) % quarantineSlot.Length;
      quarantineCount--;
    }
    int slot;
    if (freeSlotCount > 0) slot = PopFreeSlot();
    else
    {
      slot = fodderHigh++;
      if (slot >= fodderSlots.Length) GrowFodderSlots();
    }
    var u = unitPool.Count > 0 ? unitPool.Pop() : new Unit();
    u.Reset();
    u.Id = SimConst.FodderIdBase + slot;
    u.FodderSlot = slot;
    u.Active = true;
    units.Add(u);
    fodderSlots[slot] = u;
    fodderLive++;
    return u;
  }

  private void GrowFodderSlots()
  {
    int size = fodderSlots.Length * 2;
    Array.Resize(ref fodderSlots, size);
    Array.Resize(ref freeSlots, size);
    // Lists whose peak follows the crowd size grow here, not one doubling at a time in later
    // ticks (a query result can hold every unit; nested queries stack in the scratch list).
    units.EnsureCapacity(size + 512);
    grid.EnsureCapacity(size + 512);
    scratch.EnsureCapacity(2 * (size + 512));
    unitPool.EnsureCapacity(size + 512);
    // The quarantine ring is unrolled so its head is at 0.
    var slots = new int[size];
    var ticks = new int[size];
    for (int i = 0; i < quarantineCount; i++)
    {
      int k = (quarantineHead + i) % quarantineSlot.Length;
      slots[i] = quarantineSlot[k];
      ticks[i] = quarantineTick[k];
    }
    quarantineSlot = slots;
    quarantineTick = ticks;
    quarantineHead = 0;
  }

  private void ReleaseFodderSlot(Unit u)
  {
    int slot = u.FodderSlot;
    if ((uint)slot >= (uint)fodderHigh || fodderSlots[slot] != u) return;
    fodderSlots[slot] = null;
    fodderLive--;
    int tail = (quarantineHead + quarantineCount) % quarantineSlot.Length;
    quarantineSlot[tail] = slot;
    quarantineTick[tail] = Tick;
    quarantineCount++;
  }

  private void PushFreeSlot(int slot)
  {
    int i = freeSlotCount++;
    freeSlots[i] = slot;
    while (i > 0)
    {
      int parent = (i - 1) >> 1;
      if (freeSlots[parent] <= freeSlots[i]) break;
      (freeSlots[parent], freeSlots[i]) = (freeSlots[i], freeSlots[parent]);
      i = parent;
    }
  }

  private int PopFreeSlot()
  {
    int top = freeSlots[0];
    freeSlots[0] = freeSlots[--freeSlotCount];
    int i = 0;
    while (true)
    {
      int l = i * 2 + 1, r = l + 1, m = i;
      if (l < freeSlotCount && freeSlots[l] < freeSlots[m]) m = l;
      if (r < freeSlotCount && freeSlots[r] < freeSlots[m]) m = r;
      if (m == i) break;
      (freeSlots[m], freeSlots[i]) = (freeSlots[i], freeSlots[m]);
      i = m;
    }
    return top;
  }

  // ---- Field ----

  private void UpdateHordeField()
  {
    if (fodderLive == 0) return;
    if (hordeField.Grid != Room.Nav) hordeField.Bind(Room);
    var d = Director;
    bool changed = hordeField.SourcesChanged(playerSide, d.PriorityTargetId, d.PeelRange / NavGrid.CellSize);
    if (changed || hordeField.Age < 0) hordeField.Build();
    else if (++hordeField.Age >= HordeFieldRebuildTicks && hordeField.SourcesMoved()) hordeField.Build();
  }

  // ---- Per fodder ----

  private void UpdateFodder(Unit u, float dt)
  {
    if (u.LifeLeft > 0f)
    {
      u.LifeLeft -= dt;
      if (u.LifeLeft <= 0f)
      {
        Kill(u, null, -1, default, quiet: true);
        return;
      }
    }
    // AiTimer is the contact cooldown.
    if (u.AiTimer > 0f) u.AiTimer -= dt;
    u.Moving = false;
    if (u.ForcedTime > 0f)
    {
      UpdateForcedMovement(u, dt);
      return;
    }
    if (u.StatusMask != 0 && u.IsStunned) return;

    var target = FodderTarget(u, out int cell);
    if (target == null) return;
    var def = u.EnemyDef!;
    var to = target.Position - u.Position;
    float d2 = to.LengthSquared();
    float touch = u.Radius + target.Radius + def.ContactReach;
    float dist = MathF.Sqrt(d2);
    if (d2 <= touch * touch)
    {
      if (dist > 1e-3f) u.Facing = to / dist;
      if (u.AiTimer <= 0f) ContactHit(u, target, def);
      return;
    }

    Vector2 dir;
    if (cell < 0 || hordeField.DirectAt(cell) || dist < 2.5f * NavGrid.CellSize)
    {
      dir = to / dist;
      // Near the target, lean sideways (half one way, half the other) so the crowd wraps around
      // it instead of queueing behind the front row.
      if (dist < touch * 3f)
      {
        float side = (u.FodderSlot & 1) == 0 ? 0.45f : -0.45f;
        dir = Vector2.Normalize(dir + MathX.Perp(dir) * side);
      }
    }
    else
    {
      dir = hordeField.DirectionAt(cell);
      if (dir == Vector2.Zero) dir = to / dist;
    }
    u.Facing = dir;
    if (u.StatusMask != 0 && u.Has(StatusType.Root)) return;
    // Do not walk into the fodder ahead (found by last tick's separation): keep only the part of
    // the step that slides past them. A blocked crowd stops pressing instead of piling up, and
    // the rest flows around it.
    var block = u.CrowdBlock;
    float block2 = block.LengthSquared();
    if (block2 > 1e-6f)
    {
      var n = block / MathF.Sqrt(block2);
      float into = Vector2.Dot(dir, n);
      if (into > 0f) dir -= n * into;
    }
    float speed = u.StatusMask == 0 ? u.BaseMoveSpeed : EffectiveMoveSpeed(u);
    u.Position = PlaceFodder(u.Position + dir * (speed * dt), u.Radius);
    u.Moving = true;
  }

  /// <summary>Keeps a fodder position out of walls; obstacles are only tested in cells near them.</summary>
  private Vector2 PlaceFodder(Vector2 p, float radius)
  {
    if (Room.Obstacles.Length == 0) return Room.ClampToBounds(p, radius);
    if (hordeField.Grid == Room.Nav && !hordeField.NearObstacle(Room.Nav.CellOf(p))) return Room.ClampToBounds(p, radius);
    return Room.Resolve(p, radius);
  }

  /// <summary>
  /// The unit a fodder enemy goes for: its taunter, else the horde field's target for its cell
  /// (<paramref name="cell"/> is -1 when the field is not built for this room yet).
  /// </summary>
  private Unit? FodderTarget(Unit u, out int cell)
  {
    bool ready = hordeField.Age >= 0 && hordeField.Grid == Room.Nav;
    cell = ready ? Room.Nav.CellOf(u.Position) : -1;
    if (u.StatusMask != 0 && u.Has(StatusType.Taunt))
    {
      var taunter = GetUnit(u.StatusSource[(int)StatusType.Taunt]);
      if (taunter != null && taunter.Targetable) return taunter;
    }
    if (ready)
    {
      int s = hordeField.SourceAt(cell);
      if (s >= 0 && s < hordeField.SourceCount)
      {
        var t = hordeField.Sources[s];
        if (t.Targetable) return t;
      }
    }
    return NearestOf(playerSide, u.Position, float.MaxValue, 0);
  }

  private void ContactHit(Unit u, Unit target, EnemyDef def)
  {
    if (!TakeContactToken(target)) return;
    u.AiTimer = def.ContactCooldown * u.CooldownScale;
    var hit = new HitSpec
    {
      Damage = def.ContactDamage * u.DamageScale,
      Type = def.ContactDamageType,
      Flags = HitFlags.NoCrit,
      SourceId = u.Id,
      SourcePlayer = -1,
      SourceTeam = Team.Enemies,
      AbilityId = -1,
      KnockOrigin = u.Position,
    };
    ApplyHit(target, in hit, u);
  }

  private bool TakeContactToken(Unit t)
  {
    int slots = ContactSlots(t.Radius);
    if (t.ContactTick < 0) t.ContactTokens = slots;
    else if (t.ContactTick != Tick)
      t.ContactTokens = MathF.Min(slots, t.ContactTokens + (Tick - t.ContactTick) * SimConst.TickSeconds * slots / ContactRefillSeconds);
    t.ContactTick = Tick;
    if (t.ContactTokens < 1f) return false;
    t.ContactTokens -= 1f;
    return true;
  }

  // ---- Crowd separation ----

  private void SeparateFodder()
  {
    int n = 0;
    for (int s = 0; s < fodderHigh; s++)
    {
      var u = fodderSlots[s];
      if (u == null || u.Dead) continue;
      if (n == sepUnit.Length) GrowSeparation();
      sepUnit[n] = u;
      sepX[n] = u.Position.X;
      sepY[n] = u.Position.Y;
      sepR[n] = u.Radius;
      sepM[n] = u.Mass;
      sepFx[n] = u.Moving ? u.Facing.X : 0f;
      sepFy[n] = u.Moving ? u.Facing.Y : 0f;
      n++;
    }
    if (n == 0)
    {
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i].Hero;
        if (h == null) continue;
        h.CrowdCount = 0;
        h.CrowdSlow = 0f;
      }
      return;
    }

    // Counting sort into the fine grid (cells at least one fodder diameter wide).
    int cols = Math.Max(1, (int)MathF.Ceiling(Room.Width / FodderCell));
    int rows = Math.Max(1, (int)MathF.Ceiling(Room.Height / FodderCell));
    int cells = cols * rows;
    if (sepCellCount.Length < cells)
    {
      sepCellCount = new int[cells];
      sepCellStart = new int[cells + 1];
    }
    var cellCount = sepCellCount;
    var cellStart = sepCellStart;
    var cellOf = sepCellOf;
    var xs = sepX;
    var ys = sepY;
    Array.Clear(cellCount, 0, cells);
    for (int i = 0; i < n; i++)
    {
      int cx = Math.Clamp((int)(xs[i] / FodderCell), 0, cols - 1);
      int cy = Math.Clamp((int)(ys[i] / FodderCell), 0, rows - 1);
      int c = cy * cols + cx;
      cellOf[i] = c;
      cellCount[c]++;
    }
    int sum = 0;
    for (int c = 0; c < cells; c++)
    {
      cellStart[c] = sum;
      sum += cellCount[c];
      cellCount[c] = 0;
    }
    cellStart[cells] = sum;
    var order = sepOrder;
    for (int i = 0; i < n; i++)
    {
      int c = cellOf[i];
      order[cellStart[c] + cellCount[c]++] = i;
    }

    var px = sepPx;
    var py = sepPy;
    Array.Clear(px, 0, n);
    Array.Clear(py, 0, n);
    Array.Clear(sepBx, 0, n);
    Array.Clear(sepBy, 0, n);

    // Each overlapping pair once: within a cell, then with the E, SW, S and SE neighbours.
    for (int cy = 0; cy < rows; cy++)
    {
      for (int cx = 0; cx < cols; cx++)
      {
        int c = cy * cols + cx;
        int start = cellStart[c], end = start + cellCount[c];
        for (int a = start; a < end; a++)
        {
          int i = order[a];
          for (int b = a + 1; b < end; b++) PushPair(i, order[b]);
          if (cx + 1 < cols) PushCell(i, c + 1);
          if (cy + 1 < rows)
          {
            int below = c + cols;
            if (cx > 0) PushCell(i, below - 1);
            PushCell(i, below);
            if (cx + 1 < cols) PushCell(i, below + 1);
          }
        }
      }
    }

    // The crowd's own push, at most 3/4 of a radius per tick; sepPx becomes the "moved" flag.
    for (int i = 0; i < n; i++)
    {
      float dx = px[i], dy = py[i];
      sepUnit[i].CrowdBlock = new Vector2(sepBx[i], sepBy[i]);
      if (dx == 0f && dy == 0f) continue;
      float len2 = dx * dx + dy * dy;
      float cap = sepR[i] * 0.75f;
      if (len2 > cap * cap)
      {
        float scale = cap / MathF.Sqrt(len2);
        dx *= scale;
        dy *= scale;
      }
      xs[i] += dx;
      ys[i] += dy;
      px[i] = 1f;
    }

    // Heroes are hard: never pushed, and overlapping fodder are put back on their edge (after the
    // crowd's push, so a crowd cannot press into a hero). Those within biting reach slow the hero.
    const float maxShift = 0.75f * SimConst.MaxFodderRadius;
    for (int k = 0; k < heroes.Count; k++)
    {
      var hero = heroes[k];
      var h = hero.Hero;
      if (h == null) continue;
      int touching = 0;
      if (hero.Active && !hero.Dead)
      {
        float hx = hero.Position.X, hy = hero.Position.Y;
        float reach = hero.Radius + SimConst.MaxFodderRadius + MaxHoldReach + maxShift;
        int x0 = Math.Clamp((int)((hx - reach) / FodderCell), 0, cols - 1);
        int x1 = Math.Clamp((int)((hx + reach) / FodderCell), 0, cols - 1);
        int y0 = Math.Clamp((int)((hy - reach) / FodderCell), 0, rows - 1);
        int y1 = Math.Clamp((int)((hy + reach) / FodderCell), 0, rows - 1);
        for (int y = y0; y <= y1; y++)
        {
          for (int x = x0; x <= x1; x++)
          {
            int c = y * cols + x;
            int end = cellStart[c] + cellCount[c];
            for (int a = cellStart[c]; a < end; a++)
            {
              int j = order[a];
              float dx = xs[j] - hx, dy = ys[j] - hy;
              float min = hero.Radius + sepR[j];
              float d2 = dx * dx + dy * dy;
              float touch = min + Math.Clamp(sepUnit[j].EnemyDef?.ContactReach ?? 1f, 1f, MaxHoldReach);
              if (d2 >= touch * touch) continue;
              touching++;
              if (d2 >= min * min) continue;
              float d = MathF.Sqrt(d2);
              float nx, ny;
              if (d > 1e-3f)
              {
                nx = dx / d;
                ny = dy / d;
              }
              else
              {
                var f = MathX.FromAngle((sepUnit[j].FodderSlot * 2.399f) % MathF.Tau);
                nx = f.X;
                ny = f.Y;
              }
              xs[j] = hx + nx * min;
              ys[j] = hy + ny * min;
              px[j] = 1f;
            }
          }
        }
      }
      h.CrowdCount = touching;
      h.CrowdSlow = MathF.Min(CrowdSlowCap, touching * CrowdSlowPerFodder);
    }

    for (int i = 0; i < n; i++)
    {
      if (px[i] == 0f) continue;
      var u = sepUnit[i];
      u.Position = PlaceFodder(new Vector2(xs[i], ys[i]), u.Radius);
    }
    Array.Clear(sepUnit, 0, n);
  }

  private void PushCell(int i, int cell)
  {
    int start = sepCellStart[cell], end = start + sepCellCount[cell];
    for (int b = start; b < end; b++) PushPair(i, sepOrder[b]);
  }

  /// <summary>Neighbours this close (beyond touching) ahead of a fodder block its way.</summary>
  private const float BlockMargin = 2f;
  /// <summary>Cosine between a fodder's heading and a neighbour for the neighbour to count as ahead.</summary>
  private const float BlockCos = 0.3f;

  private void PushPair(int i, int j)
  {
    float dx = sepX[i] - sepX[j], dy = sepY[i] - sepY[j];
    float min = sepR[i] + sepR[j];
    float reach = min + BlockMargin;
    float d2 = dx * dx + dy * dy;
    if (d2 >= reach * reach) return;
    float d = MathF.Sqrt(d2);
    if (d > 1e-3f)
    {
      // n points from j to i: j is ahead of i when i heads along -n, i is ahead of j when j heads along n.
      float ux = dx / d, uy = dy / d;
      if (-(sepFx[i] * ux + sepFy[i] * uy) > BlockCos)
      {
        sepBx[i] -= ux;
        sepBy[i] -= uy;
      }
      if (sepFx[j] * ux + sepFy[j] * uy > BlockCos)
      {
        sepBx[j] += ux;
        sepBy[j] += uy;
      }
    }
    if (d >= min) return;
    float nx, ny;
    if (d > 1e-3f)
    {
      nx = dx / d;
      ny = dy / d;
    }
    else
    {
      var f = MathX.FromAngle(((sepUnit[i].FodderSlot - sepUnit[j].FodderSlot) * 2.399f) % MathF.Tau);
      nx = f.X;
      ny = f.Y;
    }
    float overlap = (min - d) * 0.5f;
    float mi = sepM[i], mj = sepM[j];
    float total = mi + mj;
    float pi = overlap * (mj / total), pj = overlap * (mi / total);
    sepPx[i] += nx * pi;
    sepPy[i] += ny * pi;
    sepPx[j] -= nx * pj;
    sepPy[j] -= ny * pj;
  }

  private void GrowSeparation()
  {
    int size = sepUnit.Length * 2;
    Array.Resize(ref sepUnit, size);
    Array.Resize(ref sepX, size);
    Array.Resize(ref sepY, size);
    Array.Resize(ref sepR, size);
    Array.Resize(ref sepM, size);
    Array.Resize(ref sepPx, size);
    Array.Resize(ref sepPy, size);
    Array.Resize(ref sepFx, size);
    Array.Resize(ref sepFy, size);
    Array.Resize(ref sepBx, size);
    Array.Resize(ref sepBy, size);
    Array.Resize(ref sepOrder, size);
    Array.Resize(ref sepCellOf, size);
  }
}
