//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife's marker on dense meshes (the cleanup of generated meshes): the cost of a mouse
//  move (MeshKnifeSnapper.Snap) on the figure (8.3k vertices, 9.2k faces) and a 50k-face grid,
//  measured over a sweep of cursor positions, and the same answers as a brute force scan.
//

using System.Diagnostics;
using System.Numerics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKnifeSnapPerfTests(ITestOutputHelper output)
{
    private static readonly Vector2 Pixels = new(1280, 800);

    private static View3DTransformView View(Vector3 eye, Vector3 target)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, MathF.Abs(Vector3.Normalize(eye - target).Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, Pixels.X / Pixels.Y, 0.01f, 100f);
        return new View3DTransformView(view * projection, Pixels, eye, eye - target, true);
    }

    // An n x n grid of quads, gently waved (not all coplanar), 1 m across.
    private static MeshFile DenseGrid(int n)
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++)
            {
                var fx = x / (float)n;
                var fz = z / (float)n;
                var y = 0.02f * MathF.Sin(fx * 17f) * MathF.Cos(fz * 13f);
                text.Append(FormattableString.Invariant($"    v {fx:0.####} {y:0.####} {fz:0.####}\n"));
            }
        text.Append("}\nfaces {\n");
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                int V(int vx, int vz) => vz * (n + 1) + vx;
                text.Append($"    f {V(x, z)} {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} gradient=stone\n");
            }
        text.Append("}\n");
        return MeshFile.Parse(text.ToString(), "dense.mesh");
    }

    private static (Vector3 Min, Vector3 Max) Bounds(MeshFile mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in mesh.Vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
        return (min, max);
    }

    // Snaps along a sweep of cursor positions over the view (a mouse move each); the mean and
    // worst cost after the first (which builds what the snapper keeps).
    private (double Mean, double Max, int Hits) Sweep(MeshFile mesh, View3DTransformView view, bool seeThrough, int moves = 400)
    {
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        var knife = new MeshKnife(topology, selection);
        var snapper = new MeshKnifeSnapper(topology, selection);
        var first = Stopwatch.StartNew();
        snapper.Snap(knife, view, Pixels * 0.5f, 10f, 75f, seeThrough);
        first.Stop();
        var random = new Random(7);
        var total = 0.0;
        var max = 0.0;
        var hits = 0;
        var cursor = Pixels * 0.5f;
        for (var i = 0; i < moves; i++)
        {
            // A wandering mouse: small steps, a jump now and then.
            cursor = i % 50 == 0
                ? new Vector2(random.NextSingle() * Pixels.X, random.NextSingle() * Pixels.Y)
                : Vector2.Clamp(cursor + new Vector2(random.NextSingle() * 12f - 6f, random.NextSingle() * 12f - 6f), Vector2.Zero, Pixels);
            var watch = Stopwatch.StartNew();
            var snap = snapper.Snap(knife, view, cursor, 10f, 75f, seeThrough);
            watch.Stop();
            if (snap != null) hits++;
            total += watch.Elapsed.TotalMilliseconds;
            max = Math.Max(max, watch.Elapsed.TotalMilliseconds);
        }
        // Orbiting: the view changes every frame, so every snap rebuilds the grid.
        var orbit = 0.0;
        var builds = snapper.Builds;
        for (var i = 1; i <= 10; i++)
        {
            var turned = new View3DTransformView(Matrix4x4.CreateRotationY(i * 0.002f) * view.ViewProjection, view.Pixels, view.Eye, view.ToEye, view.Perspective);
            var watch = Stopwatch.StartNew();
            snapper.Snap(knife, turned, cursor, 10f, 75f, seeThrough);
            orbit += watch.Elapsed.TotalMilliseconds;
        }
        Assert.Equal(builds + 10, snapper.Builds);
        output.WriteLine($"  orbiting (a new view each snap): {orbit / 10:0.00} ms a frame");
        output.WriteLine($"{mesh.Vertices.Count} vertices, {topology.FaceCount} faces, {topology.Edges.Length} edges, seeThrough {seeThrough}: first {first.Elapsed.TotalMilliseconds:0.00} ms, a move {total / moves:0.000} ms mean, {max:0.000} ms worst, {hits}/{moves} snapped");
        // Measured, not asserted (timings flake under a loaded test run): ~0.04 ms a move in Debug
        // on 50k faces; TheGridFindsWhatAScanFinds checks a move doesn't rebuild.
        return (total / moves, max, hits);
    }

    [Fact]
    public void AMoveOnTheFigureIsCheap()
    {
        var mesh = MeshFile.Load(EngineFolder.Figure);
        var (min, max) = Bounds(mesh);
        var centre = (min + max) * 0.5f;
        var size = (max - min).Length();
        var view = View(centre + new Vector3(0.3f, 0.2f, 1f) * size, centre);
        var shown = Sweep(mesh, view, seeThrough: false);
        var xray = Sweep(mesh, view, seeThrough: true);
        Assert.True(shown.Hits > 0 && xray.Hits > 0);
    }

    [Fact]
    public void AMoveOnFiftyThousandFacesIsCheap()
    {
        var mesh = DenseGrid(224);
        var view = View(new Vector3(0.5f, 0.6f, 1.3f), new Vector3(0.5f, 0f, 0.5f));
        var shown = Sweep(mesh, view, seeThrough: false);
        var xray = Sweep(mesh, view, seeThrough: true);
        Assert.True(shown.Hits > 0 && xray.Hits > 0);
    }
    // The grid finds what a scan of every vertex and edge finds (X-ray, so no ray decides), from
    // far, near (edges running off the view, long ones over many cells) and at a slant; a move
    // reuses the grid.
    [Fact]
    public void TheGridFindsWhatAScanFinds()
    {
        var mesh = DenseGrid(40);
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        var knife = new MeshKnife(topology, selection);
        var snapper = new MeshKnifeSnapper(topology, selection);
        View3DTransformView[] views =
        [
            View(new Vector3(0.5f, 1.5f, 0.6f), new Vector3(0.5f, 0f, 0.5f)),
            View(new Vector3(0.45f, 0.06f, 0.52f), new Vector3(0.5f, 0f, 0.5f)),
            View(new Vector3(-0.4f, 0.3f, -0.2f), new Vector3(0.5f, 0f, 0.5f)),
        ];
        var random = new Random(3);
        var compared = 0;
        foreach (var view in views)
        {
            var builds = snapper.Builds;
            for (var i = 0; i < 300; i++)
            {
                var cursor = new Vector2(random.NextSingle() * Pixels.X, random.NextSingle() * Pixels.Y);
                var snap = snapper.Snap(knife, view, cursor, 10f, 75f, seeThrough: true);
                var scan = Scan(topology, view, cursor, 10f, 75f);
                if (scan == null)
                {
                    Assert.Null(snap);
                    continue;
                }
                Assert.NotNull(snap);
                compared++;
                if (scan.Value.Vertex is { } vertex)
                {
                    Assert.Equal(MeshKnifePoint.OnVertex(vertex), snap!.Value.Point);
                    continue;
                }
                var (a, b) = topology.Edges[scan.Value.Edge];
                var point = snap!.Value.Point;
                Assert.True(point.IsVertex ? point.Vertex == a || point.Vertex == b : point.A == Math.Min(a, b) && point.B == Math.Max(a, b),
                    $"{point} for edge {a}-{b}");
            }
            Assert.Equal(builds + 1, snapper.Builds);
        }
        Assert.True(compared > 200, $"{compared} compared");
    }

    private static (int? Vertex, int Edge)? Scan(MeshTopology t, in View3DTransformView view, Vector2 cursor, float vertexRadius, float edgeRadius)
    {
        var best = (Distance: float.MaxValue, Index: -1);
        for (var v = 0; v < t.VertexCount; v++)
        {
            if (!view.Project(t.Positions[v], out var p) || p.X < 0 || p.Y < 0 || p.X > view.Pixels.X || p.Y > view.Pixels.Y) continue;
            var d = Vector2.Distance(p, cursor);
            if (d <= vertexRadius && d < best.Distance) best = (d, v);
        }
        if (best.Index >= 0) return (best.Index, -1);
        for (var e = 0; e < t.Edges.Length; e++)
        {
            var (a, b) = t.Edges[e];
            if (!View3D.ProjectSegment(view.ViewProjection, view.Pixels, t.Positions[a], t.Positions[b], out var pa, out var pb)) continue;
            var ab = pb - pa;
            var f = ab.LengthSquared() > 1e-12f ? Math.Clamp(Vector2.Dot(cursor - pa, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
            var d = Vector2.Distance(cursor, pa + ab * f);
            if (d <= edgeRadius && d < best.Distance) best = (d, e);
        }
        return best.Index >= 0 ? (null, best.Index) : null;
    }
}
