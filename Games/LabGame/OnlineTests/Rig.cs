using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Net;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// One host and its clients on a loopback relay with simulated latency, all stepped by a
/// manual clock at 60 frames per second (so a whole run takes seconds, not minutes, and latency
/// is exact). Optionally records the host's state per tick and checks every client against it:
/// everything but the fodder exactly, the fodder by id, kind and look exactly and by position
/// within statistics (near / far from that client's hero).
/// </summary>
public sealed class Rig : IDisposable
{
  public const float Dt = 1f / 60f;
  /// <summary>Longest frame time the game passes on (GameMain.MaxFrameSeconds): a longer freeze loses time.</summary>
  public const double MaxFrameSeconds = 0.25;

  public readonly ManualClock Clock = new();
  public readonly LoopbackRelay Relay = new();
  public readonly TestNetwork Net;
  public readonly HostSession Host;
  public readonly List<ClientSession> Clients = new();
  public readonly List<BotController?> ClientBots = new();
  public readonly List<ClientCheck> Checks = new();
  public readonly RelayLimit HostLimit;
  public readonly Traffic HostUp;
  public BotController? HostBot;
  public double Time;
  public int Frames;
  /// <summary>Record the host's snapshots and events and check every client against them.</summary>
  public bool Verify;
  /// <summary>Runs before the clients update in every frame, after the host (scripts set inputs here).</summary>
  public Action? BeforeClients;
  /// <summary>Clients not updated (simulating a stalled tab) are skipped while true.</summary>
  public readonly HashSet<int> Frozen = new();
  /// <summary>
  /// Per client: the length in seconds of each of its frames (slow or uneven frame rates), null
  /// for one frame per rig frame. A paced client is updated on the first rig frame at or after
  /// its next frame time, with the real time since its last frame.
  /// </summary>
  public readonly List<Func<double>?> ClientPacing = new();
  /// <summary>Per client: its game clock's rate against real time (1 = real time; 0.85 = a game that cannot keep up and loses time).</summary>
  public readonly List<double> ClientTimeScale = new();
  private readonly List<double> clientLast = new(), clientNext = new();
  /// <summary>The host's frame lengths in seconds (slow or uneven host), null for one frame per rig frame.</summary>
  public Func<double>? HostPacing;
  private double hostLast, hostNext;
  /// <summary>After every client update: client index and its frame time.</summary>
  public Action<int, float>? AfterClient;
  public bool HostFrozen;

  /// <summary>The host's state per tick, for checking clients (filled while <see cref="Verify"/>).</summary>
  public readonly HostRecorder Recorder = new();

  public Rig(ulong seed, double latencyMs = 0, double jitterMs = 0, OnlineOptions? hostOptions = null, DirectStart? start = null)
  {
    Net = new TestNetwork(Relay, Clock, latencyMs, jitterMs);
    Host = new HostSession(Net, "Host", seed, hostOptions, start);
    HostLimit = RelayLimit.Host(() => Clock.Seconds);
    HostUp = new Traffic(() => Clock.Seconds);
    Host.OnSent = (frames, wire) =>
    {
      HostLimit.Take(frames, wire);
      HostUp.Add(wire);
    };
    Host.BeforeTick += _ =>
    {
      Record();
      HostBot?.Update();
    };
    // The room exists after the first update.
    Frame();
  }

  public string Code => Host.RoomCode ?? throw new InvalidOperationException("no room yet");

  public ClientSession Join(string name, OnlineOptions? options = null, string? code = null)
  {
    var c = (ClientSession)OnlineSessions.Join(Net, code ?? Code, name, options);
    Clients.Add(c);
    ClientBots.Add(null);
    ClientPacing.Add(null);
    ClientTimeScale.Add(1.0);
    clientLast.Add(Time);
    clientNext.Add(Time);
    Checks.Add(new ClientCheck(Recorder, () => Verify, c, Clients.Count - 1));
    return c;
  }

  public MeteredClient Meter(int client) => Net.Clients[client];

