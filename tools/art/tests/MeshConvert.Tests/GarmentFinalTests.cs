//
//  When an item is good it is accepted (`garment accept`, Garment/GarmentHand.cs GarmentFinal): its
//  recipe and source go, the .mesh and its .meta stay byte for byte, and from then on no tool
//  writes it (exit 3) while every read-only command works: the check (saying what it cannot compute
//  without the model), a shot, a try look, the kit, the importer's composition. Two helpers act
//  only when asked: `garment reskin` (weights from the body again) and `garment mirror` (the other
//  side's final item). An opened held shell, an opened loose sheet, a mirrored pair, a kit with a
//  final item among fitted ones.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public abstract class GarmentFinalCases(TunicFixture made)
{
    protected readonly TunicFixture tunic = made;

    protected const int Around = 48;
    protected const float Rx = 0.28f, Rz = 0.2f, Bottom = 1.1f, Step = 0.02f, Thick = 0.008f;

    protected (string Folder, string Body) Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "final_" + name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        var body = Path.Combine(folder, "body.mesh");
        File.Copy(tunic.Body, body);
        return (folder, body);
    }

    protected static string Tube(float top, bool shell, float x0 = 0, float rx = Rx, float rz = Rz, float bottom = Bottom)
    {
        var rings = (int)MathF.Round((top - bottom) / Step) + 1;
        var v = new List<Vector3>();
        var f = new List<int[]>();
        void Rings(float inset)
        {
            for (var r = 0; r < rings; r++)
                for (var j = 0; j < Around; j++)
                {
                    var a = 2 * MathF.PI * j / Around;
                    v.Add(new Vector3(x0 + (rx - inset) * MathF.Cos(a), bottom + (top - bottom) * r / (rings - 1), (rz - inset) * MathF.Sin(a)));
                }
        }
        int O(int r, int j) => r * Around + (j % Around);
        int I(int r, int j) => rings * Around + r * Around + (j % Around);
        Rings(0);
        for (var r = 0; r + 1 < rings; r++)
            for (var j = 0; j < Around; j++) f.Add([O(r, j), O(r + 1, j), O(r + 1, j + 1), O(r, j + 1)]);
        if (shell)
        {
            Rings(Thick);
            for (var r = 0; r + 1 < rings; r++)
                for (var j = 0; j < Around; j++) f.Add([I(r, j), I(r, j + 1), I(r + 1, j + 1), I(r + 1, j)]);
            var t = rings - 1;
            for (var j = 0; j < Around; j++)
            {
                f.Add([O(t, j), I(t, j), I(t, j + 1), O(t, j + 1)]);
                f.Add([O(0, j), O(0, j + 1), I(0, j + 1), I(0, j)]);
            }
        }
        return RigBench.StaticText(v, f, f.Select(_ => "leather_brown").ToList());
    }

    protected static string Item(string folder, string body, string name, bool held)
    {
        var source = Path.Combine(folder, name + "_static.mesh");
        File.WriteAllText(source, Tube(1.5f, held));
        var item = Path.Combine(folder, name + ".mesh");
        if (held)
        {
            Assert.Equal(0, Program.Main(["garment", source, body, item, "--hold", "Spine2", "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "hold", item, "Spine2", "--fit", "0", "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "place", item, "turn", "0", "4", "0", "--check", "0"]));
        }
        else
        {
            Assert.Equal(0, Program.Main(["garment", source, body, item, "--check", "0"]));
            Assert.True(Program.Main(["garment", "hang", item, "all", "--check", "0"]) is 0 or 2);
        }
        Assert.True(Program.Main(["garment", "open", item, "LeftArm,RightArm", "--margin", "0.01", "--check", "0"]) is 0 or 2);
        return item;
    }

    protected static List<string> Lines(string item) => [.. File.ReadAllText(item).Replace("\r\n", "\n").Split('\n')];

    // A face split at its middle (a new vertex) and a vertex moved: a clean-up as the editor saves it.
    protected static void CleanUp(string item)
    {
        var mesh = MeshFile.Load(item);
        var text = File.ReadAllText(item);
        var lines = Lines(item);
        var vs = Enumerable.Range(0, lines.Count).Where(i => lines[i].StartsWith("    v ", StringComparison.Ordinal)).ToList();
        var fs = Enumerable.Range(0, lines.Count).Where(i => lines[i].StartsWith("    f ", StringComparison.Ordinal)).ToList();
        var w = lines[fs[20]].Trim().Split(' ');
        var corners = w.Skip(1).TakeWhile(x => int.TryParse(x, out _)).Select(int.Parse).ToArray();
        var rest = string.Join(' ', w.Skip(1 + corners.Length));
        var middle = corners.Aggregate(Vector3.Zero, (s, k) => s + mesh.Vertices[k]) / corners.Length;
        var added = vs.Count;
        var firstWeights = lines[vs[corners[0]]][lines[vs[corners[0]]].IndexOf('{')..];
        lines[fs[20]] = string.Join('\n', corners.Select((c, i) => $"    f {c} {corners[(i + 1) % corners.Length]} {added} {rest}".TrimEnd()));
        lines.Insert(vs[^1] + 1, $"    v {Rig.RigMath.Num(middle.X, 4)} {Rig.RigMath.Num(middle.Y, 4)} {Rig.RigMath.Num(middle.Z, 4)} {firstWeights}");
        var p = mesh.Vertices[3];
        lines[vs[3]] = $"    v {Rig.RigMath.Num(p.X, 4)} {Rig.RigMath.Num(p.Y + 0.002f, 4)} {Rig.RigMath.Num(p.Z, 4)} " + lines[vs[3]][lines[vs[3]].IndexOf('{')..];
        File.WriteAllText(item, string.Join('\n', lines));
        Assert.NotEqual(text, File.ReadAllText(item));
    }

    protected static string[] Files(string item) => Directory.GetFiles(Path.GetDirectoryName(item)!, Path.GetFileNameWithoutExtension(item) + ".*").Select(Path.GetFileName).Order().ToArray()!;
}

