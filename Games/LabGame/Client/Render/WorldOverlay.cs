using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// World-anchored UI drawn in the UI pass so it sits over every unit: health and shield bars,
/// hero name tags, elite affix pips, respawn timers and the portal labels.
/// </summary>
public sealed class WorldOverlay
{
  private readonly Dictionary<int, string> rosterText = new();
  private readonly Dictionary<int, string> affixText = new();
  private readonly StringBuilder builder = new();

  public void Draw(Ui ui, Scene scene, Camera camera, RunView view, float time)
  {
    CenterLabelsBottom = 0f;
    float scale = ui.Scale;
    var snapshot = scene.Current;
    for (int i = 0; i < scene.UnitCount; i++)
    {
      ref readonly var u = ref scene.Units[i];
      // Horde enemies carry no bars or tags (only their leaders do).
      if (u.Ghost || u.Alpha < 0.3f || (u.S.Rank == UnitRank.Fodder && u.S.Affixes == EliteAffix.None && !u.S.Has(StatusFlags.Elite))) continue;
      var ground = camera.WorldToScreen(u.Pos);
      float top = Pawns.TopOffset(u, camera);
      var anchor = new Vector2(ground.X, ground.Y - top) / scale;

      if (u.S.Action == UnitAction.Downed)
      {
        DrawDownedLabel(ui, snapshot, u, anchor);
        continue;
      }
      if (u.S.Action == UnitAction.Spawning) continue;

      bool hero = u.S.Kind == UnitKind.Hero;
      bool elite = u.S.Team == Team.Enemies && (u.S.Affixes != EliteAffix.None || u.S.Has(StatusFlags.Elite));
      bool objective = Pawns.IsObjective(u);
      bool submerged = Pawns.IsSubmerged(u);
      // In a boss fight every other captain matters (mirror images, roots): mark them.
      bool priority = view.RoomKind == RoomKind.Boss && u.S.Team == Team.Enemies && u.S.Rank == UnitRank.Captain;
      // Elite horde enemies show a bar only once hurt: online clients are not sent horde health
      // (it always reads full there), so a bar at full would only mislead.
      bool important = hero || u.S.Rank == UnitRank.Captain || (elite && u.S.Rank != UnitRank.Fodder) || objective;
      bool damaged = u.S.Hp < u.S.MaxHp - 0.5f || u.S.Shield > 0f || u.TrailHp > u.S.Hp + 0.5f;
      if (u.S.Rank == UnitRank.Boss) continue; // the boss bar at the top of the screen
      if (!important && !damaged) continue;

      float width = hero ? 78f : objective ? 140f : u.S.Rank == UnitRank.Captain ? 104f : u.S.Kind == UnitKind.Summon ? 48f : MathF.Min(76f, 34f + u.S.Radius);
      float height = hero || objective ? 10f : u.S.Rank == UnitRank.Captain ? 9f : 6f;
      var bar = new UiRect(anchor.X - width * 0.5f, anchor.Y - height - 8f, width, height);
      var fill = u.S.Team == Team.Enemies ? Palette.HpEnemy : objective ? Palette.Gold : i == scene.LocalHeroIndex ? Palette.HpLocal : Palette.HpAlly;
      if (submerged) fill = new Color(110, 116, 128);
      DrawBar(ui, bar, u.S.Hp, u.TrailHp, u.S.Shield, u.S.MaxHp, fill);
      if (submerged) ui.TextCenteredShadow("submerged", bar.Center.X, bar.Y - 20f, 14f, new Color(170, 176, 190));
      else if (priority)
      {
        // A bobbing gold chevron: hit this first.
        float bob = 4f * MathF.Sin(time * 5f);
        var tip = new Vector2(bar.Center.X, bar.Y - 8f + bob);
        ui.Line(tip, tip + new Vector2(-11f, -12f), 4f, Palette.Gold);
        ui.Line(tip, tip + new Vector2(11f, -12f), 4f, Palette.Gold);
      }

      if (objective) ui.TextCenteredShadow(u.Look.Name, bar.Center.X, bar.Y - 22f, 16f, Palette.Gold);
      else if (hero)
      {
        var name = PlayerName(view, u.S.OwnerPlayer);
        ui.TextCenteredShadow(name, bar.Center.X, bar.Y - 22f, 16f, Palette.Player(u.S.OwnerPlayer));
        if (i == scene.LocalHeroIndex && scene.FodderCount > 0)
        {
          // In a crowd: a bobbing chevron in your colour over your name, so you find yourself at a glance.
          float bob = 3f * MathF.Sin(time * 4f);
          var tip = new Vector2(bar.Center.X, bar.Y - 28f + bob);
          var color = Palette.Player(u.S.OwnerPlayer);
          ui.Line(tip, tip + new Vector2(-13f, -13f), 7f, Color.Black);
          ui.Line(tip, tip + new Vector2(13f, -13f), 7f, Color.Black);
          ui.Line(tip, tip + new Vector2(-13f, -13f), 4f, color);
          ui.Line(tip, tip + new Vector2(13f, -13f), 4f, color);
        }
      }
      else if (elite)
      {
        float x = bar.X - 4f;
        for (int bit = 0; bit < 8; bit++)
        {
          var affix = (EliteAffix)(1 << bit);
          if ((u.S.Affixes & affix) == 0) continue;
          x -= 10f;
          ui.Diamond(new Vector2(x + 4f, bar.Center.Y), 5f, Palette.Affix(affix), Color.Black);
        }
      }
    }

  }

