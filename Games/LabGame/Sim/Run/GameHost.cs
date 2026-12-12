using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Per-room record for tools (autoplay, balancing).</summary>
public sealed class RoomRecord
{
  public int Act;
  public int RoomInAct;
  public int RoomNumber;
  public RoomKind Kind;
  public string Encounter = "";
  public bool Elite;
  public int StartTick;
  public int EndTick = -1;
  public int Deaths;
  public bool Cleared;
  public float Seconds => ((EndTick < 0 ? StartTick : EndTick) - StartTick) * SimConst.TickSeconds;
}

/// <summary>
/// Skips the entrance: when the run starts (everyone ready) the party goes straight into this
/// room. For tests, benchmarks and tools (e.g. a horde: <c>new DirectStart { EncounterKey = "test.horde1500" }</c>).
/// </summary>
public sealed class DirectStart
{
  /// <summary>Key in <see cref="Content.Encounters"/>; ignored when <see cref="Encounter"/> is set.</summary>
  public string EncounterKey = "";
  /// <summary>An encounter object, registered or not (benchmarks build their own).</summary>
  public EncounterDef? Encounter;
  public int Act = 1;
  /// <summary>Depth in the act (1-4) for enemy scaling.</summary>
  public int RoomInAct = 1;
  /// <summary>Party size used for enemy scaling in every room of the run (0 = the real number of players).</summary>
  public int Players;
  /// <summary>Layout key, or an object (null for both: the encounter's first allowed layout, else Open Court).</summary>
  public string? LayoutKey;
  public RoomLayoutDef? Layout;
  public bool Elite;
  public EliteAffix Affixes;
  public RewardType Reward = RewardType.Gold;

  /// <summary>The encounter this start names, or null when the key is unknown.</summary>
  public EncounterDef? ResolveEncounter() => Encounter ?? (EncounterKey.Length > 0 ? Content.Encounters.Find(EncounterKey) : null);

  public RoomLayoutDef ResolveLayout(EncounterDef encounter) =>
    Layout ?? (LayoutKey != null ? Content.Layouts.Find(LayoutKey) : null) ?? (encounter.Layouts is { Length: > 0 } l ? l[0] : RoomLayouts.OpenCourt);
}

/// <summary>Host-side statistics that are not replicated (damage by ability, room times).</summary>
public sealed class RunStats
{
  public readonly List<RoomRecord> Rooms = new();
  /// <summary>Damage dealt per player per ability id (-1 = relics, burns from unknown sources...).</summary>
  public readonly Dictionary<(int Player, int Ability), double> DamageByAbility = new();
  public readonly PlayerStats[] Players = new PlayerStats[SimConst.MaxPlayers];
}

/// <summary>
/// The authoritative session: players (1-4), lobby, then the run of rooms. Feed it
/// <see cref="SetInput"/> and <see cref="SubmitCommand"/>, call <see cref="Tick"/> at 30 Hz,
/// and read <see cref="WriteSnapshot"/>, <see cref="RunView"/> and <see cref="TickEvents"/>.
/// Invalid commands are ignored; nothing here throws on bad input.
/// Disconnecting players have their hero removed from the world; their build stays in the
/// run view marked disconnected and they no longer count for door votes or defeat.
/// </summary>
public sealed partial class GameHost : IWorldListener
{
  public const int MaxCommandsPerTick = 32;

  private sealed class PlayerSlot
  {
    public int Id;
    public string Name = "";
    public bool Connected = true;
    public bool Ready;
    public PlayerBuild Build = new();
    public Unit? Hero;
    public PlayerInput Input;
    public readonly List<PlayerCommand> Commands = new();
    public readonly List<RewardOffer> Offers = new();
    public readonly List<ShopItem> Shop = new();
    public int RerollCost;
    public int Vote = -1;
  }

