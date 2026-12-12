using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using LabGame.Net;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>
/// A remote player's session. It never simulates the world: it plays the host's states back on
/// a slightly delayed clock (<see cref="Timeline"/>), predicts only its own hero's ground
/// movement (<see cref="Predictor"/>) and shows that hero at the predicted position in the
/// snapshots it exposes. Events come out when the tick they belong to is displayed. Horde fodder
/// come from the fodder sections (<see cref="FodderReplica"/>) and are appended to each snapshot,
/// so the exposed snapshots look like the host's: other units first, then fodder by id.
/// </summary>
public sealed class ClientSession : IOnlineSession
{
  public const int MaxQueuedEvents = 50_000;
  /// <summary>Events received but not yet due; more than this (a very long stall) drops the oldest.</summary>
  private const int MaxPendingEvents = 100_000;
  private const int MaxPendingCommands = 256;
  /// <summary>A frame longer than this is a stall of this client, not network jitter.</summary>
  private const float StallFrameSeconds = 0.25f;

  private readonly OnlineOptions options;
  private readonly IClientTransport transport;
  private readonly string requestedCode;
  private readonly string playerName;
  private readonly Fragmenter rx = new();
  private double now;
  private double lastHeard;
  private double joinStartedAt = -1;
  private bool welcomed;
  private bool disposed;
  private int stallSecondShown = -1;

  // Decoding.
  private WireSnapshot wireBase = new();
  private WireSnapshot wireNext = new();
  private bool haveBaseline;
  private bool keyframeRequested;
  private readonly ByteWriter official = new(8192);
  private readonly Timeline timeline = new();
  private int firstKeyframeTick = -1;
  private int epoch;
  private int epochRoom = int.MinValue, epochLayout = int.MinValue;
  private RunPhase epochPhase;
  private readonly List<SimEvent> eventScratch = new(256);
  private readonly FodderReplica fodder = new();
  private bool fodderBroken;

  // What the renderer sees.
  private Snapshot exposedPrev = new();
  private Snapshot exposedCur = new();
  private int exposedPrevTick = -1, exposedCurTick = -1;
  private bool exposedPatched;
  private RunView exposedRunView;
  private RunView? latestRunView;
  private readonly List<RunView> pendingRunViews = new();
  private readonly Queue<SimEvent> pendingEvents = new(1024);
  private readonly List<SimEvent> released = new(256);

  // Input and prediction.
  private readonly Predictor predictor = new();
  private PlayerInput latestInput;
  private double inputAccumulator;
  private uint inputSeq;
  private readonly PlayerInput[] tickInputs = new PlayerInput[32];
  private int tickInputCount;
  private uint tickInputFirst;
  private readonly List<(uint Tag, PlayerCommand Command)> pendingCommands = new();
  private double lastFlushAt = double.NegativeInfinity;
  private readonly ByteWriter outgoing = new(256);
  private readonly ByteWriter quantize = new(16);
  private int hostInputBuffer;

  // Ping and stats.
  private double nextPingAt;
  private float rttMs;
  private RateMeter bytesIn, bytesOut, messagesIn, messagesOut, statesIn;

  public ClientSession(ITransportFactory transportFactory, string roomCode, string playerName, OnlineOptions? options = null)
  {
    this.options = (options ?? new OnlineOptions()).Validated();
    requestedCode = (roomCode ?? "").Trim().ToUpperInvariant();
    this.playerName = playerName ?? "";
    exposedRunView = new RunView { Version = -1, Phase = RunPhase.Lobby };
    fodder.Smoothing = this.options.FodderSmoothing;
    fodder.SnapDistance = this.options.FodderSnapDistance;
    fodder.EaseSpeed = this.options.FodderEaseSpeed * SimConst.TickSeconds;
    transport = transportFactory.JoinRoom(roomCode ?? "");
    StatusText = "Connecting to the game server...";
  }

