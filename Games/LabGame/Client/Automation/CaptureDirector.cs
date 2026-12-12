#if !WEB
using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client.Automation;

/// <summary>Game states a capture waits for.</summary>
public enum CaptureUntil
{
  Menu,
  Lobby,
  Entrance,
  Combat,
  Elite,
  Boss,
  /// <summary>A combat room with an objective (hold, protect, survive...), not a boss.</summary>
  Objective,
  Reward,
  /// <summary>A legendary offer waits (after a boss).</summary>
  Legendary,
  Doors,
  Shop,
  Down,
  Room,
  Act,
  Defeat,
  Victory,
  End,
  /// <summary>Online: hosting or joining failed (the menu or join screen shows why).</summary>
  Failed,
  /// <summary>Online: the game ended with the connection (the host left, the link died).</summary>
  Ended,
}

/// <summary>One --capture: <c>&lt;until&gt;[:param][+panel][@anchor]=file.png</c>.</summary>
public sealed record CaptureSpec(string Text, CaptureUntil Until, float? Param, string? Panel, string? Anchor, string Path)
{
  private static readonly string[] Panels = ["rewards", "build", "shop", "pause", "settings", "join", "help"];

  /// <exception cref="ArgumentException">The spec is malformed.</exception>
  public static CaptureSpec Parse(string text)
  {
    int eq = text.LastIndexOf('=');
    if (eq <= 0) throw new ArgumentException($"--capture '{text}': expected <until>[+panel][@anchor]=<file.png>.");
    string path = text[(eq + 1)..];
    string left = text[..eq];
    string? anchor = null, panel = null;
    int at = left.IndexOf('@');
    if (at >= 0)
    {
      anchor = left[(at + 1)..];
      left = left[..at];
      if (anchor.Length == 0) throw new ArgumentException($"--capture '{text}': empty anchor.");
    }
    int plus = left.IndexOf('+');
    if (plus >= 0)
    {
      panel = left[(plus + 1)..];
      left = left[..plus];
      if (Array.IndexOf(Panels, panel) < 0) throw new ArgumentException($"--capture '{text}': panel must be one of {string.Join(", ", Panels)}.");
    }
    float? param = null;
    int colon = left.IndexOf(':');
    if (colon >= 0)
    {
      string p = left[(colon + 1)..];
      left = left[..colon];
      if (!float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || v < 0f)
        throw new ArgumentException($"--capture '{text}': '{p}' is not a number.");
      param = v;
    }
    if (!Enum.TryParse(left, ignoreCase: true, out CaptureUntil until) || int.TryParse(left, out _))
      throw new ArgumentException($"--capture '{text}': unknown state '{left}'.");
    if (until is CaptureUntil.Room or CaptureUntil.Act && param == null)
      throw new ArgumentException($"--capture '{text}': {left} needs a number, e.g. {left}:2.");
    if (anchor != null && anchor.StartsWith("aim:", StringComparison.Ordinal)
      && (!int.TryParse(anchor[4..], NumberStyles.None, CultureInfo.InvariantCulture, out int slot) || slot < 1 || slot >= SimConst.AbilitySlots))
      throw new ArgumentException($"--capture '{text}': aim needs an ability key 1-{SimConst.AbilitySlots - 1}.");
    return new CaptureSpec(text, until, param, panel, anchor, path);
  }
}

/// <summary>What the director drives: the game's screens.</summary>
public interface ICaptureHost
{
  bool InMenu { get; }
  GameScreen? Screen { get; }
  Ui Ui { get; }
  Camera Camera { get; }
  Point FrameSize { get; }

  /// <summary>Starts a solo session from the menu: the lobby, or straight into the run.</summary>
  GameScreen StartSolo(bool intoRun, bool localBot);
  void OpenMenuSettings();
  void OpenMenuHelp();
  void OpenJoinPage();

  /// <summary>Launched with --host or --join: captures follow an online game.</summary>
  bool OnlineMode { get; }
  bool OnlineStarted { get; }
  void StartOnline();

  /// <summary>Why hosting or joining failed, while no game runs.</summary>
  string? ConnectError { get; }
}

