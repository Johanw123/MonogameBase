using System;
using System.Collections.Generic;
using System.Globalization;

namespace LabGame.Client;

/// <summary>
/// Number strings for per-frame text without allocating: each distinct value is formatted
/// once and reused.
/// </summary>
public static class Fmt
{
  private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
  private static readonly string?[] ints = new string?[100_000];
  private static readonly string?[] tenths = new string?[10_000];
  private static readonly string?[] plus = new string?[100_000];
  private static readonly Dictionary<long, string> pairs = new();
  private static readonly string?[] wholePercents = new string?[1001];
  private static readonly string?[] clocks = new string?[3600];

  /// <summary>"123".</summary>
  public static string Int(int value) =>
    (uint)value < (uint)ints.Length ? ints[value] ??= value.ToString(Inv) : value.ToString(Inv);

  /// <summary>"+123".</summary>
  public static string Plus(int value) =>
    (uint)value < (uint)plus.Length ? plus[value] ??= "+" + value.ToString(Inv) : "+" + value.ToString(Inv);

  /// <summary>"3.2" (one decimal).</summary>
  public static string Tenths(float value)
  {
    int t = (int)MathF.Round(value * 10f);
    return (uint)t < (uint)tenths.Length ? tenths[t] ??= (t / 10f).ToString("0.0", Inv) : value.ToString("0.0", Inv);
  }

  /// <summary>Remaining seconds as shown on a cooldown: one decimal below 10, whole seconds above.</summary>
  public static string Cooldown(float seconds) => seconds < 9.95f ? Tenths(seconds) : Int((int)MathF.Ceiling(seconds));

  /// <summary>"a / b", cached per pair.</summary>
  public static string Ratio(int a, int b)
  {
    long key = ((long)a << 32) | (uint)b;
    if (pairs.TryGetValue(key, out var s)) return s;
    if (pairs.Count > 4096) pairs.Clear();
    s = a.ToString(Inv) + " / " + b.ToString(Inv);
    pairs[key] = s;
    return s;
  }

  /// <summary>m:ss (cached below an hour).</summary>
  public static string Clock(float seconds)
  {
    int total = Math.Max(0, (int)seconds);
    if (total < clocks.Length) return clocks[total] ??= (total / 60).ToString(Inv) + ":" + (total % 60).ToString("00", Inv);
    return (total / 60).ToString(Inv) + ":" + (total % 60).ToString("00", Inv);
  }

  /// <summary>"45%" from a whole percentage (cached).</summary>
  public static string WholePercent(int percent) =>
    (uint)percent < (uint)wholePercents.Length ? wholePercents[percent] ??= percent.ToString(Inv) + "%" : percent.ToString(Inv) + "%";

  public static string Percent(float fraction) => (fraction * 100f).ToString("0.#", Inv) + "%";

  public static string Number(float value) => MathF.Abs(value - MathF.Round(value)) < 0.05f ? MathF.Round(value).ToString("0", Inv) : value.ToString("0.#", Inv);
}
