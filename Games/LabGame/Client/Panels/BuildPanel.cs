using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>
/// The build screen (Tab): the six abilities with their sockets, loose gems, relics,
/// upgrades and hero stats. Gems move by dragging, or by clicking a gem and then a socket;
/// sockets that accept the gem light up (<see cref="GameHost.CanSocket"/>). Right-click or
/// drag a socketed gem back to the gem area to take it out; "Merge" fuses two identical gems.
/// </summary>
public sealed class BuildPanel
{
  private const float RowHeight = 104f;
  private const float SocketSize = 66f;
  private const float TileWidth = 104f;
  private const float TileHeight = 112f;
  private const float DragThreshold = 8f;

  private readonly List<GemItem> loose = new();
  private readonly List<string> upgradeLines = new();
  private readonly List<(string Label, string Value)> statLines = new();
  private readonly Dictionary<int, string> gemIds = new();
  private readonly string[,] socketIds = new string[SimConst.AbilitySlots, SimConst.MaxSockets];
  private readonly List<string> relicIds = new();
  private int revision = -1;
  private string title = "";

  // Gem being dragged or selected (uid), and where a drag started.
  private int dragUid;
  private int dragSlot = -1, dragSocket = -1;
  private Vector2 dragStart;
  private bool dragging;
  private int selectedUid;

  /// <summary>Set by the caller: the right mouse button went down this frame.</summary>
  public bool RightClick { get; set; }

  public BuildPanel()
  {
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
      for (int s = 0; s < SimConst.MaxSockets; s++)
        socketIds[slot, s] = $"socket:{slot}:{s}";
  }

  public void Reset()
  {
    dragUid = selectedUid = 0;
    dragging = false;
    revision = -1;
  }

  private string GemId(int index)
  {
    if (!gemIds.TryGetValue(index, out var s)) gemIds[index] = s = "gem:" + index;
    return s;
  }

  private void Refresh(BuildCache cache)
  {
    if (cache.Revision == revision) return;
    revision = cache.Revision;
    var build = cache.Build!;
    var hero = cache.Hero!;
    title = "Build  ·  " + hero.Name;
    loose.Clear();
    foreach (var gem in build.Gems)
      if (!build.FindSocket(gem.Uid, out _, out _)) loose.Add(gem);
    // Same gems side by side: by def, then level.
    loose.Sort((a, b) => a.GemId != b.GemId ? a.GemId.CompareTo(b.GemId) : b.Level.CompareTo(a.Level));

    upgradeLines.Clear();
    var counts = new Dictionary<string, int>();
    var order = new List<string>();
    foreach (var shard in build.Shards)
    {
      string line = shard.Describe(hero);
      if (counts.TryGetValue(line, out int n)) counts[line] = n + 1;
      else
      {
        counts[line] = 1;
        order.Add(line);
      }
    }
    foreach (var line in order) upgradeLines.Add(counts[line] > 1 ? line + "  x" + counts[line] : line);

    statLines.Clear();
    for (var id = (StatId)0; id < StatId.Count; id++)
    {
      float v = cache.Stats[id];
      bool shown = id is StatId.MaxHp or StatId.MoveSpeed or StatId.AttackDamage or StatId.AttackSpeed or StatId.AbilityPower
        or StatId.CritChance or StatId.CritMultiplier || MathF.Abs(v) > 0.0001f && MathF.Abs(v - 1f) > 0.0001f;
      if (shown) statLines.Add((StatBlock.Label(id), Texts.Stat(id, v)));
    }
    while (relicIds.Count < build.Relics.Count) relicIds.Add("relic:" + relicIds.Count);
    if (dragUid != 0 && build.FindGem(dragUid) == null) dragUid = 0;
    if (selectedUid != 0 && build.FindGem(selectedUid) == null) selectedUid = 0;
  }

