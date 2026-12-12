using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Run-level reactions to combat (implemented by <see cref="GameHost"/>).</summary>
public interface IWorldListener
{
  void OnUnitKilled(Unit victim, Unit? killer, int killerPlayer);
  void OnDamageDealt(int sourcePlayer, int abilityId, Unit target, float amount);
}

/// <summary>
/// The combat simulation of the current room: units, projectiles, zones and effects, advanced
/// by <see cref="Step"/> at <see cref="SimConst.TicksPerSecond"/>. Owned by <see cref="GameHost"/>;
/// tests may drive it directly.
/// </summary>
public sealed partial class World
{
  public readonly Rng Rng;
  public int Tick { get; private set; }
  public float Time => Tick * SimConst.TickSeconds;
  public RoomLayoutDef? Layout { get; private set; }
  public RoomGeometry Room { get; private set; }
  public IWorldListener? Listener;
  /// <summary>Events of the current tick (cleared by the owner before each tick).</summary>
  public readonly List<SimEvent> Events = new(1024);
  public readonly RoomDirector Director;

  /// <summary>Scaling for enemies spawned from now on (act, depth, players, elite).</summary>
  public float EnemyHpMult = 1f;
  public float EnemyDamageMult = 1f;
  public EliteAffix RoomAffixes;

  private readonly UnitList units = new();
  private readonly List<Unit> heroes = new();
  /// <summary>Heroes and player summons: what enemies look for.</summary>
  private readonly List<Unit> playerSide = new();
  private readonly Stack<Unit> unitPool = new();
  private readonly Dictionary<int, Unit> byId = new();
  private readonly List<Effect> effects = new(64);
  private readonly Stack<Effect> effectPool = new();
  internal readonly SpatialGrid grid = new();
  internal readonly UnitList scratch = new();
  private readonly CastContext castScratch = new();
  private int nextUnitId = 1;
  private int nextEffectId = 1;
  private int aliveEnemies, aliveEnemiesForClear;

  public World(ulong seed)
  {
    Rng = new Rng(seed);
    Room = new RoomGeometry(3000f, 2000f, Array.Empty<Obstacle>());
    Director = new RoomDirector(this);
    // Four fast-casting heroes can overlap several persistent zones apiece.
    for (int i = 0; i < 24; i++) zonePool.Push(new Zone());
  }

  public UnitList Units => units;
  public IReadOnlyList<Unit> Heroes => heroes;
  public IReadOnlyList<Effect> Effects => effects;

  // ---- Room ----

  /// <summary>Switches to a room layout, clearing everything but heroes.</summary>
  public void LoadRoom(RoomLayoutDef layout)
  {
    Layout = layout;
    Room = layout.Geometry;
    ClearRoomContents();
    Director.Reset();
    ResetFlowFields();
    hordeField.Bind(Room);
  }

  /// <summary>Like <see cref="LoadRoom"/> with explicit geometry (tests, benchmarks).</summary>
  public void LoadRoom(RoomGeometry geometry)
  {
    Layout = null;
    Room = geometry;
    ClearRoomContents();
    Director.Reset();
    ResetFlowFields();
    hordeField.Bind(Room);
  }

  private void ClearRoomContents()
  {
    for (int i = units.Count - 1; i >= 0; i--)
    {
      var u = units[i];
      if (u.Hero != null) continue;
      Release(u);
      units.RemoveAt(i);
    }
    aliveEnemies = aliveEnemiesForClear = 0;
    playerSide.Clear();
    playerSide.AddRange(heroes);
    foreach (var p in projectiles) projectilePool.Push(p);
    projectiles.Clear();
    foreach (var z in zones) zonePool.Push(z);
    zones.Clear();
    foreach (var e in effects) effectPool.Push(e);
    effects.Clear();
    foreach (var h in heroes)
    {
      h.ClearCast();
      h.ForcedTime = 0f;
      h.LockTime = 0f;
    }
  }

  // ---- Units ----

  private Unit Allocate()
  {
    var u = unitPool.Count > 0 ? unitPool.Pop() : new Unit();
    u.Reset();
    u.Id = nextUnitId++;
    u.Active = true;
    units.Add(u);
    byId[u.Id] = u;
    return u;
  }

