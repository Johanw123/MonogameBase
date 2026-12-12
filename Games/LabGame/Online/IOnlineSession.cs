using System;
using LabGame.Net;
using LabGame.Sim;

namespace LabGame.Online;

public enum OnlineState : byte
{
  /// <summary>Opening the room (host) or joining it and waiting for the host's welcome and first state (client).</summary>
  Connecting,
  /// <summary>Playing. A client may still be <see cref="IOnlineSession.Stalled"/>.</summary>
  Connected,
  /// <summary>Over for good; <see cref="IOnlineSession.StatusText"/> says why. Dispose and make a new session to retry.</summary>
  Disconnected,
}

/// <summary>Network figures for an overlay or a log line. Rates are averaged over about a second.</summary>
public struct NetStats
{
  /// <summary>Round trip in milliseconds (client: to the host; host: mean over its clients), 0 before the first answer.</summary>
  public float PingMs;
  /// <summary>State messages per second (client: received, host: sent).</summary>
  public float SnapshotRate;
  /// <summary>Host: ticks between state messages right now (1 = every tick).</summary>
  public int SendIntervalTicks;
  public float BytesInPerSecond;
  public float BytesOutPerSecond;
  public float MessagesInPerSecond;
  public float MessagesOutPerSecond;
  /// <summary>Client: how far behind the newest state the world is drawn, in milliseconds.</summary>
  public float InterpolationDelayMs;
  /// <summary>Client: distance (world units) between the predicted and the authoritative local hero, mean and max over the last second of free movement.</summary>
  public float PredictionErrorMean;
  public float PredictionErrorMax;
  /// <summary>Client: hard snaps of the local hero (teleports, room changes, large corrections) since the start.</summary>
  public int PredictionSnaps;
  /// <summary>Client: own inputs the host has buffered but not applied yet (input delay in ticks).</summary>
  public int HostInputBuffer;
  /// <summary>Seconds since anything arrived from the host (client) or from the quietest client (host).</summary>
  public float SecondsSinceHeard;
  /// <summary>Players in the game, the host included.</summary>
  public int Players;
}

/// <summary>
/// An <see cref="ISession"/> played over the network: the host runs the simulation, clients
/// interpolate its states and predict their own hero. Call <see cref="ISession.Update"/> every
/// frame; it also pumps the network. Single-threaded; nothing here blocks.
/// </summary>
public interface IOnlineSession : ISession, IDisposable
{
  OnlineState State { get; }

  /// <summary>Human-readable status: connecting, waiting, stalled, or why it ended.</summary>
  string StatusText { get; }

  /// <summary>Five letters once the room exists (shown on the host's screen, typed in by joiners).</summary>
  string? RoomCode { get; }

  bool IsHost { get; }

  /// <summary>
  /// Client: connected, but nothing has arrived from the host for <see cref="OnlineOptions.StallSeconds"/>;
  /// the picture is frozen and <see cref="StatusText"/> says so. Clears by itself when the host is heard
  /// again; after <see cref="OnlineOptions.HostTimeoutSeconds"/> the session disconnects. Always false on the host.
  /// </summary>
  bool Stalled { get; }

  NetStats Stats { get; }
}

/// <summary>Tunables. The defaults suit play over the public relay; tests shorten some timeouts.</summary>
public sealed class OnlineOptions
{
  // ---- Host: sending state ----

  /// <summary>Fewest ticks between state messages (1 = 30 per second).</summary>
  public int MinSendIntervalTicks { get; set; } = 1;

  /// <summary>Most ticks between state messages when the budget is tight.</summary>
  public int MaxSendIntervalTicks { get; set; } = 4;

  /// <summary>
  /// Upload the host aims to stay under (state messages cross the host's uplink once, the relay
  /// fans them out). The relay closes a host above 512 KB/s; this leaves room for bursts.
  /// </summary>
  public int SendBudgetBytesPerSecond { get; set; } = 160 * 1024;

  /// <summary>Delta-code snapshots against the previous state message (off: every state is a keyframe).</summary>
  public bool DeltaCompression { get; set; } = true;

  /// <summary>A full snapshot at least this often, even when deltas would do.</summary>
  public float KeyframeIntervalSeconds { get; set; } = 5f;

  // ---- Host: remote inputs ----

  /// <summary>
  /// A client's inputs buffered beyond this are dropped (oldest first) so a stalled client catches
  /// up at once. Every dropped input that moved the hero is a misprediction on the client, so
  /// this leaves room for the bursts of a client drawing at 15-30 frames a second with hitches.
  /// </summary>
  public int MaxInputBuffer { get; set; } = 12;

  /// <summary>Ticks without a new input after which the host stops the client's hero (keeps its aim, releases buttons).</summary>
  public int InputStarveStopTicks { get; set; } = 6;

  /// <summary>When a client's input buffer never ran below 2 for this many ticks, one input is skipped to cut input delay.</summary>
  public int InputTrimWindowTicks { get; set; } = 90;

  /// <summary>Seconds a refused client gets to read the reason and leave before the host kicks it.</summary>
  public float RejectKickSeconds { get; set; } = 3f;

  // ---- Client ----

  /// <summary>Extra interpolation delay on top of the send interval and measured jitter, in ticks.</summary>
  public float InterpolationMarginTicks { get; set; } = 0.75f;

