using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace LabGame.Client;

/// <summary>Where a frame's CPU time goes.</summary>
public enum FramePhase
{
  /// <summary>Stepping the simulation (or the made-up stress fight).</summary>
  Simulation,
  /// <summary>The client's own update: events, effects, interpolation, camera, input.</summary>
  Client,
  /// <summary>Building and submitting the frame's draw calls (world and UI), up to handing them to the graphics driver.</summary>
  Draw,
  Count,
}

/// <summary>Finer splits inside <see cref="FramePhase.Draw"/> (they overlap the phase, not each other except as noted).</summary>
public enum FrameDetail
{
  /// <summary>The world (all passes), including its submits.</summary>
  World,
  /// <summary>The UI pass (overlay, numbers, HUD, panels).</summary>
  Ui,
  /// <summary>Handing sprite batches to the driver (buffer upload and draw calls), part of World.</summary>
  QuadSubmit,
  /// <summary>Handing the world's shape batches to the driver, part of World.</summary>
  ShapeSubmit,
  Count,
}

/// <summary>
/// CPU time per frame, split by <see cref="FramePhase"/>, plus managed allocations, for the
/// stress mode on desktop (--stress) and in the browser (?stress=). Off unless
/// <see cref="Enabled"/>; then it costs two timestamps per phase. Only CPU time on this thread:
/// GPU work (and, with a software renderer, the rasterizer threads) is not in it.
/// </summary>
public static class FrameProfile
{
  public static bool Enabled { get; set; }

  private static readonly long[] started = new long[(int)FramePhase.Count];
  private static readonly long[] allocStarted = new long[(int)FramePhase.Count];
  private static readonly long[] frameAlloc = new long[(int)FramePhase.Count];
  private static readonly long[] phaseAlloc = new long[(int)FramePhase.Count];
  private static readonly double[] frame = new double[(int)FramePhase.Count];
  private static readonly List<double>[] samples = { new(4096), new(4096), new(4096) };
  private static readonly List<double> totals = new(4096);
  private static readonly long[] detailStarted = new long[(int)FrameDetail.Count];
  private static readonly double[] detailFrame = new double[(int)FrameDetail.Count];
  private static readonly double[] detailTotal = new double[(int)FrameDetail.Count];
  private static long allocStart, allocTotal;
  private static int frames, measured;
  private static readonly Stopwatch wall = new();

  /// <summary>Frames ignored at the start (JIT, atlas baking, pools warming up).</summary>
  public static int Warmup { get; set; } = 120;

  public static int MeasuredFrames => measured;

  /// <summary>Wall-clock seconds since the measuring window started.</summary>
  public static double WindowSeconds => wall.Elapsed.TotalSeconds;

  public static void Begin(FramePhase phase)
  {
    if (!Enabled) return;
    started[(int)phase] = Stopwatch.GetTimestamp();
    allocStarted[(int)phase] = GC.GetAllocatedBytesForCurrentThread();
  }

  public static void End(FramePhase phase)
  {
    if (!Enabled) return;
    frame[(int)phase] += Stopwatch.GetElapsedTime(started[(int)phase]).TotalMilliseconds;
    frameAlloc[(int)phase] += GC.GetAllocatedBytesForCurrentThread() - allocStarted[(int)phase];
  }

  public static void Begin(FrameDetail detail)
  {
    if (Enabled) detailStarted[(int)detail] = Stopwatch.GetTimestamp();
  }

  public static void End(FrameDetail detail)
  {
    if (Enabled) detailFrame[(int)detail] += Stopwatch.GetElapsedTime(detailStarted[(int)detail]).TotalMilliseconds;
  }

  public static void BeginFrame()
  {
    if (!Enabled) return;
    Array.Clear(frame);
    Array.Clear(frameAlloc);
    Array.Clear(detailFrame);
    allocStart = GC.GetAllocatedBytesForCurrentThread();
    if (frames == Warmup) wall.Restart();
  }

  public static void EndFrame()
  {
    if (!Enabled) return;
    if (frames++ < Warmup) return;
    double total = 0;
    for (int p = 0; p < (int)FramePhase.Count; p++)
    {
      samples[p].Add(frame[p]);
      total += frame[p];
      phaseAlloc[p] += frameAlloc[p];
    }
    totals.Add(total);
    for (int d = 0; d < (int)FrameDetail.Count; d++) detailTotal[d] += detailFrame[d];
    allocTotal += GC.GetAllocatedBytesForCurrentThread() - allocStart;
    measured++;
  }

  /// <summary>Forgets what was measured (keeps the warm-up done).</summary>
  public static void ResetWindow()
  {
    foreach (var list in samples) list.Clear();
    totals.Clear();
    allocTotal = 0;
    Array.Clear(phaseAlloc);
    Array.Clear(detailTotal);
    measured = 0;
    wall.Restart();
  }

  /// <summary>One line: average and 95th percentile per phase, total, allocations and frame rate.</summary>
  public static string Report(string label)
  {
    if (totals.Count == 0) return $"{label}: nothing measured yet";
    var b = new System.Text.StringBuilder();
    b.Append(label).Append(": ").Append(totals.Count).Append(" frames; CPU ms per frame avg/p95 ");
    b.Append("sim ").Append(Stats(samples[(int)FramePhase.Simulation]));
    b.Append(", client ").Append(Stats(samples[(int)FramePhase.Client]));
    b.Append(", draw ").Append(Stats(samples[(int)FramePhase.Draw]));
    b.Append(", total ").Append(Stats(totals));
    double count = totals.Count;
    b.Append(" (draw avg: world ").Append((detailTotal[(int)FrameDetail.World] / count).ToString("0.00"))
      .Append(" incl. sprite submit ").Append((detailTotal[(int)FrameDetail.QuadSubmit] / count).ToString("0.00"))
      .Append(" and shape submit ").Append((detailTotal[(int)FrameDetail.ShapeSubmit] / count).ToString("0.00"))
      .Append(", ui ").Append((detailTotal[(int)FrameDetail.Ui] / count).ToString("0.00")).Append(')');
    double seconds = wall.Elapsed.TotalSeconds;
    int n = totals.Count;
    b.Append("; ").Append((allocTotal / (double)n).ToString("0")).Append(" bytes allocated per frame (sim ")
      .Append((phaseAlloc[0] / (double)n).ToString("0")).Append(", client ").Append((phaseAlloc[1] / (double)n).ToString("0"))
      .Append(", draw ").Append((phaseAlloc[2] / (double)n).ToString("0")).Append(')');
    if (seconds > 0) b.Append("; ").Append((totals.Count / seconds).ToString("0.0")).Append(" fps wall");
    return b.ToString();
  }

  private static string Stats(List<double> values)
  {
    if (values.Count == 0) return "-";
    var sorted = values.ToArray();
    Array.Sort(sorted);
    double sum = 0;
    foreach (double v in sorted) sum += v;
    return $"{sum / sorted.Length:0.00}/{sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))]:0.00}";
  }
}
