using System.Runtime.Versioning;
using System.Threading.Tasks;
using MonoGame.Runtime.Browser.WebGL2;

namespace UntitledGemGame.Web;

[SupportedOSPlatform("browser")]
internal static class Program
{
  private static async Task Main()
  {
    // Saves live in localStorage; copy them into the virtual file system the game reads.
    WebBootstrap.RestoreSaves();
    await BrowserGame.RunAsync(new GameMain());
  }
}
