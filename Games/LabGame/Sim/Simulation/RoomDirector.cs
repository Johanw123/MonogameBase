using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Optional per-room script of an encounter (holdouts, hazards, puzzles). A fresh instance is
/// created for every room via <see cref="EncounterDef.Hook"/>, so fields may hold room state.
/// Hooks must always let the room finish: whatever the party does, <see cref="IsComplete"/>
/// (or the default rule) has to become true eventually.
/// </summary>
public abstract class EncounterHook
{
  /// <summary>Label for <see cref="Objective"/> in the UI, e.g. "Survive".</summary>
  public virtual string ObjectiveLabel => "";
  public virtual void OnStart(RoomContext room) { }
  public virtual void OnTick(RoomContext room, float dt) { }
  public virtual void OnEnemyDeath(RoomContext room, Unit enemy) { }
  /// <summary>An enemy arrived (through a portal or <see cref="RoomContext.SpawnNow"/>), after room scaling.</summary>
  public virtual void OnEnemySpawned(RoomContext room, Unit enemy) { }
  /// <summary>Overrides room completion; null keeps the default (all waves spawned, all enemies dead).</summary>
  public virtual bool? IsComplete(RoomContext room) => null;
  /// <summary>Number shown with <see cref="ObjectiveLabel"/> (seconds left, kills...). Negative = none.</summary>
  public virtual float Objective(RoomContext room) => -1f;
  /// <summary>The room was cleared: remove friendly objects and markers. The hook gets no more ticks.</summary>
  public virtual void OnFinish(RoomContext room) { }
}

/// <summary>What an <see cref="EncounterHook"/> can see and do.</summary>
public sealed class RoomContext
{
  private readonly RoomDirector director;

  internal RoomContext(RoomDirector director) => this.director = director;

  public World World => director.World;
  public EncounterDef Encounter => director.Encounter!;
  public RoomLayoutDef? Layout => World.Layout;
  public RoomGeometry Room => World.Room;
  public Rng Rng => World.Rng;
  public float Elapsed => director.Elapsed;
  public int Act => director.Act;
  /// <summary>Depth of the room in its act (1-4; 1 for boss rooms).</summary>
  public int RoomInAct => director.RoomInAct;
  public int PlayerCount => director.PlayerCount;
  public bool AllWavesSpawned => director.AllWavesSpawned;
  public int AliveEnemies => World.AliveEnemyCount(true);
  public int PendingSpawns => director.PendingSpawns;
  /// <summary>The room's horde stream (zeros when the encounter has none): party-scaled total, spawned, killed, alive.</summary>
  public int HordeTotal => director.HordeTotal;
  public int HordeSpawned => director.HordeSpawned;
  public int HordeKilled => director.HordeKilled;
  public int HordeAlive => director.HordeAlive;
  public IReadOnlyList<Unit> Heroes => World.Heroes;

  public Vector2 PartyCenter
  {
    get
    {
      var sum = Vector2.Zero;
      int n = 0;
      var heroes = World.Heroes;
      for (int i = 0; i < heroes.Count; i++)
      {
        var h = heroes[i];
        if (h.Dead) continue;
        sum += h.Position;
        n++;
      }
      return n > 0 ? sum / n : World.Room.Center;
    }
  }

  /// <summary>Living heroes.</summary>
  public int LivingHeroes
  {
    get
    {
      int n = 0;
      var heroes = World.Heroes;
      for (int i = 0; i < heroes.Count; i++)
        if (!heroes[i].Dead) n++;
      return n;
    }
  }

  /// <summary>Spawns <paramref name="count"/> enemies through spawn portals (count is not scaled by party size).</summary>
  public void SpawnPack(EnemyDef enemy, int count, SpawnPattern pattern) => director.SpawnPack(enemy, count, pattern);

  /// <summary>Like <see cref="SpawnPack"/> with the party-size scaling of encounter waves applied to trash.</summary>
  public void SpawnScaledPack(EnemyDef enemy, int count, SpawnPattern pattern) => director.SpawnPack(enemy, director.ScaledCount(enemy, count), pattern);

