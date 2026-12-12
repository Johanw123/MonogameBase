using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Effect = Microsoft.Xna.Framework.Graphics.Effect;

namespace LabGame.Client;

/// <summary>A texture rectangle in normalized coordinates.</summary>
public readonly record struct UvRect(float U0, float V0, float U1, float V1)
{
  internal static UvRect Light(SpellLight light) => new(2 * (int)light, 0, 2 * (int)light + 1, 1);
}

// Band numbers in Shaders/Sprites/quads.fx. Band zero is reserved for ordinary sprites.
internal enum SpellLight
{
  Comet = 1, Flame, Arc, Seal, Embers, Shards, Vortex,
  Tracer, Wisp, Glint, Slash, Fracture, Briars, Ward, Ribbon, Storm, Mark, Glow, Shock
}

/// <summary>
/// The lean batch behind crowds: textured, tinted quads from one texture (the sprite atlas),
/// 24-byte vertices written straight into an array and drawn with one call per 16k quads
/// (Content/Shaders/Sprites/quads.fx). Colours are premultiplied. Begin/End like a sprite
/// batch; no sorting (the caller orders), no allocations once warmed up.
/// </summary>
public sealed class QuadBatch
{
  private const int MaxQuadsPerDraw = 16383;
  private const int MinimumBufferVertices = 1024;

  private readonly GraphicsDevice device;
  private readonly Effect effect;
  private readonly EffectParameter viewProjection;
  private readonly IndexBuffer indexBuffer;
  private readonly System.Collections.Generic.Dictionary<int, DynamicVertexBuffer> buffers = new();
  private VertexPositionColorTexture[] vertices = new VertexPositionColorTexture[4096 * 4];
  private int quadCount;
  private Texture2D? texture;
  private BlendState blend = BlendState.AlphaBlend;
  private Matrix transform = Matrix.Identity;
  private bool begun;

  /// <summary>Quads drawn since the last <see cref="ResetStats"/> (for the stress report).</summary>
  public int QuadsDrawn { get; private set; }
  public int DrawCalls { get; private set; }

  public QuadBatch(GraphicsDevice device, Effect effect)
  {
    this.device = device;
    this.effect = effect;
    viewProjection = effect.Parameters["view_projection"];
    var indices = new short[MaxQuadsPerDraw * 6];
    for (int q = 0, v = 0; q < indices.Length; q += 6, v += 4)
    {
      indices[q + 0] = (short)(v + 0);
      indices[q + 1] = (short)(v + 1);
      indices[q + 2] = (short)(v + 3);
      indices[q + 3] = (short)(v + 1);
      indices[q + 4] = (short)(v + 2);
      indices[q + 5] = (short)(v + 3);
    }
    indexBuffer = new IndexBuffer(device, IndexElementSize.SixteenBits, indices.Length, BufferUsage.WriteOnly);
    indexBuffer.SetData(indices);
  }

  public bool Begun => begun;

  public void SetTime(float seconds) => effect.Parameters["seconds"].SetValue(seconds);

  public void ResetStats()
  {
    QuadsDrawn = 0;
    DrawCalls = 0;
  }

  /// <param name="transform">Maps the coordinates given to frame pixels (identity: they are pixels).</param>
  public void Begin(Texture2D texture, Matrix? transform = null, BlendState? blend = null)
  {
    if (begun) throw new InvalidOperationException("QuadBatch.Begin twice.");
    this.texture = texture;
    this.transform = transform ?? Matrix.Identity;
    this.blend = blend ?? BlendState.AlphaBlend;
    quadCount = 0;
    begun = true;
  }

  public void End()
  {
    if (!begun) return;
    Flush();
    begun = false;
  }

