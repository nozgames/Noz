//
//  A person's hand work on a worn item is never lost to a tool run (Garment/GarmentHand.cs;
//  README.md "Cleaning an item up by hand"). Hand edits are simulated on the item's
//  .mesh text as the mesh editor saves them: an opening's rim vertex moved, a source vertex moved,
//  a face deleted, a face split, two vertices merged, a face's gradient changed, sharp edges,
//  weights painted. Every command that writes the item refuses what it cannot carry (exit 3, the
//  item untouched) and carries the rest; `--hand discard` drops them on purpose; `garment source`
//  adopts the item as it stands, after which a rebuild, a rebuild on a body weighted again and the
//  kit leave every vertex and face where the person put them, nothing of the fit applied again.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public abstract class GarmentHandCases(TunicFixture made)
{
    protected readonly TunicFixture tunic = made;

    protected const int Around = 48;
    protected const float Rx = 0.28f, Rz = 0.2f, Bottom = 1.1f, Step = 0.02f, Thick = 0.008f;

    protected static string F(float v) => v.ToString(CultureInfo.InvariantCulture);

    // A folder of its own with a copy of the biped body (a test may weight it again).
    protected (string Folder, string Body) Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "hand_" + name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        var body = Path.Combine(folder, "body.mesh");
        File.Copy(tunic.Body, body);
        return (folder, body);
    }

    // A tube round the chest from Bottom to `top` (GarmentOpenTests' tube): a sheet, or a shell.
    protected static string Tube(float top, bool shell)
    {
        var rings = (int)MathF.Round((top - Bottom) / Step) + 1;
        var v = new List<Vector3>();
        var f = new List<int[]>();
        void Rings(float inset)
        {
            for (var r = 0; r < rings; r++)
                for (var j = 0; j < Around; j++)
                {
                    var a = 2 * MathF.PI * j / Around;
                    v.Add(new Vector3((Rx - inset) * MathF.Cos(a), Bottom + (top - Bottom) * r / (rings - 1), (Rz - inset) * MathF.Sin(a)));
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

    // A held shell round the chest, turned, a part scaled, opened for the arms; or loose cloth (a
    // sheet keeping its own shape) opened the same way.
    protected (string Item, string Body, string Folder) Item(string name, bool held)
    {
        var (folder, body) = Folder(name);
        var source = Path.Combine(folder, name + "_static.mesh");
        File.WriteAllText(source, Tube(1.5f, held));
        var item = Path.Combine(folder, name + ".mesh");
        if (held)
        {
            Assert.Equal(0, Program.Main(["garment", source, body, item, "--hold", "Spine2", "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "hold", item, "Spine2", "--fit", "0", "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "place", item, "turn", "0", "4", "0", "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "part", item, "0", "scale", "1.03", "1", "1.02", "--check", "0"]));
        }
        else
        {
            Assert.Equal(0, Program.Main(["garment", source, body, item, "--check", "0"]));
            Assert.True(Program.Main(["garment", "hang", item, "all", "--check", "0"]) is 0 or 2);
        }
        Assert.True(Program.Main(["garment", "open", item, "LeftArm,RightArm", "--margin", "0.01", "--check", "0"]) is 0 or 2);
        return (item, body, folder);
    }

    // ---- hand edits on the .mesh text, as the editor saves them ----

    protected static List<string> Lines(string item) => [.. File.ReadAllText(item).Replace("\r\n", "\n").Split('\n')];
    protected static List<int> Where(List<string> lines, string prefix) => Enumerable.Range(0, lines.Count).Where(i => lines[i].StartsWith(prefix, StringComparison.Ordinal)).ToList();
    protected static void Save(string item, List<string> lines) => File.WriteAllText(item, string.Join('\n', lines));

    protected static Vector3 At(string line)
    {
        var w = line.Trim().Split(' ');
        return new Vector3(float.Parse(w[1], CultureInfo.InvariantCulture), float.Parse(w[2], CultureInfo.InvariantCulture), float.Parse(w[3], CultureInfo.InvariantCulture));
    }

    protected static string WithAt(string line, Vector3 p)
    {
        var w = line.Trim().Split(' ', 5);
        return $"    v {Rig.RigMath.Num(p.X, 4)} {Rig.RigMath.Num(p.Y, 4)} {Rig.RigMath.Num(p.Z, 4)}" + (w.Length > 4 ? " " + w[4] : "");
    }

    protected static void Move(string item, int vertex, Vector3 by)
    {
        var lines = Lines(item);
        var v = Where(lines, "    v ")[vertex];
        lines[v] = WithAt(lines[v], At(lines[v]) + by);
        Save(item, lines);
    }

    // An opening's new vertex (the item's after the source's kept ones), on the +x side.
    protected static int RimVertex(string item)
    {
        var map = OpenMap.Parse(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).WrittenOpened);
        var file = RigFile.Read(item);
        return Enumerable.Range(map.Kept.Length, map.Made.Length).First(k => file.Vertices[k].X > 0);
    }

    protected static void DeleteFace(string item, int face)
    {
        var lines = Lines(item);
        lines.RemoveAt(Where(lines, "    f ")[face]);
        Save(item, lines);
    }

    protected static (int[] Corners, string Tail) Face(string line)
    {
        var w = line.Trim().Split(' ');
        var corners = w.Skip(1).TakeWhile(x => int.TryParse(x, out _)).Select(int.Parse).ToArray();
        return (corners, string.Join(' ', w.Skip(1 + corners.Length)));
    }

    // Split a face at its middle: a new vertex (its weights the first corner's), a triangle each side.
    protected static void SplitFace(string item, int face)
    {
        var lines = Lines(item);
        var vs = Where(lines, "    v ");
        var at = Where(lines, "    f ")[face];
        var (corners, rest) = Face(lines[at]);
        var middle = corners.Aggregate(Vector3.Zero, (s, k) => s + At(lines[vs[k]])) / corners.Length;
        var added = vs.Count;
        var tris = corners.Select((c, i) => $"    f {c} {corners[(i + 1) % corners.Length]} {added} {rest}".TrimEnd()).ToList();
        lines.RemoveAt(at);
        lines.InsertRange(at, tris);
        lines.Insert(vs[^1] + 1, WithAt(lines[vs[corners[0]]], middle));
        Save(item, lines);
    }

    // Vertex b merged into a (b gone, the later ones renumbered, faces left with two corners dropped).
    protected static void Merge(string item, int a, int b)
    {
        var lines = Lines(item);
        int Ren(int k) => k == b ? a : k > b ? k - 1 : k;
        var output = new List<string>();
        var inEdges = false;
        var vertex = -1;
        foreach (var line in lines)
        {
            if (line.StartsWith("edges", StringComparison.Ordinal)) inEdges = true;
            else if (line.StartsWith('}')) inEdges = false;
            if (line.StartsWith("    v ", StringComparison.Ordinal) && ++vertex == b) continue;
            if (line.StartsWith("    f ", StringComparison.Ordinal))
            {
                var (corners, rest) = Face(line);
                var c = corners.Select(Ren).ToArray();
                if (c.Distinct().Count() < 3) continue;
                output.Add($"    f {string.Join(' ', c)} {rest}".TrimEnd());
                continue;
            }
            if (inEdges && line.TrimStart().StartsWith("sharp ", StringComparison.Ordinal))
            {
                var n = line.Trim().Split(' ').Skip(1).Select(int.Parse).Select(Ren).ToArray();
                if (n[0] != n[1]) output.Add($"    sharp {n[0]} {n[1]}");
                continue;
            }
            output.Add(line);
        }
        Save(item, output);
    }

    protected static void Gradient(string item, int face, string gradient)
    {
        var lines = Lines(item);
        var at = Where(lines, "    f ")[face];
        lines[at] = System.Text.RegularExpressions.Regex.Replace(lines[at], @"gradient=\S+", "gradient=" + gradient);
        Save(item, lines);
    }

    protected static void Paint(string item, int vertex, string weights)
    {
        var lines = Lines(item);
        var v = Where(lines, "    v ")[vertex];
        var brace = lines[v].IndexOf('{');
        lines[v] = (brace < 0 ? lines[v] : lines[v][..brace].TrimEnd()) + " { " + weights + " }";
        Save(item, lines);
    }

    protected static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
    }

    // Each command that writes the item, as a person or an agent would run it on a hand-edited item.
    protected static List<string[]> WriteCommands(string item, string folder) =>
    [
        ["garment", item, "--check", "0"],
        ["garment", "open", item, "LeftArm,RightArm", "--margin", "0.012", "--check", "0"],
        ["garment", "place", item, "nudge", "0", "0.001", "0", "--check", "0"],
        ["garment", "part", item, "0", "scale", "1.03", "1", "1.03", "--check", "0"],
        ["garment", "fit", item, "gap", "0.005", "--check", "0"],
        ["garment", "hold", item, "Spine2", "--fit", "0", "--check", "0"],
        ["garment", "set", item, "skin smooth=2", "--check", "0"],
        ["garment", "unpaint", item],
        ["garment", "colours", item, GarmentFiles.SourcePathFor(item)],
        ["garment", "mirror", item, Path.Combine(folder, "other.mesh"), "--check", "0"],
        ["garment", "try", item, "--try", "a: skin smooth=2", "--keep", "a", "--rows", "rest", "--work", Path.Combine(folder, "try")],
    ];

    // Every write command refuses with exit 3, saying what was found and the two ways on, and leaves the item and its recipe's settings as they were.
    protected static void EveryWriteRefuses(string item, string folder, string expect)
    {
        var text = File.ReadAllText(item);
        var source = File.ReadAllText(GarmentFiles.SourcePathFor(item));
        foreach (var command in WriteCommands(item, folder))
        {
            var said = new System.Text.StringBuilder();
            var code = Program.Main(command);
            Assert.True(code == 3, $"`{string.Join(' ', command.Skip(1).Take(2))}` on a hand-edited item: exit {code}, not the refusal");
            Assert.Equal(text, File.ReadAllText(item));
            Assert.Equal(source, File.ReadAllText(GarmentFiles.SourcePathFor(item)));
            Assert.False(File.Exists(Path.Combine(folder, "other.mesh")), "the mirror was made");
        }
        var e = Assert.Throws<GarmentHandException>(() => GarmentHand.Guard(item, false));
        Assert.Contains(Path.GetFileName(item), e.Message);
        Assert.Contains(expect, e.Message);
        Assert.Contains($"garment source {Path.GetFileName(item)}", e.Message);
        Assert.Contains("--hand discard", e.Message);
    }
}

public class GarmentHandTests(TunicFixture made) : GarmentHandCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void AdoptingIsExactAndNothingOfTheFitActsAgain()
    {
        TestPaths.Beside([true, false], held =>
        {
            var (item, body, folder) = Item(held ? "adopt_held" : "adopt_loose", held);
            Move(item, RimVertex(item), new Vector3(0, 0.003f, 0.002f));
            SplitFace(item, 30);
            Gradient(item, 50, "cloth_khaki");
            Paint(item, 12, "w Spine1 0.25; w Spine2 0.75");
            var edited = File.ReadAllText(item);
            Assert.Equal(3, Program.Main(["garment", item, "--check", "0"]));
            Assert.Equal(0, Program.Main(["garment", "source", item]));
            Assert.Equal(edited, File.ReadAllText(item));
            var recipeText = File.ReadAllText(GarmentFiles.RecipePathFor(item));
            Assert.Contains("TAKEN AS IT STANDS", recipeText);
            var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
            Assert.True(recipe.Adopted);
            Assert.Empty(GarmentHand.AdoptedConflicts(recipe));
            Assert.Equal("LeftArm RightArm", Assert.Single(recipe.Openings).Key);
            if (held) Assert.Contains(recipe.AdoptedWas, w => w.StartsWith("place", StringComparison.Ordinal) && w.Contains("turn"));
            if (held) Assert.Contains(recipe.AdoptedWas, w => w.StartsWith("part 0", StringComparison.Ordinal));
            // A rebuild writes it back byte for byte; so does a rebuild on a body weighted again.
            Assert.True(Program.Main(["garment", item, "--check", "0"]) is 0 or 2);
            Assert.Equal(edited, File.ReadAllText(item));
            var bodyText = File.ReadAllText(body);
            File.WriteAllText(body, System.Text.RegularExpressions.Regex.Replace(bodyText, @"\{ w (\S+) ([0-9.]+); w (\S+) ([0-9.]+)", m =>
            {
                var a = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                var b = float.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                return a < 0.02f ? m.Value : $"{{ w {m.Groups[1].Value} {F(MathF.Round(a - 0.01f, 3))}; w {m.Groups[3].Value} {F(MathF.Round(b + 0.01f, 3))}";
            }));
            Assert.True(Program.Main(["garment", item, "--check", "0"]) is 0 or 2);
            Assert.Equal(edited, File.ReadAllText(item));
            // Unpainted, a held item's vertices go back to its bone, a loose one's to the skin's weights: the places stay.
            Assert.True(Program.Main(["garment", "unpaint", item]) is 0 or 2);
            var unpainted = RigFile.Read(item);
            Assert.Equal(RigFile.Parse(edited, item).Vertices, unpainted.Vertices);
            if (held) Assert.All(unpainted.Weights(), w => Assert.True(w.Length == 1 && w[0].Bone.EndsWith("Spine2", StringComparison.Ordinal) && w[0].W == 1));
            else Assert.All(unpainted.Weights(), w => Assert.InRange(w.Sum(x => x.W), 0.9985f, 1.0015f));
            // The kit draws it where the person put it.
            var kit = Path.Combine(folder, "kit.mesh");
            Assert.Equal(0, Program.Main(["garment", "kit", kit, body, item]));
            var composed = Worn.Read(kit)!.Compose();
            var drawn = composed.Items[0].File.Vertices;
            Assert.Equal(RigFile.Parse(edited, item).Vertices, drawn);
            // What would reshape it refuses, before anything is written.
            var settings = File.ReadAllText(GarmentFiles.RecipePathFor(item));
            foreach (var command in new[]
            {
                new[] { "garment", "place", item, "nudge", "0", "0.001", "0" }, ["garment", "fit", item, "gap", "0.004"], ["garment", "part", item, "0", "scale", "1", "1", "1.1"],
                ["garment", "open", item, "LeftArm", "--margin", "0.02"], ["garment", "lay", item, "Spine2"], ["garment", "set", item, "place turn=\"0 5 0\""],
                ["garment", "hold", item, "Spine2"],
            })
            {
                Assert.Equal(1, Program.Main(command));
                Assert.Equal(settings, File.ReadAllText(GarmentFiles.RecipePathFor(item)));
            }
            // What only weights or judges acts: the bone, the touch, the limits.
            Assert.True(Program.Main(["garment", "hold", item, "Spine1", "--fit", "0", "--check", "0"]) is 0 or 2);
            Assert.Equal(RigFile.Parse(edited, item).Vertices, RigFile.Read(item).Vertices);
            Assert.True(Program.Main(["garment", "check", item, "--clips", "none", "--json", Path.Combine(folder, "check.json")]) is 0 or 2);
            var check = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "check.json")))!;
            Assert.Contains("taken as it stands", check.ToJsonString());
            Assert.Contains("\"open\"", check.ToJsonString());
        });
    }

    [Fact]
    public void ColoursAndMirrorOfAnAdoptedHandEditedItem()
    {
        var (item, body, folder) = Item("mirror", true);
        var sourceAsConverted = Path.Combine(folder, "mirror_static.mesh");
        SplitFace(item, 30);
        Move(item, RimVertex(item), new Vector3(0.002f, 0.003f, 0));
        Assert.Equal(0, Program.Main(["garment", "source", item]));
        // Colours by face index cannot go onto a surface whose faces are its own.
        Assert.Equal(1, Program.Main(["garment", "colours", item, sourceAsConverted]));
        // The mirror of the hand-edited surface, across the body's middle, exactly.
        var other = Path.Combine(folder, "mirror_r.mesh");
        Assert.True(Program.Main(["garment", "mirror", item, other, "--check", "0"]) is 0 or 2);
        var cx = Rigged.Load(body).Cx;
        var mine = RigFile.Read(item).Vertices;
        var theirs = RigFile.Read(other).Vertices;
        Assert.Equal(mine.Count, theirs.Count);
        for (var k = 0; k < mine.Count; k++)
            Assert.True((new Vector3(2 * cx - mine[k].X, mine[k].Y, mine[k].Z) - theirs[k]).Length() < 2e-4f, $"vertex {k}");
        Assert.Null(GarmentHand.Stale(other, GarmentRecipe.Read(GarmentFiles.RecipePathFor(other))));
        // The other side's own hand work: a weight painted there survives the next mirror; a change it cannot carry refuses it.
        Paint(other, 5, "w Spine1 1");
        Assert.True(Program.Main(["garment", "mirror", item, other, "--check", "0"]) is 0 or 2);
        Assert.Equal([("Spine1", 1f)], RigFile.Read(other).Weights()[5]);
        DeleteFace(other, 3);
        Assert.Equal(3, Program.Main(["garment", "mirror", item, other, "--check", "0"]));
        Assert.True(Program.Main(["garment", "mirror", item, other, "--hand", "discard", "--check", "0"]) is 0 or 2);
        // The first side changed: the mirrored one says it is stale, in its build and its check.
        Move(item, 3, new Vector3(0, 0.002f, 0));
        Assert.True(Program.Main(["garment", item, "--check", "0"]) is 0 or 2);
        Assert.NotNull(GarmentHand.Stale(other, GarmentRecipe.Read(GarmentFiles.RecipePathFor(other))));
        var json = Path.Combine(folder, "build.json");
        Assert.True(Program.Main(["garment", other, "--check", "0", "--json", json]) is 0 or 2);
        Assert.Contains("stale", (string)JsonNode.Parse(File.ReadAllText(json))!["stale"]!);
        var facts = GarmentCheck.RestFacts(WearSubject.Make(Worn.Read(other)!.Compose(), 0));
        Assert.Contains("stale", (string)facts["stale"]!);
    }

    // The marks live in the recipe, not in the .mesh: a save from the mesh editor cannot drop them.
    // Saved there with nothing changed the item reads as the tool wrote it; each change made with
    // the editor's own model and writer is told for what it is.
    [Fact]
    public void AnEditorSaveIsToldApartByWhatItChanged()
    {
        var (item, _, _) = Item("editor", true);
        var text = File.ReadAllText(item);
        File.WriteAllText(item, MeshFile.Parse(text, item).Write());
        Assert.False(GarmentHand.Guard(item, false).Any);
        HandEdits Saved(Action<MeshFile> edit)
        {
            var mesh = MeshFile.Parse(text, item);
            edit(mesh);
            File.WriteAllText(item, mesh.Write());
            var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
            return GarmentHand.Find(item, recipe, RigFile.Read(GarmentFiles.SourcePathFor(item)));
        }
        var rim = RimVertex(item);
        var moved = Saved(m => m.Vertices = [.. m.Vertices.Select((p, k) => k == rim ? new Vector3(MeshFile.RoundPosition(p.X + 0.002f), p.Y, p.Z) : p)]);
        Assert.Equal(1, moved.MadeMoved);
        Assert.True(moved.CannotCarry);
        var toned = Saved(m => m.Groups[0].Faces[5].Tone = 0.3f);
        Assert.Equal(1, toned.Gradients);
        Assert.False(toned.Topology);
        var removed = Saved(m => { var g = m.Groups[0].CloneShallow(); g.Faces = [.. g.Faces.Where((_, k) => k != 9)]; m.Groups = [g, .. m.Groups.Skip(1)]; });
        Assert.True(removed.Topology);
        Assert.Equal(1, removed.FacesGone);
        File.WriteAllText(item, text);
    }

    [Fact]
    public void ARecipeWithoutTheMarksOfFacesIsComparedWithABuildOfItAndKeepsThem()
    {
        var (item, _, _) = Item("legacy", true);
        // As a recipe written before the marks of faces were kept.
        var recipePath = GarmentFiles.RecipePathFor(item);
        var recipe = GarmentRecipe.Read(recipePath);
        (recipe.WrittenFaces, recipe.WrittenTopology, recipe.WrittenEdges, recipe.WrittenMadeAt, recipe.WrittenMadeWeights) = ("", "", "", "", "");
        File.WriteAllText(recipePath, recipe.Write());
        Assert.DoesNotContain("topology=", File.ReadAllText(recipePath));
        Move(item, RimVertex(item), new Vector3(0, 0.003f, 0));
        var e = Assert.Throws<GarmentHandException>(() => GarmentHand.Guard(item, false));
        Assert.Contains("1 of the opening's new vertices moved", e.Message);
        Assert.Contains("topology=", File.ReadAllText(recipePath));
        // A recipe-only change in between (--apply 0) does not hide it.
        Assert.Equal(3, Program.Main(["garment", "skin", item, "smooth", "2", "--apply", "0"]));
        Assert.Equal(3, Program.Main(["garment", item, "--check", "0"]));
    }
}

