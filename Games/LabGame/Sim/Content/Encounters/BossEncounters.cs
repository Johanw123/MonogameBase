using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Boss rooms: one boss per act, each with a hook that runs its arena mechanics and a timed enrage.</summary>
public static class BossEncounters
{
  public static EncounterDef ThroneOfAsh = null!;
  public static EncounterDef RootmawHollow = null!;
  public static EncounterDef GildedThrone = null!;

  internal static void Register()
  {
    ThroneOfAsh = new EncounterDef("throneofash", "Throne of Ash")
    {
      Description = "The Ash Regent: fire spokes, falling embers, a searing nova, a molten charge and the Ashborn. Crowned at half health, the hall's edges burn.",
      Kind = RoomKind.Boss,
      AllowElite = false,
      MaxAct = 1,
      Layouts = new[] { RoomLayouts.ThroneHall },
      Hook = static () => new RegentHook(),
    };
    ThroneOfAsh.Wave().Pack(BossEnemies.AshRegent, 1, SpawnPattern.Center);
    ThroneOfAsh.ExtraRoster.Add(new RosterEntry(TrashEnemies.StonehideBrute, 2));
    ThroneOfAsh.ExtraRoster.Add(new RosterEntry(TrashEnemies.CinderTick, 5));
    AddStreamRoster(ThroneOfAsh, 1);
    Content.AddEncounter(ThroneOfAsh);

    RootmawHollow = new EncounterDef("rootmawhollow", "Rootmaw's Hollow")
    {
      Description = "Rootmaw, the Hollow Wyrm: breaches, geyser lines, tail sweeps and bile. At half health it sinks: cut its roots to drag it back up.",
      Kind = RoomKind.Boss,
      AllowElite = false,
      MinAct = 2,
      MaxAct = 2,
      Layouts = new[] { RoomLayouts.MireHollow },
      Hook = static () => new RootmawHook(),
    };
    RootmawHollow.Wave().Pack(RootmawBoss.Rootmaw, 1, SpawnPattern.Center);
    RootmawHollow.ExtraRoster.Add(new RosterEntry(RootmawBoss.GraspingRoot, RootmawHook.Roots));
    RootmawHollow.ExtraRoster.Add(new RosterEntry(MireEnemies.Pouncer, 6));
    AddStreamRoster(RootmawHollow, 2);
    Content.AddEncounter(RootmawHollow);

    GildedThrone = new EncounterDef("gildedthrone", "The Gilded Throne")
    {
      Description = "The Gilded Sovereign: lance grids, judgement marks, a triple charge. A mirror court shields it at two thirds; at one third the throne room collapses.",
      Kind = RoomKind.Boss,
      AllowElite = false,
      MinAct = 3,
      Layouts = new[] { RoomLayouts.GildedHall },
      Hook = static () => new SovereignHook(),
    };
    GildedThrone.Wave().Pack(SovereignBoss.Sovereign, 1, SpawnPattern.Center);
    GildedThrone.ExtraRoster.Add(new RosterEntry(SovereignBoss.Reflection, SovereignHook.Reflections));
    GildedThrone.ExtraRoster.Add(new RosterEntry(BastionEnemies.Bulwark, 1));
    GildedThrone.ExtraRoster.Add(new RosterEntry(BastionEnemies.Veilblade, 2));
    AddStreamRoster(GildedThrone, 3);
    Content.AddEncounter(GildedThrone);
  }

  /// <summary>The act's horde bodies in a boss room's door tooltip (rough counts of a fight).</summary>
  private static void AddStreamRoster(EncounterDef e, int act)
  {
    var f = FodderEnemies.For(act);
    e.ExtraRoster.Add(new RosterEntry(f.Walker, 60 * act));
    e.ExtraRoster.Add(new RosterEntry(f.Swarmer, 30 * act));
    e.ExtraRoster.Add(new RosterEntry(f.Bruiser, 8 * act));
  }

