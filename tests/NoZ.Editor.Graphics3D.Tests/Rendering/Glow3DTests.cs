//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The glow's picture (Glow3D.cs; glow3d): a mesh drawn in another scheme's colours gives its
//  light in those, by the same shift the lit draw has. Shade's eyes were blue with a red glow.
//

using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Glow3DTests
{
    private const int HeaderBytes = 80;     // projection, time, pad (noz.hlsli)

    private static string Source(string file) =>
        File.ReadAllText(EngineFolder.File(file));

    [Theory]
    [InlineData("hlsl", "surface")]
    [InlineData("metal", "globals.surface")]
    public void BothTwinsMoveTheColoursAndTakeTheShare(string twin, string surface)
    {
        var text = Source($"assets/graphics3d/shader/glow3d.{twin}");
        var block = Regex.Match(text, @"(?:cbuffer\s+globals[^{]*|struct\s+Globals\s*)\{(?<body>[^}]*)\}").Groups["body"].Value;
        var offset = 0;
        foreach (Match m in Regex.Matches(block, @"^\s*(?<type>(?:packed_)?float\w*)\s+(?<name>\w+)\s*;", RegexOptions.Multiline))
        {
            if (m.Groups["name"].Value == "surface") break;
            offset += m.Groups["type"].Value switch { "float4x4" => 64, "float4" => 16, "float3" or "packed_float3" => 12, _ => 4 };
        }
        Assert.Equal(HeaderBytes, offset);
        Assert.Contains($"output.uv = input.uv0 + float2(0.0, {surface}.x);", text);
        Assert.Contains($"rgb *= {surface}.y * ", text);
    }

    [Fact]
    public void ATexturedMeshHandsItsShiftOn()
    {
        Assert.Matches(@"Glow3D\.Add\([^;]*texture\.Filter, shift: shift, glow: glow\);", Source("src/NoZ.Graphics3D/Rendering/Shapes3D.cs"));
        Assert.Contains("SetDrawParameters(new Vector4(item.Shift, item.Glow, 0f, 0f))", Source("src/NoZ.Graphics3D/PostProcess/Glow3D.cs"));
    }
}
