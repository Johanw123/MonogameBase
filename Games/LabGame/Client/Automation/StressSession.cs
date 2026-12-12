using System;
using System.Collections.Generic;
using NVector2 = System.Numerics.Vector2;

namespace LabGame.Client.Automation;

/// <summary>
/// A made-up horde for measuring the client (--stress, ?stress=): thousands of weak melee
/// enemies pouring in from the room's edges and pressing around one to four heroes, the heroes
/// firing volleys outward, a few captains and elites in the crowd (one winding up a telegraph),
/// a friendly zone under the heroes, statuses, and a steady stream of hits and deaths (the dead
/// come back at the edges under new ids). All of it is generated here, cheaply, so the frame
/// time is the client's; the scene's own cost shows as "simulation" in the report.
/// </summary>
public sealed class StressSession : ISession
{
  /// <summary>Horde enemies' ids start here (as in the simulation).</summary>
  private static readonly int FodderIdBase = SimConst.FodderIdBase;
  private const float GoldenAngle = 2.3999632f;

  private readonly Random random;
  private readonly RunView view = new();
  private Snapshot previous = new();
  private Snapshot current = new();
  private readonly List<SimEvent> events = new();
  private readonly float width, height;
  private readonly NVector2 center;
  private readonly int heroCount;
  private readonly int crowdStart, crowdCount;
  /// <summary>Per crowd member: its place in the press around its hero (offset from the hero), and its pace.</summary>
  private readonly NVector2[] slot;
  private readonly float[] speed;
  private readonly int[] heroOf;
  private readonly NVector2[] projectileVelocity;
  private readonly NVector2[] projectileOrigin;
  private readonly int[] fodderDefs;
  private readonly int deathsPerTick;
  /// <summary>Horde ids, as in the simulation: base + slot, a slot reused only well after its enemy died.</summary>
  private int nextFodderSlot;
  private int fodderSlots = 1;
  /// <summary>Projectile ids count up from 1 as in the simulation (whose ids restart every room).</summary>
  private int nextProjectileId = 1;
  private double accumulator;
  private int tick;

