//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The lit 3D shaders' draw parameters (cbuffer globals in each .hlsl, struct Globals in its
//  .metal twin) mirror Lit3DParams / TexturedLit3DParams /
//  SkinnedLit3DParams (Shapes3D.cs) field for field after the
//  globals header (projection, time, pad: 80 bytes). A field added to Lit3DParams but not to a
//  shader that reads past it moves everything after it: lit3d_skinned read `skin` (its palette
//  row) where Lit3DParams.Surface now is, so every skinned draw of a frame took the first one's
//  joints (a first-person rifle drawn after the arms turned 180 degrees about its grip). Each
//  field a shader declares must sit at the offset of the C# field with the same name
//  (snake_case <-> PascalCase); a shader may stop early (lit3d_textured reads no `surface`).
//

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Lit3DParamsLayoutTests
{
    private const int HeaderBytes = 80;     // projection (64), time (4), globals_pad (12)

    [Theory]
    [InlineData("assets/engine/shader/lit3d.hlsl")]
    [InlineData("assets/engine/shader/lit3d.metal")]
    [InlineData("assets/graphics3d/shader/lit3d_textured.hlsl")]
    [InlineData("assets/graphics3d/shader/lit3d_textured.metal")]
    [InlineData("assets/graphics3d/shader/lit3d_skinned.hlsl")]
    [InlineData("assets/graphics3d/shader/lit3d_skinned.metal")]
    public void ShaderParamsMatchTheStruct(string relativePath)
    {
        var fields = Fields(File.ReadAllText(EngineFolder.File(relativePath)));
        Assert.True(fields.Count > 0, $"{relativePath}: no cbuffer globals / struct Globals found");

        var offset = 0;
        var past = false;
        foreach (var (type, name) in fields)
        {
            if (name == "normal_to_world")
            {
                Assert.Equal(HeaderBytes, offset);
                past = true;
            }
            if (past)
            {
                var expected = HeaderBytes + StructOffset(name, relativePath);
                Assert.True(expected == offset, $"{relativePath}: `{name}` is at byte {offset}, the struct's field at {expected}");
            }
            offset += Size(type, relativePath, name);
        }
        Assert.True(past, $"{relativePath}: no normal_to_world");
    }

    [Fact]
    public void SkinnedShaderReadsTheRowAfterTheWholeLitParams()
    {
        var hlsl = Fields(File.ReadAllText(EngineFolder.File("assets/graphics3d/shader/lit3d_skinned.hlsl")));
        Assert.Equal(["skin", "shine", "rim_from"], hlsl[^3..].Select(f => f.Name));
        Assert.Equal(Marshal.SizeOf<Lit3DParams>(), (int)Marshal.OffsetOf<SkinnedLit3DParams>(nameof(SkinnedLit3DParams.Skin)));
        Assert.Equal(Marshal.SizeOf<Lit3DParams>(), (int)Marshal.OffsetOf<TexturedLit3DParams>(nameof(TexturedLit3DParams.Shine)));
    }

    // The C# field's offset in the shader's struct: Lit3DParams first, then lit3d_skinned's Skin,
    // Shine and RimFrom (SkinnedLit3DParams), lit3d_textured's Shine and RimFrom (TexturedLit3DParams).
    private static int StructOffset(string snake, string file)
    {
        var pascal = string.Concat(snake.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        if (file.Contains("lit3d_skinned") && (pascal is nameof(SkinnedLit3DParams.Skin) or nameof(SkinnedLit3DParams.Shine) or nameof(SkinnedLit3DParams.RimFrom)))
            return (int)Marshal.OffsetOf<SkinnedLit3DParams>(pascal);
        if (file.Contains("lit3d_textured") && pascal is nameof(TexturedLit3DParams.Shine) or nameof(TexturedLit3DParams.RimFrom))
            return (int)Marshal.OffsetOf<TexturedLit3DParams>(pascal);
        if (typeof(Lit3DParams).GetField(pascal) == null)
            Assert.Fail($"{file}: `{snake}` has no field {pascal} in Lit3DParams");
        return (int)Marshal.OffsetOf<Lit3DParams>(pascal);
    }

    private static int Size(string type, string file, string name) => type switch
    {
        "float4x4" => 64,
        "float4" => 16,
        "float3" or "packed_float3" => 12,
        "float" => 4,
        _ => throw new InvalidOperationException($"{file}: `{name}` has a type this test doesn't size: {type}"),
    };

    private static List<(string Type, string Name)> Fields(string source)
    {
        var block = Regex.Match(source, @"(?:cbuffer\s+globals[^{]*|struct\s+Globals\s*)\{(?<body>[^}]*)\}");
        var fields = new List<(string, string)>();
        if (!block.Success) return fields;
        foreach (var line in block.Groups["body"].Value.Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?<type>(?:packed_)?float\w*)\s+(?<name>\w+)\s*;");
            if (m.Success) fields.Add((m.Groups["type"].Value, m.Groups["name"].Value));
        }
        return fields;
    }
}
