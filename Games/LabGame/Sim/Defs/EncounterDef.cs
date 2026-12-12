using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

public enum SpawnPattern : byte
{
  /// <summary>Clustered at one of the layout's spawn points.</summary>
  SpawnPoints,
  /// <summary>Spread over the room, away from heroes.</summary>
  Scattered,
  /// <summary>In a ring around the party.</summary>
  Surround,
  /// <summary>Near the middle of the room.</summary>
  Center,
}

public enum WaveTrigger : byte
{
  /// <summary>Immediately (room start for the first wave, right after the previous wave otherwise).</summary>
  AtStart,
  /// <summary><see cref="WaveDef.Seconds"/> after the previous wave spawned.</summary>
  AfterSeconds,
  /// <summary>When at most <see cref="WaveDef.FewRemain"/> enemies are alive (or after <see cref="WaveDef.Seconds"/> if set).</summary>
  WhenFewRemain,
}

public sealed class SpawnPack
{
  public EnemyDef Enemy = null!;
  public int Count;
  public SpawnPattern Pattern;
}

/// <summary>Waves spawn in order; each waits for its trigger once the previous one has spawned.</summary>
public sealed class WaveDef
{
  public WaveTrigger Trigger;
  public float Seconds;
  public int FewRemain;
  public readonly List<SpawnPack> Packs = new();

  public WaveDef Pack(EnemyDef enemy, int count, SpawnPattern pattern = SpawnPattern.SpawnPoints)
  {
    Packs.Add(new SpawnPack { Enemy = enemy, Count = count, Pattern = pattern });
    return this;
  }
}

public readonly record struct RosterEntry(EnemyDef Enemy, int Count);

/// <summary>Where a horde's clusters enter the room.</summary>
public enum HordeEntry : byte
{
  /// <summary>Any edge, a new point for every cluster.</summary>
  Edges,
  /// <summary>One side, picked when the room starts: a surge from one direction.</summary>
  OneSide,
  /// <summary>Two opposite sides, picked when the room starts: a pincer.</summary>
  OppositeSides,
}

/// <summary>One kind in a horde's mix: picked with <see cref="Weight"/> while the horde's spawned fraction is in [From, Until).</summary>
public sealed class HordeMix
{
  public EnemyDef Enemy = null!;
  public float Weight = 1f;
  public float From;
  public float Until = 1f;
}

/// <summary>Units that join a horde once a fraction of it has spawned (captains, specials). They arrive through portals.</summary>
public sealed class HordeSpecial
{
  public EnemyDef Enemy = null!;
  /// <summary>Fraction of the horde's total spawned at which they arrive (0 = at the start).</summary>
  public float At;
  public int Count = 1;
}

/// <summary>
/// A spawn stream of fodder enemies: <see cref="Total"/> of them enter at room edges away from
/// the heroes at a pace that ramps from <see cref="StartRate"/> to <see cref="PeakRate"/>
/// per second and does not wait for kills. The stream only pauses while
/// <see cref="MaxAlive"/> of its enemies are alive. The room clears once the whole horde has
/// spawned and died (plus waves, specials and hook rules as usual). Numbers are for one player;
/// the PerExtraPlayer fractions scale them for parties.
/// </summary>
public sealed class HordeDef
{
  public int Total = 300;
  /// <summary>Seconds after the room starts before the first enemies enter.</summary>
  public float Delay = 1f;
  /// <summary>Enemies per second at the start and after <see cref="RampSeconds"/> (linear ramp in between).</summary>
  public float StartRate = 5f;
  public float PeakRate = 20f;
  public float RampSeconds = 40f;
  /// <summary>Hard cap of living horde enemies; the stream waits while it is reached.</summary>
  public int MaxAlive = 400;
  /// <summary>Enemies per entry point; each burst picks a new edge point.</summary>
  public int ClusterSize = 8;
  /// <summary>Extra total, pace and alive cap per player beyond the first, as fractions.</summary>
  public float TotalPerExtraPlayer = 0.5f;
  public float RatePerExtraPlayer = 0.4f;
  public float AlivePerExtraPlayer = 0.25f;
  public readonly List<HordeMix> Mix = new();
  public readonly List<HordeSpecial> Specials = new();
  /// <summary>
  /// Follows the run's horde curve: total, pace and alive cap grow with the room's depth in its act
  /// (<see cref="EnemyScaling.HordeDepth"/>) and the alive count stays under the act's ceiling
  /// (<see cref="EnemyScaling.HordeAliveCeiling"/>). Off for fixed test hordes.
  /// </summary>
  public bool RunCurve;
  /// <summary>Where clusters enter (falls back to any edge when the party stands on the chosen side).</summary>
  public HordeEntry Entry;
  /// <summary>
  /// Surges (0 = steady): the pace swells for a little over half of every period of this many
  /// seconds and drops to <see cref="PulseQuiet"/> of itself for the rest, about the same on average.
  /// </summary>
  public float PulseSeconds;
  public float PulseQuiet = 0.2f;