  private readonly PlayerSlot?[] players = new PlayerSlot?[SimConst.MaxPlayers];
  private readonly Rng runRng;
  private readonly List<DoorView> doors = new();
  private readonly List<PlayerCommand> commandScratch = new();
  private float voteTimer = -1f;
  private int nextOfferId = 1;
  private bool dirty = true;
  private int runViewVersion;
  private RunView? runView;
  private RoomRecord? currentRoom;

  public ulong Seed { get; }
  public World World { get; }
  public int TickNumber { get; private set; }
  public RunPhase Phase { get; private set; } = RunPhase.Lobby;
  public RoomKind RoomKind { get; private set; } = RoomKind.Entrance;
  public int Act { get; private set; } = 1;
  public int RoomInAct { get; private set; }
  public int RoomNumber { get; private set; }
  public EncounterDef? Encounter { get; private set; }
  public RoomLayoutDef? Layout { get; private set; }
  public bool Elite { get; private set; }
  public EliteAffix Affixes { get; private set; }
  public RewardType RoomReward { get; private set; }
  public RunStats Stats { get; } = new();

  public GameHost(ulong seed)
  {
    Content.EnsureLoaded();
    Seed = seed;
    runRng = new Rng(seed ^ 0xA5A5_5A5A_1234_5678UL);
    World = new World(seed);
    World.Listener = this;
  }

  /// <summary>A host whose run starts straight in the room described by <paramref name="direct"/>.</summary>
  public GameHost(ulong seed, DirectStart? direct) : this(seed) => Direct = direct;

  /// <summary>Where the run starts (null: the entrance, as normal). Read when the run starts.</summary>
  public DirectStart? Direct { get; set; }

  /// <summary>Party size used for enemy scaling (<see cref="DirectStart.Players"/>), 0 = the real count.</summary>
  private int scalingPlayers;
  private EncounterDef? directEncounter;
  private RoomLayoutDef? directLayout;

  /// <summary>Events produced by the last <see cref="Tick"/>.</summary>
  public IReadOnlyList<SimEvent> TickEvents => World.Events;

  public int PlayerCount
  {
    get
    {
      int n = 0;
      foreach (var p in players)
        if (p != null && p.Connected) n++;
      return n;
    }
  }

  // ---- Players ----

  /// <summary>Adds a player in the lobby. Returns the player id (0-3), or -1 when full or the run has started.</summary>
  public int AddPlayer(string name)
  {
    if (Phase != RunPhase.Lobby) return -1;
    for (int i = 0; i < players.Length; i++)
    {
      if (players[i] != null) continue;
      string clean = string.IsNullOrWhiteSpace(name) ? $"Player {i + 1}" : name.Trim();
      if (clean.Length > 24) clean = clean.Substring(0, 24);
      players[i] = new PlayerSlot { Id = i, Name = clean };
      dirty = true;
      return i;
    }
    return -1;
  }

  /// <summary>A player left. In the lobby the seat frees up; during the run the hero is removed.</summary>
  public void RemovePlayer(int playerId)
  {
    var p = Get(playerId);
    if (p == null) return;
    if (Phase == RunPhase.Lobby)
    {
      players[playerId] = null;
      dirty = true;
      return;
    }
    if (!p.Connected) return;
    p.Connected = false;
    p.Commands.Clear();
    p.Offers.Clear();
    p.Vote = -1;
    if (p.Hero != null)
    {
      World.RemoveHero(p.Hero);
      p.Hero = null;
    }
    dirty = true;
    if (PlayerCount == 0 && Phase is RunPhase.Combat or RunPhase.Cleared) EndRun(false);
  }

  public void SetInput(int playerId, in PlayerInput input)
  {
    var p = Get(playerId);
    if (p == null || !p.Connected) return;
    p.Input = input.Sanitized();
  }

  /// <summary>Queues a command for the next tick (at most <see cref="MaxCommandsPerTick"/> per player per tick).</summary>
  public void SubmitCommand(int playerId, in PlayerCommand command)
  {
    var p = Get(playerId);
    if (p == null || !p.Connected || p.Commands.Count >= MaxCommandsPerTick) return;
    p.Commands.Add(command);
  }

