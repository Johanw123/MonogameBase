using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// How the crowd and the local hero move on a client's screen, measured like the client's
/// profiler ("crowd motion"): positions as the renderer draws them (the exposed pair lerped by
/// the interpolation alpha), frame to frame; a jump is a move faster than
/// <see cref="CrowdMeter.JumpSpeed"/>. Every fodder jump is blamed on what happened to that body
/// on the host just before (knockback or pull, stun or root, stopping or starting, a speed
/// status, a sharp turn, a fresh spawn) or on the client's render clock.
/// </summary>
public static class MotionTests
{
  public static void Register(TestRunner t)
  {
    t.Add("motion test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms", Start("test.horde1500", 2), 1, 60, 10, 70, false, 41));
    t.Add("motion test.horde1500 4p 60ms", () => Run("test.horde1500, 4 players, 60 ms", Start("test.horde1500", 4), 3, 60, 10, 70, false, 43));
    t.Add("motion test.horde5000 4p 150ms", () => Run("test.horde5000, 4 players, 150 ms", Start("test.horde5000", 4), 3, 150, 25, 70, false, 45));
    t.Add("motion held 3000 4p 60ms", () => Run("held 3,000, 4 players, 60 ms", HordeScenes.Held(3000), 3, 60, 10, 30, false, 47));
    t.Add("motion slow frames test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms, client at 15-30 fps with 150 ms stalls", Start("test.horde1500", 2), 1, 60, 10, 70, true, 49));
    t.Add("motion slow frames test.horde5000 4p 150ms", () => Run("test.horde5000, 4 players, 150 ms, clients at 15-30 fps with 150 ms stalls", Start("test.horde5000", 4), 3, 150, 25, 70, true, 51));
    t.Add("motion slow host test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms, host and client at 15-30 fps with 150 ms stalls", Start("test.horde1500", 2), 1, 60, 10, 70, true, 53, slowHost: true));
    t.Add("motion slow host test.horde5000 4p 60ms", () => Run("test.horde5000, 4 players, 60 ms, host and clients at 15-30 fps with 150 ms stalls", Start("test.horde5000", 4), 3, 60, 10, 70, true, 55, slowHost: true));
    t.Add("motion slow clock test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms, client game clock at 85 % of real time, 15-30 fps", Start("test.horde1500", 2), 1, 60, 10, 70, true, 61, clockScale: 0.85));
    t.Add("motion fast clock test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms, client game clock at 110 % of real time", Start("test.horde1500", 2), 1, 60, 10, 70, false, 63, clockScale: 1.1));
    t.Add("motion freezes test.horde1500 2p 60ms", () => Run("test.horde1500, 2 players, 60 ms, host and client at 15-30 fps with 150 ms stalls and 300-500 ms freezes", Start("test.horde1500", 2), 1, 60, 10, 70, true, 57, slowHost: true, freezes: true));
    t.Add("motion freezes test.horde5000 4p 60ms", () => Run("test.horde5000, 4 players, 60 ms, host and clients at 15-30 fps with 150 ms stalls and 300-500 ms freezes", Start("test.horde5000", 4), 3, 60, 10, 70, true, 59, slowHost: true, freezes: true));
  }

  private static DirectStart Start(string key, int players) => new() { EncounterKey = key, Act = 1, RoomInAct = 1, Players = players };

  /// <summary>15-30 frames per second at random, and now and then a 150 ms frame; with <paramref name="freezes"/> also a 300-500 ms freeze every 20 s or so.</summary>
  public static Func<double> SlowFrames(int seed, bool freezes = false)
  {
    var rng = new Random(seed);
    return () =>
    {
      double r = rng.NextDouble();
      if (freezes && r < 0.0025) return 0.3 + rng.NextDouble() * 0.2;
      return r < 0.03 ? 0.15 : 1.0 / 30 + rng.NextDouble() * (1.0 / 15 - 1.0 / 30);
    };
  }

  private static void Run(string title, DirectStart start, int clients, double latencyMs, double jitterMs, double seconds, bool slow, ulong seed, bool slowHost = false, bool freezes = false, double clockScale = 1.0)
  {
    using var rig = new Rig(seed, latencyMs, jitterMs, start: start) { Verify = true };
    if (slowHost) rig.HostPacing = SlowFrames((int)seed + 100, freezes);
    for (int i = 0; i < clients; i++) rig.Join("C" + i);
    rig.JoinAllConnected();
    Scenes.StartRun(rig, fights: true, maxSeconds: 30);
    Check.True(rig.RunUntil(() => rig.Host.Game.Phase == RunPhase.Combat, 30), "reached the horde");
    HordeScenes.Toughen(rig.Host.Game);
    var host = new HostMotion();
    rig.Host.BeforeTick += _ => host.Update(rig.Host.CurrentSnapshot);
    var meters = new CrowdMeter[clients];
    for (int i = 0; i < clients; i++)
    {
      meters[i] = new CrowdMeter();
      if (slow) rig.ClientPacing[i] = SlowFrames((int)seed + i, freezes);
      rig.ClientTimeScale[i] = clockScale;
    }
    rig.AfterClient = (i, dt) => meters[i].Sample(rig.Clients[i], dt, host);
    // Joining and the first states are over by now; measure the fight.
    rig.Run(60);
    foreach (var m in meters) m.Reset();
    for (int i = 0; i < clients; i++)
    {
      rig.Meter(i).Down.Reset();
      rig.Checks[i].ResetFodderStats();
    }
    double started = rig.Time;
    int peak = 0;
    while (rig.Host.Game.Phase == RunPhase.Combat && rig.Time - started < seconds)
    {
      rig.Frame();
      host.Update(rig.Host.CurrentSnapshot);
      peak = Math.Max(peak, rig.Host.Fodder.Count);
    }
    Report(title, rig, meters, rig.Time - started, peak);
    for (int i = 0; i < clients; i++)
    {
      Check.Equal(OnlineState.Connected, rig.Clients[i].State, $"client {i}");
      Check.Equal(0, rig.Checks[i].Mismatches, rig.Checks[i].FirstMismatch);
      rig.Checks[i].AssertFodder();
    }
  }

  public static void Report(string title, Rig rig, CrowdMeter[] meters, double seconds, int peak)
  {
    var rows = new List<string[]>();
    for (int i = 0; i < meters.Length; i++)
    {
      var m = meters[i];
      var check = rig.Checks[i];
      for (int near = 1; near >= 0; near--)
      {
        var b = near == 1 ? m.NearBand : m.FarBand;
        rows.Add(new[]
        {
          $"client {i} " + (near == 1 ? "near" : "far"),
          Scenes.Fmt(rig.Meter(i).Down.BytesPerSecond / 1024),
          near == 1 ? $"{check.FodderNear.Mean:0.0} / {check.FodderNear.Percentile(0.99):0.0} / {check.FodderNear.Max:0}" : $"{check.FodderFar.Mean:0.0} / {check.FodderFar.Percentile(0.99):0.0} / {check.FodderFar.Max:0}",
          $"{b.BodyTicks / 1000:0}k",
          $"{b.PerThousandTicks:0.000}",
          b.Jumps == 0 ? "-" : $"{b.Length / b.Jumps:0} / {b.Max:0}",
          b.Over64.ToString(),
          b.Causes(),
          b.Snapped.ToString(),
          $"{1000.0 * b.Reversals / Math.Max(1, b.Samples):0.0} / {1000.0 * b.Stalls / Math.Max(1, b.Samples):0.0}",
        });
      }
    }
    Scenes.Table($"Crowd motion, {title}: {seconds:0} s, fodder peak {peak}",
      new[] { "", "KB/s", "error mean/p99/max", "body-ticks", "jumps per 1000 body-ticks", "jump mean/max", "over 64", "jumps by cause", "of them snapped", "reversals / stalls per 1000 frames" }, rows);
    for (int i = 0; i < meters.Length; i++)
    {
      var m = meters[i];
      var p = rig.Clients[i].Prediction;
      Console.WriteLine($"  client {i} hero: {m.HeroSamples} frames, jumps {m.HeroJumps} (mean {(m.HeroJumps > 0 ? m.HeroJumpLength / m.HeroJumps : 0):0}, longest {m.HeroLongest:0} units; {m.HeroCauses()}), " +
        $"prediction error mean {(p.ErrorCount > 0 ? p.ErrorSum / p.ErrorCount : 0):0.00} max {p.ErrorMax:0.0}, snaps {p.Snaps}; frames {m.Frames}, mean frame {1000 * m.FrameSeconds / Math.Max(1, m.Frames):0} ms, render clock jumps {m.ClockJumps}");
      var peer = FindPeer(rig, rig.Clients[i].LocalPlayerId);
      if (peer != null) Console.WriteLine($"    host input buffer: received {peer.Inputs.Received}, starved {peer.Inputs.Starves}, skipped {peer.Inputs.Skipped} (overflow {peer.Inputs.Dropped})");
      if (Environment.GetEnvironmentVariable("LABGAME_MOTION_EXAMPLES") != null)
        foreach (var e in m.HeroExamples) Console.WriteLine("    " + e);
      if (Environment.GetEnvironmentVariable("LABGAME_MOTION_EXAMPLES") != null)
        foreach (var e in m.JumpExamples) Console.WriteLine("    near jump: " + e);
    }
  }

  private static RemotePeer? FindPeer(Rig rig, int player)
  {
    foreach (var p in rig.Host.Peers)
      if (p.PlayerId == player) return p;
    return null;
  }
}