  public void SpawnAt(EnemyDef enemy, Vector2 position) => director.SpawnPortal(enemy, position, 0);

  /// <summary>Spawns an enemy immediately (no portal) with the room's scaling; returns it so the hook can track it.</summary>
  public Unit SpawnNow(EnemyDef enemy, Vector2 position, bool applyRoomAffixes = true) => director.SpawnNow(enemy, position, applyRoomAffixes);

  /// <summary>
  /// A cluster of <paramref name="count"/> enemies (usually fodder) entering at a room edge away
  /// from the party, like a horde stream's, but outside the room's horde count (bosses' streams).
  /// Returns how many entered: 0 when the party covers every edge.
  /// </summary>
  public int SpawnCluster(EnemyDef enemy, int count)
  {
    if (count <= 0 || !director.TryHordeEntry(out var at)) return 0;
    float spread = 24f + 18f * MathF.Sqrt(count);
    for (int k = 0; k < count; k++)
      director.SpawnNow(enemy, Room.ClampToBounds(at + Rng.InsideCircle(spread), enemy.Radius + 4f), true);
    return count;
  }

  /// <summary>
  /// A unit on the heroes' side that the hook owns (objects to defend). It has the def's hp,
  /// never acts unless its brain does, and enemies may attack it.
  /// </summary>
  public Unit SpawnFriendly(EnemyDef def, Vector2 position) =>
    World.SpawnSummon(def, position, Team.Players, 0, -1, 0f, 1f);

  /// <summary>An enemy-team telegraphed zone that hits players when it triggers, damage scaled like enemies.</summary>
  public ZoneSpec MakeHazard(ZoneShape shape, Vector2 position, Vector2 direction, float radius, float delay, float damage, DamageType type = DamageType.Fire)
  {
    return new ZoneSpec
    {
      Shape = shape,
      Visual = ZoneVisual.Telegraph,
      Position = position,
      Direction = direction,
      Radius = radius,
      Delay = delay,
      Telegraph = true,
      Team = Team.Enemies,
      AbilityId = -1,
      OwnerPlayer = -1,
      HasTriggerHit = damage > 0f,
      TriggerHit = EnemyHit(damage, type),
    };
  }

  /// <summary>A hit from the room itself (hazards), scaled like enemy damage.</summary>
  public HitSpec EnemyHit(float damage, DamageType type = DamageType.Fire) =>
    new() { Damage = damage * World.EnemyDamageMult, Type = type, SourceTeam = Team.Enemies, SourcePlayer = -1, AbilityId = -1 };

  /// <summary>A harmless marker zone (objective areas, auras): no telegraph, no hits.</summary>
  public ZoneSpec MakeMarker(ZoneShape shape, Vector2 position, float radius, ZoneVisual visual, Team team, float duration)
  {
    return new ZoneSpec
    {
      Shape = shape,
      Visual = visual,
      Position = position,
      Direction = Vector2.UnitX,
      Radius = radius,
      Duration = duration,
      Team = team,
      AbilityId = -1,
      OwnerPlayer = -1,
    };
  }

  public Zone SpawnZone(in ZoneSpec spec) => World.SpawnZone(in spec);

  /// <summary>The live zone with this id (zones are pooled: never keep a reference across ticks without checking).</summary>
  public Zone? FindZone(int id)
  {
    if (id == 0) return null;
    var zones = World.Zones;
    for (int i = 0; i < zones.Count; i++)
      if (zones[i].Id == id && zones[i].Alive) return zones[i];
    return null;
  }

  /// <summary>Removes a unit without on-kill effects (it escaped, or was consumed by the hook).</summary>
  public void Vanish(Unit u)
  {
    if (u.Active && !u.Dead) World.Kill(u, null, -1, default, quiet: true);
  }

