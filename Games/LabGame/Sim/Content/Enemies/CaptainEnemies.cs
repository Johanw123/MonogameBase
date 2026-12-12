namespace LabGame.Sim;

/// <summary>Captains: much tougher enemies with telegraphed signature abilities.</summary>
public static class CaptainEnemies
{
  public static EnemyDef IronhornCharger = null!;
  public static EnemyDef Emberseer = null!;
  public static EnemyDef BroodMatron = null!;
  // Act 2.
  public static EnemyDef Mirefather = null!;
  public static EnemyDef Sporemother = null!;
  // Act 3.
  public static EnemyDef BastionWarden = null!;
  public static EnemyDef VeilDuelist = null!;

  internal static void Register()
  {
    var goreRush = Content.AddAbility(EnemyAbilities.Rush("ironhorn.rush", "Gore Rush", 55f, 1300f, 260f));
    IronhornCharger = new EnemyDef("ironhorn", "Ironhorn Charger")
    {
      Description = "Captain. Marks a line and charges down it; slams the ground when cornered.",
      Rank = UnitRank.Captain,
      MaxHp = 1500f,
      MoveSpeed = 200f,
      Radius = 62f,
      Mass = 6f,
      CcResist = 0.5f,
      Color = 0xD9534FFF,
      Shape = ShapeHint.Square,
      Brain = new StandardBrain { Style = MoveStyle.Chase },
    };
    var charge = IronhornCharger.Use(EnemyAbilities.Charge("ironhorn.charge", "Gore Charge", 760f, 150f, 0.9f, goreRush), 7f, 750f);
    charge.MinRange = 200f;
    charge.InitialDelayMin = 1.5f;
    charge.InitialDelayMax = 3f;
    IronhornCharger.Use(EnemyAbilities.Nova("ironhorn.slam", "Ground Slam", 60f, 320f, 1.0f, DamageType.Physical, slow: 0.4f), 5f, 200f, EnemyAim.Self);
    IronhornCharger.Use(EnemyAbilities.Swipe("ironhorn.gore", "Gore", 20f, 90f, 55f, 0.5f), 1.6f, 60f);
    Content.AddEnemy(IronhornCharger);

    Emberseer = new EnemyDef("emberseer", "Emberseer")
    {
      Description = "Captain. Calls down fire under every hero and hurls flame bolts.",
      Rank = UnitRank.Captain,
      MaxHp = 1100f,
      MoveSpeed = 210f,
      Radius = 48f,
      Mass = 4f,
      CcResist = 0.5f,
      Color = 0xFF9F1CFF,
      Shape = ShapeHint.Star,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 450f, KeepMax = 750f },
    };
    var circles = Emberseer.Use(EnemyAbilities.FireCircles("emberseer.circles", "Searing Sigils", 55f, 170f, 1.3f, 2, 3f, 20f), 6.5f, 1300f);
    circles.RequiresLineOfSight = false;
    circles.InitialDelayMin = 1f;
    Emberseer.Use(EnemyAbilities.Shot("emberseer.bolt", "Flame Bolt", 18f, 700f, 1000f, 18f, ProjectileVisual.Fireball, 0.45f, type: DamageType.Fire), 1.8f, 900f);
    Content.AddEnemy(Emberseer);

