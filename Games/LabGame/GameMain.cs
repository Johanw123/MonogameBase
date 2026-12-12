using System;
using System.Collections.Generic;
using System.Diagnostics;
using Apos.Shapes;
using FontStashSharp;
using JapeFramework;
using LabGame.Client;
using LabGame.Net;
using LabGame.Online;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using LabGame.Client.Automation;

namespace LabGame;

/// <summary>
/// The MonoGame game: the menus (main, settings, join, connecting), or a
/// <see cref="GameScreen"/> around a client session (solo or online). The session steps the
/// simulation at its fixed tick rate; the screen draws between the last two snapshots, so
/// motion is smooth at any frame rate. Desktop and browser share this class; <c>WEB</c> marks
/// the differences.
/// </summary>
public sealed class GameMain : Game
#if !WEB
  , ICaptureHost
#endif
{
  // A long stall (window drag, debugger, tab in the background) must not make the
  // simulation run hundreds of ticks to catch up.
  private const float MaxFrameSeconds = 0.25f;

  private enum MenuPage
  {
    Main,
    Settings,
    Join,
    Connecting,
    Help,
  }

  private readonly LaunchOptions options;
  private readonly GraphicsDeviceManager graphics;
  private readonly Camera camera = new();
  private readonly InputSampler input = new();
  private readonly Stopwatch fpsClock = new();
  private readonly ClientSettings settings;
  private readonly Soundscape sounds = new();
  private readonly TextField nameField;
  private readonly JoinView joinView = new();
  private readonly SettingsView settingsView = new();
  private readonly ControlsHelp help = new();
  private readonly (string Url, string Source) relay;

  private GameScreen? screen;
  private MenuPage page;
  /// <summary>An online session that is opening or joining a room; becomes the screen's once connected.</summary>
  private OnlineClientSession? connecting;
  private string? connectingCode;
  private string? menuError;
  private bool onlineStarted;
  private float time;
  private int fpsFrames;
  private float fps;

  private ShapeBatch? shapes;
  private QuadBatch? quads;
  private WorldLighting? lighting;
  private SpriteAtlas? atlas;
  private FontSystem? fonts;
  private Ui? ui;
#if !WEB
  private readonly AutomationRun? automation;
  private readonly CaptureDirector? director;
#endif
  /// <summary>Stress mode (--stress, ?stress=): a made-up horde measured frame by frame.</summary>
  private bool stress;
  private readonly CrowdMotion crowdMotion = new();
  private int stressReports;

  /// <summary>Process exit code for the desktop entry point.</summary>
  public int ExitCode { get; private set; }

  public GameMain(LaunchOptions options)
  {
    this.options = options;
    Content.RootDirectory = "Content";
    LabGame.Sim.Content.EnsureLoaded();
#if WEB
    // The browser's asset stream cannot be read in pieces; see JapeFramework/TitleFiles.cs.
    base.Content = new WebContentManager(Services) { RootDirectory = "Content" };
    int width = Web.WebBootstrap.CanvasWidth, height = Web.WebBootstrap.CanvasHeight;
#else
    int width = options.Width, height = options.Height;
    if (options.Automated)
    {
      UserFiles.Disabled = true;
      var script = options.Capturing ? null : options.InputScript ?? InputScript.Default(new Point(options.Width, options.Height));
      automation = new AutomationRun(options, script);
      if (options.Capturing) director = new CaptureDirector(options);
      // The frame renders offscreen at full size; a smaller window is enough to watch it.
      float fit = MathF.Min(1f, MathF.Min(1280f / width, 720f / height));
      width = (int)(width * fit);
      height = (int)(height * fit);
      InactiveSleepTime = TimeSpan.Zero;
    }
#endif
    if (options.SettingsDir != null)
    {
      UserFiles.Disabled = false;
      UserFiles.DirectoryOverride = options.SettingsDir;
    }
    settings = ClientSettings.Load();
    if (options.CastOnPress) settings.CastOnPress = true;
    // Automated runs (captures, scripts, stress) never get the first-run controls card unless a capture asks for it.
    if (options.Automated || options.StressUnits > 0) settings.SeenControls = true;
    nameField = MainMenu.NameField(options.PlayerName ?? settings.PlayerName);
    relay = RelayConfig.Resolve(options);
    graphics = new GraphicsDeviceManager(this)
    {
      PreferredBackBufferWidth = width,
      PreferredBackBufferHeight = height,
      GraphicsProfile = GraphicsProfile.HiDef,
#if WEB
      SynchronizeWithVerticalRetrace = true,
#else
      SynchronizeWithVerticalRetrace = automation == null,
#endif
    };
    IsFixedTimeStep = false;
#if !WEB
    // Online games run on the real clock: automated online runs step 60 frames a second
    // instead of as fast as they can (the other side and the relay keep real time).
    if (automation != null && options.Online)
    {
      IsFixedTimeStep = true;
      TargetElapsedTime = TimeSpan.FromSeconds(AutomationRun.FrameSeconds);
    }
#endif
    IsMouseVisible = true;
#if !WEB
    Window.AllowUserResizing = true;
    Window.Title = "LabGame";
#endif
  }

  /// <summary>Pixel size of the frame being drawn: the window or canvas, or the automation target.</summary>
  public Point FrameSize
  {
    get
    {
#if !WEB
      if (automation != null) return automation.FrameSize;
#endif
      var parameters = GraphicsDevice.PresentationParameters;
      return new Point(parameters.BackBufferWidth, parameters.BackBufferHeight);
    }
  }

  public bool InMenu => screen == null;
  public GameScreen? Screen => screen;
  public Ui Ui => ui!;
  public Camera Camera => camera;

  /// <summary>Launched to host (--host) or join (--join) a room rather than for solo play.</summary>
  public bool OnlineMode => options.Online;
  public bool OnlineStarted => onlineStarted;

  /// <summary>Why the last host or join attempt failed, while no game is running.</summary>
  public string? ConnectError => screen == null && connecting == null ? joinView.Error ?? menuError : null;

  private string PlayerName => nameField.Text.Trim() is { Length: > 0 } name ? name : "Player";

  protected override void LoadContent()
  {
    shapes = new ShapeBatch(GraphicsDevice, Content, ShaderLoader.Load(GraphicsDevice, "Shaders/Shapes/apos-shapes"));
    quads = new QuadBatch(GraphicsDevice, ShaderLoader.Load(GraphicsDevice, "Shaders/Sprites/quads"));
    lighting = new WorldLighting(GraphicsDevice);
    atlas = new SpriteAtlas(GraphicsDevice);
    Art.Load(GraphicsDevice);
    sounds.Load();
    // Roboto Regular, compiled into JapeFramework (AsyncContent.DefaultFont); no file to load.
    fonts = new FontSystem();
    fonts.AddFont(AsyncContent.DefaultFont.Font);
    ui = new Ui(shapes, fonts, sounds);
    camera.SetViewport(FrameSize);
    if (options.Profile)
    {
      // --profile: the same per-frame report for a real game (e.g. a horde encounter).
      stress = true;
      FrameProfile.Enabled = true;
      Console.WriteLine($"PROFILE renderer {GraphicsInfo.Renderer(GraphicsDevice)}");
    }
#if !WEB
    if (director != null) return;
#endif
    if (options.StressUnits > 0)
    {
      stress = true;
      FrameProfile.Enabled = true;
#if WEB
      FrameProfile.Warmup = 30;
#endif
      Console.WriteLine($"STRESS starting: {options.StressUnits} enemies, {options.StressProjectiles} projectiles, {options.StressHeroes} heroes; renderer {GraphicsInfo.Renderer(GraphicsDevice)}");
      screen = new GameScreen(new StressClientSession(options.StressUnits, options.StressProjectiles, options.StressHeroes), camera, shapes, quads!, atlas!, settings, sounds);
      screen.ZoomOverride = options.Zoom;
      return;
    }
    if (options.Online) StartOnline();
    else if (options.Start != StartScreen.Menu) StartSolo(options.Start == StartScreen.Run, options.Bot);
  }

  /// <summary>Starts a solo game with the launch options' heroes, bots and seed.</summary>
  public GameScreen StartSolo(bool intoRun, bool localBot)
  {
    screen?.Dispose();
    ulong seed = options.Seed ?? (ulong)Random.Shared.NextInt64(1, long.MaxValue);
    var start = options.DirectStart();
    var client = new LocalClientSession(seed, PlayerName, start);
    var heroes = ResolveHeroes();
    for (int i = 1; i < options.Players; i++) client.AddBot(heroes[i]);
    if (localBot) client.DriveLocalWithBot(heroes[0]);
    else if (intoRun || options.Heroes.Count > 0 || options.Capturing)
    {
      client.Session.SendCommand(PlayerCommand.SelectHero(heroes[0]));
      if (intoRun) client.Session.SendCommand(PlayerCommand.SetReady(true));
    }
    Console.WriteLine(start != null ? $"Solo game, seed {seed}, starting in {DirectStartText(start)}" : $"Solo game, seed {seed}");
    screen = new GameScreen(client, camera, shapes!, quads!, atlas!, settings, sounds);
    screen.ZoomOverride = options.Zoom;
    return screen;
  }

  private static string DirectStartText(DirectStart start) =>
    $"encounter {start.EncounterKey} (act {start.Act}, room {start.RoomInAct}{(start.LayoutKey != null ? ", layout " + start.LayoutKey : "")})";

  /// <summary>Hosts (--host) or joins (--join) as the launch options say.</summary>
  public void StartOnline()
  {
    onlineStarted = true;
    if (options.JoinCode != null) StartJoin(options.JoinCode);
    else StartHost();
  }

  private void StartHost()
  {
    menuError = null;
    ulong seed = options.Seed ?? (ulong)Random.Shared.NextInt64(1, long.MaxValue);
    var start = options.DirectStart();
    var session = OnlineClientSession.Host(relay.Url, relay.Source, PlayerName, seed, start, out string? error);
    if (session == null)
    {
      menuError = "Could not host: " + error;
      page = MenuPage.Main;
      return;
    }
    Console.WriteLine($"Hosting through {relay.Url} ({relay.Source}), seed {seed}" + (start != null ? ", starting in " + DirectStartText(start) : ""));
    connecting = session;
    connectingCode = null;
    page = MenuPage.Connecting;
  }

  private void StartJoin(string text)
  {
    joinView.Code.Text = RelayConfig.CleanCode(text);
    if (!RoomCode.TryNormalize(text, out string? code))
    {
      joinView.Error = $"Room codes are {RoomCode.Length} letters from {RoomCode.Alphabet} (no vowels), not '{text.Trim()}'.";
      page = MenuPage.Join;
      return;
    }
    var session = OnlineClientSession.Join(relay.Url, relay.Source, code, PlayerName, out string? error);
    if (session == null)
    {
      joinView.Error = "Could not join: " + error;
      page = MenuPage.Join;
      return;
    }
    Console.WriteLine($"Joining room {code} through {relay.Url} ({relay.Source})");
    joinView.Error = null;
    connecting = session;
    connectingCode = code;
    page = MenuPage.Connecting;
  }

  /// <summary>Pumps a connecting session; on success it becomes the game screen's, on failure the reason shows.</summary>
  private void UpdateConnecting(float seconds)
  {
    var session = connecting!;
    session.Update(seconds);
    if (session.State == OnlineState.Connected && session.RoomCode != null && session.Online.LocalPlayerId >= 0)
    {
      EnterOnlineGame(session);
      return;
    }
    if (session.State != OnlineState.Disconnected) return;
    string reason = session.StatusText;
    Console.WriteLine("[online] " + reason);
    bool hosting = session.IsHost;
    session.Dispose();
    connecting = null;
    if (hosting)
    {
      menuError = "Could not host: " + reason;
      page = MenuPage.Main;
    }
    else
    {
      joinView.Error = reason;
      page = MenuPage.Join;
    }
  }

  private void EnterOnlineGame(OnlineClientSession session)
  {
    connecting = null;
    page = MenuPage.Main;
    Console.WriteLine(session.IsHost ? $"ROOM CODE {session.RoomCode}" : $"JOINED ROOM {session.RoomCode} as player {session.Online.LocalPlayerId}");
    session.BotWaitsForPlayers = options.Players;
    if (options.Automated) session.TraceSeconds = 5f;
    var heroes = ResolveHeroes();
#if !WEB
    bool directed = director != null;
#else
    const bool directed = false;
#endif
    if (options.Bot && !directed) session.DriveLocalWithBot(heroes[0]);
    else if (options.Heroes.Count > 0 || options.Capturing) session.Session.SendCommand(PlayerCommand.SelectHero(heroes[0]));
    screen = new GameScreen(session, camera, shapes!, quads!, atlas!, settings, sounds);
    screen.ZoomOverride = options.Zoom;
    input.Reset();
  }

  private void CancelConnecting()
  {
    if (connecting == null) return;
    bool hosting = connecting.IsHost;
    connecting.Dispose();
    connecting = null;
    page = hosting ? MenuPage.Main : MenuPage.Join;
  }

  /// <summary>Hero ids for the local player and each bot: --hero keys, then heroes nobody has.</summary>
  private List<int> ResolveHeroes()
  {
    var ids = new List<int>();
    foreach (string key in options.Heroes)
    {
      var hero = LabGame.Sim.Content.Heroes.Find(key)
        ?? throw new ArgumentException($"--hero: no hero '{key}'. Heroes: {string.Join(", ", HeroKeys())}.");
      ids.Add(hero.Id);
    }
    var all = LabGame.Sim.Content.Heroes.All;
    for (int i = 0; ids.Count < SimConst.MaxPlayers; i++)
    {
      var candidate = all[i % all.Count].Id;
      if (i >= all.Count || !ids.Contains(candidate)) ids.Add(candidate);
    }
    return ids;
  }

  private static IEnumerable<string> HeroKeys()
  {
    foreach (var hero in LabGame.Sim.Content.Heroes.All) yield return hero.Key;
  }

  public void OpenMenuSettings() => page = MenuPage.Settings;

  public void OpenMenuHelp() => page = MenuPage.Help;

  public void OpenJoinPage()
  {
    page = MenuPage.Join;
    joinView.Code.Focused = true;
  }

  protected override void Update(GameTime gameTime)
  {
    FrameProfile.BeginFrame();
    FrameProfile.Begin(FramePhase.Client);
    float seconds;
    DeviceInput device;
#if !WEB
    if (automation != null)
    {
      if (automation.UpdatesDone || director?.Finished == true || director?.CapturePath != null) return;
      seconds = (float)AutomationRun.FrameSeconds;
      if (director != null)
      {
        automation.CountFrame();
        device = director.Update(this);
      }
      else device = automation.NextInput();
    }
    else
#endif
    {
      seconds = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, MaxFrameSeconds);
      device = DeviceInput.Read(IsActive);
    }
    time += seconds;
    sounds.Update(seconds, settings.SoundEffects);

    camera.SetViewport(FrameSize);
    input.Bindings = settings.Bindings;
    input.Sample(device, camera, ui?.WantsMouse ?? false);

    if (screen != null)
    {
#if !WEB
      if (director != null && director.Seeking) director.Seek(screen, input, seconds);
      else
#endif
        screen.Update(input, seconds, ui?.WantsMouse ?? false);
      if (screen.SettingsChanged)
      {
        screen.SettingsChanged = false;
        settings.Save();
      }
      if (screen.WantsMainMenu)
      {
        screen.Dispose();
        screen = null;
        page = MenuPage.Main;
        input.Reset();
      }
    }
    else
    {
      if (connecting != null) UpdateConnecting(seconds);
      if (input.Pressed(GameAction.Pause) && !settingsView.Capturing)
      {
        switch (page)
        {
          case MenuPage.Settings: page = MenuPage.Main; break;
          case MenuPage.Help: page = MenuPage.Main; break;
          case MenuPage.Join: page = MenuPage.Main; joinView.Error = null; break;
          case MenuPage.Connecting: CancelConnecting(); break;
        }
      }
    }
    base.Update(gameTime);
    FrameProfile.End(FramePhase.Client);
  }

  protected override void Draw(GameTime gameTime)
  {
    if (shapes == null || ui == null) return;
    CountFrame();
    var size = FrameSize;
    if (size.X <= 0 || size.Y <= 0) return;

#if !WEB
    if (automation != null)
    {
      if (automation.Finished) return;
      // While fast-forwarding, draw one frame in ten: enough to watch, much faster.
      if (director != null && director.Seeking && director.FastForward && automation.Frame % 10 != 0) return;
      automation.BeginDraw(GraphicsDevice);
    }
    else
#endif
    {
      GraphicsDevice.SetRenderTarget(null);
      GraphicsDevice.Viewport = new Viewport(0, 0, size.X, size.Y);
    }

    camera.SetViewport(size);
    FrameProfile.Begin(FramePhase.Draw);
    // Profiling: measure how smoothly the crowd moves on screen too (reported with the CPU times).
    if (stress && screen != null) screen.Scene.Motion ??= crowdMotion;
    screen?.PrepareWorld();
    bool lightWorld = settings.Bloom && screen is { Phase: not RunPhase.Lobby };
    if (lightWorld) lighting!.Begin(size);
    GraphicsDevice.Clear(Palette.Void);
    screen?.DrawWorld(input);
    if (lightWorld)
    {
#if WEB
      lighting!.Composite(null);
#else
      lighting!.Composite(automation?.Target);
#endif
    }

    FrameProfile.Begin(FrameDetail.Ui);
    ui.Begin(size, input.Pointer);
    ui.Time = time;
    if (screen != null) screen.DrawUi(ui, fps, input.RightPressed);
    else DrawMenu(ui);
    ui.End();
    FrameProfile.End(FrameDetail.Ui);
    FrameProfile.End(FramePhase.Draw);

#if !WEB
    if (automation != null)
    {
      try
      {
        if (director != null && director.CapturePath is { } path)
        {
          automation.Save(path);
          director.Captured(this);
        }
        bool done = automation.EndDraw(GraphicsDevice, screen?.Client.Session.CurrentSnapshot.Tick ?? 0);
        if (stress)
        {
          FrameProfile.EndFrame();
          // A profiled game changes as it goes (a horde builds up): a report per 300 frames.
          if (done || (options.Profile && FrameProfile.MeasuredFrames >= 300))
          {
            Console.WriteLine(StressReport());
            FrameProfile.ResetWindow();
          }
        }
        if (director != null && director.Finished)
        {
          ExitCode = director.ExitCode;
          LeaveForGood();
          Exit();
        }
        else if (done)
        {
          LeaveForGood();
          Exit();
        }
      }
      catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
      {
        Console.Error.WriteLine($"SCREENSHOT FAILED: {e.Message}");
        ExitCode = 1;
        Exit();
      }
    }
#endif
    if (stress && !Automated)
    {
      // Interactive (and browser) stress runs report every few seconds.
      FrameProfile.EndFrame();
      if (FrameProfile.MeasuredFrames >= 300 || (FrameProfile.MeasuredFrames >= 20 && FrameProfile.WindowSeconds >= 10))
      {
        Console.WriteLine(StressReport());
        FrameProfile.ResetWindow();
      }
    }
    base.Draw(gameTime);
  }

