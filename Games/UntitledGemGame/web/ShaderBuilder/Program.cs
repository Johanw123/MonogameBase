using ShadowDusk.Compiler;
using ShadowDusk.Core;

// The desktop game compiles its .fx files with ShadowDusk when it runs. A browser cannot,
// so the web build compiles the same sources here and ships the .mgfx files.
// Usage: ShaderBuilder <content directory> <output directory>
if (args.Length != 2)
{
  Console.Error.WriteLine("Expected the content directory and the output directory.");
  return 2;
}
string contentDirectory = Path.GetFullPath(args[0]), outputDirectory = Path.GetFullPath(args[1]);
var sources = Directory.GetFiles(Path.Combine(contentDirectory, "Shaders"), "*.fx", SearchOption.AllDirectories)
  .Where(path => !path.Replace('\\', '/').Contains("/GeneratedShaders/"))
  // Leftover Spine effects that no code loads; two of them use intrinsics ShadowDusk rejects.
  .Where(path => !Path.GetFileName(path).StartsWith("SpineEffect", StringComparison.Ordinal))
  .OrderBy(path => path, StringComparer.Ordinal).ToArray();
var compiler = new EffectCompiler();
int compiled = 0, failed = 0;
foreach (string source in sources)
{
  string relative = Path.ChangeExtension(Path.GetRelativePath(contentDirectory, source), ".mgfx");
  string output = Path.Combine(outputDirectory, relative);
  if (File.Exists(output) && File.GetLastWriteTimeUtc(output) > File.GetLastWriteTimeUtc(source)) continue;
  var result = compiler.Compile(File.ReadAllText(source), new CompilerOptions { Target = PlatformTarget.OpenGL });
  if (result.IsFailure)
  {
    failed++;
    foreach (var error in result.Error)
      if (error.Severity == ShaderErrorSeverity.Error)
        Console.Error.WriteLine($"[E] {Path.GetRelativePath(contentDirectory, source)}({error.Line},{error.Column}): {error.Code}: {error.Message}");
    continue;
  }
  Directory.CreateDirectory(Path.GetDirectoryName(output)!);
  File.WriteAllBytes(output, UseHighPrecision(result.Value.Data));
  compiled++;
}
Console.WriteLine($"Web shaders: {compiled} compiled, {sources.Length - compiled - failed} up to date, {failed} failed.");
return failed == 0 ? 0 : 1;


// The generated pixel shaders ask for medium precision, which desktop OpenGL ignores but
// WebGL honors: 16-bit floats turn scrolling texture coordinates and procedural noise into
// visible blocks. Ask for high precision instead. The replacement has the same length, so
// the lengths stored in the effect file stay valid.
static byte[] UseHighPrecision(byte[] effect)
{
  ReadOnlySpan<byte> medium = "precision mediump float;"u8, high = "precision highp   float;"u8;
  var bytes = effect.AsSpan();
  for (int at; (at = bytes.IndexOf(medium)) >= 0; bytes = bytes[(at + high.Length)..])
    high.CopyTo(bytes[at..]);
  return effect;
}
