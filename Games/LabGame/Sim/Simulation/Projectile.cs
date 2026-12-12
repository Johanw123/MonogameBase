using System;
using System.Collections.Generic;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>Optional behaviour hooks of a projectile (legendaries, special shots). Share one instance per ability.</summary>
public sealed class ProjectileHooks
{
  /// <summary>After a hit was applied, before pierce/fork/chain is resolved.</summary>
  public Action<World, Projectile, Unit>? OnHit;
  /// <summary>When the projectile ends without a target: range used up or hit a wall.</summary>
  public Action<World, Projectile>? OnExpire;
}

/// <summary>Everything needed to fire projectiles. Build with <see cref="CastContext.MakeProjectile"/>.</summary>
public struct ProjectileSpec
{
  public float Speed;
  public float Range;
  public float Radius;
  /// <summary>Base count before extra projectiles from the bundle.</summary>
  public int Count;
  /// <summary>Base fan angle in degrees for Count &gt; 1.</summary>
  public float SpreadDeg;
  public HitSpec Hit;
  public ProjectileVisual Visual;
  public int Pierce;
  public int Chain;
  public int Fork;
  public float ChainRange;
  public float Homing;
  public int HomingTargetId;
  /// <summary>Damage multiplier lost per unit pierced (0.15 = 15% less each hit).</summary>
  public float Falloff;
  public float MinDamageMult;
  public bool PassThroughWalls;
  public ProjectileHooks? Hooks;
  public SlotStats? Slot;
  public int UserInt;
}

public sealed class Projectile
{
  public int Id { get; internal set; }
  public bool Alive { get; internal set; }
  public Team Team;
  public int OwnerId;
  public int OwnerPlayer = -1;
  public int AbilityId = -1;
  public ProjectileVisual Visual;
  public Vector2 Position;
  public Vector2 Velocity;
  public float Speed;
  public float Radius;
  public float RangeLeft;
  public int Pierce;
  public int Chain;
  public int Fork;
  public float ChainRange;
  public float Homing;
  public int HomingTargetId;
  public float Falloff;
  public float MinDamageMult;
  /// <summary>Current damage multiplier after falloff.</summary>
  public float DamageMult = 1f;
  public bool PassThroughWalls;
  public HitSpec Hit;
  public ProjectileHooks? Hooks;
  public SlotStats? Slot;
  /// <summary>Free for hooks (for example "already split").</summary>
  public int UserInt;
  // Sized for piercing through a horde: growing a pooled list mid-fight allocates.
  internal readonly List<int> HitIds = new(256);
  internal int HomingSearchTimer;

  public Vector2 Direction => Speed > 0f ? Velocity / Speed : Vector2.UnitX;
  public bool HasHit(int unitId) => HitIds.Contains(unitId);
}

public sealed partial class World
{
  private readonly List<Projectile> projectiles = new(256);
  private readonly Stack<Projectile> projectilePool = new();
  private int nextProjectileId = 1;

  public IReadOnlyList<Projectile> Projectiles => projectiles;

  /// <summary>Fires one projectile (no count or spread handling; see <see cref="CastContext.FireProjectiles"/>).</summary>
  public Projectile SpawnProjectile(in ProjectileSpec spec, Vector2 origin, Vector2 dir)
  {
    var p = projectilePool.Count > 0 ? projectilePool.Pop() : new Projectile();
    p.Id = nextProjectileId++;
    p.Alive = true;
    p.Team = spec.Hit.SourceTeam;
    p.OwnerId = spec.Hit.SourceId;
    p.OwnerPlayer = spec.Hit.SourcePlayer;
    p.AbilityId = spec.Hit.AbilityId;
    p.Visual = spec.Visual;
    p.Position = origin;
    p.Speed = MathF.Max(1f, spec.Speed);
    p.Velocity = MathX.SafeNormalize(dir, Vector2.UnitX) * p.Speed;
    p.Radius = spec.Radius;
    p.RangeLeft = spec.Range;
    p.Pierce = spec.Pierce;
    p.Chain = spec.Chain;
    p.Fork = spec.Fork;
    p.ChainRange = spec.ChainRange > 0f ? spec.ChainRange : 550f;
    p.Homing = spec.Homing;
    p.HomingTargetId = spec.HomingTargetId;
    p.Falloff = spec.Falloff;
    p.MinDamageMult = spec.MinDamageMult;
    p.DamageMult = 1f;
    p.PassThroughWalls = spec.PassThroughWalls;
    p.Hit = spec.Hit;
    p.Hooks = spec.Hooks;
    p.Slot = spec.Slot;
    p.UserInt = spec.UserInt;
    p.HitIds.Clear();
    p.HomingSearchTimer = 0;
    projectiles.Add(p);
    return p;
  }

