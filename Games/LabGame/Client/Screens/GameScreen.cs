using System;
using System.Collections.Generic;
using Apos.Shapes;
using Microsoft.Xna.Framework;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client;

/// <summary>Screens that open over the world while the simulation keeps running.</summary>
public enum GamePanel
{
  None,
  Rewards,
  Build,
  Shop,
}

/// <summary>
/// Everything after the main menu: the lobby, the run (world, HUD, reward/build/shop screens,
/// pause and settings) and the end-of-run summary. It only talks to the game through
/// <see cref="ClientSession.Session"/> (an <see cref="ISession"/>), so a networked session
/// drops in without changes here.
/// </summary>
public sealed class GameScreen : IDisposable
{
  private readonly Camera camera;
  private readonly ClientSettings settings;
  private readonly Scene scene = new();
  private readonly Effects effects = new();
  private readonly WorldRenderer world;
  private readonly WorldOverlay overlay = new();
  private readonly Hud hud = new();
  private readonly HudContext hudContext = new();
  private readonly CastController cast = new();
  private readonly BuildCache build = new();
  private readonly RewardPanel rewards = new();
  private readonly ShopPanel shop = new();
  private readonly BuildPanel buildPanel = new();
  private readonly LobbyView lobby = new();
  private readonly SummaryView summary = new();
  private readonly SettingsView settingsView = new();
  private readonly ControlsHelp help = new();
  private readonly List<SimEvent> events = new(512);

  private bool rewardsDismissed;
  private bool shopDismissed;
  private bool snapCamera = true;
  private bool pendingAttack;
  private int lastTick = -1;
  private float time;
  private bool settingsOpen;
  private bool helpOpen;
  private bool helpFirstRun;
  private bool helpOffered;
  private InputSampler? input;
  private AimInfo aim;
  private bool mouseOnUi;

  private readonly Soundscape sounds;

  public GameScreen(ClientSession client, Camera camera, ShapeBatch shapes, QuadBatch quads, SpriteAtlas atlas, ClientSettings settings, Soundscape sounds)
  {
    Client = client;
    this.camera = camera;
    this.settings = settings;
    this.sounds = sounds;
    world = new WorldRenderer(shapes, quads, atlas);
    camera.VisibleWorldWidth = settings.Zoom;
  }

  public WorldRenderer World => world;

  public ClientSession Client { get; private set; }
  public Scene Scene => scene;
  public BuildCache Build => build;
  public Camera Camera => camera;
  public GamePanel Panel { get; private set; }

  /// <summary>The Esc menu is open.</summary>
  public bool Paused { get; private set; }

  /// <summary>The player chose to leave for the main menu.</summary>
  public bool WantsMainMenu { get; private set; }

  /// <summary>Settings were changed this frame (the owner saves them).</summary>
  public bool SettingsChanged { get; set; }

  /// <summary>The simulation is stopped (solo pause, or the controls card in a solo run).</summary>
  public bool Frozen => (Paused || helpOpen) && Client.CanPause;

  /// <summary>The controls card is open.</summary>
  public bool HelpOpen => helpOpen;

  /// <summary>Opens the controls card over the game (from the pause menu, settings or a capture).</summary>
  public void OpenHelp(bool firstRun = false)
  {
    helpOpen = true;
    helpFirstRun = firstRun;
    cast.Cancel();
  }

  public void CloseHelp()
  {
    helpOpen = false;
    if (helpFirstRun && !settings.SeenControls)
    {
      settings.SeenControls = true;
      SettingsChanged = true;
    }
    helpFirstRun = false;
  }

  public RunPhase Phase => Client.Session.RunView.Phase;

  private bool InRun => Phase is RunPhase.Combat or RunPhase.Cleared;

  public void OpenPanel(GamePanel panel)
  {
    if (Panel == panel) return;
    Panel = panel;
    cast.Cancel();
    if (panel == GamePanel.Build) buildPanel.Reset();
  }

  public void ClosePanel()
  {
    if (Panel == GamePanel.Rewards) rewardsDismissed = true;
    if (Panel == GamePanel.Shop) shopDismissed = true;
    Panel = GamePanel.None;
  }

  public void SetPaused(bool paused)
  {
    Paused = paused;
    settingsOpen = false;
    settingsView.Cancel();
    if (paused) cast.Cancel();
  }

  public void OpenSettings()
  {
    Paused = true;
    settingsOpen = true;
  }

  // ---- Update ----

