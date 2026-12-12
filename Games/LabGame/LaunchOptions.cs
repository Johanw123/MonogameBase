using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
#if !WEB
using LabGame.Client.Automation;
#endif

namespace LabGame;

/// <summary>Where the game starts.</summary>
public enum StartScreen
{
  Menu,
  Lobby,
  Run,
}

/// <summary>Command-line options of the desktop game. The browser build always uses the defaults.</summary>
public sealed class LaunchOptions
{
  public const string Usage =
    """
    Usage: LabGame [options]

    Play:
      --size <W>x<H>            Window size (default 1920x1080). In automated runs: the size of the
                                rendered frame and screenshots, whatever the window's size.
      --start menu|lobby|run    Where to start (default menu). "run" picks --hero and readies up.
      --hero <key>[,<key>...]   Hero for the local player, then for each bot (default: first hero,
                                bots take heroes nobody has). Keys: see the lobby, e.g. vanguard.
      --players <N>             Party size 1-4; the extra seats are bots (default 1).
      --encounter <key>         The run starts straight in this encounter once everyone is ready
                                (skips the Sanctum), e.g. test.horde300, test.horde1500,
                                test.horde5000, legion. With --start run, --frames, --capture
                                or --host (the online room starts there).
      --act <N>                 Act for --encounter (enemy scaling; default 1).
      --room <N>                Depth in the act for --encounter, 1-4 (bigger crowds deeper; default 1).
      --layout <key>            Room layout for --encounter (default: the encounter's first),
                                e.g. ashfield, fen, plaza.
      --seed <N>                Run seed (default: random).
      --bot                     A bot plays the local hero too (watch mode).
      --cast-on-press           Abilities cast on key press instead of on release.
      --name <name>             Player name for this run (not saved).
      --settings-dir <dir>      Keep settings (and key bindings) in this folder; automated runs
                                then read and save them too (for tests).

    Captures (bot-driven; see README.md):
      --capture <spec>          Repeatable. <until>[+<panel>][@<anchor>]=<file.png>
                                until:  menu | lobby[:players] | entrance | combat[:s] | elite[:s]
                                        | boss[:s] | objective[:s] | reward[:room] | legendary
                                        | doors[:room] | shop | down
                                        | room:N | act:N | defeat | victory | end
                                        | failed | ended (online: joining failed, connection ended)
                                panel:  rewards | build | shop | pause | settings | help | join (menu)
                                anchor: ability:N | reward:N | shop:N | gem:N | socket:S:I | hero:N
                                        | relic:N | lobby.copy | aim:N (hold ability key N aimed at
                                        an enemy)
      --timeout <minutes>       Game minutes to wait for all captures (default 40). Exit code 1 if missed.
      --settle <frames>         Frames between reaching a state and capturing it (default 45).

    Scripted input:
      --frames <N>              Run N frames at a fixed 1/60 s each with scripted input, then exit.
                                Starts a run directly (--hero, --seed apply).
      --screenshot <file.png>   Save the last frame to a PNG. Implies --frames 120 if not given.
      --input <script.txt>      Scripted input for --frames runs (default: walk in a loop, mouse
                                circling, LMB and 1-5 tapped). Format: Client/Automation/InputScript.cs.

    Performance:
      --stress <units>[,<proj>[,<heroes>]]
                                A made-up horde drawn by the real renderer: that many enemies
                                (1 to 20000; horde fodder converging on the heroes, plus a few
                                captains and elites and a captain's telegraph), that many hero
                                projectiles (0 to 20000) and 1 to 4 heroes. Prints CPU time per
                                frame split into simulation, client update and drawing, and
                                allocations. With --frames/--screenshot it runs that many frames
                                and exits (default 600); add --window to watch it live instead
                                (reports every 300 frames). Browser: ?stress=3000,1000.
      --profile                 Print the stress test's per-frame CPU report for a normal game
                                (scripted runs: at the end; otherwise every 300 frames).
      --zoom <width>            World units across the screen (2400 to 4000; default: the saved
                                setting, 2800).

    Online (see README.md, "Playing together"):
      --host                    Open a room on the relay and host it (skips the menu).
      --join <code>             Join the room with this code (skips the menu).
      --relay <url>             Relay to use, e.g. ws://localhost:8080/ws. Default: the LABGAME_RELAY
                                environment variable, else ws://localhost:8080/ws.
                                With --host, --players N makes the local bot wait for N players.

      --help                    Show this text.
    """;

  public int Width { get; private set; } = 1920;
  public int Height { get; private set; } = 1080;

  /// <summary>Frames to run in a scripted run; 0 otherwise.</summary>
  public int Frames { get; private set; }
  public string? ScreenshotPath { get; private set; }
  public string? InputScriptPath { get; private set; }
  public string? RelayUrl { get; private set; }
  public string? JoinCode { get; private set; }
  public StartScreen Start { get; private set; } = StartScreen.Menu;
  public IReadOnlyList<string> Heroes { get; private set; } = Array.Empty<string>();
  public int Players { get; private set; } = 1;
  public ulong? Seed { get; private set; }
  public bool Bot { get; private set; }
  public bool CastOnPress { get; private set; }
  public string? PlayerName { get; private set; }

