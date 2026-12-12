using System;
using LabGame.Sim;

namespace LabGame.Tests;

public static class Program
{
  public static int Main(string[] args)
  {
    string mode = args.Length > 0 ? args[0] : "test";
    var rest = args.Length > 1 ? args[1..] : Array.Empty<string>();
    try
    {
      Content.EnsureLoaded();
      return mode switch
      {
        "test" => RunTests(rest),
        "autoplay" => Autoplay.Run(rest),
        "bench" => Bench.Run(rest),
        "heroes" => HeroBalance.Run(rest),
        "hordes" => HordeTuning.Run(rest),
        _ => Usage(),
      };
    }
    catch (Exception e)
    {
      Console.WriteLine(e);
      return 2;
    }
  }

  private static int RunTests(string[] args)
  {
    var runner = new TestRunner();
    CombatTests.Register(runner);
    BuildTests.Register(runner);
    FlowTests.Register(runner);
    SerializationTests.Register(runner);
    HeroTests.Register(runner);
    BotTests.Register(runner);
    EncounterTests.Register(runner);
    HordeTests.Register(runner);
    return runner.Run(args.Length > 0 ? args[0] : null);
  }

  private static int Usage()
  {
    Console.WriteLine("usage: dotnet run -c Release -- [test [filter] | autoplay [options] | bench [options]]");
    Console.WriteLine("  autoplay --players 1,4 --seeds 1-5 --hero mixed|vanguard|marksman|mage|support --acts 3 --verbose");
    Console.WriteLine("  bench --enemies 300 --projectiles 300 --ticks 600 --kinds trash|mixed");
    Console.WriteLine("  bench --horde 1000,3000,5000 [--ticks 900] [--no-bots]   (horde scenes: fodder held at each count)");
    Console.WriteLine("  heroes --seeds 1-10 --players 1 --heroes vanguard,marksman,mage,support --acts 3 [--deaths: what downed each hero]");
    return 1;
  }
}
