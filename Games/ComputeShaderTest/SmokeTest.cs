using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using static ComputeShaderTest.Wispfall;

namespace ComputeShaderTest;

// Replay a short input sequence through the normal update and render paths.
internal sealed class SmokeTest(bool capture, bool large, bool thirdPerson) : IDisposable
{
    private int frame;
    // Large presets start fully populated. Allow two projectile hits before
    // triggering a nova, then verify every entity on the overview map.
    private int Pause => large ? 8 : 151;
    private int Full => large ? 24 : 302;
    private int Nova => large ? 25 : 313;
    private int Finish => large ? 28 : 370;
    public RenderTarget2D? Target { get; private set; }

    public void Initialize(GraphicsDevice device)
    {
        if (!capture) return;
        Directory.CreateDirectory("artifacts");
        // Some SDL offscreen drivers keep their initial 800x480 drawable.
        Target = new RenderTarget2D(device, Width, Height, false, SurfaceFormat.Color, DepthFormat.Depth24);
    }

    public (KeyboardState, MouseState) Input()
    {
        ++frame;
        KeyboardState keys = default;
        if (frame == Pause || frame == Pause + 2) keys = new(Keys.P);
        else if (thirdPerson && (large ? frame is 3 or 5 : frame is 120 or 124))
            keys = large ? new(Keys.D, Keys.V) : new(Keys.V);
        else if (frame == Nova) keys = new(thirdPerson ? Keys.LeftShift : Keys.Space);
        else if (thirdPerson && (large ? frame is 12 or 21 : frame is 173 or 191)) keys = new(Keys.Space);
        else if (frame >= (large ? Finish : 337)) keys = new(Keys.Tab);
        else if (frame <= (large ? 6 : 110)) keys = new(Keys.D);
        var mouse = (large ? frame is >= 12 and < 17 : frame is > 80 and < 140)
            ? new MouseState(1000, 360, 0, ButtonState.Pressed, 0, 0, 0, 0)
            : default;
        if (thirdPerson)
        {
            int dx = (large ? frame is >= 13 and <= 16 : frame is > 155 and <= 195) ? 6 : 0;
            mouse = new MouseState(640 + dx, 360, 0, mouse.LeftButton, 0, 0, 0, 0);
        }
        return (keys, mouse);
    }

    public unsafe bool Complete(Wispfall game, Swarm swarm)
    {
        uint error = Gl.GetError();
        if (error != 0) throw new InvalidOperationException($"GL error 0x{error:X}");
        if (frame == Pause + 1 && (game.Mode != Mode.Paused || swarm.Tick != Pause - 1))
            throw new InvalidOperationException("Pause did not stop the simulation.");
        if (thirdPerson && frame == (large ? 3 : 120) && game.ThirdPerson)
            throw new InvalidOperationException("The view did not toggle to overhead.");
        if (frame == Full)
        {
            if (game.ThirdPerson != thirdPerson) throw new InvalidOperationException("Unexpected camera mode.");
            swarm.ValidateDraw();
        }
        if (thirdPerson && frame == (large ? 20 : 190) &&
            (game.Camera.Lift < 20 || game.Camera.Yaw < 0.05f))
            throw new InvalidOperationException("The scripted jump or camera orbit failed.");
        if (thirdPerson && !large && frame == 202 && game.Camera.Lift < 90)
            throw new InvalidOperationException("The second jump failed.");
        if (frame == Nova + (large ? 1 : 11) && (game.Nova == 0 || game.Charge >= 1))
            throw new InvalidOperationException("Nova did not fire.");

        if (Target != null && (frame == (large ? 5 : 60) || frame == Pause + 1 ||
            (thirdPerson && frame == (large ? 20 : 190)) || frame == Full || frame == Nova + (large ? 1 : 11) || frame == Finish))
        {
            string name = large ? $"artifacts/wispfall-{swarm.Load.Enemies}-{swarm.Load.Shots}-{frame}.png"
                                : $"artifacts/wispfall-{swarm.Load.Enemies}-{frame}.png";
            if (thirdPerson) name = name.Replace("wispfall-", "wispfall-3d-");
            using var output = File.Create(name);
            Target.SaveAsPng(output, Width, Height);
        }
        if (frame < Finish) return false;
        if (swarm.Tick != Finish - 2 || game.Zoom > 0.12f || game.Position.X < (large ? 19 : 350))
            throw new InvalidOperationException("Unexpected movement, zoom or simulation tick count.");
        swarm.ValidateBuffers();
        return true;
    }

    public void Dispose() => Target?.Dispose();
}