  public void RemoveZone(int id)
  {
    var z = FindZone(id);
    if (z != null) World.DestroyZone(z);
  }

  /// <summary>Kills every enemy (holdout end). No on-kill effects.</summary>
  public void KillAllEnemies()
  {
    var units = World.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (u.Team == Team.Enemies && !u.Dead && u.Active) World.Kill(u, null, -1, default, quiet: true);
    }
    director.CancelPendingSpawns();
  }

  /// <summary>Enemies go for <paramref name="target"/> unless a hero is within <paramref name="peelRange"/> of them. Null clears it.</summary>
  public void SetPriorityTarget(Unit? target, float peelRange = 220f)
  {
    director.PriorityTargetId = target?.Id ?? 0;
    director.PeelRange = peelRange;
  }

  /// <summary>Enemies with no hero close by walk into this circle and hold it.</summary>
  public void SetRally(Vector2 point, float radius)
  {
    director.HasRally = true;
    director.RallyPoint = point;
    director.RallyRadius = radius;
  }

  public void ClearRally() => director.HasRally = false;

  /// <summary>Gold paid to every player when the room is cleared, on top of the normal amount.</summary>
  public void AddBonusGold(int amount) => director.BonusGold += Math.Max(0, amount);

  /// <summary>The room's door reward is lost (gold is still paid).</summary>
  public void ForfeitReward() => director.RewardForfeited = true;

  /// <summary>Living heroes (not summons or objects) whose body overlaps the circle.</summary>
  public int CountHeroesIn(Vector2 center, float radius)
  {
    int n = 0;
    var heroes = World.Heroes;
    for (int i = 0; i < heroes.Count; i++)
    {
      var h = heroes[i];
      if (h.Dead || !h.Active) continue;
      float r = radius + h.Radius;
      if (Vector2.DistanceSquared(h.Position, center) <= r * r) n++;
    }
    return n;
  }

  public int CountEnemiesIn(Vector2 center, float radius) => World.CountUnits(center, radius, Team.Enemies, hostile: false);

  /// <summary>A random walkable point at least <paramref name="margin"/> from the walls, preferring points away from heroes.</summary>
  public Vector2 RandomOpenPoint(float margin, float awayFromHeroes = 0f)
  {
    var room = World.Room;
    var pos = room.Center;
    for (int attempt = 0; attempt < 16; attempt++)
    {
      pos = new Vector2(Rng.Range(margin, room.Width - margin), Rng.Range(margin, room.Height - margin));
      if (room.IsBlocked(pos, 40f)) continue;
      if (awayFromHeroes <= 0f || director.FarFromHeroes(pos, awayFromHeroes)) break;
    }
    return room.NearestFree(pos, 40f);
  }
}

/// <summary>Runs an encounter in the current room: wave triggers, spawn portals, hook callbacks, completion.</summary>
public sealed class RoomDirector
{
  public const float PortalSeconds = 0.6f;
  public World World { get; }
  public EncounterDef? Encounter { get; private set; }
  public EncounterHook? Hook { get; private set; }
  public RoomContext Context { get; }
  public float Elapsed { get; private set; }
  public int Act { get; private set; } = 1;
  /// <summary>Depth of the room in its act (1-4; 1 for boss rooms), for the horde curve.</summary>
  public int RoomInAct { get; private set; } = 1;
  public int PlayerCount { get; private set; } = 1;
  public int WavesSpawned => nextWave;
  public bool AllWavesSpawned => Encounter == null || nextWave >= Encounter.Waves.Count;
  public int PendingSpawns { get; private set; }

