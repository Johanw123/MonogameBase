using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace LabGame.NetTests;

/// <summary>
/// Usage: LabGame.NetTests [--quick] [name-filter...]
/// --quick skips the 10 s throughput run. Exit code 0 when every test passed.
/// </summary>
internal static class Program
{
  private static async Task<int> Main(string[] args)
  {
    bool quick = args.Contains("--quick");
    string[] filters = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToArray();

    var tests = new List<(string Name, Func<Task> Body)>();
    tests.AddRange(LoopbackTests.All());
    tests.AddRange(RelayTests.All());
    if (!quick) tests.Add(("throughput: host 3 KB x 20 Hz to 3 clients, clients 30 Hz, 10 s", Throughput.Run));

    int passed = 0, failed = 0;
    var total = Stopwatch.StartNew();
    foreach (var (name, body) in tests)
    {
      if (filters.Length > 0 && !filters.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase))) continue;
      var clock = Stopwatch.StartNew();
      try
      {
        await body().WaitAsync(TimeSpan.FromSeconds(60));
        passed++;
        Console.WriteLine($"PASS  {name}  ({clock.ElapsedMilliseconds} ms)");
      }
      catch (Exception e)
      {
        failed++;
        string message = e is CheckFailed or TimeoutException ? e.Message : e.ToString();
        Console.WriteLine($"FAIL  {name}  ({clock.ElapsedMilliseconds} ms)\n      {message}");
      }
    }
    Console.WriteLine($"\n{passed} passed, {failed} failed in {total.Elapsed.TotalSeconds:0.0} s");
    return failed == 0 ? 0 : 1;
  }
}
