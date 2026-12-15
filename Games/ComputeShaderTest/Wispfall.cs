using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace ComputeShaderTest;

internal enum Mode { Playing, Paused, Upgrade, Defeat, Victory }

internal sealed class Wispfall : Game
{
    public const int Width = 1280, Height = 720, MaxHearts = 6, Duration = 90 * 60;
    private readonly GraphicsDeviceManager graphics;
    private readonly SmokeTest? test;
    private readonly bool mute;
    private readonly Color[] monsters = Art.Monsters();
    private Swarm swarm = null!;
    private Painter painter = null!;
    private Chimes sounds = null!;
    private KeyboardState previous;
    private int preset;
    private int frames;
    private readonly System.Diagnostics.Stopwatch fpsClock = System.Diagnostics.Stopwatch.StartNew();
    private int fps;
    private int shield, cooldown, novaAge, mobility, magic, haste;
    private uint levelKills;
    private bool faceLeft;
    private Vector2 position;
    private float zoom;
    private Mode mode;

    public Wispfall(string[] args)
    {
        ThirdPerson = !args.Contains("--2d");
        preset = Loadout.Select(args);
        if (args.Contains("--smoke")) test = new SmokeTest(args.Contains("--capture"), Loadout.Presets[preset].Large, ThirdPerson);
        mute = test != null || args.Contains("--mute");
        graphics = new(this)
        {
            GraphicsProfile = GraphicsProfile.HiDef,
            PreferredDepthStencilFormat = DepthFormat.Depth24,
            PreferredBackBufferWidth = Width,
            PreferredBackBufferHeight = Height,
            SynchronizeWithVerticalRetrace = test == null
        };
        Window.Title = "Wispfall";
        IsMouseVisible = true;
        TargetElapsedTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
        IsFixedTimeStep = test == null;
    }

    public ChaseCamera Camera { get; private set; } = new();
    public bool ThirdPerson { get; private set; }
    public bool InWorld => ThirdPerson && zoom == 1;
    public int Hearts { get; private set; }
    public int Level => magic + mobility + haste + 1;
    public int Wave => Math.Min(6, swarm.Tick / 900 + 1);
    // Larger swarms spread farther out. Only a fraction is within shot range.
    private float KillsPerLevel => 2048f * swarm.Load.Arms * swarm.Load.Sources * (1.55f + Level * 0.53f);
    public float Experience => Math.Clamp((swarm.Stats.Kills - levelKills) / KillsPerLevel, 0, 1);
    public float Charge => 1 - cooldown / (float)Recharge;
    private int Recharge => Math.Max(150, 480 - haste * 60);
    public int Fps => fps;
    public int Shield => shield;
    public Vector2 Position => position;
    public float Zoom => zoom;
    public float Nova => novaAge < 24 ? (novaAge + 1) * 17 : 0;
    public bool FaceLeft => faceLeft;
    public Mode Mode => mode;
    public bool Muted => sounds.Muted;

    protected override void LoadContent()
    {
        GlContext.CheckVersion();
        test?.Initialize(GraphicsDevice);
        painter = new Painter(GraphicsDevice, monsters);
        sounds = new Chimes(mute);
        StartRun(preset);
    }

    private void StartRun(int load)
    {
        preset = load;
        swarm?.Dispose();
        swarm = new Swarm(Loadout.Presets[load], monsters);
        mode = Mode.Playing;
        Hearts = MaxHearts;
        shield = 150;
        novaAge = 24;
        levelKills = 0;
        cooldown = mobility = magic = haste = 0;
        // Don't queue a series of expensive catch-up ticks when a stress
        // preset exceeds the frame budget. Input stays responsive.
        MaxElapsedTime = swarm.Load.Large ? TargetElapsedTime : TimeSpan.FromMilliseconds(500);
        frames = fps = 0;
        fpsClock.Restart();
        Camera.Release();
        Camera = new ChaseCamera();
        position = Vector2.Zero;
        zoom = 1;
        faceLeft = false;
        Window.Title = $"Wispfall  |  F{preset + 1}  |  {swarm.Load.Enemies:N0} enemies  /  {swarm.Load.Shots:N0} shots  |  OpenGL compute";
    }

