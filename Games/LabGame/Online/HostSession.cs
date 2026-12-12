using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using LabGame.Net;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>A remote player as the host sees it.</summary>
internal sealed class RemotePeer
{
  public int PeerId;
  /// <summary>Player slot once welcomed, else -1.</summary>
  public int PlayerId = -1;
  public string Name = "";
  public bool Welcomed;
  public bool Rejected;
  public double JoinedAt, RejectedAt, LastHeard;
  public float RttMs;
  public readonly InputBuffer Inputs = new();
  public readonly Fragmenter Reassembly = new();
  /// <summary>This client's fodder models (mirror) and section writer.</summary>
  public readonly FodderEncoder Fodder = new();
  /// <summary>The state message being sent to this client.</summary>
  public readonly MessageBuffer Outgoing = new(8192);
  public int OutParts, OutWire, OutFodder;
}

/// <summary>
/// Runs the <see cref="GameHost"/> like <see cref="LocalSession"/> (the local player is player 0)
/// and serves up to three remote players: a hello/welcome handshake maps peers to player slots,
/// remote inputs go through an <see cref="InputBuffer"/> each, and state goes out once per send
/// interval as one message per client: snapshot without the fodder (keyframe or delta, the same
/// for everyone), that client's fodder section (spawns, deaths, looks, and corrections chosen for
/// its hero), the events of the ticks it covers, the run view when its version changed, and per
/// player the last input applied.
/// </summary>
public sealed class HostSession : IOnlineSession
{
  public const int MaxQueuedEvents = 50_000;
  /// <summary>A peer that has not said hello this long after joining is kicked.</summary>
  private const double HelloTimeoutSeconds = 10;

  private readonly OnlineOptions options;
  private readonly IHostTransport transport;
  private readonly List<RemotePeer> peers = new();
  private readonly Fragmenter sender = new();
  private readonly SendBucket bucket;
  private Snapshot previous = new();
  private Snapshot current = new();
  private readonly List<SimEvent> events = new(256);
  private readonly List<PlayerCommand> commandScratch = new();
  private double accumulator;
  private double now;
  private bool disposed;

  // State messages.
  private readonly MessageBuffer control = new(128);
  private readonly ByteWriter snapshotBytes = new(8192);
  private readonly ByteWriter deltaBytes = new(8192);
  private readonly ByteWriter verifyBytes = new(8192);
  private readonly ByteWriter runViewBytes = new(1024);
  private readonly ByteWriter eventBytes = new(4096);
  private readonly ByteWriter fodderBytes = new(8192);
  private readonly FodderTrack fodder = new();
  private WireSnapshot wireCurrent = new();
  private WireSnapshot wireSent = new();
  private bool haveBaseline;
  private bool deltaBroken;
  private bool forceKeyframe = true;
  private double lastKeyframeAt = double.NegativeInfinity;
  private int lastSentRunViewVersion = -1;
  private int eventBlocks;
  private int ticksSinceSend;
  private int sendInterval;
  private float snapshotBytesEma = -1f;
  private float eventBytesPerTickEma;
  private double nextPingAt;

  private RateMeter bytesIn, bytesOut, messagesIn, messagesOut, statesOut;

  /// <param name="start">Go straight into this encounter when the run starts (see <see cref="DirectStart"/>).</param>
  public HostSession(ITransportFactory transportFactory, string playerName, ulong seed, OnlineOptions? options = null, DirectStart? start = null)
  {
    this.options = (options ?? new OnlineOptions()).Validated();
    Game = new GameHost(seed, start);
    LocalPlayerId = Game.AddPlayer(playerName);
    Game.WriteSnapshot(current);
    previous.CopyFrom(current);
    sendInterval = this.options.MinSendIntervalTicks;
    // Three quarters of the relay's host limit (240 messages/s, 512 KB/s, 2 s burst).
    bucket = new SendBucket(180, 384 * 1024, 1.5, Protocol.MaxSingleMessage + Protocol.RelayHeaderBytes + 2);
    transport = transportFactory.CreateRoom();
    StatusText = "Creating a room...";
  }

  /// <summary>The simulation (tools and tests; the client reads snapshots and the run view).</summary>
  public GameHost Game { get; }

