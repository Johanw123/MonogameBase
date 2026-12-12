using System;
using System.Collections.Generic;
using System.Text;
using Apos.Shapes;
using FontStashSharp;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>A rectangle in UI units.</summary>
public readonly record struct UiRect(float X, float Y, float Width, float Height)
{
  public float Right => X + Width;
  public float Bottom => Y + Height;
  public Vector2 Position => new(X, Y);
  public Vector2 Size => new(Width, Height);
  public Vector2 Center => new(X + Width * 0.5f, Y + Height * 0.5f);

  public bool Contains(Vector2 point) => point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;
  public UiRect Inset(float amount) => new(X + amount, Y + amount, Width - amount * 2, Height - amount * 2);
  public UiRect Inset(float x, float y) => new(X + x, Y + y, Width - x * 2, Height - y * 2);

  public static UiRect Centered(Vector2 center, float width, float height) => new(center.X - width * 0.5f, center.Y - height * 0.5f, width, height);
}

/// <summary>Colours of the UI helpers. Shape colours use straight alpha (see <see cref="Gfx"/>).</summary>
public sealed class UiTheme
{
  public Color Text = new(255, 242, 208);
  public Color TextDim = new(181, 203, 212);
  public Color TextFaint = new(137, 161, 182);
  public Color Brass = new(217, 171, 100);
  public Color PanelFill = new(9, 18, 33, 248);
  public Color PanelBorder = new(160, 125, 79);
  public Color CardFill = new(17, 33, 51, 250);
  public Color CardHover = new(27, 55, 74);
  public Color ButtonFill = new(22, 39, 57);
  public Color ButtonHover = new(35, 75, 88);
  public Color ButtonPressed = new(11, 76, 80);
  public Color ButtonBorder = new(134, 116, 87);
  public Color ButtonDisabled = new(20, 27, 40);
  public Color Accent = new(108, 233, 220);
  public Color Good = new(109, 228, 166);
  public Color Bad = new(255, 120, 99);
  public Color Warning = new(255, 202, 111);
  public float BorderThickness = 1.5f;
  public float Rounding = 2f;
}

/// <summary>
/// Immediate-mode UI drawn with Apos.Shapes and FontStashSharp: call the widgets every frame
/// between <see cref="Begin"/> and <see cref="End"/>; a button returns true on the frame it
/// is clicked. No retained state beyond which widget is being pressed.
/// </summary>
/// <remarks>
/// Layout is in UI units: the frame is at least <see cref="ReferenceHeight"/> units tall and as
/// wide as its aspect makes it (<see cref="Size"/>), so a HUD laid out for 1920x1080 scales
/// with the window or browser canvas. Text is rasterized at its final pixel size, so it
/// stays sharp at any scale. Draw order is call order; a tooltip requested with
/// <see cref="Tooltip"/> draws last. While <see cref="Interactive"/> is false (a modal panel
/// covers the widgets being drawn), widgets ignore the mouse.
/// </remarks>
public sealed class Ui : IDisposable
{
  public const float ReferenceHeight = 1080f;

  private readonly ShapeBatch shapes;
  private readonly FontSystem fonts;
  private readonly FontSystem display = new();
  private readonly List<UiRect> blocking = new();
  private readonly Dictionary<string, UiRect> anchors = new();
  private readonly Dictionary<string, UiRect> lastAnchors = new();
  private readonly Dictionary<(string Text, int Width, int Size), string[]> wrapCache = new();
  private readonly StringBuilder wrapBuilder = new();
  private readonly List<string> wrapLines = new();
  private PointerState pointer;
  private string? pressedId;
  private bool drawing;
  private string? tooltipTitle;
  private string? tooltipSubtitle;
  private string? tooltipBody;
  private string? tooltipFooter;
  private Color tooltipAccent;
  private UiRect tooltipAnchor;

  private readonly Soundscape sounds;

  public Ui(ShapeBatch shapes, FontSystem fonts, Soundscape sounds)
  {
    this.sounds = sounds;
    this.shapes = shapes;
    this.fonts = fonts;
    using var font = JapeFramework.TitleFiles.OpenStream("Content/Fonts/LiberationSerif-Bold.ttf");
    display.AddFont(font);
  }

  public void Dispose() => display.Dispose();

  public UiTheme Theme { get; } = new();

  /// <summary>The batch, for custom drawing in pixels (multiply UI units by <see cref="Scale"/>).</summary>
  public ShapeBatch Shapes => shapes;