  /// <summary>Adds a kind to the mix (spawn weight, optionally only for part of the horde).</summary>
  public HordeDef Add(EnemyDef enemy, float weight = 1f, float from = 0f, float until = 1f)
  {
    Mix.Add(new HordeMix { Enemy = enemy, Weight = weight, From = from, Until = until });
    return this;
  }

  /// <summary>Units that arrive through portals once fraction <paramref name="at"/> of the horde has spawned.</summary>
  public HordeDef Special(EnemyDef enemy, float at, int count = 1)
  {
    Specials.Add(new HordeSpecial { Enemy = enemy, At = at, Count = count });
    return this;
  }

  public int TotalFor(int players) => Math.Max(1, (int)MathF.Round(Total * (1f + TotalPerExtraPlayer * Math.Max(0, players - 1))));
  public float RateMultFor(int players) => 1f + RatePerExtraPlayer * Math.Max(0, players - 1);
  public int MaxAliveFor(int players) => Math.Max(1, (int)MathF.Round(MaxAlive * (1f + AlivePerExtraPlayer * Math.Max(0, players - 1))));

  /// <summary>Spawn rate (enemies per second, one player) <paramref name="seconds"/> into the stream.</summary>
  public float RateAt(float seconds)
  {
    float rate = RampSeconds <= 0f ? PeakRate : StartRate + (PeakRate - StartRate) * Math.Clamp(seconds / RampSeconds, 0f, 1f);
    if (PulseSeconds > 0f) rate *= (seconds % PulseSeconds) < PulseSeconds * PulseSurgeShare ? PulseSurge : PulseQuiet;
    return rate;
  }

  /// <summary>Share of a pulse period spent surging, and the pace multiplier while surging.</summary>
  public const float PulseSurgeShare = 0.55f, PulseSurge = 1.6f;
}

/// <summary>A room's fight: waves of packs, an optional horde stream and an optional hook object with callbacks.</summary>
public sealed class EncounterDef : Def
{
  /// <summary>One line for the door tooltip.</summary>
  public string Description = "";
  public RoomKind Kind = RoomKind.Combat;
  public int MinAct = 1;
  public int MaxAct = SimConst.Acts;
  public float Weight = 1f;
  public bool AllowElite = true;
  /// <summary>Offered behind doors. False for test and benchmark encounters (start them with <see cref="DirectStart"/>).</summary>
  public bool InDoorPools = true;
  public readonly List<WaveDef> Waves = new();
  /// <summary>Optional horde stream that runs alongside the waves.</summary>
  public HordeDef? Horde;
  /// <summary>Creates a fresh hook for each room that plays this encounter.</summary>
  public Func<EncounterHook>? Hook;
  /// <summary>Layouts this encounter may use (null = any combat layout).</summary>
  public RoomLayoutDef[]? Layouts;
  /// <summary>Enemies the hook spawns, shown in the door tooltip alongside the waves.</summary>
  public readonly List<RosterEntry> ExtraRoster = new();
  /// <summary>Distinct enemies with total counts, computed at registration.</summary>
  public RosterEntry[] Roster { get; private set; } = Array.Empty<RosterEntry>();

  public EncounterDef(string key, string name) : base(key, name) { }