  /// <summary>Draws the screen. Returns false when it should close.</summary>
  public bool Draw(Ui ui, BuildCache cache, ISession session, Bindings bindings, float time)
  {
    var build = cache.Build;
    var hero = cache.Hero;
    var player = cache.Player;
    if (build == null || hero == null || player == null) return false;
    Refresh(cache);

    float width = MathF.Min(1720f, ui.Size.X - 60f);
    float height = ui.Size.Y - 60f;
    var panel = new UiRect((ui.Size.X - width) * 0.5f, 30f, width, height);
    ui.Panel(panel);
    Art.Portrait(ui, hero, new Vector2(panel.X + 50, panel.Y + 40), 72);
    ui.Text(title, new Vector2(panel.X + 96, panel.Y + 16), 30, ui.Theme.Warning);
    string closeLabel = bindings.Bracket("Close", GameAction.BuildScreen);
    bool keep = !ui.Button(closeLabel, new UiRect(panel.Right - 24f - 170f, panel.Y + 16f, 170f, 40f), 17f, true, "build.close");
    Icons.Coin(ui, new Vector2(panel.Right - 300f, panel.Y + 36f), 10f);
    ui.Text(Fmt.Int(build.Gold), new Vector2(panel.Right - 284f, panel.Y + 22f), 24f, Palette.Gold);
    for (int i = 0; i < Math.Min(build.Lives, 6); i++) Icons.Life(ui, new Vector2(panel.Right - 420f + i * 20f, panel.Y + 36f), 18f, true);

    int held = dragUid != 0 ? dragUid : selectedUid;
    bool pointerUp = ui.Pointer.Released;

    // ---- Abilities ----
    float leftWidth = MathF.Min(820f, width * 0.5f);
    float lx = panel.X + 24f;
    float ly = panel.Y + 76f;
    ui.Text("Abilities", new Vector2(lx, ly), 20f, ui.Theme.TextDim);
    ly += 30f;
    var slots = cache.Slots;
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
    {
      var def = hero.Abilities[slot];
      if (def == null) continue;
      var row = new UiRect(lx, ly + slot * RowHeight, leftWidth, RowHeight - 8f);
      ui.Box(row, ui.Theme.CardFill, Gfx.A(ui.Theme.Brass, .36f), 3f, 1f);
      var icon = new UiRect(row.X + 12f, row.Y + 10f, 76f, 76f);
      Icons.Ability(ui, icon, def);
      string key = bindings.SlotLabel(slot);
      var stats = slots?[slot];
      if (ui.Hovered(icon) && dragUid == 0)
        ui.Tooltip(icon, def.Name, Texts.AbilityBody(def, stats, cache.Revision), Gfx.Rgba(def.Color), Texts.AbilityLine(def, stats, cache.Revision, key));
      ui.Text(def.Name, new Vector2(icon.Right + 14f, row.Y + 12f), 22f, ui.Theme.Text);
      ui.Text(Texts.AbilityLine(def, stats, cache.Revision, key), new Vector2(icon.Right + 14f, row.Y + 42f), 15f, ui.Theme.TextDim);
      ui.Text(Texts.Tags(def.Tags), new Vector2(icon.Right + 14f, row.Y + 64f), 14f, ui.Theme.TextFaint);
      if (stats?.Legendary != null)
      {
        var badge = new UiRect(icon.X - 4f, icon.Y - 4f, icon.Width + 8f, icon.Height + 8f);
        ui.Outline(badge, Palette.Legendary, 2.5f, 10f);
        if (ui.Hovered(icon)) ui.Tooltip(icon, stats.Legendary.Name, stats.Legendary.Description, Palette.Legendary, "Legendary · reworks " + def.Name);
      }

      for (int s = 0; s < SimConst.MaxSockets; s++)
      {
        var socket = new UiRect(row.Right - 14f - (SimConst.MaxSockets - s) * (SocketSize + 10f) + 10f, row.Y + (row.Height - SocketSize) * 0.5f, SocketSize, SocketSize);
        DrawSocket(ui, cache, session, slot, s, socket, held, time);
      }
    }

    // ---- Right side ----
    float rx = lx + leftWidth + 28f;
    float rw = panel.Right - 24f - rx;
    float ry = panel.Y + 76f;
    ui.Text("Gems", new Vector2(rx, ry), 20f, ui.Theme.TextDim);
    ui.TextRight(loose.Count == 0 ? "No loose gems" : "Drag onto a socket · click then pick a socket", new Vector2(rx + rw, ry + 3f), 15f, ui.Theme.TextFaint);
    ry += 30f;
    int perRow = Math.Max(1, (int)((rw + 10f) / (TileWidth + 10f)));
    int gemRows = Math.Max(1, (loose.Count + perRow - 1) / perRow);
    var gemArea = new UiRect(rx, ry, rw, Math.Min(gemRows, 3) * (TileHeight + 10f) - 10f + 16f);
    bool dropHere = dragging && dragSlot >= 0 && gemArea.Contains(ui.Mouse);
    ui.Box(gemArea, dropHere ? new Color(30, 50, 60, 230) : new Color(18, 22, 30, 220), dropHere ? ui.Theme.Accent : new Color(48, 58, 76), 8f, dropHere ? 2f : 1f);
    if (dropHere) ui.TextCentered("Drop to take the gem out", gemArea, 18f, ui.Theme.Accent);
    for (int i = 0; i < loose.Count && i < perRow * 3; i++)
    {
      var tile = new UiRect(rx + 8f + (i % perRow) * (TileWidth + 10f), ry + 8f + (i / perRow) * (TileHeight + 10f), TileWidth, TileHeight);
      DrawGemTile(ui, cache, session, loose[i], tile, GemId(i), time);
    }
    if (loose.Count > perRow * 3)
      ui.TextRight("+" + Fmt.Int(loose.Count - perRow * 3) + " more", new Vector2(gemArea.Right - 8f, gemArea.Bottom + 2f), 14f, ui.Theme.TextDim);
    if (pointerUp && dragging && dragSlot >= 0 && gemArea.Contains(ui.Mouse))
      session.SendCommand(PlayerCommand.UnsocketGem(dragSlot, dragSocket));

    ry = gemArea.Bottom + 22f;
    float colWidth = (rw - 20f) * 0.5f;
    // Relics and upgrades on the left half, stats on the right half.
    float cy = ry;
    ui.Text("Relics", new Vector2(rx, cy), 20f, ui.Theme.TextDim);
    cy += 30f;
    if (build.Relics.Count == 0) { ui.Text("None yet", new Vector2(rx, cy), 16f, ui.Theme.TextFaint); cy += 26f; }
    for (int i = 0; i < build.Relics.Count; i++)
    {
      var relic = Content.Relics.Get(build.Relics[i]);
      var rowRect = new UiRect(rx, cy, colWidth, 34f);
      ui.Anchor(relicIds[i], rowRect);
      Icons.Relic(ui, new Vector2(rx + 15f, cy + 16f), 14f, relic);
      ui.Text(relic?.Name ?? "Relic", new Vector2(rx + 38f, cy + 5f), 17f, relic != null ? Gfx.Rgba(relic.Color) : ui.Theme.Text);
      if (relic != null && ui.Hovered(rowRect)) ui.Tooltip(rowRect, relic.Name, relic.Description, Gfx.Rgba(relic.Color), "Relic");
      cy += 36f;
    }
    cy += 12f;
    ui.Text("Upgrades", new Vector2(rx, cy), 20f, ui.Theme.TextDim);
    cy += 30f;
    if (upgradeLines.Count == 0) ui.Text("None yet", new Vector2(rx, cy), 16f, ui.Theme.TextFaint);
    float limit = panel.Bottom - 20f;
    for (int i = 0; i < upgradeLines.Count; i++)
    {
      float h = ui.ParagraphHeight(upgradeLines[i], colWidth, 15f);
      if (cy + h > limit)
      {
        ui.Text("…", new Vector2(rx, cy), 15f, ui.Theme.TextDim);
        break;
      }
      cy += ui.Paragraph(upgradeLines[i], new Vector2(rx, cy), colWidth, 15f, new Color(150, 230, 210)) + 4f;
    }

    float sx = rx + colWidth + 20f;
    float sy = ry;
    ui.Text("Hero", new Vector2(sx, sy), 20f, ui.Theme.TextDim);
    sy += 30f;
    foreach (var (label, value) in statLines)
    {
      if (sy > limit - 20f) break;
      ui.Text(label, new Vector2(sx, sy), 16f, ui.Theme.TextDim);
      ui.TextRight(value, new Vector2(sx + colWidth, sy), 16f, ui.Theme.Text);
      sy += 24f;
    }

    // The dragged gem follows the mouse, drawn last.
    if (dragging && dragUid != 0)
    {
      var gem = build.FindGem(dragUid);
      if (gem != null) Icons.Gem(ui, ui.Mouse + new Vector2(0f, -6f), 24f, gem.Def, gem.Level);
    }
    if (ui.Pointer.Released || !ui.Pointer.Down && dragUid != 0 && !ui.Pointer.Pressed)
    {
      if (!dragging && dragUid != 0 && ui.Pointer.Released) { /* a click: selection was handled by the tile */ }
      dragUid = 0;
      dragging = false;
      dragSlot = dragSocket = -1;
    }
    if (dragUid != 0 && !dragging && Vector2.Distance(ui.Mouse, dragStart) > DragThreshold) dragging = true;
    RightClick = false;
    return keep;
  }