  /// <summary>Pixels per UI unit.</summary>
  public float Scale { get; private set; } = 1f;

  /// <summary>Size of the frame in UI units.</summary>
  public Vector2 Size { get; private set; } = new(1920, ReferenceHeight);

  /// <summary>Mouse position in UI units.</summary>
  public Vector2 Mouse { get; private set; }

  public PointerState Pointer => pointer;

  /// <summary>Whether widgets react to the mouse. Set false while drawing things a modal panel covers.</summary>
  public bool Interactive { get; set; } = true;

  /// <summary>
  /// The mouse was over a panel or button when the last frame ended. Gameplay input ignores
  /// clicks that start there.
  /// </summary>
  public bool WantsMouse { get; private set; }

  /// <summary>Seconds since start, for pulsing highlights.</summary>
  public float Time { get; set; }

  public void Begin(Point frameSize, PointerState pointerState)
  {
    if (drawing) throw new InvalidOperationException("Ui.Begin called twice without End.");
    drawing = true;
    Scale = MathF.Max(0.1f, MathF.Min(frameSize.Y / ReferenceHeight, frameSize.X / 1500f));
    Size = new Vector2(frameSize.X, frameSize.Y) / Scale;
    pointer = pointerState;
    Mouse = pointerState.Position / Scale;
    blocking.Clear();
    anchors.Clear();
    tooltipTitle = null;
    Interactive = true;
    shapes.Begin();
  }

  public void End()
  {
    if (!drawing) throw new InvalidOperationException("Ui.End called without Begin.");
    if (tooltipTitle != null) DrawTooltip();
    shapes.End();
    drawing = false;
    WantsMouse = false;
    foreach (var rect in blocking)
      if (rect.Contains(Mouse)) WantsMouse = true;
    if (!pointer.Down) pressedId = null;
    lastAnchors.Clear();
    foreach (var pair in anchors) lastAnchors[pair.Key] = pair.Value;
  }

  // ---- Mouse ----

  /// <summary>Marks a region as UI so clicks in it never reach the game.</summary>
  public void BlockMouse(UiRect rect) => blocking.Add(rect);

  public bool Hovered(UiRect rect) => Interactive && rect.Contains(Mouse);

  /// <summary>
  /// A clickable region without drawing: true on release over it after pressing it.
  /// <paramref name="held"/> is true while the press is held on it.
  /// </summary>
  public bool Clickable(UiRect rect, string id, out bool hovered, out bool held)
  {
    blocking.Add(rect);
    hovered = Hovered(rect);
    if (hovered && pointer.Pressed) pressedId = id;
    held = pressedId == id && pointer.Down;
    bool clicked = pressedId == id && hovered && pointer.Released;
    if (clicked) sounds.Click();
    return clicked;
  }

  /// <summary>The widget id the current press started on (null when none).</summary>
  public string? PressedId => pressedId;

  /// <summary>Takes ownership of the current press (drag sources).</summary>
  public void Capture(string id) => pressedId = id;

  /// <summary>Records a named rectangle so automated runs can point the mouse at it next frame.</summary>
  public void Anchor(string id, UiRect rect) => anchors[id] = rect;

  public bool TryGetAnchor(string id, out UiRect rect) => lastAnchors.TryGetValue(id, out rect);

  // ---- Drawing ----

  /// <summary>A filled box that blocks the mouse from reaching the game.</summary>
  public void Panel(UiRect rect, Color? fill = null, Color? border = null)
  {
    blocking.Add(rect);
    Box(rect.Inset(-6), new Color(2, 5, 13, 118), null, 4);
    Box(rect, fill ?? Theme.PanelFill, null, Theme.Rounding);
    Frame(rect, border ?? Theme.Brass);
  }

  // Light catches the raised brass corners, leaving a fine, dark centre border.
  public void Frame(UiRect r, Color? edge = null)
  {
    var c = edge ?? Theme.Brass;
    Outline(r, Gfx.A(c, 0.6f), 1.5f, 2f);
    Outline(r.Inset(4f), Gfx.A(c, 0.23f), 1f, 1f);
    float length = MathF.Min(18f, r.Height * 0.24f);
    for (int i = 0; i < 4; i++)
    {
      int sx = (i & 1) == 0 ? 1 : -1;
      int sy = (i & 2) == 0 ? 1 : -1;
      var p = new Vector2(sx > 0 ? r.X : r.Right, sy > 0 ? r.Y : r.Bottom);
      Line(p, p + new Vector2(sx * length, 0), 2f, c);
      Line(p, p + new Vector2(0, sy * length), 2f, c);
      Diamond(p, length * 0.23f, Theme.Text, c);
    }
  }