  public StressSession(int units, int projectiles, int heroes, int seed)
  {
    random = new Random(seed);
    heroCount = Math.Clamp(heroes, 1, 4);
    var layouts = new List<RoomLayoutDef>();
    Content.CombatLayouts(layouts);
    // The biggest combat room: thousands need the space.
    var layout = layouts.Count > 0 ? layouts[0] : Content.Layouts.All[0];
    foreach (var candidate in layouts)
      if (candidate.Width * candidate.Height > layout.Width * layout.Height) layout = candidate;
    width = layout.Width;
    height = layout.Height;
    center = new NVector2(width * 0.5f, height * 0.5f);
    view.Version = 1;
    view.Phase = RunPhase.Combat;
    view.RoomKind = RoomKind.Combat;
    view.Act = 1;
    view.RoomInAct = 1;
    view.RoomNumber = 1;
    view.LayoutId = layout.Id;
    var encounters = new List<EncounterDef>();
    Content.EncountersFor(RoomKind.Combat, 1, encounters);
    view.EncounterId = encounters.Count > 0 ? encounters[0].Id : -1;

    // Horde looks: the content's own horde enemies if it has any, else its small melee ones
    // dressed as a horde (the renderer only needs a definition's colour, shape and size).
    var defs = new List<int>();
    foreach (var e in Content.Enemies.All)
      if (e.Rank == UnitRank.Fodder) defs.Add(e.Id);
    if (defs.Count == 0)
      foreach (var e in Content.Enemies.All)
        if (e.Rank == UnitRank.Trash && e.Radius <= SimConst.MaxFodderRadius && e.Radius >= SimConst.MinFodderRadius) defs.Add(e.Id);
    if (defs.Count == 0) defs.Add(Content.Enemies.All[0].Id);
    fodderDefs = defs.ToArray();

    var s = current;
    s.Clear();
    s.Phase = RunPhase.Combat;
    s.RoomKind = RoomKind.Combat;
    for (int h = 0; h < heroCount; h++)
    {
      var hero = Content.Heroes.All[h % Content.Heroes.All.Count];
      var player = new PlayerView { PlayerId = h, Name = h == 0 ? "Player" : $"Ally {h}", HeroUnitId = 1 + h };
      player.Build.HeroId = hero.Id;
      view.Players.Add(player);
      ref var u = ref s.AddUnit();
      u = new UnitState { Id = 1 + h, DefId = hero.Id, Kind = UnitKind.Hero, Team = Team.Players, Rank = UnitRank.Hero, Position = HeroHome(h, 0f), Hp = 600, MaxHp = 900, Radius = hero.Radius, OwnerPlayer = h };
      ref var hs = ref s.AddHero();
      hs = new HeroState { PlayerId = h, UnitId = 1 + h, Life = HeroLife.Alive, MoveSpeed = 320f };
    }

    // Leaders in the crowd: captains (one winds up a telegraph) and elites.
    int leaders = Math.Clamp(units / 400, 1, 10);
    var captains = new List<EnemyDef>();
    var normals = new List<EnemyDef>();
    foreach (var e in Content.Enemies.All)
    {
      if (e.Rank == UnitRank.Captain) captains.Add(e);
      else if (e.Rank == UnitRank.Trash) normals.Add(e);
    }
    for (int i = 0; i < leaders; i++)
    {
      bool captain = i % 2 == 0 && captains.Count > 0;
      var def = captain ? captains[i / 2 % captains.Count] : normals[i % Math.Max(1, normals.Count)];
      float angle = i * 2.1f + 0.4f;
      float distance = 260f + 90f * i;
      ref var u = ref s.AddUnit();
      u = new UnitState
      {
        Id = 100 + i, DefId = def.Id, Kind = UnitKind.Enemy, Team = Team.Enemies, Rank = def.Rank,
        Position = HeroHome(i % heroCount, 0f) + new NVector2(MathF.Cos(angle), MathF.Sin(angle)) * distance,
        Hp = def.MaxHp * 0.8f, MaxHp = def.MaxHp, Radius = def.Radius,
        Affixes = captain ? EliteAffix.None : (EliteAffix)(1 << (i % 8)),
        Statuses = captain ? StatusFlags.None : StatusFlags.Elite,
        Action = captain && i == 0 ? UnitAction.Casting : UnitAction.Moving,
      };
    }

    // The horde.
    crowdStart = s.UnitCount;
    crowdCount = units;
    slot = new NVector2[units];
    speed = new float[units];
    heroOf = new int[units];
    fodderSlots = Math.Max(1, units * 2);
    var perHero = new int[heroCount];
    // One spacing for every kind (the average body), so kinds mix instead of sorting into rings.
    float spacing = 0f;
    foreach (int id in fodderDefs) spacing += Content.Enemies.Get(id)!.Radius * 2.05f;
    spacing /= fodderDefs.Length;
    for (int i = 0; i < units; i++)
    {
      int h = i % heroCount;
      heroOf[i] = h;
      int k = perHero[h]++;
      var def = Content.Enemies.Get(fodderDefs[random.Next(fodderDefs.Length)])!;
      // Vogel's spiral: an even disc of places, packed about one body apart, loosened so it does not read as a pattern.
      float r = 70f + spacing / MathF.Sqrt(MathF.PI) * MathF.Sqrt(k) * 1.04f;
      float a = k * GoldenAngle;
      slot[i] = new NVector2(MathF.Cos(a), MathF.Sin(a)) * r + RandomDirection() * spacing * 0.45f * (float)random.NextDouble();
      speed[i] = 170f + 70f * (float)random.NextDouble();
      // Start loosely around the press, so it closes in during the first seconds.
      var start = HeroHome(h, 0f) + slot[i] * (1.5f + 0.4f * (float)random.NextDouble()) + RandomDirection() * 80f;
      start = NVector2.Clamp(start, new NVector2(120f, 120f), new NVector2(width - 120f, height - 120f));
      ref var u = ref s.AddUnit();
      u = NewFodder(def, start);
    }
    s.EnemiesRemaining = units + leaders;
    deathsPerTick = Math.Clamp(units / 400, 1, 12);

    // Volleys: each hero fires outward on a turning spray; spent shots come back with new ids.
    projectileVelocity = new NVector2[projectiles];
    projectileOrigin = new NVector2[projectiles];
    for (int i = 0; i < projectiles; i++)
    {
      ref var p = ref s.AddProjectile();
      p = default;
      Fire(ref p, i, i % heroCount, (float)random.NextDouble());
    }

    // The captain's telegraph in the middle of the crowd, and a friendly zone under the heroes.
    ref var telegraph = ref s.AddZone();
    telegraph = new ZoneState
    {
      Id = 20_000, Shape = ZoneShape.Circle, Visual = ZoneVisual.Telegraph, Team = Team.Enemies, Telegraph = true,
      Position = HeroHome(0, 0f) + new NVector2(330f, 140f), Radius = 230f,
      TotalDelay = 2.4f, TimeToTrigger = 2.4f, DurationLeft = 0.2f, AbilityId = -1,
    };
    ref var cone = ref s.AddZone();
    cone = new ZoneState
    {
      Id = 20_001, Shape = ZoneShape.Cone, Visual = ZoneVisual.Telegraph, Team = Team.Enemies, Telegraph = true,
      Position = HeroHome(0, 0f) + new NVector2(-420f, -260f), Angle = 0.55f, Radius = 520f, HalfAngle = 0.45f,
      TotalDelay = 3.1f, TimeToTrigger = 3.1f, DurationLeft = 0.2f, AbilityId = -1,
    };
    ref var friendly = ref s.AddZone();
    friendly = new ZoneState
    {
      Id = 20_002, Shape = ZoneShape.Circle, Visual = ZoneVisual.HealingGround, Team = Team.Players,
      Position = HeroHome(0, 0f), Radius = 320f, DurationLeft = 1000f, AbilityId = -1,
    };
    previous.CopyFrom(current);
  }