  private PlayerSlot? Get(int playerId) => (uint)playerId < (uint)players.Length ? players[playerId] : null;

  /// <summary>The hero unit of a player (null when none or removed).</summary>
  public Unit? HeroOf(int playerId) => Get(playerId)?.Hero;

  /// <summary>The authoritative build of a player (do not modify; for tools and tests).</summary>
  public PlayerBuild? BuildOf(int playerId) => Get(playerId)?.Build;

  // ---- Tick ----

  public void Tick()
  {
    World.Events.Clear();
    TickNumber++;
    foreach (var p in players)
    {
      if (p == null || p.Commands.Count == 0) continue;
      commandScratch.Clear();
      commandScratch.AddRange(p.Commands);
      p.Commands.Clear();
      foreach (var cmd in commandScratch) HandleCommand(p, in cmd);
    }
    foreach (var p in players)
      if (p?.Hero?.Hero != null) p.Hero.Hero.Input = p.Input;

    switch (Phase)
    {
      case RunPhase.Lobby:
        TryStartRun();
        break;
      case RunPhase.Combat:
        World.Step();
        UpdateLives(SimConst.TickSeconds);
        if (Phase != RunPhase.Combat) break;
        if (AllHeroesOut()) EndRun(false);
        else if (World.Director.IsComplete) ClearRoom();
        break;
      case RunPhase.Cleared:
        World.Step();
        UpdateLives(SimConst.TickSeconds);
        UpdateVoting(SimConst.TickSeconds);
        break;
      default:
        World.Step();
        break;
    }

    World.FlushEvents();
    var events = World.Events;
    for (int i = 0; i < events.Count; i++)
    {
      var e = events[i];
      e.Tick = TickNumber;
      events[i] = e;
    }
    if (dirty)
    {
      dirty = false;
      runViewVersion++;
      runView = null;
    }
  }

  // ---- Lobby and run start ----

  private void TryStartRun()
  {
    int ready = 0;
    foreach (var p in players)
    {
      if (p == null) continue;
      if (!p.Ready || p.Build.Hero == null) return;
      ready++;
    }
    if (ready == 0) return;
    StartRun();
  }

  private void StartRun()
  {
    Act = 1;
    RoomInAct = 0;
    RoomNumber = 0;
    RoomKind = RoomKind.Entrance;
    Phase = RunPhase.Cleared;
    Layout = RoomLayouts.Sanctum;
    World.LoadRoom(Layout);
    int index = 0;
    foreach (var p in players)
    {
      if (p == null) continue;
      var hero = World.SpawnHero(p.Id, p.Build.Hero!, Layout.PlayerStarts[index++ % Layout.PlayerStarts.Length]);
      p.Hero = hero;
      BuildCalc.ApplyToHero(hero, p.Build);
      hero.Hp = hero.MaxHp;
      // A first gem to socket straight away.
      AddOffer(p, RewardRoller.Gems(runRng, p.Build, 3, 1));
    }
    World.Emit(new SimEvent { Type = SimEventType.RoomEntered, Def = -1, Amount = 0, Sub = (byte)RoomKind.Entrance });
    if (Direct?.ResolveEncounter() is { } encounter)
    {
      // Straight into the chosen room: depth and act as asked, the first room of the run.
      var start = Direct;
      scalingPlayers = Math.Max(0, start.Players);
      Act = Math.Clamp(start.Act, 1, SimConst.Acts);
      var kind = encounter.Kind == RoomKind.Boss ? RoomKind.Boss : RoomKind.Combat;
      RoomInAct = kind == RoomKind.Combat ? Math.Max(0, start.RoomInAct - 1) : Math.Max(1, start.RoomInAct);
      directEncounter = encounter;
      directLayout = start.ResolveLayout(encounter);
      EnterRoom(new DoorView
      {
        Kind = kind,
        EncounterId = encounter.Id,
        LayoutId = directLayout.Id,
        Elite = start.Elite,
        Affixes = start.Affixes,
        Reward = start.Reward,
      });
      directEncounter = null;
      directLayout = null;
      return;
    }
    GenerateDoors();
    dirty = true;
  }

