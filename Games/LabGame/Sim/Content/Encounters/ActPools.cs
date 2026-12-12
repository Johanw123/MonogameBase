using System;

namespace LabGame.Sim;

/// <summary>
/// Each act's crowd: its horde bodies (<see cref="FodderEnemies"/>), the enemies with abilities that
/// join a crowd in small numbers (specials), the rare telegraphed shooters, its captains and the
/// rooms it fights in. Act 1: the Ashborn. Act 2: the Mire. Act 3: the Gilded Bastion.
/// <para>
/// Ranged enemies are rare by design: the threat is the crowd closing in. Only shooters whose
/// every shot is marked on the ground first are kept (Spore Mortar, Longshot), at most a few
/// per room and in few rooms. The Bile Lobber and Shard Sentinel (unmarked projectiles) and the
/// Mender Wisp (healing one body in a crowd of hundreds means nothing) are in no door encounter.
/// </para>
/// </summary>
public static class ActPools
{
  public sealed class Pool
  {
    public int Act;
    public FodderEnemies.Family Fodder = null!;
    /// <summary>Enemies with telegraphed abilities that join a crowd a few at a time.</summary>
    public EnemyDef[] Specials = Array.Empty<EnemyDef>();
    /// <summary>Rare shooters (marked shots only), absent from most rooms.</summary>
    public EnemyDef[] Ranged = Array.Empty<EnemyDef>();
    public EnemyDef[] Captains = Array.Empty<EnemyDef>();
    /// <summary>Rooms big enough for this act's crowds.</summary>
    public RoomLayoutDef[] Layouts = Array.Empty<RoomLayoutDef>();

    public EnemyDef Special(int i) => Specials[i % Specials.Length];
    public EnemyDef Captain(int i) => Captains[i % Captains.Length];
  }

  private static Pool[] pools = Array.Empty<Pool>();

  internal static void Build()
  {
    if (pools.Length > 0) return;
    pools = new[]
    {
      new Pool
      {
        Act = 1,
        Fodder = FodderEnemies.Ash,
        Specials = new[] { TrashEnemies.StonehideBrute, TrashEnemies.CinderTick },
        Ranged = Array.Empty<EnemyDef>(),
        Captains = new[] { CaptainEnemies.IronhornCharger, CaptainEnemies.BroodMatron, CaptainEnemies.Emberseer },
        Layouts = new[] { RoomLayouts.OpenCourt, RoomLayouts.PillaredHall, RoomLayouts.Crossroads, RoomLayouts.Ashfield },
      },
      new Pool
      {
        Act = 2,
        Fodder = FodderEnemies.Mire,
        Specials = new[] { MireEnemies.Pouncer, MireEnemies.BloatOoze, MireEnemies.Tunneler, MireEnemies.Lashvine },
        Ranged = new[] { MireEnemies.SporeMortar },
        Captains = new[] { CaptainEnemies.Mirefather, CaptainEnemies.Sporemother },
        Layouts = new[] { RoomLayouts.Ashfield, RoomLayouts.DrownedFen, RoomLayouts.GrandCourt, RoomLayouts.TwinBridges },
      },
      new Pool
      {
        Act = 3,
        Fodder = FodderEnemies.Gilded,
        Specials = new[] { BastionEnemies.Bulwark, BastionEnemies.Veilblade, BastionEnemies.StandardBearer },
        Ranged = new[] { BastionEnemies.Longshot },
        Captains = new[] { CaptainEnemies.BastionWarden, CaptainEnemies.VeilDuelist },
        Layouts = new[] { RoomLayouts.GildedPlaza, RoomLayouts.DrownedFen, RoomLayouts.GrandCourt },
      },
    };
  }

  public static Pool For(int act)
  {
    Build();
    return pools[Math.Clamp(act, 1, pools.Length) - 1];
  }

  /// <summary>
  /// A door-pool horde on its act's curve (<see cref="EnemyScaling"/>): <paramref name="size"/>
  /// times the act's base total, poured in <paramref name="pace"/> times faster than the base
  /// (a bigger crowd takes proportionally longer at pace 1), at most <paramref name="alive"/>
  /// times the act's base alive cap at once. The pace starts at 60% and peaks after 32% of the
  /// stream. Party and depth scaling come from the curve.
  /// </summary>
  public static HordeDef Curve(int act, float size = 1f, float pace = 1f, float alive = 1f, float delay = 0.6f)
  {
    int total = Math.Max(10, (int)MathF.Round(EnemyScaling.HordeBaseTotal(act) * size));
    float seconds = EnemyScaling.HordeBaseSeconds(act) * size / pace;
    // Account for the triangle missing during the ramp so 'seconds' stays the stream length.
    const float start = 0.6f, ramp = 0.32f;
    float peak = total / ((1f - (1f - start) * ramp * 0.5f) * seconds);
    return new HordeDef
    {
      Total = total,
      Delay = delay,
      StartRate = start * peak,
      PeakRate = peak,
      RampSeconds = ramp * seconds,
      MaxAlive = Math.Max(10, (int)MathF.Round(EnemyScaling.HordeBaseAlive(act) * alive)),
      ClusterSize = act <= 1 ? 6 : act == 2 ? 10 : 14,
      TotalPerExtraPlayer = EnemyScaling.HordeTotalPerExtraPlayer,
      RatePerExtraPlayer = EnemyScaling.HordeRatePerExtraPlayer,
      AlivePerExtraPlayer = EnemyScaling.HordeAlivePerExtraPlayer,
      RunCurve = true,
    };
  }

  /// <summary>The act's ordinary crowd mix: mostly walkers, some swarmers, bruisers and strikers later, a few sprinters.</summary>
  public static HordeDef MixedCrowd(this HordeDef h, Pool p) => h
    .Add(p.Fodder.Walker, 6f)
    .Add(p.Fodder.Swarmer, 2f)
    .Add(p.Fodder.Sprinter, 1f, from: 0.4f)
    .Add(p.Fodder.Bruiser, 0.6f, from: 0.25f)
    .Add(p.Fodder.Striker, 0.6f, from: 0.15f);
}
