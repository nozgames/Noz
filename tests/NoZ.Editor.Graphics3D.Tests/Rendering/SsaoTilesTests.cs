//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// Ssao3D works out only the tiles its occluders can reach: nothing they could darken may lie outside them.
public class SsaoTilesTests
{
    private static Vector3 Any(Random r, float size) => new((r.NextSingle() - 0.5f) * size, (r.NextSingle() - 0.5f) * size, (r.NextSingle() - 0.5f) * size);

    [Fact]
    public void WhatAnOccluderReachesLiesInItsTiles()
    {
        var random = new Random(7);
        var size = new Vector2(1280, 719);
        var count = new Vector2Int(40, 23);
        var tiles = new (float Near, float Far)[count.X * count.Y];
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(0.9f, size.X / size.Y, 0.05f, 200f);
        var (seen, small) = (0, 0);
        for (var n = 0; n < 4000; n++)
        {
            var view = Matrix4x4.CreateLookAt(Any(random, 4f), Any(random, 30f), Vector3.UnitY);
            var min = Any(random, 50f);
            var max = min + new Vector3(random.NextSingle(), random.NextSingle() * 2f, random.NextSingle()) + new Vector3(0.05f);
            Array.Fill(tiles, (float.PositiveInfinity, float.NegativeInfinity));
            Ssao3D.Mark(ClipBox.Of(min, max, view * projection), projection, size, tiles, count);
            if (tiles.Count(t => t.Near <= t.Far) < tiles.Length / 4) small++;
            for (var k = 0; k < 20; k++)
            {
                var on = min + (max - min) * new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle());
                var point = on + Vector3.Normalize(Any(random, 1f)) * Ssao3D.Radius * random.NextSingle();
                var clip = Vector4.Transform(new Vector4(point, 1f), view * projection);
                if (clip.W <= Ssao3D.NearFadeStart || clip.W >= Ssao3D.FadeEnd) continue;
                var x = (clip.X / clip.W * 0.5f + 0.5f) * size.X;
                var y = (0.5f - clip.Y / clip.W * 0.5f) * size.Y;
                // The pixels its blur and the lit shaders read, too.
                foreach (var (dx, dy) in new[] { (0, 0), (-5, 0), (5, 0), (0, -5), (0, 5) })
                {
                    if (x + dx < 0 || y + dy < 0 || x + dx >= size.X || y + dy >= size.Y) continue;
                    var tile = tiles[(int)(y + dy) / Ssao3D.TileSize * count.X + (int)(x + dx) / Ssao3D.TileSize];
                    Assert.True(tile.Near <= clip.W && clip.W <= tile.Far, $"{n}: {point} at {x + dx}, {y + dy}, {clip.W} m, not in {tile}");
                    seen++;
                }
            }
        }
        Assert.True(seen > 20_000, $"{seen} seen");
        Assert.True(small > 2000, $"only {small} of 4000 leave out most of the picture");
    }

    [Fact]
    public void AnOccluderWithoutBoundsTakesThemAll()
    {
        var tiles = new (float Near, float Far)[12];
        Array.Fill(tiles, (float.PositiveInfinity, float.NegativeInfinity));
        Ssao3D.Mark(ClipBox.Anywhere, Matrix4x4.CreatePerspectiveFieldOfView(0.9f, 1.3f, 0.05f, 200f), new Vector2(128, 96), tiles, new Vector2Int(4, 3));
        Assert.All(tiles, t => Assert.True(t.Near == 0f && t.Far >= Ssao3D.FadeEnd && float.IsFinite(t.Far)));
    }

    [Fact]
    public void APosedFigureLiesInTheBoxOfItsJoints()
    {
        var random = new Random(3);
        const int joints = 6;
        for (var n = 0; n < 200; n++)
        {
            var vertices = new SkinnedVertex3D[60];
            for (var i = 0; i < vertices.Length; i++)
            {
                var (a, b) = (random.NextSingle(), random.NextSingle());
                var weights = i % 3 == 0 ? new Vector4(1f, 0f, 0f, 0f) : new Vector4(a, (1f - a) * b, (1f - a) * (1f - b), 0f);
                vertices[i] = new(Any(random, 2f), Vector3.UnitY, default, Vector4.One, random.Next(joints), random.Next(joints), random.Next(joints), 0, weights);
            }
            var (boxes, whole) = SkinnedMesh.MakeJointBoxes(vertices, joints);
            Assert.True(whole);
            var skin = new Matrix4x4[joints];
            for (var j = 0; j < joints; j++)
                skin[j] = Matrix4x4.CreateFromYawPitchRoll(random.NextSingle() * 6f, random.NextSingle() * 6f, 0f) * Matrix4x4.CreateTranslation(Any(random, 3f));
            var toClip = Matrix4x4.CreateTranslation(Any(random, 3f)) * Matrix4x4.CreatePerspectiveFieldOfView(0.9f, 1.7f, 0.05f, 200f);
            var box = ClipBox.Of(boxes, whole, skin, toClip);
            foreach (var v in vertices)
            {
                var posed = Vector3.Zero;
                for (var i = 0; i < 4; i++)
                    posed += v.Weights[i] * Vector3.Transform(v.Position, skin[v.GetJoint(i)]);
                var clip = Vector4.Transform(new Vector4(posed, 1f), toClip);
                var at = new Vector3(clip.X, clip.Y, clip.W);
                Assert.True(Vector3.Min(at, box.Min - new Vector3(1e-4f)) != at && Vector3.Max(at, box.Max + new Vector3(1e-4f)) != at, $"{at} not in {box.Min} to {box.Max}");
            }
        }
        // Weights that sum to less: nearer to the model's origin.
        Assert.False(SkinnedMesh.MakeJointBoxes([new(Vector3.One, Vector3.UnitY, default, Vector4.One, 0, 0, 0, 0, new Vector4(0.5f, 0f, 0f, 0f))], 1).Whole);
    }
}