  public BotController AddHostBot(int heroIndex, ulong seed)
  {
    HostBot = new BotController(Host, Content.Heroes.All[heroIndex % Content.Heroes.Count].Id, seed);
    return HostBot;
  }

  public BotController AddClientBot(int client, int heroIndex, ulong seed)
  {
    var bot = new BotController(Clients[client], Content.Heroes.All[heroIndex % Content.Heroes.Count].Id, seed);
    ClientBots[client] = bot;
    return bot;
  }

  public void Frame()
  {
    Clock.Advance(Dt);
    Time += Dt;
    Frames++;
    if (!HostFrozen)
    {
      float hostDt = Dt;
      bool due = true;
      if (HostPacing != null)
      {
        due = Time + 1e-9 >= hostNext;
        hostDt = (float)Math.Min(Time - hostLast, MaxFrameSeconds);
        if (due)
        {
          hostLast = Time;
          hostNext = Time + HostPacing();
        }
      }
      if (due)
      {
        Host.Update(hostDt);
        Record();
      }
    }
    BeforeClients?.Invoke();
    for (int i = 0; i < Clients.Count; i++)
    {
      if (Frozen.Contains(i)) continue;
      float dt = Dt;
      if (ClientPacing[i] is { } pace)
      {
        if (Time + 1e-9 < clientNext[i]) continue;
        // The game hands a frame at most a quarter second (GameMain.MaxFrameSeconds).
        dt = (float)Math.Min(Time - clientLast[i], MaxFrameSeconds);
        clientLast[i] = Time;
        clientNext[i] = Time + pace();
      }
      dt = (float)(dt * ClientTimeScale[i]);
      ClientBots[i]?.Update();
      long a0 = GC.GetAllocatedBytesForCurrentThread();
      Clients[i].Update(dt);
      Checks[i].Allocated += GC.GetAllocatedBytesForCurrentThread() - a0;
      Checks[i].AfterUpdate();
      AfterClient?.Invoke(i, dt);
    }
    HostUp.Tick();
    foreach (var m in Net.Clients)
    {
      m.Down.Tick();
      m.Up.Tick();
    }
  }

  /// <summary>Lets a client (or several) skip frames: the rig then hands it the whole gap as one long frame.</summary>
  public void FrameWithStall(int client, float stalledSeconds)
  {
    int frames = (int)Math.Round(stalledSeconds / Dt);
    Frozen.Add(client);
    for (int i = 0; i < frames; i++) Frame();
    Frozen.Remove(client);
    // The stalled client's next frame is one long frame.
    ClientBots[client]?.Update();
    Clients[client].Update(stalledSeconds);
    Checks[client].AfterUpdate();
  }

  public void Run(int frames)
  {
    for (int i = 0; i < frames; i++) Frame();
  }

  public bool RunUntil(Func<bool> done, double maxSeconds)
  {
    double end = Time + maxSeconds;
    while (Time < end)
    {
      if (done()) return true;
      Frame();
    }
    return done();
  }

  public void JoinAllConnected(double maxSeconds = 10)
  {
    bool ok = RunUntil(() => Clients.TrueForAll(c => c.State == OnlineState.Connected), maxSeconds);
    if (!ok)
    {
      var texts = new List<string>();
      foreach (var c in Clients) texts.Add($"{c.State}: {c.StatusText}");
      throw new AssertFailed("clients did not connect: " + string.Join("; ", texts));
    }
  }

  // ---- Host record ----

  private void Record()
  {
    if (Verify) Recorder.Record(Host);
  }

  public byte[]? HostSnapshotBytes(int tick) => Recorder.SnapshotBytes(tick);
  public FodderRecord? HostFodder(int tick) => Recorder.Fodder(tick);
  public (int Count, ulong Hash) HostEvents(int tick) => Recorder.Events(tick);

  public void Dispose()
  {
    foreach (var c in Clients) c.Dispose();
    Host.Dispose();
  }
}

public static class EventHash
{
  public static ulong Mix(ulong h, ulong v) => (h ^ v) * 1099511628211UL + 0x9E3779B97F4A7C15UL;