  /// <summary>Read and save settings in this folder instead of the usual one, even in automated runs (tests).</summary>
  public string? SettingsDir { get; private set; }
  public List<string> Captures { get; } = new();
  public float TimeoutMinutes { get; private set; } = 40f;
  public int SettleFrames { get; private set; } = 45;
#if !WEB
  /// <summary>The parsed --input script, or null for the built-in one.</summary>
  public InputScript? InputScript { get; private set; }
#endif
  public bool ShowHelp { get; private set; }
  /// <summary>--host: open a room and host it.</summary>
  public bool Host { get; private set; }
  /// <summary>Hosting or joining a room from the command line (or the page address).</summary>
  public bool Online => Host || JoinCode != null;
  /// <summary>--stress: enemy and projectile counts (0 when not stress testing).</summary>
  public int StressUnits { get; private set; }
  /// <summary>--encounter: the run starts straight in this encounter (null: the normal run).</summary>
  public string? Encounter { get; private set; }
  public int Act { get; private set; } = 1;
  /// <summary>--room: depth in the act for --encounter (1-4).</summary>
  public int RoomInAct { get; private set; } = 1;
  /// <summary>--layout: room layout key for --encounter (null: the encounter's first).</summary>
  public string? Layout { get; private set; }
  public int StressHeroes { get; private set; } = 1;
  /// <summary>--window with --stress: run the stress scene live (reports every 300 frames) instead of scripted.</summary>
  public bool StressWindow { get; private set; }
  /// <summary>--profile: the per-frame CPU report for a normal game.</summary>
  public bool Profile { get; private set; }
  /// <summary>--zoom: world units across the screen for this run (0: the saved setting).</summary>
  public int Zoom { get; private set; }

  /// <summary>The --encounter start (with --act, --room, --layout), or null for a normal run.</summary>
  public DirectStart? DirectStart() => Encounter == null ? null : new DirectStart
  {
    EncounterKey = Encounter,
    Act = Act,
    RoomInAct = RoomInAct,
    LayoutKey = Layout,
  };

