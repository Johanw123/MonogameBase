using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace LabGame.Tests;

public sealed class AssertFailed : Exception
{
  public AssertFailed(string message) : base(message) { }
}

/// <summary>Minimal assertions; a failure throws and fails the current test.</summary>
public static class Check
{
  public static void True(bool condition, string message = "", [CallerArgumentExpression(nameof(condition))] string expr = "")
  {
    if (!condition) throw new AssertFailed($"expected true: {expr} {message}".TrimEnd());
  }

  public static void False(bool condition, string message = "", [CallerArgumentExpression(nameof(condition))] string expr = "")
  {
    if (condition) throw new AssertFailed($"expected false: {expr} {message}".TrimEnd());
  }

  public static void Equal<T>(T expected, T actual, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
      throw new AssertFailed($"{expr}: expected {expected}, got {actual} {message}".TrimEnd());
  }

  public static void Near(float expected, float actual, float tolerance, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!(MathF.Abs(expected - actual) <= tolerance))
      throw new AssertFailed($"{expr}: expected {expected} +/- {tolerance}, got {actual} {message}".TrimEnd());
  }

  public static void InRange(float min, float max, float actual, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!(actual >= min && actual <= max))
      throw new AssertFailed($"{expr}: expected in [{min}, {max}], got {actual} {message}".TrimEnd());
  }
}

/// <summary>Collects named tests and runs them, catching every exception.</summary>
public sealed class TestRunner
{
  private readonly List<(string Name, Action Body)> tests = new();

  public void Add(string name, Action body) => tests.Add((name, body));

  public int Run(string? filter)
  {
    int passed = 0, failed = 0;
    foreach (var (name, body) in tests)
    {
      if (filter != null && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
      try
      {
        body();
        passed++;
        Console.WriteLine($"  pass  {name}");
      }
      catch (Exception e)
      {
        failed++;
        Console.WriteLine($"  FAIL  {name}: {(e is AssertFailed ? e.Message : e.ToString())}");
      }
    }
    Console.WriteLine();
    Console.WriteLine($"{passed} passed, {failed} failed");
    return failed == 0 ? 0 : 1;
  }
}