  // ---- Rooms ----

  private RoomKind NextRoomKind() => RoomKind switch
  {
    RoomKind.Combat when RoomInAct >= SimConst.CombatRoomsPerAct => RoomKind.Shop,
    RoomKind.Shop => RoomKind.Boss,
    _ => RoomKind.Combat,
  };

  private void GenerateDoors()
  {
    doors.Clear();
    voteTimer = -1f;
    foreach (var p in players)
      if (p != null) p.Vote = -1;
    var layout = Layout!;
    var next = NextRoomKind();
    int nextAct = RoomKind == RoomKind.Boss ? Act + 1 : Act;
    if (next == RoomKind.Shop)
    {
      doors.Add(new DoorView { Kind = RoomKind.Shop, LayoutId = RoomLayouts.Sanctum.Id, Reward = RewardType.None, Position = layout.Doors[1] });
      dirty = true;
      return;
    }
    if (next == RoomKind.Boss)
    {
      var bosses = new List<EncounterDef>();
      Content.EncountersFor(RoomKind.Boss, Act, bosses);
      if (bosses.Count == 0) Content.EncountersFor(RoomKind.Boss, 1, bosses);
      var boss = bosses[runRng.Next(bosses.Count)];
      doors.Add(new DoorView
      {
        Kind = RoomKind.Boss,
        EncounterId = boss.Id,
        LayoutId = PickLayout(boss).Id,
        Reward = RewardType.Legendary,
        Position = layout.Doors[1],
      });
      dirty = true;
      return;
    }

    var pool = new List<EncounterDef>();
    Content.EncountersFor(RoomKind.Combat, nextAct, pool);
    int nextRoomInAct = RoomKind == RoomKind.Boss ? 1 : RoomInAct + 1;
    float eliteChance = 0.2f + 0.1f * (nextAct - 1) + 0.05f * nextRoomInAct;
    int elites = 0;
    var usedRewards = new List<RewardType>();
    var played = new List<string>();
    foreach (var r in Stats.Rooms)
      if (r.Act == nextAct) played.Add(r.Encounter);
    var picks = new List<EncounterDef>();
    DoorRules.PickEncounters(runRng, pool, played, 4, picks);
    for (int i = 0; i < picks.Count; i++)
    {
      var encounter = picks[i];
      bool elite = encounter.AllowElite && elites < 2 && i < 3 && runRng.Chance(eliteChance);
      if (elite) elites++;
      var door = new DoorView
      {
        Kind = RoomKind.Combat,
        EncounterId = encounter.Id,
        LayoutId = PickLayout(encounter).Id,
        Elite = elite,
        Affixes = elite ? RollAffixes(nextAct) : EliteAffix.None,
        Reward = RollReward(usedRewards),
        Position = layout.Doors[i],
      };
      usedRewards.Add(door.Reward);
      doors.Add(door);
    }
    dirty = true;
  }

  private RoomLayoutDef PickLayout(EncounterDef encounter)
  {
    if (encounter.Layouts is { Length: > 0 } allowed) return allowed[runRng.Next(allowed.Length)];
    var layouts = new List<RoomLayoutDef>();
    Content.CombatLayouts(layouts);
    return layouts[runRng.Next(layouts.Count)];
  }

  private static readonly EliteAffix[] AffixPool =
  {
    EliteAffix.Hasted, EliteAffix.Shielded, EliteAffix.Volatile, EliteAffix.Vampiric, EliteAffix.Frenzied, EliteAffix.Juggernaut,
    EliteAffix.Molten, EliteAffix.Warded,
  };

