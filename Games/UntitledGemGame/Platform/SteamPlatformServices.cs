#if !WEB
using System;
using Steamworks;

namespace UntitledGemGame.Platform
{
  public sealed class SteamPlatformServices : IPlatformServices
  {
    // The Beyond the Belt Demo app. Used only when the game is started outside Steam: Steam
    // supplies the real App ID (demo or Playtest 5426850) through SteamAppId when it launches
    // the game, and a developer can set that variable too.
    private const uint AppId = 5734900;

    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private volatile bool _initialized;
    private SteamProgressBackend _progressBackend;
    private QueuedPlayerProgress _progress;
    public bool IsAvailable => _initialized;
    public string PlayerName { get; private set; } = string.Empty;
    public string GameLanguage { get; private set; } = string.Empty;
    public bool IsStoreOverlayAvailable => _initialized && SteamUtils.IsOverlayEnabled();
    public IStatsService Stats => _progress;
    public IAchievementService Achievements => _progress;

    private SteamPlatformServices() { }

    // Call before constructing GameMain so the overlay can hook the renderer.
    public static IPlatformServices Start(out bool restartRequested)
    {
      restartRequested = false;
      if (Demo.DisableSteam)
      {
        Console.WriteLine("[Steam] Disabled in Demo.cs; using local services.");
        return LocalPlatformServices.Instance;
      }

      var environmentAppId = Environment.GetEnvironmentVariable("SteamAppId");
      var appId = AppId;
      if (!string.IsNullOrWhiteSpace(environmentAppId) &&
          (!uint.TryParse(environmentAppId, out appId) || appId == 0))
      {
        Console.WriteLine("[Steam] Invalid SteamAppId; continuing without Steam.");
        return LocalPlatformServices.Instance;
      }

      if (appId == 0)
      {
        Console.WriteLine("[Steam] No App ID configured; continuing without Steam.");
        return LocalPlatformServices.Instance;
      }

      var service = new SteamPlatformServices();
      try
      {
        // Steam supplies SteamAppId when launching the game. A developer may
        // also set it explicitly to run locally without a Steam relaunch.
        if (string.IsNullOrWhiteSpace(environmentAppId) &&
            SteamAPI.RestartAppIfNecessary(new AppId_t(appId)))
        {
          restartRequested = true;
          Console.WriteLine("[Steam] Relaunching through Steam.");
          return LocalPlatformServices.Instance;
        }

        var result = SteamAPI.InitEx(out var error);
        if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
        {
          Console.WriteLine($"[Steam] Initialization failed ({result}): {error}. Continuing without Steam.");
          return LocalPlatformServices.Instance;
        }

        service._initialized = true;
        service._progressBackend = new SteamProgressBackend();
        service._progress = new QueuedPlayerProgress(service._progressBackend);
        service.PlayerName = SteamFriends.GetPersonaName();
        service.GameLanguage = SteamApps.GetCurrentGameLanguage() ?? string.Empty;
        Console.WriteLine($"[Steam] Connected as {service.PlayerName} (App ID {SteamUtils.GetAppID()}).");
        return service;
      }
      catch (Exception error) when (error is DllNotFoundException ||
                                    error is EntryPointNotFoundException ||
                                    error is BadImageFormatException)
      {
        service.Dispose();
        Console.WriteLine($"[Steam] Could not load the Steam runtime: {error.Message}. Continuing without Steam.");
        return LocalPlatformServices.Instance;
      }
      catch
      {
        service.Dispose();
        throw;
      }
    }

    public bool OpenStorePage(uint appId)
    {
      AssertThread();
      if (appId == 0 || !IsStoreOverlayAvailable) return false;
      SteamFriends.ActivateGameOverlayToStore(new AppId_t(appId), EOverlayToStoreFlag.k_EOverlayToStoreFlag_None);
      return true;
    }

    public void Update()
    {
      AssertThread();
      if (_initialized)
      {
        SteamAPI.RunCallbacks();
        _progress.Update();
      }
    }

    public void Dispose()
    {
      AssertThread();
      GameServices.Detach(this);
      if (!_initialized)
        return;

      _progress?.Dispose();
      _progressBackend?.Dispose();
      _initialized = false;
      PlayerName = string.Empty;
      GameLanguage = string.Empty;
      SteamAPI.Shutdown();
    }

    private void AssertThread()
    {
      if (Environment.CurrentManagedThreadId != _threadId)
        throw new InvalidOperationException("Pump and dispose Steam on the initializing game thread. Stats and achievement requests may be queued from any thread.");
    }
  }
}
#endif
