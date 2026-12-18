#if !WEB
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using JapeFramework;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using UntitledGemGame.Entities;
using UntitledGemGame.Screens;
using UntitledGemGame.Systems;

namespace UntitledGemGame.Capture;

// Drives the game for one recorded shot: boots offscreen, stages a save, plays the
// scene's actions on a fixed timestep and pipes rendered frames to FFmpeg.
// Uses an isolated save path and never reads or writes the player's Settings.json.
public static class CaptureSession
{
  private enum Phase { Boot, Run, Done }

  public static bool Active { get; private set; }
  public static CaptureScene Scene { get; private set; }
  public static ScriptedPointer Pointer { get; } = new();
  public static int ExitCode { get; private set; }
  public static string SavePath => Path.Combine(workDirectory, "progress.json");
  // Leave the HUD strip free of gems only when the HUD is part of the shot (or asked for).
  public static bool ReserveHudSpace => !Active || Scene.Hud || Scene.HudInset;
  public static bool FramesPlanet => Active && Scene.FramePlanet != null;

  // Default portrait layout puts the ship and planet just inside the left and right edges.
  // The right margin is wider, clear of the buttons that phone apps draw over that edge.
  public static (float Ship, float Planet) FramedOffsets(float zoom, float planetRadius, float shipHalfWidth)
  {
    float half = RenderWidth / (2f * zoom);
    float ship = shipHalfWidth - half * 0.92f;
    float planet = half * 0.86f - planetRadius;
    if (Scene.FramePlanetX is float x)
    {
      float left = ship + shipHalfWidth + planetRadius;
      planet = Math.Clamp((2f * x - 1f) * half, Math.Min(left, planet), planet);
    }
    return (ship, planet);
  }
  // The world renders at the pixel area of a 4K screen in the shot's aspect (2160x3840 for 9:16),
  // so framing never depends on the output size; smaller outputs are scaled down on the GPU.
  // The window matches, keeping the HUD, its text and bloom in the same pixel space.
  public static int RenderWidth { get; private set; }
  public static int RenderHeight { get; private set; }
  public static int WindowWidth => RenderWidth;
  public static int WindowHeight => RenderHeight;

  private static string listPath;
  private static bool overwrite;
  private static string workDirectory;
  private static Phase phase;
  private static int frame;
  private static int warmupFrames;
  private static int recordFrames;
  private static int recorded;
  private static bool drawnThisFrame = true;
  private static byte[] pixels;
  private static Process encoder;
  private static RenderTarget2D composed;
  private static SpriteBatch composeBatch;
  private static readonly Stopwatch clock = new();
  // Benchmark timings (scene.benchmark): stopwatch ticks at the start of the frame and
  // of its draw; a measured frame stays open until the next frame starts.
  private static readonly List<double> frameMs = new(), updateMs = new(), drawMs = new();
  private static readonly List<int> gcFrames = new();
  private static readonly List<int> frameIndices = new();
  private static int measuredFrameIndex;
  private static GraphicsMetrics metricsAtDraw;
  private static long drawCalls, targetSwitches, primitives, awakeGems, rebuiltQuads;
  private static int collectionsAtFrameStart;
  private static long frameStart, drawStart;
  private static bool frameOpen;
  // Frames left out after a still: its readback drains the GPU and slows the next frame too.
  private static int settleFrames;
  private static long allocatedAtStart;
  private static readonly int[] collectionsAtStart = new int[3];
  private static TimeSpan pauseAtStart;
  private static CaptureReport report;
  private static List<SceneAction> pending;
  private static readonly List<Func<double, bool>> running = new();
  private static readonly Random random = new();
  private static readonly HashSet<IHomeBaseAbility> activeAbilities = new();
  private static readonly Dictionary<IHomeBaseAbility, int> cooldowns = new();

  // Seconds of recorded footage. With time_scale N the game runs N simulation steps per recorded frame.
  public static double Time => (frame - warmupFrames) / (double)(Scene.Fps * Scene.TimeScale);
  // Seconds of game time since recording started.
  public static double GameTime => (frame - warmupFrames) / (double)Scene.Fps;
  private static bool RecordsFrame(int f) => f >= warmupFrames && (f - warmupFrames) % Scene.TimeScale == 0;