  private EliteAffix RollAffixes(int act)
  {
    var result = EliteAffix.None;
    int count = act >= 2 ? 2 : 1;
    for (int i = 0; i < count; i++)
    {
      EliteAffix pick;
      do pick = AffixPool[runRng.Next(AffixPool.Length)];
      while (!EnemyScaling.AffixFits(result, pick));
      result |= pick;
    }
    return result;
  }

  private RewardType RollReward(List<RewardType> used)
  {
    bool socketUseful = false;
    foreach (var p in players)
    {
      if (p == null || !p.Connected) continue;
      foreach (int c in p.Build.SocketCounts) socketUseful |= c < SimConst.MaxSockets;
    }
    for (int attempt = 0; attempt < 6; attempt++)
    {
      int roll = runRng.Next(100);
      var type = roll < 20 ? RewardType.Gold : roll < 50 ? RewardType.Gem : roll < 75 ? RewardType.Shard : roll < 90 ? RewardType.Relic : RewardType.Socket;
      if (type == RewardType.Socket && !socketUseful) continue;
      if (used.Contains(type) && attempt < 5) continue;
      return type;
    }
    return RewardType.Gold;
  }

  private void UpdateVoting(float dt)
  {
    if (doors.Count == 0) return;
    int living = 0, inDoor = 0;
    foreach (var p in players)
    {
      if (p == null || !p.Connected || p.Hero == null) continue;
      int vote = -1;
      if (!p.Hero.Dead)
      {
        living++;
        for (int i = 0; i < doors.Count; i++)
        {
          if (Vector2.Distance(p.Hero.Position, doors[i].Position) > SimConst.DoorRadius) continue;
          vote = i;
          break;
        }
        if (vote >= 0) inDoor++;
      }
      if (vote != p.Vote)
      {
        p.Vote = vote;
        dirty = true;
      }
    }
    if (living == 0 || inDoor < living)
    {
      voteTimer = -1f;
      return;
    }
    if (voteTimer < 0f) voteTimer = living == 1 ? 0f : SimConst.DoorLockInSeconds;
    else voteTimer -= dt;
    if (voteTimer > 0f) return;

    Span<int> votes = stackalloc int[SimConst.MaxPlayers];
    int voteCount = 0;
    foreach (var p in players)
      if (p != null && p.Connected && p.Vote >= 0) votes[voteCount++] = p.Vote;
    int chosen = ResolveVote(votes.Slice(0, voteCount), doors.Count, runRng);
    World.Emit(new SimEvent { Type = SimEventType.DoorChosen, Def = chosen });
    EnterRoom(doors[chosen]);
  }

  /// <summary>Resolves a vote outcome the way the host does (majority, ties broken by <paramref name="rng"/>). Exposed for tests.</summary>
  public static int ResolveVote(ReadOnlySpan<int> votes, int doorCount, Rng rng)
  {
    Span<int> counts = stackalloc int[Math.Max(1, doorCount)];
    foreach (int v in votes)
      if ((uint)v < (uint)doorCount) counts[v]++;
    int best = 0;
    for (int i = 0; i < doorCount; i++) best = Math.Max(best, counts[i]);
    int tied = 0;
    for (int i = 0; i < doorCount; i++) if (counts[i] == best) tied++;
    int pick = rng.Next(tied);
    for (int i = 0; i < doorCount; i++)
      if (counts[i] == best && pick-- == 0) return i;
    return 0;
  }

