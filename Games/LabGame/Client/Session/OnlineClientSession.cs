using System;
using LabGame.Online;

namespace LabGame.Client;

/// <summary>Sessions whose local hero a bot can play (automation and watch mode).</summary>
public interface IBotDriven
{
  /// <summary>Whether a bot drives the local hero.</summary>
  bool LocalBotActive { get; }

  /// <summary>When true, the local hero's bot does not act (automation holds it still to take a picture).</summary>
  bool LocalBotSuspended { get; set; }

  void DriveLocalWithBot(int heroId);
}

/// <summary>
/// A game over the relay: an <see cref="IOnlineSession"/> (hosting, or joined by room code)
/// behind the same <see cref="ClientSession"/> face as a solo game. Nothing pauses, there is no
/// restart, and leaving disposes the session (the host's room closes with it).
/// </summary>
public sealed class OnlineClientSession : ClientSession, IBotDriven
{
  /// <summary>How long a host sees the reason after losing the relay (it keeps playing alone).</summary>
  private const float HostNoticeSeconds = 10f;

  private BotController? localBot;
  private ulong botSeed;
  private float hostNotice;
  private OnlineState lastState;

  private OnlineClientSession(IOnlineSession online, string relayUrl, string relaySource, ulong seed)
  {
    Online = online;
    RelayUrl = relayUrl;
    RelaySource = relaySource;
    botSeed = seed * 31 + 7;
    lastState = online.State;
  }

  /// <summary>
  /// Opens a room on the relay and hosts the game in it; with <paramref name="start"/> the run goes
  /// straight into that encounter once everyone is ready (horde playtests, --host --encounter).
  /// </summary>
  public static OnlineClientSession? Host(string relayUrl, string relaySource, string playerName, ulong seed, DirectStart? start, out string? error)
  {
    var transport = RelayConfig.CreateTransport(relayUrl, out error);
    if (transport == null) return null;
    var online = start != null ? OnlineSessions.Host(transport, playerName, seed, start) : OnlineSessions.Host(transport, playerName, seed);
    return new OnlineClientSession(online, relayUrl, relaySource, seed);
  }

  /// <summary>Joins the room with this code (already normalized).</summary>
  public static OnlineClientSession? Join(string relayUrl, string relaySource, string code, string playerName, out string? error)
  {
    var transport = RelayConfig.CreateTransport(relayUrl, out error);
    if (transport == null) return null;
    return new OnlineClientSession(OnlineSessions.Join(transport, code, playerName), relayUrl, relaySource, (ulong)code.GetHashCode());
  }

  public IOnlineSession Online { get; }
  public string RelayUrl { get; }
  public string RelaySource { get; }
  public bool IsHost => Online.IsHost;
  public OnlineState State => Online.State;
  public string StatusText => Online.StatusText;

  /// <summary>
  /// Automation: the local bot stays in the lobby (does not pick or ready up) until this many
  /// players are in the room, so a host does not start the run alone.
  /// </summary>
  public int BotWaitsForPlayers { get; set; } = 1;

  public override ISession Session => Online;

  public override string Label
  {
    get
    {
      string? code = Online.RoomCode;
      if (Online.IsHost) return code != null ? "Hosting online" : "Opening a room";
      return code != null ? "Online" : "Joining";
    }
  }

  public override string? RoomCode => Online.RoomCode;

  /// <summary>Client: the host has gone quiet (shown over the game). Host: why the relay link ended, for a while.</summary>
  public override string? StatusLine
  {
    get
    {
      if (Online.Stalled) return Online.StatusText;
      if (Online.IsHost && hostNotice > 0f) return Online.StatusText;
      return null;
    }
  }

  /// <summary>A client stalls when the host goes quiet; the screen draws this over the game.</summary>
  public override string? StallText => Online.Stalled ? Online.StatusText : null;