  // Returns false when the arguments are not a capture request.
  public static bool Configure(string[] args)
  {
    int scene = Array.IndexOf(args, "--capture");
    int list = Array.IndexOf(args, "--capture-list");
    if (scene < 0 && list < 0) return false;
    overwrite = Array.IndexOf(args, "--overwrite") >= 0;
    string Argument(int index) => index + 1 < args.Length ? args[index + 1]
      : throw new ArgumentException($"{args[index]} needs a file path");
    if (scene >= 0)
    {
      string path = Path.GetFullPath(Argument(scene));
      Scene = JsonSerializer.Deserialize(File.ReadAllText(path), CaptureJsonContext.Default.CaptureScene)
        ?? throw new ArgumentException($"Empty scene file {path}");
      if (string.IsNullOrEmpty(Scene.Output)) throw new ArgumentException("Scene needs an output path");
      // Relative outputs are relative to the scene file, so scene folders can be moved.
      Scene.Output = Path.GetFullPath(Scene.Output, Path.GetDirectoryName(path));
      string extension = Path.GetExtension(Scene.Output).ToLowerInvariant();
      if (extension is not (".mp4" or ".png"))
        throw new ArgumentException("Scene output must end with .mp4 or .png");
      if (extension == ".png" && Scene.Duration > 0)
        throw new ArgumentException("A .png output captures a single frame; set duration to 0 or use .mp4 (with stills for screenshots)");
      if (File.Exists(Scene.Output) && !overwrite)
        throw new ArgumentException($"{Scene.Output} exists; choose a new take name or pass --overwrite");
    }
    else
    {
      listPath = Path.GetFullPath(Argument(list));
      Scene = new CaptureScene { Width = 1280, Height = 720, Fps = 30, Duration = 0 };
    }
    if (Scene.Width < 16 || Scene.Height < 16 || Scene.Width % 2 != 0 || Scene.Height % 2 != 0)
      throw new ArgumentException("Width and height must be even and at least 16");
    if (Scene.Fps <= 0 || Scene.Duration < 0 || Scene.Warmup < 0) throw new ArgumentException("Invalid fps, duration or warmup");
    if (Scene.WarmupRenderInterval < 1) throw new ArgumentException("warmup_render_interval must be at least 1");
    if (Scene.TimeScale < 1) throw new ArgumentException("time_scale must be 1 or more");
    if (Scene.EncoderPreset is not ("ultrafast" or "superfast" or "veryfast" or "faster" or "fast" or "medium" or "slow" or "slower" or "veryslow"))
      throw new ArgumentException("encoder_preset must be an x264 speed preset");
    if (Scene.FramePlanet is < 0.05f or > 0.8f) throw new ArgumentException("frame_planet is the planet's share of the frame width, 0.05 to 0.8");
    if (Scene.FramePlanetX is float x && (Scene.FramePlanet == null || x < 0 || x > 1))
      throw new ArgumentException("frame_planet_x requires frame_planet and a horizontal centre from 0 to 1");
    if (Scene.Hud && Scene.Width * 9 != Scene.Height * 16) throw new ArgumentException("The HUD is laid out for 16:9; use a 16:9 size with hud");
    double aspect = Scene.Width / (double)Scene.Height;
    RenderHeight = (int)Math.Round(Math.Sqrt(3840.0 * 2160 / aspect) / 2) * 2;
    RenderWidth = (int)Math.Round(aspect * RenderHeight / 2) * 2;
    workDirectory = Directory.CreateTempSubdirectory("btb-capture-").FullName;
    warmupFrames = (int)Math.Round(Scene.Warmup * Scene.Fps);
    recordFrames = Math.Max(listPath != null ? 0 : 1, (int)Math.Round(Scene.Duration * Scene.Fps));
    if (Scene.Stills.Any(t => t < 0 || t * Scene.Fps >= recordFrames))
      throw new ArgumentException($"stills must be within the recorded {Scene.Duration} s");
    pending = Scene.Actions.OrderBy(a => a.At).ToList();
    foreach (var action in pending) Actions.Validate(action);
    if (Scene.Autoplay is { Extract: not ("never" or "points" or "stall" or "bar") })
      throw new ArgumentException("autoplay.extract must be never, points, stall or bar");
    if (Scene.Autoplay is { Profile.Length: > 0 } && scene >= 0)
    {
      Scene.Autoplay.Profile = Path.GetFullPath(Scene.Autoplay.Profile, Path.GetDirectoryName(Path.GetFullPath(Argument(scene))));
      Autoplay.LoadProfile(Scene.Autoplay);
    }
    if (Scene.Demo) DemoLimits.Override = true;
    Active = true;
    AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();
    return true;
  }

  public static Settings CreateSettings() => new()
  {
    Width = WindowWidth, Height = WindowHeight, IsFullscreen = false, IsBorderless = false,
    IsFixedTimeStep = false, IsVSync = false, MusicVolume = 0,
    Language = Scene?.Language ?? "en",
    // Benchmarks keep sound processing active at zero volume; footage uses full SFX volume.
    SfxVolume = Scene?.Benchmark == true ? 0f : 1f
  };

