//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A click in edit mode (MeshPick, MeshEditor.Select.cs), Blender's rules: the 75 px
//  distance times Blender's pixel size, faces then edges then vertices narrowing it, the GPU
//  pass's square rings and fallback, and the projected path's select bias and cycling.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPickTests
{
    // An orthographic projection onto a 400 x 400 view: world (x, y, z) shows at pixel (x, z).
    private static readonly Vector2 ViewPixels = new(400f, 400f);
    private static readonly Matrix4x4 ViewProjection = new(
        2f / 400f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f,
        0f, -2f / 400f, 0f, 0f,
        -1f, 1f, 0.5f, 1f);

    // A 100 px quad at pixels (100..200, 100..200), face 0, vertices 0..3 (0 at 100,100; 1 at
    // 200,100; 2 at 200,200; 3 at 100,200), edges 0-1, 1-2, 2-3, 3-0; and three loose vertices
    // on top of each other at pixel (300, 300) (4, 5, 6: only their depth differs).
    private const string Quad = """
        version 1
        vertices {
            v 100 0 100
            v 200 0 100
            v 200 0 200
            v 100 0 200
            v 300 0 300
            v 300 1 300
            v 300 2 300
        }
        faces {
            f 0 1 2 3
        }

        """;

    private static MeshSelection Select(MeshSelectModes modes)
    {
        var topology = MeshTopology.Build(MeshFile.Parse(Quad.Replace("\r\n", "\n"), "quad.mesh"));
        var selection = new MeshSelection(topology);
        selection.SetModes(modes);
        return selection;
    }

    private static MeshElement V(int i) => new(MeshElementKind.Vertex, i);
    private static MeshElement E(MeshSelection s, int a, int b) => new(MeshElementKind.Edge, s.Topology.FindEdge(a, b));
    private static MeshElement F(int i) => new(MeshElementKind.Face, i);

    private static MeshElement Projected(MeshSelection s, Vector2 at, MeshPick.Cycle? cycle = null, bool repeat = false) =>
        MeshPick.Projected(s, at, MeshPick.Radius(1), ViewProjection, ViewPixels, repeat, cycle ?? new MeshPick.Cycle());

    [Fact]
    public void DistanceIsBlenders75PixelsTimesThePixelSize()
    {
        Assert.Equal(75f, MeshPick.Radius(1));
        Assert.Equal(150f, MeshPick.Radius(2));
        // The selection pass reads 151 x 151 pixels around the click at pixel size 1.
        var region = MeshPick.Region(new Vector2(120.4f, 80.9f), MeshPick.Radius(1), ViewPixels);
        Assert.Equal(new RectInt(45, 5, 151, 151), region);
    }

    // Blender's pixel size from Blender's inputs: the display's DPI (at least 96) and the
    // resolution scale (the editor's UI scale over its default).
    [Fact]
    public void PixelSizeFollowsBlendersDpi()
    {
        // 150 % display, the editor at its default: dpi 108, pixel size 1, as Blender at its default.
        Assert.Equal(108, View3D.BlenderDpi(1.5f, 1f));
        Assert.Equal(1, View3D.PixelSizeFor(1.5f, 1f));
        Assert.Equal(1.5f, View3D.ScaleFactorFor(1.5f, 1f));
        // 200 %: dpi 144, pixel size 2.
        Assert.Equal(144, View3D.BlenderDpi(2f, 1f));
        Assert.Equal(2, View3D.PixelSizeFor(2f, 1f));
        // 100 %, and below 96 DPI clamped to 96 as Blender does.
        Assert.Equal(1, View3D.PixelSizeFor(1f, 1f));
        Assert.Equal(72, View3D.BlenderDpi(0.75f, 1f));
        // The editor's scale raised: 150 % at 1.2x its default reaches dpi 129, pixel size 2.
        Assert.Equal(2, View3D.PixelSizeFor(1.5f, 1.2f));
        Assert.Equal(1, View3D.PixelSizeFor(1.5f, 1.15f));
        Assert.Equal(3, View3D.PixelSizeFor(3f, 1f));
    }

    [Fact]
    public void ProjectedClickTakesAVertex40PixelsAway()
    {
        var s = Select(MeshSelectModes.Vertex);
        // 28 + 12 px from vertex 0 (manhattan), 72 + 12 from vertex 1.
        Assert.Equal(V(0), Projected(s, new Vector2(127.5f, 111.5f)));
        // 74 px: still inside; 75: not (strictly less).
        Assert.Equal(V(0), Projected(s, new Vector2(100f + 37.5f - 0.5f, 100f - 37f)));
        Assert.Equal(MeshElement.None, Projected(s, new Vector2(100f - 40f, 100f - 36f)));
        Assert.Equal(MeshElement.None, Projected(s, new Vector2(390f, 30f)));
    }

    [Fact]
    public void DotsGetAnAdvantageOverLines()
    {
        var s = Select(MeshSelectModes.Vertex | MeshSelectModes.Edge);
        // 10 px off the middle of edge 0-1: the vertices are 60 px away, past the edge's middle.
        Assert.Equal(E(s, 0, 1), Projected(s, new Vector2(149.5f, 89.5f)));
        // 10 px along it from vertex 0 and 2 px off: the vertex (12 px) is nearer than the edge's
        // middle (43) and within half the distance (37.5), so it wins although the edge is nearer.
        Assert.Equal(V(0), Projected(s, new Vector2(109.5f, 97.5f)));
        // 40 px along: the middle (13 px) is nearer than the vertex (42).
        Assert.Equal(E(s, 0, 1), Projected(s, new Vector2(139.5f, 97.5f)));
    }

    [Fact]
    public void ProjectedFacesAreTheirCentres()
    {
        var s = Select(MeshSelectModes.Face);
        // Inside the face, 60 px from its centre (the face dot at 150, 150).
        Assert.Equal(F(0), Projected(s, new Vector2(150.5f, 90.5f)));
        // Outside the face but 70 px from its centre: still the face (X-ray picks the dot).
        Assert.Equal(F(0), Projected(s, new Vector2(80.5f, 150.5f)));
        // Far from the centre: nothing, inside or not.
        Assert.Equal(MeshElement.None, Projected(s, new Vector2(240.5f, 240.5f)));
    }

    [Fact]
    public void SelectedElementsCountFivePixelsFarther()
    {
        var s = Select(MeshSelectModes.Vertex);
        s.Click(V(4), extend: false);
        // Vertices 4, 5, 6 lie on the same pixel: the selected one loses to the next one.
        Assert.Equal(V(5), Projected(s, new Vector2(300.5f, 300.5f)));
    }

    [Fact]
    public void ClickingAgainCyclesThroughElementsOnTopOfEachOther()
    {
        var s = Select(MeshSelectModes.Vertex);
        var cycle = new MeshPick.Cycle();
        var at = new Vector2(300.5f, 300.5f);
        var picked = new List<MeshElement>();
        for (var i = 0; i < 4; i++)
        {
            var repeat = cycle.Test(at, 1f);
            Assert.Equal(i > 0, repeat);
            var hit = MeshPick.Projected(s, at, MeshPick.Radius(1), ViewProjection, ViewPixels, repeat, cycle);
            s.Click(hit, extend: false);
            picked.Add(hit);
        }
        Assert.Equal([V(4), V(5), V(6), V(4)], picked);
        // A click elsewhere first (the cursor moved more than 2 px) doesn't cycle.
        Assert.False(cycle.Test(at + new Vector2(3f, 0f), 1f));
        Assert.True(cycle.Test(at + new Vector2(4f, 1f), 1f));
    }

    [Fact]
    public void HiddenElementsArentPicked()
    {
        var s = Select(MeshSelectModes.Vertex);
        s.Click(V(0), extend: false);
        s.Hide(unselected: false);
        Assert.Equal(MeshElement.None, Projected(s, new Vector2(110.5f, 110.5f)));
    }

    // ---- the selection pass ----

    private static SelectIds3D Ids(params (int X, int Y, uint Id)[] pixels)
    {
        var ids = new uint[400 * 400];
        foreach (var (x, y, id) in pixels) ids[y * 400 + x] = id;
        return new SelectIds3D(new RectInt(0, 0, 400, 400), ids);
    }

    private static SelectIds3D FaceUnder(int face, params (int X, int Y, uint Id)[] pixels)
    {
        var ids = new uint[400 * 400];
        for (var y = 100; y < 200; y++)
            for (var x = 100; x < 200; x++)
                ids[y * 400 + x] = SelectId3D.Make((int)MeshElementKind.Face, face);
        foreach (var (x, y, id) in pixels) ids[y * 400 + x] = id;
        return new SelectIds3D(new RectInt(0, 0, 400, 400), ids);
    }

    private static uint Id(MeshElementKind kind, int index) => SelectId3D.Make((int)kind, index);

    private static MeshElement FromIds(MeshSelection s, SelectIds3D ids, Vector2 at) =>
        MeshPick.FromIds(ids, at, MeshPick.Radius(1), s, ViewProjection, ViewPixels);

    [Fact]
    public void PassTakesTheNearestIdWithinTheDistance()
    {
        var s = Select(MeshSelectModes.Vertex);
        var at = new Vector2(250.3f, 250.7f);
        // 30 + 10 = 40 px away (manhattan).
        var ids = Ids((280, 260, Id(MeshElementKind.Vertex, 1)));
        Assert.Equal(V(1), FromIds(s, ids, at));
        // The first ring holding one wins (Blender's spiral): 20 rings out at 40 px beats 30 out at 30.
        ids = Ids((270, 270, Id(MeshElementKind.Vertex, 1)), (280, 250, Id(MeshElementKind.Vertex, 2)));
        Assert.Equal(V(1), FromIds(s, ids, at));
        // In the square but 80 px away (manhattan): not a vertex.
        ids = Ids((320, 260, Id(MeshElementKind.Vertex, 1)));
        Assert.Equal(MeshElement.None, FromIds(s, ids, at));
        Assert.Equal(MeshElement.None, FromIds(s, Ids(), at));
    }

    [Fact]
    public void PassFallsBackToAnEdgeItSawPastTheDistance()
    {
        var s = Select(MeshSelectModes.Edge);
        var edge = s.Topology.FindEdge(1, 2);
        var ids = Ids((320, 260, Id(MeshElementKind.Edge, edge)));
        Assert.Equal(new MeshElement(MeshElementKind.Edge, edge), FromIds(s, ids, new Vector2(250f, 250f)));
    }

    [Fact]
    public void PassFaceIsTheOneUnderTheCursor()
    {
        var s = Select(MeshSelectModes.Face);
        Assert.Equal(F(0), FromIds(s, FaceUnder(0), new Vector2(105f, 105f)));
        Assert.Equal(MeshElement.None, FromIds(s, FaceUnder(0), new Vector2(95f, 105f)));

        // With vertices too: a face under the cursor 19 px from its centre leaves vertices under
        // 19 px; a vertex 70 px away loses to the face.
        s = Select(MeshSelectModes.Face | MeshSelectModes.Vertex);
        var ids = FaceUnder(0, (110, 100, Id(MeshElementKind.Vertex, 0)));
        Assert.Equal(F(0), FromIds(s, ids, new Vector2(140f, 140f)));
        // 79 px from the centre (half the distance left, 37.5), the vertex 10 px away wins.
        Assert.Equal(V(0), FromIds(s, ids, new Vector2(110f, 110f)));
    }

    [Fact]
    public void PassSkipsHiddenIds()
    {
        var s = Select(MeshSelectModes.Vertex);
        s.Click(V(1), extend: false);
        s.Hide(unselected: false);
        var ids = Ids((260, 250, Id(MeshElementKind.Vertex, 1)), (290, 250, Id(MeshElementKind.Vertex, 2)));
        Assert.Equal(V(2), FromIds(s, ids, new Vector2(250f, 250f)));
    }
}
