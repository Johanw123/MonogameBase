using System;
using LabGame.Net;

namespace LabGame.Client;

/// <summary>
/// Which relay online games use, decided in one place. In order: the <c>--relay</c> launch
/// option (in the browser the <c>?relay=</c> page query, read into the launch options); then a
/// deploy-time setting that needs no rebuild (desktop: the <c>LABGAME_RELAY</c> environment
/// variable; browser: <c>globalThis.labgame.relayUrl</c> in <c>wwwroot/index.html</c>); then
/// the development default, a relay on this machine.
/// </summary>
public static class RelayConfig
{
  /// <summary>
  /// Network compatibility of this build: hosts and joiners must match exactly, or joining fails
  /// with a version mismatch. Change it whenever the simulation or the online protocol changes.
  /// </summary>
  public const string GameVersion = "labgame-0.5";

  public const string DevelopmentDefault = "ws://localhost:8080/ws";
  public const string EnvironmentVariable = "LABGAME_RELAY";

  /// <summary>The relay URL and a few words on where it came from (shown on the host and join screens).</summary>
  public static (string Url, string Source) Resolve(LaunchOptions options)
  {
    if (!string.IsNullOrWhiteSpace(options.RelayUrl))
    {
#if WEB
      return (options.RelayUrl.Trim(), "from the page address");
#else
      return (options.RelayUrl.Trim(), "from --relay");
#endif
    }
#if WEB
    string? deployed = Web.WebBootstrap.DeployedRelayUrl();
    if (!string.IsNullOrWhiteSpace(deployed)) return (deployed.Trim(), "set by the page");
#else
    string? deployed = Environment.GetEnvironmentVariable(EnvironmentVariable);
    if (!string.IsNullOrWhiteSpace(deployed)) return (deployed.Trim(), "from " + EnvironmentVariable);
#endif
    return (DevelopmentDefault, "development default");
  }

  /// <summary>A transport factory for the relay, or null with the reason when the URL is malformed.</summary>
  public static RelayTransport? CreateTransport(string url, out string? error)
  {
    try
    {
      error = null;
      return new RelayTransport(RelayTransport.ParseUrl(url), new RelayTransportOptions { GameVersion = GameVersion });
    }
    catch (ArgumentException e)
    {
      error = e.Message;
      return null;
    }
  }

  /// <summary>
  /// Room codes as people type or paste them: letters only, upper case, at most five
  /// (spaces, dashes and anything else are dropped).
  /// </summary>
  public static string CleanCode(string text)
  {
    Span<char> buffer = stackalloc char[RoomCodeLength];
    int n = 0;
    foreach (char c in text)
    {
      if (n == RoomCodeLength) break;
      if (c is >= 'a' and <= 'z') buffer[n++] = (char)(c - 32);
      else if (c is >= 'A' and <= 'Z') buffer[n++] = c;
    }
    return new string(buffer[..n]);
  }

  public const int RoomCodeLength = RoomCode.Length;
}
