using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Horde play: the bot reads the crowd from a <see cref="CrowdMap"/> built once per snapshot and
/// steers by density (kite into open ground, never into a corner or the thick of it), breaks out
/// with its movement ability when the ring closes, and aims areas, lines and cones where they
/// hit the most. Every query is O(1) box counts or a local cell scan, so the cost per bot stays
/// flat however big the horde gets.
/// </summary>
public sealed partial class BotController
{
  /// <summary>Living fodder from which the bot fights the crowd rather than single enemies.</summary>
  public const int HordeThreshold = 12;

  private readonly CrowdMap crowd = new();
  private bool horde;
  private Vector2 lastHeading;
  // Tick each ability slot was first seen ready (for holding areas briefly when they would hit little).
  private readonly int[] readySince = new int[SimConst.AbilitySlots];
  // Set each tick in horde fights: the ring is closing and the way out.
  private bool breakOut;
  private Vector2 breakOutDir;
  private int contactCount;
  // Open ground to kite towards, refreshed a few times a second.
  private Vector2 openGoal;
  private int openGoalTick = -100;
  // Ticks the current heading is still held for (a choice stands for a moment, so the box counts
  // flickering as the hero crosses cell borders do not make it dither on the spot).
  private int headingHold;

  /// <summary>The bot's picture of the enemy crowd in the last snapshot it acted on.</summary>
  public CrowdMap Crowd => crowd;
  /// <summary>Last horde decision, for tests and traces: fodder touching, breaking out, heading.</summary>
  public int Contacts => contactCount;
  public bool BreakingOut => breakOut;
  public Vector2 Heading => lastHeading;

  /// <summary>When false the bot fights hordes like any other room (for comparisons).</summary>
  public bool HordeTactics { get; set; } = true;

  private void SenseCrowd(Snapshot snap, RoomLayoutDef layout)
  {
    if (crowd.Tick != snap.Tick) crowd.Build(snap, layout.Width, layout.Height);
    horde = HordeTactics && crowd.Fodder >= HordeThreshold;
  }

  private void TrackReady(in HeroState hero, int tick)
  {
    for (int s = 0; s < SimConst.AbilitySlots; s++)
    {
      if (hero.Cooldowns[s] > 0f) readySince[s] = -1;
      else if (readySince[s] < 0) readySince[s] = tick;
    }
  }

  private float ReadySeconds(int slot, int tick) => readySince[slot] < 0 ? 0f : (tick - readySince[slot]) * SimConst.TickSeconds;

  // ---- Movement ----