  // Called at the start of GameMain.Update; returns the fixed-step time for this frame.
  public static GameTime BeginUpdate(GameMain game)
  {
    var step = TimeSpan.FromSeconds(1.0 / Scene.Fps);
    try
    {
      if (phase == Phase.Boot)
      {
        if (GameplayPreloader.Error != null) throw new InvalidOperationException($"Asset failed to load: {GameplayPreloader.Error}");
        if (game.StartupReady && !AsyncContent.AssetManager.IsLoadingContent() && GameplayPreloader.Ready) Setup(game);
        return new GameTime(TimeSpan.Zero, step);
      }
      if (phase == Phase.Run)
      {
        if (!drawnThisFrame && RecordsFrame(frame)) throw new InvalidOperationException($"Frame {frame} was not drawn");
        long now = Stopwatch.GetTimestamp();
        if (frameOpen)
        {
          if (GC.CollectionCount(0) != collectionsAtFrameStart) gcFrames.Add(frameMs.Count);
          frameMs.Add(Stopwatch.GetElapsedTime(frameStart, now).TotalMilliseconds);
          frameIndices.Add(measuredFrameIndex);
        }
        frameOpen = false;
        frameStart = now;
        collectionsAtFrameStart = GC.CollectionCount(0);
        frame++;
        drawnThisFrame = false;
        if (frame == warmupFrames) StartRecording();
        if (frame % (Scene.Fps * 2) == 0)
          Console.WriteLine($"CAPTURE PROGRESS: {Time:F2}s, {recorded}/{recordFrames} frames recorded");
        // Time-lapse: steps between recorded frames only simulate.
        if (frame >= warmupFrames && !RecordsFrame(frame)) game.SuppressDraw();
        // Leave all updates and scripted actions intact. Draw the last second at the
        // normal cadence so effects and HUD layout settle before the first encoded frame.
        if (frame < warmupFrames - Scene.Fps && frame % Scene.WarmupRenderInterval != 0)
          game.SuppressDraw();
        RunActions();
        if (Scene.Autoplay != null && frame >= warmupFrames) Autoplay.Update(Scene.Autoplay, GameTime);
        TrackAbilities();
        Pointer.Commit();
      }
    }
    catch (Exception e) { Fail(game, e); }
    return new GameTime(TimeSpan.FromTicks(step.Ticks * Math.Max(0, frame)), step);
  }

  private static void ReadBackFrame(GameMain game)
  {
    var world = BaseGame.renderTarget2;
    if (world.Width != RenderWidth || world.Height != RenderHeight)
      throw new InvalidOperationException($"World target is {world.Width}x{world.Height}, expected {RenderWidth}x{RenderHeight}");
    var source = Scene.Hud || world.Width != Scene.Width || world.Height != Scene.Height ? Compose(game.GraphicsDevice) : world;
    if (source.Width != Scene.Width || source.Height != Scene.Height)
      throw new InvalidOperationException($"Render target is {source.Width}x{source.Height}, expected {Scene.Width}x{Scene.Height}");
    pixels ??= new byte[source.Width * source.Height * 4];
    source.GetData(pixels);
    if (!Scene.Benchmark)
    {
      encoder ??= StartEncoder(source.Width, source.Height);
      encoder.StandardInput.BaseStream.Write(pixels);
    }
    foreach (double still in Scene.Stills.Where(t => (int)Math.Round(t * Scene.Fps) == recorded))
      SaveStill(still, source.Width, source.Height);
  }

  // The first recorded frame: benchmark.sh attaches its trace here.
  private static void StartRecording()
  {
    Console.WriteLine("CAPTURE RECORDING");
    allocatedAtStart = GC.GetTotalAllocatedBytes();
    for (int generation = 0; generation < collectionsAtStart.Length; generation++)
      collectionsAtStart[generation] = GC.CollectionCount(generation);
    pauseAtStart = GC.GetTotalPauseDuration();
    collectionAtStart = CollectionTotals();
  }

  private static double[] collectionAtStart, collectionAtHalf;

  private static double[] CollectionTotals()
  {
    var meter = UpgradeManager.Instance?.Collection;
    var totals = new double[GemCollectionMeter.RowCount];
    if (meter != null)
      for (int row = 0; row < totals.Length; row++) totals[row] = meter.ThisRun(row);
    return totals;
  }

  private static Dictionary<string, double> CollectionSince(double[] start)
  {
    if (start == null) return null;
    var now = CollectionTotals();
    var rows = new Dictionary<string, double>();
    for (int row = 0; row < now.Length; row++)
      if (GemCollectionMeter.IsRow(row) && now[row] - start[row] > 0)
        rows[GemCollectionMeter.RowName(row)] = Math.Round(now[row] - start[row]);
    return rows;
  }

