using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// A simple player bot. It only uses what a real client has: the session's snapshots and run
/// view, the definition tables and the room layout, and acts only through
/// <see cref="PlayerInput"/> and <see cref="PlayerCommand"/>. Call <see cref="Update"/> once
/// per tick before the host ticks (e.g. from <see cref="LocalSession.BeforeTick"/>).
/// </summary>
public sealed partial class BotController
{
  private const int CommandGapTicks = 6;
  private const int AbilityGapTicks = 8;

  private readonly ISession session;
  private readonly Rng rng;
  private readonly List<int> slotOrder = new();
  private SlotStats[]? slots;
  private int slotsVersion = -1;
  private int lastCommandTick = -100;
  private int lastAbilityTick = -100;
  private int lastTick = -1;
  private int strafeSign = 1;
  private int strafeTimer;
  private int doorChoice = -1;
  private int doorTimer;
  private int doorChoiceRoom = -1;
  private FlowField? flow;
  private RoomLayoutDef? flowLayout;
  private int flowTargetCell = -1;
  private int flowAge;
  private Vector2 lastPosition;
  private int stuckTicks;
  // Enemy projectile positions last tick, by id, to estimate their velocity.
  private readonly Dictionary<int, Vector2> projectileTrail = new();
  private int projectileTrailTick = -1;
  // Set by AvoidDanger: standing in a telegraph or harmful ground, and the way out.
  private bool inDanger;
  private Vector2 dangerEscape;
  private bool projectileThreat;

  public int HeroId { get; }
  public int PlayerId => session.LocalPlayerId;
  /// <summary>When false the bot only handles menus (lobby, rewards, shop) and leaves movement and combat alone.</summary>
  public bool Fights { get; set; } = true;

  public BotController(ISession session, int heroId, ulong seed)
  {
    this.session = session;
    HeroId = heroId;
    rng = new Rng(seed);
  }

  public void Update()
  {
    var snap = session.CurrentSnapshot;
    var view = session.RunView;
    var me = view.Player(PlayerId);
    if (me == null) return;
    int tick = snap.Tick;
    if (tick == lastTick) return;
    lastTick = tick;

    if (view.Phase == RunPhase.Lobby)
    {
      HandleLobby(me, tick);
      return;
    }
    if (view.Phase is RunPhase.Victory or RunPhase.Defeat)
    {
      session.SetLocalInput(new PlayerInput(Vector2.Zero, Vector2.Zero, InputButtons.None));
      return;
    }
    if (slotsVersion != view.Version)
    {
      slots = me.ComputeSlots();
      slotsVersion = view.Version;
      ComputeSlotOrder(me.Build);
    }

    if (tick - lastCommandTick >= CommandGapTicks && HandleMenus(view, me, snap)) lastCommandTick = tick;
    if (Fights) Act(view, me, snap, tick);
  }

  // ---- Lobby and menus ----

  private void HandleLobby(PlayerView me, int tick)
  {
    if (tick - lastCommandTick < CommandGapTicks) return;
    if (me.Build.HeroId != HeroId) session.SendCommand(PlayerCommand.SelectHero(HeroId));
    else if (!me.Ready) session.SendCommand(PlayerCommand.SetReady(true));
    else return;
    lastCommandTick = tick;
  }

  private bool HandleMenus(RunView view, PlayerView me, Snapshot snap)
  {
    var build = me.Build;
    if (me.Offers.Count > 0)
    {
      var offer = me.Offers[0];
      session.SendCommand(PlayerCommand.ChooseReward(offer.OfferId, PickOption(offer, build)));
      return true;
    }
    if (TryCombine(build) || TrySocket(build)) return true;
    if (view.RoomKind == RoomKind.Shop && snap.Phase == RunPhase.Cleared) return TryShop(me, snap);
    return false;
  }

  private int PickOption(RewardOffer offer, PlayerBuild build)
  {
    int best = 0;
    float bestScore = float.MinValue;
    for (int i = 0; i < offer.Options.Count; i++)
    {
      var o = offer.Options[i];
      float score = rng.NextFloat() * 0.5f;
      switch (o.Kind)
      {
        case RewardOptionKind.Gem:
        {
          var gem = Content.Gems.Get(o.DefId);
          if (gem == null) continue;
          score += FreeSocketFor(build, gem, out _) >= 0 || UpgradeSocketFor(build, gem, o.Level, out _) >= 0 ? 2f : 0f;
          score += HasLooseGem(build, o.DefId, o.Level) ? 3f : 0f;
          if (build.Hero != null && gem.Fits(build.Hero.Abilities[0].Tags)) score += 1f;
          break;
        }
        case RewardOptionKind.Socket:
          score += 4f - slotOrder.IndexOf(o.Slot);
          break;
        case RewardOptionKind.Shard:
          if (o.Shard.Kind != ShardKind.Stat) score += 2f - 0.3f * slotOrder.IndexOf(o.Shard.Slot);
          break;
      }
      if (score > bestScore)
      {
        bestScore = score;
        best = i;
      }
    }
    return best;
  }

  private static bool HasLooseGem(PlayerBuild build, int gemId, int level)
  {
    foreach (var g in build.Gems)
      if (g.GemId == gemId && g.Level == level && level < SimConst.MaxGemLevel) return true;
    return false;
  }

  private bool TryCombine(PlayerBuild build)
  {
    var gems = build.Gems;
    for (int i = 0; i < gems.Count; i++)
      for (int j = i + 1; j < gems.Count; j++)
      {
        var a = gems[i];
        var b = gems[j];
        if (a.GemId != b.GemId || a.Level != b.Level || a.Level >= SimConst.MaxGemLevel) continue;
        if (!build.FindSocket(a.Uid, out _, out _) && build.FindSocket(b.Uid, out _, out _)) (a, b) = (b, a);
        session.SendCommand(PlayerCommand.CombineGems(a.Uid, b.Uid));
        return true;
      }
    return false;
  }

