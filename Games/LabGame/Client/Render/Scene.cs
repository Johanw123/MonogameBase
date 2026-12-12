using System;
using System.Collections.Generic;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>A unit as drawn this frame: the latest state plus interpolated placement and client-side feedback.</summary>
public struct UnitView
{
  public UnitState S;
  public NVector2 Pos;
  /// <summary>Position in the previous snapshot (motion streaks).</summary>
  public NVector2 PrevPos;
  public float Facing;
  /// <summary>Overall opacity (spawn-in, fade-out of removed units).</summary>
  public float Alpha;
  /// <summary>1 right after a hit, fading to 0.</summary>
  public float Flash;
  public NVector2 Recoil;
  /// <summary>Hp the bar's trailing segment shows (drops a moment after the hit).</summary>
  public float TrailHp;
  /// <summary>Seconds since the client first saw it.</summary>
  public float Age;
  /// <summary>Removed from the snapshot; fading out at its last position.</summary>
  public bool Ghost;
  public UnitLook Look;

  public readonly bool Alive => S.Action != UnitAction.Downed && !Ghost;

  /// <summary>A horde enemy: drawn on the cheap crowd path (one sprite, no bar).</summary>
  public readonly bool IsFodder => S.Rank == UnitRank.Fodder;
}

public struct ProjectileView
{
  public ProjectileState S;
  public NVector2 Pos;
  public float Alpha;
}

public struct ZoneView
{
  public ZoneState S;
  public NVector2 Pos;
  /// <summary>Interpolated seconds until it triggers.</summary>
  public float TimeToTrigger;
}

/// <summary>
/// The world as drawn this frame, built from the session's previous and current snapshots at
/// its interpolation alpha. Entities are matched by id: one that is new is drawn where it is
/// (fading in), one that vanished fades out where it was, and a jump too long to be motion
/// (teleport, room change) snaps instead of sliding.
/// </summary>
/// <remarks>
/// Built for crowds of thousands: ids are matched through direct-address tables
/// (<see cref="IdTable"/>), never hashed per entity; matching runs once per new snapshot and
/// each frame only interpolates. Per-unit client memory lives in a struct array. No per-frame
/// allocations once warmed up.
/// </remarks>
public sealed class Scene
{
  /// <summary>A move longer than this between two snapshots is a teleport, not motion.</summary>
  public const float TeleportDistance = 400f;
  /// <summary>
  /// Units: the fastest dash covers about 55 units a tick, so a longer move per tick is a
  /// blink or teleport and snaps (a blink must read as vanishing and reappearing).
  /// </summary>
  public const float UnitJumpPerTick = 150f;
  /// <summary>
  /// Widest pair of snapshots drawn in between. Local games hand out consecutive ticks; an online
  /// host sends a state every 1 to 4 ticks (up to 30 if configured), and pairs that far apart
  /// must still interpolate, or everything steps at the state rate.
  /// </summary>
  public const int MaxInterpolatedTicks = 30;
  /// <summary>Horde bodies never move faster than this on screen (world units a second; the fastest runs about 350 and a knockback peaks near 1,500).</summary>
  public const float FodderDrawSpeed = 1800f;
  private const float GhostSeconds = 0.25f;
  private const float HitFlashSeconds = 0.14f;
  /// <summary>How long a removed unit's last state stays known (late events still find it).</summary>
  private const float ForgetSeconds = 1f;

  /// <summary>What the client remembers about a unit between frames.</summary>
  private struct Memory
  {
    public int Id;
    public bool InUse;
    public bool Died;
    public float FirstSeen;
    public float Flash;
    public float FlashCool;
    public NVector2 Recoil;
    /// <summary>Motion statistics: the frame this unit was last drawn and how far it moved then.</summary>
    public int DrawnFrame;
    public NVector2 LastDelta;
    /// <summary>Horde bodies: where the snapshots put it last frame, before the on-screen speed limit.</summary>
    public NVector2 RawPos;
    public float TrailHp;
    public float TrailHold;
    public float LastHp;
    public UnitState Last;
    public NVector2 LastPos;
    public float LastFacing;
    public int SeenTick;
    public float RemovedAt;
    public int LookKey;
    public UnitLook Look;
  }