  /// <summary>Hash of the event's wire form (so host and client agree despite quantization); the tick is the caller's key.</summary>
  public static ulong Of(in SimEvent e, ByteWriter scratch)
  {
    scratch.Reset();
    e.Write(scratch);
    ulong h = 1469598103934665603UL;
    foreach (byte b in scratch.WrittenSpan) h = (h ^ b) * 1099511628211UL;
    return h;
  }
}

/// <summary>Per client: checks each new state against the host's record and collects released events.</summary>
public sealed class ClientCheck
{
  private readonly HostRecorder rig;
  private readonly ClientSession client;
  private readonly ByteWriter writer = new(8192);
  private readonly List<SimEvent> drained = new(256);
  private readonly Dictionary<int, (int Count, ulong Hash)> events = new();
  private int lastCheckedTick = -1;
  private readonly Func<bool> verify;

  public ClientCheck(HostRecorder rig, Func<bool> verify, ClientSession client, int index)
  {
    this.rig = rig;
    this.verify = verify;
    this.client = client;
    Index = index;
  }

  public int Index { get; }
  /// <summary>Bytes allocated by the client's Update calls (the loopback relay's payload copies included).</summary>
  public long Allocated;
  public int StatesChecked { get; private set; }
  public int Mismatches { get; private set; }
  public string FirstMismatch { get; private set; } = "";
  public int EventsReceived { get; private set; }
  /// <summary>Events handed out after the display had already passed their tick (they arrived late).</summary>
  public int EventsLate { get; private set; }
  /// <summary>Events handed out before their tick was due (must be zero).</summary>
  public int EventsEarly { get; private set; }
  public int FirstEventTick { get; private set; } = -1;
  /// <summary>Optional: called for every event the client hands out.</summary>
  public Action<SimEvent>? OnEvent;

  /// <summary>Frames drawn with the render clock pinned to the newest state (the next one was late: a visible hitch).</summary>
  public int StarvedFrames { get; private set; }
  public int Frames { get; private set; }

  public void AfterUpdate()
  {
    if (client.State == OnlineState.Connected && client.Timeline.Count > 1)
    {
      Frames++;
      if (client.Timeline.RenderTick >= client.Timeline.NewestTick) StarvedFrames++;
    }
    drained.Clear();
    client.DrainEvents(drained);
    double render = client.Timeline.RenderTick;
    foreach (var e in drained)
    {
      EventsReceived++;
      if (FirstEventTick < 0) FirstEventTick = e.Tick;
      if (e.Tick > render + 1.0001) EventsEarly++;
      if (e.Tick < render - 0.0001) EventsLate++;
      events.TryGetValue(e.Tick, out var v);
      events[e.Tick] = (v.Count + 1, EventHash.Mix(v.Hash, EventHash.Of(e, writer)));
      OnEvent?.Invoke(e);
    }
    if (!verify()) return;
    var newest = client.NewestSnapshot;
    if (newest == null || newest.Tick == lastCheckedTick) return;
    lastCheckedTick = newest.Tick;
    var expected = rig.SnapshotBytes(newest.Tick);
    if (expected == null) return;
    int all = newest.UnitCount;
    int tail = FodderModel.TailStart(newest);
    writer.Reset();
    newest.UnitCount = tail;
    newest.Write(writer);
    newest.UnitCount = all;
    StatesChecked++;
    CheckFodder(newest, tail);
    if (writer.WrittenSpan.SequenceEqual(expected)) return;
    Mismatches++;
    if (FirstMismatch.Length == 0)
    {
      int at = 0;
      var mine = writer.WrittenSpan;
      while (at < mine.Length && at < expected.Length && mine[at] == expected[at]) at++;
      FirstMismatch = $"tick {newest.Tick}: {writer.Length} bytes vs host {expected.Length}, first difference at byte {at}: {Describe(expected, newest)}";
    }
  }