  private void DrawSocket(Ui ui, BuildCache cache, ISession session, int slot, int s, UiRect rect, int held, float time)
  {
    var build = cache.Build!;
    bool exists = s < build.SocketCounts[slot];
    ui.Anchor(socketIds[slot, s], rect);
    if (!exists)
    {
      ui.Box(rect, new Color(14, 16, 20, 200), new Color(40, 44, 54), 8f, 1f);
      var c = rect.Center;
      var metal = new Color(75, 88, 104);
      ui.Ring(c - Vector2.UnitY * 6, 8, metal, 4);
      ui.Box(UiRect.Centered(c + Vector2.UnitY * 5, 24, 18), metal, null, 2);
      ui.Diamond(c + Vector2.UnitY * 5, 4, ui.Theme.PanelFill);
      if (ui.Hovered(rect) && dragUid == 0) ui.Tooltip(rect, "Locked socket", "Socket rewards and the shop add sockets to an ability (up to " + SimConst.MaxSockets + ").", ui.Theme.TextDim);
      return;
    }
    int uid = build.SocketedGem(slot, s);
    var gem = build.FindGem(uid);
    bool valid = held != 0 && held != uid && GameHost.CanSocket(build, held, slot, s);
    bool hovered = ui.Hovered(rect);
    var border = valid ? Gfx.Lerp(ui.Theme.Good, Color.White, 0.3f * Gfx.Pulse(time, 0.8f)) : held != 0 ? new Color(60, 50, 50) : new Color(90, 104, 128);
    ui.Box(rect, valid && hovered ? new Color(30, 60, 40, 240) : new Color(10, 12, 16, 235), border, 8f, valid ? 3f : 1.5f);
    if (gem != null) Icons.Gem(ui, rect.Center + new Vector2(0f, -6f), 20f, gem.Def, gem.Level, dim: dragging && dragUid == uid);
    else Art.Symbol(ui, "socket", rect.Inset(10), new Color(125, 146, 161));

    ui.BlockMouse(rect);
    if (hovered && ui.Pointer.Pressed && gem != null)
    {
      // Start dragging the socketed gem.
      ui.Capture(socketIds[slot, s]);
      dragUid = uid;
      dragSlot = slot;
      dragSocket = s;
      dragStart = ui.Mouse;
      dragging = false;
    }
    if (hovered && ui.Pointer.Released)
    {
      if (dragging && dragUid != 0 && dragUid != uid && GameHost.CanSocket(build, dragUid, slot, s)) session.SendCommand(PlayerCommand.SocketGem(dragUid, slot, s));
      else if (!dragging && selectedUid != 0 && selectedUid != uid && GameHost.CanSocket(build, selectedUid, slot, s))
      {
        session.SendCommand(PlayerCommand.SocketGem(selectedUid, slot, s));
        selectedUid = 0;
      }
      else if (!dragging && gem != null && dragUid == uid) selectedUid = selectedUid == uid ? 0 : uid;
    }
    if (hovered && RightClick && gem != null) session.SendCommand(PlayerCommand.UnsocketGem(slot, s));
    if (selectedUid == uid && gem != null) ui.Outline(rect.Inset(-3f), ui.Theme.Accent, 2.5f, 10f);
    if (hovered && gem?.Def != null && dragUid == 0)
      ui.Tooltip(rect, gem.Def.Name + " " + Texts.Level(gem.Level), Texts.GemBody(gem.Def, gem.Level), Gfx.Rgba(gem.Def.Color),
        "Support gem in " + cache.Hero!.Abilities[slot].Name, "Drag to move it · right-click to take it out");
  }