  public UnitView[] Units = new UnitView[128];
  public int UnitCount;
  public ProjectileView[] Projectiles = new ProjectileView[128];
  public int ProjectileCount;
  public ZoneView[] Zones = new ZoneView[64];
  public int ZoneCount;

  /// <summary>Set (profiling) to measure how smoothly the crowd moves on screen; null otherwise (no cost).</summary>
  public CrowdMotion? Motion;
  private int frame;
  /// <summary>The local hero's place last frame (motion statistics).</summary>
  private bool heroSeen;
  private NVector2 heroPos;

  /// <summary>Horde enemies drawn this frame (not ghosts). Above zero the renderer lifts heroes and leaders over the crowd.</summary>
  public int FodderCount { get; private set; }

  /// <summary>Delayed zones (telegraphs, eruptions) that went off since the last frame, with their last shape.</summary>
  public readonly List<ZoneState> TriggeredZones = new();

  private Memory[] memory = new Memory[256];
  private int memoryHigh;
  private int[] freeSlots = new int[256];
  private int freeCount;
  private readonly IdTable slotById = new();
  private readonly IdTable viewById = new();
  private readonly IdTable previousUnitById = new();
  private readonly WindowIdTable previousProjectileById = new();
  private readonly IdTable previousZoneById = new();
  /// <summary>Per unit of the current snapshot: its memory slot and its index in the previous snapshot (-1 none).</summary>
  private int[] currentSlot = new int[256];
  private int[] currentPrevious = new int[256];
  /// <summary>Memory slots of units that left the snapshot and are still fading or remembered.</summary>
  private readonly List<int> leaving = new();
  private const int MaxVanished = 512;

  /// <summary>A horde enemy that left without a death event (see <see cref="VanishedFodder"/>).</summary>
  public readonly record struct VanishedUnit(NVector2 Pos, int DefId, float Facing, float Radius);

  /// <summary>Horde enemies that left the snapshot since the effects last took them (they show the pop).</summary>
  public readonly List<VanishedUnit> VanishedFodder = new();
  private readonly Dictionary<int, ZoneState> trackedZones = new();
  private int matchedTick = -1;
  private int matchedPreviousTick = -1;
  private int previousUnitsTick = -1;
  private int previousProjectilesTick = -1;
  private int previousZonesTick = -1;
  private int lastZoneTick = -1;
  private Snapshot? matchedSnapshot;

  public Snapshot Current { get; private set; } = new();
  public int LocalPlayerId { get; private set; }
  /// <summary>Index of the local hero in <see cref="Units"/>, or -1.</summary>
  public int LocalHeroIndex { get; private set; } = -1;
  public bool HasLocalHero { get; private set; }
  public HeroState LocalHero;
  /// <summary>Index of the biggest boss in <see cref="Units"/>, or -1.</summary>
  public int BossIndex { get; private set; } = -1;
  public float Time { get; private set; }

  /// <summary>Forgets everything (room change): nothing fades or slides from the old room.</summary>
  public void Reset()
  {
    for (int i = 0; i < memoryHigh; i++) memory[i] = default;
    memoryHigh = 0;
    freeCount = 0;
    leaving.Clear();
    trackedZones.Clear();
    TriggeredZones.Clear();
    VanishedFodder.Clear();
    UnitCount = ProjectileCount = ZoneCount = 0;
    FodderCount = 0;
    matchedTick = -1;
    matchedSnapshot = null;
    lastZoneTick = -1;
  }

  /// <summary>
  /// Starts the hit flash of a unit (from a damage event) at <paramref name="strength"/> (0-1).
  /// A unit flashes at most once per <see cref="FlashCooldown"/>, so one standing in a damage
  /// zone or under a hail of hits keeps its colour instead of turning white.
  /// </summary>
  public void MarkHit(int unitId, float strength = 1f)
  {
    int slot = SlotOf(unitId);
    if (slot < 0) return;
    ref var m = ref memory[slot];
    if (m.FlashCool > 0f) return;
    m.Flash = MathF.Max(m.Flash, strength);
    m.FlashCool = FlashCooldown;
  }

