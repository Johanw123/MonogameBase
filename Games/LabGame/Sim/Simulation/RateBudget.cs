using System;

namespace LabGame.Sim;

/// <summary>
/// A token bucket that refills with world time: per-hit and per-kill effects take from it so a
/// horde of thousands cannot turn them into endless healing, explosions or cascades. Starts full.
/// </summary>
public struct RateBudget
{
  private float bank;
  private float time;
  private bool started;

  private void Refill(float now, float perSecond, float cap)
  {
    if (!started)
    {
      started = true;
      bank = cap;
    }
    else bank = MathF.Min(cap, bank + MathF.Max(0f, now - time) * perSecond);
    time = now;
  }

  /// <summary>
  /// Refills at <paramref name="perSecond"/> up to <paramref name="cap"/>, then grants up to
  /// <paramref name="want"/> of it. Returns what was granted (0 when spent).
  /// </summary>
  public float Take(float now, float want, float perSecond, float cap)
  {
    Refill(now, perSecond, cap);
    float got = MathF.Min(MathF.Max(0f, want), bank);
    bank -= got;
    return got;
  }

  /// <summary>Takes one whole token if there is one (refilling as <see cref="Take"/>).</summary>
  public bool TryTakeOne(float now, float perSecond, float cap)
  {
    Refill(now, perSecond, cap);
    if (bank < 1f) return false;
    bank -= 1f;
    return true;
  }
}

/// <summary>Per-hero budgets for effects that trigger on hits and kills (see <see cref="HeroRuntime.Budgets"/>).</summary>
public enum HeroBudget
{
  /// <summary>Lifesteal healing (core: <see cref="World.ApplyHit"/>).</summary>
  Lifesteal,
  /// <summary>Explosions of enemies killed by explode-on-kill hits.</summary>
  KillBlast,
  /// <summary>Content: healing on hit (Spirit Bolt mends).</summary>
  Mend,
  /// <summary>Content: healing on kill (Carrion Feast).</summary>
  KillHeal,
  /// <summary>Content: freezes on hit (Rime Locket).</summary>
  Freeze,
  /// <summary>Content: bursts on kill (Pyre Lantern).</summary>
  KillBurst,
  Count,
}