  private bool TrySocket(PlayerBuild build)
  {
    foreach (var gem in build.Gems)
    {
      if (gem.Def == null || build.FindSocket(gem.Uid, out _, out _)) continue;
      int slot = FreeSocketFor(build, gem.Def, out int socket);
      if (slot < 0) slot = UpgradeSocketFor(build, gem.Def, gem.Level, out socket);
      if (slot < 0 || !GameHost.CanSocket(build, gem.Uid, slot, socket)) continue;
      session.SendCommand(PlayerCommand.SocketGem(gem.Uid, slot, socket));
      return true;
    }
    return false;
  }

  /// <summary>
  /// How much a gem is worth on an ability: its level, plus a little for gems made for the
  /// ability's own mechanics, minus for gems whose drawback the ability can't work around.
  /// </summary>
  public static float GemScore(GemDef gem, int level, AbilityDef ability)
  {
    float score = level;
    const AbilityTags Generic = AbilityTags.Spell | AbilityTags.Attack | AbilityTags.AnyDamage;
    if (((gem.RequiresAll | gem.RequiresAny) & ~Generic) != 0) score += 0.5f;
    // Catalyst only pays off on abilities that burn, chill or shock themselves.
    if (gem.Key == "gem.catalyst" && (ability.Tags & (AbilityTags.Fire | AbilityTags.Cold | AbilityTags.Lightning)) == 0) score -= 1.5f;
    return score;
  }

  /// <summary>
  /// A full ability slot where this loose gem clearly beats a socketed one (a higher level of
  /// the same gem, or a better gem by <see cref="GemScore"/>), or -1. Each swap raises the
  /// build's total score, so swapping always settles.
  /// </summary>
  private int UpgradeSocketFor(PlayerBuild build, GemDef gem, int level, out int socket) =>
    UpgradeSocketFor(build, gem, level, slotOrder, out socket);

  /// <summary>As above, trying ability slots in the given order of priority.</summary>
  public static int UpgradeSocketFor(PlayerBuild build, GemDef gem, int level, IReadOnlyList<int> slotOrder, out int socket)
  {
    socket = -1;
    var hero = build.Hero;
    if (hero == null) return -1;
    for (int k = 0; k < slotOrder.Count; k++)
    {
      int slot = slotOrder[k];
      var ability = hero.Abilities[slot];
      if (!gem.Fits(ability.Tags)) continue;
      float mine = GemScore(gem, level, ability);
      int sameType = -1;
      int weakest = -1;
      float weakestScore = float.MaxValue;
      for (int s = 0; s < build.SocketCounts[slot]; s++)
      {
        var other = build.FindGem(build.SocketedGem(slot, s));
        if (other?.Def == null) continue;
        if (other.GemId == gem.Id) sameType = s;
        float score = GemScore(other.Def, other.Level, ability);
        if (score < weakestScore)
        {
          weakestScore = score;
          weakest = s;
        }
      }
      if (sameType >= 0)
      {
        // One copy per ability: only a higher level of the same gem may go in, in its place.
        var same = build.FindGem(build.SocketedGem(slot, sameType));
        if (same != null && level > same.Level)
        {
          socket = sameType;
          return slot;
        }
        continue;
      }
      if (weakest >= 0 && mine > weakestScore + 0.25f)
      {
        socket = weakest;
        return slot;
      }
    }
    return -1;
  }

  /// <summary>The best ability slot with a free socket this gem fits, or -1.</summary>
  private int FreeSocketFor(PlayerBuild build, GemDef gem, out int socket)
  {
    socket = -1;
    var hero = build.Hero;
    if (hero == null) return -1;
    foreach (int slot in slotOrder)
    {
      if (!gem.Fits(hero.Abilities[slot].Tags)) continue;
      bool duplicate = false;
      int free = -1;
      for (int s = 0; s < build.SocketCounts[slot]; s++)
      {
        int uid = build.SocketedGem(slot, s);
        if (uid == 0)
        {
          if (free < 0) free = s;
        }
        else if (build.FindGem(uid)?.GemId == gem.Id) duplicate = true;
      }
      if (free < 0 || duplicate) continue;
      socket = free;
      return slot;
    }
    return -1;
  }

  /// <summary>Slots by how much damage they deal over time, basic attack first.</summary>
  private void ComputeSlotOrder(PlayerBuild build)
  {
    slotOrder.Clear();
    var hero = build.Hero;
    if (hero == null) return;
    var score = new float[SimConst.AbilitySlots];
    for (int s = 0; s < SimConst.AbilitySlots; s++)
    {
      var def = hero.Abilities[s];
      float damage = 0f;
      foreach (var v in def.Values)
        if (v.Kind == ValueKind.Damage) damage += v.Base;
      score[s] = s == 0 ? 1e6f : damage / MathF.Max(1f, def.Cooldown);
      slotOrder.Add(s);
    }
    slotOrder.Sort((a, b) => score[b].CompareTo(score[a]));
  }

