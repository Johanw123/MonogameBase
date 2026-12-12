using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Buttons a player can hold during a tick.</summary>
[Flags]
public enum InputButtons : byte
{
  None = 0,
  /// <summary>Left mouse: the basic attack (ability slot 0) repeats while held.</summary>
  Attack = 1 << 0,
  Ability1 = 1 << 1,
  Ability2 = 1 << 2,
  Ability3 = 1 << 3,
  Ability4 = 1 << 4,
  Ability5 = 1 << 5,
}

/// <summary>
/// One player's continuous input, sent every tick (latest wins). Everything is in world space,
/// so the simulation never needs to know how the client projects the world onto the screen.
/// Discrete actions (casting abilities 1-5, menus) go through <see cref="PlayerCommand"/>.
/// </summary>
public struct PlayerInput : IEquatable<PlayerInput>
{
  /// <summary>Desired move direction in world space. Longer than 1 is treated as 1.</summary>
  public Vector2 Move;

  /// <summary>The ground point the player aims at, in world units.</summary>
  public Vector2 Aim;

  /// <summary>Buttons held.</summary>
  public InputButtons Buttons;

  public PlayerInput(Vector2 move, Vector2 aim, InputButtons buttons)
  {
    Move = move;
    Aim = aim;
    Buttons = buttons;
  }

  /// <summary>The button for ability slot 0 (attack) to 5.</summary>
  public static InputButtons ButtonFor(int slot) => (uint)slot < SimConst.AbilitySlots ? (InputButtons)(1 << slot) : InputButtons.None;

  public readonly bool IsHeld(int slot) => (Buttons & ButtonFor(slot)) != 0;

  /// <summary>Replaces non-finite numbers and clamps the move vector.</summary>
  public readonly PlayerInput Sanitized()
  {
    var move = MathX.IsFinite(Move) ? MathX.ClampLength(Move, 1f) : Vector2.Zero;
    var aim = MathX.IsFinite(Aim) ? Vector2.Clamp(Aim, new Vector2(-8000f), new Vector2(8000f)) : Vector2.Zero;
    return new PlayerInput(move, aim, Buttons & (InputButtons)0x3F);
  }

  /// <summary>7 bytes: move as two signed bytes, aim as fixed-point position, buttons.</summary>
  public readonly void Write(ByteWriter w)
  {
    var move = MathX.IsFinite(Move) ? MathX.ClampLength(Move, 1f) : Vector2.Zero;
    w.Byte((byte)(sbyte)MathF.Round(move.X * 127f));
    w.Byte((byte)(sbyte)MathF.Round(move.Y * 127f));
    w.Pos(MathX.IsFinite(Aim) ? Aim : Vector2.Zero);
    w.Byte((byte)Buttons);
  }

  public static PlayerInput Read(ref ByteReader r)
  {
    float mx = (sbyte)r.Byte() / 127f;
    float my = (sbyte)r.Byte() / 127f;
    var aim = r.Pos();
    var buttons = (InputButtons)r.Byte();
    return new PlayerInput(new Vector2(mx, my), aim, buttons).Sanitized();
  }

  public readonly bool Equals(PlayerInput other) => Move == other.Move && Aim == other.Aim && Buttons == other.Buttons;
  public override readonly bool Equals(object? obj) => obj is PlayerInput other && Equals(other);
  public override readonly int GetHashCode() => HashCode.Combine(Move, Aim, Buttons);
  public static bool operator ==(PlayerInput a, PlayerInput b) => a.Equals(b);
  public static bool operator !=(PlayerInput a, PlayerInput b) => !a.Equals(b);
}