  // Called at the start of GameMain.Draw.
  public static void BeginDraw(GraphicsDevice device)
  {
    if (phase != Phase.Run) return;
    drawStart = Stopwatch.GetTimestamp();
    metricsAtDraw = device.Metrics;
  }

  // Called after GameMain.Draw: reads the finished world (and HUD) image back.
  public static void EndDraw(GameMain game)
  {
    if (phase != Phase.Run) return;
    drawnThisFrame = true;
    if (!RecordsFrame(frame)) return;
    try
    {
      bool stillDue = Scene.Stills.Any(t => (int)Math.Round(t * Scene.Fps) == recorded);
      bool checkpointDue = Scene.Benchmark && (recorded + 1) % (Scene.Fps * 30) == 0 && recorded + 1 < recordFrames;
      if (Scene.Benchmark && !stillDue && !checkpointDue)
      {
        if (settleFrames > 0)
          settleFrames--;
        else
        {
          long now = Stopwatch.GetTimestamp();
          updateMs.Add(Stopwatch.GetElapsedTime(frameStart, drawStart).TotalMilliseconds);
          drawMs.Add(Stopwatch.GetElapsedTime(drawStart, now).TotalMilliseconds);
          var metrics = game.GraphicsDevice.Metrics;
          drawCalls += metrics.DrawCount - metricsAtDraw.DrawCount;
          targetSwitches += metrics.TargetCount - metricsAtDraw.TargetCount;
          primitives += metrics.PrimitiveCount - metricsAtDraw.PrimitiveCount;
          awakeGems += UpdateSystem2.Instance?.UpdatingGemCount ?? 0;
          rebuiltQuads += RenderGemSystem.Instance?.RebuiltQuadsLastFrame ?? 0;
          frameOpen = true;
          measuredFrameIndex = recorded;
        }
      }
      else if (!stillDue && checkpointDue)
      {
        // Exclude report serialization and its settling frames from game timings.
        settleFrames = 2;
      }
      else
      {
        ReadBackFrame(game);
        if (Scene.Benchmark) settleFrames = 2;
      }
      if (recorded % Math.Max(1, Scene.Fps / 4) == 0) Sample();
      recorded++;
      if (recorded == recordFrames / 2) collectionAtHalf = CollectionTotals();
      if (recorded >= recordFrames) Finish(game);
      else if (checkpointDue)
      {
        WriteReport(completed: false);
        Console.WriteLine($"CAPTURE CHECKPOINT: {recorded} frames -> {Path.ChangeExtension(Scene.Output, ".capture.json")}");
      }
    }
    catch (Exception e) { Fail(game, e); }
  }

  private static void Setup(GameMain game)
  {
    GumService.Default.Root.Children.Clear();
    GumService.Default.ModalRoot.Children.Clear();
    GameMain.CurrentMenu = "";
    GameMain.IsPaused = false;

    // The title screen plays as it does on launch; there is no session to stage.
    if (Scene.MainMenu)
      game.ShowMainMenu();
    else if (!Stage(game))
      return;

    AudioManager.SoundPlayed += OnSoundPlayed;
    report = new CaptureReport { Video = Scene.Output, Width = Scene.Width, Height = Scene.Height, Fps = Scene.Fps, Scene = Scene };
    clock.Start();
    phase = Phase.Run;
    frame = -1;
    Console.WriteLine($"CAPTURE: {(Scene.MainMenu ? "main menu" : Scene.Preset)}, {Scene.Width}x{Scene.Height} at {Scene.Fps} fps, " +
      $"{Scene.Warmup}s warmup + {Scene.Duration}s -> {Scene.Output}");
  }

