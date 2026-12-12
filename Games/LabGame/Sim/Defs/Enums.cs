using System;

namespace LabGame.Sim;

public enum Team : byte
{
  Players = 0,
  Enemies = 1,
}

public enum DamageType : byte
{
  Physical,
  Fire,
  Cold,
  Lightning,
  Arcane,
}

/// <summary>Ability tags. Support gems fit an ability when its tags satisfy the gem's requirements.</summary>
[Flags]
public enum AbilityTags : uint
{
  None = 0,
  Attack = 1u << 0,
  Spell = 1u << 1,
  Projectile = 1u << 2,
  Area = 1u << 3,
  Melee = 1u << 4,
  Duration = 1u << 5,
  Summon = 1u << 6,
  Movement = 1u << 7,
  Channel = 1u << 8,
  Heal = 1u << 9,
  Buff = 1u << 10,
  Chain = 1u << 11,
  Trap = 1u << 12,
  /// <summary>Acts repeatedly over its duration: zones that tick, totems, barrages.</summary>
  Periodic = 1u << 13,
  Physical = 1u << 16,
  Fire = 1u << 17,
  Cold = 1u << 18,
  Lightning = 1u << 19,
  Arcane = 1u << 20,

  /// <summary>Any damage-type tag: the ability deals damage.</summary>
  AnyDamage = Physical | Fire | Cold | Lightning | Arcane,
}

/// <summary>How an ability is aimed. Drives the client's aim indicator and the bot.</summary>
public enum TargetingType : byte
{
  /// <summary>Instant, centred on the caster; the aim point is ignored.</summary>
  Self,
  /// <summary>Towards the aim point; distance does not matter.</summary>
  Direction,
  /// <summary>At a ground point, clamped to the cast range.</summary>
  Ground,
  /// <summary>A hostile unit (explicit id, or the nearest hostile to the aim point).</summary>
  UnitEnemy,
  /// <summary>A friendly unit including the caster (explicit id, or the nearest ally to the aim point).</summary>
  UnitAlly,
}

/// <summary>Shape the client draws for the aim indicator.</summary>
public enum AimShape : byte
{
  None,
  Line,
  Circle,
  Cone,
}

public enum StatusType : byte
{
  Stun,
  Root,
  Slow,
  Haste,
  Burn,
  Chill,
  Shock,
  Invulnerable,
  Taunt,
  /// <summary>Damage reduction buff (magnitude = fraction).</summary>
  Fortify,
  /// <summary>The next basic attack is empowered (magnitude = bonus damage fraction).</summary>
  Empower,
  /// <summary>Marked by an ability (the source tracks it).</summary>
  Marked,
  /// <summary>Being moved by a knockback, pull or dash.</summary>
  Displaced,
  Count,
}

/// <summary>Bit per <see cref="StatusType"/>, plus a few unit flags, for the snapshot.</summary>
[Flags]
public enum StatusFlags : uint
{
  None = 0,
  Stun = 1u << StatusType.Stun,
  Root = 1u << StatusType.Root,
  Slow = 1u << StatusType.Slow,
  Haste = 1u << StatusType.Haste,
  Burn = 1u << StatusType.Burn,
  Chill = 1u << StatusType.Chill,
  Shock = 1u << StatusType.Shock,
  Invulnerable = 1u << StatusType.Invulnerable,
  Taunt = 1u << StatusType.Taunt,
  Fortify = 1u << StatusType.Fortify,
  Empower = 1u << StatusType.Empower,
  Marked = 1u << StatusType.Marked,
  Displaced = 1u << StatusType.Displaced,
  Shielded = 1u << 20,
  Enraged = 1u << 21,
  Elite = 1u << 22,
}

public enum UnitKind : byte
{
  Hero,
  Enemy,
  Summon,
}

public enum UnitRank : byte
{
  Trash,
  Captain,
  Boss,
  Hero,
  Summon,
  /// <summary>Horde enemies: weak, numerous, simple. Drawn and replicated on a cheap path.</summary>
  Fodder,
}

/// <summary>Shape hint for drawing enemies before real art exists.</summary>
public enum ShapeHint : byte
{
  Circle,
  Triangle,
  Square,
  Diamond,
  Pentagon,
  Hexagon,
  Star,
  Hero,
  /// <summary>Soft, lumpy body (oozes).</summary>
  Blob,
  /// <summary>Round body with a flat, thick front edge: draw the guarded arc (shield bearers).</summary>
  Shield,
  /// <summary>Sickle shape (assassins, leapers).</summary>
  Crescent,
  /// <summary>Plus sign (banners, totems, objects).</summary>
  Cross,
}

