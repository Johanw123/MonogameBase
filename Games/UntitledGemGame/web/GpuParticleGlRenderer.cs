using System;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using Microsoft.Xna.Framework;

namespace UntitledGemGame;

// Browser counterpart of ../GpuParticleGlRenderer.cs, drawing with the same two GLSL files.
// MonoGame's WebGL2 platform reports no vertex-stage textures in this preview, so the draw
// is made on the game's WebGL2 context by wwwroot/gpu-particles.js. As on desktop, the
// simulation and the texture binding stay ordinary MonoGame effects.
internal sealed partial class GpuParticleGlRenderer : IDisposable
{
  // The shader files are desktop GLSL 1.50. Their bodies are also valid GLSL ES 3.00.
  private const string DesktopHeader = "#version 150";
  private const string BrowserHeader =
    "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;";

  /// <summary>The simulation needs float render targets, which not every WebGL2 device has.</summary>
  public static bool Supported { get; } = HostSupported();

  private readonly double[] matrix = new double[16];
  private int[] slots = new int[32];
  private int handle;

  public GpuParticleGlRenderer()
  {
    // Particles are decoration: a browser that rejects the shaders plays on without them.
    try { handle = Create(Source("vert"), Source("frag")); }
    catch (JSException error) { Console.Error.WriteLine("GPU particles are off: " + error.Message); }
  }

  private static string Source(string stage)
  {
    using var stream = typeof(GpuParticleGlRenderer).Assembly.GetManifestResourceStream(
      $"UntitledGemGame.Content.Shaders.GpuParticles.{stage}.glsl")
      ?? throw new InvalidOperationException("Missing embedded GPU particle shader: " + stage);
    using var reader = new StreamReader(stream);
    string source = reader.ReadToEnd();
    if (!source.StartsWith(DesktopHeader, StringComparison.Ordinal))
      throw new InvalidOperationException($"GPU particle {stage} shader must start with {DesktopHeader}.");
    return BrowserHeader + source[DesktopHeader.Length..];
  }

  public void Draw(Matrix viewProjection, int textureSize, bool offscreen, ReadOnlySpan<GpuParticleDrawRange> ranges)
  {
    if (handle == 0 || ranges.IsEmpty) return;
    // Same element order as the desktop renderer hands to OpenGL.
    for (int i = 0; i < 16; i++) matrix[i] = viewProjection[i];
    if (slots.Length < ranges.Length * 2) slots = new int[ranges.Length * 2];
    for (int i = 0; i < ranges.Length; i++)
    {
      slots[i * 2] = ranges[i].Start;
      slots[i * 2 + 1] = ranges[i].Count;
    }
    Draw(handle, matrix, textureSize, offscreen ? -1 : 1, slots.AsSpan(0, ranges.Length * 2));
  }

  public void Dispose()
  {
    if (handle == 0) return;
    Release(handle);
    handle = 0;
  }

  [JSImport("globalThis.btb.particles.supported")]
  private static partial bool HostSupported();

  [JSImport("globalThis.btb.particles.create")]
  private static partial int Create(string vertexSource, string fragmentSource);

  [JSImport("globalThis.btb.particles.draw")]
  private static partial void Draw(int handle, [JSMarshalAs<JSType.MemoryView>] Span<double> matrix,
    int stateSize, double targetY, [JSMarshalAs<JSType.MemoryView>] Span<int> slots);

  [JSImport("globalThis.btb.particles.release")]
  private static partial void Release(int handle);
}
