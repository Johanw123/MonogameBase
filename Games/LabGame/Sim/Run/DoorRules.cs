using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>Which encounters the doors of a room offer.</summary>
public static class DoorRules
{
  /// <summary>At most this many doors of one choice lead to hook rooms (holdouts, treasure, objectives...).</summary>
  public const int MaxHookDoors = 1;

  /// <summary>
  /// Picks <paramref name="count"/> encounters from <paramref name="pool"/> by weight into
  /// <paramref name="into"/>: all different while the pool has enough, none already
  /// <paramref name="played"/> this act while enough others remain, and at most
  /// <see cref="MaxHookDoors"/> hook rooms while enough plain fights remain.
  /// </summary>
  public static void PickEncounters(Rng rng, List<EncounterDef> pool, List<string>? played, int count, List<EncounterDef> into)
  {
    into.Clear();
    if (pool.Count == 0) return;
    var candidates = new List<EncounterDef>(pool);
    if (played is { Count: > 0 })
    {
      int fresh = 0;
      foreach (var e in candidates)
        if (!played.Contains(e.Key)) fresh++;
      if (fresh >= count) candidates.RemoveAll(e => played.Contains(e.Key));
    }
    int hooks = 0;
    for (int i = 0; i < count; i++)
    {
      if (candidates.Count == 0)
      {
        // Pool smaller than the number of doors: repeats are unavoidable.
        foreach (var e in pool)
          if (!into.Contains(e)) candidates.Add(e);
        if (candidates.Count == 0) candidates.AddRange(pool);
      }
      var pick = RewardRoller.PickWeighted(rng, candidates, static e => e.Weight);
      into.Add(pick);
      candidates.Remove(pick);
      if (pick.Hook == null || ++hooks < MaxHookDoors) continue;
      int plain = 0;
      foreach (var e in candidates)
        if (e.Hook == null) plain++;
      if (plain >= count - i - 1) candidates.RemoveAll(static e => e.Hook != null);
    }
  }
}
