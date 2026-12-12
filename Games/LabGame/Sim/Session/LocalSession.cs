using System;
using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>
/// An in-process session: runs the <see cref="GameHost"/> itself (offline solo). Extra local
/// players (split controls, bots, tests) join with <see cref="AddLocalPlayer"/>; they share the
/// host and snapshots, and only this session's <see cref="Update"/> advances time.
/// </summary>
public sealed class LocalSession : ISession
{
  /// <summary>Events kept per queue when nobody drains them.</summary>
  public const int MaxQueuedEvents = 50_000;
  public const int MaxTicksPerUpdate = 8;

  private readonly List<LocalSeat> seats = new();
  private Snapshot previous = new();
  private Snapshot current = new();
  private readonly List<SimEvent> events = new(256);
  private double accumulator;

  public GameHost Host { get; }
  public int LocalPlayerId { get; }
  public float InterpolationAlpha { get; private set; }
  public Snapshot PreviousSnapshot => previous;
  public Snapshot CurrentSnapshot => current;
  public RunView RunView => Host.RunView;

  /// <summary>Runs before every tick (drive bots here so they act on the latest snapshot).</summary>
  public event Action<LocalSession>? BeforeTick;

  public LocalSession(ulong seed, string playerName = "Player") : this(new GameHost(seed), playerName) { }

  /// <summary>A session whose run starts straight in a chosen room (see <see cref="DirectStart"/>) once its players are ready.</summary>
  public LocalSession(ulong seed, DirectStart start, string playerName = "Player") : this(new GameHost(seed, start), playerName) { }

  public LocalSession(GameHost host, string playerName = "Player")
  {
    Host = host;
    LocalPlayerId = host.AddPlayer(playerName);
    if (LocalPlayerId < 0) throw new InvalidOperationException("The host has no free seat (or the run has started).");
    host.WriteSnapshot(current);
    previous.CopyFrom(current);
  }

  /// <summary>Adds another locally driven player sharing this host. Its own <c>Update</c> does nothing.</summary>
  public ISession AddLocalPlayer(string name, bool collectEvents = false)
  {
    int id = Host.AddPlayer(name);
    if (id < 0) throw new InvalidOperationException("The host has no free seat (or the run has started).");
    var seat = new LocalSeat(this, id, collectEvents);
    seats.Add(seat);
    return seat;
  }

  public void SetLocalInput(in PlayerInput input) => Host.SetInput(LocalPlayerId, in input);

  public void SendCommand(in PlayerCommand command) => Host.SubmitCommand(LocalPlayerId, in command);

  public void Update(float dt)
  {
    if (!(dt > 0f)) return;
    accumulator += Math.Min(dt, 0.5f);
    int steps = 0;
    while (accumulator >= SimConst.TickSeconds && steps < MaxTicksPerUpdate)
    {
      Step();
      accumulator -= SimConst.TickSeconds;
      steps++;
    }
    if (steps == MaxTicksPerUpdate && accumulator > SimConst.TickSeconds) accumulator = SimConst.TickSeconds * 0.5;
    InterpolationAlpha = (float)Math.Clamp(accumulator / SimConst.TickSeconds, 0.0, 1.0);
  }

  /// <summary>Runs exactly one tick (tests and tools).</summary>
  public void Step()
  {
    BeforeTick?.Invoke(this);
    Host.Tick();
    (previous, current) = (current, previous);
    Host.WriteSnapshot(current);
    var tickEvents = Host.TickEvents;
    Append(events, tickEvents);
    foreach (var seat in seats)
      if (seat.CollectEvents) Append(seat.Events, tickEvents);
  }

  private static void Append(List<SimEvent> queue, IReadOnlyList<SimEvent> tickEvents)
  {
    if (queue.Count + tickEvents.Count > MaxQueuedEvents) queue.RemoveRange(0, Math.Min(queue.Count, tickEvents.Count + queue.Count - MaxQueuedEvents));
    for (int i = 0; i < tickEvents.Count; i++) queue.Add(tickEvents[i]);
  }

  public int DrainEvents(List<SimEvent> into)
  {
    int n = events.Count;
    into.AddRange(events);
    events.Clear();
    return n;
  }

  private sealed class LocalSeat : ISession
  {
    private readonly LocalSession owner;
    public readonly List<SimEvent> Events = new();
    public readonly bool CollectEvents;

    public LocalSeat(LocalSession owner, int playerId, bool collectEvents)
    {
      this.owner = owner;
      LocalPlayerId = playerId;
      CollectEvents = collectEvents;
    }

    public int LocalPlayerId { get; }
    public Snapshot PreviousSnapshot => owner.previous;
    public Snapshot CurrentSnapshot => owner.current;
    public float InterpolationAlpha => owner.InterpolationAlpha;
    public RunView RunView => owner.Host.RunView;
    public void SetLocalInput(in PlayerInput input) => owner.Host.SetInput(LocalPlayerId, in input);
    public void SendCommand(in PlayerCommand command) => owner.Host.SubmitCommand(LocalPlayerId, in command);
    public void Update(float dt) { }

    public int DrainEvents(List<SimEvent> into)
    {
      int n = Events.Count;
      into.AddRange(Events);
      Events.Clear();
      return n;
    }
  }
}