public class GarmentHandRefusedTests(TunicFixture made) : GarmentHandCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void EveryWriteCommandRefusesWhatItCannotCarryOnAnOpenedHeldItem()
    {
        var (item, _, folder) = Item("held", true);
        var made = Path.Combine(folder, "made");
        Copy(folder, made);
        var original = Path.Combine(made, "held.mesh");
        var file = RigFile.Read(item);
        var cases = new (string Name, Action<string> Edit, string Expect)[]
        {
            ("rim", i => Move(i, RimVertex(i), new Vector3(0, 0.003f, 0.002f)), "1 of the opening's new vertices moved"),
            ("delete", i => DeleteFace(i, 40), "its topology"),
            ("split", i => SplitFace(i, 40), "vertices"),
            ("merge", i => Merge(i, file.Faces[40][0], file.Faces[40][1]), "vertices"),
            ("gradient", i => Gradient(i, 40, "cloth_khaki"), "1 faces' colour"),
            ("rimweights", i => Paint(i, RimVertex(i), "w Spine1 1"), "weighted again"),
        };
        TestPaths.Beside(cases, one =>
        {
            var (name, edit, expect) = one;
            var dir = Path.Combine(folder, name);
            Copy(made, dir);
            var copy = Path.Combine(dir, "held.mesh");
            edit(copy);
            EveryWriteRefuses(copy, dir, expect);
            // Read-only commands work on it: the check, a shot.
            Assert.True(Program.Main(["garment", "check", copy, "--clips", "none", "--json", Path.Combine(dir, "check.json")]) is 0 or 2);
            Assert.Equal(0, Program.Main(["garment", "shot", copy, Path.Combine(dir, "shot.png"), "--view", "front", "--size", "160x200"]));
            // Dropped on purpose: the item the tool makes, as it was before the edit, byte for byte.
            Assert.True(Program.Main(["garment", copy, "--hand", "discard", "--check", "0"]) is 0, name);
            Assert.Equal(File.ReadAllText(original), File.ReadAllText(copy));
        });
    }
}

