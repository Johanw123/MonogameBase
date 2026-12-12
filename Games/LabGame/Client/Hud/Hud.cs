using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>What the HUD needs each frame; filled in place by the game screen.</summary>
public sealed class HudContext
{
  public Scene Scene = null!;
  public RunView View = null!;
  public BuildCache Build = null!;
  public Bindings Bindings = Bindings.Default;
  /// <summary>Bottom of the portal labels around the screen's centre column (0 when none), in UI units.</summary>
  public float LabelsBottom;
  public int LocalPlayer;
  public int AimingSlot = -1;
  public float Alpha;
  public float Fps;
  public bool ShowFps;
  public bool RewardsOpen;
  public bool BuildOpen;
  public bool ShopOpen;
  public bool PanelOpen;
  public string? SessionLine;
}

/// <summary>Buttons on the HUD that open screens.</summary>
public enum HudAction
{
  None,
  OpenRewards,
  OpenBuild,
  OpenShop,
}

/// <summary>
/// The in-run HUD: ability bar with cooldowns and gem pips, health, lives and gold, party
/// frames, run and objective info, the boss bar, banners, cast failures and the downed notice.
/// </summary>
public sealed class Hud
{
  public const float SlotSize = 78f;
  public const float SlotGap = 10f;
  public const float BarBottom = 22f;

  /// <summary>Top of the bottom HUD cluster (UI units from the bottom), so panels can stay clear of it.</summary>
  public const float BottomClearance = 170f;

  private readonly StringBuilder builder = new();
  private readonly Dictionary<(int Act, int Room, RoomKind Kind), string> roomLines = new();
  private readonly Dictionary<EliteAffix, string> affixLines = new();
  private readonly Dictionary<(int Ability, CastFailReason Reason), string> failTexts = new();
  private readonly string[] slotIds = new string[SimConst.AbilitySlots];
  private readonly float[] readyPulse = new float[SimConst.AbilitySlots];
  private readonly bool[] cooling = new bool[SimConst.AbilitySlots];

  private string? failText;
  private float failAge = 99f;
  private string? banner;
  private string? bannerSub;
  private Color bannerColor;
  private float bannerAge = 99f;
  private float bannerLife;
  private float time;

  public Hud()
  {
    for (int i = 0; i < slotIds.Length; i++) slotIds[i] = "ability:" + i;
  }

  /// <summary>Forgets banners and messages (new run).</summary>
  public void Reset()
  {
    Array.Clear(cooling);
    Array.Clear(readyPulse);
    failText = null;
    banner = null;
    bannerAge = failAge = 99f;
  }

  public void Update(float dt)
  {
    for (int i = 0; i < readyPulse.Length; i++)
      readyPulse[i] = MathF.Max(0, readyPulse[i] - dt * 2.8f);
    time += dt;
    failAge += dt;
    bannerAge += dt;
  }

  public void ShowBanner(string title, string? sub, Color color, float life = 2.8f)
  {
    banner = title;
    bannerSub = sub;
    bannerColor = color;
    bannerAge = 0f;
    bannerLife = life;
  }

  /// <summary>Reacts to this frame's events: cast failures of the local hero, room changes, waves.</summary>
  public void OnEvents(List<SimEvent> events, RunView view, int localHeroUnitId)
  {
    foreach (var e in events)
    {
      switch (e.Type)
      {
        case SimEventType.CastFailed when e.Source == localHeroUnitId && localHeroUnitId != 0:
          failText = FailText(e.Def, (CastFailReason)e.Sub);
          failAge = 0f;
          break;
        case SimEventType.RoomEntered:
        {
          var kind = (RoomKind)e.Sub;
          var encounter = Content.Encounters.Get(e.Def);
          string title = kind switch
          {
            RoomKind.Entrance => "The Sanctum",
            RoomKind.Shop => "Shop",
            _ => encounter?.Name ?? "Combat",
          };
          ShowBanner(title, RoomLine(view), kind == RoomKind.Boss ? Palette.Boss : Palette.Room(kind, view.Elite), 3f);
          break;
        }
        case SimEventType.RoomCleared:
          if (ObjectiveFailed(lastObjectiveLabel, lastObjectiveValue))
            ShowBanner("Objective failed", "The room's reward is lost. Step into a portal", new Color(255, 120, 100), 3.5f);
          else
            ShowBanner("Room cleared", "Pick your reward, then step into a portal", ui_Good, 3f);
          lastObjectiveLabel = "";
          break;
        case SimEventType.WaveSpawned:
          ShowBanner("More enemies", null, Palette.Hostile, 1.6f);
          break;
        case SimEventType.BossEnraged:
          ShowBanner("Enraged!", "The boss hits harder now", Palette.Boss, 2.2f);
          break;
      }
    }
  }

