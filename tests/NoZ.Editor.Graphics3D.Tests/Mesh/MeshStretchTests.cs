//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's stretch overlay (MeshStretch, MeshStretchMap) and marker stepping
//  (MeshMarkerStep): the ratio of a vertex is its worst edge's posed over rest length, the marks
//  (0.67, 1.5) saturated past a smooth ramp, neutral near 1; the map follows a weight change
//  through the rig and the pose's re-skin (as the editor's dab does); the brushes reach marked
//  vertices facing away and Smooth pulls them at full rate; markers step forward and back, round
//  the ends.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshStretchTests
{
    // ---- ratios ----

    [Fact]
    public void AVertexTakesItsWorstEdgeAHalvingAsBadAsADoubling()
    {
        Vector3[] rest = [new(0, 0, 0), new(1, 0, 0), new(0, 1, 0), new(5, 5, 5)];
        (int, int)[] edges = [(0, 1), (0, 2), (1, 2)];
        var lengths = new float[edges.Length];
        MeshStretch.RestLengths(rest, edges, lengths);
        Assert.Equal(1f, lengths[0], 5);
        Assert.Equal(MathF.Sqrt(2f), lengths[2], 5);

        // Edge 0-1 doubled, edge 0-2 at 0.4: vertex 0's worst is the squash (1 / 0.4 = 2.5 > 2).
        Vector3[] posed = [new(0, 0, 0), new(2, 0, 0), new(0, 0.4f, 0), new(9, 9, 9)];
        var ratios = new float[4];
        MeshStretch.Ratios(posed, edges, lengths, ratios);
        Assert.Equal(0.4f, ratios[0], 4);
        Assert.Equal(2f, ratios[1], 4);
        Assert.Equal(0.4f, ratios[2], 4);
        // No edges: rest (whatever it did).
        Assert.Equal(1f, ratios[3]);
        Assert.Equal(2f, MeshStretch.Severity(0.5f), 5);
        Assert.Equal(MeshStretch.Severity(2f), MeshStretch.Severity(0.5f), 5);
    }

    [Fact]
    public void ADegenerateRestEdgeHasNoRatio()
    {
        Vector3[] rest = [new(0, 0, 0), new(0, 0, 0), new(1, 0, 0)];
        (int, int)[] edges = [(0, 1), (1, 2)];
        var lengths = new float[2];
        MeshStretch.RestLengths(rest, edges, lengths);
        Assert.Equal(0f, lengths[0]);
        Vector3[] posed = [new(0, 0, 0), new(3, 0, 0), new(4, 0, 0)];
        var ratios = new float[3];
        MeshStretch.Ratios(posed, edges, lengths, ratios);
        // Vertex 0's only edge is degenerate: 1; vertex 1 takes edge 1-2 (1 m to 1 m).
        Assert.Equal(1f, ratios[0]);
        Assert.Equal(1f, ratios[1], 5);
    }

    // ---- marks and colours ----

    [Fact]
    public void TheMarksAreSaturatedAndTheRampBeforeThemSmooth()
    {
        Assert.True(MeshStretch.IsSquashed(0.66f));
        Assert.False(MeshStretch.IsSquashed(0.68f));
        Assert.True(MeshStretch.IsStretched(1.51f));
        Assert.False(MeshStretch.IsStretched(1.49f));

        // Neutral near rest: nothing drawn.
        Assert.Equal(0f, MeshStretch.Color(1f).W);
        Assert.Equal(0f, MeshStretch.Color(1.04f).W);
        Assert.Equal(0f, MeshStretch.Color(0.97f).W);

        // Past the marks: the saturated colour at MarkAlpha, blue squashed, red stretched.
        var squashed = MeshStretch.Color(0.5f);
        var stretched = MeshStretch.Color(2f);
        Assert.Equal(MeshStretch.MarkAlpha, squashed.W);
        Assert.Equal(MeshStretch.MarkAlpha, stretched.W);
        Assert.True(squashed.Z > 0.9f && squashed.X < 0.2f);
        Assert.True(stretched.X > 0.9f && stretched.Z < 0.2f);

        // The ramp rises without a step, stays under the marks' alpha, and jumps to them.
        var last = 0f;
        for (var r = 1.05f; r < MeshStretch.StretchMark; r += 0.01f)
        {
            var a = MeshStretch.Color(r).W;
            Assert.True(a >= last - 1e-6f, $"ratio {r}: alpha {a} after {last}");
            Assert.True(a - last < 0.05f, $"ratio {r}: a step of {a - last}");
            Assert.True(a <= MeshStretch.RampAlpha + 1e-6f);
            last = a;
        }
        Assert.True(last > 0.55f);
        last = 0f;
        for (var r = 0.95f; r > MeshStretch.SquashMark; r -= 0.005f)
        {
            var a = MeshStretch.Color(r).W;
            Assert.True(a >= last - 1e-6f && a - last < 0.05f, $"ratio {r}: alpha {a} after {last}");
            last = a;
        }
        // Blue before the squash mark, red before the stretch mark.
        Assert.True(MeshStretch.Color(0.75f).Z > MeshStretch.Color(0.75f).X);
        Assert.True(MeshStretch.Color(1.3f).X > MeshStretch.Color(1.3f).Z);
    }

    // ---- the map on a posed, rigged strip ----

    // A strip of 1 m quads up Y: vertex (i, j) = j * 2 + i at (i, j, 0), j 0..4. Rows 0..2 on
    // `lower`, rows 3..4 on `upper` (a hard seam between rows 2 and 3). Clip `pull` moves
    // `upper` 1 m up at frame 10, so the seam's edges double.
    private static string Strip()
    {
        var text = new System.Text.StringBuilder("version 1\npalette palette\nbones {\n");
        text.Append("    bone lower { head 0 0 0; length 2 }\n");
        text.Append("    bone upper parent=lower { head 0 2.5 0; length 2 }\n");
        text.Append("}\nclips {\n    clip pull pull.anim\n}\nvertices {\n");
        for (var j = 0; j < 5; j++)
            for (var i = 0; i < 2; i++)
                text.Append($"    v {i} {j} 0 {{ w {(j < 3 ? "lower" : "upper")} 1 }}\n");
        text.Append("}\nfaces smooth=#true {\n");
        for (var j = 0; j < 4; j++)
        {
            var a = j * 2;
            text.Append($"    f {a} {a + 1} {a + 3} {a + 2} gradient=skin\n");
        }
        text.Append("}\n");
        return text.ToString();
    }

    private const string Pull = "version 1\nanim fps=10 end=10\nmarkers {\n    marker rest 0\n    marker half 5\n    marker full 10\n}\nbone upper {\n    t 0 0 0 0\n    t 10 0 1 0\n}\n";

    private static MeshFile LoadStrip()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_stretch_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "strip.mesh"), Strip());
        File.WriteAllText(Path.Combine(folder, "pull.anim"), Pull);
        var mesh = MeshFile.Load(Path.Combine(folder, "strip.mesh"));
        Assert.Empty(mesh.Diagnostics);
        return mesh;
    }

    [Fact]
    public void TheMapFollowsTheRestThePoseAndAWeightChangeReskinned()
    {
        var mesh = LoadStrip();
        var topology = MeshTopology.Build(mesh);
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 10);
        var map = new MeshStretchMap();
        Assert.True(map.SetRest(mesh.Vertices, topology.Edges));
        Assert.False(map.SetRest(mesh.Vertices, topology.Edges));

        // At rest: every ratio 1, nothing marked.
        pose.Evaluate();
        map.Update(pose.Positions);
        Assert.All(map.Ratios.ToArray(), r => Assert.Equal(1f, r, 5));
        Assert.Equal(0, map.Squashed + map.Stretched);
        Assert.Empty(map.Worst(4));

        // Pulled: the seam's vertical edges (rows 2-3) double, the rest stay.
        Assert.True(pose.Choose(pose.FindClip("pull"), play: false));
        Assert.True(pose.SetFrame(10));
        pose.Evaluate();
        map.Update(pose.Positions);
        for (var v = 0; v < 10; v++)
        {
            var row = v / 2;
            Assert.Equal(row is 2 or 3 ? 2f : 1f, map.Ratio(v), 4);
        }
        Assert.Equal(4, map.Stretched);
        Assert.Equal(0, map.Squashed);
        Assert.Equal([4, 5, 6, 7], map.Worst(10).Order());

        // A weight change (the dab's path: the rig, then the pose's re-skin of that vertex):
        // vertex 4 a third on `upper` moves a third of the way; its seam edge to 6 is 1.67 m
        // now (still stretched), its edge down to 2 1.33 m (the ramp).
        Assert.True(rig.UpdateVertex(4, [new MeshWeight("lower", 2f / 3f), new MeshWeight("upper", 1f / 3f)]));
        pose.Reskin(4);
        map.Update(pose.Positions);
        Assert.Equal(2f + 1f / 3f, pose.Positions[4].Y, 4);
        Assert.Equal(5f / 3f, map.Ratio(4), 3);
        Assert.Equal(4f / 3f, map.Ratio(2), 3);
        Assert.Equal(4, map.Stretched);

        // The seam spread over rows 2 and 3 (a third, two thirds): every vertical edge above row 1 1.33 m,
        // nothing past a mark.
        foreach (var (v, upper) in new[] { (5, 1f / 3f), (6, 2f / 3f), (7, 2f / 3f) })
        {
            Assert.True(rig.UpdateVertex(v, [new MeshWeight("lower", 1f - upper), new MeshWeight("upper", upper)]));
            pose.Reskin(v);
        }
        map.Update(pose.Positions);
        Assert.Equal(0, map.Stretched + map.Squashed);
        for (var v = 0; v < 10; v++) Assert.Equal(v < 2 ? 1f : 4f / 3f, map.Ratio(v), 3);
        Assert.True(MeshStretch.Color(map.Ratio(4)).W is > 0f and < MeshStretch.MarkAlpha);
    }

    // ---- markers ----

    private static readonly AnimMarker[] Markers = [new("rest", 0), new("side", 10), new("up", 20), new("forward", 30)];

    [Fact]
    public void MarkersStepForwardAndBackRoundTheEnds()
    {
        Assert.Equal(1, MeshMarkerStep.Step(Markers, 0, 1));
        Assert.Equal(2, MeshMarkerStep.Step(Markers, 10, 1));
        Assert.Equal(3, MeshMarkerStep.Step(Markers, 20, 1));
        Assert.Equal(0, MeshMarkerStep.Step(Markers, 30, 1));
        Assert.Equal(3, MeshMarkerStep.Step(Markers, 0, -1));
        Assert.Equal(1, MeshMarkerStep.Step(Markers, 20, -1));
        // Between markers: the next one each way.
        Assert.Equal(2, MeshMarkerStep.Step(Markers, 12.5f, 1));
        Assert.Equal(1, MeshMarkerStep.Step(Markers, 12.5f, -1));
        // Not shown yet: forward starts at the first, back at the last.
        Assert.Equal(0, MeshMarkerStep.Step(Markers, float.NegativeInfinity, 1));
        Assert.Equal(3, MeshMarkerStep.Step(Markers, float.PositiveInfinity, -1));
        Assert.Equal(-1, MeshMarkerStep.Step([], 0, 1));

        Assert.Equal(2, MeshMarkerStep.At(Markers, 20.2f));
        Assert.Equal(-1, MeshMarkerStep.At(Markers, 15f));
        Assert.Equal(2, MeshMarkerStep.Find(Markers, "up"));
        Assert.Equal(3, MeshMarkerStep.Find(Markers, "FORWARD"));
        Assert.Equal(1, MeshMarkerStep.Find(Markers, "2"));
        Assert.Equal(-1, MeshMarkerStep.Find(Markers, "5"));
        Assert.Equal(-1, MeshMarkerStep.Find(Markers, "nope"));
    }

    [Fact]
    public void AClipsMarkersReachThePoseSortedByFrame()
    {
        var mesh = LoadStrip();
        var pose = new MeshPose();
        pose.Sync(mesh, RigImporter.BuildRig(mesh, []), null, 10);
        var clip = pose.Clips[pose.FindClip("pull")];
        Assert.Equal(["rest", "half", "full"], clip.Markers.Select(m => m.Name));
        var next = MeshMarkerStep.Step(clip.Markers, 0, 1);
        Assert.True(pose.Choose(pose.FindClip("pull"), play: false));
        Assert.True(pose.SetFrame(clip.Markers[next].Frame));
        Assert.Equal("half", pose.MarkerAtFrame());
    }

    // ---- marked vertices under the brushes ----

    // The strip seen orthographically (100 px a metre) from in front (+Z, the faces' side) or behind.
    private static MeshPaintView StripView(bool behind)
    {
        var centre = new Vector3(0.5f, 2f, 0f);
        var eye = centre + new Vector3(0, 0, behind ? -5f : 5f);
        var view = Matrix4x4.CreateLookAt(eye, centre, Vector3.UnitY);
        var projection = Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f);
        return new MeshPaintView(view * projection, new Vector2(800, 600), eye, behind ? -Vector3.UnitZ : Vector3.UnitZ, false);
    }

    private static Vector2 StripPixel(in MeshPaintView view, Vector3 world)
    {
        Assert.True(View3D.Project(view.ViewProjection, view.Pixels, world, out var pixel));
        return pixel;
    }

    [Fact]
    public void MarkedVerticesAreReachedFacingAwayAndSmoothedAtFullRate()
    {
        var mesh = LoadStrip();
        // Vertex 5 (upper 0) on the seam: its edge neighbours 3 (0), 4 (0) and 7 (1), a mean of 1/3.
        var marked = new bool[mesh.Vertices.Count];
        marked[5] = true;

        var behind = StripView(behind: true);
        var paint = new MeshWeightPaint(mesh);
        Assert.True(paint.SetBone("upper"));
        Assert.True(paint.BeginStroke(behind), paint.Refusal);
        Assert.Equal(0, paint.Dab(StripPixel(behind, mesh.Vertices[5]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f, step: 0.1f));
        paint.EndStroke();

        paint.SetMarked(marked);
        Assert.True(paint.BeginStroke(behind), paint.Refusal);
        Assert.Equal(1, paint.Dab(StripPixel(behind, mesh.Vertices[5]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f, step: 0.1f));
        Assert.Equal(1f / 3f, paint.Weight(5), 1e-5f);        // all the way, not 2 x 0.1 of it
        paint.EndStroke();

        // Unmarked from in front: the travel's share (SmoothPerRadius x step).
        var front = StripView(behind: false);
        var plain = new MeshWeightPaint(mesh);
        Assert.True(plain.SetBone("upper"));
        Assert.True(plain.BeginStroke(front), plain.Refusal);
        plain.Dab(StripPixel(front, mesh.Vertices[5]), 5f, 1f, MeshPaintFalloff.Hard, MeshWeightBrush.Smooth, 1f, step: 0.1f);
        Assert.Equal(1f / 3f * MeshWeightPaint.SmoothPerRadius * 0.1f, plain.Weight(5), 1e-5f);
    }
}