  /// <summary>
  /// The heading in a horde fight. Ranged heroes keep the crowd's front at arm's length and circle
  /// it; melee heroes wade in to swing and back out when worn down; supports keep near their allies.
  /// Then <see cref="CrowdSteer"/> picks the open way closest to that wish.
  /// </summary>
  private Vector2 HordeMove(Snapshot snap, RoomLayoutDef layout, in UnitState self, float speed, int targetIndex, float hpFraction, bool ranged, bool support, out bool attack, out Vector2 aim)
  {
    var pos = self.Position;
    float basicRange = slots![0].Range;
    int nearIndex = crowd.Nearest(snap, pos, 3000f, out float nearest);
    var nearPos = nearIndex >= 0 ? snap.Units[nearIndex].Position : pos;
    contactCount = crowd.CountCircle(snap, pos, self.Radius + SimConst.MaxFodderRadius + 14f);
    int local = crowd.CountCircle(snap, pos, 420f, out var localMean);
    var away = local > 0 ? MathX.SafeNormalize(pos - localMean, MathX.SafeNormalize(pos - nearPos, Vector2.UnitY)) : MathX.SafeNormalize(pos - nearPos, Vector2.UnitY);

    ref readonly var target = ref snap.Units[Math.Max(0, targetIndex)];
    bool hasTarget = targetIndex >= 0;
    var toTarget = hasTarget ? target.Position - pos : Vector2.Zero;
    float dist = toTarget.Length();
    bool big = hasTarget && target.Rank != UnitRank.Fodder;
    bool los = hasTarget && layout.Geometry.LineOfSight(pos, target.Position, 10f);
    // The room's goal (a carrier running for the gate, a hoarder) is worth pushing through some crowd.
    bool objective = hasTarget && IsPriority(target);

    // Ring check: enemies close around in most directions.
    Span<int> sectors = stackalloc int[8];
    int around = crowd.Sectors(snap, pos, 280f, sectors);
    int filled = 0;
    for (int i = 0; i < sectors.Length; i++)
      if (sectors[i] >= 2) filled++;
    bool ring = around >= 10 && filled >= 6;
    breakOut = ranged
      ? ring || contactCount >= 4 || (contactCount >= 2 && hpFraction < 0.5f)
      : (contactCount >= 9 && hpFraction < 0.55f) || (contactCount >= 3 && hpFraction < 0.3f) || (ring && hpFraction < 0.4f);

    Vector2 desired;
    float want, tolerance;
    bool mayStay = false;
    // Where the crowd is thinnest: kiting leads the horde round into open ground, not into a wall.
    var toOpen = MathX.SafeNormalize(OpenGround(snap, layout, pos, tick: snap.Tick) - pos, away);
    var flee = MathX.SafeNormalize(away * 0.6f + toOpen, away);
    if (ranged)
    {
      float comfort = support ? 300f : 260f;
      // Carrying a damaging aura (a circle that moves with you): graze the crowd's front with it.
      float aura = CarriedAura(snap, pos, self.Team);
      if (aura > 0f && hpFraction > 0.5f) comfort = MathF.Max(90f, aura * 0.6f);
      float range = slots[0].Range * 0.9f;
      if (big && target.Rank is UnitRank.Boss or UnitRank.Captain) range = MathF.Max(range * 0.8f, 300f);
      // Running only helps against what is slower than you: fast, frail swarms are shot down
      // where you stand (sidestepping), the slow bulk is kited.
      bool outrun = nearIndex >= 0 && crowd.SpeedOf(snap.Units[nearIndex].DefId) < speed * 0.85f;
      if (breakOut || (nearest < comfort && (outrun || contactCount >= 2) && !(objective && hpFraction > 0.4f)))
      {
        desired = flee;
        want = 1.6f;
        tolerance = 1.3f;
      }
      else if (objective && (dist > MathF.Min(range, 420f) || !los || ShotBlocked(snap, pos, target.Position, target.Radius)))
      {
        // Close in (cutting off a carrier on its way to the gate), and step round the bodies that
        // would eat the shots.
        var meet = target.Position;
        if (goal == RoomGoal.Carriers && hasGate && dist > 500f)
        {
          var toGate = gate - meet;
          float left = toGate.Length();
          if (left > 1f) meet += toGate / left * MathF.Min(left, 0.4f * dist);
        }
        var chase = MathX.SafeNormalize(PathTo(layout, pos, meet), Vector2.Zero);
        if (los && dist <= range) chase = MathX.SafeNormalize(chase * 0.5f + MathX.Perp(chase) * strafeSign, chase);
        desired = chase;
        want = 1.5f;
        tolerance = 0.6f;
      }
      else if (nearest < comfort)
      {
        desired = MathX.Perp(-away) * strafeSign * 0.6f + away * 0.4f;
        want = 0.8f;
        tolerance = 1f;
      }
      else if (hasTarget && (dist > range || !los))
      {
        desired = MathX.SafeNormalize(PathTo(layout, pos, target.Position), Vector2.Zero);
        want = 1f;
        tolerance = 1.1f;
      }
      else
      {
        // Circle the mass at range, drifting outwards as it closes.
        var side = MathX.Perp(-away) * strafeSign;
        float closing = Math.Clamp((comfort + 220f - nearest) / 220f, 0f, 1f);
        desired = MathX.SafeNormalize(side + away * closing, side);
        want = 0.7f;
        tolerance = 1f;
      }
    }
    else
    {
      float reach = basicRange * 0.8f + (hasTarget ? target.Radius : 0f);
      if (breakOut || hpFraction < 0.3f)
      {
        desired = flee;
        want = 1.6f;
        tolerance = 1.4f;
      }
      else if (hasTarget && (dist > reach || !los))
      {
        desired = MathX.SafeNormalize(PathTo(layout, pos, target.Position), Vector2.Zero);
        want = objective ? 1.5f : 1.2f;
        // Wade in, but less eagerly as the hits add up.
        tolerance = objective ? 0.2f : 0.25f + 0.6f * (1f - hpFraction);
      }
      else
      {
        // In reach: hold and swing, shuffling along the front (sticking to an objective target).
        var along = hasTarget ? MathX.Perp(MathX.SafeNormalize(toTarget, Vector2.UnitX)) * strafeSign : Vector2.Zero;
        desired = objective ? MathX.SafeNormalize(toTarget, Vector2.Zero) * (dist > reach * 0.6f ? 0.8f : 0f) + along * 0.3f : along;
        want = objective ? 1f : 0.4f;
        tolerance = objective ? 0.25f : 0.3f + 0.8f * (1f - hpFraction);
        mayStay = true;
      }
    }
    var heading = CrowdSteer(snap, layout, pos, self.Radius, speed, desired, want, tolerance, mayStay, support ? 380f : 650f);
    if (breakOut) breakOutDir = heading == Vector2.Zero ? away : heading;
    lastHeading = heading;

    // Swing or shoot where it hits the most, unless something worth focusing is in reach.
    attack = nearest <= basicRange + 20f || (hasTarget && dist <= basicRange + target.Radius && los);
    aim = BasicAim(snap, layout, pos, targetIndex, basicRange);
    return heading;
  }

