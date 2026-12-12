using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Enemy defences that depend on where a hit comes from: frontal guards (shield bearers) and
/// the Warded elite affix. Called from <see cref="World.ApplyHit"/> and the projectile code.
/// </summary>
public static class EnemyTraits
{
  /// <summary>Warded enemies take less damage from attacks launched farther away than this.</summary>
  public const float WardedRange = 550f;
  public const float WardedReduction = 0.6f;

  /// <summary>
  /// True when something travelling along <paramref name="incomingDir"/> meets the unit's
  /// guarded front. A stunned guard drops its shield.
  /// </summary>
  public static bool GuardBlocks(Unit target, Vector2 incomingDir)
  {
    var def = target.EnemyDef;
    if (def == null || def.GuardHalfAngleDeg <= 0f || target.Team != Team.Enemies || target.IsStunned) return false;
    var dir = MathX.SafeNormalize(incomingDir, Vector2.Zero);
    if (dir == Vector2.Zero) return false;
    // Arriving head-on means travelling against the facing.
    return -Vector2.Dot(dir, target.Facing) >= MathF.Cos(def.GuardHalfAngleDeg * MathX.Deg2Rad);
  }

  /// <summary>Seconds a guard's strain lasts after the last guarded hit.</summary>
  public const float GuardStrainWindow = 3.5f;

  /// <summary>Counts a guarded hit; enough in a row stagger the unit (stunned = guard down).</summary>
  public static void Strain(World w, Unit target)
  {
    var def = target.EnemyDef;
    if (def == null || def.GuardBreakHits <= 0) return;
    if (target.GuardWindow <= 0f) target.GuardHits = 0;
    target.GuardWindow = GuardStrainWindow;
    if (++target.GuardHits < def.GuardBreakHits) return;
    target.GuardHits = 0;
    target.GuardWindow = 0f;
    // The stagger ignores crowd-control resistance: it is the shield's own weakness.
    w.ApplyStatus(target, StatusType.Stun, def.GuardBreakStun / MathF.Max(0.05f, 1f - target.CcResist), 1f, target.Id);
  }

  /// <summary>Damage multiplier for a direct (non-DoT) hit on an enemy.</summary>
  public static float DamageTakenMult(World w, Unit target, in HitSpec hit)
  {
    if (target.Team != Team.Enemies) return 1f;
    float mult = 1f;
    var def = target.EnemyDef;
    bool alongDir = (hit.Flags & HitFlags.KnockAlongDir) != 0;
    // A zero origin means the hit has no known source point (scripted procs): no directional defence.
    bool knownOrigin = hit.KnockOrigin != Vector2.Zero;
    if (def != null && def.GuardHalfAngleDeg > 0f && (alongDir || knownOrigin))
    {
      var incoming = alongDir ? hit.KnockDir : target.Position - hit.KnockOrigin;
      // Areas centred on the unit come from no direction: they go around the shield.
      float centred = target.Radius * 0.75f;
      if ((alongDir || incoming.LengthSquared() > centred * centred) && GuardBlocks(target, incoming))
      {
        mult *= 1f - def.GuardReduction;
        Strain(w, target);
      }
    }
    if (def != null && def.Resist > 0f && hit.Type == def.ResistType) mult *= 1f - def.Resist;
    if ((target.Affixes & EliteAffix.Warded) != 0 && knownOrigin &&
        Vector2.DistanceSquared(hit.KnockOrigin, target.Position) > WardedRange * WardedRange)
      mult *= 1f - WardedReduction;
    return mult;
  }
}
