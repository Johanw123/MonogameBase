using System;
using System.Collections.Generic;
using LabGame.Sim;

namespace LabGame.OnlineTests;

/// <summary>
/// Usage (from Games/LabGame, every dotnet command through the workspace guard):
///   dotnet run --project OnlineTests -c Release -- [filter...]     tests whose name contains any filter
///   dotnet run --project OnlineTests -c Release -- --list          list the tests
/// Groups: "codec", "session", "edge", "fullrun 0ms" / "fullrun 60ms" / "fullrun 150ms",
/// "prediction", "bandwidth", "horde " (horde encounters at 0/60/150 ms and held hordes of
/// 1,000/3,000/5,000, about 25 s), "probe " (design sweeps of the fodder channel, slow),
/// "motion " (how the crowd and the local hero move on clients' screens, by cause, at 60 fps
/// and at slow uneven frame rates), "relay end-to-end", "relay hordes". Without a filter everything except the full runs, the
/// hordes, motion, the probes and the relay tests runs (simulated time on a manual clock: a few seconds).
/// The relay tests talk to a running relay (private SDK for the server):
///   dotnet build Server/LabGame.Relay.csproj -c Release
///   dotnet Server/bin/Release/net10.0/LabGame.Relay.dll --port 5199 &amp;
///   LABGAME_RELAY_URL=ws://127.0.0.1:5199 dotnet run --project OnlineTests -c Release -- "relay end-to-end"
///   LABGAME_RELAY_URL=... LABGAME_RELAY_HORDE=test.horde1500 (or held:3000; default test.horde5000) ... -- "relay hordes"
///   kill the relay by its PID afterwards.
/// </summary>
public static class Program
{
  public static int Main(string[] args)
  {
    Content.EnsureLoaded();
    var runner = new TestRunner();
    CodecTests.Register(runner);
    SessionTests.Register(runner);
    EdgeTests.Register(runner);
    PredictionTests.Register(runner);
    BandwidthTests.Register(runner);
    FullRunTests.Register(runner);
    RelayProcessTest.Register(runner);
    HordeTests.Register(runner);
    HordeProbe.Register(runner);
    MotionTests.Register(runner);

    var filters = new List<string>();
    foreach (var a in args)
    {
      if (a == "--list")
      {
        foreach (var n in runner.Names) Console.WriteLine(n);
        return 0;
      }
      if (a.StartsWith("--", StringComparison.Ordinal)) continue;
      filters.Add(a);
    }
    if (filters.Count == 0) filters.AddRange(new[] { "codec", "session", "edge", "prediction", "bandwidth" });
    return runner.Run(filters);
  }
}