  public int LocalPlayerId { get; private set; } = -1;
  public OnlineState State { get; private set; }
  public string StatusText { get; private set; }
  public string? RoomCode => transport.RoomCode;
  public bool IsHost => false;
  public bool Stalled { get; private set; }
  public float InterpolationAlpha { get; private set; }
  public Snapshot PreviousSnapshot => exposedPrev;
  public Snapshot CurrentSnapshot => exposedCur;
  public RunView RunView => exposedRunView;

  internal Predictor Prediction => predictor;
  internal Timeline Timeline => timeline;
  internal double Now => now;
  /// <summary>Newest authoritative snapshot received (tests compare it with the host).</summary>
  internal Snapshot? NewestSnapshot { get; private set; }
  internal int EventsDropped { get; private set; }
  internal int FirstKeyframeTick => firstKeyframeTick;
  internal int PendingEventCount => pendingEvents.Count;
  internal int KeyframesReceived { get; private set; }
  internal int DeltasReceived { get; private set; }
  internal FodderReplica Fodder => fodder;
  internal int FodderResyncs { get; private set; }
  /// <summary>Stopwatch ticks spent reading states (decode, fodder, events) and presenting (timeline pair, copies, patch).</summary>
  internal long DecodeTime, PresentTime, DecodeAllocated, PresentAllocated;

  public NetStats Stats
  {
    get
    {
      int players = 0;
      if (latestRunView != null)
        foreach (var p in latestRunView.Players)
          if (p.Connected) players++;
      return new NetStats
      {
        PingMs = rttMs,
        SnapshotRate = statesIn.Rate,
        SendIntervalTicks = (int)MathF.Round(timeline.IntervalTicks),
        BytesInPerSecond = bytesIn.Rate,
        BytesOutPerSecond = bytesOut.Rate,
        MessagesInPerSecond = messagesIn.Rate,
        MessagesOutPerSecond = messagesOut.Rate,
        InterpolationDelayMs = timeline.Count > 0 ? (float)((timeline.NewestTick - timeline.RenderTick) * SimConst.TickSeconds * 1000.0) : 0f,
        PredictionErrorMean = predictor.WindowMean,
        PredictionErrorMax = predictor.WindowMax,
        PredictionSnaps = predictor.Snaps,
        HostInputBuffer = hostInputBuffer,
        SecondsSinceHeard = welcomed ? (float)(now - lastHeard) : 0f,
        Players = players,
      };
    }
  }

  public void SetLocalInput(in PlayerInput input) => latestInput = input.Sanitized();

  /// <summary>Queued and sent at the end of the next <see cref="Update"/>, with the input of the tick it was issued before.</summary>
  public void SendCommand(in PlayerCommand command)
  {
    if (!welcomed || State == OnlineState.Disconnected || pendingCommands.Count >= MaxPendingCommands) return;
    uint tag = inputSeq + 1;
    pendingCommands.Add((tag, command));
    if (command.Type == CommandType.CastAbility) AnticipateMovementAbility(command.Slot, tag);
  }

  /// <summary>A dash or blink the host will most likely start: stop walking the predicted hero where it starts.</summary>
  private void AnticipateMovementAbility(int slot, uint tag)
  {
    var me = latestRunView?.Player(LocalPlayerId);
    var hero = me != null ? Content.Heroes.Get(me.Build.HeroId) : null;
    if (hero == null || (uint)slot >= (uint)hero.Abilities.Length) return;
    var ability = hero.Abilities[slot];
    if (ability == null || (ability.Tags & AbilityTags.Movement) == 0) return;
    // On cooldown by the time the command arrives: the cast will fail, keep walking.
    if (NewestSnapshot != null && NewestSnapshot.TryGetHero(LocalPlayerId, out var state)
        && state.Cooldowns[slot] > MathF.Max(0.05f, rttMs * 0.0005f)) return;
    // The host applies the command at the start of the tick that uses input `tag`; a wind-up
    // keeps the hero walking for that long first.
    uint windUp = (uint)MathF.Round(ability.WindUp * SimConst.TicksPerSecond);
    predictor.FreezeFrom(tag + windUp);
  }