  /// <summary>
  /// Picks the way to go among 16 headings (and standing still when allowed): low crowd threat
  /// along the way, no walls, corners or room edges, close to <paramref name="desired"/>, smooth
  /// with the last heading, near allies, out of danger and inside held ground.
  /// </summary>
  private Vector2 CrowdSteer(Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, float speed, Vector2 desired, float want, float tolerance, bool mayStay, float cohesion)
  {
    var geometry = layout.Geometry;
    float near = MathF.Max(110f, speed * 0.4f), far = MathF.Max(260f, speed * 0.9f);
    bool allies = AllyCentre(snap, out var allyCentre);
    float k = 0.22f * tolerance;
    // Walls and corners pin you only when there is a crowd to pin you.
    float edgeWeight = 1f + 0.04f * crowd.Threat(pos);
    Vector2 best = desired;
    float bestScore = float.MaxValue;
    float stayScore = float.MaxValue;
    if (mayStay)
    {
      stayScore = bestScore = crowd.Threat(pos) * k * 1.6f + EdgePenalty(layout, pos) * edgeWeight * 0.5f;
      best = Vector2.Zero;
    }
    // The heading kept from last tick unless another is clearly better: dithering between two
    // equal ways lets the crowd catch up.
    int keep = lastHeading == Vector2.Zero ? -1 : ((int)MathF.Round(MathF.Atan2(lastHeading.Y, lastHeading.X) / (MathF.Tau / 16f)) + 16) % 16;
    float keepScore = float.MaxValue;
    for (int i = 0; i < 16; i++)
    {
      var dir = MathX.FromAngle(i * (MathF.Tau / 16f));
      var p1 = pos + dir * near;
      if (geometry.IsBlocked(p1, radius) || !geometry.LineOfSight(pos, p1, radius * 0.8f)) continue;
      var p2 = pos + dir * far;
      bool wall = geometry.IsBlocked(p2, radius) || !geometry.LineOfSight(p1, p2, radius * 0.8f);
      var end = wall ? p1 : p2;
      float score = k * (crowd.Threat(p1) + 0.7f * crowd.Threat(end));
      if (wall) score += 1.5f;
      score += (EdgePenalty(layout, end) + Hemmed(geometry, end, radius)) * edgeWeight;
      score -= want * Vector2.Dot(dir, desired);
      if (allies)
      {
        float apart = Vector2.Distance(p2, allyCentre) - cohesion;
        if (apart > 0f) score += apart / 250f;
      }
      score += DangerAt(snap, layout, p1, radius) * 6f;
      if (hasSafe && Vector2.Distance(p2, safeCenter) > safeRadius) score += 20f;
      if (hasAnchor && Vector2.Distance(p2, anchor) > anchorRadius) score += 2.5f;
      if (i == keep) keepScore = score;
      if (score < bestScore)
      {
        bestScore = score;
        best = dir;
      }
    }
    if (keep >= 0 && keepScore < float.MaxValue && keepScore < stayScore
        && (--headingHold > 0 || keepScore <= bestScore + MathF.Max(1.2f, 0.15f * MathF.Abs(bestScore)))) return lastHeading;
    headingHold = 8;
    return best;
  }

