using System.Text.Json.Serialization;

public class Settings
{
  public int X { get; set; } = 0;
  public int Y { get; set; } = 0;
  public int Width { get; set; } = -1;
  public int Height { get; set; } = -1;
  public int? PopoutX { get; set; }
  public int? PopoutY { get; set; }
  public int PopoutWidth { get; set; } = 1280;
  public int PopoutHeight { get; set; } = 720;
  public bool IsFixedTimeStep { get; set; } = true;
  public bool IsVSync { get; set; } = true;
  public bool IsFullscreen { get; set; } = true;
  public bool IsBorderless { get; set; } = true;

  // Both sliders start in the middle. The mix is balanced there: see "Mix levels" in SoundDesign.md.
  public float MusicVolume { get; set; } = 0.5f;
  public float SfxVolume { get; set; } = 0.5f;

  // A GameLanguage code, or empty to follow the Steam game language (else the system's).
  public string Language { get; set; } = "";

  // Whether the HUD's Damage and Collection panels are open.
  public bool DamagePanelOpen { get; set; }
  public bool CollectionPanelOpen { get; set; }

  // Google Apps Script Web App URL for uploading playtest feedback to Google Sheets.
  public string FeedbackWebhookUrl { get; set; } = "";
}

[JsonSourceGenerationOptions(
     PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
     WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
internal partial class SettingsContext : JsonSerializerContext { }