  /// <summary>
  /// Shared boss-room rules: tracks the boss, ends the room when it dies (remaining adds vanish),
  /// and enrages it after <see cref="EnrageAt"/> seconds so a fight can't be kited forever.
  /// A stream of the act's horde bodies keeps pressure on: none for the first
  /// <see cref="StreamDelay"/> seconds, then clusters at the edges at <see cref="StreamRate"/> per
  /// second while fewer than <see cref="StreamCap"/> are alive, both rising with the boss's phase
  /// and the enrage. Telegraphs draw above the crowd, so a boss fight carries a real crowd (a few
  /// hundred bodies with a party, as in the door rooms) without hiding the boss's attacks.
  /// Objective channel: label "Enrage in", value = seconds left (0 once enraged).
  /// </summary>
  public abstract class BossHook : EncounterHook
  {
    public int BossId { get; private set; }
    public bool TimeEnraged { get; private set; }
    /// <summary>Seconds since the boss arrived.</summary>
    public float FightTime { get; private set; }
    public abstract float EnrageAt { get; }
    /// <summary>Horde bodies the stream has sent in.</summary>
    public int StreamSpawned { get; private set; }
    public const float StreamDelay = 4f;
    private bool bossDied;
    private float streamCredit;

    /// <summary>Stream pace (bodies per second) for one hero in phase 1; later phases and the enrage multiply it.</summary>
    public static float StreamBaseRate(int act) => act <= 1 ? 2.6f : act == 2 ? 6f : 6f;
    /// <summary>Most stream bodies alive for one hero in phase 1.</summary>
    public static int StreamBaseCap(int act) => act <= 1 ? 35 : act == 2 ? 90 : 95;

    /// <summary>Phase multiplier on the stream's pace and cap: 1, 1.4, 1.8 for phases 1-3; the enrage counts as phase 3.</summary>
    public static float StreamPhase(Unit boss) => boss.Enraged || boss.Phase >= 3 ? 1.8f : boss.Phase == 2 ? 1.4f : 1f;

    /// <summary>
    /// Extra stream pace and cap per hero beyond the first. Steep: a lone hero has to split the
    /// fight between the boss and the crowd (a big crowd pushes solo fights past the enrage), while
    /// a party has hands to spare and should see a real crowd.
    /// </summary>
    public const float StreamPerExtraPlayer = 0.9f;

    public static float StreamRate(int act, int players, Unit boss) => StreamBaseRate(act) * StreamPhase(boss) * (1f + StreamPerExtraPlayer * (players - 1));
    public static int StreamCap(int act, int players, Unit boss) => (int)(StreamBaseCap(act) * StreamPhase(boss) * (1f + StreamPerExtraPlayer * (players - 1)));

    public override string ObjectiveLabel => "Enrage in";

    /// <summary>
    /// Bite multiplier for horde bodies in a boss fight: the crowd is there to crowd and pin, the
    /// boss to hurt, so the bodies' bites don't stack into a second boss.
    /// </summary>
    public const float StreamBite = 0.5f;

    public override void OnEnemySpawned(RoomContext room, Unit enemy)
    {
      if (BossId == 0 && enemy.Rank == UnitRank.Boss) BossId = enemy.Id;
      if (enemy.Rank == UnitRank.Fodder) enemy.DamageScale *= StreamBite;
    }

    public override void OnEnemyDeath(RoomContext room, Unit enemy)
    {
      if (enemy.Id == BossId) bossDied = true;
    }

    public sealed override void OnTick(RoomContext room, float dt)
    {
      if (bossDied)
      {
        if (room.AliveEnemies > 0 || room.PendingSpawns > 0) room.KillAllEnemies();
        return;
      }
      var boss = room.World.GetUnit(BossId);
      if (boss == null || boss.Dead) return;
      FightTime += dt;
      TickStream(room, boss, dt);
      if (!TimeEnraged && FightTime >= EnrageAt)
      {
        TimeEnraged = true;
        if (!boss.Enraged)
        {
          // Same buffs as the low-health enrage (World.UpdateNonHero).
          boss.Enraged = true;
          boss.CooldownScale *= 0.65f;
          boss.BaseMoveSpeed *= 1.25f;
          room.World.Emit(new SimEvent { Type = SimEventType.BossEnraged, Target = boss.Id, Pos = boss.Position });
        }
        OnEnrage(room, boss);
      }
      TickBoss(room, boss, dt);
    }