  public void Flourish(Vector2 center, float width, Color c)
  {
    Line(center - Vector2.UnitX * width / 2, center + Vector2.UnitX * width / 2, 1, Gfx.A(c, 0.7f));
    Diamond(center, 8, Theme.PanelFill, c);
    Diamond(center, 3.5f, Theme.Accent);
    Diamond(center - Vector2.UnitX * 21, 3, c);
    Diamond(center + Vector2.UnitX * 21, 3, c);
  }

  /// <summary>A decorative box; does not block the mouse.</summary>
  public void Box(UiRect rect, Color fill, Color? border = null, float rounding = 0f, float thickness = -1f)
  {
    var position = rect.Position * Scale;
    var size = rect.Size * Scale;
    if (border is Color outline)
      shapes.DrawRectangle(position, size, fill, outline, (thickness < 0 ? Theme.BorderThickness : thickness) * Scale, rounding * Scale);
    else
      shapes.FillRectangle(position, size, fill, rounding * Scale);
  }

  public void Outline(UiRect rect, Color color, float thickness = 1.5f, float rounding = 0f) =>
    shapes.BorderRectangle(rect.Position * Scale, rect.Size * Scale, color, thickness * Scale, rounding * Scale);

  public void Line(Vector2 a, Vector2 b, float thickness, Color color) => shapes.FillLine(a * Scale, b * Scale, thickness * 0.5f * Scale, color);

  public void Circle(Vector2 center, float radius, Color fill) => shapes.FillCircle(center * Scale, radius * Scale, fill);

  public void Circle(Vector2 center, float radius, Color fill, Color border, float thickness = 1.5f) =>
    shapes.DrawCircle(center * Scale, radius * Scale, fill, border, thickness * Scale);

  public void Ring(Vector2 center, float radius, Color color, float thickness = 1.5f) =>
    shapes.BorderCircle(center * Scale, radius * Scale, color, thickness * Scale);

  /// <summary>A pie slice from <paramref name="from"/> to <paramref name="to"/> radians (0 = right, clockwise).</summary>
  public void Pie(Vector2 center, float radius, float from, float to, Color fill)
  {
    if (to - from <= 0.001f) return;
    if (to - from >= MathF.Tau - 0.001f)
    {
      Circle(center, radius, fill);
      return;
    }
    float r = radius * Scale;
    shapes.FillRing(center * Scale, from, to, r * 0.5f + 1f, r, fill);
  }

  public void Diamond(Vector2 center, float radius, Color fill, Color? border = null)
  {
    float side = radius * 1.4142f * Scale;
    var size = new Vector2(side, side);
    var position = center * Scale - size * 0.5f;
    if (border is Color b) shapes.DrawRectangle(position, size, fill, b, 1.5f * Scale, 0f, MathF.PI * 0.25f);
    else shapes.FillRectangle(position, size, fill, 0f, MathF.PI * 0.25f);
  }

  /// <summary>A horizontal bar filled to <paramref name="fraction"/>.</summary>
  public void Bar(UiRect rect, float fraction, Color fill, Color? back = null, Color? border = null)
  {
    Box(rect, back ?? Palette.BarBack, border, 2f);
    fraction = Math.Clamp(fraction, 0f, 1f);
    if (fraction > 0f) Box(rect with { Width = rect.Width * fraction }, fill, null, 2f);
  }

  // ---- Text ----

  public Vector2 MeasureText(string text, float size = 18f) => Font(size).MeasureString(text) / Scale;

  /// <summary>Height of one line of text of this size, in UI units.</summary>
  public float LineHeight(float size) => MathF.Round(size * 1.3f);

  /// <summary>Draws text with its top-left corner at <paramref name="position"/>; returns its size.</summary>
  public Vector2 Text(string text, Vector2 position, float size = 18f, Color? color = null)
  {
    var font = Font(size);
    var pixel = position * Scale;
    shapes.DrawString(font, text, new Vector2(MathF.Round(pixel.X), MathF.Round(pixel.Y)), color ?? Theme.Text);
    return font.MeasureString(text) / Scale;
  }

  /// <summary>Text with a dark drop shadow, readable over the world.</summary>
  public Vector2 TextShadow(string text, Vector2 position, float size = 18f, Color? color = null, float alpha = 1f)
  {
    float offset = MathF.Max(1f, size * 0.07f);
    Text(text, position + new Vector2(offset, offset), size, Color.Black * (0.85f * alpha));
    return Text(text, position, size, (color ?? Theme.Text) * alpha);
  }