public class GarmentFinalTests(TunicFixture made) : GarmentFinalCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void AnAcceptedItemIsFinalNoToolWritesItAndReadOnlyCommandsWork()
    {
        var (folder, body) = Folder("accept");
        foreach (var held in new[] { true, false })
        {
            var name = held ? "held" : "loose";
            var item = Item(folder, body, name, held);
            var text = File.ReadAllText(item);
            var meta = File.ReadAllText(item + ".meta");
            Assert.Equal(0, Program.Main(["garment", "accept", item]));
            Assert.Equal([$"{name}.mesh", $"{name}.mesh.meta"], Files(item));
            Assert.Equal(text, File.ReadAllText(item));
            Assert.Equal(meta, File.ReadAllText(item + ".meta"));
            Assert.True(GarmentFinal.Is(item));
            Assert.Equal(0, Program.Main(["garment", "accept", item]));
            // The person's clean-up: any topology.
            CleanUp(item);
            var edited = File.ReadAllText(item);
            string[][] commands =
            [
                ["garment", item, "--check", "0"], ["garment", "open", item, "off"], ["garment", "place", item, "nudge", "0", "0.001", "0"],
                ["garment", "part", item, "0", "rigid"], ["garment", "hold", item, "Spine2", "--fit", "0"], ["garment", "lay", item, "Spine2"], ["garment", "fit", item, "gap", "0.004"],
                ["garment", "hang", item, "none"], ["garment", "limit", item, "shoulders", "0.003"], ["garment", "colours", item, Path.Combine(folder, name + "_static.mesh")],
                ["garment", "set", item, "skin smooth=2"], ["garment", "try", item, "--try", "a: skin smooth=2", "--rows", "rest", "--work", Path.Combine(folder, "try")],
                ["garment", "try", item, "--set", "skin smooth=2", "--keep", "1", "--rows", "rest", "--work", Path.Combine(folder, "try")],
                ["garment", "unpaint", item], ["garment", "unpin", item], ["garment", "source", item],
            ];
            foreach (var command in commands)
            {
                Assert.True(Program.Main([.. command]) == 3, $"`{string.Join(' ', command.Take(3))}` on a final item is not refused");
                Assert.Equal(edited, File.ReadAllText(item));
                Assert.Equal([$"{name}.mesh", $"{name}.mesh.meta"], Files(item));
            }
            var e = Assert.Throws<GarmentFinalException>(() => GarmentBuild.Run(new BuildOptions { Item = item }));
            Assert.Contains("is final", e.Message);
            Assert.Contains("mesh editor", e.Message);
            Assert.Contains("--start-over 1", e.Message);
            // Read-only: the check (saying what it cannot compute), a shot, a try look, measure.
            var json = Path.Combine(folder, name + "_check.json");
            Assert.True(Program.Main(["garment", "check", item, "--clips", "none", "--json", json]) is 0 or 2);
            var facts = JsonNode.Parse(File.ReadAllText(json))!;
            Assert.Contains("final item (no recipe, no source): not computed", facts.ToJsonString());
            if (held) Assert.Contains("held by Spine2 (final, from the item itself)", facts.ToJsonString());
            Assert.Equal(0, Program.Main(["garment", "shot", item, Path.Combine(folder, name + ".png"), "--view", "front", "--size", "160x200"]));
            Assert.Equal(0, Program.Main(["garment", "try", item, "--rows", "rest", "--work", Path.Combine(folder, "look_" + name)]));
            Assert.Equal(0, Program.Main(["measure", item, "bounds"]));
            Assert.Equal(edited, File.ReadAllText(item));
            // Started over on purpose from the model: fitted again, with a recipe.
            if (!held)
            {
                Assert.True(Program.Main(["garment", Path.Combine(folder, name + "_static.mesh"), body, item, "--start-over", "1", "--check", "0"]) is 0 or 2);
                Assert.False(GarmentFinal.Is(item));
                Assert.True(File.Exists(GarmentFiles.RecipePathFor(item)));
            }
        }
    }

    [Fact]
    public void ReskinTakesAFinalItemsWeightsFromTheBodyWhenAskedAndAHeldItemKeepsItsBone()
    {
        var (folder, body) = Folder("reskin");
        var loose = Item(folder, body, "loose", false);
        var held = Item(folder, body, "held", true);
        Assert.Equal(0, Program.Main(["garment", "accept", loose]));
        Assert.Equal(0, Program.Main(["garment", "accept", held]));
        CleanUp(loose);
        var before = RigFile.Read(loose);
        var heldText = File.ReadAllText(held);
        // The body weighted again: nothing of the items is written by that, and the line says so.
        var note = GarmentFiles.WornItemsNote(body);
        Assert.NotNull(note);
        Assert.Contains("2 final", note);
        File.WriteAllText(body, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(body), @"\{ w (\S+) ([0-9.]+); w (\S+) ([0-9.]+)", m =>
        {
            var a = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var b = float.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
            return a < 0.1f ? m.Value : $"{{ w {m.Groups[1].Value} {(a - 0.05f).ToString("0.###", CultureInfo.InvariantCulture)}; w {m.Groups[3].Value} {(b + 0.05f).ToString("0.###", CultureInfo.InvariantCulture)}";
        }));
        Assert.Equal(before.Text, File.ReadAllText(loose));
        Assert.Equal(0, Program.Main(["garment", "reskin", loose]));
        var after = RigFile.Read(loose);
        // The shape untouched (the very lines of the places and faces), the weights the body's now.
        Assert.Equal(before.Vertices, after.Vertices);
        Assert.Equal(before.Faces.Select(f => string.Join(' ', f)), after.Faces.Select(f => string.Join(' ', f)));
        Assert.NotEqual(before.Weights().Select(GarmentFiles.WeightKey), after.Weights().Select(GarmentFiles.WeightKey));
        Assert.All(after.Weights(), w => Assert.InRange(w.Sum(x => x.W), 0.9985f, 1.0015f));
        // A held item keeps its bone: nothing written.
        Assert.Equal(0, Program.Main(["garment", "reskin", held]));
        Assert.Equal(heldText, File.ReadAllText(held));
        // A fitted item is reskinned by its build, not by reskin.
        var fitted = Item(folder, body, "fitted", false);
        Assert.Equal(1, Program.Main(["garment", "reskin", fitted]));
    }

    [Fact]
    public void AFinalItemMirrorsIntoTheOtherSidesFinalItemOnlyWhenAsked()
    {
        var (folder, body) = Folder("pair");
        // A band round the left upper arm, loose, fitted, then accepted and cleaned up.
        var rigged = Rigged.Load(body);
        var arm = rigged.Need("LeftArm");
        var centre = (rigged.Head[arm] + rigged.Tail[arm]) / 2;
        var source = Path.Combine(folder, "band_static.mesh");
        File.WriteAllText(source, Tube(centre.Y + 0.03f, false, centre.X, 0.06f, 0.06f, centre.Y - 0.03f));
        var left = Path.Combine(folder, "band_l.mesh");
        Assert.True(Program.Main(["garment", source, body, left, "--lay", "LeftArm", "--check", "0"]) is 0 or 2);
        var right = Path.Combine(folder, "band_r.mesh");
        Assert.True(Program.Main(["garment", "mirror", left, right, "--check", "0"]) is 0 or 2);
        Assert.Equal(0, Program.Main(["garment", "accept", left]));
        Assert.Equal(0, Program.Main(["garment", "accept", right]));
        Assert.Equal(["band_r.mesh", "band_r.mesh.meta"], Files(right));
        CleanUp(left);
        // Onto the final right one: refused; asked for (--start-over 1): the left one as it stands, mirrored.
        var rightText = File.ReadAllText(right);
        Assert.Equal(3, Program.Main(["garment", "mirror", left, right]));
        Assert.Equal(rightText, File.ReadAllText(right));
        Assert.True(Program.Main(["garment", "mirror", left, right, "--start-over", "1"]) is 0 or 2);
        Assert.True(GarmentFinal.Is(right));
        var l = RigFile.Read(left);
        var r = RigFile.Read(right);
        var cx = rigged.Cx;
        Assert.Equal(l.Vertices.Count, r.Vertices.Count);
        for (var k = 0; k < l.Vertices.Count; k++)
            Assert.True((new Vector3(2 * cx - l.Vertices[k].X, l.Vertices[k].Y, l.Vertices[k].Z) - r.Vertices[k]).Length() < 2e-4f, $"vertex {k}");
        var lw = l.Weights();
        var rw = r.Weights();
        for (var k = 0; k < lw.Length; k++)
            Assert.Equal(lw[k].Select(x => (GarmentEdits.Side(x.Bone), x.W)), rw[k]);
        // Mirrored the other way round too (a final right one is mirrored to a new left one).
        var again = Path.Combine(folder, "band_l2.mesh");
        Assert.True(Program.Main(["garment", "mirror", right, again]) is 0 or 2);
        Assert.Equal(l.Vertices.Count, RigFile.Read(again).Vertices.Count);
    }
}

