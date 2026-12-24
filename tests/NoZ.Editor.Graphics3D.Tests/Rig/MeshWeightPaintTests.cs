//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's model (MeshWeightPaint) on a rigged grid: auto-normalise (at most 4 bones,
//  summing to 1, the active bone as painted), Draw and Smooth, the falloff, the selection ignored without the mask and the mask, the only
//  bone kept, non-deform bones refused, the commit (rounded to 0.001; only the touched
//  vertices' lines change in the file), undo through the document exact (Source and rig), the
//  brush on a posed surface, and the live re-skin of a touched vertex matching a rig built again
//  from the committed mesh.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshWeightPaintTests
{
    private static readonly Vector2 Pixels = new(800, 600);

    // A 4 x 4 grid of 1 m quads in the XY plane facing +Z: vertex (i, j) = j * 5 + i at
    // (i - 2, j - 2, 0). Rows below y = 0 on `lower`, above on `upper`, the middle row half each;
    // vertex 12 (the centre) on four bones. `ctrl` deforms nothing. Clip `tilt` turns `upper`
    // 45 degrees about X at its end.
    private static string Grid()
    {
        var text = new System.Text.StringBuilder("version 1\npalette palette\nbones {\n");
        text.Append("    bone lower { head 0 -2 0; length 2 }\n");
        text.Append("    bone upper parent=lower { head 0 0 0; length 2 }\n");
        text.Append("    bone b2 parent=lower { head 1 -2 0; length 1 }\n");
        text.Append("    bone b3 parent=lower { head -1 -2 0; length 1 }\n");
        text.Append("    bone b4 parent=lower { head 1 0 0; length 1 }\n");
        text.Append("    bone ctrl parent=lower deform=#false { head 0 3 0; length 0.5 }\n");
        text.Append("}\nclips {\n    clip tilt tilt.anim\n}\nvertices {\n");
        for (var j = 0; j < 5; j++)
            for (var i = 0; i < 5; i++)
            {
                var v = j * 5 + i;
                var w = v == 12 ? "w lower 0.4; w upper 0.3; w b2 0.2; w b3 0.1"
                    : j < 2 ? "w lower 1" : j > 2 ? "w upper 1" : "w lower 0.5; w upper 0.5";
                text.Append($"    v {i - 2} {j - 2} 0 {{ {w} }}\n");
            }
        text.Append("}\nfaces smooth=#true {\n");
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
            {
                var a = r * 5 + c;
                text.Append($"    f {a} {a + 1} {a + 6} {a + 5} gradient=skin\n");
            }
        text.Append("}\n");
        return text.ToString();
    }

    private const string Tilt = "version 1\nanim fps=10 end=10\nbone upper {\n    r 0 0 0 0\n    r 10 45 0 0\n}\n";

    private static MeshFile Load()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_weight_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "grid.mesh"), Grid());
        File.WriteAllText(Path.Combine(folder, "tilt.anim"), Tilt);
        var mesh = MeshFile.Load(Path.Combine(folder, "grid.mesh"));
        Assert.Empty(mesh.Diagnostics);
        return mesh;
    }

    // Looking down -Z at the grid: orthographic 100 px a metre (the grid's centre at 400, 300),
    // or perspective from 5 m.
    private static MeshPaintView View(bool perspective = false)
    {
        var eye = new Vector3(0, 0, 5);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = perspective
            ? Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, Pixels.X / Pixels.Y, 0.1f, 100f)
            : Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f);
        return new MeshPaintView(view * projection, Pixels, eye, Vector3.UnitZ, perspective);
    }

    private static Vector2 Pixel(in MeshPaintView view, Vector3 world)
    {
        Assert.True(View3D.Project(view.ViewProjection, view.Pixels, world, out var pixel));
        return pixel;
    }

    private static float On(MeshWeight[]? weights, string bone) => weights?.Where(w => w.Bone == bone).Sum(w => w.Weight) ?? 0f;

    private static void Normalised(MeshWeight[]? weights, float tolerance = 1e-5f)
    {
        Assert.NotNull(weights);
        Assert.InRange(weights!.Length, 1, RigImporter.MaxInfluences);
        Assert.Equal(weights.Length, weights.Select(w => w.Bone).Distinct().Count());
        Assert.InRange(weights.Sum(w => w.Weight), 1f - tolerance, 1f + tolerance);
        Assert.All(weights, w => Assert.True(w.Weight > 0f));
    }

    // One dab at a vertex, a stroke of its own (ended).
    private static Dictionary<int, MeshWeight[]?>? DabAt(MeshWeightPaint paint, in MeshPaintView view, Vector3 world, float radius,
        float strength, float target, MeshWeightBrush brush = MeshWeightBrush.Draw, MeshPaintFalloff falloff = MeshPaintFalloff.Hard)
    {
        Assert.True(paint.BeginStroke(view), paint.Refusal);
        paint.Dab(Pixel(view, world), radius, strength, falloff, brush, target);
        return paint.EndStroke();
    }

    // ---- auto-normalise ----

    [Fact]
    public void AutoNormaliseKeepsFourBonesSummingToOneWithTheActiveAsPainted()
    {
        var random = new Random(7);
        string[] names = ["a", "b", "c", "d", "e", "f"];
        for (var trial = 0; trial < 2000; trial++)
        {
            var count = random.Next(0, 7);
            var weights = names.OrderBy(_ => random.Next()).Take(count).Select(n => new MeshWeight(n, (float)random.NextDouble() + 0.001f)).ToArray();
            var bone = names[random.Next(names.Length)];
            var value = random.Next(4) == 0 ? (random.Next(2) == 0 ? 0f : 1f) : (float)random.NextDouble();
            foreach (var round in new[] { false, true })
            {
                var result = MeshFile.WithWeight(weights, bone, value, round);
                var others = weights.Where(w => w.Bone != bone).Sum(w => w.Weight);
                if (!(others > 0))
                {
                    // Nothing else to make up the rest: the bone keeps everything, or (0) nothing.
                    if (value > 0) Assert.Equal(1f, On(result, bone));
                    else Assert.Null(result);
                    continue;
                }
                Normalised(result, round ? 1e-6f : 1e-5f);
                // Rounded: its own 0.001 (what the others round away goes to them), or all of it
                // when every other rounds away (each under 0.0005).
                if (round && result!.Length == 1 && result[0].Bone == bone)
                {
                    Assert.True(value > 1f - 4 * 0.0005f);
                    continue;
                }
                Assert.True(MathF.Abs(value - On(result, bone)) <= (round ? 0.00101f : 1e-5f),
                    $"{bone} {value} round {round}: [{string.Join(", ", weights.Select(w => $"{w.Bone} {w.Weight}"))}] -> [{string.Join(", ", result!.Select(w => $"{w.Bone} {w.Weight}"))}]");
                if (round) Assert.All(result!, w => Assert.Equal(MathF.Round(w.Weight * 1000f) / 1000f, w.Weight));
            }
        }
    }

    [Fact]
    public void ANewBoneOnAFourBoneVertexDropsTheWeakest()
    {
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("b4"));
        var changed = DabAt(paint, View(), mesh.Vertices[12], 5f, 1f, 0.6f)!;
        Assert.Equal([12], changed.Keys);
        var w = changed[12]!;
        Normalised(w, 1e-6f);
        Assert.Equal(0.6f, On(w, "b4"), 1e-6f);
        Assert.Equal(0f, On(w, "b3"));                      // the weakest other went
        // The others keep their proportions (0.4 : 0.3 : 0.2) in what is left (0.4).
        Assert.Equal(0.4f * 0.4f / 0.9f, On(w, "lower"), 0.0011f);
        Assert.Equal(0.4f * 0.3f / 0.9f, On(w, "upper"), 0.0011f);
        Assert.Equal(0.4f * 0.2f / 0.9f, On(w, "b2"), 0.0011f);
    }

    // ---- the brushes ----

    [Fact]
    public void DrawBlendsTowardWeightByStrengthAndFalloff()
    {
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("upper"));
        var view = View();
        // Vertex 7 (lower 1, upper 0) halfway to 1 at strength 0.5.
        Assert.True(paint.BeginStroke(view));
        paint.Dab(Pixel(view, mesh.Vertices[7]), 5f, 0.5f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.Equal([7], paint.Changed);
        Assert.Equal(0.5f, paint.Weight(7), 1e-6f);
        Normalised(paint.Weights(7));
        Assert.Equal(0.5f, On(paint.Weights(7), "lower"), 1e-6f);
        // Again in the same stroke: no further (a stroke's dabs don't build up, Blender's Draw
        // without Accumulate).
        paint.Dab(Pixel(view, mesh.Vertices[7]), 5f, 0.5f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.Empty(paint.Changed);
        Assert.Equal(0.5f, paint.Weight(7), 1e-6f);
        // A larger strength in the same stroke takes it on, from where the stroke began.
        paint.Dab(Pixel(view, mesh.Vertices[7]), 5f, 0.6f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.Equal(0.6f, paint.Weight(7), 1e-6f);
        paint.EndStroke();
        // A new stroke over the same place moves it again: 0.6 + 0.4 x 0.375 = 0.75.
        Assert.True(paint.BeginStroke(view));
        paint.Dab(Pixel(view, mesh.Vertices[7]), 5f, 0.375f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.Equal(0.75f, paint.Weight(7), 1e-3f);
        var changed = paint.EndStroke()!;
        Assert.Equal(0.75f, On(changed[7], "upper"));
        Assert.Equal(0.25f, On(changed[7], "lower"));

        // Weight 0 takes the bone away; on a vertex with no other bone (17: upper alone) the rest
        // goes to the bone's deform ancestor (lower).
        paint.Adopt(mesh.WithWeights(changed));
        Assert.Equal("lower", paint.FallbackBone);
        Assert.True(paint.BeginStroke(view));
        paint.Dab(Pixel(view, mesh.Vertices[7]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 0f);
        paint.Dab(Pixel(view, mesh.Vertices[17]), 5f, 0.25f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 0f);
        Assert.Equal(0f, paint.Weight(7));
        Assert.Equal([new MeshWeight("lower", 1f)], paint.Weights(7)!);
        Assert.Equal(0.75f, paint.Weight(17));
        Normalised(paint.Weights(17));
        Assert.Equal(0.25f, On(paint.Weights(17), "lower"));
        Assert.Equal(0, paint.Held);
        changed = paint.EndStroke()!;
        Assert.Equal([7, 17], changed.Keys.Order());

        // A root bone alone keeps everything (nothing above it to take the rest).
        var root = new MeshWeightPaint(mesh);
        root.SetBone("lower");
        Assert.Null(root.FallbackBone);
        Assert.Null(DabAt(root, view, mesh.Vertices[1], 5f, 1f, 0f));
        Assert.Equal(1, root.Held);
        Assert.Equal(1f, root.Weight(1));

        // Soft falloff: the centre moves more than a vertex near the rim (vertex 6 is 100 px
        // away, its area of the faces from 50 px: about 0.74 of the way); past the radius
        // (vertex 5's area from 150 px) nothing.
        var fresh = new MeshWeightPaint(mesh);
        fresh.SetBone("upper");
        Assert.True(fresh.BeginStroke(view));
        fresh.Dab(Pixel(view, mesh.Vertices[7]), 150f, 1f, MeshPaintFalloff.Soft, MeshWeightBrush.Draw, 1f);
        Assert.Equal(1f, fresh.Weight(7), 1e-5f);
        Assert.InRange(fresh.Weight(6), 0.55f, 0.85f);
        Assert.Equal(0f, fresh.Weight(5));                  // 200 px
    }

    [Fact]
    public void SmoothPullsTowardTheNeighboursMean()
    {
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("upper"));
        var view = View();
        // Vertex 11 (0.5) between rows at 0 and 1: its neighbours 6 (0), 16 (1), 10 (0.5), 12 (0.3).
        var mean = (0f + 1f + 0.5f + 0.3f) / 4f;
        Assert.True(paint.BeginStroke(view));
        paint.Dab(Pixel(view, mesh.Vertices[11]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f, step: 1f / MeshWeightPaint.SmoothPerRadius);
        Assert.Equal(mean, paint.Weight(11), 1e-5f);        // pull min(1, SmoothPerRadius x step) = 1
        Normalised(paint.Weights(11));
        // Half the pull at half the strength.
        var other = new MeshWeightPaint(mesh);
        other.SetBone("upper");
        Assert.True(other.BeginStroke(view));
        other.Dab(Pixel(view, mesh.Vertices[11]), 5f, 0.5f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f, step: 1f / MeshWeightPaint.SmoothPerRadius);
        Assert.Equal(0.5f + (mean - 0.5f) * 0.5f, other.Weight(11), 1e-5f);
        // A vertex whose neighbours equal it stays (vertex 1: all lower).
        other.EndStroke();
        Assert.True(other.BeginStroke(view));
        Assert.Equal(0, other.Dab(Pixel(view, mesh.Vertices[1]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f));
    }

    // ---- the selection ignored, visibility, refusals ----

    [Fact]
    public void TheSelectionIsIgnoredAndHiddenFacesNeverPainted()
    {
        var mesh = Load();
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Set(new MeshElement(MeshElementKind.Face, 0), true);     // face 0: vertices 0 1 6 5
        var paint = new MeshWeightPaint(mesh, MeshPaint.HiddenFaces(selection));
        Assert.Equal(25, paint.PaintableVertexCount);
        paint.SetBone("upper");
        var everything = new MeshWeightPaint(mesh);
        everything.SetBone("upper");
        var changed = DabAt(paint, View(), Vector3.Zero, 400f, 1f, 1f)!;
        // Every vertex the brush covers, as with nothing selected: not face 0's alone.
        Assert.Equal(DabAt(everything, View(), Vector3.Zero, 400f, 1f, 1f)!.Keys.Order(), changed.Keys.Order());
        Assert.True(changed.Count > 4);

        var hidden = new bool[16];
        for (var f = 0; f < 16; f++) hidden[f] = f != 15;   // only face 15 (18 19 24 23) shown
        var shown = new MeshWeightPaint(mesh, hidden);
        shown.SetBone("lower");
        changed = DabAt(shown, View(), Vector3.Zero, 400f, 1f, 1f)!;
        Assert.Equal([18, 19, 23, 24], changed.Keys.Order());
    }

    // The selection mask (MeshPaint.OutsideMask): with faces selected only their vertices are
    // painted (those on the mask's edge too: a weight is a vertex's); none selected, every one.
    [Fact]
    public void TheSelectionMaskPaintsOnlyTheSelectedFacesVertices()
    {
        var mesh = Load();
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Set(new MeshElement(MeshElementKind.Face, 0), true);     // face 0: vertices 0 1 6 5
        selection.Set(new MeshElement(MeshElementKind.Face, 5), true);     // face 5: vertices 6 7 12 11
        var paint = new MeshWeightPaint(mesh, MeshPaint.HiddenFaces(selection), MeshPaint.OutsideMask(selection));
        Assert.Equal(7, paint.PaintableVertexCount);
        Assert.Equal(2, paint.PaintableFaceCount);
        Assert.True(paint.IsFaceMasked(1));
        paint.SetBone("upper");
        var changed = DabAt(paint, View(), Vector3.Zero, 400f, 1f, 1f)!;
        Assert.Equal([0, 1, 5, 6, 7, 11, 12], changed.Keys.Order());
        // A vertex only on faces outside the mask keeps its weights.
        Assert.Null(paint.EndStroke());
        Assert.False(paint.IsPaintable(2));

        // Nothing selected: no mask, every vertex.
        selection.DeselectAll();
        Assert.Null(MeshPaint.OutsideMask(selection));
        var all = new MeshWeightPaint(mesh, MeshPaint.HiddenFaces(selection), MeshPaint.OutsideMask(selection));
        Assert.Equal(25, all.PaintableVertexCount);
        all.SetBone("upper");
        var everything = new MeshWeightPaint(mesh);
        everything.SetBone("upper");
        Assert.Equal(DabAt(everything, View(), Vector3.Zero, 400f, 1f, 1f)!.Keys.Order(), DabAt(all, View(), Vector3.Zero, 400f, 1f, 1f)!.Keys.Order());

        // Hidden faces stay unpainted under the mask too: face 0 selected, face 5 hidden.
        selection.Set(new MeshElement(MeshElementKind.Face, 5), true);
        Assert.True(selection.Hide(unselected: false));
        selection.Set(new MeshElement(MeshElementKind.Face, 0), true);
        var hidden = new MeshWeightPaint(mesh, MeshPaint.HiddenFaces(selection), MeshPaint.OutsideMask(selection));
        Assert.Equal(4, hidden.PaintableVertexCount);
        hidden.SetBone("upper");
        Assert.Equal([0, 1, 5, 6], DabAt(hidden, View(), Vector3.Zero, 400f, 1f, 1f)!.Keys.Order());
    }

    [Fact]
    public void ABrushInsideAFacePaintsTheVerticesOfTheAreaItCovers()
    {
        // Face 10 (vertices 12 13 18 17, x and y 0..1): a 5 px brush at its centre covers no
        // vertex but every corner's quarter of the face; near a corner, that corner's alone.
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        paint.SetBone("b4");
        var changed = DabAt(paint, View(), new Vector3(0.5f, 0.5f, 0), 5f, 1f, 1f);
        Assert.NotNull(changed);
        Assert.Equal([12, 13, 17, 18], changed!.Keys.Order());
        Assert.All(changed.Values, w => Assert.Equal(1f, On(w, "b4"), 3));

        paint = new MeshWeightPaint(mesh);
        paint.SetBone("b4");
        changed = DabAt(paint, View(), new Vector3(0.8f, 0.2f, 0), 5f, 1f, 1f);
        Assert.NotNull(changed);
        Assert.Equal([13], changed!.Keys.Order());
    }

    [Fact]
    public void BackFacesAndNonDeformBonesAreRefused()
    {
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        // From behind (the grid faces +Z): nothing faces the view.
        var eye = new Vector3(0, 0, -5);
        var behind = new MeshPaintView(Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f),
            Pixels, eye, -Vector3.UnitZ, false);
        paint.SetBone("upper");
        Assert.True(paint.BeginStroke(behind));
        Assert.Equal(0, paint.Dab(new Vector2(400, 300), 400f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f));
        Assert.Null(paint.EndStroke());

        Assert.True(paint.SetBone("ctrl"));
        Assert.False(paint.BeginStroke(View()));
        Assert.Contains("not a deform bone", paint.Refusal);
        Assert.False(paint.SetBone("nobody"));
    }

    [Fact]
    public void SampleFindsTheVertexUnderTheCursorAndItsStrongestBone()
    {
        var mesh = Load();
        var paint = new MeshWeightPaint(mesh);
        paint.SetBone("upper");
        foreach (var perspective in new[] { false, true })
        {
            var view = View(perspective);
            // A little off vertex 12 (the centre: lower 0.4, upper 0.3, b2, b3), on the grid.
            var sample = paint.Sample(Pixel(view, new Vector3(0.1f, 0.05f, 0f)), view);
            Assert.NotNull(sample);
            Assert.Equal(12, sample!.Value.Vertex);
            Assert.Equal(0.3f, sample.Value.Weight);
            Assert.Equal("lower", sample.Value.Strongest);
            Assert.Equal(0.4f, sample.Value.StrongestWeight);
            // Off the grid: nothing.
            Assert.Null(paint.Sample(Pixel(view, new Vector3(3f, 0f, 0f)), view));
        }
    }

    // ---- the commit and undo ----

    [Fact]
    public void ACommitChangesOnlyTheTouchedVerticesLinesAndUndoIsExact()
    {
        var mesh = Load();
        var document = new MeshDocument();
        var topology = MeshTopology.Build(mesh);
        document.SetTopology(mesh, topology, new MeshSelection(topology));
        var rig = document.Rig!;
        var before = document.Source.Write();
        var restJoints = rig.VertexJoints.ToArray();
        var restWeights = rig.VertexWeights.ToArray();

        var paint = new MeshWeightPaint(document.Source);
        paint.SetBone("b4");
        var view = View();
        Assert.True(paint.BeginStroke(view));
        foreach (var x in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
            paint.Dab(Pixel(view, new Vector3(x, 0, 0)), 30f, 0.37f, MeshPaintFalloff.Soft, MeshWeightBrush.Draw, 0.83f);
        var changed = paint.EndStroke()!;
        Assert.NotEmpty(changed);
        foreach (var (v, w) in changed)
        {
            Normalised(w, 1e-6f);
            Assert.All(w!, x => Assert.Equal(MathF.Round(x.Weight * 1000f) / 1000f, x.Weight));
        }

        // Undo.Record's snapshot, the commit, then Undo's restore.
        var snapshot = new MeshDocument();
        snapshot.Clone(document);
        document.SetWeights(changed);
        Assert.Same(rig, document.Rig);                    // kept, those vertices read again
        Assert.Same(mesh.Vertices, document.Source.Vertices);
        Assert.Same(topology, document.Topology);
        var after = document.Source.Write();
        var a = before.Split('\n');
        var b = after.Split('\n');
        Assert.Equal(a.Length, b.Length);
        var changedLines = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToList();
        Assert.Equal(changed.Count, changedLines.Count);
        foreach (var i in changedLines)
        {
            Assert.StartsWith("v ", a[i].Trim());
            // The position part of the line is the same: only the `w` children differ.
            Assert.Equal(a[i][..a[i].IndexOf('{')], b[i][..b[i].IndexOf('{')]);
        }
        var reloaded = MeshFile.Parse(after, "grid.mesh");
        foreach (var (v, w) in changed) Assert.True(MeshWeightPaint.SameWeights(w, reloaded.WeightsOf(v)));

        document.Clone(snapshot);
        Assert.Equal(before, document.Source.Write());
        var undone = document.Rig!;
        Assert.Equal(restJoints, undone.VertexJoints);
        Assert.Equal(restWeights, undone.VertexWeights);
    }

    // ---- posed painting ----

    [Fact]
    public void ThePosedSurfaceIsWhatTheBrushPaintsAndTheReskinMatchesAFullRebuild()
    {
        var mesh = Load();
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 10);
        Assert.True(pose.Choose(pose.FindClip("tilt"), play: false));
        Assert.True(pose.SetFrame(10));
        pose.Evaluate();
        // The top row moved toward or away from the view.
        var v = 22;
        Assert.True(Vector3.Distance(pose.Positions[v], mesh.Vertices[v]) > 0.5f);
        var view = View();
        var posedPixel = Pixel(view, pose.Positions[v]);
        Assert.True(Vector2.Distance(posedPixel, Pixel(view, mesh.Vertices[v])) > 40f);

        // At rest positions a dab where the posed vertex shows misses it (it paints the rest
        // surface there).
        var paint = new MeshWeightPaint(mesh);
        paint.SetBone("b4");
        Assert.True(paint.BeginStroke(view));
        paint.Dab(posedPixel, 4f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.DoesNotContain(v, paint.Changed);
        Assert.False(paint.EndStroke()?.ContainsKey(v) ?? false);

        // At the pose's positions it hits it.
        paint.SetPositions(pose.Positions);
        Assert.True(paint.BeginStroke(view));
        paint.Dab(posedPixel, 4f, 0.5f, MeshPaintFalloff.Hard, MeshWeightBrush.Draw, 1f);
        Assert.Contains(v, paint.Changed);
        // Live: the rig takes the working weights and the pose re-skins the vertex.
        foreach (var c in paint.Changed)
        {
            Assert.True(rig.UpdateVertex(c, paint.Weights(c)));
            pose.Reskin(c);
        }
        Assert.NotEqual(mesh.Vertices[v], pose.Positions[v]);
        var changed = paint.EndStroke()!;
        foreach (var c in paint.Touched)
        {
            rig.UpdateVertex(c, paint.Weights(c));
            pose.Reskin(c);
        }

        // A rig built again from the committed mesh skins it the same, and poses it the same.
        var committed = mesh.WithWeights(changed);
        var rebuilt = RigImporter.BuildRig(committed, []);
        Assert.Equal(rebuilt.VertexJoints, rig.VertexJoints);
        Assert.Equal(rebuilt.VertexWeights, rig.VertexWeights);
        var fresh = new MeshPose();
        fresh.Sync(committed, rebuilt, null, 10);
        Assert.True(fresh.Choose(fresh.FindClip("tilt"), play: false));
        Assert.True(fresh.SetFrame(10));
        fresh.Evaluate();
        for (var i = 0; i < committed.Vertices.Count; i++)
            Assert.True(Vector3.Distance(fresh.Positions[i], pose.Positions[i]) < 1e-5f, $"vertex {i}: {fresh.Positions[i]} vs {pose.Positions[i]}");
    }

    [Fact]
    public void ARigMadeAgainWithOnlyNewWeightsKeepsThePosesClips()
    {
        var mesh = Load();
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 10);
        var clip = pose.Clips[0];
        var reweighted = mesh.WithWeights(new Dictionary<int, MeshWeight[]?> { [0] = [new("upper", 1f)] });
        var again = RigImporter.BuildRig(reweighted, []);
        Assert.True(again.SameSkeleton(rig));
        pose.Sync(reweighted, again, null, 10);
        Assert.Same(clip, pose.Clips[0]);
    }

    // ---- an occluder: the body drawn under an item (MeshBodyPreview) ----

    // A wall facing the viewer in front of the grid's left side (x < -0.25), z in front of it.
    private static MeshRayTree Wall(float z) =>
        new([new(-3, -3, z), new(-0.25f, -3, z), new(-0.25f, 3, z), new(-3, 3, z)], [0, 1, 2, 0, 2, 3], [0, 0]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOccluderHidesWhatIsWellBehindItFromTheBrush(bool perspective)
    {
        var mesh = Load();
        var view = View(perspective);
        var left = Enumerable.Range(0, 25).Where(v => v % 5 < 2).ToArray();
        var right = Enumerable.Range(0, 25).Where(v => v % 5 >= 2).ToArray();

        // Half a metre in front, 0.1 m of slack: the vertices behind the wall aren't painted (nor
        // through the part of a face that it hides), the others are.
        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("b4"));
        paint.SetOccluder(Wall(0.5f), 0.1f);
        Assert.True(paint.HasOccluder);
        var changed = DabAt(paint, view, mesh.Vertices[12], 400f, 1f, 1f)!;
        Assert.Equal(right, changed.Keys.Order());
        Assert.All(left, v => Assert.False(paint.CanReach(v, view)));
        Assert.All(right, v => Assert.True(paint.CanReach(v, view)));
        // Nothing is sampled through it either.
        Assert.Null(paint.Sample(Pixel(view, mesh.Vertices[6]), view));
        Assert.Equal(8, paint.Sample(Pixel(view, mesh.Vertices[8]), view)!.Value.Vertex);

        // Inside the slack (cloth just under skin that pokes through): painted as if nothing were there.
        var under = new MeshWeightPaint(mesh);
        Assert.True(under.SetBone("b4"));
        under.SetOccluder(Wall(0.05f), 0.1f);
        Assert.Equal(Enumerable.Range(0, 25), DabAt(under, view, mesh.Vertices[12], 400f, 1f, 1f)!.Keys.Order());
        Assert.Equal(6, under.Sample(Pixel(view, mesh.Vertices[6]), view)!.Value.Vertex);

        // Taken away again: nothing hides.
        paint.SetOccluder(null, 0f);
        Assert.False(paint.HasOccluder);
        Assert.All(left, v => Assert.True(paint.CanReach(v, view)));
        Assert.Equal(left, DabAt(paint, view, mesh.Vertices[12], 400f, 1f, 1f)!.Keys.Order());
    }

    [Fact]
    public void AnOccluderHidesMarkedVerticesThatFaceAwayToo()
    {
        // The stretch overlay's marks (SetMarked) let the brushes take vertices that face away,
        // where nothing hides them. A body between them and the eye still hides them.
        var mesh = Load();
        var eye = new Vector3(0, 0, -5);
        var behind = new MeshPaintView(Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f),
            Pixels, eye, -Vector3.UnitZ, false);
        var left = Enumerable.Range(0, 25).Where(v => v % 5 < 2).ToArray();
        var right = Enumerable.Range(0, 25).Where(v => v % 5 >= 2).ToArray();

        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("b4"));
        // From behind and unmarked: every vertex faces away, nothing is painted.
        Assert.Null(DabAt(paint, behind, mesh.Vertices[12], 400f, 1f, 1f));

        // Marked, with a wall half a metre on the eye's side of the left columns (0.1 m of slack):
        // the marked vertices behind it stay as they are, the others are painted.
        paint.SetMarked([.. Enumerable.Repeat(true, mesh.Vertices.Count)]);
        paint.SetOccluder(Wall(-0.5f), 0.1f);
        Assert.Equal(right, DabAt(paint, behind, mesh.Vertices[12], 400f, 1f, 1f)!.Keys.Order());

        // Without the wall the marks reach them.
        paint.SetOccluder(null, 0f);
        Assert.Equal(left, DabAt(paint, behind, mesh.Vertices[12], 400f, 1f, 1f)!.Keys.Order());
    }
}
