using System;

namespace LabGame.Sim;

/// <summary>
/// How enemies scale with the act, the depth in the act and the party size. Party scaling
/// leans on numbers and pressure rather than hp: more trash, more frequent abilities and a
/// little more damage, with hp growing mostly on the units a party focuses (captains, bosses).
/// </summary>
public static class EnemyScaling
{
  public static float ActHp(int act) => 1f + 0.8f * (Math.Max(1, act) - 1);
  public static float DepthHp(int roomInAct) => 1f + 0.06f * Math.Max(0, roomInAct - 1);
  public static float ActDamage(int act) => 1f + 0.43f * (Math.Max(1, act) - 1);

  /// <summary>
  /// Horde body (rank Fodder) hp by act and depth, in place of <see cref="ActHp"/> and
  /// <see cref="DepthHp"/>. It grows much more slowly than the builds do, so a stronger build is
  /// felt as more bodies falling per second; later rooms are harder through more bodies and
  /// faster streams (the curve below), not tougher ones.
  /// </summary>
  public static float FodderHp(int act, int roomInAct) =>
    FodderActHp[Math.Clamp(act, 1, FodderActHp.Length - 1)] * (1f + FodderDepthHp * Math.Max(0, roomInAct - 1));

  /// <summary>Fodder hp multiplier by act (index = act).</summary>
  public static readonly float[] FodderActHp = { 1f, 1f, 1.1f, 1.2f };
  /// <summary>Fodder hp added per room deeper into the act.</summary>
  public const float FodderDepthHp = 0.02f;

  /// <summary>Fodder hp relative to the room's ordinary enemy hp (what a horde body's hp is multiplied by on arrival).</summary>
  public static float FodderHpRelative(int act, int roomInAct) => FodderHp(act, roomInAct) / (ActHp(act) * DepthHp(roomInAct));
  public static float DepthDamage(int roomInAct) => 1f + 0.05f * Math.Max(0, roomInAct - 1);

  /// <summary>
  /// Extra enemy hp in an elite room. From act 2 elites roll two affixes (often more bulk, such as
  /// Juggernaut or Shielded), so the flat bonus shrinks to keep elite rooms inside the clear-time band.
  /// </summary>
  public static float EliteHp(int act) => act >= 2 ? 1.1f : 1.25f;

  /// <summary>Affixes that mostly add bulk. An elite room rolls at most one, so two can't stack into a slog.</summary>
  public const EliteAffix BulkAffixes = EliteAffix.Juggernaut | EliteAffix.Shielded | EliteAffix.Warded;

  /// <summary>
  /// Elite affixes a horde (rank Fodder) enemy takes from its room. Volatile and Molten would put a
  /// zone under every one of thousands of enemies, and Warded would make a horde a slog.
  /// </summary>
  public const EliteAffix FodderAffixes = EliteAffix.Hasted | EliteAffix.Frenzied | EliteAffix.Juggernaut | EliteAffix.Vampiric | EliteAffix.Shielded;

  /// <summary>Whether <paramref name="pick"/> may join the affixes already rolled.</summary>
  public static bool AffixFits(EliteAffix rolled, EliteAffix pick) =>
    (rolled & pick) == 0 && ((rolled & BulkAffixes) == 0 || (pick & BulkAffixes) == 0);

  /// <summary>
  /// Hp multiplier per extra player, by rank. Horde fodder never gains hp with the party (a
  /// party meets more of them instead), so one or two hits still kill one at any party size.
  /// </summary>
  public static float HpPerExtraPlayer(UnitRank rank) => rank switch
  {
    UnitRank.Boss => 1.15f,
    UnitRank.Captain => 0.95f,
    UnitRank.Fodder => 0f,
    _ => SimConst.HpPerExtraPlayer,
  };

  /// <summary>
  /// Hp multiplier for a solo hero, by rank. Captains and bosses are trimmed for a solo hero, who
  /// has to out-damage their guards, wards and heals alone while the crowd presses (two-captain
  /// rooms and boss fights otherwise run past the enrage). Parties get it back per extra hero.
  /// </summary>
  public static float SoloHp(UnitRank rank) => rank is UnitRank.Captain or UnitRank.Boss ? 0.85f : 1f;

  public static float PlayerHp(UnitRank rank, int players) => SoloHp(rank) + HpPerExtraPlayer(rank) * Math.Max(0, players - 1);