  public int DrainEvents(List<SimEvent> into)
  {
    int n = released.Count;
    into.AddRange(released);
    released.Clear();
    return n;
  }

  public void Update(float dt)
  {
    if (disposed) return;
    if (!float.IsFinite(dt) || dt < 0f) dt = 0f;
    now += dt;
    bool stalledFrame = dt > StallFrameSeconds;
    Pump(stalledFrame);
    if (State != OnlineState.Disconnected)
    {
      CheckTimeouts();
      RunInputTicks(dt);
      Flush();
      SendPingIfDue();
    }
    timeline.Advance(now, dt, stalledFrame, options);
    long presentStart = Stopwatch.GetTimestamp();
    long presentAllocated = GC.GetAllocatedBytesForCurrentThread();
    Present(dt);
    PresentTime += Stopwatch.GetTimestamp() - presentStart;
    PresentAllocated += GC.GetAllocatedBytesForCurrentThread() - presentAllocated;
    bytesIn.Update(now);
    bytesOut.Update(now);
    messagesIn.Update(now);
    messagesOut.Update(now);
    statesIn.Update(now);
  }

  // ---- Network in ----

  private void Pump(bool stalledFrame)
  {
    while (State != OnlineState.Disconnected && transport.TryReceive(out var e))
    {
      switch (e.Type)
      {
        case TransportEventType.Connected:
          joinStartedAt = now;
          lastHeard = now;
          StatusText = $"Joining room {transport.RoomCode}...";
          SendHello();
          break;
        case TransportEventType.Disconnected:
          Fail(Protocol.ReasonText(e.Reason, requestedCode.Length > 0 ? requestedCode : null));
          return;
        case TransportEventType.Message:
        {
          lastHeard = now;
          bytesIn.Add(e.Payload.Length + Protocol.RelayHeaderBytes);
          messagesIn.Add(1);
          int got = rx.Accept(e.Payload, out var whole);
          if (got < 0 || (got > 0 && !Handle(whole, stalledFrame)))
          {
            if (State != OnlineState.Disconnected) Fail("The connection failed (bad data from the host).");
            return;
          }
          break;
        }
      }
    }
  }

  private void SendHello()
  {
    outgoing.Reset();
    outgoing.Byte((byte)MsgType.Hello);
    outgoing.UShort(Protocol.Version);
    outgoing.String(playerName.Length > Protocol.MaxNameLength ? playerName.Substring(0, Protocol.MaxNameLength) : playerName);
    Send(outgoing.WrittenSpan);
  }

  private bool Handle(ReadOnlySpan<byte> msg, bool stalledFrame)
  {
    var r = new ByteReader(msg.Slice(1));
    switch ((MsgType)msg[0])
    {
      case MsgType.Welcome:
      {
        ushort version = r.UShort();
        int player = r.Byte();
        r.VarUInt();
        if (!r.Ok || version != Protocol.Version || player >= SimConst.MaxPlayers) return false;
        LocalPlayerId = player;
        welcomed = true;
        StatusText = "Waiting for the game state...";
        nextPingAt = now;
        return true;
      }
      case MsgType.Reject:
      {
        string reason = r.String(1024);
        Fail(r.Ok && reason.Length > 0 ? reason : "The host refused to let you join.");
        return true;
      }
      case MsgType.State:
      {
        if (!welcomed) return true;
        long started = Stopwatch.GetTimestamp();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        bool ok = ReadState(msg, stalledFrame);
        DecodeTime += Stopwatch.GetTimestamp() - started;
        DecodeAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;
        return ok;
      }
      case MsgType.Ping:
      {
        uint stamp = (uint)r.Int();
        if (!r.Ok) return false;
        outgoing.Reset();
        outgoing.Byte((byte)MsgType.Pong);
        outgoing.Int((int)stamp);
        Send(outgoing.WrittenSpan);
        return true;
      }
      case MsgType.Pong:
      {
        uint stamp = (uint)r.Int();
        if (!r.Ok) return false;
        float rtt = (uint)(NowMs - stamp);
        if (rtt < 60_000f) rttMs = rttMs <= 0f ? rtt : rttMs + (rtt - rttMs) * 0.25f;
        return true;
      }
      default:
        return false;
    }
  }