  public void Update(InputSampler input, float dt, bool uiWantsMouse)
  {
    this.input = input;
    time += dt;
    mouseOnUi = uiWantsMouse;
    var session = Client.Session;
    var view = session.RunView;
    build.Update(view, session.LocalPlayerId);
    HandleKeys(input, view);
    HandleZoom(input, uiWantsMouse);
    // The controls card, once, when a player's first run reaches the Sanctum.
    if (!settings.SeenControls && !helpOffered && InRun && view.RoomKind == RoomKind.Entrance)
    {
      helpOffered = true;
      OpenHelp(firstRun: true);
    }
    AutoOpenPanels(view);

    bool gameplay = InRun && !Paused && !helpOpen;
    cast.Update(input, settings, scene, build, session, gameplay && Panel == GamePanel.None, uiWantsMouse);
    // A mouse-bound attack never fires from a press on the HUD; a key-bound one does not care where the mouse is.
    bool mouseAttack = settings.Bindings[GameAction.Attack].Source != InputSource.Key;
    bool attack = gameplay && Panel == GamePanel.None && !(mouseAttack && uiWantsMouse) && input.AttackHeld && cast.AimingSlot < 0 && !cast.SuppressAttack;
    pendingAttack |= attack;
    var move = gameplay ? input.Move : NVector2.Zero;
    var buttons = attack || pendingAttack ? InputButtons.Attack : InputButtons.None;
    session.SetLocalInput(new PlayerInput(move, input.Aim, buttons));

    FrameProfile.End(FramePhase.Client);
    FrameProfile.Begin(FramePhase.Simulation);
    if (!Frozen) Client.Update(dt);
    FrameProfile.End(FramePhase.Simulation);
    FrameProfile.Begin(FramePhase.Client);
    if (session.CurrentSnapshot.Tick != lastTick)
    {
      lastTick = session.CurrentSnapshot.Tick;
      pendingAttack = attack;
    }
    AfterTicks(dt, input);
  }

  /// <summary>Runs <paramref name="ticks"/> simulation ticks at once (automation fast-forward), keeping effects and the scene in step.</summary>
  public void AfterTicks(float dt, InputSampler? input)
  {
    var session = Client.Session;
    events.Clear();
    session.DrainEvents(events);
    int localUnit = scene.HasLocalHero ? scene.LocalHero.UnitId : 0;
    effects.ShowNumbers = settings.DamageNumbers;
    effects.ShakeEnabled = settings.ScreenShake;
    effects.Update(dt);
    effects.Process(events, scene, localUnit, build);
    sounds.Process(events, scene, localUnit, session.LocalPlayerId);
    // A bot driving the local hero (watch mode, captures) tries casts it cannot make; that is not the player's doing.
    hud.OnEvents(events, session.RunView, Client is IBotDriven { LocalBotActive: true } ? 0 : localUnit);
    foreach (var e in events)
    {
      if (e.Type == SimEventType.RoomEntered) OnRoomEntered();
      else if (e.Type == SimEventType.RunEnded) Panel = GamePanel.None;
    }
    scene.Build(session, time, dt);
    effects.PopVanished(scene);
    effects.TrackMotion(scene, sounds);
    build.Update(session.RunView, session.LocalPlayerId);
    UpdateCamera(dt, input);
    hud.Update(dt);
  }

  private void OnRoomEntered()
  {
    effects.Clear();
    scene.Reset();
    Panel = GamePanel.None;
    rewardsDismissed = false;
    shopDismissed = false;
    snapCamera = true;
    cast.Cancel();
    buildPanel.Reset();
  }

  private void HandleKeys(InputSampler input, RunView view)
  {
    if (settingsView.Capturing) return;
    if (helpOpen)
    {
      if (input.Pressed(GameAction.Pause) || input.EnterPressed) CloseHelp();
      return;
    }
    if (input.Pressed(GameAction.Pause))
    {
      if (settingsOpen) settingsOpen = false;
      else if (Panel != GamePanel.None) ClosePanel();
      else if (cast.AimingSlot >= 0) cast.Cancel();
      else if (view.Phase is not (RunPhase.Victory or RunPhase.Defeat)) SetPaused(!Paused);
    }
    if (!InRun || Paused) return;
    var player = build.Player;
    if (input.Pressed(GameAction.BuildScreen))
    {
      if (Panel == GamePanel.Build) ClosePanel();
      else OpenPanel(GamePanel.Build);
    }
    if (input.Pressed(GameAction.Rewards) && player != null)
    {
      if (Panel == GamePanel.Rewards) ClosePanel();
      else if (player.Offers.Count > 0) OpenPanel(GamePanel.Rewards);
    }
    if (input.Pressed(GameAction.Shop))
    {
      if (Panel == GamePanel.Shop) ClosePanel();
      else if (view.RoomKind == RoomKind.Shop && view.Phase == RunPhase.Cleared) OpenPanel(GamePanel.Shop);
    }
  }