  private bool TryShop(PlayerView me, Snapshot snap)
  {
    var build = me.Build;
    float hpFraction = 1f;
    if (snap.TryGetUnit(me.HeroUnitId, out var hero) && hero.MaxHp > 0f) hpFraction = hero.Hp / hero.MaxHp;
    int bestIndex = -1;
    float bestScore = 0f;
    for (int i = 0; i < me.Shop.Count; i++)
    {
      var item = me.Shop[i];
      if (item.Sold || item.Price > build.Gold) continue;
      float score = item.Kind switch
      {
        ShopItemKind.ExtraLife => build.Lives == 0 ? 10f : 3f,
        ShopItemKind.Heal => hpFraction < 0.6f ? 8f : 0f,
        ShopItemKind.Gem => Content.Gems.Get(item.DefId) is { } g && FreeSocketFor(build, g, out _) >= 0 ? 6f : HasLooseGem(build, item.DefId, item.Level) ? 5f : 0f,
        ShopItemKind.Socket => 4f,
        ShopItemKind.Relic => 5f,
        ShopItemKind.Shard => 2f,
        _ => 0f,
      };
      if (score > bestScore)
      {
        bestScore = score;
        bestIndex = i;
      }
    }
    if (bestIndex < 0) return false;
    session.SendCommand(PlayerCommand.BuyShopItem(bestIndex));
    return true;
  }

  // ---- Movement and combat ----

  private void Act(RunView view, PlayerView me, Snapshot snap, int tick)
  {
    var input = new PlayerInput(Vector2.Zero, Vector2.Zero, InputButtons.None);
    if (!snap.TryGetHero(PlayerId, out var heroState) || heroState.Life != HeroLife.Alive || !snap.TryGetUnit(heroState.UnitId, out var self))
    {
      session.SetLocalInput(input);
      return;
    }
    var heroDef = Content.Heroes.Get(self.DefId);
    var layout = view.Layout;
    if (heroDef == null || layout == null || slots == null)
    {
      session.SetLocalInput(input);
      return;
    }
    var pos = self.Position;
    if (Vector2.DistanceSquared(pos, lastPosition) < 4f) stuckTicks++;
    else stuckTicks = 0;
    lastPosition = pos;
    // In a horde the circling direction holds (it only turns when stuck): flips let the crowd close.
    if ((--strafeTimer <= 0 && !horde) || stuckTicks > 15)
    {
      strafeSign = rng.Chance(0.5f) ? 1 : -1;
      strafeTimer = 30 + rng.Next(60);
      stuckTicks = 0;
    }

    bool ranged = heroDef.PreferredRange >= 300f;
    SenseCrowd(snap, layout);
    TrackReady(heroState, tick);
    breakOut = false;
    PlanRoom(view, snap, layout, pos, self.Radius, heroState.MoveSpeed, !ranged);
    int targetIndex = PickTarget(snap, pos, out int enemyCount);
    float hpFraction = self.MaxHp > 0f ? self.Hp / self.MaxHp : 1f;
    Vector2 move = Vector2.Zero;
    Vector2 aim = pos + MathX.FromAngle(self.Facing) * 100f;
    var buttons = InputButtons.None;
    bool forced = snap.Phase != RunPhase.Cleared && ForcedMove(layout, pos, out move);

    if (snap.Phase == RunPhase.Cleared || enemyCount == 0)
    {
      if (snap.Phase == RunPhase.Cleared && view.Doors.Count > 0) move = MoveToDoor(view, snap, layout, pos);
    }
    else if (targetIndex >= 0)
    {
      ref readonly var target = ref snap.Units[targetIndex];
      var toTarget = target.Position - pos;
      float dist = toTarget.Length();
      float basicRange = slots[0].Range + target.Radius;
      aim = Lead(target, pos, (slots[0].Def.Tags & AbilityTags.Projectile) != 0 ? 2000f : 0f);
      bool los = layout.Geometry.LineOfSight(pos, target.Position, 10f);
      bool guarded = FacesUsWithGuard(target, pos);
      if (forced)
      {
        // Moving to where the room needs us; keep shooting on the way.
        if (horde) aim = BasicAim(snap, layout, pos, targetIndex, slots[0].Range);
      }
      else if (horde)
      {
        move = HordeMove(snap, layout, self, MathF.Max(200f, heroState.MoveSpeed), targetIndex, hpFraction, ranged, IsSupport(heroDef), out bool swing, out aim);
        if (swing) buttons |= InputButtons.Attack;
      }
      else if (ranged)
      {
        float nearest = NearestEnemyDistance(snap, pos, out var nearestPos);
        // Warded enemies shrug off attacks from afar: fight them from closer in.
        float range = heroDef.PreferredRange;
        // Bosses and captains hit hardest up close: fight them from the far end of the basic attack.
        if (target.Rank is UnitRank.Boss or UnitRank.Captain) range = MathF.Max(range, slots[0].Range * 0.82f);
        if ((target.Affixes & EliteAffix.Warded) != 0) range = MathF.Min(range, EnemyTraits.WardedRange - 80f);
        // Objective targets are worth pressing on for while healthy, whatever is snapping at your heels.
        bool press = IsPriority(target) && hpFraction > 0.45f;
        if (nearest < 280f && !press) move = Away(pos, nearestPos, layout);
        else if (dist > range * 0.95f) move = PathTo(layout, pos, target.Position);
        // Out of sight behind cover: step to the nearest spot with a clear shot instead of hugging the corner.
        else if (!los) move = SeekFiringSpot(layout, pos, self.Radius, target, MathF.Min(range, basicRange), tick) ?? PathTo(layout, pos, target.Position);
        // Close in to circle faster than the guard can turn.
        else if (guarded) move = Flank(target, pos, 230f);
        else move = Strafe(layout, pos, target.Position, toTarget, 0.8f);
      }
      else
      {
        // Melee: step in to swing, step back out of enemy reach while the swing recovers,
        // and fall back to regenerate when badly hurt.
        float reach = slots[0].Range * 0.75f + target.Radius;
        float nearest = NearestEnemyDistance(snap, pos, out var nearestPos);
        bool swingReady = heroState.Cooldowns[0] <= 0.2f;
        int crowd = CountEnemiesNear(snap, pos, 300f);
        if (hpFraction < 0.3f && crowd > 0) move = Away(pos, nearestPos, layout);
        else if (dist > reach || !los) move = PathTo(layout, pos, target.Position);
        else if (guarded) move = Flank(target, pos, reach * 0.8f);
        else if (!swingReady && nearest < reach * 0.6f) move = Away(pos, nearestPos, layout) * 0.8f + MathX.Perp(Vector2.Normalize(toTarget)) * strafeSign * 0.4f;
        else move = MathX.Perp(Vector2.Normalize(toTarget)) * strafeSign * 0.25f;
      }
      if (dist <= basicRange && los) buttons |= InputButtons.Attack;
      if (forced && horde && NearestEnemyDistance(snap, pos, out _) <= slots[0].Range) buttons |= InputButtons.Attack;
    }
    if (!forced || !urgent)
    {
      move = DodgeProjectiles(snap, pos, self.Radius, move, layout);
      move = AvoidDanger(snap, pos, self.Radius, move, layout);
    }
    if (!forced) move = Contain(pos, move);
    // In a horde, abilities go where they hit the most crowd, except on the room's goal (a carrier,
    // a hoarder): everything goes on that, as in any other room.
    if (targetIndex >= 0 && enemyCount > 0 && snap.Phase != RunPhase.Cleared && tick - lastAbilityTick >= AbilityGapTicks
        && (horde && !IsPriority(snap.Units[targetIndex]) ? TryHordeAbilities(snap, heroState, self, heroDef, layout, targetIndex, tick) : TryAbilities(snap, heroState, self, heroDef, layout, targetIndex, tick))) lastAbilityTick = tick;
    LastMove = move;
    session.SetLocalInput(new PlayerInput(move, aim, buttons));
  }