  public void MarkCast(int unitId, NVector2 recoil)
  {
    int slot = SlotOf(unitId);
    if (slot >= 0) memory[slot].Recoil = recoil;
  }

  /// <summary>Least seconds between two hit flashes of one unit.</summary>
  public const float FlashCooldown = 0.3f;

  /// <summary>The unit died: no fade-out ghost, the death effect replaces it.</summary>
  public void MarkDied(int unitId)
  {
    int slot = SlotOf(unitId);
    if (slot >= 0) memory[slot].Died = true;
  }

  /// <summary>Where a unit was last drawn (also for units removed this frame).</summary>
  public bool TryGetPosition(int unitId, out NVector2 position, out float radius)
  {
    int slot = SlotOf(unitId);
    if (slot >= 0)
    {
      position = memory[slot].LastPos;
      radius = memory[slot].Last.Radius;
      return true;
    }
    position = default;
    radius = 0f;
    return false;
  }

  /// <summary>The last known state of a unit (also for units removed this frame).</summary>
  public bool TryGetState(int unitId, out UnitState state)
  {
    int slot = SlotOf(unitId);
    if (slot >= 0)
    {
      state = memory[slot].Last;
      return true;
    }
    state = default;
    return false;
  }

  /// <summary>Index into <see cref="Units"/> of a unit drawn this frame (not a ghost), or -1.</summary>
  public int IndexOf(int unitId)
  {
    int i = viewById.Get(unitId);
    return i >= 0 && i < UnitCount && Units[i].S.Id == unitId && !Units[i].Ghost ? i : -1;
  }

  private int SlotOf(int unitId)
  {
    int slot = slotById.Get(unitId);
    return slot >= 0 && slot < memoryHigh && memory[slot].InUse && memory[slot].Id == unitId ? slot : -1;
  }

  public void Build(ISession session, float time, float dt)
  {
    Time = time;
    var current = session.CurrentSnapshot;
    var previous = session.PreviousSnapshot;
    Current = current;
    LocalPlayerId = session.LocalPlayerId;
    float alpha = Math.Clamp(session.InterpolationAlpha, 0f, 1f);
    bool havePrevious = previous.Tick < current.Tick && current.Tick - previous.Tick <= MaxInterpolatedTicks;
    if (current.Tick != lastZoneTick)
    {
      TrackZones(current);
      lastZoneTick = current.Tick;
    }

    if (current.Tick != matchedTick || previous.Tick != matchedPreviousTick || !ReferenceEquals(current, matchedSnapshot))
    {
      MatchUnits(current, previous, havePrevious, time);
      matchedTick = current.Tick;
      matchedPreviousTick = previous.Tick;
      matchedSnapshot = current;
    }
    BuildUnits(current, previous, havePrevious, alpha, time, dt);
    BuildProjectiles(current, previous, havePrevious, alpha);
    BuildZones(current, previous, havePrevious, alpha);

    HasLocalHero = current.TryGetHero(LocalPlayerId, out LocalHero);
    LocalHeroIndex = HasLocalHero ? IndexOf(LocalHero.UnitId) : -1;
    heroSeen = LocalHeroIndex >= 0;
    if (heroSeen) heroPos = Units[LocalHeroIndex].Pos;
    BossIndex = -1;
    float bossHp = -1f;
    for (int i = 0; i < UnitCount; i++)
    {
      ref var u = ref Units[i];
      if (u.S.Rank != UnitRank.Boss || u.Ghost || u.S.Team != Team.Enemies || u.S.MaxHp <= bossHp) continue;
      bossHp = u.S.MaxHp;
      BossIndex = i;
    }
  }

