#if !WEB
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace LabGame.Client.Automation;

/// <summary>
/// Device input for automated runs, frame by frame. It feeds <see cref="InputSampler"/>
/// exactly like the real keyboard and mouse do.
/// </summary>
/// <remarks>
/// Script file format, one line per change, each line holding until the next:
/// <code>
/// # frame  mouseX mouseY  held keys and buttons
/// 0        960    300     W
/// 30       1300   540     W D LMB
/// 90       960    700     D1
/// </code>
/// Frames count from 0 and must increase. The mouse is in pixels of the rendered frame
/// (--size). Keys are MonoGame <see cref="Keys"/> names (W, A, S, D, D1 to D5, ...);
/// LMB, RMB and MMB are the mouse buttons. '#' starts a comment.
/// </remarks>
public sealed class InputScript
{
  private readonly List<(int Frame, DeviceInput Input)> steps = new();
  private int loopFrames;

  private InputScript() { }

  public static InputScript Load(string path)
  {
    var script = new InputScript();
    int lineNumber = 0;
    foreach (string raw in File.ReadLines(path))
    {
      lineNumber++;
      string line = raw.Split('#')[0].Trim();
      if (line.Length == 0) continue;
      string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
      if (tokens.Length < 3
        || !int.TryParse(tokens[0], NumberStyles.None, CultureInfo.InvariantCulture, out int frame)
        || !float.TryParse(tokens[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
        || !float.TryParse(tokens[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
        throw new ArgumentException($"{path}:{lineNumber}: expected '<frame> <mouseX> <mouseY> [keys...]'.");
      if (script.steps.Count > 0 && frame <= script.steps[^1].Frame)
        throw new ArgumentException($"{path}:{lineNumber}: frame {frame} does not come after frame {script.steps[^1].Frame}.");

      var keys = new List<Keys>();
      bool left = false, right = false, middle = false;
      for (int i = 3; i < tokens.Length; i++)
      {
        if (tokens[i].Equals("LMB", StringComparison.OrdinalIgnoreCase)) left = true;
        else if (tokens[i].Equals("RMB", StringComparison.OrdinalIgnoreCase)) right = true;
        else if (tokens[i].Equals("MMB", StringComparison.OrdinalIgnoreCase)) middle = true;
        else if (Enum.TryParse(tokens[i], ignoreCase: true, out Keys key) && !int.TryParse(tokens[i], out _)) keys.Add(key);
        else throw new ArgumentException($"{path}:{lineNumber}: '{tokens[i]}' is not a MonoGame key name, LMB, RMB or MMB.");
      }
      script.steps.Add((frame, new DeviceInput(new KeyboardState(keys.ToArray()), new Vector2(x, y), left, right, middle)));
    }
    if (script.steps.Count == 0) throw new ArgumentException($"{path} has no input lines.");
    return script;
  }

  /// <summary>
  /// The built-in script: walks a loop with WASD (one eighth turn every half second), the
  /// mouse circles the frame centre, LMB is held for the last 2/3 of every second, and
  /// keys 1 to 5 are held in turn for 1/3 s each with a pause after 5. It repeats every
  /// minute.
  /// </summary>
  public static InputScript Default(Point frameSize)
  {
    Keys[][] directions =
    [
      [Keys.W], [Keys.W, Keys.D], [Keys.D], [Keys.D, Keys.S],
      [Keys.S], [Keys.S, Keys.A], [Keys.A], [Keys.A, Keys.W],
    ];
    Keys[] abilities = [Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.D5];
    var center = new Vector2(frameSize.X, frameSize.Y) * 0.5f;
    float radius = frameSize.Y * 0.28f;

    var script = new InputScript();
    const int length = 60 * 60;
    for (int frame = 0; frame < length; frame++)
    {
      var keys = new List<Keys>(directions[frame / 30 % directions.Length]);
      int slot = frame / 20 % (abilities.Length + 1);
      if (slot > 0) keys.Add(abilities[slot - 1]);
      float angle = frame / 240f * MathF.Tau;
      var mouse = center + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle) * 0.8f);
      bool left = frame % 60 >= 20;
      script.steps.Add((frame, new DeviceInput(new KeyboardState(keys.ToArray()), mouse, left)));
    }
    script.loopFrames = length;
    return script;
  }

  /// <summary>The input held on <paramref name="frame"/>; before the first line, nothing.</summary>
  public DeviceInput At(int frame)
  {
    if (loopFrames > 0) frame %= loopFrames;
    int low = 0, high = steps.Count - 1, found = -1;
    while (low <= high)
    {
      int middle = (low + high) / 2;
      if (steps[middle].Frame <= frame) { found = middle; low = middle + 1; }
      else high = middle - 1;
    }
    return found < 0 ? default : steps[found].Input;
  }
}
#endif