  /// <summary>--zoom: world units across the screen for this run, until the wheel moves (0: the setting).</summary>
  public float ZoomOverride { get; set; }
  private float zoomSaveAt = -1f;

  private float TargetZoom => ZoomOverride > 0f ? ZoomOverride : settings.Zoom;

  /// <summary>The mouse wheel zooms during a run (not over the UI or a panel); the setting saves a moment after the wheel stops.</summary>
  private void HandleZoom(InputSampler input, bool uiWantsMouse)
  {
    if (input.WheelNotches != 0f && InRun && !Paused && !helpOpen && Panel == GamePanel.None && !uiWantsMouse)
    {
      settings.Zoom = ClientSettings.ClampZoom(TargetZoom * MathF.Pow(1.1f, -input.WheelNotches));
      ZoomOverride = 0f;
      zoomSaveAt = time + 1f;
    }
    if (zoomSaveAt >= 0f && time >= zoomSaveAt)
    {
      zoomSaveAt = -1f;
      SettingsChanged = true;
    }
  }

  private void AutoOpenPanels(RunView view)
  {
    if (Panel != GamePanel.None || Paused || helpOpen || view.Phase != RunPhase.Cleared) return;
    var player = build.Player;
    if (player == null) return;
    if (!rewardsDismissed && player.Offers.Count > 0) OpenPanel(GamePanel.Rewards);
    else if (!shopDismissed && view.RoomKind == RoomKind.Shop && player.Offers.Count == 0) OpenPanel(GamePanel.Shop);
  }

  private void UpdateCamera(float dt, InputSampler? input)
  {
    var view = Client.Session.RunView;
    var focus = camera.Focus;
    bool found = false;
    if (scene.LocalHeroIndex >= 0 && scene.Units[scene.LocalHeroIndex].Alive)
    {
      var hero = scene.Units[scene.LocalHeroIndex].Pos;
      focus = hero;
      if (input != null && Panel == GamePanel.None && !Paused && !mouseOnUi)
      {
        var look = (input.Aim - hero) * 0.2f;
        float length = look.Length();
        if (length > 220f) look *= 220f / length;
        focus += look;
      }
      found = true;
    }
    else
    {
      // Down: watch the nearest living ally.
      float best = float.MaxValue;
      for (int i = 0; i < scene.UnitCount; i++)
      {
        ref readonly var u = ref scene.Units[i];
        if (u.S.Kind != UnitKind.Hero || !u.Alive) continue;
        float d = NVector2.DistanceSquared(u.Pos, camera.Focus);
        if (d >= best) continue;
        best = d;
        focus = u.Pos;
        found = true;
      }
      if (!found && scene.LocalHeroIndex >= 0)
      {
        focus = scene.Units[scene.LocalHeroIndex].Pos;
        found = true;
      }
    }
    // Zoom eases to its target; the clamp below uses this frame's width. A room smaller than the
    // view fills the screen instead of floating in the dark: the view zooms out only as far as
    // the whole room (with the clamp's margins) needs, never below the closest zoom.
    var layout = view.Layout;
    float zoom = TargetZoom;
    if (layout != null) zoom = MathF.Min(zoom, MathF.Max(ClientSettings.MinZoom, RoomFitWidth(layout)));
    if (snapCamera && found) camera.VisibleWorldWidth = zoom;
    else camera.VisibleWorldWidth += (zoom - camera.VisibleWorldWidth) * (1f - MathF.Exp(-dt * 12f));
    if (MathF.Abs(zoom - camera.VisibleWorldWidth) < 0.5f) camera.VisibleWorldWidth = zoom;
    if (layout != null)
      focus = camera.Clamp(focus, NVector2.Zero, new NVector2(layout.Width, layout.Height), CameraSide, CameraTop, CameraBottom);
    if (snapCamera && found)
    {
      camera.SnapTo(focus);
      snapCamera = false;
    }
    else camera.Follow(focus, dt);
    camera.Shake = effects.ShakeOffset(time);
  }

  /// <summary>World margins the camera may show beyond the room's edges (walls, portals above the top edge).</summary>
  private const float CameraSide = 140f, CameraTop = 330f, CameraBottom = 260f;

  /// <summary>The visible width at which the whole room and its margins fit on screen, both ways.</summary>
  private float RoomFitWidth(RoomLayoutDef layout)
  {
    var size = camera.ViewportSize;
    float across = layout.Width + 2f * CameraSide;
    // Visible height = width * (screen height / screen width) / squash.
    float down = (layout.Height + CameraTop + CameraBottom) * camera.GroundSquash * size.X / MathF.Max(1f, size.Y);
    return MathF.Max(across, down);
  }

