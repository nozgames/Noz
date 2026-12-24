//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edit-mode selection (MeshSelection.cs), Blender's rules: the unique edge table from the
//  faces' loops, flushing between vertices, edges and faces, select mode changes, clicks,
//  boxes and keeping a selection valid when the mesh changes.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshSelectionTests
{
    // A unit cube: 8 vertices, 6 quads, 12 edges. Face 0 is the bottom (0 1 2 3), face 1 the top.
    private const string Cube = """
        version 1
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
            f 0 1 2 3
            f 4 7 6 5
            f 0 4 5 1
            f 1 5 6 2
            f 2 6 7 3
            f 3 7 4 0
        }
        edges {
            sharp 0 1
        }

        """;

    private static MeshTopology Topology(string text) =>
        MeshTopology.Build(MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh"));

    private static MeshSelection Select(MeshSelectModes modes = MeshSelectModes.Vertex)
    {
        var selection = new MeshSelection(Topology(Cube));
        selection.SetModes(modes);
        return selection;
    }

    private static MeshElement V(int i) => new(MeshElementKind.Vertex, i);
    private static MeshElement E(MeshSelection s, int a, int b) => new(MeshElementKind.Edge, s.Topology.FindEdge(a, b));
    private static MeshElement F(int i) => new(MeshElementKind.Face, i);

    [Fact]
    public void EdgeTableCountsSharedEdgesOnce()
    {
        var t = Topology(Cube);
        Assert.Equal(8, t.VertexCount);
        Assert.Equal(6, t.FaceCount);
        Assert.Equal(12, t.Edges.Length);
        Assert.Equal(12, t.Edges.Distinct().Count());
        // Every edge of a closed cube has two faces.
        for (var e = 0; e < t.Edges.Length; e++)
            Assert.Equal(2, t.EdgeFaces(e).Length);
        // The first face's loop gives the first edges, in its order.
        Assert.Equal((0, 1), t.Edges[0]);
        Assert.Equal((1, 2), t.Edges[1]);
        Assert.Equal([0, 1, 2, 3], t.FaceEdges[0]);
        Assert.True(t.EdgeSharp[t.FindEdge(1, 0)]);
        Assert.Equal(1, t.EdgeSharp.Count(s => s));
        Assert.Equal(-1, t.FindEdge(0, 6));
    }

    [Fact]
    public void UnusableFacesStayInPlaceButCantBeSelected()
    {
        var t = Topology("""
            version 1
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 1 0
            }
            faces {
                f 0 1 9
                f 0 1 2
            }

            """);
        Assert.Equal(2, t.FaceCount);
        Assert.False(t.IsFaceUsable(0));
        Assert.True(t.IsFaceUsable(1));
        Assert.Equal(3, t.Edges.Length);
        var s = new MeshSelection(t);
        s.SetModes(MeshSelectModes.Face);
        s.SelectAll();
        Assert.False(s.IsFaceSelected(0));
        Assert.True(s.IsFaceSelected(1));
    }

    [Fact]
    public void VertexModeFlushesUp()
    {
        var s = Select();
        s.Apply(MeshElementKind.Vertex, [0, 1, 2], MeshSelectOp.Set);
        Assert.Equal(3, s.VertexCount);
        Assert.Equal(2, s.EdgeCount);       // 0-1, 1-2; not 2-0 (no such edge)
        Assert.Equal(0, s.FaceCount);
        s.Apply(MeshElementKind.Vertex, [3], MeshSelectOp.Add);
        Assert.Equal(4, s.EdgeCount);
        Assert.Equal(1, s.FaceCount);
        Assert.True(s.IsFaceSelected(0));
    }

    [Fact]
    public void SelectingAFaceSelectsItsEdgesAndVertices()
    {
        foreach (var modes in new[] { MeshSelectModes.Vertex, MeshSelectModes.Edge, MeshSelectModes.Face })
        {
            var s = Select(modes);
            s.Set(F(1), true);
            Assert.Equal(4, s.VertexCount);
            Assert.Equal(4, s.EdgeCount);
            Assert.Equal(1, s.FaceCount);
            foreach (var v in new[] { 4, 5, 6, 7 }) Assert.True(s.IsVertexSelected(v));
        }
    }

    [Fact]
    public void EdgeModeFlushesFacesFromAllTheirEdges()
    {
        var s = Select(MeshSelectModes.Edge);
        s.Apply([E(s, 0, 1), E(s, 1, 2), E(s, 2, 3)], MeshSelectOp.Set);
        Assert.Equal(4, s.VertexCount);     // the ends of the three edges
        Assert.Equal(0, s.FaceCount);       // the fourth edge isn't selected (vertex mode would select the face)
        s.Apply([E(s, 3, 0)], MeshSelectOp.Add);
        Assert.True(s.IsFaceSelected(0));
    }

    [Fact]
    public void DeselectingAFaceInEdgeModeKeepsEdgesOfOtherSelectedFaces()
    {
        var s = Select(MeshSelectModes.Edge);
        s.Apply([F(0), F(2)], MeshSelectOp.Set);    // bottom and front share edge 0-1
        Assert.Equal(7, s.EdgeCount);
        s.Apply([F(0)], MeshSelectOp.Subtract);
        Assert.True(s.IsEdgeSelected(E(s, 0, 1).Index));
        Assert.True(s.IsFaceSelected(2));
        Assert.False(s.IsFaceSelected(0));
        Assert.Equal(4, s.EdgeCount);
        // Both at once: the shared edge goes too.
        s.Apply([F(0), F(2)], MeshSelectOp.Set);
        s.Apply([F(0), F(2)], MeshSelectOp.Subtract);
        Assert.True(s.IsEmpty);
    }

    [Fact]
    public void FaceModeDeselectKeepsSharedVertices()
    {
        var s = Select(MeshSelectModes.Face);
        s.Apply([F(0), F(2)], MeshSelectOp.Set);
        Assert.Equal(6, s.VertexCount);
        s.Apply([F(0)], MeshSelectOp.Subtract);
        Assert.Equal(4, s.VertexCount);
        Assert.True(s.IsVertexSelected(0));
        Assert.True(s.IsVertexSelected(1));
    }

    [Fact]
    public void ModeChangesConvertAsBlender()
    {
        // Vertex to edge: the edges with both ends selected.
        var s = Select();
        s.Apply(MeshElementKind.Vertex, [0, 1, 2], MeshSelectOp.Set);
        s.SetModes(MeshSelectModes.Edge);
        Assert.Equal(2, s.EdgeCount);
        Assert.Equal(3, s.VertexCount);
        Assert.Equal(0, s.FaceCount);

        // Vertex to face: the faces with every corner selected (and only their vertices stay).
        s = Select();
        s.Apply(MeshElementKind.Vertex, [0, 1, 2, 3, 4], MeshSelectOp.Set);
        s.SetModes(MeshSelectModes.Face);
        Assert.Equal(1, s.FaceCount);
        Assert.Equal(4, s.VertexCount);
        Assert.False(s.IsVertexSelected(4));

        // Face down to vertex: the faces' vertices; the faces stay (all their vertices are).
        s = Select(MeshSelectModes.Face);
        s.Set(F(1), true);
        s.SetModes(MeshSelectModes.Vertex);
        Assert.Equal(4, s.VertexCount);
        Assert.Equal(4, s.EdgeCount);
        Assert.True(s.IsFaceSelected(1));

        // Edge down to vertex: the edges' ends.
        s = Select(MeshSelectModes.Edge);
        s.Set(E(s, 4, 5), true);
        s.SetModes(MeshSelectModes.Vertex);
        Assert.Equal(2, s.VertexCount);
        Assert.Equal(1, s.EdgeCount);
    }

    [Fact]
    public void ModesAreAFlagSet()
    {
        var s = Select();
        s.ToggleMode(MeshSelectModes.Face);
        Assert.Equal(MeshSelectModes.Vertex | MeshSelectModes.Face, s.Modes);
        Assert.Equal(MeshElementKind.Vertex, s.Primary);
        s.ToggleMode(MeshSelectModes.Vertex);
        Assert.Equal(MeshSelectModes.Face, s.Modes);
        s.ToggleMode(MeshSelectModes.Face);    // never the last one off
        Assert.Equal(MeshSelectModes.Face, s.Modes);
        Assert.True(MeshSelection.TryParseModes("vertex+edge", out var modes));
        Assert.Equal(MeshSelectModes.Vertex | MeshSelectModes.Edge, modes);
        Assert.Equal("vertex+edge", MeshSelection.ModesText(modes));
    }

    [Fact]
    public void ClickReplacesTogglesAndActivates()
    {
        var s = Select();
        s.Click(V(0), extend: false);
        Assert.Equal(V(0), s.Active);
        s.Click(V(1), extend: false);
        Assert.Equal(1, s.VertexCount);
        Assert.Equal(V(1), s.Active);

        // Shift: an unselected one is added and made active.
        s.Click(V(2), extend: true);
        Assert.Equal(2, s.VertexCount);
        Assert.Equal(V(2), s.Active);
        // A selected one that isn't active becomes active.
        s.Click(V(1), extend: true);
        Assert.Equal(2, s.VertexCount);
        Assert.Equal(V(1), s.Active);
        // The active one is deselected.
        s.Click(V(1), extend: true);
        Assert.False(s.IsVertexSelected(1));
        Assert.True(s.Active.IsNone);

        // Nothing: Shift keeps the selection, a plain click deselects all.
        s.Click(MeshElement.None, extend: true);
        Assert.Equal(1, s.VertexCount);
        s.Click(MeshElement.None, extend: false);
        Assert.True(s.IsEmpty);
    }

    [Fact]
    public void ActiveIsDroppedWhenDeselected()
    {
        var s = Select(MeshSelectModes.Face);
        s.Click(F(0), extend: false);
        Assert.Equal(F(0), s.Active);
        s.Invert();
        Assert.Equal(5, s.FaceCount);
        Assert.True(s.Active.IsNone);
    }

    [Fact]
    public void BoxSetAddSubtract()
    {
        var s = Select();
        s.Click(V(7), extend: false);
        s.Apply([V(0), V(1)], MeshSelectOp.Set);
        Assert.Equal(2, s.VertexCount);
        Assert.True(s.Active.IsNone);
        s.Click(V(1), extend: true);    // active 1
        s.Apply([V(2), V(3)], MeshSelectOp.Add);
        Assert.Equal(4, s.VertexCount);
        Assert.Equal(V(1), s.Active);
        Assert.True(s.IsFaceSelected(0));
        s.Apply([V(1)], MeshSelectOp.Subtract);
        Assert.Equal(3, s.VertexCount);
        Assert.False(s.IsFaceSelected(0));
        Assert.True(s.Active.IsNone);
    }

    [Fact]
    public void SelectAllInvertBounds()
    {
        var s = Select(MeshSelectModes.Edge);
        Assert.Null(s.Bounds());
        s.SelectAll();
        Assert.Equal(12, s.EdgeCount);
        Assert.Equal(6, s.FaceCount);
        Assert.Equal(8, s.VertexCount);
        var bounds = s.Bounds()!.Value;
        Assert.Equal(new System.Numerics.Vector3(-0.5f, 0f, -0.5f), bounds.Min);
        Assert.Equal(new System.Numerics.Vector3(0.5f, 1f, 0.5f), bounds.Max);
        s.Invert();
        Assert.True(s.IsEmpty);
        s.DeselectAll();
        Assert.True(s.IsEmpty);
    }

    [Fact]
    public void CloneCopyFromAndRevisions()
    {
        var s = Select();
        s.Click(V(3), extend: false);
        var copy = s.Clone();
        Assert.True(copy.SameAs(s));
        copy.Click(V(4), extend: true);
        Assert.False(copy.SameAs(s));
        Assert.NotEqual(s.Revision, copy.Revision);
        var before = s.Revision;
        s.CopyFrom(copy);
        Assert.True(s.SameAs(copy));
        Assert.NotEqual(before, s.Revision);
    }

    [Fact]
    public void BindKeepsWhatStillFitsWhenTheMeshChanges()
    {
        var s = Select(MeshSelectModes.Edge);
        s.Set(E(s, 4, 7), true);
        s.Set(E(s, 2, 6), true);
        // The same shape again (a reload of an unchanged file): everything stays.
        s.Bind(Topology(Cube));
        Assert.Equal(2, s.EdgeCount);

        // The bottom face gone and the faces reordered: edges follow their ends.
        var changed = Topology("""
            version 1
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
                f 2 6 7 3
                f 4 7 6 5
            }

            """);
        s.Bind(changed);
        Assert.Equal(2, s.EdgeCount);
        Assert.True(s.IsEdgeSelected(changed.FindEdge(4, 7)));
        Assert.True(s.IsEdgeSelected(changed.FindEdge(2, 6)));

        // Fewer vertices: the rest are dropped (and what was made of them).
        var vertices = new MeshSelection(Topology(Cube));
        vertices.Apply(MeshElementKind.Vertex, [6, 7], MeshSelectOp.Set, lastActive: true);
        Assert.Equal(V(7), vertices.Active);
        vertices.Bind(Topology("""
            version 1
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 1 0
                v 0 1 0
                v 0 2 0
                v 1 2 0
                v 1 3 0
            }
            faces {
                f 0 1 2 3
            }

            """));
        Assert.Equal(1, vertices.VertexCount);
        Assert.True(vertices.IsVertexSelected(6));
        Assert.True(vertices.Active.IsNone);
    }

    // ---- hiding (Blender's H / Shift+H / Alt+H) ----

    [Fact]
    public void HidingAVertexHidesItsEdgesAndFacesAndDeselectsThem()
    {
        var s = Select();
        s.Apply([V(0), V(1)], MeshSelectOp.Set);
        Assert.True(s.Hide(unselected: false));
        Assert.Equal(2, s.HiddenVertexCount);
        // Vertices 0 and 1 have 5 edges (0-1, 1-2, 0-3, 0-4, 1-5) and 4 faces (bottom, two sides front/right/left).
        Assert.Equal(5, s.HiddenEdgeCount);
        Assert.Equal(4, s.HiddenFaceCount);
        Assert.True(s.IsHidden(E(s, 0, 1)));
        Assert.True(s.IsHidden(F(0)));
        Assert.False(s.IsHidden(F(1)));
        Assert.True(s.IsEmpty);
        Assert.False(s.Hide(unselected: false));   // nothing selected: nothing to hide
    }

    [Fact]
    public void HidingAFaceInFaceModeHidesOnlyWhatNoVisibleFaceHas()
    {
        var s = Select(MeshSelectModes.Face);
        s.Set(F(0), true);
        s.Hide(unselected: false);
        // The bottom alone: each of its edges and corners is still on a visible side.
        Assert.Equal(1, s.HiddenFaceCount);
        Assert.Equal(0, s.HiddenEdgeCount);
        Assert.Equal(0, s.HiddenVertexCount);
        // Then the four sides: the bottom's edges and corners have no visible face left.
        s.Apply([F(2), F(3), F(4), F(5)], MeshSelectOp.Set);
        s.Hide(unselected: false);
        Assert.Equal(5, s.HiddenFaceCount);
        Assert.Equal(8, s.HiddenEdgeCount);        // the bottom's 4 and the 4 uprights; the top's 4 stay
        Assert.Equal(4, s.HiddenVertexCount);      // the bottom's corners; the top's stay with it
        Assert.False(s.IsVertexHidden(4));
        Assert.False(s.IsHidden(E(s, 4, 5)));
        Assert.True(s.IsHidden(E(s, 0, 4)));
    }

    [Fact]
    public void HidingAnEdgeHidesItsFacesAndEndsWithoutVisibleEdges()
    {
        var s = Select(MeshSelectModes.Edge);
        s.Set(E(s, 0, 1), true);
        s.Hide(unselected: false);
        Assert.Equal(1, s.HiddenEdgeCount);
        Assert.Equal(2, s.HiddenFaceCount);        // the bottom and the front
        Assert.Equal(0, s.HiddenVertexCount);      // 0 and 1 have other edges
        s.Apply([E(s, 0, 3), E(s, 0, 4)], MeshSelectOp.Set);
        s.Hide(unselected: false);
        Assert.True(s.IsVertexHidden(0));          // every edge of vertex 0 is hidden now
        Assert.False(s.IsVertexHidden(1));
    }

    [Fact]
    public void HideUnselectedHidesEverythingElse()
    {
        var s = Select(MeshSelectModes.Face);
        s.Set(F(1), true);
        s.Hide(unselected: true);
        Assert.Equal(5, s.HiddenFaceCount);
        Assert.False(s.IsFaceHidden(1));
        Assert.Equal(1, s.FaceCount);
        Assert.Equal(8, s.HiddenEdgeCount);        // the bottom's and the uprights: on no visible face
        Assert.Equal(4, s.HiddenVertexCount);
    }

    [Fact]
    public void HiddenElementsAreSkippedBySelectAllInvertPicksAndModeChanges()
    {
        var s = Select();
        s.Apply([V(0)], MeshSelectOp.Set);
        s.Hide(unselected: false);
        s.SelectAll();
        Assert.Equal(7, s.VertexCount);
        Assert.False(s.IsVertexSelected(0));
        Assert.Equal(12 - 3, s.EdgeCount);         // vertex 0's three edges stay unselected
        Assert.Equal(6 - 3, s.FaceCount);
        s.DeselectAll();
        s.Invert();
        Assert.Equal(7, s.VertexCount);
        s.Click(V(0), extend: false);
        Assert.True(s.IsEmpty);                     // a hidden element is no hit: nothing selected
        s.Apply([V(0), V(6)], MeshSelectOp.Set);
        Assert.Equal(1, s.VertexCount);
        s.SelectAll();
        s.SetModes(MeshSelectModes.Face);
        Assert.Equal(3, s.FaceCount);
        Assert.False(s.IsFaceSelected(0));
    }

    [Fact]
    public void RevealShowsEverythingAndSelectsWhatItReveals()
    {
        var s = Select(MeshSelectModes.Face);
        s.Set(F(0), true);
        s.Hide(unselected: false);
        s.Set(F(1), true);
        Assert.True(s.Reveal());
        Assert.False(s.AnyHidden);
        Assert.True(s.IsFaceSelected(0));           // revealed, so selected
        Assert.True(s.IsFaceSelected(1));           // what was selected stays
        Assert.Equal(2, s.FaceCount);
        Assert.False(s.Reveal());                   // nothing hidden

        var v = Select();
        v.Apply([V(0)], MeshSelectOp.Set);
        v.Hide(unselected: false);
        v.Reveal();
        Assert.Equal(1, v.VertexCount);
        Assert.True(v.IsVertexSelected(0));
        Assert.Equal(0, v.EdgeCount);               // flushed from the vertices: one corner makes no edge
    }

    [Fact]
    public void HiddenStateIsInUndoSnapshotsAndKeptByBind()
    {
        var s = Select(MeshSelectModes.Face);
        s.Set(F(0), true);
        var before = s.Clone();
        var revision = s.HiddenRevision;
        s.Hide(unselected: false);
        Assert.NotEqual(revision, s.HiddenRevision);
        Assert.False(s.SameAs(before));             // an undo step
        var hidden = s.HiddenRevision;
        s.Set(F(1), true);
        Assert.Equal(hidden, s.HiddenRevision);     // selecting leaves the hidden state alone
        s.CopyFrom(before);
        Assert.False(s.AnyHidden);
        Assert.True(s.IsFaceSelected(0));

        s.Hide(unselected: false);
        s.Bind(Topology(Cube));                     // the same mesh read again
        Assert.True(s.IsFaceHidden(0));
        Assert.Equal(1, s.HiddenFaceCount);
    }
}