  // Loads the scene's preset and save changes into a game session. False when only writing the catalog.
  private static bool Stage(GameMain game)
  {
    // A fresh session first, so the upgrade trees exist for building the preset.
    game.CaptureScreens.ReplaceScreen(new UntitledGemGameGameScreen(game, true));
    var first = UntitledGemGameGameScreen.Instance;
    if (first == null || UpgradeManager.CurrentUpgrades.UpgradeButtons.Count == 0)
      throw new InvalidOperationException("Game screen did not initialise");
    if (listPath != null)
    {
      File.WriteAllText(listPath, JsonSerializer.Serialize(Catalog.Build(), CaptureJsonContext.Default.CaptureCatalog));
      Console.WriteLine($"CAPTURE LIST: {listPath}");
      phase = Phase.Done;
      game.Exit();
      return false;
    }

    var save = Staging.BuildSave(Scene, UpgradeManager.CurrentUpgrades);
    if (!new GameSaveStore(SavePath).Save(save)) throw new InvalidOperationException("Could not write the staged save");
    first.DiscardProgressOnUnload();
    game.CaptureScreens.ReplaceScreen(new UntitledGemGameGameScreen(game));
    var screen = UntitledGemGameGameScreen.Instance;
    if (screen == first) throw new InvalidOperationException("Staged session did not load");
    if (Scene.FramePlanet is float share)
    {
      float radius = 93f * PlanetPresentation.PlanetSize(screen.State.CoreFractures, UpgradeManager.Instance.ExpandSpaceLevel);
      // Never closer than 3: a small early planet would otherwise put the ship right up against it.
      float framed = Math.Min(3f, share * RenderWidth / (2f * radius));
      // As a stat, so it stays on top of later upgrade changes like any other scene stat.
      using var value = JsonDocument.Parse(framed.ToString(System.Globalization.CultureInfo.InvariantCulture));
      Scene.Stats["CameraZoomScale"] = value.RootElement.Clone();
      Console.WriteLine($"CAPTURE FRAME: planet radius {radius:0}, camera zoom {framed:0.00}");
    }
    Staging.ApplyStats(Scene.Stats);
    // Cooldowns were set while loading; restart them so cooldown stats count from the first frame.
    foreach (var ability in HomeBase.Instance.ActiveAbilities.Where(a => a is not EmptyAbility))
      ability.CooldownTime = ability.MaxCooldownTime;
    var upgrades = UpgradeManager.Instance.UG;
    upgrades.CameraZoomScale *= Scene.Zoom;
    screen.m_camera.Zoom = upgrades.CameraZoomScale;
    foreach (var id in Scene.Save.Equip ?? new())
      if (!HomeBase.Instance.GetEquippedAbilities().Contains(Actions.AbilityId(id)))
        throw new InvalidOperationException($"Ability {id} could not be equipped (not enough ability slots?)");
    return true;
  }

  private static void RunActions()
  {
    double t = Time;
    double halfFrame = 0.5 / Scene.Fps;
    while (pending.Count > 0 && pending[0].At <= t + halfFrame)
    {
      var action = pending[0];
      pending.RemoveAt(0);
      Log("action", action.Do + (action.Id != null ? ":" + action.Id : action.Name != null ? ":" + action.Name : ""));
      var behaviour = Actions.Start(action);
      if (behaviour != null) running.Add(behaviour);
    }
    running.RemoveAll(behaviour => behaviour(t));
  }

  // Automatic abilities fire on cooldown; log each activation as a cut point. Timed
  // abilities become active; instant ones (no duration) only restart their cooldown.
  private static void TrackAbilities()
  {
    var home = HomeBase.Instance;
    if (home == null) return;
    foreach (var ability in home.ActiveAbilities)
    {
      if (ability is EmptyAbility) continue;
      bool wasActive = activeAbilities.Contains(ability);
      int previousCooldown = cooldowns.GetValueOrDefault(ability, ability.CooldownTime);
      bool restarted = !ability.IsActive && !wasActive && ability.CooldownTime > previousCooldown;
      if ((ability.IsActive && !wasActive) || restarted) Log("ability", HomeBase.GetAbilityUpgradeId(ability));
      if (ability.IsActive) activeAbilities.Add(ability); else activeAbilities.Remove(ability);
      cooldowns[ability] = ability.CooldownTime;
    }
  }

  // Stops recording this many seconds of footage from now, if the take would run longer.
  internal static void EndAfter(double seconds)
    => recordFrames = Math.Min(recordFrames, recorded + Math.Max(1, (int)Math.Round(seconds * Scene.Fps)));

  internal static void Log(string type, string id, double[] position = null)
  {
    if (report == null || frame < warmupFrames) return;
    report.Events.Add(new CaptureEvent { T = Math.Round(Time, 4), Type = type, Id = id, Pos = position });
  }

  private static void OnSoundPlayed(SoundEffect effect, float volume, float pitch, float pan)
  {
    if (phase != Phase.Run || frame < warmupFrames) return;
    report.Events.Add(new CaptureEvent { T = Math.Round(Time, 4), Type = "sound", File = effect.Name,
      Volume = volume, Pitch = pitch, Pan = pan });
  }