  // ---- Draw ----

  /// <summary>Before the frame is cleared: bakes any sprites the world needs (may switch render targets).</summary>
  public void PrepareWorld()
  {
    if (Client.Session.RunView.Phase == RunPhase.Lobby) return;
    world.Prepare(scene, camera);
  }

  /// <summary>The world, before the UI pass.</summary>
  public void DrawWorld(InputSampler input)
  {
    var view = Client.Session.RunView;
    if (view.Phase == RunPhase.Lobby) return;
    aim = default;
    bool reticle = InRun && !Paused && Panel == GamePanel.None && !mouseOnUi;
    if (cast.AimingSlot >= 0 && build.Hero != null)
    {
      var def = build.Hero.Abilities[cast.AimingSlot];
      aim = new AimInfo(def, build.Slot(cast.AimingSlot), input.Aim, CastController.TargetFor(def, scene, input.Aim), false);
    }
    else if (reticle) aim = new AimInfo(null, null, input.Aim, -1, true);
    world.Draw(scene, effects, camera, view, aim, time);
  }

  /// <summary>The UI pass: overlays, HUD and screens. Call between <see cref="Ui.Begin"/> and <see cref="Ui.End"/>.</summary>
  public void DrawUi(Ui ui, float fps, bool rightClick)
  {
    var session = Client.Session;
    var view = session.RunView;
    if (view.Phase == RunPhase.Lobby)
    {
      DrawLobby(ui);
      DrawStall(ui);
      DrawConnection(ui);
      return;
    }

    overlay.Obstacles.Clear();
    overlay.Obstacles.Add(hud.RunInfoRect);
    overlay.Obstacles.Add(Hud.PartyArea(ui, view.Players.Count));
    overlay.Dimmed = Panel != GamePanel.None || Paused || helpOpen;
    overlay.Draw(ui, scene, camera, view, time);
    effects.DrawTexts(ui, camera);
    overlay.DrawLabels(ui, camera, view, time);
    if (effects.Hurt > 0.01f) DrawHurt(ui, effects.Hurt);

    var c = hudContext;
    c.Scene = scene;
    c.View = view;
    c.Build = build;
    c.LocalPlayer = session.LocalPlayerId;
    c.AimingSlot = cast.AimingSlot;
    c.Alpha = session.InterpolationAlpha;
    c.Fps = fps;
    c.ShowFps = settings.ShowFps;
    c.RewardsOpen = Panel == GamePanel.Rewards;
    c.BuildOpen = Panel == GamePanel.Build;
    c.ShopOpen = Panel == GamePanel.Shop;
    c.PanelOpen = Panel != GamePanel.None;
    c.SessionLine = Client.StatusLine;
    c.Bindings = settings.Bindings;
    c.LabelsBottom = overlay.CenterLabelsBottom;
    if (Panel != GamePanel.Build)
    {
      ui.Interactive = !Paused && !helpOpen;
      switch (hud.Draw(ui, c))
      {
        case HudAction.OpenRewards: OpenPanel(Panel == GamePanel.Rewards ? GamePanel.None : GamePanel.Rewards); break;
        case HudAction.OpenBuild: OpenPanel(GamePanel.Build); break;
        case HudAction.OpenShop: OpenPanel(Panel == GamePanel.Shop ? GamePanel.None : GamePanel.Shop); break;
      }
      ui.Interactive = true;
    }

    if (InRun)
    {
      ui.Interactive = !Paused && !helpOpen;
      DrawPanel(ui, session, rightClick);
      ui.Interactive = true;
    }

    if (view.Phase is RunPhase.Victory or RunPhase.Defeat)
    {
      switch (summary.Draw(ui, Client))
      {
        case MenuAction.Restart: Restart(); return;
        case MenuAction.Quit: WantsMainMenu = true; return;
      }
    }

    if (Paused && !helpOpen) DrawPause(ui);
    if (helpOpen)
    {
      ui.Interactive = true;
      if (help.Draw(ui, settings.Bindings, settings.CastOnPress, helpFirstRun)) CloseHelp();
    }
    DrawStall(ui);
    DrawConnection(ui);
  }

  private void DrawStall(Ui ui)
  {
    if (Client.EndedReason == null && Client.StallText is { } text) StallOverlay.Draw(ui, text, ui.Time);
  }