  private uint NowMs => (uint)(long)(now * 1000.0);

  private bool ReadState(ReadOnlySpan<byte> msg, bool stalledFrame)
  {
    var r = new ByteReader(msg.Slice(1));
    var flags = (StateFlags)r.Byte();
    int tick = (int)r.VarUInt();
    bool keyframe = (flags & StateFlags.Keyframe) != 0;
    uint baseTick = keyframe ? 0 : r.VarUInt();
    int acks = r.Byte();
    uint ack = 0;
    for (int i = 0; i < acks; i++)
    {
      int player = r.Byte();
      uint seq = r.VarUInt();
      int depth = r.Byte();
      if (player != LocalPlayerId) continue;
      ack = seq;
      hostInputBuffer = depth;
    }
    if (!r.Ok) return false;
    int offset = 1 + r.Position;

    if ((flags & StateFlags.RunView) != 0)
    {
      if (!Sections.TryRead(msg, ref offset, out var viewBytes)) return false;
      // The version leads the run view: one already held (keyframes repeat it) is not read again.
      var peek = new ByteReader(viewBytes);
      int version = (int)peek.VarUInt();
      if (!peek.Ok) return false;
      if (latestRunView == null || version > latestRunView.Version)
      {
        var view = ReadRunView(viewBytes);
        if (view == null) return false;
        latestRunView = view;
        if (pendingRunViews.Count >= 64) pendingRunViews.RemoveAt(0);
        pendingRunViews.Add(view);
      }
    }
    if (!Sections.TryRead(msg, ref offset, out var snapBytes)) return false;
    bool withFodder = (flags & StateFlags.Fodder) != 0;
    scoped ReadOnlySpan<byte> fodderBytes = default;
    if (withFodder && !Sections.TryRead(msg, ref offset, out fodderBytes)) return false;

    // Snapshot: a keyframe is read as is; a delta is applied to the previous state's records.
    var snap = timeline.Rent();
    bool decoded = false;
    if (keyframe)
    {
      var sr = new ByteReader(snapBytes);
      if (!Snapshot.Read(ref sr, snap)) return false;
      haveBaseline = wireNext.Parse(snapBytes);
      if (haveBaseline) (wireBase, wireNext) = (wireNext, wireBase);
      keyframeRequested = false;
      decoded = true;
      KeyframesReceived++;
      if (firstKeyframeTick < 0) firstKeyframeTick = tick;
    }
    else if (haveBaseline && wireBase.Tick == baseTick)
    {
      var dr = new ByteReader(snapBytes);
      if (SnapshotDelta.Decode(ref dr, wireBase, wireNext) && dr.AtEnd)
      {
        official.Reset();
        wireNext.Write(official);
        var sr = new ByteReader(official.WrittenSpan);
        decoded = Snapshot.Read(ref sr, snap);
      }
      if (decoded)
      {
        (wireBase, wireNext) = (wireNext, wireBase);
        DeltasReceived++;
      }
      else haveBaseline = false;
    }
    if (!decoded && firstKeyframeTick >= 0) RequestKeyframe();

    // Fodder: every section is applied, decoded snapshot or not, so the models stay in step
    // with the host's mirror of them.
    if (withFodder) ApplyFodder(fodderBytes, tick);

    if (decoded)
    {
      if (!fodderBroken) fodder.AppendTo(snap, tick);
      UpdateEpoch(snap);
      timeline.Commit(tick, epoch);
      timeline.OnArrival(tick, now, stalledFrame);
      NewestSnapshot = snap;
      statesIn.Add(1);
      if (LocalPlayerId >= 0) Reconcile(snap, ack);
    }

    if ((flags & StateFlags.Events) != 0)
    {
      if (!Sections.TryReadVarUInt(msg, ref offset, out uint blocks) || !Sections.TryRead(msg, ref offset, out var eventBytes)) return false;
      var er = new ByteReader(eventBytes);
      eventScratch.Clear();
      for (uint i = 0; i < blocks; i++)
        if (!SimEvent.ReadBlock(ref er, eventScratch)) return false;
      if (firstKeyframeTick >= 0)
        foreach (var ev in eventScratch)
        {
          if (ev.Tick < firstKeyframeTick) continue;
          if (pendingEvents.Count >= MaxPendingEvents)
          {
            pendingEvents.Dequeue();
            EventsDropped++;
          }
          pendingEvents.Enqueue(ev);
        }
    }

    if (State == OnlineState.Connecting && firstKeyframeTick >= 0 && latestRunView != null)
    {
      State = OnlineState.Connected;
      StatusText = $"Connected to room {transport.RoomCode}.";
    }
    return true;
  }

