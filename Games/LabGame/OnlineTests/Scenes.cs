using System;
using System.Collections.Generic;
using System.Numerics;
using LabGame.Online;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>Set-ups shared by the tests.</summary>
public static class Scenes
{
  public static int HeroIndex(int i) => i % Content.Heroes.Count;

  /// <summary>Bots on every seat (menus only unless <paramref name="fights"/>); runs until every client shows the started run.</summary>
  public static void StartRun(Rig rig, bool fights, double maxSeconds = 20, int hostHero = 0)
  {
    rig.AddHostBot(hostHero, 100).Fights = fights;
    for (int i = 0; i < rig.Clients.Count; i++)
      if (rig.ClientBots[i] == null) rig.AddClientBot(i, i + 1, 200 + (ulong)i).Fights = fights;
    bool ok = rig.RunUntil(() =>
    {
      if (rig.Host.Game.Phase == RunPhase.Lobby) return false;
      foreach (var c in rig.Clients)
        if (c.RunView.Phase == RunPhase.Lobby || c.CurrentSnapshot.Phase == RunPhase.Lobby) return false;
      return true;
    }, maxSeconds);
    if (!ok) throw new AssertFailed($"run did not start (host phase {rig.Host.Game.Phase})");
  }

  public static Unit Hero(Rig rig, int playerId) => rig.Host.Game.HeroOf(playerId) ?? throw new AssertFailed($"player {playerId} has no hero");

  public static void MakeInvulnerable(GameHost game)
  {
    for (int p = 0; p < SimConst.MaxPlayers; p++)
    {
      var hero = game.HeroOf(p);
      if (hero != null) game.World.ApplyStatus(hero, StatusType.Invulnerable, 1e6f, 1f, hero.Id);
    }
  }

  /// <summary>The bench's stress scene inside a running game: tough enemies all over the room.</summary>
  public static void SpawnStressEnemies(GameHost game, int count)
  {
    var world = game.World;
    // The bench's mix (Tests/Bench.cs), by content key; any trash enemy if those are gone.
    var kinds = new List<EnemyDef>();
    foreach (var key in new[] { "gnawer", "skitterling", "lobber", "brute", "sentinel", "mender" })
      if (Content.Enemies.Find(key) is { } def) kinds.Add(def);
    if (kinds.Count == 0)
      foreach (var def in Content.Enemies.All)
        if (def.Rank == UnitRank.Trash) kinds.Add(def);
    Check.True(kinds.Count > 0, "trash enemies exist");
    for (int i = 0; i < count; i++)
    {
      var pos = new Vector2(world.Rng.Range(100f, world.Room.Width - 100f), world.Rng.Range(400f, world.Room.Height - 100f));
      pos = world.Room.NearestFree(pos, 40f);
      var e = world.SpawnEnemy(kinds[i % kinds.Count], pos, applyRoomAffixes: false);
      e.MaxHp = e.Hp = 1e7f;
    }
  }

  private static readonly ProjectileSpec StressShot = new()
  {
    Speed = 900f,
    Range = 2400f,
    Radius = 12f,
    Visual = ProjectileVisual.Arrow,
    Hit = new HitSpec { Damage = 1f, Type = DamageType.Physical, SourcePlayer = 0, AbilityId = -1 },
    Pierce = 2,
  };

  /// <summary>Tops live projectiles up to <paramref name="target"/>, fired by the heroes (as in Tests/Bench.cs).</summary>
  public static void FeedProjectiles(GameHost game, int target, Rng rng)
  {
    var world = game.World;
    int live = 0;
    foreach (var p in world.Projectiles)
      if (p.Alive) live++;
    var heroes = new List<Unit>(4);
    for (int p = 0; p < SimConst.MaxPlayers; p++)
      if (game.HeroOf(p) is { } h) heroes.Add(h);
    if (heroes.Count == 0) return;
    for (int i = live; i < target; i++)
    {
      var hero = heroes[i % heroes.Count];
      var spec = StressShot;
      spec.Hit.SourceId = hero.Id;
      var proj = world.SpawnProjectile(spec, hero.Position, rng.UnitVector());
      proj.Team = Team.Players;
      proj.OwnerId = hero.Id;
    }
  }

  /// <summary>Circles around the room's centre without reaching the doors, attacking.</summary>
  public static PlayerInput StressInput(double time, int seat, Vector2 center) =>
    new(MathX.FromAngle((float)(time * 2.0) + seat * 1.5f), center, InputButtons.Attack);

  /// <summary>A seed whose entrance room offers a door to a room with obstacles (so the prediction walk can hit them).</summary>
  public static ulong SeedWithObstacleDoor(int players, out int layoutId)
  {
    for (ulong seed = 1; seed < 400; seed++)
    {
      var game = new GameHost(seed);
      for (int p = 0; p < players; p++)
      {
        int id = game.AddPlayer("P" + p);
        game.SubmitCommand(id, PlayerCommand.SelectHero(Content.Heroes.All[HeroIndex(p)].Id));
        game.SubmitCommand(id, PlayerCommand.SetReady(true));
      }
      for (int t = 0; t < 10 && game.Phase == RunPhase.Lobby; t++) game.Tick();
      foreach (var d in game.RunView.Doors)
      {
        var layout = Content.Layouts.Get(d.LayoutId);
        if (layout != null && layout.Geometry.Obstacles.Length >= 2 && d.Kind == RoomKind.Combat)
        {
          layoutId = d.LayoutId;
          return seed;
        }
      }
    }
    throw new AssertFailed("no seed with an obstacle room behind the first doors");
  }

  public static string Fmt(double v, string format = "0.0") => double.IsFinite(v) ? v.ToString(format, System.Globalization.CultureInfo.InvariantCulture) : "-";

  public static void Table(string title, string[] header, List<string[]> rows)
  {
    Console.WriteLine();
    Console.WriteLine(title);
    var widths = new int[header.Length];
    for (int c = 0; c < header.Length; c++) widths[c] = header[c].Length;
    foreach (var r in rows)
      for (int c = 0; c < header.Length; c++) widths[c] = Math.Max(widths[c], r[c].Length);
    void Line(string[] cells)
    {
      var parts = new string[cells.Length];
      for (int c = 0; c < cells.Length; c++) parts[c] = c == 0 ? cells[c].PadRight(widths[c]) : cells[c].PadLeft(widths[c]);
      Console.WriteLine("| " + string.Join(" | ", parts) + " |");
    }
    Line(header);
    var sep = new string[header.Length];
    for (int c = 0; c < header.Length; c++) sep[c] = new string('-', widths[c]);
    Console.WriteLine("|-" + string.Join("-|-", sep) + "-|");
    foreach (var r in rows) Line(r);
    Console.WriteLine();
  }

  public static IOnlineSession AsOnline(ISession s) => (IOnlineSession)s;
}