  private static readonly Color ui_Good = new(110, 220, 120);

  // The last objective seen in combat; RoomCleared carries no "failed" flag, so the
  // client infers a forfeited reward from how the objective ended.
  private string lastObjectiveLabel = "";
  private float lastObjectiveValue = -1f;

  /// <summary>
  /// Whether a room's objective ended failed (its reward forfeited). Known goal objectives end
  /// at 100 (charge) or above 0 (protect); others never claim failure.
  /// </summary>
  private static bool ObjectiveFailed(string label, float value) => label switch
  {
    "Sigil charged" => value < 100f,
    "Wardstone" => value <= 0f,
    _ => false,
  };

  private string FailText(int abilityId, CastFailReason reason)
  {
    if (failTexts.TryGetValue((abilityId, reason), out var s)) return s;
    string name = Content.Abilities.Get(abilityId)?.Name ?? "Ability";
    s = reason switch
    {
      CastFailReason.OnCooldown => name + " is on cooldown",
      CastFailReason.NoTarget => name + ": no target there",
      CastFailReason.OutOfRange => name + ": out of range",
      CastFailReason.Disabled => "Can't cast while stunned or dashing",
      CastFailReason.Rooted => "Can't move while rooted",
      _ => name + " failed",
    };
    failTexts[(abilityId, reason)] = s;
    return s;
  }

  private string RoomLine(RunView view)
  {
    var key = (view.Act, view.RoomInAct, view.RoomKind);
    if (roomLines.TryGetValue(key, out var s)) return s;
    builder.Clear().Append("Act ").Append(view.Act);
    switch (view.RoomKind)
    {
      case RoomKind.Entrance: builder.Append(" · Entrance"); break;
      case RoomKind.Shop: builder.Append(" · Shop"); break;
      case RoomKind.Boss: builder.Append(" · Boss"); break;
      default: builder.Append(" · Room ").Append(view.RoomInAct).Append(" of ").Append(SimConst.CombatRoomsPerAct); break;
    }
    s = builder.ToString();
    roomLines[key] = s;
    return s;
  }

  private string AffixLine(EliteAffix affixes)
  {
    if (affixLines.TryGetValue(affixes, out var s)) return s;
    builder.Clear();
    for (int bit = 0; bit < 8; bit++)
    {
      var a = (EliteAffix)(1 << bit);
      if ((affixes & a) == 0) continue;
      builder.Append(builder.Length == 0 ? "" : ", ").Append(Palette.AffixName(a));
    }
    s = builder.ToString();
    affixLines[affixes] = s;
    return s;
  }

  // ---- Drawing ----

  public HudAction Draw(Ui ui, HudContext c)
  {
    var action = HudAction.None;
    var scene = c.Scene;
    var view = c.View;
    bool inRun = view.Phase is RunPhase.Combat or RunPhase.Cleared;
    if (!inRun) return action;

    DrawRunInfo(ui, c);
    DrawBossBar(ui, scene);
    float objectiveBottom = DrawObjective(ui, c);
    DrawBanners(ui, c, objectiveBottom);
    DrawParty(ui, c);
    action = DrawBottom(ui, c);
    DrawDowned(ui, c);
    if (c.ShowFps)
      ui.TextRight(Fmt.Int((int)MathF.Round(c.Fps)) + " fps", new Vector2(ui.Size.X - 14f, 10f), 16f, ui.Theme.TextDim);
    return action;
  }