/// <summary>Host side: what happened to each fodder lately, tick by tick (to blame the client's jumps on).</summary>
public sealed class HostMotion
{
  public enum Cause : byte { Clock, Spawn, HostFast, Knock, Immobile, StopStart, Speed, Turn, Other, Count }

  /// <summary>Events this many ticks before the frame's earlier render tick still count.</summary>
  public const int Window = 10;

  private int[] seen = new int[256], born = new int[256];
  private float[] x = new float[256], y = new float[256], sx = new float[256], sy = new float[256];
  private byte[] state = new byte[256];
  private int[] knock = new int[256], immobile = new int[256], stopStart = new int[256], speed = new int[256], turn = new int[256], fast = new int[256];
  private int lastTick = -1;
  private const int Ring = 16;
  private float[] ringX = new float[256 * Ring], ringY = new float[256 * Ring];
  private ulong[] ringLook = new ulong[256 * Ring];

  private const byte Imm = 1, Mov = 2, Spd = 4;

  /// <summary>The host's steps of a body over the last ticks up to <paramref name="to"/> (diagnostics).</summary>
  public string History(int slot, int to)
  {
    if ((uint)slot >= (uint)seen.Length) return "";
    var sb = new System.Text.StringBuilder();
    for (int t = to - 8; t <= to && t <= lastTick; t++)
    {
      int a = slot * Ring + (t - 1 + Ring * 1000) % Ring, b = slot * Ring + (t + Ring * 1000) % Ring;
      float dx = ringX[b] - ringX[a], dy = ringY[b] - ringY[a];
      var st = FodderModel.LookStatuses(ringLook[b]);
      sb.Append($" {t}:{MathF.Sqrt(dx * dx + dy * dy):0}{(st & (StatusFlags.Stun | StatusFlags.Root | StatusFlags.Displaced | StatusFlags.Slow | StatusFlags.Chill)) switch { 0 => "", var f => "(" + f + ")" }}");
    }
    return sb.ToString();
  }

