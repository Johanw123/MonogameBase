using System;
using System.Numerics;

namespace LabGame.Sim;

/// <summary>
/// Seeded random generator (xoshiro128**). The simulation owns every instance, so a run is
/// reproducible from its seed and inputs. Never use <see cref="Random"/> in the sim.
/// </summary>
public sealed class Rng
{
  private uint s0, s1, s2, s3;

  public Rng(ulong seed) => Reseed(seed);

  public void Reseed(ulong seed)
  {
    // SplitMix64 expands the seed so nearby seeds give unrelated streams.
    ulong z = seed;
    s0 = (uint)SplitMix(ref z);
    s1 = (uint)SplitMix(ref z);
    s2 = (uint)SplitMix(ref z);
    s3 = (uint)SplitMix(ref z);
    if ((s0 | s1 | s2 | s3) == 0) s0 = 1;
  }

  private static ulong SplitMix(ref ulong x)
  {
    ulong z = x += 0x9E3779B97F4A7C15UL;
    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
    return z ^ (z >> 31);
  }

  public uint NextUInt()
  {
    uint result = BitOperations.RotateLeft(s1 * 5, 7) * 9;
    uint t = s1 << 9;
    s2 ^= s0;
    s3 ^= s1;
    s1 ^= s2;
    s0 ^= s3;
    s2 ^= t;
    s3 = BitOperations.RotateLeft(s3, 11);
    return result;
  }

  public ulong NextULong() => ((ulong)NextUInt() << 32) | NextUInt();

  /// <summary>Uniform in [0, max). Returns 0 when max is 0 or less.</summary>
  public int Next(int max) => max <= 0 ? 0 : (int)((NextUInt() * (ulong)max) >> 32);

  /// <summary>Uniform in [min, maxExclusive).</summary>
  public int Range(int min, int maxExclusive) => min + Next(maxExclusive - min);

  /// <summary>Uniform in [0, 1).</summary>
  public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

  public float Range(float min, float max) => min + (max - min) * NextFloat();

  public bool Chance(float probability) => probability > 0f && (probability >= 1f || NextFloat() < probability);

  public Vector2 UnitVector()
  {
    float a = NextFloat() * MathF.Tau;
    return new Vector2(MathF.Cos(a), MathF.Sin(a));
  }

  public Vector2 InsideCircle(float radius) => UnitVector() * (radius * MathF.Sqrt(NextFloat()));

  /// <summary>A hash of the generator state, for determinism checks.</summary>
  public uint StateHash => s0 ^ (s1 * 31) ^ (s2 * 131) ^ (s3 * 1031);
}