  private void DrawRunInfo(Ui ui, HudContext c)
  {
    var view = c.View;
    var snapshot = c.Scene.Current;
    const float x = 18f, y = 16f, width = 340f;
    string room = RoomLine(view);
    string title = view.RoomKind switch
    {
      RoomKind.Entrance => "The Sanctum",
      RoomKind.Shop => "Shop",
      _ => view.Encounter?.Name ?? "Combat",
    };
    float height = 78f;
    bool hasObjective = snapshot.Phase == RunPhase.Combat;
    if (hasObjective) height += 26f;
    bool cleared = snapshot.Phase == RunPhase.Cleared;
    if (cleared) height += 18f;
    bool elite = view.Elite && view.Affixes != EliteAffix.None;
    if (elite) height += 24f;
    if (c.SessionLine != null) height += 22f;
    var rect = new UiRect(x, y, width, height);
    RunInfoRect = rect;
    ui.Panel(rect);
    float cy = y + 10f;
    ui.Text(room, new Vector2(x + 14f, cy), 16f, ui.Theme.TextDim);
    cy += 22f;
    ui.Text(title, new Vector2(x + 14f, cy), 24f, Palette.Room(view.RoomKind, view.Elite));
    cy += 34f;
    if (hasObjective)
    {
      // The room's own objective is drawn big at the top centre (DrawObjective).
      ui.Text("Enemies left", new Vector2(x + 14f, cy), 18f, ui.Theme.Text);
      ui.TextRight(Fmt.Int(snapshot.EnemiesRemaining), new Vector2(rect.Right - 14f, cy), 18f, ui.Theme.Warning);
      cy += 26f;
    }
    else if (cleared)
    {
      ui.Text(view.Doors.Count > 0 ? "Choose a portal" : "Cleared", new Vector2(x + 14f, cy - 4f), 16f, ui.Theme.Good);
      cy += 22f;
    }
    if (elite)
    {
      var line = new UiRect(x + 14f, cy, width - 28f, 22f);
      ui.Text("Elite: " + AffixLine(view.Affixes), line.Position, 16f, Palette.Elite);
      if (ui.Hovered(line)) ui.Tooltip(line, "Elite room", AffixDescriptions(view.Affixes), Palette.Elite);
      cy += 24f;
    }
    if (c.SessionLine != null) ui.Text(c.SessionLine, new Vector2(x + 14f, cy), 15f, ui.Theme.TextFaint);
    ui.BlockMouse(rect);
  }

  private readonly Dictionary<EliteAffix, string> affixDescriptions = new();

  private string AffixDescriptions(EliteAffix affixes)
  {
    if (affixDescriptions.TryGetValue(affixes, out var s)) return s;
    builder.Clear().Append("Enemies here have:");
    for (int bit = 0; bit < 8; bit++)
    {
      var a = (EliteAffix)(1 << bit);
      if ((affixes & a) == 0) continue;
      builder.Append('\n').Append(Palette.AffixName(a)).Append(": ").Append(Palette.AffixDescription(a));
    }
    s = builder.ToString();
    affixDescriptions[affixes] = s;
    return s;
  }

  private void DrawBossBar(Ui ui, Scene scene)
  {
    if (scene.BossIndex < 0) return;
    ref readonly var boss = ref scene.Units[scene.BossIndex];
    if (boss.Ghost) return;
    float width = MathF.Min(820f, ui.Size.X - 2f * 400f);
    var bar = new UiRect((ui.Size.X - width) * 0.5f, 54f, width, 20f);
    ui.TextCenteredShadow(boss.Look.Name, ui.Size.X * 0.5f, 18f, 26f, Palette.Boss);
    bool submerged = Pawns.IsSubmerged(boss);
    WorldOverlay.DrawBar(ui, bar, boss.S.Hp, boss.TrailHp, boss.S.Shield, boss.S.MaxHp, submerged ? new Color(110, 116, 128) : Palette.Boss);
    ui.Outline(bar.Inset(-2f), Gfx.A(Palette.Boss, 0.8f), 1.5f, 3f);
    if (submerged) ui.TextShadow("SUBMERGED: cannot be hit", new Vector2(bar.Right + 10f, bar.Y - 1f), 18f, new Color(170, 176, 190));
    string hp = Fmt.Ratio((int)MathF.Ceiling(boss.S.Hp), (int)MathF.Ceiling(boss.S.MaxHp));
    ui.TextCentered(hp, bar, 15f, Color.White);
    if (boss.S.Has(StatusFlags.Enraged))
      ui.TextShadow("ENRAGED", new Vector2(bar.Right + 10f, bar.Y - 1f), 18f, new Color(255, 90, 60), 0.6f + 0.4f * Gfx.Pulse(time, 0.5f));
  }

