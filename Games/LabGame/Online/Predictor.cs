using System;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>What the newest state says about the local hero.</summary>
internal struct ServerHero
{
  public int Tick;
  public uint Ack;
  public Vector2 Position;
  public UnitAction Action;
  public StatusFlags Statuses;
  public HeroLife Life;
  public float MoveSpeed;
  public float Radius;
  public int UnitId;
  public RunPhase Phase;
  public RoomGeometry? Geometry;
  /// <summary>Changes whenever the room (layout or room number) changes.</summary>
  public int Epoch;
}

/// <summary>
/// Client-side prediction of the local hero's ground movement. Every input tick moves the
/// predicted hero with <see cref="HeroMotion.Step"/> (the function the host runs). Every state
/// from the host restarts from the authoritative position after the last input the host applied
/// and replays the inputs it has not applied yet. The difference to the previous prediction goes
/// into a visual offset that decays quickly. While the hero is not under free control (dashing,
/// stunned, rooted, knocked back, locked in a cast, dead) inputs do not move it and it is drawn
/// where the host had it, interpolated like every other unit. Switching between the two, and
/// corrections too large to smooth quickly, blend over at a bounded speed, so the drawn hero
/// never jumps; only teleports (room change, respawn, blinks) snap.
/// </summary>
internal sealed class Predictor
{
  private const int History = 256;
  /// <summary>Faster than this between two states is a teleport (blink, room entry), not movement: snap.</summary>
  private const float TeleportUnitsPerTick = 100f;

  private readonly uint[] seqs = new uint[History];
  private readonly PlayerInput[] inputs = new PlayerInput[History];
  private readonly Vector2[] after = new Vector2[History];
  private readonly bool[] moved = new bool[History];
  private float lastSpeed;
  private bool wasFree;
  private Vector2 lastServerPosition;
  private int lastServerTick;
  /// <summary>First input not to predict as a walk (a movement ability starts there), 0 for none.</summary>
  private uint freezeFrom;

  // Error window for NetStats.
  private double windowStart;
  private double windowSum;
  private int windowCount;
  private float windowMax;

  public bool Active { get; private set; }
  public Vector2 Predicted { get; private set; }
  public Vector2 Offset { get; private set; }
  public Vector2 Display { get; private set; }
  public uint LatestSeq { get; private set; }
  public uint Acked { get; private set; }
  public bool Free { get; private set; }
  public float Speed { get; private set; }
  public float Radius { get; private set; }
  public RoomGeometry? Geometry { get; private set; }
  public int Epoch { get; private set; } = int.MinValue;
  public int UnitId { get; private set; }
  public HeroLife Life { get; private set; }
  public UnitAction ServerAction { get; private set; }

  // Totals for tests and stats.
  public double ErrorSum { get; private set; }
  public int ErrorCount { get; private set; }
  public float ErrorMax { get; private set; }
  public float LastError { get; private set; }
  public int Snaps { get; private set; }
  public float WindowMean { get; private set; }
  public float WindowMax { get; private set; }

  public void ResetErrorTotals()
  {
    ErrorSum = 0;
    ErrorCount = 0;
    ErrorMax = 0;
  }

  public void Deactivate() => Active = false;

  private bool CanStep(uint seq, int maxTicks) => Active && Free && Geometry != null && Speed > 0f && seq - Acked <= (uint)maxTicks
    && (freezeFrom == 0 || seq < freezeFrom);

  /// <summary>
  /// A movement ability (dash, blink) was cast with input <paramref name="seq"/>: the host will
  /// not walk the hero from there, so stop predicting walks until the host has applied that
  /// input and its state says what really happened. Without this the hero would walk on for a
  /// round trip and be pulled back when the dash shows up.
  /// </summary>
  public void FreezeFrom(uint seq)
  {
    if (!Active || !Free || seq <= Acked) return;
    freezeFrom = freezeFrom == 0 ? seq : Math.Min(freezeFrom, seq);
    // The last frame showed part of a walk step that will not happen now: keep the hero where
    // it was drawn and let the offset take it back gently.
    Offset = Display - Predicted;
  }

  /// <summary>One input tick: records the input (as the host will see it) and moves the prediction.</summary>
  public void OnInput(uint seq, in PlayerInput input, int maxTicks)
  {
    int i = (int)(seq % History);
    seqs[i] = seq;
    inputs[i] = input;
    LatestSeq = seq;
    if (CanStep(seq, maxTicks))
    {
      Predicted = HeroMotion.Step(Predicted, input.Move, Speed, Radius, SimConst.TickSeconds, Geometry!);
      moved[i] = true;
    }
    else moved[i] = false;
    after[i] = Predicted;
  }