  private void ApplyFodder(ReadOnlySpan<byte> bytes, int tick)
  {
    if (bytes.IsEmpty) return;
    bool reset = (bytes[0] & 1) != 0;
    if (fodderBroken && !reset) return;
    var r = new ByteReader(bytes);
    if (fodder.Read(ref r, tick) && r.AtEnd)
    {
      fodderBroken = false;
      return;
    }
    // Out of step with the host: show no crowd until the host starts it over (it does on a keyframe request).
    fodder.Clear();
    fodderBroken = true;
    FodderResyncs++;
    RequestKeyframe();
  }

  private static RunView? ReadRunView(ReadOnlySpan<byte> bytes)
  {
    var r = new ByteReader(bytes);
    return RunView.Read(ref r);
  }

  private void RequestKeyframe()
  {
    if (keyframeRequested) return;
    keyframeRequested = true;
    outgoing.Reset();
    outgoing.Byte((byte)MsgType.NeedKeyframe);
    Send(outgoing.WrittenSpan);
  }

  /// <summary>The room changes (layout, room number or leaving the lobby) start a new epoch: snapshots of different epochs are different rooms.</summary>
  private void UpdateEpoch(Snapshot snap)
  {
    var view = latestRunView;
    int room = view?.RoomNumber ?? -1;
    int layout = view?.LayoutId ?? -1;
    var phase = snap.Phase;
    bool lobbyChange = (epochPhase == RunPhase.Lobby) != (phase == RunPhase.Lobby);
    if (room != epochRoom || layout != epochLayout || lobbyChange)
    {
      epoch++;
      epochRoom = room;
      epochLayout = layout;
    }
    epochPhase = phase;
  }

  private void Reconcile(Snapshot snap, uint ack)
  {
    if (!snap.TryGetHero(LocalPlayerId, out var hero) || !snap.TryGetUnit(hero.UnitId, out var unit))
    {
      predictor.Deactivate();
      return;
    }
    var s = new ServerHero
    {
      Tick = snap.Tick,
      Ack = ack,
      Position = unit.Position,
      Action = unit.Action,
      Statuses = unit.Statuses,
      Life = hero.Life,
      MoveSpeed = hero.MoveSpeed,
      Radius = Content.Heroes.Get(unit.DefId)?.Radius ?? unit.Radius,
      UnitId = unit.Id,
      Phase = snap.Phase,
      Geometry = latestRunView?.Layout?.Geometry,
      Epoch = epoch,
    };
    predictor.OnServer(in s, now, options);
  }

  private void CheckTimeouts()
  {
    if (State == OnlineState.Connecting)
    {
      if (joinStartedAt >= 0 && now - joinStartedAt > options.JoinTimeoutSeconds) Fail("The host did not answer.");
      return;
    }
    double silent = now - lastHeard;
    if (silent > options.HostTimeoutSeconds)
    {
      Fail("The host stopped responding.");
      return;
    }
    bool stalled = silent > options.StallSeconds;
    if (stalled)
    {
      int seconds = (int)silent;
      if (seconds != stallSecondShown)
      {
        stallSecondShown = seconds;
        StatusText = $"Waiting for the host... ({seconds} s)";
      }
    }
    else if (Stalled)
    {
      stallSecondShown = -1;
      StatusText = $"Connected to room {transport.RoomCode}.";
    }
    Stalled = stalled;
  }

