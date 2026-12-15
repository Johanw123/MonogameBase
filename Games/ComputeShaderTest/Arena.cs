using static ComputeShaderTest.Gl;

namespace ComputeShaderTest;

// The arena uses the current MonoGame framebuffer and the swarm's two
// indirect draw commands. Static models are uploaded once for all presets.
internal sealed unsafe class Arena : IDisposable
{
    private const uint ArrayBuffer = 0x8892, DepthTest = 0x0B71;
    private readonly uint meshVao, emptyVao, vertices;
    private readonly uint sky = Gl.Program((Vertex, "map.vert"), (Fragment, "sky.frag"));
    private readonly uint world = Gl.Program((Vertex, "world.vert"), (Fragment, "world.frag"));
    private readonly int heroEnd, groveEnd;
    public int EnemyVertices { get; }

    public Arena()
    {
        var models = new Models();
        models.Imp();
        EnemyVertices = models.Vertices.Count;
        models.Mage();
        heroEnd = models.Vertices.Count;
        models.Grove();
        groveEnd = models.Vertices.Count;

        uint oldVao = (uint)GetInt(VertexArrayBinding);
        uint oldBuffer = (uint)GetInt(0x8894);
        uint id;
        GenVertexArrays(1, &id);
        emptyVao = id;
        GenVertexArrays(1, &id);
        meshVao = id;
        BindVertexArray(meshVao);
        GenBuffers(1, &id);
        vertices = id;
        BindBuffer(ArrayBuffer, vertices);
        int stride = sizeof(Models.Vertex);
        fixed (Models.Vertex* data = models.Vertices.ToArray())
            BufferData(ArrayBuffer, stride * groveEnd, data, 0x88E4);
        VertexAttribPointer(0, 3, 0x1406, 0, stride, 0);
        VertexAttribPointer(1, 4, 0x1406, 0, stride, 12);
        VertexAttribPointer(2, 2, 0x1406, 0, stride, 28);
        for (uint i = 0; i < 3; i++) EnableVertexAttribArray(i);
        BindVertexArray(oldVao);
        BindBuffer(ArrayBuffer, oldBuffer);
    }

    // SpriteBatch establishes CullNone, premultiplied blending and depth off.
    // The calling Swarm.Draw restores MonoGame's program and VAO.
    public void Draw(Wispfall game, Swarm swarm, int height, uint indirect)
    {
        var camera = game.Camera;
        void SetCamera(uint program)
        {
            UseProgram(program);
            Uniform4f(0, camera.Yaw, camera.Pitch, camera.Distance, camera.Lift);
            Uniform4f(1, game.Position.X, game.Position.Y, swarm.Tick / 60f, Math.Sign(height));
        }
        void Model(int model) => Uniform4f(3, model, game.Nova, swarm.Load.Copies, 0);

        BindVertexArray(emptyVao);
        SetCamera(sky);
        DrawArrays(4, 0, 3);
        Enable(DepthTest);
        DepthFunc(0x0203); // LEQUAL
        DepthMask(1);
        ClearDepthBuffer(0x100);
        SetCamera(world);
        Uniform4f(2, camera.Heading, camera.Running, camera.Stride, game.Shield);
        Model(0);
        DrawArrays(4, 0, 160 * 160 * 6);
        Model(5);
        DrawArrays(4, 0, 4100 * 9);
        BindVertexArray(meshVao);
        Model(1);
        DrawArrays(4, heroEnd, groveEnd - heroEnd);
        Model(2);
        DrawArrays(4, EnemyVertices, heroEnd - EnemyVertices);
        BindBuffer(Indirect, indirect);
        if (swarm.Tick > 0)
        {
            Model(3);
            DrawArraysIndirect(4, 0);
        }
        DepthMask(0);
        if (swarm.Fired > 0 && swarm.Tick > 0)
        {
            BindVertexArray(emptyVao);
            Model(4);
            DrawArraysIndirect(5, 16);
        }
        BindBuffer(Indirect, 0);
        Disable(DepthTest);
    }

    public void Dispose()
    {
        uint id = vertices;
        DeleteBuffers(1, &id);
        id = meshVao;
        DeleteVertexArrays(1, &id);
        id = emptyVao;
        DeleteVertexArrays(1, &id);
        DeleteProgram(world);
        DeleteProgram(sky);
    }
}