  private UnitState NewFodder(EnemyDef def, NVector2 at) => new()
  {
    Id = FodderIdBase + NextFodderSlot(),
    DefId = def.Id,
    Kind = UnitKind.Enemy,
    Team = Team.Enemies,
    Rank = UnitRank.Fodder,
    Position = at,
    Hp = def.MaxHp,
    MaxHp = def.MaxHp,
    Radius = def.Radius,
    Action = UnitAction.Moving,
    // A sprinkle of statuses, as abilities would leave on a crowd.
    Statuses = random.Next(100) switch
    {
      < 6 => StatusFlags.Chill,
      < 10 => StatusFlags.Burn,
      < 12 => StatusFlags.Stun,
      _ => StatusFlags.None,
    },
  };

  private int NextFodderSlot()
  {
    int slot = nextFodderSlot;
    nextFodderSlot = (nextFodderSlot + 1) % fodderSlots;
    return slot;
  }

  /// <summary>Where hero <paramref name="h"/> stands at time <paramref name="t"/>: a slow circle, the four apart.</summary>
  private NVector2 HeroHome(int h, float t)
  {
    var spot = center;
    if (heroCount > 1)
    {
      float a = h * MathF.Tau / heroCount + 0.6f;
      spot += new NVector2(MathF.Cos(a), MathF.Sin(a)) * 260f;
    }
    float w = t * 0.25f + h;
    return spot + new NVector2(MathF.Cos(w), MathF.Sin(w)) * 120f;
  }

  private void Fire(ref ProjectileState p, int i, int hero, float phase)
  {
    var visuals = HeroVisuals;
    float angle = (float)(random.NextDouble() * MathF.Tau);
    var origin = HeroHome(hero, tick * SimConst.TickSeconds);
    var dir = new NVector2(MathF.Cos(angle), MathF.Sin(angle));
    p.Id = nextProjectileId++;
    if (nextProjectileId >= 900_000) nextProjectileId = 1;
    p.Team = Team.Players;
    p.Visual = visuals[(i + hero) % visuals.Length];
    p.AbilityId = -1;
    p.Radius = p.Visual == ProjectileVisual.FlameWave ? 60f : 12f;
    p.Angle = angle;
    p.Position = origin + dir * (60f + phase * 1100f);
    projectileVelocity[i] = dir * 950f;
    projectileOrigin[i] = origin;
  }

  private static readonly ProjectileVisual[] HeroVisuals =
  {
    ProjectileVisual.Arrow, ProjectileVisual.Bolt, ProjectileVisual.Orb, ProjectileVisual.Shard,
    ProjectileVisual.Fireball, ProjectileVisual.Lightning, ProjectileVisual.IceShard, ProjectileVisual.Spirit,
  };

  private NVector2 RandomPoint()
  {
    // On the room's edge, where a horde pours in.
    float t = (float)random.NextDouble();
    return random.Next(4) switch
    {
      0 => new NVector2(120f + t * (width - 240f), 120f),
      1 => new NVector2(120f + t * (width - 240f), height - 120f),
      2 => new NVector2(120f, 120f + t * (height - 240f)),
      _ => new NVector2(width - 120f, 120f + t * (height - 240f)),
    };
  }

  private NVector2 RandomDirection()
  {
    float a = (float)(random.NextDouble() * Math.Tau);
    return new NVector2(MathF.Cos(a), MathF.Sin(a));
  }

  public int LocalPlayerId => 0;
  public Snapshot PreviousSnapshot => previous;
  public Snapshot CurrentSnapshot => current;
  public float InterpolationAlpha { get; private set; }
  public RunView RunView => view;

  public void SetLocalInput(in PlayerInput input) { }
  public void SendCommand(in PlayerCommand command) { }

  public void Update(float dt)
  {
    accumulator += Math.Min(dt, 0.25f);
    while (accumulator >= SimConst.TickSeconds)
    {
      accumulator -= SimConst.TickSeconds;
      Step();
    }
    InterpolationAlpha = (float)(accumulator / SimConst.TickSeconds);
  }