  private static void Sample()
  {
    // An ending can return to the title screen during a gameplay capture.
    if (Scene.MainMenu || GameMain.CurrentMenu == "MainMenu") return;
    var screen = UntitledGemGameGameScreen.Instance;
    var state = screen.State;
    var factory = EntityFactory.Instance;
    var fleet = factory.Harvesters.Values.Concat(factory.AdvancedHarvesters.Values)
      .Concat(factory.PerimeterHarvesters.Values).Concat(factory.ExpertHarvesters.Values)
      .Concat(factory.UltimateHarvesters.Values).Select(entity => entity.Get<Harvester>()).ToList();
    report.Samples.Add(new CaptureSample
    {
      T = Math.Round(Time, 4),
      Gems = PrestigeProgression.AddSaturating(state.CurrentRedGemCount, UntitledGemGameGameScreen.DeliveredUncounted),
      GemsPerMinute = screen.CaptureGemsPerMinute,
      DamagePerMinute = Math.Round(screen.DamagePerMinute),
      CoreFractures = state.CoreFractures,
      EarnedThisRun = state.RedGemsEarnedThisRun,
      SustainedIncome = Math.Round(state.Income.PerMinute),
      PrestigeBar = Math.Round(state.PrestigeEcho + state.PrestigeProgress, 4),
      PrestigePending = state.PendingPrestigePoints,
      PrestigeEarned = state.PrestigePointsEarned,
      Extractions = state.CoreExtractions,
      GemValue = UpgradeManager.Instance.GemLoreMultiplier,
      ActiveGems = HarvesterCollectionSystem.Instance.flatSpatialHash.NumActiveGems,
      FleetShips = fleet.Count,
      ShipsWaitingForFuel = fleet.Count(ship => ship.CurrentState is Harvester.HarvesterState.OutOfFuel
        or Harvester.HarvesterState.RequestingFuel),
      ShipsRefueling = fleet.Count(ship => ship.CurrentState == Harvester.HarvesterState.Refueling),
      Performance = Scene.Benchmark ? new CapturePerformanceSample
      {
        LiveGems = UpdateSystem2.Instance.LiveGemCount,
        AwakeGems = UpdateSystem2.Instance.UpdatingGemCount,
        RenderedGems = RenderGemSystem.Instance.GemCount,
        ParkedGems = EntityFactory.Instance.ParkedGemCount,
        GpuCollectingGems = UpdateSystem2.Instance.GpuCollectingCount,
        PendingGemSpawns = EntityFactory.Instance.PendingGemSpawnCount,
        SpatialCells = HarvesterCollectionSystem.Instance.flatSpatialHash._tableSize,
        ManagedHeapMb = Math.Round(GC.GetTotalMemory(false) / (1024d * 1024d), 2),
      } : null,
      Upgrades = UpgradeManager.CurrentUpgrades.UpgradeButtons.Values
        .Concat(UpgradeManager.CurrentUpgrades.UpgradeButtonsAbilities.Values)
        .Concat(UpgradeManager.CurrentUpgrades.UpgradeButtonsMeta.Values).Sum(b => b.CurrentLevel),
      DamageBySource = state.Damage.RunTotals(),
    });
  }

