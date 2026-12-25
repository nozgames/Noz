//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The selection outline's shader (outline3d, Outline3D.cs): its integer mask binding is read
//  from NOZ_TEXTURE2D_UINT as a texture loaded, not sampled; the Metal twin names the same
//  binding; the draw parameters keep the layout the shaders read after the globals. A binding
//  declaration the importer doesn't know is an error, and an outline3d asset without the mask's
//  binding is refused: one exported by an importer before NOZ_TEXTURE2D_UINT had none, so its
//  draw read whatever texture that binding last held (the user's kit outlined the workspace's
//  names). Every imported shader's binding table is the one its source declares now.
//

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class OutlineShaderTests
{
    private static string ShaderFolder() => Path.Combine(EngineFolder.Path, "assets", "graphics3d", "shader");

    [Fact]
    public void AnUnknownBindingDeclarationIsAnError()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Dxc.ParseBindings("NOZ_UNIFORM(globals, 0)\nNOZ_TEXTURE3D(volume, 1)\n"));
        Assert.Contains("NOZ_TEXTURE3D(volume, 1)", error.Message);
        // The macros' own definitions (a letter for the binding) are not declarations.
        Assert.Single(Dxc.ParseBindings("#define NOZ_TEXTURE2D_UINT(name, b) Texture2D<uint> name()\nNOZ_UNIFORM(globals, 0)\n"));
    }

    [Fact]
    public void AnOutlineShaderWithoutItsMaskBindingIsRefused()
    {
        var source = File.ReadAllText(Path.Combine(ShaderFolder(), "outline3d.hlsl"));
        Assert.True(Outline3D.HasMaskBinding(Dxc.ParseBindings(source)));
        // What the importer before NOZ_TEXTURE2D_UINT wrote for outline3d: the globals alone.
        Assert.False(Outline3D.HasMaskBinding([new ShaderBinding { Binding = 0, Type = ShaderBindingType.UniformBuffer, Name = "globals" }]));
        Assert.False(Outline3D.HasMaskBinding([new ShaderBinding { Binding = 1, Type = ShaderBindingType.Texture2D, Name = "outline_mask" }]));
    }

    // Every shader imported into this checkout's artifacts/assets has the binding table its
    // source declares now (with its includes, comments left out, as ShaderDocument reads it).
    // An asset exported by an older importer (version 5 and before: exported again by the next
    // import) or from an older source fails here. Without imported assets there is nothing to check.
    [Fact]
    public void ImportedShadersHaveTheirSourcesBindings()
    {
        if (EngineFolder.Game is not { } root) return;
        var output = Path.Combine(root, "artifacts", "assets", "shader");
        if (!Directory.Exists(output)) return;
        string[] sources =
        [
            Path.Combine(EngineFolder.Path, "assets", "engine", "shader"),
            ShaderFolder(),
            Path.Combine(root, "assets", "shader"),
        ];
        var checkedCount = 0;
        foreach (var asset in Directory.GetFiles(output))
        {
            var name = Path.GetFileName(asset);
            var source = sources.Select(folder => Path.Combine(folder, name + ".hlsl")).FirstOrDefault(File.Exists);
            if (source == null) continue;
            var text = Regex.Replace(Dxc.Preprocess(source), @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);
            var expected = Dxc.ParseBindings(text).Select(b => $"{b.Binding} {b.Type} {b.Name}").ToList();
            Assert.Equal(expected, ReadBindings(asset).Select(b => $"{b.Binding} {b.Type} {b.Name}").ToList());
            checkedCount++;
        }
        Assert.True(checkedCount > 0, $"no shader in {output} has a source");
    }

    // A shader asset's binding table: after the header (signature, type, version, flags) the
    // compiled code, the flags, then the bindings (Shader.Load).
    private static List<ShaderBinding> ReadBindings(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        reader.ReadBytes(12);
        reader.ReadBytes((int)reader.ReadUInt32());
        reader.ReadByte();
        var count = reader.ReadByte();
        var bindings = new List<ShaderBinding>(count);
        for (var i = 0; i < count; i++)
            bindings.Add(new ShaderBinding { Binding = reader.ReadByte(), Type = (ShaderBindingType)reader.ReadByte(), Name = reader.ReadString() });
        return bindings;
    }

    [Fact]
    public void AnIntegerTextureIsAnUnfilterableBinding()
    {
        var bindings = Dxc.ParseBindings("NOZ_UNIFORM(globals, 0)\nNOZ_TEXTURE2D_UINT(outline_mask, 1)\nNOZ_TEXTURE2D(color, 2)\n");
        Assert.Equal(3, bindings.Count);
        Assert.Equal(ShaderBindingType.Texture2DUnfilterable, bindings[1].Type);
        Assert.Equal("outline_mask", bindings[1].Name);
        Assert.Equal(ShaderBindingType.Texture2D, bindings[2].Type);
    }

    [Fact]
    public void TheOutlineShaderAndItsTwinNameTheMaskAtBindingOne()
    {
        var hlsl = File.ReadAllText(Path.Combine(ShaderFolder(), "outline3d.hlsl"));
        var metal = File.ReadAllText(Path.Combine(ShaderFolder(), "outline3d.metal"));
        var bindings = Dxc.ParseBindings(hlsl);
        Assert.Contains(bindings, b => b.Binding == 1 && b.Type == ShaderBindingType.Texture2DUnfilterable);
        Assert.Contains("texture2d<uint> outline_mask [[texture(1)]]", metal);
        // The draw parameters follow the globals' 80 bytes: the mask's size, two colours.
        Assert.Equal(48, Marshal.SizeOf<OutlineParams3D>());
        Assert.Contains("float4 mask_size;           // byte 80", hlsl);
        Assert.Contains("float4 mask_size;           // byte 80", metal);
    }

    // A lit shader that hands the occlusion only the pixel (what games' own once did) is refused, aloud:
    // it would take whatever texel is nearest and show steps along outlines.
    [Fact]
    public void TheOcclusionAskedWithThePixelAloneDoesNotCompile()
    {
        if (!OperatingSystem.IsWindows()) return;       // the compiler is DXC
        var engine = Path.Combine(EngineFolder.Path, "assets", "engine", "shader");
        var source = Regex.Replace(File.ReadAllText(Path.Combine(engine, "lit3d.hlsl")), "#include \"([^\"]+)\"",
            m => $"#include \"{Path.GetFullPath(Path.Combine(engine, m.Groups[1].Value)).Replace('\\', '/')}\"");
        Assert.Contains("env_ssao(input.position)", source);
        var folder = Directory.CreateTempSubdirectory("noz-ssao").FullName;
        try
        {
            var file = Path.Combine(folder, "own.hlsl");
            File.WriteAllText(file, source);
            Assert.NotEmpty(Dxc.CompileContainer(file));
            File.WriteAllText(file, source.Replace("env_ssao(input.position)", "env_ssao(input.position.xy)"));
            var error = Assert.ThrowsAny<Exception>(() => Dxc.CompileContainer(file));
            Assert.Contains("env_ssao", error.Message);
        }
        finally { Directory.Delete(folder, true); }
        // The twin has the one form too.
        Assert.Single(Regex.Matches(File.ReadAllText(Path.Combine(engine, "lighting3d.metali")), @"static float env_ssao\("));
    }
}