  /// <summary>Runs before every tick: drive host-side bots or test hooks here.</summary>
  public event Action<HostSession>? BeforeTick;

  public int LocalPlayerId { get; }
  public OnlineState State { get; private set; }
  public string StatusText { get; private set; }
  public string? RoomCode { get; private set; }
  public bool IsHost => true;
  public bool Stalled => false;
  public float InterpolationAlpha { get; private set; }
  public Snapshot PreviousSnapshot => previous;
  public Snapshot CurrentSnapshot => current;
  public RunView RunView => Game.RunView;

  internal IReadOnlyList<RemotePeer> Peers => peers;
  internal int SendInterval => sendInterval;
  internal bool DeltaBroken => deltaBroken;
  /// <summary>Test hook: (relay frames, wire bytes) of every send.</summary>
  internal Action<int, int>? OnSent;
  /// <summary>Test hook: a remote player's command handed to the game (applied at the start of the coming tick).</summary>
  internal Action<int, PlayerCommand>? OnRemoteCommand;
  /// <summary>Stopwatch ticks spent on replication (fodder tracking, encoding, sending) and the ticks it covers.</summary>
  internal long ReplicationTime, ReplicationAllocated;
  internal int ReplicationTicks;
  internal FodderTrack Fodder => fodder;

  public NetStats Stats
  {
    get
    {
      float rtt = 0f;
      int rttCount = 0;
      float silent = 0f;
      foreach (var p in peers)
      {
        if (!p.Welcomed) continue;
        if (p.RttMs > 0f)
        {
          rtt += p.RttMs;
          rttCount++;
        }
        silent = MathF.Max(silent, (float)(now - p.LastHeard));
      }
      return new NetStats
      {
        PingMs = rttCount > 0 ? rtt / rttCount : 0f,
        SnapshotRate = statesOut.Rate,
        SendIntervalTicks = sendInterval,
        BytesInPerSecond = bytesIn.Rate,
        BytesOutPerSecond = bytesOut.Rate,
        MessagesInPerSecond = messagesIn.Rate,
        MessagesOutPerSecond = messagesOut.Rate,
        SecondsSinceHeard = silent,
        Players = Game.PlayerCount,
      };
    }
  }

  public void SetLocalInput(in PlayerInput input) => Game.SetInput(LocalPlayerId, in input);

  public void SendCommand(in PlayerCommand command) => Game.SubmitCommand(LocalPlayerId, in command);

  public int DrainEvents(List<SimEvent> into)
  {
    int n = events.Count;
    into.AddRange(events);
    events.Clear();
    return n;
  }

  public void Update(float dt)
  {
    if (disposed) return;
    if (float.IsFinite(dt) && dt > 0f) now += dt;
    Pump();
    if (float.IsFinite(dt) && dt > 0f)
    {
      accumulator += Math.Min(dt, 0.5f);
      int steps = 0;
      while (accumulator >= SimConst.TickSeconds && steps < options.MaxTicksPerUpdate)
      {
        Step();
        accumulator -= SimConst.TickSeconds;
        steps++;
      }
      if (steps == options.MaxTicksPerUpdate && accumulator > SimConst.TickSeconds) accumulator = SimConst.TickSeconds * 0.5;
      InterpolationAlpha = (float)Math.Clamp(accumulator / SimConst.TickSeconds, 0.0, 1.0);
    }
    Housekeeping();
    bytesIn.Update(now);
    bytesOut.Update(now);
    messagesIn.Update(now);
    messagesOut.Update(now);
    statesOut.Update(now);
  }