  /// <summary>
  /// The room's objective (hold the sigil, protect the wardstone, survive, the boss's enrage
  /// timer), big at the top centre where it cannot be missed. Returns the bottom edge used.
  /// </summary>
  private float DrawObjective(Ui ui, HudContext c)
  {
    var view = c.View;
    var snapshot = c.Scene.Current;
    bool boss = c.Scene.BossIndex >= 0;
    float bottom = boss ? 84f : 0f;
    if (snapshot.Phase != RunPhase.Combat || view.ObjectiveLabel.Length == 0 || snapshot.Objective < 0f) return bottom;
    lastObjectiveLabel = view.ObjectiveLabel;
    lastObjectiveValue = snapshot.Objective;
    // Horde rooms count kills up to a known total: "Horde 312 / 900", with a bar.
    int total = view.ObjectiveTotal;
    int done = (int)MathF.Ceiling(snapshot.Objective);
    string value = total > 0 ? Fmt.Ratio(Math.Min(done, total), total) : ObjectiveValue(view.ObjectiveLabel, snapshot.Objective);
    float cx = ui.Size.X * 0.5f;
    if (boss)
    {
      // Under the boss bar.
      float labelWidth = ui.MeasureText(view.ObjectiveLabel, 20f).X;
      float valueWidth = ui.MeasureText(value, 24f).X;
      float x = cx - (labelWidth + 10f + valueWidth) * 0.5f;
      ui.TextShadow(view.ObjectiveLabel, new Vector2(x, 84f), 20f, ui.Theme.Text);
      ui.TextShadow(value, new Vector2(x + labelWidth + 10f, 81f), 24f, ui.Theme.Warning);
      return 114f;
    }
    var box = new UiRect(cx - 190f, 12f, 380f, total > 0 ? 80f : 70f);
    ui.Panel(box);
    ui.TextCentered(view.ObjectiveLabel, new UiRect(box.X, box.Y + 4f, box.Width, 26f), 19f, ui.Theme.Text);
    ui.TextCentered(value, new UiRect(box.X, box.Y + 28f, box.Width, 40f), 34f, ui.Theme.Warning);
    if (total > 0)
    {
      var bar = new UiRect(box.X + 16f, box.Bottom - 13f, box.Width - 32f, 6f);
      ui.Box(bar, new Color(40, 44, 56, 220), null, 3f, 0f);
      float fill = Math.Clamp(snapshot.Objective / total, 0f, 1f);
      if (fill > 0f) ui.Box(new UiRect(bar.X, bar.Y, bar.Width * fill, bar.Height), ui.Theme.Warning, null, 3f, 0f);
    }
    return box.Bottom + 6f;
  }

  /// <summary>
  /// The objective's number as the label means it: percentages for charge and health goals,
  /// a clock for countdowns ("... in", "Survive"), a plain count otherwise.
  /// </summary>
  private static string ObjectiveValue(string label, float value)
  {
    if (label is "Sigil charged" or "Wardstone") return Fmt.WholePercent((int)MathF.Ceiling(value));
    if (label == "Survive" || label.EndsWith(" in", StringComparison.Ordinal)) return Fmt.Clock(MathF.Ceiling(value));
    return Fmt.Int((int)MathF.Ceiling(value));
  }