  /// <summary>The move input the bot sent last (for traces).</summary>
  public Vector2 LastMove { get; private set; }

  private int PickTarget(Snapshot snap, Vector2 pos, out int count)
  {
    count = crowd.Enemies;
    int best = -1;
    float bestScore = float.MaxValue;
    if (crowd.Fodder > 0)
    {
      // The crowd's nearest member stands for all of it; the few others are weighed one by one.
      int near = crowd.Nearest(snap, pos, 5000f, out float d);
      if (near >= 0 && snap.Units[near].Rank == UnitRank.Fodder)
      {
        best = near;
        bestScore = d + 100f + GoalScore(snap.Units[near], pos);
      }
    }
    for (int k = 0; k < crowd.OtherCount; k++)
    {
      int i = crowd.Other(k);
      ref readonly var u = ref snap.Units[i];
      float score = Vector2.Distance(pos, u.Position);
      // In a horde the captains, specials and bosses are what to focus: areas handle the rest.
      if (horde) score -= u.Rank is UnitRank.Captain or UnitRank.Boss ? 450f : 250f;
      if (u.Action == UnitAction.Spawning) score += 400f;
      if (u.Rank == UnitRank.Summon) score += 150f;
      // Shields facing us soak most of the damage: go for something else first.
      if (FacesUsWithGuard(u, pos)) score += 300f;
      // Healers undo everything else: they go first.
      if (IsHealer(u.DefId)) score -= 350f;
      score += GoalScore(u, pos);
      // The room's goal comes first in a horde as well, however far: the near crowd is always there.
      if (horde && IsPriority(u)) score -= 6000f;
      if (score < bestScore)
      {
        bestScore = score;
        best = i;
      }
    }
    return best;
  }

  /// <summary>Enemies that heal their allies (a player sees them doing it).</summary>
  public static bool IsHealer(int enemyDefId)
  {
    var def = Content.Enemies.Get(enemyDefId);
    if (def == null) return false;
    for (int i = 0; i < def.Abilities.Count; i++)
      if ((def.Abilities[i].Ability.Tags & AbilityTags.Heal) != 0) return true;
    return false;
  }

  /// <summary>True when the unit carries a frontal guard that is turned towards <paramref name="from"/>.</summary>
  public static bool FacesUsWithGuard(in UnitState u, Vector2 from)
  {
    if (u.Team != Team.Enemies || u.Has(StatusFlags.Stun)) return false;
    var def = Content.Enemies.Get(u.DefId);
    if (def == null || def.GuardHalfAngleDeg <= 0f) return false;
    var toUs = MathX.SafeNormalize(from - u.Position, Vector2.Zero);
    return Vector2.Dot(toUs, u.FacingVector) >= MathF.Cos(def.GuardHalfAngleDeg * MathX.Deg2Rad);
  }

  /// <summary>Circles a guarded unit towards its unshielded side, holding <paramref name="distance"/>.</summary>
  public static Vector2 Flank(in UnitState u, Vector2 pos, float distance)
  {
    var offset = pos - u.Position;
    float dist = offset.Length();
    var toUs = dist > 1f ? offset / dist : -u.FacingVector;
    var facing = u.FacingVector;
    float cross = facing.X * toUs.Y - facing.Y * toUs.X;
    var tangent = MathX.Perp(toUs) * (cross >= 0f ? 1f : -1f);
    var radial = toUs * Math.Clamp((distance - dist) / 200f, -1f, 1f);
    return MathX.SafeNormalize(tangent + radial * 0.7f, tangent);
  }

  private float NearestEnemyDistance(Snapshot snap, Vector2 pos, out Vector2 nearestPos)
  {
    int i = crowd.Nearest(snap, pos, 6000f, out float best);
    nearestPos = i >= 0 ? snap.Units[i].Position : pos;
    return i >= 0 ? best : float.MaxValue;
  }

  /// <summary>Enemies (not spawning) whose centre is within <paramref name="radius"/> plus a body width.</summary>
  private int CountEnemiesNear(Snapshot snap, Vector2 point, float radius) =>
    crowd.CountCircle(snap, point, radius + 24f, out _, skipSpawning: true);

