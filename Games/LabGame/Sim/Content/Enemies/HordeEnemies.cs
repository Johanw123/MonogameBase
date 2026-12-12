namespace LabGame.Sim;

/// <summary>
/// Horde (rank Fodder) enemies: no brain, no abilities, they walk at the nearest hero or summon
/// and hurt it by touch. Act 1 numbers; the run scales hp and damage. Templates for horde rosters:
/// a new kind needs Rank = Fodder, a radius of 14-32, mass below 2 and a contact damage and cooldown.
/// </summary>
public static class HordeEnemies
{
  /// <summary>The standard horde body.</summary>
  public static EnemyDef Shambler = null!;
  /// <summary>Fast and frail: arrives first and swarms around the edges of the crowd.</summary>
  public static EnemyDef Scurrier = null!;
  /// <summary>Slow and heavy: soaks hits and plugs gaps in the ring.</summary>
  public static EnemyDef Lumberer = null!;

  internal static void Register()
  {
    Shambler = Content.AddEnemy(new EnemyDef("fodder.shambler", "Shambler")
    {
      Description = "Shuffles at the nearest hero by the hundred. Weak alone, deadly once it surrounds you.",
      Rank = UnitRank.Fodder,
      MaxHp = 30f,
      MoveSpeed = 150f,
      Radius = 18f,
      Mass = 0.6f,
      ContactDamage = 6f,
      ContactCooldown = 1f,
      Color = 0x8C8070FF,
      Shape = ShapeHint.Circle,
      SpawnSeconds = 0.3f,
    });

    Scurrier = Content.AddEnemy(new EnemyDef("fodder.scurrier", "Scurrier")
    {
      Description = "Small and quick; nips at heels and dies to anything.",
      Rank = UnitRank.Fodder,
      MaxHp = 12f,
      MoveSpeed = 245f,
      Radius = 14f,
      Mass = 0.4f,
      ContactDamage = 4f,
      ContactCooldown = 0.8f,
      Color = 0xC9A54CFF,
      Shape = ShapeHint.Triangle,
      SpawnSeconds = 0.3f,
    });

    Lumberer = Content.AddEnemy(new EnemyDef("fodder.lumberer", "Lumberer")
    {
      Description = "A slow, heavy body in the crowd that takes a beating and hits hard.",
      Rank = UnitRank.Fodder,
      MaxHp = 120f,
      MoveSpeed = 105f,
      Radius = 27f,
      Mass = 1.5f,
      ContactDamage = 12f,
      ContactCooldown = 1.4f,
      Color = 0x6F5C8EFF,
      Shape = ShapeHint.Pentagon,
      SpawnSeconds = 0.4f,
    });
  }
}
