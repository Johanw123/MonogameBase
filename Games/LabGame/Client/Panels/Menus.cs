using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

public enum MenuAction
{
  None,
  Resume,
  Settings,
  Restart,
  Quit,
  PlaySolo,
  HostGame,
  JoinGame,
  Controls,
  Exit,
  Back,
}

/// <summary>The Esc menu. Solo games stop the simulation while it is open; online ones cannot.</summary>
public static class PauseMenu
{
  public static MenuAction Draw(Ui ui, ClientSession session)
  {
    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 140), null);
    bool canRestart = session is LocalClientSession;
    int buttons = canRestart ? 5 : 4;
    var panel = UiRect.Centered(ui.Size * 0.5f, 420f, 130f + buttons * 60f);
    ui.Panel(panel, new Color(14, 17, 24, 246));
    ui.TextCentered(session.CanPause ? "Paused" : "Menu", new UiRect(panel.X, panel.Y + 18f, panel.Width, 44f), 34f, ui.Theme.Text);
    if (!session.CanPause)
      ui.TextCentered("The game keeps running", new UiRect(panel.X, panel.Y + 62f, panel.Width, 24f), 16f, ui.Theme.TextDim);
    float y = panel.Y + 100f;
    var action = MenuAction.None;
    var rect = new UiRect(panel.X + 50f, y, panel.Width - 100f, 48f);
    if (ui.Button("Resume", rect, 20f, true, "pause.resume")) action = MenuAction.Resume;
    ui.Anchor("pause.resume", rect);
    rect = rect with { Y = rect.Y + 60f };
    if (ui.Button("Settings", rect, 20f, true, "pause.settings")) action = MenuAction.Settings;
    rect = rect with { Y = rect.Y + 60f };
    if (ui.Button("Controls", rect, 20f, true, "pause.controls")) action = MenuAction.Controls;
    if (canRestart)
    {
      rect = rect with { Y = rect.Y + 60f };
      if (ui.Button("Restart run", rect, 20f, true, "pause.restart")) action = MenuAction.Restart;
    }
    rect = rect with { Y = rect.Y + 60f };
    if (ui.Button(session.CanPause ? "Quit to menu" : "Leave game", rect, 20f, true, "pause.quit")) action = MenuAction.Quit;
    return action;
  }
}

/// <summary>The end of a run: victory or defeat, how far the party got and each player's numbers.</summary>
public sealed class SummaryView
{
  private static readonly float[] Columns = [0.04f, 0.30f, 0.52f, 0.66f, 0.80f, 0.92f];
  private static readonly string[] Headers = ["Player", "Hero", "Damage dealt", "Taken", "Kills", "Deaths"];

  public MenuAction Draw(Ui ui, ClientSession client)
  {
    var view = client.Session.RunView;
    bool victory = view.Phase == RunPhase.Victory;
    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 170), null);
    float width = MathF.Min(1200f, ui.Size.X - 80f);
    var panel = new UiRect((ui.Size.X - width) * 0.5f, 110f, width, 150f + view.Players.Count * 64f + 150f);
    ui.Panel(panel, new Color(14, 17, 24, 248), victory ? Palette.Gold : Palette.Hostile);
    ui.TextCentered(victory ? "Victory" : "Defeat", new UiRect(panel.X, panel.Y + 20f, panel.Width, 60f), 52f, victory ? Palette.Gold : Palette.Hostile);
    string reached = victory ? "The party cleared all " + SimConst.Acts + " acts" : "The party fell in act " + view.Act + (view.RoomKind == RoomKind.Boss ? " at the boss" : ", room " + Math.Max(1, view.RoomInAct));
    ui.TextCentered(reached, new UiRect(panel.X, panel.Y + 84f, panel.Width, 30f), 20f, ui.Theme.TextDim);

    var columns = Columns;
    var headers = Headers;
    float y = panel.Y + 140f;
    for (int c = 0; c < headers.Length; c++)
      ui.Text(headers[c], new Vector2(panel.X + panel.Width * columns[c], y), 16f, ui.Theme.TextDim);
    y += 32f;
    foreach (var p in view.Players)
    {
      var color = Palette.Player(p.PlayerId);
      ui.Box(new UiRect(panel.X + 20f, y - 6f, panel.Width - 40f, 52f), new Color(24, 30, 40, 220), null, 6f);
      ui.Text(p.Name, new Vector2(panel.X + panel.Width * columns[0], y + 6f), 20f, color);
      ui.Text(p.Build.Hero?.Name ?? "-", new Vector2(panel.X + panel.Width * columns[1], y + 8f), 17f, ui.Theme.Text);
      ui.Text(Fmt.Int((int)p.Stats.DamageDealt), new Vector2(panel.X + panel.Width * columns[2], y + 8f), 18f, ui.Theme.Text);
      ui.Text(Fmt.Int((int)p.Stats.DamageTaken), new Vector2(panel.X + panel.Width * columns[3], y + 8f), 18f, ui.Theme.Text);
      ui.Text(Fmt.Int(p.Stats.Kills), new Vector2(panel.X + panel.Width * columns[4], y + 8f), 18f, ui.Theme.Text);
      ui.Text(Fmt.Int(p.Stats.Deaths), new Vector2(panel.X + panel.Width * columns[5], y + 8f), 18f, ui.Theme.Text);
      y += 64f;
    }

    var action = MenuAction.None;
    float by = panel.Bottom - 80f;
    if (client is LocalClientSession)
    {
      if (ui.Button("Play again", new UiRect(panel.Center.X - 230f, by, 220f, 52f), 21f, true, "summary.again", ui.Theme.Good)) action = MenuAction.Restart;
      if (ui.Button("Main menu", new UiRect(panel.Center.X + 10f, by, 220f, 52f), 21f, true, "summary.menu")) action = MenuAction.Quit;
    }
    else if (ui.Button("Main menu", new UiRect(panel.Center.X - 110f, by, 220f, 52f), 21f, true, "summary.menu")) action = MenuAction.Quit;
    return action;
  }
}