  /// <summary>Reconciles with a new authoritative state.</summary>
  public void OnServer(in ServerHero s, double now, OnlineOptions options)
  {
    bool free = s.Phase != RunPhase.Lobby && s.Life == HeroLife.Alive
      && s.Action is not (UnitAction.Dashing or UnitAction.Stunned or UnitAction.Downed or UnitAction.Spawning or UnitAction.Casting)
      && (s.Statuses & (StatusFlags.Stun | StatusFlags.Root | StatusFlags.Displaced)) == 0;
    if (s.MoveSpeed > 0f) lastSpeed = s.MoveSpeed;
    bool hard = !Active || s.Epoch != Epoch || s.UnitId != UnitId || !ReferenceEquals(s.Geometry, Geometry)
      || (Life != HeroLife.Alive && s.Life == HeroLife.Alive)
      || Vector2.Distance(s.Position, lastServerPosition) > TeleportUnitsPerTick * Math.Max(1, s.Tick - lastServerTick);
    lastServerPosition = s.Position;
    lastServerTick = s.Tick;

    // How far off was the prediction of the input the host just applied?
    if (!hard && s.Ack > Acked && s.Ack <= LatestSeq)
    {
      int ia = (int)(s.Ack % History);
      if (seqs[ia] == s.Ack && moved[ia] && wasFree && free)
      {
        float err = Vector2.Distance(s.Position, after[ia]);
        LastError = err;
        ErrorSum += err;
        ErrorCount++;
        ErrorMax = MathF.Max(ErrorMax, err);
        windowSum += err;
        windowCount++;
        windowMax = MathF.Max(windowMax, err);
      }
    }
    if (now - windowStart >= 1.0)
    {
      WindowMean = windowCount > 0 ? (float)(windowSum / windowCount) : 0f;
      WindowMax = windowMax;
      windowSum = 0;
      windowCount = 0;
      windowMax = 0;
      windowStart = now;
    }

    var before = Predicted + Offset;
    bool wasActive = Active;
    bool walkingBefore = wasFree && Active;
    Free = free;
    wasFree = free;
    Speed = s.MoveSpeed > 0f ? s.MoveSpeed : lastSpeed;
    Radius = s.Radius;
    Geometry = s.Geometry;
    Epoch = s.Epoch;
    UnitId = s.UnitId;
    Life = s.Life;
    ServerAction = s.Action;
    // The host never acknowledges an input the client has not sent; guard against a reset anyway.
    Acked = s.Ack <= LatestSeq ? s.Ack : LatestSeq;
    Active = true;
    if (freezeFrom != 0 && (Acked >= freezeFrom || hard)) freezeFrom = 0;

    var p = s.Position;
    for (uint seq = Acked + 1; seq <= LatestSeq && seq != 0; seq++)
    {
      int i = (int)(seq % History);
      if (seqs[i] != seq) break;
      if (CanStep(seq, options.MaxPredictionTicks))
      {
        p = HeroMotion.Step(p, inputs[i].Move, Speed, Radius, SimConst.TickSeconds, Geometry!);
        moved[i] = true;
      }
      else moved[i] = false;
      after[i] = p;
    }
    Predicted = p;

    var offset = before - p;
    if (hard)
    {
      // A teleport: show it.
      if (wasActive) Snaps++;
      Offset = Vector2.Zero;
      displayValid = false;
    }
    else if (!free || !walkingBefore || offset.LengthSquared() > options.SnapDistance * options.SnapDistance)
    {
      // Control taken or given back, or a correction too large to smooth quickly: the drawn hero
      // blends over to where it belongs at a bounded speed (UpdateDisplay).
      if (offset.LengthSquared() > options.SnapDistance * options.SnapDistance && free && walkingBefore) Snaps++;
      Offset = Vector2.Zero;
      rebase = true;
    }
    else Offset = offset;
  }

