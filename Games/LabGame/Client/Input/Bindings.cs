using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework.Input;

namespace LabGame.Client;

/// <summary>Everything the player can press. Each has one <see cref="Binding"/>.</summary>
public enum GameAction
{
  MoveUp,
  MoveDown,
  MoveLeft,
  MoveRight,
  /// <summary>Basic attack while held.</summary>
  Attack,
  Ability1,
  Ability2,
  Ability3,
  Ability4,
  Ability5,
  /// <summary>Drops an ability being aimed without casting it.</summary>
  CancelCast,
  BuildScreen,
  Rewards,
  Shop,
  /// <summary>Pause menu; also closes the open panel. Esc always does this too.</summary>
  Pause,
  Count,
}

public enum InputSource : byte
{
  Key,
  MouseLeft,
  MouseRight,
  MouseMiddle,
}

public readonly record struct Binding(GameAction Action, InputSource Source, Keys Key = Keys.None)
{
  /// <param name="leftOwnedByUi">The left button went down over the UI: it does not count for the game.</param>
  public bool IsDown(in DeviceInput device, bool leftOwnedByUi = false) => Source switch
  {
    InputSource.Key => device.Keyboard.IsKeyDown(Key),
    InputSource.MouseLeft => device.LeftButton && !leftOwnedByUi,
    InputSource.MouseRight => device.RightButton,
    InputSource.MouseMiddle => device.MiddleButton,
    _ => false,
  };

  /// <summary>Same key or button, whatever the action.</summary>
  public bool SameInput(in Binding other) => Source == other.Source && (Source != InputSource.Key || Key == other.Key);

  public string Label => Source switch
  {
    InputSource.MouseLeft => "LMB",
    InputSource.MouseRight => "RMB",
    InputSource.MouseMiddle => "MMB",
    _ => KeyLabel(Key),
  };

  public static string KeyLabel(Keys key) => key switch
  {
    >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
    >= Keys.NumPad0 and <= Keys.NumPad9 => "Num" + (char)('0' + (key - Keys.NumPad0)),
    Keys.Escape => "Esc",
    Keys.LeftShift or Keys.RightShift => "Shift",
    Keys.LeftControl or Keys.RightControl => "Ctrl",
    Keys.LeftAlt or Keys.RightAlt => "Alt",
    Keys.OemTilde => "`",
    Keys.OemMinus => "-",
    Keys.OemPlus => "=",
    Keys.OemComma => ",",
    Keys.OemPeriod => ".",
    Keys.OemQuestion => "/",
    Keys.OemSemicolon => ";",
    Keys.OemQuotes => "'",
    Keys.OemOpenBrackets => "[",
    Keys.OemCloseBrackets => "]",
    Keys.OemPipe or Keys.OemBackslash => "\\",
    Keys.Back => "Backspace",
    Keys.Enter => "Enter",
    Keys.CapsLock => "Caps",
    Keys.PageUp => "PgUp",
    Keys.PageDown => "PgDn",
    _ => key.ToString(),
  };

  /// <summary>"Key:D1", "MouseLeft" (settings file form).</summary>
  public string Serialize() => Source == InputSource.Key ? "Key:" + Key : Source.ToString();

  public static bool TryParse(GameAction action, string text, out Binding binding)
  {
    binding = default;
    if (text.StartsWith("Key:", StringComparison.Ordinal))
    {
      if (!Enum.TryParse<Keys>(text[4..], out var key) || key == Keys.None || !Enum.IsDefined(key)) return false;
      binding = new Binding(action, InputSource.Key, key);
      return true;
    }
    if (!Enum.TryParse<InputSource>(text, out var source) || source == InputSource.Key || !Enum.IsDefined(source)) return false;
    binding = new Binding(action, source);
    return true;
  }
}

/// <summary>
/// The control scheme: one binding per action, editable in Settings and saved with them.
/// Instances are immutable; a change makes a new one. Nothing else in the client names keys.
/// Esc is reserved: it always opens the menu or closes the open screen, whatever Pause is bound to.
/// </summary>
public sealed class Bindings
{
  /// <summary>The key that always means "back / menu" and cannot be given to another action.</summary>
  public const Keys Reserved = Keys.Escape;

  private readonly Binding[] table = new Binding[(int)GameAction.Count];
  private readonly string[] labels = new string[(int)GameAction.Count];
  private readonly Dictionary<(string, GameAction), string> brackets = new();

  public Bindings(IEnumerable<Binding> bindings)
  {
    foreach (var b in bindings)
      if ((uint)b.Action < (uint)table.Length) table[(int)b.Action] = b;
    for (int a = 0; a < table.Length; a++)
    {
      // Anything missing (an older settings file) keeps its default.
      if (table[a].Source == InputSource.Key && table[a].Key == Keys.None && DefaultTable != null) table[a] = DefaultTable[a];
      labels[a] = table[a].Label;
    }
  }

  private static readonly Binding[]? DefaultTable;