    public override float Objective(RoomContext room) => BossId == 0 ? -1f : MathF.Max(0f, EnrageAt - FightTime);

    private void TickStream(RoomContext room, Unit boss, float dt)
    {
      if (FightTime < StreamDelay) return;
      int act = room.Act;
      int cluster = act <= 1 ? 6 : act == 2 ? 10 : 12;
      streamCredit = MathF.Min(streamCredit + StreamRate(act, room.PlayerCount, boss) * dt, cluster * 2f);
      int room_ = StreamCap(act, room.PlayerCount, boss) - room.World.FodderCount;
      if (streamCredit < cluster || room_ <= 0) return;
      cluster = Math.Min(cluster, room_);
      var f = FodderEnemies.For(act);
      // Walkers and swarmers throughout; bruisers join from phase 2. No strikers: their big
      // bites would stack on the boss's own hits.
      int k = StreamSpawned / cluster;
      var def = (k % 8) switch
      {
        0 or 2 or 4 => f.Walker,
        1 or 5 => f.Swarmer,
        3 => boss.Phase >= 2 || boss.Enraged ? f.Bruiser : f.Walker,
        6 => f.Swarmer,
        _ => f.Walker,
      };
      int n = room.SpawnCluster(def, cluster);
      streamCredit -= n;
      StreamSpawned += n;
    }

    protected virtual void OnEnrage(RoomContext room, Unit boss) { }
    protected abstract void TickBoss(RoomContext room, Unit boss, float dt);

    protected static bool Exists(RoomContext room, int id)
    {
      var u = room.World.GetUnit(id);
      return u != null && !u.Dead;
    }
  }

  /// <summary>Ash Regent: crowned at half health the hall's edges ignite; the time enrage pulls the fire in.</summary>
  public sealed class RegentHook : BossHook
  {
    public const float CrownInner = 1050f, EnrageInner = 620f;
    public override float EnrageAt => 165f;
    public int RingId { get; private set; }

    protected override void TickBoss(RoomContext room, Unit boss, float dt)
    {
      if (RingId == 0 && boss.Phase >= 2) RingId = HookZones.EdgeRing(room, CrownInner, 2.5f, 18f, DamageType.Fire);
      if (TimeEnraged && RingId != 0) HookZones.Shrink(room, RingId, EnrageInner, 25f, dt);
    }

    protected override void OnEnrage(RoomContext room, Unit boss)
    {
      if (RingId == 0) RingId = HookZones.EdgeRing(room, CrownInner, 2.5f, 18f, DamageType.Fire);
    }
  }

  /// <summary>
  /// Rootmaw: on its phase shift it sinks (untargetable) and three Grasping Roots erupt. While
  /// it is down it breaches under a random hero every few seconds. Each root cut tears
  /// <see cref="RootWound"/> of its health away; when all are cut it surfaces stunned, or
  /// after <see cref="MaxSubmerged"/> seconds it surfaces anyway. Time enrage: the mire rises
  /// from the edges.
  /// </summary>
  public sealed class RootmawHook : BossHook
  {
    public const int Roots = 3;
    public const float MaxSubmerged = 30f, RootWound = 0.06f, BreachEvery = 4.5f, ExposedStun = 3f;
    public const float MireInner = 1300f, MireFinal = 420f;
    public override float EnrageAt => 180f;

    public enum Stage : byte { Surface, Sinking, Submerged, Rising, Done }
    public Stage Current { get; private set; }
    private float timer, breachTimer;
    private readonly int[] roots = new int[Roots];
    private int mireId;