  private void DrawBanners(Ui ui, HudContext c, float objectiveBottom)
  {
    var snapshot = c.Scene.Current;
    float cx = ui.Size.X * 0.5f;
    float top = MathF.Max(c.Scene.BossIndex >= 0 ? 92f : 78f, objectiveBottom + 8f);
    // Below any portal label in the middle of the screen: labels never hide under a banner.
    if (c.LabelsBottom > 0f) top = MathF.Max(top, c.LabelsBottom + 14f);
    float bannerTop = top;
    float bannerWidth = 0f;
    if (banner != null && bannerAge < bannerLife && !c.PanelOpen)
    {
      float a = bannerAge < 0.25f ? bannerAge / 0.25f : bannerAge > bannerLife - 0.6f ? (bannerLife - bannerAge) / 0.6f : 1f;
      ui.TextCenteredShadow(banner, cx, top, 38f, bannerColor, a);
      bannerWidth = ui.MeasureText(banner, 38f).X;
      if (bannerSub != null)
      {
        ui.TextCenteredShadow(bannerSub, cx, top + 46f, 20f, ui.Theme.Text, a);
        bannerWidth = MathF.Max(bannerWidth, ui.MeasureText(bannerSub, 20f).X);
      }
      top += bannerSub != null ? 80f : 56f;
    }
    if (snapshot.Phase == RunPhase.Cleared && c.View.Doors.Count > 0)
    {
      if (snapshot.VoteCountdown > 0f)
      {
        ui.TextCenteredShadow(VoteText(snapshot.VoteCountdown), cx, top, 30f, Palette.Portal);
        bannerWidth = MathF.Max(bannerWidth, 420f);
        top += 40f;
      }
      else if (bannerAge > bannerLife && !c.PanelOpen)
        ui.TextCenteredShadow("Every living hero steps into a portal to move on", cx, ui.Size.Y - Hud.BottomClearance - 70f, 20f, ui.Theme.TextDim);
    }
    // What the portal labels keep clear of.
    BannerRect = bannerWidth > 0f ? new UiRect(cx - bannerWidth * 0.5f - 12f, bannerTop - 6f, bannerWidth + 24f, top - bannerTop + 6f) : default;
    if (failText != null && failAge < 1.4f)
    {
      float a = failAge < 1.0f ? 1f : 1f - (failAge - 1f) / 0.4f;
      ui.TextCenteredShadow(failText, cx, ui.Size.Y - BottomClearance - 40f, 22f, new Color(255, 120, 100), a);
    }
  }

  private readonly Dictionary<int, string> voteTexts = new();

  private string VoteText(float seconds)
  {
    int tenths = (int)MathF.Round(seconds * 10f);
    if (voteTexts.TryGetValue(tenths, out var s)) return s;
    s = "Entering portal in " + Fmt.Tenths(seconds);
    voteTexts[tenths] = s;
    return s;
  }

  /// <summary>The room panel at the top left, as last drawn.</summary>
  public UiRect RunInfoRect { get; private set; }

  /// <summary>The banner text at the top centre, as last drawn (empty when none).</summary>
  public UiRect BannerRect { get; private set; }

  // ---- Party ----

  private void DrawParty(Ui ui, HudContext c)
  {
    var view = c.View;
    float y = PartyTop(ui);
    if (view.Players.Count <= 1) return;
    const float x = 18f, width = 260f, height = 60f;
    foreach (var p in view.Players)
    {
      if (p.PlayerId == c.LocalPlayer) continue;
      var rect = new UiRect(x, y, width, height);
      DrawMemberFrame(ui, c, p, rect);
      y += height + 8f;
    }
  }

  /// <summary>Top of the party frames on the left.</summary>
  public static float PartyTop(Ui ui) => MathF.Max(200f, ui.Size.Y * 0.36f);

  /// <summary>Where the party frames sit, so world labels can keep clear.</summary>
  public static UiRect PartyArea(Ui ui, int players) =>
    players <= 1 ? default : new UiRect(18f, PartyTop(ui), 260f, (players - 1) * 68f);

  private void DrawMemberFrame(Ui ui, HudContext c, PlayerView p, UiRect rect)
  {
    var scene = c.Scene;
    var color = Palette.Player(p.PlayerId);
    ui.Box(rect, new Color(7, 17, 30, 226), ui.Theme.PanelBorder, 3f, 1.3f);
    ui.Box(new UiRect(rect.X, rect.Y + 4, 3, rect.Height - 8), color);
    if (p.Build.Hero is { } hero)
    {
      Art.Portrait(ui, hero, new Vector2(rect.X + 33, rect.Center.Y), 61);
      if (ui.MeasureText(p.Name, 17).X < 114)
        ui.TextRight(hero.Name, new Vector2(rect.Right - 10, rect.Y + 8), 14, ui.Theme.TextDim);
    }
    ui.Text(p.Name, new Vector2(rect.X + 64, rect.Y + 6), MathF.Min(17, 185 * 17 / ui.MeasureText(p.Name, 17).X), color);
    var bar = new UiRect(rect.X + 64, rect.Y + 34, rect.Width - 136, 12);
    bool has = scene.Current.TryGetHero(p.PlayerId, out var state);
    if (!p.Connected) ui.Text("Disconnected", new Vector2(bar.X, bar.Y - 3f), 16f, ui.Theme.Bad);
    else if (has && state.Life != HeroLife.Alive)
    {
      string text = state.Life == HeroLife.Respawning ? "Respawning " + Fmt.Tenths(state.RespawnTime) : "Down";
      ui.Text(text, new Vector2(bar.X, bar.Y - 3f), 16f, state.Life == HeroLife.Respawning ? ui.Theme.Warning : ui.Theme.Bad);
    }
    else if (has && scene.TryGetState(state.UnitId, out var unit))
    {
      int index = scene.IndexOf(state.UnitId);
      float trail = index >= 0 ? scene.Units[index].TrailHp : unit.Hp;
      WorldOverlay.DrawBar(ui, bar, unit.Hp, trail, unit.Shield, unit.MaxHp, Palette.HpAlly);
    }
    // Lives.
    float lx = rect.Right - 58f;
    for (int i = 0; i < Math.Min(p.Build.Lives, 4); i++) Icons.Life(ui, new Vector2(lx + i * 14f, bar.Center.Y), 17f, true);
  }

