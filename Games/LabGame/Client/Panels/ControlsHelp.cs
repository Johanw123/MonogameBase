using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// A one-screen controls card: every binding from the current table plus a few lines on
/// casting, rooms and portals, rewards and the build screen. Built from <see cref="Bindings"/>,
/// so it always shows the keys the player actually has.
/// </summary>
public sealed class ControlsHelp
{
  private Bindings? cachedBindings;
  private bool cachedCastOnPress;
  private readonly List<(string Name, string[] Caps)> rows = new();
  private readonly List<(string Title, string Body)> notes = new();

  /// <summary>Draws the card. Returns true when it should close ("Got it").</summary>
  /// <param name="firstRun">Shown by itself at the start of a first run (the button says so).</param>
  public bool Draw(Ui ui, Bindings bindings, bool castOnPress, bool firstRun)
  {
    Rebuild(bindings, castOnPress);
    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 160), null);
    float width = MathF.Min(1240f, ui.Size.X - 40f), height = MathF.Min(700f, ui.Size.Y - 40f);
    var panel = UiRect.Centered(ui.Size * 0.5f, width, height);
    ui.Panel(panel, new Color(14, 17, 24, 250), ui.Theme.Accent);
    ui.Text(firstRun ? "Welcome — how to play" : "Controls", new Vector2(panel.X + 30f, panel.Y + 22f), 32f, ui.Theme.Text);
    ui.TextRight("Change keys in Settings", new Vector2(panel.Right - 30f, panel.Y + 34f), 16f, ui.Theme.TextFaint);

    // The bindings.
    float x = panel.X + 30f, y = panel.Y + 86f;
    float tableWidth = MathF.Min(400f, panel.Width * 0.34f);
    foreach (var (name, caps) in rows)
    {
      ui.Text(name, new Vector2(x, y), 18f, ui.Theme.TextDim);
      DrawKeys(ui, caps, new Vector2(x + tableWidth, y - 2f));
      y += 36f;
    }

    // How things work.
    float nx = panel.X + tableWidth + 70f, nw = panel.Right - 30f - nx;
    float ny = panel.Y + 86f;
    foreach (var (title, body) in notes)
    {
      ui.Text(title, new Vector2(nx, ny), 19f, ui.Theme.Accent);
      ny += 26f;
      ny += ui.Paragraph(body, new Vector2(nx, ny), nw, 17f, ui.Theme.Text) + 14f;
    }

    var button = new UiRect(panel.Right - 30f - 200f, panel.Bottom - 70f, 200f, 48f);
    ui.Anchor("help.close", button);
    return ui.Button(firstRun ? "Got it" : "Close", button, 20f, true, "help.close", ui.Theme.Good);
  }

  /// <summary>Key caps, right-aligned at <paramref name="right"/>.</summary>
  private static void DrawKeys(Ui ui, string[] caps, Vector2 right)
  {
    float x = right.X;
    for (int i = caps.Length - 1; i >= 0; i--)
    {
      var size = ui.MeasureText(caps[i], 16f);
      var rect = new UiRect(x - size.X - 16f, right.Y, size.X + 16f, 28f);
      ui.Box(rect, new Color(30, 36, 48), new Color(110, 120, 140), 5f, 1.2f);
      ui.TextCentered(caps[i], rect, 16f, ui.Theme.Text);
      x = rect.X - 6f;
    }
  }

  private void Rebuild(Bindings bindings, bool castOnPress)
  {
    if (ReferenceEquals(bindings, cachedBindings) && castOnPress == cachedCastOnPress) return;
    cachedBindings = bindings;
    cachedCastOnPress = castOnPress;
    rows.Clear();
    notes.Clear();
    string L(GameAction a) => bindings.Label(a);
    rows.Add(("Move", [L(GameAction.MoveUp), L(GameAction.MoveLeft), L(GameAction.MoveDown), L(GameAction.MoveRight)]));
    rows.Add(("Aim", ["Mouse"]));
    rows.Add(("Basic attack (hold)", [L(GameAction.Attack)]));
    rows.Add(("Abilities", [L(GameAction.Ability1), L(GameAction.Ability2), L(GameAction.Ability3), L(GameAction.Ability4), L(GameAction.Ability5)]));
    rows.Add(("Cancel aiming", [L(GameAction.CancelCast)]));
    rows.Add(("Build screen", [L(GameAction.BuildScreen)]));
    rows.Add(("Reward picker", [L(GameAction.Rewards)]));
    rows.Add(("Shop (in shop rooms)", [L(GameAction.Shop)]));
    var pause = bindings[GameAction.Pause];
    bool pauseIsEsc = pause.Source == InputSource.Key && pause.Key == Bindings.Reserved;
    rows.Add(("Menu / pause", pauseIsEsc ? ["Esc"] : [L(GameAction.Pause), "Esc"]));

    string attack = L(GameAction.Attack);
    string abilities = $"{L(GameAction.Ability1)}, {L(GameAction.Ability2)}, {L(GameAction.Ability3)}, {L(GameAction.Ability4)} and {L(GameAction.Ability5)}";
    notes.Add(("Fighting",
      $"Aim with the mouse and hold {attack} to attack where it points. Your abilities are on {abilities}; the bar at the bottom shows their cooldowns."));
    notes.Add(("Casting", castOnPress
      ? $"Abilities cast the moment their key goes down, at the mouse (\"cast on key press\" is on in Settings)."
      : $"Hold an ability key to aim: the floor shows where it lands and its range. Release to cast, or press {attack} while aiming. {L(GameAction.CancelCast)} cancels."));
    notes.Add(("Rooms and portals",
      "Clear the room: beat the enemies, or do what the goal at the top of the screen says. Then step into one of the portals; each label says what the next room holds and what it rewards. The party goes where most heroes stand."));
    notes.Add(("Rewards and builds",
      $"After a room, pick a reward ({L(GameAction.Rewards)}). Support gems go into the sockets of your abilities on the build screen ({L(GameAction.BuildScreen)}): drag a gem onto a socket that lights up."));
    notes.Add(("Going down",
      "A downed hero comes back after a few seconds while the party has lives; otherwise when the room is cleared."));
  }

}