  /// <summary>A copy of <paramref name="source"/> flying in a new direction (forks, splits). Hit list is copied.</summary>
  public Projectile CloneProjectile(Projectile source, Vector2 dir)
  {
    var p = projectilePool.Count > 0 ? projectilePool.Pop() : new Projectile();
    p.Id = nextProjectileId++;
    p.Alive = true;
    p.Team = source.Team;
    p.OwnerId = source.OwnerId;
    p.OwnerPlayer = source.OwnerPlayer;
    p.AbilityId = source.AbilityId;
    p.Visual = source.Visual;
    p.Position = source.Position;
    p.Speed = source.Speed;
    p.Velocity = MathX.SafeNormalize(dir, Vector2.UnitX) * source.Speed;
    p.Radius = source.Radius;
    p.RangeLeft = source.RangeLeft;
    p.Pierce = source.Pierce;
    p.Chain = source.Chain;
    p.Fork = source.Fork;
    p.ChainRange = source.ChainRange;
    p.Homing = source.Homing;
    p.HomingTargetId = 0;
    p.Falloff = source.Falloff;
    p.MinDamageMult = source.MinDamageMult;
    p.DamageMult = source.DamageMult;
    p.PassThroughWalls = source.PassThroughWalls;
    p.Hit = source.Hit;
    p.Hooks = source.Hooks;
    p.Slot = source.Slot;
    p.UserInt = source.UserInt;
    p.HitIds.Clear();
    p.HitIds.AddRange(source.HitIds);
    p.HomingSearchTimer = 0;
    projectiles.Add(p);
    return p;
  }

  public void DestroyProjectile(Projectile p) => p.Alive = false;

  private void UpdateProjectiles(float dt)
  {
    // Index loop: hits can fork or split new projectiles onto the end of the list.
    for (int i = 0; i < projectiles.Count; i++)
    {
      var p = projectiles[i];
      if (!p.Alive) continue;
      UpdateHoming(p, dt);
      var from = p.Position;
      float step = p.Speed * dt;
      bool expire = false;
      if (step >= p.RangeLeft)
      {
        step = p.RangeLeft;
        expire = true;
      }
      var to = from + p.Velocity * (step / p.Speed);
      bool hitWall = false;
      if (!p.PassThroughWalls && Room.Obstacles.Length > 0 &&
          Room.SweepHitsObstacle(from, to, p.Radius * 0.5f, true, out float wallT))
      {
        to = from + (to - from) * wallT;
        hitWall = true;
      }
      p.RangeLeft -= Vector2.Distance(from, to);
      CollideProjectile(p, from, to);
      if (!p.Alive) continue;
      if (hitWall || expire || p.RangeLeft <= 0f || to.X < -200f || to.Y < -200f || to.X > Room.Width + 200f || to.Y > Room.Height + 200f)
      {
        p.Hooks?.OnExpire?.Invoke(this, p);
        p.Alive = false;
      }
    }
    int write = 0;
    for (int i = 0; i < projectiles.Count; i++)
    {
      var p = projectiles[i];
      if (p.Alive) projectiles[write++] = p;
      else projectilePool.Push(p);
    }
    projectiles.RemoveRange(write, projectiles.Count - write);
  }

  private void UpdateHoming(Projectile p, float dt)
  {
    if (p.Homing <= 0f) return;
    var target = GetUnit(p.HomingTargetId);
    if (target == null || !target.Targetable)
    {
      p.HomingTargetId = 0;
      if (--p.HomingSearchTimer > 0) return;
      p.HomingSearchTimer = 4;
      target = NearestHostileInCone(p.Team, p.Position, p.Direction, 700f, 0.8f, p.HitIds);
      if (target == null) return;
      p.HomingTargetId = target.Id;
    }
    var want = MathX.SafeNormalize(target.Position - p.Position, p.Direction);
    p.Velocity = MathX.RotateTowards(p.Direction, want, p.Homing * dt) * p.Speed;
  }