  /// <summary>The portal labels, drawn after floating texts so nothing covers them.</summary>
  public void DrawLabels(Ui ui, Camera camera, RunView view, float time)
  {
    if (view.Doors.Count > 0 && view.Phase == RunPhase.Cleared) DrawDoorLabels(ui, camera, view, time);
  }

  public static void DrawBar(Ui ui, UiRect bar, float hp, float trail, float shield, float maxHp, Color fill)
  {
    float max = MathF.Max(1f, maxHp);
    ui.Box(bar.Inset(-1.5f), new Color(8, 9, 12, 230), null, 2f);
    float hpFrac = Math.Clamp(hp / max, 0f, 1f);
    float trailFrac = Math.Clamp(trail / max, 0f, 1f);
    if (trailFrac > hpFrac) ui.Box(bar with { Width = bar.Width * trailFrac }, Palette.HpTrail, null, 1.5f);
    if (hpFrac > 0f) ui.Box(bar with { Width = bar.Width * hpFrac }, fill, null, 1.5f);
    if (hpFrac > 0f && bar.Height >= 10)
    {
      ui.Box(bar with { Width = bar.Width * hpFrac, Height = bar.Height * 0.42f }, new Color(215, 255, 242, 40), null, 1);
      ui.Box(bar with { Width = bar.Width * hpFrac, Height = 1.5f }, new Color(255, 253, 205, 115));
    }
    if (shield > 0f)
    {
      float shieldFrac = Math.Clamp(shield / max, 0f, 1f);
      float start = MathF.Min(hpFrac, 1f - shieldFrac);
      var s = new UiRect(bar.X + bar.Width * start, bar.Y, bar.Width * shieldFrac, bar.Height);
      ui.Box(s, Gfx.A(Palette.Shield, 0.9f), null, 1.5f);
    }
  }

  private static void DrawDownedLabel(Ui ui, Snapshot snapshot, in UnitView u, Vector2 anchor)
  {
    if (u.S.Kind != UnitKind.Hero || !snapshot.TryGetHero(u.S.OwnerPlayer, out var hero)) return;
    string text = hero.Life == HeroLife.Respawning ? Fmt.Tenths(hero.RespawnTime) : "Down";
    var color = hero.Life == HeroLife.Respawning ? Palette.Player(u.S.OwnerPlayer) : new Color(255, 120, 110);
    ui.TextCenteredShadow(text, anchor.X, anchor.Y - 30f, 20f, color);
  }

  private static string PlayerName(RunView view, int playerId) => view.Player(playerId)?.Name ?? "";

  // ---- Portals ----

  private struct DoorLabel
  {
    public string Title;
    public string? Elite;
    public string Reward;
    public string? Roster;
    public Color Color;
    public int Voters;
    public float RosterHeight;
    public int VoterRows;
    /// <summary>Where the label wants to be (under its portal), where the layout put it, and where it is drawn (eased).</summary>
    public UiRect Desired, Target, Shown;
    /// <summary>The point under the portal pad the label belongs to (UI units).</summary>
    public Vector2 Anchor;
    /// <summary>The portal is off screen: the label sits at the edge with an arrow toward it.</summary>
    public bool Pinned;
    /// <summary>Off screen to the left or right: placed after the row, at that edge.</summary>
    public bool SidePinned;
  }