  /// <summary>Runs exactly one tick and sends state if due (tests and tools).</summary>
  public void Step()
  {
    BeforeTick?.Invoke(this);
    foreach (var p in peers)
    {
      if (!p.Welcomed || p.PlayerId < 0) continue;
      commandScratch.Clear();
      var input = p.Inputs.Next(Game.TickNumber, options, commandScratch);
      Game.SetInput(p.PlayerId, in input);
      foreach (var cmd in commandScratch)
      {
        Game.SubmitCommand(p.PlayerId, in cmd);
        OnRemoteCommand?.Invoke(p.PlayerId, cmd);
      }
    }
    Game.Tick();
    (previous, current) = (current, previous);
    Game.WriteSnapshot(current);

    var tickEvents = Game.TickEvents;
    if (events.Count + tickEvents.Count > MaxQueuedEvents)
      events.RemoveRange(0, Math.Min(events.Count, tickEvents.Count + events.Count - MaxQueuedEvents));
    for (int i = 0; i < tickEvents.Count; i++) events.Add(tickEvents[i]);

    bool anyone = AnyWelcomed();
    if (!anyone)
    {
      eventBytes.Reset();
      eventBlocks = 0;
      ticksSinceSend = 0;
      return;
    }
    long started = Stopwatch.GetTimestamp();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    if (tickEvents.Count > 0)
    {
      SimEvent.WriteBlock(eventBytes, Game.TickNumber, tickEvents);
      eventBlocks++;
    }
    // Every tick, not only when sending: the velocity estimates average the steps.
    fodder.Update(current);
    ticksSinceSend++;
    if (transport.State == TransportState.Connected && ticksSinceSend >= sendInterval) TrySendState();
    ReplicationTime += Stopwatch.GetTimestamp() - started;
    ReplicationAllocated += GC.GetAllocatedBytesForCurrentThread() - allocated;
    ReplicationTicks++;
  }

  private bool AnyWelcomed()
  {
    foreach (var p in peers)
      if (p.Welcomed) return true;
    return false;
  }

  // ---- Receiving ----

  private void Pump()
  {
    while (transport.TryReceive(out var e))
    {
      switch (e.Type)
      {
        case TransportEventType.Connected:
          State = OnlineState.Connected;
          RoomCode = transport.RoomCode;
          StatusText = $"Hosting room {RoomCode}.";
          break;
        case TransportEventType.Disconnected:
          LostTransport(e.Reason);
          return;
        case TransportEventType.PeerJoined:
          peers.Add(new RemotePeer { PeerId = e.Peer, JoinedAt = now, LastHeard = now });
          break;
        case TransportEventType.PeerLeft:
          RemovePeer(e.Peer);
          break;
        case TransportEventType.Message:
        {
          bytesIn.Add(e.Payload.Length + Protocol.RelayHeaderBytes);
          messagesIn.Add(1);
          var peer = Find(e.Peer);
          if (peer == null) break;
          peer.LastHeard = now;
          int got = peer.Reassembly.Accept(e.Payload, out var whole);
          if (got < 0) Kick(peer);
          else if (got > 0 && !Handle(peer, whole)) Kick(peer);
          break;
        }
      }
    }
  }

  private RemotePeer? Find(int peerId)
  {
    foreach (var p in peers)
      if (p.PeerId == peerId) return p;
    return null;
  }

  /// <summary>Handles one message; false for a malformed one (the peer is kicked).</summary>
  private bool Handle(RemotePeer peer, ReadOnlySpan<byte> msg)
  {
    var r = new ByteReader(msg.Slice(1));
    switch ((MsgType)msg[0])
    {
      case MsgType.Hello:
      {
        ushort version = r.UShort();
        string name = r.String(4 * Protocol.MaxNameLength);
        if (!r.Ok) return false;
        if (peer.Welcomed || peer.Rejected) return true;
        if (version != Protocol.Version)
          Reject(peer, $"This game runs session protocol {Protocol.Version}, yours is {version}. Update the game.");
        else if (Game.Phase != RunPhase.Lobby)
          Reject(peer, "The run has already started.");
        else
        {
          int id = Game.AddPlayer(name);
          if (id < 0) Reject(peer, "The game is full.");
          else Welcome(peer, id, name);
        }
        return true;
      }
      case MsgType.Input:
      {
        if (!peer.Welcomed) return true;
        uint first = r.VarUInt();
        int count = r.Count(Protocol.MaxInputsPerMessage);
        for (int i = 0; i < count && r.Ok; i++)
        {
          var input = PlayerInput.Read(ref r);
          peer.Inputs.Push(first + (uint)i, in input);
        }
        int commands = r.Count(Protocol.MaxCommandsPerMessage);
        for (int i = 0; i < commands && r.Ok; i++)
        {
          uint tag = r.VarUInt();
          if (!PlayerCommand.TryRead(ref r, out var cmd)) return false;
          peer.Inputs.PushCommand(tag, Game.TickNumber, in cmd);
        }
        return r.Ok;
      }
      case MsgType.NeedKeyframe:
        forceKeyframe = true;
        peer.Fodder.Reset();
        return true;
      case MsgType.Ping:
      {
        uint stamp = (uint)r.Int();
        if (!r.Ok) return false;
        control.Reset();
        control.Byte((byte)MsgType.Pong);
        control.UInt(stamp);
        SendTo(peer, control.WrittenSpan);
        return true;
      }
      case MsgType.Pong:
      {
        uint stamp = (uint)r.Int();
        if (!r.Ok) return false;
        float rtt = (uint)(NowMs - stamp);
        if (rtt < 60_000f) peer.RttMs = peer.RttMs <= 0f ? rtt : peer.RttMs + (rtt - peer.RttMs) * 0.25f;
        return true;
      }
      default:
        return false;
    }
  }