    protected override void Update(GameTime gameTime)
    {
        var (keys, mouse) = test?.Input() ?? (Keyboard.GetState(), Mouse.GetState());
        var last = previous;
        previous = keys;
        bool Pressed(Keys k) => keys.IsKeyDown(k) && last.IsKeyUp(k);
        if (Pressed(Keys.Escape)) { Exit(); return; }
        if (Pressed(Keys.M)) sounds.Muted = !sounds.Muted;
        if (Pressed(Keys.R)) StartRun(preset);
        for (int i = 0; i < Loadout.Presets.Length; i++)
        {
            if (!Pressed(Keys.F1 + i)) continue;
            StartRun(i);
            break;
        }
        if (Pressed(Keys.P) && mode is Mode.Paused or Mode.Playing)
            mode = mode == Mode.Paused ? Mode.Playing : Mode.Paused;
        if (test == null && !IsActive && mode == Mode.Playing) mode = Mode.Paused;
        if (Pressed(Keys.V))
        {
            ThirdPerson = !ThirdPerson;
            Camera.Release();
            Camera = new ChaseCamera();
        }
        IsMouseVisible = !ThirdPerson || mode != Mode.Playing;
        if (IsMouseVisible) Camera.Release();
        if (mode == Mode.Upgrade)
        {
            if (Pressed(Keys.D1)) magic++;
            else if (Pressed(Keys.D2)) mobility++;
            else if (Pressed(Keys.D3))
            {
                haste++;
                Hearts = Math.Min(MaxHearts, Hearts + 2);
                cooldown = 0;
            }
            else return;
            mode = Mode.Playing;
            sounds.Play(Cue.Boost);
            shield = Math.Max(shield, 80);
        }
        if (mode != Mode.Playing) return;

        int Axis(Keys a, Keys b) => keys.IsKeyDown(a) || keys.IsKeyDown(b) ? 1 : 0;
        var move = new Vector2(Axis(Keys.D, Keys.Right) - Axis(Keys.A, Keys.Left),
                               Axis(Keys.S, Keys.Down) - Axis(Keys.W, Keys.Up));
        if (move != Vector2.Zero) move.Normalize();
        Vector2 aim = mouse.Position.ToVector2() - new Vector2(Width / 2, Height / 2);
        if (ThirdPerson)
        {
            Camera.Look(mouse, test != null);
            move = Camera.Move(move, mouse.LeftButton == ButtonState.Pressed, Pressed(Keys.Space));
            aim = Camera.Aiming ? Camera.Forward : Vector2.Zero;
        }
        else if (mouse.LeftButton == ButtonState.Pressed && aim.LengthSquared() > 1) aim.Normalize();
        else aim = Vector2.Zero;
        float facing = aim.X == 0 ? move.X : aim.X;
        if (facing != 0) faceLeft = facing < 0;
        float targetZoom = keys.IsKeyDown(Keys.Tab) ? 330f / swarm.Load.Radius : 1;
        zoom = MathHelper.Lerp(zoom, targetZoom, 0.18f);
        if (ThirdPerson || swarm.Load.Large || Math.Abs(zoom - targetZoom) < 0.002f) zoom = targetZoom;

        if (cooldown > 0) cooldown--;
        bool nova = ThirdPerson ? Pressed(Keys.LeftShift) || Pressed(Keys.RightShift) : Pressed(Keys.Space);
        if (nova && cooldown == 0)
        {
            cooldown = Recharge;
            novaAge = 0;
            sounds.Play(Cue.Nova);
        }
        else novaAge++;

        var delta = move * (3.45f + 0.45f * mobility);
        position += delta;
        var before = swarm.Stats;
        swarm.Step(delta, aim, Wave, 1 + magic * 0.5f, 1.32f + magic * 0.08f, Nova, Camera.Lift);
        if (shield > 0) shield--;
        if (swarm.Stats.Contacts != before.Contacts && shield == 0)
        {
            Hearts--;
            shield = 144;
            novaAge = 0;
            sounds.Play(Cue.Damage);
        }
        if (Hearts == 0) mode = Mode.Defeat;
        else if (swarm.Tick >= Duration) mode = Mode.Victory;
        else if (Experience >= 1)
        {
            levelKills = swarm.Stats.Kills;
            mode = Mode.Upgrade;
            sounds.Play(Cue.Level);
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        double fpsTime = fpsClock.Elapsed.TotalSeconds;
        frames++;
        if (fpsTime >= 0.5)
        {
            fps = (int)Math.Round(frames / fpsTime);
            frames = 0;
            fpsClock.Restart();
        }
        if (test?.Target != null) GraphicsDevice.SetRenderTarget(test.Target);
        painter.Draw(this, swarm);
        if (test?.Target != null) GraphicsDevice.SetRenderTarget(null);
        if (test?.Complete(this, swarm) == true) Exit();
    }

    protected override void UnloadContent()
    {
        Camera.Release();
        swarm?.Dispose();
        test?.Dispose();
        painter?.Dispose();
        sounds?.Dispose();
    }
}