  private void EnterRoom(DoorView door)
  {
    if (door.Kind == RoomKind.Combat && RoomKind == RoomKind.Boss)
    {
      Act++;
      RoomInAct = 0;
    }
    RoomKind = door.Kind;
    if (RoomKind == RoomKind.Combat) RoomInAct++;
    RoomNumber++;
    Encounter = directEncounter ?? Content.Encounters.Get(door.EncounterId);
    Layout = directLayout ?? Content.Layouts.Get(door.LayoutId) ?? RoomLayouts.OpenCourt;
    Elite = door.Elite;
    Affixes = door.Affixes;
    RoomReward = door.Reward;
    doors.Clear();
    voteTimer = -1f;

    World.LoadRoom(Layout);
    int index = 0;
    foreach (var p in players)
    {
      if (p?.Hero == null || !p.Connected) continue;
      var hero = p.Hero;
      if (hero.Dead) World.ReviveHero(hero, Layout.PlayerStarts[0], SimConst.StandUpHpFraction, 0f);
      if (hero.Hero != null)
      {
        hero.Hero.Life = HeroLife.Alive;
        hero.Hero.RespawnTimer = 0f;
      }
      World.Teleport(hero, Layout.PlayerStarts[index++ % Layout.PlayerStarts.Length]);
      World.ApplyStatus(hero, StatusType.Invulnerable, 1.5f, 1f, hero.Id);
      p.Vote = -1;
      p.Shop.Clear();
    }

    currentRoom = new RoomRecord
    {
      Act = Act,
      RoomInAct = RoomInAct,
      RoomNumber = RoomNumber,
      Kind = RoomKind,
      Encounter = Encounter?.Key ?? RoomKind.ToString(),
      Elite = Elite,
      StartTick = TickNumber,
    };
    Stats.Rooms.Add(currentRoom);
    World.Emit(new SimEvent { Type = SimEventType.RoomEntered, Def = Encounter?.Id ?? -1, Amount = RoomNumber, Sub = (byte)RoomKind });

    if (RoomKind == RoomKind.Shop)
    {
      Phase = RunPhase.Cleared;
      foreach (var p in players)
      {
        if (p == null || !p.Connected) continue;
        RewardRoller.RollShop(runRng, p.Build, p.Shop);
        p.RerollCost = 30;
      }
      currentRoom.EndTick = TickNumber;
      currentRoom.Cleared = true;
      GenerateDoors();
    }
    else if (Encounter != null)
    {
      Phase = RunPhase.Combat;
      int n = scalingPlayers > 0 ? scalingPlayers : Math.Max(1, PlayerCount);
      World.EnemyHpMult = EnemyHpScale(Act, RoomKind == RoomKind.Boss ? 1 : RoomInAct, n) * (Elite ? EnemyScaling.EliteHp(Act) : 1f);
      World.EnemyDamageMult = EnemyDamageScale(Act, RoomKind == RoomKind.Boss ? 1 : RoomInAct) * EnemyScaling.PlayerDamage(n) * (Elite ? 1.1f : 1f);
      World.RoomAffixes = Affixes;
      World.Director.Begin(Encounter, Act, n, RoomKind == RoomKind.Boss ? 1 : RoomInAct);
    }
    else
    {
      Phase = RunPhase.Cleared;
      GenerateDoors();
    }
    dirty = true;
  }

  /// <summary>Enemy hp multiplier for trash (see <see cref="EnemyScaling"/>; captains and bosses scale further on arrival).</summary>
  public static float EnemyHpScale(int act, int roomInAct, int players) =>
    EnemyScaling.ActHp(act) * EnemyScaling.DepthHp(roomInAct) * EnemyScaling.PlayerHp(UnitRank.Trash, players);

  /// <summary>Enemy damage by act and depth (the party-size factor is <see cref="EnemyScaling.PlayerDamage"/>).</summary>
  public static float EnemyDamageScale(int act, int roomInAct) =>
    EnemyScaling.ActDamage(act) * EnemyScaling.DepthDamage(roomInAct);

