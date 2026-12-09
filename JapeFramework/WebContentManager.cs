#if WEB
using System;
using System.IO;
using Microsoft.Xna.Framework.Content;

namespace JapeFramework;

/// <summary>
/// Browser content manager. It hands MonoGame an in-memory copy of each content file,
/// because the browser's asset stream cannot be read in pieces (see <see cref="TitleFiles.Buffer"/>).
/// Without it, compressed content fails to load with "Could not load ... asset!".
/// </summary>
public sealed class WebContentManager(IServiceProvider services) : ContentManager(services)
{
  protected override Stream OpenStream(string assetName)
  {
    using var source = base.OpenStream(assetName);
    return TitleFiles.Buffer(source);
  }
}
#endif