  private uint NowMs => (uint)(long)(now * 1000.0);

  private void Welcome(RemotePeer peer, int playerId, string name)
  {
    peer.PlayerId = playerId;
    peer.Name = name;
    peer.Welcomed = true;
    control.Reset();
    control.Byte((byte)MsgType.Welcome);
    control.UShort(Protocol.Version);
    control.Byte((byte)playerId);
    control.VarUInt((uint)Game.TickNumber);
    SendTo(peer, control.WrittenSpan);
    // The newcomer has no delta baseline.
    forceKeyframe = true;
    SendPing(peer);
  }

  private void Reject(RemotePeer peer, string reason)
  {
    peer.Rejected = true;
    peer.RejectedAt = now;
    control.Reset();
    control.Byte((byte)MsgType.Reject);
    control.String(reason);
    SendTo(peer, control.WrittenSpan);
  }

  private void Kick(RemotePeer peer)
  {
    if (transport.State == TransportState.Connected) transport.Kick(peer.PeerId);
    RemovePeer(peer.PeerId);
  }

  private void RemovePeer(int peerId)
  {
    var peer = Find(peerId);
    if (peer == null) return;
    if (peer.PlayerId >= 0) Game.RemovePlayer(peer.PlayerId);
    peers.Remove(peer);
  }

  private void LostTransport(DisconnectReason reason)
  {
    if (State == OnlineState.Disconnected) return;
    State = OnlineState.Disconnected;
    StatusText = reason == DisconnectReason.Left ? "You closed the room." : "Lost the game server: " + Protocol.ReasonText(reason, RoomCode);
    foreach (var p in peers)
      if (p.PlayerId >= 0) Game.RemovePlayer(p.PlayerId);
    peers.Clear();
  }

  private void Housekeeping()
  {
    for (int i = peers.Count - 1; i >= 0; i--)
    {
      var p = peers[i];
      if ((p.Rejected && now - p.RejectedAt > options.RejectKickSeconds)
          || (!p.Welcomed && !p.Rejected && now - p.JoinedAt > HelloTimeoutSeconds))
        Kick(p);
    }
    if (now >= nextPingAt && transport.State == TransportState.Connected)
    {
      nextPingAt = now + options.PingIntervalSeconds;
      foreach (var p in peers)
        if (p.Welcomed) SendPing(p);
    }
  }

  private void SendPing(RemotePeer peer)
  {
    control.Reset();
    control.Byte((byte)MsgType.Ping);
    control.UInt(NowMs);
    SendTo(peer, control.WrittenSpan);
  }

  private void SendTo(RemotePeer peer, ReadOnlySpan<byte> msg)
  {
    if (transport.State != TransportState.Connected) return;
    int parts = Fragmenter.PartCount(msg.Length);
    int wire = Fragmenter.WireBytes(msg.Length);
    bucket.Take(now, parts, wire);
    for (int i = 0; i < parts; i++) transport.Send(peer.PeerId, sender.Part(msg, i));
    Count(parts, wire);
  }

  private void Count(int parts, int wire)
  {
    bytesOut.Add(wire);
    messagesOut.Add(parts);
    OnSent?.Invoke(parts, wire);
  }

