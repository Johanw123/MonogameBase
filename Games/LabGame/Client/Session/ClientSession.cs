using System;
using System.Collections.Generic;

namespace LabGame.Client;

/// <summary>
/// The client's handle on one game: the <see cref="ISession"/> every screen talks to, plus what
/// the screens need to know about where it runs. <see cref="GameScreen"/> only ever uses this
/// type, so an online session is one more subclass (see README, "Online sessions").
/// </summary>
public abstract class ClientSession : IDisposable
{
  /// <summary>Snapshots, run view, events, input and commands.</summary>
  public abstract ISession Session { get; }

  /// <summary>Short description for menus ("Solo", "Online, room ABCD").</summary>
  public abstract string Label { get; }

  /// <summary>Whether the pause menu stops time (only when nobody else is playing).</summary>
  public virtual bool CanPause => false;

  /// <summary>Whether the lobby may add and remove bot companions.</summary>
  public virtual bool CanManageBots => false;

  /// <summary>Room code to show in the lobby and pause menu, or null.</summary>
  public virtual string? RoomCode => null;

  /// <summary>A line about the connection to show in the HUD (null when all is well).</summary>
  public virtual string? StatusLine => null;

  /// <summary>Set while the game is frozen waiting for the network (a client whose host went quiet); drawn over the game.</summary>
  public virtual string? StallText => null;

  /// <summary>Set when the session can no longer continue (connection lost); the screen offers to leave.</summary>
  public virtual string? EndedReason => null;

  /// <summary>Advances by real time. Not called while paused.</summary>
  public virtual void Update(float dt) => Session.Update(dt);

  /// <summary>A fresh session of the same kind for "restart" (null when not possible).</summary>
  public virtual ClientSession? Restart() => null;

  public virtual void Dispose() { }
}

/// <summary>
/// An offline game: <see cref="LocalSession"/> runs the host in-process. Bot companions are
/// extra local players driven by <see cref="BotController"/>; automated runs can also hand the
/// local hero to a bot.
/// </summary>
public sealed class LocalClientSession : ClientSession, IBotDriven
{
  private readonly List<Seat> bots = new();
  private readonly string playerName;
  private BotController? localBot;
  private ulong botSeed;

  private sealed record Seat(ISession Session, BotController Bot);

  private readonly DirectStart? start;

  /// <param name="start">Start the run straight in a chosen room (--encounter), or null for a normal run.</param>
  public LocalClientSession(ulong seed, string playerName, DirectStart? start = null)
  {
    Seed = seed;
    this.playerName = playerName;
    this.start = start;
    Local = start != null ? new LocalSession(seed, start, playerName) : new LocalSession(seed, playerName);
    botSeed = seed * 7919 + 17;
    Local.BeforeTick += _ => DriveBots();
  }

  public ulong Seed { get; }
  public LocalSession Local { get; }
  public override ISession Session => Local;
  public override string Label => BotCount > 0 ? $"Solo with {BotCount} bot{(BotCount == 1 ? "" : "s")}" : "Solo";
  public override bool CanPause => true;
  public override bool CanManageBots => Local.RunView.Phase == RunPhase.Lobby;

  public int BotCount => bots.Count;

  /// <summary>When true, the local hero's bot does not act (automation holds it still to take a picture).</summary>
  public bool LocalBotSuspended { get; set; }

  /// <summary>Whether a bot drives the local hero.</summary>
  public bool LocalBotActive => localBot != null;

  /// <summary>Adds a bot companion with the given hero (lobby only). False when the party is full.</summary>
  public bool AddBot(int heroId)
  {
    if (Local.RunView.Phase != RunPhase.Lobby || Local.RunView.Players.Count >= SimConst.MaxPlayers) return false;
    ISession seat;
    try
    {
      seat = Local.AddLocalPlayer($"Bot {bots.Count + 1}");
    }
    catch (InvalidOperationException)
    {
      return false;
    }
    bots.Add(new Seat(seat, new BotController(seat, heroId, botSeed++)));
    return true;
  }

  /// <summary>Removes the last bot companion (lobby only).</summary>
  public void RemoveBot()
  {
    if (bots.Count == 0 || Local.RunView.Phase != RunPhase.Lobby) return;
    var seat = bots[^1];
    bots.RemoveAt(bots.Count - 1);
    Local.Host.RemovePlayer(seat.Session.LocalPlayerId);
  }

  /// <summary>Hands the local hero to a bot (automated runs, demo).</summary>
  public void DriveLocalWithBot(int heroId) => localBot = new BotController(Local, heroId, botSeed++);

  /// <summary>Runs ticks directly, without real time (automated runs). Events queue as usual.</summary>
  public void Step(int ticks)
  {
    for (int i = 0; i < ticks; i++) Local.Step();
  }

  public override ClientSession Restart()
  {
    var next = new LocalClientSession(unchecked(Seed * 6364136223846793005UL + 1442695040888963407UL), playerName, start);
    foreach (var seat in bots) next.AddBot(seat.Bot.HeroId);
    if (localBot != null) next.DriveLocalWithBot(localBot.HeroId);
    return next;
  }

  private void DriveBots()
  {
    foreach (var seat in bots) seat.Bot.Update();
    if (localBot != null && !LocalBotSuspended) localBot.Update();
  }
}
