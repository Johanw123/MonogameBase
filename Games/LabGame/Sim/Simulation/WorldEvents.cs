using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Per-tick caps of the feedback events, so a horde of any size produces a bounded event stream.
/// See <see cref="SimEventType"/> for the summary events that replace what is not sent.
/// </summary>
public static class EventBudget
{
  /// <summary>Damage events on enemies per tick: the largest hits are kept, the rest summed per source and ability.</summary>
  public const int EnemyDamageEvents = 64;
  /// <summary>Damage events on heroes and other player-side units per tick, in order.</summary>
  public const int AllyDamageEvents = 48;
  /// <summary>Per tick and type: fodder deaths, projectile hits, statuses, fodder spawns, heals, shields, player zone bursts on enemies.</summary>
  public const int PerTypeEvents = 48;
  /// <summary>Summary events of each kind per flush (later sources merge into the last one).</summary>
  public const int MaxSummaries = 24;
}

// The event budget. Events are appended as they happen; a larger damage hit takes the list slot
// of the smallest kept one once the budget is full. Summaries are appended when the tick's events
// are flushed (end of Step, and once more by the host after its own end-of-tick work).
public sealed partial class World
{
  private const int TypeSlots = 32;

  // Per tick (reset at the start of Step).
  private int allyDamageKept;
  private int enemyDamageFinal;
  private readonly int[] typeKept = new int[TypeSlots];

  // Current segment (events since the last flush).
  private int segmentStart;
  // Events.Count after the budget's own last change; anything else means the owner changed the list.
  private int expectedCount;
  private readonly int[] damageHeap = new int[EventBudget.EnemyDamageEvents];
  private readonly float[] damageHeapKey = new float[EventBudget.EnemyDamageEvents];
  private int damageHeapCount;

  private struct Summary
  {
    public int Source;
    public int Def;
    public float Amount;
    public int Count;
    public byte Sub;
    public bool Crit;
    public Vector2 PosSum;
  }

  private readonly Summary[] damageSummaries = new Summary[EventBudget.MaxSummaries];
  private int damageSummaryCount;
  private readonly Summary[] deathSummaries = new Summary[EventBudget.MaxSummaries];
  private int deathSummaryCount;
  private readonly int[] droppedCount = new int[TypeSlots];
  private readonly Vector2[] droppedPos = new Vector2[TypeSlots];
  private int droppedAny;

  /// <summary>Events dropped or merged into summaries since the world was created (diagnostics).</summary>
  public long EventsSummarized { get; private set; }

  private void BeginEventTick()
  {
    allyDamageKept = 0;
    enemyDamageFinal = 0;
    Array.Clear(typeKept);
  }

  /// <summary>Appends an event with no budget check (events that must always reach clients).</summary>
  internal void EmitAlways(SimEvent e)
  {
    e.Tick = Tick;
    SyncSegment();
    Events.Add(e);
    expectedCount = Events.Count;
  }

  /// <summary>
  /// Appends a feedback event, subject to the per-tick budget: crowd-scale types (damage, fodder
  /// deaths, statuses, projectile hits...) beyond their cap are folded into summary events.
  /// Events in <see cref="Events"/> are final after <see cref="Step"/> or <see cref="FlushEvents"/>.
  /// </summary>
  public void Emit(SimEvent e)
  {
    e.Tick = Tick;
    SyncSegment();
    EmitBudgeted(in e);
    expectedCount = Events.Count;
  }

  private void EmitBudgeted(in SimEvent e)
  {
    switch (e.Type)
    {
      case SimEventType.Damage:
        EmitDamage(in e, IsPlayerSide(e.Target));
        return;
      case SimEventType.Death:
        if (e.Target < SimConst.FodderIdBase || TakeTypeSlot(e.Type)) Events.Add(e);
        else SummarizeDeath(in e);
        return;
      case SimEventType.Spawned:
      case SimEventType.BossEnraged:
        if (e.Target < SimConst.FodderIdBase || TakeTypeSlot(e.Type)) Events.Add(e);
        else Drop(in e);
        return;
      case SimEventType.StatusApplied:
      case SimEventType.ProjectileHit:
      case SimEventType.Heal:
      case SimEventType.ShieldGained:
        if (IsPlayerSide(e.Target) || TakeTypeSlot(e.Type)) Events.Add(e);
        else Drop(in e);
        return;
      case SimEventType.ZoneTriggered:
        if (TakeTypeSlot(e.Type)) Events.Add(e);
        else Drop(in e);
        return;
      default:
        Events.Add(e);
        return;
    }
  }

  private void EmitDamageEvent(SimEvent e, bool ally)
  {
    e.Tick = Tick;
    SyncSegment();
    EmitDamage(in e, ally);
    expectedCount = Events.Count;
  }

  private bool IsPlayerSide(int unitId) => unitId < SimConst.FodderIdBase && GetUnit(unitId) is { Team: Team.Players };

  private bool TakeTypeSlot(SimEventType type)
  {
    ref int kept = ref typeKept[(int)type & (TypeSlots - 1)];
    if (kept >= EventBudget.PerTypeEvents) return false;
    kept++;
    return true;
  }

  /// <summary>
  /// Notices the owner's changes to <see cref="Events"/> since the budget last touched it: after
  /// additions the pending segment stays valid; after removals (a clear) it is forgotten.
  /// </summary>
  private void SyncSegment()
  {
    int count = Events.Count;
    if (count >= expectedCount) return;
    expectedCount = count;
    segmentStart = 0;
    damageHeapCount = 0;
    damageSummaryCount = deathSummaryCount = 0;
    if (droppedAny != 0)
    {
      Array.Clear(droppedCount);
      Array.Clear(droppedPos);
      droppedAny = 0;
    }
  }