/// <summary>The title screen.</summary>
public static class MainMenu
{
  /// <summary>Names: letters, digits, spaces, dashes; at most 16 characters.</summary>
  public static TextField NameField(string name) => new("menu.name", 16, static s => s.TrimStart()) { Text = name };

  public static MenuAction Draw(Ui ui, InputSampler input, TextField name, float time, bool canExit, string? error)
  {
    Art.Backdrop(ui, false);
    float cx = MathF.Max(340f, ui.Size.X * 0.253f);
    float left = cx - 212f;
    const float y = 410f;
    var crest = new Vector2(cx, 151);
    ui.Ring(crest, 53f, Gfx.A(ui.Theme.Brass, 0.48f), 1f);
    ui.Ring(crest, 39f, ui.Theme.Brass, 2f);
    for (int i = 0; i < 8; i++)
    {
      float a = i * MathF.PI / 4;
      var d = new Vector2(MathF.Cos(a), MathF.Sin(a));
      var n = new Vector2(d.Y, -d.X);
      var tip = crest + d * (i % 2 == 0 ? 65 : 35);
      ui.Shapes.FillTriangle(tip * ui.Scale, (crest + n * 9) * ui.Scale, crest * ui.Scale, ui.Theme.Text);
      ui.Shapes.FillTriangle(tip * ui.Scale, (crest - n * 9) * ui.Scale, crest * ui.Scale, ui.Theme.Brass);
    }
    ui.Diamond(crest, 14f, ui.Theme.PanelFill, ui.Theme.Brass);
    ui.Diamond(crest, 7f, ui.Theme.Accent);
    ui.TextCenteredShadow("LABGAME", cx, 211, 108, ui.Theme.Text);
    ui.Flourish(new Vector2(cx, 342), 410, ui.Theme.Brass);
    ui.TextCentered("1  –  4   P L A Y E R   C O - O P", UiRect.Centered(new Vector2(cx, 373), 420, 26), 16f, ui.Theme.TextDim);
    var action = MenuAction.None;
    ui.Text("YOUR NAME", new Vector2(left, y), 15f, ui.Theme.Brass);
    var nameRect = new UiRect(left, y + 26f, 424f, 52f);
    // Clicking anywhere else ends editing.
    if (ui.Pointer.Pressed && !nameRect.Contains(ui.Mouse)) name.Focused = false;
    name.Draw(ui, input, nameRect, 22f, "Player");
    if (input.EnterPressed) name.Focused = false;

    var rect = new UiRect(left, y + 100f, 424f, 58f);
    ui.Anchor("menu.play", rect);
    if (ui.Button("Play solo", rect, 24f, true, "menu.play", ui.Theme.Good)) action = MenuAction.PlaySolo;
    rect = rect with { Y = rect.Y + 70f };
    var half = rect with { Width = 206f };
    ui.Anchor("menu.host", half);
    if (ui.Button("Host game", half, 21f, true, "menu.host", ui.Theme.Accent)) action = MenuAction.HostGame;
    var join = half with { X = rect.Right - 206f };
    ui.Anchor("menu.join", join);
    if (ui.Button("Join game", join, 21f, true, "menu.join", ui.Theme.Accent)) action = MenuAction.JoinGame;
    rect = rect with { Y = rect.Y + 70f };
    var settingsRect = rect with { Width = 206f };
    if (ui.Button("Settings", settingsRect, 21f, true, "menu.settings")) action = MenuAction.Settings;
    var controlsRect = settingsRect with { X = rect.Right - 206f };
    ui.Anchor("menu.controls", controlsRect);
    if (ui.Button("Controls", controlsRect, 21f, true, "menu.controls")) action = MenuAction.Controls;
    if (canExit)
    {
      rect = rect with { Y = rect.Y + 70f };
      if (ui.Button("Quit", rect, 22f, true, "menu.quit")) action = MenuAction.Exit;
    }
    if (error != null)
    {
      var box = new UiRect(cx - 300f, rect.Bottom + 24f, 600f, 70f);
      ui.Box(box, new Color(40, 16, 18, 230), ui.Theme.Bad, 6f);
      ui.Paragraph(error, new Vector2(box.X + 18f, box.Y + 12f), box.Width - 36f, 17f, ui.Theme.Text);
    }
    ui.TextCenteredShadow("Add up to three bots in the solo lobby",
      cx, 935f, 18f, ui.Theme.TextDim);
    return action;
  }
}
