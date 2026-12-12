using System;

namespace LabGame.Sim;

/// <summary>Weak enemies that come in numbers. Act 1 numbers; the run scales hp and damage.</summary>
public static class TrashEnemies
{
  public static EnemyDef Gnawer = null!;
  public static EnemyDef Skitterling = null!;
  public static EnemyDef BileLobber = null!;
  public static EnemyDef CinderTick = null!;
  public static EnemyDef StonehideBrute = null!;
  public static EnemyDef MenderWisp = null!;
  public static EnemyDef ShardSentinel = null!;

  internal static void Register()
  {
    Gnawer = new EnemyDef("gnawer", "Gnawer")
    {
      Description = "Chases the nearest hero and bites.",
      MaxHp = 130f,
      MoveSpeed = 235f,
      Radius = 32f,
      Color = 0xA0704AFF,
      Shape = ShapeHint.Circle,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.3f },
    };
    Gnawer.Use(EnemyAbilities.Swipe("gnawer.bite", "Bite", 14f, 60f, 55f, 0.45f), 1.3f, 40f).InitialDelayMin = 0.2f;
    Content.AddEnemy(Gnawer);

    Skitterling = new EnemyDef("skitterling", "Skitterling")
    {
      Description = "Fast and fragile; arrives in swarms.",
      MaxHp = 45f,
      MoveSpeed = 370f,
      Radius = 22f,
      Color = 0xC9B458FF,
      Shape = ShapeHint.Triangle,
      Brain = new StandardBrain { Style = MoveStyle.Chase, Flank = 0.6f },
    };
    Skitterling.Use(EnemyAbilities.Swipe("skitterling.nip", "Nip", 7f, 45f, 50f, 0.3f), 0.9f, 30f).InitialDelayMin = 0.1f;
    Content.AddEnemy(Skitterling);

    BileLobber = new EnemyDef("lobber", "Bile Lobber")
    {
      Description = "Keeps its distance and spits bile.",
      MaxHp = 95f,
      MoveSpeed = 210f,
      Radius = 30f,
      Color = 0x7FBF3FFF,
      Shape = ShapeHint.Diamond,
      Brain = new StandardBrain { Style = MoveStyle.Kite, KeepMin = 380f, KeepMax = 650f },
    };
    BileLobber.Use(EnemyAbilities.Shot("lobber.spit", "Bile Spit", 16f, 600f, 950f, 16f, ProjectileVisual.Spit, 0.55f, type: DamageType.Arcane), 2.4f, 800f);
    Content.AddEnemy(BileLobber);

    CinderTick = new EnemyDef("cindertick", "Cinder Tick")
    {
      Description = "Runs at heroes and bursts into flame after a short warning.",
      MaxHp = 70f,
      MoveSpeed = 300f,
      Radius = 26f,
      Color = 0xFF7A2AFF,
      Shape = ShapeHint.Circle,
      Brain = new StandardBrain { Style = MoveStyle.Chase, StopDistance = 0f, Flank = 0.2f },
    };
    // The burst kills the tick when it lands; a stun cancels it and the tick tries again.
    var detonate = CinderTick.Use(EnemyAbilities.Nova("cindertick.burst", "Burst", 48f, 190f, 0.95f, DamageType.Fire, hooks: KillOwnerOnTrigger), 2.5f, 70f, EnemyAim.Self);
    detonate.InitialDelayMin = 0f;
    detonate.InitialDelayMax = 0.2f;
    Content.AddEnemy(CinderTick);

    StonehideBrute = new EnemyDef("brute", "Stonehide Brute")
    {
      Description = "Slow and tough; winds up a crushing cleave.",
      MaxHp = 460f,
      MoveSpeed = 150f,
      Radius = 50f,
      Mass = 3f,
      CcResist = 0.2f,
      Color = 0x8A8F99FF,
      Shape = ShapeHint.Square,
      Brain = new StandardBrain { Style = MoveStyle.Chase },
    };
    StonehideBrute.Use(EnemyAbilities.Cleave("brute.cleave", "Crushing Cleave", 50f, 300f, 60f, 1.0f, 200f), 3.5f, 170f).InitialDelayMin = 0.6f;
    Content.AddEnemy(StonehideBrute);