  /// <summary>Draws text centred in <paramref name="rect"/>.</summary>
  public void TextCentered(string text, UiRect rect, float size = 18f, Color? color = null)
  {
    var measured = MeasureText(text, size);
    Text(text, rect.Center - measured * 0.5f, size, color);
  }

  /// <summary>Text centred horizontally on <paramref name="x"/> with its top at <paramref name="y"/>, shadowed.</summary>
  public Vector2 TextCenteredShadow(string text, float x, float y, float size, Color color, float alpha = 1f)
  {
    var measured = MeasureText(text, size);
    TextShadow(text, new Vector2(x - measured.X * 0.5f, y), size, color, alpha);
    return measured;
  }

  /// <summary>Text with its top-right corner at <paramref name="position"/>.</summary>
  public Vector2 TextRight(string text, Vector2 position, float size = 18f, Color? color = null)
  {
    var measured = MeasureText(text, size);
    Text(text, position - new Vector2(measured.X, 0f), size, color);
    return measured;
  }

  /// <summary>Lines of <paramref name="text"/> wrapped to <paramref name="width"/> UI units (cached).</summary>
  public string[] Wrap(string text, float width, float size)
  {
    var key = (text, (int)width, (int)(size * 10f));
    if (wrapCache.TryGetValue(key, out var lines)) return lines;
    if (wrapCache.Count > 4096) wrapCache.Clear();
    lines = WrapUncached(text, width, size);
    wrapCache[key] = lines;
    return lines;
  }

  private string[] WrapUncached(string text, float width, float size)
  {
    wrapLines.Clear();
    foreach (string paragraph in text.Split('\n'))
    {
      wrapBuilder.Clear();
      foreach (string word in paragraph.Split(' '))
      {
        if (word.Length == 0) continue;
        int before = wrapBuilder.Length;
        if (before > 0) wrapBuilder.Append(' ');
        wrapBuilder.Append(word);
        if (before > 0 && MeasureText(wrapBuilder.ToString(), size).X > width)
        {
          wrapBuilder.Length = before;
          wrapLines.Add(wrapBuilder.ToString());
          wrapBuilder.Clear();
          wrapBuilder.Append(word);
        }
      }
      wrapLines.Add(wrapBuilder.ToString());
    }
    return wrapLines.ToArray();
  }

  /// <summary>Word-wrapped text; returns the height used.</summary>
  public float Paragraph(string text, Vector2 position, float width, float size = 17f, Color? color = null, float lineSpacing = 1.3f)
  {
    var lines = Wrap(text, width, size);
    float line = MathF.Round(size * lineSpacing);
    for (int i = 0; i < lines.Length; i++) Text(lines[i], position + new Vector2(0f, i * line), size, color);
    return lines.Length * line;
  }

  /// <summary>Height <see cref="Paragraph"/> would use.</summary>
  public float ParagraphHeight(string text, float width, float size = 17f, float lineSpacing = 1.3f) =>
    Wrap(text, width, size).Length * MathF.Round(size * lineSpacing);

  // ---- Widgets ----

  /// <summary>A push button. True on the frame the mouse is released over it after pressing it.</summary>
  /// <param name="id">Identifies the button across frames; defaults to the label.</param>
  public bool Button(string label, UiRect rect, float textSize = 18f, bool enabled = true, string? id = null, Color? accent = null)
  {
    id ??= label;
    blocking.Add(rect);
    bool hovered = enabled && Hovered(rect);
    if (hovered && pointer.Pressed) pressedId = id;
    bool held = pressedId == id;
    bool clicked = held && hovered && pointer.Released;
    if (clicked) sounds.Click();

    var fill = !enabled ? Theme.ButtonDisabled
      : held && hovered ? Theme.ButtonPressed
      : hovered ? Theme.ButtonHover
      : Theme.ButtonFill;
    var border = hovered ? Theme.Accent : accent ?? Theme.ButtonBorder;
    if (enabled && accent.HasValue && !held) fill = Gfx.Lerp(fill, accent.Value, hovered ? 0.28f : 0.17f);
    Box(rect, fill, enabled ? border : Theme.TextFaint * 0.55f, Theme.Rounding, hovered ? 2 : 1.2f);
    if (enabled && rect.Height >= 34)
    {
      Box(new UiRect(rect.X + 2, rect.Y + 2, rect.Width - 4, rect.Height * 0.42f), new Color(200, 239, 251, 12));
      Line(rect.Position + new Vector2(2, 2), new Vector2(rect.Right - 2, rect.Y + 2), 1f, Gfx.A(Theme.Text, 0.24f));
      if (rect.Width >= 210 && rect.Height >= 44)
      {
        Diamond(new Vector2(rect.X + 17, rect.Center.Y), 4, hovered ? Theme.Accent : Theme.Brass);
        Diamond(new Vector2(rect.Right - 17, rect.Center.Y), 4, hovered ? Theme.Accent : Theme.Brass);
      }
    }
    TextCentered(label, rect, textSize, enabled ? Theme.Text : Theme.TextFaint);
    return clicked;
  }

