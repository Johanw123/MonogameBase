using System.Text;
using System.Text.RegularExpressions;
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
// Effects whose pixel shaders write numbers, not colours, into float render targets.
string[] floatStateEffects = ["GpuParticles.fx"];
var compiler = new EffectCompiler();
// A change to this tool can change every output, not only a change to a source file.
DateTime toolTime = File.GetLastWriteTimeUtc(typeof(Program).Assembly.Location);
int compiled = 0, failed = 0;
foreach (string source in sources)
{
  string relative = Path.ChangeExtension(Path.GetRelativePath(contentDirectory, source), ".mgfx");
  string output = Path.Combine(outputDirectory, relative);
  if (File.Exists(output) && File.GetLastWriteTimeUtc(output) > File.GetLastWriteTimeUtc(source)
    && File.GetLastWriteTimeUtc(output) > toolTime) continue;
  var result = compiler.Compile(File.ReadAllText(source), new CompilerOptions { Target = PlatformTarget.OpenGL });
  if (result.IsFailure)
  {
    failed++;
    foreach (var error in result.Error)
      if (error.Severity == ShaderErrorSeverity.Error)
        Console.Error.WriteLine($"[E] {Path.GetRelativePath(contentDirectory, source)}({error.Line},{error.Column}): {error.Code}: {error.Message}");
    continue;
  }
  byte[] effect = UseHighPrecision(result.Value.Data);
  if (floatStateEffects.Contains(Path.GetFileName(source))) KeepFloatState(effect);
  Directory.CreateDirectory(Path.GetDirectoryName(output)!);
  File.WriteAllBytes(output, effect);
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

// MonoGame's WebGL2 backend declares the outputs of every pixel shader as medium precision,
// and a sampler is low precision unless the shader says otherwise. A GPU that honors this
// passes simulation state through 16-bit floats: positions lose their fractions and large
// values become infinite. Declare the outputs and samplers here instead, as high precision;
// the backend then adds no declarations of its own. Each shader keeps its length, so the
// lengths stored in the effect file stay valid.
static void KeepFloatState(byte[] effect)
{
  const string GeneratedHeader = "#ifdef GL_ES\nprecision highp   float;\nprecision mediump int;\n#endif\n";
  const string Header = "precision highp float;";
  ReadOnlySpan<byte> marker = "#ifdef GL_ES"u8;
  for (int at = 0, found; (found = effect.AsSpan(at).IndexOf(marker)) >= 0;)
  {
    // Every shader in the file is its length as a 32-bit integer, then its text.
    int start = at + found, length = BitConverter.ToInt32(effect, start - 4);
    at = start + length;
    string source = Encoding.ASCII.GetString(effect, start, length);
    if (!source.Contains("#define ps_oC", StringComparison.Ordinal)) continue; // A vertex shader.
    if (!source.StartsWith(GeneratedHeader, StringComparison.Ordinal))
      throw new InvalidOperationException("A pixel shader does not start with the expected precision lines.");
    source = Header + "\n" + source[GeneratedHeader.Length..];
    source = Regex.Replace(source, @"#define ps_oC0 gl_FragColor|#define ps_oC(\d) gl_FragData\[\1\]", match =>
    {
      string index = match.Groups[1].Success ? match.Groups[1].Value : "0";
      return $"layout(location={index}) out highp vec4 ps_oC{index};";
    });
    source = source.Replace("uniform sampler2D ", "uniform highp sampler2D ", StringComparison.Ordinal);
    if (source.Contains("gl_Frag", StringComparison.Ordinal) || source.Length > length)
      throw new InvalidOperationException("A pixel shader's outputs could not be declared in the space it has.");
    source = source.Insert(Header.Length, new string(' ', length - source.Length));
    Encoding.ASCII.GetBytes(source, effect.AsSpan(start, length));
  }
}