    public int CountRoots(RoomContext room)
    {
      int n = 0;
      foreach (int id in roots)
        if (Exists(room, id)) n++;
      return n;
    }

    public override void OnEnemyDeath(RoomContext room, Unit enemy)
    {
      base.OnEnemyDeath(room, enemy);
      if (Current != Stage.Submerged || Array.IndexOf(roots, enemy.Id) < 0) return;
      var boss = room.World.GetUnit(BossId);
      if (boss != null && !boss.Dead) boss.Hp = MathF.Max(1f, boss.Hp - boss.MaxHp * RootWound);
    }

    protected override void TickBoss(RoomContext room, Unit boss, float dt)
    {
      if (TimeEnraged) HookZones.Shrink(room, mireId, MireFinal, 30f, dt);
      switch (Current)
      {
        case Stage.Surface:
          if (boss.Phase < 2) return;
          Current = Stage.Sinking;
          timer = 1.4f;
          break;
        case Stage.Sinking:
          timer -= dt;
          if (timer > 0f) return;
          Submerge(room, boss);
          break;
        case Stage.Submerged:
          timer += dt;
          breachTimer -= dt;
          boss.SpawnTime = 10f;
          bool cut = CountRoots(room) == 0;
          if (cut || timer >= MaxSubmerged)
          {
            Current = Stage.Rising;
            timer = 1.3f;
            exposed = cut;
            var rise = room.MakeHazard(ZoneShape.Circle, boss.Position, Vector2.UnitX, 300f, timer, 50f, DamageType.Physical);
            rise.TriggerHit = rise.TriggerHit.WithKnockback(280f, boss.Position);
            room.SpawnZone(in rise);
            return;
          }
          if (breachTimer <= 0f) Breach(room, boss);
          break;
        case Stage.Rising:
          timer -= dt;
          if (timer > 0f)
          {
            boss.SpawnTime = 10f;
            return;
          }
          boss.SpawnTime = 0f;
          boss.Phase = 3;
          if (exposed) room.World.ApplyStatus(boss, StatusType.Stun, ExposedStun, 1f, boss.Id);
          Current = Stage.Done;
          break;
      }
    }

    private bool exposed;

    private void Submerge(RoomContext room, Unit boss)
    {
      Current = Stage.Submerged;
      timer = 0f;
      breachTimer = 2.5f;
      boss.SpawnTime = 10f;
      var center = room.Room.Center;
      float start = room.Rng.NextFloat() * MathF.Tau;
      for (int i = 0; i < Roots; i++)
      {
        var at = center + MathX.FromAngle(start + MathF.Tau * i / Roots) * 620f;
        at = room.Room.NearestFree(room.Room.ClampToBounds(at, 120f), RootmawBoss.GraspingRoot.Radius);
        roots[i] = room.SpawnNow(RootmawBoss.GraspingRoot, at, applyRoomAffixes: false).Id;
      }
    }

    private void Breach(RoomContext room, Unit boss)
    {
      breachTimer = BreachEvery;
      int living = room.LivingHeroes;
      if (living == 0) return;
      int pick = room.Rng.Next(living);
      var heroes = room.Heroes;
      for (int hi = 0; hi < heroes.Count; hi++)
      {
        var h = heroes[hi];
        if (h.Dead || pick-- != 0) continue;
        var at = room.Room.ClampToBounds(h.Position, 120f);
        var z = room.MakeHazard(ZoneShape.Circle, at, Vector2.UnitX, 230f, 1.6f, 55f, DamageType.Physical);
        z.TriggerHit = z.TriggerHit.WithKnockback(240f, at);
        room.SpawnZone(in z);
        // It travels underground to where it breached, so it surfaces somewhere new.
        room.World.Teleport(boss, at);
        break;
      }
    }

    protected override void OnEnrage(RoomContext room, Unit boss) =>
      mireId = HookZones.EdgeRing(room, MireInner, 2.5f, 24f, DamageType.Arcane);
  }