/// <summary>
/// Reaches game states for screenshots: bots play (the local hero too), the simulation runs
/// many ticks per frame until the state is reached, then real-time frames settle the view,
/// a screen or tooltip is opened, and the frame is saved. Several captures run in order in
/// one session. Online games (--host, --join) cannot be fast-forwarded: they run in real time
/// and the director only watches for the state.
/// </summary>
public sealed class CaptureDirector
{
  private enum Stage
  {
    Start,
    Seeking,
    Settling,
    Done,
  }

  private const int TicksPerFrame = 45;

  private readonly List<CaptureSpec> specs = new();
  private readonly int settleFrames;
  private readonly long timeoutTicks;
  private Stage stage = Stage.Start;
  private int index;
  private int settleLeft;
  private double ticks;
  private bool holding;
  private int aimSlot = -1;

  public CaptureDirector(LaunchOptions options)
  {
    foreach (string text in options.Captures) specs.Add(CaptureSpec.Parse(text));
    settleFrames = options.SettleFrames;
    timeoutTicks = (long)(options.TimeoutMinutes * 60f * SimConst.TicksPerSecond);
  }

  public bool Seeking => stage == Stage.Seeking;

  /// <summary>Seeking runs many ticks per frame (solo); online games seek in real time.</summary>
  public bool FastForward { get; private set; } = true;
  public bool Finished => stage == Stage.Done;
  public int ExitCode { get; private set; }

  /// <summary>Set on the frame to save; the game saves it in Draw and calls <see cref="Captured"/>.</summary>
  public string? CapturePath { get; private set; }

  private CaptureSpec Spec => specs[index];

  /// <summary>Advances the plan; returns the device input for this frame.</summary>
  public DeviceInput Update(ICaptureHost host)
  {
    if (stage == Stage.Done || index >= specs.Count)
    {
      stage = Stage.Done;
      return default;
    }
    var spec = Spec;
    if (stage == Stage.Start)
    {
      if (spec.Until == CaptureUntil.Menu)
      {
        if (!host.InMenu) return Fail($"'{spec.Text}': the menu is only reachable as the first capture.");
        if (spec.Panel == "settings") host.OpenMenuSettings();
        if (spec.Panel == "help") host.OpenMenuHelp();
        if (spec.Panel == "join") host.OpenJoinPage();
        BeginSettling();
      }
      else if (host.OnlineMode && host.Screen == null)
      {
        // Online: open or join the room, then wait for the game (or for the failure).
        FastForward = false;
        if (!host.OnlineStarted) host.StartOnline();
        if (host.ConnectError != null)
        {
          if (spec.Until != CaptureUntil.Failed) return Fail($"'{spec.Text}': could not get online: {host.ConnectError}");
          Console.WriteLine($"CAPTURE REACHED: {spec.Text}  ({host.ConnectError})");
          BeginSettling();
        }
        else if (Expired()) return default;
      }
      else if (spec.Until == CaptureUntil.Failed)
      {
        return Fail($"'{spec.Text}': the game is already online.");
      }
      else if (host.Screen == null)
      {
        bool lobby = spec.Until == CaptureUntil.Lobby;
        host.StartSolo(intoRun: !lobby, localBot: !lobby);
        if (lobby) BeginSettling();
        else stage = Stage.Seeking;
      }
      else if (spec.Until == CaptureUntil.Lobby)
      {
        if (host.Screen.Phase != RunPhase.Lobby) return Fail($"'{spec.Text}': the lobby is past.");
        // lobby:N waits until N players are in the room (online); the bot holds still meanwhile.
        if (host.Screen.Client is IBotDriven driven) driven.LocalBotSuspended = true;
        holding = true;
        if (host.Screen.Client.Session.RunView.Players.Count >= (int)(spec.Param ?? 0f)) BeginSettling();
        else if (Expired()) return default;
      }
      else
      {
        EnsureBot(host.Screen);
        stage = Stage.Seeking;
      }
    }
    if (stage == Stage.Settling)
    {
      var input = SettleInput(host);
      if (--settleLeft <= 0) CapturePath = spec.Path;
      return input;
    }
    return default;
  }