  private void ClearRoom()
  {
    Phase = RunPhase.Cleared;
    if (currentRoom != null)
    {
      currentRoom.EndTick = TickNumber;
      currentRoom.Cleared = true;
    }
    World.Emit(new SimEvent { Type = SimEventType.RoomCleared, Amount = RoomNumber });
    World.Director.Finish();
    World.ClearHostiles();

    foreach (var p in players)
    {
      if (p?.Hero == null || !p.Connected) continue;
      var hero = p.Hero;
      if (hero.Dead)
      {
        World.ReviveHero(hero, StandUpPosition(hero), SimConst.StandUpHpFraction, 1f);
        hero.Hero!.Life = HeroLife.Alive;
        hero.Hero.RespawnTimer = 0f;
        World.Emit(new SimEvent { Type = SimEventType.HeroRevived, Target = hero.Id, Source = p.Id, Pos = hero.Position });
      }
      else World.Heal(hero, hero.MaxHp * SimConst.RoomClearHealFraction, null, -1);
    }

    bool boss = RoomKind == RoomKind.Boss;
    int gold = boss ? 120 + 40 * Act : 25 + 10 * Act;
    if (Elite) gold = gold * 3 / 2;
    bool forfeited = World.Director.RewardForfeited;
    if (RoomReward == RewardType.Gold && !forfeited) gold += (60 + 30 * Act) * (Elite ? 3 : 2) / 2;
    gold += World.Director.BonusGold;
    foreach (var p in players)
    {
      if (p == null || !p.Connected) continue;
      float find = p.Hero?.Hero?.Stats[StatId.GoldFind] ?? 1f;
      int amount = (int)MathF.Round(gold * find);
      p.Build.Gold += amount;
      World.Emit(new SimEvent { Type = SimEventType.GoldGained, Target = p.Id, Amount = amount });
      if (!forfeited) GiveRoomReward(p, boss ? RewardType.Legendary : RoomReward, Elite);
    }
    dirty = true;

    if (boss && Act >= SimConst.Acts)
    {
      EndRun(true);
      return;
    }
    GenerateDoors();
    dirty = true;
  }

  /// <summary>
  /// Where a fallen hero stands up: by a living ally (else where they fell), moved to the nearby
  /// spot with the fewest enemies around it, so a respawn in a horde is not straight into the crowd.
  /// </summary>
  private Vector2 StandUpPosition(Unit hero)
  {
    var anchor = hero.Position;
    foreach (var p in players)
    {
      if (p?.Hero == null || p.Hero == hero || p.Hero.Dead) continue;
      anchor = p.Hero.Position;
      break;
    }
    const float clear = 350f;
    int bestCount = World.CountUnits(anchor, clear, hero.Team, hostile: true);
    if (bestCount == 0) return anchor;
    var room = World.Room;
    var best = anchor;
    float bestScore = bestCount;
    for (int ring = 1; ring <= 3; ring++)
    {
      float d = 300f * ring;
      for (int i = 0; i < 12; i++)
      {
        var at = room.ClampToBounds(anchor + MathX.FromAngle(i * MathF.Tau / 12f) * d, hero.Radius);
        if (room.IsBlocked(at, hero.Radius)) continue;
        float score = World.CountUnits(at, clear, hero.Team, hostile: true) + d / 300f;
        if (score >= bestScore) continue;
        bestScore = score;
        best = at;
      }
    }
    return best;
  }

  private void GiveRoomReward(PlayerSlot p, RewardType type, bool elite)
  {
    switch (type)
    {
      case RewardType.Gem:
        AddOffer(p, RewardRoller.Gems(runRng, p.Build, elite ? 4 : 3, elite ? 2 : 1));
        break;
      case RewardType.Shard:
        AddOffer(p, RewardRoller.Shards(runRng, p.Build, 3, elite));
        break;
      case RewardType.Relic:
        AddOffer(p, RewardRoller.Relics(runRng, p.Build, elite ? 4 : 3));
        break;
      case RewardType.Socket:
        AddOffer(p, RewardRoller.Sockets(p.Build));
        if (elite)
        {
          var bonus = RewardRoller.Gems(runRng, p.Build, 1, 1);
          if (bonus.Options.Count > 0) p.Build.AddGem(bonus.Options[0].DefId, 1);
        }
        break;
      case RewardType.Legendary:
      {
        var offer = RewardRoller.Legendaries(runRng, p.Build, 3);
        AddOffer(p, offer.Options.Count > 0 ? offer : RewardRoller.Relics(runRng, p.Build, 3));
        break;
      }
    }
  }

