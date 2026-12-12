namespace LabGame.Sim;

/// <summary>
/// Act 3, the Gilded Bastion: a drilled legion of animated armour. Shields that must be
/// flanked, marksmen with long aimed lines, banners that harden everything near them and
/// blades that step out of nowhere. Base numbers are act 1 numbers; the run scales them.
/// </summary>
public static class BastionEnemies
{
  public static EnemyDef Bulwark = null!;
  public static EnemyDef Longshot = null!;
  public static EnemyDef StandardBearer = null!;
  public static EnemyDef Veilblade = null!;

  internal static void Register()
  {
    Bulwark = new EnemyDef("bulwark", "Bulwark")
    {
      Description = "Carries a tower shield that stops projectiles and blunts blows from the front. Turns slowly: hit it from the side or behind, or drop area damage on it. Enough hits on the shield in a row make it buckle for a moment.",
      MaxHp = 300f,
      MoveSpeed = 150f,
      Radius = 46f,
      Mass = 3f,
      CcResist = 0.3f,
      Color = 0xC9A227FF,
      Shape = ShapeHint.Shield,
      GuardHalfAngleDeg = 70f,
      GuardReduction = 0.7f,
      GuardBreakHits = 6,
      GuardBreakStun = 2f,
      Brain = new GuardBrain { TurnRate = 1.25f },
    };
    Bulwark.Use(EnemyAbilities.Cleave("bulwark.bash", "Shield Bash", 40f, 220f, 55f, 0.85f, 220f), 3.2f, 150f).InitialDelayMin = 0.8f;
    Content.AddEnemy(Bulwark);

    Longshot = new EnemyDef("longshot", "Longshot")
    {
      Description = "Aims a long line at a hero, tracks them, then locks it and fires. Step off the line once it stops moving; walls and pillars block the shot.",
      MaxHp = 140f,
      MoveSpeed = 200f,
      Radius = 28f,
      Color = 0xE8D8A0FF,
      Shape = ShapeHint.Triangle,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 800f, KeepMax = 1300f },
    };
    var shot = Longshot.Use(EnemyAbilities.AimedShot("longshot.shot", "Gilded Shot", 50f, 2000f, 64f, 1.0f, 0.55f, 1.4f), 5.5f, 1500f);
    shot.InitialDelayMin = 1.2f;
    shot.InitialDelayMax = 3.5f;
    Content.AddEnemy(Longshot);

    StandardBearer = new EnemyDef("standard", "Standard-Bearer")
    {
      Description = "Raises a war banner: nearby enemies take 20% less damage and move faster until the bearer falls.",
      MaxHp = 240f,
      MoveSpeed = 190f,
      Radius = 34f,
      Color = 0xF2C14EFF,
      Shape = ShapeHint.Cross,
      Brain = new StandardBrain { Style = MoveStyle.Support, KeepMin = 300f, KeepMax = 700f },
    };
    var banner = StandardBearer.Use(EnemyAbilities.RaiseBanner("standard.banner", "War Banner", 420f, 0.2f, 0.15f), 2f, 5000f, EnemyAim.Self);
    banner.RequiresLineOfSight = false;
    banner.Once = true;
    banner.InitialDelayMin = 0.2f;
    banner.InitialDelayMax = 0.6f;
    StandardBearer.Use(EnemyAbilities.Swipe("standard.jab", "Pole Jab", 10f, 70f, 40f, 0.5f), 1.6f, 60f);
    Content.AddEnemy(StandardBearer);

    Veilblade = new EnemyDef("veilblade", "Veilblade")
    {
      Description = "Shimmers, blinks behind a hero and strikes the area around it a moment later: step away when it appears.",
      MaxHp = 150f,
      MoveSpeed = 260f,
      Radius = 26f,
      Color = 0x7A5CFFFF,
      Shape = ShapeHint.Crescent,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.4f },
    };
    var step = Veilblade.Use(EnemyAbilities.BlinkStrike("veilblade.step", "Veil Step", 40f, 150f, 0.8f, 0.45f), 5.5f, 900f);
    step.MinRange = 200f;
    step.InitialDelayMin = 1f;
    step.InitialDelayMax = 3f;
    step.RequiresLineOfSight = false;
    Veilblade.Use(EnemyAbilities.Swipe("veilblade.cut", "Cut", 14f, 45f, 55f, 0.4f), 1.2f, 40f);
    Content.AddEnemy(Veilblade);
  }
}
