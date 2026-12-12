using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>
/// Raw device state for one frame. Real devices fill it (<see cref="Read"/>) or, in
/// automated runs, the input script does, so both take the same path through
/// <see cref="InputSampler"/>.
/// </summary>
public readonly struct DeviceInput
{
  public readonly KeyboardState Keyboard;

  /// <summary>Mouse position in pixels of the frame being drawn.</summary>
  public readonly Vector2 Mouse;
  public readonly bool LeftButton;
  public readonly bool RightButton;
  public readonly bool MiddleButton;
  /// <summary>The mouse wheel's running total (MonoGame units, 120 per notch).</summary>
  public readonly int Wheel;

  public DeviceInput(KeyboardState keyboard, Vector2 mouse, bool leftButton, bool rightButton = false, bool middleButton = false, int wheel = 0)
  {
    Keyboard = keyboard;
    Mouse = mouse;
    LeftButton = leftButton;
    RightButton = rightButton;
    MiddleButton = middleButton;
    Wheel = wheel;
  }

  /// <summary>The real keyboard and mouse. Without focus no key or button counts as held.</summary>
  public static DeviceInput Read(bool focused)
  {
    var mouse = Microsoft.Xna.Framework.Input.Mouse.GetState();
    return new DeviceInput(
      focused ? Microsoft.Xna.Framework.Input.Keyboard.GetState() : default,
      new Vector2(mouse.X, mouse.Y),
      focused && mouse.LeftButton == ButtonState.Pressed,
      focused && mouse.RightButton == ButtonState.Pressed,
      focused && mouse.MiddleButton == ButtonState.Pressed,
      mouse.ScrollWheelValue);
  }
}

/// <summary>The mouse as the immediate-mode UI sees it, in frame pixels.</summary>
public readonly record struct PointerState(Vector2 Position, bool Down, bool Pressed, bool Released);

/// <summary>
/// Turns device state into actions through <see cref="Bindings"/>. Sample it once per frame.
/// </summary>
/// <remarks>
/// Movement is screen relative (up is up on screen) and goes through the camera, so a
/// different projection keeps it right. The aim point is the ground under the mouse. A left
/// press that starts over the UI belongs to the UI until released, so it never attacks.
/// </remarks>
public sealed class InputSampler
{
  private readonly bool[] down = new bool[(int)GameAction.Count];
  private readonly bool[] wasDown = new bool[(int)GameAction.Count];
  private DeviceInput previous;
  private bool leftOwnedByUi;

  public Bindings Bindings { get; set; } = Bindings.Default;

  /// <summary>Ground direction the player wants to move in (unit length or zero).</summary>
  public NVector2 Move { get; private set; }

  /// <summary>Ground point under the mouse.</summary>
  public NVector2 Aim { get; private set; }

  public PointerState Pointer { get; private set; }

  public DeviceInput Device { get; private set; }

  // ---- Text entry (name and room code fields) ----

  private readonly Keys[] keyBuffer = new Keys[24];
  private readonly char[] typed = new char[16];
  private int typedCount;
  private int backspaceFrames;

  /// <summary>Printable characters typed this frame (letters, digits, space, dash, underscore).</summary>
  public ReadOnlySpan<char> Typed => typed.AsSpan(0, typedCount);

  /// <summary>Characters to delete this frame (Backspace, repeating while held).</summary>
  public int Backspaces { get; private set; }

  /// <summary>Ctrl+V or Shift+Insert this frame.</summary>
  public bool PastePressed { get; private set; }

  /// <summary>Enter this frame.</summary>
  public bool EnterPressed { get; private set; }

  private void SampleText(in DeviceInput device)
  {
    typedCount = 0;
    var keys = device.Keyboard;
    var before = previous.Keyboard;
    bool shift = keys.IsKeyDown(Keys.LeftShift) || keys.IsKeyDown(Keys.RightShift);
    bool control = keys.IsKeyDown(Keys.LeftControl) || keys.IsKeyDown(Keys.RightControl);
    PastePressed = (control && keys.IsKeyDown(Keys.V) && !before.IsKeyDown(Keys.V)) || (shift && keys.IsKeyDown(Keys.Insert) && !before.IsKeyDown(Keys.Insert));
    EnterPressed = keys.IsKeyDown(Keys.Enter) && !before.IsKeyDown(Keys.Enter);

    // Backspace: once, then repeating after half a second.
    Backspaces = 0;
    if (keys.IsKeyDown(Keys.Back))
    {
      backspaceFrames++;
      if (backspaceFrames == 1 || (backspaceFrames > 30 && backspaceFrames % 3 == 0)) Backspaces = 1;
    }
    else backspaceFrames = 0;

    if (control) return;
    int count = Math.Min(keys.GetPressedKeyCount(), keyBuffer.Length);
    if (count == 0) return;
    keys.GetPressedKeys(keyBuffer);
    for (int i = 0; i < count && typedCount < typed.Length; i++)
    {
      var key = keyBuffer[i];
      if (before.IsKeyDown(key)) continue;
      char c = key switch
      {
        >= Keys.A and <= Keys.Z => (char)((shift ? 'A' : 'a') + (key - Keys.A)),
        >= Keys.D0 and <= Keys.D9 when !shift => (char)('0' + (key - Keys.D0)),
        >= Keys.NumPad0 and <= Keys.NumPad9 => (char)('0' + (key - Keys.NumPad0)),
        Keys.Space => ' ',
        Keys.OemMinus or Keys.Subtract => shift ? '_' : '-',
        _ => '\0',
      };
      if (c != '\0') typed[typedCount++] = c;
    }
  }