  /// <summary>Gold per player added when the room is cleared (treasure rooms).</summary>
  public int BonusGold { get; internal set; }
  /// <summary>The door reward is lost (a failed objective).</summary>
  public bool RewardForfeited { get; internal set; }
  /// <summary>Unit enemies prefer to attack (0 = none); see <see cref="RoomContext.SetPriorityTarget"/>.</summary>
  public int PriorityTargetId { get; internal set; }
  public float PeelRange { get; internal set; } = 220f;
  public bool HasRally { get; internal set; }
  public Vector2 RallyPoint { get; internal set; }
  public float RallyRadius { get; internal set; }
  /// <summary>Enemy ability cooldowns are multiplied by this (party size).</summary>
  public float EnemyCooldownMult { get; private set; } = 1f;
  /// <summary>The room was cleared (<see cref="Finish"/>): no more waves or hook ticks.</summary>
  public bool Finished { get; private set; }

  private int nextWave;
  private float sinceWave;

  // ---- Horde stream ----

  /// <summary>Safety cap on a horde's alive count whatever the party scaling says.</summary>
  public const int MaxHordeAlive = 6000;
  /// <summary>Horde entry points prefer this distance from every hero and summon, and never come closer than <see cref="HordeEntryHardMin"/>.</summary>
  public const float HordeEntryDistance = 700f;
  public const float HordeEntryHardMin = 420f;

  private HordeDef? horde;
  private float hordeClock;
  private float hordeCredit;
  private float hordeRateMult = 1f;
  private ulong hordeSpecialsDone;
  /// <summary>Side (0 top, 1 right, 2 bottom, 3 left) for one-sided and pincer hordes.</summary>
  private int hordeSide;

  /// <summary>Party-scaled horde size (0 without a horde).</summary>
  public int HordeTotal { get; private set; }
  public int HordeSpawned { get; private set; }
  /// <summary>Horde enemies that died (killed, or removed by the room).</summary>
  public int HordeKilled { get; private set; }
  public int HordeAlive { get; private set; }
  public int HordeMaxAlive { get; private set; }
  /// <summary>Horde enemies still to enter.</summary>
  public int HordePending => Math.Max(0, HordeTotal - HordeSpawned);
  /// <summary>The whole horde and its specials have entered (true without a horde).</summary>
  public bool HordeDone
  {
    get
    {
      if (horde == null) return true;
      if (HordeSpawned < HordeTotal) return false;
      int specials = Math.Min(64, horde.Specials.Count);
      ulong all = specials == 64 ? ulong.MaxValue : (1UL << specials) - 1;
      return (hordeSpecialsDone & all) == all;
    }
  }

  internal RoomDirector(World world)
  {
    World = world;
    Context = new RoomContext(this);
  }

  internal void Reset()
  {
    Encounter = null;
    Hook = null;
    Elapsed = 0f;
    nextWave = 0;
    sinceWave = 0f;
    horde = null;
    hordeClock = hordeCredit = 0f;
    hordeRateMult = 1f;
    hordeSpecialsDone = 0;
    HordeTotal = HordeSpawned = HordeKilled = HordeAlive = HordeMaxAlive = 0;
    PendingSpawns = 0;
    BonusGold = 0;
    RewardForfeited = false;
    PriorityTargetId = 0;
    PeelRange = 220f;
    HasRally = false;
    EnemyCooldownMult = 1f;
    Finished = false;
  }

  /// <summary>Starts an encounter in the loaded room (as the first room of its act).</summary>
  public void Begin(EncounterDef encounter, int act, int playerCount) => Begin(encounter, act, playerCount, 1);