  /// <summary>An upright quad from (x0, y0) to (x1, y1).</summary>
  public void Add(float x0, float y0, float x1, float y1, in UvRect uv, Color color)
  {
    if (quadCount == MaxQuadsPerDraw) Flush();
    int v = quadCount * 4;
    if (v + 4 > vertices.Length) Array.Resize(ref vertices, vertices.Length * 2);
    ref var a = ref vertices[v];
    a.Position.X = x0; a.Position.Y = y0; a.Position.Z = 0f; a.Color = color; a.TextureCoordinate.X = uv.U0; a.TextureCoordinate.Y = uv.V0;
    ref var b = ref vertices[v + 1];
    b.Position.X = x1; b.Position.Y = y0; b.Position.Z = 0f; b.Color = color; b.TextureCoordinate.X = uv.U1; b.TextureCoordinate.Y = uv.V0;
    ref var c = ref vertices[v + 2];
    c.Position.X = x1; c.Position.Y = y1; c.Position.Z = 0f; c.Color = color; c.TextureCoordinate.X = uv.U1; c.TextureCoordinate.Y = uv.V1;
    ref var d = ref vertices[v + 3];
    d.Position.X = x0; d.Position.Y = y1; d.Position.Z = 0f; d.Color = color; d.TextureCoordinate.X = uv.U0; d.TextureCoordinate.Y = uv.V1;
    quadCount++;
  }

  /// <summary>
  /// A quad turned by the angle whose cosine and sine are given, around <paramref name="pivot"/>.
  /// <paramref name="left"/>..<paramref name="right"/> and <paramref name="top"/>..<paramref name="bottom"/>
  /// are the quad's extent relative to the pivot before turning.
  /// </summary>
  public void AddRotated(Vector2 pivot, float left, float top, float right, float bottom, float cos, float sin, in UvRect uv, Color color, float parameter = 0f)
  {
    if (quadCount == MaxQuadsPerDraw) Flush();
    int v = quadCount * 4;
    if (v + 4 > vertices.Length) Array.Resize(ref vertices, vertices.Length * 2);
    Corner(ref vertices[v], pivot, left, top, cos, sin, uv.U0, uv.V0, color);
    Corner(ref vertices[v + 1], pivot, right, top, cos, sin, uv.U1, uv.V0, color);
    Corner(ref vertices[v + 2], pivot, right, bottom, cos, sin, uv.U1, uv.V1, color);
    Corner(ref vertices[v + 3], pivot, left, bottom, cos, sin, uv.U0, uv.V1, color);
    // The batch is painter-ordered. Reuse Z for a per-quad shader parameter.
    vertices[v].Position.Z = vertices[v + 1].Position.Z = vertices[v + 2].Position.Z = vertices[v + 3].Position.Z = parameter;
    quadCount++;
  }

  internal void Light(Vector2 center, float radius, SpellLight kind, Color tint)
  {
    Add(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius, UvRect.Light(kind), tint);
  }

  private static void Corner(ref VertexPositionColorTexture vertex, Vector2 pivot, float x, float y, float cos, float sin, float u, float w, Color color)
  {
    vertex.Position.X = pivot.X + x * cos - y * sin;
    vertex.Position.Y = pivot.Y + x * sin + y * cos;
    vertex.Color = color;
    vertex.TextureCoordinate.X = u;
    vertex.TextureCoordinate.Y = w;
  }

  private void Flush()
  {
    if (quadCount == 0 || texture == null) return;
    FrameProfile.Begin(FrameDetail.QuadSubmit);
    int vertexCount = quadCount * 4;
    var viewport = device.Viewport;
    var projection = Matrix.CreateOrthographicOffCenter(0, viewport.Width, viewport.Height, 0, 0, 1);
    viewProjection.SetValue(transform * projection);
    var buffer = BufferFor(vertexCount);
    buffer.SetData(vertices, 0, vertexCount, SetDataOptions.Discard);
    device.SetVertexBuffer(buffer);
    device.Indices = indexBuffer;
    device.BlendState = blend;
    device.SamplerStates[0] = SamplerState.LinearClamp;
    device.DepthStencilState = DepthStencilState.None;
    device.RasterizerState = RasterizerState.CullNone;
    effect.CurrentTechnique.Passes[0].Apply();
    device.Textures[0] = texture;
    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, quadCount * 2);
    QuadsDrawn += quadCount;
    DrawCalls++;
    quadCount = 0;
    FrameProfile.End(FrameDetail.QuadSubmit);
  }

  private DynamicVertexBuffer BufferFor(int vertexCount)
  {
    int capacity = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(vertexCount, MinimumBufferVertices));
    if (!buffers.TryGetValue(capacity, out var buffer))
    {
      buffer = new DynamicVertexBuffer(device, typeof(VertexPositionColorTexture), capacity, BufferUsage.WriteOnly);
      buffers[capacity] = buffer;
    }
    return buffer;
  }
}
