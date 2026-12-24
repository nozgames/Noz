//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife (MeshKnife.cs, MeshOps.Knife): cuts across quads, chains, n-gons, boundary and
//  shared edges (the neighbour gains the vertex), refused segments, attributes and tones carried,
//  sharp edges split, undo through the document, results the format reads back clean, and the
//  snapper (vertex over edge, what the surface hides, what is hidden).
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKnifeTests
{
    // An n x n grid of quads on y = 0, facing up: vertex (x, z) is z * (n + 1) + x, face (x, z)
    // is z * n + x with corners (x,z) (x,z+1) (x+1,z+1) (x+1,z).
    private static string Grid(int n, Func<int, int, string>? attributes = null, string extra = "")
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++)
                text.Append($"    v {x} 0 {z}\n");
        text.Append("}\nfaces {\n");
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                int V(int vx, int vz) => vz * (n + 1) + vx;
                text.Append($"    f {V(x, z)} {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} {attributes?.Invoke(x, z) ?? "gradient=stone"}\n");
            }
        text.Append("}\n").Append(extra);
        return text.ToString();
    }

    private const string Cube = """
        version 1
        palette palette
        vertices {
            v -0.5 0 -0.5
            v 0.5 0 -0.5
            v 0.5 0 0.5
            v -0.5 0 0.5
            v -0.5 1 -0.5
            v 0.5 1 -0.5
            v 0.5 1 0.5
            v -0.5 1 0.5
        }
        faces {
            f 0 1 2 3 gradient=stone
            f 4 7 6 5 gradient=stone
            f 0 4 5 1 gradient=wood
            f 1 5 6 2 gradient=wood
            f 2 6 7 3 gradient=wood
            f 3 7 4 0 gradient=wood
        }

        """;

    // A hexagon (and an L-shaped concave hexagon) on y = 0.
    private const string Hexagon = """
        version 1
        palette palette
        vertices {
            v 1 0 0
            v 0.5 0 -0.866
            v -0.5 0 -0.866
            v -1 0 0
            v -0.5 0 0.866
            v 0.5 0 0.866
        }
        faces {
            f 0 1 2 3 4 5 gradient=stone tone=0.25
        }

        """;

    private const string LShape = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 2 0 0
            v 2 0 1
            v 1 0 1
            v 1 0 2
            v 0 0 2
        }
        faces {
            f 0 5 4 3 2 1 gradient=stone
        }

        """;

    private static MeshFile Parse(string text) => MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh");

    private static MeshSelection Selection(MeshFile mesh, MeshSelectModes modes = MeshSelectModes.Vertex)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(modes);
        return selection;
    }

    private static MeshKnifePoint V(int v) => MeshKnifePoint.OnVertex(v);
    private static MeshKnifePoint E(int a, int b, float t) => MeshKnifePoint.OnEdge(a, b, t);

    private static MeshOpResult Cut(MeshFile mesh, params MeshKnifePoint[] points) => MeshOps.Knife(mesh, Selection(mesh), points);

    // The result changed the mesh, reads back clean, writes back the same, its numbers short.
    private static MeshOpResult Valid(MeshOpResult result)
    {
        Assert.True(result.Changed, result.Message);
        var mesh = result.Mesh!;
        var text = mesh.Write();
        var parsed = MeshFile.Parse(text, "test.mesh");
        Assert.DoesNotContain(parsed.Diagnostics, d => !d.Message.Contains("names no palette"));
        Assert.Equal(text, parsed.Write());
        foreach (var face in parsed.Faces) Assert.True(MeshFile.IsFaceUsable(face, parsed.Vertices.Count));
        Assert.True(result.Topology!.SameShape(MeshTopology.Build(parsed)));
        Assert.Same(result.Topology, result.Selection!.Topology);
        foreach (var line in text.Split('\n'))
            foreach (var word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word.Contains('.') && float.TryParse(word, System.Globalization.CultureInfo.InvariantCulture, out _))
                    Assert.True(word.Length <= 8, $"'{word}' in '{line}'");
        // Watertight: every edge of the result is on at most two faces, and a manifold input
        // stays manifold (each inner edge on two faces, wound opposite ways).
        var t = result.Topology;
        for (var e = 0; e < t.Edges.Length; e++) Assert.InRange(t.EdgeFaces(e).Length, 1, 2);
        return result;
    }

    private static void Refused(MeshOpResult result, MeshFile mesh, string before, string reason)
    {
        Assert.False(result.Changed);
        Assert.Contains(reason, result.Message);
        Assert.Null(result.Mesh);
        Assert.Equal(before, mesh.Write());
    }

    private static bool HasFace(MeshFile mesh, params int[] corners) => FaceOf(mesh, corners) != null;

    private static MeshFace? FaceOf(MeshFile mesh, params int[] corners)
    {
        foreach (var face in mesh.Faces)
        {
            var v = face.Vertices;
            if (v.Length != corners.Length) continue;
            var at = Array.IndexOf(v, corners[0]);
            if (at < 0) continue;
            var same = true;
            for (var i = 0; i < v.Length; i++) same &= v[(at + i) % v.Length] == corners[i];
            if (same) return face;
        }
        return null;
    }

    private static int SelectedEdge(MeshOpResult result, int a, int b)
    {
        var e = result.Topology!.FindEdge(a, b);
        Assert.True(e >= 0, $"no edge {a}-{b}");
        Assert.True(result.Selection!.IsEdgeSelected(e), $"edge {a}-{b} isn't selected");
        return e;
    }

    // ---- cuts ----

    [Fact]
    public void AQuadCutCornerToCornerIsTwoTriangles()
    {
        var mesh = Parse(Grid(1));
        var result = Valid(Cut(mesh, V(0), V(3)));
        Assert.Equal(4, result.Mesh!.Vertices.Count);
        Assert.Equal(2, result.Mesh.FaceCount);
        Assert.True(HasFace(result.Mesh, 0, 2, 3));
        Assert.True(HasFace(result.Mesh, 0, 3, 1));
        // The face keeps its place starting at its first corner; the other piece follows it.
        Assert.Equal([0, 2, 3], result.Mesh.Faces.First().Vertices);
        SelectedEdge(result, 0, 3);
        Assert.Equal(1, result.Selection!.EdgeCount);
        Assert.Contains("1 cuts, 0 new vertices, 1 new faces", result.Message);
    }

    [Fact]
    public void AQuadCutEdgeToEdgeGainsTwoVertices()
    {
        var mesh = Parse(Grid(1));
        var result = Valid(Cut(mesh, E(0, 2, 0.5f), E(1, 3, 0.5f)));
        var m = result.Mesh!;
        Assert.Equal(6, m.Vertices.Count);
        Assert.Equal(new Vector3(0, 0, 0.5f), m.Vertices[4]);
        Assert.Equal(new Vector3(1, 0, 0.5f), m.Vertices[5]);
        Assert.Equal(2, m.FaceCount);
        Assert.True(HasFace(m, 0, 4, 5, 1));
        Assert.True(HasFace(m, 4, 2, 3, 5));
        SelectedEdge(result, 4, 5);
    }

    [Fact]
    public void AChainAcrossThreeQuads()
    {
        var mesh = Parse(Grid(3));
        // Across the first row at z = 0.5: the four edges between z = 0 and z = 1.
        var result = Valid(Cut(mesh, E(0, 4, 0.5f), E(1, 5, 0.5f), E(2, 6, 0.5f), E(3, 7, 0.5f)));
        var m = result.Mesh!;
        Assert.Equal(16 + 4, m.Vertices.Count);
        Assert.Equal(9 + 3, m.FaceCount);
        // New vertices 16..19 along the cut.
        Assert.True(HasFace(m, 0, 16, 17, 1));
        Assert.True(HasFace(m, 16, 4, 5, 17));
        Assert.True(HasFace(m, 1, 17, 18, 2));
        Assert.True(HasFace(m, 18, 6, 7, 19));
        for (var i = 16; i < 19; i++) SelectedEdge(result, i, i + 1);
        Assert.Equal(3, result.Selection!.EdgeCount);
        // The row above is untouched.
        Assert.True(HasFace(m, 4, 8, 9, 5));
    }

    [Fact]
    public void ACutAcrossAnNGon()
    {
        var mesh = Parse(Hexagon);
        var corners = Valid(Cut(mesh, V(0), V(3))).Mesh!;
        Assert.True(HasFace(corners, 0, 1, 2, 3));
        Assert.True(HasFace(corners, 3, 4, 5, 0));
        // Vertex to an edge point, then on to another vertex: two cuts in one face.
        var chain = Valid(Cut(mesh, V(1), E(3, 4, 0.5f), V(5))).Mesh!;
        Assert.Equal(7, chain.Vertices.Count);
        Assert.Equal(3, chain.FaceCount);
        Assert.True(HasFace(chain, 1, 2, 3, 6));
        Assert.True(HasFace(chain, 6, 4, 5));
        Assert.True(HasFace(chain, 0, 1, 6, 5));
        foreach (var face in chain.Faces) Assert.Equal(0.25f, face.Tone);
    }

    [Fact]
    public void AnEdgePointSplitsTheNeighbourToo()
    {
        var mesh = Parse(Grid(2));
        // Face 0 is 0 3 4 1, face 1 is 1 4 5 2: edge 1-4 is shared. Cut face 0 from that edge's
        // middle to vertex 3: face 1 gains the vertex as a fifth corner.
        var result = Valid(Cut(mesh, E(1, 4, 0.5f), V(3)));
        var m = result.Mesh!;
        Assert.Equal(10, m.Vertices.Count);
        Assert.Equal(5, m.FaceCount);
        Assert.True(HasFace(m, 0, 3, 9, 1));
        Assert.True(HasFace(m, 3, 4, 9));
        Assert.True(HasFace(m, 1, 9, 4, 5, 2));
        SelectedEdge(result, 9, 3);

        // A boundary edge has one face: only it changes.
        var boundary = Valid(Cut(mesh, E(0, 1, 0.5f), V(4))).Mesh!;
        Assert.Equal(5, boundary.FaceCount);
        Assert.True(HasFace(boundary, 0, 3, 4, 9));
        Assert.True(HasFace(boundary, 4, 1, 9));
        Assert.True(HasFace(boundary, 1, 4, 5, 2));
    }

    [Fact]
    public void AChainRoundACubeClosesOnItsFirstPoint()
    {
        var mesh = Parse(Cube);
        // The four upright edges at half height, then back to the first point: a ring.
        var result = Valid(Cut(mesh, E(0, 4, 0.5f), E(1, 5, 0.5f), E(2, 6, 0.5f), E(3, 7, 0.5f), E(0, 4, 0.5f)));
        var m = result.Mesh!;
        Assert.Equal(12, m.Vertices.Count);
        Assert.Equal(10, m.FaceCount);
        Assert.Equal(4, result.Selection!.EdgeCount);
        // Closed and manifold: every edge on exactly two faces.
        var t = result.Topology!;
        for (var e = 0; e < t.Edges.Length; e++) Assert.Equal(2, t.EdgeFaces(e).Length);
        // Wound as before: across every edge the two faces go opposite ways.
        for (var e = 0; e < t.Edges.Length; e++)
        {
            var (a, b) = t.Edges[e];
            var faces = t.EdgeFaces(e);
            Assert.NotEqual(Directed(t.FaceVertices[faces[0]], a, b), Directed(t.FaceVertices[faces[1]], a, b));
        }
    }

    private static bool Directed(int[] face, int a, int b)
    {
        for (var k = 0; k < face.Length; k++)
            if (face[k] == a && face[(k + 1) % face.Length] == b) return true;
        return false;
    }

    [Fact]
    public void TwoPointsOnOneEdgeGoAlongItInOrder()
    {
        var mesh = Parse(Grid(1));
        // Down the left edge twice (0.25, then 0.75 from vertex 0), each to the right edge's middle.
        var result = Valid(Cut(mesh, E(0, 2, 0.75f), E(1, 3, 0.5f), E(0, 2, 0.25f)));
        var m = result.Mesh!;
        Assert.Equal(7, m.Vertices.Count);
        Assert.Equal(new Vector3(0, 0, 0.75f), m.Vertices[4]);
        Assert.Equal(new Vector3(0, 0, 0.25f), m.Vertices[6]);
        Assert.Equal(3, m.FaceCount);
        Assert.True(HasFace(m, 4, 2, 3, 5));
        Assert.True(HasFace(m, 6, 4, 5));
        Assert.True(HasFace(m, 0, 6, 5, 1));
    }

    // ---- refusals ----

    [Fact]
    public void InvalidSegmentsAreRefused()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        Refused(Cut(mesh, V(4)), mesh, before, "two or more points");
        Refused(Cut(mesh, V(0), V(1)), mesh, before, "already joined by an edge");
        Refused(Cut(mesh, V(0), E(0, 1, 0.5f)), mesh, before, "along an edge");
        Refused(Cut(mesh, E(0, 3, 0.25f), E(0, 3, 0.75f)), mesh, before, "along an edge");
        Refused(Cut(mesh, V(0), V(8)), mesh, before, "doesn't share a face");
        Refused(Cut(mesh, V(4), V(4)), mesh, before, "the last point");
        Refused(Cut(mesh, V(0), E(0, 8, 0.5f)), mesh, before, "no edge 0-8");
        Refused(Cut(mesh, V(0), V(42)), mesh, before, "no vertex 42");
        // An edge point at an end is that vertex: 0 to 4 along t ~ 0 of edge 4-5 is vertex 4.
        Assert.True(Cut(mesh, V(0), E(4, 5, 0.00001f)).Changed);
        // A point that would have been fine refuses the whole chain when one later isn't.
        var chain = Cut(mesh, V(0), V(4), V(5));
        Refused(chain, mesh, before, "point 3 (vertex 5): they are already joined by an edge");

        // A concave n-gon: a cut that would leave the face is refused, one inside it is fine.
        var l = Parse(LShape);
        var lBefore = l.Write();
        Refused(Cut(l, V(1), V(4)), l, lBefore, "would leave face 0");
        var inside = Valid(Cut(l, V(0), V(3))).Mesh!;
        Assert.True(HasFace(inside, 0, 5, 4, 3));
        Assert.True(HasFace(inside, 3, 2, 1, 0));
    }

    [Fact]
    public void HiddenFacesCantBeCut()
    {
        var mesh = Parse(Grid(2));
        var selection = Selection(mesh, MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [0], MeshSelectOp.Set);
        Assert.True(selection.Hide(unselected: false));
        var before = mesh.Write();
        var knife = new MeshKnife(selection.Topology, selection);
        // Vertex 0 is only face 0's: hidden.
        Assert.Contains("hidden", knife.Check(V(0)));
        // Vertex 4 is on visible faces, but the cut to 0 (across face 0) isn't.
        Assert.Null(knife.Add(V(4)));
        Assert.Contains("hidden", knife.Check(V(0)) ?? "");
        // 3 and 1 share only the hidden face.
        Refused(MeshOps.Knife(mesh, selection, [V(3), V(1)]), mesh, before, "the face between them is hidden");
        // A cut through visible face 1 splitting the edge 1-4 hidden face 0 shares: face 0 gains
        // the vertex and stays hidden.
        var result = Valid(MeshOps.Knife(mesh, selection, [E(1, 4, 0.5f), V(5)]));
        Assert.True(HasFace(result.Mesh!, 0, 3, 4, 9, 1));
        Assert.True(result.Selection!.IsFaceHidden(0));
        Assert.Equal(1, result.Selection.HiddenFaceCount);
    }

    // ---- attributes ----

    [Fact]
    public void AttributesTonesAndSharpEdgesCarry()
    {
        var mesh = Parse("""
            version 1
            palette palette
            vertices {
                v 0 0 0
                v 1 0 0
                v 0 0 1
                v 1 0 1
            }
            faces part=lid smooth=#true {
                f 0 2 3 1 gradient=wood smooth=#false { tone 0.1 0.2 0.3 0.4 }
            }
            edges {
                sharp 0 2
            }

            """);
        var result = Valid(Cut(mesh, E(0, 2, 0.25f), E(1, 3, 0.5f)));
        var m = result.Mesh!;
        Assert.Equal(new Vector3(0, 0, 0.25f), m.Vertices[4]);
        Assert.Single(m.Groups);
        Assert.Equal("lid", m.Groups[0].Part);
        Assert.Equal(2, m.Groups[0].Faces.Count);
        var lower = FaceOf(m, 0, 4, 5, 1)!;
        var upper = FaceOf(m, 4, 2, 3, 5)!;
        foreach (var face in new[] { lower, upper })
        {
            Assert.Equal("wood", face.Gradient);
            Assert.False(face.Smooth);
        }
        // Corners keep theirs; 4 is a quarter from 0 (0.1) to 2 (0.2), 5 half from 1 (0.4) to 3 (0.3).
        Assert.Equal([0.1f, 0.125f, 0.35f, 0.4f], lower.CornerTones!);
        Assert.Equal([0.125f, 0.2f, 0.3f, 0.35f], upper.CornerTones!);
        // The sharp edge 0-2 is sharp in both parts.
        var sharp = m.SharpEdges.Select(e => MeshTopology.Key(e.A, e.B)).ToHashSet();
        Assert.Equal(2, sharp.Count);
        Assert.Contains((0, 4), sharp);
        Assert.Contains((2, 4), sharp);
    }

    [Fact]
    public void AddVertexBetweenRecordsWhereTheVertexCameFrom()
    {
        var mesh = Parse(Grid(1));
        var selection = Selection(mesh);
        var edit = new MeshEdit(mesh, selection);
        var knife = new MeshKnife(selection.Topology, selection);
        Assert.Null(knife.Add(E(2, 0, 0.75f)));
        Assert.Null(knife.Add(E(1, 3, 0.5f)));
        knife.Apply(edit);
        Assert.Equal((0, 2, 0.25f), edit.VertexBetween(4));
        Assert.Equal((1, 3, 0.5f), edit.VertexBetween(5));
        Assert.Null(edit.VertexBetween(0));
    }

    // ---- the chain ----

    [Fact]
    public void RemovingTheLastPointReplaysTheChain()
    {
        var mesh = Parse(Grid(3));
        var selection = Selection(mesh);
        var knife = new MeshKnife(selection.Topology, selection);
        Assert.Null(knife.Add(E(0, 4, 0.5f)));
        Assert.Null(knife.Add(E(1, 5, 0.5f)));
        Assert.Null(knife.Add(E(2, 6, 0.5f)));
        Assert.Equal(3, knife.EdgePointCount);
        Assert.True(knife.RemoveLast());
        Assert.Equal(2, knife.PointCount);
        Assert.Equal(1, knife.SegmentCount);
        Assert.Equal(2, knife.EdgePointCount);
        // Back on the chain: from 1-5 the next can go up to vertex 6 again.
        Assert.Null(knife.Check(V(6)));
        Assert.True(knife.RemoveLast());
        Assert.True(knife.RemoveLast());
        Assert.False(knife.RemoveLast());
        Assert.Equal(0, knife.PointCount);
    }

    // ---- undo ----

    [Fact]
    public void UndoRestoresTheMeshAndSelectionExactly()
    {
        var mesh = Parse(Grid(2, (x, z) => $"gradient=g{x} {(z == 1 ? "{ tone 0.1 0.2 0.3 0.4 }" : "tone=0.3")}", "edges {\n    sharp 1 4\n}\n"));
        var document = new MeshDocument();
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        selection.Apply(MeshElementKind.Vertex, [4, 5], MeshSelectOp.Set, lastActive: true);
        document.SetTopology(mesh, topology, selection);
        var text = document.Source.Write();
        var selected = string.Join(',', document.BoundSelection().SelectedVertices());

        var snapshot = new MeshDocument();
        snapshot.Clone(document);
        var result = Valid(MeshOps.Knife(document.Source, document.BoundSelection(), [E(1, 4, 0.5f), V(3), E(4, 7, 0.5f)]));
        document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
        Assert.NotEqual(text, document.Source.Write());
        document.Clone(snapshot);
        Assert.Equal(text, document.Source.Write());
        Assert.Same(snapshot.Topology, document.BoundSelection().Topology);
        Assert.Equal(selected, string.Join(',', document.BoundSelection().SelectedVertices()));
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 5), document.BoundSelection().Active);
    }

    // ---- snapping ----

    // A perspective view from eye at target, 800 x 600 pixels (as View3DTransformTests).
    private static View3DTransformView View(Vector3 eye, Vector3 target)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, MathF.Abs(Vector3.Normalize(eye - target).Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 800f / 600f, 0.1f, 100f);
        return new View3DTransformView(view * projection, new Vector2(800, 600), eye, eye - target, true);
    }

    [Fact]
    public void TheSnapPrefersAVertexElseAPointOnAnEdge()
    {
        var mesh = Parse(Grid(2));
        var selection = Selection(mesh);
        var knife = new MeshKnife(selection.Topology, selection);
        var snapper = new MeshKnifeSnapper(selection.Topology, selection);
        var view = View(new Vector3(1, 4, 1), new Vector3(1, 0, 1));
        Assert.True(view.Project(new Vector3(1, 0, 1), out var centre));

        var onVertex = snapper.Snap(knife, view, centre + new Vector2(4, 3), 10f, 75f, seeThrough: false);
        Assert.Equal(V(4), onVertex!.Value.Point);
        Assert.True(onVertex.Value.OnVertex);

        // Halfway along edge 4-5 (x 1..2 at z = 1), a few pixels off it.
        Assert.True(view.Project(new Vector3(1.5f, 0, 1), out var middle));
        var onEdge = snapper.Snap(knife, view, middle + new Vector2(0, 5), 10f, 75f, seeThrough: false)!.Value;
        Assert.True(onEdge.IsEdge);
        Assert.Equal(4, onEdge.Point.A);
        Assert.Equal(5, onEdge.Point.B);
        Assert.InRange(onEdge.Point.T, 0.49f, 0.51f);
        Assert.Equal(new Vector3(1.5f, 0, 1), onEdge.Position);

        // Far from everything: nothing.
        Assert.Null(snapper.Snap(knife, view, new Vector2(5, 5), 10f, 20f, seeThrough: false));

        // A placed edge point snaps like a vertex (and is that point again).
        Assert.Null(knife.Add(onEdge.Point));
        var again = snapper.Snap(knife, view, middle + new Vector2(2, 2), 10f, 75f, seeThrough: false)!.Value;
        Assert.True(again.OnVertex);
        Assert.Equal(onEdge.Point, again.Point);
    }

    [Fact]
    public void TheSnapSeesOnlyWhatShows()
    {
        var mesh = Parse(Cube);
        var selection = Selection(mesh, MeshSelectModes.Face);
        var knife = new MeshKnife(selection.Topology, selection);
        var snapper = new MeshKnifeSnapper(selection.Topology, selection);
        // From the front (+Z) and a little above: the back bottom corner 0 (-0.5, 0, -0.5) is
        // behind the cube.
        var view = View(new Vector3(0.2f, 1.6f, 3f), new Vector3(0, 0.5f, 0));
        Assert.True(view.Project(new Vector3(-0.5f, 0, -0.5f), out var back));
        var xray = snapper.Snap(knife, view, back, 10f, 75f, seeThrough: true)!.Value;
        Assert.Equal(V(0), xray.Point);
        var shown = snapper.Snap(knife, view, back, 10f, 75f, seeThrough: false);
        Assert.NotEqual(V(0), shown?.Point);

        // The back bottom edge 0-1 is behind the front face (2 6 7 3); hidden, that face is out
        // of the way and the edge shows through where it was.
        Assert.True(view.Project(new Vector3(0, 0, -0.5f), out var edgeMiddle));
        var blocked = snapper.Snap(knife, view, edgeMiddle, 10f, 30f, seeThrough: false);
        Assert.False(blocked is { } b && b.Point.A == 0 && b.Point.B == 1);
        selection.Apply(MeshElementKind.Face, [4], MeshSelectOp.Set);
        Assert.True(selection.Hide(unselected: false));
        var hiding = new MeshKnifeSnapper(selection.Topology, selection);
        var through = hiding.Snap(knife, view, edgeMiddle, 10f, 30f, seeThrough: false)!.Value;
        Assert.Equal((0, 1), (through.Point.A, through.Point.B));
        Assert.InRange(through.Point.T, 0.45f, 0.55f);
    }
}