  private void Fail(string text)
  {
    if (State == OnlineState.Disconnected) return;
    State = OnlineState.Disconnected;
    Stalled = false;
    StatusText = text;
    pendingCommands.Clear();
    transport.Dispose();
  }

  // ---- Input out ----

  private void RunInputTicks(float dt)
  {
    tickInputCount = 0;
    if (!welcomed)
    {
      inputAccumulator = 0;
      return;
    }
    inputAccumulator += Math.Min(dt, 0.5f);
    int steps = 0;
    while (inputAccumulator >= SimConst.TickSeconds && steps < options.MaxTicksPerUpdate)
    {
      InputTick();
      inputAccumulator -= SimConst.TickSeconds;
      steps++;
    }
    // A long frame: drop the backlog rather than sending a burst of identical inputs.
    if (steps == options.MaxTicksPerUpdate && inputAccumulator > SimConst.TickSeconds) inputAccumulator = SimConst.TickSeconds * 0.5;
  }

  private void InputTick()
  {
    uint seq = ++inputSeq;
    // Predict with exactly what the host will read: the 7-byte quantized input.
    quantize.Reset();
    latestInput.Write(quantize);
    var qr = new ByteReader(quantize.WrittenSpan);
    var q = PlayerInput.Read(ref qr);
    if (tickInputCount == 0) tickInputFirst = seq;
    tickInputs[tickInputCount++] = latestInput;
    predictor.OnInput(seq, in q, options.MaxPredictionTicks);
  }

  private void Flush()
  {
    if (!welcomed) return;
    bool commandsDue = pendingCommands.Count > 0 && now - lastFlushAt >= 1.0 / 60.0;
    if (tickInputCount == 0 && !commandsDue) return;
    outgoing.Reset();
    outgoing.Byte((byte)MsgType.Input);
    outgoing.VarUInt(tickInputCount > 0 ? tickInputFirst : inputSeq + 1);
    outgoing.VarUInt((uint)tickInputCount);
    for (int i = 0; i < tickInputCount; i++) tickInputs[i].Write(outgoing);
    int commands = Math.Min(pendingCommands.Count, Protocol.MaxCommandsPerMessage);
    outgoing.VarUInt((uint)commands);
    for (int i = 0; i < commands; i++)
    {
      outgoing.VarUInt(pendingCommands[i].Tag);
      pendingCommands[i].Command.Write(outgoing);
    }
    pendingCommands.RemoveRange(0, commands);
    tickInputCount = 0;
    lastFlushAt = now;
    Send(outgoing.WrittenSpan);
  }

  private void SendPingIfDue()
  {
    if (!welcomed || now < nextPingAt) return;
    nextPingAt = now + options.PingIntervalSeconds;
    outgoing.Reset();
    outgoing.Byte((byte)MsgType.Ping);
    outgoing.Int((int)NowMs);
    Send(outgoing.WrittenSpan);
  }

  private void Send(ReadOnlySpan<byte> msg)
  {
    if (transport.State != TransportState.Connected) return;
    if (!transport.Send(msg)) return;
    bytesOut.Add(msg.Length + Protocol.RelayHeaderBytes);
    messagesOut.Add(1);
  }

  // ---- What the renderer sees ----

