using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Sim;

namespace LabGame.Online;

/// <summary>
/// One remote player's inputs on the host. The client sends one input per tick, numbered; the
/// host applies exactly one per tick, so the hero moves on the host exactly as the client
/// predicted it. Arrival jitter is absorbed by the buffer: when it runs dry the hero waits a tick
/// (and the buffer ends up one deeper), when it stays deeper than needed for a while one input is
/// skipped, preferably one that does not move. Commands carry the number of the input they were
/// issued before and are applied in the same tick, so a cast starts where the player saw the hero.
/// </summary>
internal sealed class InputBuffer
{
  private const int Capacity = 128;
  /// <summary>A command whose input never arrives (the client stopped sending) still goes through after this many ticks.</summary>
  private const int CommandMaxWaitTicks = 30;
  /// <summary>Without inputs for this long the client was stalled (not just slow): its backlog is dropped.</summary>
  private const int StalledClientTicks = 10;
  /// <summary>Ticks of input (after a stall) during which a backlog still counts as the stall's.</summary>
  private int stallRecovery;
  /// <summary>Wait this long for a zero-move input to skip before skipping a moving one.</summary>
  private const int TrimPatienceTicks = 60;

  private readonly uint[] seqs = new uint[Capacity];
  private readonly PlayerInput[] inputs = new PlayerInput[Capacity];
  private int head, count;
  private readonly List<(uint Tag, int ArrivalTick, PlayerCommand Command)> commands = new();
  private int minDepth = int.MaxValue;
  private int windowTicks;
  private int trimWaiting = -1;
  private PlayerInput current;

  public uint LastReceived { get; private set; }
  public uint LastApplied { get; private set; }
  public int Depth => count;
  public int StarvedTicks { get; private set; }

  // Counters for stats and tests.
  public int Starves { get; private set; }
  public int Skipped { get; private set; }
  /// <summary>Of <see cref="Skipped"/>, dropped because the buffer overflowed (a burst after a stall).</summary>
  public int Dropped { get; private set; }
  public int Received { get; private set; }

  public void Push(uint seq, in PlayerInput input)
  {
    if (seq <= LastReceived) return;
    LastReceived = seq;
    Received++;
    if (count == Capacity)
    {
      head = (head + 1) % Capacity;
      count--;
      Skipped++;
    }
    int at = (head + count) % Capacity;
    seqs[at] = seq;
    inputs[at] = input;
    count++;
  }

  public void PushCommand(uint tag, int tick, in PlayerCommand command)
  {
    if (commands.Count >= 256) return;
    commands.Add((tag, tick, command));
  }

  private void PopInto()
  {
    LastApplied = seqs[head];
    current = inputs[head];
    head = (head + 1) % Capacity;
    count--;
  }

  /// <summary>
  /// Picks the input for the coming tick and appends the commands that go with it. Returns the
  /// input to apply.
  /// </summary>
  public PlayerInput Next(int tick, OnlineOptions options, List<PlayerCommand> commandsOut)
  {
    minDepth = Math.Min(minDepth, count);
    if (++windowTicks >= options.InputTrimWindowTicks)
    {
      if (minDepth >= 2 && trimWaiting < 0) trimWaiting = 0;
      minDepth = int.MaxValue;
      windowTicks = 0;
    }

    if (StarvedTicks >= StalledClientTicks) stallRecovery = StalledClientTicks;
    else if (stallRecovery > 0 && count > 0) stallRecovery--;
    if (count > options.MaxInputBuffer || (stallRecovery > 0 && count > 2))
    {
      // A stalled client came back with a backlog: keep the newest two. (Short hitches of a
      // client drawing slowly do not count: every dropped input that moved the hero is a
      // misprediction on that client.)
      while (count > 2)
      {
        PopInto();
        Skipped++;
        Dropped++;
      }
      trimWaiting = -1;
      stallRecovery = 0;
    }
    else if (trimWaiting >= 0 && count >= 2)
    {
      // Skip an input that does not move the hero if one comes along, so nothing is mispredicted.
      if (inputs[head].Move == Vector2.Zero || ++trimWaiting > TrimPatienceTicks)
      {
        PopInto();
        Skipped++;
        trimWaiting = -1;
      }
    }

    if (count > 0)
    {
      PopInto();
      StarvedTicks = 0;
    }
    else
    {
      // Nothing to apply: the hero stands still this tick rather than repeating the last move.
      // Every input still moves the hero exactly once, only a tick later, so the client's
      // prediction stays right; the buffer is one input deeper from now on.
      StarvedTicks++;
      Starves++;
      var buttons = StarvedTicks > options.InputStarveStopTicks ? InputButtons.None : current.Buttons;
      current = new PlayerInput(Vector2.Zero, current.Aim, buttons);
    }

    int release = 0;
    while (release < commands.Count && (commands[release].Tag <= LastApplied || tick - commands[release].ArrivalTick > CommandMaxWaitTicks))
    {
      commandsOut.Add(commands[release].Command);
      release++;
    }
    if (release > 0) commands.RemoveRange(0, release);
    return current;
  }
}