  private void DrawGemTile(Ui ui, BuildCache cache, ISession session, GemItem gem, UiRect rect, string id, float time)
  {
    var build = cache.Build!;
    var def = gem.Def;
    bool fits = def != null && Texts.GemFitsAny(def, cache.Hero);
    bool selected = selectedUid == gem.Uid;
    bool hovered = ui.Hovered(rect);
    ui.Anchor(id, rect);
    ui.Box(rect, hovered ? ui.Theme.CardHover : ui.Theme.CardFill, selected ? ui.Theme.Accent : def != null ? Gfx.A(Gfx.Rgba(def.Color), 0.6f) : ui.Theme.PanelBorder, 8f, selected ? 2.5f : 1.5f);
    if (!(dragging && dragUid == gem.Uid)) Icons.Gem(ui, new Vector2(rect.Center.X, rect.Y + 34f), 22f, def, gem.Level, dim: !fits);
    var lines = ui.Wrap(def?.Name ?? "Gem", rect.Width - 10f, 13f);
    for (int l = 0; l < Math.Min(2, lines.Length); l++)
    {
      var m = ui.MeasureText(lines[l], 13f);
      ui.Text(lines[l], new Vector2(rect.Center.X - m.X * 0.5f, rect.Y + 70f + l * 16f), 13f, fits ? ui.Theme.Text : ui.Theme.TextDim);
    }

    // Merge with an identical gem.
    GemItem? twin = null;
    if (def != null && gem.Level < SimConst.MaxGemLevel)
      foreach (var other in build.Gems)
        if (other.Uid != gem.Uid && other.GemId == gem.GemId && other.Level == gem.Level) { twin = other; break; }
    var merge = new UiRect(rect.Right - 46f, rect.Y + 4f, 42f, 22f);
    bool overMerge = twin != null && merge.Contains(ui.Mouse);
    if (twin != null)
    {
      if (ui.Button("+1", merge, 13f, true, id + ".merge", ui.Theme.Good)) session.SendCommand(PlayerCommand.CombineGems(gem.Uid, twin.Uid));
      if (overMerge && def != null)
        ui.Tooltip(merge, "Merge", $"Fuse two {def.Name} {Texts.Level(gem.Level)} into one {def.Name} {Texts.Level(gem.Level + 1)}.", ui.Theme.Good);
    }

    ui.BlockMouse(rect);
    if (hovered && !overMerge && ui.Pointer.Pressed)
    {
      ui.Capture(id);
      dragUid = gem.Uid;
      dragSlot = dragSocket = -1;
      dragStart = ui.Mouse;
      dragging = false;
    }
    if (hovered && !overMerge && ui.Pointer.Released && !dragging && dragUid == gem.Uid)
      selectedUid = selectedUid == gem.Uid ? 0 : gem.Uid;
    if (hovered && !overMerge && def != null && dragUid == 0)
      ui.Tooltip(rect, def.Name + " " + Texts.Level(gem.Level), Texts.GemBody(def, gem.Level), Gfx.Rgba(def.Color), "Support gem", Texts.GemFitsLine(def, cache.Hero));
  }
}
