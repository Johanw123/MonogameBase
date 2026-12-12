using System;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// A one-line text box typed into with the keyboard (letters, digits, space, dash), Backspace,
/// and Ctrl+V. Click it to focus it; the owner unfocuses the others.
/// </summary>
public sealed class TextField
{
  private readonly string id;
  private readonly int maxLength;
  private readonly Func<string, string> filter;
  private bool pasteRequested;

  public TextField(string id, int maxLength, Func<string, string>? filter = null)
  {
    this.id = id;
    this.maxLength = maxLength;
    this.filter = filter ?? (static s => s);
  }

  public string Text { get; set; } = "";
  public bool Focused { get; set; }

  /// <summary>Set when the text changed this frame.</summary>
  public bool Changed { get; private set; }

  /// <summary>Draws the box and edits the text when focused. Returns true when Enter was pressed in it.</summary>
  public bool Draw(Ui ui, InputSampler input, UiRect rect, float size, string placeholder, bool boxes = false)
  {
    Changed = false;
    if (ui.Clickable(rect, id, out bool hovered, out _)) Focused = true;
    ui.Anchor(id, rect);
    bool enter = false;
    if (Focused)
    {
      string text = Text;
      for (int i = 0; i < input.Backspaces && text.Length > 0; i++) text = text[..^1];
      if (input.Typed.Length > 0) text = Clip(filter(text + new string(input.Typed)));
      if (input.PastePressed)
      {
        Clipboard.RequestPaste();
        pasteRequested = true;
      }
      if (pasteRequested && Clipboard.TakePasted() is { } pasted)
      {
        text = Clip(filter(text + pasted.Replace('\n', ' ').Replace('\r', ' ')));
        pasteRequested = false;
      }
      enter = input.EnterPressed;
      if (text != Text)
      {
        Text = text;
        Changed = true;
      }
    }
    else pasteRequested = false;

    var border = Focused ? ui.Theme.Accent : hovered ? ui.Theme.ButtonBorder : ui.Theme.PanelBorder;
    if (boxes)
    {
      DrawBoxes(ui, rect, size, border);
      return enter;
    }
    ui.Box(rect, new Color(10, 13, 19, 250), border, 6f, Focused ? 2f : 1.5f);
    var at = new Vector2(rect.X + 14f, rect.Center.Y - ui.LineHeight(size) * 0.5f + 2f);
    if (Text.Length == 0 && !Focused) ui.Text(placeholder, at, size, ui.Theme.TextFaint);
    var measured = ui.Text(Text, at, size, ui.Theme.Text);
    if (Focused && ((int)(ui.Time * 2f) & 1) == 0)
    {
      float x = Text.Length == 0 ? at.X : at.X + measured.X + 2f;
      ui.Line(new Vector2(x, rect.Y + 10f), new Vector2(x, rect.Bottom - 10f), 2f, ui.Theme.Accent);
    }
    return enter;
  }

  /// <summary>One box per character (room codes).</summary>
  private void DrawBoxes(Ui ui, UiRect rect, float size, Color border)
  {
    float gap = 12f;
    float width = (rect.Width - gap * (maxLength - 1)) / maxLength;
    for (int i = 0; i < maxLength; i++)
    {
      var box = new UiRect(rect.X + i * (width + gap), rect.Y, width, rect.Height);
      bool caret = Focused && i == Math.Min(Text.Length, maxLength - 1) && (Text.Length < maxLength);
      ui.Box(box, new Color(10, 13, 19, 250), caret ? ui.Theme.Accent : border, 8f, caret ? 2.5f : 1.5f);
      if (i < Text.Length) ui.TextCentered(Letter(Text[i]), box, size, ui.Theme.Text);
      else if (caret && ((int)(ui.Time * 2f) & 1) == 0)
        ui.Line(new Vector2(box.X + width * 0.3f, box.Bottom - 16f), new Vector2(box.Right - width * 0.3f, box.Bottom - 16f), 3f, ui.Theme.Accent);
    }
  }

  private static readonly string[] Letters = MakeLetters();

  private static string[] MakeLetters()
  {
    var letters = new string[128];
    for (int c = 32; c < 127; c++) letters[c] = ((char)c).ToString();
    return letters;
  }

  private static string Letter(char c) => c < 128 && Letters[c] != null ? Letters[c] : c.ToString();

  private string Clip(string text) => text.Length > maxLength ? text[..maxLength] : text;
}
