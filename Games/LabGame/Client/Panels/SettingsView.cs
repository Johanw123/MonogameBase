using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace LabGame.Client;

public enum SettingsAction
{
  None,
  Close,
  Help,
}

/// <summary>
/// Settings: game toggles on the left, the control scheme on the right. Click a binding, then
/// press the key or mouse button for it; a key another action uses is swapped, Esc is kept for
/// the menu. Everything is saved with the settings (localStorage in the browser).
/// </summary>
public sealed class SettingsView
{
  private GameAction capturing = GameAction.Count;
  private bool armed;
  private string message = "";
  private bool messageBad;
  private float messageTime = -10f;
  private readonly string[] rowIds = new string[(int)GameAction.Count];

  public SettingsView()
  {
    for (int a = 0; a < rowIds.Length; a++) rowIds[a] = "settings.bind." + (GameAction)a;
  }

  /// <summary>Waiting for a key: the owner must not treat this frame's keys (Esc) as its own.</summary>
  public bool Capturing => capturing != GameAction.Count;

  public void Cancel() => capturing = GameAction.Count;

  /// <param name="changed">Set when a setting changed (the owner saves).</param>
  public SettingsAction Draw(Ui ui, InputSampler input, ClientSettings settings, out bool changed)
  {
    changed = false;
    UpdateCapture(ui, input, settings, ref changed);

    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 150), null);
    float width = MathF.Min(1180f, ui.Size.X - 40f), height = MathF.Min(860f, ui.Size.Y - 40f);
    var panel = UiRect.Centered(ui.Size * 0.5f, width, height);
    ui.Panel(panel, new Color(14, 17, 24, 248));
    ui.Text("Settings", new Vector2(panel.X + 28f, panel.Y + 20f), 32f, ui.Theme.Text);

    bool interactive = ui.Interactive;
    ui.Interactive = interactive && !Capturing;

    // Game options.
    float leftWidth = MathF.Min(480f, panel.Width * 0.42f);
    var row = new UiRect(panel.X + 20f, panel.Y + 84f, leftWidth, 50f);
    ui.Text("Game", new Vector2(row.X + 12f, row.Y - 6f), 16f, ui.Theme.TextDim);
    row = row with { Y = row.Y + 20f };
    if (ui.Toggle("Cast on key press (no aim preview)", settings.CastOnPress, row, "settings.castonpress")) { settings.CastOnPress = !settings.CastOnPress; changed = true; }
    row = row with { Y = row.Y + 58f };
    if (ui.Toggle("Floating damage numbers", settings.DamageNumbers, row, "settings.numbers")) { settings.DamageNumbers = !settings.DamageNumbers; changed = true; }
    row = row with { Y = row.Y + 58f };
    if (ui.Toggle("Sound effects", settings.SoundEffects, row, "settings.sound")) { settings.SoundEffects = !settings.SoundEffects; changed = true; }
    row = row with { Y = row.Y + 58f };
    if (ui.Toggle("Screen shake", settings.ScreenShake, row, "settings.shake")) { settings.ScreenShake = !settings.ScreenShake; changed = true; }
    row = row with { Y = row.Y + 58f };
    if (ui.Toggle("Bloom and colour grading", settings.Bloom, row, "settings.bloom")) { settings.Bloom = !settings.Bloom; changed = true; }
    row = row with { Y = row.Y + 58f };
    if (ui.Toggle("Show frame rate", settings.ShowFps, row, "settings.fps")) { settings.ShowFps = !settings.ShowFps; changed = true; }
    row = row with { Y = row.Y + 58f };
    DrawZoom(ui, settings, row, ref changed);
    row = row with { Y = row.Y + 70f };
    ui.Paragraph("With \"cast on key press\" off, holding an ability key shows where it will land and releasing it casts. The mouse wheel zooms during a run; a room smaller than the view fills the screen.",
      new Vector2(row.X + 12f, row.Y), leftWidth - 24f, 15f, ui.Theme.TextFaint);

    // Controls.
    var bindings = settings.Bindings;
    float cx = panel.X + leftWidth + 60f;
    float cw = panel.Right - 28f - cx;
    float y = panel.Y + 78f;
    ui.Text("Controls", new Vector2(cx, y), 16f, ui.Theme.TextDim);
    ui.TextRight("Click a binding, then press a key or mouse button", new Vector2(cx + cw, y), 15f, ui.Theme.TextFaint);
    y += 28f;
    float rowHeight = MathF.Min(40f, (panel.Bottom - 150f - y) / (int)GameAction.Count);
    for (int a = 0; a < (int)GameAction.Count; a++)
    {
      var action = (GameAction)a;
      var line = new UiRect(cx, y, cw, rowHeight - 4f);
      if (a % 2 == 0) ui.Box(line, new Color(255, 255, 255, 8), null, 4f);
      ui.Text(Bindings.Name(action), new Vector2(line.X + 12f, line.Center.Y - 10f), 17f, ui.Theme.Text);
      if (action == GameAction.Pause && !(bindings[action].Source == InputSource.Key && bindings[action].Key == Bindings.Reserved))
        ui.Text("(Esc too)", new Vector2(line.X + 150f, line.Center.Y - 9f), 14f, ui.Theme.TextFaint);
      var button = new UiRect(line.Right - 190f, line.Y + 2f, 186f, line.Height - 4f);
      ui.Anchor(rowIds[a], button);
      if (capturing == action)
      {
        float pulse = Gfx.Pulse(ui.Time, 0.8f);
        ui.Box(button, Gfx.Lerp(ui.Theme.ButtonFill, ui.Theme.Accent, 0.25f + 0.25f * pulse), ui.Theme.Accent, ui.Theme.Rounding, 2f);
        ui.TextCentered("Press a key…", button, 16f, ui.Theme.Text);
      }
      else if (ui.Button(bindings.Label(action), button, 17f, true, rowIds[a]))
      {
        capturing = action;
        armed = false;
        message = "";
      }
      y += rowHeight;
    }

    // Message, reset, help, done.
    float by = panel.Bottom - 70f;
    if (Capturing)
      ui.Text("Press the new key or mouse button for " + Bindings.Name(capturing) + ".  Esc cancels.", new Vector2(cx, by - 34f), 16f, ui.Theme.Accent);
    else if (message.Length > 0 && ui.Time - messageTime < 6f)
      ui.Text(message, new Vector2(cx, by - 34f), 16f, messageBad ? ui.Theme.Bad : ui.Theme.Good);
    var result = SettingsAction.None;
    if (ui.Button("Reset controls", new UiRect(cx, by, 200f, 46f), 18f, !bindings.IsDefault, "settings.resetbindings"))
    {
      settings.Bindings = Bindings.Default;
      changed = true;
      Say(ui, "Controls reset to the defaults.", false);
    }
    if (ui.Button("Controls help", new UiRect(cx + 216f, by, 200f, 46f), 18f, true, "settings.help")) result = SettingsAction.Help;
    if (ui.Button("Done", new UiRect(panel.Right - 28f - 160f, by, 160f, 46f), 19f, true, "settings.done")) result = SettingsAction.Close;
    ui.Interactive = interactive;
    return result;
  }

  /// <summary>How much of the room fits on screen: steps of 200 world units, shown against the default.</summary>
  private static void DrawZoom(Ui ui, ClientSettings settings, UiRect row, ref bool changed)
  {
    ui.Box(row, new Color(255, 255, 255, 8), null, 4f);
    ui.Text("View width", new Vector2(row.X + 12f, row.Center.Y - 10f), 17f, ui.Theme.Text);
    int percent = (int)MathF.Round(settings.Zoom / ClientSettings.DefaultZoom * 100f);
    var minus = new UiRect(row.Right - 168f, row.Y + 6f, 44f, row.Height - 12f);
    var plus = new UiRect(row.Right - 54f, row.Y + 6f, 44f, row.Height - 12f);
    ui.TextCentered($"{percent}%", new UiRect(minus.Right, row.Y, plus.X - minus.Right, row.Height), 17f, ui.Theme.Text);
    const float step = 200f;
    if (ui.Button("-", minus, 20f, settings.Zoom > ClientSettings.MinZoom + 1f, "settings.zoomin"))
    {
      settings.Zoom = ClientSettings.ClampZoom((MathF.Ceiling(settings.Zoom / step) - 1f) * step);
      changed = true;
    }
    if (ui.Button("+", plus, 20f, settings.Zoom < ClientSettings.MaxZoom - 1f, "settings.zoomout"))
    {
      settings.Zoom = ClientSettings.ClampZoom((MathF.Floor(settings.Zoom / step) + 1f) * step);
      changed = true;
    }
  }

  private void UpdateCapture(Ui ui, InputSampler input, ClientSettings settings, ref bool changed)
  {
    if (!Capturing) return;
    // The click that started listening must be released first.
    if (!armed)
    {
      armed = !input.AnythingHeld;
      return;
    }
    if (input.FirstNewInput() is not Binding pressed) return;
    if (pressed.Source == InputSource.Key && pressed.Key == Bindings.Reserved && capturing != GameAction.Pause)
    {
      capturing = GameAction.Count;
      Say(ui, "Cancelled.", false);
      return;
    }
    var result = settings.Bindings.Rebind(capturing, pressed);
    if (result.Changed)
    {
      settings.Bindings = result.Bindings;
      changed = true;
    }
    if (result.Message.Length > 0) Say(ui, result.Message, !result.Changed);
    capturing = GameAction.Count;
  }

  private void Say(Ui ui, string text, bool bad)
  {
    message = text;
    messageBad = bad;
    messageTime = ui.Time;
  }
}