  /// <summary>Only a client's game ends with the connection; a host keeps playing locally.</summary>
  public override string? EndedReason => !Online.IsHost && Online.State == OnlineState.Disconnected ? Online.StatusText : null;

  public bool LocalBotActive => localBot != null;
  public bool LocalBotSuspended { get; set; }

  public void DriveLocalWithBot(int heroId)
  {
    seat = new BotSeat(Online);
    localBot = new BotController(seat, heroId, botSeed++);
  }

  private BotSeat? seat;

  /// <summary>
  /// The bot's view of the session. A local session runs its bots right before every tick; here
  /// the bot runs once a frame and acts once per new tick, so its last input is re-applied every
  /// frame, after the screen's own (or the screen's idle input would win on frames between ticks).
  /// </summary>
  private sealed class BotSeat(ISession inner) : ISession
  {
    public PlayerInput Input;
    public bool HasInput;
    public int LocalPlayerId => inner.LocalPlayerId;
    public Snapshot PreviousSnapshot => inner.PreviousSnapshot;
    public Snapshot CurrentSnapshot => inner.CurrentSnapshot;
    public float InterpolationAlpha => inner.InterpolationAlpha;
    public RunView RunView => inner.RunView;

    public void SetLocalInput(in PlayerInput input)
    {
      Input = input;
      HasInput = true;
      inner.SetLocalInput(in input);
    }

    public void SendCommand(in PlayerCommand command) => inner.SendCommand(in command);
    public void Update(float dt) => inner.Update(dt);
    public int DrainEvents(System.Collections.Generic.List<SimEvent> into) => 0;
  }

  /// <summary>Automated runs: print the room's state this often (seconds; 0 = never).</summary>
  public float TraceSeconds { get; set; }
  private float traceTimer;

  public override void Update(float dt)
  {
    DriveBot();
    Online.Update(dt);
    if (TraceSeconds > 0f && (traceTimer -= dt) <= 0f)
    {
      traceTimer = TraceSeconds;
      Trace();
    }
    var state = Online.State;
    if (state != lastState)
    {
      if (Online.IsHost && state == OnlineState.Disconnected && lastState == OnlineState.Connected)
      {
        hostNotice = HostNoticeSeconds;
        Console.WriteLine("[online] " + Online.StatusText);
      }
      lastState = state;
    }
    if (hostNotice > 0f) hostNotice = MathF.Max(0f, hostNotice - dt);
  }

  private void Trace()
  {
    var view = Online.RunView;
    var snap = Online.CurrentSnapshot;
    var line = new System.Text.StringBuilder();
    line.Append($"[online] {Online.State} {view.Phase} room {view.RoomNumber} tick {snap.Tick} me {Online.LocalPlayerId} bot {(localBot == null ? "none" : LocalBotSuspended ? "held" : "on")}:");
    foreach (var p in view.Players) line.Append($" p{p.PlayerId} {p.Name} hero {p.Build.HeroId} {(p.Ready ? "ready" : "not ready")};");
    var stats = Online.Stats;
    line.Append($" ping {stats.PingMs:0} ms, {stats.SnapshotRate:0} states/s");
    if (!IsHost)
      line.Append(System.FormattableString.Invariant(
        $", delay {stats.InterpolationDelayMs:0} ms, prediction error {stats.PredictionErrorMean:0.0}/{stats.PredictionErrorMax:0.0} units (mean/max), {stats.PredictionSnaps} snaps"));
    Console.WriteLine(line.ToString());
  }

  private void DriveBot()
  {
    if (localBot == null || LocalBotSuspended || Online.State != OnlineState.Connected || Online.LocalPlayerId < 0) return;
    var view = Online.RunView;
    if (view.Phase == RunPhase.Lobby && view.Players.Count < BotWaitsForPlayers) return;
    localBot.Update();
    if (seat!.HasInput) Online.SetLocalInput(in seat.Input);
  }

  public override void Dispose() => Online.Dispose();
}
