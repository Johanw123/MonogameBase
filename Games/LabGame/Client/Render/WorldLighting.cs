using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Effect = Microsoft.Xna.Framework.Graphics.Effect;

namespace LabGame.Client;

/// <summary>World-only bloom and colour grading. The UI always draws directly onto the final target.</summary>
internal sealed class WorldLighting : IDisposable
{
  private readonly GraphicsDevice device;
  private readonly Effect effect;
  private readonly SpriteBatch batch;
  private RenderTarget2D? world, highlights, scratch;

  public WorldLighting(GraphicsDevice device)
  {
    this.device = device;
    effect = ShaderLoader.Load(device, "Shaders/World/radiance");
    batch = new SpriteBatch(device);
  }

  public void Begin(Point size)
  {
    if (world == null || world.IsDisposed || world.Width != size.X || world.Height != size.Y)
    {
      ReleaseTargets();
      world = new RenderTarget2D(device, size.X, size.Y);
      int w = (size.X + 3) / 4, h = (size.Y + 3) / 4;
      highlights = new RenderTarget2D(device, w, h);
      scratch = new RenderTarget2D(device, w, h);
      effect.Parameters["pixel"].SetValue(new Vector2(1f / size.X, 1f / size.Y));
    }
    device.SetRenderTarget(world);
  }

  public void Composite(RenderTarget2D? destination)
  {
    var glow = highlights!;
    Pass(world!, glow, "Extract");
    effect.Parameters["stepUV"].SetValue(new Vector2(1.45f / glow.Width, 0));
    Pass(glow, scratch, "Blur");
    effect.Parameters["stepUV"].SetValue(new Vector2(0, 1.45f / glow.Height));
    Pass(scratch!, glow, "Blur");
    device.SetRenderTarget(destination);
    device.Textures[1] = glow;
    device.SamplerStates[1] = SamplerState.LinearClamp;
    Draw(world!, "Composite");
    device.Textures[1] = null;
  }

  private void Pass(Texture2D input, RenderTarget2D? target, string technique)
  {
    device.SetRenderTarget(target);
    Draw(input, technique);
  }

  private void Draw(Texture2D input, string technique)
  {
    effect.CurrentTechnique = effect.Techniques[technique];
    batch.Begin(blendState: BlendState.Opaque, samplerState: SamplerState.LinearClamp,
      rasterizerState: RasterizerState.CullNone, effect: effect);
    batch.Draw(input, device.Viewport.Bounds, Color.White);
    batch.End();
  }

  private void ReleaseTargets()
  {
    world?.Dispose();
    highlights?.Dispose();
    scratch?.Dispose();
  }

  public void Dispose()
  {
    ReleaseTargets();
    batch.Dispose();
    effect.Dispose();
  }
}
