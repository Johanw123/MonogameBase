namespace LabGame.Sim;

/// <summary>
/// Each act's horde bodies (rank Fodder: no abilities, they walk at the party and hurt by touch).
/// Every act has the same five roles so encounters can be written once per role:
/// <list type="bullet">
/// <item>Walker: the bulk of every crowd. Its hp stays under about 21 at every depth so one hit of any
/// crowd ability (the weakest are about 24) drops it.</item>
/// <item>Swarmer: small, fast and frail; arrives first and wraps around the edges.</item>
/// <item>Bruiser: big, slow and heavy (knockback barely moves it); soaks two or three ability hits and hits hard.</item>
/// <item>Sprinter: much faster than a hero, but anything kills it.</item>
/// <item>Striker: rare hits that land hard (and from act 2 on, a resistance on the bruiser).</item>
/// </list>
/// Silhouettes differ by size, shape and colour so a mixed crowd reads at a glance from far away;
/// each act has its own palette (act 1 ash, ember and cooled-slag slate, act 2 bog greens, peat brown
/// and spore purple, act 3 steel, gold and crimson), and bruisers are kept well lighter than their
/// act's floors. Hp here is act-relative: the run multiplies it by
/// <see cref="EnemyScaling.FodderHp"/> (which grows far less than other enemies' hp).
/// </summary>
public static class FodderEnemies
{
  /// <summary>One act's five horde roles.</summary>
  public sealed class Family
  {
    public EnemyDef Walker = null!, Swarmer = null!, Bruiser = null!, Sprinter = null!, Striker = null!;
  }

  public static readonly Family Ash = new(), Mire = new(), Gilded = new();

  /// <summary>
  /// Every horde body's bite is its listed damage times this: the one knob for how fast a crowd
  /// kills a hero who has fallen behind (a surrounded hero takes about a dozen bites a second).
  /// </summary>
  public const float BiteScale = 2.2f;

  public static Family For(int act) => act <= 1 ? Ash : act == 2 ? Mire : Gilded;

