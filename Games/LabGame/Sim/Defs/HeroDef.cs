using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>A playable hero: base stats, six abilities (slot 0 = basic attack, 5 = ultimate) and its legendary upgrades.</summary>
public sealed class HeroDef : Def
{
  public string Title = "";
  public string Description = "";
  public uint Color = 0xFFFFFFFF;
  public float Radius = 40f;
  /// <summary>Only base values are used.</summary>
  public readonly StatBlock BaseStats = new();
  public readonly AbilityDef[] Abilities = new AbilityDef[SimConst.AbilitySlots];
  public readonly List<LegendaryDef> Legendaries = new();
  /// <summary>Distance the bot tries to keep from its target (melee ~150, ranged ~600).</summary>
  public float PreferredRange = 150f;

  public HeroDef(string key, string name) : base(key, name)
  {
    BaseStats.SetBase(StatId.MaxHp, 700f);
    BaseStats.SetBase(StatId.HpRegen, 3f);
    BaseStats.SetBase(StatId.MoveSpeed, 330f);
    BaseStats.SetBase(StatId.AttackDamage, 1f);
    BaseStats.SetBase(StatId.AttackSpeed, 1f);
    BaseStats.SetBase(StatId.AbilityPower, 1f);
    BaseStats.SetBase(StatId.CritChance, 0.05f);
    BaseStats.SetBase(StatId.CritMultiplier, 1.5f);
    BaseStats.SetBase(StatId.ProjectileSpeed, 1f);
    BaseStats.SetBase(StatId.GoldFind, 1f);
    BaseStats.SetBase(StatId.HealingReceived, 1f);
    BaseStats.Recompute();
  }

  public void SetStat(StatId id, float value)
  {
    BaseStats.SetBase(id, value);
    BaseStats.Recompute();
  }

  /// <summary>Adds a legendary for one of this hero's ability slots.</summary>
  public LegendaryDef Legendary(LegendaryDef legendary)
  {
    legendary.Hero = this;
    Legendaries.Add(legendary);
    return legendary;
  }
}

/// <summary>Edits a cast's stat bundle (relics and legendaries).</summary>
public delegate void CastModifier(AbilityDef ability, ref CastStats stats);

/// <summary>
/// Boss reward that changes how one ability of one hero works. It may edit the stat bundle via
/// <see cref="ModifyCast"/>; behaviour changes are written in the ability's code as
/// <c>if (c.Has(legendary))</c>.
/// </summary>
public sealed class LegendaryDef : Def
{
  public string Description = "";
  public HeroDef? Hero { get; internal set; }
  public int Slot;
  public CastModifier? ModifyCast;

  public LegendaryDef(string key, string name, int slot) : base(key, name) => Slot = slot;
}
