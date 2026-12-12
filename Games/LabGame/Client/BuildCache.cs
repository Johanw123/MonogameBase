namespace LabGame.Client;

/// <summary>
/// One player's build with everything the UI derives from it (ability numbers, hero stats),
/// recomputed only when the run view changes.
/// </summary>
public sealed class BuildCache
{
  private RunView? view;
  private int viewVersion = -1;
  private int playerId = -1;

  public PlayerView? Player { get; private set; }
  public PlayerBuild? Build => Player?.Build;
  public HeroDef? Hero { get; private set; }
  public SlotStats[]? Slots { get; private set; }
  public StatBlock Stats { get; } = new();

  /// <summary>Counts recomputations, so dependent caches can tell when to refresh.</summary>
  public int Revision { get; private set; }

  public SlotStats? Slot(int slot) => Slots != null && (uint)slot < (uint)Slots.Length ? Slots[slot] : null;

  /// <summary>Recomputes when the view or player changed. True when it did.</summary>
  public bool Update(RunView runView, int player)
  {
    if (ReferenceEquals(runView, view) && runView.Version == viewVersion && player == playerId) return false;
    view = runView;
    viewVersion = runView.Version;
    playerId = player;
    Player = runView.Player(player);
    Hero = Player?.Build.Hero;
    Slots = null;
    if (Hero != null && Player != null)
    {
      Slots = BuildCalc.ComputeAll(Player.Build);
      BuildCalc.ComputeHeroStats(Hero, Player.Build, Stats);
    }
    Revision++;
    return true;
  }

  public void Clear()
  {
    view = null;
    viewVersion = -1;
    playerId = -1;
    Player = null;
    Hero = null;
    Slots = null;
    Revision++;
  }
}
