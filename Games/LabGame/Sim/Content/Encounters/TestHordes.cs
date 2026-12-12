using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Horde encounters for tests, benchmarks and tuning. Kept out of the door pools
/// (<see cref="EncounterDef.InDoorPools"/> false): start one with <see cref="DirectStart"/>, e.g.
/// <c>new LocalSession(seed, new DirectStart { EncounterKey = "test.horde1500" })</c>.
/// Totals are fixed (no party scaling) so the numbers mean the same for 1-4 players.
/// </summary>
public static class TestHordes
{
  /// <summary>A large room with a few pillars and a wall stub, for crowds of thousands.</summary>
  public static RoomLayoutDef Arena = null!;
  public static EncounterDef Horde300 = null!;
  public static EncounterDef Horde1500 = null!;
  public static EncounterDef Horde5000 = null!;

  internal static void Register()
  {
    Arena = new RoomLayoutDef("horde.arena", "Horde Arena")
    {
      Width = 4800f,
      Height = 3200f,
      SpawnPoints = new[] { V(300, 300), V(4500, 300), V(300, 2900), V(4500, 2900), V(2400, 300) },
      PlayerStarts = new[] { V(2310, 1700), V(2490, 1700), V(2180, 1640), V(2620, 1640) },
      Doors = new[] { V(960, 170), V(1920, 170), V(2880, 170), V(3840, 170) },
      ForCombat = false,
      FloorColor = 0x37352FFF,
    };
    foreach (var p in new[] { V(1300, 1000), V(3500, 1000), V(1300, 2250), V(3500, 2250) })
      Arena.Obstacles.Add(Obstacle.Circle(p, 110f));
    Arena.Obstacles.Add(Obstacle.Box(V(2150, 650), V(2650, 760)));
    Content.AddLayout(Arena);

    Horde300 = Content.AddEncounter(new EncounterDef("test.horde300", "Test Horde (300)")
    {
      Description = "Test: 300 horde enemies and a captain.",
      InDoorPools = false,
      Layouts = new[] { RoomLayouts.PillaredHall },
      Horde = new HordeDef
      {
        Total = 300,
        StartRate = 6f,
        PeakRate = 15f,
        RampSeconds = 25f,
        MaxAlive = 220,
        ClusterSize = 6,
        TotalPerExtraPlayer = 0f,
        RatePerExtraPlayer = 0f,
        AlivePerExtraPlayer = 0f,
      }
        .Add(HordeEnemies.Shambler, 3f)
        .Add(HordeEnemies.Scurrier, 2f)
        .Add(HordeEnemies.Lumberer, 0.5f, from: 0.3f)
        .Special(CaptainEnemies.IronhornCharger, 0.6f),
    });

    Horde1500 = Content.AddEncounter(new EncounterDef("test.horde1500", "Test Horde (1,500)")
    {
      Description = "Test: 1,500 horde enemies and two captains.",
      InDoorPools = false,
      Layouts = new[] { RoomLayouts.GrandCourt },
      Horde = new HordeDef
      {
        Total = 1500,
        StartRate = 15f,
        PeakRate = 60f,
        RampSeconds = 30f,
        MaxAlive = 900,
        ClusterSize = 10,
        TotalPerExtraPlayer = 0f,
        RatePerExtraPlayer = 0f,
        AlivePerExtraPlayer = 0f,
      }
        .Add(HordeEnemies.Shambler, 4f)
        .Add(HordeEnemies.Scurrier, 2f)
        .Add(HordeEnemies.Lumberer, 1f, from: 0.25f)
        .Special(CaptainEnemies.Emberseer, 0.35f)
        .Special(CaptainEnemies.BroodMatron, 0.75f),
    });

    // Pours in far faster than four heroes can kill: the crowd peaks at the alive cap.
    Horde5000 = Content.AddEncounter(new EncounterDef("test.horde5000", "Test Horde (5,000)")
    {
      Description = "Test: 5,000 horde enemies, up to 4,000 at once.",
      InDoorPools = false,
      Layouts = new[] { Arena },
      Horde = new HordeDef
      {
        Total = 5000,
        Delay = 0.5f,
        StartRate = 60f,
        PeakRate = 240f,
        RampSeconds = 15f,
        MaxAlive = 4000,
        ClusterSize = 12,
        TotalPerExtraPlayer = 0f,
        RatePerExtraPlayer = 0f,
        AlivePerExtraPlayer = 0f,
      }
        .Add(HordeEnemies.Shambler, 5f)
        .Add(HordeEnemies.Scurrier, 3f)
        .Add(HordeEnemies.Lumberer, 1f)
        .Special(CaptainEnemies.IronhornCharger, 0.5f)
        .Special(CaptainEnemies.Emberseer, 0.9f),
    });
  }

  private static Vector2 V(float x, float y) => new(x, y);
}
