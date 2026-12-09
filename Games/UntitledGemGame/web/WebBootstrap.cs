using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace UntitledGemGame.Web;

// Glue between the game and the host page (wwwroot/index.html, globalThis.btb).
[SupportedOSPlatform("browser")]
internal static partial class WebBootstrap
{
  // Counts browser frames. Fixed-step catch-up can run several updates per frame.
  public static long FrameIndex { get; private set; }

  public static int CanvasWidth => Math.Max(1, CanvasPixelWidth());
  public static int CanvasHeight => Math.Max(1, CanvasPixelHeight());

  // Browsers block audio until the player clicks or presses a key.
  public static bool AudioActivated => audioActivated || (audioActivated = HostAudioActivated());
  private static bool audioActivated;

  // Files the game writes that must survive a reload, by localStorage key.
  private static readonly Dictionary<string, string> paths = new()
  {
    ["progress"] = GameSaveStore.DefaultPath,
    ["backup"] = GameSaveStore.DefaultPath + ".bak",
    ["settings"] = GameMain.GetPath("Settings.json")
  };
  private static readonly Dictionary<string, string> saved = new();
  private static DateTime lastPersist;
  private static bool persistHooked;

  /// <summary>
  /// Makes Gum read its project files through <see cref="JapeFramework.TitleFiles"/>. Gum would
  /// otherwise install its own hook on MonoGame's asset stream, which cannot be read in pieces.
  /// </summary>
  public static void InstallGumFiles()
  {
    ToolsUtilities.FileManager.CustomGetStreamFromFile = fileName =>
    {
      if (!ToolsUtilities.FileManager.IsRelative(fileName))
        fileName = ToolsUtilities.FileManager.MakeRelative(fileName, ToolsUtilities.FileManager.ExeLocation, preserveCase: true);
      if (fileName.StartsWith("./", StringComparison.Ordinal)) fileName = fileName[2..];
      return JapeFramework.TitleFiles.OpenStream(fileName.TrimStart('/'));
    };
  }

  public static void RestoreSaves()
  {
    foreach (var entry in paths)
    {
      string value = StorageRead(entry.Key);
      if (value == null) continue;
      string directory = Path.GetDirectoryName(entry.Value);
      if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
      File.WriteAllText(entry.Value, value);
      saved[entry.Key] = value;
    }
  }

  // Called once per drawn frame.
  public static void EndFrame()
  {
    FrameIndex++;
    if (!persistHooked)
    {
      persistHooked = true;
      // Flush the newest save when the tab is hidden or closed.
      OnPageHide(() =>
      {
        Screens.UntitledGemGameGameScreen.Instance?.SaveProgress();
        Persist();
      });
    }
    if (loadingChanged)
    {
      loadingChanged = false;
      ShowLoading(LoadingMessage, LoadingProgress);
    }
    var now = DateTime.UtcNow;
    if ((now - lastPersist).TotalSeconds < 1) return;
    lastPersist = now;
    Persist();
  }

  public static void Persist()
  {
    foreach (var entry in paths)
    {
      string value = File.Exists(entry.Value) ? File.ReadAllText(entry.Value) : null;
      if (saved.GetValueOrDefault(entry.Key) == value) continue;
      if (StorageWrite(entry.Key, value)) saved[entry.Key] = value;
    }
  }

  public static string LoadingMessage { get; private set; }
  public static double LoadingProgress { get; private set; }
  private static bool loadingChanged;

  // A null message hides the page's loading panel.
  public static void SetLoading(string message, double progress = 0)
  {
    progress = Math.Clamp(progress, 0, 1);
    if (message == LoadingMessage && progress == LoadingProgress) return;
    LoadingMessage = message;
    LoadingProgress = progress;
    loadingChanged = true;
  }

  /// <summary>Opens a link in a new tab. Call it soon after a click, or the browser blocks the tab.</summary>
  [JSImport("globalThis.btb.openUrl")]
  public static partial void OpenUrl(string url);

  [JSImport("globalThis.btb.canvasWidth")]
  private static partial int CanvasPixelWidth();

  [JSImport("globalThis.btb.canvasHeight")]
  private static partial int CanvasPixelHeight();

  [JSImport("globalThis.btb.audioActivated")]
  private static partial bool HostAudioActivated();

  [JSImport("globalThis.btb.storageRead")]
  private static partial string StorageRead(string key);

  [JSImport("globalThis.btb.storageWrite")]
  private static partial bool StorageWrite(string key, string value);

  [JSImport("globalThis.btb.loading")]
  private static partial void ShowLoading(string message, double progress);

  [JSImport("globalThis.btb.onPageHide")]
  private static partial void OnPageHide([JSMarshalAs<JSType.Function>] Action callback);
}