public class GarmentHandCarriedTests(TunicFixture made) : GarmentHandCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void WhatABuildCanCarryIsCarried() => TestPaths.Beside<Action>([Opened, Plain], half => half());

    private void Opened()
    {
        var (item, _, _) = Item("carry", true);
        var map = OpenMap.Parse(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).WrittenOpened);
        // A source vertex moved and another painted: taken into the recipe by their source numbers, the item rebuilt with them.
        var file = RigFile.Read(item);
        var moved = Enumerable.Range(0, map.Kept.Length).First(k => file.Vertices[k].Y > 1.3f && file.Vertices[k].Z > 0.1f);
        var painted = moved + 3;
        Move(item, moved, new Vector3(0, 0, 0.002f));
        Paint(item, painted, "w Spine1 0.5; w Spine2 0.5");
        var at = RigFile.Read(item).Vertices[moved];
        Assert.True(Program.Main(["garment", item, "--check", "0"]) is 0);
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.True(recipe.Moved.ContainsKey(map.Kept[moved]) && recipe.Painted.ContainsKey(map.Kept[painted]));
        var after = RigFile.Read(item);
        var newMap = OpenMap.Parse(recipe.WrittenOpened);
        var of = newMap.ItemOf(RigFile.Read(GarmentFiles.SourcePathFor(item)).Vertices.Count);
        Assert.True((after.Vertices[of[map.Kept[moved]]] - at).Length() < 1e-4f);
        Assert.Equal([("Spine1", 0.5f), ("Spine2", 0.5f)], after.Weights()[of[map.Kept[painted]]]);
    }

    // A gradient and the sharp edges of an item without an opening are carried (its own text is the base).
    private void Plain()
    {
        var (folder2, body2) = Folder("plain");
        var source = Path.Combine(folder2, "plain_static.mesh");
        File.WriteAllText(source, Tube(1.5f, true));
        var plain = Path.Combine(folder2, "plain.mesh");
        Assert.Equal(0, Program.Main(["garment", source, body2, plain, "--hold", "Spine2", "--check", "0"]));
        Gradient(plain, 7, "cloth_khaki");
        Assert.Equal(0, Program.Main(["garment", plain, "--check", "0"]));
        Assert.Contains("gradient=cloth_khaki", Lines(plain)[Where(Lines(plain), "    f ")[7]]);
        // ... but `garment colours` would set it again by face index: refused until taken or dropped.
        Gradient(plain, 8, "cloth_khaki");
        Assert.Equal(3, Program.Main(["garment", "colours", plain, source]));
        Assert.Equal(0, Program.Main(["garment", "colours", plain, source, "--hand", "discard"]));
        Assert.DoesNotContain("cloth_khaki", File.ReadAllText(plain));
    }
}
