//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Triangles to quads (MeshQuads.cs, MeshQuadRows.cs): what becomes one, what never does, and that
//  nothing looks different after; and the loops and rows a person selects over them.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshQuadsTests
{
    private static readonly MeshQuadOptions Pairs = new() { Rows = false };

    private static MeshFile Parse(string text) => MeshFile.Parse(text, "test.mesh");

    // n by n squares from x0 on, each cut one way or the other at random, the height by `rise`.
    private static MeshFile Grid(int n, int seed, Func<float, float, float> rise, float x0 = 0f, Func<int, int, int, string>? paint = null, string more = "", bool mirror = false)
    {
        var random = new Random(seed);
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++) text.Append(FormattableString.Invariant($"    v {x0 + x} {rise(x0 + x, z)} {z}\n"));
        text.Append("}\nfaces {\n");
        var cuts = new bool[n, n];
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                cuts[z, x] = mirror && x >= n / 2 ? !cuts[z, n - 1 - x] : random.Next(2) == 0;
                int[] v = [z * (n + 1) + x, (z + 1) * (n + 1) + x, (z + 1) * (n + 1) + x + 1, z * (n + 1) + x + 1];
                if (cuts[z, x]) v = [v[1], v[2], v[3], v[0]];
                text.Append($"    f {v[0]} {v[1]} {v[2]} {paint?.Invoke(x, z, 0) ?? "gradient=stone tone=0.5"}\n");
                text.Append($"    f {v[0]} {v[2]} {v[3]} {paint?.Invoke(x, z, 1) ?? "gradient=stone tone=0.5"}\n");
            }
        return Parse(text.Append("}\n").Append(more).ToString());
    }

    private static float Wave(float x, float z) => MathF.Sin(x * 0.35f) * 0.25f;

    private static int Count(MeshFile mesh, int corners) => mesh.Faces.Count(f => f.Vertices.Length == corners);

    // The triangles the importer makes of it, wherever they begin.
    private static HashSet<(Vector3, Vector3, Vector3)> Drawn(MeshFile mesh)
    {
        var drawn = new HashSet<(Vector3, Vector3, Vector3)>();
        foreach (var face in mesh.Faces)
            foreach (var (a, b, c) in MeshImporter.Triangulate(mesh.Vertices, face.Vertices, Vector3.Normalize(MeshNormals.Newell(mesh.Vertices, face.Vertices))))
            {
                Vector3[] t = [mesh.Vertices[face.Vertices[a]], mesh.Vertices[face.Vertices[b]], mesh.Vertices[face.Vertices[c]]];
                var first = Enumerable.Range(0, 3).MinBy(k => (t[k].X, t[k].Y, t[k].Z));
                drawn.Add((t[first], t[(first + 1) % 3], t[(first + 2) % 3]));
            }
        return drawn;
    }

    private static List<string> Warnings(MeshFile mesh)
    {
        var diagnostics = new List<MeshDiagnostic>();
        MeshImporter.Import(mesh, null, "test", diagnostics);
        return [.. diagnostics.Select(d => d.Message)];
    }

    [Fact]
    public void TheVerySameTrianglesAreDrawn()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var mesh = Grid(8, seed, Wave);
            var made = MeshQuads.Make(mesh, null, Pairs);
            Assert.Equal((64, 128), (made.Joined, made.Triangles));
            Assert.Equal((0, 64), (Count(made.Mesh, 3), Count(made.Mesh, 4)));
            Assert.True(Drawn(mesh).SetEquals(Drawn(made.Mesh)), $"seed {seed}: other triangles");
            Assert.DoesNotContain(Warnings(made.Mesh), w => w.Contains(MeshImporter.NotPlanar));
            // Rows both ways, from border to border.
            var rows = MeshQuads.RowsOf(made.Mesh);
            Assert.Equal(16, rows.Count);
            Assert.All(rows, r => Assert.Equal(8, r.Length));
        }
    }

    // Two triangles, over an edge that something needs.
    [Theory]
    [InlineData("", "", 1)]
    [InlineData("gradient=wood tone=0.5", "", 0)]
    [InlineData("gradient=stone tone=0.6", "", 0)]
    [InlineData("gradient=stone tone=0.5 smooth=#false", "", 0)]
    [InlineData("gradient=stone tone=0.5 plane=lid", "", 0)]
    [InlineData("", "edges {\n    sharp 0 2\n}\n", 0)]
    public void NeverOverABorder(string other, string more, int joined)
    {
        var mesh = Parse("version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n}\nfaces {\n    f 0 1 2 gradient=stone tone=0.5\n    f 0 2 3 "
            + (other.Length > 0 ? other : "gradient=stone tone=0.5") + "\n}\n" + more);
        var made = MeshQuads.Make(mesh);
        Assert.Equal((joined, joined > 0), (made.Joined, made.Changed));
        Assert.Equal(joined > 0 ? 0 : 2, made.Left.Values.Sum());
        if (joined == 0) Assert.Equal(mesh.Write(), made.Mesh.Write());
    }

    [Fact]
    public void NeverOverAPartsBorder()
    {
        var mesh = Parse("version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n}\nfaces part=a {\n    f 0 1 2 gradient=stone tone=0.5\n}\nfaces part=b {\n    f 0 2 3 gradient=stone tone=0.5\n}\n");
        Assert.Equal(0, MeshQuads.Make(mesh).Joined);
    }

    // A border of paint cut slantwise through the grid keeps its triangles, and the rest is quads all the same.
    [Fact]
    public void ASlantedBorderKeepsItsTriangles()
    {
        var mesh = Grid(8, 3, (_, _) => 0f, paint: (x, z, half) => x > z || (x == z && half == 1) ? "gradient=wood tone=0.5" : "gradient=stone tone=0.5");
        var made = MeshQuads.Make(mesh, null, Pairs);
        foreach (var gradient in (string[])["wood", "stone"])
            Assert.Equal(Area(mesh, gradient), Area(made.Mesh, gradient), 1e-4f);
        Assert.True(made.Joined >= 56, $"{made.Joined} quads of 64 squares");

        static float Area(MeshFile mesh, string gradient) => mesh.Faces.Where(f => f.Gradient == gradient).Sum(f => MeshNormals.Newell(mesh.Vertices, f.Vertices).Length()) / 2f;
    }

    [Fact]
    public void LeftIsAsRight()
    {
        for (var seed = 0; seed < 10; seed++)
        {
            // Folds and holes at random, the same on both sides.
            var mesh = Grid(10, seed, (x, z) => MathF.Sin(MathF.Abs(x) * 1.7f + z * 0.9f) * 0.12f, x0: -5f, mirror: true);
            var made = MeshQuads.Make(mesh);
            var faces = made.Mesh.Faces.Select(f => Key(f, 1f)).ToHashSet();
            Assert.All(made.Mesh.Faces, f => Assert.Contains(Key(f, -1f), faces));

            string Key(MeshFace face, float side) => string.Join(' ', face.Vertices.Select(v => made.Mesh.Vertices[v]).Select(p => (X: p.X * side + 0f, p.Z)).OrderBy(p => p.X).ThenBy(p => p.Z));
        }
    }

    // One side has a patch of another paint, which keeps its rows there: the other side keeps the same ones, and every point its twin.
    [Fact]
    public void WhereOneSideHasToStayTheOtherDoes()
    {
        for (var seed = 1; seed <= 6; seed++)
        {
            var mesh = Grid(10, seed, (_, _) => 0f, x0: -5f, paint: (x, z, _) => $"gradient={(x is 7 or 8 && z is 3 or 4 ? "moss" : "stone")} tone=0.5", mirror: true);
            var made = MeshQuads.Make(mesh).Mesh;
            Assert.True(made.FaceCount < mesh.FaceCount / 2);
            var places = made.Vertices.Select(v => (v.X + 0f, v.Z)).ToHashSet();
            Assert.All(made.Vertices, v => Assert.Contains((-v.X + 0f, v.Z), places));
        }
        // Asked for on one side alone it is done there.
        var plain = Grid(10, 1, (_, _) => 0f, x0: -5f, mirror: true);
        var left = MeshQuads.Make(plain, [.. plain.Faces.Select(f => f.Vertices.Average(v => plain.Vertices[v].X) > 0f)]);
        Assert.True(left.Joined == 50 && left.Points > 0, $"{left.Joined} {left.Points}");
    }

    [Fact]
    public void WhatNothingNeedsGoes()
    {
        // A flat square of many becomes one; bent along x only, the rows along z are one each.
        var flat = MeshQuads.Make(Grid(6, 1, (_, _) => 0f));
        Assert.Equal((1, 4), (flat.Mesh.FaceCount, flat.Mesh.Vertices.Count));
        var bent = MeshQuads.Make(Grid(6, 1, Wave));
        Assert.Equal((6, 14), (bent.Mesh.FaceCount, bent.Mesh.Vertices.Count));
        // Rows somebody had there stay.
        var quads = MeshQuads.Make(Grid(6, 1, (_, _) => 0f), null, Pairs).Mesh;
        var again = MeshQuads.Make(quads);
        Assert.False(again.Changed);
        Assert.Equal(quads.Write(), again.Mesh.Write());
        Assert.Equal(1, MeshQuads.Make(quads, null, new MeshQuadOptions { OldRows = true }).Mesh.FaceCount);
    }

    [Fact]
    public void ANamedCornerStays()
    {
        var mesh = Grid(6, 1, (_, _) => 0f).WithNames(new Dictionary<int, string> { [3 * 7 + 3] = "brow", [3] = "chin" });
        foreach (var options in (MeshQuadOptions[])[new(), new() { OldRows = true }, new() { Rows = false, Polygons = true }])
        {
            var made = MeshQuads.Make(mesh, null, options).Mesh;
            foreach (var name in (string[])["brow", "chin"])
            {
                var at = MeshCorners.Find(made, name);
                Assert.True(at >= 0 && made.Vertices[at] == mesh.Vertices[MeshCorners.Find(mesh, name)], $"{name} is gone");
                Assert.Contains(made.Faces, f => f.Vertices.Contains(at));
            }
            Assert.True(made.FaceCount < mesh.FaceCount);
        }
    }

    // A fold marked sharp: the two halves of each of its edges become one, and that is marked.
    [Fact]
    public void ASharpEdgeStaysSharpWhenItsPointsGo()
    {
        string Sharp(int n) => "edges {\n" + string.Concat(Enumerable.Range(0, n).Select(z => $"    sharp {z * (n + 1) + 2} {(z + 1) * (n + 1) + 2}\n")) + "}\n";
        var made = MeshQuads.Make(Grid(4, 5, (x, _) => MathF.Max(0f, x - 2f), more: Sharp(4)));
        Assert.Equal((2, 6), (made.Mesh.FaceCount, made.Mesh.Vertices.Count));
        var edge = Assert.Single(made.Mesh.SharpEdges);
        var (a, b) = (edge.A, edge.B);
        Assert.Equal((2f, 2f, 4f), (made.Mesh.Vertices[a].X, made.Mesh.Vertices[b].X, MathF.Abs(made.Mesh.Vertices[a].Z - made.Mesh.Vertices[b].Z)));
    }

    [Fact]
    public void OnlyTheFacesAskedForAndTheirSelectionStays()
    {
        var mesh = Grid(4, 2, Wave);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [0, 1, 2, 3], MeshSelectOp.Set);
        var some = MeshOps.Quads(mesh, selection, Pairs);
        Assert.True(some.Changed);
        Assert.Equal((2, 28), (Count(some.Mesh!, 4), Count(some.Mesh!, 3)));
        Assert.Equal([0, 1], some.Selection!.SelectedFaces());
        selection.DeselectAll();
        Assert.Equal(16, Count(MeshOps.Quads(mesh, selection, Pairs).Mesh!, 4));
        // Points are selected but no face: not the whole mesh.
        selection.SetModes(MeshSelectModes.Vertex);
        selection.Apply(MeshElementKind.Vertex, [7], MeshSelectOp.Set);
        Assert.False(MeshOps.Quads(mesh, selection).Changed);
        // What is hidden isn't touched.
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [0, 1], MeshSelectOp.Set);
        selection.Hide(unselected: false);
        Assert.Equal((15, 2), (Count(MeshOps.Quads(mesh, selection, Pairs).Mesh!, 4), Count(MeshOps.Quads(mesh, selection, Pairs).Mesh!, 3)));
    }

    [Fact]
    public void CornersKeepTheirTones()
    {
        var mesh = Parse("version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n}\nfaces {\n    f 0 1 2 gradient=stone { tone 0.1 0.2 0.3 }\n    f 0 2 3 gradient=stone { tone 0.1 0.3 0.4 }\n}\n");
        var face = Assert.Single(MeshQuads.Make(mesh).Mesh.Faces);
        Assert.Equal(4, face.Vertices.Length);
        for (var i = 0; i < 4; i++) Assert.Equal(0.1f + face.Vertices[i] * 0.1f, face.CornerTone(i), 1e-5f);
    }

    // One corner hangs on another bone, far off: turned, it tears away from the three.
    [Theory]
    [InlineData("a", 1)]
    [InlineData("b", 0)]
    public void WhatAJointWouldFoldStaysTriangles(string bone, int joined)
    {
        var mesh = Parse("version 1\npalette palette\nbones {\n    bone a { head 0 0 0; rot 0 0 0; length 1 }\n    bone b parent=a { head 4 0 0.5; rot 0 0 0; length 1 }\n}\nvertices {\n"
            + $"    v 0 0 0 {{ w a 1 }}\n    v 0 0 1 {{ w a 1 }}\n    v 1 0 1 {{ w a 1 }}\n    v 1 0 0 {{ w {bone} 1 }}\n}}\nfaces {{\n    f 0 1 2 gradient=stone tone=0.5\n    f 0 2 3 gradient=stone tone=0.5\n}}\n");
        var made = MeshQuads.Make(mesh);
        Assert.Equal(joined, made.Joined);
        if (joined == 0) Assert.Equal(2, made.Left[MeshQuadLeft.Folds]);
    }

    [Fact]
    public void PointsMoveOnlyWhenAskedAndByNoMore()
    {
        // Each square a little out of true.
        var random = new Random(4);
        var heights = Enumerable.Range(0, 200).Select(_ => random.NextSingle() * 0.004f).ToArray();
        var mesh = Grid(6, 9, (x, z) => heights[(int)(z * 7 + x)]);
        var as_is = MeshQuads.Make(mesh, null, Pairs);
        Assert.Equal(0, as_is.Moved);
        Assert.True(as_is.Mesh.Vertices.SequenceEqual(mesh.Vertices));
        var flat = MeshQuads.Make(mesh, null, new MeshQuadOptions { Rows = false, Flat = 0.002f });
        Assert.InRange(flat.Moved, 1, 49);
        var furthest = mesh.Vertices.Zip(flat.Mesh.Vertices).Max(p => Vector3.Distance(p.First, p.Second));
        Assert.InRange(furthest, 1e-5f, 0.0021f);
        Assert.Equal(furthest, flat.Furthest, 2e-4f);
    }

    // ---- loops and rows ----

    [Fact]
    public void LoopsAndRowsRunThroughTheNewQuads()
    {
        var made = MeshQuads.Make(Grid(8, 11, Wave), null, Pairs).Mesh;
        var selection = new MeshSelection(MeshTopology.Build(made));
        var t = selection.Topology;
        selection.SetModes(MeshSelectModes.Edge);
        // From z 3 to 4 at x 4: the line over the whole grid.
        selection.Apply(MeshElementKind.Edge, [t.FindEdge(3 * 9 + 4, 4 * 9 + 4)], MeshSelectOp.Set);
        Assert.True(selection.SelectLoop());
        Assert.Equal(8, selection.EdgeCount);
        Assert.All(selection.SelectedVertices(), v => Assert.Equal(4f, t.Positions[v].X));
        Assert.False(selection.SelectLoop());
        // Its ring: the same edge of each square across.
        selection.Apply(MeshElementKind.Edge, [t.FindEdge(3 * 9 + 4, 4 * 9 + 4)], MeshSelectOp.Set);
        Assert.True(selection.SelectRing());
        Assert.Equal(9, selection.EdgeCount);
        Assert.All(selection.SelectedVertices(), v => Assert.InRange(t.Positions[v].Z, 3f, 4f));
        // The border goes round no corner that has another edge, but on along itself.
        selection.Apply(MeshElementKind.Edge, [t.FindEdge(0, 1)], MeshSelectOp.Set);
        Assert.True(selection.SelectLoop());
        Assert.Equal(32, selection.EdgeCount);

        // The same in vertex mode, by the edge between two selected.
        selection.SetModes(MeshSelectModes.Vertex);
        selection.Apply(MeshElementKind.Vertex, [31, 40], MeshSelectOp.Set);
        Assert.True(selection.SelectLoop());
        Assert.Equal(9, selection.VertexCount);

        // A row the way two neighbours point; from one face, and again, the other.
        selection.SetModes(MeshSelectModes.Face);
        var at = Enumerable.Range(0, t.FaceCount).ToDictionary(f => ((int)t.FaceCenter(f).X, (int)t.FaceCenter(f).Z));
        selection.Apply(MeshElementKind.Face, [at[(2, 5)], at[(3, 5)]], MeshSelectOp.Set);
        Assert.True(selection.SelectLoop());
        Assert.Equal((8, true), (selection.FaceCount, selection.SelectedFaces().All(f => (int)t.FaceCenter(f).Z == 5)));
        selection.Apply(MeshElementKind.Face, [at[(2, 5)]], MeshSelectOp.Set, lastActive: true);
        Assert.True(selection.SelectLoop());
        var first = selection.SelectedFaces().ToArray();
        Assert.True(selection.SelectLoop());
        Assert.Equal((8, 1), (selection.FaceCount, selection.SelectedFaces().Intersect(first).Count()));
        Assert.True(selection.SelectRing());
        Assert.Equal(first, selection.SelectedFaces());
    }

    [Fact]
    public void ALoopEndsAtWhatIsHiddenAndFollowsASharpBorder()
    {
        var made = MeshQuads.Make(Grid(6, 11, Wave), null, Pairs).Mesh;
        var selection = new MeshSelection(MeshTopology.Build(made));
        var t = selection.Topology;
        selection.SetModes(MeshSelectModes.Edge);
        selection.Apply(MeshElementKind.Edge, [t.FindEdge(4 * 7 + 3, 5 * 7 + 3)], MeshSelectOp.Set);
        selection.Hide(unselected: false);
        selection.Apply(MeshElementKind.Edge, [t.FindEdge(3, 7 + 3)], MeshSelectOp.Set);
        Assert.True(selection.SelectLoop());
        Assert.Equal(4, selection.EdgeCount);

        // A slanted border over triangles, marked sharp.
        var marks = "edges {\n" + string.Concat(Enumerable.Range(0, 4).Select(i => $"    sharp {i * 6} {(i + 1) * 6}\n")) + "}\n";
        var other = Enumerable.Range(0, 1000).Select(seed => new MeshSelection(MeshTopology.Build(Grid(4, seed, (_, _) => 0f, more: marks))))
            .First(s => Enumerable.Range(0, 4).All(i => s.Topology.FindEdge(i * 6, (i + 1) * 6) >= 0));
        var edges = Enumerable.Range(0, 4).Select(i => other.Topology.FindEdge(i * 6, (i + 1) * 6)).ToArray();
        other.SetModes(MeshSelectModes.Edge);
        other.Apply(MeshElementKind.Edge, [edges[1]], MeshSelectOp.Set);
        Assert.True(other.SelectLoop());
        Assert.Equal(edges.Order(), other.SelectedEdges());
    }
}