  public WaveDef Wave(WaveTrigger trigger = WaveTrigger.AtStart, float seconds = 0f, int fewRemain = 0)
  {
    var wave = new WaveDef { Trigger = trigger, Seconds = seconds, FewRemain = fewRemain };
    Waves.Add(wave);
    return wave;
  }

  internal void BuildRoster()
  {
    var list = new List<RosterEntry>();
    void Add(EnemyDef e, int count)
    {
      for (int i = 0; i < list.Count; i++)
      {
        if (list[i].Enemy != e) continue;
        list[i] = new RosterEntry(e, list[i].Count + count);
        return;
      }
      list.Add(new RosterEntry(e, count));
    }
    foreach (var wave in Waves)
      foreach (var pack in wave.Packs) Add(pack.Enemy, pack.Count);
    if (Horde != null)
    {
      // Expected counts of the mix (for one player), from each kind's weight and active share.
      int kinds = Horde.Mix.Count;
      const int steps = 20;
      var expected = new float[kinds];
      for (int s = 0; s < steps; s++)
      {
        float f = (s + 0.5f) / steps, total = 0f;
        foreach (var m in Horde.Mix)
          if (f >= m.From && f < m.Until) total += m.Weight;
        if (total <= 0f) continue;
        for (int k = 0; k < kinds; k++)
        {
          var m = Horde.Mix[k];
          if (f >= m.From && f < m.Until) expected[k] += Horde.Total / (float)steps * m.Weight / total;
        }
      }
      for (int k = 0; k < kinds; k++) Add(Horde.Mix[k].Enemy, Math.Max(1, (int)MathF.Round(expected[k])));
      foreach (var s in Horde.Specials) Add(s.Enemy, s.Count);
    }
    foreach (var extra in ExtraRoster) Add(extra.Enemy, extra.Count);
    // Bosses and captains first: that is what the tooltip should lead with.
    list.Sort((a, b) => b.Enemy.Rank.CompareTo(a.Enemy.Rank) != 0 ? b.Enemy.Rank.CompareTo(a.Enemy.Rank) : a.Enemy.Id.CompareTo(b.Enemy.Id));
    Roster = list.ToArray();
  }
}

public enum ObstacleShape : byte
{
  Circle,
  Box,
}

public struct Obstacle
{
  public ObstacleShape Shape;
  public Vector2 Center;
  /// <summary>Box half extents.</summary>
  public Vector2 HalfSize;
  /// <summary>Circle radius.</summary>
  public float Radius;
  public bool BlocksProjectiles;

  public static Obstacle Circle(Vector2 center, float radius, bool blocksProjectiles = true) =>
    new() { Shape = ObstacleShape.Circle, Center = center, Radius = radius, BlocksProjectiles = blocksProjectiles };

  /// <summary>Axis-aligned box from min corner to max corner.</summary>
  public static Obstacle Box(Vector2 min, Vector2 max, bool blocksProjectiles = true) =>
    new() { Shape = ObstacleShape.Box, Center = (min + max) * 0.5f, HalfSize = (max - min) * 0.5f, BlocksProjectiles = blocksProjectiles };
}

/// <summary>A room's geometry: bounds (origin at the top-left corner), obstacles, spawn points, player starts and 4 door positions.</summary>
public sealed class RoomLayoutDef : Def
{
  public float Width = 3000f;
  public float Height = 2000f;
  public readonly List<Obstacle> Obstacles = new();
  public Vector2[] SpawnPoints = Array.Empty<Vector2>();
  public Vector2[] PlayerStarts = Array.Empty<Vector2>();
  /// <summary>Four portal positions, used when the room's doors open.</summary>
  public Vector2[] Doors = Array.Empty<Vector2>();
  /// <summary>Usable for normal combat encounters.</summary>
  public bool ForCombat = true;
  public uint FloorColor = 0x3A3A44FF;

  private RoomGeometry? geometry;

  public RoomLayoutDef(string key, string name) : base(key, name) { }

  public RoomGeometry Geometry => geometry ??= new RoomGeometry(Width, Height, Obstacles.ToArray());
}