  private static RenderTarget2D Compose(GraphicsDevice device)
  {
    composed ??= new RenderTarget2D(device, Scene.Width, Scene.Height);
    composeBatch ??= new SpriteBatch(device);
    var bounds = new Rectangle(0, 0, Scene.Width, Scene.Height);
    device.SetRenderTarget(composed);
    device.Clear(Color.Black);
    composeBatch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp);
    composeBatch.Draw(BaseGame.renderTarget2, bounds, Color.White * (Scene.Hud ? 1 - BaseGame.DimmingFactor : 1));
    composeBatch.End();
    if (Scene.Hud)
    {
      composeBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.LinearClamp);
      composeBatch.Draw(BaseGame._renderTargetHud, bounds, Color.White);
      // The player's mouse over the UI (the real OS cursor is not part of an offscreen render).
      if (Pointer.Visible)
      {
        float scale = Scene.Width / (float)RenderWidth * (Pointer.Left ? 0.88f : 1f);
        var tip = Pointer.State.Position.ToVector2() * (Scene.Width / (float)RenderWidth);
        composeBatch.Draw(CursorTexture(device), tip, null, Color.White, 0, Vector2.Zero, scale, SpriteEffects.None, 0);
      }
      composeBatch.End();
    }
    device.SetRenderTarget(null);
    return composed;
  }

  private static Texture2D cursorTexture;

  // A classic arrow pointer sized for a 4K HUD: white fill with a dark outline, tip at (0, 0).
  private static Texture2D CursorTexture(GraphicsDevice device)
  {
    if (cursorTexture != null) return cursorTexture;
    const int width = 50, height = 74, outline = 4;
    Vector2[] shape = [new(3, 3), new(3, 58), new(16, 46), new(26, 69), new(36, 64), new(26, 42), new(43, 42)];
    var pixels = new Color[width * height];
    for (int y = 0; y < height; y++)
      for (int x = 0; x < width; x++)
      {
        var point = new Vector2(x + 0.5f, y + 0.5f);
        bool inside = false;
        float distance = float.MaxValue;
        for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
        {
          var a = shape[i]; var b = shape[j];
          if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
          var edge = b - a;
          float t = Math.Clamp(Vector2.Dot(point - a, edge) / edge.LengthSquared(), 0, 1);
          distance = Math.Min(distance, Vector2.Distance(point, a + edge * t));
        }
        pixels[y * width + x] = inside && distance > outline ? Color.White
          : inside || distance <= outline ? new Color(10, 16, 24) : Color.Transparent;
      }
    cursorTexture = new Texture2D(device, width, height);
    cursorTexture.SetData(pixels);
    return cursorTexture;
  }

  private static Process StartEncoder(int width, int height)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(Scene.Output));
    var start = new ProcessStartInfo("ffmpeg") { RedirectStandardInput = true, UseShellExecute = false };
    if (Path.GetExtension(Scene.Output).Equals(".png", StringComparison.OrdinalIgnoreCase))
    {
      foreach (var argument in new[] { "-y", "-loglevel", "error", "-f", "rawvideo", "-pixel_format", "rgba",
        "-video_size", $"{width}x{height}", "-i", "pipe:0", "-frames:v", "1", "-update", "1", "-pix_fmt", "rgb24", Scene.Output })
        start.ArgumentList.Add(argument);
      return Process.Start(start) ?? throw new InvalidOperationException("Could not start ffmpeg");
    }
    string codec = Scene.Encoder switch
    {
      "nvenc" => "nvenc",
      "x264" => "x264",
      "auto" => HasEncoder("h264_nvenc") ? "nvenc" : "x264",
      _ => throw new ArgumentException($"Unknown encoder {Scene.Encoder}; use auto, nvenc or x264")
    };
    string[] arguments =
    [
      "-y", "-loglevel", "error", "-f", "rawvideo", "-pixel_format", "rgba",
      "-video_size", $"{width}x{height}", "-framerate", Scene.Fps.ToString(), "-i", "pipe:0", "-an",
      .. codec == "nvenc"
        ? new[] { "-c:v", "h264_nvenc", "-preset", "p6", "-tune", "hq", "-rc", "vbr", "-cq", Scene.Quality.ToString(), "-b:v", "0", "-profile:v", "high" }
        : new[] { "-c:v", "libx264", "-preset", Scene.EncoderPreset, "-crf", Scene.Quality.ToString() },
      "-pix_fmt", "yuv420p", "-movflags", "+faststart", Scene.Output
    ];
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    return Process.Start(start) ?? throw new InvalidOperationException("Could not start ffmpeg");
  }

  // The same RGBA frame the video gets, written losslessly (alpha dropped as in the video).
  private static void SaveStill(double time, int width, int height)
  {
    // Invariant: the game's language sets the current culture, which would put commas in file names.
    string path = FormattableString.Invariant($"{Path.ChangeExtension(Scene.Output, null)}_{time:0.00}s.png");
    var start = new ProcessStartInfo("ffmpeg") { RedirectStandardInput = true, UseShellExecute = false };
    foreach (var argument in new[] { "-y", "-loglevel", "error", "-f", "rawvideo", "-pixel_format", "rgba",
      "-video_size", $"{width}x{height}", "-i", "pipe:0", "-frames:v", "1", "-pix_fmt", "rgb24", path })
      start.ArgumentList.Add(argument);
    using var still = Process.Start(start) ?? throw new InvalidOperationException("Could not start ffmpeg");
    still.StandardInput.BaseStream.Write(pixels);
    still.StandardInput.Close();
    still.WaitForExit();
    if (still.ExitCode != 0) throw new InvalidOperationException($"ffmpeg could not write {path}");
    Log("still", path);
  }

  private static bool HasEncoder(string name)
  {
    try
    {
      var info = new ProcessStartInfo("ffmpeg", "-hide_banner -encoders") { RedirectStandardOutput = true, UseShellExecute = false };
      using var process = Process.Start(info);
      string output = process.StandardOutput.ReadToEnd();
      process.WaitForExit();
      return output.Contains(" " + name + " ");
    }
    catch (Exception) { return false; }
  }

  private static void Finish(GameMain game)
  {
    if (encoder != null)
    {
      encoder.StandardInput.Close();
      encoder.WaitForExit();
      if (encoder.ExitCode != 0) throw new InvalidOperationException($"ffmpeg exited with {encoder.ExitCode}");
      encoder.Dispose();
      encoder = null;
    }
    WriteReport(completed: true);
    if (Scene.Benchmark)
    {
      Console.WriteLine(FormattableString.Invariant($"BENCHMARK: {report.Benchmark.Frames} frames, mean {report.Benchmark.Frame.Mean} ms, ") +
        FormattableString.Invariant($"p99 {report.Benchmark.Frame.P99} ms, max {report.Benchmark.Frame.Max} ms"));
    }
    Console.WriteLine($"CAPTURE DONE: {recorded} frames in {report.RenderSeconds}s -> {Scene.Output}");
    phase = Phase.Done;
    game.Exit();
  }

  private static void WriteReport(bool completed)
  {
    report.Frames = recorded;
    report.Completed = completed;
    report.RenderSeconds = Math.Round(clock.Elapsed.TotalSeconds, 1);
    if (Scene.Benchmark) report.Benchmark = MeasuredBenchmark();
    report.Collection = CollectionSince(collectionAtStart);
    report.CollectionLate = CollectionSince(collectionAtHalf);
    string path = Path.ChangeExtension(Scene.Output, ".capture.json");
    File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(report, CaptureJsonContext.Default.CaptureReport));
    File.Move(path + ".tmp", path, overwrite: true);
  }

  private static BenchmarkReport MeasuredBenchmark()
  {
    static FrameStats Stats(List<double> values)
    {
      if (values.Count == 0) return new FrameStats();
      var sorted = values.OrderBy(v => v).ToArray();
      double At(double share) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(share * sorted.Length) - 1)];
      return new FrameStats
      {
        Mean = Math.Round(sorted.Average(), 3), P50 = Math.Round(At(0.5), 3), P95 = Math.Round(At(0.95), 3),
        P99 = Math.Round(At(0.99), 3), Max = Math.Round(sorted[^1], 3),
      };
    }
    var ships = new List<(Harvester Ship, MonoGame.Extended.Transform2 Transform)>();
    HarvesterCollectionSystem.Instance?.CollectFlyingShips(ships);
    return new BenchmarkReport
    {
      Frames = frameMs.Count,
      Frame = Stats(frameMs),
      Update = Stats(updateMs),
      Draw = Stats(drawMs),
      FramesOver16 = frameMs.Count(ms => ms > 1000.0 / 60),
      FramesOver33 = frameMs.Count(ms => ms > 1000.0 / 30),
      AllocatedKbPerFrame = Math.Round((GC.GetTotalAllocatedBytes() - allocatedAtStart) / 1024.0 / Math.Max(1, recorded), 1),
      Gen0Collections = GC.CollectionCount(0) - collectionsAtStart[0],
      Gen1Collections = GC.CollectionCount(1) - collectionsAtStart[1],
      Gen2Collections = GC.CollectionCount(2) - collectionsAtStart[2],
      GcPauseMs = Math.Round((GC.GetTotalPauseDuration() - pauseAtStart).TotalMilliseconds, 1),
      ActiveGems = HarvesterCollectionSystem.Instance?.flatSpatialHash.NumActiveGems ?? 0,
      FlyingShips = ships.Count,
      LiveGems = UpdateSystem2.Instance?.LiveGemCount ?? 0,
      RenderedGems = RenderGemSystem.Instance?.GemCount ?? 0,
      ParkedGems = EntityFactory.Instance?.ParkedGemCount ?? 0,
      FrameMs = frameMs.Select(ms => Math.Round(ms, 2)).ToList(),
      FrameIndices = frameIndices.ToList(),
      GcFrames = gcFrames.ToList(),
      DrawCalls = Math.Round((double)drawCalls / Math.Max(1, drawMs.Count), 1),
      TargetSwitches = Math.Round((double)targetSwitches / Math.Max(1, drawMs.Count), 1),
      Primitives = Math.Round((double)primitives / Math.Max(1, drawMs.Count)),
      AwakeGems = Math.Round((double)awakeGems / Math.Max(1, drawMs.Count)),
      RebuiltQuads = Math.Round((double)rebuiltQuads / Math.Max(1, drawMs.Count)),
    };
  }

  private static void Fail(GameMain game, Exception error)
  {
    if (phase == Phase.Done) return;
    phase = Phase.Done;
    ExitCode = 1;
    Console.Error.WriteLine($"CAPTURE FAILED: {error.Message}");
    Console.Error.WriteLine(error.StackTrace);
    try { encoder?.Kill(); encoder?.WaitForExit(); } catch (Exception) { }
    encoder = null;
    if (Scene.Output != null && File.Exists(Scene.Output) && recorded < recordFrames) File.Delete(Scene.Output);
    game.Exit();
  }

  private static void Cleanup()
  {
    try { encoder?.Kill(); } catch (Exception) { }
    try { if (workDirectory != null) Directory.Delete(workDirectory, true); } catch (Exception) { }
  }
}
#endif