  // Fodder against the host's record of the same tick.
  public readonly ErrorStats FodderNear = new();
  public readonly ErrorStats FodderFar = new();
  public long FodderChecked, FodderMissing, FodderExtra, FodderKindWrong, FodderLookWrong, FodderStale, FodderHealthWrong;
  /// <summary>Elite (affixed) fodder checked, health included.</summary>
  public long FodderElites;
  /// <summary>Of them, shown hurt or shielded (the health records at work).</summary>
  public long FodderElitesHurt;
  public int FodderStates;
  /// <summary>Ticks from a fodder's birth on the host to the state that brought it to this client.</summary>
  public long SpawnLagSum, SpawnLagCount;
  public int SpawnLagMax;
  private int[] bornSeen = new int[256];
  public string FirstFodderProblem { get; private set; } = "";

  /// <summary>Starts the fodder statistics afresh (membership counts too).</summary>
  public void ResetFodderStats()
  {
    FodderNear.Clear();
    FodderFar.Clear();
    FodderChecked = FodderMissing = FodderExtra = FodderKindWrong = FodderLookWrong = FodderStale = FodderHealthWrong = FodderElites = FodderElitesHurt = 0;
    FodderStates = 0;
    SpawnLagSum = SpawnLagCount = 0;
    SpawnLagMax = 0;
  }

  private void CheckFodder(Snapshot mine, int tail)
  {
    var rec = rig.Fodder(mine.Tick);
    if (rec == null) return;
    FodderStates++;
    bool hasHero = rec.HeroOf(client.LocalPlayerId, out var hero);
    int i = tail, j = 0;
    while (i < mine.UnitCount || j < rec.Count)
    {
      int ci = i < mine.UnitCount ? mine.Units[i].Id : int.MaxValue;
      int hj = j < rec.Count ? rec.Ids[j] : int.MaxValue;
      if (ci < hj)
      {
        FodderExtra++;
        Problem($"tick {mine.Tick}: client shows fodder {ci - SimConst.FodderIdBase} the host does not have");
        i++;
        continue;
      }
      if (hj < ci)
      {
        FodderMissing++;
        Problem($"tick {mine.Tick}: client lacks fodder {hj - SimConst.FodderIdBase}");
        j++;
        continue;
      }
      ref var u = ref mine.Units[i];
      FodderChecked++;
      if (u.DefId != rec.Defs[j] || u.Rank != UnitRank.Fodder || u.MaxHp != rec.MaxHp[j])
      {
        FodderKindWrong++;
        Problem($"tick {mine.Tick}: fodder {hj - SimConst.FodderIdBase} def {u.DefId}/{rec.Defs[j]} max hp {u.MaxHp}/{rec.MaxHp[j]}");
      }
      if (u.Affixes != EliteAffix.None && !SameHealth(in u, rec.Health[j]))
      {
        FodderHealthWrong++;
        Problem($"tick {mine.Tick}: elite fodder {hj - SimConst.FodderIdBase} hp {u.Hp}/{u.MaxHp} shield {u.Shield} vs host packed {rec.Health[j]}");
      }
      if (u.Affixes != EliteAffix.None)
      {
        FodderElites++;
        if (u.Hp < u.MaxHp || u.Shield > 0f) FodderElitesHurt++;
      }
      if (FodderModel.PackLook(u.Action, u.Statuses) != rec.Looks[j])
      {
        FodderLookWrong++;
        Problem($"tick {mine.Tick}: fodder {hj - SimConst.FodderIdBase} look {u.Action}/{u.Statuses} vs host {rec.Looks[j]}");
      }
      int slot = hj - SimConst.FodderIdBase;
      int born = client.Fodder.BornTick(slot);
      if (slot >= bornSeen.Length) Array.Resize(ref bornSeen, Math.Max(slot + 1, bornSeen.Length * 2));
      if (born >= 0 && born != bornSeen[slot] && born >= rec.Born[j])
      {
        bornSeen[slot] = born;
        int lag = born - rec.Born[j];
        SpawnLagSum += lag;
        SpawnLagCount++;
        SpawnLagMax = Math.Max(SpawnLagMax, lag);
      }
      if (born >= 0 && born < rec.Born[j])
      {
        FodderStale++;
        Problem($"tick {mine.Tick}: fodder {hj - SimConst.FodderIdBase} is the enemy born at {born}, the host's was born at {rec.Born[j]}");
      }
      var hostPos = new Vector2(rec.X[j], rec.Y[j]);
      float e = Vector2.Distance(u.Position, hostPos);
      if (hasHero && Vector2.DistanceSquared(hostPos, hero) > 1200f * 1200f) FodderFar.Add(e);
      else FodderNear.Add(e);
      i++;
      j++;
    }
  }