  /// <summary>Heroes whose kit keeps allies alive (an ally-targeted ability).</summary>
  private static bool IsSupport(HeroDef hero)
  {
    for (int i = 1; i < SimConst.AbilitySlots; i++)
      if (hero.Abilities[i]?.Targeting == TargetingType.UnitAlly) return true;
    return false;
  }

  /// <summary>Aims ahead of a moving target using its motion between the last two snapshots.</summary>
  private Vector2 Lead(in UnitState target, Vector2 from, float projectileSpeed)
  {
    if (projectileSpeed <= 0f) return target.Position;
    var prev = session.PreviousSnapshot;
    if (!prev.TryGetUnit(target.Id, out var before) || prev.Tick >= session.CurrentSnapshot.Tick) return target.Position;
    var velocity = (target.Position - before.Position) * (SimConst.TicksPerSecond / (float)(session.CurrentSnapshot.Tick - prev.Tick));
    float time = Vector2.Distance(from, target.Position) / projectileSpeed;
    return target.Position + velocity * MathF.Min(time, 0.6f);
  }

  private Vector2 Away(Vector2 pos, Vector2 threat, RoomLayoutDef layout)
  {
    var away = MathX.SafeNormalize(pos - threat, Vector2.UnitY);
    var toCenter = layout.Geometry.Center - pos;
    float edge = MathF.Min(MathF.Min(pos.X, layout.Width - pos.X), MathF.Min(pos.Y, layout.Height - pos.Y));
    if (edge < 350f) away = MathX.SafeNormalize(away + MathX.SafeNormalize(toCenter, Vector2.Zero) * (1.5f - edge / 350f) + MathX.Perp(away) * strafeSign * 0.6f, Vector2.Zero);
    if (stuckTicks > 5) away = MathX.Perp(away) * strafeSign;
    return away;
  }

  /// <summary>Circles the target, turning back rather than stepping behind cover.</summary>
  private Vector2 Strafe(RoomLayoutDef layout, Vector2 pos, Vector2 target, Vector2 toTarget, float speed)
  {
    var side = MathX.Perp(Vector2.Normalize(toTarget)) * speed;
    var geometry = layout.Geometry;
    if (geometry.LineOfSight(pos + side * strafeSign * 75f, target, FireClearance)) return side * strafeSign;
    strafeSign = -strafeSign;
    strafeTimer = 30 + rng.Next(60);
    return geometry.LineOfSight(pos + side * strafeSign * 75f, target, FireClearance) ? side * strafeSign : Vector2.Zero;
  }

  private Vector2 MoveToDoor(RunView view, Snapshot snap, RoomLayoutDef layout, Vector2 pos)
  {
    if (doorChoiceRoom != view.RoomNumber || doorChoice >= view.Doors.Count)
    {
      doorChoiceRoom = view.RoomNumber;
      doorChoice = rng.Next(view.Doors.Count);
      doorTimer = 0;
    }
    doorTimer++;
    // Join a door with more votes (ties go to the lowest player id) so mixed votes settle.
    if (doorTimer > 30) doorChoice = ConvergeDoor(view.Doors, PlayerId, doorChoice);
    var door = view.Doors[doorChoice].Position;
    if (Vector2.Distance(pos, door) < SimConst.DoorRadius * 0.5f) return Vector2.Zero;
    return PathTo(layout, pos, door);
  }

  private Vector2 PathTo(RoomLayoutDef layout, Vector2 pos, Vector2 target)
  {
    var geometry = layout.Geometry;
    if (geometry.LineOfSight(pos, target, 30f)) return MathX.SafeNormalize(target - pos, Vector2.Zero);
    if (flow == null || flowLayout != layout)
    {
      if (flow == null) flow = new FlowField(geometry.Nav);
      else flow.Rebind(geometry.Nav);
      flowLayout = layout;
      flowTargetCell = -1;
    }
    int cell = geometry.Nav.CellOf(target);
    flowAge++;
    if (cell != flowTargetCell && (flowAge > 10 || flowTargetCell < 0))
    {
      flow.Build(target);
      flowTargetCell = cell;
      flowAge = 0;
    }
    var dir = flow.Direction(pos);
    return dir == Vector2.Zero ? MathX.SafeNormalize(target - pos, Vector2.Zero) : dir;
  }

  /// <summary>
  /// Sidesteps enemy projectiles that will pass through the hero within the next ~0.7s.
  /// Velocities come from each projectile's movement since the previous snapshot.
  /// </summary>
  private Vector2 DodgeProjectiles(Snapshot snap, Vector2 pos, float radius, Vector2 move, RoomLayoutDef layout)
  {
    var prev = session.PreviousSnapshot;
    if (projectileTrailTick != prev.Tick)
    {
      projectileTrail.Clear();
      for (int i = 0; i < prev.ProjectileCount; i++)
        if (prev.Projectiles[i].Team == Team.Enemies) projectileTrail[prev.Projectiles[i].Id] = prev.Projectiles[i].Position;
      projectileTrailTick = prev.Tick;
    }
    var dodge = DodgeVector(snap, prev.Tick, projectileTrail, pos, radius, strafeSign);
    projectileThreat = dodge != Vector2.Zero;
    if (!projectileThreat) return move;
    var dir = MathX.SafeNormalize(dodge, Vector2.Zero);
    if (layout.Geometry.IsBlocked(pos + dir * 90f, radius)) dir = -dir;
    return MathX.SafeNormalize(dir + move * 0.3f, dir);
  }