  /// <summary>Counts a waiting frame toward the timeout; true (and failed) once it ran out.</summary>
  private bool Expired()
  {
    ticks += SimConst.TicksPerSecond / 60.0;
    if (ticks <= timeoutTicks) return false;
    Timeout();
    return true;
  }

  /// <summary>Whether the run is over and the spec can no longer be reached.</summary>
  private static bool RunOverBefore(CaptureSpec spec, ClientSession client) =>
    client.Session.RunView.Phase is RunPhase.Victory or RunPhase.Defeat
    && spec.Until is not (CaptureUntil.Victory or CaptureUntil.Defeat or CaptureUntil.End);

  private void Missed(string why)
  {
    Console.Error.WriteLine($"CAPTURE MISSED: '{Spec.Text}': {why}.");
    for (int k = index + 1; k < specs.Count; k++) Console.Error.WriteLine("  missed: " + specs[k].Text);
    ExitCode = 1;
    stage = Stage.Done;
  }

  private void Timeout()
  {
    Console.Error.WriteLine(FormattableString.Invariant($"CAPTURE TIMEOUT: '{Spec.Text}' not reached after {ticks / SimConst.TicksPerSecond / 60.0:0.0} game minutes."));
    for (int k = index; k < specs.Count; k++) Console.Error.WriteLine("  missed: " + specs[k].Text);
    ExitCode = 1;
    stage = Stage.Done;
  }

  private DeviceInput Fail(string message)
  {
    Console.Error.WriteLine("CAPTURE FAILED: " + message);
    ExitCode = 1;
    stage = Stage.Done;
    return default;
  }

  private void BeginSettling()
  {
    stage = Stage.Settling;
    settleLeft = settleFrames;
  }

  private static void EnsureBot(GameScreen screen)
  {
    if (screen.Client is IBotDriven driven && !driven.LocalBotActive)
    {
      var session = screen.Client.Session;
      var hero = session.RunView.Player(session.LocalPlayerId)?.Build.HeroId ?? -1;
      driven.DriveLocalWithBot(hero >= 0 ? hero : Content.Heroes.All[0].Id);
    }
  }

  /// <summary>
  /// Moves toward the current spec instead of the screen's own update: solo games run many
  /// ticks per frame; online games update normally (real time) and are checked once a frame.
  /// </summary>
  public void Seek(GameScreen screen, InputSampler input, float seconds)
  {
    var spec = Spec;
    var client = screen.Client;
    bool reached = false;
    if (client is LocalClientSession local)
    {
      for (int i = 0; i < TicksPerFrame; i++)
      {
        if (Check(spec, client))
        {
          reached = true;
          break;
        }
        if (RunOverBefore(spec, client))
        {
          Missed("the run ended first");
          return;
        }
        // To get the hero down (or the party beaten), the local bot stops fighting once combat is on.
        if (spec.Until is CaptureUntil.Down or CaptureUntil.Defeat)
          local.LocalBotSuspended = local.Local.CurrentSnapshot.Phase == RunPhase.Combat && local.Local.CurrentSnapshot.RoomTime > 1.5f;
        local.Step(1);
        ticks++;
        if (ticks > timeoutTicks)
        {
          Timeout();
          return;
        }
      }
      screen.AfterTicks(1f / 60f, null);
    }
    else
    {
      FastForward = false;
      if (spec.Until is CaptureUntil.Down or CaptureUntil.Defeat && client is IBotDriven driven)
        driven.LocalBotSuspended = client.Session.CurrentSnapshot.Phase == RunPhase.Combat && client.Session.CurrentSnapshot.RoomTime > 1.5f;
      screen.Update(input, seconds, false);
      reached = Check(spec, client);
      if (!reached && Expired()) return;
    }
    if (!reached) return;

    var view = client.Session.RunView;
    Console.WriteLine(FormattableString.Invariant(
      $"CAPTURE REACHED: {spec.Text}  (tick {client.Session.CurrentSnapshot.Tick}, act {view.Act}, room {view.RoomNumber}, {view.RoomKind}, {view.Phase})"));
    holding = spec.Panel != null || spec.Anchor != null || spec.Until is CaptureUntil.Reward or CaptureUntil.Legendary or CaptureUntil.Shop or CaptureUntil.Doors or CaptureUntil.Down;
    if (client is IBotDriven bot) bot.LocalBotSuspended = holding;
    aimSlot = spec.Anchor != null && spec.Anchor.StartsWith("aim:", StringComparison.Ordinal) ? int.Parse(spec.Anchor[4..], CultureInfo.InvariantCulture) : -1;
    switch (spec.Panel)
    {
      case "rewards": screen.OpenPanel(GamePanel.Rewards); break;
      case "build": screen.OpenPanel(GamePanel.Build); break;
      case "shop": screen.OpenPanel(GamePanel.Shop); break;
      case "pause": screen.SetPaused(true); break;
      case "settings": screen.OpenSettings(); break;
      case "help": screen.OpenHelp(firstRun: true); break;
      default:
        if (holding && spec.Until is not (CaptureUntil.Reward or CaptureUntil.Legendary or CaptureUntil.Shop)) screen.ClosePanel();
        break;
    }
    BeginSettling();
  }

