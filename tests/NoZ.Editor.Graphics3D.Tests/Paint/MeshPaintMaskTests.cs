//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The paint modes' selection mask (MeshPaint.OutsideMask; MeshEditor.PaintMask.cs): with faces
//  selected the UV brushes paint only them, a corner shared with a face outside never changes
//  that face, Face and Fill keep to them, the faces outside still show (sampled, in the way);
//  nothing selected or the mask off paints every face shown; hidden faces never. The surface
//  draws the faces outside dark (a flag a corner) and exactly as before without a mask.
//  Weight paint's half is in MeshWeightPaintTests.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPaintMaskTests
{
    private static readonly Vector2 Pixels = new(800, 600);

    // A 4 x 4 grid of 1 m quads facing +Z (face = row * 4 + column; vertex (i, j) = j * 5 + i at
    // (i - 2, j - 2, 0)); every face on stone_grey at the default tone 0.5.
    private static MeshFile Grid()
    {
        var text = new System.Text.StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var j = 0; j < 5; j++)
            for (var i = 0; i < 5; i++)
                text.Append($"    v {i - 2} {j - 2} 0\n");
        text.Append("}\nfaces {\n");
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var a = r * 5 + c;
                text.Append($"    f {a} {a + 1} {a + 6} {a + 5} gradient=stone_grey\n");
            }
        text.Append("}\n");
        return MeshFile.Parse(text.ToString(), "grid.mesh");
    }

    private static readonly MeshPaintView Front = View();

    private static MeshPaintView View()
    {
        var eye = new Vector3(0, 0, 5);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, Pixels.X / Pixels.Y, 0.1f, 100f);
        return new MeshPaintView(view * projection, Pixels, eye, Vector3.UnitZ, true);
    }

    private static Vector2 Pixel(Vector3 world)
    {
        Assert.True(View3D.Project(Front.ViewProjection, Front.Pixels, world, out var pixel));
        return pixel;
    }

    private static MeshSelection Select(MeshFile mesh, params int[] faces)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        foreach (var f in faces) selection.Set(new MeshElement(MeshElementKind.Face, f), true);
        return selection;
    }

    private static MeshPaint Masked(MeshFile mesh, MeshSelection selection) =>
        new(mesh, MeshPaint.HiddenFaces(selection), MeshPaint.OutsideMask(selection));

    private static void AssertFace(MeshPaint paint, int face, float tone)
    {
        for (var k = 0; k < paint.FaceCornerCount(face); k++) Assert.Equal(tone, paint.Tone(face, k), 5);
    }

    [Fact]
    public void WithFacesSelectedTheBrushPaintsOnlyThem()
    {
        var mesh = Grid();
        var selection = Select(mesh, 5, 9);
        var paint = Masked(mesh, selection);
        Assert.Equal(2, paint.PaintableFaceCount);
        Assert.Equal(14, paint.MaskedFaceCount);
        // One big dab over the whole grid, lowering every corner it can by 0.5.
        paint.BeginStroke(Front);
        paint.Dab(Pixel(Vector3.Zero), 400f, 0.5f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower);
        for (var f = 0; f < 16; f++) AssertFace(paint, f, f is 5 or 9 ? 0f : 0.5f);
        var faces = paint.EndStroke()!;
        // The faces outside the mask come back as they were (the very same faces).
        for (var f = 0; f < 16; f++)
            if (f is not (5 or 9)) Assert.Same(mesh.Faces.ElementAt(f), faces[f]);
    }

    // Face 5 (vertices 6 7 12 11) is selected, face 4 (5 6 11 10) beside it is not: they share
    // vertices 6 and 11. A brush on that edge moves face 5's corners there and never face 4's.
    [Theory]
    [InlineData(MeshPaintBrush.Raise)]
    [InlineData(MeshPaintBrush.Lower)]
    public void ACornerSharedWithAFaceOutsideNeverChangesThatFace(MeshPaintBrush brush)
    {
        var mesh = Grid();
        var paint = Masked(mesh, Select(mesh, 5));
        var edge = new Vector3(-1f, -0.5f, 0f);     // the middle of the edge 6-11
        paint.BeginStroke(Front);
        paint.Dab(Pixel(edge), 60f, 0.3f, MeshPaintFalloff.Soft, brush);
        AssertFace(paint, 4, 0.5f);
        var moved = 0;
        for (var k = 0; k < 4; k++)
            if (MathF.Abs(paint.Tone(5, k) - 0.5f) > 1e-4f) moved++;
        Assert.True(moved >= 2, $"face 5 moved {moved} corners");
        // At vertex 6 itself: face 5's corner moved, face 4's kept (a hard tone edge on the mask's edge).
        Assert.NotEqual(0.5f, paint.Tone(5, Array.IndexOf(mesh.Faces.ElementAt(5).Vertices, 6)), 4);
        Assert.Equal(0.5f, paint.Tone(4, Array.IndexOf(mesh.Faces.ElementAt(4).Vertices, 6)), 5);
        var faces = paint.EndStroke()!;
        Assert.Same(mesh.Faces.ElementAt(4), faces[4]);
    }

    [Fact]
    public void SmoothAcrossTheMaskEdgeLeavesTheFaceOutsideAsItIs()
    {
        // Face 4 dark (0), the rest at 0.5: a smooth over the edge with face 5 selected.
        var mesh = Grid();
        var faces = mesh.Faces.ToArray();
        faces[4] = faces[4].WithColour("stone_grey", [0f, 0f, 0f, 0f]);
        mesh = mesh.WithFaces(faces);
        var paint = Masked(mesh, Select(mesh, 5));
        paint.BeginStroke(Front);
        for (var i = 0; i < 20; i++) paint.Dab(Pixel(new Vector3(-1f, -0.5f, 0f)), 120f, 1f, MeshPaintFalloff.Hard, MeshPaintBrush.Smooth, 1f);
        AssertFace(paint, 4, 0f);
        AssertFace(paint, 6, 0.5f);
        paint.EndStroke();
    }

    [Fact]
    public void FaceAndFillKeepToTheSelectedFaces()
    {
        var mesh = Grid();
        var paint = Masked(mesh, Select(mesh, 5));
        paint.BeginStroke(Front);
        paint.FaceDab(Pixel(Vector3.Zero), 400f, "wood_brown", 0.9f);
        var faces = paint.EndStroke()!;
        for (var f = 0; f < 16; f++)
            Assert.Equal(f == 5 ? "wood_brown" : "stone_grey", faces[f].Gradient);

        paint = Masked(mesh, Select(mesh, 5));
        var filled = paint.Fill("glow_amber", 0.2f, null, out var count)!;
        Assert.Equal(1, count);
        for (var f = 0; f < 16; f++) Assert.Equal(f == 5 ? "glow_amber" : "stone_grey", filled[f].Gradient);
    }

    [Fact]
    public void FacesOutsideTheMaskStillShowSampleAndHide()
    {
        var mesh = Grid();
        var paint = Masked(mesh, Select(mesh, 5));
        // Face 0's middle samples face 0 (outside the mask, still there).
        Assert.Equal(0, paint.Sample(Pixel(new Vector3(-1.5f, -1.5f, 0)), Front)!.Value.Face);
    }

    [Fact]
    public void NothingSelectedOrTheMaskOffPaintsEveryFaceShown()
    {
        var mesh = Grid();
        var none = Select(mesh);
        Assert.Null(MeshPaint.OutsideMask(none));
        foreach (var paint in new[] { Masked(mesh, none), new MeshPaint(mesh, MeshPaint.HiddenFaces(Select(mesh, 5))) })
        {
            Assert.Equal(16, paint.PaintableFaceCount);
            Assert.Equal(0, paint.MaskedFaceCount);
            paint.BeginStroke(Front);
            paint.Dab(Pixel(Vector3.Zero), 400f, 0.5f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower);
            for (var f = 0; f < 16; f++) AssertFace(paint, f, 0f);
            paint.EndStroke();
        }
    }

    [Fact]
    public void HiddenFacesAreNeverPaintedMaskOrNot()
    {
        var mesh = Grid();
        var selection = Select(mesh, 5, 6);
        Assert.True(selection.Hide(unselected: false));        // 5 and 6 hidden (and deselected)
        selection.Set(new MeshElement(MeshElementKind.Face, 9), true);
        selection.Set(new MeshElement(MeshElementKind.Face, 6), false);
        var outside = MeshPaint.OutsideMask(selection)!;
        Assert.False(outside[5]);                                // hidden, not "outside"
        var paint = Masked(mesh, selection);
        Assert.Equal(1, paint.PaintableFaceCount);
        paint.BeginStroke(Front);
        paint.Dab(Pixel(Vector3.Zero), 400f, 0.5f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower);
        for (var f = 0; f < 16; f++) AssertFace(paint, f, f == 9 ? 0f : 0.5f);
        paint.EndStroke();

        // Mask off: every face but the hidden ones.
        var all = new MeshPaint(mesh, MeshPaint.HiddenFaces(selection));
        all.BeginStroke(Front);
        all.Dab(Pixel(Vector3.Zero), 400f, 0.5f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower);
        for (var f = 0; f < 16; f++) AssertFace(all, f, f is 5 or 6 ? 0.5f : 0f);
        all.EndStroke();
    }

    // ---- the surface ----

    [Fact]
    public void TheSurfaceDrawsTheFacesOutsideDarkAndIsUnchangedWithoutAMask()
    {
        var mesh = Grid();
        var selection = Select(mesh, 5);
        using var plain = new MeshEditSurface(upload: false);
        plain.Prepare(mesh, selection, 0, "grid");
        using var surface = new MeshEditSurface(upload: false);
        surface.Prepare(mesh, selection, 0, "grid");
        var rebuilds = surface.Rebuilds;

        surface.SetMasked(MeshPaint.OutsideMask(selection));
        surface.Prepare(mesh, selection, 0, "grid");
        Assert.Equal(rebuilds, surface.Rebuilds);           // no rebuild: the vertices composed again
        Assert.True(surface.ShowsMask);
        for (var f = 0; f < 16; f++)
            for (var k = 0; k < 4; k++)
            {
                var c = surface.FaceFirstCorner(f) + k;
                var outside = f != 5;
                Assert.Equal(outside, surface.CornerMasked(c));
                var shade = outside ? MeshEditSurface.MaskShade : 1f;
                Assert.Equal(new Vector3(shade), new Vector3(surface.CornerColour(c).X, surface.CornerColour(c).Y, surface.CornerColour(c).Z));
                Assert.Equal(plain.CornerTone(c), surface.CornerTone(c));
                Assert.Equal(plain.CornerUv(c), surface.CornerUv(c));
            }

        // Off again: every vertex exactly as a surface that never had a mask.
        surface.SetMasked(null);
        surface.Prepare(mesh, selection, 0, "grid");
        Assert.False(surface.ShowsMask);
        Assert.Equal(plain.CornerCount, surface.CornerCount);
        for (var c = 0; c < surface.CornerCount; c++)
        {
            Assert.Equal(plain.CornerColour(c), surface.CornerColour(c));
            Assert.Equal(plain.CornerUv1(c), surface.CornerUv1(c));
            Assert.Equal(plain.CornerUv(c), surface.CornerUv(c));
            Assert.Equal(plain.CornerPosition(c), surface.CornerPosition(c));
            Assert.Equal(plain.CornerNormal(c), surface.CornerNormal(c));
        }

        // The heat map (weight paint): the weight stays in x, the flag in the second UV's y.
        surface.SetMasked(MeshPaint.OutsideMask(selection));
        surface.SetHeat(Enumerable.Repeat(0.75f, mesh.Vertices.Count).ToArray());
        surface.Prepare(mesh, selection, 0, "grid");
        var corner = surface.FaceFirstCorner(0);
        Assert.Equal(0.75f, surface.Heat(corner));
        Assert.True(surface.CornerMasked(corner));
        Assert.False(surface.CornerMasked(surface.FaceFirstCorner(5)));
    }
}