  /// <summary>
  /// Which way (weighted by urgency) to sidestep the enemy projectiles in <paramref name="snap"/>
  /// that will pass within reach of <paramref name="pos"/> in the next 0.7s; zero when none.
  /// <paramref name="trail"/> holds enemy projectile positions at <paramref name="prevTick"/> by
  /// id (unknown ones are assumed to fly along their angle at 650/s).
  /// </summary>
  public static Vector2 DodgeVector(Snapshot snap, int prevTick, Dictionary<int, Vector2> trail, Vector2 pos, float radius, int sideHint)
  {
    float gap = (snap.Tick - prevTick) * SimConst.TickSeconds;
    Vector2 dodge = Vector2.Zero;
    for (int i = 0; i < snap.ProjectileCount; i++)
    {
      ref readonly var p = ref snap.Projectiles[i];
      if (p.Team != Team.Enemies) continue;
      var rel = pos - p.Position;
      if (rel.LengthSquared() > 1000f * 1000f) continue;
      var velocity = gap > 0f && trail.TryGetValue(p.Id, out var before) ? (p.Position - before) / gap : MathX.FromAngle(p.Angle) * 650f;
      float speedSq = velocity.LengthSquared();
      if (speedSq < 100f) continue;
      float t = Vector2.Dot(rel, velocity) / speedSq;
      if (t < 0f || t > 0.7f) continue;
      float miss = (rel - velocity * t).Length();
      if (miss > radius + p.Radius + 20f) continue;
      var side = MathX.Perp(velocity / MathF.Sqrt(speedSq));
      float sign = Vector2.Dot(rel, side);
      side *= MathF.Abs(sign) < 4f ? sideHint : MathF.Sign(sign);
      dodge += side / (t + 0.15f);
    }
    return dodge;
  }

  /// <summary>Steers out of telegraphs and burning ground, and away from stepping into them.</summary>
  private Vector2 AvoidDanger(Snapshot snap, Vector2 pos, float radius, Vector2 move, RoomLayoutDef layout)
  {
    Vector2 escape = Vector2.Zero;
    int inside = 0;
    inDanger = false;
    var ahead = pos + move * 90f;
    bool aheadBad = false;
    for (int i = 0; i < snap.ZoneCount; i++)
    {
      ref readonly var z = ref snap.Zones[i];
      if (!IsDanger(layout, z, out float margin)) continue;
      if (z.Contains(pos, radius + margin))
      {
        inside++;
        escape += ZoneGeometry.EscapeDirection(z.Shape, z.Position, z.Direction, z.Radius, z.InnerRadius, z.Length, z.Width, z.HalfAngle, pos);
      }
      else if (move != Vector2.Zero && z.Contains(ahead, radius)) aheadBad = true;
    }
    if (inside > 0)
    {
      var dir = MathX.SafeNormalize(escape, Vector2.Zero);
      // Overlapping danger (or a wall in the way): pick the way out that ends up in the least of it.
      if (inside > 1 || dir == Vector2.Zero || layout.Geometry.IsBlocked(pos + dir * 120f, radius)) dir = SafestStep(snap, layout, pos, radius, dir);
      if (dir == Vector2.Zero) return move;
      inDanger = true;
      dangerEscape = dir;
      return dir;
    }
    if (aheadBad) return Vector2.Zero;
    return move;
  }

  /// <summary>Enemy telegraphs about to strike and lingering harmful ground (not rings around the whole room: see the safe circle).</summary>
  private static bool IsDanger(RoomLayoutDef layout, in ZoneState z, out float margin)
  {
    margin = 25f;
    if (z.Team != Team.Enemies) return false;
    bool dangerous = (z.Telegraph && z.TimeToTrigger > 0f)
      || (z.TimeToTrigger <= 0f && z.DurationLeft > 0f && z.Visual is ZoneVisual.FireGround or ZoneVisual.FrostGround or ZoneVisual.PoisonGround or ZoneVisual.Beam)
      // Mines: never step on one.
      || z.Trap;
    if (!dangerous || Encloses(layout, z)) return false;
    if (z.Trap) margin = 12f;
    // Beams sweep: give them room.
    if (z.Visual == ZoneVisual.Beam) margin = 80f;
    return true;
  }

  /// <summary>
  /// The step (of 16 directions, two lengths) that ends in the least danger: telegraphs about to
  /// strike weigh most. Ties lean along <paramref name="preferred"/>; walls, the safe circle and
  /// the ground to hold rule steps out.
  /// </summary>
  private Vector2 SafestStep(Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, Vector2 preferred)
  {
    var geometry = layout.Geometry;
    Vector2 best = preferred;
    float bestScore = float.MaxValue;
    for (int k = 0; k < 16; k++)
    {
      var dir = MathX.FromAngle(k * MathF.Tau / 16f);
      for (int step = 1; step <= 2; step++)
      {
        var p = pos + dir * (120f * step);
        if (geometry.IsBlocked(p, radius) || !geometry.LineOfSight(pos, p, radius * 0.8f)) break;
        float score = DangerAt(snap, layout, p, radius) * 10f - Vector2.Dot(dir, preferred) - step * 0.1f;
        if (hasSafe && Vector2.Distance(p, safeCenter) > safeRadius) score += 25f;
        if (hasAnchor && Vector2.Distance(p, anchor) > anchorRadius) score += 3f;
        if (score < bestScore)
        {
          bestScore = score;
          best = dir;
        }
      }
    }
    return best;
  }

  /// <summary>How much danger covers a point: telegraphs weigh more the sooner they strike.</summary>
  private static float DangerAt(Snapshot snap, RoomLayoutDef layout, Vector2 p, float radius)
  {
    float danger = 0f;
    for (int i = 0; i < snap.ZoneCount; i++)
    {
      ref readonly var z = ref snap.Zones[i];
      if (!IsDanger(layout, z, out float margin) || !z.Contains(p, radius + margin * 0.5f)) continue;
      danger += z.TimeToTrigger > 0f ? 1f + 1f / (0.25f + z.TimeToTrigger) : 0.8f;
    }
    return danger;
  }