  /// <summary>Obstacles hemming a point in: 0.7 per blocked side of four probes 170 away.</summary>
  private static float Hemmed(RoomGeometry geometry, Vector2 p, float radius)
  {
    if (geometry.Obstacles.Length == 0) return 0f;
    float n = 0f;
    if (geometry.IsBlocked(p + new Vector2(170f, 0f), radius)) n += 0.7f;
    if (geometry.IsBlocked(p - new Vector2(170f, 0f), radius)) n += 0.7f;
    if (geometry.IsBlocked(p + new Vector2(0f, 170f), radius)) n += 0.7f;
    if (geometry.IsBlocked(p - new Vector2(0f, 170f), radius)) n += 0.7f;
    return n;
  }

  /// <summary>
  /// The open ground to kite towards: of points on rings around the hero (up to ~1300 away), the
  /// one with the least crowd around it and on the way there, away from walls and corners.
  /// Refreshed every 10 ticks.
  /// </summary>
  private Vector2 OpenGround(Snapshot snap, RoomLayoutDef layout, Vector2 pos, int tick)
  {
    if (tick - openGoalTick < 10 && openGoal != Vector2.Zero && Vector2.Distance(openGoal, pos) > 150f) return openGoal;
    openGoalTick = tick;
    var geometry = layout.Geometry;
    var best = pos;
    float bestScore = float.MaxValue;
    for (int ring = 1; ring <= 3; ring++)
    {
      float r = 450f * ring;
      for (int i = 0; i < 16; i++)
      {
        var dir = MathX.FromAngle(i * (MathF.Tau / 16f));
        var p = pos + dir * r;
        if (p.X < 150f || p.Y < 150f || p.X > layout.Width - 150f || p.Y > layout.Height - 150f) continue;
        if (geometry.IsBlocked(p, 60f)) continue;
        float score = crowd.CountBox(p, 320f) + 0.6f * crowd.CountBox(pos + dir * (r * 0.5f), 200f) + EdgePenalty(layout, p) * 12f + r / 300f;
        if (openGoal != Vector2.Zero && Vector2.Distance(p, openGoal) < 300f) score -= 3f;
        if (score < bestScore)
        {
          bestScore = score;
          best = p;
        }
      }
    }
    openGoal = best;
    return best;
  }

  /// <summary>Room edges and corners are where crowds pin you: 0 in the open, rising near walls, double in corners.</summary>
  private static float EdgePenalty(RoomLayoutDef layout, Vector2 p)
  {
    const float margin = 380f;
    float ex = MathF.Min(p.X, layout.Width - p.X), ey = MathF.Min(p.Y, layout.Height - p.Y);
    float px = MathF.Max(0f, margin - ex) / margin, py = MathF.Max(0f, margin - ey) / margin;
    return 1.6f * (px + py) + 2.4f * px * py;
  }

