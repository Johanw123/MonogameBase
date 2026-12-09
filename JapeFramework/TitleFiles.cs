using System.IO;
using Microsoft.Xna.Framework;

namespace JapeFramework;

/// <summary>Opens files that ship with the game, by path relative to the game folder.</summary>
public static class TitleFiles
{
  public static Stream OpenStream(string path)
  {
#if WEB
    using var source = TitleContainer.OpenStream(path);
    return Buffer(source);
#else
    return TitleContainer.OpenStream(path);
#endif
  }

#if WEB
  /// <summary>
  /// Copies a MonoGame asset stream into memory. In MonoGame 3.8.7-preview.1 the browser's
  /// asset stream ignores the offset passed to Read(buffer, offset, count), so every reader
  /// that fills a buffer in pieces gets corrupt data: NVorbis, XML readers and MonoGame's own
  /// LZ4 content decoder. One read from offset zero is the only call that is safe.
  /// </summary>
  public static MemoryStream Buffer(Stream source)
  {
    var bytes = new byte[checked((int)source.Length)];
    int read = bytes.Length == 0 ? 0 : source.Read(bytes, 0, bytes.Length);
    if (read != bytes.Length) throw new IOException($"Read {read} of {bytes.Length} bytes from a game file.");
    return new MemoryStream(bytes, writable: false);
  }
#endif
}
