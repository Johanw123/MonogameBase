using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using static ComputeShaderTest.Art;
using static ComputeShaderTest.Wispfall;

namespace ComputeShaderTest;

internal sealed class Painter : IDisposable
{
    private static readonly Color Gold = Ink(0xffcd62), Cream = Ink(0xfff4ce), Cyan = Ink(0x66f5df),
        Navy = Ink(0x0c1424), Black = Ink(0x070c18), Rim = Ink(0x495169), Dim = Ink(0xa6bcca);
    private static readonly Vector2 Center = new(Width / 2, Height / 2);
    private readonly SpriteBatch batch;
    private readonly Arena arena = new();
    private readonly Texture2D ground, pixel, glow, edges, font, hero, heart, skull, bolt, bat;
    private readonly GraphicsDevice device;

    public Painter(GraphicsDevice device, Color[] monsters)
    {
        this.device = device;
        batch = new SpriteBatch(device);
        ground = new Meadow().Create(device);
        pixel = Sprite(device, "W");
        glow = Gradient(device, false);
        edges = Gradient(device, true);
        font = Font(device);
        hero = Sprite(device, Hero);
        heart = Sprite(device, Heart);
        skull = Sprite(device, Skull);
        bolt = Sprite(device, Bolt);
        bat = new Texture2D(device, SheetWidth, SheetHeight);
        bat.SetData(monsters);
    }

    private void Begin(SamplerState? sampler = null) =>
        batch.Begin(samplerState: sampler ?? SamplerState.PointClamp, rasterizerState: RasterizerState.CullNone);

    public void Draw(Wispfall game, Swarm swarm)
    {
        float zoom = game.Zoom;
        int tick = swarm.Tick;
        float time = tick / 60f;
        device.Clear(Navy);
        Begin(SamplerState.PointWrap);
        if (game.InWorld)
        {
            // Establish SpriteBatch state before sharing DesktopGL's context.
            Box(0, 0, 1, 1, Navy);
            batch.End();
        }
        else MeadowLayer(game, zoom, time);
        if (tick > 0 || game.InWorld)
            swarm.Draw(Width, device.RenderTargetCount == 0 ? Height : -Height, game, arena);

        Begin(SamplerState.LinearClamp);
        batch.Draw(edges, new Rectangle(0, 0, Width, Height), Color.White * (game.InWorld ? 0.30f : 1f));
        batch.End();
        Begin();
        if (!game.InWorld) OverheadMage(game, tick, zoom);
        else if (game.Camera.Aiming) Diamond(640, 360);
        if (game.Hearts < MaxHearts && game.Shield > 120)
            batch.Draw(edges, new Rectangle(0, 0, Width, Height), Color.Red * ((game.Shield - 120) / 24f));
        Hud(game, swarm);
        if (game.Mode != Mode.Playing) Overlay(game, swarm);
        batch.End();
    }

    private void MeadowLayer(Wispfall game, float zoom, float time)
    {
        float tileScale = 2 * zoom;
        var source = new Rectangle(0, 0, (int)Math.Ceiling(Width / tileScale) + 2, (int)Math.Ceiling(Height / tileScale) + 2);
        var start = (game.Position - Center / zoom) / 2 + new Vector2(ground.Width / 2);
        source.X = (int)MathF.Floor(start.X);
        source.Y = (int)MathF.Floor(start.Y);
        Vector2 offset = (new Vector2(source.X, source.Y) - start) * tileScale;
        batch.Draw(ground, offset, source, Color.White * (0.25f + 0.75f * zoom), 0,
            Vector2.Zero, tileScale, SpriteEffects.None, 0);
        batch.End();

        Begin();
        if (zoom > 0.45f)
        {
            for (int i = 0; i < 80; i++)
            {
                float f = MathF.Sin(i * 5 + time * 1.8f);
                int x = (int)(i * 197 + f * 7 - game.Position.X + Width * 100) % Width;
                int y = (int)(i * 113 + 9 * MathF.Cos(i + time) - game.Position.Y + Height * 100) % Height;
                if (f < 0) continue;
                Light(x, y, 34, Gold * (0.30f * f));
                Box(x, y, 3, 3, Cream * f);
            }
        }
        Light(640, 360, 370, Cyan * (0.10f * zoom));
        batch.End();
    }

