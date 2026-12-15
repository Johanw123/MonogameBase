using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static ComputeShaderTest.Art;

namespace ComputeShaderTest;

// Paint one seamless, repeating pixel-art tile during loading.
internal sealed class Meadow
{
    private const int Size = 1024;
    private readonly Color[] pixels = new Color[Size * Size];
    private readonly Random rng = new(714);
    private readonly float[] noise = new float[Size * Size];

    public Texture2D Create(GraphicsDevice device)
    {
        for (int i = 0; i < noise.Length; i++) noise[i] = rng.NextSingle();
        Color[] grass = [Ink(0x0c2431), Ink(0x0e2e39), Ink(0x10363d), Ink(0x113d41),
            Ink(0x154646), Ink(0x18504b), Ink(0x1e5950), Ink(0x256052)];
        Color[] stones = [Ink(0x192f3b), Ink(0x1d3844), Ink(0x23414b), Ink(0x2a4953), Ink(0x305059)];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            float detail = Noise(x, y, 4) + Noise(x, y, 2) * 0.6f - 0.8f;
            float level = Noise(x, y, 128) * 3 + Noise(x, y, 32) * 2.5f + Noise(x, y, 8) * 1.5f;
            Color color = grass[Math.Clamp((int)(level + detail * 1.9f), 0, grass.Length - 1)];
            int dx = x - Size / 2, dy = y - Size / 2;
            float radius = MathF.Sqrt(dx * dx + dy * dy);
            // Broken flagstones, with a circular inlay around the starting clearing.
            float rim = MathF.Abs(radius - 122);
            float path = MathF.Abs(MathF.Sin((x + 0.43f * y + Noise(x, y, 128) * 85) * MathF.Tau / 512));
            if (rim < 8 + detail * 3 || (path < 0.17f + detail * 0.14f && level < 4.1f))
            {
                int row = y / 12;
                int col = (x + (row & 1) * 8) / 16;
                float tile = noise[col + row * Size];
                int localX = (x + (row & 1) * 8) % 16;
                if (tile > 0.14f && localX > 0 && y % 12 > 0)
                    color = stones[Math.Clamp((int)(tile * 3 + detail + (y % 12 == 1 ? 2 : 0)), 0, 4)];
            }
            if ((rim is > 6 and < 7.5f || rim < 0.7f) && detail > -0.41f)
                color = Ink(0x386366);
            pixels[y * Size + x] = color;
        }

        for (int i = 0; i < 14500; i++)
        {
            int x = rng.Next(Size), y = rng.Next(Size);
            bool light = rng.Next(4) == 0;
            int leaf = light ? 0x327762 : 0x1c554b;
            int len = rng.Next(2, 6);
            Box(x - 1, y + 1, len, 1, 0x0b2b35);
            Box(x, y, len, 1, leaf);
            if (rng.Next(3) != 0) continue;
            Box(x + 1, y - 2, 1, 3, leaf);
            Box(x, y - 3, 1, 2, leaf);
            Box(x + 3, y - 1, 1, 1, leaf);
            Box(x + 4, y - 2, 1, 1, leaf);
        }

        for (int i = 0; i < 350; ++i)
        {
            int x = rng.Next(Size), y = rng.Next(Size);
            for (int k = 0; k < rng.Next(2, 6); ++k)
            {
                int xx = x + rng.Next(-9, 10), yy = y + rng.Next(-5, 6);
                int w = rng.Next(3, 9);
                Box(xx, yy, w, 3, 0x0e2932);
                Box(xx + 1, yy - 1, w - 2, 3, 0x24414b);
                Box(xx + 1, yy - 1, w - 3, 1, 0x3e6065);
            }
        }
        for (int i = 0; i < 116; ++i)
        {
            int x = rng.Next(Size), y = rng.Next(Size);
            int flower = i % 2 == 0 ? 0x7d80bf : 0xe59a57;
            for (int j = 0; j < 5; j++)
            {
                int xx = x + rng.Next(-14, 15), yy = y + rng.Next(-7, 8);
                Box(xx, yy + 1, 1, 3, 0x33816c);
                Box(xx - 1, yy, 3, 2, flower);
                Box(xx, yy - 1, 1, 2, 0xffe399);
            }
        }
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.Tau / 8;
            int x = 512 + (int)(122 * MathF.Cos(a)), y = 512 + (int)(122 * MathF.Sin(a));
            for (int h = -9; h <= 9; h++)
            {
                int w = 9 - Math.Abs(h);
                Box(x - w, y + h, w * 2 + 1, 1, 0x122e3c);
                if (w > 1) Box(x - w + 2, y + h, w * 2 - 3, 1, 0x35565c);
                if (w > 3) Box(x - w + 4, y + h, w * 2 - 7, 1, 0x132d3a);
                if (w > 6) Box(x - w + 7, y + h, w * 2 - 13, 1, 0x50c5a1);
            }
        }

        var texture = new Texture2D(device, Size, Size);
        texture.SetData(pixels);
        return texture;
    }

    private float Noise(int x, int y, int step)
    {
        int mask = Size / step - 1;
        int x0 = x / step, y0 = y / step;
        int x1 = (x0 + 1) & mask, y1 = (y0 + 1) & mask;
        float u = (float)(x % step) / step, v = (float)(y % step) / step;
        return float.Lerp(float.Lerp(noise[x0 + y0 * Size], noise[x1 + y0 * Size], u),
                          float.Lerp(noise[x0 + y1 * Size], noise[x1 + y1 * Size], u), v);
    }

    private void Box(int x, int y, int w, int h, int color)
    {
        for (int j = 0; j < h; ++j)
        for (int i = 0; i < w; ++i)
            pixels[((y + j) & (Size - 1)) * Size + ((x + i) & (Size - 1))] = Ink(color);
    }
}