  /// <summary>Extra trash per extra player, as a fraction of the encounter's count.</summary>
  public const float TrashPerExtraPlayer = 0.45f;

  public static int TrashCount(int count, int players) =>
    count + (int)MathF.Round(count * TrashPerExtraPlayer * Math.Max(0, players - 1));

  /// <summary>
  /// Enemy damage multiplier for the party size. A solo hero takes every hit in the room, so solo is
  /// discounted; a party spreads the pressure and revives its fallen at each clear, so it hits harder.
  /// </summary>
  public static float PlayerDamage(int players) => players switch
  {
    <= 1 => 0.75f,
    2 => 1.1f,
    3 => 1.45f,
    _ => 1.9f + 0.05f * (players - 4),
  };

  // ---- The horde curve: every room's crowd size, pace and ceiling come from here ----
  //
  // A door-pool horde is authored as a multiple of its act's base (HordeBaseTotal, spawned over
  // about HordeBaseSeconds, at most HordeBaseAlive at once, for one hero in the act's first room).
  // Later rooms multiply the total by HordeDepth, the pace a little less (later rooms last a bit
  // longer) and the alive cap less again. Parties multiply total, pace and cap by the
  // PerExtraPlayer fractions. Nothing ever passes the act's HordeAliveCeiling.

  /// <summary>Horde enemies in a normal room 1 of the act, for one hero.</summary>
  public static int HordeBaseTotal(int act) => act <= 1 ? 150 : act == 2 ? 600 : 1250;
  /// <summary>Seconds a normal room-1 horde takes to pour in at full pace (the fight runs a little longer).</summary>
  public static float HordeBaseSeconds(int act) => act <= 1 ? 31f : act == 2 ? 39f : 53f;
  /// <summary>Most horde enemies alive at once in a normal room 1 (reached only when the party falls behind).</summary>
  public static int HordeBaseAlive(int act) => act <= 1 ? 55 : act == 2 ? 250 : 550;

  /// <summary>Total multiplier by depth in the act: act 1 goes 150 to 540, act 2 600 to 1,200, act 3 1,250 to 2,250 (one hero; four heroes meet 5.5 times as many).</summary>
  public static float HordeDepth(int act, int roomInAct)
  {
    int r = Math.Clamp(roomInAct, 1, 4) - 1;
    return act <= 1 ? Act1Depth[r] : act == 2 ? Act2Depth[r] : Act3Depth[r];
  }

  private static readonly float[] Act1Depth = { 1f, 1.7f, 2.6f, 3.6f };
  private static readonly float[] Act2Depth = { 1f, 1.3f, 1.65f, 2f };
  private static readonly float[] Act3Depth = { 1f, 1.25f, 1.5f, 1.8f };

  /// <summary>Pace multiplier by depth (a little below the total's, so deeper rooms run a little longer).</summary>
  public static float HordePaceDepth(int act, int roomInAct) => MathF.Pow(HordeDepth(act, roomInAct), 0.85f);
  /// <summary>Alive-cap multiplier by depth.</summary>
  public static float HordeAliveDepth(int act, int roomInAct) => MathF.Pow(HordeDepth(act, roomInAct), 0.7f);

  /// <summary>
  /// The most horde enemies alive at once in each act (index = act), whatever the party size or
  /// encounter. Lower these if the browser or the network cannot carry the crowd.
  /// </summary>
  public static readonly int[] HordeAliveCeilings = { 0, 400, 1500, 3000 };

  public static int HordeAliveCeiling(int act) => HordeAliveCeilings[Math.Clamp(act, 1, HordeAliveCeilings.Length - 1)];

  /// <summary>
  /// Party scaling of door-pool hordes: extra total, pace and alive cap per hero beyond the first.
  /// More than one hero's worth each: a party kills more than the sum of its heroes alone (its
  /// areas overlap on a denser crowd) and shares the bites, lives and heals.
  /// </summary>
  public const float HordeTotalPerExtraPlayer = 1.5f, HordeRatePerExtraPlayer = 1.5f, HordeAlivePerExtraPlayer = 0.9f;

  /// <summary>Enemy ability cooldowns are multiplied by this (denser telegraphs in bigger parties; wind-ups unchanged).</summary>
  public static float PlayerCooldown(int players) => 1f / (1f + 0.12f * Math.Max(0, players - 1));
}
