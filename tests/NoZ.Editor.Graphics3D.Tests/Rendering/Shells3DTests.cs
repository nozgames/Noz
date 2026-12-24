//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shells3D: the shell built from a mesh (welded, smooth, broken into shards) and its draw
//  parameters, which both shader twins must declare field for field.
//

using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Shells3DTests
{
    private const int HeaderBytes = 80;     // projection (64), time (4), globals_pad (12)

    // A cube of n x n quads a side, every face with its own vertices (hard edges).
    private static (SkinnedVertex3D[] Vertices, uint[] Indices) Cube(int n)
    {
        var vertices = new List<SkinnedVertex3D>();
        var indices = new List<uint>();
        foreach (var normal in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var u = Vector3.Cross(normal, MathF.Abs(normal.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY);
            var v = Vector3.Cross(normal, u);
            for (var y = 0; y < n; y++)
                for (var x = 0; x < n; x++)
                {
                    var first = (uint)vertices.Count;
                    for (var k = 0; k < 4; k++)
                    {
                        var a = (x + (k is 1 or 2 ? 1 : 0)) * 2f / n - 1f;
                        var b = (y + (k is 2 or 3 ? 1 : 0)) * 2f / n - 1f;
                        vertices.Add(new SkinnedVertex3D(normal + u * a + v * b, normal, default, default, 3, 0, 0, 0, Vector4.UnitX));
                    }
                    indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
                }
        }
        return ([.. vertices], [.. indices]);
    }

    [Fact]
    public void TheShellKeepsTheSurfaceAndRoundsItsHardEdges()
    {
        var (source, triangles) = Cube(4);
        Shells3D.Build(source, triangles, 1, out var vertices, out var indices);
        Assert.Equal(triangles.Length, indices.Length);
        Assert.Equal(6 * 4 * 4 + 2, vertices.Length);       // one vertex a point: nothing left split
        for (var i = 0; i < indices.Length; i++)
            Assert.Equal(source[triangles[i]].Position, vertices[indices[i]].Position);
        foreach (var v in vertices)
        {
            Assert.Equal(1f, v.Normal.Length(), 3);
            Assert.True(Vector3.Dot(v.Normal, Vector3.Normalize(v.Position)) > 0.75f, $"{v.Position}: {v.Normal}");
            Assert.Equal(3, v.Joint0);
        }
        var corner = vertices.First(v => Vector3.Distance(v.Position, Vector3.One) < 1e-4f);
        Assert.True(Vector3.Dot(corner.Normal, Vector3.Normalize(Vector3.One)) > 0.9f);
    }

    [Fact]
    public void EachTriangleBelongsToOneShardAndTheShardsAreSpread()
    {
        var (source, triangles) = Cube(6);
        Shells3D.Build(source, triangles, 24, out var vertices, out var indices);
        var sizes = new Dictionary<Vector4, int>();
        for (var t = 0; t < indices.Length; t += 3)
        {
            var shard = vertices[indices[t]].Shard;
            Assert.Equal(shard, vertices[indices[t + 1]].Shard);
            Assert.Equal(shard, vertices[indices[t + 2]].Shard);
            Assert.InRange(shard.W, 0f, 1f);
            sizes[shard] = sizes.GetValueOrDefault(shard) + 1;
        }
        Assert.Equal(24, sizes.Count);
        var even = triangles.Length / 3 / 24;
        Assert.True(sizes.Values.Max() <= even * 3, $"the biggest shard has {sizes.Values.Max()} of {triangles.Length / 3} triangles");

        Shells3D.Build(source, triangles, 24, out var again, out var againIndices);
        Assert.Equal(indices, againIndices);
        Assert.Equal(vertices, again);
    }

    [Theory]
    [InlineData("assets/graphics3d/shader/shell3d.hlsl")]
    [InlineData("assets/graphics3d/shader/shell3d.metal")]
    public void TheShadersDeclareTheParamsInOrder(string file)
    {
        var source = File.ReadAllText(EngineFolder.File(file));
        Assert.Matches(@"SHELL_MAX_HITS\s*=?\s*" + Shells3D.MaxHits, source);
        var block = Regex.Match(source, @"(?:cbuffer\s+globals[^{]*|struct\s+Globals\s*)\{(?<body>[^}]*)\}").Groups["body"].Value;
        var offset = 0;
        var seen = 0;
        foreach (var line in block.Split('\n'))
        {
            var m = Regex.Match(line, @"^\s*(?<type>(?:packed_)?float\w*)\s+(?<name>\w+)(?<array>\[\w+\])?\s*;");
            if (!m.Success) continue;
            var name = m.Groups["name"].Value;
            if (name == "model" || name.StartsWith("shell_"))
            {
                var field = string.Concat(name.Replace("shell_", "").Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
                Assert.Equal((name, HeaderBytes + (int)Marshal.OffsetOf<Shell3DParams>(field)), (name, offset));
                seen++;
            }
            var size = m.Groups["type"].Value switch { "float4x4" => 64, "float4" => 16, "float3" or "packed_float3" => 12, _ => 4 };
            offset += m.Groups["array"].Success ? size * Shells3D.MaxHits : size;
        }
        Assert.Equal(typeof(Shell3DParams).GetFields().Length, seen);
        Assert.Equal(HeaderBytes + Marshal.SizeOf<Shell3DParams>(), offset);
    }
}