  /// <summary>
  /// The hero position to draw this frame. Under free control: the prediction moved on by the
  /// part of the current tick that has passed (with the input held right now, so a key press
  /// shows on the next frame), plus the decaying correction offset. Otherwise
  /// <paramref name="interpolated"/>: where the host had it at the render clock. Plus what is
  /// left of a blend from where it was drawn before a switch or a large correction.
  /// </summary>
  public Vector2 UpdateDisplay(float dt, double partialSeconds, in PlayerInput current, OnlineOptions options, Vector2? interpolated = null)
  {
    var previous = Display;
    float catchUp = CatchUpSpeed * dt;
    if (dt > 0f)
    {
      float keep = MathF.Exp(-dt / MathF.Max(0.001f, options.CorrectionSmoothingSeconds));
      Offset = Shrink(Offset, keep, catchUp);
      Blend = Shrink(Blend, MathF.Exp(-dt / BlendSeconds), catchUp);
    }
    bool follow = !Free && Active && interpolated.HasValue;
    Vector2 pos;
    if (follow) pos = interpolated!.Value;
    else
    {
      pos = Predicted;
      if (partialSeconds > 0 && CanStep(LatestSeq + 1, options.MaxPredictionTicks))
        pos = HeroMotion.Step(pos, current.Move, Speed, Radius, (float)partialSeconds, Geometry!);
    }
    if (!displayValid) Blend = Vector2.Zero;
    else if (rebase || follow != followed) Blend = previous - (follow ? pos : pos + Offset);
    rebase = false;
    followed = follow;
    if (follow)
    {
      Display = pos + Blend;
      displayValid = true;
      previousPredicted = Predicted;
      return Display;
    }
    var display = pos + Offset + Blend;
    // Walking freely, a correction (a slow the host applied a moment ago, say) never drags the
    // hero back against the stick: the hero walks on at a fraction of its speed until the
    // prediction catches up. Large leads still ease back, so a hero blocked by something
    // unseen is not held off.
    if (displayValid && Active && Free && dt > 0f && current.Move != Vector2.Zero)
    {
      var dir = Vector2.Normalize(current.Move);
      float along = Vector2.Dot(display - previous, dir);
      float least = HeldPace * MathF.Max(0f, Vector2.Dot(pos - previousPredicted, dir));
      if (along < least && Vector2.Dot(Offset + Blend, dir) < MaxHeldLead)
      {
        display += dir * (least - along);
        Offset = display - pos - Blend;
      }
    }
    // Walking freely the drawn hero moves no faster than it walks plus a correction's catch-up:
    // a part-tick step shown with the stick held now and taken back when the stick turns by the
    // next tick (or a correction) would otherwise hop. What is held back stays in the offset.
    if (displayValid && Active && Free && dt > 0f)
    {
      var step = display - previous;
      float most = Speed * MaxPaceFactor * dt + catchUp;
      float len2 = step.LengthSquared();
      if (len2 > most * most)
      {
        display = previous + step * (most / MathF.Sqrt(len2));
        Offset = display - pos - Blend;
      }
    }
    Display = display;
    previousPredicted = pos;
    displayValid = true;
    return Display;
  }

  /// <summary>Shrinks an offset by the share <paramref name="keep"/> leaves, but by no more than <paramref name="most"/> units.</summary>
  private static Vector2 Shrink(Vector2 offset, float keep, float most)
  {
    float length = offset.Length();
    if (length < 0.01f) return Vector2.Zero;
    float next = MathF.Max(length * keep, length - most);
    return offset * (next / length);
  }

  /// <summary>What is left of a blend from where the hero was drawn before a switch or a large correction.</summary>
  public Vector2 Blend { get; private set; }
  private bool rebase, followed;
  /// <summary>Time constant of a blend (bounded by <see cref="CatchUpSpeed"/>).</summary>
  private const float BlendSeconds = 0.1f;
  /// <summary>Fastest a correction or blend moves the drawn hero on top of its own movement (units per second).</summary>
  private float CatchUpSpeed => Math.Clamp(Speed * 1.25f, 200f, 600f);

  /// <summary>Largest lead (units ahead of the prediction along the stick) walked off instead of eased back.</summary>
  private const float MaxHeldLead = 96f;
  /// <summary>Share of the predicted walk the hero still shows while a lead is walked off.</summary>
  private const float HeldPace = 0.3f;
  /// <summary>Fastest the drawn hero walks under free control, as a share of its walk speed (plus <see cref="CatchUpSpeed"/>).</summary>
  private const float MaxPaceFactor = 1.1f;
  private bool displayValid;
  private Vector2 previousPredicted;
}