  private const float LabelGap = 10f;
  private const float LabelPad = 10f;
  private readonly DoorLabel[] labels = new DoorLabel[8];
  private readonly int[] labelOrder = new int[8];
  private readonly UiRect[] placed = new UiRect[16];
  private readonly Dictionary<RewardType, string> rewardText = new();
  private int labelRoom = -1;
  private int labelDoors;
  private float labelTime;

  /// <summary>Screen areas the portal labels keep clear of (HUD panels), in UI units. Set each frame.</summary>
  public readonly List<UiRect> Obstacles = new();

  /// <summary>Bottom of the labels drawn around the screen's centre column (0 when none): banners go below it.</summary>
  public float CenterLabelsBottom { get; private set; }

  /// <summary>A screen over the world (reward picker, shop, build): labels draw dimmed, as background.</summary>
  public bool Dimmed { get; set; }

  private string RewardText(RewardType type)
  {
    if (!rewardText.TryGetValue(type, out var s)) rewardText[type] = s = "Reward: " + Palette.RewardName(type);
    return s;
  }

  /// <summary>
  /// The portal labels, the most important decision on screen, so always fully readable: each
  /// wants to sit under its portal; labels are packed in a row without overlapping, kept on
  /// screen and off the HUD panels, and stacked when a row does not fit. A label pushed away
  /// from its portal gets a leader line; one whose portal is off screen is pinned to the edge
  /// with an arrow. Positions ease so labels glide rather than jump.
  /// </summary>
  private void DrawDoorLabels(Ui ui, Camera camera, RunView view, float time)
  {
    int count = Math.Min(view.Doors.Count, labels.Length);
    float dt = Math.Clamp(time - labelTime, 0f, 0.1f);
    labelTime = time;
    bool snap = view.RoomNumber != labelRoom || count != labelDoors;
    labelRoom = view.RoomNumber;
    labelDoors = count;

    var bounds = new UiRect(12f, 12f, ui.Size.X - 24f, ui.Size.Y - Hud.BottomClearance - 24f);
    for (int i = 0; i < count; i++)
    {
      var door = view.Doors[i];
      ref var l = ref labels[i];
      var encounter = Content.Encounters.Get(door.EncounterId);
      l.Color = Palette.Room(door.Kind, door.Elite);
      l.Title = door.Kind == RoomKind.Shop ? "Shop" : encounter?.Name ?? door.Kind.ToString();
      l.Elite = door.Elite ? Affixes(door.Affixes) : null;
      l.Reward = door.Kind == RoomKind.Shop ? "Spend gold on gems, relics and lives" : RewardText(door.Reward);
      l.Roster = encounter != null && door.Kind != RoomKind.Shop ? Roster(encounter) : null;
      l.Voters = System.Numerics.BitOperations.PopCount((uint)door.VoteMask);

      float width = MathF.Max(300f, ui.MeasureText(l.Title, 22f).X + LabelPad * 2f);
      l.RosterHeight = l.Roster != null ? ui.ParagraphHeight(l.Roster, width - LabelPad * 2f, 15f) : 0f;
      l.VoterRows = l.Voters > 0 ? VoterRows(ui, view, door.VoteMask, width - LabelPad * 2f, draw: false, default, 1f) : 0;
      float height = LabelPad * 2f + 28f + 22f;
      if (l.Elite != null) height += 22f;
      if (l.Roster != null) height += l.RosterHeight + 4f;
      height += l.VoterRows * 22f;

      var portal = camera.WorldToScreen(door.Position) / ui.Scale;
      l.Anchor = camera.WorldToScreen(door.Position + new System.Numerics.Vector2(0f, SimConst.DoorRadius + 14f)) / ui.Scale;
      l.SidePinned = portal.X < 0f || portal.X > ui.Size.X;
      l.Pinned = l.SidePinned || portal.Y < 0f || portal.Y > ui.Size.Y - Hud.BottomClearance;
      var desired = new UiRect(l.Anchor.X - width * 0.5f, l.Anchor.Y + 6f, width, height);
      l.Desired = ClampInto(desired, bounds);
      l.Target = l.Desired;
      labelOrder[i] = i;
    }

    // 1. One row: labels of portals on screen, in portal order; overlapping neighbours merge
    //    into a block centred on their portals. Labels of portals off screen come after.
    for (int k = 1; k < count; k++)
      for (int j = k; j > 0 && OrderKey(labelOrder[j]) < OrderKey(labelOrder[j - 1]); j--)
        (labelOrder[j], labelOrder[j - 1]) = (labelOrder[j - 1], labelOrder[j]);
    int onScreen = 0;
    while (onScreen < count && !labels[labelOrder[onScreen]].SidePinned) onScreen++;
    PackRow(onScreen, bounds);

    // 2. Anything on a HUD panel or another label (and every pinned label) moves to the nearest free spot, stacking if it must.
    for (int k = 0; k < count; k++)
    {
      ref var l = ref labels[labelOrder[k]];
      int n = 0;
      for (int j = 0; j < k; j++) placed[n++] = labels[labelOrder[j]].Target;
      if (!Blocked(l.Target, n, -1)) continue;
      l.Target = NearestFree(l.Target, l.Desired, n, bounds);
    }

    // 3. Ease toward the layout.
    float ease = snap ? 1f : 1f - MathF.Exp(-dt * 14f);
    for (int i = 0; i < count; i++)
    {
      ref var l = ref labels[i];
      l.Shown = snap ? l.Target : new UiRect(
        l.Shown.X + (l.Target.X - l.Shown.X) * ease, l.Shown.Y + (l.Target.Y - l.Shown.Y) * ease,
        l.Target.Width, l.Target.Height);
    }

    float centre = ui.Size.X * 0.5f;
    for (int i = 0; i < count; i++)
      if (labels[i].Target.X < centre + 320f && labels[i].Target.Right > centre - 320f)
        CenterLabelsBottom = MathF.Max(CenterLabelsBottom, labels[i].Target.Bottom);

    float alpha = Dimmed ? 0.3f : 1f;
    for (int i = 0; i < count; i++) DrawLeader(ui, labels[i], alpha);
    for (int i = 0; i < count; i++) DrawLabel(ui, view, view.Doors[i], labels[i], alpha);
  }

