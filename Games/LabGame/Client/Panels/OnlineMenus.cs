using System;
using LabGame.Net;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

public enum OnlineAction
{
  None,
  Join,
  Cancel,
}

/// <summary>Join a friend's game: the room code (five letters; paste works, spaces and dashes are ignored).</summary>
public sealed class JoinView
{
  public readonly TextField Code = new("join.code", RoomCode.Length, RelayConfig.CleanCode) { Focused = true };

  /// <summary>Why the last attempt failed (shown under the code until it is edited).</summary>
  public string? Error { get; set; }

  public OnlineAction Draw(Ui ui, InputSampler input, string playerName, string relayUrl, string relaySource)
  {
    Art.Backdrop(ui, true);
    var panel = UiRect.Centered(ui.Size * 0.5f, 640f, 470f);
    ui.Panel(panel, new Color(16, 20, 28, 250));
    ui.Text("Join a game", new Vector2(panel.X + 36f, panel.Y + 28f), 38f, ui.Theme.Text);
    ui.Text("Type the room code the host sees in their lobby.", new Vector2(panel.X + 38f, panel.Y + 84f), 18f, ui.Theme.TextDim);

    var codeRect = new UiRect(panel.X + 70f, panel.Y + 136f, panel.Width - 140f, 96f);
    Code.Focused = true;
    bool enter = Code.Draw(ui, input, codeRect, 52f, "", boxes: true);
    if (Code.Changed) Error = null;

    float y = codeRect.Bottom + 22f;
    if (Error != null) ui.Paragraph(Error, new Vector2(panel.X + 40f, y), panel.Width - 80f, 18f, ui.Theme.Bad);
    else ui.Text("Ctrl+V pastes a code; spaces and dashes are ignored.", new Vector2(panel.X + 40f, y), 16f, ui.Theme.TextFaint);

    ui.Text("Playing as " + playerName, new Vector2(panel.X + 40f, panel.Bottom - 132f), 17f, ui.Theme.TextDim);
    var action = OnlineAction.None;
    bool ready = Code.Text.Length == RoomCode.Length;
    var joinRect = new UiRect(panel.Right - 36f - 200f, panel.Bottom - 84f, 200f, 52f);
    ui.Anchor("join.go", joinRect);
    if (ui.Button("Join", joinRect, 22f, ready, "join.go", ui.Theme.Good) || (enter && ready)) action = OnlineAction.Join;
    if (ui.Button("Back", new UiRect(panel.X + 36f, panel.Bottom - 84f, 160f, 52f), 20f, true, "join.back")) action = OnlineAction.Cancel;
    DrawRelay(ui, relayUrl, relaySource);
    return action;
  }

  /// <summary>Which relay is in use, small, at the bottom of the screen.</summary>
  public static void DrawRelay(Ui ui, string url, string source) =>
    ui.TextCenteredShadow("Relay: " + url + " (" + source + ")", ui.Size.X * 0.5f, ui.Size.Y - 40f, 15f, ui.Theme.TextFaint);
}

/// <summary>While a room opens or a join goes through: what is happening, and a way out.</summary>
public static class ConnectView
{
  public static OnlineAction Draw(Ui ui, OnlineClientSession session, string? code, float time)
  {
    Art.Backdrop(ui, true);
    var panel = UiRect.Centered(ui.Size * 0.5f, 600f, 330f);
    ui.Panel(panel, new Color(16, 20, 28, 250));
    string title = session.IsHost ? "Opening a room" : "Joining room " + code;
    ui.TextCentered(title, new UiRect(panel.X, panel.Y + 26f, panel.Width, 48f), 34f, ui.Theme.Text);
    Spinner(ui, new Vector2(panel.Center.X, panel.Y + 140f), 30f, time, ui.Theme.Accent);
    ui.TextCentered(session.StatusText, new UiRect(panel.X + 20f, panel.Y + 196f, panel.Width - 40f, 30f), 19f, ui.Theme.TextDim);
    var action = OnlineAction.None;
    if (ui.Button("Cancel", new UiRect(panel.Center.X - 90f, panel.Bottom - 76f, 180f, 50f), 20f, true, "connect.cancel")) action = OnlineAction.Cancel;
    JoinView.DrawRelay(ui, session.RelayUrl, session.RelaySource);
    return action;
  }

  /// <summary>Eight dots chasing round a circle.</summary>
  public static void Spinner(Ui ui, Vector2 center, float radius, float time, Color color)
  {
    for (int i = 0; i < 8; i++)
    {
      float a = i * MathF.Tau / 8f;
      float phase = (time * 1.4f - i / 8f) % 1f;
      if (phase < 0f) phase += 1f;
      var at = center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
      ui.Circle(at, 4f + 3f * (1f - phase), Gfx.A(color, 0.25f + 0.75f * (1f - phase)));
    }
  }
}

/// <summary>Drawn over the game while a client waits for a host that went quiet.</summary>
public static class StallOverlay
{
  public static void Draw(Ui ui, string text, float time)
  {
    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 120), null);
    var panel = UiRect.Centered(new Vector2(ui.Size.X * 0.5f, ui.Size.Y * 0.4f), 560f, 150f);
    ui.Panel(panel, new Color(14, 17, 24, 240), ui.Theme.Warning);
    ConnectView.Spinner(ui, new Vector2(panel.X + 70f, panel.Center.Y), 22f, time, ui.Theme.Warning);
    ui.Text("Connection trouble", new Vector2(panel.X + 120f, panel.Y + 34f), 26f, ui.Theme.Warning);
    ui.Text(text, new Vector2(panel.X + 120f, panel.Y + 80f), 18f, ui.Theme.Text);
  }
}