  /// <summary>The client's elite hp and shield are the host's coarse values.</summary>
  private static bool SameHealth(in UnitState u, uint packed) => FodderModel.PackHealth(u.Hp, u.Shield, u.MaxHp) == packed;

  private void Problem(string text)
  {
    if (FirstFodderProblem.Length == 0) FirstFodderProblem = text;
  }

  /// <summary>Fodder exactly right in membership, kind and look; positions within the accuracy targets near the hero.</summary>
  public void AssertFodder(double nearMean = 20, double nearP99 = 60)
  {
    Check.Equal(0L, FodderMissing + FodderExtra + FodderKindWrong + FodderLookWrong + FodderStale + FodderHealthWrong, FirstFodderProblem);
    Check.AtMost(nearMean, FodderNear.Mean, "near fodder mean error");
    Check.AtMost(nearP99, FodderNear.Percentile(0.99), "near fodder p99 error");
  }

  private static string Describe(byte[] expected, Snapshot mine)
  {
    var host = new Snapshot();
    var r = new ByteReader(expected);
    Snapshot.Read(ref r, host);
    for (int i = 0; i < Math.Min(host.UnitCount, mine.UnitCount); i++)
    {
      var a = host.Units[i];
      var b = mine.Units[i];
      if (!a.Equals(b)) return $"unit {i} id {a.Id}/{b.Id} pos {a.Position}/{b.Position} facing {a.Facing}/{b.Facing} action {a.Action}/{b.Action} hp {a.Hp}/{b.Hp} statuses {a.Statuses}/{b.Statuses}";
    }
    for (int i = 0; i < Math.Min(host.HeroCount, mine.HeroCount); i++)
      if (host.Heroes[i].MoveSpeed != mine.Heroes[i].MoveSpeed) return $"hero {i} move speed {host.Heroes[i].MoveSpeed}/{mine.Heroes[i].MoveSpeed}";
    return "units and hero speeds equal";
  }

  /// <summary>Compares the events handed out with the host's, tick by tick, over the range this client has fully displayed.</summary>
  public (int TicksCompared, int Bad, string FirstBad) CompareEvents()
  {
    int from = client.FirstKeyframeTick;
    int to = Math.Min((int)Math.Floor(client.Timeline.RenderTick + 1.0), client.Timeline.NewestTick);
    int bad = 0;
    string first = "";
    for (int t = from; t <= to; t++)
    {
      var host = rig.Events(t);
      events.TryGetValue(t, out var mine);
      if (host == mine) continue;
      bad++;
      if (first.Length == 0) first = $"tick {t}: host {host.Count} events, client {mine.Count}";
    }
    return (Math.Max(0, to - from + 1), bad, first);
  }
}

/// <summary>The host's fodder at one tick (tests compare clients against it).</summary>
public sealed class FodderRecord
{
  public const int Ticks = 128;
  public int Tick = -1;
  public int Count;
  public int[] Ids = new int[256], Defs = new int[256], Born = new int[256];
  public float[] X = new float[256], Y = new float[256], MaxHp = new float[256];
  public ulong[] Looks = new ulong[256];
  /// <summary>Packed coarse health of elites (<see cref="FodderModel.PackHealth"/>).</summary>
  public uint[] Health = new uint[256];
  private readonly Vector2[] heroes = new Vector2[SimConst.MaxPlayers];
  private readonly bool[] hasHero = new bool[SimConst.MaxPlayers];

