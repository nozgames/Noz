//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A line without thickness never slips through a surface: through the inside of a wall's
//  triangles, along the edges they share and through their corners, for every thin query there is
//  (a point trace, the compact mesh's, LineHits, Raycast, a box shape).
//

using System.Numerics;
using Xunit;

namespace NoZ.Engine.Tests;

public class ThinTraceTests
{
    private const uint Wall = 1;

    private static float Next(Random random, float from, float to) => from + (to - from) * (float)random.NextDouble();

    private static Vector3 Direction(Random random)
    {
        var d = new Vector3(Next(random, -1f, 1f), Next(random, -1f, 1f), Next(random, -1f, 1f));
        if (random.Next(4) == 0) d.Y = 0f;      // level, as along a wall's own edges
        return Vector3.Normalize(d);
    }

    // turned: 0 along the axes, 1 about Y, 2 any way.
    private static Matrix4x4 Place(Random random, int turned, float far)
    {
        var yaw = turned == 0 ? 0f : Next(random, 0f, 6.28f);
        var turn = turned == 2
            ? Matrix4x4.CreateFromYawPitchRoll(yaw, Next(random, -1f, 1f), Next(random, -1f, 1f))
            : Matrix4x4.CreateRotationY(yaw);
        return turn * Matrix4x4.CreateTranslation(Next(random, -far, far), Next(random, -far, far) * 0.1f, Next(random, -far, far));
    }