  private bool TryAbilities(Snapshot snap, in HeroState hero, in UnitState self, HeroDef heroDef, RoomLayoutDef layout, int targetIndex, int tick)
  {
    ref readonly var target = ref snap.Units[targetIndex];
    var pos = self.Position;
    float dist = Vector2.Distance(pos, target.Position);
    // Objective targets (carriers, hoarders) get everything a captain would.
    bool priority = IsPriority(target);
    bool bigTarget = target.Rank is UnitRank.Captain or UnitRank.Boss || priority;
    float hpFraction = self.MaxHp > 0f ? self.Hp / self.MaxHp : 1f;
    bool ranged = heroDef.PreferredRange >= 300f;
    for (int slot = 1; slot < SimConst.AbilitySlots; slot++)
    {
      if (hero.Cooldowns[slot] > 0f) continue;
      var s = slots![slot];
      var def = s.Def;
      var tags = def.Tags;
      float radius = def.AimRadiusValue >= 0 ? s.V(def.AimRadiusValue) : 250f;
      bool ult = def.IsUltimate;
      Vector2 point;
      int targetId = 0;
      // Late for the safe circle: dash or blink into it.
      if (urgent && (tags & AbilityTags.Movement) != 0 && def.Targeting is TargetingType.Direction or TargetingType.Ground)
      {
        point = def.Targeting == TargetingType.Ground ? PointInRange(pos, safePoint, s.Range) : safePoint;
        session.SendCommand(PlayerCommand.CastAbility(slot, point, 0));
        return true;
      }
      switch (def.Targeting)
      {
        case TargetingType.Self:
        {
          int near = CountEnemiesNear(snap, pos, radius * 0.9f);
          if (near == 0 || (ult && near < 3 && !bigTarget)) continue;
          // Buffs are for when it's getting busy or hurting; bursts go off whenever something is in reach.
          if ((tags & AbilityTags.Buff) != 0 && near < 2 && hpFraction > 0.7f && !bigTarget) continue;
          point = pos;
          break;
        }
        case TargetingType.Direction when (tags & AbilityTags.Movement) != 0:
        {
          if (ranged)
          {
            float nearest = NearestEnemyDistance(snap, pos, out var threat);
            if (inDanger) point = pos + dangerEscape * s.Range;
            else
            {
              if (nearest > 220f && hpFraction > 0.4f) continue;
              point = pos + Away(pos, threat, layout) * s.Range;
            }
          }
          else
          {
            if (dist < 260f || dist > s.Range + 150f || !layout.Geometry.LineOfSight(pos, target.Position, 40f)) continue;
            point = target.Position;
          }
          if (!Allowed(PointInRange(pos, point, s.Range))) continue;
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Movement) != 0:
        {
          // Blinks are escapes: out of telegraphs, or away from whatever is closing in.
          float nearest = NearestEnemyDistance(snap, pos, out _);
          bool cornered = nearest < 200f || (hpFraction < 0.5f && (nearest < 320f || projectileThreat));
          if (!inDanger && !cornered) continue;
          point = EscapePoint(snap, layout, pos, self.Radius, s.Range, inDanger ? dangerEscape : Vector2.Zero);
          if (point == pos) continue;
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Summon) != 0:
        {
          if (ult)
          {
            if (!bigTarget && CountEnemiesNear(snap, target.Position, 500f) < 3) continue;
            point = PointInRange(pos, ClusterCenter(snap, target.Position, 300f), s.Range);
          }
          else
          {
            // Totems go down between you and the fight, where they draw attention and reach far.
            if (dist > s.Range + 500f) continue;
            point = PointInRange(pos, Vector2.Lerp(pos, target.Position, 0.45f), s.Range);
          }
          if (layout.Geometry.IsBlocked(point, 30f)) point = pos;
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Heal) != 0:
        {
          int wounded = LowestAlly(snap, pos, s.Range + radius * 0.5f, 0.75f);
          if (wounded >= 0)
          {
            point = PointInRange(pos, snap.Units[wounded].Position, s.Range);
            break;
          }
          if (dist > s.Range + radius * 0.5f) continue;
          point = ClusterCenter(snap, target.Position, radius);
          if (CountEnemiesNear(snap, point, radius) < 3 && !bigTarget) continue;
          point = PointInRange(pos, point, s.Range);
          break;
        }
        case TargetingType.Ground:
        {
          if ((tags & AbilityTags.Trap) != 0)
          {
            if (dist > s.Range) continue;
            point = Vector2.Lerp(pos, target.Position, 0.6f);
            break;
          }
          if (dist > s.Range + radius * 0.5f) continue;
          // Areas centred on a shield-bearer go around its shield.
          bool shielded = FacesUsWithGuard(target, pos);
          point = shielded || priority ? target.Position : ClusterCenter(snap, target.Position, radius);
          int hits = CountEnemiesNear(snap, point, radius);
          if (ult && hits < 3 && !bigTarget && !shielded) continue;
          // Crowd control is also self-defence: drop it on anything that reached you.
          bool peel = (tags & AbilityTags.Duration) != 0 && NearestEnemyDistance(snap, pos, out _) < 180f;
          if (!ult && hits < 2 && !bigTarget && dist > 500f && !peel && !shielded) continue;
          point = PointInRange(pos, point, s.Range);
          break;
        }
        case TargetingType.Direction:
          if (dist > s.Range * 0.95f || !layout.Geometry.LineOfSight(pos, target.Position, 10f)) continue;
          if (ult && !bigTarget && CountEnemiesNear(snap, target.Position, 400f) < 3) continue;
          point = (tags & AbilityTags.Area) != 0 ? ClusterCenter(snap, target.Position, 200f) : target.Position;
          break;
        case TargetingType.UnitEnemy:
        {
          int best = BestUnitTarget(snap, pos, s.Range, (tags & AbilityTags.Chain) != 0, PriorityDef);
          if (best < 0) continue;
          if (ult && snap.Units[best].Rank is not (UnitRank.Captain or UnitRank.Boss) && !IsPriority(snap.Units[best]) && CountEnemiesNear(snap, pos, s.Range) < 4) continue;
          point = snap.Units[best].Position;
          targetId = snap.Units[best].Id;
          break;
        }
        case TargetingType.UnitAlly:
        {
          int best = WardTarget(snap, self, s.Range);
          if (best < 0) continue;
          point = snap.Units[best].Position;
          targetId = snap.Units[best].Id;
          break;
        }
        default:
          continue;
      }
      session.SendCommand(PlayerCommand.CastAbility(slot, point, targetId));
      return true;
    }
    return false;
  }