  private bool Check(CaptureSpec spec, ClientSession client)
  {
    var session = client.Session;
    var view = session.RunView;
    var snap = session.CurrentSnapshot;
    var me = view.Player(session.LocalPlayerId);
    float p = spec.Param ?? -1f;
    bool combat = snap.Phase == RunPhase.Combat;
    return spec.Until switch
    {
      CaptureUntil.Entrance => snap.Phase == RunPhase.Cleared && view.RoomKind == RoomKind.Entrance,
      CaptureUntil.Combat => combat && view.RoomKind == RoomKind.Combat && snap.RoomTime >= (p >= 0f ? p : 4f),
      CaptureUntil.Elite => combat && view.Elite && snap.RoomTime >= (p >= 0f ? p : 4f),
      CaptureUntil.Objective => combat && view.RoomKind != RoomKind.Boss && view.ObjectiveLabel.Length > 0 && snap.RoomTime >= (p >= 0f ? p : 8f),
      CaptureUntil.Boss => combat && view.RoomKind == RoomKind.Boss && snap.RoomTime >= (p >= 0f ? p : 6f),
      CaptureUntil.Reward => snap.Phase == RunPhase.Cleared && me != null && me.Offers.Count > 0 && view.RoomNumber >= (p >= 0f ? p : 0f),
      CaptureUntil.Legendary => snap.Phase == RunPhase.Cleared && me != null && HasOffer(me, RewardType.Legendary),
      CaptureUntil.Doors => snap.Phase == RunPhase.Cleared && view.Doors.Count > 0 && view.RoomKind == RoomKind.Combat && me != null && me.Offers.Count == 0 && view.RoomNumber >= (p >= 0f ? p : 0f),
      CaptureUntil.Shop => snap.Phase == RunPhase.Cleared && view.RoomKind == RoomKind.Shop,
      CaptureUntil.Down => snap.TryGetHero(session.LocalPlayerId, out var h) && h.Life != HeroLife.Alive,
      CaptureUntil.Room => combat && view.RoomNumber >= p && snap.RoomTime >= 2f,
      CaptureUntil.Act => combat && view.Act >= p && snap.RoomTime >= 2f,
      CaptureUntil.Defeat => snap.Phase == RunPhase.Defeat,
      CaptureUntil.Victory => snap.Phase == RunPhase.Victory,
      CaptureUntil.End => snap.Phase is RunPhase.Victory or RunPhase.Defeat,
      CaptureUntil.Ended => client.EndedReason != null,
      _ => true,
    };
  }

  private static bool HasOffer(PlayerView player, RewardType type)
  {
    foreach (var offer in player.Offers)
      if (offer.Type == type) return true;
    return false;
  }