  /// <summary>Starts an encounter in the loaded room, <paramref name="roomInAct"/> deep in its act (horde curve).</summary>
  public void Begin(EncounterDef encounter, int act, int playerCount, int roomInAct)
  {
    Reset();
    Encounter = encounter;
    Act = act;
    RoomInAct = Math.Max(1, roomInAct);
    PlayerCount = Math.Max(1, playerCount);
    EnemyCooldownMult = EnemyScaling.PlayerCooldown(PlayerCount);
    horde = encounter.Horde;
    if (horde != null)
    {
      float depth = horde.RunCurve ? EnemyScaling.HordeDepth(act, RoomInAct) : 1f;
      HordeTotal = Math.Max(1, (int)MathF.Round(horde.TotalFor(PlayerCount) * depth));
      int alive = (int)MathF.Round(horde.MaxAliveFor(PlayerCount) * (horde.RunCurve ? EnemyScaling.HordeAliveDepth(act, RoomInAct) : 1f));
      if (horde.RunCurve) alive = Math.Min(alive, EnemyScaling.HordeAliveCeiling(act));
      HordeMaxAlive = Math.Clamp(alive, 1, MaxHordeAlive);
      hordeRateMult = horde.RateMultFor(PlayerCount) * (horde.RunCurve ? EnemyScaling.HordePaceDepth(act, RoomInAct) : 1f);
      if (horde.Entry != HordeEntry.Edges) hordeSide = World.Rng.Next(4);
    }
    Hook = encounter.Hook?.Invoke();
    Hook?.OnStart(Context);
  }

  /// <summary>Objective label: the hook's, else "Horde" (value: horde enemies killed, of <see cref="ObjectiveTotal"/>).</summary>
  public string ObjectiveLabel
  {
    get
    {
      string label = Hook?.ObjectiveLabel ?? "";
      if (label.Length > 0 || horde == null) return label;
      return HordeLabel;
    }
  }

  public const string HordeLabel = "Horde";

  /// <summary>The count the objective value runs up to (the horde total), 0 when the value is not a count of a known total.</summary>
  public int ObjectiveTotal => horde != null && (Hook?.ObjectiveLabel ?? "").Length == 0 ? HordeTotal : 0;

  /// <summary>Called when the room is cleared: stops waves and the hook, clears enemy targeting overrides.</summary>
  public void Finish()
  {
    if (Encounter == null || Finished) return;
    Finished = true;
    PriorityTargetId = 0;
    HasRally = false;
    Hook?.OnFinish(Context);
  }

  internal void Tick(float dt)
  {
    if (Encounter == null || Finished) return;
    Elapsed += dt;
    sinceWave += dt;
    if (nextWave < Encounter.Waves.Count && WaveReady(Encounter.Waves[nextWave]))
    {
      var wave = Encounter.Waves[nextWave];
      foreach (var pack in wave.Packs) SpawnPack(pack.Enemy, ScaledCount(pack.Enemy, pack.Count), pack.Pattern);
      World.Emit(new SimEvent { Type = SimEventType.WaveSpawned, Amount = nextWave });
      nextWave++;
      sinceWave = 0f;
    }
    if (horde != null) TickHorde(horde, dt);
    Hook?.OnTick(Context, dt);
    if ((World.RoomAffixes & EliteAffix.Molten) != 0) TickMolten(dt);
  }

  /// <summary>Extra trash per extra player, on top of the hp scaling (captains and bosses are not duplicated).</summary>
  public const float TrashPerExtraPlayer = EnemyScaling.TrashPerExtraPlayer;

  public int ScaledCount(EnemyDef enemy, int count) =>
    enemy.Rank == UnitRank.Trash ? EnemyScaling.TrashCount(count, PlayerCount) : count;

  private bool WaveReady(WaveDef wave) => wave.Trigger switch
  {
    WaveTrigger.AtStart => true,
    WaveTrigger.AfterSeconds => sinceWave >= wave.Seconds,
    WaveTrigger.WhenFewRemain =>
      (sinceWave >= 2f && PendingSpawns == 0 && World.AliveEnemyCount(true) <= wave.FewRemain) ||
      (wave.Seconds > 0f && sinceWave >= wave.Seconds),
    _ => true,
  };

  public bool IsComplete
  {
    get
    {
      if (Encounter == null) return false;
      var over = Hook?.IsComplete(Context);
      if (over.HasValue) return over.Value;
      return AllWavesSpawned && PendingSpawns == 0 && HordeDone && World.AliveEnemyCount(true) == 0;
    }
  }

  public float Objective
  {
    get
    {
      if (Hook != null && (horde == null || Hook.ObjectiveLabel.Length > 0)) return Hook.Objective(Context);
      return horde != null ? HordeKilled : -1f;
    }
  }