  // ---- Bottom cluster ----

  private HudAction DrawBottom(Ui ui, HudContext c)
  {
    var action = HudAction.None;
    var scene = c.Scene;
    var build = c.Build;
    var hero = build.Hero;
    var player = build.Player;
    if (hero == null || player == null) return action;

    float barWidth = SimConst.AbilitySlots * SlotSize + (SimConst.AbilitySlots - 1) * SlotGap;
    float x0 = (ui.Size.X - barWidth) * 0.5f;
    float y0 = ui.Size.Y - BarBottom - SlotSize;

    var tray = new UiRect(x0 - 266, y0 - 51, barWidth + 280, SlotSize + 67);
    ui.Panel(tray);
    // Health above the bar.
    var hpRect = new UiRect(x0, y0 - 40f, barWidth, 24f);
    ui.Outline(hpRect.Inset(-2), ui.Theme.Brass);
    if (scene.LocalHeroIndex >= 0)
    {
      ref readonly var u = ref scene.Units[scene.LocalHeroIndex];
      WorldOverlay.DrawBar(ui, hpRect, u.S.Hp, u.TrailHp, u.S.Shield, u.S.MaxHp, Palette.HpLocal);
      string hp = u.S.Shield > 0.5f
        ? Fmt.Ratio((int)MathF.Ceiling(u.S.Hp), (int)MathF.Ceiling(u.S.MaxHp)) + "  +" + Fmt.Int((int)MathF.Ceiling(u.S.Shield))
        : Fmt.Ratio((int)MathF.Ceiling(u.S.Hp), (int)MathF.Ceiling(u.S.MaxHp));
      ui.TextCenteredShadow(hp, hpRect.Center.X, hpRect.Y + 1, 17, Color.White);
    }
    else WorldOverlay.DrawBar(ui, hpRect, 0f, 0f, 0f, 1f, Palette.HpLocal);

    // The six slots.
    var heroState = scene.LocalHero;
    bool hasHeroState = scene.HasLocalHero;
    var slots = build.Slots;
    var buildDef = player.Build;
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
    {
      var def = hero.Abilities[slot];
      if (def == null) continue;
      var rect = new UiRect(x0 + slot * (SlotSize + SlotGap), y0, SlotSize, SlotSize);
      ui.Anchor(slotIds[slot], rect);
      float cd = hasHeroState ? MathF.Max(0f, heroState.Cooldowns[slot] - c.Alpha * SimConst.TickSeconds) : 0f;
      float total = hasHeroState ? heroState.CooldownTotals[slot] : 0f;
      bool ready = cd <= 0.01f;
      if (ready && cooling[slot] && !def.IsBasicAttack) readyPulse[slot] = 1f;
      cooling[slot] = !ready;
      float pulse = ready ? readyPulse[slot] : 0f;
      float press = ready ? 0f : Math.Clamp(1f - (total - cd) * 9f, 0f, 1f);
      Icons.Ability(ui, rect.Inset(press * 4f - pulse * 2f), def, dim: !ready);
      if (!ready && total > 0f)
      {
        float f = Math.Clamp(cd / total, 0f, 1f);
        // A dark curtain over the part still cooling down; it drops as the ability comes back.
        float h = (SlotSize - 4f) * f;
        ui.Box(new UiRect(rect.X + 2f, rect.Bottom - 2f - h, SlotSize - 4f, h), new Color(0, 0, 0, 165), null, f > 0.97f ? 7f : 2f);
        ui.Line(new Vector2(rect.X + 3f, rect.Bottom - 2f - h), new Vector2(rect.Right - 3f, rect.Bottom - 2f - h), 2f, Gfx.A(Color.White, 0.5f));
        if (!def.IsBasicAttack || cd > 0.4f) ui.TextCentered(Fmt.Cooldown(cd), rect, 24f, Color.White);
      }
      bool ultimate = slot == SimConst.UltimateSlot;
      bool aiming = c.AimingSlot == slot;
      var border = aiming ? ui.Theme.Accent : ultimate ? Palette.Legendary : ui.Theme.ButtonBorder;
      ui.Outline(rect.Inset(-2f), border, aiming ? 3f : ultimate ? 2.5f : 1.5f, 3f);
      if (pulse > 0f)
      {
        var glow = Gfx.Lighten(ProjectileRenderer.Emission(def), 0.38f);
        ui.Outline(rect.Inset(-2f - (1f - pulse) * 7f), Gfx.A(glow, pulse), 3f, 4f);
        ui.Box(rect, Gfx.A(glow, 0.26f * pulse * pulse), null, 3f);
      }
      if (slots?[slot].Legendary != null) ui.Outline(rect.Inset(-5f), Gfx.A(Palette.Legendary, 0.6f + 0.4f * Gfx.Pulse(time, 1.6f)), 2f, 11f);

      // Key label.
      string key = c.Bindings.SlotLabel(slot);
      var keySize = ui.MeasureText(key, 14f);
      var keyRect = new UiRect(rect.Center.X - keySize.X / 2 - 7, rect.Bottom - 14, keySize.X + 14, 22);
      ui.Box(keyRect, new Color(8, 10, 14, 235), ui.Theme.Brass, 2f, 1f);
      ui.TextCentered(key, keyRect, 14f, ui.Theme.Text);

      // Gem pips along the top edge.
      int sockets = buildDef.SocketCounts[slot];
      for (int s = 0; s < sockets; s++)
      {
        var pip = new Vector2(rect.X + 12f + s * 15f, rect.Y - 1f);
        var gem = buildDef.FindGem(buildDef.SocketedGem(slot, s));
        if (gem?.Def != null) ui.Diamond(pip, 6.5f, Gfx.Rgba(gem.Def.Color), Color.Black);
        else ui.Diamond(pip, 6f, new Color(16, 18, 24), new Color(130, 140, 160));
      }

      if (ui.Hovered(rect) && !c.PanelOpen)
      {
        var stats = build.Slot(slot);
        ui.Tooltip(rect, def.Name, Texts.AbilityBody(def, stats, build.Revision), Gfx.Rgba(def.Color),
          Texts.AbilityLine(def, stats, build.Revision, key), SocketFooter(buildDef, slot));
      }
      ui.BlockMouse(rect);
    }

    // Lives and gold on the left of the bar.
    var info = new UiRect(tray.X + 10, y0 - 40, 240, SlotSize + 40);
    Art.Portrait(ui, hero, new Vector2(info.X + 50, info.Center.Y), 115);
    float tx = info.X + 108;
    ui.Text(player.Name, new Vector2(tx, info.Y + 6), MathF.Min(18, 130 * 18 / ui.MeasureText(player.Name, 18).X), Palette.Player(c.LocalPlayer));
    ui.Text(hero.Name, new Vector2(tx, info.Y + 29), 16, ui.Theme.TextDim);
    float ly = info.Y + 65;
    int lives = player.Build.Lives;
    for (int i = 0; i < Math.Min(lives, 6); i++) Icons.Life(ui, new Vector2(tx + 10 + i * 21, ly), 21, true);
    if (lives == 0) ui.Text("No lives", new Vector2(tx, ly - 10), 15, ui.Theme.Bad);
    Icons.Coin(ui, new Vector2(tx + 10, ly + 30), 11);
    ui.Text(Fmt.Int(player.Build.Gold), new Vector2(tx + 30, ly + 17), 21, Palette.Gold);
    ui.BlockMouse(tray);

    // Screen buttons on the right of the bar.
    float bx = tray.Right + 10;
    float by = y0 - 40f;
    int offers = player.Offers.Count;
    if (offers > 0)
    {
      var rect = new UiRect(bx, by, 190f, 40f);
      var accent = Gfx.Lerp(Palette.Gold, Color.White, c.RewardsOpen ? 0f : 0.35f * Gfx.Pulse(time, 1.2f));
      if (ui.Button(offers == 1 ? c.Bindings.Bracket("Reward", GameAction.Rewards) : RewardLabel(offers, c.Bindings), rect, 17f, true, "hud.rewards", accent))
        action = HudAction.OpenRewards;
      ui.Anchor("hud.rewards", rect);
      by += 46f;
    }
    var buildRect = new UiRect(bx, by, 190f, 40f);
    if (ui.Button(c.Bindings.Bracket("Build", GameAction.BuildScreen), buildRect, 17f, true, "hud.build", LooseGems(player.Build) ? ui.Theme.Accent : null))
      action = HudAction.OpenBuild;
    by += 46f;
    if (c.View.RoomKind == RoomKind.Shop && c.View.Phase == RunPhase.Cleared)
    {
      var shopRect = new UiRect(bx, by, 190f, 40f);
      if (ui.Button(c.Bindings.Bracket("Shop", GameAction.Shop), shopRect, 17f, true, "hud.shop", Palette.Gold))
        action = HudAction.OpenShop;
    }
    return action;
  }

