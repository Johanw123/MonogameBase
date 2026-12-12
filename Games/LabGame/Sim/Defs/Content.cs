using System;
using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>
/// The static, read-only definition tables, filled once on first access by
/// <see cref="ContentRegistry.RegisterAll"/>. The UI queries them by id (ids come from
/// snapshots, run views and commands) or by key.
/// </summary>
public static class Content
{
  public static readonly DefTable<HeroDef> Heroes = new();
  public static readonly DefTable<AbilityDef> Abilities = new();
  public static readonly DefTable<GemDef> Gems = new();
  public static readonly DefTable<RelicDef> Relics = new();
  public static readonly DefTable<LegendaryDef> Legendaries = new();
  public static readonly DefTable<EnemyDef> Enemies = new();
  public static readonly DefTable<EncounterDef> Encounters = new();
  public static readonly DefTable<RoomLayoutDef> Layouts = new();

  private static bool loaded;

  static Content() => Load();

  /// <summary>Forces registration (normally implicit on first access).</summary>
  public static void EnsureLoaded() => Load();

  private static void Load()
  {
    if (loaded) return;
    loaded = true;
    ContentRegistry.RegisterAll();
    Validate();
  }

  // ---- Registration (called from Content/ modules) ----

  /// <summary>Registers a hero with its six abilities and its legendaries.</summary>
  internal static HeroDef AddHero(HeroDef hero)
  {
    for (int i = 0; i < SimConst.AbilitySlots; i++)
    {
      if (hero.Abilities[i] == null) throw new InvalidOperationException($"Hero '{hero.Key}' has no ability in slot {i}.");
      Abilities.Add(hero.Abilities[i]);
    }
    hero.Abilities[0].IsBasicAttack = true;
    hero.Abilities[SimConst.UltimateSlot].IsUltimate = true;
    foreach (var l in hero.Legendaries)
    {
      l.Hero = hero;
      Legendaries.Add(l);
    }
    return Heroes.Add(hero);
  }

  /// <summary>Registers an enemy (or summon) and its abilities.</summary>
  internal static EnemyDef AddEnemy(EnemyDef enemy)
  {
    if (enemy.Rank == UnitRank.Fodder)
    {
      // The lean horde path relies on these (crowd grid cell size, contact bound, heroes never shoved).
      if (enemy.Abilities.Count > 0) throw new InvalidOperationException($"Fodder enemy '{enemy.Key}' cannot have abilities (it attacks by contact).");
      if (enemy.Radius < SimConst.MinFodderRadius || enemy.Radius > SimConst.MaxFodderRadius)
        throw new InvalidOperationException($"Fodder enemy '{enemy.Key}' radius must be {SimConst.MinFodderRadius}-{SimConst.MaxFodderRadius}.");
      if (enemy.Mass >= 2f) throw new InvalidOperationException($"Fodder enemy '{enemy.Key}' mass must stay below 2.");
      if (enemy.ContactCooldown < 0.5f) throw new InvalidOperationException($"Fodder enemy '{enemy.Key}' contact cooldown must be at least 0.5 s.");
    }
    foreach (var use in enemy.Abilities) Abilities.Add(use.Ability);
    return Enemies.Add(enemy);
  }

  internal static AbilityDef AddAbility(AbilityDef ability) => Abilities.Add(ability);
  internal static GemDef AddGem(GemDef gem) => Gems.Add(gem);
  internal static RelicDef AddRelic(RelicDef relic) => Relics.Add(relic);
  internal static RoomLayoutDef AddLayout(RoomLayoutDef layout) => Layouts.Add(layout);

  internal static EncounterDef AddEncounter(EncounterDef encounter)
  {
    foreach (var wave in encounter.Waves)
      foreach (var pack in wave.Packs)
        if (pack.Enemy.Id < 0) throw new InvalidOperationException($"Encounter '{encounter.Key}' uses unregistered enemy '{pack.Enemy.Key}'.");
    if (encounter.Horde is { } horde)
    {
      if (horde.Mix.Count == 0) throw new InvalidOperationException($"Encounter '{encounter.Key}' has a horde with an empty mix.");
      foreach (var m in horde.Mix)
        if (m.Enemy.Id < 0) throw new InvalidOperationException($"Encounter '{encounter.Key}' uses unregistered enemy '{m.Enemy.Key}'.");
      foreach (var s in horde.Specials)
        if (s.Enemy.Id < 0) throw new InvalidOperationException($"Encounter '{encounter.Key}' uses unregistered enemy '{s.Enemy.Key}'.");
      if (horde.Total <= 0 || horde.MaxAlive <= 0 || !(horde.PeakRate > 0f) || horde.StartRate < 0f)
        throw new InvalidOperationException($"Encounter '{encounter.Key}' has a horde with a bad total, cap or pace.");
    }
    encounter.BuildRoster();
    return Encounters.Add(encounter);
  }

  private static void Validate()
  {
    foreach (var hero in Heroes.All)
      foreach (var l in hero.Legendaries)
        if ((uint)l.Slot >= SimConst.AbilitySlots) throw new InvalidOperationException($"Legendary '{l.Key}' has invalid slot {l.Slot}.");
    foreach (var e in Encounters.All)
      if (e.Waves.Count == 0 && e.Hook == null && e.Horde == null) throw new InvalidOperationException($"Encounter '{e.Key}' has no waves, horde or hook.");
    foreach (var layout in Layouts.All)
      if (layout.Doors.Length < 4 || layout.PlayerStarts.Length < SimConst.MaxPlayers)
        throw new InvalidOperationException($"Layout '{layout.Key}' needs 4 doors and {SimConst.MaxPlayers} player starts.");
    if (Heroes.Count == 0) throw new InvalidOperationException("No heroes registered.");
  }

  // ---- Pools used by the run ----

  public static void EncountersFor(RoomKind kind, int act, List<EncounterDef> into)
  {
    foreach (var e in Encounters.All)
      if (e.InDoorPools && e.Kind == kind && act >= e.MinAct && act <= e.MaxAct) into.Add(e);
  }

  public static void CombatLayouts(List<RoomLayoutDef> into)
  {
    foreach (var l in Layouts.All)
      if (l.ForCombat) into.Add(l);
  }
}