  private void AddOffer(PlayerSlot p, RewardOffer offer)
  {
    if (offer.Options.Count == 0) return;
    offer.OfferId = nextOfferId++;
    p.Offers.Add(offer);
    World.Emit(new SimEvent { Type = SimEventType.RewardOffered, Target = p.Id, Def = offer.OfferId, Sub = (byte)offer.Type });
    dirty = true;
  }

  private void EndRun(bool victory)
  {
    Phase = victory ? RunPhase.Victory : RunPhase.Defeat;
    if (currentRoom != null && currentRoom.EndTick < 0) currentRoom.EndTick = TickNumber;
    World.Emit(new SimEvent { Type = SimEventType.RunEnded, Sub = (byte)(victory ? 1 : 0) });
    doors.Clear();
    dirty = true;
  }

  // ---- Lives ----

  private void UpdateLives(float dt)
  {
    foreach (var p in players)
    {
      var hero = p?.Hero;
      if (p == null || hero?.Hero == null || !p.Connected) continue;
      var h = hero.Hero;
      if (h.Life != HeroLife.Respawning) continue;
      h.RespawnTimer -= dt;
      if (h.RespawnTimer > 0f) continue;
      World.ReviveHero(hero, StandUpPosition(hero), 1f, SimConst.RespawnInvulnerableSeconds);
      h.Life = HeroLife.Alive;
      h.RespawnTimer = 0f;
      World.Emit(new SimEvent { Type = SimEventType.HeroRevived, Target = hero.Id, Source = p.Id, Pos = hero.Position });
    }
  }

  private bool AllHeroesOut()
  {
    bool any = false;
    foreach (var p in players)
    {
      if (p?.Hero?.Hero == null || !p.Connected) continue;
      any = true;
      if (p.Hero.Hero.Life != HeroLife.Downed) return false;
    }
    return any;
  }

  void IWorldListener.OnUnitKilled(Unit victim, Unit? killer, int killerPlayer)
  {
    if (victim.Hero != null)
    {
      var p = Get(victim.Hero.PlayerId);
      if (p == null) return;
      Stats.Players[p.Id].Deaths++;
      if (currentRoom != null) currentRoom.Deaths++;
      var h = victim.Hero;
      bool respawn;
      if (Phase == RunPhase.Cleared)
      {
        h.Life = HeroLife.Respawning;
        h.RespawnTimer = 3f;
        respawn = true;
      }
      else if (p.Build.Lives > 0)
      {
        p.Build.Lives--;
        h.Life = HeroLife.Respawning;
        h.RespawnTimer = SimConst.RespawnSeconds;
        respawn = true;
      }
      else
      {
        h.Life = HeroLife.Downed;
        respawn = false;
      }
      World.Emit(new SimEvent
      {
        Type = SimEventType.HeroDowned,
        Target = victim.Id,
        Source = p.Id,
        Flags = respawn ? SimEventFlags.HasRespawn : SimEventFlags.None,
        Pos = victim.Position,
      });
      dirty = true;
      return;
    }
    if (victim.Team == Team.Enemies && (uint)killerPlayer < SimConst.MaxPlayers) Stats.Players[killerPlayer].Kills++;
  }

  void IWorldListener.OnDamageDealt(int sourcePlayer, int abilityId, Unit target, float amount)
  {
    if (target.Hero != null)
    {
      Stats.Players[target.Hero.PlayerId].DamageTaken += amount;
      return;
    }
    if ((uint)sourcePlayer >= SimConst.MaxPlayers) return;
    Stats.Players[sourcePlayer].DamageDealt += amount;
    var key = (sourcePlayer, abilityId);
    Stats.DamageByAbility[key] = Stats.DamageByAbility.TryGetValue(key, out double d) ? d + amount : amount;
  }

}
