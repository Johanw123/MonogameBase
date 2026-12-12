using System;
using System.IO;
using JapeFramework;
using Microsoft.Xna.Framework.Graphics;
// The simulation also has an Effect type (global using LabGame.Sim).
using Effect = Microsoft.Xna.Framework.Graphics.Effect;
#if !WEB
using System.Linq;
using ShadowDusk.Compiler;
using ShadowDusk.Core;
#endif

namespace LabGame.Client;

/// <summary>
/// Loads an effect from Content/. Desktop compiles the .fx source with ShadowDusk when the
/// game starts; a browser cannot, so the web build ships .mgfx files that web/ShaderBuilder
/// compiled from the same sources (with the WebGL precision fix). Failures throw.
/// </summary>
public static class ShaderLoader
{
  /// <param name="name">Path under Content/ without extension, e.g. "Shaders/Shapes/apos-shapes".</param>
  public static Effect Load(GraphicsDevice device, string name)
  {
#if WEB
    using var stream = TitleFiles.OpenStream($"Content/{name}.mgfx");
    using var memory = new MemoryStream();
    stream.CopyTo(memory);
    return new Effect(device, memory.ToArray());
#else
    string source;
    using (var reader = new StreamReader(TitleFiles.OpenStream($"Content/{name}.fx")))
      source = reader.ReadToEnd();
    var result = new EffectCompiler().Compile(source, new CompilerOptions { Target = PlatformTarget.OpenGL });
    if (result.IsFailure)
    {
      var errors = result.Error.Where(e => e.Severity == ShaderErrorSeverity.Error).Select(e => e.ToString());
      throw new InvalidOperationException($"Shader {name}.fx did not compile:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}");
    }
    return new Effect(device, result.Value.Data);
#endif
  }
}