  /// <summary>Sort key: on-screen portals left to right, then off-screen ones.</summary>
  private float OrderKey(int i) => labels[i].Desired.Center.X + (labels[i].SidePinned ? 100000f : 0f);

  private static UiRect ClampInto(UiRect r, UiRect bounds) => r with
  {
    X = Math.Clamp(r.X, bounds.X, MathF.Max(bounds.X, bounds.Right - r.Width)),
    Y = Math.Clamp(r.Y, bounds.Y, MathF.Max(bounds.Y, bounds.Bottom - r.Height)),
  };

  private static bool Overlaps(UiRect a, UiRect b, float gap) =>
    a.X < b.Right + gap && a.Right + gap > b.X && a.Y < b.Bottom + gap && a.Bottom + gap > b.Y;

  /// <summary>Whether <paramref name="r"/> touches a HUD obstacle or one of the first <paramref name="n"/> placed labels.</summary>
  private bool Blocked(UiRect r, int n, int skip)
  {
    foreach (var o in Obstacles)
      if (o.Width > 0f && Overlaps(r, o, LabelGap)) return true;
    for (int j = 0; j < n; j++)
      if (j != skip && Overlaps(r, placed[j], LabelGap)) return true;
    return false;
  }

  /// <summary>
  /// Packs the labels (sorted by portal) into one row: each starts under its portal, a label
  /// overlapping the block before it joins that block, and a block sits centred on its
  /// members' portals, inside the free width (bounds minus HUD panels at the sides).
  /// </summary>
  private void PackRow(int count, UiRect bounds)
  {
    if (count == 0) return;
    // The row's band: from the highest label top to the lowest bottom.
    float top = float.MaxValue, bottom = float.MinValue;
    for (int i = 0; i < count; i++)
    {
      top = MathF.Min(top, labels[i].Desired.Y);
      bottom = MathF.Max(bottom, labels[i].Desired.Bottom);
    }
    float minX = bounds.X, maxX = bounds.Right;
    float mid = bounds.Center.X;
    foreach (var o in Obstacles)
    {
      if (o.Width <= 0f || o.Bottom + LabelGap <= top || o.Y - LabelGap >= bottom) continue;
      // Side panels narrow the row; one in the middle (a banner) is left to step 2.
      if (o.Right < mid - 200f) minX = MathF.Max(minX, o.Right + LabelGap);
      else if (o.X > mid + 200f) maxX = MathF.Min(maxX, o.X - LabelGap);
    }

    // Blocks: [first, last] in labelOrder with a left edge.
    Span<int> first = stackalloc int[8];
    Span<float> left = stackalloc float[8];
    int blocks = 0;
    for (int k = 0; k < count; k++)
    {
      first[blocks] = k;
      left[blocks] = labels[labelOrder[k]].Desired.X;
      blocks++;
      while (true)
      {
        int b = blocks - 1;
        int end = b + 1 < blocks ? first[b + 1] : k + 1;
        float width = BlockWidth(first[b], end);
        // Centre the block on its members' portals, inside the free width.
        float sum = 0f, offset = 0f;
        for (int m = first[b]; m < end; m++)
        {
          sum += labels[labelOrder[m]].Desired.X - offset;
          offset += labels[labelOrder[m]].Desired.Width + LabelGap;
        }
        left[b] = Math.Clamp(sum / (end - first[b]), minX, MathF.Max(minX, maxX - width));
        if (b == 0) break;
        float prevEnd = left[b - 1] + BlockWidth(first[b - 1], first[b]);
        if (prevEnd + LabelGap <= left[b]) break;
        blocks--; // merge b into b - 1
      }
    }
    for (int b = 0; b < blocks; b++)
    {
      int end = b + 1 < blocks ? first[b + 1] : count;
      float x = left[b];
      for (int m = first[b]; m < end; m++)
      {
        ref var l = ref labels[labelOrder[m]];
        l.Target = l.Target with { X = x };
        x += l.Target.Width + LabelGap;
      }
    }
  }

