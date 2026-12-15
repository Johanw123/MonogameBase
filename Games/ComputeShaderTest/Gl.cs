using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;

namespace ComputeShaderTest;

// DesktopGL already owns a current context on the game thread. Resolve entry points
// through the same SDL library so windowing and presentation stay with MonoGame.
internal static unsafe class GlContext
{
    private static readonly nint Sdl = NativeLibrary.Load(
        OperatingSystem.IsWindows() ? "SDL2.dll" : "libSDL2-2.0.so.0", typeof(Game).Assembly, null);
    private static readonly delegate* unmanaged[Cdecl]<byte*, nint> GetProc =
        (delegate* unmanaged[Cdecl]<byte*, nint>)NativeLibrary.GetExport(Sdl, "SDL_GL_GetProcAddress");

    private static readonly delegate* unmanaged[Cdecl]<int, int> SetRelativeMouseMode =
        (delegate* unmanaged[Cdecl]<int, int>)NativeLibrary.GetExport(Sdl, "SDL_SetRelativeMouseMode");
    private static readonly delegate* unmanaged[Cdecl]<int*, int*, uint> GetRelativeMouseState =
        (delegate* unmanaged[Cdecl]<int*, int*, uint>)NativeLibrary.GetExport(Sdl, "SDL_GetRelativeMouseState");

    public static bool CaptureMouse(bool enabled) => SetRelativeMouseMode(enabled ? 1 : 0) == 0;
    public static Point MouseMotion()
    {
        int x, y;
        GetRelativeMouseState(&x, &y);
        return new Point(x, y);
    }

    internal static void* Load(string name)
    {
        fixed (byte* bytes = Encoding.ASCII.GetBytes("gl" + name + "\0"))
        {
            nint address = GetProc(bytes);
            if (address == 0) throw new NotSupportedException($"Missing gl{name}. OpenGL 4.3 is required.");
            return (void*)address;
        }
    }

    public static void CheckVersion()
    {
        var getString = (delegate* unmanaged<uint, nint>)Load("GetString");
        string? version = Marshal.PtrToStringAnsi(getString(0x1F02));
        string? renderer = Marshal.PtrToStringAnsi(getString(0x1F01));
        Console.WriteLine($"OpenGL {version} | {renderer}");
        if (version == null || !Version.TryParse(version.Split(' ')[0], out var gl) || gl < new Version(4, 3))
            throw new NotSupportedException($"This game needs desktop OpenGL 4.3 for compute shaders. Got {version} on {renderer}.");
    }
}

// Keep entry point initialization separate from the version check. Older
// drivers may not expose compute functions at all.
internal static unsafe class Gl
{
    private static void* Load(string name) => GlContext.Load(name);

    public static int GetInt(uint parameter)
    {
        int value;
        GetIntegerv(parameter, &value);
        return value;
    }

    public const uint Storage = 0x90D2, CopyWrite = 0x8F37, Indirect = 0x8F3F;
    public const uint StorageBarrier = 0x2000, BufferUpdateBarrier = 0x200, CommandBarrier = 0x40;
    public const uint Vertex = 0x8B31, Fragment = 0x8B30, Compute = 0x91B9;
    public const uint CurrentProgram = 0x8B8D, VertexArrayBinding = 0x85B5;
    public const uint Texture2D = 0x0DE1, Texture0 = 0x84C0;

    public static uint Buffer(int bytes, uint usage = 0x88E8) // GL_DYNAMIC_DRAW
    {
        uint buffer;
        GenBuffers(1, &buffer);
        BindBuffer(Storage, buffer);
        BufferData(Storage, bytes, null, usage);
        uint error = GetError();
        if (error != 0)
        {
            DeleteBuffers(1, &buffer);
            throw new NotSupportedException($"Could not allocate a {bytes:N0}-byte GPU buffer (GL 0x{error:X}). Try a lower preset.");
        }
        return buffer;
    }

    public static void Clear(uint buffer, int bytes = 0)
    {
        BindBuffer(Storage, buffer);
        // R32UI, RED_INTEGER, UNSIGNED_INT
        if (bytes == 0) ClearBufferData(Storage, 0x8236, 0x8D94, 0x1405, null);
        else ClearBufferSubData(Storage, 0x8236, 0, bytes, 0x8D94, 0x1405, null);
    }

