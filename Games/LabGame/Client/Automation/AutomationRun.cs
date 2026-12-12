#if !WEB
using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LabGame.Client.Automation;

/// <summary>
/// An automated run (--frames/--screenshot, or --capture): a fixed 1/60 s per frame and every
/// frame rendered offscreen at the requested size, then shown scaled in the window. The window
/// is an ordinary one on the desktop session (that is how UntitledGemGame's capture mode gets
/// its GL context too); rendering offscreen keeps screenshots independent of what the window
/// manager allows. Scripted runs take input from an <see cref="InputScript"/>; captures from
/// <see cref="CaptureDirector"/>.
/// </summary>
public sealed class AutomationRun : IDisposable
{
  public const double FrameSeconds = 1.0 / 60.0;

  private readonly InputScript? script;
  private readonly string? screenshotPath;
  private readonly int frames;
  private SpriteBatch? blit;

  public AutomationRun(LaunchOptions options, InputScript? script)
  {
    this.script = script;
    frames = options.Frames;
    screenshotPath = options.ScreenshotPath is { } path ? Path.GetFullPath(path) : null;
    FrameSize = new Point(options.Width, options.Height);
  }

  public Point FrameSize { get; }

  /// <summary>Updates run so far.</summary>
  public int Frame { get; private set; }

  /// <summary>Scripted runs: all frames have been updated; the next draw finishes the run.</summary>
  public bool UpdatesDone => script != null && Frame >= frames;

  public bool Finished { get; private set; }

  public RenderTarget2D? Target { get; private set; }

  /// <summary>The scripted device input for the next update (counts the frame).</summary>
  public DeviceInput NextInput()
  {
    var input = script?.At(Frame) ?? default;
    Frame++;
    return input;
  }

  /// <summary>Counts a frame whose input came from elsewhere (captures).</summary>
  public void CountFrame() => Frame++;

  public void BeginDraw(GraphicsDevice device)
  {
    if (Target == null || Target.IsDisposed)
      Target = new RenderTarget2D(device, FrameSize.X, FrameSize.Y, false, SurfaceFormat.Color, DepthFormat.None);
    device.SetRenderTarget(Target);
  }

  /// <summary>Shows the frame in the window; for scripted runs after the last update, saves it and reports.</summary>
  /// <returns>True when a scripted run is over and the game should exit.</returns>
  public bool EndDraw(GraphicsDevice device, long tick)
  {
    var target = Target ?? throw new InvalidOperationException("EndDraw without BeginDraw.");
    device.SetRenderTarget(null);
    device.Clear(Color.Black);
    var window = device.Viewport.Bounds;
    float scale = MathF.Min(window.Width / (float)target.Width, window.Height / (float)target.Height);
    var size = new Point((int)(target.Width * scale), (int)(target.Height * scale));
    blit ??= new SpriteBatch(device);
    blit.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
    blit.Draw(target, new Rectangle((window.Width - size.X) / 2, (window.Height - size.Y) / 2, size.X, size.Y), Color.White);
    blit.End();

    if (!UpdatesDone || Finished) return Finished;
    Finished = true;
    if (screenshotPath != null) SavePng(target, screenshotPath);
    Console.WriteLine(FormattableString.Invariant(
      $"AUTOMATION DONE: {Frame} frames, tick {tick}, {target.Width}x{target.Height}{(screenshotPath != null ? " -> " + screenshotPath : "")}"));
    return true;
  }

  /// <summary>Saves the frame just drawn (call between <see cref="BeginDraw"/> and <see cref="EndDraw"/>'s blit, or after it).</summary>
  public void Save(string path)
  {
    var target = Target ?? throw new InvalidOperationException("Nothing drawn yet.");
    string full = Path.GetFullPath(path);
    SavePng(target, full);
    Console.WriteLine($"SAVED {target.Width}x{target.Height} -> {full}");
  }

  private static void SavePng(RenderTarget2D target, string path)
  {
    var pixels = new Color[target.Width * target.Height];
    target.GetData(pixels);
    // The image is opaque; drop whatever alpha blending left behind.
    for (int i = 0; i < pixels.Length; i++) pixels[i].A = 255;
    using var image = new Texture2D(target.GraphicsDevice, target.Width, target.Height, false, SurfaceFormat.Color);
    image.SetData(pixels);
    string? directory = Path.GetDirectoryName(path);
    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    string temporary = path + ".tmp";
    using (var stream = File.Create(temporary))
      image.SaveAsPng(stream, image.Width, image.Height);
    File.Move(temporary, path, overwrite: true);
  }

  public void Dispose()
  {
    Target?.Dispose();
    blit?.Dispose();
  }
}
#endif
