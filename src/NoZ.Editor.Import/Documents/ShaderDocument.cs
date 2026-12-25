//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.RegularExpressions;

namespace NoZ.Editor;

// A shader is an .hlsl file (Shader Model 6.6, see noz.hlsli) with a hand-written .metal
// beside it (Msl). Its export compiles the HLSL with DXC to the D3D12 driver's DXIL container
// and writes the shader asset: that code, the flags from its .meta, the binding list from its
// NOZ_* declarations, its vertex input hash, and the .metal source for the Metal driver. The
// bindings and the vertex hash are read from the HLSL's text, not from DXC, so an import with
// no DXC (a Mac's: Dxc.Available) writes the same asset with an empty code, which is all the
// Metal driver needs.
//
// In the editor the compile runs on a worker (IBackgroundImportDocument): a stale shader at
// startup or a saved edit doesn't hold the editor thread, and the asset reloads when the new
// one is written. A headless import compiles in Export, on its own thread, the same bytes.
public class ShaderDocument : Document, IBackgroundImportDocument
{
    public const string Extension = ".hlsl";
    public const string IncludeExtension = ".hlsli";

    public bool Blend { get; set; }
    public bool Depth { get; set; }
    public bool DepthLess { get; set; }
    public bool DepthReadOnly { get; set; }
    public bool Postprocess { get; set; }
    public bool PremultipliedAlpha { get; set; }

    public static void RegisterDef()
    {
        DocumentDef<ShaderDocument>.Register(new DocumentDef
        {
            Type = AssetType.Shader,
            Name = "Shader",
            Extensions = [Extension],
            // The .hlsli files a shader includes, its .metal and the .metali files that
            // includes are part of its export, so a change to one re-exports the shaders
            // that use it.
            IncludeExtensions = [IncludeExtension, Msl.Extension, Msl.IncludeExtension],
            Factory = _ => new ShaderDocument()
        });
    }

    public override void LoadMetadata(PropertySet meta)
    {
        Blend = meta.GetBool("shader", "blend", false);
        Depth = meta.GetBool("shader", "depth", false);
        DepthLess = meta.GetBool("shader", "depth_less", false);
        DepthReadOnly = meta.GetBool("shader", "depth_read_only", false);
        Postprocess = meta.GetBool("shader", "postproc", false);
        PremultipliedAlpha = meta.GetBool("shader", "premultiplied", false);
    }

    public override void SaveMetadata(PropertySet meta)
    {
        if (Blend) meta.SetBool("shader", "blend", true);
        if (Depth) meta.SetBool("shader", "depth", true);
        if (DepthLess) meta.SetBool("shader", "depth_less", true);
        if (DepthReadOnly) meta.SetBool("shader", "depth_read_only", true);
        if (Postprocess) meta.SetBool("shader", "postproc", true);
        if (PremultipliedAlpha) meta.SetBool("shader", "premultiplied", true);
    }

    public override DateTime SourceWriteTimeUtc => SourceFiles(Path).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();

    // All a shader is made of: its .hlsl and .metal and everything they include, as far as it is there.
    public static IReadOnlyCollection<string> SourceFiles(string path)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Collect(path, files);
        Collect(Msl.SourcePath(path), files);
        return files;
    }

    private static void Collect(string path, HashSet<string> files)
    {
        var full = System.IO.Path.GetFullPath(path);
        if (!File.Exists(full) || !files.Add(full))
            return;

        var dir = System.IO.Path.GetDirectoryName(full)!;
        foreach (Match match in Regex.Matches(File.ReadAllText(full), @"^\s*#\s*include\s+""([^""]+)""", RegexOptions.Multiline))
            Collect(System.IO.Path.Combine(dir, match.Groups[1].Value), files);
    }

    // An asset with no DXIL (imported where DXC isn't, a Mac) is exported again where it is.
    public override bool IsExportIncomplete(string targetPath) =>
        Dxc.Available && File.Exists(targetPath) && !HasDxil(targetPath);

    // The asset's code is there: its length (after the 12-byte asset header) is not zero.
    public static bool HasDxil(string assetPath)
    {
        try
        {
            using var stream = File.OpenRead(assetPath);
            Span<byte> head = stackalloc byte[16];
            return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length &&
                   BitConverter.ToUInt32(head[12..]) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public override void Export(string outputPath, PropertySet meta) => Write(outputPath, meta, Compile(Path));

    public bool BackgroundImportEnabled => true;

    // Loading reads nothing the export writes, so the document is ready as it is; the export
    // queue decides whether the asset is stale.
    public bool TryLoadCached()
    {
        Load();
        return true;
    }

    public Task<BackgroundImportResult> PrepareExportAsync(CancellationToken cancellationToken)
    {
        var path = Path;
        return BackgroundImportResult.PrepareAsync(() =>
        {
            var compiled = Compile(path);
            return (outputPath, meta) => Write(outputPath, meta, compiled);
        }, cancellationToken);
    }

    public void ReportImportError(Exception error) { }

    private sealed record Compiled(List<ShaderBinding> Bindings, uint VertexHash, byte[] Code, byte[] Msl);

    // Everything the asset holds but the .meta's flags; any thread. Bindings and the vertex
    // input come from the source with its includes inlined and comments out, so a variant that
    // is a #define and an #include of another .hlsl (lit3d_textured_dissolve.hlsl) gets that
    // shader's declarations; .hlsli files only mention bindings in comments.
    private static Compiled Compile(string path)
    {
        var source = StripComments(Dxc.Preprocess(path));
        if (File.Exists(Msl.SourcePath(path)))
            foreach (var wrong in ShaderTwin.Check(path)) Log.Warning($"Shader {System.IO.Path.GetFileName(Msl.SourcePath(path))} is no twin of its .hlsl: {wrong}.");
        return new Compiled(Dxc.ParseBindings(source), Dxc.ComputeVertexInputHash(source), Dxc.CompileContainer(path), Msl.Pack(path));
    }

    private static string StripComments(string source) =>
        Regex.Replace(source, @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);

    private void Write(string outputPath, PropertySet meta, Compiled compiled)
    {
        var flags = GetShaderFlags(meta);
        using var writer = new BinaryWriter(File.Create(outputPath));
        writer.WriteAssetHeader(AssetType.Shader, Shader.Version);
        writer.Write((uint)compiled.Code.Length);
        writer.Write(compiled.Code);
        writer.Write((byte)flags);
        writer.Write((byte)compiled.Bindings.Count);
        foreach (var binding in compiled.Bindings)
        {
            writer.Write((byte)binding.Binding);
            writer.Write((byte)binding.Type);
            writer.Write(binding.Name);
        }
        writer.Write(compiled.VertexHash);
        writer.Write((uint)compiled.Msl.Length);
        writer.Write(compiled.Msl);
    }

    private ShaderFlags GetShaderFlags(PropertySet meta)
    {
        var flags = ShaderFlags.None;
        if (meta.GetBool("shader", "blend", Blend)) flags |= ShaderFlags.Blend;
        if (meta.GetBool("shader", "depth", Depth)) flags |= ShaderFlags.Depth;
        if (meta.GetBool("shader", "depth_less", DepthLess)) flags |= ShaderFlags.DepthLess;
        if (meta.GetBool("shader", "depth_read_only", DepthReadOnly)) flags |= ShaderFlags.DepthReadOnly;
        if (meta.GetBool("shader", "premultiplied", PremultipliedAlpha)) flags |= ShaderFlags.PremultipliedAlpha;
        return flags;
    }
}