  private void DrawPanel(Ui ui, ISession session, bool rightClick)
  {
    var player = build.Player;
    switch (Panel)
    {
      case GamePanel.Rewards:
        if (player == null || player.Offers.Count == 0) Panel = GamePanel.None;
        else if (!rewards.Draw(ui, build, session, settings.Bindings)) ClosePanel();
        break;
      case GamePanel.Shop:
        if (!shop.Draw(ui, build, session, scene, settings.Bindings)) ClosePanel();
        break;
      case GamePanel.Build:
        buildPanel.RightClick = rightClick;
        if (!buildPanel.Draw(ui, build, session, settings.Bindings, time)) ClosePanel();
        break;
    }
  }

  private void DrawLobby(Ui ui)
  {
    if (Paused)
    {
      DrawPause(ui);
      return;
    }
    switch (lobby.Draw(ui, Client, build, settings.Bindings))
    {
      case LobbyAction.Leave:
        WantsMainMenu = true;
        break;
      case LobbyAction.AddBot when Client is LocalClientSession local:
        local.AddBot(BotHero());
        break;
      case LobbyAction.RemoveBot when Client is LocalClientSession local:
        local.RemoveBot();
        break;
      case LobbyAction.CopyCode when Client.RoomCode is { } code:
        if (Clipboard.Copy(code)) lobby.MarkCopied(ui.Time);
        break;
    }
  }

  /// <summary>A hero for a new bot: the first nobody has picked, else by seat.</summary>
  private int BotHero()
  {
    var heroes = Content.Heroes.All;
    var view = Client.Session.RunView;
    foreach (var hero in heroes)
    {
      bool taken = false;
      foreach (var p in view.Players) taken |= p.Build.HeroId == hero.Id;
      if (!taken) return hero.Id;
    }
    return heroes[view.Players.Count % heroes.Count].Id;
  }

  private void DrawPause(Ui ui)
  {
    if (settingsOpen && input != null)
    {
      var result = settingsView.Draw(ui, input, settings, out bool changed);
      if (changed) SettingsChanged = true;
      if (result == SettingsAction.Close) settingsOpen = false;
      else if (result == SettingsAction.Help) OpenHelp();
      return;
    }
    switch (PauseMenu.Draw(ui, Client))
    {
      case MenuAction.Resume: SetPaused(false); break;
      case MenuAction.Settings: settingsOpen = true; break;
      case MenuAction.Controls: OpenHelp(); break;
      case MenuAction.Restart: Restart(); break;
      case MenuAction.Quit: WantsMainMenu = true; break;
    }
  }

  private void DrawConnection(Ui ui)
  {
    string? ended = Client.EndedReason;
    if (ended == null) return;
    ui.Box(new UiRect(0f, 0f, ui.Size.X, ui.Size.Y), new Color(0, 0, 0, 170), null);
    var panel = UiRect.Centered(ui.Size * 0.5f, 520f, 220f);
    ui.Panel(panel, new Color(14, 17, 24, 248), ui.Theme.Bad);
    ui.TextCentered("Disconnected", new UiRect(panel.X, panel.Y + 20f, panel.Width, 40f), 30f, ui.Theme.Bad);
    ui.Paragraph(ended, new Vector2(panel.X + 30f, panel.Y + 74f), panel.Width - 60f, 18f, ui.Theme.Text);
    if (ui.Button("Main menu", new UiRect(panel.Center.X - 100f, panel.Bottom - 66f, 200f, 46f), 19f, true, "conn.menu")) WantsMainMenu = true;
  }

  private static void DrawHurt(Ui ui, float amount)
  {
    float a = Math.Clamp(amount, 0f, 1f) * 0.5f;
    var color = Gfx.A(new Color(200, 20, 20), a);
    float edge = 46f;
    ui.Box(new UiRect(0f, 0f, ui.Size.X, edge), color, null);
    ui.Box(new UiRect(0f, ui.Size.Y - edge, ui.Size.X, edge), color, null);
    ui.Box(new UiRect(0f, edge, edge, ui.Size.Y - edge * 2f), color, null);
    ui.Box(new UiRect(ui.Size.X - edge, edge, edge, ui.Size.Y - edge * 2f), color, null);
  }

  /// <summary>A new run with the same party (solo).</summary>
  public void Restart()
  {
    var next = Client.Restart();
    if (next == null) return;
    Client.Dispose();
    Client = next;
    scene.Reset();
    effects.Clear();
    hud.Reset();
    build.Clear();
    buildPanel.Reset();
    Panel = GamePanel.None;
    Paused = false;
    settingsOpen = false;
    helpOpen = false;
    settingsView.Cancel();
    rewardsDismissed = shopDismissed = false;
    snapCamera = true;
    lastTick = -1;
  }

  public void Dispose() => Client.Dispose();
}