public class GarmentFinalKitTests(TunicFixture made) : GarmentFinalCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void AKitWithAFinalItemAmongFittedOnesIsComposedCheckedAndImported()
    {
        var (folder, body) = Folder("kit");
        string final = "", fitted = "";
        TestPaths.Beside<Action>([() => final = Item(folder, body, "final", true), () => fitted = Item(folder, body, "fitted", false)], make => make());
        Assert.Equal(0, Program.Main(["garment", "accept", final]));
        CleanUp(final);
        var finalText = File.ReadAllText(final);
        var kit = Path.Combine(folder, "kit.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kit, body, final, fitted]));
        Assert.Equal(finalText, File.ReadAllText(final));
        var json = Path.Combine(folder, "kit_check.json");
        Assert.True(Program.Main(["garment", "check", kit, "--clips", "none", "--json", json]) is 0 or 2);
        var items = JsonNode.Parse(File.ReadAllText(json))!["items"]!.AsArray();
        Assert.Contains("final item", items[0]!.ToJsonString());
        Assert.DoesNotContain("final item", items[1]!.ToJsonString());
        // The importer composes the kit the tool checks: the final item as the person left it.
        var tool = Worn.Read(kit)!.Compose();
        var editor = MeshFile.LoadResolved(kit);
        Assert.Equal(tool.Hidden, editor.Kit!.HiddenParentFaces);
        Assert.Equal(tool.Kit.File.Faces.Count, editor.FaceCount);
        var mine = tool.Kit.File;
        var theirs = editor.Groups.SelectMany(g => g.Faces).ToList();
        for (var f = 0; f < mine.Faces.Count; f++)
            for (var k = 0; k < mine.Faces[f].Length; k++)
                Assert.True((mine.Vertices[mine.Faces[f][k]] - editor.Vertices[theirs[f].Vertices[k]]).Length() < 1e-5f, $"face {f} corner {k}");
        // The fitted item is still built (and guarded); the final one is not touched by that.
        Assert.True(Program.Main(["garment", fitted, "--check", "0"]) is 0 or 2);
        Assert.Equal(finalText, File.ReadAllText(final));
    }
}
