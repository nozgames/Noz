//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelImportTests
{
    // `noshadow` / `noshot` (a part's flag, or a name prefix / property): drawn, but casting no
    // shadow / stopping no shot, each by itself.
    [Fact]
    public void ShadowAndShotFlags()
    {
        Assert.True(LevelBuilder.CastsNoShadow("grass_a@grass_a_01", new Dictionary<string, string> { ["noshadow"] = "1" }));
        Assert.True(LevelBuilder.CastsNoShadow("noshadow_tuft", new Dictionary<string, string>()));
        Assert.True(LevelBuilder.CastsNoShadow("noshadow.003", new Dictionary<string, string>()));
        Assert.False(LevelBuilder.CastsNoShadow("noshadowy", new Dictionary<string, string>()));
        Assert.False(LevelBuilder.CastsNoShadow("wall", new Dictionary<string, string> { ["noshadow"] = "0" }));
        Assert.True(LevelBuilder.StopsNoShots("ivy@wall_01", new Dictionary<string, string> { ["noshot"] = "true" }));
        Assert.False(LevelBuilder.StopsNoShots("floor", new Dictionary<string, string> { ["noshadow"] = "true" }));
        Assert.False(LevelBuilder.StopsNoShots("wall", new Dictionary<string, string> { ["noshot"] = "false" }));
    }

    [Fact]
    public void Level3D_RoundTrips()
    {
        var vertices = new[]
        {
            new MeshVertex3D(new Vector3(0, 0, 0), Vector3.UnitY, default, default, new Vector4(1, 0, 0, 1)),
            new MeshVertex3D(new Vector3(1, 0, 0), Vector3.UnitY, default, default, new Vector4(0, 1, 0, 1)),
            new MeshVertex3D(new Vector3(0, 0, -1), Vector3.UnitY, default, default, new Vector4(0, 0, 1, 1)),
        };
        var part = new LevelCollisionPart { Kind = LevelCollisionKind.Clip, Positions = [new(0, 0, 0), new(1, 0, 0), new(0, 0, -1)], Indices = [0, 1, 2] };
        var marker = new LevelMarker
        {
            Name = "door_a", EmptyType = "CUBE", Position = new Vector3(1, 2, 3),
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), HalfExtents = new Vector3(1.5f, 1.75f, 0.25f),
            Properties = "locked=1",
        };
        using var stream = new MemoryStream();
        Level3D.Write(stream, vertices, [0u, 1u, 2u], [part], [marker], new Vector3(0, 0, -1), new Vector3(1, 0, 0));
        stream.Position = 0;
        var level = Level3D.Read(stream, "roundtrip");

        Assert.Equal(1, level.RenderTriangleCount);
        Assert.Equal(new Vector4(0, 1, 0, 1), level.Vertices[1].Color0);
        Assert.Single(level.Collision);
        Assert.Equal(LevelCollisionKind.Clip, level.Collision[0].Kind);
        Assert.Equal(1, level.CollisionTriangleCount);
        var m = Assert.Single(level.Markers);
        Assert.Equal("door_a", m.Name);
        Assert.Equal(90f, m.Yaw, 3);
        Assert.Equal("1", m.GetProperty("locked"));
        Assert.Null(m.GetProperty("missing"));
        // A door turned 90 degrees: its box's long side runs along Z.
        m.GetBounds(out var min, out var max);
        AssertNear(new Vector3(1 - 0.25f, 0.25f, 3 - 1.5f), min);
        AssertNear(new Vector3(1 + 0.25f, 3.75f, 3 + 1.5f), max);
        Assert.False(level.HasRenderMesh);
        Assert.Equal(3, level.ShadowIndexCount);   // everything casts by default
    }

    [Fact]
    public void ShadowChunks_RoundTrip()
    {
        var vertices = new[]
        {
            new MeshVertex3D(Vector3.Zero, Vector3.UnitY, default, default, Vector4.One),
            new MeshVertex3D(Vector3.UnitX, Vector3.UnitY, default, default, Vector4.One),
            new MeshVertex3D(-Vector3.UnitZ, Vector3.UnitY, default, default, Vector4.One),
        };
        LevelShadowChunk[] chunks = [new LevelShadowChunk { FirstIndex = 0, IndexCount = 3, BoundsMin = new Vector3(0, 0, -1), BoundsMax = new Vector3(1, 0, 0) }];
        using var stream = new MemoryStream();
        Level3D.Write(stream, vertices, [0u, 1u, 2u, 0u, 2u, 1u], [], [], Vector3.Zero, Vector3.One, default, null, chunks);
        stream.Position = 0;
        var level = Level3D.Read(stream, "noshadow");
        Assert.Equal(2, level.RenderTriangleCount);
        Assert.Equal(3, level.ShadowIndexCount);      // the second triangle casts no shadow
        var c = Assert.Single(level.ShadowChunks);
        Assert.Equal(new Vector3(1, 0, 0), c.BoundsMax);
        // Chunks must tile the indices from 0 in whole triangles.
        Assert.Throws<InvalidDataException>(() => Level3D.Write(new MemoryStream(), vertices, [0u, 1u, 2u], [], [], Vector3.Zero, Vector3.One, default, null,
            [new LevelShadowChunk { FirstIndex = 3, IndexCount = 3 }]));
        Assert.Throws<InvalidDataException>(() => Level3D.Write(new MemoryStream(), vertices, [0u, 1u, 2u], [], [], Vector3.Zero, Vector3.One, default, null,
            [new LevelShadowChunk { FirstIndex = 0, IndexCount = 2 }]));
    }

    [Fact]
    public void LiveShadowCasters_RoundTripAfterTheStaticOnes()
    {
        // A static triangle, a live one, one that casts nothing.
        var vertices = new List<MeshVertex3D>();
        for (var t = 0; t < 3; t++)
        {
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10 + 1, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 2, -1), Vector3.UnitY, default, default, Vector4.One));
        }
        var indices = new List<uint> { 0, 1, 2 };
        var chunks = LevelBuilder.SortIntoShadowChunks(vertices, indices);
        LevelBuilder.AddLiveShadowChunks(vertices, indices, chunks, [3, 4, 5], 0.25f);
        indices.AddRange([6, 7, 8]);

        using var stream = new MemoryStream();
        Level3D.Write(stream, vertices, indices, [], [], Vector3.Zero, Vector3.One, shadowChunks: chunks);
        Assert.Equal(9, BitConverter.ToUInt16(stream.ToArray(), 8));
        stream.Position = 0;
        var level = Level3D.Read(stream, "live");
        Assert.Equal(stream.Length, stream.Position);
        Assert.Equal([0u, 1u, 2u, 3u, 4u, 5u, 6u, 7u, 8u], level.Indices);
        Assert.Equal(3, level.StaticShadowIndexCount);
        Assert.Equal(6, level.ShadowIndexCount);
        Assert.Equal([false, true], level.ShadowChunks.Select(c => c.Live));
        Assert.Empty(level.Effects);
        // Its bounds hold its motion, in the run too.
        var run = level.ShadowRuns[1];
        Assert.True(run.Live);
        Assert.Equal(new Vector3(9.75f, -0.25f, -1.25f), run.BoundsMin);
        Assert.Equal(new Vector3(11.25f, 2.25f, 0.25f), run.BoundsMax);

        // Without a live caster the file is the older one, and everything is static.
        using var old = new MemoryStream();
        Level3D.Write(old, vertices, indices, [], [], Vector3.Zero, Vector3.One);
        Assert.Equal(6, BitConverter.ToUInt16(old.ToArray(), 8));
        old.Position = 0;
        var before = Level3D.Read(old, "old");
        Assert.Equal(9, before.StaticShadowIndexCount);
        Assert.DoesNotContain(before.ShadowRuns, r => r.Live);

        // The live chunks come last.
        chunks.Reverse();
        Assert.Throws<InvalidDataException>(() => Level3D.Write(new MemoryStream(), vertices, indices, [], [], Vector3.Zero, Vector3.One, shadowChunks: chunks));
    }

    [Fact]
    public void ShadowRuns_TileEachChunkWithTheirOwnBounds()
    {
        // Five triangles along X in one chunk and two in another: runs of at most two triangles
        // cut each chunk, in order, each bounding its own triangles.
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        for (var t = 0; t < 7; t++)
        {
            var start = (uint)vertices.Count;
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10 + 1, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 2, -1), Vector3.UnitY, default, default, Vector4.One));
            indices.AddRange([start, start + 1, start + 2]);
        }
        LevelShadowChunk[] chunks = [new LevelShadowChunk { FirstIndex = 0, IndexCount = 15 }, new LevelShadowChunk { FirstIndex = 15, IndexCount = 6 }];
        var runs = Level3D.MakeShadowRuns(chunks, vertices.ToArray(), indices.ToArray(), 2);
        Assert.Equal([0, 6, 12, 15], runs.Select(r => r.FirstIndex));
        Assert.Equal([6, 6, 3, 6], runs.Select(r => r.IndexCount));
        Assert.Equal(new Vector3(20, 0, -1), runs[1].BoundsMin);
        Assert.Equal(new Vector3(31, 2, 0), runs[1].BoundsMax);
        Assert.Equal(new Vector3(40, 0, -1), runs[2].BoundsMin);
        Assert.Equal(new Vector3(41, 2, 0), runs[2].BoundsMax);
    }

    // What is drawn of a level is chosen by them: every triangle once, in order, inside its run's box
    // wherever the cloth swings.
    [Fact]
    public void DrawRuns_HoldEveryTriangleAndItsSwing()
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        for (var t = 0; t < 7; t++)
        {
            var start = (uint)vertices.Count;
            var cloth = t == 3 ? new Vector2(2f, -65536f) : default;     // two metres of drop
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 0, 0), Vector3.UnitX, default, cloth, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10 + 1, 0, 0), Vector3.UnitX, default, cloth, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(t * 10, 2, -1), Vector3.UnitX, default, cloth, Vector4.One));
            indices.AddRange([start, start + 1, start + 2]);
        }
        // Five triangles cast, the last two cast nothing.
        var runs = Level3D.MakeDrawRuns([new LevelShadowChunk { FirstIndex = 0, IndexCount = 9 }, new LevelShadowChunk { FirstIndex = 9, IndexCount = 6 }], vertices.ToArray(), indices.ToArray(), 2);
        Assert.Equal([0, 6, 9, 15], runs.Select(r => r.FirstIndex));
        Assert.Equal([6, 3, 6, 6], runs.Select(r => r.IndexCount));
        Assert.Equal((new Vector3(0, 0, -1), new Vector3(11, 2, 0)), (runs[0].BoundsMin, runs[0].BoundsMax));
        // The most cloth3d.hlsli's cloth_position moves it: 0.036 of the drop along the normal, 0.013 across.
        Assert.True(runs[2].BoundsMin.X <= 30f - 2f * 0.036f && runs[2].BoundsMin.Z <= -1f - 2f * 0.013f, $"{runs[2].BoundsMin}");
        Assert.True(runs[2].BoundsMax.X >= 41f && runs[2].BoundsMax.Z >= 2f * 0.013f, $"{runs[2].BoundsMax}");
    }

    // Whatever lies in the view is drawn, once and in order, and what lies far outside is not.
    [Fact]
    public void ALevelsRunsInTheViewAreDrawn()
    {
        var random = new Random(5);
        var runs = new LevelDrawRun[400];
        for (var i = 0; i < runs.Length; i++)
        {
            var at = new Vector3(random.Next(-60, 60), random.Next(-3, 6), random.Next(-60, 60));
            runs[i] = new LevelDrawRun { FirstIndex = i * 3, IndexCount = 3, BoundsMin = at, BoundsMax = at + new Vector3(random.Next(1, 9), random.Next(1, 9), random.Next(1, 9)) };
        }
        var (drawn, all) = (0, 0);
        for (var turn = 0; turn < 64; turn++)
        {
            var toClip = Matrix4x4.CreateRotationY(turn * 0.1f) * Matrix4x4.CreateRotationX(turn % 5 * 0.3f - 0.6f) * Matrix4x4.CreatePerspectiveFieldOfView(1f, 16f / 9f, 0.1f, 1000f);
            Shapes3D.SetCullPlanes(toClip);
            var shown = new bool[runs.Length];
            var next = 0;
            for (var i = 0; Shapes3D.NextInView(runs, ref i, out var first, out var count);)
            {
                Assert.True(first >= next && count > 0 && count % 3 == 0);
                next = first + count;
                Array.Fill(shown, true, first / 3, count / 3);
            }
            drawn += shown.Count(s => s);
            all += runs.Length;
            for (var i = 0; i < runs.Length; i++)
            {
                if (shown[i]) continue;
                for (var k = 0; k < 125; k++)       // no point of a box left out is on the picture
                {
                    var p = Vector4.Transform(new Vector4(runs[i].BoundsMin + (runs[i].BoundsMax - runs[i].BoundsMin) * new Vector3(k % 5, k / 5 % 5, k / 25) / 4f, 1f), toClip);
                    Assert.False(p.W > 0f && MathF.Abs(p.X) < p.W && MathF.Abs(p.Y) < p.W, $"view {turn}: run {i} is left out");
                }
            }
        }
        Assert.InRange(drawn, all / 20, all / 2);
    }

    [Fact]
    public void SortIntoShadowChunks_GroupsTrianglesByArea()
    {
        // Two triangles far apart along X, one near the first: two chunks, the near pair together.
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        void Triangle(float x)
        {
            var start = (uint)vertices.Count;
            vertices.Add(new MeshVertex3D(new Vector3(x, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(x + 1, 0, 0), Vector3.UnitY, default, default, Vector4.One));
            vertices.Add(new MeshVertex3D(new Vector3(x, 0, -1), Vector3.UnitY, default, default, Vector4.One));
            indices.AddRange([start, start + 1, start + 2]);
        }
        Triangle(0f);
        Triangle(100f);
        Triangle(2f);
        var chunks = LevelBuilder.SortIntoShadowChunks(vertices, indices);
        Assert.Equal(2, chunks.Count);
        Assert.Equal(6, chunks[0].IndexCount);
        Assert.Equal(3, chunks[1].IndexCount);
        Assert.Equal(6, chunks[1].FirstIndex);
        Assert.Equal(9, indices.Count);
        Assert.Equal(new Vector3(101, 0, 0), chunks[1].BoundsMax);
        Assert.True(chunks[0].BoundsMax.X <= 3f);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"expected {expected}, got {actual}");
}