  /// <summary>"units[,projectiles[,heroes]]", shared by --stress and the browser's ?stress=.</summary>
  public static void ParseStress(LaunchOptions options, string counts)
  {
    string[] parts = counts.Split(',');
    string usage = $"--stress must look like 3000, 3000,1000 or 3000,1000,4 (enemies 1-20000, projectiles 0-20000, heroes 1-4), not '{counts}'.";
    if (parts.Length is < 1 or > 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int units) || units is < 1 or > 20000)
      throw new ArgumentException(usage);
    int projectiles = Math.Min(units, 2000);
    if (parts.Length >= 2 && (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out projectiles) || projectiles > 20000))
      throw new ArgumentException(usage);
    int heroes = 1;
    if (parts.Length == 3 && (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out heroes) || heroes is < 1 or > 4))
      throw new ArgumentException(usage);
    options.StressUnits = units;
    options.StressProjectiles = projectiles;
    options.StressHeroes = heroes;
  }
  public int StressProjectiles { get; private set; }

  /// <summary>Scripted frames or captures: fixed time steps, offscreen rendering, no settings file.</summary>
  public bool Automated => Frames > 0 || Captures.Count > 0;

  public bool Capturing => Captures.Count > 0;

  public static LaunchOptions Default => new();

  /// <exception cref="ArgumentException">An option is unknown or malformed.</exception>
  public static LaunchOptions Parse(string[] args)
  {
    var options = new LaunchOptions();
    bool startGiven = false;
    for (int i = 0; i < args.Length; i++)
    {
      string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
      int Whole(string name, int min, int max)
      {
        string text = Value();
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v < min || v > max)
          throw new ArgumentException($"{name} must be a whole number from {min} to {max}, not '{text}'.");
        return v;
      }
      switch (args[i])
      {
        case "--size":
          string size = Value();
          string[] parts = size.Split('x');
          if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height)
            || width < 64 || height < 64 || width > 7680 || height > 4320)
            throw new ArgumentException($"--size must look like 1920x1080 (64 to 7680 by 4320), not '{size}'.");
          options.Width = width;
          options.Height = height;
          break;
        case "--frames":
          options.Frames = Whole("--frames", 1, 10_000_000);
          break;
        case "--screenshot":
          options.ScreenshotPath = Value();
          if (!options.ScreenshotPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--screenshot must name a .png file.");
          break;
        case "--input":
          options.InputScriptPath = Value();
          break;
        case "--relay":
          options.RelayUrl = Value();
          break;
        case "--join":
          options.JoinCode = Value();
          break;
        case "--name":
          options.PlayerName = Value().Trim();
          if (options.PlayerName.Length is 0 or > 16) throw new ArgumentException("--name must be 1 to 16 characters.");
          break;
        case "--host":
          options.Host = true;
          break;
        case "--start":
          options.Start = Value() switch
          {
            "menu" => StartScreen.Menu,
            "lobby" => StartScreen.Lobby,
            "run" => StartScreen.Run,
            var other => throw new ArgumentException($"--start must be menu, lobby or run, not '{other}'."),
          };
          startGiven = true;
          break;
        case "--hero":
          options.Heroes = Value().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
          break;
        case "--players":
          options.Players = Whole("--players", 1, 4);
          break;
        case "--encounter":
          options.Encounter = Value();
          break;
        case "--act":
          options.Act = Whole("--act", 1, SimConst.Acts);
          break;
        case "--room":
          options.RoomInAct = Whole("--room", 1, 4);
          break;
        case "--layout":
          options.Layout = Value();
          break;
        case "--seed":
          string seed = Value();
          if (!ulong.TryParse(seed, NumberStyles.None, CultureInfo.InvariantCulture, out ulong s))
            throw new ArgumentException($"--seed must be a whole number, not '{seed}'.");
          options.Seed = s;
          break;
        case "--bot":
          options.Bot = true;
          break;
        case "--cast-on-press":
          options.CastOnPress = true;
          break;
        case "--capture":
          string spec = Value();
          if (!spec.Contains('=') || !spec.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"--capture must look like <until>[+<panel>][@<anchor>]=<file.png>, not '{spec}'.");
          options.Captures.Add(spec);
          break;
        case "--timeout":
          string minutes = Value();
          if (!float.TryParse(minutes, NumberStyles.Float, CultureInfo.InvariantCulture, out float m) || !(m > 0f))
            throw new ArgumentException($"--timeout must be a positive number of minutes, not '{minutes}'.");
          options.TimeoutMinutes = m;
          break;
        case "--settings-dir":
          options.SettingsDir = Value();
          break;
        case "--settle":
          options.SettleFrames = Whole("--settle", 1, 6000);
          break;
        case "--stress":
          ParseStress(options, Value());
          break;
        case "--profile":
          options.Profile = true;
          break;
        case "--window":
          options.StressWindow = true;
          break;
        case "--zoom":
          options.Zoom = Whole("--zoom", (int)LabGame.Client.ClientSettings.MinZoom, (int)LabGame.Client.ClientSettings.MaxZoom);
          break;
        case "--help":
        case "-h":
          options.ShowHelp = true;
          break;
        default:
          throw new ArgumentException($"Unknown option '{args[i]}'.");
      }
    }
    if (options.Encounter != null && Content.Encounters.Find(options.Encounter) == null)
    {
      var keys = new List<string>();
      foreach (var e in Content.Encounters.All) keys.Add(e.Key);
      throw new ArgumentException($"--encounter: no encounter '{options.Encounter}'. Known: {string.Join(", ", keys)}.");
    }
    if (options.Encounter != null && options.JoinCode != null) throw new ArgumentException("--encounter is for solo games and hosts; a joiner plays the host's run.");
    if (options.Layout != null && options.Encounter == null) throw new ArgumentException("--layout needs --encounter.");
    if (options.Layout != null && Content.Layouts.Find(options.Layout) == null)
    {
      var keys = new List<string>();
      foreach (var l in Content.Layouts.All) keys.Add(l.Key);
      throw new ArgumentException($"--layout: no layout '{options.Layout}'. Known: {string.Join(", ", keys)}.");
    }
    if (options.StressUnits > 0 && options.Captures.Count > 0) throw new ArgumentException("--stress and --capture are separate modes; use one.");
    if (options.StressUnits > 0 && options.Frames == 0 && !options.StressWindow) options.Frames = 600;
    if (options.ScreenshotPath != null && options.Frames == 0) options.Frames = 120;
    if (options.Host && options.JoinCode != null) throw new ArgumentException("--host and --join are alternatives; use one.");
    if (options.Online && options.StressUnits > 0) throw new ArgumentException("--stress is offline only.");
    if (options.Online && options.Frames > 0) throw new ArgumentException("--frames/--screenshot runs are offline; use --capture for online runs.");
    if (options.InputScriptPath != null && options.Frames == 0)
      throw new ArgumentException("--input only applies to scripted runs; add --frames or --screenshot.");
    if (options.Frames > 0 && options.Captures.Count > 0)
      throw new ArgumentException("--capture and --frames/--screenshot are separate modes; use one.");
    if (options.Frames > 0 && !startGiven) options.Start = StartScreen.Run;
#if !WEB
    if (options.InputScriptPath != null)
    {
      try
      {
        options.InputScript = InputScript.Load(options.InputScriptPath);
      }
      catch (Exception e) when (e is IOException or UnauthorizedAccessException)
      {
        throw new ArgumentException($"Could not read --input {options.InputScriptPath}: {e.Message}");
      }
    }
    foreach (string spec in options.Captures) CaptureSpec.Parse(spec);
#endif
    return options;
  }
}
