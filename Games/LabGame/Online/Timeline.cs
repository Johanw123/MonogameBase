using System;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>
/// The client's received snapshots and the clock it plays them back on. The render tick runs
/// a little behind the newest state: by the send interval, the arrival jitter measured over the
/// last few seconds and a margin, so the next snapshot is normally there before it is needed.
/// The clock speeds up or slows down to follow that target, in proportion to how far off it is
/// (at most half again as fast, or a third slower), so the world on screen never jumps: after a
/// hitch on either side it plays a little fast until it has caught up. Only when it is more than
/// <see cref="SnapTicks"/> off (start, a long stall) does it jump. It never runs past the newest
/// snapshot.
/// </summary>
internal sealed class Timeline
{
  public const int Capacity = 32;
  /// <summary>Further off than this the clock jumps instead of warping.</summary>
  private const double SnapTicks = 45;
  /// <summary>Speed change for small errors (the clock locks on to the target).</summary>
  private const double MaxWarp = 0.10;
  /// <summary>Behind or ahead by this many ticks, the clock runs this much faster or slower per tick of error.</summary>
  private const double CatchUpTicks = 10;
  private const double MaxSpeedUp = 0.5, MaxSlowDown = 0.3;
  /// <summary>Length of one window of the best-arrival and jitter trackers (seconds); two windows are kept.</summary>
  private const double WindowSeconds = 2.0;
  /// <summary>An arrival this much later than the best one is a host stall, not jitter.</summary>
  private const double ResetLeadTicks = 20;
  /// <summary>Gaps between states longer than this do not count as the send interval.</summary>
  private const int MaxGapTicks = 8;

  private readonly Snapshot[] snaps = new Snapshot[Capacity];
  private readonly int[] ticks = new int[Capacity];
  private readonly int[] epochs = new int[Capacity];
  private Snapshot spare = new();
  private int start, count;

  // Clock.
  private bool started;
  private double windowStart;
  private double leadCur = double.NegativeInfinity, leadPrev = double.NegativeInfinity;
  private double lateCur, latePrev;
  // Largest gap between consecutive states per window: the host changes its send interval
  // with load, and the delay must cover the longest recent gap, not the average.
  private int gapCur = 1, gapPrev = 1;
  private float intervalTicks = 1f;
  private int lastArrivalTick = -1;

  public Timeline()
  {
    for (int i = 0; i < Capacity; i++) snaps[i] = new Snapshot();
  }

  public int Count => count;
  public double RenderTick { get; private set; }
  /// <summary>Target distance behind the newest state, in ticks.</summary>
  public double TargetDelayTicks { get; private set; }
  public int NewestTick => count > 0 ? ticks[(start + count - 1) % Capacity] : -1;
  public int OldestTick => count > 0 ? ticks[start] : -1;
  public float IntervalTicks => intervalTicks;
  public double JitterTicks => Math.Max(lateCur, latePrev);

  /// <summary>An unused snapshot to decode into; hand it to <see cref="Commit"/> or leave it.</summary>
  public Snapshot Rent() => spare;

  /// <summary>Adds the rented snapshot as the newest one; the oldest is recycled when full.</summary>
  public void Commit(int tick, int epoch)
  {
    if (count > 0 && tick <= NewestTick) return;
    int at;
    if (count == Capacity)
    {
      at = start;
      start = (start + 1) % Capacity;
    }
    else
    {
      at = (start + count) % Capacity;
      count++;
    }
    (snaps[at], spare) = (spare, snaps[at]);
    ticks[at] = tick;
    epochs[at] = epoch;
  }

  public void Clear()
  {
    start = count = 0;
    started = false;
  }

  /// <summary>Records when a state arrived. Arrivals in a frame after a client stall say nothing about the network and are left out of the jitter.</summary>
  public void OnArrival(int tick, double now, bool stalledFrame)
  {
    double lead = tick - now * SimConst.TicksPerSecond;
    RollWindows(now);
    if (lastArrivalTick >= 0 && tick > lastArrivalTick)
    {
      int gap = tick - lastArrivalTick;
      intervalTicks += (Math.Min(gap, 30) - intervalTicks) * 0.2f;
      // Longer gaps are the host stalling (or a lost stretch), not its send interval.
      if (gap <= MaxGapTicks && gap > gapCur) gapCur = gap;
    }
    lastArrivalTick = tick;
    if (!stalledFrame && lead < Math.Max(leadCur, leadPrev) - ResetLeadTicks)
    {
      // The host fell behind for good (it stalled and does not catch up lost ticks): start
      // over from this arrival instead of waiting for the old windows to expire.
      leadPrev = double.NegativeInfinity;
      leadCur = lead;
      latePrev = lateCur = 0;
      gapPrev = gapCur = 1;
      windowStart = now;
    }
    if (lead > leadCur) leadCur = lead;
    if (!stalledFrame)
    {
      double late = Math.Max(leadCur, leadPrev) - lead;
      if (late > lateCur) lateCur = Math.Min(late, 60);
    }
  }

  private void RollWindows(double now)
  {
    if (now - windowStart < WindowSeconds) return;
    leadPrev = leadCur;
    latePrev = lateCur;
    gapPrev = gapCur;
    leadCur = double.NegativeInfinity;
    lateCur = 0;
    gapCur = 1;
    windowStart = now;
  }

  /// <summary>Advances the render clock by one frame.</summary>
  public void Advance(double now, float dt, bool stalledFrame, OnlineOptions options)
  {
    if (count == 0) return;
    RollWindows(now);
    double best = Math.Max(leadCur, leadPrev);
    if (double.IsNegativeInfinity(best)) return;
    double delay = Math.Max(gapCur, gapPrev) - 1 + JitterTicks + options.InterpolationMarginTicks;
    delay = Math.Clamp(delay, options.MinInterpolationDelaySeconds * SimConst.TicksPerSecond, options.MaxInterpolationDelaySeconds * SimConst.TicksPerSecond);
    TargetDelayTicks = delay;
    double target = now * SimConst.TicksPerSecond + best - delay;
    double step = dt * SimConst.TicksPerSecond;
    double next = RenderTick + step;
    double error = target - next;
    if (!started || stalledFrame || Math.Abs(error) > SnapTicks)
    {
      next = target;
      started = true;
    }
    else
    {
      // Off by a lot: run up to half again as fast (or a third slower) until caught up, instead of jumping.
      double warp = Math.Max(MaxWarp, Math.Abs(error) / CatchUpTicks);
      next += Math.Clamp(error, -step * Math.Min(warp, MaxSlowDown), step * Math.Min(warp, MaxSpeedUp));
    }
    RenderTick = Math.Clamp(next, OldestTick, NewestTick);
  }

  /// <summary>The two snapshots around the render tick and the position between them.</summary>
  public void Pair(out Snapshot a, out int aTick, out int aEpoch, out Snapshot b, out int bTick, out int bEpoch, out float alpha)
  {
    int ia = start, ib = start;
    for (int k = 0; k < count; k++)
    {
      int i = (start + k) % Capacity;
      if (ticks[i] <= RenderTick) ia = i;
      else
      {
        ib = i;
        break;
      }
      ib = i;
    }
    a = snaps[ia];
    b = snaps[ib];
    aTick = ticks[ia];
    bTick = ticks[ib];
    aEpoch = epochs[ia];
    bEpoch = epochs[ib];
    alpha = bTick > aTick ? (float)Math.Clamp((RenderTick - aTick) / (bTick - aTick), 0.0, 1.0) : 1f;
  }
}
