using Microsoft.Xna.Framework;
using static ComputeShaderTest.Gl;

namespace ComputeShaderTest;

internal struct Counters
{
    public uint Kills, Contacts, Dying;
}

internal sealed unsafe class Swarm : IDisposable
{
    private const int DrawCommandBytes = 4 * sizeof(uint);
    private const int HeaderBytes = 2 * DrawCommandBytes;
    private readonly uint projectionProgram = Gl.Program((Compute, "project.comp"));
    private readonly uint mapProgram = Gl.Program((Vertex, "map.vert"), (Fragment, "map.frag"));
    private readonly uint shotsProgram = Gl.Program((Compute, "shots.comp"));
    private readonly uint hordeProgram = Gl.Program((Compute, "horde.comp"));
    private readonly uint drawProgram = Gl.Program((Vertex, "swarm.vert"), (Fragment, "swarm.frag"));
    private readonly uint vao, atlas;
    private readonly uint[] buffers;
    private readonly uint[] snapshots = new uint[3];
    private readonly nint[] fences = new nint[3];
    private int read, pending;
    public Loadout Load { get; }
    public Counters Stats { get; private set; }
    public int Tick { get; private set; }
    public int Living => Load.Enemies - (int)Stats.Dying;
    public int Fired => Load.Large && Tick > 0 ? Load.Shots : Math.Min(Load.Volleys, (Tick + 1) / 2) * Load.VolleySize;
    private bool densityMap;
    private int enemyVertices;

    public Swarm(Loadout load, Color[] sprites)
    {
        Load = load;
        int gridBytes = load.GridSide * load.GridSide * sizeof(uint);
        int projected = load.Enemies + load.Shots;
        if (load.Large) projected = Math.Max(projected, 2 * Wispfall.Width * Wispfall.Height);
        int[] sizes =
        [
            load.Enemies * 16, load.Shots * 16, gridBytes, load.Shots * sizeof(uint),
            sizeof(Counters), gridBytes, gridBytes, HeaderBytes + projected * sizeof(uint)
        ];
        int limit = GetInt(0x90DE); // GL_MAX_SHADER_STORAGE_BLOCK_SIZE
        if (sizes.Max() > limit)
            throw new NotSupportedException($"This preset requires {sizes.Max():N0} bytes per storage block. Driver limit is {limit:N0}.");
        Console.WriteLine($"{load.Enemies:N0} enemies | {load.Shots:N0} shots | {sizes.Sum() / 1048576.0:F1} MiB in storage buffers");
        buffers = new uint[sizes.Length];
        for (int i = 0; i < buffers.Length; ++i)
        {
            buffers[i] = Gl.Buffer(sizes[i]);
            BindBufferBase(Storage, (uint)i, buffers[i]);
        }
        // All other storage is written before use on the first step.
        Clear(buffers[4]);
        Clear(buffers[6]);
        for (int i = 0; i < snapshots.Length; ++i)
            snapshots[i] = Gl.Buffer(sizeof(Counters), 0x88E1); // GL_STREAM_READ

        uint id;
        GenVertexArrays(1, &id);
        vao = id;
        GenTextures(1, &id);
        atlas = id;
        ActiveTexture(Texture0 + 1);
        BindTexture(Texture2D, atlas);
        TexParameteri(Texture2D, 0x2800, 0x2600);
        TexParameteri(Texture2D, 0x2801, 0x2600);
        fixed (Color* pixels = sprites)
            TexImage2D(Texture2D, 0, 0x8058, Art.SheetWidth, Art.SheetHeight, 0, 0x1908, 0x1401, pixels);
        ActiveTexture(Texture0);
    }

    public void Step(Vector2 delta, Vector2 aim, int wave, float power, float spin, float nova, float playerHeight)
    {
        var oldProgram = (uint)GetInt(CurrentProgram);
        MemoryBarrier(BufferUpdateBarrier);
        Clear(buffers[2]);
        (buffers[5], buffers[6]) = (buffers[6], buffers[5]);
        Clear(buffers[6]);
        BindBufferBase(Storage, 5, buffers[5]);
        BindBufferBase(Storage, 6, buffers[6]);

        Dispatch(shotsProgram, Load.Shots);
        Dispatch(hordeProgram, Load.Enemies);
        UseProgram(oldProgram);
        Tick++;

        MemoryBarrier(BufferUpdateBarrier);
        BindBuffer(Storage, buffers[4]);
        QueueStats();

        void Dispatch(uint program, int count)
        {
            UseProgram(program);
            Uniform4f(0, delta.X, delta.Y, Tick, wave);
            Uniform4f(1, aim.X, aim.Y, power, Load.Arms);
            Uniform4f(2, Load.Radius, Load.Copies, nova, spin);
            Uniform4f(3, Load.GridSide, Load.Volleys, Load.Sources, playerHeight);
            DispatchEntities(count);
            MemoryBarrier(StorageBarrier);
        }
    }

