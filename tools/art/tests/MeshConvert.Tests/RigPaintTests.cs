//
//  Weights painted by hand survive every rig run (AutoRig/RigPaint.cs), on the generated biped:
//  a few vertices given weights as the editor's weight paint writes them (quoted bone names,
//  thousandths) keep them byte for byte through a joint moved, a weight setting, a tune that
//  writes and a plain run, which repeats to the byte; `unpaint` drops only its selection;
//  `--painted replace` drops them all; a mesh without marks is refused until told; a painted
//  vertex is found again by place when its index changed and dropped when it names a bone the
//  rig lost; the doctor and the check say where weights were painted.
//

using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class RigPaintTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    // The vertices nearest a point, as the brush would take them.
    private static int[] Near(string mesh, Vector3 at, int count)
    {
        var file = RigFile.Read(mesh);
        return Enumerable.Range(0, file.Vertices.Count).OrderBy(v => (file.Vertices[v] - at).Length()).Take(count).OrderBy(v => v).ToArray();
    }

    // As the editor saves a weight paint: the vertex's line with its new weights, bone names quoted.
    private static void Paint(string mesh, IEnumerable<int> vertices, string weights)
    {
        var lines = File.ReadAllText(mesh).Split('\n');
        var set = vertices.ToHashSet();
        var index = -1;
        var inside = false;
        for (var k = 0; k < lines.Length; k++)
        {
            if (lines[k].StartsWith("vertices", StringComparison.Ordinal)) { inside = true; continue; }
            if (!inside) continue;
            if (lines[k].StartsWith('}')) break;
            var m = Regex.Match(lines[k], @"^(\s*v \S+ \S+ \S+)");
            if (!m.Success) continue;
            if (set.Contains(++index)) lines[k] = m.Groups[1].Value + " { " + weights + " }";
        }
        File.WriteAllText(mesh, string.Join('\n', lines));
    }

    // Each vertex's weights as the file writes them.
    private static string[] Written(string mesh)
    {
        var text = File.ReadAllText(mesh);
        var start = text.IndexOf("\nvertices", StringComparison.Ordinal);
        return Regex.Matches(text[start..text.IndexOf("\n}", start, StringComparison.Ordinal)], @"\n\s*v [^\n{]*(\{[^}\n]*\})?").Select(m => m.Groups[1].Value.Replace("\"", "")).ToArray();
    }

    private const string Shoulder = "w \"mixamorig:LeftArm\" 0.437; w \"mixamorig:LeftShoulder\" 0.563";
    private const string Hip = "w \"mixamorig:Hips\" 0.75; w \"mixamorig:LeftUpLeg\" 0.25";

    [Fact]
    public void PaintedWeightsSurviveEveryRunByteForByte()
    {
        var mesh = biped.Copy("paint_keep");
        var rig = Rigged.Load(mesh);
        var shoulder = Near(mesh, rig.Head[rig.Need("LeftArm")] + new Vector3(0, 0.04f, 0), 6);
        var hip = Near(mesh, rig.Head[rig.Need("LeftUpLeg")] + new Vector3(0.03f, 0, 0.05f), 4);
        Paint(mesh, shoulder, Shoulder);
        Paint(mesh, hip, Hip);
        var painted = Written(mesh);
        var all = shoulder.Concat(hip).ToArray();
        void Kept(string after)
        {
            var now = Written(mesh);
            foreach (var v in all) Assert.True(painted[v] == now[v], $"{after}: vertex {v} has {now[v]}, was painted {painted[v]}");
        }

        Assert.Equal(0, Program.Main(["rig", "joint", mesh, "LeftArm", "nudge", "0", "0.01", "0", "--mirror", "1"]));
        Kept("rig joint nudge");
        var recipe = Recipe.Read(AutoRigger.RecipePathFor(mesh));
        Assert.Equal(all.OrderBy(v => v), recipe.Painted.Keys);
        Assert.Equal(0.437f, recipe.Painted[shoulder[0]].W.Single(w => w.Bone == "mixamorig:LeftArm").W);

        Assert.Equal(0, Program.Main(["rig", "weight", mesh, "bone", "LeftArm", "--reach", "1.2"]));
        Kept("rig weight bone");
        var tuned = RigTune.Run(new TuneOptions { Mesh = mesh, Joints = ["LeftUpLeg"], Knobs = ["reach", "blend"], Poses = PoseSet.Load(null), Clips = false, Seconds = 60, Write = true });
        Assert.Contains(tuned.Notes, n => n.Contains("painted by hand", StringComparison.Ordinal));
        Kept("rig tune --write 1");
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh });
        Kept("rig");
        var text = File.ReadAllText(mesh);
        var recipeText = File.ReadAllText(AutoRigger.RecipePathFor(mesh));
        var again = AutoRigger.Run(new RigOptions { In = mesh, Out = mesh });
        Assert.Equal(text, File.ReadAllText(mesh));
        Assert.Equal(recipeText, File.ReadAllText(AutoRigger.RecipePathFor(mesh)));
        Assert.Equal(all.Length, again.Paint.Kept);
        Assert.Equal(0, again.Paint.Taken);
        Assert.Equal(all.Length, Rigged.Load(mesh).PaintedCount);
    }

    [Fact]
    public void UnpaintDropsOnlyItsSelectionAndReplaceDropsAll()
    {
        var mesh = biped.Copy("paint_drop");
        var rig = Rigged.Load(mesh);
        var at = rig.Head[rig.Need("LeftArm")] + new Vector3(0, 0.04f, 0);
        var shoulder = Near(mesh, at, 6);
        var hip = Near(mesh, rig.Head[rig.Need("LeftUpLeg")] + new Vector3(0.03f, 0, 0.05f), 4);
        Paint(mesh, shoulder, Shoulder);
        Paint(mesh, hip, Hip);
        var painted = Written(mesh);
        var solver = Written(biped.Mesh);

        // Not yet taken into the recipe (no run since the paint): unpaint takes them in first, then drops its selection.
        var reach = shoulder.Max(v => (rig.File.Vertices[v] - at).Length()) + 0.001f;
        Assert.Equal(0, Program.Main(["rig", "unpaint", mesh, "--select", FormattableString.Invariant($"sphere {at.X} {at.Y} {at.Z} {reach}")]));
        var now = Written(mesh);
        foreach (var v in shoulder) Assert.Equal(solver[v], now[v]);
        foreach (var v in hip) Assert.Equal(painted[v], now[v]);
        Assert.Equal(hip, Recipe.Read(AutoRigger.RecipePathFor(mesh)).Painted.Keys);

        var replaced = AutoRigger.Run(new RigOptions { In = mesh, Out = mesh, Painted = PaintedMode.Replace });
        Assert.Equal(hip.Length, replaced.Paint.Replaced);
        Assert.Equal(biped.RiggedText.Split("\nvertices")[1], File.ReadAllText(mesh).Split("\nvertices")[1]);
        Assert.Empty(Recipe.Read(AutoRigger.RecipePathFor(mesh)).Painted);
    }

    [Fact]
    public void AMeshWithoutMarksIsRefusedUntilTold()
    {
        var mesh = biped.Copy("paint_unmarked");
        var path = AutoRigger.RecipePathFor(mesh);
        var recipe = Recipe.Read(path);
        recipe.Written = "";
        File.WriteAllText(path, recipe.Write());
        var rig = Rigged.Load(mesh);
        var hip = Near(mesh, rig.Head[rig.Need("LeftUpLeg")] + new Vector3(0.03f, 0, 0.05f), 4);
        Paint(mesh, hip, Hip);
        var before = File.ReadAllText(mesh);
        var weights = Written(mesh);

        Assert.Throws<RigPaintedException>(() => AutoRigger.Run(new RigOptions { In = mesh, Out = mesh }));
        Assert.Equal(3, Program.Main(["rig", mesh, "--check", "0"]));
        Assert.Equal(3, Program.Main(["rig", "joint", mesh, "LeftArm", "nudge", "0", "0.01", "0"]));
        Assert.Equal(before, File.ReadAllText(mesh));

        // Told to keep: what differs from the recipe's weights is what was painted, and nothing else.
        var kept = AutoRigger.Run(new RigOptions { In = mesh, Out = mesh, Painted = PaintedMode.Keep });
        Assert.True(kept.Paint.Unmarked);
        Assert.Equal(hip, Recipe.Read(path).Painted.Keys);
        Assert.Equal(weights, Written(mesh));
        // Marked from now on: a joint moves without being told again.
        Assert.Equal(0, Program.Main(["rig", "joint", mesh, "LeftArm", "nudge", "0", "0.01", "0"]));
    }

    [Fact]
    public void APaintedVertexIsFoundByPlaceAndDroppedWithItsBone()
    {
        var recipe = new Recipe();
        recipe.Painted[0] = new PaintedVertex { At = new Vector3(0, 1, 0), W = [("mixamorig:Hips", 1f)] };
        recipe.Painted[1] = new PaintedVertex { At = new Vector3(0, 2, 0), W = [("mixamorig:LeftEar2", 0.6f), ("mixamorig:Head", 0.4f)] };
        recipe.Painted[2] = new PaintedVertex { At = new Vector3(5, 5, 5), W = [("mixamorig:Head", 1f)] };
        // The mesh's vertices in another order: vertex 0's place is now index 3.
        Vector3[] positions = [new(0, 2, 0), new(1, 0, 0), new(2, 0, 0), new(0, 1.0002f, 0)];
        var weights = positions.Select(_ => new (string, float)[] { ("mixamorig:Spine", 1f) }).ToArray();
        var exact = new bool[positions.Length];
        var report = new PaintReport();
        RigPaint.Apply(recipe, positions, ["mixamorig:Hips", "mixamorig:Head", "mixamorig:Spine"], weights, exact, report);
        Assert.Equal(1, report.Kept);
        Assert.Equal(1, report.ByPlace);
        Assert.Equal([3], recipe.Painted.Keys);
        Assert.Equal("mixamorig:Hips", weights[3][0].Item1);
        Assert.True(exact[3]);
        Assert.Equal(2, report.Dropped.Count);
        Assert.Contains(report.Dropped, d => d.Vertex == 1 && d.Why.Contains("LeftEar2", StringComparison.Ordinal));
        Assert.Contains(report.Dropped, d => d.Vertex == 2 && d.Why.Contains("no vertex", StringComparison.Ordinal));
        Assert.Contains("dropped", report.Line(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheDoctorAndTheCheckSayWhereWeightsWerePainted()
    {
        var mesh = biped.Copy("paint_doctor");
        var rig = Rigged.Load(mesh);
        var shoulder = Near(mesh, rig.Head[rig.Need("LeftArm")], 40);
        // Painted badly: the whole shoulder on the collar bone, so a raised arm leaves it behind.
        Paint(mesh, shoulder, "w \"mixamorig:LeftShoulder\" 1");
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh });
        rig = Rigged.Load(mesh);
        Assert.Equal(40, rig.PaintedCount);
        var report = RigDoctor.Run(rig, new DoctorOptions { Poses = PoseSet.Load(null), Clips = false });
        Assert.Equal(40, report.Painted);
        var onPaint = report.Faults.Where(f => f.Painted > 0).ToList();
        Assert.NotEmpty(onPaint);
        Assert.Contains(onPaint, f => f.Fix.Contains("rig unpaint", StringComparison.Ordinal));
        Assert.All(onPaint, f => Assert.Contains("painted by hand", f.Text, StringComparison.Ordinal));
        var symmetric = RigCheck.Run(rig).Single(r => r.Name == "weights: symmetric");
        Assert.Contains("painted by hand", symmetric.Detail, StringComparison.Ordinal);
        Assert.NotEqual("fail", symmetric.Status);
    }
}