  /// <summary>Centre of the other living heroes (false when alone).</summary>
  private bool AllyCentre(Snapshot snap, out Vector2 centre)
  {
    centre = Vector2.Zero;
    int n = 0;
    for (int i = 0; i < snap.HeroCount; i++)
    {
      ref readonly var h = ref snap.Heroes[i];
      if (h.PlayerId == PlayerId || h.Life != HeroLife.Alive || !snap.TryGetUnit(h.UnitId, out var u)) continue;
      centre += u.Position;
      n++;
    }
    if (n == 0) return false;
    centre /= n;
    return true;
  }

  // ---- Aiming ----

  /// <summary>Where the basic attack goes: a focus target in reach, else the most crowd along its shape.</summary>
  private Vector2 BasicAim(Snapshot snap, RoomLayoutDef layout, Vector2 pos, int targetIndex, float range)
  {
    var def = slots![0].Def;
    bool projectile = (def.Tags & AbilityTags.Projectile) != 0;
    if (targetIndex >= 0)
    {
      ref readonly var t = ref snap.Units[targetIndex];
      if (t.Rank != UnitRank.Fodder && Vector2.Distance(pos, t.Position) <= range + t.Radius && layout.Geometry.LineOfSight(pos, t.Position, 10f))
        return Lead(t, pos, projectile ? 2000f : 0f);
    }
    if (def.Aim == AimShape.Cone)
    {
      var dir = BestCone(pos, range, def.AimHalfAngleDeg, out int hits);
      if (hits > 0) return pos + dir * range * 0.6f;
    }
    else
    {
      // A projectile stops at the first enemy unless it pierces: the front of the crowd matters most.
      var dir = BestLine(layout, pos, MathF.Min(range, 520f), 70f, out int hits);
      if (hits > 0) return pos + dir * 300f;
    }
    if (targetIndex >= 0) return Lead(snap.Units[targetIndex], pos, projectile ? 2000f : 0f);
    return pos + lastHeading * 100f;
  }

  /// <summary>
  /// The centre within <paramref name="range"/> of <paramref name="from"/> where a circle of
  /// <paramref name="radius"/> covers the most enemies (cell resolution; nearer spots win ties).
  /// </summary>
  private Vector2 BestCircle(Vector2 from, float range, float radius, out int hits, float nearBias = 0.15f)
  {
    hits = 0;
    var best = from;
    float bestScore = 0f;
    float half = MathF.Max(CrowdMap.Cell * 0.5f, radius * 0.886f);
    float step = MathF.Max(CrowdMap.Cell, radius * 0.5f);
    int steps = (int)(range / step);
    for (int y = -steps; y <= steps; y++)
      for (int x = -steps; x <= steps; x++)
      {
        var p = from + new Vector2(x * step, y * step);
        float d = Vector2.Distance(p, from);
        if (d > range) continue;
        int n = crowd.CountBox(p, half);
        if (n == 0) continue;
        float score = n * (1f + nearBias * (1f - d / MathF.Max(1f, range)));
        if (score <= bestScore) continue;
        bestScore = score;
        best = p;
        hits = n;
      }
    return best;
  }

  /// <summary>The heading (of 24) along which a line of the given length and width crosses the most enemies.</summary>
  private Vector2 BestLine(RoomLayoutDef layout, Vector2 from, float length, float width, out int hits)
  {
    hits = 0;
    var best = lastHeading == Vector2.Zero ? Vector2.UnitX : lastHeading;
    float half = MathF.Max(CrowdMap.Cell * 0.5f, width * 0.5f);
    float spacing = half * 2f;
    int samples = Math.Max(1, (int)(length / spacing));
    for (int i = 0; i < 24; i++)
    {
      var dir = MathX.FromAngle(i * (MathF.Tau / 24f));
      int n = 0;
      for (int s = 0; s < samples; s++)
      {
        var p = from + dir * (half + s * spacing);
        if (s > 0 && layout.Geometry.IsBlocked(p, 1f)) break;
        n += crowd.CountBox(p, half);
      }
      if (n <= hits) continue;
      hits = n;
      best = dir;
    }
    return best;
  }