    private void OverheadMage(Wispfall game, int tick, float zoom)
    {
        if (game.Nova > 0)
        {
            float a = 1 - game.Nova / 430;
            Circle(game.Nova * zoom, 6, Cyan * a);
            Circle(Math.Max(1, game.Nova - 14) * zoom, 2, Cream * a);
        }
        float scale = 2.45f * Math.Max(zoom, 0.55f);
        int bob = (int)(MathF.Sin(tick * 0.12f) * 2);
        float pulse = MathF.Sin(tick * 0.065f) * 0.5f + 0.5f;
        Light(640, 360, 146, Cyan * 0.5f);
        if (game.Shield > 0 || zoom < 0.55f)
            Circle(40 * MathF.Max(0.60f, zoom), 2, Cyan * (0.45f + pulse * 0.5f));
        batch.Draw(glow, new Rectangle(607, 374, 66, 22), Black);
        batch.Draw(hero, Center + new Vector2(0, bob - 4), null, Color.White, 0,
            new Vector2(12, 12), scale, game.FaceLeft ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        Light((int)(640 + (game.FaceLeft ? -9 : 9) * scale), (int)(356 + bob - 9 * scale), 45, Gold * 0.52f);
        if (game.ThirdPerson)
        {
            // The map stays north-up while WASD follows the camera.
            var tip = Center + game.Camera.Forward * 42;
            for (int side = -1; side <= 1; side += 2)
                batch.Draw(pixel, tip, null, Cyan, game.Camera.Yaw + side * 0.61f,
                    new Vector2(0.5f, 0), new Vector2(4, 15), SpriteEffects.None, 0);
        }
    }

    private void Hud(Wispfall game, Swarm swarm)
    {
        Panel(20, 18, 230, 79);
        for (int i = 0; i < MaxHearts; ++i)
            Icon(heart, 34 + i * 35, 29, 2, i < game.Hearts ? Color.White : Ink(0x503047));
        Label($"LV {game.Level:00}", 34, 66, 2, Gold);
        Box(104, 66, 130, 14, Black);
        Box(106, 68, 126, 10, Ink(0x28354d));
        int progress = (int)(game.Experience * 126);
        Box(106, 68, progress, 10, Ink(0x1dabad));
        Box(106, 68, progress, 4, Cyan);

        Panel(555, 16, 170, 72);
        Label($"{swarm.Tick / 3600:00}:{swarm.Tick / 60 % 60:00}", 640, 28, 4, Cream, true);
        Label($"WAVE {game.Wave:00}", 640, 64, 2, Gold, true);
        Diamond(555, 51);
        Diamond(725, 51);

        var kills = swarm.Stats.Kills.ToString("N0", CultureInfo.InvariantCulture);
        int scoreWidth = Math.Max(206, 80 + kills.Length * 18);
        Panel(1260 - scoreWidth, 18, scoreWidth, 54);
        Icon(skull, 1276 - scoreWidth, 33, 2, Color.White);
        Label(kills, 1242 - kills.Length * 18, 34, 3, Cream);

        Panel(20, 658, 428, 44);
        batch.Draw(bat, new Rectangle(31, 662, 36, 36), new Rectangle(0, 0, 24, 24), Color.White);
        Label(swarm.Living.ToString("N0", CultureInfo.InvariantCulture), 74, 673, 2, Cream);
        Icon(bolt, 192, 671, 2, Color.White);
        Label(swarm.Fired.ToString("N0", CultureInfo.InvariantCulture), 220, 673, 2, Cream);
        Box(338, 668, 2, 24, Rim);
        Label($"{game.Fps} FPS", 354, 673, 2, Cyan);

        Panel(1054, 644, 206, 58);
        Key(game.ThirdPerson ? "SHIFT" : "SPACE", 1069, 655);
        Label("NOVA", 1172, 659, 2, game.Charge >= 1 ? Cyan : Dim);
        Box(1070, 686, 174, 5, Rim);
        Box(1070, 686, (int)(game.Charge * 174), 5, Cyan);
        if (swarm.Tick < 480 || game.Zoom < 0.98f)
        {
            Panel(464, 658, 400, 44);
            if (swarm.Load.Large && game.Zoom < 0.26f)
            {
                Label("ENEMIES", 535, 673, 2, Ink(0xfc78cf), true);
                Label("SHOTS", 666, 673, 2, Gold, true);
                Label("TAB ZOOM", 786, 673, 2, Cream, true);
            }
            else Label(game.ThirdPerson ? "SPACE JUMP   TAB MAP   P HELP" : "WASD MOVE   TAB ZOOM   P PAUSE", 664, 673, 2, Cream, true);
        }
    }

    private void Overlay(Wispfall game, Swarm swarm)
    {
        Box(0, 0, Width, Height, Black * 0.62f);
        Panel(330, 165, 620, 390);
        string title = game.Mode switch
        {
            Mode.Upgrade => $"LEVEL {game.Level + 1}",
            Mode.Paused => "PAUSED",
            Mode.Victory => "DAWN BREAKS",
            _ => "FLAME LOST"
        };
        Label(title, 640, 208, 5, Gold, true);
        Diamond(388, 224);
        Diamond(892, 224);
        Box(373, 268, 534, 2, Rim);
        if (game.Mode == Mode.Upgrade)
        {
            Choice(1, "SUNFIRE", "MORE DAMAGE AND SPIN", 302);
            Choice(2, "TAILWIND", "FASTER MOVEMENT", 362);
            Choice(3, "RENEWAL", "HEAL 2 AND HASTE NOVA", 422);
            Label("CHOOSE WITH 1 / 2 / 3", 640, 504, 2, Dim, true);
        }
        else if (game.Mode == Mode.Paused)
        {
            Label("SURVIVE 90 SECONDS", 640, 292, 3, Cream, true);
            Label(game.ThirdPerson ? "WASD MOVE   MOUSE LOOK   WHEEL ZOOM" : "WASD MOVE   HOLD LEFT MOUSE TO AIM",
                640, 336, 2, Cream, true);
            Label(game.ThirdPerson ? "SPACE DOUBLE JUMP   SHIFT NOVA   TAB MAP" : "SPACE NOVA   TAB ZOOM", 640, 365, 2, Cream, true);
            if (game.ThirdPerson) Label("HOLD LEFT MOUSE TO FOCUS FIRE", 640, 394, 2, Cream, true);
            Label("F1-F10  RESTART WITH 16K TO 8.4M ENEMIES", 640, 423, 2, Gold, true);
            Label($"V {(game.ThirdPerson ? "2D" : "3D")}   R RESET   M SOUND {(game.Muted ? "OFF" : "ON")}   ESC QUIT", 640, 452, 2, Dim, true);
            Label("P TO RESUME", 640, 500, 2, Cyan, true);
        }
        else
        {
            Label($"WAVE {game.Wave:00}   LEVEL {game.Level:00}", 640, 312, 3, Cream, true);
            Label(swarm.Stats.Kills.ToString("N0", CultureInfo.InvariantCulture) + " DEFEATED", 640, 378, 3, Cream, true);
            Label("R TO RESTART", 640, 480, 3, Cyan, true);
        }
    }

    private void Choice(int n, string name, string detail, int y)
    {
        Key(n.ToString(), 376, y);
        Label(name, 436, y + 5, 2, Cyan);
        Label(detail, 600, y + 5, 2, Cream);
    }

    private void Panel(int x, int y, int w, int h)
    {
        CutBox(x, y + 3, w, h, Black * 0.7f);
        CutBox(x, y, w, h, Black);
        CutBox(x + 2, y + 2, w - 4, h - 4, Rim);
        CutBox(x + 4, y + 4, w - 8, h - 8, Navy);
        Box(x + 10, y + 2, 14, 2, Gold);
        Box(x + w - 24, y + 2, 14, 2, Gold);
    }

    private void CutBox(int x, int y, int w, int h, Color color)
    {
        Box(x + 6, y, w - 12, h, color);
        Box(x + 3, y + 3, w - 6, h - 6, color);
        Box(x, y + 6, w, h - 12, color);
    }

    private void Key(string text, int x, int y)
    {
        int w = text.Length * 12 + 16;
        CutBox(x, y, w, 26, Rim);
        CutBox(x + 2, y + 2, w - 4, 21, Ink(0x252f47));
        Label(text, x + 9, y + 5, 2, Cream);
    }

    private void Diamond(int x, int y)
    {
        for (int i = -4; i <= 4; ++i)
        {
            int r = (4 - Math.Abs(i)) * 2;
            Box(x - r, y + i * 2, r * 2 + 2, 2, Gold);
            if (r >= 4) Box(x - r + 4, y + i * 2, r * 2 - 6, 2, Navy);
        }
    }

    private void Label(string text, int x, int y, int size, Color tint, bool center = false)
    {
        if (center) x -= (text.Length * 6 - 1) * size / 2;
        foreach (char ch in text)
        {
            int index = Alphabet.IndexOf(ch);
            if (index >= 0)
            {
                var rect = new Rectangle(x, y, 5 * size, 7 * size);
                batch.Draw(font, rect, new Rectangle(index * 5, 0, 5, 7), tint);
            }
            x += 6 * size;
        }
    }

    private void Circle(float radius, int thickness, Color tint)
    {
        int count = Math.Max(12, (int)(radius * 1.5f));
        for (int i = 0; i < count; ++i)
        {
            float a = i * MathF.Tau / count;
            Vector2 p = Center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius;
            batch.Draw(pixel, p, null, tint, a, new Vector2(0.5f), new Vector2(thickness, 5), SpriteEffects.None, 0);
        }
    }

    private void Light(int x, int y, int size, Color color) =>
        batch.Draw(glow, new Rectangle(x - size / 2, y - size / 2, size, size), color);
    private void Icon(Texture2D icon, int x, int y, int scale, Color color) =>
        batch.Draw(icon, new Rectangle(x, y, icon.Width * scale, icon.Height * scale), color);
    private void Box(int x, int y, int w, int h, Color color) =>
        batch.Draw(pixel, new Rectangle(x, y, w, h), color);

    public void Dispose()
    {
        arena.Dispose();
        batch.Dispose();
        foreach (var t in new[] { ground, pixel, glow, edges, font, hero, heart, skull, bolt, bat }) t.Dispose();
    }
}
