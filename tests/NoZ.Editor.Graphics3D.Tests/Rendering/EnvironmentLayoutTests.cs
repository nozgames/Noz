//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level environment's constants (cbuffer environment in lighting3d.hlsli, struct
//  Environment in lighting3d.metali) mirror Environment3DConstants field for field, and the
//  characters' contact shadows (cbuffer capsules / struct Capsules) mirror CapsuleConstants:
//  the same size in bytes, the same last field (the materials, Materials3D.MaxSlots packed), and
//  CAPSULES_MAX = CapsuleShadows3D.MaxCapsules.
//  A float4 appended to the C# struct and not to a shader (or the other way) fails here
//  instead of reading zero or the wrong slot on screen.
//

using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class EnvironmentLayoutTests
{
    // The grey box's grid is the game's to space (Environment3D.GridAcross, GridUp): in every frame's constants, a level's
    // environment or none, and read from there by both shaders.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheGridsSpacingReachesTheShaders(bool level)
    {
        var environment = level ? LevelEnvironment.Defaults : default;
        environment.Enabled = level;
        Environment3D.Build(environment, Matrix4x4.Identity, Matrix4x4.Identity, default, 0f, out var c);
        Assert.Equal((Environment3D.DefaultGridAcross, Environment3D.DefaultGridUp), (c.Ssao.Y, c.Ssao.Z));
        foreach (var file in new[] { "hlsli", "metali" })
            Assert.Matches(@"float3 step = (E\.)?env_ssao_on\.y > 0\.0 \? (E\.)?env_ssao_on\.yzy : float3\(4\.0, 3\.0, 4\.0\);", File.ReadAllText(EngineFolder.File($"assets/engine/shader/lighting3d.{file}")));
    }

    [Fact]
    public void AProjectsConfigNamesTheGridAndTheReviewMarkers()
    {
        var plain = new EditorConfig(new PropertySet());
        Assert.Equal((Environment3D.DefaultGridAcross, Environment3D.DefaultGridUp), (plain.GridAcross, plain.GridUp));
        Assert.Equal((LevelReviewCamera.DefaultPrefix, LevelReviewCamera.DefaultPictureName), (plain.ReviewViews, plain.ReviewPicture));
        var own = new PropertySet();
        own.SetString("look", "grid_across", "2");
        own.SetString("look", "grid_up", "2.5");
        own.SetString("review", "views", "look_");
        own.SetString("review", "picture", "cover");
        var config = new EditorConfig(own);
        Assert.Equal((2f, 2.5f, "look_", "cover"), (config.GridAcross, config.GridUp, config.ReviewViews, config.ReviewPicture));
    }

    [Theory]
    [InlineData("assets/engine/shader/lighting3d.hlsli", @"cbuffer\s+environment[^{]*")]
    [InlineData("assets/engine/shader/lighting3d.metali", @"struct\s+Environment\s*")]
    public void EnvironmentMatchesTheStruct(string file, string head)
    {
        var fields = Fields(File.ReadAllText(EngineFolder.File(file)), head, out _);
        Assert.Equal(Marshal.SizeOf<Environment3DConstants>(), fields.Sum(f => f.Bytes));
        Assert.Equal("env_materials", fields[^1].Name);
        Assert.Equal(Materials3D.MaxSlots * 4, fields[^1].Bytes);
        Assert.Equal(Marshal.SizeOf<Environment3DConstants>() - Materials3D.MaxSlots * 4, (int)Marshal.OffsetOf<Environment3DConstants>(nameof(Environment3DConstants.Materials)));
    }

    [Theory]
    [InlineData("assets/engine/shader/lighting3d.hlsli", @"cbuffer\s+capsules[^{]*")]
    [InlineData("assets/engine/shader/lighting3d.metali", @"struct\s+Capsules\s*")]
    public void CapsulesMatchTheStruct(string file, string head)
    {
        var source = File.ReadAllText(EngineFolder.File(file));
        var max = Regex.Match(source, @"#define\s+CAPSULES_MAX\s+(\d+)");
        Assert.True(max.Success, $"{file}: no CAPSULES_MAX");
        Assert.Equal(CapsuleShadows3D.MaxCapsules, int.Parse(max.Groups[1].Value));
        Assert.Equal(CapsuleShadows3D.TilesX, int.Parse(Regex.Match(source, @"#define\s+CAPSULE_TILES_X\s+(\d+)").Groups[1].Value));
        Assert.Equal(CapsuleShadows3D.TilesY, int.Parse(Regex.Match(source, @"#define\s+CAPSULE_TILES_Y\s+(\d+)").Groups[1].Value));
        var fields = Fields(source, head, out _, CapsuleShadows3D.MaxCapsules, CapsuleShadows3D.Tiles);
        Assert.Equal(Marshal.SizeOf<CapsuleConstants>(), fields.Sum(f => f.Bytes));
    }

    private static List<(string Name, int Bytes)> Fields(string source, string head, out string body, int capsulesMax = 0, int tiles = 0)
    {
        var block = Regex.Match(source, head + @"\{(?<body>[^}]*)\}");
        Assert.True(block.Success, $"no block {head}");
        body = block.Groups["body"].Value;
        var fields = new List<(string, int)>();
        foreach (var line in body.Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?<type>float4x4|float4|uint4)\s+(?<name>\w+)\s*(?:\[(?<count>[\w\s\*/]+)\])?\s*;");
            if (!m.Success) continue;
            var size = m.Groups["type"].Value == "float4x4" ? 64 : 16;
            var count = 1;
            if (m.Groups["count"].Success)
            {
                var expr = m.Groups["count"].Value.Replace("CAPSULES_MAX", capsulesMax.ToString()).Replace("CAPSULE_TILES", tiles.ToString());
                var divide = expr.Split('/');
                count = divide[0].Split('*').Select(p => int.Parse(p.Trim())).Aggregate(1, (a, b) => a * b);
                if (divide.Length > 1) count /= int.Parse(divide[1].Trim());
            }
            fields.Add((m.Groups["name"].Value, size * count));
        }
        return fields;
    }
}