  internal static void Register()
  {
    // ---- Act 1: the Ashborn (ash greys, ember oranges) ----
    Ash.Walker = Body("ash.thrall", "Ash Thrall", "A shuffling husk of ash. Alone it is nothing; a hundred of them close every gap.",
      hp: 20f, speed: 150f, radius: 18f, mass: 0.6f, damage: 6f, cooldown: 1f, 0x9A8B7AFF, ShapeHint.Circle);
    Ash.Swarmer = Body("ash.mite", "Cinder Mite", "A spark on legs. Quick, frail and always first to reach you.",
      hp: 9f, speed: 255f, radius: 14f, mass: 0.35f, damage: 3f, cooldown: 0.8f, 0xF08A3CFF, ShapeHint.Triangle);
    Ash.Bruiser = Body("ash.hulk", "Slag Hulk", "A slow lump of cooling slag. Shrugs off knockback and hits like a falling rock.",
      hp: 75f, speed: 100f, radius: 28f, mass: 1.9f, damage: 13f, cooldown: 1.5f, 0x7C889EFF, ShapeHint.Square);
    Ash.Sprinter = Body("ash.wisp", "Ember Wisp", "Faster than you can run, and gone at the first touch of anything.",
      hp: 1f, speed: 340f, radius: 15f, mass: 0.3f, damage: 4f, cooldown: 1f, 0xFFE070FF, ShapeHint.Diamond);
    Ash.Striker = Body("ash.brand", "Kiln Brand", "Smoulders slowly between strikes, then sears for a lot.",
      hp: 40f, speed: 135f, radius: 22f, mass: 0.9f, damage: 16f, cooldown: 2.8f, 0xC8402EFF, ShapeHint.Hexagon, DamageType.Fire);

    // ---- Act 2: the Mire (bog greens, spore purple) ----
    Mire.Walker = Body("mire.shambler", "Bog Shambler", "Peat and roots in the shape of a body. The Mire sends them by the hundred.",
      hp: 18f, speed: 145f, radius: 19f, mass: 0.6f, damage: 7f, cooldown: 1f, 0x6F8F4EFF, ShapeHint.Blob);
    Mire.Swarmer = Body("mire.leech", "Mire Leech", "Darts in fast and bites often; one good hit bursts it.",
      hp: 8f, speed: 265f, radius: 14f, mass: 0.35f, damage: 3f, cooldown: 0.7f, 0xB5D65AFF, ShapeHint.Crescent);
    Mire.Bruiser = Body("mire.hulk", "Peat Hulk", "A soaked mound of peat: fire barely singes it and knockback barely moves it.",
      hp: 80f, speed: 95f, radius: 30f, mass: 1.9f, damage: 15f, cooldown: 1.6f, 0x9E7A4CFF, ShapeHint.Pentagon);
    Mire.Bruiser.Resist = 0.25f;
    Mire.Bruiser.ResistType = DamageType.Fire;
    Mire.Sprinter = Body("mire.fly", "Bog Fly", "A fat fly that crosses the room in a heartbeat and pops at a touch.",
      hp: 1f, speed: 345f, radius: 14f, mass: 0.3f, damage: 4f, cooldown: 1f, 0xE2F28CFF, ShapeHint.Diamond);
    Mire.Striker = Body("mire.bloater", "Spore Bloater", "Drifts close and slaps rarely, but every slap is a lungful of spores.",
      hp: 45f, speed: 125f, radius: 24f, mass: 0.9f, damage: 18f, cooldown: 3f, 0x9C6FC4FF, ShapeHint.Circle, DamageType.Arcane);

    // ---- Act 3: the Gilded Bastion (steel, gold, crimson) ----
    Gilded.Walker = Body("gild.conscript", "Gilded Conscript", "A pressed soldier in cheap gilt. The Bastion fields them in ranks of hundreds.",
      hp: 16f, speed: 155f, radius: 19f, mass: 0.6f, damage: 7f, cooldown: 1f, 0xA7B0C0FF, ShapeHint.Square);
    Gilded.Swarmer = Body("gild.skirmisher", "Skirmisher", "Light, quick and frail; runs rings around the line.",
      hp: 7f, speed: 275f, radius: 15f, mass: 0.35f, damage: 3f, cooldown: 0.75f, 0xE8C25AFF, ShapeHint.Triangle);
    Gilded.Bruiser = Body("gild.ironclad", "Ironclad", "Plated head to foot: blades and arrows glance off, knockback barely moves it. Burn it, freeze it, shock it.",
      hp: 75f, speed: 100f, radius: 29f, mass: 1.9f, damage: 15f, cooldown: 1.5f, 0x5E6C82FF, ShapeHint.Shield);
    Gilded.Bruiser.Resist = 0.25f;
    Gilded.Bruiser.ResistType = DamageType.Physical;
    Gilded.Sprinter = Body("gild.penitent", "Penitent", "Runs at you faster than you can run away, and falls to the first blow.",
      hp: 1f, speed: 350f, radius: 15f, mass: 0.3f, damage: 4f, cooldown: 1f, 0xF2EEDCFF, ShapeHint.Cross);
    Gilded.Striker = Body("gild.lancer", "Lancer", "Long pike, slow thrusts: it strikes from a step away, rarely and hard.",
      hp: 40f, speed: 140f, radius: 21f, mass: 0.9f, damage: 18f, cooldown: 3f, 0xC55A5AFF, ShapeHint.Hexagon);
    Gilded.Striker.ContactReach = 36f;
  }

  private static EnemyDef Body(string key, string name, string description, float hp, float speed, float radius, float mass,
    float damage, float cooldown, uint color, ShapeHint shape, DamageType type = DamageType.Physical) =>
    Content.AddEnemy(new EnemyDef(key, name)
    {
      Description = description,
      Rank = UnitRank.Fodder,
      MaxHp = hp,
      MoveSpeed = speed,
      Radius = radius,
      Mass = mass,
      ContactDamage = damage * BiteScale,
      ContactCooldown = cooldown,
      ContactDamageType = type,
      Color = color,
      Shape = shape,
      SpawnSeconds = 0.3f,
    });
}