  internal void OnUnitDied(Unit u)
  {
    if (u.HordeMember)
    {
      u.HordeMember = false;
      HordeAlive--;
      HordeKilled++;
    }
    if (u.Team == Team.Enemies && Encounter != null) Hook?.OnEnemyDeath(Context, u);
  }

  internal void CancelPendingSpawns()
  {
    // The rest of a horde does not come either.
    if (horde != null)
    {
      HordeTotal = HordeSpawned;
      hordeSpecialsDone = ulong.MaxValue;
    }
    foreach (var z in World.Zones)
    {
      if (z.SpawnEnemy == null || !z.Alive || z.Triggered) continue;
      World.DestroyZone(z);
      PendingSpawns--;
    }
    if (PendingSpawns < 0) PendingSpawns = 0;
  }

  public void SpawnPack(EnemyDef enemy, int count, SpawnPattern pattern)
  {
    var room = World.Room;
    var rng = World.Rng;
    var layout = World.Layout;
    Vector2 anchor = room.Center;
    if (pattern == SpawnPattern.SpawnPoints)
    {
      anchor = layout != null && layout.SpawnPoints.Length > 0
        ? layout.SpawnPoints[rng.Next(layout.SpawnPoints.Length)]
        : new Vector2(rng.Range(200f, room.Width - 200f), 200f);
    }
    var party = Context.PartyCenter;
    float startAngle = rng.NextFloat() * MathF.Tau;
    for (int k = 0; k < count; k++)
    {
      Vector2 pos;
      switch (pattern)
      {
        case SpawnPattern.Scattered:
          pos = room.Center;
          for (int attempt = 0; attempt < 12; attempt++)
          {
            pos = new Vector2(rng.Range(150f, room.Width - 150f), rng.Range(150f, room.Height - 150f));
            if (FarFromHeroes(pos, 650f)) break;
          }
          break;
        case SpawnPattern.Surround:
        {
          float angle = startAngle + MathF.Tau * k / Math.Max(1, count) + rng.Range(-0.15f, 0.15f);
          pos = party + MathX.FromAngle(angle) * rng.Range(560f, 720f);
          break;
        }
        case SpawnPattern.Center:
          pos = room.Center + rng.InsideCircle(260f);
          break;
        default:
          pos = anchor + rng.InsideCircle(70f + 28f * MathF.Sqrt(count));
          break;
      }
      SpawnPortal(enemy, pos, 0);
    }
  }

  internal bool FarFromHeroes(Vector2 p, float distance)
  {
    var heroes = World.Heroes;
    for (int i = 0; i < heroes.Count; i++)
      if (!heroes[i].Dead && Vector2.DistanceSquared(heroes[i].Position, p) < distance * distance) return false;
    return true;
  }

  internal void SpawnPortal(EnemyDef enemy, Vector2 position, int summonerId)
  {
    var pos = World.Room.NearestFree(World.Room.ClampToBounds(position, enemy.Radius + 20f), enemy.Radius);
    var spec = new ZoneSpec
    {
      Shape = ZoneShape.Circle,
      Visual = ZoneVisual.SpawnPortal,
      Position = pos,
      Direction = Vector2.UnitX,
      Radius = enemy.Radius + 12f,
      Delay = PortalSeconds,
      Team = Team.Enemies,
      AbilityId = -1,
      OwnerPlayer = -1,
    };
    var z = World.SpawnZone(in spec);
    z.SpawnEnemy = enemy;
    z.SpawnSummoner = summonerId;
    PendingSpawns++;
  }

  internal void SpawnFromPortal(Zone z)
  {
    PendingSpawns = Math.Max(0, PendingSpawns - 1);
    var def = z.SpawnEnemy!;
    z.SpawnEnemy = null;
    var u = World.SpawnEnemy(def, z.Position, true, z.SpawnSummoner);
    Arrived(u);
  }

