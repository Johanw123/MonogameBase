namespace LabGame.Sim;

/// <summary>
/// Act 2, the Mire Hollows: things that split, tunnel, lob and bind. Base numbers are act 1
/// numbers; the run scales hp and damage by act.
/// </summary>
public static class MireEnemies
{
  public static EnemyDef BloatOoze = null!;
  public static EnemyDef OozeDroplet = null!;
  public static EnemyDef Tunneler = null!;
  public static EnemyDef SporeMortar = null!;
  public static EnemyDef Lashvine = null!;
  public static EnemyDef Pouncer = null!;

  internal static void Register()
  {
    OozeDroplet = new EnemyDef("droplet", "Ooze Droplet")
    {
      Description = "A quick blob shed by a Bloat Ooze.",
      MaxHp = 50f,
      MoveSpeed = 290f,
      Radius = 20f,
      Color = 0xA8E063FF,
      Shape = ShapeHint.Blob,
      SpawnSeconds = 0.35f,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.5f },
    };
    OozeDroplet.Use(EnemyAbilities.Swipe("droplet.splash", "Splash", 8f, 40f, 50f, 0.35f), 1.0f, 30f).InitialDelayMin = 0.2f;
    Content.AddEnemy(OozeDroplet);

    BloatOoze = new EnemyDef("ooze", "Bloat Ooze")
    {
      Description = "Slow and swollen; bursts into three droplets when it dies. Kill it where area damage can finish the pieces.",
      MaxHp = 230f,
      MoveSpeed = 165f,
      Radius = 44f,
      Mass = 2f,
      Color = 0x6FBF3FFF,
      Shape = ShapeHint.Blob,
      Brain = new StandardBrain { Style = MoveStyle.Chase },
      OnDeath = EnemyAbilities.SplitInto(static () => OozeDroplet, 3),
    };
    BloatOoze.Use(EnemyAbilities.Swipe("ooze.engulf", "Engulf", 18f, 55f, 55f, 0.55f), 1.6f, 45f);
    Content.AddEnemy(BloatOoze);

    Tunneler = new EnemyDef("tunneler", "Tunneler")
    {
      Description = "Dives underground and erupts under a hero after a marked warning; bites when it surfaces.",
      MaxHp = 170f,
      MoveSpeed = 215f,
      Radius = 30f,
      Color = 0x9C7A54FF,
      Shape = ShapeHint.Triangle,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.3f },
    };
    var undermine = Tunneler.Use(EnemyAbilities.Burrow("tunneler.burrow", "Undermine", 34f, 125f, 1.25f, 140f), 6f, 1100f);
    undermine.MinRange = 240f;
    undermine.InitialDelayMin = 1f;
    undermine.InitialDelayMax = 3f;
    undermine.RequiresLineOfSight = false;
    Tunneler.Use(EnemyAbilities.Swipe("tunneler.bite", "Bite", 14f, 45f, 55f, 0.45f), 1.3f, 40f);
    Content.AddEnemy(Tunneler);

    SporeMortar = new EnemyDef("mortar", "Spore Mortar")
    {
      Description = "A squat fungus that lobs volleys of spore shells at marked spots from far away.",
      MaxHp = 150f,
      MoveSpeed = 120f,
      Radius = 34f,
      Mass = 3f,
      Color = 0xC48A5AFF,
      Shape = ShapeHint.Hexagon,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 600f, KeepMax = 1050f },
    };
    var volley = SporeMortar.Use(EnemyAbilities.Mortar("mortar.volley", "Spore Volley", 26f, 115f, 1.5f, 3, 260f), 4.4f, 1350f);
    volley.RequiresLineOfSight = false;
    volley.InitialDelayMin = 1f;
    volley.InitialDelayMax = 3f;
    Content.AddEnemy(SporeMortar);

    var thornTether = Content.AddAbility(EnemyAbilities.Tether("lashvine.tether", "Thorn Tether", 36f, 34f, 0.9f));
    Lashvine = new EnemyDef("lashvine", "Lashvine")
    {
      Description = "Grows in pairs joined by a thorned beam that hurts heroes touching it; they try to trap you between them. Kill one to cut it.",
      MaxHp = 170f,
      MoveSpeed = 215f,
      Radius = 28f,
      Color = 0x5E9C6BFF,
      Shape = ShapeHint.Star,
      Brain = new TetherBrain { Tether = thornTether, Spread = 320f },
    };
    Lashvine.Use(EnemyAbilities.Swipe("lashvine.lash", "Lash", 12f, 60f, 50f, 0.4f), 1.4f, 50f);
    Content.AddEnemy(Lashvine);

    Pouncer = new EnemyDef("pouncer", "Pouncer")
    {
      Description = "Hunts in packs; marks a spot and leaps onto it.",
      MaxHp = 80f,
      MoveSpeed = 285f,
      Radius = 24f,
      Color = 0xD9A441FF,
      Shape = ShapeHint.Crescent,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.55f },
    };
    var pounce = Pouncer.Use(EnemyAbilities.Leap("pouncer.leap", "Pounce", 22f, 90f, 0.65f, 520f), 3.6f, 480f);
    pounce.MinRange = 160f;
    pounce.InitialDelayMin = 0.6f;
    Pouncer.Use(EnemyAbilities.Swipe("pouncer.nip", "Nip", 8f, 40f, 50f, 0.35f), 1.0f, 30f);
    Content.AddEnemy(Pouncer);
  }
}