  public void Update(Snapshot s)
  {
    if (s.Tick == lastTick) return;
    lastTick = s.Tick;
    int tick = s.Tick;
    for (int i = FodderModel.TailStart(s); i < s.UnitCount; i++)
    {
      ref readonly var u = ref s.Units[i];
      int slot = u.Id - SimConst.FodderIdBase;
      Ensure(slot + 1);
      var st = u.Statuses;
      byte now = (byte)(((st & (StatusFlags.Stun | StatusFlags.Root)) != 0 || u.Action == UnitAction.Stunned ? Imm : 0)
        | (u.Action == UnitAction.Moving ? Mov : 0)
        | ((st & (StatusFlags.Slow | StatusFlags.Haste | StatusFlags.Chill)) != 0 ? Spd : 0));
      bool fresh = seen[slot] != tick - 1;
      seen[slot] = tick;
      float px = u.Position.X, py = u.Position.Y;
      if (fresh)
      {
        born[slot] = tick;
        knock[slot] = immobile[slot] = stopStart[slot] = speed[slot] = turn[slot] = fast[slot] = int.MinValue / 2;
        sx[slot] = sy[slot] = 0f;
      }
      else
      {
        float dx = px - x[slot], dy = py - y[slot];
        float a2 = dx * dx + dy * dy, b2 = sx[slot] * sx[slot] + sy[slot] * sy[slot];
        if (a2 > 2.25f && b2 > 2.25f && dx * sx[slot] + dy * sy[slot] < 0.5f * MathF.Sqrt(a2 * b2)) turn[slot] = tick;
        // Faster than a jump on the host itself.
        float most = CrowdMeter.JumpSpeed * SimConst.TickSeconds;
        if (a2 > most * most) fast[slot] = tick;
        byte was = state[slot];
        if (((was ^ now) & Imm) != 0) immobile[slot] = tick;
        if (((was ^ now) & Mov) != 0) stopStart[slot] = tick;
        if (((was ^ now) & Spd) != 0) speed[slot] = tick;
        sx[slot] = dx;
        sy[slot] = dy;
      }
      if ((st & StatusFlags.Displaced) != 0) knock[slot] = tick;
      state[slot] = now;
      int r = slot * Ring + tick % Ring;
      ringX[r] = px;
      ringY[r] = py;
      ringLook[r] = FodderModel.PackLook(u.Action, u.Statuses);
      x[slot] = px;
      y[slot] = py;
    }
  }

