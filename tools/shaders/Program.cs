//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  shadercheck: every .hlsl under the working directory, or the folders named, has a .metal beside it that is its twin.
//
//  Anywhere: held against the .hlsl as text (ShaderTwin.cs): bindings, the bytes of the parameters, vertex inputs.
//  On a Mac also compiled, as the engine's driver does it (MetalGraphicsDriver.Shaders.cs): the source as the import
//  stores it, the same options, the same functions, with fast math (its default) and with safe (NOZ_METAL_SAFE_MATH). Then a pipeline of each vertex function with the fragment's, which
//  the driver makes at the first draw: only there Metal finds that what one hands over isn't what the other takes.
//  Not checked: that a twin does what its .hlsl does.
//
//  Exit code 1 when one failed. Warnings of the compiler are printed and fail nothing.
//

using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor;
using NoZ.Platform.Apple;
using NoZ.Platform.Metal;

var root = Environment.CurrentDirectory;
var folders = args.Length > 0 ? args.Select(a => Path.GetFullPath(a)).ToArray() : [root];
if (folders.FirstOrDefault(f => !Directory.Exists(f)) is { } none)
{
    Console.Error.WriteLine($"shadercheck: no folder {none}");
    return 2;
}
var device = OperatingSystem.IsMacOS() ? Metal.CreateSystemDefaultDevice() : 0;
if (OperatingSystem.IsMacOS() && device == 0)
{
    Console.Error.WriteLine("shadercheck: there is no Metal device here: no shader can be compiled.");
    return 1;
}
string[] built = ["bin", "obj", "artifacts", ".git", ".noz", "NoZ.D3D12"];      // the last: that driver's own, nothing for Metal
var shaders = folders.SelectMany(f => Directory.GetFiles(f, "*.hlsl", SearchOption.AllDirectories)
        .Where(s => !Path.GetRelativePath(f, s).Split('/', '\\').Any(built.Contains)))
    .Distinct().Order(StringComparer.Ordinal).ToArray();
var failed = 0;
foreach (var hlsl in shaders)
{
    var path = Path.ChangeExtension(Path.GetRelativePath(root, hlsl), Msl.Extension).Replace('\\', '/');
    var wrong = ShaderTwin.Check(hlsl);
    if (device != 0 && File.Exists(Msl.SourcePath(hlsl)))
    {
        // Both at once: each is a whole compile.
        var (fast, safe) = (Task.Run(() => Compiled(hlsl, fast: true)), Task.Run(() => Compiled(hlsl, fast: false)));
        Task.WaitAll(fast, safe);
        if (fast.Result.Fault is { } said) wrong.Add(said);
        if (safe.Result.Fault is { } other && other != fast.Result.Fault) wrong.Add($"with safe math: {other}");
        var warnings = string.Join('\n', new[] { fast.Result.Warnings, safe.Result.Warnings }.Where(w => w.Length > 0).Distinct());
        if (warnings.Length > 0) Console.WriteLine($"{path}: warnings\n{warnings}\n");
    }
    if (wrong.Count == 0) continue;
    failed++;
    Console.WriteLine($"{path}: FAILED\n  {string.Join("\n  ", wrong)}\n");
}
var how = device != 0 ? $"held against the .hlsl and compiled by {Metal.Name(device)}, with fast and with safe math" : "held against the .hlsl; compiled only on a Mac";
Console.WriteLine($"{(failed > 0 ? "Failed! " : "Passed! ")} - Failed: {failed}, Passed: {shaders.Length - failed}, Total: {shaders.Length} - .metal twins, {how}");
return failed > 0 ? 1 : 0;