  /// <summary>Radius of a friendly ground effect centred on us that travels with us (0: none).</summary>
  private static float CarriedAura(Snapshot snap, Vector2 pos, Team team)
  {
    float best = 0f;
    for (int i = 0; i < snap.ZoneCount; i++)
    {
      ref readonly var z = ref snap.Zones[i];
      if (z.Team != team || z.Shape != ZoneShape.Circle || z.Visual != ZoneVisual.HealingGround || z.DurationLeft < 0.5f) continue;
      if (Vector2.DistanceSquared(z.Position, pos) < 16f * 16f) best = MathF.Max(best, z.Radius);
    }
    return best;
  }

  /// <summary>Whether two or more enemies stand on the line of fire to a target (they would take the shots).</summary>
  private bool ShotBlocked(Snapshot snap, Vector2 from, Vector2 to, float targetRadius)
  {
    var d = to - from;
    float len = d.Length() - targetRadius - 30f;
    if (len <= 60f) return false;
    var dir = d / d.Length();
    int n = 0;
    for (float t = 50f; t < len && n < 2; t += 70f) n += crowd.CountCircle(snap, from + dir * t, 32f);
    return n >= 2;
  }

  /// <summary>The heading (of 16) whose cone of <paramref name="reach"/> covers the most enemies.</summary>
  private Vector2 BestCone(Vector2 from, float reach, float halfAngleDeg, out int hits)
  {
    hits = 0;
    var best = lastHeading == Vector2.Zero ? Vector2.UnitX : lastHeading;
    float spread = MathF.Min(1f, MathF.Sin(halfAngleDeg * MathX.Deg2Rad));
    float half = MathF.Max(CrowdMap.Cell * 0.5f, reach * 0.35f * MathF.Max(0.5f, spread));
    for (int i = 0; i < 16; i++)
    {
      var dir = MathX.FromAngle(i * (MathF.Tau / 16f));
      int n = crowd.CountBox(from + dir * reach * 0.55f, half);
      if (n <= hits) continue;
      hits = n;
      best = dir;
    }
    return best;
  }

  /// <summary>Hits an area needs before it is worth casting into a horde; lower once it has waited a while.</summary>
  private int HordeMinHits(bool ult, int slot, int tick)
  {
    float waited = ReadySeconds(slot, tick);
    if (ult) return waited > 8f ? 4 : 10;
    return waited > 3f ? 2 : 4;
  }

  /// <summary>
  /// Where a movement ability should take us out of a closing ring: the heading (of 16) whose
  /// landing point after <paramref name="distance"/> has the least crowd, clear of walls and edges.
  /// </summary>
  private Vector2 BreakOutPoint(Snapshot snap, RoomLayoutDef layout, Vector2 pos, float radius, float distance, bool passesWalls)
  {
    var geometry = layout.Geometry;
    var best = pos;
    float bestScore = float.MaxValue;
    for (int i = 0; i < 16; i++)
    {
      var dir = MathX.FromAngle(i * (MathF.Tau / 16f));
      var p = geometry.ClampToBounds(pos + dir * distance, radius);
      if (geometry.IsBlocked(p, radius) || !Allowed(p)) continue;
      if (!passesWalls && !geometry.LineOfSight(pos, p, radius * 0.8f)) continue;
      float score = crowd.Threat(p) + 0.5f * crowd.Threat(pos + dir * distance * 1.6f) + EdgePenalty(layout, p) * 4f + DangerAt(snap, layout, p, radius) * 25f;
      if (breakOutDir != Vector2.Zero) score -= 2f * Vector2.Dot(dir, breakOutDir);
      if (score < bestScore)
      {
        bestScore = score;
        best = p;
      }
    }
    return best;
  }
  // ---- Abilities ----