  private DeviceInput SettleInput(ICaptureHost host)
  {
    var spec = Spec;
    float scale = host.Ui.Scale;
    var frame = host.FrameSize;
    // Default: a little right of the centre, so the reticle shows without hiding anything.
    var mouse = new Vector2(frame.X * 0.5f + 260f * scale, frame.Y * 0.5f - 40f * scale);
    var keys = Array.Empty<Keys>();
    if (aimSlot > 0 && host.Screen is { } screen)
    {
      keys = [Keys.D1 + (aimSlot - 1)];
      mouse = AimPoint(screen, host.Camera, aimSlot);
    }
    else if (spec.Anchor != null && host.Ui.TryGetAnchor(spec.Anchor, out var rect))
      mouse = rect.Center * scale;
    return new DeviceInput(new KeyboardState(keys), mouse, false);
  }

  /// <summary>Screen point to aim ability <paramref name="slot"/> at: the nearest enemy, an ally for ally spells, or ahead of the hero.</summary>
  private static Vector2 AimPoint(GameScreen screen, Camera camera, int slot)
  {
    var scene = screen.Scene;
    if (scene.LocalHeroIndex < 0) return camera.WorldToScreen(camera.Focus);
    var hero = scene.Units[scene.LocalHeroIndex];
    var def = screen.Build.Hero?.Abilities[slot];
    bool ally = def?.Targeting == TargetingType.UnitAlly;
    float range = def != null ? MathF.Max(250f, MathF.Min(def.Range, 700f)) : 500f;
    int best = -1;
    float bestD = float.MaxValue;
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref scene.Units[i];
      if (!u.Alive || i == scene.LocalHeroIndex) continue;
      if ((u.S.Team == hero.S.Team) != ally) continue;
      float d = NVector2.Distance(u.Pos, hero.Pos);
      if (d < bestD)
      {
        bestD = d;
        best = i;
      }
    }
    NVector2 point;
    if (ally && NearestSummonByHero(scene, hero.S.Team, scene.LocalHeroIndex) is var (summon, other) && summon >= 0)
    {
      // Ally casts: point at a summon, nudged toward a hero, to show heroes win the pick.
      point = NVector2.Lerp(scene.Units[summon].Pos, scene.Units[other].Pos, 0.3f);
    }
    else if (best >= 0)
    {
      point = scene.Units[best].Pos;
      // Ground circles look best inside their range.
      if (def?.Targeting == TargetingType.Ground && bestD > range)
        point = hero.Pos + NVector2.Normalize(point - hero.Pos) * range * 0.9f;
    }
    else point = hero.Pos + new NVector2(MathF.Cos(hero.Facing), MathF.Sin(hero.Facing)) * range * 0.7f;
    return camera.WorldToScreen(point);
  }

  /// <summary>An allied summon with a hero (the caster included) within 300 units, and that hero; (-1, -1) when none.</summary>
  private static (int Summon, int Hero) NearestSummonByHero(Scene scene, Team team, int caster)
  {
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var s = ref scene.Units[i];
      if (!s.Alive || s.S.Team != team || s.S.Kind != UnitKind.Summon) continue;
      for (int j = 0; j < scene.UnitCount; j++)
      {
        ref readonly var h = ref scene.Units[j];
        if (!h.Alive || h.S.Kind != UnitKind.Hero || h.S.Team != team) continue;
        if (NVector2.Distance(h.Pos, s.Pos) < 300f) return (i, j);
      }
    }
    return (-1, -1);
  }

  /// <summary>The frame was saved: on to the next capture.</summary>
  public void Captured(ICaptureHost host)
  {
    Console.WriteLine($"CAPTURE: {Spec.Text}");
    CapturePath = null;
    index++;
    aimSlot = -1;
    if (host.Screen is { } screen)
    {
      if (holding) screen.ClosePanel();
      if (screen.Paused) screen.SetPaused(false);
      if (screen.HelpOpen) screen.CloseHelp();
      if (screen.Client is IBotDriven driven) driven.LocalBotSuspended = false;
    }
    holding = false;
    stage = index >= specs.Count ? Stage.Done : Stage.Start;
  }
}
#endif