  private float BlockWidth(int from, int to)
  {
    float w = 0f;
    for (int m = from; m < to; m++) w += labels[labelOrder[m]].Desired.Width + (m > from ? LabelGap : 0f);
    return w;
  }

  /// <summary>
  /// The free spot nearest to <paramref name="desired"/>: candidates beside, below and above
  /// every placed label and HUD panel, inside the bounds.
  /// </summary>
  private UiRect NearestFree(UiRect current, UiRect desired, int n, UiRect bounds)
  {
    var best = current;
    float bestScore = float.MaxValue;
    void Try(UiRect candidate)
    {
      candidate = ClampInto(candidate, bounds);
      float dx = candidate.Center.X - desired.Center.X, dy = candidate.Center.Y - desired.Center.Y;
      // Prefer moving down (into the room) over sideways; never up past the portals unless needed.
      float score = dx * dx + dy * dy * (dy < 0f ? 4f : 1f);
      if (score >= bestScore || Blocked(candidate, n, -1)) return;
      best = candidate;
      bestScore = score;
    }
    Try(desired);
    for (int j = -Obstacles.Count; j < n; j++)
    {
      var r = j < 0 ? Obstacles[-1 - j] : placed[j];
      if (r.Width <= 0f) continue;
      Try(desired with { X = r.Right + LabelGap + 1f });
      Try(desired with { X = r.X - desired.Width - LabelGap - 1f });
      Try(desired with { Y = r.Bottom + LabelGap + 1f });
      Try(desired with { Y = r.Y - desired.Height - LabelGap - 1f });
      Try(new UiRect(r.Right + LabelGap + 1f, r.Bottom + LabelGap + 1f, desired.Width, desired.Height));
      Try(new UiRect(r.X - desired.Width - LabelGap - 1f, r.Bottom + LabelGap + 1f, desired.Width, desired.Height));
    }
    return best;
  }

  /// <summary>A line from a displaced label back to its portal, or an edge arrow when the portal is off screen.</summary>
  private static void DrawLeader(Ui ui, in DoorLabel l, float alpha)
  {
    var rect = l.Shown;
    var color = Gfx.A(l.Color, 0.85f * alpha);
    var target = l.Anchor;
    var dir = target - rect.Center;
    if (dir.LengthSquared() < 1f) return;
    dir.Normalize();
    // Where the direction leaves the label.
    float tx = MathF.Abs(dir.X) > 0.001f ? rect.Width * 0.5f / MathF.Abs(dir.X) : float.MaxValue;
    float ty = MathF.Abs(dir.Y) > 0.001f ? rect.Height * 0.5f / MathF.Abs(dir.Y) : float.MaxValue;
    var edge = rect.Center + dir * MathF.Min(tx, ty);
    if (l.Pinned)
    {
      // Off screen: a bold arrow on the label's edge, pointing at the portal.
      var tip = edge + dir * 20f;
      var side = new Vector2(-dir.Y, dir.X);
      ui.Line(edge, tip, 4f, color);
      ui.Line(tip, tip - dir * 14f + side * 11f, 4f, color);
      ui.Line(tip, tip - dir * 14f - side * 11f, 4f, color);
      return;
    }
    // Attached: the portal point is just above the label, over its top edge.
    bool attached = target.Y <= rect.Y + 4f && target.Y >= rect.Y - 30f && target.X >= rect.X + 16f && target.X <= rect.Right - 16f;
    if (attached)
    {
      // A small notch toward the portal.
      var notch = new Vector2(target.X, rect.Y);
      ui.Line(notch + new Vector2(-9f, 0f), notch + new Vector2(0f, -9f), 3f, color);
      ui.Line(notch + new Vector2(9f, 0f), notch + new Vector2(0f, -9f), 3f, color);
      return;
    }
    ui.Line(edge, target, 2.5f, color);
    ui.Circle(target, 6f, color);
    ui.Circle(target, 3f, Gfx.A(Color.White, 0.9f * alpha));
  }

