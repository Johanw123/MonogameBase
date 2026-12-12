using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Encounters with a unique hook. Every hook exists once per act (<see cref="EncounterDef.MinAct"/> =
/// <see cref="EncounterDef.MaxAct"/>) so its horde and door roster use that act's crowd
/// (<see cref="ActPools"/>). Act-1 variants keep the plain key ("holdout"); later acts append the act ("holdout2").
/// </summary>
public static class HookEncounters
{
  public static EncounterDef Holdout = null!;
  public static EncounterDef BurningFloor = null!;
  public static EncounterDef Hoard = null!;
  public static EncounterDef Sigil = null!;
  public static EncounterDef Ward = null!;
  public static EncounterDef Beams = null!;
  public static EncounterDef Pursuer = null!;
  public static EncounterDef Carriers = null!;
  public static EncounterDef Closing = null!;

  /// <summary>Door weight of a hook encounter (a standard encounter weighs 1).</summary>
  public const float HookWeight = 0.5f;

  public static string KeyFor(string key, int act) => act <= 1 ? key : key + act;

  internal static void Register()
  {
    for (int act = 1; act <= SimConst.Acts; act++) RegisterAct(act);
  }

  private static void RegisterAct(int act)
  {
    var p = ActPools.For(act);
    var f = p.Fodder;

    // The stream outlasts the timer: the room ends when time runs out, not when the crowd does.
    var e = Make("holdout", "Hold the Line", act, $"Survive {HoldoutHook.Duration:0} seconds while the crowd keeps coming, faster and faster.", static () => new HoldoutHook());
    e.Horde = ActPools.Curve(act, size: 1.7f, pace: 1.25f, alive: 1.2f).MixedCrowd(p).Special(p.Special(0), 0.5f);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) Holdout = e;

    e = Make("burningfloor", "Burning Floor", act, "Sheets of fire sweep the floor every few seconds while the crowd comes on.", static () => new HazardHook());
    // Hazard rooms carry a lighter crowd: dodging the floor has to stay possible inside it.
    e.Horde = ActPools.Curve(act, size: 0.7f).MixedCrowd(p).Special(p.Special(1), 0.4f);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) BurningFloor = e;

    e = Make("hoard", "Gilded Hoard", act, $"Gold-laden hoarders flee through a thin crowd: catch them within {TreasureHook.Duration:0} seconds for extra gold.", static () => new TreasureHook(), 0.35f);
    e.AllowElite = false;
    e.Horde = ActPools.Curve(act, size: 0.6f, alive: 0.8f).Add(f.Walker, 5f).Add(f.Swarmer, 3f);
    e.Layouts = p.Layouts;
    e.ExtraRoster.Add(new RosterEntry(HookEnemies.Hoarder, TreasureHook.Hoarders));
    Content.AddEncounter(e);
    if (act == 1) Hoard = e;

    e = Make("sigil", "Hold the Sigil", act, "Stand on the sigil until it is charged while the crowd closes in. Enemies on it slow it down; leave it and it fades.", static () => new SigilHook());
    e.Horde = ActPools.Curve(act, size: 1.25f).MixedCrowd(p);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) Sigil = e;

    e = Make("wardstone", "Guard the Wardstone", act, "The crowd goes for the wardstone unless you are in its way. Lose it and you lose the room's reward.", static () => new WardstoneHook());
    // A thinner crowd than a plain room: the stone is the point, and the crowd has two targets.
    e.Horde = ActPools.Curve(act, size: 0.7f, alive: 0.8f).MixedCrowd(p).Special(p.Special(0), 0.6f);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) Ward = e;

    e = Make("beams", "Sweeping Beams", act, "Two crossing beams of light sweep the room every few seconds while the crowd comes on.", static () => new BeamsHook());
    e.Horde = ActPools.Curve(act, size: 0.7f, alive: 0.9f).MixedCrowd(p);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) Beams = e;

    e = Make("revenant", "The Revenant", act, "A revenant hunts you through the crowd, faster as time passes. Killing it only buys time; clear the room to be rid of it.", static () => new RevenantHook());
    e.Horde = ActPools.Curve(act, size: 0.9f).MixedCrowd(p);
    e.Layouts = p.Layouts;
    e.ExtraRoster.Add(new RosterEntry(HookEnemies.Revenant, 1));
    Content.AddEncounter(e);
    if (act == 1) Pursuer = e;

    e = Make("carriers", "Powder Run", act, "Powder carriers march on the gate inside the crowd. Each one that arrives blows it open and lets more of the crowd through.", static () => new CarrierHook());
    e.Horde = ActPools.Curve(act, size: 0.6f, alive: 0.8f).Add(f.Walker, 5f).Add(f.Swarmer, 2f).Add(f.Bruiser, 0.5f, from: 0.3f);
    e.Layouts = p.Layouts;
    e.ExtraRoster.Add(new RosterEntry(HookEnemies.PowderCarrier, CarrierHook.MaxCarriers));
    Content.AddEncounter(e);
    if (act == 1) Carriers = e;

    e = Make("closing", "Closing Ring", act, "A ring of fire closes in from the walls while the crowd pours in. Finish it before there is no room left.", static () => new ClosingRingHook());
    e.Horde = ActPools.Curve(act, size: 0.7f, alive: 0.9f).MixedCrowd(p).Special(p.Captain(act), 0.7f);
    e.Layouts = p.Layouts;
    Content.AddEncounter(e);
    if (act == 1) Closing = e;
  }

  private static EncounterDef Make(string key, string name, int act, string description, Func<EncounterHook> hook, float weight = HookWeight) =>
    new(KeyFor(key, act), name) { Description = description, MinAct = act, MaxAct = act, Hook = hook, Weight = weight };

  /// <summary>The horde stream runs past <see cref="Duration"/> seconds; the room clears (the rest vanish) when time runs out.</summary>
  public sealed class HoldoutHook : EncounterHook
  {
    public const float Duration = 45f;
    private bool finished;

    public override string ObjectiveLabel => "Survive";

    public override void OnTick(RoomContext room, float dt)
    {
      if (finished) return;
      if (room.Elapsed >= Duration)
      {
        finished = true;
        room.KillAllEnemies();
      }
    }

    public override bool? IsComplete(RoomContext room) => finished;

    public override float Objective(RoomContext room) => MathF.Max(0f, Duration - room.Elapsed);
  }

  /// <summary>Every few seconds a telegraphed fire pattern covers part of the floor.</summary>
  public sealed class HazardHook : EncounterHook
  {
    public const float Interval = 4.5f;
    public const float Warning = 1.6f;
    public const float Damage = 45f;
    private float timer = 3f;
    private int pattern;

    public override void OnTick(RoomContext room, float dt)
    {
      timer -= dt;
      if (timer > 0f) return;
      timer = Interval;
      var geo = room.Room;
      bool shift = (pattern / 3) % 2 == 1;
      switch (pattern++ % 3)
      {
        case 0:
        {
          // Horizontal bands with gaps between them.
          const float band = 180f;
          for (float y = shift ? band * 1.5f : band * 0.5f; y < geo.Height; y += band * 2f)
            room.SpawnZone(Band(room, new Vector2(0f, y), Vector2.UnitX, geo.Width, band));
          break;
        }
        case 1:
        {
          const float band = 200f;
          for (float x = shift ? band * 1.5f : band * 0.5f; x < geo.Width; x += band * 2f)
            room.SpawnZone(Band(room, new Vector2(x, 0f), Vector2.UnitY, geo.Height, band));
          break;
        }
        default:
        {
          var heroes = room.Heroes;
          for (int hi = 0; hi < heroes.Count; hi++)
          {
            var hero = heroes[hi];
            if (hero.Dead) continue;
            room.SpawnZone(room.MakeHazard(ZoneShape.Circle, hero.Position, Vector2.UnitX, 210f, Warning, Damage));
            for (int i = 0; i < 3; i++)
            {
              var at = geo.ClampToBounds(hero.Position + room.Rng.InsideCircle(700f), 100f);
              room.SpawnZone(room.MakeHazard(ZoneShape.Circle, at, Vector2.UnitX, 210f, Warning, Damage));
            }
          }
          break;
        }
      }
    }

    private static ZoneSpec Band(RoomContext room, Vector2 start, Vector2 dir, float length, float width)
    {
      var z = room.MakeHazard(ZoneShape.Line, start, dir, 0f, Warning, Damage);
      z.Length = length;
      z.Width = width;
      return z;
    }
  }

  /// <summary>
  /// Treasure room: <see cref="Hoarders"/> hoarders run from the party. Each one caught pays
  /// <see cref="GoldPerHoarder"/> to every player; after <see cref="Duration"/> seconds the rest
  /// escape. The crowd still has to be beaten.
  /// </summary>
  public sealed class TreasureHook : EncounterHook
  {
    public const float Duration = 30f;
    public const int Hoarders = 4;
    private readonly int[] hoarders = new int[Hoarders];
    public bool Escaped { get; private set; }
    public int Caught { get; private set; }

    public static int GoldPerHoarder(int act) => 10 + 6 * act;

    public override string ObjectiveLabel => "Escape in";

    public override void OnStart(RoomContext room)
    {
      for (int i = 0; i < Hoarders; i++)
        hoarders[i] = room.SpawnNow(HookEnemies.Hoarder, room.RandomOpenPoint(350f, 800f), applyRoomAffixes: false).Id;
    }

    public override void OnEnemyDeath(RoomContext room, Unit enemy)
    {
      if (Escaped || Array.IndexOf(hoarders, enemy.Id) < 0) return;
      Caught++;
      room.AddBonusGold(GoldPerHoarder(room.Act));
    }

    public override void OnTick(RoomContext room, float dt)
    {
      if (Escaped || room.Elapsed < Duration) return;
      Escaped = true;
      foreach (int id in hoarders)
      {
        var u = room.World.GetUnit(id);
        if (u != null) room.Vanish(u);
      }
    }

    public override float Objective(RoomContext room) => Escaped || Caught >= Hoarders ? 0f : MathF.Max(0f, Duration - room.Elapsed);
  }

  /// <summary>
  /// Hold the ground: a sigil charges while a hero stands in it (at <see cref="ContestedRate"/>
  /// while an enemy is also inside) and fades when nobody is. Enemies rally on it. When it is
  /// full the room is won; at <see cref="Deadline"/> it ends anyway and the reward is lost.
  /// Objective: percent charged.
  /// </summary>
  public sealed class SigilHook : EncounterHook
  {
    public const float Radius = 300f, FillSeconds = 30f, Deadline = 80f, ContestedRate = 0.6f, DrainPerSecond = 0.01f;
    public Vector2 Point { get; private set; }
    public float Progress { get; private set; }
    public bool Done { get; private set; }
    public bool Failed { get; private set; }
    private int markerId;

    public override string ObjectiveLabel => "Sigil charged";

    public override void OnStart(RoomContext room)
    {
      Point = room.Room.NearestFree(room.Room.Center, 80f);
      markerId = room.SpawnZone(room.MakeMarker(ZoneShape.Circle, Point, Radius, ZoneVisual.ObjectiveArea, Team.Players, 100000f)).Id;
      room.SetRally(Point, Radius * 0.8f);
    }

    public override void OnTick(RoomContext room, float dt)
    {
      if (Done) return;
      int heroes = room.CountHeroesIn(Point, Radius);
      int enemies = room.CountEnemiesIn(Point, Radius);
      if (heroes > 0) Progress += dt / FillSeconds * (enemies > 0 ? ContestedRate : 1f);
      else Progress -= DrainPerSecond * dt;
      Progress = Math.Clamp(Progress, 0f, 1f);
      if (Progress >= 1f || room.Elapsed >= Deadline)
      {
        Done = true;
        Failed = Progress < 1f;
        if (Failed) room.ForfeitReward();
        room.ClearRally();
        room.RemoveZone(markerId);
        room.KillAllEnemies();
      }
    }

    public override bool? IsComplete(RoomContext room) => Done;

    public override float Objective(RoomContext room) => MathF.Floor(Progress * 100f);

    public override void OnFinish(RoomContext room) => room.RemoveZone(markerId);
  }

  /// <summary>
  /// Protect the relic: a friendly wardstone in the middle that the crowd goes for (unless a hero
  /// is in its way: within <see cref="PeelRange"/>). The room is the horde as usual; if the stone
  /// breaks the room plays on but its reward is lost. Objective: the stone's health in percent.
  /// </summary>
  public sealed class WardstoneHook : EncounterHook
  {
    public const float BaseHp = 2400f, HpPerExtraPlayer = 0.6f, PeelRange = 300f;
    /// <summary>About how long the crowd keeps arriving (the horde decides; bots use this to know how long to hold by the stone).</summary>
    public const float SpawnFor = 60f;
    public int StoneId { get; private set; }
    public bool Lost { get; private set; }
    /// <summary>The whole crowd has come (the rest just has to be beaten).</summary>
    public bool SpawningOver { get; private set; }

    public override string ObjectiveLabel => "Wardstone";

    public override void OnStart(RoomContext room)
    {
      var def = HookEnemies.Wardstone;
      var stone = room.SpawnFriendly(def, room.Room.NearestFree(room.Room.Center, def.Radius));
      stone.MaxHp = stone.Hp = BaseHp * EnemyScaling.ActDamage(room.Act) * (1f + HpPerExtraPlayer * (room.PlayerCount - 1));
      StoneId = stone.Id;
      room.SetPriorityTarget(stone, PeelRange);
    }

    public override void OnTick(RoomContext room, float dt)
    {
      var stone = room.World.GetUnit(StoneId);
      if (!Lost && (stone == null || stone.Dead))
      {
        Lost = true;
        room.ForfeitReward();
        room.SetPriorityTarget(null);
      }
      SpawningOver = room.HordeSpawned >= room.HordeTotal;
    }

    public override float Objective(RoomContext room)
    {
      var stone = room.World.GetUnit(StoneId);
      return stone == null || stone.Dead ? 0f : MathF.Ceiling(100f * stone.Hp / stone.MaxHp);
    }

    public override void OnFinish(RoomContext room)
    {
      var stone = room.World.GetUnit(StoneId);
      if (stone != null) room.Vanish(stone);
    }
  }

  /// <summary>
  /// Two crossing beams are marked through a point near the middle, switch on and turn slowly
  /// for <see cref="Active"/> seconds, then rest. Cross a beam quickly or stay ahead of it.
  /// </summary>
  public sealed class BeamsHook : EncounterHook
  {
    public const int Count = 2;
    public const float Cycle = 12f, Warning = 1.6f, Active = 7f, Turn = 0.22f, Width = 90f, Dps = 30f;
    private readonly int[] ids = new int[Count];
    private float timer = 3f, spin, length;
    private Vector2 pivot;

    public override void OnTick(RoomContext room, float dt)
    {
      timer -= dt;
      if (timer <= 0f)
      {
        timer = Cycle;
        Fire(room);
      }
      for (int i = 0; i < Count; i++)
      {
        var z = room.FindZone(ids[i]);
        if (z == null || !z.Triggered) continue;
        var dir = MathX.Rotate(z.Direction, spin * dt);
        z.Direction = dir;
        z.Position = pivot - dir * (length * 0.5f);
      }
    }

    private void Fire(RoomContext room)
    {
      var geo = room.Room;
      pivot = geo.Center + room.Rng.InsideCircle(300f);
      length = MathF.Sqrt(geo.Width * geo.Width + geo.Height * geo.Height) * 1.1f;
      spin = room.Rng.Chance(0.5f) ? Turn : -Turn;
      float angle = room.Rng.NextFloat() * MathF.PI;
      for (int i = 0; i < Count; i++)
      {
        var dir = MathX.FromAngle(angle + MathF.PI * i / Count);
        var z = room.MakeHazard(ZoneShape.Line, pivot - dir * (length * 0.5f), dir, 0f, Warning, 0f, DamageType.Lightning);
        z.Length = length;
        z.Width = Width;
        z.Duration = Active;
        z.HasTickHit = true;
        z.TickInterval = 0.25f;
        z.TickHit = room.EnemyHit(Dps * 0.25f, DamageType.Lightning);
        z.Hooks = EnemyAbilities.BeamHooks;
        ids[i] = room.SpawnZone(in z).Id;
      }
    }
  }

  /// <summary>
  /// A pursuer: one <see cref="HookEnemies.Revenant"/> hunts the party, gaining speed every
  /// <see cref="SpeedEvery"/> seconds. Killed, it reforms <see cref="Reform"/> seconds later. It
  /// doesn't count for the clear: the room ends when the crowd is beaten.
  /// Objective: seconds until it reforms (none while it is up).
  /// </summary>
  public sealed class RevenantHook : EncounterHook
  {
    public const float FirstAt = 4f, Reform = 8f, SpeedStep = 12f, SpeedEvery = 10f, MaxBonus = 110f;
    public int RevenantId { get; private set; }
    public int Kills { get; private set; }
    private float timer = FirstAt;
    private bool waiting = true;

    public override string ObjectiveLabel => "Revenant returns in";

    public override void OnEnemySpawned(RoomContext room, Unit enemy)
    {
      if (enemy.EnemyDef == HookEnemies.Revenant) RevenantId = enemy.Id;
    }

    public override void OnTick(RoomContext room, float dt)
    {
      if (RevenantId != 0)
      {
        var r = room.World.GetUnit(RevenantId);
        if (r == null || r.Dead)
        {
          RevenantId = 0;
          Kills++;
          timer = Reform;
          waiting = true;
        }
        else r.BaseMoveSpeed = HookEnemies.Revenant.MoveSpeed + MathF.Min(MaxBonus, SpeedStep * MathF.Floor(room.Elapsed / SpeedEvery));
        return;
      }
      if (!waiting) return;
      timer -= dt;
      if (timer > 0f) return;
      waiting = false;
      room.SpawnAt(HookEnemies.Revenant, room.RandomOpenPoint(250f, 900f));
    }

    public override float Objective(RoomContext room) => RevenantId == 0 && waiting ? MathF.Max(0f, timer) : -1f;
  }

  /// <summary>
  /// Bomb carriers: <see cref="HookEnemies.PowderCarrier"/>s march on the gate (a marked circle in
  /// the middle). One that arrives (or marches longer than <see cref="MaxMarch"/>) blows a big
  /// telegraphed blast at the gate and lets a pack of reinforcements through. The room clears
  /// once every carrier is dealt with and the rest are beaten. Objective: carriers left.
  /// </summary>
  public sealed class CarrierHook : EncounterHook
  {
    public const int MaxCarriers = 8;
    /// <summary>Horde bodies a breach lets in (never past the act's alive ceiling).</summary>
    public static int BreachCluster(int act, int players) => (8 + 8 * act) * (1 + players) / 2;
    public const float Every = 9f, GateRadius = 170f, ArriveRadius = 150f, BlastRadius = 520f, BlastDelay = 2.0f, BlastDamage = 80f, MaxMarch = 50f;
    public Vector2 Gate { get; private set; }
    public int Total { get; private set; }
    public int Spawned { get; private set; }
    public int Resolved { get; private set; }
    public int Breaches { get; private set; }
    private readonly int[] ids = new int[MaxCarriers];
    private readonly float[] born = new float[MaxCarriers];
    private float timer = 1.5f;
    private int markerId;

    public override string ObjectiveLabel => "Carriers left";

    public override void OnStart(RoomContext room)
    {
      Total = Math.Min(MaxCarriers, 4 + room.PlayerCount);
      Gate = room.Room.NearestFree(room.Room.Center, 80f);
      markerId = room.SpawnZone(room.MakeMarker(ZoneShape.Circle, Gate, GateRadius, ZoneVisual.ObjectiveArea, Team.Players, 100000f)).Id;
    }

    public override void OnEnemySpawned(RoomContext room, Unit enemy)
    {
      if (enemy.EnemyDef != HookEnemies.PowderCarrier) return;
      enemy.AiPoint = Gate;
      int slot = Array.IndexOf(ids, 0);
      if (slot < 0) return;
      ids[slot] = enemy.Id;
      born[slot] = room.Elapsed;
    }

    public override void OnEnemyDeath(RoomContext room, Unit enemy)
    {
      int slot = Array.IndexOf(ids, enemy.Id);
      if (slot < 0 || enemy.Id == 0) return;
      ids[slot] = 0;
      Resolved++;
    }

    public override void OnTick(RoomContext room, float dt)
    {
      if (Spawned < Total)
      {
        timer -= dt;
        if (timer <= 0f)
        {
          timer = Every;
          int count = Math.Min(2, Total - Spawned);
          for (int i = 0; i < count; i++) room.SpawnAt(HookEnemies.PowderCarrier, FarFromGate(room));
          Spawned += count;
        }
      }
      for (int i = 0; i < MaxCarriers; i++)
      {
        if (ids[i] == 0) continue;
        var u = room.World.GetUnit(ids[i]);
        if (u == null || u.Dead || !u.Targetable) continue;
        if (Vector2.DistanceSquared(u.Position, Gate) <= ArriveRadius * ArriveRadius || room.Elapsed - born[i] > MaxMarch)
          Detonate(room, u);
      }
    }

    private void Detonate(RoomContext room, Unit carrier)
    {
      Breaches++;
      room.Vanish(carrier);
      var blast = room.MakeHazard(ZoneShape.Circle, Gate, Vector2.UnitX, BlastRadius, BlastDelay, BlastDamage);
      blast.Interruptible = false;
      room.SpawnZone(in blast);
      // The breach lets an extra cluster of the crowd in (outside the horde count, capped).
      if (room.World.FodderCount + BreachCluster(room.Act, room.PlayerCount) <= EnemyScaling.HordeAliveCeiling(room.Act))
      {
        var f = ActPools.For(room.Act).Fodder;
        room.SpawnCluster(Breaches % 2 == 0 ? f.Walker : f.Swarmer, BreachCluster(room.Act, room.PlayerCount));
      }
    }

    private Vector2 FarFromGate(RoomContext room)
    {
      var points = room.Layout?.SpawnPoints;
      if (points is { Length: > 0 })
      {
        for (int attempt = 0; attempt < 8; attempt++)
        {
          var p = points[room.Rng.Next(points.Length)];
          if (Vector2.DistanceSquared(p, Gate) >= 900f * 900f) return p;
        }
      }
      return room.RandomOpenPoint(200f, 700f);
    }

    public override bool? IsComplete(RoomContext room) => Spawned < Total ? false : null;

    public override float Objective(RoomContext room) => Total - Resolved;

    public override void OnFinish(RoomContext room) => room.RemoveZone(markerId);
  }

  /// <summary>A ring of fire closes in from the walls to <see cref="FinalInner"/> over <see cref="ShrinkSeconds"/>.</summary>
  public sealed class ClosingRingHook : EncounterHook
  {
    public const float FinalInner = 700f, ShrinkSeconds = 90f, Warning = 3f, TickDamage = 14f;
    public int RingId { get; private set; }
    private float speed;

    public override void OnStart(RoomContext room)
    {
      float start = MathF.Max(room.Room.Width, room.Room.Height) * 0.5f - 100f;
      speed = (start - FinalInner) / ShrinkSeconds;
      RingId = HookZones.EdgeRing(room, start, Warning, TickDamage, DamageType.Fire);
    }

    public override void OnTick(RoomContext room, float dt) => HookZones.Shrink(room, RingId, FinalInner, speed, dt);
  }
}