  public float MinInterpolationDelaySeconds { get; set; } = 0.035f;
  public float MaxInterpolationDelaySeconds { get; set; } = 0.5f;

  /// <summary>Time constant of the smoothing that hides small prediction corrections.</summary>
  public float CorrectionSmoothingSeconds { get; set; } = 0.06f;

  /// <summary>Corrections larger than this (world units) snap instead of gliding.</summary>
  public float SnapDistance { get; set; } = 160f;

  /// <summary>Inputs predicted ahead of the host at most (beyond this the local hero waits for the host).</summary>
  public int MaxPredictionTicks { get; set; } = 60;

  /// <summary>Nothing from the host this long: <see cref="IOnlineSession.Stalled"/>.</summary>
  public float StallSeconds { get; set; } = 1.5f;

  /// <summary>Nothing from the host this long: disconnect.</summary>
  public float HostTimeoutSeconds { get; set; } = 15f;

  /// <summary>Time to get the host's welcome and first state after the transport connected.</summary>
  public float JoinTimeoutSeconds { get; set; } = 10f;

  // ---- Both ----

  public float PingIntervalSeconds { get; set; } = 1f;

  /// <summary>Most simulation (host) or input (client) ticks run in one <c>Update</c>; time beyond is dropped instead of spiralling.</summary>
  public int MaxTicksPerUpdate { get; set; } = 6;

  /// <summary>
  /// Horde position corrections, per client: this many bytes per second for each fodder alive,
  /// within <see cref="FodderMinBytesPerSecond"/> and <see cref="FodderMaxBytesPerSecond"/>.
  /// Spawns, deaths and look changes come on top (they are always sent in full).
  /// </summary>
  public int FodderBytesPerEnemy { get; set; } = 10;
  public int FodderMinBytesPerSecond { get; set; } = 4 * 1024;
  public int FodderMaxBytesPerSecond { get; set; } = 36 * 1024;
  /// <summary>Client: share of a fodder correction's jump still shown a tick later (eases the crowd's corrections out).</summary>
  public float FodderSmoothing { get; set; } = 0.5f;
  /// <summary>Client: most a fodder correction moves a body on screen per second, on top of its own movement (larger ones ease in over several ticks).</summary>
  public float FodderEaseSpeed { get; set; } = 360f;
  /// <summary>Client: fodder corrections longer than this are teleports, shown at once.</summary>
  public float FodderSnapDistance { get; set; } = 400f;

  internal OnlineOptions Validated()
  {
    MinSendIntervalTicks = Math.Clamp(MinSendIntervalTicks, 1, 15);
    MaxSendIntervalTicks = Math.Clamp(MaxSendIntervalTicks, MinSendIntervalTicks, 30);
    SendBudgetBytesPerSecond = Math.Clamp(SendBudgetBytesPerSecond, 8 * 1024, 400 * 1024);
    MaxInputBuffer = Math.Clamp(MaxInputBuffer, 2, 60);
    MaxTicksPerUpdate = Math.Clamp(MaxTicksPerUpdate, 1, 30);
    MaxPredictionTicks = Math.Clamp(MaxPredictionTicks, 1, 240);
    FodderBytesPerEnemy = Math.Clamp(FodderBytesPerEnemy, 0, 1024);
    FodderMinBytesPerSecond = Math.Clamp(FodderMinBytesPerSecond, 0, 256 * 1024);
    FodderMaxBytesPerSecond = Math.Clamp(FodderMaxBytesPerSecond, FodderMinBytesPerSecond, 256 * 1024);
    FodderSmoothing = Math.Clamp(FodderSmoothing, 0f, 0.95f);
    FodderSnapDistance = Math.Clamp(FodderSnapDistance, 0f, 10_000f);
    FodderEaseSpeed = Math.Clamp(FodderEaseSpeed, 15f, 100_000f);
    return this;
  }
}

/// <summary>Entry points. Build the transport factory from a relay URL with <c>new RelayTransport(RelayTransport.ParseUrl(url))</c>.</summary>
public static class OnlineSessions
{
  /// <summary>Creates a room and hosts the game in it; the local player is player 0. <see cref="IOnlineSession.RoomCode"/> appears once connected.</summary>
  public static IOnlineSession Host(ITransportFactory transport, string playerName, ulong seed, OnlineOptions? options = null) =>
    new HostSession(transport, playerName, seed, options);

  /// <summary>
  /// Like <see cref="Host(ITransportFactory, string, ulong, OnlineOptions?)"/>, but the run goes straight
  /// into the given encounter once everyone is ready (tests, tools, horde playtests).
  /// </summary>
  public static IOnlineSession Host(ITransportFactory transport, string playerName, ulong seed, DirectStart start, OnlineOptions? options = null) =>
    new HostSession(transport, playerName, seed, options, start);

  /// <summary>Joins a room by its code. The session is safe to read while connecting (empty snapshot, lobby run view, <see cref="ISession.LocalPlayerId"/> -1).</summary>
  public static IOnlineSession Join(ITransportFactory transport, string roomCode, string playerName, OnlineOptions? options = null) =>
    new ClientSession(transport, roomCode, playerName, options);
}
