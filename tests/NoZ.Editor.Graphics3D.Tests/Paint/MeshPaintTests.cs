//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  UV paint's model (MeshPaint) on synthetic meshes and views: the falloff, the relative brush
//  (Raise / Lower by strength x falloff, at most that much a stroke, clamped; a mesh never painted
//  answers at once, the user's figure mask among them), a brush inside a face (its corners' areas,
//  a face whose corners all hide), Smooth, corner evening (Smooth's) and offsets kept (Raise's),
//  gradients kept apart, the selection ignored (without the mask: MeshPaintMaskTests), hidden faces, back faces and
//  occlusion, clamping, Fill, Sample, the Face brush (whole faces flat, neighbours kept, gradients
//  changed, faces smaller than the grid, one change a stroke, groups after it), the Hard brush's Draw (toward a tone,
//  strength of the way a stroke, faces on another gradient moved onto it flat), the picker's order, and the text a commit writes (tones to
//  0.001, `tone=` when a face's corners are equal, a child `tone` node when they differ).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPaintTests
{
    private const float Epsilon = 1e-4f;
    private static readonly Vector2 Pixels = new(800, 600);

    // A 4 x 4 grid of 1 m quads in the XY plane facing +Z, centred on the origin: vertex
    // (i, j) = index j * 5 + i at (i - 2, j - 2, 0); quads in columns 0-1 on stone_grey, 2-3 on
    // wood_brown (face index = row * 4 + column).
    private static MeshFile Grid(Func<int, string>? extraFace = null, string extra = "")
    {
        var text = new System.Text.StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var j = 0; j < 5; j++)
            for (var i = 0; i < 5; i++)
                text.Append($"    v {i - 2} {j - 2} 0\n");
        text.Append(extra);
        text.Append("}\nfaces {\n");
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var f = r * 4 + c;
                var a = r * 5 + c;
                text.Append($"    f {a} {a + 1} {a + 6} {a + 5} gradient={(c < 2 ? "stone_grey" : "wood_brown")}{extraFace?.Invoke(f) ?? ""}\n");
            }
        text.Append("}\n");
        return MeshFile.Parse(text.ToString(), "grid.mesh");
    }

    private static MeshPaintView View(Vector3 eye, bool perspective = true)
    {
        var target = Vector3.Zero;
        var view = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);
        var projection = perspective
            ? Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, Pixels.X / Pixels.Y, 0.1f, 100f)
            : Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f);
        return new MeshPaintView(view * projection, Pixels, eye, Vector3.Normalize(eye - target), perspective);
    }

    private static readonly MeshPaintView Front = View(new Vector3(0, 0, 5));

    private static Vector2 Pixel(in MeshPaintView view, Vector3 world)
    {
        Assert.True(View3D.Project(view.ViewProjection, view.Pixels, world, out var pixel));
        return pixel;
    }

    // Every corner tone of every face (in face order) as the model has it.
    private static float[] Tones(MeshPaint paint)
    {
        var tones = new float[paint.CornerCount];
        for (var c = 0; c < tones.Length; c++) tones[c] = paint.Tone(c);
        return tones;
    }

    // The corners of vertex v (face, corner).
    private static List<(int Face, int Corner)> CornersOf(MeshFile mesh, int v)
    {
        var result = new List<(int, int)>();
        var f = 0;
        foreach (var face in mesh.Faces)
        {
            var k = Array.IndexOf(face.Vertices, v);
            if (k >= 0) result.Add((f, k));
            f++;
        }
        return result;
    }

    // One dab, a stroke of its own.
    private static void Dab(MeshPaint paint, in MeshPaintView view, Vector2 at, float radius, float strength,
        MeshPaintBrush brush = MeshPaintBrush.Lower, MeshPaintFalloff falloff = MeshPaintFalloff.Hard)
    {
        paint.BeginStroke(view);
        paint.Dab(at, radius, strength, falloff, brush);
    }

    // ---- the Hard brush: Draw toward a tone ----

    [Fact]
    public void DrawMovesTheTonesTowardTheToneByStrengthAStroke()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        var at = Pixel(Front, new Vector3(1, 0, 0));     // vertex 13, wood on every side
        paint.BeginStroke(Front);
        Assert.True(paint.DrawDab(at, 10f, 0.5f, "wood_brown", 1f) > 0);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.75f, paint.Tone(f, k), 5);
        // The same place again in the stroke: no further (a drag's dabs don't build up).
        paint.DrawDab(at, 10f, 0.5f, "wood_brown", 1f);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.75f, paint.Tone(f, k), 5);
        // Nothing else (vertex 14 is a metre away).
        foreach (var (f, k) in CornersOf(mesh, 14)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        paint.Adopt(mesh = mesh.WithFaces(paint.EndStroke()!));
        // A new stroke goes on: half of what is left.
        paint.BeginStroke(Front);
        paint.DrawDab(at, 10f, 0.5f, "wood_brown", 1f);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.875f, paint.Tone(f, k), 3);
        paint.Adopt(mesh = mesh.WithFaces(paint.EndStroke()!));
        // Toward a darker tone it darkens: absolute, no Ctrl needed.
        paint.BeginStroke(Front);
        paint.DrawDab(at, 10f, 1f, "wood_brown", 0.2f);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.2f, paint.Tone(f, k), 3);
        Assert.NotNull(paint.EndStroke());
    }

    [Fact]
    public void DrawPutsAFaceOnAnotherGradientOntoItAtTheToneFlat()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        paint.BeginStroke(Front);
        // Vertex 12: stone faces 5 and 9 on its left, wood faces 6 and 10 on its right.
        paint.DrawDab(Pixel(Front, Vector3.Zero), 10f, 0.1f, "wood_brown", 0.8f);
        Assert.Equal("wood_brown", paint.FaceGradient(5));
        Assert.Equal("wood_brown", paint.FaceGradient(9));
        for (var k = 0; k < 4; k++)
        {
            Assert.Equal(0.8f, paint.Tone(5, k), 5);
            Assert.Equal(0.8f, paint.Tone(9, k), 5);
        }
        // The wood faces: only their corner at vertex 12 moves, a tenth of the way.
        foreach (var f in new[] { 6, 10 })
            for (var k = 0; k < 4; k++)
                Assert.Equal(mesh.Faces.ElementAt(f).Vertices[k] == 12 ? 0.53f : 0.5f, paint.Tone(f, k), 5);
        // Stone faces not under it stay stone.
        Assert.Equal("stone_grey", paint.FaceGradient(4));
        var faces = paint.EndStroke();
        Assert.NotNull(faces);
        Assert.Equal("wood_brown", faces![5].Gradient);
        Assert.Equal(0.8f, faces[5].CornerTone(0), 3);
        paint.Adopt(mesh.WithFaces(faces));
        Assert.Equal("wood_brown", paint.FaceGradient(5));
        // A Draw stroke takes Draw dabs alone.
        paint.BeginStroke(Front);
        paint.DrawDab(Pixel(Front, Vector3.Zero), 10f, 0.1f, "wood_brown", 0.8f);
        Assert.Throws<InvalidOperationException>(() => paint.Dab(Pixel(Front, Vector3.Zero), 10f, 0.1f, MeshPaintFalloff.Hard, MeshPaintBrush.Raise));
        paint.EndStroke();
    }

    // ---- the brush ----

    [Fact]
    public void FalloffIsSmoothstepOrFlat()
    {
        Assert.Equal(1f, MeshPaint.Falloff(0f, MeshPaintFalloff.Soft), 5);
        Assert.Equal(0.5f, MeshPaint.Falloff(0.5f, MeshPaintFalloff.Soft), 5);
        Assert.Equal(0.84375f, MeshPaint.Falloff(0.25f, MeshPaintFalloff.Soft), 5);
        Assert.Equal(0f, MeshPaint.Falloff(1f, MeshPaintFalloff.Soft), 5);
        Assert.Equal(1f, MeshPaint.Falloff(0.99f, MeshPaintFalloff.Hard), 5);
        Assert.Equal(0f, MeshPaint.Falloff(1f, MeshPaintFalloff.Hard), 5);
    }

    [Fact]
    public void RaiseAndLowerMoveTheVertexUnderTheBrushByStrength()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        var centre = 12;        // (0, 0, 0): stone on its left, wood on its right
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 0.3f);
        foreach (var (f, k) in CornersOf(mesh, centre)) Assert.Equal(0.2f, paint.Tone(f, k), 5);
        // Nothing else (vertex 13 is a metre, many pixels, away).
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        paint.EndStroke();

        paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 0.25f, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, centre)) Assert.Equal(0.75f, paint.Tone(f, k), 5);
        // The same place again in the same stroke: no more (a stroke moves a corner once).
        paint.Dab(Pixel(Front, Vector3.Zero), 10f, 0.25f, MeshPaintFalloff.Hard, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, centre)) Assert.Equal(0.75f, paint.Tone(f, k), 5);
        paint.EndStroke();
        // A new stroke raises it again, up to 1 and no further.
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 0.25f, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, centre)) Assert.Equal(1f, paint.Tone(f, k), 5);
        paint.EndStroke();
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 0.25f, MeshPaintBrush.Raise);
        Assert.Null(paint.EndStroke());
    }

    [Fact]
    public void ADragMovesACornerAtMostStrengthTimesItsFalloffAStroke()
    {
        // A drag along y = 0 across the grid with dabs every pixel (far closer than the
        // editor's 10 % of the radius): vertex 12 sits under dozens of them.
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        var radius = 20f;
        var from = Pixel(Front, new Vector3(-1.5f, 0, 0));
        var to = Pixel(Front, new Vector3(1.5f, 0, 0));
        paint.BeginStroke(Front);
        for (var t = 0f; t <= 1f; t += 1f / Vector2.Distance(from, to))
            paint.Dab(Vector2.Lerp(from, to, t), radius, 0.1f, MeshPaintFalloff.Soft, MeshPaintBrush.Raise);
        // Its peak falloff is 1 (a dab right over it): 0.5 + 0.1, not a pile of dabs.
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0.6f, paint.Tone(f, k), 4);
        // Nothing ever went above 0.6.
        Assert.All(Tones(paint), t => Assert.InRange(t, 0.5f, 0.6f + 1e-5f));
        paint.Adopt(mesh.WithFaces(paint.EndStroke()!));
        // The same drag again: another 0.1.
        paint.BeginStroke(Front);
        for (var t = 0f; t <= 1f; t += 1f / Vector2.Distance(from, to))
            paint.Dab(Vector2.Lerp(from, to, t), radius, 0.1f, MeshPaintFalloff.Soft, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0.7f, paint.Tone(f, k), 3);
        paint.EndStroke();
        // Lower takes it back down the same way, and stops at 0.
        for (var i = 0; i < 10; i++)
        {
            paint.BeginStroke(Front);
            for (var t = 0f; t <= 1f; t += 1f / Vector2.Distance(from, to))
                paint.Dab(Vector2.Lerp(from, to, t), radius, 0.1f, MeshPaintFalloff.Soft, MeshPaintBrush.Lower);
            var faces = paint.EndStroke();
            if (faces != null) paint.Adopt(paint.Source.WithFaces(faces));
        }
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0f, paint.Tone(f, k), 5);
        Assert.All(Tones(paint), t => Assert.InRange(t, 0f, 0.5f));
    }

    // A mesh never painted (no `tone`, every corner at the file's 0.5): the brush raises and lowers it
    // at once.
    [Fact]
    public void AMeshNeverPaintedRaisesAndLowersAtOnce()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        Assert.All(Tones(paint), t => Assert.Equal(MeshFile.DefaultTone, t, 5));
        // Framed from the front (+Z), as the editor's front view: aimed at the bounds' centre.
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in mesh.Vertices) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }
        var centre = (min + max) * 0.5f;
        var size = (max - min).Length();
        var eye = centre + new Vector3(0, 0, size * 2f);
        var view = new MeshPaintView(
            Matrix4x4.CreateLookAt(eye, centre, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4f, Pixels.X / Pixels.Y, size * 0.01f, size * 10f),
            Pixels, eye, Vector3.UnitZ, true);
        // The surface under the screen's centre.
        var at = Pixels * 0.5f;
        var hit = paint.Sample(at, view);
        Assert.NotNull(hit);
        var (face, corner) = (hit!.Value.Face, hit.Value.Corner);
        paint.BeginStroke(view);
        Assert.True(paint.Dab(at, 40f, 0.1f, MeshPaintFalloff.Soft, MeshPaintBrush.Raise) > 0);
        Assert.InRange(paint.Tone(face, corner), 0.55f, 0.6f + 1e-5f);
        var raised = paint.EndStroke();
        Assert.NotNull(raised);
        paint.Adopt(mesh.WithFaces(raised!));
        paint.BeginStroke(view);
        paint.Dab(at, 40f, 0.1f, MeshPaintFalloff.Soft, MeshPaintBrush.Lower);
        paint.EndStroke();
        Assert.Equal(0.5f, paint.Tone(face, corner), 2);
    }

    [Fact]
    public void SoftFalloffWeighsByTheNearestPointOfACornersAreaUnderTheBrush()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        var centre = Pixel(Front, Vector3.Zero);
        var right = Pixel(Front, new Vector3(1, 0, 0));
        var radius = Vector2.Distance(centre, right) * 2f;        // vertex 13 at half the radius
        // Lower by 0.5 x falloff: 0.5 at the centre goes to 0.
        Dab(paint, Front, centre, radius, 0.5f, falloff: MeshPaintFalloff.Soft);
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0f, paint.Tone(f, k), 4);
        // Vertex 13 alone would get weight 0.5 (half the radius: tone 0.25); its areas of the
        // faces around it reach to a quarter of the radius (0.84 there; the brush samples them
        // on a grid of an eighth of the radius): more.
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.InRange(paint.Tone(f, k), 0.04f, 0.2f);
        // Vertex 14 (the radius away): its areas from three quarters (0.16): a little.
        foreach (var (f, k) in CornersOf(mesh, 14)) Assert.InRange(paint.Tone(f, k), 0.38f, 0.49f);
        // Vertex 24 (a corner of the grid, past the radius with its areas) keeps its tone.
        foreach (var (f, k) in CornersOf(mesh, 24)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
    }

    [Fact]
    public void ABrushInsideAFacePaintsTheCornersOfTheAreaItCovers()
    {
        // Face 10 (wood: vertices 12 13 18 17, x and y 0..1), a 5 px brush at its centre: it
        // covers no vertex, but it covers the four corners' quarters of the face (where each is
        // the nearest corner), so all four go down, and their groups with them.
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, new Vector3(0.5f, 0.5f, 0)), 5f, 1f);
        for (var k = 0; k < 4; k++) Assert.Equal(0f, paint.Tone(10, k), 5);
        foreach (var v in new[] { 12, 13, 17, 18 })
            foreach (var (f, k) in CornersOf(mesh, v))
                Assert.Equal(mesh.Faces.ElementAt(f).Gradient == "wood_brown" ? 0f : 0.5f, paint.Tone(f, k), 5);
        // Nothing else.
        foreach (var v in new[] { 0, 11, 14, 19, 24 })
            foreach (var (f, k) in CornersOf(mesh, v)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        Assert.NotNull(paint.EndStroke());
    }

    [Fact]
    public void ABrushInsideAFaceNearACornerPaintsThatCorner()
    {
        // In face 10's quarter nearest vertex 12 (0, 0): only 12's wood corners, not its stone
        // ones (no stone face is under the brush), nor the face's other corners.
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, new Vector3(0.2f, 0.2f, 0)), 5f, 1f);
        foreach (var (f, k) in CornersOf(mesh, 12))
            Assert.Equal(mesh.Faces.ElementAt(f).Gradient == "wood_brown" ? 0f : 0.5f, paint.Tone(f, k), 5);
        foreach (var v in new[] { 13, 17, 18 })
            foreach (var (f, k) in CornersOf(mesh, v)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
    }

    // A plank (face 0, x -1..1, y -2..2 at z = 0, on wood) whose ends are under two bands
    // (faces 1 and 2, at z = 0.2): its four corners hide behind the bands, its middle shows.
    private const string Plank = """
        version 1
        palette palette
        vertices {
            v -1 -2 0
            v 1 -2 0
            v 1 2 0
            v -1 2 0
            v -1.5 1.5 0.2
            v 1.5 1.5 0.2
            v 1.5 2.5 0.2
            v -1.5 2.5 0.2
            v -1.5 -2.5 0.2
            v 1.5 -2.5 0.2
            v 1.5 -1.5 0.2
            v -1.5 -1.5 0.2
        }
        faces {
            f 0 1 2 3 gradient=wood_brown
            f 4 5 6 7 gradient=metal_iron
            f 8 9 10 11 gradient=metal_iron
        }

        """;

    [Fact]
    public void AFaceWhoseCornersAllHideIsPaintedWhereItShows()
    {
        var mesh = MeshFile.Parse(Plank, "plank.mesh");
        var paint = new MeshPaint(mesh);
        for (var v = 0; v < 4; v++) Assert.False(paint.CanReach(v, Front));
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 40f, 1f, falloff: MeshPaintFalloff.Soft);
        for (var k = 0; k < 4; k++) Assert.Equal(0f, paint.Tone(0, k), 5);
        // The bands aren't under the brush.
        for (var k = 0; k < 4; k++)
        {
            Assert.Equal(0.5f, paint.Tone(1, k), 5);
            Assert.Equal(0.5f, paint.Tone(2, k), 5);
        }
    }

    [Fact]
    public void SmoothEvensAVertexsCornersOnOneGradientOutOnFirstTouch()
    {
        // Vertex 6 = (-1, -1): faces 0, 1, 4, 5, all stone. Give its corners 0.1, 0.3, 0.5, 0.7.
        var tones = new Dictionary<int, string>
        {
            [0] = " { tone 0.5 0.5 0.1 0.5 }",      // corner 2 of face 0 is vertex 6
            [1] = " { tone 0.5 0.5 0.5 0.3 }",      // corner 3 of face 1
            [4] = " { tone 0.5 0.7 0.5 0.5 }",      // corner 1 of face 4
        };
        var mesh = Grid(f => tones.GetValueOrDefault(f, ""));
        var paint = new MeshPaint(mesh);
        // Strength 0: no blend, only the evening.
        Dab(paint, Front, Pixel(Front, new Vector3(-1, -1, 0)), 10f, 0f, MeshPaintBrush.Smooth);
        var mean = (0.1f + 0.3f + 0.7f + 0.5f) / 4f;
        foreach (var (f, k) in CornersOf(mesh, 6)) Assert.Equal(mean, paint.Tone(f, k), 5);
    }

    [Fact]
    public void RaiseMovesAVertexsCornersTogetherKeepingTheirDifferences()
    {
        // The same uneven vertex 6 (0.1, 0.3, 0.7, 0.5): Raise adds the same to each (no
        // evening), so a hard tone edge made by Face or Fill stays hard.
        var tones = new Dictionary<int, string>
        {
            [0] = " { tone 0.5 0.5 0.1 0.5 }",
            [1] = " { tone 0.5 0.5 0.5 0.3 }",
            [4] = " { tone 0.5 0.7 0.5 0.5 }",
        };
        var mesh = Grid(f => tones.GetValueOrDefault(f, ""));
        var paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, new Vector3(-1, -1, 0)), 10f, 0.4f, MeshPaintBrush.Raise);
        Assert.Equal(0.5f, paint.Tone(0, 2), 5);
        Assert.Equal(0.7f, paint.Tone(1, 3), 5);
        Assert.Equal(1f, paint.Tone(4, 1), 5);       // 0.7 + 0.4, clamped
        Assert.Equal(0.9f, paint.Tone(5, 0), 5);
    }

    [Fact]
    public void CornersOnDifferentGradientsStayIndependent()
    {
        // Vertex 12 (0, 0) is on stone (faces 5, 9) and wood (faces 6, 10). Stone corners at
        // 0.2, wood at 0.8.
        var mesh = Grid(f => f is 5 ? " { tone 0.5 0.5 0.2 0.5 }" : f is 9 ? " { tone 0.5 0.2 0.5 0.5 }"
            : f is 6 ? " { tone 0.5 0.5 0.5 0.8 }" : f is 10 ? " tone=0.8" : "");
        var paint = new MeshPaint(mesh);
        // Raise moves each group on its own gradient, from its own tone.
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 0.15f, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, 12))
            Assert.Equal(mesh.Faces.ElementAt(f).Gradient == "stone_grey" ? 0.35f : 0.95f, paint.Tone(f, k), 5);
        var faces = paint.EndStroke()!;
        Assert.Equal("stone_grey", faces[5].Gradient);
        Assert.Equal("wood_brown", faces[6].Gradient);
    }

    [Fact]
    public void SmoothPullsTowardTheNeighboursOnTheSameGradient()
    {
        // Vertex 6's corners at 1, every other at 0 (faces 0, 1, 4, 5 stone; face 2 wood).
        var mesh = Grid(f => f switch
        {
            0 => " { tone 0 0 1 0 }",
            1 => " { tone 0 0 0 1 }",
            4 => " { tone 0 1 0 0 }",
            5 => " { tone 1 0 0 0 }",
            _ => " tone=0",
        });
        var paint = new MeshPaint(mesh);
        var at = Pixel(Front, new Vector3(-1, -1, 0));
        Dab(paint, Front, at, 10f, 1f, MeshPaintBrush.Smooth);
        // Its neighbours (5, 7, 1, 11 and the diagonals across the quads? no: edges only) are at 0.
        var tone = paint.Tone(0, 2);
        Assert.True(tone < 1f && tone >= 0f, $"smoothed tone {tone}");
        Assert.Equal(1f - MathF.Min(1f, MeshPaint.SmoothPerRadius * MeshPaint.Spacing), tone, 4);
        foreach (var (f, k) in CornersOf(mesh, 6)) Assert.Equal(tone, paint.Tone(f, k), 5);
        var faces = paint.EndStroke()!;
        Assert.All(faces, f => Assert.Contains(f.Gradient, new[] { "stone_grey", "wood_brown" }));
    }

    [Fact]
    public void TonesStayInsideTheirGradient()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f, MeshPaintBrush.Raise);
        Assert.All(Tones(paint), t => Assert.Equal(1f, t, 5));
        paint.Adopt(mesh.WithFaces(paint.EndStroke()!));
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f);
        Assert.All(Tones(paint), t => Assert.Equal(0f, t, 5));
        var faces = paint.EndStroke()!;
        for (var f = 0; f < faces.Length; f++)
            Assert.Equal(mesh.Faces.ElementAt(f).Gradient, faces[f].Gradient);
    }

    // ---- what it may paint ----

    // The editor's selection as the model takes it (MeshPaint.HiddenFaces): face 5 selected, so
    // the selection shows nothing while painting and must not be a hidden mask.
    private static MeshSelection SelectFaces(MeshFile mesh, params int[] faces)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        foreach (var f in faces) selection.Set(new MeshElement(MeshElementKind.Face, f), true);
        return selection;
    }

    [Fact]
    public void TheSelectionIsIgnoredByTheBrush()
    {
        var mesh = Grid();
        var selection = SelectFaces(mesh, 5);
        Assert.Equal(1, selection.FaceCount);
        var paint = new MeshPaint(mesh, MeshPaint.HiddenFaces(selection));
        Assert.Equal(16, paint.PaintableFaceCount);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f);
        // Selected and unselected faces alike.
        Assert.All(Tones(paint), t => Assert.Equal(0f, t, 5));
        var faces = paint.EndStroke()!;
        Assert.NotSame(mesh.Faces.ElementAt(4), faces[4]);
        Assert.NotSame(mesh.Faces.ElementAt(5), faces[5]);
    }

    [Fact]
    public void HiddenFacesStayProtectedWhateverIsSelected()
    {
        var mesh = Grid();
        var selection = SelectFaces(mesh, 5);
        Assert.True(selection.Hide(unselected: false));     // H: face 5 hidden (and deselected)
        selection.Set(new MeshElement(MeshElementKind.Face, 6), true);
        var paint = new MeshPaint(mesh, MeshPaint.HiddenFaces(selection));
        Assert.Equal(15, paint.PaintableFaceCount);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f);
        for (var f = 0; f < 16; f++)
            for (var k = 0; k < 4; k++)
                Assert.Equal(f == 5 ? 0.5f : 0f, paint.Tone(f, k), 5);
    }

    [Fact]
    public void HiddenFacesAreNeverPaintedOrSampled()
    {
        var mesh = Grid();
        var hidden = new bool[16];
        hidden[5] = true;
        var paint = new MeshPaint(mesh, hidden);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f);
        for (var k = 0; k < 4; k++) Assert.Equal(0.5f, paint.Tone(5, k), 5);
        Assert.Equal(0f, paint.Tone(6, 0), 5);
        paint.EndStroke();
        // Face 5's middle samples nothing (no face there that shows).
        Assert.Null(paint.Sample(Pixel(Front, new Vector3(-0.5f, -0.5f, 0)), Front));
        Assert.Equal(6, paint.Sample(Pixel(Front, new Vector3(0.5f, -0.5f, 0)), Front)!.Value.Face);
    }

    // The editor's UV paint on a posed clip: the brush and Sample see the positions given, so
    // what they hit is what the view shows under the cursor.
    [Fact]
    public void ThePositionsGivenAreWhatTheBrushAndSampleSee()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        var moved = mesh.Vertices.Select(v => v + new Vector3(1f, 0f, 0f)).ToArray();
        paint.SetPositions(moved);
        Assert.Equal(moved[12], paint.Position(12));
        // (0.5, -0.5) is face 6 at rest; moved 1 m along +X it is face 5's middle.
        Assert.Equal(5, paint.Sample(Pixel(Front, new Vector3(0.5f, -0.5f, 0)), Front)!.Value.Face);
        // A small dab where vertex 12 now shows paints it, not vertex 13 (there at rest).
        Dab(paint, Front, Pixel(Front, moved[12]), 10f, 1f);
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0f, paint.Tone(f, k), 5);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        // No new positions during a stroke; back to rest after it.
        Assert.Throws<InvalidOperationException>(() => paint.SetPositions(moved));
        paint.EndStroke();
        paint.SetPositions(mesh.Vertices.ToArray());
        Assert.Equal(6, paint.Sample(Pixel(Front, new Vector3(0.5f, -0.5f, 0)), Front)!.Value.Face);
    }

    [Fact]
    public void BackFacesAreNotPainted()
    {
        var paint = new MeshPaint(Grid());
        var behind = View(new Vector3(0, 0, -5));
        Dab(paint, behind, Pixel(behind, Vector3.Zero), 400f, 1f);
        Assert.All(Tones(paint), t => Assert.Equal(0.5f, t, 5));
    }

    [Fact]
    public void WhatTheSurfaceHidesIsNotPainted()
    {
        // A small quad (vertices 25..28) at z = 1 in front of the grid's middle, on glow.
        const string extra = "    v -0.6 -0.6 1\n    v 0.6 -0.6 1\n    v 0.6 0.6 1\n    v -0.6 0.6 1\n";
        var text = Grid(extra: extra).Write().Replace("faces {\n", "faces {\n    f 25 26 27 28 gradient=glow_amber\n");
        var mesh = MeshFile.Parse(text, "occluded.mesh");
        var paint = new MeshPaint(mesh);
        foreach (var view in new[] { Front, View(new Vector3(0, 0, 5), perspective: false) })
        {
            Assert.False(paint.CanReach(12, view));      // behind the quad
            Assert.True(paint.CanReach(0, view));        // the grid's corner shows
            Assert.True(paint.CanReach(25, view));       // the quad itself
        }
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 400f, 1f);
        foreach (var (f, k) in CornersOf(mesh, 12)) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        foreach (var (f, k) in CornersOf(mesh, 0)) Assert.Equal(0f, paint.Tone(f, k), 5);
    }

    // ---- fill, sample, commit ----

    [Fact]
    public void FillPutsTheSelectedFacesOnTheGradient()
    {
        var mesh = Grid();
        var selected = MeshPaint.SelectedFaces(SelectFaces(mesh, 0, 3));
        Assert.NotNull(selected);
        var paint = new MeshPaint(mesh);
        var faces = paint.Fill("glow_amber", 0.30049f, selected, out var filled)!;
        Assert.Equal(2, filled);
        Assert.Equal("glow_amber", faces[0].Gradient);
        Assert.Equal(0.3f, faces[0].Tone);
        Assert.Null(faces[0].CornerTones);
        Assert.Equal("wood_brown", faces[2].Gradient);
        Assert.Same(mesh.Faces.ElementAt(1), faces[1]);
        var written = mesh.WithFaces(faces).Write();
        Assert.Contains("f 0 1 6 5 gradient=glow_amber tone=0.3\n", written);
        Assert.Contains("f 1 2 7 6 gradient=stone_grey\n", written);
        // Again: nothing changes.
        Assert.Null(new MeshPaint(mesh.WithFaces(faces)).Fill("glow_amber", 0.3f, selected));
    }

    [Fact]
    public void FillWithNothingSelectedTakesEveryFaceThatShows()
    {
        var mesh = Grid();
        var selection = SelectFaces(mesh, 5);
        selection.Hide(unselected: false);
        Assert.Null(MeshPaint.SelectedFaces(selection));
        var paint = new MeshPaint(mesh, MeshPaint.HiddenFaces(selection));
        var faces = paint.Fill("glow_amber", 0.3f, MeshPaint.SelectedFaces(selection), out var filled)!;
        Assert.Equal(15, filled);
        for (var f = 0; f < 16; f++)
            Assert.Equal(f == 5 ? "stone_grey" : "glow_amber", faces[f].Gradient);
    }

    [Fact]
    public void ACommittedStrokeWritesOnlyTonesRoundedAsTheFileKeepsThem()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 10f, 1f / 6f);
        var faces = paint.EndStroke()!;
        var painted = mesh.WithFaces(faces);
        var before = mesh.Write().Split('\n');
        var after = painted.Write().Split('\n');
        Assert.Equal(before.Length, after.Length);
        var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
        // The four faces around vertex 12, each a child `tone` (its other corners stay 0.5).
        Assert.Equal(4, changed.Count);
        var text = painted.Write();
        Assert.Contains("f 6 7 12 11 gradient=stone_grey { tone 0.5 0.5 0.333 0.5 }" + "\n", text);
        Assert.Contains("f 12 13 18 17 gradient=wood_brown { tone 0.333 0.5 0.5 0.5 }" + "\n", text);
        // The model holds the kept tones, and takes the new Source.
        Assert.Equal(0.333f, paint.Tone(5, 2));
        paint.Adopt(painted);
        Assert.Same(painted, paint.Source);

        // A face whose corners end equal keeps one `tone=`.
        var all = new MeshPaint(painted);
        Dab(all, Front, Pixel(Front, Vector3.Zero), 400f, 1f, MeshPaintBrush.Raise);
        Assert.Contains("f 6 7 12 11 gradient=stone_grey tone=1", painted.WithFaces(all.EndStroke()!).Write());
    }

    [Fact]
    public void SampleReadsTheCornerNearestTheCursor()
    {
        var mesh = Grid(f => f == 6 ? " { tone 0.1 0.2 0.3 0.4 }" : "");
        var paint = new MeshPaint(mesh);
        // Face 6 = quad from (0,-1) to (1,0): corners 11..? Its corner 2 is at (1, 0).
        var s = paint.Sample(Pixel(Front, new Vector3(0.9f, -0.1f, 0)), Front)!.Value;
        Assert.Equal(6, s.Face);
        Assert.Equal(2, s.Corner);
        Assert.Equal("wood_brown", s.Gradient);
        Assert.Equal(0.3f, s.Tone, 5);
        var ortho = View(new Vector3(0, 0, 5), perspective: false);
        Assert.Equal(6, paint.Sample(Pixel(ortho, new Vector3(0.9f, -0.1f, 0)), ortho)!.Value.Face);
        Assert.Null(paint.Sample(new Vector2(2, 2), Front));
    }

    [Fact]
    public void WithColourRoundsAndClamps()
    {
        var face = new MeshFace { Vertices = [0, 1, 2], Gradient = "a" };
        var even = face.WithColour("b", [0.12345f, 0.1234f, 0.12349f]);
        Assert.Equal(0.123f, even.Tone);
        Assert.Null(even.CornerTones);
        Assert.Same(face.Vertices, even.Vertices);
        var uneven = face.WithColour("b", [1.7f, -0.2f, 0.5f]);
        Assert.Equal([1f, 0f, 0.5f], uneven.CornerTones!);
        Assert.Equal(MeshFile.DefaultTone, uneven.Tone);
    }

    // ---- the face brush (Fill under the brush) ----

    // One Face dab, a stroke of its own.
    private static void FaceDab(MeshPaint paint, in MeshPaintView view, Vector2 at, float radius, string gradient, float tone)
    {
        paint.BeginStroke(view);
        paint.FaceDab(at, radius, gradient, tone);
    }

    [Fact]
    public void FaceFlatColoursTheFaceUnderTheCursorAndLeavesItsNeighboursAlone()
    {
        // Face 10 (wood, vertices 12 13 18 17) with uneven corners; its wood neighbours 6, 7, 11,
        // 14, 15 share its vertices 13 and 18.
        var mesh = Grid(f => f == 10 ? " { tone 0.1 0.2 0.3 0.4 }" : "");
        var paint = new MeshPaint(mesh);
        // The smallest brush at its middle: that face alone.
        FaceDab(paint, Front, Pixel(Front, new Vector3(0.5f, 0.5f, 0)), 2f, "wood_brown", 0.9f);
        for (var k = 0; k < 4; k++) Assert.Equal(0.9f, paint.Tone(10, k), 5);
        for (var f = 0; f < 16; f++)
            if (f != 10)
                for (var k = 0; k < 4; k++) Assert.Equal(0.5f, paint.Tone(f, k), 5);
        var faces = paint.EndStroke()!;
        Assert.Equal("wood_brown", faces[10].Gradient);
        Assert.Equal(0.9f, faces[10].Tone);
        Assert.Null(faces[10].CornerTones);
        for (var f = 0; f < 16; f++)
            if (f != 10) Assert.Same(mesh.Faces.ElementAt(f), faces[f]);
        Assert.Contains("f 12 13 18 17 gradient=wood_brown tone=0.9\n", mesh.WithFaces(faces).Write());
    }

    [Fact]
    public void FacePaintsEveryFaceTheCircleReachesAndChangesTheirGradient()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        // Centred on vertex 12 with a quarter metre's radius: the four faces around it.
        var centre = Pixel(Front, Vector3.Zero);
        var radius = Vector2.Distance(centre, Pixel(Front, new Vector3(0.25f, 0, 0)));
        FaceDab(paint, Front, centre, radius, "metal_iron", 0.25f);
        foreach (var f in new[] { 5, 6, 9, 10 }) Assert.Equal("metal_iron", paint.FaceGradient(f));
        Assert.Equal("stone_grey", paint.FaceGradient(4));
        var faces = paint.EndStroke()!;
        for (var f = 0; f < 16; f++)
        {
            var painted = f is 5 or 6 or 9 or 10;
            Assert.Equal(painted ? "metal_iron" : mesh.Faces.ElementAt(f).Gradient, faces[f].Gradient);
            Assert.Equal(painted ? 0.25f : 0.5f, faces[f].Tone);
        }
        Assert.Equal("metal_iron", paint.FaceGradient(5));
    }

    [Fact]
    public void FacePaintsAFaceSmallerThanTheBrushsGrid()
    {
        // A 0.8 px square (at z = 0.5) between the grid points of a 40 px brush (5 px apart),
        // away from the cursor: its outline's nearest point gets a ray of its own.
        var ortho = View(new Vector3(0, 0, 5), perspective: false);       // 100 px a metre
        const string extra = "    v 0.121 0.121 0.5\n    v 0.129 0.121 0.5\n    v 0.129 0.129 0.5\n    v 0.121 0.129 0.5\n";
        var text = Grid(extra: extra).Write().Replace("faces {\n", "faces {\n    f 25 26 27 28 gradient=glow_amber\n");
        var mesh = MeshFile.Parse(text, "tiny.mesh");
        var tiny = mesh.Faces.Select((f, i) => (f, i)).First(x => x.f.Gradient == "glow_amber").i;
        var pixel = Pixel(ortho, new Vector3(0.125f, 0.125f, 0.5f));
        var spacing = MathF.Max(MeshBrushCover.MinSpacing, 40f * MeshBrushCover.SpacingPerRadius);
        Assert.InRange(pixel.X / spacing % 1f, 0.3f, 0.7f);
        Assert.InRange(pixel.Y / spacing % 1f, 0.3f, 0.7f);
        var paint = new MeshPaint(mesh);
        FaceDab(paint, ortho, Pixel(ortho, Vector3.Zero), 40f, "skin_figure", 0.6f);
        Assert.Equal("skin_figure", paint.FaceGradient(tiny));
        for (var k = 0; k < 4; k++) Assert.Equal(0.6f, paint.Tone(tiny, k), 5);
    }

    [Fact]
    public void FaceLeavesHiddenFacesAlone()
    {
        var mesh = Grid();
        var hidden = new bool[16];
        hidden[10] = true;
        var paint = new MeshPaint(mesh, hidden);
        FaceDab(paint, Front, Pixel(Front, Vector3.Zero), 400f, "metal_iron", 0f);
        var faces = paint.EndStroke()!;
        for (var f = 0; f < 16; f++)
            Assert.Equal(f == 10 ? "wood_brown" : "metal_iron", faces[f].Gradient);
        Assert.Same(mesh.Faces.ElementAt(10), faces[10]);
    }

    [Fact]
    public void FaceLeavesBackFacesAndHiddenSurfaceAlone()
    {
        var paint = new MeshPaint(Grid());
        var behind = View(new Vector3(0, 0, -5));
        FaceDab(paint, behind, Pixel(behind, Vector3.Zero), 400f, "metal_iron", 0f);
        Assert.Null(paint.EndStroke());
        Assert.All(Tones(paint), t => Assert.Equal(0.5f, t, 5));

        // A quad in front of the grid's middle hides faces 5, 6, 9 and 10 wholly.
        const string extra = "    v -1.2 -1.2 1\n    v 1.2 -1.2 1\n    v 1.2 1.2 1\n    v -1.2 1.2 1\n";
        var text = Grid(extra: extra).Write().Replace("faces {\n", "faces {\n    f 25 26 27 28 gradient=glow_amber\n");
        var mesh = MeshFile.Parse(text, "occluded.mesh");
        paint = new MeshPaint(mesh);
        var ortho = View(new Vector3(0, 0, 5), perspective: false);
        FaceDab(paint, ortho, Pixel(ortho, Vector3.Zero), 400f, "metal_iron", 0f);
        var faces = paint.EndStroke()!;
        Assert.Equal("metal_iron", faces[0].Gradient);       // the quad
        foreach (var f in new[] { 6, 7, 10, 11 })             // the grid's 5, 6, 9, 10
            Assert.Same(mesh.Faces.ElementAt(f), faces[f]);
        Assert.Equal("metal_iron", faces[1].Gradient);       // the grid's corner face shows
    }

    [Fact]
    public void AFaceStrokeIsOneChangeAndPaintsEachFaceOnce()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        paint.BeginStroke(Front);
        // A drag along row 2's middle (faces 8..11), small brush.
        for (var x = -1.8f; x <= 1.8f; x += 0.1f)
            paint.FaceDab(Pixel(Front, new Vector3(x, 0.5f, 0)), 3f, "metal_iron", 0.75f);
        var dirty = paint.DirtyFaces.ToList();
        Assert.Equal([8, 9, 10, 11], dirty.Order());
        var faces = paint.EndStroke()!;
        for (var f = 0; f < 16; f++)
            Assert.Equal(f is >= 8 and <= 11 ? "metal_iron" : mesh.Faces.ElementAt(f).Gradient, faces[f].Gradient);
        Assert.Null(paint.EndStroke());
        // A stroke is Face dabs or Set/Smooth dabs.
        paint.BeginStroke(Front);
        paint.FaceDab(Pixel(Front, Vector3.Zero), 3f, "metal_iron", 0.75f);
        Assert.Throws<InvalidOperationException>(() => paint.Dab(Pixel(Front, Vector3.Zero), 3f, 1f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower));
        paint.EndStroke();
        paint.BeginStroke(Front);
        paint.Dab(Pixel(Front, Vector3.Zero), 3f, 1f, MeshPaintFalloff.Hard, MeshPaintBrush.Lower);
        Assert.Throws<InvalidOperationException>(() => paint.FaceDab(Pixel(Front, Vector3.Zero), 3f, "metal_iron", 0.75f));
        paint.EndStroke();
    }

    [Fact]
    public void SampleThenFaceMatchesTheSampledColour()
    {
        var mesh = Grid(f => f == 6 ? " tone=0.373" : "");
        var paint = new MeshPaint(mesh);
        var s = paint.Sample(Pixel(Front, new Vector3(0.5f, -0.5f, 0)), Front)!.Value;
        Assert.Equal(6, s.Face);
        // The editor keeps Position to the file's 0.001 (MeshFile.RoundTone).
        FaceDab(paint, Front, Pixel(Front, new Vector3(-1.5f, -1.5f, 0)), 3f, s.Gradient, MeshFile.RoundTone(s.Tone));
        var faces = paint.EndStroke()!;
        Assert.Equal(faces[6].Gradient, faces[0].Gradient);
        Assert.Equal(faces[6].Tone, faces[0].Tone);
        Assert.Contains("f 0 1 6 5 gradient=wood_brown tone=0.373\n", mesh.WithFaces(faces).Write());
    }

    [Fact]
    public void BrushStrokesAfterAFaceStrokeGroupOnTheNewGradients()
    {
        var mesh = Grid();
        var paint = new MeshPaint(mesh);
        FaceDab(paint, Front, Pixel(Front, new Vector3(0.5f, 0.5f, 0)), 3f, "metal_iron", 0.9f);
        var painted = mesh.WithFaces(paint.EndStroke()!);
        paint.Adopt(painted);
        // Vertex 12: stone (5, 9), wood (6), and face 10 now metal: a Set touching it evens the
        // wood corners alone; face 10's metal corner is a group of its own.
        Dab(paint, Front, Pixel(Front, Vector3.Zero), 3f, 0f, MeshPaintBrush.Smooth);
        foreach (var (f, k) in CornersOf(painted, 12)) Assert.Equal(f == 10 ? 0.9f : 0.5f, paint.Tone(f, k), 5);
        paint.EndStroke();

        // On the same gradient: face 10 flat at 0.9 on wood; a later Raise touching vertex 13
        // (faces 6, 7, 10, 11, all wood) moves its corners together and keeps the hard edge.
        paint = new MeshPaint(mesh);
        FaceDab(paint, Front, Pixel(Front, new Vector3(0.5f, 0.5f, 0)), 3f, "wood_brown", 0.9f);
        var flat = mesh.WithFaces(paint.EndStroke()!);
        paint.Adopt(flat);
        Dab(paint, Front, Pixel(Front, new Vector3(1, 0, 0)), 3f, 0.05f, MeshPaintBrush.Raise);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal(f == 10 ? 0.95f : 0.55f, paint.Tone(f, k), 5);
        paint.EndStroke();
        // A Smooth stroke there evens them out first (the group rule), as after a Fill: the hard
        // tone edge blends there.
        paint = new MeshPaint(flat);
        Dab(paint, Front, Pixel(Front, new Vector3(1, 0, 0)), 3f, 0f, MeshPaintBrush.Smooth);
        foreach (var (f, k) in CornersOf(mesh, 13)) Assert.Equal((0.9f + 3 * 0.5f) / 4f, paint.Tone(f, k), 5);
        // Face 10's other corners keep the flat colour.
        Assert.Equal(0.9f, paint.Tone(10, 0), 5);
        Assert.Equal(0.9f, paint.Tone(10, 2), 5);
    }

    // ---- the picker ----

    [Fact]
    public void PickerListsTheMeshsGradientsFirstThenByCategory()
    {
        var palette = new MeshPalette("palette", 1024, [
            (0, "stone_grey"), (1, "glow_amber"), (2, "wood_brown"), (3, "zinc_plate"), (4, "skin_figure"),
            (5, "metal_iron"), (6, "aaa_odd"), (7, "plain"), (8, "skin_giant"),
        ]);
        var mesh = Grid();
        var order = MeshPaint.PickerOrder(palette, mesh).Select(e => e.Name).ToList();
        // stone and wood: 8 faces each, by name.
        Assert.Equal(["stone_grey", "wood_brown", "skin_figure", "skin_giant", "metal_iron", "glow_amber", "zinc_plate", "aaa_odd", "plain"], order);
        Assert.Equal("Skin", MeshPaint.Category("skin_figure"));
        Assert.Equal("Other", MeshPaint.Category("plain"));
    }

    // ---- the ray tree ----

    [Fact]
    public void RayTreeFindsTheNearestFace()
    {
        var positions = new List<Vector3>();
        var corners = new List<int>();
        var faces = new List<int>();
        // 100 quads stacked along -Z, face i at z = -i.
        for (var i = 0; i < 100; i++)
        {
            var b = positions.Count;
            positions.AddRange([new(-1, -1, -i), new(1, -1, -i), new(1, 1, -i), new(-1, 1, -i)]);
            corners.AddRange([b, b + 1, b + 2, b, b + 2, b + 3]);
            faces.AddRange([i, i]);
        }
        var tree = new MeshRayTree(positions, corners, faces);
        Assert.True(tree.Raycast(new Vector3(0.2f, 0.3f, 10), -Vector3.UnitZ, float.MaxValue, out var t, out var face));
        Assert.Equal(0, face);
        Assert.Equal(10f, t, 4);
        Assert.True(tree.Raycast(new Vector3(0.2f, 0.3f, -50.5f), -Vector3.UnitZ, float.MaxValue, out t, out face));
        Assert.Equal(51, face);
        Assert.False(tree.Raycast(new Vector3(0.2f, 0.3f, -50.5f), -Vector3.UnitZ, 0.4f, out _, out _));
        Assert.False(tree.Raycast(new Vector3(3, 0, 10), -Vector3.UnitZ, float.MaxValue, out _, out _));
    }
}