  /// <summary>Once per new snapshot: links every unit to its memory and to its previous state.</summary>
  private void MatchUnits(Snapshot current, Snapshot previous, bool havePrevious, float time)
  {
    if (havePrevious && previousUnitsTick != previous.Tick)
    {
      for (int i = 0; i < previous.UnitCount; i++) previousUnitById.Set(previous.Units[i].Id, i);
      previousUnitsTick = previous.Tick;
    }
    int count = current.UnitCount;
    if (currentSlot.Length < count)
    {
      int size = Math.Max(count, currentSlot.Length * 2);
      currentSlot = new int[size];
      currentPrevious = new int[size];
    }
    int tick = current.Tick;
    for (int i = 0; i < count; i++)
    {
      ref readonly var s = ref current.Units[i];
      int slot = SlotOf(s.Id);
      bool reused = false;
      if (slot >= 0 && memory[slot].Died && memory[slot].RemovedAt >= 0f)
      {
        // The id is back after its unit died: the simulation reused it for a new unit (horde
        // slots are, after a quarantine that fast-forwarded captures can outrun). Start afresh.
        Remember(ref memory[slot], s, time);
        reused = true;
      }
      if (slot < 0)
      {
        slot = NewSlot();
        Remember(ref memory[slot], s, time);
        slotById.Set(s.Id, slot);
      }
      ref var m = ref memory[slot];
      m.SeenTick = tick;
      m.RemovedAt = -1f;
      int lookKey = ((int)s.Kind << 24) | (s.DefId & 0xFFFFFF);
      if (m.LookKey != lookKey)
      {
        m.LookKey = lookKey;
        m.Look = UnitLook.For(s.Kind, s.DefId);
      }
      if (s.Hp < m.LastHp - 0.01f) m.TrailHold = 0.35f;
      m.LastHp = s.Hp;
      m.Last = s;
      currentSlot[i] = slot;
      int p = havePrevious && !reused ? previousUnitById.Get(s.Id) : -1;
      currentPrevious[i] = p >= 0 && p < previous.UnitCount && previous.Units[p].Id == s.Id ? p : -1;
    }

    // Units that left this tick start fading (or stay remembered a moment if they died).
    for (int slot = 0; slot < memoryHigh; slot++)
    {
      ref var m = ref memory[slot];
      if (!m.InUse || m.SeenTick == tick || m.RemovedAt >= 0f) continue;
      m.RemovedAt = time;
      leaving.Add(slot);
      // A horde enemy gone without a death event of its own (the simulation folds most horde
      // deaths into a summary): it pops where it stood instead of fading.
      if (m.Last.Rank == UnitRank.Fodder && !m.Died)
      {
        m.Died = true;
        if (VanishedFodder.Count < MaxVanished)
          VanishedFodder.Add(new VanishedUnit(m.LastPos, m.Last.DefId, m.LastFacing, m.Last.Radius));
      }
    }
  }

  /// <summary>A unit seen for the first time.</summary>
  private static void Remember(ref Memory m, in UnitState s, float time)
  {
    m = default;
    m.Id = s.Id;
    m.InUse = true;
    m.FirstSeen = time;
    m.TrailHp = s.Hp;
    m.LastHp = s.Hp;
    m.LastPos = s.Position;
    m.RawPos = s.Position;
    m.RemovedAt = -1f;
    m.LookKey = -1;
  }

  private int NewSlot()
  {
    if (freeCount > 0) return freeSlots[--freeCount];
    if (memoryHigh == memory.Length) Array.Resize(ref memory, memory.Length * 2);
    return memoryHigh++;
  }

  private void FreeSlot(int slot)
  {
    memory[slot].InUse = false;
    memory[slot].Look = null!;
    if (freeCount == freeSlots.Length) Array.Resize(ref freeSlots, freeSlots.Length * 2);
    freeSlots[freeCount++] = slot;
  }