/// <summary>What a unit is doing, for animation.</summary>
public enum UnitAction : byte
{
  Idle,
  Moving,
  /// <summary>Winding up an ability (see the snapshot's action ability and progress).</summary>
  WindUp,
  /// <summary>Locked in place while an ability plays out (enemies holding a telegraph).</summary>
  Casting,
  Dashing,
  Stunned,
  /// <summary>Arriving; not yet active or targetable.</summary>
  Spawning,
  /// <summary>A hero at zero hp (waiting to respawn or to be stood up).</summary>
  Downed,
}

[Flags]
public enum EliteAffix : byte
{
  None = 0,
  /// <summary>Faster movement and abilities.</summary>
  Hasted = 1 << 0,
  /// <summary>Starts with a large shield.</summary>
  Shielded = 1 << 1,
  /// <summary>Leaves a telegraphed explosion on death.</summary>
  Volatile = 1 << 2,
  /// <summary>Heals for part of the damage it deals.</summary>
  Vampiric = 1 << 3,
  /// <summary>Deals more damage.</summary>
  Frenzied = 1 << 4,
  /// <summary>More hp and crowd-control resistance.</summary>
  Juggernaut = 1 << 5,
  /// <summary>Leaves short-lived burning ground behind it as it walks.</summary>
  Molten = 1 << 6,
  /// <summary>Takes much less damage from attacks launched from far away: close in.</summary>
  Warded = 1 << 7,
}

public enum ZoneShape : byte
{
  Circle,
  /// <summary>Annulus between <c>InnerRadius</c> and <c>Radius</c>.</summary>
  Ring,
  /// <summary>Sector of <c>Radius</c> and half angle <c>HalfAngle</c> around the direction.</summary>
  Cone,
  /// <summary>Rectangle from the position along the direction, <c>Length</c> long and <c>Width</c> wide.</summary>
  Line,
}

/// <summary>Look of a zone. Telegraphs are drawn as warnings until they trigger.</summary>
public enum ZoneVisual : byte
{
  Telegraph,
  FireGround,
  ArrowRain,
  Trap,
  Eruption,
  HealingGround,
  FrostGround,
  SpawnPortal,
  Shockwave,
  Generic,
  /// <summary>A live damaging line (tethers between enemies, sweeping beams): dangerous while it lasts.</summary>
  Beam,
  /// <summary>A harmless buff radius around its owner (banner auras).</summary>
  Aura,
  /// <summary>Lingering poison: dangerous while it lasts.</summary>
  PoisonGround,
  /// <summary>A friendly objective area (hold-the-ground sigils, targets to defend). Never harmful.</summary>
  ObjectiveArea,
  /// <summary>A hero's meteor on its way down (impact when the delay ends); burning ground afterwards.</summary>
  Meteor,
  /// <summary>Burst of frost (event only).</summary>
  FrostNova,
  /// <summary>A small storm cloud that strikes enemies under it.</summary>
  StormCloud,
  /// <summary>Grasping brambles that root enemies.</summary>
  Thicket,
}

public enum ProjectileVisual : byte
{
  Arrow,
  HeavyArrow,
  Spear,
  Spit,
  Bolt,
  Fireball,
  Orb,
  Shard,
  /// <summary>A wide wall of flame (draw at the projectile radius, across the direction of travel).</summary>
  FlameWave,
  /// <summary>A fast bolt of lightning (chains between enemies).</summary>
  Lightning,
  /// <summary>A pale spirit wisp (support hero and her totem).</summary>
  Spirit,
  IceShard,
}

public enum RunPhase : byte
{
  Lobby,
  /// <summary>Fighting in a room (including boss rooms).</summary>
  Combat,
  /// <summary>Room done (or a non-combat room): doors are open and the party votes by standing in them.</summary>
  Cleared,
  Victory,
  Defeat,
}

public enum RoomKind : byte
{
  /// <summary>Start of the run: no enemies, the party picks the first room.</summary>
  Entrance,
  Combat,
  Shop,
  Boss,
}

public enum RewardType : byte
{
  None,
  Gold,
  Gem,
  Shard,
  Relic,
  Socket,
  Legendary,
}

public enum HeroLife : byte
{
  Alive,
  /// <summary>Dead with a life spent: comes back after the respawn timer.</summary>
  Respawning,
  /// <summary>Dead with no lives: stands up when the room is cleared.</summary>
  Downed,
}
