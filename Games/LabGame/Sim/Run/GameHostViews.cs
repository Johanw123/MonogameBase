namespace LabGame.Sim;

// Building the replicated state.
public sealed partial class GameHost
{
  public int RunViewVersion => runViewVersion;

  /// <summary>The current run view; a new instance (with a higher version) after every change.</summary>
  public RunView RunView => runView ??= BuildRunView();

  private RunView BuildRunView()
  {
    var v = new RunView
    {
      Version = runViewVersion,
      Seed = Seed,
      Phase = Phase,
      RoomKind = RoomKind,
      Act = Act,
      RoomInAct = RoomInAct,
      RoomNumber = RoomNumber,
      LayoutId = Layout?.Id ?? -1,
      EncounterId = Encounter?.Id ?? -1,
      Elite = Elite,
      Affixes = Affixes,
      RoomReward = RoomReward,
      ObjectiveLabel = World.Director.ObjectiveLabel,
      ObjectiveTotal = World.Director.ObjectiveTotal,
    };
    for (int i = 0; i < doors.Count; i++)
    {
      var d = doors[i].Clone();
      d.VoteMask = 0;
      foreach (var p in players)
        if (p != null && p.Connected && p.Vote == i) d.VoteMask |= 1 << p.Id;
      v.Doors.Add(d);
    }
    foreach (var p in players)
    {
      if (p == null) continue;
      var pv = new PlayerView
      {
        PlayerId = p.Id,
        Name = p.Name,
        Connected = p.Connected,
        Ready = p.Ready,
        HeroUnitId = p.Hero?.Id ?? 0,
        Build = p.Build.Clone(),
        RerollCost = p.RerollCost,
        Stats = Stats.Players[p.Id],
      };
      foreach (var o in p.Offers) pv.Offers.Add(o.Clone());
      pv.Shop.AddRange(p.Shop);
      v.Players.Add(pv);
    }
    return v;
  }

  /// <summary>
  /// Fills <paramref name="s"/> with the current fast-changing state (no allocations once warmed up).
  /// Units: every non-fodder unit first (in world order), then the fodder in slot order, so fodder
  /// ids ascend in small steps at the end of <see cref="Snapshot.Units"/>.
  /// </summary>
  public void WriteSnapshot(Snapshot s)
  {
    s.Clear();
    s.Tick = TickNumber;
    s.Phase = Phase;
    s.RoomKind = RoomKind;
    s.RunViewVersion = runViewVersion;
    s.RoomTime = World.Director.Elapsed;
    s.Objective = World.Director.Objective;
    s.EnemiesRemaining = World.AliveEnemyCount(true) + World.Director.PendingSpawns + World.Director.HordePending;
    s.VoteCountdown = voteTimer;

    var units = World.Units;
    s.EnsureUnitCapacity(units.Count);
    for (int i = 0; i < units.Count; i++)
    {
      var u = units[i];
      if (u.FodderSlot >= 0 || !u.Active || (u.Dead && u.Hero == null)) continue;
      ref var st = ref s.AddUnit();
      st.Id = u.Id;
      st.DefId = u.DefId;
      st.Kind = u.Kind;
      st.Team = u.Team;
      st.Rank = u.Rank;
      st.Position = u.Position;
      st.Facing = MathX.Angle(u.Facing);
      st.Hp = u.Hp;
      st.MaxHp = u.MaxHp;
      st.Shield = u.Shield;
      st.Radius = u.Radius;
      st.Statuses = u.StatusFlags;
      st.Action = u.Action;
      st.ActionAbilityId = u.ActionAbilityId;
      st.ActionProgress = u.ActionProgress;
      st.Affixes = u.Affixes;
      st.OwnerPlayer = u.OwnerPlayer;
    }
    int slots = World.FodderSlotCount;
    for (int slot = 0; slot < slots; slot++)
    {
      var u = World.FodderInSlot(slot);
      if (u == null || !u.Active || u.Dead) continue;
      ref var st = ref s.AddUnit();
      st.Id = u.Id;
      st.DefId = u.DefId;
      st.Kind = UnitKind.Enemy;
      st.Team = u.Team;
      st.Rank = UnitRank.Fodder;
      st.Position = u.Position;
      st.Facing = MathX.Angle(u.Facing);
      st.Hp = u.Hp;
      st.MaxHp = u.MaxHp;
      st.Shield = u.Shield;
      st.Radius = u.Radius;
      st.Statuses = u.StatusFlags;
      st.Action = u.Action;
      st.ActionAbilityId = -1;
      st.Affixes = u.Affixes;
      st.OwnerPlayer = -1;
    }

    var projectiles = World.Projectiles;
    for (int i = 0; i < projectiles.Count; i++)
    {
      var p = projectiles[i];
      if (!p.Alive) continue;
      ref var st = ref s.AddProjectile();
      st.Id = p.Id;
      st.Position = p.Position;
      st.Angle = MathX.Angle(p.Velocity);
      st.Visual = p.Visual;
      st.Team = p.Team;
      st.AbilityId = p.AbilityId;
      st.Radius = p.Radius;
    }

    var zones = World.Zones;
    for (int i = 0; i < zones.Count; i++)
    {
      var z = zones[i];
      if (!z.Alive) continue;
      ref var st = ref s.AddZone();
      st.Id = z.Id;
      st.Shape = z.Shape;
      st.Visual = z.Visual;
      st.Team = z.Team;
      st.Telegraph = z.Telegraph;
      st.Trap = z.TriggerOnEnter && !z.Triggered;
      st.Position = z.Position;
      st.Angle = MathX.Angle(z.Direction);
      st.Radius = z.Radius;
      st.InnerRadius = z.InnerRadius;
      st.Length = z.Length;
      st.Width = z.Width;
      st.HalfAngle = z.HalfAngle;
      st.TimeToTrigger = z.Triggered ? 0f : z.Delay;
      st.TotalDelay = z.TotalDelay;
      st.DurationLeft = z.Duration;
      st.AbilityId = z.AbilityId;
    }

    foreach (var p in players)
    {
      if (p?.Hero?.Hero == null || !p.Connected) continue;
      var h = p.Hero.Hero;
      ref var st = ref s.AddHero();
      st.PlayerId = p.Id;
      st.UnitId = p.Hero.Id;
      st.Life = h.Life;
      st.RespawnTime = h.Life == HeroLife.Respawning ? h.RespawnTimer : 0f;
      st.MoveSpeed = h.CurrentMoveSpeed;
      for (int k = 0; k < SimConst.AbilitySlots; k++)
      {
        st.Cooldowns[k] = h.Cooldowns[k];
        st.CooldownTotals[k] = h.CooldownTotals[k] > 0f ? h.CooldownTotals[k] : h.Slots[k]?.Cooldown ?? 0f;
      }
    }
  }
}