    // Counts the thin queries that let the line from start to end through.
    private static int Slips(in CollisionMesh mesh, in CollisionMesh compact, in Vector3 start, in Vector3 end)
    {
        var slips = 0;
        MeshTrace.Trace(out var tr, mesh, start, end, Vector3.Zero, Vector3.Zero);
        if (!tr.Hit) slips++;
        MeshTrace.Trace(out tr, compact, start, end, Vector3.Zero, Vector3.Zero);
        if (!tr.Hit) slips++;
        if (!MeshTrace.Raycast(mesh, start, end - start, 1f, out _, out _)) slips++;
        return slips;
    }

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(0, 1000f)]
    [InlineData(1, 0f)]
    [InlineData(1, 50f)]
    [InlineData(1, 1000f)]
    [InlineData(2, 0f)]
    [InlineData(2, 50f)]
    [InlineData(2, 1000f)]
    public void ALineThroughAWallHitsIt(int turned, float far)
    {
        var random = new Random(turned * 7919 + (int)far);
        var slips = 0;
        for (var n = 0; n < 24; n++)
        {
            // A wall of 2 triangles, or 128.
            var cells = n % 2 == 0 ? 1 : 8;
            float width = Next(random, 1f, 12f), height = Next(random, 1f, 5f);
            var positions = new List<Vector3>();
            var indices = new List<uint>();
            for (var y = 0; y <= cells; y++)
            for (var x = 0; x <= cells; x++)
                positions.Add(new Vector3(width * x / cells, height * y / cells, 0f));
            for (var y = 0; y < cells; y++)
            for (var x = 0; x < cells; x++)
            {
                uint a = (uint)(y * (cells + 1) + x), b = a + 1, c = a + (uint)cells + 1, d = c + 1;
                indices.AddRange([a, b, d, a, d, c]);
            }
            var place = Place(random, turned, far);
            var mesh = CollisionMesh.Build(positions.ToArray(), indices.ToArray(), place);
            var compact = CollisionMesh.BuildCompact(positions.ToArray(), indices.ToArray(), place);
            var normal = Vector3.TransformNormal(Vector3.UnitZ, place);
            for (var i = 0; i < 2000; i++)
            {
                // Anywhere, on a diagonal, on a straight edge, on a corner.
                float u, v;
                switch (cells == 1 ? i % 2 : i % 4)
                {
                    case 0:
                        u = Next(random, 0.01f, 0.99f);
                        v = Next(random, 0.01f, 0.99f);
                        break;
                    case 1:
                        var along = Next(random, 0.02f, 0.98f);
                        u = (random.Next(cells) + along) / cells;
                        v = (random.Next(cells) + along) / cells;
                        break;
                    case 2:
                        u = Next(random, 0.01f, 0.99f);
                        v = random.Next(1, cells) / (float)cells;
                        break;
                    default:
                        u = random.Next(1, cells) / (float)cells;
                        v = random.Next(1, cells) / (float)cells;
                        break;
                }
                var direction = Direction(random);
                if (MathF.Abs(Vector3.Dot(direction, normal)) < 0.02f) continue;
                var at = Vector3.Transform(new Vector3(width * u, height * v, 0f), place);
                slips += Slips(mesh, compact, at - direction * Next(random, 0.5f, 30f), at + direction * Next(random, 0.5f, 30f));
            }
            mesh.Free();
            compact.Free();
        }
        Assert.Equal(0, slips);
    }

    private static readonly uint[] BoxIndices =
    [
        0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4,
        2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5,
    ];

    private static Vector3 Corner(int i, Vector3 half) =>
        new((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y, (i & 4) == 0 ? -half.Z : half.Z);

    // The line leaves a closed box through its corners and edges: there is always a face there.
    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 50f)]
    [InlineData(2, 0f)]
    [InlineData(2, 1000f)]
    public void ALineOutOfAClosedBoxHitsIt(int turned, float far)
    {
        var random = new Random(turned * 104729 + (int)far);
        var slips = 0;
        for (var n = 0; n < 40; n++)
        {
            var half = new Vector3(Next(random, 0.1f, 4f), Next(random, 0.1f, 4f), Next(random, 0.1f, 4f));
            var place = Place(random, turned, far);
            var positions = new Vector3[8];
            for (var i = 0; i < 8; i++) positions[i] = Corner(i, half);
            var mesh = CollisionMesh.Build(positions, BoxIndices, place);
            var compact = CollisionMesh.BuildCompact(positions, BoxIndices, place);
            Assert.True(mesh.IsClosed);
            for (var i = 0; i < 500; i++)
            {
                // An edge's two corners differ along one axis.
                var corner = random.Next(8);
                var a = Vector3.Transform(Corner(corner, half), place);
                var b = Vector3.Transform(Corner(corner ^ (1 << random.Next(3)), half), place);
                var at = i % 3 == 0 ? a : Vector3.Lerp(a, b, (float)random.NextDouble());
                var inside = Vector3.Transform(half * new Vector3(Next(random, -0.5f, 0.5f), Next(random, -0.5f, 0.5f), Next(random, -0.5f, 0.5f)), place);
                slips += Slips(mesh, compact, inside, inside + (at - inside) * 6f);
            }
            mesh.Free();
            compact.Free();
        }
        Assert.Equal(0, slips);
    }

    // The world's queries, on a wall and on a box shape a line cuts a corner of: as deep as a
    // tenth of a millimetre it is hit, and beside it by as little it isn't.
    [Fact]
    public void TheWorldsLinesHitToo()
    {
        CollisionWorld.Init(4);
        try
        {
            var random = new Random(3);
            Vector3[] wall = [new(-3f, 0f, 0f), new(4f, 0f, 0f), new(4f, 3f, 0f), new(-3f, 3f, 0f)];
            var place = Matrix4x4.CreateRotationY(0.7f);
            CollisionWorld.AddMesh(wall, [0, 1, 2, 0, 2, 3], place, 1, Wall);
            CollisionWorld.AddBox(new Vector3(20f, 0f, 20f), new Vector3(21f, 2f, 21f), 2, Wall);
            for (var i = 0; i < 20000; i++)
            {
                var at = Vector3.Transform(Vector3.Lerp(wall[0], wall[2], Next(random, 0.02f, 0.98f)), place);
                var direction = Direction(random);
                if (MathF.Abs(Vector3.Dot(direction, Vector3.TransformNormal(Vector3.UnitZ, place))) < 0.02f) continue;
                Vector3 start = at - direction * 5f, end = at + direction * 5f;
                CollisionWorld.Trace(out var tr, start, end, Vector3.Zero, Vector3.Zero, Wall);
                Assert.True(tr.Hit);
                Assert.True(CollisionWorld.LineHits(start, end, Wall));
            }
            foreach (var deep in new[] { 0.0001f, 0.001f, 0.003f })
            {
                foreach (var way in new[] { new Vector3(1f, 0f, -1f), new Vector3(2f, 0f, -1f), new Vector3(1f, 0f, -3f) })
                {
                    var corner = new Vector3(20f, 1f, 20f);
                    var into = new Vector3(deep, 0f, deep);
                    CollisionWorld.Trace(out var tr, corner + into - way, corner + into + way, Vector3.Zero, Vector3.Zero, Wall);
                    Assert.Equal(2, tr.HitId);
                    Assert.True(CollisionWorld.LineHits(corner + into - way, corner + into + way, Wall));
                }
            }
        }
        finally
        {
            CollisionWorld.Shutdown();
        }
    }

    // A line that starts on a surface and leaves it is free, whichever side rounding puts its
    // start: only its first steps can touch the wall, and a line beside the wall never does.
    [Fact]
    public void WhatALineDoesNotCrossDoesNotStopIt()
    {
        var random = new Random(11);
        for (var n = 0; n < 20; n++)
        {
            var place = Place(random, 2, 50f);
            Vector3[] wall = [new(0f, 0f, 0f), new(4f, 0f, 0f), new(4f, 3f, 0f), new(0f, 3f, 0f)];
            var mesh = CollisionMesh.Build(wall, [0, 1, 2, 0, 2, 3], place);
            var normal = Vector3.TransformNormal(Vector3.UnitZ, place);
            for (var i = 0; i < 1000; i++)
            {
                var on = Vector3.Transform(Vector3.Lerp(wall[0], wall[2], Next(random, 0.05f, 0.95f)), place);
                var direction = Direction(random);
                if (Vector3.Dot(direction, normal) < 0.02f) continue;
                MeshTrace.Trace(out var tr, mesh, on + normal * 0.001f, on + direction * 5f, Vector3.Zero, Vector3.Zero);
                Assert.False(tr.Hit);

                // A centimetre outside its lower edge.
                var beside = Vector3.Transform(new Vector3(Next(random, 0f, 4f), -0.01f, 0f), place);
                MeshTrace.Trace(out tr, mesh, beside - normal * 3f, beside + normal * 3f, Vector3.Zero, Vector3.Zero);
                Assert.False(tr.Hit);
                Assert.False(MeshTrace.Raycast(mesh, beside - normal * 3f, normal * 6f, 1f, out _, out _));
            }
            mesh.Free();
        }
    }

    // A trace held at a seam ends where one through the middle of the same face does.
    [Fact]
    public void ASeamStopsALineWhereTheFaceDoes()
    {
        var mesh = CollisionMesh.Build([new Vector3(-2f, -2f, 0f), new(2f, -2f, 0f), new(2f, 2f, 0f), new(-2f, 2f, 0f)], [0u, 1u, 2u, 0u, 2u, 3u], Matrix4x4.Identity);
        var random = new Random(5);
        for (var i = 0; i < 5000; i++)
        {
            var across = Next(random, -1.5f, 1.5f);
            var at = new Vector3(across, across, 0f);
            var direction = Direction(random);
            if (MathF.Abs(direction.Z) < 0.05f) continue;
            MeshTrace.Trace(out var tr, mesh, at - direction * 4f, at + direction * 4f, Vector3.Zero, Vector3.Zero);
            Assert.True(tr.Hit);
            Assert.InRange(MathF.Abs(tr.EndPos.Z), 0f, SweepInterval.Pad + 1e-5f);
            Assert.True(tr.EndPos.Z * direction.Z <= 0f, "it ends before the wall");
        }
        mesh.Free();
    }

    [Fact]
    public void ThinTracesDoNotAllocate()
    {
        var mesh = CollisionMesh.Build([new Vector3(-2f, -2f, 0f), new(2f, -2f, 0f), new(2f, 2f, 0f), new(-2f, 2f, 0f)], [0u, 1u, 2u, 0u, 2u, 3u], Matrix4x4.CreateRotationY(0.3f));
        var hits = 0;
        var before = 0L;
        for (var i = 0; i < 2000; i++)
        {
            if (i == 1000) before = GC.GetAllocatedBytesForCurrentThread();
            var start = new Vector3(i * 0.001f, 1f, -3f);
            MeshTrace.Trace(out var tr, mesh, start, -start, Vector3.Zero, Vector3.Zero);
            if (tr.Hit) hits++;
            if (MeshTrace.Raycast(mesh, start, -2f * start, 1f, out _, out _)) hits++;
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(4000, hits);
        mesh.Free();
    }
}
