using System.Runtime.Versioning;
using System.Threading.Tasks;
using MonoGame.Runtime.Browser.WebGL2;

// This assembly only ever runs in a browser; shared code may call browser-only APIs under WEB.
[assembly: SupportedOSPlatform("browser")]

namespace LabGame.Web;

[SupportedOSPlatform("browser")]
internal static class Program
{
  private static async Task Main()
  {
    // Settings saved in an earlier visit live in localStorage; put them back in the file system first.
    WebBootstrap.RestoreUserFiles();
    // ?relay=, ?join= and ?host in the address work like the desktop launch options.
    LaunchOptions options;
    try
    {
      options = LaunchOptions.Parse(WebBootstrap.LaunchArguments());
    }
    catch (System.ArgumentException e)
    {
      System.Console.WriteLine("Ignoring the page address options: " + e.Message);
      options = LaunchOptions.Default;
    }
    await BrowserGame.RunAsync(new GameMain(options));
  }
}
