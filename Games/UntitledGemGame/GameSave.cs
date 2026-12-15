using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace UntitledGemGame
{
  public sealed class GameSave
  {
    [JsonRequired] public int Version { get; set; } = 1;
    [JsonRequired] public Dictionary<string, int> Upgrades { get; set; } = new();
    [JsonRequired] public Dictionary<string, int> Abilities { get; set; } = new();
    [JsonRequired] public Dictionary<string, int> Meta { get; set; } = new();
    [JsonRequired] public ulong RedGems { get; set; }
    [JsonRequired] public ulong BlueGems { get; set; }
    [JsonRequired] public ulong PurpleGems { get; set; }
    [JsonRequired] public ulong RedGemsEarnedThisRun { get; set; }
    [JsonRequired] public ShipyardModules Modules { get; set; } = new();
    [JsonRequired] public SignalProgression Signals { get; set; } = new();
    public WeaponryLoadout Weapons { get; set; } = new();
    [JsonRequired] public HashSet<string> HarvesterUnlockAchievements { get; set; } = new();
    public ulong AbilityPointsPurchased { get; set; }
    public ulong CoreShards { get; set; }
    public ulong CoreExtractions { get; set; }
    public bool EscapedThisRun { get; set; }
    // The demo's ending has been shown (GameScreen.DemoEnd); it shows once per save.
    public bool DemoEndShown { get; set; }
    // The prestige ladder (PrestigeProgression): every point ever earned, this run's
    // unpaid points, the echo remembered from earlier loops and this run's best progress.
    public ulong PrestigePointsEarned { get; set; }
    public ulong PendingPrestigePoints { get; set; }
    public double PrestigeEcho { get; set; }
    public double BestPrestigeProgress { get; set; }
    public int CoreDrillTunnels { get; set; }
    public int CoreFractures { get; set; }
    public double ShellDamage { get; set; }
    public Dictionary<string, double> DamageThisRun { get; set; } = new();
    public Dictionary<string, double> CollectionThisRun { get; set; } = new();
    public Dictionary<string, double> CollectionMethodsThisRun { get; set; } = new();
    public bool HasOpenedUpgrades { get; set; }
    public bool CreatedInitialGems { get; set; }
    public int? ActiveGemCount { get; set; }
    public List<string> EquippedAbilities { get; set; } = new();
    public TitleShip Title { get; set; }
  }

  // How the home base looked when saved. The title screen flies this ship at this zoom,
  // so Continue picks up the flight without a jump.
  public sealed class TitleShip
  {
    public const float DefaultCameraZoomScale = 3.5f;
    public float CameraZoomScale { get; set; } = DefaultCameraZoomScale;
    public float HullScale { get; set; } = 1f;
    public bool MiningLaser { get; set; }
    public bool ArcHarpoon { get; set; }
    public bool RocketPods { get; set; }
    public bool Railgun { get; set; }
    public bool FlakBattery { get; set; }
    public int? LaserSlot { get; set; }
    public int? HarpoonSlot { get; set; }
    public int? RocketSlot { get; set; }
    public int? RailgunSlot { get; set; }
    public int? FlakSlot { get; set; }
  }

  [JsonSourceGenerationOptions(WriteIndented = true)]
  [JsonSerializable(typeof(GameSave))]
  internal partial class GameSaveContext : JsonSerializerContext { }

  public sealed class GameSaveStore
  {
    // The folder under the user's local application data that holds the save and the logs.
    // Steam Auto-Cloud is configured with this name; see "Cloud saves" in Platform/README.md.
    public const string DataFolder = "BeyondTheBelt";
#if WEB
    public static string DefaultPath => "/saves/progress.json";
#else
    // Capture sessions stage throwaway saves and recorded runs keep their own; never touch the player's progress.
    public static string DefaultPath => Capture.CaptureSession.Active ? Capture.CaptureSession.SavePath
      : Capture.RunRecording.Active ? Capture.RunRecording.SavePath
      : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        DataFolder, "progress.json");
#endif

    public string SavePath { get; }
    public bool CanSave { get; private set; } = true;
    public string Error { get; private set; }
    private bool preserveBackup;

    public GameSaveStore(string path) => SavePath = path;

    public GameSave Load()
    {
      CanSave = true;
      Error = null;
      preserveBackup = false;
      foreach (string path in new[] { SavePath, SavePath + ".bak" })
      {
        if (!File.Exists(path)) continue;
        try
        {
          string json = File.ReadAllText(path);
          using var document = JsonDocument.Parse(json);
          if (document.RootElement.ValueKind == JsonValueKind.Object
            && document.RootElement.TryGetProperty("Version", out var version)
            && version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int versionNumber) && versionNumber != 1)
          {
            // Check the version before decoding fields that a newer schema may have changed.
            CanSave = false;
            Error = Loc.N("This save needs a different game version. Progress saving is disabled.");
            Log.Error("Unsupported save version {Version} at {Path}; saving disabled", versionNumber, path);
            return null;
          }
          var save = JsonSerializer.Deserialize(json, GameSaveContext.Default.GameSave);
          if (save == null || save.Upgrades == null || save.Abilities == null || save.Meta == null
            || save.EquippedAbilities == null || save.Signals == null || save.Modules == null || save.HarvesterUnlockAchievements == null)
            throw new InvalidDataException("The save is missing progress data.");
          save.Signals.Validate();
          save.Modules.Validate();
          preserveBackup = path != SavePath;
          Log.Information("Loaded progress from {Path}", path);
          return save;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is InvalidDataException)
        {
          Log.Warning(e, "Could not load progress from {Path}", path);
        }
      }

      // Keep unreadable files available for recovery instead of overwriting them.
      CanSave = !File.Exists(SavePath) && !File.Exists(SavePath + ".bak");
      if (!CanSave)
        Error = Loc.N("Saved progress could not be loaded. Saving is disabled to protect your save files.");
      return null;
    }

    public bool Save(GameSave save)
    {
      if (!CanSave) return false;
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(SavePath))!);
        string temporaryPath = SavePath + ".tmp";
        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
          JsonSerializer.Serialize(stream, save, GameSaveContext.Default.GameSave);
          stream.Flush(flushToDisk: true);
        }

        // Keep the last complete save and replace the primary file atomically.
        if (File.Exists(SavePath) && !preserveBackup)
          File.Replace(temporaryPath, SavePath, SavePath + ".bak");
        else
          File.Move(temporaryPath, SavePath, overwrite: true);
        preserveBackup = false;
        Error = null;
        return true;
      }
      catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
      {
        Error = Loc.N("Progress could not be saved. Check disk space and folder permissions.");
        Log.Error(e, "Could not save progress to {Path}", SavePath);
        return false;
      }
    }
  }
}