  internal Unit SpawnNow(EnemyDef def, Vector2 position, bool applyRoomAffixes)
  {
    var u = World.SpawnEnemy(def, World.Room.ClampToBounds(position, def.Radius + 10f), applyRoomAffixes);
    Arrived(u);
    return u;
  }

  /// <summary>Party-size adjustments by rank, then the hook's callback.</summary>
  private void Arrived(Unit u)
  {
    float rel = EnemyScaling.PlayerHp(u.Rank, PlayerCount) / EnemyScaling.PlayerHp(UnitRank.Trash, PlayerCount);
    if (u.Rank == UnitRank.Fodder) rel *= EnemyScaling.FodderHpRelative(Act, RoomInAct);
    if (rel != 1f)
    {
      u.MaxHp *= rel;
      u.Hp = u.MaxHp;
      if (u.ShieldTime == float.MaxValue) u.Shield *= rel;
    }
    if (Encounter != null) Hook?.OnEnemySpawned(Context, u);
  }

  // ---- Horde stream ----

  private void TickHorde(HordeDef h, float dt)
  {
    hordeClock += dt;
    if (hordeClock < h.Delay) return;
    float t = hordeClock - h.Delay;

    // Specials arrive through portals once their share of the horde has entered.
    int specials = Math.Min(64, h.Specials.Count);
    for (int i = 0; i < specials; i++)
    {
      if ((hordeSpecialsDone & (1UL << i)) != 0) continue;
      var s = h.Specials[i];
      if (HordeSpawned < s.At * HordeTotal) continue;
      if (!TryHordeEntry(out var at)) break;
      hordeSpecialsDone |= 1UL << i;
      for (int k = 0; k < s.Count; k++) SpawnPortal(s.Enemy, at + World.Rng.InsideCircle(40f + 20f * k), 0);
    }

    if (HordeSpawned >= HordeTotal) return;
    float rate = h.RateAt(t) * hordeRateMult;
    int cluster = Math.Max(1, h.ClusterSize);
    // The pace follows the clock, not kills; at the alive cap the stream waits without saving up a burst.
    hordeCredit = MathF.Min(hordeCredit + rate * dt, MathF.Max(cluster * 2f, rate * 0.5f));
    int want = Math.Min(cluster, HordeTotal - HordeSpawned);
    while (want > 0 && hordeCredit >= want && HordeAlive < HordeMaxAlive)
    {
      int n = Math.Min(want, HordeMaxAlive - HordeAlive);
      if (!TryHordeEntry(out var at)) break;
      SpawnHordeCluster(h, at, n);
      hordeCredit -= n;
      want = Math.Min(cluster, HordeTotal - HordeSpawned);
    }
  }

  /// <summary>
  /// A point just inside the room's edge, away from heroes and summons: the first of a few random
  /// edge points at least <see cref="HordeEntryDistance"/> from all of them, else the farthest
  /// one if it clears <see cref="HordeEntryHardMin"/>. False when the party covers every edge (wait).
  /// </summary>
  internal bool TryHordeEntry(out Vector2 at)
  {
    var room = World.Room;
    var rng = World.Rng;
    const float margin = SimConst.MaxFodderRadius + 30f;
    var best = Vector2.Zero;
    float bestD = -1f;
    var entry = horde?.Entry ?? HordeEntry.Edges;
    for (int attempt = 0; attempt < 10; attempt++)
    {
      float f = rng.Range(0.05f, 0.95f);
      // One-sided and pincer hordes keep to their sides while those are clear of the party.
      int side = entry == HordeEntry.Edges || attempt >= 6 ? rng.Next(4)
        : entry == HordeEntry.OneSide ? hordeSide
        : (attempt & 1) == 0 ? hordeSide : (hordeSide + 2) & 3;
      var p = side switch
      {
        0 => new Vector2(margin + f * (room.Width - 2f * margin), margin),
        1 => new Vector2(room.Width - margin, margin + f * (room.Height - 2f * margin)),
        2 => new Vector2(margin + f * (room.Width - 2f * margin), room.Height - margin),
        _ => new Vector2(margin, margin + f * (room.Height - 2f * margin)),
      };
      if (room.IsBlocked(p, SimConst.MaxFodderRadius + 8f)) continue;
      float d = DistanceToPlayerSide(p);
      if (d >= HordeEntryDistance)
      {
        at = p;
        return true;
      }
      if (d > bestD)
      {
        bestD = d;
        best = p;
      }
    }
    at = best;
    return bestD >= HordeEntryHardMin;
  }