  private static Vector2 PointInRange(Vector2 from, Vector2 to, float range)
  {
    var d = to - from;
    float len = d.Length();
    return len <= range || len < 1f ? to : from + d / len * range;
  }

  /// <summary>The best of several blink directions: open ground, far from enemies, along the given escape if any.</summary>
  private Vector2 EscapePoint(Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, float range, Vector2 preferred)
  {
    Vector2 best = pos;
    float bestScore = float.MinValue;
    var geometry = layout.Geometry;
    for (int k = 0; k < 12; k++)
    {
      var dir = MathX.FromAngle(k * MathF.Tau / 12f);
      var p = geometry.ClampToBounds(pos + dir * range, radius);
      if (geometry.IsBlocked(p, radius) || !Allowed(p)) continue;
      float score = MathF.Min(NearestEnemyDistance(snap, p, out _), 700f);
      score -= 150f * CountEnemiesNear(snap, p, 300f);
      // Never blink onto mines or into a telegraph.
      score -= 600f * DangerAt(snap, layout, p, radius);
      if (preferred != Vector2.Zero) score += 300f * Vector2.Dot(dir, preferred);
      float edge = MathF.Min(MathF.Min(p.X, layout.Width - p.X), MathF.Min(p.Y, layout.Height - p.Y));
      if (edge < 200f) score -= 200f - edge;
      if (score > bestScore)
      {
        bestScore = score;
        best = p;
      }
    }
    return best;
  }

  private Vector2 ClusterCenter(Snapshot snap, Vector2 around, float radius)
  {
    int n = crowd.CountCircle(snap, around, radius * 1.5f, out var mean, skipSpawning: true);
    return n > 0 ? mean : around;
  }

  /// <summary>
  /// The toughest enemy in range; for chaining spells, one with others close by to leap to. In a
  /// horde the fodder nearest the thickest spot in range is weighed too.
  /// </summary>
  private int BestUnitTarget(Snapshot snap, Vector2 pos, float range, bool chain, int preferDef = -1)
  {
    int best = -1;
    float bestScore = float.MinValue;
    if (crowd.Fodder > 0)
    {
      var spot = BestCircle(pos, range * 0.9f, 220f, out int hits);
      int i = hits > 0 ? crowd.Nearest(snap, spot, 300f, out _) : -1;
      if (i >= 0 && Vector2.Distance(pos, snap.Units[i].Position) <= range)
      {
        best = i;
        bestScore = chain ? 250f * crowd.CountBox(snap.Units[i].Position, 300f) : snap.Units[i].MaxHp;
      }
    }
    for (int k = 0; k < crowd.OtherCount; k++)
    {
      int i = crowd.Other(k);
      ref readonly var u = ref snap.Units[i];
      if (u.Action == UnitAction.Spawning) continue;
      float d = Vector2.Distance(pos, u.Position);
      if (d > range) continue;
      float score = u.MaxHp - d * 0.5f;
      if (chain) score = 250f * crowd.CountBox(u.Position, 300f) + u.MaxHp * 0.2f - d * 0.3f;
      if (u.DefId == preferDef) score += 5000f;
      if (score > bestScore)
      {
        bestScore = score;
        best = i;
      }
    }
    return best;
  }

  private static int LowestAlly(Snapshot snap, Vector2 pos, float range, float below = 0.7f)
  {
    int best = -1;
    float lowest = below;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      ref readonly var u = ref snap.Units[i];
      // Fodder come last in a snapshot: no hero after the first.
      if (u.Rank == UnitRank.Fodder) break;
      if (u.Team != Team.Players || u.Kind != UnitKind.Hero || u.Action == UnitAction.Downed || u.MaxHp <= 0f) continue;
      if (Vector2.Distance(pos, u.Position) > range) continue;
      float f = u.Hp / u.MaxHp;
      if (f >= lowest) continue;
      lowest = f;
      best = i;
    }
    return best;
  }

  /// <summary>
  /// Who gets an ally ward: the most wounded hero in range, else an unshielded hero that enemies
  /// are on, else yourself when anything is near. -1 when nobody needs it yet.
  /// </summary>
  private int WardTarget(Snapshot snap, in UnitState self, float range)
  {
    int wounded = LowestAlly(snap, self.Position, range, 0.75f);
    if (wounded >= 0) return wounded;
    int best = -1;
    int bestCrowd = 0;
    for (int i = 0; i < snap.UnitCount; i++)
    {
      ref readonly var u = ref snap.Units[i];
      if (u.Rank == UnitRank.Fodder) break;
      if (u.Team != Team.Players || u.Kind != UnitKind.Hero || u.Action == UnitAction.Downed || u.Shield > 1f) continue;
      if (Vector2.Distance(self.Position, u.Position) > range) continue;
      int crowd = CountEnemiesNear(snap, u.Position, 260f);
      if (crowd > bestCrowd)
      {
        bestCrowd = crowd;
        best = i;
      }
    }
    return best;
  }
}