  internal void Fill(Snapshot s, int tail, FodderTrack track)
  {
    Tick = s.Tick;
    Count = s.UnitCount - tail;
    if (Ids.Length < Count)
    {
      int n = Math.Max(Count, Ids.Length * 2);
      Ids = new int[n];
      Defs = new int[n];
      Born = new int[n];
      X = new float[n];
      Y = new float[n];
      MaxHp = new float[n];
      Looks = new ulong[n];
      Health = new uint[n];
    }
    for (int i = 0; i < Count; i++)
    {
      ref var u = ref s.Units[tail + i];
      Ids[i] = u.Id;
      Defs[i] = u.DefId;
      Born[i] = track.Born[u.Id - SimConst.FodderIdBase];
      X[i] = u.Position.X;
      Y[i] = u.Position.Y;
      MaxHp[i] = u.MaxHp;
      Looks[i] = FodderModel.PackLook(u.Action, u.Statuses);
      Health[i] = FodderModel.PackHealth(u.Hp, u.Shield, u.MaxHp);
    }
    for (int p = 0; p < SimConst.MaxPlayers; p++)
    {
      hasHero[p] = false;
      if (!s.TryGetHero(p, out var hero) || !s.TryGetUnit(hero.UnitId, out var unit)) continue;
      hasHero[p] = true;
      heroes[p] = unit.Position;
    }
  }

  public bool HeroOf(int player, out Vector2 position)
  {
    position = default;
    if ((uint)player >= (uint)hasHero.Length || !hasHero[player]) return false;
    position = heroes[player];
    return true;
  }
}

/// <summary>
/// The host's state tick by tick as clients should see it: official bytes without the fodder
/// (quantized as decoded), the fodder of recent ticks, and a hash of each tick's events.
/// </summary>
public sealed class HostRecorder
{
  private readonly Dictionary<int, byte[]> snapshots = new();
  private readonly FodderTrack track = new();
  private readonly FodderRecord[] fodderRing = new FodderRecord[FodderRecord.Ticks];
  private readonly Dictionary<int, (int Count, ulong Hash)> events = new();
  private int lastTick = -1;
  private readonly ByteWriter writer = new(8192);
  private readonly Snapshot scratch = new();

  /// <summary>Records the host's current state (once per tick; call before every tick and after updates).</summary>
  public void Record(HostSession host)
  {
    var game = host.Game;
    int tick = game.TickNumber;
    if (tick == lastTick) return;
    lastTick = tick;
    var snap = host.CurrentSnapshot;
    int all = snap.UnitCount;
    int tail = FodderModel.TailStart(snap);
    writer.Reset();
    snap.UnitCount = tail;
    snap.Write(writer);
    snap.UnitCount = all;
    var r = new ByteReader(writer.WrittenSpan);
    Snapshot.Read(ref r, scratch);
    writer.Reset();
    scratch.Write(writer);
    snapshots[tick] = writer.ToArray();
    snapshots.Remove(tick - 900);
    track.Update(snap);
    var rec = fodderRing[tick % FodderRecord.Ticks] ??= new FodderRecord();
    rec.Fill(snap, tail, track);
    var tickEvents = game.TickEvents;
    if (tickEvents.Count > 0)
    {
      ulong h = 0;
      foreach (var e in tickEvents) h = EventHash.Mix(h, EventHash.Of(e, writer));
      events[tick] = (tickEvents.Count, h);
    }
  }

  public byte[]? SnapshotBytes(int tick) => snapshots.TryGetValue(tick, out var b) ? b : null;

  /// <summary>The host's fodder at <paramref name="tick"/>, if still recorded.</summary>
  public FodderRecord? Fodder(int tick)
  {
    var rec = fodderRing[tick % FodderRecord.Ticks];
    return rec != null && rec.Tick == tick ? rec : null;
  }

  public (int Count, ulong Hash) Events(int tick) => events.TryGetValue(tick, out var v) ? v : (0, 0UL);
}