  /// <summary>The likeliest reason for a jump of the body in <paramref name="slot"/> shown between ticks <paramref name="from"/> and <paramref name="to"/>.</summary>
  public Cause Blame(int slot, int from, int to)
  {
    if ((uint)slot >= (uint)seen.Length) return Cause.Other;
    from -= Window;
    // The host runs ahead of what the client shows: an event still going on at a later tick counts too.
    bool In(int t) => t >= from;
    if (In(born[slot])) return Cause.Spawn;
    if (In(fast[slot])) return Cause.HostFast;
    if (In(knock[slot])) return Cause.Knock;
    if (In(immobile[slot])) return Cause.Immobile;
    if (In(stopStart[slot])) return Cause.StopStart;
    if (In(speed[slot])) return Cause.Speed;
    if (In(turn[slot])) return Cause.Turn;
    return Cause.Other;
  }

  private void Ensure(int n)
  {
    if (seen.Length >= n) return;
    int size = Math.Max(n, seen.Length * 2);
    int old = seen.Length;
    Array.Resize(ref seen, size);
    Array.Resize(ref born, size);
    Array.Resize(ref x, size);
    Array.Resize(ref y, size);
    Array.Resize(ref sx, size);
    Array.Resize(ref sy, size);
    Array.Resize(ref state, size);
    Array.Resize(ref knock, size);
    Array.Resize(ref immobile, size);
    Array.Resize(ref stopStart, size);
    Array.Resize(ref speed, size);
    Array.Resize(ref turn, size);
    Array.Resize(ref fast, size);
    Array.Resize(ref ringX, size * Ring);
    Array.Resize(ref ringY, size * Ring);
    Array.Resize(ref ringLook, size * Ring);
    for (int i = old; i < size; i++) seen[i] = int.MinValue / 2;
  }
}

/// <summary>One client's crowd and hero motion on screen (see <see cref="MotionTests"/>).</summary>
public sealed class CrowdMeter
{
  /// <summary>Drawn speed above which a move is a jump (the client's profiler uses the same).</summary>
  public const float JumpSpeed = 1200f;
  /// <summary>Bodies this close to the local hero count as near.</summary>
  public const float Near = 1200f;
  /// <summary>The renderer does not interpolate a body further than this between two snapshots (Scene.TeleportDistance, UnitJumpPerTick).</summary>
  private const float TeleportDistance = 400f, JumpPerTick = 150f;

  public sealed class Band
  {
    public long Samples, Jumps, Over64, Snapped, Reversals, Stalls;
    public double BodyTicks, Length;
    public float Max;
    public readonly long[] ByCause = new long[(int)HostMotion.Cause.Count];
    public double PerThousandTicks => BodyTicks > 0 ? 1000.0 * Jumps / BodyTicks : 0;