    public static uint Program(params (uint Stage, string File)[] stages)
    {
        uint program = CreateProgram();
        try
        {
            foreach (var (stage, file) in stages)
            {
                string Read(string path) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shaders", path));
                string source = Read(file).Replace("#include \"common.glsl\"", Read("common.glsl"));
                if (source.Contains("#include \"camera.glsl\""))
                    source = source.Replace("#include \"camera.glsl\"", Read("camera.glsl"));
                uint shader = CreateShader(stage);
                try
                {
                    fixed (byte* data = Encoding.UTF8.GetBytes(source + "\0"))
                    {
                        byte* ptr = data;
                        ShaderSource(shader, 1, &ptr, null);
                    }
                    CompileShader(shader);
                    int compiled;
                    GetShaderiv(shader, 0x8B81, &compiled);
                    if (compiled == 0) throw ShaderError(shader, file, GetShaderInfoLog);
                    AttachShader(program, shader);
                }
                finally { DeleteShader(shader); }
            }

            LinkProgram(program);
            int linked;
            GetProgramiv(program, 0x8B82, &linked);
            if (linked == 0) throw ShaderError(program, stages[0].File, GetProgramInfoLog);
            return program;
        }
        catch
        {
            DeleteProgram(program);
            throw;
        }
    }

    private static Exception ShaderError(uint id, string file, delegate* unmanaged<uint, int, int*, byte*, void> read)
    {
        byte* log = stackalloc byte[8192];
        int length;
        read(id, 8192, &length, log);
        return new InvalidOperationException($"{file}\n{Encoding.UTF8.GetString(log, length)}");
    }

