using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>
/// What a game client talks to. The renderer and UI never care whether the session is local
/// (<see cref="LocalSession"/>) or networked: send input and commands, call <see cref="Update"/>
/// every frame, draw between <see cref="PreviousSnapshot"/> and <see cref="CurrentSnapshot"/>
/// at <see cref="InterpolationAlpha"/>, read <see cref="RunView"/> for menus and drain events
/// for effects.
/// </summary>
public interface ISession
{
  /// <summary>The player this session acts for.</summary>
  int LocalPlayerId { get; }

  /// <summary>Continuous input; the latest value is used for every following tick.</summary>
  void SetLocalInput(in PlayerInput input);

  /// <summary>A discrete action, delivered reliably and in order. Invalid ones are ignored by the host.</summary>
  void SendCommand(in PlayerCommand command);

  /// <summary>Advances by real time (seconds). Runs fixed 30 Hz ticks internally.</summary>
  void Update(float dt);

  Snapshot PreviousSnapshot { get; }
  Snapshot CurrentSnapshot { get; }

  /// <summary>0..1 position between the previous and current snapshot for this frame.</summary>
  float InterpolationAlpha { get; }

  /// <summary>The latest run view (replaced, never mutated, when its version changes).</summary>
  RunView RunView { get; }

  /// <summary>Appends every event received since the last call to <paramref name="into"/>; returns how many.</summary>
  int DrainEvents(List<SimEvent> into);
}