    private static void DispatchEntities(int count)
    {
        uint groups = ((uint)count + 127) / 128;
        DispatchCompute(Math.Min(groups, 256), (groups + 255) / 256, 1);
    }

    // Only 12 bytes cross back to C#. Poll the oldest completed copy without
    // stalling this frame on a busy GPU. The counters accumulate between reads.
    private void QueueStats()
    {
        while (pending > 0)
        {
            uint state = ClientWaitSync(fences[read], 0, 0);
            if (state == 0x911B) break; // GL_TIMEOUT_EXPIRED
            if (state == 0x911D) throw new InvalidOperationException("GPU fence wait failed.");
            BindBuffer(CopyWrite, snapshots[read]);
            Stats = ReadStats();
            DeleteSync(fences[read]);
            read = (read + 1) % snapshots.Length;
            pending--;
        }
        if (pending == snapshots.Length) return;
        int write = (read + pending++) % snapshots.Length;
        BindBuffer(CopyWrite, snapshots[write]);
        CopyBufferSubData(Storage, CopyWrite, 0, 0, sizeof(Counters));
        fences[write] = FenceSync(0x9117, 0); // GL_SYNC_GPU_COMMANDS_COMPLETE
    }

    private static Counters ReadStats()
    {
        Counters result;
        GetBufferSubData(CopyWrite, 0, sizeof(Counters), &result);
        return result;
    }

    // SpriteBatch supplies premultiplied blending and CullNone on either side.
    // Use a private VAO and texture unit, and restore MonoGame's cached state.
    public void Draw(int width, int height, Wispfall game, Arena arena)
    {
        uint oldProgram = (uint)GetInt(CurrentProgram);
        uint oldVao = (uint)GetInt(VertexArrayBinding);
        BindVertexArray(vao);
        ActiveTexture(Texture0 + 1);
        BindTexture(Texture2D, atlas);
        ActiveTexture(Texture0);
        // A compute pass compacts visible IDs and writes the two indirect draw
        // commands. The map uses the same storage for per-pixel counts.
        float scale = game.Zoom;
        bool perspective = game.InWorld;
        enemyVertices = perspective ? arena.EnemyVertices : 4;
        densityMap = !perspective && Load.Large && scale < 0.26f;
        // A window can lose focus before the very first simulation tick.
        // The entity buffers are initialized by that tick, so draw only the
        // landscape and mage until then.
        if (Tick > 0)
        {
            int pixels = width * Math.Abs(height);
            MemoryBarrier(BufferUpdateBarrier);
            Clear(buffers[7], HeaderBytes + (densityMap ? 2 * pixels * sizeof(uint) : 0));
            UseProgram(projectionProgram);
            Uniform4f(0, width, height, scale, perspective ? -1 : densityMap ? 1 : 0);
            Uniform4f(1, Fired, enemyVertices, game.Camera.Yaw, game.Camera.Distance);
            DispatchEntities(Math.Max(Load.Enemies, Fired));
            MemoryBarrier(StorageBarrier | CommandBarrier);
        }
        if (perspective)
        {
            arena.Draw(game, this, height, buffers[7]);
        }
        else if (densityMap)
        {
            UseProgram(mapProgram);
            float area = MathF.PI * MathF.Pow(scale * Load.Radius, 2);
            Uniform4f(0, width, Math.Abs(height), Math.Min(1.6f, area / Load.Enemies),
                Math.Min(2.5f, area / Fired));
            DrawArrays(4, 0, 3); // GL_TRIANGLES
        }
        else
        {
            UseProgram(drawProgram);
            Uniform4f(0, width, height, scale, Tick);
            BindBuffer(Indirect, buffers[7]);
            DrawPool(0);
            DrawPool(1);
            BindBuffer(Indirect, 0);
        }
        UseProgram(oldProgram);
        BindVertexArray(oldVao);

        void DrawPool(int type)
        {
            Uniform4f(1, type, Load.Copies, 0, 0);
            DrawArraysIndirect(5, type * DrawCommandBytes); // GL_TRIANGLE_STRIP
        }
    }