    BroodMatron = new EnemyDef("broodmatron", "Brood Matron")
    {
      Description = "Captain. Keeps calling skitterlings and pulses acid when approached.",
      Rank = UnitRank.Captain,
      MaxHp = 1300f,
      MoveSpeed = 160f,
      Radius = 58f,
      Mass = 5f,
      CcResist = 0.5f,
      Color = 0xA4508BFF,
      Shape = ShapeHint.Hexagon,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 300f, KeepMax = 600f },
    };
    var call = BroodMatron.Use(EnemyAbilities.SummonPack("broodmatron.call", "Brood Call", () => TrashEnemies.Skitterling, 4, 10, 0.8f), 9f, 1600f, EnemyAim.Self);
    call.RequiresLineOfSight = false;
    call.InitialDelayMin = 1f;
    BroodMatron.Use(EnemyAbilities.Nova("broodmatron.nova", "Acid Pulse", 45f, 300f, 1.0f, DamageType.Arcane, slow: 0.3f), 6f, 220f, EnemyAim.Self);
    BroodMatron.Use(EnemyAbilities.Shot("broodmatron.spit", "Acid Spit", 15f, 620f, 900f, 18f, ProjectileVisual.Spit, 0.5f, 2, 18f, DamageType.Arcane), 2.2f, 800f);
    Content.AddEnemy(BroodMatron);

    RegisterMire();
    RegisterBastion();
  }

  private static void RegisterMire()
  {
    Mirefather = new EnemyDef("mirefather", "Mirefather")
    {
      Description = "Captain. A bog giant: its Undertow ring drags in everything outside arm's reach (stand close), its Mire Slam crushes everything near it (step out). Read which one is coming.",
      Rank = UnitRank.Captain,
      MaxHp = 1350f,
      MoveSpeed = 150f,
      Radius = 72f,
      Mass = 7f,
      CcResist = 0.5f,
      Color = 0x4F7942FF,
      Shape = ShapeHint.Blob,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 20f },
    };
    var undertow = Mirefather.Use(EnemyAbilities.RingNova("mirefather.undertow", "Undertow", 45f, 230f, 760f, 1.5f, 260f), 8f, 650f, EnemyAim.Self);
    undertow.MinRange = 140f;
    undertow.InitialDelayMin = 2f;
    undertow.InitialDelayMax = 4f;
    var slam = Mirefather.Use(EnemyAbilities.Nova("mirefather.slam", "Mire Slam", 55f, 320f, 1.2f, DamageType.Physical, knockback: 260f), 7f, 200f, EnemyAim.Self);
    slam.InitialDelayMin = 1f;
    Mirefather.Use(EnemyAbilities.Swipe("mirefather.fist", "Mud Fist", 24f, 70f, 55f, 0.6f), 1.7f, 60f);
    Content.AddEnemy(Mirefather);

    Sporemother = new EnemyDef("sporemother", "Sporemother")
    {
      Description = "Captain. Seeds rings of spore mines around a hero (walk around them, never through) and lobs choking clouds that linger. Fight her away from her minefield.",
      Rank = UnitRank.Captain,
      MaxHp = 1200f,
      MoveSpeed = 170f,
      Radius = 56f,
      Mass = 4f,
      CcResist = 0.5f,
      Color = 0xB565A7FF,
      Shape = ShapeHint.Star,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 450f, KeepMax = 800f },
    };
    var mines = Sporemother.Use(EnemyAbilities.MineField("sporemother.mines", "Spore Mines", 40f, 75f, 6, 380f, 1.0f, 14f), 7.5f, 1200f);
    mines.RequiresLineOfSight = false;
    mines.InitialDelayMin = 1f;
    var bloom = Sporemother.Use(EnemyAbilities.PoisonCircles("sporemother.bloom", "Choking Bloom", 35f, 165f, 1.35f, 1, 4.5f, 18f), 6.5f, 1400f);
    bloom.RequiresLineOfSight = false;
    bloom.InitialDelayMin = 3f;
    bloom.InitialDelayMax = 5f;
    Sporemother.Use(EnemyAbilities.Shot("sporemother.spit", "Spore Spit", 14f, 620f, 900f, 18f, ProjectileVisual.Spit, 0.5f, 3, 24f, DamageType.Arcane), 2.4f, 800f);
    Content.AddEnemy(Sporemother);
  }

  private static void RegisterBastion()
  {
    var shieldRush = Content.AddAbility(EnemyAbilities.Rush("warden.rush", "Shield Rush", 55f, 1250f, 280f));
    BastionWarden = new EnemyDef("warden", "Bastion Warden")
    {
      Description = "Captain. A shield-wall knight: blocks projectiles from the front, charges down a marked lane and brings its hammer down in a line of slams. Sidestep, then hit its back; a battered shield buckles for a moment.",
      Rank = UnitRank.Captain,
      MaxHp = 1000f,
      MoveSpeed = 160f,
      Radius = 64f,
      Mass = 6f,
      CcResist = 0.5f,
      Color = 0xD4AF37FF,
      Shape = ShapeHint.Shield,
      GuardHalfAngleDeg = 65f,
      GuardReduction = 0.7f,
      GuardBreakHits = 12,
      GuardBreakStun = 2.2f,
      Brain = new GuardBrain { TurnRate = 1.0f, AttackArcDeg = 50f },
    };
    var rush = BastionWarden.Use(EnemyAbilities.Charge("warden.charge", "Shield Charge", 900f, 150f, 1.0f, shieldRush), 8f, 850f);
    rush.MinRange = 250f;
    rush.InitialDelayMin = 2f;
    rush.InitialDelayMax = 4f;
    var hammer = BastionWarden.Use(EnemyAbilities.SteppingSlams("warden.hammerfall", "Hammerfall", 45f, 160f, 4, 210f, 0.9f, 0.35f), 6.5f, 700f);
    hammer.InitialDelayMin = 1f;
    BastionWarden.Use(EnemyAbilities.Swipe("warden.pommel", "Pommel", 22f, 70f, 50f, 0.55f), 1.6f, 60f);
    Content.AddEnemy(BastionWarden);

    VeilDuelist = new EnemyDef("duelist", "Veil Duelist")
    {
      Description = "Captain. Marks a hero with a circle that follows them, stops, then detonates: keep moving and step out once it stops. Blinks in to cut an X through you: step out diagonally. A stun removes its pending mark.",
      Rank = UnitRank.Captain,
      MaxHp = 1100f,
      MoveSpeed = 250f,
      Radius = 44f,
      Mass = 3f,
      CcResist = 0.4f,
      Color = 0x9B59B6FF,
      Shape = ShapeHint.Crescent,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.3f },
    };
    var mark = VeilDuelist.Use(EnemyAbilities.DeathMark("duelist.mark", "Death Mark", 75f, 190f, 2.0f, 1.0f), 9f, 1600f, EnemyAim.RandomHostile);
    mark.RequiresLineOfSight = false;
    mark.InitialDelayMin = 2f;
    mark.InitialDelayMax = 4f;
    var cross = VeilDuelist.Use(EnemyAbilities.CrossSlash("duelist.cross", "Phantom Cross", 45f, 900f, 90f, 0.85f, 0.4f), 6f, 900f);
    cross.RequiresLineOfSight = false;
    cross.InitialDelayMin = 1f;
    VeilDuelist.Use(EnemyAbilities.Swipe("duelist.riposte", "Riposte", 20f, 55f, 55f, 0.4f), 1.3f, 45f);
    Content.AddEnemy(VeilDuelist);
  }
}