  private readonly Dictionary<int, string> rewardLabels = new();

  private Bindings? rewardLabelsFor;

  private string RewardLabel(int count, Bindings bindings)
  {
    if (!ReferenceEquals(bindings, rewardLabelsFor))
    {
      rewardLabels.Clear();
      rewardLabelsFor = bindings;
    }
    if (rewardLabels.TryGetValue(count, out var s)) return s;
    s = Fmt.Int(count) + " rewards  [" + bindings.Label(GameAction.Rewards) + "]";
    rewardLabels[count] = s;
    return s;
  }

  /// <summary>Whether a gem waits in the inventory while some ability it fits has a free socket.</summary>
  public static bool LooseGems(PlayerBuild build)
  {
    var hero = build.Hero;
    if (hero == null) return false;
    foreach (var gem in build.Gems)
    {
      if (gem.Def == null || build.FindSocket(gem.Uid, out _, out _)) continue;
      for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
        for (int s = 0; s < build.SocketCounts[slot]; s++)
          if (build.SocketedGem(slot, s) == 0 && GameHost.CanSocket(build, gem.Uid, slot, s)) return true;
    }
    return false;
  }

  private string? SocketFooter(PlayerBuild build, int slot)
  {
    builder.Clear();
    for (int s = 0; s < build.SocketCounts[slot]; s++)
    {
      var gem = build.FindGem(build.SocketedGem(slot, s));
      if (gem?.Def == null) continue;
      builder.Append(builder.Length == 0 ? "Gems: " : ", ").Append(gem.Def.Name).Append(' ').Append(Texts.Level(gem.Level));
    }
    int free = 0;
    for (int s = 0; s < build.SocketCounts[slot]; s++) if (build.SocketedGem(slot, s) == 0) free++;
    if (free > 0) builder.Append(builder.Length == 0 ? "" : " · ").Append(free).Append(free == 1 ? " empty socket" : " empty sockets");
    return builder.Length == 0 ? null : builder.ToString();
  }

  private void DrawDowned(Ui ui, HudContext c)
  {
    var scene = c.Scene;
    if (!scene.HasLocalHero || scene.LocalHero.Life == HeroLife.Alive) return;
    var hero = scene.LocalHero;
    float cy = ui.Size.Y * 0.30f;
    if (hero.Life == HeroLife.Respawning)
    {
      ui.TextCenteredShadow("You are down", ui.Size.X * 0.5f, cy, 40f, new Color(255, 120, 110));
      ui.TextCenteredShadow("Back in " + Fmt.Tenths(hero.RespawnTime), ui.Size.X * 0.5f, cy + 52f, 28f, ui.Theme.Text);
    }
    else
    {
      ui.TextCenteredShadow("Out of lives", ui.Size.X * 0.5f, cy, 40f, new Color(255, 120, 110));
      ui.TextCenteredShadow("You stand up when your party clears the room", ui.Size.X * 0.5f, cy + 52f, 24f, ui.Theme.Text);
    }
  }
}