  private void EmitDamage(in SimEvent e, bool ally)
  {
    if (ally)
    {
      if (allyDamageKept < EventBudget.AllyDamageEvents)
      {
        allyDamageKept++;
        Events.Add(e);
      }
      else SummarizeDamage(in e);
      return;
    }
    if (enemyDamageFinal + damageHeapCount < EventBudget.EnemyDamageEvents)
    {
      HeapPush(Events.Count, e.Amount);
      Events.Add(e);
      return;
    }
    if (damageHeapCount > 0 && e.Amount > damageHeapKey[0])
    {
      // The smallest kept hit of this segment goes into the summary; this one takes its place
      // in the list (so the list never grows past the budget).
      int old = damageHeap[0];
      SummarizeDamage(Events[old]);
      Events[old] = e;
      damageHeapKey[0] = e.Amount;
      HeapSiftDown(0);
      return;
    }
    SummarizeDamage(in e);
  }

  private void SummarizeDamage(in SimEvent e)
  {
    EventsSummarized++;
    int i = FindSummary(damageSummaries, ref damageSummaryCount, e.Source, e.Def);
    ref var s = ref damageSummaries[i];
    if (s.Count == 0) s.Sub = e.Sub;
    s.Amount += e.Amount;
    s.Count++;
    s.Crit |= (e.Flags & SimEventFlags.Crit) != 0;
    s.PosSum += e.Pos;
  }

  private void SummarizeDeath(in SimEvent e)
  {
    EventsSummarized++;
    int i = FindSummary(deathSummaries, ref deathSummaryCount, e.Source, e.Def);
    ref var s = ref deathSummaries[i];
    s.Count++;
    s.Amount += 1f;
    s.PosSum += e.Pos;
  }

  private void Drop(in SimEvent e)
  {
    EventsSummarized++;
    int t = (int)e.Type & (TypeSlots - 1);
    droppedCount[t]++;
    droppedPos[t] += e.Pos;
    droppedAny++;
  }

  /// <summary>Index of the summary for (source, def); once full, the last slot collects every other key as (0, -1).</summary>
  private static int FindSummary(Summary[] list, ref int count, int source, int def)
  {
    for (int i = 0; i < count; i++)
      if (list[i].Source == source && list[i].Def == def) return i;
    if (count < list.Length - 1)
    {
      list[count] = new Summary { Source = source, Def = def };
      return count++;
    }
    int last = list.Length - 1;
    if (count == list.Length - 1)
    {
      list[last] = new Summary { Source = 0, Def = -1 };
      count++;
    }
    return last;
  }

  /// <summary>
  /// Makes the events emitted since the last flush final: removes hits that lost their place
  /// and appends the summaries. <see cref="Step"/> calls it at its end; the host calls it again
  /// after its end-of-tick work. Cheap when there is nothing to do.
  /// </summary>
  public void FlushEvents()
  {
    SyncSegment();
    enemyDamageFinal += damageHeapCount;
    damageHeapCount = 0;
    for (int i = 0; i < damageSummaryCount; i++)
    {
      ref var s = ref damageSummaries[i];
      Events.Add(new SimEvent
      {
        Type = SimEventType.DamageSummary,
        Tick = Tick,
        Source = s.Source,
        Def = s.Def,
        Target = s.Count,
        Amount = s.Amount,
        Sub = s.Sub,
        Flags = s.Crit ? SimEventFlags.Crit : SimEventFlags.None,
        Pos = s.PosSum / s.Count,
      });
    }
    damageSummaryCount = 0;
    for (int i = 0; i < deathSummaryCount; i++)
    {
      ref var s = ref deathSummaries[i];
      Events.Add(new SimEvent { Type = SimEventType.DeathSummary, Tick = Tick, Source = s.Source, Def = s.Def, Amount = s.Count, Pos = s.PosSum / s.Count });
    }
    deathSummaryCount = 0;
    if (droppedAny != 0)
    {
      for (int t = 0; t < TypeSlots; t++)
      {
        if (droppedCount[t] == 0) continue;
        Events.Add(new SimEvent { Type = SimEventType.EventsDropped, Tick = Tick, Sub = (byte)t, Amount = droppedCount[t], Pos = droppedPos[t] / droppedCount[t] });
        droppedCount[t] = 0;
        droppedPos[t] = Vector2.Zero;
      }
      droppedAny = 0;
    }
    segmentStart = Events.Count;
    expectedCount = Events.Count;
  }

  private void HeapPush(int index, float key)
  {
    int i = damageHeapCount++;
    damageHeap[i] = index;
    damageHeapKey[i] = key;
    while (i > 0)
    {
      int parent = (i - 1) >> 1;
      if (damageHeapKey[parent] <= damageHeapKey[i]) break;
      (damageHeap[parent], damageHeap[i]) = (damageHeap[i], damageHeap[parent]);
      (damageHeapKey[parent], damageHeapKey[i]) = (damageHeapKey[i], damageHeapKey[parent]);
      i = parent;
    }
  }

  private void HeapSiftDown(int i)
  {
    while (true)
    {
      int l = i * 2 + 1, r = l + 1, m = i;
      if (l < damageHeapCount && damageHeapKey[l] < damageHeapKey[m]) m = l;
      if (r < damageHeapCount && damageHeapKey[r] < damageHeapKey[m]) m = r;
      if (m == i) return;
      (damageHeap[m], damageHeap[i]) = (damageHeap[i], damageHeap[m]);
      (damageHeapKey[m], damageHeapKey[i]) = (damageHeapKey[i], damageHeapKey[m]);
      i = m;
    }
  }
}
