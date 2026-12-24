//
//  `weld` (Weld.cs, the engine's MeshWeld): twins along a seam joined and everything else kept, what
//  must stay apart refused with its place, near misses by distance, the editor's Merge by Distance the
//  same, the converters writing none.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class WeldTests
{
    // Faces given as corner positions, each with vertices of its own: a mesh as split as it can be.
    private static string Split(IEnumerable<(string Group, Vector3[] Corners, string After)> faces, Func<int, string>? weights = null, string bones = "", string after = "")
    {
        var vertices = new StringBuilder();
        var groups = new List<(string Group, StringBuilder Lines)>();
        var n = 0;
        foreach (var (group, corners, paint) in faces)
        {
            if (groups.Count == 0 || groups[^1].Group != group) groups.Add((group, new StringBuilder()));
            groups[^1].Lines.Append("    f");
            foreach (var c in corners)
            {
                vertices.Append(CultureInfo.InvariantCulture, $"    v {c.X} {c.Y} {c.Z}{weights?.Invoke(n)}\n");
                groups[^1].Lines.Append(' ').Append(n++);
            }
            groups[^1].Lines.Append(paint).Append('\n');
        }
        var text = new StringBuilder("version 1\npalette palette\n").Append(bones).Append("vertices {\n").Append(vertices).Append("}\n");
        foreach (var (group, lines) in groups) text.Append(group).Append(" {\n").Append(lines).Append("}\n");
        return text.Append(after).ToString();
    }

    private static Vector3 P(float x, float y, float z) => new(x, y, z);

    private static readonly Vector3[][] Box =
    [
        [P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1)], [P(0, 1, 0), P(0, 1, 1), P(1, 1, 1), P(1, 1, 0)],
        [P(0, 0, 0), P(0, 1, 0), P(1, 1, 0), P(1, 0, 0)], [P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1)],
        [P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), P(0, 0, 1)], [P(0, 0, 1), P(0, 1, 1), P(0, 1, 0), P(0, 0, 0)],
    ];

    // Three quads in a row on y = 0, facing up.
    private static Vector3[] Tile(float x, float y = 0) => [P(x, y, 0), P(x, y, 1), P(x + 1, y, 1), P(x + 1, y, 0)];

    private const string Smooth = "faces part=body smooth=#true", Paint = " gradient=wood_brown";
    private const string Bones = "bones {\n    bone A { head 0 0 0; length 1 }\n    bone B parent=A { head 0 1 0; length 1 }\n}\n";

    private static (WeldFile File, MeshWeldPlan Plan) Planned(string text, float distance = 0, string? part = null)
    {
        var file = WeldFile.Parse(text, "test.mesh");
        return (file, file.Plan(distance, part));
    }

    private static string Welded(string text, float distance = 0)
    {
        var (file, plan) = Planned(text, distance);
        return file.Write(plan);
    }

    private static List<Vector3[]> Corners(string text)
    {
        var mesh = MeshFile.Parse(text, "test.mesh");
        return [.. mesh.Faces.Select(f => f.Vertices.Select(v => mesh.Vertices[v]).ToArray())];
    }

    [Fact]
    public void ASplitBoxIsWholeAndEveryFaceWhereItWas()
    {
        var text = Split(Box.Select((c, i) => (Smooth, c, Paint + (i == 1 ? " tone=0.3" : i == 2 ? " { tone 0.1 0.2 0.3 0.4 }" : ""))), _ => " { w A 0.75; w B 0.25 }", Bones,
            "edges {\n    sharp 0 1\n    sharp 9 8\n}\nsockets {\n    socket tip { position 0 1 0 }\n}\n");
        var (file, plan) = Planned(text);
        Assert.Equal(16, plan.Joined);
        Assert.Equal((24, 0), (plan.OpenBefore, plan.OpenAfter));
        Assert.Empty(plan.Refused);
        Assert.Equal(12, plan.Creases.Count);
        var welded = file.Write(plan);
        Assert.Equal(Corners(text), Corners(welded));
        var mesh = MeshFile.Parse(welded, "test.mesh");
        Assert.Equal(8, mesh.Vertices.Count);
        Assert.Equal(12, mesh.SharpEdges.Count);                    // the box's: the marks it had among them, once each
        Assert.Equal(0.3f, mesh.Faces.ElementAt(1).Tone);
        Assert.Equal([0.1f, 0.2f, 0.3f, 0.4f], mesh.Faces.ElementAt(2).CornerTones!);
        Assert.Contains("    v 0 0 0 { w A 0.75; w B 0.25 }\n", welded);
        Assert.Contains("socket tip", welded);
        Assert.Equal(mesh.Write(), welded);                         // the canonical form
        // Shaded as before: every corner's normal, with the marks doing what the open edges did.
        Assert.Equal(MeshImporter.ExportCornerNormals(MeshFile.Parse(text, "test.mesh")).Length, MeshImporter.ExportCornerNormals(mesh).Length);
        foreach (var (a, b) in MeshImporter.ExportCornerNormals(MeshFile.Parse(text, "test.mesh")).Zip(MeshImporter.ExportCornerNormals(mesh))) Assert.True(Vector3.Distance(a, b) < 1e-5f, $"{a} {b}");
        Assert.Equal(0, Planned(welded).Plan.Joined);
    }

    [Fact]
    public void OnlyASmoothFaceWithNoAngleNeedsTheMark()
    {
        Assert.Equal(12, Planned(Split(Box.Select(c => (Smooth, c, Paint)))).Plan.Creases.Count);
        Assert.Empty(Planned(Split(Box.Select(c => ("faces part=body", c, Paint)))).Plan.Creases);
        Assert.Empty(Planned(Split(Box.Select(c => ("faces part=body smooth=#false", c, Paint)))).Plan.Creases);
        Assert.Empty(Planned(Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1), Paint)])).Plan.Creases);     // flat: nothing to keep
    }

    private static MeshWeldRefusal Only(MeshWeldPlan plan, MeshWeldReason reason, int count)
    {
        Assert.Equal(count, plan.Refused.Count);
        Assert.All(plan.Refused, r => Assert.Equal(reason, r.Reason));
        return plan.Refused[0];
    }

    [Fact]
    public void WhatMustStayApartIsRefusedWithItsPlace()
    {
        // Weights: the seam's end at z = 1 differs, so the seam stays open.
        var (file, plan) = Planned(Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1), Paint)], v => v == 2 ? " { w A 0.6; w B 0.4 }" : " { w A 0.5; w B 0.5 }", Bones));
        Assert.Equal(0, plan.Joined);
        var at = plan.Refused.Single(r => r.Reason == MeshWeldReason.Weights);
        Assert.Equal((P(1, 0, 1), 0.1f), (at.At, MathF.Round(at.WeightDifference, 3)));
        Assert.Contains("(1 0 1) vertices 2 5: their weights differ by 0.1", file.Describe(at));
        // A small difference is nothing: the kept vertex's own weights stand.
        Assert.Equal(2, Planned(Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1), Paint)], v => v == 2 ? " { w A 0.51; w B 0.49 }" : " { w A 0.5; w B 0.5 }", Bones)).Plan.Joined);

        // Another part, and the same part's collision.
        Only(Planned(Split([(Smooth, Tile(0), Paint), ("faces part=lid", Tile(1), Paint)])).Plan, MeshWeldReason.Bodies, 2);
        Only(Planned(Split([("faces part=body", Tile(0), Paint), ("faces part=body role=collision", Tile(1), "")])).Plan, MeshWeldReason.Bodies, 2);

        // A third sheet on the edge.
        Vector3[] up = [P(1, 0, 0), P(1, 0, 1), P(1, 1, 1), P(1, 1, 0)];
        Only(Planned(Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1), Paint), (Smooth, up, Paint)])).Plan, MeshWeldReason.Crowded, 2);

        // A sheet's front and its back, and one wound the other way.
        Only(Planned(Split([(Smooth, Tile(0), Paint), (Smooth, [.. Tile(0).Reverse()], Paint)])).Plan, MeshWeldReason.BackToBack, 4);
        Only(Planned(Split([(Smooth, Tile(0), Paint), (Smooth, [.. Tile(1).Reverse()], Paint)])).Plan, MeshWeldReason.Wound, 2);

        // Two shells touching along a face, one inside no other: the boxes join, not to each other.
        var beside = Box.Select(c => c.Select(p => p + P(1, 0, 0)).ToArray());
        var two = Welded(Split(Box.Select(c => (Smooth, c, Paint))));
        var both = Split(Box.Concat(beside).Select(c => (Smooth, c, Paint)));
        Assert.Equal(6 * 4 - 8, Planned(Split(Box.Select(c => (Smooth, c, Paint)))).Plan.Joined);
        var shells = WholeBoxes();
        Only(Planned(shells).Plan, MeshWeldReason.Touching, 4);
        Assert.Equal(0, Planned(two).Plan.Joined);
        // Split as well as touching, which faces belong together on the four shared edges isn't known: those stay.
        Assert.All(Planned(both).Plan.Refused, r => Assert.Equal(1f, r.At.X));
        Assert.Equal(0, Planned(both).Plan.CrowdedAfter);
    }

    // Two boxes, each whole, side by side on x = 1.
    private static string WholeBoxes()
    {
        var one = MeshFile.Parse(Welded(Split(Box.Select(c => (Smooth, c, Paint)))), "one.mesh");
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var k = 0; k < 2; k++)
            foreach (var v in one.Vertices) text.Append(CultureInfo.InvariantCulture, $"    v {v.X + k} {v.Y} {v.Z}\n");
        text.Append("}\nfaces {\n");
        for (var k = 0; k < 2; k++)
            foreach (var f in one.Faces) text.Append("    f ").AppendJoin(' ', f.Vertices.Select(v => v + k * 8)).Append(" gradient=wood_brown\n");
        return text.Append("}\n").ToString();
    }

    [Fact]
    public void ADistanceJoinsNearMissesAndSaysWhatVanished()
    {
        // 0.4 mm apart, and a strip 0.4 mm wide between two tiles in one surface.
        var gap = Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1.0004f), Paint)]);
        Assert.Equal(0, Planned(gap).Plan.Joined);
        Assert.Equal(0, Planned(gap, 0.0003f).Plan.Joined);
        var plan = Planned(gap, 0.0005f).Plan;
        Assert.Equal(2, plan.Joined);
        Assert.InRange(plan.Moved, 0.0003f, 0.0005f);
        Assert.Equal(P(1, 0, 1), MeshFile.Parse(Welded(gap, 0.0005f), "t.mesh").Vertices[2]);     // the first stays where it is

        Vector3[] strip = [P(1, 0, 0), P(1, 0, 1), P(1.0004f, 0, 1), P(1.0004f, 0, 0)];
        var sliver = Welded(Split([(Smooth, Tile(0), Paint), (Smooth, strip, Paint), (Smooth, Tile(1.0004f), Paint)]));
        Assert.Equal(3, Corners(sliver).Count);
        plan = Planned(sliver, 0.0005f).Plan;
        Assert.Equal([1], plan.Vanished);
        Assert.Equal(0, plan.CrowdedAfter);
        Assert.Equal(2, Corners(Welded(sliver, 0.0005f)).Count);

        // Never further than asked: four vertices in a chain 0.4 mm apart don't close to one.
        var chain = Split(Enumerable.Range(0, 3).Select(i => (Smooth, new[] { P(i * 0.0004f, 0, 0), P(i * 0.0004f, 0, 1), P((i + 1) * 0.0004f, 0, 1), P((i + 1) * 0.0004f, 0, 0) }, Paint)));
        plan = Planned(Welded(chain), 0.0005f).Plan;
        Assert.InRange(plan.Moved, 0.0003f, 0.0005f);
        Assert.Contains(plan.Refused, r => r.Reason == MeshWeldReason.TooFar);
    }

    [Fact]
    public void ThePartNamedIsTheOnlyOneTouched()
    {
        var text = Split([(Smooth, Tile(0), Paint), (Smooth, Tile(1), Paint), ("faces part=lid", Tile(0, 1), Paint), ("faces part=lid", Tile(1, 1), Paint)]);
        Assert.Equal(4, Planned(text).Plan.Joined);
        var plan = Planned(text, 0, "lid").Plan;
        Assert.Equal(2, plan.Joined);
        Assert.All(plan.Seams, s => Assert.True(s.Face >= 2));
    }

    [Fact]
    public void CheckWritesNothingAndExitsTwoOnlyForWhatCouldJoin()
    {
        var path = TestPaths.Scratch("split.mesh");
        var split = Split(Box.Select(c => (Smooth, c, Paint)));
        File.WriteAllText(path, split);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(path)!, "shells.mesh"), WholeBoxes());
        var folder = Path.GetDirectoryName(path)!;
        var json = Path.Combine(folder, "report.json");
        Assert.Equal(2, Program.Main(["weld", "--check", folder, "--json", json]));
        Assert.Equal(split, File.ReadAllText(path));
        var report = JsonNode.Parse(File.ReadAllText(json))!;
        Assert.Equal((2, 1, 16), ((int)report["files"]!, (int)report["withTwins"]!, (int)report["joined"]!));
        Assert.Equal(4, report["meshes"]!.AsArray().Sum(m => m!["refused"]!.AsArray().Count));
        Assert.Equal(0, Program.Main(["weld", folder]));
        Assert.Equal(Welded(split), File.ReadAllText(path));
        Assert.Equal(WholeBoxes(), File.ReadAllText(Path.Combine(folder, "shells.mesh")));
        Assert.Equal(0, Program.Main(["weld", folder, "--check"]));     // what is refused is not a fault
    }

    [Fact]
    public void TheEditorsMergeByDistanceWritesTheSameFile()
    {
        var text = Split(Box.Select(c => (Smooth, c, Paint)), _ => " { w A 0.7512; w B 0.2488 }", Bones, "edges {\n    sharp 0 1\n}\n");
        var mesh = MeshFile.Parse(text, "test.mesh");
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        var refused = MeshOps.MergeByDistance(mesh, selection);
        Assert.False(refused.Changed);
        selection.Apply(MeshElementKind.Vertex, [.. Enumerable.Range(0, mesh.Vertices.Count)], MeshSelectOp.Set);
        var result = MeshOps.MergeByDistance(mesh, selection);
        Assert.True(result.Changed, result.Message);
        Assert.Contains("joined 16 vertices", result.Message);
        Assert.Equal(Welded(text), result.Mesh!.Write());
        Assert.Equal(8, result.Selection!.SelectedVertices().Count());
        Assert.False(MeshOps.MergeByDistance(result.Mesh, result.Selection).Changed);
    }

    [Fact]
    public void AConvertersRoundingLeavesNoTwins()
    {
        // As a converter's text comes out when two vertices 0.05 mm apart round to one place.
        var split = Split(Box.Select(c => ("faces", c, Paint)));
        var said = new List<string>();
        Assert.Equal(Welded(split), WeldFile.Fresh(split, "x.mesh", said.Add));
        Assert.Single(said);
        var whole = Welded(split);
        Assert.Same(whole, WeldFile.Fresh(whole, "x.mesh", said.Add));
        Assert.Single(said);

        // A join of a mesh with twins: its ranges in the report are the written file's.
        var a = TestPaths.Scratch("a.mesh");
        File.WriteAllText(a, split);
        var b = Path.Combine(Path.GetDirectoryName(a)!, "b.mesh");
        File.WriteAllText(b, whole);
        var output = Path.Combine(Path.GetDirectoryName(a)!, "joined.mesh");
        Assert.Equal(0, Program.Main(["join", output, a, b + "@3,0,0"]));
        Assert.Equal(0, Program.Main(["weld", output, "--check"]));
        Assert.Equal(16, MeshFile.Parse(File.ReadAllText(output), output).Vertices.Count);
    }
}