  private void Release(Unit u)
  {
    if (u.FodderSlot >= 0) ReleaseFodderSlot(u);
    else byId.Remove(u.Id);
    u.Active = false;
    if (u.Hero == null) unitPool.Push(u);
  }

  public Unit? GetUnit(int id)
  {
    if (id >= SimConst.FodderIdBase)
    {
      int slot = id - SimConst.FodderIdBase;
      return slot < fodderHigh && fodderSlots[slot] is { Active: true } f ? f : null;
    }
    return id != 0 && byId.TryGetValue(id, out var u) && u.Active ? u : null;
  }

  /// <summary>Adds a hero. The caller fills <see cref="Unit.Hero"/>'s slots and stats (see <see cref="BuildCalc"/>).</summary>
  public Unit SpawnHero(int playerId, HeroDef def, Vector2 position)
  {
    var u = Allocate();
    u.Kind = UnitKind.Hero;
    u.Team = Team.Players;
    u.Rank = UnitRank.Hero;
    u.HeroDef = def;
    u.OwnerPlayer = playerId;
    u.Hero = new HeroRuntime { PlayerId = playerId, Def = def };
    u.Radius = def.Radius;
    u.Mass = 2f;
    u.Position = Room.NearestFree(position, u.Radius);
    heroes.Add(u);
    playerSide.Add(u);
    return u;
  }

  /// <summary>Removes a hero (player left). Its effects and zones stay until they expire.</summary>
  public void RemoveHero(Unit hero)
  {
    if (!hero.Active) return;
    heroes.Remove(hero);
    playerSide.Remove(hero);
    for (int i = 0; i < units.Count; i++)
    {
      if (units[i] != hero) continue;
      units.RemoveAt(i);
      break;
    }
    Release(hero);
  }

  /// <summary>Brings a downed hero back at <paramref name="position"/> with a fraction of max hp.</summary>
  public void ReviveHero(Unit hero, Vector2 position, float hpFraction, float invulnerableSeconds)
  {
    if (!hero.Active || hero.Hero == null) return;
    hero.Dead = false;
    hero.ClearStatuses();
    hero.ClearCast();
    hero.ForcedTime = 0f;
    hero.ForcedIsDash = false;
    hero.LockTime = 0f;
    hero.Shield = 0f;
    hero.Hp = MathF.Max(1f, hero.MaxHp * hpFraction);
    hero.Position = Room.NearestFree(position, hero.Radius);
    if (invulnerableSeconds > 0f) ApplyStatus(hero, StatusType.Invulnerable, invulnerableSeconds, 1f, hero.Id);
  }

