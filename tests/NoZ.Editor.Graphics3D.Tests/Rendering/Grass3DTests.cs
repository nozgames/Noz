//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Grass3D: its draw parameters, which both shader twins must declare field for field.
//

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Grass3DTests
{
    private const int HeaderBytes = 80;     // projection (64), time (4), globals_pad (12)

    [Theory]
    [InlineData("assets/graphics3d/shader/grass3d.hlsl")]
    [InlineData("assets/graphics3d/shader/grass3d.metal")]
    public void TheShadersDeclareTheParamsInOrder(string file)
    {
        var source = File.ReadAllText(EngineFolder.File(file));
        Assert.Matches(@"GRASS_WALLS\s*=?\s*" + Grass3D.MaxWalls + @"\b", source);
        Assert.Matches(@"GRASS_PRESSED\s*=?\s*" + Grass3D.MaxPressed + @"\b", source);
        var block = Regex.Match(source, @"(?:cbuffer\s+globals[^{]*|struct\s+Globals\s*)\{(?<body>[^}]*)\}").Groups["body"].Value;
        var fields = typeof(GrassParams3D).GetFields().ToDictionary(f => f.Name, f => (int)Marshal.OffsetOf<GrassParams3D>(f.Name));
        var offset = 0;
        var seen = 0;
        foreach (var line in block.Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?<type>(?:packed_)?float\w*)\s+(?<name>\w+)(?:\[(?<array>\w+)\])?\s*;");
            if (!m.Success) continue;
            var name = m.Groups["name"].Value;
            var field = string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            if (fields.TryGetValue(field, out var at))
            {
                Assert.Equal((name, HeaderBytes + at), (name, offset));
                seen++;
            }
            var size = m.Groups["type"].Value switch { "float4x4" => 64, "float4" => 16, "float3" or "packed_float3" => 12, _ => 4 };
            offset += size * (m.Groups["array"].Value switch { "GRASS_WALLS" => Grass3D.MaxWalls, "GRASS_PRESSED" => Grass3D.MaxPressed, _ => 1 });
        }
        Assert.Equal(fields.Count, seen);
        Assert.Equal(HeaderBytes + Marshal.SizeOf<GrassParams3D>(), offset);
    }
}
