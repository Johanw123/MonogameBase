using ComputeShaderTest;

if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("Wispfall needs MonoGame DesktopGL on Linux or Windows with OpenGL 4.3 or later.");
    return 1;
}

try
{
    using var game = new Wispfall(args);
    game.Run();
    return 0;
}
catch (Exception error) when (error is NotSupportedException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
