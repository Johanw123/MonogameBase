using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Units that exist for one encounter hook (<see cref="HookEncounters"/>).</summary>
public static class HookEnemies
{
  /// <summary>Treasure room: runs from heroes, drops gold when caught.</summary>
  public static EnemyDef Hoarder = null!;
  /// <summary>Protect-the-relic room: a friendly object the enemies go for.</summary>
  public static EnemyDef Wardstone = null!;
  /// <summary>Pursuer room: hunts the party and reforms when killed.</summary>
  public static EnemyDef Revenant = null!;
  /// <summary>Bomb-carrier room: marches to the gate and blows it open.</summary>
  public static EnemyDef PowderCarrier = null!;

  internal static void Register()
  {
    Hoarder = new EnemyDef("hoarder", "Gilded Hoarder")
    {
      Description = "Carries a sack of gold and runs. Catch it before it escapes.",
      MaxHp = 240f,
      MoveSpeed = 285f,
      Radius = 34f,
      Mass = 2f,
      Color = 0xFFD54AFF,
      Shape = ShapeHint.Diamond,
      SpawnSeconds = 0.6f,
      Brain = new FleeBrain { Panic = 650f },
    };
    Content.AddEnemy(Hoarder);

    Wardstone = new EnemyDef("wardstone", "Wardstone")
    {
      Description = "An old ward the enemy wants broken. Keep them off it.",
      MaxHp = 1500f,
      MoveSpeed = 0f,
      Radius = 60f,
      Mass = 1000f,
      CcResist = 1f,
      Color = 0x7FE3FFFF,
      Shape = ShapeHint.Cross,
      SpawnSeconds = 0f,
      CountsForClear = false,
      Brain = new StandardBrain { Style = MoveStyle.Stationary },
    };
    Content.AddEnemy(Wardstone);

    Revenant = new EnemyDef("revenant", "Revenant")
    {
      Description = "Hunts the party and gets faster the longer the fight lasts. Killing it only buys time: it reforms.",
      Rank = UnitRank.Captain,
      MaxHp = 900f,
      MoveSpeed = 205f,
      Radius = 50f,
      Mass = 8f,
      CcResist = 0.5f,
      Color = 0xB8C4D6FF,
      Shape = ShapeHint.Hexagon,
      SpawnSeconds = 1.2f,
      CountsForClear = false,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 40f },
    };
    var grasp = Revenant.Use(EnemyAbilities.Nova("revenant.grasp", "Grave Grasp", 40f, 260f, 1.0f, DamageType.Cold, slow: 0.4f), 6f, 220f, EnemyAim.Self);
    grasp.InitialDelayMin = 1f;
    Revenant.Use(EnemyAbilities.Cleave("revenant.reap", "Reap", 50f, 330f, 45f, 0.9f, 180f), 4f, 300f);
    Content.AddEnemy(Revenant);

    PowderCarrier = new EnemyDef("carrier", "Powder Carrier")
    {
      Description = "Hauls a powder keg to the gate and blows it open. Bursts when killed: don't stand next to it.",
      MaxHp = 380f,
      // Slower than before hordes: heroes wading through a crowd lose up to 40% of their speed.
      MoveSpeed = 100f,
      Radius = 42f,
      Mass = 10f,
      CcResist = 0.3f,
      Color = 0xE07B39FF,
      Shape = ShapeHint.Square,
      SpawnSeconds = 0.8f,
      Brain = new MarchBrain(),
      OnDeath = CarrierBurst,
    };
    Content.AddEnemy(PowderCarrier);
  }

  public const float CarrierBurstRadius = 190f, CarrierBurstDelay = 0.9f, CarrierBurstDamage = 35f;

  private static void CarrierBurst(World w, Unit u)
  {
    var room = w.Director.Context;
    var z = room.MakeHazard(ZoneShape.Circle, u.Position, Vector2.UnitX, CarrierBurstRadius, CarrierBurstDelay, CarrierBurstDamage);
    room.SpawnZone(in z);
  }
}
