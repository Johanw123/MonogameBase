using System;
using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>
/// Turns a <see cref="PlayerBuild"/> into hero stats and per-ability <see cref="SlotStats"/>.
/// Pure: the sim uses it for heroes, and the UI uses it (with the RunView's build) to show
/// current numbers in tooltips, so both always agree.
/// </summary>
public static class BuildCalc
{
  public static void ComputeHeroStats(HeroDef hero, PlayerBuild build, StatBlock into)
  {
    into.CopyBaseFrom(hero.BaseStats);
    into.Reset();
    foreach (int relicId in build.Relics)
    {
      var relic = Content.Relics.Get(relicId);
      if (relic == null) continue;
      foreach (var mod in relic.Modifiers) into.Add(in mod);
    }
    foreach (var shard in build.Shards)
      if (shard.Kind == ShardKind.Stat) into.Add(new StatModifier(shard.Stat, shard.Mod, shard.Amount));
    into.Recompute();
  }

  /// <summary>Computes one ability slot. <paramref name="heroStats"/> must come from <see cref="ComputeHeroStats"/>.</summary>
  public static SlotStats ComputeSlot(HeroDef hero, PlayerBuild build, StatBlock heroStats, int slot, SlotStats? into = null)
  {
    var def = hero.Abilities[slot];
    var cast = CastStats.Default;
    bool attack = (def.Tags & AbilityTags.Attack) != 0;
    cast.DamageMult = attack ? heroStats[StatId.AttackDamage] : heroStats[StatId.AbilityPower];
    cast.HealMult = heroStats[StatId.AbilityPower];
    cast.CritChance = heroStats[StatId.CritChance];
    cast.CritMult = heroStats[StatId.CritMultiplier];
    cast.AreaMult = 1f + heroStats[StatId.AreaBonus];
    cast.DurationMult = 1f + heroStats[StatId.DurationBonus];
    cast.ProjectileSpeedMult = heroStats[StatId.ProjectileSpeed];
    cast.Lifesteal = heroStats[StatId.Lifesteal];
    if (def.IsBasicAttack) cast.AttackSpeedMult = heroStats[StatId.AttackSpeed];
    else cast.CooldownMult = 1f - heroStats[StatId.CooldownReduction];
    if ((def.Tags & AbilityTags.Projectile) != 0) cast.ExtraProjectiles += (int)MathF.Floor(heroStats[StatId.ExtraProjectiles] + 0.001f);

    foreach (int relicId in build.Relics) Content.Relics.Get(relicId)?.ModifyCast?.Invoke(def, ref cast);

    int socketCount = Math.Clamp(build.SocketCounts[slot], 0, SimConst.MaxSockets);
    for (int s = 0; s < socketCount; s++)
    {
      var gem = build.FindGem(build.SocketedGem(slot, s));
      var gemDef = gem?.Def;
      if (gem == null || gemDef == null || !gemDef.Fits(def.Tags)) continue;
      gemDef.ApplyLevel(ref cast, gem.Level);
    }

    var legendary = build.LegendaryForSlot(slot);
    legendary?.ModifyCast?.Invoke(def, ref cast);

    Span<float> shards = stackalloc float[Math.Max(1, def.Values.Count)];
    shards.Clear();
    float cooldownShard = 0f;
    foreach (var shard in build.Shards)
    {
      if (shard.Slot != slot) continue;
      if (shard.Kind == ShardKind.AbilityValue && (uint)shard.ValueIndex < (uint)def.Values.Count) shards[shard.ValueIndex] += shard.Amount;
      else if (shard.Kind == ShardKind.AbilityCooldown) cooldownShard += shard.Amount;
    }
    return SlotStats.Compute(def, in cast, shards.Slice(0, def.Values.Count), cooldownShard, legendary, into);
  }

  /// <summary>All six slots for a build (UI convenience).</summary>
  public static SlotStats[] ComputeAll(PlayerBuild build)
  {
    var hero = build.Hero ?? throw new InvalidOperationException("Build has no hero.");
    var stats = new StatBlock();
    ComputeHeroStats(hero, build, stats);
    var slots = new SlotStats[SimConst.AbilitySlots];
    for (int i = 0; i < slots.Length; i++) slots[i] = ComputeSlot(hero, build, stats, i);
    return slots;
  }

  /// <summary>
  /// Applies a build to a hero unit: stats, max hp (gaining any increase), regen, speed, slots
  /// and relic trigger state.
  /// </summary>
  public static void ApplyToHero(Unit unit, PlayerBuild build)
  {
    var h = unit.Hero ?? throw new InvalidOperationException("Not a hero.");
    var hero = h.Def;
    ComputeHeroStats(hero, build, h.Stats);
    float oldMax = unit.MaxHp;
    float newMax = h.Stats[StatId.MaxHp];
    unit.MaxHp = newMax;
    if (oldMax <= 1f) unit.Hp = newMax;
    else if (!unit.Dead) unit.Hp = Math.Clamp(unit.Hp + MathF.Max(0f, newMax - oldMax), 1f, newMax);
    unit.Regen = h.Stats[StatId.HpRegen];
    unit.BaseMoveSpeed = h.Stats[StatId.MoveSpeed];
    for (int i = 0; i < SimConst.AbilitySlots; i++) h.Slots[i] = ComputeSlot(hero, build, h.Stats, i, h.Slots[i]);

    var old = new List<RelicState>(h.Relics);
    h.Relics.Clear();
    foreach (int relicId in build.Relics)
    {
      var relic = Content.Relics.Get(relicId);
      if (relic?.Hooks == null) continue;
      RelicState? state = null;
      for (int i = 0; i < old.Count; i++)
      {
        if (old[i].Def != relic) continue;
        state = old[i];
        old.RemoveAt(i);
        break;
      }
      h.Relics.Add(state ?? new RelicState { Def = relic });
    }
  }
}
