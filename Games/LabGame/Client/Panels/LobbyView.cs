using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Xna.Framework;

namespace LabGame.Client;

/// <summary>What the lobby asks the game screen to do.</summary>
public enum LobbyAction
{
  None,
  Leave,
  AddBot,
  RemoveBot,
  CopyCode,
}

/// <summary>
/// The lobby: every hero as a card, the full kit of the one under the mouse (or picked), the
/// party with ready states, bot seats for offline play, and ready/start. Driven only by
/// <see cref="RunView"/> and commands, so it works the same for an online room.
/// </summary>
public sealed class LobbyView
{
  private readonly StringBuilder builder = new();
  private readonly Dictionary<int, string> heroIds = new();
  private readonly Dictionary<int, string> statLines = new();
  private readonly Dictionary<int, string> legendaryLines = new();
  private int previewHero = -1;

  public int PreviewHero => previewHero;

  private string HeroId(int index)
  {
    if (!heroIds.TryGetValue(index, out var s)) heroIds[index] = s = "hero:" + index;
    return s;
  }

  private string? spacedFor, spacedCode;
  private float copiedAt = -100f;

  /// <summary>Call after a successful copy: the button says so for a moment.</summary>
  public void MarkCopied(float time) => copiedAt = time;

  /// <summary>The room code, big, with a copy button; true when Copy was clicked.</summary>
  private bool DrawRoomCode(Ui ui, string code)
  {
    if (spacedFor != code)
    {
      spacedFor = code;
      builder.Clear();
      foreach (char c in code) builder.Append(c).Append(' ');
      spacedCode = builder.ToString().TrimEnd();
    }
    var box = new UiRect(ui.Size.X * 0.5f - 320f, 14f, 640f, 96f);
    ui.Box(box, new Color(20, 34, 44, 245), ui.Theme.Accent, 10f, 2f);
    ui.Text("ROOM CODE", new Vector2(box.X + 24f, box.Y + 14f), 15f, ui.Theme.Accent);
    ui.Text("Friends type it", new Vector2(box.X + 24f, box.Y + 44f), 15f, ui.Theme.TextDim);
    ui.Text("under Join game", new Vector2(box.X + 24f, box.Y + 64f), 15f, ui.Theme.TextDim);
    ui.TextCentered(spacedCode!, new UiRect(box.X + 170f, box.Y, box.Width - 170f - 24f - 130f - 10f, box.Height), 50f, Color.White);
    var button = new UiRect(box.Right - 24f - 130f, box.Center.Y - 24f, 130f, 48f);
    ui.Anchor("lobby.copy", button);
    bool copied = ui.Time - copiedAt < 2f;
    return ui.Button(copied ? "Copied" : "Copy", button, 19f, true, "lobby.copy", copied ? ui.Theme.Good : ui.Theme.Accent);
  }

