// Desktop entry point. The browser build starts from web/Program.cs.
#if !WEB
using System;

namespace LabGame;

internal static class Program
{
  private static int Main(string[] args)
  {
    LaunchOptions options;
    try
    {
      options = LaunchOptions.Parse(args);
    }
    catch (ArgumentException e)
    {
      Console.Error.WriteLine(e.Message);
      Console.Error.WriteLine();
      Console.Error.WriteLine(LaunchOptions.Usage);
      return 2;
    }
    if (options.ShowHelp)
    {
      Console.WriteLine(LaunchOptions.Usage);
      return 0;
    }

    using var game = new GameMain(options);
    game.Run();
    return game.ExitCode;
  }
}
#endif