  /// <summary>A labelled on/off switch. Returns true when clicked (the caller flips the value).</summary>
  public bool Toggle(string label, bool value, UiRect rect, string? id = null, float textSize = 18f)
  {
    bool clicked = Clickable(rect, id ?? label, out bool hovered, out _);
    if (hovered) Box(rect, Gfx.A(Theme.ButtonHover, 0.6f), null, Theme.Rounding);
    var track = new UiRect(rect.Right - 66f, rect.Center.Y - 14f, 54f, 28f);
    Box(track, value ? Gfx.A(Theme.Accent, 0.85f) : Theme.ButtonDisabled, Theme.ButtonBorder, 14f);
    float knobX = value ? track.Right - 14f : track.X + 14f;
    Circle(new Vector2(knobX, track.Center.Y), 10f, Theme.Text);
    var measured = MeasureText(label, textSize);
    Text(label, new Vector2(rect.X + 12f, rect.Center.Y - measured.Y * 0.5f), textSize, Theme.Text);
    return clicked;
  }

  /// <summary>Shows a tooltip near <paramref name="anchor"/> after everything else this frame.</summary>
  public void Tooltip(UiRect anchor, string title, string? body, Color? accent = null, string? subtitle = null, string? footer = null)
  {
    tooltipAnchor = anchor;
    tooltipTitle = title;
    tooltipBody = body;
    tooltipSubtitle = subtitle;
    tooltipFooter = footer;
    tooltipAccent = accent ?? Theme.Accent;
  }

  private void DrawTooltip()
  {
    const float width = 400f, pad = 14f, titleSize = 21f, bodySize = 17f, smallSize = 15f;
    float inner = width - pad * 2;
    float height = pad + LineHeight(titleSize);
    if (tooltipSubtitle != null) height += ParagraphHeight(tooltipSubtitle, inner, smallSize) + 2f;
    if (tooltipBody != null) height += 8f + ParagraphHeight(tooltipBody, inner, bodySize);
    if (tooltipFooter != null) height += 8f + ParagraphHeight(tooltipFooter, inner, smallSize);
    height += pad;

    // Prefer above the anchor, then below, then beside; always inside the frame.
    float x = tooltipAnchor.Center.X - width * 0.5f;
    float y = tooltipAnchor.Y - height - 10f;
    if (y < 8f) y = tooltipAnchor.Bottom + 10f;
    if (y + height > Size.Y - 8f)
    {
      y = Math.Clamp(tooltipAnchor.Center.Y - height * 0.5f, 8f, MathF.Max(8f, Size.Y - height - 8f));
      x = tooltipAnchor.Right + 12f;
      if (x + width > Size.X - 8f) x = tooltipAnchor.X - width - 12f;
    }
    x = Math.Clamp(x, 8f, MathF.Max(8f, Size.X - width - 8f));
    var rect = new UiRect(x, y, width, height);
    Box(rect, new Color(10, 13, 19, 248), tooltipAccent, 6f, 2f);

    float cy = y + pad;
    Text(tooltipTitle!, new Vector2(x + pad, cy), titleSize, tooltipAccent);
    cy += LineHeight(titleSize);
    if (tooltipSubtitle != null) cy += Paragraph(tooltipSubtitle, new Vector2(x + pad, cy), inner, smallSize, Theme.TextDim) + 2f;
    if (tooltipBody != null) cy += 8f + Paragraph(tooltipBody, new Vector2(x + pad, cy + 8f), inner, bodySize, Theme.Text);
    if (tooltipFooter != null) Paragraph(tooltipFooter, new Vector2(x + pad, cy + 8f), inner, smallSize, Theme.TextDim);
  }

  private DynamicSpriteFont Font(float size) => (size >= 23f ? display : fonts).GetFont(MathF.Max(1f, MathF.Round(size * Scale)));
}