  // ---- Sending state ----

  private void TrySendState()
  {
    int tick = Game.TickNumber;
    // Official bytes of everything but the fodder (the fodder sections carry those).
    int allUnits = current.UnitCount;
    current.UnitCount = FodderModel.TailStart(current);
    snapshotBytes.Reset();
    current.Write(snapshotBytes);
    current.UnitCount = allUnits;

    bool keyframe = forceKeyframe || !haveBaseline || !options.DeltaCompression || deltaBroken
      || now - lastKeyframeAt >= options.KeyframeIntervalSeconds;
    bool parsed = false;
    if (options.DeltaCompression && !deltaBroken)
    {
      parsed = wireCurrent.Parse(snapshotBytes.WrittenSpan);
      if (!parsed)
      {
        // The sim's snapshot layout is not the one the delta codec knows: keyframes only.
        deltaBroken = true;
        keyframe = true;
      }
    }
    if (!keyframe)
    {
      deltaBytes.Reset();
      SnapshotDelta.Encode(wireCurrent, wireSent, deltaBytes);
      if (deltaBytes.Length >= snapshotBytes.Length) keyframe = true;
    }
    if (keyframe && parsed)
    {
      wireCurrent.ClearVelocities();
      verifyBytes.Reset();
      wireCurrent.Write(verifyBytes);
      if (!verifyBytes.WrittenSpan.SequenceEqual(snapshotBytes.WrittenSpan))
      {
        deltaBroken = true;
        parsed = false;
      }
    }

    bool withRunView = keyframe || Game.RunViewVersion != lastSentRunViewVersion;
    if (withRunView)
    {
      runViewBytes.Reset();
      Game.RunView.Write(runViewBytes);
    }
    int ticks = Math.Max(1, ticksSinceSend);
    int fodderRate = Math.Clamp(fodder.Count * options.FodderBytesPerEnemy, options.FodderMinBytesPerSecond, options.FodderMaxBytesPerSecond);
    int fodderBudget = fodderRate * ticks / SimConst.TicksPerSecond;

    // One message per client: everything is shared but the fodder section.
    int totalParts = 0, totalWire = 0, firstWire = -1, firstFodder = 0, eventSection = 0;
    foreach (var p in peers)
    {
      if (!p.Welcomed || p.PlayerId < 0) continue;
      var m = p.Outgoing;
      bool withFodder = p.Fodder.HasWork(fodder);
      var flags = StateFlags.None;
      if (keyframe) flags |= StateFlags.Keyframe;
      if (withRunView) flags |= StateFlags.RunView;
      if (eventBlocks > 0) flags |= StateFlags.Events;
      if (withFodder) flags |= StateFlags.Fodder;
      m.Reset();
      m.Byte((byte)MsgType.State);
      m.Byte((byte)flags);
      m.VarUInt((uint)tick);
      if (!keyframe) m.VarUInt(wireSent.Tick);
      WriteAcks(m);
      if (withRunView) m.Section(runViewBytes.WrittenSpan);
      m.Section(keyframe ? snapshotBytes.WrittenSpan : deltaBytes.WrittenSpan);
      int beforeFodder = m.Length;
      if (withFodder)
      {
        var hero = HeroPosition(p.PlayerId, out bool hasHero);
        fodderBytes.Reset();
        p.Fodder.Encode(fodderBytes, fodder, tick, hero, hasHero, fodderBudget);
        m.Section(fodderBytes.WrittenSpan);
      }
      p.OutFodder = m.Length - beforeFodder;
      int beforeEvents = m.Length;
      if (eventBlocks > 0)
      {
        m.VarUInt((uint)eventBlocks);
        m.Section(eventBytes.WrittenSpan);
      }
      eventSection = m.Length - beforeEvents;
      p.OutParts = Fragmenter.PartCount(m.Length);
      p.OutWire = Fragmenter.WireBytes(m.Length);
      totalParts += p.OutParts;
      totalWire += p.OutWire;
      if (firstWire < 0)
      {
        firstWire = p.OutWire;
        firstFodder = p.OutFodder;
      }
    }
    if (firstWire < 0) return;

    // Over the budget right now: keep collecting events and try again next tick (the fodder
    // sections were not committed, so the mirrors still match the clients).
    if (!bucket.CanTake(now, totalParts, totalWire)) return;
    bucket.Take(now, totalParts, totalWire);
    foreach (var p in peers)
    {
      if (!p.Welcomed || p.PlayerId < 0) continue;
      var msg = p.Outgoing.WrittenSpan;
      for (int i = 0; i < p.OutParts; i++) transport.Send(p.PeerId, sender.Part(msg, i));
      Count(p.OutParts, p.OutWire);
      if (p.OutFodder > 0) p.Fodder.Commit(fodder);
    }
    statesOut.Add(1);

    if (parsed)
    {
      (wireCurrent, wireSent) = (wireSent, wireCurrent);
      haveBaseline = true;
    }
    else haveBaseline = false;
    if (keyframe)
    {
      lastKeyframeAt = now;
      forceKeyframe = false;
    }
    lastSentRunViewVersion = Game.RunViewVersion;
    // The fodder corrections keep to their own budget; the interval follows the rest.
    AdaptInterval(firstWire - firstFodder - eventSection, eventSection, keyframe && parsed);
    eventBytes.Reset();
    eventBlocks = 0;
    ticksSinceSend = 0;
  }

