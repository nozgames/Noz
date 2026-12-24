//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace NoZ.Engine.Tests;

// CollisionWorld is one for the process.
[Collection("Alone")]
public unsafe class TriangleMeshTests : IDisposable
{
    private const uint Solid = 1, Clip = 2;
    private const float Eps = BoxTrace.SurfaceEpsilon;
    private static readonly Vector3 Point = Vector3.Zero;
    private static readonly Vector3 HalfMeter = new(0.5f);
    // A person's box: 0.94 m wide, 1.75 m high, its origin 0.75 m over the floor.
    private static readonly Vector3 StandMins = new(-0.46875f, -0.75f, -0.46875f), StandMaxs = new(0.46875f, 1f, 0.46875f);

    private CollisionMesh _mesh;

    public TriangleMeshTests()
    {
        if (!CollisionWorld.IsInitialized)
            CollisionWorld.Init(256);
        CollisionWorld.Clear();
    }

    public void Dispose()
    {
        _mesh.Free();
        CollisionWorld.Clear();
    }

    private CollisionMesh Use(TriangleSoup soup)
    {
        _mesh.Free();
        _mesh = soup.Build();
        return _mesh;
    }

    private static TraceResult Trace(in CollisionMesh mesh, Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs)
    {
        MeshTrace.Trace(out var tr, mesh, start, end, mins, maxs);
        return tr;
    }