  private void BuildUnits(Snapshot current, Snapshot previous, bool havePrevious, float alpha, float time, float dt)
  {
    int count = current.UnitCount;
    if (Units.Length < count + leaving.Count) Array.Resize(ref Units, Math.Max(count + leaving.Count, Units.Length * 2));
    UnitCount = 0;
    int fodder = 0;
    frame++;
    var motion = Motion;
    float jump = MathF.Min(TeleportDistance, UnitJumpPerTick * Math.Max(1, current.Tick - previous.Tick));
    float jumpSq = jump * jump;
    float flashDecay = dt / HitFlashSeconds;
    var units = current.Units;
    var before = previous.Units;
    for (int i = 0; i < count; i++)
    {
      ref readonly var s = ref units[i];
      ref var m = ref memory[currentSlot[i]];
      var pos = s.Position;
      var prevPos = s.Position;
      float facing = s.Facing;
      int p = havePrevious ? currentPrevious[i] : -1;
      if (p >= 0)
      {
        ref readonly var b = ref before[p];
        if (NVector2.DistanceSquared(b.Position, s.Position) < jumpSq)
        {
          pos = NVector2.Lerp(b.Position, s.Position, alpha);
          prevPos = b.Position;
          facing = LerpAngle(b.Facing, s.Facing, alpha);
        }
      }

      if (s.Hp >= m.TrailHp) m.TrailHp = s.Hp;
      else if (m.TrailHold > 0f) m.TrailHold -= dt;
      else m.TrailHp = MathF.Max(s.Hp, m.TrailHp - MathF.Max(1f, s.MaxHp) * 0.9f * dt);
      if (m.Flash > 0f) m.Flash = MathF.Max(0f, m.Flash - flashDecay);
      if (m.FlashCool > 0f) m.FlashCool -= dt;
      if (s.Rank == UnitRank.Fodder)
      {
        bool continuous = m.DrawnFrame == frame - 1;
        var raw = pos;
        if (motion != null)
          motion.Sample(ref m.LastDelta, continuous, raw - m.RawPos, s.Action == UnitAction.Moving, dt,
            heroSeen && NVector2.DistanceSquared(raw, heroPos) < CrowdMotion.Near * CrowdMotion.Near);
        // No horde body moves faster than this on screen: a correction from the network (online
        // clients) becomes a quick slide instead of a pop. Moves past the teleport distance still snap.
        if (continuous && dt > 0f)
        {
          var step = pos - m.LastPos;
          float limit = FodderDrawSpeed * dt;
          float length2 = step.LengthSquared();
          if (length2 > limit * limit && length2 < TeleportDistance * TeleportDistance)
          {
            pos = m.LastPos + step * (limit / MathF.Sqrt(length2));
            if (motion != null) motion.Capped++;
          }
        }
        m.RawPos = raw;
      }
      else if (motion != null && s.Kind == UnitKind.Hero && s.OwnerPlayer == LocalPlayerId)
        motion.SampleHero(m.DrawnFrame == frame - 1, pos - m.LastPos, s.Action == UnitAction.Moving, dt);
      m.DrawnFrame = frame;
      m.LastPos = pos;
      m.LastFacing = facing;
      if (s.Rank == UnitRank.Fodder) fodder++;

      viewById.Set(s.Id, UnitCount);
      ref var v = ref Units[UnitCount++];
      v.S = s;
      v.Pos = pos;
      v.PrevPos = prevPos;
      v.Facing = facing;
      v.Alpha = 1f;
      v.Flash = m.Flash;
      v.Recoil = m.Recoil;
      if (s.Kind == UnitKind.Hero) m.Recoil *= MathF.Exp(-dt * 14f);
      v.TrailHp = m.TrailHp;
      v.Age = time - m.FirstSeen;
      v.Ghost = false;
      v.Look = m.Look;
    }
    FodderCount = fodder;

    // Units that vanished: fade out where they were, unless they died (the death effect shows that).
    for (int k = leaving.Count - 1; k >= 0; k--)
    {
      int slot = leaving[k];
      ref var m = ref memory[slot];
      if (!m.InUse || m.RemovedAt < 0f)
      {
        // Seen again (came back into the snapshot): no longer leaving.
        leaving[k] = leaving[^1];
        leaving.RemoveAt(leaving.Count - 1);
        continue;
      }
      float gone = time - m.RemovedAt;
      if (gone >= ForgetSeconds)
      {
        FreeSlot(slot);
        leaving[k] = leaving[^1];
        leaving.RemoveAt(leaving.Count - 1);
        continue;
      }
      if (m.Died || gone >= GhostSeconds) continue;
      ref var v = ref Units[UnitCount++];
      v.S = m.Last;
      v.Pos = m.LastPos;
      v.PrevPos = m.LastPos;
      v.Facing = m.LastFacing;
      v.Alpha = 1f - gone / GhostSeconds;
      v.Flash = 0f;
      v.Recoil = default;
      v.TrailHp = m.Last.Hp;
      v.Age = time - m.FirstSeen;
      v.Ghost = true;
      v.Look = m.Look;
    }
  }

