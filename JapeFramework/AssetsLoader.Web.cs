#if WEB
using System;
using System.IO;
using AsepriteDotNet.Aseprite;
using BracketHouse.FontExtension;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Media;

namespace AsyncContent;

// Browser loader. The web content build compiles textures and sounds to XNB and
// shaders to .mgfx; the host page stages every file under Content/ into the
// virtual file system before the game starts, so all reads here are local.
public sealed class AssetsLoader(GraphicsDevice graphics, ContentManager content)
{
  // "Content/Textures/a.png", "/Textures/a.png" and "JFContent/Shaders/a.fx" all name
  // an asset below the content root.
  private static string AssetName(string path)
  {
    path = path.Replace('\\', '/').TrimStart('/');
    int root = path.IndexOf("Content/", StringComparison.Ordinal);
    if (root >= 0) path = path[(root + "Content/".Length)..];
    string extension = Path.GetExtension(path);
    return extension is ".png" or ".fx" or ".mgfx" or ".xnb" or ".wav" or ".ogg"
      ? path[..^extension.Length] : path;
  }

  private static byte[] ReadAll(string path)
  {
    using Stream stream = JapeFramework.TitleFiles.OpenStream(path);
    using var memory = new MemoryStream();
    stream.CopyTo(memory);
    return memory.ToArray();
  }

  public Texture2D LoadTexture(string asset, bool forceReload) => content.Load<Texture2D>(AssetName(asset));

  public Effect LoadEffect(string asset, bool forceReload) =>
    new Effect(graphics, ReadAll("Content/" + AssetName(asset) + ".mgfx"));

  public SoundEffect LoadSound(string asset, bool forceReload) => content.Load<SoundEffect>(AssetName(asset));

  public Song LoadSong(string asset, bool forceReload) => content.Load<Song>(AssetName(asset));

  public AsepriteFile LoadAsepriteFile(string asset, bool forceReload) =>
    throw new NotSupportedException("Use the game's prebuilt atlases in the browser.");

  public string LoadTextString(string asset, bool forceReload)
  {
    using Stream stream = JapeFramework.TitleFiles.OpenStream("Content/" + AssetName(asset));
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
  }

  public FieldFont LoadFieldFont(string asset, bool forceReload)
  {
    string path = "Content/" + AssetName(asset);
    string name = Path.GetFileNameWithoutExtension(path);
    string directory = Path.Combine(Path.GetDirectoryName(path)!, "GeneratedFonts");
    return FieldFont.FromJsonAndBitmapBytes(Path.Combine(directory, name + "-layout.json"),
      ReadAll(Path.Combine(directory, name + "-atlas.png")));
  }
}
#endif