    public string Causes()
    {
      var parts = new List<string>();
      for (int c = 0; c < ByCause.Length; c++)
        if (ByCause[c] > 0) parts.Add($"{(HostMotion.Cause)c} {ByCause[c]}");
      return parts.Count == 0 ? "-" : string.Join(", ", parts);
    }

    public void Clear()
    {
      Samples = Jumps = Over64 = Snapped = Reversals = Stalls = 0;
      BodyTicks = Length = 0;
      Max = 0;
      Array.Clear(ByCause);
    }
  }

  public readonly Band NearBand = new(), FarBand = new();
  public long HeroSamples, HeroJumps, Frames, ClockJumps;
  public double HeroJumpLength, FrameSeconds;
  public float HeroLongest;
  /// <summary>Hero jumps: a prediction snap, the hero just got or lost free control, a long frame, anything else, or the host moved it that fast too (dash, blink).</summary>
  public readonly long[] HeroByCause = new long[5];
  private static readonly string[] HeroCauseNames = { "snap", "control change", "long frame", "other", "as fast on the host" };
  public readonly List<string> HeroExamples = new();
  public readonly List<string> JumpExamples = new();
  /// <summary>LABGAME_MOTION_EXAMPLES: any value prints examples; a cause name keeps only hero jumps of that cause.</summary>
  private static readonly string? ExampleFilter = Environment.GetEnvironmentVariable("LABGAME_MOTION_EXAMPLES");

  private Vector2[] last = new Vector2[256], lastDelta = new Vector2[256];
  private int[] lastFrame = new int[256];
  private int frame = 10;
  private double lastRender = -1;
  private Vector2 heroLast;
  private bool heroHad;
  private int heroSnaps;
  private bool heroFree;
  private int freeChangedFrame = -1000;

  public string HeroCauses()
  {
    var parts = new List<string>();
    for (int c = 0; c < HeroByCause.Length; c++)
      if (HeroByCause[c] > 0) parts.Add($"{HeroCauseNames[c]} {HeroByCause[c]}");
    return parts.Count == 0 ? "-" : string.Join(", ", parts);
  }

  public void Reset()
  {
    NearBand.Clear();
    FarBand.Clear();
    HeroSamples = HeroJumps = Frames = ClockJumps = 0;
    HeroJumpLength = FrameSeconds = 0;
    HeroLongest = 0;
    Array.Clear(HeroByCause);
    HeroExamples.Clear();
  }

