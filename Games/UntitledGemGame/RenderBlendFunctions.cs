using Microsoft.Xna.Framework.Graphics;

internal static class RenderBlendFunctions
{
  public static BlendState CreateGlowState() => new()
  {
    ColorBlendFunction = BlendFunction.Add,
    AlphaBlendFunction = BlendFunction.Max,
    ColorSourceBlend = Blend.One,
    ColorDestinationBlend = Blend.One,
    AlphaSourceBlend = Blend.One,
    AlphaDestinationBlend = Blend.One
  };
}
