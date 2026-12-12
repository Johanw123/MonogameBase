using System.Numerics;

namespace LabGame.Sim;

/// <summary>Room layouts. Origin is the top-left corner; doors sit along the top wall, players start at the bottom.</summary>
public static class RoomLayouts
{
  public static RoomLayoutDef OpenCourt = null!;
  public static RoomLayoutDef PillaredHall = null!;
  public static RoomLayoutDef SplitChasm = null!;
  public static RoomLayoutDef SunkenRing = null!;
  public static RoomLayoutDef Sanctum = null!;
  public static RoomLayoutDef ThroneHall = null!;
  public static RoomLayoutDef Crossroads = null!;
  public static RoomLayoutDef TwinBridges = null!;
  public static RoomLayoutDef Colonnade = null!;
  public static RoomLayoutDef GrandCourt = null!;
  public static RoomLayoutDef MireHollow = null!;
  public static RoomLayoutDef GildedHall = null!;
  /// <summary>Big horde fields (camera about 3,200 units across): room for crowds of a thousand and more.</summary>
  public static RoomLayoutDef Ashfield = null!;
  public static RoomLayoutDef DrownedFen = null!;
  public static RoomLayoutDef GildedPlaza = null!;

  internal static void Register()
  {
    OpenCourt = Content.AddLayout(new RoomLayoutDef("open", "Open Court")
    {
      Width = 3000f,
      Height = 2000f,
      SpawnPoints = new[] { V(250, 250), V(2750, 250), V(250, 1000), V(2750, 1000), V(1500, 220), V(600, 1750), V(2400, 1750) },
      PlayerStarts = Starts(1500, 1720),
      Doors = Doors(3000, 170),
      FloorColor = 0x3B3A36FF,
    });

    PillaredHall = new RoomLayoutDef("pillars", "Pillared Hall")
    {
      Width = 3200f,
      Height = 2200f,
      SpawnPoints = new[] { V(250, 300), V(2950, 300), V(250, 1100), V(2950, 1100), V(1600, 250), V(1600, 1100) },
      PlayerStarts = Starts(1600, 1930),
      Doors = Doors(3200, 170),
      FloorColor = 0x34363FFF,
    };
    foreach (float x in new[] { 750f, 1300f, 1900f, 2450f })
    {
      PillaredHall.Obstacles.Add(Obstacle.Circle(V(x, 720), 85f));
      PillaredHall.Obstacles.Add(Obstacle.Circle(V(x, 1420), 85f));
    }
    Content.AddLayout(PillaredHall);

    // A wall splits the room; the only way across is a gap in the middle.
    SplitChasm = new RoomLayoutDef("chasm", "Split Chasm")
    {
      Width = 3600f,
      Height = 2200f,
      SpawnPoints = new[] { V(2700, 400), V(3300, 1100), V(2700, 1800), V(2300, 1100), V(600, 350), V(3300, 300) },
      PlayerStarts = Starts(900, 1930),
      Doors = new[] { V(450, 170), V(1250, 170), V(2350, 170), V(3150, 170) },
      FloorColor = 0x30343AFF,
    };
    SplitChasm.Obstacles.Add(Obstacle.Box(V(1700, 0), V(1900, 950)));
    SplitChasm.Obstacles.Add(Obstacle.Box(V(1700, 1280), V(1900, 2200)));
    SplitChasm.Obstacles.Add(Obstacle.Circle(V(900, 900), 70f));
    SplitChasm.Obstacles.Add(Obstacle.Circle(V(2700, 1250), 70f));
    Content.AddLayout(SplitChasm);

    SunkenRing = new RoomLayoutDef("ring", "Sunken Ring")
    {
      Width = 3200f,
      Height = 2200f,
      SpawnPoints = new[] { V(300, 300), V(2900, 300), V(300, 1900), V(2900, 1900), V(1600, 280) },
      PlayerStarts = Starts(1600, 1930),
      Doors = Doors(3200, 170),
      FloorColor = 0x2F3B3AFF,
    };
    SunkenRing.Obstacles.Add(Obstacle.Circle(V(1600, 1100), 280f, blocksProjectiles: false));
    SunkenRing.Obstacles.Add(Obstacle.Box(V(500, 1050), V(700, 1150)));
    SunkenRing.Obstacles.Add(Obstacle.Box(V(2500, 1050), V(2700, 1150)));
    Content.AddLayout(SunkenRing);

    Sanctum = Content.AddLayout(new RoomLayoutDef("sanctum", "Sanctum")
    {
      Width = 2400f,
      Height = 1600f,
      ForCombat = false,
      SpawnPoints = new[] { V(1200, 700) },
      PlayerStarts = Starts(1200, 1330),
      Doors = Doors(2400, 170),
      FloorColor = 0x3D3548FF,
    });

    ThroneHall = new RoomLayoutDef("throne", "Throne Hall")
    {
      Width = 3400f,
      Height = 2400f,
      ForCombat = false,
      SpawnPoints = new[] { V(1700, 800), V(400, 400), V(3000, 400), V(400, 2000), V(3000, 2000) },
      PlayerStarts = Starts(1700, 2130),
      Doors = Doors(3400, 170),
      FloorColor = 0x40302CFF,
    };
    ThroneHall.Obstacles.Add(Obstacle.Circle(V(700, 650), 90f));
    ThroneHall.Obstacles.Add(Obstacle.Circle(V(2700, 650), 90f));
    ThroneHall.Obstacles.Add(Obstacle.Circle(V(700, 1750), 90f));
    ThroneHall.Obstacles.Add(Obstacle.Circle(V(2700, 1750), 90f));
    Content.AddLayout(ThroneHall);

    // Four great blocks: lanes and chokepoints between them, a wide plaza in the middle.
    Crossroads = new RoomLayoutDef("crossroads", "Crossroads")
    {
      Width = 3400f,
      Height = 2400f,
      SpawnPoints = new[] { V(300, 300), V(3100, 300), V(300, 1200), V(3100, 1200), V(1700, 320), V(1700, 1200) },
      PlayerStarts = Starts(1700, 2130),
      Doors = Doors(3400, 170),
      FloorColor = 0x3A3530FF,
    };
    Crossroads.Obstacles.Add(Obstacle.Box(V(650, 600), V(1350, 1000)));
    Crossroads.Obstacles.Add(Obstacle.Box(V(2050, 600), V(2750, 1000)));
    Crossroads.Obstacles.Add(Obstacle.Box(V(650, 1400), V(1350, 1800)));
    Crossroads.Obstacles.Add(Obstacle.Box(V(2050, 1400), V(2750, 1800)));
    Content.AddLayout(Crossroads);

    // A moat you can shoot across but not walk across: two bridges are the only way over.
    TwinBridges = new RoomLayoutDef("bridges", "Twin Bridges")
    {
      Width = 3600f,
      Height = 2400f,
      SpawnPoints = new[] { V(400, 400), V(3200, 400), V(1800, 330), V(900, 800), V(2700, 800), V(1800, 1700) },
      PlayerStarts = Starts(1800, 2130),
      Doors = Doors(3600, 170),
      FloorColor = 0x2E3640FF,
    };
    TwinBridges.Obstacles.Add(Obstacle.Box(V(0, 1050), V(1050, 1300), blocksProjectiles: false));
    TwinBridges.Obstacles.Add(Obstacle.Box(V(1450, 1050), V(2150, 1300), blocksProjectiles: false));
    TwinBridges.Obstacles.Add(Obstacle.Box(V(2550, 1050), V(3600, 1300), blocksProjectiles: false));
    Content.AddLayout(TwinBridges);

    // A forest of pillars: cover from snipers and lobbers, cramped for big swings.
    Colonnade = new RoomLayoutDef("colonnade", "Colonnade")
    {
      Width = 3400f,
      Height = 2200f,
      SpawnPoints = new[] { V(300, 300), V(3100, 300), V(300, 1100), V(3100, 1100), V(1700, 300), V(1025, 875), V(2375, 875) },
      PlayerStarts = Starts(1700, 1930),
      Doors = Doors(3400, 170),
      FloorColor = 0x3C3A42FF,
    };
    foreach (float x in new[] { 800f, 1250f, 1700f, 2150f, 2600f })
      foreach (float y in new[] { 650f, 1100f, 1550f })
        Colonnade.Obstacles.Add(Obstacle.Circle(V(x, y), 65f));
    Content.AddLayout(Colonnade);

    // A huge open court: room to kite, nowhere to hide from mortars and snipers.
    GrandCourt = Content.AddLayout(new RoomLayoutDef("grand", "Grand Court")
    {
      Width = 4000f,
      Height = 2600f,
      SpawnPoints = new[] { V(300, 300), V(3700, 300), V(300, 1300), V(3700, 1300), V(2000, 300), V(1000, 2200), V(3000, 2200) },
      PlayerStarts = Starts(2000, 2330),
      Doors = Doors(4000, 170),
      FloorColor = 0x403A30FF,
    });

    MireHollow = new RoomLayoutDef("hollow", "Mire Hollow")
    {
      Width = 3400f,
      Height = 2400f,
      ForCombat = false,
      SpawnPoints = new[] { V(1700, 900), V(400, 400), V(3000, 400), V(400, 2000), V(3000, 2000) },
      PlayerStarts = Starts(1700, 2130),
      Doors = Doors(3400, 170),
      FloorColor = 0x2F3A2AFF,
    };
    MireHollow.Obstacles.Add(Obstacle.Circle(V(600, 1200), 110f));
    MireHollow.Obstacles.Add(Obstacle.Circle(V(2800, 1200), 110f));
    MireHollow.Obstacles.Add(Obstacle.Circle(V(1700, 450), 90f, blocksProjectiles: false));
    Content.AddLayout(MireHollow);

    GildedHall = new RoomLayoutDef("gilded", "Gilded Hall")
    {
      Width = 3600f,
      Height = 2400f,
      ForCombat = false,
      SpawnPoints = new[] { V(1800, 900), V(400, 400), V(3200, 400), V(400, 2000), V(3200, 2000) },
      PlayerStarts = Starts(1800, 2130),
      Doors = Doors(3600, 170),
      FloorColor = 0x463C28FF,
    };
    foreach (var p in new[] { V(450, 450), V(3150, 450), V(450, 1950), V(3150, 1950) })
      GildedHall.Obstacles.Add(Obstacle.Circle(p, 80f));
    Content.AddLayout(GildedHall);

    // ---- Horde fields: wide open ground with a few things to run around ----

    // Ash plains with scattered rock clusters: crowds split around them and rejoin.
    Ashfield = new RoomLayoutDef("ashfield", "Ashfield")
    {
      Width = 4400f,
      Height = 3000f,
      SpawnPoints = new[] { V(400, 400), V(4000, 400), V(400, 1600), V(4000, 1600), V(2200, 350), V(1100, 2600), V(3300, 2600) },
      PlayerStarts = Starts(2200, 2730),
      Doors = Doors(4400, 170),
      FloorColor = 0x3B3632FF,
    };
    foreach (var (p, r) in new[] { (V(1150, 1000), 150f), (V(1350, 1150), 90f), (V(3250, 1000), 150f), (V(3050, 1150), 90f), (V(2200, 1500), 120f), (V(900, 2100), 110f), (V(3500, 2100), 110f) })
      Ashfield.Obstacles.Add(Obstacle.Circle(p, r));
    Content.AddLayout(Ashfield);

    // Three long pools you can shoot across but not wade through: the crowd comes round the ends
    // and through the two fords.
    DrownedFen = new RoomLayoutDef("fen", "Drowned Fen")
    {
      Width = 4800f,
      Height = 3200f,
      SpawnPoints = new[] { V(400, 400), V(4400, 400), V(400, 1700), V(4400, 1700), V(2400, 350), V(1200, 2800), V(3600, 2800) },
      PlayerStarts = Starts(2400, 2930),
      Doors = Doors(4800, 170),
      FloorColor = 0x2D3A2CFF,
    };
    DrownedFen.Obstacles.Add(Obstacle.Box(V(700, 1150), V(1900, 1450), blocksProjectiles: false));
    DrownedFen.Obstacles.Add(Obstacle.Box(V(2150, 1150), V(2650, 1450), blocksProjectiles: false));
    DrownedFen.Obstacles.Add(Obstacle.Box(V(2900, 1150), V(4100, 1450), blocksProjectiles: false));
    Content.AddLayout(DrownedFen);

    // A vast gilded square: two rows of statues and an open middle.
    GildedPlaza = new RoomLayoutDef("plaza", "Gilded Plaza")
    {
      Width = 5200f,
      Height = 3400f,
      SpawnPoints = new[] { V(400, 400), V(4800, 400), V(400, 1800), V(4800, 1800), V(2600, 350), V(1300, 3000), V(3900, 3000) },
      PlayerStarts = Starts(2600, 3130),
      Doors = Doors(5200, 170),
      FloorColor = 0x40392CFF,
    };
    foreach (float x in new[] { 1100f, 1950f, 3250f, 4100f })
      foreach (float y in new[] { 1000f, 2300f })
        GildedPlaza.Obstacles.Add(Obstacle.Circle(V(x, y), 95f));
    Content.AddLayout(GildedPlaza);
  }

  private static Vector2 V(float x, float y) => new(x, y);

  private static Vector2[] Starts(float x, float y) =>
    new[] { V(x - 90, y), V(x + 90, y), V(x - 220, y - 60), V(x + 220, y - 60) };

  private static Vector2[] Doors(float width, float y) =>
    new[] { V(width * 0.2f, y), V(width * 0.4f, y), V(width * 0.6f, y), V(width * 0.8f, y) };
}
