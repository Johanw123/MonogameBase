using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace LabGame.OnlineTests;

public sealed class AssertFailed(string message) : Exception(message);

/// <summary>Minimal assertions; a failure throws and fails the current test.</summary>
public static class Check
{
  public static void True(bool condition, string message = "", [CallerArgumentExpression(nameof(condition))] string expr = "")
  {
    if (!condition) throw new AssertFailed($"expected true: {expr} {message}".TrimEnd());
  }

  public static void Equal<T>(T expected, T actual, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
      throw new AssertFailed($"{expr}: expected {expected}, got {actual} {message}".TrimEnd());
  }

  public static void AtMost(double max, double actual, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!(actual <= max)) throw new AssertFailed($"{expr}: expected at most {max}, got {actual} {message}".TrimEnd());
  }

  public static void AtLeast(double min, double actual, string message = "", [CallerArgumentExpression(nameof(actual))] string expr = "")
  {
    if (!(actual >= min)) throw new AssertFailed($"{expr}: expected at least {min}, got {actual} {message}".TrimEnd());
  }
}

/// <summary>Collects named tests and runs those matching a filter, catching every exception.</summary>
public sealed class TestRunner
{
  private readonly List<(string Name, Action Body)> tests = new();

  public void Add(string name, Action body) => tests.Add((name, body));

  public IEnumerable<string> Names
  {
    get
    {
      foreach (var t in tests) yield return t.Name;
    }
  }

  public int Run(IReadOnlyList<string> filters)
  {
    int passed = 0, failed = 0;
    var total = Stopwatch.StartNew();
    foreach (var (name, body) in tests)
    {
      if (filters.Count > 0)
      {
        bool match = false;
        foreach (var f in filters) match |= name.Contains(f, StringComparison.OrdinalIgnoreCase);
        if (!match) continue;
      }
      var clock = Stopwatch.StartNew();
      Console.WriteLine($"----  {name}");
      try
      {
        body();
        passed++;
        Console.WriteLine($"PASS  {name}  ({clock.Elapsed.TotalSeconds:0.0} s)");
      }
      catch (Exception e)
      {
        failed++;
        Console.WriteLine($"FAIL  {name}  ({clock.Elapsed.TotalSeconds:0.0} s): {(e is AssertFailed ? e.Message : e.ToString())}");
      }
    }
    Console.WriteLine();
    Console.WriteLine($"{passed} passed, {failed} failed in {total.Elapsed.TotalSeconds:0.0} s");
    return failed == 0 && passed > 0 ? 0 : 1;
  }
}
