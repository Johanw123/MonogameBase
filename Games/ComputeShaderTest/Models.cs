using Microsoft.Xna.Framework;
using static System.MathF;

namespace ComputeShaderTest;

// Flat-shaded triangle meshes. The part number selects a joint or material
// in world.vert. Scenery anchors let whole objects wrap around the camera.
internal sealed class Models
{
    internal readonly record struct Vertex(Vector3 Position, Vector4 Paint, Vector2 Anchor);
    public readonly List<Vertex> Vertices = [];
    private Vector2 anchor;
    private readonly Random rng = new(8147);
    private float Random(float a, float b) => float.Lerp(a, b, rng.NextSingle());

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, int color, int part = 0)
    {
        var ink = new Vector4(Art.Ink(color).ToVector3(), part);
        Vertices.Add(new(a, ink, anchor));
        Vertices.Add(new(b, ink, anchor));
        Vertices.Add(new(c, ink, anchor));
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int color, int part = 0)
    {
        Triangle(a, b, c, color, part);
        Triangle(c, d, a, color, part);
    }

    private void Band(Vector3 lower, float r0, Vector3 upper, float r1, int color,
                      int sides = 8, float depth = 1, int part = 0)
    {
        Vector3 Radius(int i) => new(Cos(i * Tau / sides), 0, depth * Sin(i * Tau / sides));
        for (int i = 0; i < sides; i++)
        {
            Vector3 a = Radius(i), b = Radius(i + 1);
            if (r0 > 0) Triangle(lower + r0 * a, lower + r0 * b, upper + r1 * b, color, part);
            if (r1 > 0) Triangle(upper + r1 * b, upper + r1 * a, lower + r0 * a, color, part);
        }
    }

    private void Gem(Vector3 center, Vector3 radii, int color, int sides = 6, int part = 0)
    {
        Vector3 h = Vector3.UnitY * radii.Y;
        Band(center - h, 0, center, radii.X, color, sides, radii.Z / radii.X, part);
        Band(center, radii.X, center + h, 0, color, sides, radii.Z / radii.X, part);
    }

    private void Box(Vector3 center, Vector3 size, int color, int part = 0)
    {
        Vector3 V(int x, int y, int z) => center + new Vector3(x, y, z) * size * 0.5f;
        for (int s = -1; s <= 1; s += 2)
        {
            Quad(V(s,-1,-1), V(s,1,-1), V(s,1,1), V(s,-1,1), color, part);
            Quad(V(-1,s,-1), V(1,s,-1), V(1,s,1), V(-1,s,1), color, part);
            Quad(V(-1,-1,s), V(1,-1,s), V(1,1,s), V(-1,1,s), color, part);
        }
    }

    public void Mage()
    {
        const int midnight = 0x182241, teal = 0x0d909e, sky = 0x35e0d1, gold = 0xffaf28, ice = 0xe7fbff;
        for (int s = -1; s <= 1; s += 2)
        {
            Box(new(s * 5,6,0), new(6,10,7), midnight, s);
            Box(new(s * 5,3,-2), new(7,6,10), 0x583346, s);
            Box(new(s * 5,6,-1), new(7,1.5f,9), gold, s);
            Band(new(s * 12,17,-3), 4, new(s * 7,26,0), 5, teal);
            Gem(new(s * 13,17,-4), new(4,4,4), 0x744055);
        }
        Band(new(0,9,0), 11, new(0,24,0), 7, midnight);
        Band(new(0,10,0), 12, new(0,12,0), 11, gold);
        Band(new(0,6,4), 14, new(0,26,1), 9, teal, 10, 0.70f, 2);
        Band(new(0,6,4), 14.3f, new(0,8,4), 13.8f, sky, 10, 0.70f, 2);
        // Embroidered sunburst on the cape.
        Gem(new(0,15,12), new(4,7,2), gold, 4, 2);
        Gem(new(0,15,13), new(8,1.5f,1), gold, 4, 2);
        Gem(new(0,15,14), new(2,3.8f,0.6f), 0xfff3a5, 4, 2);
        Band(new(0,23,0), 10, new(0,28,0), 13, sky);
        // An articulated ribbon trails from the collar.
        for (int i = 0; i < 9; i++)
        {
            Vector3 V(int j, int h) => new(-6 - j * 2.8f, 25 + h + 2 * Sin(j * 0.7f), 7 + j * 2.5f);
            Quad(V(i,0), V(i+1,0), V(i+1,-4), V(i,-4), i == 7 ? gold : sky, 3);
        }
        Band(new(0,26,0), 11, new(0,31,0), 14, 0x9ec5de, 12);
        Band(new(0,31,0), 14, new(0,40,1), 12, ice, 12);
        Band(new(0,40,1), 12, new(0,46,3), 7, ice, 12);
        Band(new(0,46,3), 7, new(0,47,11), 0, ice, 12);
        Band(new(0,26,0), 12, new(0,28,0), 13, gold, 12);
        Box(new(0,34,-11), new(17,11,5), midnight);
        for (int s = -1; s <= 1; s += 2)
        {
            Box(new(s * 4,34,-14), new(2,5,1), 0xfff8aa, 8);
            Gem(new(s * 12,33,1), new(3.5f,6,5), gold);
        }
        // Staff with a floating crystal between the two prongs.
        Band(new(13,2,-4), 1.3f, new(17,37,-4), 1.6f, 0x764035);
        Band(new(16.7f,34,-4), 2, new(17,38,-4), 3, gold);
        for (int s = -1; s <= 1; s += 2)
            Band(new(17,37,-4), 2, new(17+s*7,45,-4), 0, gold);
        Gem(new(17,45,-4), new(4,8,4), 0xffb21e, 5, 8);
        Gem(new(17,45,-4), new(5,4,5), 0xfff7a5, 5, 8);
    }

    public void Imp()
    {
        // Local +Z points toward the mage. Parts 4 and 5 take breed colors.
        Band(Vector3.Zero, 10, Vector3.Zero, 0, 0x112036, 8, 0.75f, 9);
        Band(new(0,2,0), 5, new(0,9,0), 10, 0x493267, 7, 0.85f, 5);
        Band(new(0,9,0), 10, new(0,17,0), 8, 0xa060e9, 7, 0.85f, 4);
        Band(new(0,17,0), 8, new(0,21,0), 0, 0xa060e9, 7, 0.85f, 4);
        for (int s = -1; s <= 1; s += 2)
        {
            Band(new(s*6,15,0), 3.8f, new(s*10,24,-1), 0, 0xf0b0fb, 4);
            Gem(new(s*4,2,2), new(3,3,4), 0x311c48, 4);
            Triangle(new(s*7,9,1), new(s*17,17,-2), new(s*14,7,-1), 0x53238b, 6);
            Triangle(new(s*8,10,1), new(s*14,8,-1), new(s*9,4,1), 0x311945, 6);
            Quad(new(s*1,11,9), new(s*7,14,7), new(s*7,8,8), new(s*2,7,9), 0x21162e);
            Triangle(new(s*2,10,9.5f), new(s*6,12,8), new(s*4,8,9), 0xffdf55, 8);
        }
    }

    public void Grove()
    {
        // Repeat this patch in world space. Keep the starting vista clear.
        for (int i = 0; i < 175; i++)
        {
            anchor = new(Random(-1800,1800), Random(-1800,1800));
            if (anchor.Length() < 470 || (Math.Abs(anchor.X) < 280 && anchor.Y < 0)) continue;
            Tree(Random(0.65f,1.35f), i % 4 == 0);
        }
        anchor = new(-330,-310); Tree(1.05f, true);
        anchor = new(400,-430); Tree(1.32f, false);
        anchor = new(545,-480); Tree(0.82f, true);
        for (int i = 0; i < 8; i++)
        {
            float a = i * 2.4f;
            float radius = i == 0 ? 730 : Random(680,1600);
            anchor = new(radius * Cos(a), radius * Sin(a));
            if (i == 0) anchor = new(-120, -805);
            if (i == 0 || anchor.Y > 0 || Math.Abs(anchor.X) > 810) Arch();
        }
        for (int i = 0; i < 320; i++)
        {
            anchor = new(Random(-1800,1800), Random(-1800,1800));
            float h = Random(10,36);
            Gem(new(0,1,0), new(h,h*0.68f,h*0.8f), 0x698793, 5);
            Gem(new(h*0.9f,0,2), new(h*0.6f,h*0.4f,h*0.4f), 0x97aaa6, 5);
        }
        anchor = Vector2.Zero;
    }

    private void Tree(float scale, bool amber)
    {
        int leaf = amber ? 0xf89532 : 0x177977;
        int tip = amber ? 0xffcc48 : 0x55af84;
        Band(new(0,-8,0), 15*scale, new(0,110*scale,0), 6*scale, 0x623d50, 6);
        if (amber)
        {
            for (int i = 0; i < 5; i++)
            {
                float a = i * Tau / 5;
                Vector3 crown = new Vector3(Cos(a)*35, 91+i*6, Sin(a)*35) * scale;
                Band(new(0,52*scale,0), 6*scale, crown, 2*scale, 0x694454, 5);
                Canopy(crown, 43*scale, leaf);
            }
            Canopy(new(0,143*scale,0), 57*scale, tip);
        }
        else
        {
            // Stacked, irregular boughs of a mountain fir.
            for (int i = 0; i < 4; ++i)
            {
                float h = (49+i*35)*scale, r = (66-i*11)*scale;
                var basePoint = new Vector3(0,h,0);
                Band(new(0,h-9*scale,0), 0, basePoint,r,0x184250,9);
                Band(basePoint,r,new(0,h+(99-10*i)*scale,0),0,
                    i == 3 ? tip : i == 0 ? 0x135762 : leaf,9);
            }
        }
        Band(Vector3.Zero, 58*scale, Vector3.Zero, 0, 0x183f47, 10, 0.8f, 9);
    }

    private void Canopy(Vector3 center, float r, int color)
    {
        var up = Vector3.UnitY * r;
        Band(center-up, 0, center-0.35f*up, r, color, 7);
        Band(center-0.35f*up, r, center+0.52f*up, r*0.85f, color, 7);
        Band(center+0.52f*up, r*0.85f, center+up, 0, color, 7);
    }

    private void Arch()
    {
        const int stone = 0x75768d, rim = 0xb7b0a7, rune = 0x77ffda;
        for (int s = -1; s <= 1; s += 2)
        {
            float x = 89 * s;
            Box(new(x,8,0), new(62,42,66), stone);
            Box(new(x,102,0), new(39,155,44), stone);
            for (int i = 0; i < 3; i++)
                Box(new(x,29+i*74,0), new(53,12,56), rim);
            Gem(new(x,103,23), new(7,26,3), rune, 4, 8);
            Gem(new(x,103,-23), new(7,26,3), rune, 4, 8);
        }
        Box(new(0,196,0), new(266,28,60), stone);
        Box(new(0,212,0), new(280,9,66), rim);
        Box(new(0,197,0), new(47,48,66), 0x474568);
        foreach (int side in new[] {-1,1})
        {
            Gem(new(0,198,side*34), new(11,18,3), rune, 4, 8);
            for (int s = -1; s <= 1; s += 2)
            {
                int x = s*51;
                Box(new(x,157,side*18), new(23,51,2), 0xb63253);
                Box(new(x,137,side*18), new(23,3,3), 0xffc549);
                Gem(new(x,157,side*20),new(6,11,3),0xffcf61,4,8);
            }
        }
        Gem(new(0,252,0), new(17,31,17), rune, 5, 8);
    }
}