  /// <summary>
  /// Ability use in a horde fight: breaking out of a closing ring comes first, then focus targets
  /// (captains, specials, bosses, objectives), then areas aimed where they hit the most, held
  /// briefly while they would hit almost nothing.
  /// </summary>
  private bool TryHordeAbilities(Snapshot snap, in HeroState hero, in UnitState self, HeroDef heroDef, RoomLayoutDef layout, int targetIndex, int tick)
  {
    ref readonly var target = ref snap.Units[targetIndex];
    var pos = self.Position;
    float dist = Vector2.Distance(pos, target.Position);
    bool focus = target.Rank != UnitRank.Fodder;
    bool heavy = target.Rank is UnitRank.Captain or UnitRank.Boss || IsPriority(target);
    float hpFraction = self.MaxHp > 0f ? self.Hp / self.MaxHp : 1f;
    bool ranged = heroDef.PreferredRange >= 300f;
    var geometry = layout.Geometry;
    // Try escapes before damage when surrounded. A fast attack can otherwise use up
    // the decision window while the bot walks into the front of the pack.
    int first = 1;
    if (breakOut || urgent)
      for (int i = 1; i < SimConst.AbilitySlots; i++)
        if ((slots![i].Def.Tags & AbilityTags.Movement) != 0) { first = i; break; }
    for (int i = 1; i < SimConst.AbilitySlots; i++)
    {
      int slot = i == 1 ? first : i <= first ? i - 1 : i;
      if (hero.Cooldowns[slot] > 0f) continue;
      var s = slots![slot];
      var def = s.Def;
      var tags = def.Tags;
      float radius = def.AimRadiusValue >= 0 ? s.V(def.AimRadiusValue) : 250f;
      bool ult = def.IsUltimate;
      int minHits = HordeMinHits(ult, slot, tick);
      Vector2 point;
      int targetId = 0;
      if ((tags & AbilityTags.Movement) != 0)
      {
        if (def.Targeting is not (TargetingType.Direction or TargetingType.Ground)) continue;
        float reach = def.Targeting == TargetingType.Direction && def.AimRadiusValue >= 0 ? radius : s.Range;
        if (urgent) point = def.Targeting == TargetingType.Ground ? PointInRange(pos, safePoint, s.Range) : safePoint;
        else if (inDanger) point = pos + dangerEscape * reach;
        else if (breakOut)
        {
          point = BreakOutPoint(snap, layout, pos, self.Radius, reach, def.Targeting == TargetingType.Ground);
          if (point == pos) continue;
        }
        else if (!ranged && def.Targeting == TargetingType.Direction && hpFraction > 0.55f)
        {
          // A charge: onto a focus target, or through the thick of the crowd.
          if (focus && heavy && dist > 240f && dist < reach + 150f && geometry.LineOfSight(pos, target.Position, 40f)) point = target.Position;
          else
          {
            var dir = BestLine(layout, pos, reach, 120f, out int hits);
            if (hits < minHits + 4) continue;
            point = pos + dir * reach;
          }
        }
        else continue;
        if (!Allowed(PointInRange(pos, point, reach))) continue;
        session.SendCommand(PlayerCommand.CastAbility(slot, point, 0));
        return true;
      }
      switch (def.Targeting)
      {
        case TargetingType.Self:
        {
          int near = CountEnemiesNear(snap, pos, radius * 0.9f);
          if (near == 0) continue;
          bool focusNear = focus && dist <= radius + target.Radius;
          if ((tags & AbilityTags.Buff) != 0)
          {
            // Taunts and guards are for when the crowd is on you.
            if (contactCount < 3 && near < 8 && !(heavy && focusNear) && !(hpFraction < 0.5f && near >= 2)) continue;
          }
          else
          {
            bool peel = (tags & AbilityTags.Duration) != 0 && contactCount >= 3;
            if (near < minHits && !(focusNear && (heavy || !ult)) && !peel) continue;
          }
          point = pos;
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Summon) != 0:
        {
          if (ult)
          {
            var spot = BestCircle(pos, s.Range, 300f, out int hits, 0.4f);
            if (heavy && dist <= s.Range + 300f) spot = target.Position;
            else if (hits < minHits) continue;
            point = PointInRange(pos, spot, s.Range);
          }
          else
          {
            // Between you and the crowd's front, where it draws them and reaches far.
            float nearest = NearestEnemyDistance(snap, pos, out var front);
            if (nearest > s.Range + 500f) continue;
            point = PointInRange(pos, Vector2.Lerp(pos, front, 0.4f), s.Range);
          }
          if (geometry.IsBlocked(point, 30f)) point = pos;
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Heal) != 0:
        {
          int wounded = LowestAlly(snap, pos, s.Range + radius * 0.5f, 0.75f);
          if (wounded >= 0) point = PointInRange(pos, snap.Units[wounded].Position, s.Range);
          else if (contactCount >= 3) point = pos;
          else
          {
            point = BestCircle(pos, MathF.Min(s.Range, 600f), radius, out int hits, 0.6f);
            if (hits < minHits) continue;
          }
          break;
        }
        case TargetingType.Ground when (tags & AbilityTags.Trap) != 0:
        {
          // Where the crowd walks in: the thickest ground near you.
          point = BestCircle(pos, MathF.Min(s.Range, 520f), radius, out int hits, 0.8f);
          if (hits < 3) continue;
          break;
        }
        case TargetingType.Ground:
        {
          bool shielded = focus && FacesUsWithGuard(target, pos);
          if ((heavy || shielded) && dist <= s.Range + radius * 0.5f)
          {
            point = PointInRange(pos, target.Position, s.Range);
            break;
          }
          // Crowd control lands close, where it buys room (at your feet when the ring closes); damage
          // lands where it hits most.
          bool control = (tags & AbilityTags.Duration) != 0 && (tags & AbilityTags.Periodic) == 0;
          if (control && breakOut)
          {
            point = pos;
            break;
          }
          point = BestCircle(pos, s.Range, radius, out int hits, control ? 0.6f : 0.15f);
          if (hits < minHits) continue;
          break;
        }
        case TargetingType.Direction:
        {
          float length = def.AimRadiusValue >= 0 ? radius : s.Range;
          if (focus && heavy && dist <= length * 0.95f && geometry.LineOfSight(pos, target.Position, 10f))
          {
            point = target.Position;
            break;
          }
          int hits;
          Vector2 dir;
          if (def.Aim == AimShape.Cone) dir = BestCone(pos, length, def.AimHalfAngleDeg, out hits);
          else
          {
            float width = def.AimWidthValue >= 0 ? s.V(def.AimWidthValue) : 60f;
            dir = BestLine(layout, pos, length, width, out hits);
          }
          if (hits < minHits) continue;
          point = pos + dir * MathF.Min(length, 400f);
          break;
        }
        case TargetingType.UnitEnemy:
        {
          bool chain = (tags & AbilityTags.Chain) != 0;
          int best;
          if (!chain && focus && dist <= s.Range) best = targetIndex;
          else best = BestUnitTarget(snap, pos, s.Range, chain, PriorityDef);
          if (best < 0) continue;
          ref readonly var u = ref snap.Units[best];
          // Single-target channels are wasted on fodder unless they have waited long and the crowd is thick.
          if (!chain && u.Rank == UnitRank.Fodder && (ReadySeconds(slot, tick) < 12f || CountEnemiesNear(snap, pos, s.Range) < 25)) continue;
          if (chain && u.Rank == UnitRank.Fodder && crowd.CountBox(u.Position, 300f) < minHits) continue;
          point = u.Position;
          targetId = u.Id;
          break;
        }
        case TargetingType.UnitAlly:
        {
          // Breaking out of a ring: the ward (shield and haste) goes on yourself.
          int best = breakOut ? snap.IndexOfUnit(self.Id) : WardTarget(snap, self, s.Range);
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
}