  /// <summary>Room cleared: kills leftover enemies (quietly) and removes enemy projectiles and zones.</summary>
  public void ClearHostiles()
  {
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (u.Team == Team.Enemies && u.Active && !u.Dead) Kill(u, null, -1, default, quiet: true);
    }
    foreach (var p in projectiles)
      if (p.Team == Team.Enemies) p.Alive = false;
    foreach (var z in zones)
      if (z.Team == Team.Enemies) z.Alive = false;
  }

  /// <summary>Spawns an enemy with the room's scaling and affixes applied.</summary>
  public Unit SpawnEnemy(EnemyDef def, Vector2 position, bool applyRoomAffixes = true, int summonerId = 0)
  {
    bool fodder = def.Rank == UnitRank.Fodder;
    var u = fodder ? AllocateFodder() : Allocate();
    u.Kind = UnitKind.Enemy;
    u.Team = Team.Enemies;
    u.Rank = def.Rank;
    u.EnemyDef = def;
    u.Radius = def.Radius;
    u.Mass = def.Mass;
    u.CcResist = def.CcResist;
    u.MaxHp = u.Hp = def.MaxHp * EnemyHpMult;
    u.BaseMoveSpeed = def.MoveSpeed;
    u.DamageScale = EnemyDamageMult;
    u.SpawnTime = def.SpawnSeconds;
    u.LifeLeft = def.Lifetime;
    u.SummonerId = summonerId;
    u.StrafeSign = (u.Id & 1) == 0 ? 1f : -1f;
    u.Position = Room.NearestFree(position, u.Radius);
    InitAbilityCooldowns(u, def);
    var affixes = fodder ? RoomAffixes & EnemyScaling.FodderAffixes : RoomAffixes;
    if (applyRoomAffixes && affixes != EliteAffix.None) ApplyAffixes(u, affixes);
    // Fodder: AiTimer is the contact cooldown; a random start keeps a crowd from biting in unison.
    if (fodder) u.AiTimer = Rng.NextFloat() * def.ContactCooldown * 0.5f;
    if (summonerId != 0 && GetUnit(summonerId) is { } summoner) summoner.HasSummons = true;
    aliveEnemies++;
    if (def.CountsForClear) aliveEnemiesForClear++;
    Emit(new SimEvent { Type = SimEventType.Spawned, Target = u.Id, Def = def.Id, Pos = u.Position });
    return u;
  }

  /// <summary>A unit fighting for <paramref name="team"/> (player summons, enemy adds).</summary>
  public Unit SpawnSummon(EnemyDef def, Vector2 position, Team team, int summonerId, int ownerPlayer, float lifetime, float damageScale)
  {
    if (team == Team.Enemies)
    {
      var e = SpawnEnemy(def, position, true, summonerId);
      if (lifetime > 0f) e.LifeLeft = lifetime;
      return e;
    }
    var u = Allocate();
    u.Kind = UnitKind.Summon;
    u.Team = team;
    u.Rank = UnitRank.Summon;
    u.EnemyDef = def;
    u.OwnerPlayer = ownerPlayer;
    u.Radius = def.Radius;
    u.Mass = def.Mass;
    u.MaxHp = u.Hp = def.MaxHp;
    u.BaseMoveSpeed = def.MoveSpeed;
    u.DamageScale = damageScale;
    u.SpawnTime = 0.2f;
    u.LifeLeft = lifetime > 0f ? lifetime : def.Lifetime;
    u.SummonerId = summonerId;
    u.Position = Room.NearestFree(position, u.Radius);
    InitAbilityCooldowns(u, def);
    if (summonerId != 0 && GetUnit(summonerId) is { } summoner) summoner.HasSummons = true;
    playerSide.Add(u);
    Emit(new SimEvent { Type = SimEventType.Spawned, Target = u.Id, Def = def.Id, Pos = u.Position });
    return u;
  }

  private void InitAbilityCooldowns(Unit u, EnemyDef def)
  {
    u.EnsureAbilityCapacity(def.Abilities.Count);
    for (int i = 0; i < def.Abilities.Count; i++)
    {
      var use = def.Abilities[i];
      u.AbilityCooldowns[i] = Rng.Range(use.InitialDelayMin, MathF.Max(use.InitialDelayMin, use.InitialDelayMax));
      u.AbilityUsed[i] = false;
    }
  }

  private void ApplyAffixes(Unit u, EliteAffix affixes)
  {
    u.Affixes = affixes;
    if ((affixes & EliteAffix.Juggernaut) != 0)
    {
      u.MaxHp *= 1.4f;
      u.Hp = u.MaxHp;
      u.CcResist = MathF.Min(0.9f, u.CcResist + 0.4f);
      u.Mass *= 2f;
    }
    if ((affixes & EliteAffix.Hasted) != 0)
    {
      u.BaseMoveSpeed *= 1.3f;
      u.CooldownScale *= 0.75f;
    }
    if ((affixes & EliteAffix.Frenzied) != 0) u.DamageScale *= 1.3f;
    if ((affixes & EliteAffix.Vampiric) != 0) u.Lifesteal = 0.5f;
    if ((affixes & EliteAffix.Shielded) != 0)
    {
      u.Shield = u.MaxHp * 0.4f;
      u.ShieldTime = float.MaxValue;
    }
  }

  // ---- Queries ----

  /// <summary>Units of (or hostile to) <paramref name="team"/> inside a circle (edge overlap counts).</summary>
  public void FindUnits(Vector2 center, float radius, Team team, bool hostile, List<Unit> into)
  {
    int mark = scratch.Count;
    grid.Query(center, radius, scratch);
    for (int i = mark; i < scratch.Count; i++)
    {
      var u = scratch[i];
      if (!u.Targetable || (u.Team != team) != hostile) continue;
      float r = radius + u.Radius;
      if (Vector2.DistanceSquared(u.Position, center) <= r * r) into.Add(u);
    }
    scratch.Truncate(mark);
  }

  public int CountUnits(Vector2 center, float radius, Team team, bool hostile)
  {
    int mark = scratch.Count;
    grid.Query(center, radius, scratch);
    int count = 0;
    for (int i = mark; i < scratch.Count; i++)
    {
      var u = scratch[i];
      if (!u.Targetable || (u.Team != team) != hostile) continue;
      float r = radius + u.Radius;
      if (Vector2.DistanceSquared(u.Position, center) <= r * r) count++;
    }
    scratch.Truncate(mark);
    return count;
  }

  /// <summary>Nearest targetable unit of (or hostile to) <paramref name="team"/> within <paramref name="range"/> of a point.</summary>
  public Unit? NearestUnit(Vector2 point, float range, Team team, bool hostile, int excludeId)
  {
    if (team == Team.Enemies && hostile) return NearestOf(playerSide, point, range, excludeId);
    // Rings of grid cells outwards from the point, stopping once no farther cell can hold a
    // closer unit: cheap with thousands of enemies whatever the range. Ties go to the lower id.
    int cx = grid.CellX(point.X), cy = grid.CellY(point.Y);
    int maxRing = Math.Max(grid.Columns, grid.Rows);
    Unit? best = null;
    float bestD = float.MaxValue;
    int mark = scratch.Count;
    for (int ring = 0; ring <= maxRing; ring++)
    {
      // Any unit in this ring has its centre more than (ring - 1) cells from the point.
      float bound = (ring - 1) * SpatialGrid.CellSize - grid.MaxRadius;
      if (bound > range || (best != null && bestD <= bound)) break;
      grid.QueryRing(cx, cy, ring, scratch);
      for (int i = mark; i < scratch.Count; i++)
      {
        var u = scratch[i];
        if (!u.Targetable || u.Id == excludeId || (u.Team != team) != hostile) continue;
        float d = Vector2.Distance(u.Position, point) - u.Radius;
        if (d > range || d > bestD || (d == bestD && best != null && u.Id > best.Id)) continue;
        bestD = d;
        best = u;
      }
      scratch.Truncate(mark);
    }
    return best;
  }

  private static Unit? NearestOf(List<Unit> list, Vector2 point, float range, int excludeId)
  {
    Unit? best = null;
    float bestD = float.MaxValue;
    for (int i = 0; i < list.Count; i++)
    {
      var u = list[i];
      if (!u.Targetable || u.Id == excludeId) continue;
      float d = Vector2.Distance(u.Position, point) - u.Radius;
      if (d > range || d >= bestD) continue;
      bestD = d;
      best = u;
    }
    return best;
  }

  /// <summary>Units enemies may attack: heroes and player summons.</summary>
  public IReadOnlyList<Unit> PlayerSide => playerSide;

  /// <summary>Living enemies (spawning ones included). Kept as counters: O(1) with any horde size.</summary>
  public int AliveEnemyCount(bool onlyCountingForClear) => onlyCountingForClear ? aliveEnemiesForClear : aliveEnemies;

  private readonly Stack<List<Unit>> listPool = new();

  /// <summary>A pooled list for behaviour code; give it back with <see cref="ReturnUnitList"/>.</summary>
  public List<Unit> RentUnitList() => listPool.Count > 0 ? listPool.Pop() : new List<Unit>(128);

  public void ReturnUnitList(List<Unit> list)
  {
    list.Clear();
    listPool.Push(list);
  }

  // ---- Tick ----

  public void Step()
  {
    Tick++;
    BeginEventTick();
    float dt = SimConst.TickSeconds;
    grid.Build(units, Room.Width, Room.Height);
    Director.Tick(dt);
    UpdateFlowFields();
    UpdateHordeField();

    int count = units.Count;
    for (int i = 0; i < count; i++)
    {
      var u = units[i];
      if (!u.Active || u.Dead) continue;
      if (u.StatusMask != 0 || u.Shield > 0f || u.Regen > 0f)
      {
        UpdateStatuses(u, dt);
        if (u.Dead) continue;
      }
      if (u.SpawnTime > 0f)
      {
        u.SpawnTime -= dt;
        continue;
      }
      if (u.FodderSlot >= 0)
      {
        UpdateFodder(u, dt);
        continue;
      }
      if (u.Hero != null) UpdateHero(u, dt);
      else UpdateNonHero(u, dt);
      if (u.Dead) continue;
      UpdateCasting(u, dt);
      UpdateForcedMovement(u, dt);
    }

    UpdateEffects(dt);
    grid.Build(units, Room.Width, Room.Height);
    Separate();
    SeparateFodder();
    UpdateProjectiles(dt);
    UpdateZones(dt);
    RemoveDeadUnits();
    FlushEvents();
  }

  private void UpdateNonHero(Unit u, float dt)
  {
    if (u.LifeLeft > 0f)
    {
      u.LifeLeft -= dt;
      if (u.LifeLeft <= 0f)
      {
        Kill(u, null, -1, default, quiet: true);
        return;
      }
    }
    var def = u.EnemyDef;
    if (def == null) return;
    for (int i = 0; i < def.Abilities.Count; i++)
      if (u.AbilityCooldowns[i] > 0f) u.AbilityCooldowns[i] -= dt;
    if (!u.Enraged && def.EnrageBelowHp > 0f && u.Hp < u.MaxHp * def.EnrageBelowHp)
    {
      u.Enraged = true;
      u.CooldownScale *= 0.65f;
      u.BaseMoveSpeed *= 1.25f;
      Emit(new SimEvent { Type = SimEventType.BossEnraged, Target = u.Id, Pos = u.Position });
    }
    u.Moving = false;
    if (u.IsStunned || u.CastSlot != null || u.LockTime > 0f || u.ForcedTime > 0f) return;
    def.Brain.Think(this, u, dt);
  }

  private void RemoveDeadUnits()
  {
    int write = 0;
    int count = units.Count;
    for (int i = 0; i < count; i++)
    {
      var u = units[i];
      if (u.Dead && u.Hero == null)
      {
        if (u.Team == Team.Players) playerSide.Remove(u);
        Release(u);
        continue;
      }
      if (write != i) units.Swap(write, i);
      write++;
    }
    units.Truncate(write);
  }

  // ---- Effects ----

  internal Effect StartEffect(CastContext from, float duration, float interval, Action<Effect>? onTick, Action<Effect>? onEnd)
  {
    var e = effectPool.Count > 0 ? effectPool.Pop() : new Effect();
    e.CopyFrom(from);
    e.Id = nextEffectId++;
    e.Alive = true;
    e.TimeLeft = duration;
    e.Interval = interval;
    e.Timer = 0f;
    e.TickCount = 0;
    e.SurvivesCaster = false;
    e.OnTick = onTick;
    e.OnEnd = onEnd;
    e.HitIds.Clear();
    e.IntA = e.IntB = 0;
    e.FloatA = e.FloatB = 0f;
    e.VecA = Vector2.Zero;
    e.IsDash = false;
    e.DashData = default;
    effects.Add(e);
    return e;
  }

  private void UpdateEffects(float dt)
  {
    for (int i = 0; i < effects.Count; i++)
    {
      var e = effects[i];
      if (!e.Alive) continue;
      if (!e.SurvivesCaster && !e.CasterAlive)
      {
        e.Alive = false;
        continue;
      }
      if (e.IsDash) TickDash(e);
      else if (e.OnTick != null)
      {
        e.Timer -= dt;
        while (e.Timer <= 0f && e.Alive && e.TimeLeft > 0f)
        {
          e.OnTick(e);
          e.TickCount++;
          if (e.Interval <= 0f)
          {
            e.Timer = 0f;
            break;
          }
          e.Timer += e.Interval;
        }
      }
      e.TimeLeft -= dt;
      if (e.TimeLeft <= 0f && e.Alive)
      {
        e.Alive = false;
        e.OnEnd?.Invoke(e);
      }
    }
    int write = 0;
    for (int i = 0; i < effects.Count; i++)
    {
      var e = effects[i];
      if (e.Alive) effects[write++] = e;
      else effectPool.Push(e);
    }
    effects.RemoveRange(write, effects.Count - write);
  }

  internal Effect StartDash(CastContext c, Vector2 dir, float distance, float speed, in DashSpec spec)
  {
    var u = c.Caster;
    dir = MathX.SafeNormalize(dir, u.Facing);
    speed = MathF.Max(100f, speed);
    // Rooted units (e.g. an enemy rooted during its charge telegraph) dash nowhere.
    if (u.Has(StatusType.Root)) distance = 0f;
    float duration = MathF.Max(SimConst.TickSeconds, distance / speed);
    u.ForcedVel = distance > 0f ? dir * speed : Vector2.Zero;
    u.ForcedTime = duration;
    u.ForcedIsDash = true;
    u.Facing = dir;
    if (spec.Invulnerable) ApplyStatus(u, StatusType.Invulnerable, duration + 0.05f, 1f, u.Id);
    var e = StartEffect(c, duration + SimConst.TickSeconds, 0f, null, null);
    e.IsDash = true;
    e.DashData = spec;
    e.OnEnd = spec.OnEnd;
    e.Dir = dir;
    Emit(new SimEvent { Type = SimEventType.Dash, Source = u.Id, Pos = u.Position + dir * distance });
    return e;
  }

  private void TickDash(Effect e)
  {
    var u = e.Caster;
    ref readonly var spec = ref e.DashData;
    if (spec.HasHit)
    {
      int mark = scratch.Count;
      float reach = u.Radius + spec.HitReach;
      grid.Query(u.Position, reach, scratch);
      for (int i = mark; i < scratch.Count; i++)
      {
        var t = scratch[i];
        if (t.Team == u.Team || !t.Targetable || e.HitIds.Contains(t.Id)) continue;
        float r = reach + t.Radius;
        if (Vector2.DistanceSquared(t.Position, u.Position) > r * r) continue;
        e.HitIds.Add(t.Id);
        var hit = spec.Hit;
        hit.KnockOrigin = u.Position;
        hit.KnockDir = e.Dir;
        ApplyHit(t, in hit, u);
      }
      scratch.Truncate(mark);
    }
    spec.OnTick?.Invoke(e);
    // Ends when the forced movement is over (arrived, or blocked by a wall).
    if (u.ForcedTime <= 0f || !u.ForcedIsDash) e.TimeLeft = 0f;
  }

  public void Teleport(Unit u, Vector2 position)
  {
    if (!MathX.IsFinite(position)) return;
    u.Position = Room.NearestFree(position, u.Radius);
    u.ForcedTime = 0f;
  }

  /// <summary>Applies <paramref name="hit"/> to every hostile unit in a shape. Returns the number hit.</summary>
  public int HitShape(ZoneShape shape, Vector2 pos, Vector2 dir, float radius, float inner, float length, float width, float halfAngle, in HitSpec hit, Unit? source, List<int>? exclude)
  {
    dir = MathX.SafeNormalize(dir, Vector2.UnitX);
    float extent = ZoneGeometry.Extent(shape, radius, length, width);
    var center = shape == ZoneShape.Line ? pos + dir * (length * 0.5f) : pos;
    int mark = scratch.Count;
    grid.Query(center, shape == ZoneShape.Line ? extent * 0.5f + width : extent, scratch);
    int hits = 0;
    for (int i = mark; i < scratch.Count; i++)
    {
      var u = scratch[i];
      if (u.Team == hit.SourceTeam || !u.Targetable) continue;
      if (exclude != null && exclude.Contains(u.Id)) continue;
      if (!ZoneGeometry.Contains(shape, pos, dir, radius, inner, length, width, halfAngle, u.Position, u.Radius)) continue;
      ApplyHit(u, in hit, source);
      hits++;
    }
    scratch.Truncate(mark);
    return hits;
  }

  /// <summary>A hash of the world state, for determinism tests.</summary>
  public ulong StateHash()
  {
    ulong h = 1469598103934665603UL;
    void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
    Mix((ulong)Tick);
    Mix(Rng.StateHash);
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      Mix((ulong)u.Id);
      Mix(BitConverter.SingleToUInt32Bits(u.Position.X));
      Mix(BitConverter.SingleToUInt32Bits(u.Position.Y));
      Mix(BitConverter.SingleToUInt32Bits(u.Hp));
    }
    Mix((ulong)projectiles.Count);
    Mix((ulong)zones.Count);
    return h;
  }
}