  private void Present(float dt)
  {
    if (timeline.Count == 0) return;
    timeline.Pair(out var a, out int aTick, out int aEpoch, out var b, out int bTick, out int bEpoch, out float alpha);
    // The predicted hero replaces the host's only while the displayed snapshots are of the room it is predicted in.
    bool patch = predictor.Active && predictor.Epoch == aEpoch && predictor.Epoch == bEpoch;
    if (aTick != exposedPrevTick || bTick != exposedCurTick || (exposedPatched && !patch))
    {
      if (aTick == exposedCurTick && aTick != bTick && !(exposedPatched && !patch))
      {
        // The pair moved on by one: the old current is the new previous (a horde is thousands of units to copy).
        (exposedPrev, exposedCur) = (exposedCur, exposedPrev);
        exposedCur.CopyFrom(b);
      }
      else
      {
        exposedPrev.CopyFrom(a);
        exposedCur.CopyFrom(b);
      }
      exposedPrevTick = aTick;
      exposedCurTick = bTick;
      exposedPatched = false;
    }
    InterpolationAlpha = alpha;

    // Run view that goes with the displayed snapshot.
    int version = exposedCur.RunViewVersion;
    int pick = -1;
    for (int i = 0; i < pendingRunViews.Count; i++)
      if (pendingRunViews[i].Version <= version) pick = i;
    if (pick >= 0)
    {
      exposedRunView = pendingRunViews[pick];
      pendingRunViews.RemoveRange(0, pick + 1);
    }

    // Events whose tick is now on screen (the same moment LocalSession hands them out).
    double shown = timeline.RenderTick + 1.0;
    while (pendingEvents.Count > 0 && pendingEvents.Peek().Tick <= shown)
    {
      // Nobody drains them: drop the oldest tenth in one go (not one at a time).
      if (released.Count >= MaxQueuedEvents) released.RemoveRange(0, MaxQueuedEvents / 10);
      released.Add(pendingEvents.Dequeue());
    }

    double partial = welcomed ? inputAccumulator : 0;
    var display = predictor.UpdateDisplay(dt, partial, in latestInput, options, patch ? Interpolated(a, b, alpha, predictor.UnitId) : null);
    if (patch)
    {
      PatchHero(exposedPrev, display);
      PatchHero(exposedCur, display);
      exposedPatched = true;
    }
  }

  /// <summary>Where a unit is drawn between two snapshots (as the renderer does: no sliding across a teleport).</summary>
  private static Vector2? Interpolated(Snapshot a, Snapshot b, float alpha, int unitId)
  {
    int ib = b.IndexOfUnit(unitId);
    if (ib < 0) return null;
    var to = b.Units[ib].Position;
    int ia = a.IndexOfUnit(unitId);
    if (ia < 0 || b.Tick <= a.Tick) return to;
    var from = a.Units[ia].Position;
    float most = MathF.Min(TeleportDistance, UnitJumpPerTick * (b.Tick - a.Tick));
    return Vector2.DistanceSquared(from, to) > most * most ? to : Vector2.Lerp(from, to, alpha);
  }

  /// <summary>Further than this between two snapshots is a teleport, not movement (the renderer's limits).</summary>
  private const float TeleportDistance = 400f, UnitJumpPerTick = 150f;

  /// <summary>Puts the predicted hero into an exposed snapshot (both get the same position, so any alpha draws it there).</summary>
  private void PatchHero(Snapshot snap, Vector2 position)
  {
    int i = snap.IndexOfUnit(predictor.UnitId);
    if (i < 0) return;
    ref var u = ref snap.Units[i];
    u.Position = position;
    if (!predictor.Free) return;
    if (u.Action is UnitAction.Idle or UnitAction.Moving)
      u.Action = latestInput.Move != Vector2.Zero && predictor.Speed > 0f ? UnitAction.Moving : UnitAction.Idle;
    if (u.Action != UnitAction.WindUp)
    {
      var look = latestInput.Aim - position;
      if (look.LengthSquared() > 1f) u.Facing = MathX.Angle(look);
    }
  }

  public void Dispose()
  {
    if (disposed) return;
    disposed = true;
    if (State != OnlineState.Disconnected)
    {
      State = OnlineState.Disconnected;
      StatusText = "You left the game.";
    }
    Stalled = false;
    transport.Dispose();
  }
}