    // Blocking checks for --smoke only. The regular HUD counters can be
    // several frames behind on a busy GPU.
    private Counters CurrentStats()
    {
        MemoryBarrier(BufferUpdateBarrier);
        BindBuffer(Storage, buffers[4]);
        Counters current;
        GetBufferSubData(Storage, 0, sizeof(Counters), &current);
        return current;
    }

    public void ValidateDraw()
    {
        if (CurrentStats().Kills == 0 || Fired != Load.Shots)
            throw new InvalidOperationException("No projectile kills or missing shots before nova.");

        BindBuffer(Storage, buffers[7]);
        uint* commands = stackalloc uint[8];
        GetBufferSubData(Storage, 0, HeaderBytes, commands);
        for (int pool = 0; pool < 2; pool++)
        {
            uint* draw = commands + 4 * pool;
            int capacity = pool == 0 ? Load.Enemies : Load.Shots;
            if (draw[0] != (pool == 0 ? enemyVertices : 4) || draw[1] == 0 || draw[1] > capacity || draw[2] != 0 || draw[3] != 0)
                throw new InvalidOperationException($"Invalid indirect draw for pool {pool}.");
        }
        Console.WriteLine($"Visible instances | {commands[1]} enemy slots | {commands[5]} shots");
    }

    public void ValidateBuffers()
    {
        Counters final = CurrentStats();
        int living = 0;
        foreach (var e in ReadInstances(buffers[0], Load.Enemies))
        {
            if (!float.IsFinite(e.X + e.Y + e.Z + e.W) || (e.Z <= 0 && e.W <= 0))
                throw new InvalidOperationException($"Invalid enemy state {e}");
            if (e.Z > 0) living++;
        }
        foreach (var s in ReadInstances(buffers[1], Load.Shots))
        {
            float speed = new Vector2(s.Z, s.W).Length();
            if (!float.IsFinite(s.X + s.Y + speed) || speed is < 600 or > 730)
                throw new InvalidOperationException($"Invalid shot state {s}");
        }
        if (living == 0 || living + final.Dying != Load.Enemies || final.Kills < Stats.Kills)
            throw new InvalidOperationException("GPU counters disagree with the instance buffers.");
        if (densityMap)
        {
            int pixels = Wispfall.Width * Wispfall.Height;
            uint[] counts = new uint[pixels * 2];
            BindBuffer(Storage, buffers[7]);
            fixed (uint* p = counts)
                GetBufferSubData(Storage, HeaderBytes, counts.Length * sizeof(uint), p);
            long foes = 0, shots = 0;
            for (int i = 0; i < pixels; ++i)
            {
                foes += counts[i];
                shots += counts[pixels + i];
            }
            if (foes != living || shots != Load.Shots)
                throw new InvalidOperationException($"Map has {foes} enemies and {shots} shots, expected {living} and {Load.Shots}.");
        }
        Console.WriteLine($"{Tick} ticks | {living}/{Load.Enemies} enemies | " +
                          $"{Load.Shots} moving shots | {final.Kills} kills | {final.Contacts} contacts");

        static Vector4[] ReadInstances(uint buffer, int count)
        {
            var data = new Vector4[count];
            BindBuffer(Storage, buffer);
            fixed (Vector4* p = data) GetBufferSubData(Storage, 0, count * sizeof(Vector4), p);
            return data;
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < pending; i++) DeleteSync(fences[(read + i) % snapshots.Length]);
        fixed (uint* p = snapshots) DeleteBuffers(snapshots.Length, p);
        fixed (uint* p = buffers) DeleteBuffers(buffers.Length, p);
        uint id = vao;
        DeleteVertexArrays(1, &id);
        id = atlas;
        DeleteTextures(1, &id);
        DeleteProgram(drawProgram);
        DeleteProgram(projectionProgram);
        DeleteProgram(mapProgram);
        DeleteProgram(shotsProgram);
        DeleteProgram(hordeProgram);
    }
}