/// <summary>Zone helpers shared by hooks.</summary>
public static class HookZones
{
  /// <summary>
  /// A ring around the room centre (warning first, then lingering ground that ticks
  /// <paramref name="tickDamage"/> every 0.5 s) whose inner edge is the safe area. Fire looks
  /// like burning ground, arcane like poison.
  /// </summary>
  public static int EdgeRing(RoomContext room, float inner, float warning, float tickDamage, DamageType type)
  {
    var geo = room.Room;
    float outer = MathF.Sqrt(geo.Width * geo.Width + geo.Height * geo.Height) * 0.5f + 100f;
    var spec = room.MakeHazard(ZoneShape.Ring, geo.Center, Vector2.UnitX, outer, warning, 0f, type);
    spec.InnerRadius = MathF.Min(inner, outer - 50f);
    spec.Duration = 100000f;
    spec.HasTickHit = true;
    spec.TickInterval = 0.5f;
    spec.TickHit = room.EnemyHit(tickDamage, type);
    spec.Hooks = type == DamageType.Arcane ? EnemyAbilities.PoisonGroundHooks : EnemyAbilities.FireGroundHooks;
    return room.SpawnZone(in spec).Id;
  }

  /// <summary>Moves a ring's inner edge towards <paramref name="target"/> at <paramref name="speed"/> units per second (once it has triggered).</summary>
  public static void Shrink(RoomContext room, int ringId, float target, float speed, float dt)
  {
    var z = room.FindZone(ringId);
    if (z == null || !z.Triggered || z.InnerRadius <= target) return;
    z.InnerRadius = MathF.Max(target, z.InnerRadius - speed * dt);
  }
}