  private void BuildProjectiles(Snapshot current, Snapshot previous, bool havePrevious, float alpha)
  {
    if (havePrevious && previousProjectilesTick != previous.Tick)
    {
      int low = int.MaxValue, high = int.MinValue;
      for (int i = 0; i < previous.ProjectileCount; i++)
      {
        int id = previous.Projectiles[i].Id;
        if (id < low) low = id;
        if (id > high) high = id;
      }
      previousProjectileById.Reset(low, high);
      for (int i = 0; i < previous.ProjectileCount; i++) previousProjectileById.Set(previous.Projectiles[i].Id, i);
      previousProjectilesTick = previous.Tick;
    }
    if (current.ProjectileCount > Projectiles.Length) Array.Resize(ref Projectiles, Math.Max(current.ProjectileCount, Projectiles.Length * 2));
    ProjectileCount = 0;
    const float far = TeleportDistance * TeleportDistance * 4f;
    for (int i = 0; i < current.ProjectileCount; i++)
    {
      ref readonly var s = ref current.Projectiles[i];
      var pos = s.Position;
      float a = 1f;
      int p = havePrevious ? previousProjectileById.Get(s.Id) : -1;
      if (p >= 0 && p < previous.ProjectileCount && previous.Projectiles[p].Id == s.Id)
      {
        var b = previous.Projectiles[p].Position;
        if (NVector2.DistanceSquared(b, pos) < far) pos = NVector2.Lerp(b, pos, alpha);
      }
      else if (havePrevious) a = 0.35f + 0.65f * alpha;
      ref var v = ref Projectiles[ProjectileCount++];
      v.S = s;
      v.Pos = pos;
      v.Alpha = a;
    }
  }

  private void BuildZones(Snapshot current, Snapshot previous, bool havePrevious, float alpha)
  {
    if (havePrevious && previousZonesTick != previous.Tick)
    {
      for (int i = 0; i < previous.ZoneCount; i++) previousZoneById.Set(previous.Zones[i].Id, i);
      previousZonesTick = previous.Tick;
    }
    if (current.ZoneCount > Zones.Length) Array.Resize(ref Zones, Math.Max(current.ZoneCount, Zones.Length * 2));
    ZoneCount = 0;
    for (int i = 0; i < current.ZoneCount; i++)
    {
      ref readonly var s = ref current.Zones[i];
      var pos = s.Position;
      float time = s.TimeToTrigger;
      int p = havePrevious ? previousZoneById.Get(s.Id) : -1;
      if (p >= 0 && p < previous.ZoneCount && previous.Zones[p].Id == s.Id)
      {
        ref readonly var before = ref previous.Zones[p];
        if (NVector2.DistanceSquared(before.Position, pos) < TeleportDistance * TeleportDistance) pos = NVector2.Lerp(before.Position, pos, alpha);
        if (before.TimeToTrigger > 0f && s.TimeToTrigger > 0f) time = before.TimeToTrigger + (s.TimeToTrigger - before.TimeToTrigger) * alpha;
      }
      else if (havePrevious && s.TimeToTrigger > 0f)
      {
        time = s.TimeToTrigger + SimConst.TickSeconds * (1f - alpha);
      }
      Zones[ZoneCount++] = new ZoneView { S = s, Pos = pos, TimeToTrigger = MathF.Max(0f, time) };
    }
  }