    // Upward-facing right triangle on y = 0 with legs along +X and +Z (2 m).
    private static TriangleSoup FloorTriangle() =>
        new TriangleSoup().Triangle(new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 0, 2), Vector3.UnitY);

    private static void AssertNormal(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) < tolerance, $"normal {actual}, expected {expected}");

    // ------------------------------------------------------------------ single triangle

    [Fact]
    public void Ray_HitsTriangleFront()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(0.5f, 5, 0.5f), new Vector3(0.5f, -5, 0.5f), Point, Point);
        Assert.True(tr.Hit);
        AssertNormal(Vector3.UnitY, tr.Normal);
        Assert.Equal((5f - Eps) / 10f, tr.Fraction, 5);
        Assert.Equal(Eps, tr.EndPos.Y, 4);
        Assert.False(tr.StartSolid);
    }

    [Fact]
    public void Ray_HitsTriangleBack()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(0.5f, -5, 0.5f), new Vector3(0.5f, 5, 0.5f), Point, Point);
        Assert.True(tr.Hit);
        AssertNormal(-Vector3.UnitY, tr.Normal);
        Assert.Equal(-Eps, tr.EndPos.Y, 4);
    }

    [Fact]
    public void Ray_PastHypotenuse_Misses()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(1.1f, 5, 1.1f), new Vector3(1.1f, -5, 1.1f), Point, Point);
        Assert.Equal(1f, tr.Fraction);
        tr = Trace(mesh, new Vector3(-0.1f, 5, 0.5f), new Vector3(-0.1f, -5, 0.5f), Point, Point);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Ray_AlongPlaneBeside_Misses()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(-5, 0.01f, 0.5f), new Vector3(5, 0.01f, 0.5f), Point, Point);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Box_LandsOnTriangle()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(0.5f, 5, 0.5f), new Vector3(0.5f, -5, 0.5f), -HalfMeter, HalfMeter);
        AssertNormal(Vector3.UnitY, tr.Normal);
        Assert.Equal(0.5f + Eps, tr.EndPos.Y, 4);
    }

    [Fact]
    public void Box_OverhangingTheCorner_LandsOnFace()
    {
        // Box center outside the triangle, but its footprint covers the (0,0,0) corner.
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(-0.4f, 5, -0.4f), new Vector3(-0.4f, -5, -0.4f), -HalfMeter, HalfMeter);
        Assert.True(tr.Hit);
        AssertNormal(Vector3.UnitY, tr.Normal);
        Assert.Equal(0.5f + Eps, tr.EndPos.Y, 4);
    }

    [Fact]
    public void Box_BesideTheHypotenuse_Misses()
    {
        // The footprint's nearest corner (1.05, 1.05) lies just outside the x + z = 2 edge.
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(1.55f, 5, 1.55f), new Vector3(1.55f, -5, 1.55f), -HalfMeter, HalfMeter);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Box_HitsHypotenuseEdgeFromTheSide()
    {
        // Sliding sideways at triangle height into the slanted edge: the edge x box-axis plane.
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(3, 0, 3), new Vector3(0, 0, 0), -HalfMeter, HalfMeter);
        Assert.True(tr.Hit);
        AssertNormal(Vector3.Normalize(new Vector3(1, 0, 1)), tr.Normal);
        // Box corner (x - 0.5, z - 0.5) reaches x + z = 2 at x = z = 1.5, backed off by Eps along the normal.
        var expected = 1.5f + Eps / MathF.Sqrt(2f);
        Assert.Equal(expected, tr.EndPos.X, 3);
    }

    [Fact]
    public void Box_StartOverlapping_MovingAlong_IsAllSolid()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(0.5f, 0.2f, 0.5f), new Vector3(0.6f, 0.2f, 0.5f), -HalfMeter, HalfMeter);
        Assert.True(tr.StartSolid);
        Assert.True(tr.AllSolid);
        Assert.Equal(0f, tr.Fraction);
    }

    [Fact]
    public void Box_StartOverlapping_MovingOut_IsStartSolidOnly()
    {
        var mesh = Use(FloorTriangle());
        var tr = Trace(mesh, new Vector3(0.5f, 0.2f, 0.5f), new Vector3(0.5f, 3f, 0.5f), -HalfMeter, HalfMeter);
        Assert.True(tr.StartSolid);
        Assert.False(tr.AllSolid);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Box_RestingAtEpsilon_SlidesWithoutHit()
    {
        var mesh = Use(FloorTriangle());
        var start = new Vector3(0.3f, 0.5f + Eps, 0.3f);
        var tr = Trace(mesh, start, start + new Vector3(0.5f, 0, 0.4f), -HalfMeter, HalfMeter);
        Assert.False(tr.StartSolid);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void FastTrace_ThroughThinTriangle_DoesNotTunnel()
    {
        var mesh = Use(new TriangleSoup().Quad(new Vector3(0, -1, -1), new Vector3(0, 2, 0), new Vector3(0, 0, 2)));
        var tr = Trace(mesh, new Vector3(-10000, 0, 0), new Vector3(10000, 0, 0), -HalfMeter, HalfMeter);
        Assert.True(tr.Hit);
        AssertNormal(-Vector3.UnitX, tr.Normal);
        Assert.Equal(-0.5f - Eps, tr.EndPos.X, 1);
        Assert.True(tr.EndPos.X < -0.5f);

        tr = Trace(mesh, new Vector3(-10000, 0.3f, 0.2f), new Vector3(10000, 0.3f, 0.2f), Point, Point);
        Assert.True(tr.Hit);
        Assert.True(tr.EndPos.X < 0f);
    }

    [Fact]
    public void Box_AgainstTriangulatedSlope_GetsOnlyTheFaceNormal()
    {
        // A 60 degree slope cut into cells with alternating diagonals. A box resting an epsilon
        // or so in front of it and probing in any direction that touches it must see the slope's
        // own normal, never the bevel plane of an internal diagonal edge (those ghost normals
        // can be walkable, which would let a player stand on a 60 degree slope).
        var angle = MathF.PI / 3f;
        var along = new Vector3(0, MathF.Sin(angle), -MathF.Cos(angle)) * 12f;
        var mesh = Use(new TriangleSoup().Grid(new Vector3(-10, 0, 0), new Vector3(20, 0, 0), along, 23, 29));
        var normal = Vector3.Normalize(Vector3.Cross(new Vector3(20, 0, 0), along));
        if (normal.Y < 0f) normal = -normal;

        var mins = StandMins;
        var maxs = StandMaxs;
        var half = (maxs - mins) * 0.5f;
        var support = MathF.Abs(normal.X) * half.X + MathF.Abs(normal.Y) * half.Y + MathF.Abs(normal.Z) * half.Z;
        var center = (mins + maxs) * 0.5f;
        var rng = new Random(3);
        var hits = 0;
        for (var i = 0; i < 4000; i++)
        {
            // A point on the slope, then the box origin whose box sits gap in front of it.
            var p = new Vector3(-8f + (float)rng.NextDouble() * 16f, 0, 0) + along * (0.1f + (float)rng.NextDouble() * 0.8f);
            var gap = Eps * (0.5f + (float)rng.NextDouble() * 1.5f);
            var origin = p + normal * (support + gap) - center;
            var dir = i % 2 == 0
                ? new Vector3(0, -1f / 128f, 0)                                   // ground probe
                : new Vector3((float)rng.NextDouble() - 0.5f, -(float)rng.NextDouble(), -(float)rng.NextDouble()) * 0.1f;
            var tr = Trace(mesh, origin, origin + dir, mins, maxs);
            Assert.False(tr.StartSolid);
            if (!tr.Hit) continue;
            hits++;
            Assert.True(Vector3.Dot(tr.Normal, normal) > 0.9999f, $"ghost normal {tr.Normal} at {origin} moving {dir}");
        }
        Assert.True(hits > 1000, $"only {hits} hits");
    }

    // ------------------------------------------------------------------ quads, ramps

    [Fact]
    public void Ray_ThroughSharedDiagonal_Hits()
    {
        // Quad split along (0,0,0)-(2,0,2); rays exactly on the diagonal must not slip through.
        var mesh = Use(new TriangleSoup().Quad(new Vector3(0, 0, 0), new Vector3(0, 0, 2), new Vector3(2, 0, 0)));
        for (var i = 0; i <= 20; i++)
        {
            var p = new Vector3(i * 0.1f, 0, i * 0.1f);
            var tr = Trace(mesh, p + new Vector3(0, 3, 0), p - new Vector3(0, 3, 0), Point, Point);
            Assert.True(tr.Hit, $"ray at {p} slipped through");
            AssertNormal(Vector3.UnitY, tr.Normal);
        }
    }

    [Fact]
    public void Ramp_RayAndBoxGetRampNormal()
    {
        // 30 degree ramp rising toward -Z.
        var angle = MathF.PI / 6f;
        var up = new Vector3(0, MathF.Sin(angle), -MathF.Cos(angle)) * 10f;
        var mesh = Use(new TriangleSoup().Grid(new Vector3(-5, 0, 0), new Vector3(10, 0, 0), up, 7, 9, flip: true));
        var normal = Vector3.Normalize(Vector3.Cross(new Vector3(1, 0, 0), up));
        if (normal.Y < 0f) normal = -normal;

        var tr = Trace(mesh, new Vector3(0.3f, 10, -4), new Vector3(0.3f, -10, -4), Point, Point);
        AssertNormal(normal, tr.Normal);
        Assert.Equal(4f * MathF.Tan(angle), tr.EndPos.Y, 2);

        tr = Trace(mesh, new Vector3(0.3f, 10, -4), new Vector3(0.3f, -10, -4), -HalfMeter, HalfMeter);
        AssertNormal(normal, tr.Normal);
        Assert.False(MeshTrace.OverlapsBox(mesh, tr.EndPos, -HalfMeter, HalfMeter));
        Assert.True(MeshTrace.OverlapsBox(mesh, tr.EndPos - new Vector3(0, 0.01f, 0), -HalfMeter, HalfMeter));
    }

    // ------------------------------------------------------------------ equivalence with boxes

    [Fact]
    public void BoxOfTriangles_MatchesAabbShape()
    {
        var min = new Vector3(-1, -0.5f, -2);
        var max = new Vector3(1.5f, 1, 0.75f);
        var mesh = Use(new TriangleSoup().Box(min, max));
        Assert.Equal(12, mesh.TriangleCount);
        Assert.True(mesh.IsClosed);
        Assert.False(mesh.IsInverted);

        var rng = new Random(1234);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        var hits = 0;
        var mismatches = new List<string>();
        for (var i = 0; i < 20000; i++)
        {
            var half = i % 4 == 0 ? Vector3.Zero : new Vector3(R(0.05f, 0.8f), R(0.05f, 1f), R(0.05f, 0.8f));
            var start = new Vector3(R(-5, 5), R(-5, 5), R(-5, 5));
            Vector3 end;
            if (i % 3 == 0)
            {
                // Aim at a point on or near the box so plenty of traces hit.
                var target = new Vector3(R(min.X, max.X), R(min.Y, max.Y), R(min.Z, max.Z));
                end = start + (target - start) * R(0.5f, 3f);
            }
            else
                end = new Vector3(R(-5, 5), R(-5, 5), R(-5, 5));

            // The mesh is a hollow shell: only compare traces that start clear of the box.
            var startMin = start - half;
            var startMax = start + half;
            if (BoxTrace.Overlaps(startMin, startMax, min - new Vector3(Eps * 2), max + new Vector3(Eps * 2)))
                continue;

            var q = new TraceQuery(start, end, -half, half, uint.MaxValue);
            var expected = BoxTrace.Begin(q);
            BoxTrace.ClipBox(ref expected, q, min, max, 1, 1);
            BoxTrace.Finish(ref expected, q);

            MeshTrace.Trace(out var actual, mesh, start, end, -half, half, 1, 1);

            if (expected.Hit) hits++;
            var ok = expected.Hit == actual.Hit &&
                     MathF.Abs(expected.Fraction - actual.Fraction) < 1e-4f &&
                     (!expected.Hit || Vector3.Distance(expected.Normal, actual.Normal) < 1e-4f) &&
                     expected.StartSolid == actual.StartSolid;
            if (!ok && mismatches.Count < 10)
                mismatches.Add($"#{i} start {start} end {end} half {half}: box f={expected.Fraction} n={expected.Normal}, mesh f={actual.Fraction} n={actual.Normal}");
        }

        Assert.True(hits > 2000, $"only {hits} hits");
        Assert.True(mismatches.Count == 0, string.Join("\n", mismatches));
    }

    // ------------------------------------------------------------------ BVH

    [Fact]
    public void Bvh_MatchesBruteForce()
    {
        var rng = new Random(77);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        var soup = new TriangleSoup();
        for (var i = 0; i < 600; i++)
        {
            var c = new Vector3(R(-20, 20), R(-5, 5), R(-20, 20));
            soup.Triangle(c + new Vector3(R(-2, 2), R(-2, 2), R(-2, 2)), c + new Vector3(R(-2, 2), R(-2, 2), R(-2, 2)),
                c + new Vector3(R(-2, 2), R(-2, 2), R(-2, 2)), Vector3.UnitY);
        }
        soup.Grid(new Vector3(-20, -6, -20), new Vector3(40, 0, 0), new Vector3(0, 0, 40), 20, 20, flip: true);
        var mesh = Use(soup);
        Assert.True(mesh.Depth <= CollisionMesh.MaxDepth);

        // Every node's bounds contain its children / triangles.
        var nodes = mesh.NodeSpan;
        for (var i = 0; i < nodes.Length; i++)
        {
            var n = nodes[i];
            if (n.IsLeaf)
            {
                for (var t = n.Start; t < n.Start + n.Count; t++)
                {
                    var tri = mesh.Triangles[t];
                    foreach (var v in new[] { tri.V0, tri.V1, tri.V2 })
                        Assert.True(v.X >= n.Min.X && v.Y >= n.Min.Y && v.Z >= n.Min.Z && v.X <= n.Max.X && v.Y <= n.Max.Y && v.Z <= n.Max.Z);
                }
            }
            else
            {
                foreach (var c in new[] { nodes[n.Start], nodes[n.Start + 1] })
                    Assert.True(BoxTrace.Overlaps(c.Min, c.Max, c.Min, c.Max) &&
                                c.Min.X >= n.Min.X && c.Min.Y >= n.Min.Y && c.Min.Z >= n.Min.Z &&
                                c.Max.X <= n.Max.X && c.Max.Y <= n.Max.Y && c.Max.Z <= n.Max.Z);
            }
        }

        var slipped = 0;
        for (var i = 0; i < 3000; i++)
        {
            var half = i % 3 == 0 ? Vector3.Zero : new Vector3(R(0.1f, 1f));
            var start = new Vector3(R(-25, 25), R(-8, 8), R(-25, 25));
            var end = i % 2 == 0 ? start + new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)) : new Vector3(R(-25, 25), R(-8, 8), R(-25, 25));

            MeshTrace.Trace(out var fast, mesh, start, end, -half, half, 1, 1);

            var slow = TraceResult.Empty(end);
            for (var t = 0; t < mesh.TriangleCount && !slow.AllSolid; t++)
                MeshTrace.ClipTriangle(ref slow, mesh.Triangles[t], start, end, half, 1, 1);

            // A triangle asked alone misses a thin line near its edges; the mesh's trace doesn't, and stops
            // the epsilon before the first triangle the line really crosses.
            if (half == Vector3.Zero && fast.Fraction != slow.Fraction)
            {
                var (at, closing) = FirstCrossing(mesh, start, end);
                Assert.True(fast.Fraction < slow.Fraction && fast.Fraction <= at + 1e-6, $"trace {i}: ends at {fast.Fraction}, crosses at {at}, alone {slow.Fraction}");
                Assert.True((at - fast.Fraction) * closing <= BoxTrace.SurfaceEpsilon * 1.01, $"trace {i}: ends at {fast.Fraction}, crosses at {at}");
                slipped++;
                continue;
            }

            Assert.Equal(slow.Fraction, fast.Fraction);
            Assert.Equal(slow.AllSolid, fast.AllSolid);
            if (slow.Hit && !slow.AllSolid)
                Assert.Equal(slow.Normal, fast.Normal);
            if (!slow.AllSolid)
                Assert.Equal(slow.StartSolid, fast.StartSolid);
        }
        Assert.InRange(slipped, 1, 20);
    }

    // Where a line first crosses a triangle, worked out in double, and how much nearer it comes to that plane on its whole way.
    private static (double At, double Closing) FirstCrossing(CollisionMesh mesh, Vector3 start, Vector3 end)
    {
        static (double X, double Y, double Z) Sub(Vector3 a, Vector3 b) => ((double)a.X - b.X, (double)a.Y - b.Y, (double)a.Z - b.Z);
        static (double X, double Y, double Z) Cross((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        var (first, closing) = (2.0, 0.0);
        var way = Sub(end, start);
        for (var i = 0; i < mesh.TriangleCount; i++)
        {
            var t = mesh.Triangles[i];
            var (e1, e2, s) = (Sub(t.V1, t.V0), Sub(t.V2, t.V0), Sub(start, t.V0));
            var (p, q, n) = (Cross(way, e2), Cross(s, e1), Cross(e1, e2));
            var det = Dot(e1, p);
            if (det == 0) continue;
            var (u, v, at) = (Dot(s, p) / det, Dot(way, q) / det, Dot(e2, q) / det);
            if (u < 0 || v < 0 || u + v > 1 || at < 0 || at > 1 || at >= first) continue;
            (first, closing) = (at, Math.Abs(Dot(way, n)) / Math.Sqrt(Dot(n, n)));
        }
        return (first, closing);
    }

    // ------------------------------------------------------------------ build

    [Fact]
    public void Build_SkipsDegenerateTriangles()
    {
        var soup = FloorTriangle()
            .Triangle(new Vector3(5, 0, 0), new Vector3(6, 0, 0), new Vector3(7, 0, 0), Vector3.UnitY)   // collinear
            .Triangle(new Vector3(5, 1, 0), new Vector3(5, 1, 0), new Vector3(6, 1, 1), Vector3.UnitY);  // repeated corner
        var mesh = Use(soup);
        Assert.Equal(1, mesh.TriangleCount);
        Assert.False(mesh.IsClosed);
    }

    // A vertex with more in it than its place, as a drawn mesh's.
    private struct Vertex
    {
        public Vector3 Normal, Position;
        public Vector4 Color;
    }

    [Fact]
    public void Build_FromDrawnVerticesWithTransform()
    {
        // A 1 m cube, rotated 90 degrees about Y and placed at (10, 0, 0).
        var soup = new TriangleSoup().Box(new Vector3(-0.5f), new Vector3(0.5f));
        var vertices = new Vertex[soup.Positions.Count];
        for (var i = 0; i < vertices.Length; i++)
            vertices[i] = new Vertex { Normal = Vector3.UnitY, Position = soup.Positions[i], Color = Vector4.One };
        var transform = Matrix4x4.CreateScale(2f, 1f, 1f) * Matrix4x4.CreateRotationY(MathF.PI / 2f) * Matrix4x4.CreateTranslation(10, 0, 0);

        _mesh = CollisionMesh.Build<Vertex>(vertices, soup.Indices.ToArray(), transform, sizeof(Vector3));
        Assert.True(_mesh.IsClosed);
        Assert.False(_mesh.IsInverted);
        // Scaled 2x along local X, which the rotation turns into world Z.
        Assert.True(Vector3.Distance(new Vector3(9.5f, -0.5f, -1f), _mesh.Min) < 1e-4f, $"min {_mesh.Min}");
        Assert.True(Vector3.Distance(new Vector3(10.5f, 0.5f, 1f), _mesh.Max) < 1e-4f, $"max {_mesh.Max}");

        var tr = Trace(_mesh, new Vector3(10, 0, 5), new Vector3(10, 0, -5), Point, Point);
        AssertNormal(Vector3.UnitZ, tr.Normal);
        Assert.Equal(1f + Eps, tr.EndPos.Z, 4);
        Assert.True(MeshTrace.ContainsPoint(_mesh, new Vector3(10, 0, 0.9f)));
        Assert.False(MeshTrace.ContainsPoint(_mesh, new Vector3(10, 0, 1.1f)));
    }

    [Fact]
    public void Build_MirroredTransformKeepsOutwardNormals()
    {
        var soup = new TriangleSoup().Box(new Vector3(-1), new Vector3(1));
        _mesh = soup.Build(Matrix4x4.CreateScale(-1f, 1f, 1f));
        Assert.True(_mesh.IsClosed);
        Assert.False(_mesh.IsInverted);
        Assert.True(MeshTrace.ContainsPoint(_mesh, Vector3.Zero));
        for (var i = 0; i < _mesh.TriangleCount; i++)
        {
            var t = _mesh.Triangles[i];
            var center = (t.V0 + t.V1 + t.V2) / 3f;
            Assert.True(Vector3.Dot(t.Normal, center) > 0f, "normal should point out of the cube");
        }
    }

    // ------------------------------------------------------------------ contents

    [Fact]
    public void ContainsPoint_ClosedOpenAndInverted()
    {
        _mesh = new TriangleSoup().Box(new Vector3(-1), new Vector3(1), n: 3).Build();
        Assert.True(MeshTrace.ContainsPoint(_mesh, Vector3.Zero));
        Assert.True(MeshTrace.ContainsPoint(_mesh, new Vector3(0.99f, -0.99f, 0.5f)));
        Assert.False(MeshTrace.ContainsPoint(_mesh, new Vector3(1.01f, 0, 0)));
        Assert.False(MeshTrace.ContainsPoint(_mesh, new Vector3(0, 5, 0)));

        // A room shell facing inward: the solid is outside it.
        var room = new TriangleSoup().Box(new Vector3(-1), new Vector3(1), n: 2, inward: true).Build();
        try
        {
            Assert.True(room.IsClosed);
            Assert.True(room.IsInverted);
            Assert.False(MeshTrace.ContainsPoint(room, Vector3.Zero));
            Assert.True(MeshTrace.ContainsPoint(room, new Vector3(1.5f, 0, 0)));
            Assert.True(MeshTrace.ContainsPoint(room, new Vector3(50, 50, 50)));
        }
        finally
        {
            room.Free();
        }

        // Open meshes have no inside.
        var open = FloorTriangle().Build();
        try
        {
            Assert.False(open.IsClosed);
            Assert.False(MeshTrace.ContainsPoint(open, new Vector3(0.5f, -0.1f, 0.5f)));
        }
        finally
        {
            open.Free();
        }
    }

    // ------------------------------------------------------------------ CollisionWorld

    [Fact]
    public void World_TracesMeshesAndBoxesTogether()
    {
        CollisionWorld.AddBox(new Vector3(6, -1, -1), new Vector3(7, 1, 1), 2, Solid);
        var shape = new TriangleSoup().Quad(new Vector3(3, -1, -1), new Vector3(0, 2, 0), new Vector3(0, 0, 2)).AddToWorld(id: 1);
        Assert.True(shape >= 0);
        Assert.Equal(1, CollisionWorld.MeshCount);
        Assert.Equal(CollisionShapeType.TriangleMesh, CollisionWorld.Shapes[shape].Type);

        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(10, 0, 0), Point, Point, uint.MaxValue);
        Assert.Equal(1, tr.HitId);
        Assert.Equal(3f - Eps, tr.EndPos.X, 4);
        AssertNormal(-Vector3.UnitX, tr.Normal);

        // Starting past the quad, the box is next.
        CollisionWorld.Trace(out tr, new Vector3(4, 0, 0), new Vector3(10, 0, 0), Point, Point, uint.MaxValue);
        Assert.Equal(2, tr.HitId);

        // Mask and ignore id filter meshes like boxes.
        CollisionWorld.Trace(out tr, Vector3.Zero, new Vector3(10, 0, 0), Point, Point, Clip);
        Assert.Equal(1f, tr.Fraction);
        CollisionWorld.Trace(out tr, Vector3.Zero, new Vector3(10, 0, 0), Point, Point, uint.MaxValue, ReadOnlySpan<CollisionShape>.Empty, 1);
        Assert.Equal(2, tr.HitId);

        CollisionWorld.Clear();
        Assert.Equal(0, CollisionWorld.MeshCount);
        Assert.Equal(0, CollisionWorld.Count);
    }

    [Fact]
    public void World_PointContentsAndTestBoxCoverMeshes()
    {
        new TriangleSoup().Box(new Vector3(0, 0, 0), new Vector3(2, 2, 2)).AddToWorld(contents: Solid);
        new TriangleSoup().Quad(new Vector3(5, 0, 0), new Vector3(0, 2, 0), new Vector3(0, 0, 2)).AddToWorld(contents: Solid);
        CollisionWorld.AddBox(new Vector3(1, 0, 0), new Vector3(3, 1, 1), 3, Clip);

        Assert.Equal(Solid, CollisionWorld.PointContents(new Vector3(0.5f, 1.5f, 1.5f)));
        Assert.Equal(Solid | Clip, CollisionWorld.PointContents(new Vector3(1.5f, 0.5f, 0.5f)));
        Assert.Equal(0u, CollisionWorld.PointContents(new Vector3(5.1f, 1, 1)));   // open quad has no inside
        Assert.Equal(0u, CollisionWorld.PointContents(new Vector3(-1, 1, 1)));

        var small = new Vector3(0.2f);
        Assert.True(CollisionWorld.TestBox(new Vector3(1, 1, 1), -small, small, Solid));         // inside the closed cube
        Assert.True(CollisionWorld.TestBox(new Vector3(2.1f, 1.5f, 1.5f), -small, small, Solid)); // straddles a face
        Assert.True(CollisionWorld.TestBox(new Vector3(5.1f, 1, 1), -small, small, Solid));      // straddles the quad
        Assert.False(CollisionWorld.TestBox(new Vector3(4f, 1, 1), -small, small, Solid));
        Assert.False(CollisionWorld.TestBox(new Vector3(0.5f, 1.5f, 1.5f), -small, small, Clip));
    }

    [Fact]
    public void World_TraceDoesNotAllocate()
    {
        new TriangleSoup().Grid(new Vector3(-20, 0, -20), new Vector3(40, 0, 0), new Vector3(0, 0, 40), 40, 40, flip: true).AddToWorld();
        new TriangleSoup().Box(new Vector3(-1, 0, -1), new Vector3(1, 2, 1), n: 4).AddToWorld();
        var mins = StandMins;
        var maxs = StandMaxs;

        void Run(int count)
        {
            for (var i = 0; i < count; i++)
            {
                var start = new Vector3(i % 37 - 18f, 1f, i % 23 - 11f);
                CollisionWorld.Trace(out var tr, start, start + new Vector3(0.3f, -0.5f, 0.2f), mins, maxs, uint.MaxValue);
                CollisionWorld.Trace(out tr, start, start + new Vector3(30f, -5f, 10f), Point, Point, uint.MaxValue);
                CollisionWorld.PointContents(start);
                CollisionWorld.TestBox(start, mins, maxs, uint.MaxValue);
            }
        }

        Run(100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(2000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
