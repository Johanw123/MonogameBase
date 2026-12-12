using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// Scripted walks of three clients' heroes at a given latency: open ground, response to a key
/// press, stun, knockback, movement abilities (dash, blink), a room transition and a walk
/// through a room with obstacles. Measures the prediction error (host position after an
/// input vs the prediction after the same input), the visible correction and rubber-banding.
/// </summary>
public static class PredictionTests
{
  public static void Register(TestRunner t)
  {
    foreach (var (lat, jit) in new[] { (0.0, 0.0), (60.0, 10.0), (150.0, 25.0) })
      t.Add($"prediction {lat:0}ms", () => Run(lat, jit));
  }

  private sealed class Stat
  {
    public string Name = "";
    public double ErrSum;
    public int ErrCount;
    public float ErrMax;
    public float MaxOffset;
    public float MaxReversal;
    public int Jumps;
    public float Final = float.NaN;
    public int Snaps;
    public int Trials, Responded;
    public int Blocked, Steps;

    public void Merge(Stat o)
    {
      ErrSum += o.ErrSum;
      ErrCount += o.ErrCount;
      ErrMax = MathF.Max(ErrMax, o.ErrMax);
      MaxOffset = MathF.Max(MaxOffset, o.MaxOffset);
      MaxReversal = MathF.Max(MaxReversal, o.MaxReversal);
      Jumps += o.Jumps;
      if (!float.IsNaN(o.Final)) Final = float.IsNaN(Final) ? o.Final : MathF.Max(Final, o.Final);
      Snaps += o.Snaps;
      Trials += o.Trials;
      Responded += o.Responded;
      Blocked += o.Blocked;
      Steps += o.Steps;
    }
  }

  private sealed class Walker
  {
    public required ClientSession C;
    public required int Player;
    public required Random Rng;
    public Vector2 Dir;
    public bool Moving;
    public Vector2 Aim;
    public Vector2 Last;
    public bool HaveLast;
    public Stat Cur = new();
    public int SnapsAtStart;
    public bool ExpectJump;
    public int MovementSlot = -1;
    public string HeroName = "";
    public Vector2 HostLast;

    public bool TryDisplay(out Vector2 pos)
    {
      var snap = C.CurrentSnapshot;
      pos = default;
      if (!snap.TryGetHero(Player, out var h) || !snap.TryGetUnit(h.UnitId, out var u)) return false;
      pos = u.Position;
      return true;
    }

    public Vector2 Display => TryDisplay(out var p) ? p : throw new AssertFailed($"player {Player} has no hero on screen");

    public void Observe()
    {
      Cur.MaxOffset = MathF.Max(Cur.MaxOffset, C.Prediction.Offset.Length());
      if (!TryDisplay(out var pos))
      {
        HaveLast = false;
        return;
      }
      if (HaveLast)
      {
        var d = pos - Last;
        if (Moving) Cur.MaxReversal = MathF.Max(Cur.MaxReversal, -Vector2.Dot(d, Dir));
        // A dash covers about 27 units a frame; more than 60 is a visible jump.
        if (d.Length() > 60f && !ExpectJump) Cur.Jumps++;
      }
      Last = pos;
      HaveLast = true;
    }

    public void Begin(string name)
    {
      Cur = new Stat { Name = name };
      C.Prediction.ResetErrorTotals();
      SnapsAtStart = C.Prediction.Snaps;
      ExpectJump = false;
    }

    public Stat End(Vector2 hostPosition)
    {
      Cur.ErrSum = C.Prediction.ErrorSum;
      Cur.ErrCount = C.Prediction.ErrorCount;
      Cur.ErrMax = C.Prediction.ErrorMax;
      Cur.Snaps = C.Prediction.Snaps - SnapsAtStart;
      Cur.Final = Vector2.Distance(Display, hostPosition);
      return Cur;
    }
  }