  /// <summary>The attack input is held (a left-button press that started over the UI does not count).</summary>
  public bool AttackHeld => down[(int)GameAction.Attack];

  /// <summary>
  /// The first key or mouse button that went down this frame (for rebinding), or null.
  /// </summary>
  public Binding? FirstNewInput()
  {
    var keys = Device.Keyboard;
    int count = Math.Min(keys.GetPressedKeyCount(), keyBuffer.Length);
    if (count > 0)
    {
      keys.GetPressedKeys(keyBuffer);
      for (int i = 0; i < count; i++)
        if (!lastKeyboard.IsKeyDown(keyBuffer[i])) return new Binding(GameAction.Count, InputSource.Key, keyBuffer[i]);
    }
    if (Device.LeftButton && !lastLeft) return new Binding(GameAction.Count, InputSource.MouseLeft);
    if (Device.RightButton && !lastRight) return new Binding(GameAction.Count, InputSource.MouseRight);
    if (Device.MiddleButton && !lastMiddle) return new Binding(GameAction.Count, InputSource.MouseMiddle);
    return null;
  }

  /// <summary>The right mouse button went down this frame (UI gestures, whatever the bindings).</summary>
  public bool RightPressed => Device.RightButton && !lastRight;

  /// <summary>Mouse wheel notches turned since the last frame (positive away from the player).</summary>
  public float WheelNotches { get; private set; }

  /// <summary>Any key or mouse button is held.</summary>
  public bool AnythingHeld => Device.Keyboard.GetPressedKeyCount() > 0 || Device.LeftButton || Device.RightButton || Device.MiddleButton;

  private KeyboardState lastKeyboard;
  private bool lastLeft, lastRight, lastMiddle;

  public void Sample(in DeviceInput device, Camera camera, bool uiWantsMouse)
  {
    lastKeyboard = previous.Keyboard;
    lastLeft = previous.LeftButton;
    lastRight = previous.RightButton;
    lastMiddle = previous.MiddleButton;
    WheelNotches = (device.Wheel - previous.Wheel) / 120f;
    Device = device;
    bool pressed = device.LeftButton && !previous.LeftButton;
    Pointer = new PointerState(device.Mouse, device.LeftButton, pressed, !device.LeftButton && previous.LeftButton);
    if (pressed) leftOwnedByUi = uiWantsMouse;
    if (!device.LeftButton) leftOwnedByUi = false;

    for (int a = 0; a < down.Length; a++)
    {
      wasDown[a] = down[a];
      down[a] = Bindings.IsDown((GameAction)a, device, leftOwnedByUi);
    }

    var screenDirection = new Vector2(
      (Down(GameAction.MoveRight) ? 1 : 0) - (Down(GameAction.MoveLeft) ? 1 : 0),
      (Down(GameAction.MoveDown) ? 1 : 0) - (Down(GameAction.MoveUp) ? 1 : 0));
    Move = camera.ScreenDirectionToGround(screenDirection);
    Aim = camera.ScreenToWorld(device.Mouse);
    SampleText(device);
    previous = device;
  }

  /// <summary>Recomputes the aim point after the camera moved this frame.</summary>
  public void UpdateAim(Camera camera) => Aim = camera.ScreenToWorld(Device.Mouse);

  public bool Down(GameAction action) => down[(int)action];

  public bool Pressed(GameAction action) => down[(int)action] && !wasDown[(int)action];

  public bool Released(GameAction action) => !down[(int)action] && wasDown[(int)action];

  /// <summary>Forgets held state (after a screen change) so held keys need a fresh press.</summary>
  public void Reset()
  {
    for (int a = 0; a < down.Length; a++) wasDown[a] = down[a] = true;
  }
}