  /// <summary>
  /// Gilded Sovereign: phase 2 brings reflections (one for a solo hero, two for a party) that
  /// halve its damage taken while any stands; phase 3 collapses the hall (a burning ring closes in to <see cref="CollapseFinal"/>).
  /// Time enrage: the Final Verdict strikes the whole hall except one safe circle every
  /// <see cref="VerdictEvery"/> seconds; each verdict shrinks the circle and hits harder.
  /// </summary>
  public sealed class SovereignHook : BossHook
  {
    /// <summary>Most reflections the court calls (a party); a solo hero faces one.</summary>
    public const int Reflections = 2;
    public static int ReflectionsFor(int players) => players >= 2 ? Reflections : 1;
    public const float CourtShield = 0.5f, CollapseStart = 1250f, CollapseFinal = 720f, CollapseSpeed = 22f;
    public const float VerdictEvery = 9f, VerdictWarning = 3.2f, VerdictSafeRadius = 300f, VerdictMinRadius = 170f, VerdictShrink = 30f, VerdictDamage = 190f, VerdictGrowth = 0.25f;
    public int Verdicts { get; private set; }
    public override float EnrageAt => 195f;

    private readonly int[] court = new int[Reflections];
    private float courtTimer = -1f, shieldTimer, verdictTimer;
    private int collapseId;
    public bool CourtCalled { get; private set; }
    public bool Collapsed => collapseId != 0;

    public int ReflectionsAlive(RoomContext room)
    {
      int n = 0;
      foreach (int id in court)
        if (Exists(room, id)) n++;
      return n;
    }

    protected override void TickBoss(RoomContext room, Unit boss, float dt)
    {
      if (!CourtCalled && boss.Phase >= 2)
      {
        CourtCalled = true;
        courtTimer = 1.6f;
      }
      if (courtTimer > 0f)
      {
        courtTimer -= dt;
        if (courtTimer <= 0f) CallCourt(room, boss);
      }
      shieldTimer -= dt;
      if (shieldTimer <= 0f && ReflectionsAlive(room) > 0)
      {
        shieldTimer = 0.5f;
        room.World.ApplyStatus(boss, StatusType.Fortify, 0.7f, CourtShield, boss.Id);
      }
      if (collapseId == 0 && boss.Phase >= 3)
        collapseId = HookZones.EdgeRing(room, CollapseStart, 2.5f, 26f, DamageType.Fire);
      if (collapseId != 0) HookZones.Shrink(room, collapseId, CollapseFinal, CollapseSpeed, dt);
      if (TimeEnraged)
      {
        verdictTimer -= dt;
        if (verdictTimer <= 0f) Verdict(room);
      }
    }

    private void CallCourt(RoomContext room, Unit boss)
    {
      var side = MathX.Perp(boss.Facing);
      for (int i = 0, n = ReflectionsFor(room.PlayerCount); i < n; i++)
      {
        var at = boss.Position + side * (i == 0 ? 480f : -480f);
        court[i] = room.SpawnNow(SovereignBoss.Reflection, room.Room.NearestFree(room.Room.ClampToBounds(at, 120f), 70f), applyRoomAffixes: false).Id;
      }
    }

    private void Verdict(RoomContext room)
    {
      verdictTimer = VerdictEvery;
      var geo = room.Room;
      var party = room.PartyCenter;
      float radius = MathF.Max(VerdictMinRadius, VerdictSafeRadius - VerdictShrink * Verdicts);
      var safe = geo.NearestFree(geo.ClampToBounds(party + room.Rng.UnitVector() * room.Rng.Range(250f, 650f), radius + 60f), 60f);
      var z = room.MakeHazard(ZoneShape.Ring, safe, Vector2.UnitX, 6000f, VerdictWarning, VerdictDamage * (1f + VerdictGrowth * Verdicts), DamageType.Lightning);
      z.InnerRadius = radius;
      Verdicts++;
      room.SpawnZone(in z);
    }

    protected override void OnEnrage(RoomContext room, Unit boss) => verdictTimer = 1f;
  }
}