  private static void Run(double latencyMs, double jitterMs)
  {
    ulong seed = Scenes.SeedWithObstacleDoor(4, out int layoutId);
    using var rig = new Rig(seed, latencyMs, jitterMs);
    for (int i = 0; i < 3; i++) rig.Join("W" + i);
    rig.JoinAllConnected();

    // Heroes with a movement ability go to the clients.
    var order = new List<int>();
    for (int h = 0; h < Content.Heroes.Count; h++)
      if (MovementSlot(Content.Heroes.All[h]) >= 0) order.Add(h);
    for (int h = 0; h < Content.Heroes.Count; h++)
      if (!order.Contains(h)) order.Add(h);
    for (int i = 0; i < 3; i++) rig.AddClientBot(i, order[i % order.Count], 300 + (ulong)i).Fights = false;
    Scenes.StartRun(rig, fights: false, hostHero: order[3 % order.Count]);
    var game = rig.Host.Game;

    var walkers = new List<Walker>();
    for (int i = 0; i < 3; i++)
    {
      var c = rig.Clients[i];
      var def = Content.Heroes.All[order[i % order.Count]];
      walkers.Add(new Walker { C = c, Player = c.LocalPlayerId, Rng = new Random(40 + i), MovementSlot = MovementSlot(def), HeroName = def.Name });
    }
    rig.BeforeClients = () =>
    {
      foreach (var w in walkers)
        w.C.SetLocalInput(new PlayerInput(w.Moving ? w.Dir : Vector2.Zero, w.Aim, InputButtons.None));
    };
    bool clearHostiles = false;
    bool countBlocked = false;
    rig.Host.BeforeTick += _ =>
    {
      if (clearHostiles) game.World.ClearHostiles();
      foreach (var w in walkers)
      {
        var hero = game.HeroOf(w.Player);
        if (hero == null) continue;
        if (countBlocked && w.Moving && hero.Hero!.CurrentMoveSpeed > 0f)
        {
          w.Cur.Steps++;
          if (Vector2.Distance(hero.Position, w.HostLast) < 0.7f * hero.Hero!.CurrentMoveSpeed * SimConst.TickSeconds) w.Cur.Blocked++;
        }
        w.HostLast = hero.Position;
      }
    };

    void Frame()
    {
      foreach (var w in walkers) w.Aim = w.TryDisplay(out var p) ? p + (w.Moving ? w.Dir : Vector2.UnitX) * 200f : w.Aim;
      rig.Frame();
      foreach (var w in walkers) w.Observe();
    }
    void Seconds(double s)
    {
      for (int f = 0; f < (int)Math.Round(s / Rig.Dt); f++) Frame();
    }
    Vector2 HostPos(Walker w) => Scenes.Hero(rig, w.Player).Position;
    var results = new List<Stat>();
    void Begin(string name)
    {
      foreach (var w in walkers) w.Begin(name);
    }
    void End()
    {
      foreach (var w in walkers) w.Moving = false;
      Seconds(1.0);
      var total = new Stat { Name = walkers[0].Cur.Name };
      foreach (var w in walkers) total.Merge(w.End(HostPos(w)));
      results.Add(total);
    }
    // Puts every hero on its own spot (host side; the clients see a teleport) and settles.
    void Place(Vector2 offset)
    {
      var center = game.World.Room.Center;
      for (int i = 0; i < walkers.Count; i++)
        game.World.Teleport(Scenes.Hero(rig, walkers[i].Player), center + offset + new Vector2(0, (i - 1) * 180f));
      foreach (var w in walkers)
      {
        w.Moving = false;
        w.ExpectJump = true;
      }
      Seconds(1.0);
    }
    Vector2 Toward(Walker w, Vector2 target, double spread)
    {
      var to = MathX.SafeNormalize(target - w.Display, Vector2.UnitX);
      return MathX.FromAngle(MathX.Angle(to) + (float)((w.Rng.NextDouble() * 2 - 1) * spread));
    }

    // 1. Open ground: random walk with stops.
    Place(Vector2.Zero);
    Begin("open walk 8 s");
    for (double t = 0; t < 8;)
    {
      double leg = 0.3 + walkers[0].Rng.NextDouble() * 0.7;
      foreach (var w in walkers)
      {
        w.Moving = w.Rng.NextDouble() > 0.2;
        w.Dir = Toward(w, game.World.Room.Center, 2.2);
      }
      Seconds(leg);
      t += leg;
    }
    End();

    // 2. Response: from standing still, the hero moves on the first frame after the key press.
    Begin("key press response");
    for (int trial = 0; trial < 20; trial++)
    {
      foreach (var w in walkers) w.Moving = false;
      Seconds(0.4);
      var before = new Vector2[walkers.Count];
      for (int i = 0; i < walkers.Count; i++)
      {
        var w = walkers[i];
        w.Dir = Toward(w, game.World.Room.Center, 1.2);
        w.Moving = true;
        before[i] = w.Display;
      }
      Frame();
      for (int i = 0; i < walkers.Count; i++)
      {
        var w = walkers[i];
        float expected = game.World.EffectiveMoveSpeed(Scenes.Hero(rig, w.Player)) * Rig.Dt;
        w.Cur.Trials++;
        if (Vector2.Dot(w.Display - before[i], w.Dir) >= 0.4f * expected) w.Cur.Responded++;
      }
      Seconds(0.25);
    }
    End();

    // 3. Stun while walking: the host stuns, the client learns a round trip later.
    Place(new Vector2(-300, 0));
    Begin("stun 1 s while walking");
    foreach (var w in walkers)
    {
      w.Dir = Vector2.UnitX;
      w.Moving = true;
    }
    Seconds(0.6);
    foreach (var w in walkers)
    {
      var hero = Scenes.Hero(rig, w.Player);
      game.World.ApplyStatus(hero, StatusType.Stun, 1f, 1f, hero.Id);
    }
    Seconds(2.0);
    End();

    // 4. Knockback sideways while walking.
    Place(new Vector2(-300, 0));
    Begin("knockback while walking");
    foreach (var w in walkers)
    {
      w.Dir = Vector2.UnitX;
      w.Moving = true;
    }
    Seconds(0.5);
    foreach (var w in walkers)
    {
      var hero = Scenes.Hero(rig, w.Player);
      var hit = new HitSpec { Knockback = 300f * hero.Mass, KnockOrigin = hero.Position - new Vector2(0, 40), SourceTeam = Team.Enemies, AbilityId = -1, SourcePlayer = -1 };
      game.World.ApplyHit(hero, in hit, null);
    }
    Seconds(1.0);
    End();

    // 5. Movement abilities (dash, blink) at right angles to the walk.
    for (int trial = 0; trial < 2; trial++)
    {
      Place(new Vector2(-300, trial == 0 ? -150 : 150));
      // Wait out the cooldown from the previous trial.
      Seconds(trial == 0 ? 0 : 7.5);
      Begin("movement ability while walking");
      foreach (var w in walkers)
      {
        w.Dir = Vector2.UnitX;
        w.Moving = true;
      }
      Seconds(0.5);
      foreach (var w in walkers)
      {
        if (w.MovementSlot < 0) continue;
        var side = new Vector2(0, trial == 0 ? 1 : -1);
        w.C.SendCommand(PlayerCommand.CastAbility(w.MovementSlot, w.Display + side * 300f, -1));
        // A blink is a jump by design.
        w.ExpectJump = true;
      }
      Seconds(1.2);
      End();
    }

    // 6. Room transition: everyone walks into the door of the obstacle room.
    DoorView? door = null;
    foreach (var d in walkers[0].C.RunView.Doors)
      if (d.LayoutId == layoutId) door = d;
    Check.True(door != null, "door to the obstacle room");
    int room = game.RunView.RoomNumber;
    game.World.Teleport(Scenes.Hero(rig, 0), door!.Position);
    Begin("room transition");
    for (int f = 0; f < 600 && game.RunView.RoomNumber == room; f++)
    {
      foreach (var w in walkers)
      {
        var to = door.Position - w.Display;
        w.Moving = to.Length() > 25f;
        w.Dir = MathX.SafeNormalize(to, Vector2.UnitX);
        w.ExpectJump = true;
      }
      Frame();
    }
    Check.True(game.RunView.RoomNumber != room, "entered the next room");
    Scenes.MakeInvulnerable(game);
    clearHostiles = true;
    foreach (var w in walkers) w.Moving = false;
    Seconds(1.5);
    End();
    Check.Equal(layoutId, game.RunView.LayoutId);

    // 7. Obstacles: walk at pillars and walls so the hero slides along them.
    var geometry = game.RunView.Layout!.Geometry;
    Begin("obstacle walk 12 s");
    foreach (var w in walkers) w.ExpectJump = false;
    countBlocked = true;
    var targets = new Vector2[walkers.Count];
    for (double t = 0; t < 12;)
    {
      for (int i = 0; i < walkers.Count; i++)
      {
        var w = walkers[i];
        var ob = geometry.Obstacles[w.Rng.Next(geometry.Obstacles.Length)];
        var away = MathX.SafeNormalize(ob.Center - w.Display, Vector2.UnitX);
        float size = MathF.Max(ob.Radius, MathF.Max(ob.HalfSize.X, ob.HalfSize.Y));
        targets[i] = geometry.ClampToBounds(ob.Center + away * (size + 150f), 60f);
        w.Moving = true;
      }
      for (int f = 0; f < 90; f++)
      {
        for (int i = 0; i < walkers.Count; i++)
          walkers[i].Dir = MathX.SafeNormalize(targets[i] - walkers[i].Display, Vector2.UnitX);
        Frame();
      }
      t += 1.5;
    }
    countBlocked = false;
    End();

    // Report.
    var rows = new List<string[]>();
    var all = new Stat();
    foreach (var s in results)
    {
      rows.Add(new[]
      {
        s.Name,
        s.ErrCount > 0 ? Scenes.Fmt(s.ErrSum / s.ErrCount, "0.00") : "-",
        s.ErrCount > 0 ? Scenes.Fmt(s.ErrMax, "0.0") : "-",
        s.ErrCount.ToString(),
        Scenes.Fmt(s.MaxOffset, "0.0"),
        Scenes.Fmt(s.MaxReversal, "0.0"),
        s.Jumps.ToString(),
        s.Snaps.ToString(),
        Scenes.Fmt(s.Final, "0.00"),
        s.Trials > 0 ? $"{s.Responded}/{s.Trials}" : "",
        s.Steps > 0 ? $"{s.Blocked}/{s.Steps}" : "",
      });
      all.Merge(s);
    }
    var hostRtt = 0f;
    foreach (var p in rig.Host.Peers) hostRtt = MathF.Max(hostRtt, p.RttMs);
    Scenes.Table($"Prediction at {latencyMs} ms one way +- {jitterMs} ms (3 clients: {string.Join(", ", walkers.ConvertAll(w => w.HeroName))}; host-measured RTT {hostRtt:0} ms)",
      new[] { "segment", "err mean", "err max", "samples", "max correction", "max pull-back", "jumps", "snaps", "final offset", "next-frame response", "blocked ticks" }, rows);
    foreach (var w in walkers)
    {
      RemotePeer? p = null;
      foreach (var x in rig.Host.Peers)
        if (x.PlayerId == w.Player) p = x;
      if (p == null) continue;
      Console.WriteLine($"  {w.HeroName}: host input buffer starves {p.Inputs.Starves}, skipped {p.Inputs.Skipped}, received {p.Inputs.Received}; snaps total {w.C.Prediction.Snaps}");
    }

    // Assertions: what "feels right" means in numbers.
    foreach (var s in results)
    {
      Check.AtMost(1.0, s.Final, s.Name + ": shown where the host has it once settled");
      if (s.Name.StartsWith("key press", StringComparison.Ordinal)) Check.Equal(s.Trials, s.Responded, "every key press moves the hero on the next frame");
      if (s.Name.StartsWith("open walk", StringComparison.Ordinal) || s.Name.StartsWith("obstacle", StringComparison.Ordinal))
      {
        Check.AtLeast(100, s.ErrCount, s.Name);
        Check.AtMost(1.0, s.ErrSum / s.ErrCount, s.Name + ": mean prediction error");
        Check.Equal(0, s.Snaps, s.Name);
        Check.Equal(0, s.Jumps, s.Name);
        Check.AtMost(2.0, s.MaxReversal, s.Name + ": no rubber-banding while walking");
      }
      if (s.Name.StartsWith("obstacle", StringComparison.Ordinal)) Check.AtLeast(20, s.Blocked, "the walk hit obstacles");
      if (s.Name.StartsWith("room", StringComparison.Ordinal)) Check.Equal(walkers.Count, s.Snaps, "one snap per hero entering the room");
      if (s.Name.StartsWith("movement", StringComparison.Ordinal))
      {
        Check.Equal(0, s.Jumps, "no unexpected jumps around a dash");
        Check.AtMost(3.0, s.MaxReversal, "no pull-back when a dash starts");
      }
      if (s.Name.StartsWith("stun", StringComparison.Ordinal) || s.Name.StartsWith("knock", StringComparison.Ordinal)) Check.Equal(0, s.Jumps, s.Name);
    }
  }

  private static int MovementSlot(HeroDef def)
  {
    for (int i = 0; i < def.Abilities.Length; i++)
      if (def.Abilities[i] is { } a && (a.Tags & AbilityTags.Movement) != 0) return i;
    return -1;
  }
}