(string? Fault, string Warnings) Compiled(string hlsl, bool fast)
{
    var library = Compile(Msl.Pack(hlsl), fast, out var said);
    if (library == 0)
    {
        // Once more with lines that say which file each piece is from, so that the errors name it.
        var placed = Compile(Encoding.UTF8.GetBytes(WithPlaces(Msl.SourcePath(hlsl), [])), fast, out var saidWhere);
        if (placed != 0) Metal.Release(placed);
        return (placed == 0 ? saidWhere : said, "");
    }

    // What the .hlsl writes is what the engine draws it into: colour, or the numbers of a selection or a mask.
    var target = Regex.IsMatch(Dxc.Preprocess(hlsl), @"\buint\s+fs_main\s*\(") ? Metal.PixelFormatR32Uint : Metal.PixelFormatRGBA16Float;
    var (vertex, instanced, fragment) = (Metal.NewFunction(library, "vs_main"), Metal.NewFunction(library, "vs_instanced"), Metal.NewFunction(library, "fs_main"));
    var wrong = new List<string>();
    if (vertex == 0 || fragment == 0) wrong.Add("It needs the functions vs_main and fs_main.");
    else
    {
        if (Pipeline(vertex, fragment, target) is { } first) wrong.Add($"vs_main with fs_main: {first}");
        if (instanced != 0 && Pipeline(instanced, fragment, target) is { } second) wrong.Add($"vs_instanced with fs_main: {second}");
    }
    foreach (var made in new[] { vertex, instanced, fragment, library })
        if (made != 0) Metal.Release(made);
    return (wrong.Count > 0 ? string.Join("\n  ", wrong) : null, said);
}

unsafe nint Compile(byte[] source, bool fast, out string said)
{
    var options = Metal.NewCompileOptions(fast);
    nint library;
    fixed (byte* text = (byte[])[.. source, 0]) library = Metal.NewLibrary(device, text, options, out said);
    Metal.Release(options);
    return library;
}

// As Dxc.Preprocess.
string WithPlaces(string file, HashSet<string> seen)
{
    if (!seen.Add(Path.GetFullPath(file))) return "";
    var name = Path.GetRelativePath(root, file);
    var lines = File.ReadAllText(file).ReplaceLineEndings("\n").Split('\n');
    for (var i = 0; i < lines.Length; i++)
        if (Regex.Match(lines[i], @"^\s*#\s*include\s+""([^""]+)""") is { Success: true } include)
            lines[i] = $"{WithPlaces(Path.Combine(Path.GetDirectoryName(file)!, include.Groups[1].Value), seen)}\n#line {i + 2} \"{name}\"";
    return $"#line 1 \"{name}\"\n{string.Join('\n', lines)}";
}

string? Pipeline(nint vertex, nint fragment, nuint target)
{
    // The vertex's inputs as the function declares them, all in one buffer: the draw's own layout isn't known here.
    var vertices = Metal.NewVertexDescriptor();
    var inputs = ObjC.Get(vertex, ObjC.Selector("vertexAttributes"));
    var count = inputs == 0 ? 0 : ObjC.Number(inputs, ObjC.Selector("count"));
    for (nuint i = 0; i < count; i++)
    {
        var input = ObjC.Get(inputs, ObjC.Selector("objectAtIndex:"), i);
        var type = ObjC.Number(input, ObjC.Selector("attributeType"));
        // MTLDataType: Float 3 to Float4 6, Int 29 to Int4 32, UInt 33 to UInt4 36. The engine's meshes know no unsigned ones.
        nuint? format = type switch
        {
            >= 3 and <= 6 => Metal.VertexFormatFloat + type - 3,
            >= 29 and <= 32 => Metal.VertexFormatInt + type - 29,
            >= 33 and <= 36 => Metal.VertexFormatInt + type - 33,
            _ => null,
        };
        if (format == null) return $"a vertex input of a type the engine has no format for (MTLDataType {type})";
        Metal.SetVertexAttribute(vertices, (int)ObjC.Number(input, ObjC.Selector("attributeIndex")), format.Value, (int)i * 16, 30);
    }
    if (count > 0) Metal.SetVertexLayout(vertices, 30, (int)count * 16, Metal.VertexStepFunctionPerVertex);

    var descriptor = Metal.NewRenderPipelineDescriptor();
    Metal.SetVertexFunction(descriptor, vertex);
    Metal.SetFragmentFunction(descriptor, fragment);
    Metal.SetVertexDescriptor(descriptor, vertices);
    Metal.SetPixelFormat(Metal.ColorAttachment(descriptor), target);
    Metal.SetDepthAttachmentPixelFormat(descriptor, Metal.PixelFormatDepth32Float);
    var pipeline = Metal.NewRenderPipelineState(device, descriptor, out var said);
    Metal.Release(vertices);
    Metal.Release(descriptor);
    if (pipeline == 0) return said;
    Metal.Release(pipeline);
    return null;
}
