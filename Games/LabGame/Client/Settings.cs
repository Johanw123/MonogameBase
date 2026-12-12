using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LabGame.Client;

/// <summary>Player preferences. Saved as "key=value" lines through <see cref="UserFiles"/>.</summary>
public sealed class ClientSettings
{
  public const string FileName = "settings.txt";

  /// <summary>Abilities cast when their key goes down; otherwise on release (aim while held).</summary>
  public bool CastOnPress;
  public bool DamageNumbers = true;
  public bool SoundEffects = true;
  public bool ScreenShake = true;
  public bool Bloom = true;
  public bool ShowFps;
  public string PlayerName = "Player";
  /// <summary>The controls card was shown at the start of a run (and dismissed).</summary>
  public bool SeenControls;
  /// <summary>The control scheme (rebindable in Settings).</summary>
  public Bindings Bindings = Bindings.Default;
  /// <summary>How much of the world the view shows: world units across the screen (mouse wheel, Settings).</summary>
  public float Zoom = DefaultZoom;

  public const float DefaultZoom = 2800f, MinZoom = 2400f, MaxZoom = 4000f;

  public static float ClampZoom(float zoom) => float.IsFinite(zoom) ? Math.Clamp(zoom, MinZoom, MaxZoom) : DefaultZoom;

  public ClientSettings Clone() => (ClientSettings)MemberwiseClone();

  public string Serialize()
  {
    var sb = new StringBuilder();
    sb.Append("castOnPress=").Append(CastOnPress ? "1" : "0").Append('\n');
    sb.Append("damageNumbers=").Append(DamageNumbers ? "1" : "0").Append('\n');
    sb.Append("soundEffects=").Append(SoundEffects ? "1" : "0").Append('\n');
    sb.Append("screenShake=").Append(ScreenShake ? "1" : "0").Append('\n');
    sb.Append("bloom=").Append(Bloom ? "1" : "0").Append('\n');
    sb.Append("showFps=").Append(ShowFps ? "1" : "0").Append('\n');
    sb.Append("playerName=").Append(PlayerName.Replace('\n', ' ')).Append('\n');
    sb.Append("seenControls=").Append(SeenControls ? "1" : "0").Append('\n');
    sb.Append("zoom=").Append(((int)MathF.Round(Zoom)).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
    Bindings.Serialize(sb);
    return sb.ToString();
  }

  public static ClientSettings Parse(string text)
  {
    var s = new ClientSettings();
    var binds = new Dictionary<string, string>();
    foreach (string raw in text.Split('\n'))
    {
      int eq = raw.IndexOf('=');
      if (eq <= 0) continue;
      string key = raw[..eq].Trim();
      string value = raw[(eq + 1)..].Trim();
      bool flag = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
      switch (key)
      {
        case "castOnPress": s.CastOnPress = flag; break;
        case "damageNumbers": s.DamageNumbers = flag; break;
        case "soundEffects": s.SoundEffects = flag; break;
        case "screenShake": s.ScreenShake = flag; break;
        case "bloom": s.Bloom = flag; break;
        case "showFps": s.ShowFps = flag; break;
        case "playerName" when value.Length > 0: s.PlayerName = value.Length > 24 ? value[..24] : value; break;
        case "seenControls": s.SeenControls = flag; break;
        case "zoom" when float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float zoom):
          s.Zoom = ClampZoom(zoom);
          break;
        default:
          if (key.StartsWith("bind.", StringComparison.Ordinal)) binds[key] = value;
          break;
      }
    }
    s.Bindings = Bindings.Parse(binds);
    return s;
  }

  public static ClientSettings Load()
  {
    string? text = UserFiles.ReadText(FileName);
    return text != null ? Parse(text) : new ClientSettings();
  }

  public void Save() => UserFiles.WriteText(FileName, Serialize());
}

/// <summary>
/// Small text files the game keeps between sessions. Desktop: the user's config folder.
/// Browser: the WebAssembly virtual file system, mirrored to <c>localStorage</c> by
/// web/WebBootstrap.cs (restored at start-up, written on every save).
/// </summary>
public static class UserFiles
{
  /// <summary>Automated runs never read or write user files, so they do not depend on the machine.</summary>
  public static bool Disabled { get; set; }

  /// <summary>A folder to use instead of the usual one (--settings-dir, for tests).</summary>
  public static string? DirectoryOverride { get; set; }

  public static string Directory
  {
    get
    {
      if (DirectoryOverride != null) return DirectoryOverride;
#if WEB
      return "/labgame";
#else
      string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
      if (string.IsNullOrEmpty(root)) root = AppContext.BaseDirectory;
      return Path.Combine(root, "LabGame");
#endif
    }
  }

  public static string PathOf(string name) => Path.Combine(Directory, name);

  public static string? ReadText(string name)
  {
    if (Disabled) return null;
    try
    {
      string path = PathOf(name);
      return File.Exists(path) ? File.ReadAllText(path) : null;
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      Console.WriteLine($"Could not read {name}: {e.Message}");
      return null;
    }
  }

  public static void WriteText(string name, string text)
  {
    if (Disabled) return;
    try
    {
      System.IO.Directory.CreateDirectory(Directory);
      File.WriteAllText(PathOf(name), text);
#if WEB
      Web.WebBootstrap.Mirror(name, text);
#endif
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
    {
      Console.WriteLine($"Could not save {name}: {e.Message}");
    }
  }
}