  private void Step()
  {
    (previous, current) = (current, previous);
    current.CopyFrom(previous);
    current.Tick = ++tick;
    current.RoomTime = tick * SimConst.TickSeconds;
    float dt = SimConst.TickSeconds;
    float now = tick * dt;
    Span<NVector2> heroAt = stackalloc NVector2[4];
    for (int h = 0; h < heroCount; h++)
    {
      ref var hero = ref current.Units[h];
      var at = HeroHome(h, now);
      var step = at - hero.Position;
      hero.Position = at;
      if (step.LengthSquared() > 1e-4f) hero.Facing = MathF.Atan2(step.Y, step.X);
      hero.Action = UnitAction.Moving;
      heroAt[h] = at;
    }
    // Leaders drift with the press.
    for (int i = heroCount; i < crowdStart; i++)
    {
      ref var u = ref current.Units[i];
      var toward = heroAt[(i - heroCount) % heroCount] - u.Position;
      float d = toward.Length();
      if (d > 300f) u.Position += toward / d * 90f * dt;
      u.Facing = MathF.Atan2(toward.Y, toward.X);
      u.ActionProgress = now * 0.4f % 1f;
    }
    // The horde walks to its places around its hero and faces it.
    for (int i = 0; i < crowdCount; i++)
    {
      ref var u = ref current.Units[crowdStart + i];
      var hero = heroAt[heroOf[i]];
      var goal = hero + slot[i];
      var toGoal = goal - u.Position;
      float d = toGoal.Length();
      if (u.Has(StatusFlags.Stun)) continue;
      float pace = speed[i] * (u.Has(StatusFlags.Chill) ? 0.6f : 1f) * dt;
      if (d > 3f) u.Position += toGoal * (MathF.Min(pace, d) / d);
      var toHero = hero - u.Position;
      u.Facing = MathF.Atan2(toHero.Y, toHero.X);
    }
    // Volleys.
    for (int i = 0; i < current.ProjectileCount; i++)
    {
      ref var p = ref current.Projectiles[i];
      p.Position += projectileVelocity[i] * dt;
      if (NVector2.DistanceSquared(p.Position, projectileOrigin[i]) > 1300f * 1300f
          || p.Position.X < 0f || p.Position.X > width || p.Position.Y < 0f || p.Position.Y > height)
        Fire(ref p, i, i % heroCount, 0f);
    }
    for (int i = 0; i < current.ZoneCount; i++)
    {
      ref var z = ref current.Zones[i];
      if (z.TotalDelay > 0f) z.TimeToTrigger = z.TotalDelay - (now % z.TotalDelay);
      if (z.Team == Team.Players) z.Position = heroAt[0];
    }
    // Hits on the crowd (some crits, some burns), and deaths near the heroes.
    if (crowdCount == 0) return;
    for (int k = 0; k < 24; k++)
    {
      int i = random.Next(Math.Min(crowdCount, 600 * heroCount));
      ref var u = ref current.Units[crowdStart + i];
      events.Add(new SimEvent
      {
        Type = SimEventType.Damage,
        Sub = (byte)random.Next(0, 5),
        Flags = k % 9 == 0 ? SimEventFlags.Crit : k % 5 == 0 ? SimEventFlags.DoT : SimEventFlags.None,
        Source = 1 + heroOf[i],
        Target = u.Id,
        Amount = k == 0 && tick % 30 == 0 ? 400f : 8f + random.Next(0, 30),
        Pos = u.Position,
        Tick = tick,
      });
    }
    for (int k = 0; k < deathsPerTick; k++)
    {
      int i = random.Next(Math.Min(crowdCount, 400 * heroCount));
      ref var u = ref current.Units[crowdStart + i];
      events.Add(new SimEvent { Type = SimEventType.Death, Source = 1 + heroOf[i], Target = u.Id, Pos = u.Position, Tick = tick });
      // Back at the edge, as a new enemy.
      var def = Content.Enemies.Get(u.DefId)!;
      u = NewFodder(def, RandomPoint());
    }
    if (tick % 15 == 0) events.Add(new SimEvent { Type = SimEventType.Heal, Target = 1, Amount = 25f, Pos = current.Units[0].Position, Tick = tick });
  }

  public int DrainEvents(List<SimEvent> into)
  {
    int n = events.Count;
    into.AddRange(events);
    events.Clear();
    return n;
  }
}

/// <summary>Wraps <see cref="StressSession"/> for the game screen.</summary>
public sealed class StressClientSession : ClientSession
{
  public StressClientSession(int units, int projectiles, int heroes) => Session = new StressSession(units, projectiles, heroes, 1234);
  public override ISession Session { get; }
  public override string Label => "Stress test";
}