  private void WriteAcks(MessageBuffer m)
  {
    int acks = 0;
    foreach (var p in peers)
      if (p.Welcomed && p.PlayerId >= 0) acks++;
    m.Byte((byte)acks);
    foreach (var p in peers)
    {
      if (!p.Welcomed || p.PlayerId < 0) continue;
      m.Byte((byte)p.PlayerId);
      m.VarUInt(p.Inputs.LastApplied);
      m.Byte((byte)Math.Min(255, p.Inputs.Depth));
    }
  }

  /// <summary>Where a player's hero is in the current snapshot (the centre of its fodder corrections).</summary>
  private Vector2 HeroPosition(int playerId, out bool has)
  {
    has = false;
    if (!current.TryGetHero(playerId, out var hero)) return Vector2.Zero;
    int i = current.IndexOfUnit(hero.UnitId);
    if (i < 0) return Vector2.Zero;
    has = true;
    return current.Units[i].Position;
  }

  /// <summary>
  /// Picks the send interval: state bytes per second are about 30 x snapshot / interval plus
  /// 30 x event bytes per tick (events are sent once whatever the interval), so the smallest
  /// interval that fits the budget follows from the two averages.
  /// </summary>
  private void AdaptInterval(int snapshotWire, int eventWire, bool periodicKeyframe)
  {
    float perTick = eventWire / (float)Math.Max(1, ticksSinceSend);
    eventBytesPerTickEma += (perTick - eventBytesPerTickEma) * 0.2f;
    // Periodic keyframes are rare and would skew the average of deltas.
    if (!periodicKeyframe || snapshotBytesEma < 0f)
      snapshotBytesEma = snapshotBytesEma < 0f ? snapshotWire : snapshotBytesEma + (snapshotWire - snapshotBytesEma) * 0.2f;
    float budget = options.SendBudgetBytesPerSecond;
    float room = budget - eventBytesPerTickEma * SimConst.TicksPerSecond;
    int wanted = room <= 0f ? options.MaxSendIntervalTicks
      : (int)MathF.Ceiling(snapshotBytesEma * SimConst.TicksPerSecond / room);
    wanted = Math.Clamp(wanted, options.MinSendIntervalTicks, options.MaxSendIntervalTicks);
    if (wanted < sendInterval)
    {
      // Speed up only with 15 % to spare, so the rate does not flap at the edge.
      float atWanted = snapshotBytesEma * SimConst.TicksPerSecond / wanted + eventBytesPerTickEma * SimConst.TicksPerSecond;
      if (atWanted > budget * 0.85f) wanted = sendInterval;
    }
    sendInterval = wanted;
  }

  public void Dispose()
  {
    if (disposed) return;
    disposed = true;
    transport.Dispose();
    if (State != OnlineState.Disconnected)
    {
      State = OnlineState.Disconnected;
      StatusText = "You closed the room.";
    }
  }
}