  private void TrackZones(Snapshot current)
  {
    foreach (var pair in trackedZones)
    {
      var before = pair.Value;
      if (before.TimeToTrigger <= 0f || before.TotalDelay <= 0f) continue;
      bool triggered = true;
      for (int i = 0; i < current.ZoneCount; i++)
      {
        if (current.Zones[i].Id != pair.Key) continue;
        triggered = current.Zones[i].TimeToTrigger <= 0f;
        break;
      }
      if (triggered && before.TimeToTrigger < 0.5f) TriggeredZones.Add(before);
    }
    trackedZones.Clear();
    for (int i = 0; i < current.ZoneCount; i++) trackedZones[current.Zones[i].Id] = current.Zones[i];
  }

  public static float LerpAngle(float from, float to, float t)
  {
    float diff = MathF.IEEERemainder(to - from, MathF.Tau);
    return from + diff * t;
  }
}

/// <summary>
/// Id to small integer, by direct addressing: one array slot per id, no hashing. Two bands:
/// ordinary ids count up from 1, and horde enemies' ids start at
/// <see cref="SimConst.FodderIdBase"/> (dense slots above it), so each band gets its own array.
/// Entries are never cleared, so callers check that what they get back still belongs to the id
/// (the entity at that index has that id). Ids outside both bands fall back to a dictionary.
/// </summary>
public sealed class IdTable
{
  private const int BandSize = 1 << 20;
  private int[] low = new int[1024];
  private int[] high = new int[256];
  private Dictionary<int, int>? overflow;

  public void Set(int id, int value)
  {
    if ((uint)id < BandSize) Store(ref low, id, value);
    else if ((uint)(id - SimConst.FodderIdBase) < BandSize) Store(ref high, id - SimConst.FodderIdBase, value);
    else (overflow ??= new Dictionary<int, int>())[id] = value;
  }

  private static void Store(ref int[] table, int index, int value)
  {
    if (index >= table.Length)
    {
      int size = table.Length;
      while (size <= index) size *= 2;
      Array.Resize(ref table, size);
    }
    table[index] = value;
  }

  /// <summary>The value last set for <paramref name="id"/>, or -1 (possibly stale: check it).</summary>
  public int Get(int id)
  {
    if ((uint)id < (uint)low.Length) return low[id];
    uint h = (uint)(id - SimConst.FodderIdBase);
    if (h < (uint)high.Length) return high[h];
    if (overflow != null && overflow.TryGetValue(id, out int value)) return value;
    return -1;
  }
}

/// <summary>
/// Id to small integer for one snapshot's projectiles: projectile ids climb all room long, but
/// the live ones sit in a narrow window, so the table spans only lowest to highest live id
/// (direct addressing, no hashing, and it stops growing once the window is covered). A window
/// wider than <see cref="MaxSpan"/> (a projectile living very long) leaves the rest unindexed:
/// those are drawn without interpolation for that tick rather than growing the table.
/// </summary>
public sealed class WindowIdTable
{
  private const int MaxSpan = 1 << 20;
  private int[] table = new int[4096];
  private int baseId, span;

  /// <summary>Starts a new snapshot whose ids lie in [<paramref name="low"/>, <paramref name="high"/>].</summary>
  public void Reset(int low, int high)
  {
    baseId = low;
    span = high >= low ? (int)Math.Min((long)high - low + 1, MaxSpan) : 0;
    if (span > table.Length)
    {
      int size = table.Length;
      while (size < span) size *= 2;
      table = new int[size];
    }
  }

  public void Set(int id, int value)
  {
    int index = id - baseId;
    if ((uint)index < (uint)span) table[index] = value;
  }

  /// <summary>The value set for <paramref name="id"/> this snapshot, or -1 (possibly stale: check it).</summary>
  public int Get(int id)
  {
    int index = id - baseId;
    return (uint)index < (uint)span ? table[index] : -1;
  }
}