  static Bindings()
  {
    var defaults = new Binding[]
    {
      new(GameAction.MoveUp, InputSource.Key, Keys.W),
      new(GameAction.MoveDown, InputSource.Key, Keys.S),
      new(GameAction.MoveLeft, InputSource.Key, Keys.A),
      new(GameAction.MoveRight, InputSource.Key, Keys.D),
      new(GameAction.Attack, InputSource.MouseLeft),
      new(GameAction.Ability1, InputSource.Key, Keys.D1),
      new(GameAction.Ability2, InputSource.Key, Keys.D2),
      new(GameAction.Ability3, InputSource.Key, Keys.D3),
      new(GameAction.Ability4, InputSource.Key, Keys.D4),
      new(GameAction.Ability5, InputSource.Key, Keys.D5),
      new(GameAction.CancelCast, InputSource.MouseRight),
      new(GameAction.BuildScreen, InputSource.Key, Keys.Tab),
      new(GameAction.Rewards, InputSource.Key, Keys.R),
      new(GameAction.Shop, InputSource.Key, Keys.B),
      new(GameAction.Pause, InputSource.Key, Keys.Escape),
    };
    var table = new Binding[(int)GameAction.Count];
    foreach (var b in defaults) table[(int)b.Action] = b;
    DefaultTable = table;
    Default = new Bindings(table);
  }

  public static Bindings Default { get; }

  public Binding this[GameAction action] => table[(int)action];

  public bool IsDefault
  {
    get
    {
      for (int a = 0; a < table.Length; a++)
        if (!table[a].SameInput(DefaultTable![a])) return false;
      return true;
    }
  }

  public bool IsDown(GameAction action, in DeviceInput device, bool leftOwnedByUi = false) =>
    table[(int)action].IsDown(device, leftOwnedByUi) || (action == GameAction.Pause && device.Keyboard.IsKeyDown(Reserved));

  /// <summary>Short label ("1", "LMB", "Tab").</summary>
  public string Label(GameAction action) => (uint)action < (uint)labels.Length ? labels[(int)action] : "";

  /// <summary>"Later  [R]": a button caption with its key, cached per binding set.</summary>
  public string Bracket(string caption, GameAction action)
  {
    if (brackets.TryGetValue((caption, action), out var s)) return s;
    s = caption + "  [" + Label(action) + "]";
    brackets[(caption, action)] = s;
    return s;
  }

  /// <summary>The action that casts ability slot 0 (attack) to 5.</summary>
  public static GameAction ForSlot(int slot) => slot == 0 ? GameAction.Attack : GameAction.Ability1 + (slot - 1);

  public string SlotLabel(int slot) => Label(ForSlot(Math.Clamp(slot, 0, SimConst.AbilitySlots - 1)));

  /// <summary>Outcome of <see cref="Rebind"/>.</summary>
  public readonly record struct RebindResult(Bindings Bindings, bool Changed, string Message);

  /// <summary>
  /// Gives <paramref name="action"/> a new key or button. A key another action uses is swapped
  /// (that action takes this one's old key); Esc is refused for anything but Pause.
  /// </summary>
  public RebindResult Rebind(GameAction action, Binding input)
  {
    input = input with { Action = action };
    if (input.Source == InputSource.Key && input.Key == Reserved && action != GameAction.Pause)
      return new(this, false, "Esc is kept for the menu; pick another key.");
    var current = table[(int)action];
    if (current.SameInput(input)) return new(this, false, "");
    var next = (Binding[])table.Clone();
    next[(int)action] = input;
    string message = Name(action) + ": " + input.Label;
    for (int a = 0; a < next.Length; a++)
    {
      if (a == (int)action || !next[a].SameInput(input)) continue;
      next[a] = current with { Action = (GameAction)a };
      message = "Swapped: " + Name(action) + " is now " + input.Label + ", " + Name((GameAction)a) + " is now " + current.Label;
    }
    return new(new Bindings(next), true, message);
  }

  /// <summary>Player-facing action names.</summary>
  public static string Name(GameAction action) => action switch
  {
    GameAction.MoveUp => "Move up",
    GameAction.MoveDown => "Move down",
    GameAction.MoveLeft => "Move left",
    GameAction.MoveRight => "Move right",
    GameAction.Attack => "Basic attack",
    >= GameAction.Ability1 and <= GameAction.Ability5 => "Ability " + (1 + (action - GameAction.Ability1)),
    GameAction.CancelCast => "Cancel aiming",
    GameAction.BuildScreen => "Build screen",
    GameAction.Rewards => "Reward picker",
    GameAction.Shop => "Shop",
    GameAction.Pause => "Menu / pause",
    _ => action.ToString(),
  };

  /// <summary>"bind.Ability1=Key:D1" lines for the settings file.</summary>
  public void Serialize(StringBuilder into)
  {
    for (int a = 0; a < table.Length; a++)
      into.Append("bind.").Append((GameAction)a).Append('=').Append(table[a].Serialize()).Append('\n');
  }

  /// <summary>Reads "bind.X" settings; unknown actions and broken values keep the default, and duplicates fall back to defaults.</summary>
  public static Bindings Parse(IReadOnlyDictionary<string, string> values)
  {
    var next = (Binding[])DefaultTable!.Clone();
    bool any = false;
    for (int a = 0; a < next.Length; a++)
    {
      if (!values.TryGetValue("bind." + (GameAction)a, out var text)) continue;
      if (!Binding.TryParse((GameAction)a, text, out var b)) continue;
      if (b.Source == InputSource.Key && b.Key == Reserved && a != (int)GameAction.Pause) continue;
      next[a] = b;
      any = true;
    }
    if (!any) return Default;
    // A file edited by hand could give two actions one key: then the whole set falls back.
    for (int a = 0; a < next.Length; a++)
      for (int b = a + 1; b < next.Length; b++)
        if (next[a].SameInput(next[b])) return Default;
    return new Bindings(next);
  }
}