    MenderWisp = new EnemyDef("mender", "Mender Wisp")
    {
      Description = "Hangs back, heals the wounded and hastes its allies.",
      MaxHp = 85f,
      MoveSpeed = 240f,
      Radius = 26f,
      Color = 0x6FE3E0FF,
      Shape = ShapeHint.Hexagon,
      Brain = new StandardBrain { Style = MoveStyle.Support, KeepMin = 320f, KeepMax = 700f },
    };
    var mend = MenderWisp.Use(Mend(), 3.5f, 600f, EnemyAim.LowestAlly);
    mend.RequiresLineOfSight = false;
    var bolster = MenderWisp.Use(Bolster(), 9f, 1600f, EnemyAim.Self);
    bolster.RequiresLineOfSight = false;
    Content.AddEnemy(MenderWisp);

    ShardSentinel = new EnemyDef("sentinel", "Shard Sentinel")
    {
      Description = "A rooted crystal that fires fans of shards.",
      MaxHp = 220f,
      MoveSpeed = 0f,
      Radius = 36f,
      Mass = 50f,
      CcResist = 0.5f,
      Color = 0xB084F5FF,
      Shape = ShapeHint.Pentagon,
      Brain = new StandardBrain { Style = MoveStyle.Stationary },
    };
    ShardSentinel.Use(EnemyAbilities.Shot("sentinel.volley", "Shard Volley", 13f, 520f, 1100f, 14f, ProjectileVisual.Shard, 0.6f, 3, 30f, DamageType.Arcane), 2.8f, 1000f);
    Content.AddEnemy(ShardSentinel);
  }

  /// <summary>The bomber dies when its own blast goes off.</summary>
  private static readonly ZoneHooks KillOwnerOnTrigger = new()
  {
    OnTrigger = static (w, z) =>
    {
      var owner = w.GetUnit(z.OwnerId);
      if (owner != null && !owner.Dead) w.Kill(owner, null, -1, default, quiet: true);
    },
  };

  /// <summary>Most a single Mend heals / shields, before the room's hp scaling.</summary>
  public const float MendHealCap = 70f, MendShieldCap = 40f;

  private static AbilityDef Mend()
  {
    var a = new AbilityDef("mender.mend", "Mend")
    {
      Description = "Heals an ally for {heal} of its max HP (at most a set amount on big targets) and shields it.",
      Targeting = TargetingType.UnitAlly,
      Tags = AbilityTags.Heal | AbilityTags.Spell,
      WindUp = 0.5f,
      Range = 600f,
    };
    int heal = a.Value("heal", "Heal", 0.18f, ValueKind.Percent, false);
    a.OnCast = c =>
    {
      var t = c.Target;
      if (t == null) return;
      // Capped in absolute terms (scaled like enemy hp) so menders can't make a captain unkillable for a small party.
      float scale = c.World.EnemyHpMult;
      c.Heal(t, MathF.Min(t.MaxHp * c.V(heal), MendHealCap * scale));
      c.GiveShield(t, MathF.Min(t.MaxHp * 0.1f, MendShieldCap * scale), 4f);
    };
    return a;
  }

  private static AbilityDef Bolster()
  {
    var a = new AbilityDef("mender.bolster", "Bolster")
    {
      Description = "Hastens nearby allies for 4s.",
      Targeting = TargetingType.Self,
      Tags = AbilityTags.Buff | AbilityTags.Spell | AbilityTags.Area,
      WindUp = 0.4f,
      Range = 450f,
      Aim = AimShape.Circle,
    };
    a.OnCast = c =>
    {
      var allies = c.World.RentUnitList();
      c.World.FindUnits(c.Origin, 450f, c.Team, hostile: false, allies);
      foreach (var ally in allies) c.ApplyStatus(ally, StatusType.Haste, 4f, 0.3f);
      c.World.ReturnUnitList(allies);
    };
    return a;
  }
}