  private float DistanceToPlayerSide(Vector2 p)
  {
    float best = float.MaxValue;
    var side = World.PlayerSide;
    for (int i = 0; i < side.Count; i++)
    {
      var u = side[i];
      if (!u.Active || u.Dead) continue;
      best = MathF.Min(best, Vector2.Distance(u.Position, p) - u.Radius);
    }
    return best;
  }

  private void SpawnHordeCluster(HordeDef h, Vector2 at, int count)
  {
    var room = World.Room;
    var rng = World.Rng;
    float spread = 24f + 18f * MathF.Sqrt(count);
    for (int k = 0; k < count; k++)
    {
      var def = PickHordeKind(h, HordeTotal > 0 ? HordeSpawned / (float)HordeTotal : 0f);
      var pos = room.ClampToBounds(at + rng.InsideCircle(spread), def.Radius + 4f);
      var u = World.SpawnEnemy(def, pos, true);
      u.HordeMember = true;
      HordeAlive++;
      HordeSpawned++;
      Arrived(u);
    }
  }

  private EnemyDef PickHordeKind(HordeDef h, float progress)
  {
    var mix = h.Mix;
    float total = 0f;
    for (int i = 0; i < mix.Count; i++)
      if (progress >= mix[i].From && progress < mix[i].Until) total += mix[i].Weight;
    bool any = total > 0f;
    if (!any)
      for (int i = 0; i < mix.Count; i++) total += mix[i].Weight;
    float r = World.Rng.NextFloat() * total;
    for (int i = 0; i < mix.Count; i++)
    {
      var m = mix[i];
      if (any && !(progress >= m.From && progress < m.Until)) continue;
      r -= m.Weight;
      if (r < 0f) return m.Enemy;
    }
    return mix[mix.Count - 1].Enemy;
  }

  // ---- Elite affixes that act over time ----

  private const float MoltenInterval = 0.8f;
  private const float MoltenStep = 90f;

  private void TickMolten(float dt)
  {
    var units = World.Units;
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if ((u.Affixes & EliteAffix.Molten) == 0 || u.Team != Team.Enemies || !u.Targetable) continue;
      u.AffixTimer -= dt;
      if (u.AffixTimer > 0f) continue;
      if (u.AffixPoint == Vector2.Zero) u.AffixPoint = u.Position;
      if (Vector2.DistanceSquared(u.Position, u.AffixPoint) < MoltenStep * MoltenStep) continue;
      u.AffixTimer = MoltenInterval;
      // Drop the patch where it walked, not under its feet, so it never lands on a hero in melee.
      var at = u.AffixPoint;
      u.AffixPoint = u.Position;
      var spec = new ZoneSpec
      {
        Shape = ZoneShape.Circle,
        Visual = ZoneVisual.Telegraph,
        Position = at,
        Direction = Vector2.UnitX,
        Radius = 55f + u.Radius * 0.4f,
        Delay = 0.5f,
        Telegraph = true,
        Duration = 2.6f,
        TickInterval = 0.5f,
        HasTickHit = true,
        TickHit = Context.EnemyHit(u.Rank == UnitRank.Trash ? 7f : 12f),
        Team = Team.Enemies,
        AbilityId = -1,
        OwnerPlayer = -1,
        Hooks = EnemyAbilities.FireGroundHooks,
      };
      World.SpawnZone(in spec);
    }
  }
}