  private Unit? NearestHostileInCone(Team team, Vector2 pos, Vector2 dir, float range, float minDot, List<int>? exclude)
  {
    // Rings of cells outwards, stopping once no farther cell can hold a closer unit: a chain leap
    // or homing search in a thick horde looks at a few cells, not every unit within its range.
    // Ties go to the lower id, so the answer does not depend on the order cells are visited.
    int cx = grid.CellX(pos.X), cy = grid.CellY(pos.Y);
    int maxRing = Math.Min(Math.Max(grid.Columns, grid.Rows), (int)(range / SpatialGrid.CellSize) + 2);
    Unit? best = null;
    float bestD = range * range;
    int mark = scratch.Count;
    for (int ring = 0; ring <= maxRing; ring++)
    {
      float bound = (ring - 1) * SpatialGrid.CellSize - grid.MaxRadius;
      if (bound > range || (best != null && bound > 0f && bound * bound > bestD)) break;
      grid.QueryRing(cx, cy, ring, scratch);
      for (int i = mark; i < scratch.Count; i++)
      {
        var u = scratch[i];
        if (u.Team == team || !u.Targetable) continue;
        var d = u.Position - pos;
        float d2 = d.LengthSquared();
        if (d2 > bestD || (d2 == bestD && (best == null || u.Id > best.Id))) continue;
        if (d2 > 1f && Vector2.Dot(d / MathF.Sqrt(d2), dir) < minDot) continue;
        if (exclude != null && exclude.Contains(u.Id)) continue;
        bestD = d2;
        best = u;
      }
      scratch.Truncate(mark);
    }
    return best;
  }

  private void CollideProjectile(Projectile p, Vector2 from, Vector2 to)
  {
    var mid = (from + to) * 0.5f;
    float half = Vector2.Distance(from, to) * 0.5f;
    int mark = scratch.Count;
    grid.Query(mid, half + p.Radius, scratch);
    // Order candidates along the path so pierce and chain resolve front to back.
    int count = 0;
    for (int i = mark; i < scratch.Count; i++)
    {
      var u = scratch[i];
      if (u.Team == p.Team || !u.Targetable || p.HitIds.Contains(u.Id)) continue;
      float r = p.Radius + u.Radius;
      if (MathX.DistanceToSegmentSq(u.Position, from, to, out float t) > r * r) continue;
      scratch.Swap(mark + count, i);
      hitOrder[count] = t;
      count++;
      if (count == hitOrder.Length) break;
    }
    for (int a = 1; a < count; a++)
    {
      for (int b = a; b > 0 && hitOrder[b] < hitOrder[b - 1]; b--)
      {
        (hitOrder[b], hitOrder[b - 1]) = (hitOrder[b - 1], hitOrder[b]);
        scratch.Swap(mark + b, mark + b - 1);
      }
    }
    for (int k = 0; k < count && p.Alive; k++)
    {
      var u = scratch[mark + k];
      if (!u.Targetable) continue;
      p.Position = from + (to - from) * hitOrder[k];
      ProjectileHitUnit(p, u);
    }
    scratch.Truncate(mark);
    if (p.Alive) p.Position = to;
  }

  private readonly float[] hitOrder = new float[96];

  private void ProjectileHitUnit(Projectile p, Unit u)
  {
    p.HitIds.Add(u.Id);
    if (u.EnemyDef != null && EnemyTraits.GuardBlocks(u, p.Direction))
    {
      // A frontal guard stops the projectile outright (pierce, fork and chain included).
      Emit(new SimEvent { Type = SimEventType.ProjectileHit, Source = p.Id, Target = u.Id, Def = p.AbilityId, Pos = p.Position, Flags = SimEventFlags.Absorbed });
      EnemyTraits.Strain(this, u);
      p.Alive = false;
      return;
    }
    var hit = p.Hit;
    hit.Damage *= p.DamageMult;
    hit.KnockDir = p.Direction;
    if ((hit.Flags & HitFlags.Pull) == 0) hit.Flags |= HitFlags.KnockAlongDir;
    var owner = GetUnit(p.OwnerId);
    ApplyHit(u, in hit, owner);
    Emit(new SimEvent { Type = SimEventType.ProjectileHit, Source = p.Id, Target = u.Id, Def = p.AbilityId, Pos = p.Position });
    p.Hooks?.OnHit?.Invoke(this, p, u);
    if (!p.Alive) return;

    if (p.Pierce > 0)
    {
      p.Pierce--;
      p.DamageMult = MathF.Max(p.MinDamageMult, p.DamageMult * (1f - p.Falloff));
      return;
    }
    if (p.Fork > 0)
    {
      var dir = p.Direction;
      for (int side = -1; side <= 1; side += 2)
      {
        var child = CloneProjectile(p, MathX.Rotate(dir, side * 0.45f));
        child.Fork = p.Fork - 1;
      }
      p.Alive = false;
      return;
    }
    if (p.Chain > 0)
    {
      var next = NearestHostileInCone(p.Team, u.Position, Vector2.UnitX, p.ChainRange, -2f, p.HitIds);
      if (next != null)
      {
        p.Chain--;
        p.Position = u.Position;
        p.Velocity = MathX.SafeNormalize(next.Position - u.Position, p.Direction) * p.Speed;
        p.HomingTargetId = next.Id;
        p.RangeLeft = MathF.Max(p.RangeLeft, p.ChainRange + 100f);
        return;
      }
    }
    p.Alive = false;
  }
}