  public LobbyAction Draw(Ui ui, ClientSession client, BuildCache cache, Bindings bindings)
  {
    var session = client.Session;
    var view = session.RunView;
    var me = view.Player(session.LocalPlayerId);
    var action = LobbyAction.None;
    var heroes = Content.Heroes.All;

    Art.Backdrop(ui, true);
    ui.Text("Choose your hero", new Vector2(40f, 28f), 40f, ui.Theme.Text);
    ui.Text(client.Label, new Vector2(42f, 80f), 18f, ui.Theme.TextDim);
    if (client.StatusLine is { } status) ui.Text(status, new Vector2(240f, 80f), 18f, ui.Theme.Warning);
    if (client.RoomCode is { } code && DrawRoomCode(ui, code)) action = LobbyAction.CopyCode;

    // ---- Hero cards ----
    float cardWidth = 354f, cardHeight = (ui.Size.Y - 200f) / 4;
    float x = 40f, y = 124f;
    int selected = me?.Build.HeroId ?? -1;
    int hovered = -1;
    for (int i = 0; i < heroes.Count; i++)
    {
      var hero = heroes[i];
      var rect = new UiRect(x, y + i * (cardHeight + 12f), cardWidth, cardHeight);
      ui.Anchor(HeroId(i), rect);
      bool picked = hero.Id == selected;
      bool clicked = ui.Clickable(rect, HeroId(i), out bool over, out _);
      if (over) hovered = hero.Id;
      var color = Gfx.Rgba(hero.Color);
      ui.Box(rect, over || picked ? ui.Theme.CardHover : ui.Theme.PanelFill, null, 3);
      if (picked) ui.Frame(rect);
      else ui.Outline(rect, over ? ui.Theme.Accent : Gfx.A(ui.Theme.Brass, 0.45f), 1.5f, 3);
      var center = new Vector2(rect.X + 89, rect.Center.Y);
      ui.Shapes.FillCircle(center * ui.Scale, 62 * ui.Scale, Gfx.A(color, 0.32f), aaSize: 64 * ui.Scale);
      ui.Ring(center, 68, Gfx.A(color, 0.45f));
      Art.Portrait(ui, hero, center, over ? 204 : 192);
      var nameBox = new UiRect(rect.X + 166, center.Y - 38, 172, 36);
      ui.TextCentered(hero.Name, nameBox, 29, picked ? ui.Theme.Warning : ui.Theme.Text);
      ui.Flourish(new Vector2(nameBox.Center.X, center.Y + 9), 114, ui.Theme.Brass);
      ui.TextCentered(hero.Title, nameBox with { Y = center.Y + 16 }, 17, ui.Theme.TextDim);
      // Who else picked it.
      float px = rect.Right - 14f;
      foreach (var p in view.Players)
      {
        if (p.Build.HeroId != hero.Id) continue;
        ui.Circle(new Vector2(px, rect.Y + 14f), 6f, Palette.Player(p.PlayerId));
        px -= 16f;
      }
      if (clicked && me != null && !me.Ready) session.SendCommand(PlayerCommand.SelectHero(hero.Id));
    }
    if (hovered >= 0) previewHero = hovered;
    else if (selected >= 0) previewHero = selected;
    else if (previewHero < 0 && heroes.Count > 0) previewHero = heroes[0].Id;

    // ---- Kit ----
    var party = new UiRect(ui.Size.X - 40f - 380f, 124f, 380f, ui.Size.Y - 124f - 40f);
    var kit = new UiRect(x + cardWidth + 30f, 124f, party.X - 30f - (x + cardWidth + 30f), ui.Size.Y - 124f - 40f);
    var shown = Content.Heroes.Get(previewHero);
    if (shown != null) DrawKit(ui, shown, kit, bindings);

    // ---- Party ----
    ui.Panel(party);
    ui.Text("Party", new Vector2(party.X + 20f, party.Y + 16f), 24f, ui.Theme.Text);
    float py = party.Y + 56f;
    foreach (var p in view.Players)
    {
      var row = new UiRect(party.X + 14f, py, party.Width - 28f, 86f);
      var color = Palette.Player(p.PlayerId);
      ui.Box(row, new Color(24, 30, 40, 240), Gfx.A(color, 0.6f), 6f, 1.5f);
      ui.Box(new UiRect(row.X, row.Y, 5f, row.Height), color, null, 2f);
      if (p.Build.Hero != null) Art.Portrait(ui, p.Build.Hero, new Vector2(row.X + 43, row.Center.Y), 82);
      ui.Text(p.Name, new Vector2(row.X + 86, row.Y + 18), MathF.Min(19, 245 * 19 / ui.MeasureText(p.Name, 19).X), color);
      ui.Text((p.Build.Hero?.Name ?? "Choosing…") + (p.PlayerId == session.LocalPlayerId ? "  (you)" : ""), new Vector2(row.X + 86, row.Y + 48), 15f, ui.Theme.TextDim);
      ui.TextRight(p.Ready ? "Ready" : "Not ready", new Vector2(row.Right - 12f, row.Y + 47f), 17f, p.Ready ? ui.Theme.Good : ui.Theme.TextFaint);
      py += 96f;
    }
    for (int i = view.Players.Count; i < SimConst.MaxPlayers; i++)
    {
      var row = new UiRect(party.X + 14f, py, party.Width - 28f, 86f);
      ui.Box(row, new Color(16, 18, 24, 200), new Color(40, 46, 58), 6f, 1f);
      ui.Text("Open seat", new Vector2(row.X + 16f, row.Y + 32f), 17f, ui.Theme.TextFaint);
      py += 96f;
    }

    float by = party.Bottom - 20f - 50f;
    if (client.CanManageBots)
    {
      var add = new UiRect(party.X + 20f, py + 8f, (party.Width - 50f) * 0.5f, 42f);
      var remove = add with { X = add.Right + 10f };
      if (ui.Button("Add bot", add, 17f, view.Players.Count < SimConst.MaxPlayers, "lobby.addbot")) action = LobbyAction.AddBot;
      bool anyBot = view.Players.Count > 1;
      if (ui.Button("Remove bot", remove, 17f, anyBot, "lobby.removebot")) action = LobbyAction.RemoveBot;
      ui.Paragraph("Bots pick a hero and play on their own.", new Vector2(party.X + 20f, add.Bottom + 10f), party.Width - 40f, 15f, ui.Theme.TextFaint);
    }

    bool othersReady = true;
    foreach (var p in view.Players)
      if (p.PlayerId != session.LocalPlayerId && !p.Ready) othersReady = false;
    bool hasHero = me?.Build.Hero != null;
    bool ready = me?.Ready ?? false;
    string label = ready ? "Cancel ready" : othersReady ? "Start run" : "Ready";
    var readyRect = new UiRect(party.X + 20f, by, party.Width - 40f, 50f);
    ui.Anchor("lobby.ready", readyRect);
    if (ui.Button(label, readyRect, 21f, hasHero, "lobby.ready", hasHero && !ready ? ui.Theme.Good : null))
      session.SendCommand(PlayerCommand.SetReady(!ready));
    if (!hasHero) ui.TextCentered("Pick a hero first", new UiRect(readyRect.X, readyRect.Y - 30f, readyRect.Width, 24f), 16f, ui.Theme.Warning);
    else if (ready && !othersReady) ui.TextCentered("Waiting for the party…", new UiRect(readyRect.X, readyRect.Y - 30f, readyRect.Width, 24f), 16f, ui.Theme.TextDim);

    if (ui.Button("Back", new UiRect(ui.Size.X - 40f - 140f, 32f, 140f, 44f), 18f, true, "lobby.back")) action = LobbyAction.Leave;
    return action;
  }