/// <summary>
/// How smoothly horde enemies move, frame to frame (profiling only), measured on the positions
/// the snapshots give (before <see cref="Scene.FodderDrawSpeed"/> limits them on screen): a jump
/// is a move faster than any horde body runs (a pop or snap), a reversal is a move back against
/// the previous frame's (jitter), a stall is a walking body that did not move this frame (stutter).
/// </summary>
public sealed class CrowdMotion
{
  /// <summary>Drawn speed (world units per second) above which a move counts as a jump: about three times the fastest horde body.</summary>
  public const float JumpSpeed = 1200f;

  /// <summary>Bodies this close to the local hero (world units) also count in the "near" figures.</summary>
  public const float Near = 700f;

  public long Samples, Jumps, Reversals, Stalls, NearSamples, NearJumps;
  /// <summary>Body-frames slowed to <see cref="Scene.FodderDrawSpeed"/> on screen.</summary>
  public long Capped;
  /// <summary>The local hero, the same way (its dashes and blinks count as jumps).</summary>
  public long HeroSamples, HeroJumps, HeroReversals, HeroStalls;
  public double HeroJumpLength;
  public float HeroLongestJump;
  private NVector2 heroDelta;

  internal void SampleHero(bool continuous, NVector2 delta, bool walking, float dt)
  {
    if (!continuous || dt <= 0f)
    {
      heroDelta = default;
      return;
    }
    HeroSamples++;
    float length2 = delta.LengthSquared();
    float jump = JumpSpeed * dt;
    if (length2 > jump * jump)
    {
      HeroJumps++;
      float length = MathF.Sqrt(length2);
      HeroJumpLength += length;
      if (length > HeroLongestJump) HeroLongestJump = length;
    }
    else if (length2 > 0.25f && heroDelta.LengthSquared() > 0.25f && NVector2.Dot(delta, heroDelta) < 0f) HeroReversals++;
    else if (walking && length2 < 0.0025f && heroDelta.LengthSquared() > 0.25f) HeroStalls++;
    heroDelta = delta;
  }
  public double JumpLength;

  internal void Sample(ref NVector2 lastDelta, bool continuous, NVector2 delta, bool walking, float dt, bool near)
  {
    if (!continuous || dt <= 0f)
    {
      lastDelta = default;
      return;
    }
    Samples++;
    if (near) NearSamples++;
    float length2 = delta.LengthSquared();
    float jump = JumpSpeed * dt;
    if (length2 > jump * jump)
    {
      Jumps++;
      if (near) NearJumps++;
      JumpLength += MathF.Sqrt(length2);
    }
    else
    {
      bool movedBefore = lastDelta.LengthSquared() > 0.25f;
      if (length2 > 0.25f && movedBefore && NVector2.Dot(delta, lastDelta) < 0f) Reversals++;
      if (walking && length2 < 0.0025f && movedBefore) Stalls++;
    }
    lastDelta = delta;
  }

  /// <summary>"jumps 0.1, reversals 2.0, stalls 0.5 per 1000 body-frames (123456 samples)".</summary>
  public string Summary()
  {
    double k = Samples > 0 ? 1000.0 / Samples : 0.0;
    double near = NearSamples > 0 ? 1000.0 * NearJumps / NearSamples : 0.0;
    double length = Jumps > 0 ? JumpLength / Jumps : 0.0;
    return FormattableString.Invariant(
      $"crowd motion per 1000 body-frames: jumps {Jumps * k:0.00} (within {Near:0} of the hero {near:0.00}, average {length:0} units), reversals {Reversals * k:0.00}, stalls {Stalls * k:0.00}, slowed on screen {Capped * k:0.00} ({Samples} samples); own hero in {HeroSamples} frames: jumps {HeroJumps} (average {(HeroJumps > 0 ? HeroJumpLength / HeroJumps : 0):0}, longest {HeroLongestJump:0} units), reversals {HeroReversals}, stalls {HeroStalls}");
  }

  public void Reset()
  {
    Samples = Jumps = Reversals = Stalls = NearSamples = NearJumps = Capped = 0;
    HeroSamples = HeroJumps = HeroReversals = HeroStalls = 0;
    HeroJumpLength = 0;
    HeroLongestJump = 0f;
    JumpLength = 0;
  }
}
