using System;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using LabGame.Client;

namespace LabGame.Web;

/// <summary>Glue between the game and the host page (wwwroot/index.html, <c>globalThis.labgame</c>).</summary>
[SupportedOSPlatform("browser")]
internal static partial class WebBootstrap
{
  /// <summary>Files under <see cref="UserFiles.Directory"/> that survive a reload, each in its own localStorage entry.</summary>
  private static readonly string[] PersistedFiles = [ClientSettings.FileName];

  /// <summary>Canvas size in device pixels, for the first back buffer. MonoGame follows later resizes.</summary>
  public static int CanvasWidth => Math.Max(1, CanvasPixelWidth());
  public static int CanvasHeight => Math.Max(1, CanvasPixelHeight());

  /// <summary>Copies the saved files from localStorage into the virtual file system. Call before reading settings.</summary>
  public static void RestoreUserFiles()
  {
    foreach (string name in PersistedFiles)
    {
      string? text = StorageRead(name);
      if (text == null) continue;
      try
      {
        Directory.CreateDirectory(UserFiles.Directory);
        File.WriteAllText(UserFiles.PathOf(name), text);
      }
      catch (IOException e)
      {
        Console.WriteLine($"Could not restore {name}: {e.Message}");
      }
    }
  }

  /// <summary>Stores a file the game just wrote so it is there after a reload.</summary>
  public static void Mirror(string name, string text)
  {
    if (!StorageWrite(name, text)) Console.WriteLine($"Could not store {name} in the browser.");
  }

  /// <summary>
  /// Launch options from the page address: <c>?relay=URL</c>, <c>?join=CODE</c>, <c>?host</c>,
  /// <c>?stress=3000,1000</c>, <c>?zoom=3600</c>; a run straight into an encounter with
  /// <c>?encounter=legion&amp;act=3&amp;room=4&amp;players=4&amp;bot&amp;profile</c> (<c>layout=</c> too).
  /// </summary>
  public static string[] LaunchArguments()
  {
    var args = new System.Collections.Generic.List<string>();
    bool encounter = false;
    string search = PageQuery() ?? "";
    foreach (string part in search.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
    {
      int equals = part.IndexOf('=');
      string key = Uri.UnescapeDataString(equals < 0 ? part : part[..equals]);
      string value = equals < 0 ? "" : Uri.UnescapeDataString(part[(equals + 1)..].Replace('+', ' '));
      switch (key)
      {
        case "relay" when value.Length > 0: args.Add("--relay"); args.Add(value); break;
        case "join" when value.Length > 0: args.Add("--join"); args.Add(value); break;
        case "host": args.Add("--host"); break;
        // Stress mode: ?stress=3000,1000[,4] (enemies, projectiles, heroes); reports go to the console.
        case "stress" when value.Length > 0: args.Add("--stress"); args.Add(value); args.Add("--window"); break;
        case "zoom" when value.Length > 0: args.Add("--zoom"); args.Add(value); break;
        // Straight into an encounter (horde playtests and measurements): ?encounter=legion&act=3&room=4.
        case "encounter" when value.Length > 0: args.Add("--encounter"); args.Add(value); encounter = true; break;
        case "act" when value.Length > 0: args.Add("--act"); args.Add(value); break;
        case "room" when value.Length > 0: args.Add("--room"); args.Add(value); break;
        case "layout" when value.Length > 0: args.Add("--layout"); args.Add(value); break;
        case "players" when value.Length > 0: args.Add("--players"); args.Add(value); break;
        case "seed" when value.Length > 0: args.Add("--seed"); args.Add(value); break;
        // A bot plays the local hero (watch mode); ?profile prints the per-frame CPU report.
        case "bot": args.Add("--bot"); break;
        case "profile": args.Add("--profile"); break;
      }
    }
    // A solo encounter starts at once (hosting with ?host&encounter= starts it from the lobby).
    if (encounter && !args.Contains("--host")) { args.Add("--start"); args.Add("run"); }
    return args.ToArray();
  }

  /// <summary>The page's deploy-time relay (<c>globalThis.labgame.relayUrl</c>), or null.</summary>
  public static string? DeployedRelayUrl() => RelayUrl();

  /// <summary>Copies text with the page's clipboard API; false when the browser refuses outright.</summary>
  public static bool CopyText(string text) => Copy(text);

  /// <summary>Asks the page for the clipboard text (answered later through <see cref="TakePasted"/>).</summary>
  public static void RequestPaste() => AskPaste();

  public static string? TakePasted() => Pasted();

  [JSImport("globalThis.labgame.pageQuery")]
  private static partial string? PageQuery();

  [JSImport("globalThis.labgame.relayUrlSetting")]
  private static partial string? RelayUrl();

  [JSImport("globalThis.labgame.copyText")]
  private static partial bool Copy(string text);

  [JSImport("globalThis.labgame.requestPaste")]
  private static partial void AskPaste();

  [JSImport("globalThis.labgame.takePasted")]
  private static partial string? Pasted();

  [JSImport("globalThis.labgame.canvasWidth")]
  private static partial int CanvasPixelWidth();

  [JSImport("globalThis.labgame.canvasHeight")]
  private static partial int CanvasPixelHeight();

  [JSImport("globalThis.labgame.storageRead")]
  private static partial string? StorageRead(string key);

  [JSImport("globalThis.labgame.storageWrite")]
  private static partial bool StorageWrite(string key, string value);
}
