using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace ComputeShaderTest;

// The arena's XY coordinates become XZ in the third-person view. Heights are
// measured from the ground, so the two views share movement and collision data.
internal sealed class ChaseCamera
{
    private static readonly Point Center = new(Wispfall.Width / 2, Wispfall.Height / 2);
    private float velocity;
    private int jumps;
    private int wheel;
    private bool tracking, captured;
    public float Yaw { get; private set; }
    public float Pitch { get; private set; } = 0.26f;
    public float Distance { get; private set; } = 190;
    public float Heading { get; private set; }
    public float Lift { get; private set; }
    public float Stride { get; private set; }
    public float Running { get; private set; }
    public bool Aiming { get; private set; }
    public Vector2 Forward => new(MathF.Sin(Yaw), -MathF.Cos(Yaw));

    public void Release()
    {
        if (captured) GlContext.CaptureMouse(false);
        tracking = captured = false;
    }

    public void Look(MouseState mouse, bool scripted)
    {
        // Relative motion keeps working when the pointer hits a screen edge.
        // Fall back to recentering if the SDL backend cannot capture it.
        if (!tracking && !scripted) captured = GlContext.CaptureMouse(true);
        var motion = captured ? GlContext.MouseMotion() : mouse.Position - Center;
        if (tracking)
        {
            Yaw = MathHelper.WrapAngle(Yaw + motion.X * 0.0035f);
            Pitch = Math.Clamp(Pitch + motion.Y * 0.003f, 0.10f, 0.98f);
            Distance = Math.Clamp(Distance - (mouse.ScrollWheelValue - wheel) * 0.16f, 125, 390);
        }
        wheel = mouse.ScrollWheelValue;
        tracking = true;
        if (!captured && !scripted) Mouse.SetPosition(Center.X, Center.Y);
    }

    public Vector2 Move(Vector2 input, bool aim, bool jump)
    {
        Vector2 forward = Forward;
        var move = new Vector2(-forward.Y, forward.X) * input.X - forward * input.Y;
        Aiming = aim;
        float facing = aim || move == Vector2.Zero ? Yaw : MathF.Atan2(move.X, -move.Y);
        Heading += MathHelper.WrapAngle(facing - Heading) * 0.24f;
        Running = MathHelper.Lerp(Running, move.Length(), 0.25f);
        Stride += Running * 0.30f;
        if (jump && jumps < 2)
        {
            velocity = jumps++ == 0 ? 6.4f : 5.2f;
        }
        Lift += velocity;
        velocity -= 0.33f;
        if (Lift <= 0)
        {
            Lift = velocity = 0;
            jumps = 0;
        }
        return move;
    }
}