  private void DrawKit(Ui ui, HeroDef hero, UiRect rect, Bindings bindings)
  {
    ui.Panel(rect);
    float pad = 22f;
    float x = rect.X + pad, w = rect.Width - pad * 2;
    float y = rect.Y + 16f;
    ui.Text(hero.Name, new Vector2(x, y), 30f, ui.Theme.Warning);
    ui.TextRight(hero.Title, new Vector2(rect.Right - pad, y + 10f), 18f, ui.Theme.TextDim);
    y += 44f;
    y += ui.Paragraph(hero.Description, new Vector2(x, y), w, 17f, ui.Theme.Text) + 6f;
    ui.Text(StatLine(hero), new Vector2(x, y), 15f, ui.Theme.TextDim);
    y += 42f;

    // Abilities, compact: icon, name, key and numbers, then the description.
    float bottom = rect.Bottom - 16f;
    string legendaries = LegendaryLine(hero);
    float legendHeight = legendaries.Length > 0 ? ui.ParagraphHeight(legendaries, w, 15f) + 34f : 0f;
    float textWidth = w - 66f;
    for (int slot = 0; slot < SimConst.AbilitySlots; slot++)
    {
      var def = hero.Abilities[slot];
      if (def == null) continue;
      string body = Texts.AbilityBody(def, null, 0);
      float start = y;
      float bodySize = w < 810 ? 15f : 17f;
      float h = 22f + ui.ParagraphHeight(body, textWidth, bodySize) + 10f;
      if (y + h > bottom - legendHeight) bodySize = 14f;
      var icon = new UiRect(x, y + 2f, 56f, 56f);
      Icons.Ability(ui, icon, def);
      string key = bindings.SlotLabel(slot);
      ui.Text(def.Name, new Vector2(x + 66f, y), 19f, slot == SimConst.UltimateSlot ? Palette.Legendary : ui.Theme.Text);
      var nameWidth = ui.MeasureText(def.Name, 19f).X;
      ui.Text(Texts.AbilityLine(def, null, 0, key), new Vector2(x + 66f + nameWidth + 12f, y + 3f), 14f, ui.Theme.TextDim);
      y += 24f;
      y += ui.Paragraph(body, new Vector2(x + 66f, y), textWidth, bodySize, new Color(200, 206, 216)) + 12f;
      y = MathF.Max(y, start + (w < 810 ? 74 : 85));
      if (ui.Hovered(icon)) ui.Tooltip(icon, def.Name, body, Gfx.Rgba(def.Color), Texts.AbilityLine(def, null, 0, key), Texts.Tags(def.Tags));
    }
    if (legendaries.Length > 0 && y < bottom - 40f)
    {
      ui.Text("Legendaries (from bosses)", new Vector2(x, y + 2f), 16f, Palette.Legendary);
      ui.Paragraph(legendaries, new Vector2(x, y + 26f), w, 15f, ui.Theme.TextDim);
    }
  }

  private string StatLine(HeroDef hero)
  {
    if (statLines.TryGetValue(hero.Id, out var s)) return s;
    var stats = hero.BaseStats;
    builder.Clear()
      .Append(StatBlock.Label(StatId.MaxHp)).Append(' ').Append(Texts.Stat(StatId.MaxHp, stats[StatId.MaxHp]))
      .Append("  ·  ").Append(StatBlock.Label(StatId.MoveSpeed)).Append(' ').Append(Texts.Stat(StatId.MoveSpeed, stats[StatId.MoveSpeed]))
      .Append("  ·  ").Append(hero.PreferredRange > 300f ? "Ranged" : "Melee");
    float reduction = stats[StatId.DamageReduction];
    if (reduction > 0f) builder.Append("  ·  ").Append(StatBlock.Label(StatId.DamageReduction)).Append(' ').Append(Texts.Stat(StatId.DamageReduction, reduction));
    s = builder.ToString();
    statLines[hero.Id] = s;
    return s;
  }

  private string LegendaryLine(HeroDef hero)
  {
    if (legendaryLines.TryGetValue(hero.Id, out var s)) return s;
    builder.Clear();
    foreach (var l in hero.Legendaries)
    {
      var ability = (uint)l.Slot < SimConst.AbilitySlots ? hero.Abilities[l.Slot] : null;
      if (builder.Length > 0) builder.Append('\n');
      builder.Append(l.Name);
      if (ability != null) builder.Append(" (").Append(ability.Name).Append(')');
      builder.Append(": ").Append(l.Description);
    }
    s = builder.ToString();
    legendaryLines[hero.Id] = s;
    return s;
  }
}