  public void Sample(ClientSession c, float dt, HostMotion host)
  {
    frame++;
    var cur = c.CurrentSnapshot;
    var prev = c.PreviousSnapshot;
    if (c.State != OnlineState.Connected || cur.UnitCount == 0 || dt <= 0f || c.Timeline.Count < 2)
    {
      heroHad = false;
      lastRender = -1;
      return;
    }
    Frames++;
    FrameSeconds += dt;
    double render = c.Timeline.RenderTick;
    bool clockJump = lastRender >= 0 && render - lastRender > dt * SimConst.TicksPerSecond * 1.5 + 0.25;
    if (clockJump) ClockJumps++;
    int fromTick = lastRender >= 0 ? (int)Math.Floor(lastRender) : cur.Tick;
    lastRender = render;
    float alpha = c.InterpolationAlpha;
    float jump = JumpSpeed * dt;
    float jump2 = jump * jump;

    // The local hero, as drawn (the predicted position is put into both exposed snapshots).
    bool heroSeen = false;
    var heroPos = Vector2.Zero;
    if (cur.TryGetHero(c.LocalPlayerId, out var hs) && cur.TryGetUnit(hs.UnitId, out var hu))
    {
      heroSeen = true;
      heroPos = hu.Position;
    }
    var pred = c.Prediction;
    if (pred.Free != heroFree)
    {
      heroFree = pred.Free;
      freeChangedFrame = frame;
    }
    if (heroSeen)
    {
      if (heroHad)
      {
        HeroSamples++;
        float d = Vector2.Distance(heroPos, heroLast);
        if (d > jump)
        {
          HeroJumps++;
          HeroJumpLength += d;
          HeroLongest = MathF.Max(HeroLongest, d);
          // As fast on the host (a dash or blink): the raw snapshots around the render clock.
          c.Timeline.Pair(out var ra, out int raTick, out _, out var rb, out int rbTick, out _, out _);
          bool hostFast = false;
          if (rbTick > raTick && ra.TryGetUnit(hs.UnitId, out var ua) && rb.TryGetUnit(hs.UnitId, out var ub))
            hostFast = Vector2.Distance(ua.Position, ub.Position) / (rbTick - raTick) * SimConst.TicksPerSecond > JumpSpeed;
          int cause = hostFast ? 4 : pred.Snaps != heroSnaps ? 0 : frame - freeChangedFrame <= 20 ? 1 : dt >= 0.1f ? 2 : 3;
          HeroByCause[cause]++;
          if (HeroExamples.Count < 12 && (ExampleFilter is not { Length: > 1 } || HeroCauseNames[cause].StartsWith(ExampleFilter)))
            HeroExamples.Add($"frame {frame}: {d:0} units in {dt * 1000:0} ms: {HeroCauseNames[cause]}, last error {pred.LastError:0.0}, offset {pred.Offset.Length():0.0}, blend {pred.Blend.Length():0.0}, free {pred.Free} (changed {frame - freeChangedFrame} frames ago), host action {pred.ServerAction}, unacked {pred.LatestSeq - pred.Acked}");
        }
      }
      heroLast = heroPos;
      heroHad = true;
    }
    else heroHad = false;
    heroSnaps = pred.Snaps;

    // The crowd, as drawn.
    int p = FodderModel.TailStart(prev);
    float teleport = MathF.Min(TeleportDistance, JumpPerTick * Math.Max(1, cur.Tick - prev.Tick));
    float teleport2 = teleport * teleport;
    float near2 = Near * Near;
    double ticks = dt * SimConst.TicksPerSecond;
    for (int i = FodderModel.TailStart(cur); i < cur.UnitCount; i++)
    {
      ref readonly var u = ref cur.Units[i];
      while (p < prev.UnitCount && prev.Units[p].Id < u.Id) p++;
      var pos = u.Position;
      if (p < prev.UnitCount && prev.Units[p].Id == u.Id && Vector2.DistanceSquared(prev.Units[p].Position, u.Position) < teleport2)
        pos = Vector2.Lerp(prev.Units[p].Position, u.Position, alpha);
      int slot = u.Id - SimConst.FodderIdBase;
      Ensure(slot + 1);
      if (lastFrame[slot] == frame - 1)
      {
        bool near = heroSeen && Vector2.DistanceSquared(pos, heroPos) < near2;
        var band = near ? NearBand : FarBand;
        band.Samples++;
        band.BodyTicks += ticks;
        var delta = pos - last[slot];
        float d2 = delta.LengthSquared();
        if (d2 > jump2)
        {
          float d = MathF.Sqrt(d2);
          band.Jumps++;
          band.Length += d;
          band.Max = MathF.Max(band.Max, d);
          if (d > 64f) band.Over64++;
          var cause = clockJump ? HostMotion.Cause.Clock : host.Blame(slot, fromTick, cur.Tick);
          band.ByCause[(int)cause]++;
          if (near && JumpExamples.Count < 8 && cause != HostMotion.Cause.HostFast)
            JumpExamples.Add($"slot {slot} {d:0} units in {dt * 1000:0} ms ({cause}), shown ticks {prev.Tick}-{cur.Tick} at {render:0.0}; host steps{host.History(slot, cur.Tick)}");
          int snapped = c.Fodder.SnapTick(slot);
          if (snapped >= fromTick - 2 && snapped <= cur.Tick) band.Snapped++;
        }
        else
        {
          bool movedBefore = lastDelta[slot].LengthSquared() > 0.25f;
          if (d2 > 0.25f && movedBefore && Vector2.Dot(delta, lastDelta[slot]) < 0f) band.Reversals++;
          if (u.Action == UnitAction.Moving && d2 < 0.0025f && movedBefore) band.Stalls++;
        }
        lastDelta[slot] = delta;
      }
      else lastDelta[slot] = default;
      last[slot] = pos;
      lastFrame[slot] = frame;
    }
  }

  private void Ensure(int n)
  {
    if (last.Length >= n) return;
    int size = Math.Max(n, last.Length * 2);
    Array.Resize(ref last, size);
    Array.Resize(ref lastDelta, size);
    Array.Resize(ref lastFrame, size);
  }
}
