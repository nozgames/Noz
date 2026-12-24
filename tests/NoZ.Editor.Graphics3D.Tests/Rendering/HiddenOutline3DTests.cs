//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The outline of things the scene may hide (HiddenOutline3D.cs; hidden_mask3d,
//  hidden_mask3d_skinned, hidden_outline3d, whole_tiles3d, whole_outline3d): the draw parameters
//  as the shaders and their Metal twins read them, the textures' bindings, the constants both
//  sides have, which outline tests depth, and the screen rectangle and depth terms the outline
//  is drawn with.
//

using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NoZ.Platform;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class HiddenOutline3DTests
{
    private const int HeaderBytes = 80;     // projection, time, pad (noz.hlsli)

    private static string Source(string file) =>
        File.ReadAllText(EngineFolder.File("assets/graphics3d/shader/" + file));

    [Theory]
    [InlineData("hidden_mask3d.hlsl", typeof(HiddenMask3DParams))]
    [InlineData("hidden_mask3d.metal", typeof(HiddenMask3DParams))]
    [InlineData("hidden_mask3d_skinned.hlsl", typeof(HiddenMask3DParams))]
    [InlineData("hidden_mask3d_skinned.metal", typeof(HiddenMask3DParams))]
    [InlineData("hidden_outline3d.hlsl", typeof(HiddenOutline3DParams))]
    [InlineData("hidden_outline3d.metal", typeof(HiddenOutline3DParams))]
    [InlineData("whole_outline3d.hlsl", typeof(HiddenOutline3DParams))]
    [InlineData("whole_outline3d.metal", typeof(HiddenOutline3DParams))]
    public void TheShadersDeclareTheParamsInOrder(string file, Type type)
    {
        var block = Regex.Match(Source(file), @"(?:cbuffer\s+globals[^{]*|struct\s+Globals\s*)\{(?<body>[^}]*)\}").Groups["body"].Value;
        var fields = new List<(string Name, int Offset)>();
        var offset = 0;
        foreach (var line in block.Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?<type>(?:packed_)?float\w*)\s+(?<name>\w+)\s*;");
            if (!m.Success) continue;
            if (offset >= HeaderBytes) fields.Add((m.Groups["name"].Value, offset));
            offset += m.Groups["type"].Value switch { "float4x4" => 64, "float4" => 16, "float3" or "packed_float3" => 12, _ => 4 };
        }
        var expected = type.GetFields().Select(f => (f.Name.ToLowerInvariant(), HeaderBytes + (int)Marshal.OffsetOf(type, f.Name))).OrderBy(f => f.Item2).ToList();
        Assert.Equal(expected, fields);
        Assert.Equal(HeaderBytes + Marshal.SizeOf(type), offset);
        Assert.Equal(0, Marshal.SizeOf(type) % 16);
    }

    [Theory]
    [InlineData("hidden_mask3d_skinned", 1, "joint_palette", "texture2d<float>")]
    [InlineData("hidden_outline3d", 1, "hidden_mask", "texture2d<uint>")]
    [InlineData("whole_tiles3d", 1, "hidden_mask", "texture2d<uint>")]
    [InlineData("whole_outline3d", 1, "hidden_mask", "texture2d<uint>")]
    [InlineData("whole_outline3d", 2, "whole_tiles", "texture2d<uint>")]
    public void TheTexturesAreAtTheSameBindingInBoth(string shader, int binding, string texture, string metalType)
    {
        Assert.Contains(Dxc.ParseBindings(Source(shader + ".hlsl")), b => b.Binding == binding && b.Name == texture);
        Assert.Matches(Regex.Escape(metalType) + $@"\s+\w+\s+\[\[texture\({binding}\)\]\]", Source(shader + ".metal"));
    }

    [Theory]
    [InlineData("hidden_outline3d.hlsl")]
    [InlineData("hidden_outline3d.metal")]
    [InlineData("whole_outline3d.hlsl")]
    [InlineData("whole_outline3d.metal")]
    public void TheWidestBandFitsTheShadersReach(string file) =>
        Assert.Matches($@"MaxReach\s*=\s*{(int)HiddenOutline3D.MaxWidthPixels}\s*;", Source(file));

    // The whole outline looks at the tiles of a pixel's corners a band away: at most the next one.
    [Theory]
    [InlineData("whole_tiles3d.hlsl")]
    [InlineData("whole_tiles3d.metal")]
    [InlineData("whole_outline3d.hlsl")]
    [InlineData("whole_outline3d.metal")]
    public void TheTilesAreTheSameSizeAndNoSmallerThanTheBand(string file)
    {
        Assert.Matches($@"TileSize\s*=\s*{HiddenOutline3D.TileSize}\s*;", Source(file));
        Assert.True(HiddenOutline3D.TileSize >= HiddenOutline3D.MaxWidthPixels);
    }

    // A shader's depth flag is what gives its draws a depth test, in both drivers: the hidden
    // outline has it turned round, the whole one must go over whatever is in front.
    [Theory]
    [InlineData("hidden_outline3d", true)]
    [InlineData("whole_outline3d", false)]
    [InlineData("whole_tiles3d", false)]
    public void OnlyTheHiddenOutlineTestsDepth(string shader, bool depth) =>
        Assert.Equal(depth, Regex.IsMatch(Source(shader + ".hlsl.meta"), @"(?m)^\s*depth\s*=\s*true"));

    private static Camera3D Camera(Vector3 at, float pitch, float yaw)
    {
        var rotation = Matrix4x4.CreateRotationX(pitch) * Matrix4x4.CreateRotationY(yaw);
        var camera = new Camera3D { Position = at, Target = at + Vector3.TransformNormal(-Vector3.UnitZ, rotation), FieldOfView = 1.3f };
        camera.Update(new Vector2Int(1920, 1080));
        return camera;
    }

    // The rectangle holds every point of the sphere that is in front of the camera, and the depth
    // of a point is the projection's.
    [Fact]
    public void TheRectangleHoldsTheSphereAndTheDepthIsTheProjections()
    {
        var random = new Random(7);
        float Next(float low, float high) => low + (high - low) * random.NextSingle();
        var sized = 0;
        for (var i = 0; i < 200; i++)
        {
            var camera = Camera(new Vector3(Next(-5, 5), Next(0, 5), Next(-5, 5)), Next(-0.6f, 0.6f), Next(-3, 3));
            var center = new Vector3(Next(-20, 20), Next(-3, 6), Next(-20, 20));
            var radius = Next(0.2f, 2.5f);
            var rect = HiddenOutline3D.ScreenRect(Vector3.Transform(center, camera.ViewMatrix), radius, camera.ProjectionMatrix);
            var terms = HiddenOutline3D.DepthTerms(camera.ProjectionMatrix);
            if (rect.Z - rect.X is > 0f and < 2f) sized++;
            for (var k = 0; k < 64; k++)
            {
                var direction = Vector3.Normalize(new Vector3(Next(-1, 1), Next(-1, 1), Next(-1, 1)) + new Vector3(1e-4f));
                var clip = Vector4.Transform(new Vector4(center + direction * radius, 1f), camera.ViewProjectionMatrix);
                if (clip.W <= 0.1f) continue;
                var (x, y) = (clip.X / clip.W, clip.Y / clip.W);
                Assert.Equal(clip.Z / clip.W, terms.X / clip.W + terms.Y, 3);
                if (MathF.Abs(x) > 1f || MathF.Abs(y) > 1f) continue;       // off the screen
                Assert.InRange(x, rect.X - 1e-3f, rect.Z + 1e-3f);
                Assert.InRange(y, rect.Y - 1e-3f, rect.W + 1e-3f);
            }
        }
        Assert.True(sized > 40, $"{sized} of 200 spheres had a rectangle smaller than the screen");
    }

    [Fact]
    public void ASphereBehindTheCameraCoversNothing()
    {
        var camera = Camera(Vector3.Zero, 0f, 0f);
        var rect = HiddenOutline3D.ScreenRect(new Vector3(0f, 0f, 5f), 1f, camera.ProjectionMatrix);
        Assert.True(rect.X > rect.Z);
        Assert.Equal(new Vector4(-1f, -1f, 1f, 1f), HiddenOutline3D.ScreenRect(new Vector3(0f, 0f, -0.5f), 1f, camera.ProjectionMatrix));
    }
}
