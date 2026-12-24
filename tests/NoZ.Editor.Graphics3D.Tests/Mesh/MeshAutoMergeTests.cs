//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Select Linked (Ctrl+A, MeshSelection.SelectLinked), MeshSelection.SelectLinkedWhere (Ctrl+A's colour step), the mesh editor's Ctrl snap on G
//  (MeshVertexSnapper) and Auto Merge on every confirmed G / R / S (MeshOps.FindWelds and
//  MeshOps.Weld): islands in each select mode, hidden elements neither crossed nor selected, a
//  vertex dropped on another welded into it, a triangle it collapses removed, near misses left
//  apart (the weld distance is 0.01 mm), the spatial hash against a search of every pair at a
//  weapon's, a level's and far coordinates, pairs already
//  together before the move left alone, undo through the document's snapshot, the cost on a
//  dense mesh, and targets that don't snap themselves keeping the view's increment snap.
//

using System.Diagnostics;
using System.Numerics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshAutoMergeTests(ITestOutputHelper output)
{
    // Two islands: a strip of three quads on y = 0 (vertices 0..7: 0 1 2 3 along x at z 0,
    // 4 5 6 7 at z 1; faces 0..2) and a quad apart at x 10 (vertices 8..11, face 3).
    private const string Islands = """
        version 1
        vertices {
            v 0 0 0
            v 1 0 0
            v 2 0 0
            v 3 0 0
            v 0 0 1
            v 1 0 1
            v 2 0 1
            v 3 0 1
            v 10 0 0
            v 11 0 0
            v 11 0 1
            v 10 0 1
        }
        faces {
            f 0 4 5 1
            f 1 5 6 2
            f 2 6 7 3
            f 8 11 10 9
        }

        """;

    private static MeshFile Parse(string text) => MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh");

    private static MeshSelection Selection(MeshFile mesh, MeshSelectModes modes)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(modes);
        return selection;
    }

    // ---- select linked by colour (Ctrl+A's first step) ----

    [Fact]
    public void SelectLinkedWhereWalksOnlyThroughTheSeedsColour()
    {
        // Island 0..2 (a strip): faces 0 and 2 one colour, 1 another; island 3 the first colour.
        var mesh = Parse(Islands);
        int[] colour = [0, 1, 0, 0];
        var faces = Selection(mesh, MeshSelectModes.Face);
        faces.Apply(MeshElementKind.Face, [0], MeshSelectOp.Set);
        // Face 1 stops the walk: face 2 is the same colour but only joined through it, island 3
        // not joined at all.
        Assert.False(faces.SelectLinkedWhere((seed, f) => colour[seed] == colour[f]));
        Assert.Equal([0], faces.SelectedFaces());
        // From face 1 nothing of its colour is joined; then the island step takes the strip.
        faces.Apply(MeshElementKind.Face, [1], MeshSelectOp.Set);
        Assert.False(faces.SelectLinkedWhere((seed, f) => colour[seed] == colour[f]));
        Assert.True(faces.SelectLinked());
        Assert.Equal([0, 1, 2], faces.SelectedFaces());
        // All one colour: the colour step takes the strip, from a vertex too (vertex mode).
        var vertices = Selection(mesh, MeshSelectModes.Vertex);
        vertices.Apply(MeshElementKind.Vertex, [0], MeshSelectOp.Set, lastActive: true);
        Assert.True(vertices.SelectLinkedWhere((_, _) => true));
        Assert.Equal([0, 1, 2], vertices.SelectedFaces());
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], vertices.SelectedVertices());
    }

    [Fact]
    public void SameColourIsTheGradientWhateverTheTone()
    {
        var a = new MeshFace { Vertices = [0, 1, 2], Gradient = "stone", Tone = 0.5f };
        Assert.True(MeshColour.Same(a, new MeshFace { Vertices = [3, 4, 5], Gradient = "stone", Tone = 0.51f }));
        Assert.True(MeshColour.Same(a, new MeshFace { Vertices = [3, 4, 5], Gradient = "stone", Tone = 0.9f }));
        Assert.False(MeshColour.Same(a, new MeshFace { Vertices = [3, 4, 5], Gradient = "moss", Tone = 0.5f }));
        Assert.True(MeshColour.Same(a, new MeshFace { Vertices = [3, 4, 5], Gradient = "stone", CornerTones = [0.4f, 0.5f, 0.6f] }));
    }

    [Fact]
    public void SelectFacesAddsByTheSelectModeAndSkipsHidden()
    {
        var mesh = Parse(Islands);
        var faces = Selection(mesh, MeshSelectModes.Face);
        faces.Apply(MeshElementKind.Face, [0], MeshSelectOp.Set);
        Assert.True(faces.SelectFaces(f => f is 2 or 3));
        Assert.Equal([0, 2, 3], faces.SelectedFaces());
        Assert.False(faces.SelectFaces(f => f is 2 or 3));          // nothing new
        // Vertex mode: the faces' vertices (a face flushes selected once all are).
        var vertices = Selection(mesh, MeshSelectModes.Vertex);
        Assert.True(vertices.SelectFaces(f => f == 3));
        Assert.Equal([8, 9, 10, 11], vertices.SelectedVertices());
        Assert.Equal([3], vertices.SelectedFaces());
        // A hidden face is never added.
        var hidden = Selection(mesh, MeshSelectModes.Face);
        hidden.Apply(MeshElementKind.Face, [1], MeshSelectOp.Set);
        hidden.Hide(unselected: false);
        Assert.False(hidden.SelectFaces(f => f == 1));
        Assert.Empty(hidden.SelectedFaces());
    }

    // ---- select linked ----

    [Fact]
    public void SelectLinkedTakesOnlyTheTouchedIslandInVertexMode()
    {
        var s = Selection(Parse(Islands), MeshSelectModes.Vertex);
        s.Apply(MeshElementKind.Vertex, [0], MeshSelectOp.Set, lastActive: true);
        Assert.True(s.SelectLinked());
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], s.SelectedVertices());
        Assert.Equal([0, 1, 2], s.SelectedFaces());
        Assert.Equal(10, s.EdgeCount);
        // The active vertex stays; again changes nothing.
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 0), s.Active);
        Assert.False(s.SelectLinked());
    }

    [Fact]
    public void SelectLinkedFromEdgesAndFaces()
    {
        var mesh = Parse(Islands);
        var edges = Selection(mesh, MeshSelectModes.Edge);
        edges.Apply(MeshElementKind.Edge, [edges.Topology.FindEdge(8, 9)], MeshSelectOp.Set);
        Assert.True(edges.SelectLinked());
        Assert.Equal(4, edges.EdgeCount);
        Assert.Equal([8, 9, 10, 11], edges.SelectedVertices());
        Assert.Equal([3], edges.SelectedFaces());

        var faces = Selection(mesh, MeshSelectModes.Face);
        faces.Apply(MeshElementKind.Face, [1], MeshSelectOp.Set);
        Assert.True(faces.SelectLinked());
        Assert.Equal([0, 1, 2], faces.SelectedFaces());

        // Both islands touched: both whole.
        faces.Apply(MeshElementKind.Face, [0, 3], MeshSelectOp.Set);
        faces.SelectLinked();
        Assert.Equal(4, faces.FaceCount);

        // Nothing selected: nothing.
        faces.DeselectAll();
        Assert.False(faces.SelectLinked());
    }

    [Fact]
    public void SelectLinkedNeitherCrossesNorSelectsHiddenElements()
    {
        var mesh = Parse(Islands);
        // Vertices 1 and 5 hidden (their edges and faces 0 and 1 with them): 0 reaches only 4.
        var s = Selection(mesh, MeshSelectModes.Vertex);
        s.Apply(MeshElementKind.Vertex, [1, 5], MeshSelectOp.Set);
        Assert.True(s.Hide(unselected: false));
        s.Apply(MeshElementKind.Vertex, [0], MeshSelectOp.Set);
        Assert.True(s.SelectLinked());
        Assert.Equal([0, 4], s.SelectedVertices());
        Assert.Equal(0, s.FaceCount);
        // From the far side: 2 3 6 7 and face 2, never the hidden ones.
        s.Apply(MeshElementKind.Vertex, [3], MeshSelectOp.Set);
        s.SelectLinked();
        Assert.Equal([2, 3, 6, 7], s.SelectedVertices());
        Assert.Equal([2], s.SelectedFaces());

        // Face mode: face 1 hidden; face 0 reaches nothing across it.
        var f = Selection(mesh, MeshSelectModes.Face);
        f.Apply(MeshElementKind.Face, [1], MeshSelectOp.Set);
        Assert.True(f.Hide(unselected: false));
        f.Apply(MeshElementKind.Face, [0], MeshSelectOp.Set);
        Assert.False(f.SelectLinked());
        Assert.Equal([0], f.SelectedFaces());
        f.Apply(MeshElementKind.Face, [2], MeshSelectOp.Set);
        Assert.False(f.SelectLinked());
        Assert.Equal([2], f.SelectedFaces());
    }

    // ---- weld ----

    // A quad made of two triangles: 0 (0 0 0), 1 (1 0 0), 2 (1 0 1), 3 (0 0 1).
    private const string TwoTriangles = """
        version 1
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 0 1
            v 0 0 1
        }
        faces {
            f 0 2 1 tone=0.2
            f 0 3 2 tone=0.7
        }

        """;

    private static Vector3[] Moved(MeshSelection s, Vector3 by)
    {
        var positions = (Vector3[])s.Topology.Positions.Clone();
        foreach (var v in s.SelectedVertices()) positions[v] += by;
        return positions;
    }

    [Fact]
    public void AVertexDroppedOnAnotherWeldsAndTheTriangleItCollapsesGoes()
    {
        var mesh = Parse(TwoTriangles);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        s.Apply(MeshElementKind.Vertex, [2], MeshSelectOp.Set, lastActive: true);
        var positions = Moved(s, new Vector3(0, 0, -1));
        var welds = MeshOps.FindWelds(s, positions, [2]);
        Assert.Equal(new Dictionary<int, int> { [2] = 1 }, welds);
        var result = MeshOps.Weld(mesh, s, positions, welds);
        Assert.True(result.Changed, result.Message);
        var m = result.Mesh!;
        Assert.Equal(3, m.Vertices.Count);
        Assert.Single(m.Faces);
        // 0 3 2 became 0 3 1, then 3 renumbered 2 (2 is gone).
        Assert.Equal([0, 2, 1], m.Faces.Single().Vertices);
        Assert.Equal(0.7f, m.Faces.Single().Tone);
        Assert.Equal(new Vector3(1, 0, 0), m.Vertices[1]);
        // The selection: the vertex it became, active.
        Assert.Equal([1], result.Selection!.SelectedVertices());
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 1), result.Selection.Active);
        Assert.Contains("1 faces collapsed", result.Message);
        // It reads back as written.
        Assert.Equal(m.Write(), Parse(m.Write()).Write());
    }

    [Fact]
    public void OnlyVerticesThatLandWeldAndHiddenOnesNever()
    {
        var mesh = Parse(Islands);
        // Vertex 3 and 7 (the strip's right end) moved +1 in x land on nothing.
        var s = Selection(mesh, MeshSelectModes.Vertex);
        s.Apply(MeshElementKind.Vertex, [3, 7], MeshSelectOp.Set);
        Assert.Empty(MeshOps.FindWelds(s, Moved(s, new Vector3(1, 0, 0)), [3, 7]));
        // Moved -1: onto 2 and 6, both weld; the strip's last quad collapses.
        var positions = Moved(s, new Vector3(-1, 0, 0));
        var welds = MeshOps.FindWelds(s, positions, [3, 7]);
        Assert.Equal(new Dictionary<int, int> { [3] = 2, [7] = 6 }, welds);
        var result = MeshOps.Weld(mesh, s, positions, welds);
        Assert.True(result.Changed);
        Assert.Equal(10, result.Mesh!.Vertices.Count);
        Assert.Equal(3, result.Mesh.FaceCount);

        // Within the weld distance (0.01 mm): still a weld; farther: none.
        Assert.Equal(0.00001f, MeshOps.WeldDistance);
        Assert.Equal(2, MeshOps.FindWelds(s, Moved(s, new Vector3(-1.000008f, 0, 0)), [3, 7]).Count);
        Assert.Empty(MeshOps.FindWelds(s, Moved(s, new Vector3(-1.000015f, 0, 0)), [3, 7]));

        // A hidden vertex is never a target.
        var hidden = Selection(mesh, MeshSelectModes.Vertex);
        hidden.Apply(MeshElementKind.Vertex, [2], MeshSelectOp.Set);
        Assert.True(hidden.Hide(unselected: false));
        hidden.Apply(MeshElementKind.Vertex, [3, 7], MeshSelectOp.Set);
        Assert.Equal(new Dictionary<int, int> { [7] = 6 }, MeshOps.FindWelds(hidden, Moved(hidden, new Vector3(-1, 0, 0)), [3, 7]));
    }

    // ---- the weld distance: only on it ----

    [Fact]
    public void NearMissesStayApartAndOnlyContactWelds()
    {
        // Vertex 3 (3 0 0) moved onto, or beside, vertex 2 (2 0 0).
        var mesh = Parse(Islands);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        s.Apply(MeshElementKind.Vertex, [3], MeshSelectOp.Set);
        var before = s.Topology.Positions;
        var at2 = before[2];
        Dictionary<int, int> Lands(Vector3 at)
        {
            var positions = (Vector3[])before.Clone();
            positions[3] = at;
            return MeshOps.FindWelds(s, positions, [3], before);
        }
        // A drag's end as the commit rounds it (MeshFile.RoundPosition, 0.1 mm).
        static Vector3 Rounded(Vector3 p) => new(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
        var onto = new Dictionary<int, int> { [3] = 2 };

        // The user's near misses, welded at 1 mm: half a millimetre off, and one step of the
        // 0.1 mm grid off, along an axis or not.
        Assert.Empty(Lands(at2 + new Vector3(0.0005f, 0, 0)));
        Assert.Empty(Lands(at2 + new Vector3(0, 0.0003f, -0.0004f)));
        Assert.Empty(Lands(Rounded(at2 + new Vector3(0.0001f, 0, 0))));
        Assert.Empty(Lands(Rounded(at2 + new Vector3(-0.00007f, 0.00012f, 0.00006f))));

        // On it: a typed move, or a drag that rounds onto it, welds.
        Assert.Equal(onto, Lands(at2));
        Assert.Equal(onto, Lands(Rounded(at2 + new Vector3(0.00004f, -0.00003f, 0.00002f))));

        // Within 0.01 mm (3D, not per axis) welds; past it nothing.
        Assert.Equal(onto, Lands(at2 + new Vector3(0.000008f, 0, 0)));
        Assert.Equal(onto, Lands(at2 + new Vector3(0.000005f, 0.000005f, -0.000005f)));     // 0.0087 mm
        Assert.Empty(Lands(at2 + new Vector3(0.000012f, 0, 0)));
        Assert.Empty(Lands(at2 + new Vector3(0.0000065f, -0.0000065f, 0.0000065f)));        // 0.0113 mm

        // Two vertices half a millimetre apart before (a near miss of an earlier move, apart
        // now that it no longer welded): put on each other they weld, being no longer "together
        // before the move".
        var nearMiss = (Vector3[])before.Clone();
        nearMiss[3] = at2 + new Vector3(0.0005f, 0, 0);
        var put = (Vector3[])nearMiss.Clone();
        put[3] = at2;
        Assert.Equal(onto, MeshOps.FindWelds(s, put, [3], nearMiss));
    }

    [Theory]
    [InlineData(0.4f, 1)]       // a weapon's size, about the origin
    [InlineData(150f, 2)]       // a level's
    [InlineData(5000f, 3)]      // far out: floats coarser than the distance
    public void TheHashFindsWhatASearchOfEveryPairFinds(float extent, int seed)
    {
        // Triangles anywhere within the extent; the first half's vertices move, a third of them
        // onto an unmoved vertex within the distance, a third just past it, the rest anywhere. The
        // weld hash's answer is the brute search's (nearest within the distance, the lowest index
        // on a tie), whichever cells the offsets cross.
        const int triangles = 600;
        var text = new StringBuilder("version 1\nvertices {\n");
        for (var i = 0; i < triangles * 3; i++)
            text.Append(FormattableString.Invariant($"    v {i} {(i % 3 == 1 ? 1 : 0)} {(i % 3 == 2 ? 1 : 0)}\n"));
        text.Append("}\nfaces {\n");
        for (var f = 0; f < triangles; f++) text.Append($"    f {3 * f} {3 * f + 1} {3 * f + 2}\n");
        text.Append("}\n");
        var s = Selection(MeshFile.Parse(text.ToString(), "spread.mesh"), MeshSelectModes.Vertex);
        var count = s.Topology.VertexCount;
        Assert.Equal(triangles * 3, count);

        var random = new Random(seed);
        float Coord() => (float)((random.NextDouble() * 2 - 1) * extent);
        Vector3 Direction()
        {
            var dir = new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f);
            return dir.LengthSquared() > 1e-6f ? Vector3.Normalize(dir) : Vector3.UnitX;
        }
        var positions = new Vector3[count];
        for (var v = 0; v < count; v++) positions[v] = new Vector3(Coord(), Coord(), Coord());
        var half = count / 2;
        var moved = Enumerable.Range(0, half).ToArray();
        var d = MeshOps.WeldDistance;
        for (var v = 0; v < half; v++)
        {
            var target = positions[half + random.Next(count - half)];
            positions[v] = (v % 3) switch
            {
                0 => target + Direction() * (d * (float)random.NextDouble() * 0.9f),
                1 => target + Direction() * (d * (1.1f + (float)random.NextDouble())),
                _ => positions[v],
            };
        }

        var expected = new Dictionary<int, int>();
        foreach (var v in moved)
        {
            var best = -1;
            var bestDistance = d;
            for (var u = half; u < count; u++)
            {
                var distance = Vector3.Distance(positions[u], positions[v]);
                if (distance < bestDistance || (distance == bestDistance && best < 0)) { best = u; bestDistance = distance; }
            }
            if (best >= 0) expected[v] = best;
        }
        var welds = MeshOps.FindWelds(s, positions, moved);
        output.WriteLine(FormattableString.Invariant($"extent {extent} m: {welds.Count} of {half} moved vertices weld"));
        Assert.Equal(expected.OrderBy(p => p.Key), welds.OrderBy(p => p.Key));
        // Most of those put within the distance weld (past 128 m a float's step is wider than the
        // distance, so an offset there rounds onto its target or a step off it; at 5 km "just
        // past it" rounds onto it too).
        Assert.True(welds.Count >= half / 4, $"{welds.Count} welds");
    }

    [Fact]
    public void FaceModeWeldsByVertexAndKeepsTheFaces()
    {
        // The far quad (face 3) dropped so its corner 8 lands on corner 3 of the strip.
        var mesh = Parse(Islands);
        var s = Selection(mesh, MeshSelectModes.Face);
        s.Apply(MeshElementKind.Face, [3], MeshSelectOp.Set, lastActive: true);
        var positions = Moved(s, new Vector3(-7, 0, 0));
        var welds = MeshOps.FindWelds(s, positions, [8, 9, 10, 11]);
        // 8 lands on 3, 11 on 7: both weld (Auto Merge takes every vertex that landed).
        Assert.Equal(new Dictionary<int, int> { [8] = 3, [11] = 7 }, welds);
        var result = MeshOps.Weld(mesh, s, positions, welds);
        Assert.True(result.Changed);
        Assert.Equal(10, result.Mesh!.Vertices.Count);
        Assert.Equal(4, result.Mesh.FaceCount);
        Assert.Equal([3], result.Selection!.SelectedFaces());
    }

    [Fact]
    public void UndoRestoresTheMeshBeforeTheWeld()
    {
        var mesh = Parse(TwoTriangles);
        var document = new MeshDocument();
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        selection.Apply(MeshElementKind.Vertex, [2], MeshSelectOp.Set, lastActive: true);
        document.SetTopology(mesh, topology, selection);
        var text = document.Source.Write();

        // Undo.Record's snapshot, the commit, then Undo's restore.
        var snapshot = new MeshDocument();
        snapshot.Clone(document);
        var s = document.BoundSelection();
        var positions = Moved(s, new Vector3(0, 0, -1));
        var result = MeshOps.Weld(document.Source, s, positions, MeshOps.FindWelds(s, positions, [2]));
        document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
        Assert.Equal(3, document.Source.Vertices.Count);
        document.Clone(snapshot);
        Assert.Equal(text, document.Source.Write());
        Assert.Equal([2], document.BoundSelection().SelectedVertices());
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 2), document.BoundSelection().Active);
    }

    // ---- the snap ----

    private static View3DTransformView TopView()
    {
        var eye = new Vector3(1.5f, 10f, 0.5f);
        var target = new Vector3(1.5f, 0f, 0.5f);
        var view = Matrix4x4.CreateLookAt(eye, target, -Vector3.UnitZ);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 800f / 600f, 0.1f, 100f);
        return new View3DTransformView(view * projection, new Vector2(800, 600), eye, eye - target, true);
    }

    [Fact]
    public void TheSnapTakesTheNearestShownVertexNotMovingOrHidden()
    {
        var mesh = Parse(Islands);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        var view = TopView();
        Assert.True(view.Project(s.Topology.Positions[2], out var at2));
        Assert.True(view.Project(s.Topology.Positions[1], out var at1));
        var snapper = new MeshVertexSnapper(s.Topology, s, [3, 7]);
        Assert.Equal(2, snapper.Nearest(view, at2 + new Vector2(3, -2), 14f, seeThrough: false));
        Assert.Equal(-1, snapper.Nearest(view, (at1 + at2) * 0.5f, 14f, seeThrough: false));
        // A moving vertex is never a target.
        Assert.Equal(-1, new MeshVertexSnapper(s.Topology, s, [2]).Nearest(view, at2, 14f, seeThrough: false));
        // Nor a hidden one.
        s.Apply(MeshElementKind.Vertex, [2], MeshSelectOp.Set);
        s.Hide(unselected: false);
        Assert.Equal(-1, new MeshVertexSnapper(s.Topology, s, [3]).Nearest(view, at2, 14f, seeThrough: false));
    }

    [Fact]
    public void TheSnapSeesThroughOnlyWithXRay()
    {
        // A quad 1 m above vertex 5 of the strip hides it from above.
        // A checkout with CRLF line endings puts them in the literal too: normalised first, so the
        // replacements find their lines.
        var text = Islands.Replace("\r\n", "\n").Replace("    v 10 0 1\n", "    v 10 0 1\n    v 0.5 1 0.5\n    v 1.5 1 0.5\n    v 1.5 1 1.5\n    v 0.5 1 1.5\n")
            .Replace("    f 8 11 10 9\n", "    f 8 11 10 9\n    f 12 15 14 13\n");
        var mesh = Parse(text);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        Assert.Equal(16, s.Topology.VertexCount);
        var view = TopView();
        Assert.True(view.Project(s.Topology.Positions[5], out var at5));
        var snapper = new MeshVertexSnapper(s.Topology, s, [8, 9, 10, 11]);
        Assert.Equal(5, snapper.Nearest(view, at5, 4f, seeThrough: true));
        Assert.Equal(-1, snapper.Nearest(view, at5, 4f, seeThrough: false));
        // The cover moving away (its vertices moved) no longer hides it.
        Assert.Equal(5, new MeshVertexSnapper(s.Topology, s, [12, 13, 14, 15]).Nearest(view, at5, 4f, seeThrough: false));
    }
    // ---- auto merge: only pairs that came together ----

    [Fact]
    public void PairsAlreadyTogetherBeforeTheMoveStayApart()
    {
        // A triangle beside the strip whose corner 12 sits on the strip's corner 3 (a split seam,
        // as generated meshes have).
        var text = Islands.Replace("\r\n", "\n").Replace("    v 10 0 1\n", "    v 10 0 1\n    v 3 0 0\n    v 4 0 0\n    v 4 0 1\n")
            .Replace("    f 8 11 10 9\n", "    f 8 11 10 9\n    f 12 14 13\n");
        var mesh = Parse(text);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        Assert.Equal(15, s.Topology.VertexCount);
        var before = s.Topology.Positions;
        s.Apply(MeshElementKind.Vertex, [3], MeshSelectOp.Set);

        // Nudged 0.004 mm: within the distance of 12, but they were together already: no weld
        // (without the rule they would fuse).
        var nudged = Moved(s, new Vector3(0.000004f, 0, 0));
        Assert.Equal(new Dictionary<int, int> { [3] = 12 }, MeshOps.FindWelds(s, nudged, [3]));
        Assert.Empty(MeshOps.FindWelds(s, nudged, [3], before));

        // Moved onto 13, a vertex it wasn't near: welded.
        Assert.Equal(new Dictionary<int, int> { [3] = 13 }, MeshOps.FindWelds(s, Moved(s, new Vector3(1, 0, 0)), [3], before));

        // The seam moved together (both ends selected): moved vertices never weld into each other.
        s.Apply(MeshElementKind.Vertex, [3, 7, 12, 13, 14], MeshSelectOp.Set);
        Assert.Empty(MeshOps.FindWelds(s, Moved(s, new Vector3(0, 0.0002f, 0)), [3, 7, 12, 13, 14], before));
        // Scaled about vertex 3 (it stays where it was): the seam still isn't fused.
        s.Apply(MeshElementKind.Vertex, [12, 13, 14], MeshSelectOp.Set);
        var scaled = (Vector3[])before.Clone();
        foreach (var v in new[] { 13, 14 }) scaled[v] = before[12] + (before[v] - before[12]) * 0.5f;
        Assert.Empty(MeshOps.FindWelds(s, scaled, [12, 13, 14], before));
    }

    // ---- cost on a dense mesh ----

    // An n x n grid of quads, 1 m across, gently waved.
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

    [Fact]
    public void AutoMergeIsCheapOnADenseMesh()
    {
        // 224 x 224 = 50,176 vertices. The right half moved a column left (0.003 mm short): only
        // the middle column lands on vertices that didn't move.
        const int n = 223;
        var mesh = DenseGrid(n);
        var s = Selection(mesh, MeshSelectModes.Vertex);
        var t = s.Topology;
        Assert.Equal((n + 1) * (n + 1), t.VertexCount);
        var moved = new List<int>();
        for (var z = 0; z <= n; z++)
            for (var x = n / 2; x <= n; x++) moved.Add(z * (n + 1) + x);
        var positions = (Vector3[])t.Positions.Clone();
        foreach (var v in moved) positions[v] = t.Positions[v - 1] + new Vector3(0.000003f, 0, 0);

        MeshOps.FindWelds(s, positions, moved, t.Positions);       // warm up
        var clock = Stopwatch.StartNew();
        const int runs = 5;
        Dictionary<int, int> welds = [];
        for (var i = 0; i < runs; i++) welds = MeshOps.FindWelds(s, positions, moved, t.Positions);
        var findMs = clock.Elapsed.TotalMilliseconds / runs;
        Assert.Equal(n + 1, welds.Count);
        foreach (var (v, into) in welds) Assert.Equal(v - 1, into);

        // Everything moved (nothing to land on) and nothing moved but a vertex: as cheap.
        var all = Enumerable.Range(0, t.VertexCount).ToArray();
        clock.Restart();
        Assert.Empty(MeshOps.FindWelds(s, positions, all, t.Positions));
        var allMs = clock.Elapsed.TotalMilliseconds;

        clock.Restart();
        var result = MeshOps.Weld(mesh, s, positions, welds);
        var weldMs = clock.Elapsed.TotalMilliseconds;
        Assert.True(result.Changed, result.Message);
        Assert.Equal(t.VertexCount - (n + 1), result.Mesh!.Vertices.Count);
        Assert.Equal(n * n - n, result.Mesh.FaceCount);

        output.WriteLine(FormattableString.Invariant($"{t.VertexCount} vertices: find welds {findMs:0.0} ms ({moved.Count} moved, {welds.Count} welds), everything moved {allMs:0.0} ms, weld {weldMs:0.0} ms"));
        // Generous bounds for a debug build on a busy machine; a quadratic search takes seconds.
        Assert.True(findMs < 250, $"find welds took {findMs:0.0} ms");
        Assert.True(allMs < 250, $"find welds (everything moved) took {allMs:0.0} ms");
    }

    // ---- the view's transform ----

    [Fact]
    public void TargetsKeepTheIncrementSnapUnlessTheySnapThemselves()
    {
        IView3DTransformTarget target = new PlainTarget();
        Assert.False(target.SnapsMove);
        Assert.Null(target.SnapMove(TopView(), Vector2.Zero, Vector2.One, snapping: true, out var label));
        Assert.Null(label);
    }

    private sealed class PlainTarget : IView3DTransformTarget
    {
        public void CollectTransformPoints(List<Vector3> points) { }
        public void PreviewTransform(in View3DTransformDelta delta) { }
        public void CommitTransform(in View3DTransformDelta delta) { }
        public void CancelTransform() { }
    }
}