    public static readonly delegate* unmanaged<uint, int*, void> GetIntegerv = (delegate* unmanaged<uint, int*, void>)Load("GetIntegerv");
    public static readonly delegate* unmanaged<uint> GetError = (delegate* unmanaged<uint>)Load("GetError");
    public static readonly delegate* unmanaged<int, uint*, void> GenBuffers = (delegate* unmanaged<int, uint*, void>)Load("GenBuffers");
    public static readonly delegate* unmanaged<int, uint*, void> DeleteBuffers = (delegate* unmanaged<int, uint*, void>)Load("DeleteBuffers");
    public static readonly delegate* unmanaged<uint, uint, void> BindBuffer = (delegate* unmanaged<uint, uint, void>)Load("BindBuffer");
    public static readonly delegate* unmanaged<uint, uint, uint, void> BindBufferBase = (delegate* unmanaged<uint, uint, uint, void>)Load("BindBufferBase");
    public static readonly delegate* unmanaged<uint, nint, void*, uint, void> BufferData = (delegate* unmanaged<uint, nint, void*, uint, void>)Load("BufferData");
    public static readonly delegate* unmanaged<uint, uint, uint, uint, void*, void> ClearBufferData = (delegate* unmanaged<uint, uint, uint, uint, void*, void>)Load("ClearBufferData");
    public static readonly delegate* unmanaged<uint, nint, nint, void*, void> GetBufferSubData = (delegate* unmanaged<uint, nint, nint, void*, void>)Load("GetBufferSubData");
    public static readonly delegate* unmanaged<uint, uint, nint, nint, nint, void> CopyBufferSubData = (delegate* unmanaged<uint, uint, nint, nint, nint, void>)Load("CopyBufferSubData");
    public static readonly delegate* unmanaged<uint, uint, nint> FenceSync = (delegate* unmanaged<uint, uint, nint>)Load("FenceSync");
    public static readonly delegate* unmanaged<nint, uint, ulong, uint> ClientWaitSync = (delegate* unmanaged<nint, uint, ulong, uint>)Load("ClientWaitSync");
    public static readonly delegate* unmanaged<nint, void> DeleteSync = (delegate* unmanaged<nint, void>)Load("DeleteSync");
    public static readonly delegate* unmanaged<uint, uint> CreateShader = (delegate* unmanaged<uint, uint>)Load("CreateShader");
    public static readonly delegate* unmanaged<uint, int, byte**, int*, void> ShaderSource = (delegate* unmanaged<uint, int, byte**, int*, void>)Load("ShaderSource");
    public static readonly delegate* unmanaged<uint, void> CompileShader = (delegate* unmanaged<uint, void>)Load("CompileShader");
    public static readonly delegate* unmanaged<uint, uint, int*, void> GetShaderiv = (delegate* unmanaged<uint, uint, int*, void>)Load("GetShaderiv");
    public static readonly delegate* unmanaged<uint, int, int*, byte*, void> GetShaderInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Load("GetShaderInfoLog");
    public static readonly delegate* unmanaged<uint, void> DeleteShader = (delegate* unmanaged<uint, void>)Load("DeleteShader");
    public static readonly delegate* unmanaged<uint> CreateProgram = (delegate* unmanaged<uint>)Load("CreateProgram");
    public static readonly delegate* unmanaged<uint, uint, void> AttachShader = (delegate* unmanaged<uint, uint, void>)Load("AttachShader");
    public static readonly delegate* unmanaged<uint, void> LinkProgram = (delegate* unmanaged<uint, void>)Load("LinkProgram");
    public static readonly delegate* unmanaged<uint, uint, int*, void> GetProgramiv = (delegate* unmanaged<uint, uint, int*, void>)Load("GetProgramiv");
    public static readonly delegate* unmanaged<uint, int, int*, byte*, void> GetProgramInfoLog = (delegate* unmanaged<uint, int, int*, byte*, void>)Load("GetProgramInfoLog");
    public static readonly delegate* unmanaged<uint, void> DeleteProgram = (delegate* unmanaged<uint, void>)Load("DeleteProgram");
    public static readonly delegate* unmanaged<uint, void> UseProgram = (delegate* unmanaged<uint, void>)Load("UseProgram");
    public static readonly delegate* unmanaged<int, float, float, float, float, void> Uniform4f = (delegate* unmanaged<int, float, float, float, float, void>)Load("Uniform4f");
    public static readonly delegate* unmanaged<uint, uint, uint, void> DispatchCompute = (delegate* unmanaged<uint, uint, uint, void>)Load("DispatchCompute");
    public static readonly delegate* unmanaged<uint, void> MemoryBarrier = (delegate* unmanaged<uint, void>)Load("MemoryBarrier");
    public static readonly delegate* unmanaged<int, uint*, void> GenVertexArrays = (delegate* unmanaged<int, uint*, void>)Load("GenVertexArrays");
    public static readonly delegate* unmanaged<uint, void> BindVertexArray = (delegate* unmanaged<uint, void>)Load("BindVertexArray");
    public static readonly delegate* unmanaged<int, uint*, void> DeleteVertexArrays = (delegate* unmanaged<int, uint*, void>)Load("DeleteVertexArrays");
    public static readonly delegate* unmanaged<uint, nint, void> DrawArraysIndirect = (delegate* unmanaged<uint, nint, void>)Load("DrawArraysIndirect");
    public static readonly delegate* unmanaged<uint, int, int, void> DrawArrays = (delegate* unmanaged<uint, int, int, void>)Load("DrawArrays");
    public static readonly delegate* unmanaged<uint, uint, nint, nint, uint, uint, void*, void> ClearBufferSubData = (delegate* unmanaged<uint, uint, nint, nint, uint, uint, void*, void>)Load("ClearBufferSubData");
    public static readonly delegate* unmanaged<uint, void> ActiveTexture = (delegate* unmanaged<uint, void>)Load("ActiveTexture");
    public static readonly delegate* unmanaged<int, uint*, void> GenTextures = (delegate* unmanaged<int, uint*, void>)Load("GenTextures");
    public static readonly delegate* unmanaged<int, uint*, void> DeleteTextures = (delegate* unmanaged<int, uint*, void>)Load("DeleteTextures");
    public static readonly delegate* unmanaged<uint, uint, void> BindTexture = (delegate* unmanaged<uint, uint, void>)Load("BindTexture");
    public static readonly delegate* unmanaged<uint, uint, int, void> TexParameteri = (delegate* unmanaged<uint, uint, int, void>)Load("TexParameteri");
    public static readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Load("TexImage2D");
    public static readonly delegate* unmanaged<uint, void> Enable = (delegate* unmanaged<uint, void>)Load("Enable");
    public static readonly delegate* unmanaged<uint, void> Disable = (delegate* unmanaged<uint, void>)Load("Disable");
    public static readonly delegate* unmanaged<byte, void> DepthMask = (delegate* unmanaged<byte, void>)Load("DepthMask");
    public static readonly delegate* unmanaged<uint, void> DepthFunc = (delegate* unmanaged<uint, void>)Load("DepthFunc");
    public static readonly delegate* unmanaged<uint, void> EnableVertexAttribArray = (delegate* unmanaged<uint, void>)Load("EnableVertexAttribArray");
    public static readonly delegate* unmanaged<uint, int, uint, byte, int, nint, void> VertexAttribPointer = (delegate* unmanaged<uint, int, uint, byte, int, nint, void>)Load("VertexAttribPointer");
    public static readonly delegate* unmanaged<uint, void> ClearDepthBuffer = (delegate* unmanaged<uint, void>)Load("Clear");
}