  private void DrawLabel(Ui ui, RunView view, DoorView door, in DoorLabel l, float alpha)
  {
    var rect = l.Shown;
    var color = Gfx.A(l.Color, alpha);
    ui.Box(rect, new Color(10, 12, 18, (int)(225 * alpha)), Gfx.A(l.Color, 0.9f * alpha), 6f, l.Voters > 0 ? 3f : 1.5f);
    float x = rect.X, cy = rect.Y + LabelPad;
    ui.Text(l.Title, new Vector2(x + LabelPad, cy), 22f, color);
    cy += 28f;
    if (l.Elite != null)
    {
      ui.Text(l.Elite, new Vector2(x + LabelPad, cy), 16f, Gfx.A(Palette.Elite, alpha));
      cy += 22f;
    }
    ui.Text(l.Reward, new Vector2(x + LabelPad, cy), 16f, Gfx.A(door.Kind == RoomKind.Shop ? ui.Theme.TextDim : Palette.Reward(door.Reward), alpha));
    cy += 22f;
    if (l.Roster != null)
    {
      ui.Paragraph(l.Roster, new Vector2(x + LabelPad, cy + 2f), rect.Width - LabelPad * 2f, 15f, Gfx.A(ui.Theme.TextDim, alpha));
      cy += l.RosterHeight + 4f;
    }
    if (l.Voters > 0) VoterRows(ui, view, door.VoteMask, rect.Width - LabelPad * 2f, draw: true, new Vector2(x + LabelPad, cy), alpha);
  }

  /// <summary>The heroes standing in a portal, wrapped to the label width. Returns the rows used.</summary>
  private static int VoterRows(Ui ui, RunView view, int mask, float width, bool draw, Vector2 at, float alpha)
  {
    int rows = 1;
    float px = 0f;
    for (int p = 0; p < SimConst.MaxPlayers; p++)
    {
      if ((mask & (1 << p)) == 0) continue;
      var name = PlayerName(view, p);
      float w = 16f + ui.MeasureText(name, 15f).X + 10f;
      if (px > 0f && px + w > width)
      {
        rows++;
        px = 0f;
      }
      if (draw)
      {
        var c = Gfx.A(Palette.Player(p), alpha);
        var origin = at + new Vector2(px, (rows - 1) * 22f);
        ui.Circle(origin + new Vector2(6f, 10f), 6f, c);
        ui.Text(name, origin + new Vector2(16f, 1f), 15f, c);
      }
      px += w;
    }
    return rows;
  }

  private string Affixes(EliteAffix affixes)
  {
    int key = (int)affixes;
    if (affixText.TryGetValue(key, out var s)) return s;
    builder.Clear().Append("Elite");
    bool first = true;
    for (int bit = 0; bit < 8; bit++)
    {
      var a = (EliteAffix)(1 << bit);
      if ((affixes & a) == 0) continue;
      builder.Append(first ? ": " : ", ").Append(Palette.AffixName(a));
      first = false;
    }
    s = builder.ToString();
    affixText[key] = s;
    return s;
  }

  /// <summary>"Ash Regent · 4 Gnawer · 2 Bile Lobber", leaders first (cached per encounter).</summary>
  public string Roster(EncounterDef encounter)
  {
    if (rosterText.TryGetValue(encounter.Id, out var s)) return s;
    builder.Clear();
    int shown = 0;
    foreach (var entry in encounter.Roster)
    {
      if (shown == 4)
      {
        builder.Append(" · more");
        break;
      }
      if (builder.Length > 0) builder.Append(" · ");
      if (entry.Enemy.Rank == UnitRank.Boss) builder.Append(entry.Enemy.Name);
      else builder.Append(entry.Count).Append(' ').Append(entry.Enemy.Name);
      shown++;
    }
    s = builder.ToString();
    rosterText[encounter.Id] = s;
    return s;
  }
}