#if WEB
  private const bool Automated = false;
#else
  private bool Automated => automation != null;
#endif

  private string StressReport()
  {
    stressReports++;
    var world = screen?.World;
    var scene = screen?.Scene;
    string what = options.StressUnits > 0
      ? $"STRESS {options.StressUnits} enemies, {options.StressProjectiles} projectiles, {options.StressHeroes} heroes"
      : $"PROFILE {(options.Host ? "online host, " : options.JoinCode != null ? "online client, " : "")}{(options.Encounter != null ? "encounter " + options.Encounter : "game")}, {scene?.FodderCount ?? 0} horde enemies on the field";
    string label = $"{what}, {FrameSize.X}x{FrameSize.Y}" +
      $" (report {stressReports}; {scene?.UnitCount ?? 0} units, {world?.SpritesDrawn ?? 0} sprites in {world?.SpriteDrawCalls ?? 0} draws, {world?.BatchSwitches ?? 0} batch switches last frame;" +
      $" atlas {atlas?.SpriteCount ?? 0} sprites, {(atlas?.UsedFraction ?? 0f) * 100f:0}% of the page at {atlas?.BakeScale ?? 0f:0.00} px/unit;" +
      $" {crowdMotion.Summary()})";
    crowdMotion.Reset();
    return FrameProfile.Report(label);
  }

  /// <summary>Closes the session now (an online room is left at once, not when the process ends).</summary>
  private void LeaveForGood()
  {
    screen?.Dispose();
    screen = null;
    connecting?.Dispose();
    connecting = null;
  }

  private void DrawMenu(Ui ui)
  {
#if WEB
    const bool canExit = false;
#else
    const bool canExit = true;
#endif
    switch (page)
    {
      case MenuPage.Connecting when connecting != null:
        if (ConnectView.Draw(ui, connecting, connectingCode, time) == OnlineAction.Cancel) CancelConnecting();
        return;
      case MenuPage.Join:
        switch (joinView.Draw(ui, input, PlayerName, relay.Url, relay.Source))
        {
          case OnlineAction.Join: StartJoin(joinView.Code.Text); break;
          case OnlineAction.Cancel: page = MenuPage.Main; joinView.Error = null; break;
        }
        return;
      case MenuPage.Settings:
      {
        ui.Interactive = false;
        MainMenu.Draw(ui, input, nameField, time, canExit, null);
        ui.Interactive = true;
        var result = settingsView.Draw(ui, input, settings, out bool changed);
        if (changed) settings.Save();
        if (result == SettingsAction.Close) page = MenuPage.Main;
        else if (result == SettingsAction.Help) page = MenuPage.Help;
        return;
      }
      case MenuPage.Help:
        ui.Interactive = false;
        MainMenu.Draw(ui, input, nameField, time, canExit, null);
        ui.Interactive = true;
        if (help.Draw(ui, settings.Bindings, settings.CastOnPress, firstRun: false) || input.EnterPressed) page = MenuPage.Main;
        return;
    }

    var action = MainMenu.Draw(ui, input, nameField, time, canExit, menuError);
    if (nameField.Changed)
    {
      settings.PlayerName = PlayerName;
      settings.Save();
    }
    switch (action)
    {
      case MenuAction.PlaySolo:
        menuError = null;
        StartSolo(intoRun: false, localBot: options.Bot);
        break;
      case MenuAction.HostGame:
        StartHost();
        break;
      case MenuAction.JoinGame:
        menuError = null;
        OpenJoinPage();
        break;
      case MenuAction.Settings:
        page = MenuPage.Settings;
        break;
      case MenuAction.Controls:
        page = MenuPage.Help;
        break;
      case MenuAction.Exit:
        Exit();
        break;
    }
  }

  private void CountFrame()
  {
    // Starts at the first drawn frame, so loading time does not count.
    if (!fpsClock.IsRunning)
    {
      fpsClock.Start();
      return;
    }
    fpsFrames++;
    double elapsed = fpsClock.Elapsed.TotalSeconds;
    if (elapsed < 0.5) return;
    fps = (float)(fpsFrames / elapsed);
    fpsFrames = 0;
    fpsClock.Restart();
  }

  protected override void UnloadContent()
  {
    screen?.Dispose();
    connecting?.Dispose();
#if !WEB
    automation?.Dispose();
#endif
    ui?.Dispose();
    fonts?.Dispose();
    atlas?.Dispose();
    lighting?.Dispose();
    sounds.Dispose();
    Art.Unload();
    base.UnloadContent();
  }
}
