namespace LabGame.Sim;

/// <summary>
/// The one registration point for all content. Order matters only where content references
/// other content: gems and relics, then heroes, then enemies, then layouts, then encounters.
/// To add a hero, enemy family or encounter set, add one line in its section.
/// </summary>
internal static class ContentRegistry
{
  public static void RegisterAll()
  {
    // Build pieces.
    SupportGems.Register();
    Relics.Register();

    // Heroes (each registers its abilities and legendaries).
    VanguardHero.Register();
    MarksmanHero.Register();
    MageHero.Register();
    SupportHero.Register();

    // Enemies.
    TrashEnemies.Register();
    MireEnemies.Register();
    BastionEnemies.Register();
    CaptainEnemies.Register();
    BossEnemies.Register();
    HookEnemies.Register();
    HordeEnemies.Register();
    FodderEnemies.Register();

    // Rooms.
    RoomLayouts.Register();

    // Encounters.
    StandardEncounters.Register();
    HookEncounters.Register();
    BossEncounters.Register();
    // Test hordes (with their arena layout), out of the door pools.
    TestHordes.Register();
  }
}
