//
//  The loop tools: the README's code map names every command of the switches; recipe lines merge
//  into the line they name; `garment set`; `garment try` (variants built on copies, the item
//  untouched, rows against the item as it stands, --keep, --save/--expect); `measure`; a kit's
//  shared stances giving each item the numbers it has alone; the mirror keeping the other side's
//  own settings; colours onto a mirrored item.
//

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using Xunit;

namespace MeshConvert.Tests;

public class MeshConvertCodeMapTests
{
    private static IEnumerable<string> Cases(string file, string from, string to)
    {
        var text = File.ReadAllText(Path.Combine(TestPaths.Tool, file));
        var a = text.IndexOf(from, StringComparison.Ordinal);
        Assert.True(a >= 0, $"{from} in {file}");
        var b = text.IndexOf(to, a, StringComparison.Ordinal);
        return Regex.Matches(text[a..b], "(?:case )?\"([a-z][a-z-]*)\"(?=\\s*(?:=>|or|:))").Select(m => m.Groups[1].Value).Distinct();
    }

    [Fact]
    public void EveryCommandOfTheSwitchesIsInTheReadmesCodeMap()
    {
        var readme = File.ReadAllText(Path.Combine(TestPaths.Tool, "README.md"));
        var start = readme.IndexOf("### MeshConvert: the code map", StringComparison.Ordinal);
        Assert.True(start >= 0, "the code map section");
        var end = readme.IndexOf("\n#", start + 10, StringComparison.Ordinal);
        var map = end < 0 ? readme[start..] : readme[start..end];
        var rows = map.Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.Split('|')[1]).ToList();
        bool Named(string command)
        {
            var words = command.Split(' ');
            return rows.Any(r => r.Contains($"`{command}`", StringComparison.Ordinal)
                || (words.Length == 2 && r.Contains($"`{words[0]} ", StringComparison.Ordinal) && r.Contains($"`{words[1]}`", StringComparison.Ordinal))
                || (words.Length == 2 && r.Contains($"`{words[0]} {words[1]}`", StringComparison.Ordinal)));
        }
        var missing = new List<string>();
        foreach (var c in Cases("Program.cs", "return args[0] switch", "_ =>")) if (!Named(c)) missing.Add(c);
        foreach (var c in Cases("Program.Garment.cs", "private static int GarmentDispatch", "_ =>")) if (!Named("garment " + c)) missing.Add("garment " + c);
        foreach (var c in Cases("Program.Rig.cs", "private static int RigDispatch", "_ =>")) if (!Named("rig " + c)) missing.Add("rig " + c);
        foreach (var c in Cases("Program.Clip.cs", "private static int ClipCommand", "var (positional")) if (!Named("clip " + c)) missing.Add("clip " + c);
        if (!Named("serve")) missing.Add("serve");
        Assert.True(missing.Count == 0, "missing from the code map in README.md: " + string.Join(", ", missing));
        Assert.Contains("garment try", string.Join(" ", Cases("Program.Garment.cs", "private static int GarmentDispatch", "_ =>").Select(c => "garment " + c)));
    }
}

public class LoopToolsTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private string CopyTunic(string folder)
    {
        var item = Path.Combine(folder, "tunic.mesh");
        foreach (var ext in new[] { ".mesh", ".recipe", ".source" })
            File.Copy(Path.ChangeExtension(tunic.Item, ext), Path.ChangeExtension(item, ext));
        // The copy's recipe and parent point at the body from its own folder.
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        recipe.Body = GarmentFiles.Relative(GarmentFiles.RecipePathFor(item), tunic.Body);
        File.WriteAllText(GarmentFiles.RecipePathFor(item), recipe.Write());
        var text = File.ReadAllText(item);
        var span = Rig.RigMath.TopLevelSpans(text).First(s => s.Name == "parent");
        File.WriteAllText(item, text[..span.Start] + $"parent {Worn.Quoted(GarmentFiles.Relative(item, tunic.Body))}\n" + text[span.End..].TrimStart('\r', '\n'));
        return item;
    }

    [Fact]
    public void RecipeLinesMergeIntoTheLineTheyName()
    {
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(tunic.Item));
        recipe.Lays.Add(new LayRule { Bone = "LeftFoot", At = 0.3f, Where = GarmentRecipe.ParseSelects("plane 0 0.1 0 0 -1 0") });
        var text = recipe.Write();
        var (merged, said) = RecipeLines.Apply(text, "fit gap=0.0071 min=0.002");
        var r = GarmentRecipe.Parse(merged, "x");
        Assert.Equal(0.0071f, r.Gap, 5);
        Assert.Equal(0.002f, r.Min, 5);
        Assert.Equal(recipe.Reach, r.Reach, 5);
        Assert.Equal(recipe.Hang.Count, r.Hang.Count);
        Assert.Contains("->", said);
        // A band's selection changed on its own bone, not a second band.
        r = GarmentRecipe.Parse(RecipeLines.Apply(merged, "lay bone=LeftFoot where=\"plane 0 0.2 0 0 -1 0.3\" at=0.4").Text, "x");
        Assert.Single(r.Lays);
        Assert.Equal(0.4f, r.Lays[0].At!.Value, 4);
        Assert.Equal("plane 0 0.2 0 0 -1 0.3", GarmentRecipe.SelectText(r.Lays[0].Where));
        r = GarmentRecipe.Parse(RecipeLines.Apply(r.Write(), "lay bone=LeftFoot at=#null").Text, "x");
        Assert.Null(r.Lays[0].At);
        // A part line made where there was none; a property kept when another is set.
        r = GarmentRecipe.Parse(RecipeLines.Apply(r.Write(), "part 0 scale=\"1 0.9 1.1\"").Text, "x");
        Assert.Equal(new System.Numerics.Vector3(1, 0.9f, 1.1f), r.PartShapes[0].Scale);
        r = GarmentRecipe.Parse(RecipeLines.Apply(r.Write(), "part 0 move=\"0 0.01 0\"").Text, "x");
        Assert.Equal(new System.Numerics.Vector3(1, 0.9f, 1.1f), r.PartShapes[0].Scale);
        // Hold made, then dropped; a line that does not read is refused.
        r = GarmentRecipe.Parse(RecipeLines.Apply(r.Write(), "hold bone=Head rim=1.2").Text, "x");
        Assert.Equal("Head", r.Hold!.Bone);
        r = GarmentRecipe.Parse(RecipeLines.Apply(r.Write(), "no hold").Text, "x");
        Assert.Null(r.Hold);
        Assert.ThrowsAny<Exception>(() => RecipeLines.Apply(r.Write(), "lay bone=LeftFoot where=\"nonsense 1\""));
        Assert.True(RecipeLines.IsRecipeLine("fit gap=0.006"));
        Assert.False(RecipeLines.IsRecipeLine("place turn -6 0 0"));
        Assert.Equal(["fit gap=1", "lay bone=A where=\"plane 0 0 0 0 1 0; side left\""], RecipeLines.Split("fit gap=1; lay bone=A where=\"plane 0 0 0 0 1 0; side left\""));
    }

    [Fact]
    public void TryBuildsCopiesComparesRowsAndKeepsOnlyWhenAsked()
    {
        var folder = Folder("try");
        var item = CopyTunic(folder);
        var before = File.ReadAllText(item);
        var recipeBefore = File.ReadAllText(GarmentFiles.RecipePathFor(item));
        var json = Path.Combine(folder, "try.json");
        var png = Path.Combine(folder, "try.png");
        var work = Path.Combine(folder, "work");
        Assert.Equal(0, Program.Main(["garment", "try", item, "--try", "wide: fit gap=0.012", "--try", "turned: place turn -3 0 0; fit gap=0.004", "--sweep", "fit gap={}", "--values", "0.008", "--rows", "rest",
            "--size", "600", "--work", work, "--out", png, "--json", json, "--save", Path.Combine(folder, "saved")]));
        Assert.Equal(before, File.ReadAllText(item));
        Assert.Equal(recipeBefore, File.ReadAllText(GarmentFiles.RecipePathFor(item)));
        var result = JsonNode.Parse(File.ReadAllText(json))!;
        var variants = result["variants"]!.AsArray();
        // --try variants, then a sweep's: a variant a value.
        Assert.Equal(["wide", "turned", "0.008"], variants.Select(v => (string)v!["name"]!));
        Assert.All(variants, v => Assert.Equal("built", (string)v!["status"]!));
        Assert.Equal(12.0, (double)result["fit"]!["variants"]!["wide"]!["numbers"]!["hug"]!["gapMm"]!, 1);
        Assert.True((double)result["fit"]!["variants"]!["wide"]!["numbers"]!["hug"]!["meanMm"]! > (double)result["fit"]!["now"]!["hug"]!["meanMm"]!);
        var row = result["table"]!.AsArray().Single()!;
        Assert.Equal("rest", (string)row["row"]!);
        Assert.Contains((string)row["variants"]!["wide"]!["change"]!, new[] { "better", "worse", "same" });
        using (var image = SixLabors.ImageSharp.Image.Load(png))
            Assert.True(image.Width <= 600 && image.Height <= 600, $"{image.Width}x{image.Height}");
        Assert.Equal(Path.GetFullPath(png).Replace('\\', '/'), (string)result["montage"]!);
        // The same lines again give the same files (a regression check), and --keep puts one into the item.
        Assert.Equal(0, Program.Main(["garment", "try", item, "--try", "wide: fit gap=0.012", "--rows", "rest", "--work", work, "--out", png, "--json", json, "--expect", Path.Combine(folder, "saved")]));
        Assert.Equal("same", (string)JsonNode.Parse(File.ReadAllText(json))!["expect"]!["wide"]!);
        Assert.Equal(0, Program.Main(["garment", "try", item, "--set", "fit gap=0.012", "--rows", "rest", "--keep", "1", "--work", work, "--out", png, "--json", json]));
        Assert.Equal(0.012f, GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Gap, 5);
        Assert.Equal(File.ReadAllText(Path.Combine(folder, "saved", "wide", "tunic.mesh")).Split("\n", 3)[2], File.ReadAllText(item).Split("\n", 3)[2]);
    }

    [Fact]
    public void SetAppliesLinesAndAdjustCommandsInOrder()
    {
        var folder = Folder("set");
        var item = CopyTunic(folder);
        Assert.Equal(0, Program.Main(["garment", "set", item, "fit gap=0.009", "place nudge 0 0.001 0", "--check", "0"]));
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(0.009f, recipe.Gap, 5);
        Assert.Equal(GarmentRecipe.Read(GarmentFiles.RecipePathFor(tunic.Item)).Offset.Y + 0.001f, recipe.Offset.Y, 4);
        Assert.Equal(1, Program.Main(["garment", "set", item, "fit gap=\"oops"]));
    }

    [Fact]
    public void MeasureGivesBoundsBandsStandoffWeightsDistanceJointsFaces()
    {
        var folder = Folder("measure");
        string Run(params string[] args)
        {
            var json = Path.Combine(folder, Guid.NewGuid().ToString("N")[..6] + ".json");
            Assert.Equal(0, Program.Main(["measure", .. args, "--json", json]));
            return File.ReadAllText(json);
        }
        var body = Rigged.Load(tunic.Body);
        var bounds = JsonNode.Parse(Run(tunic.Body, "bounds", "--by", "bone"))!;
        Assert.Equal(body.Mesh.Max.Y, (double)bounds["all"]!["max"]![1]!, 3);
        Assert.Contains(bounds["bones"]!.AsArray(), b => (string)b!["bone"]! == "Head");
        var head = JsonNode.Parse(Run(tunic.Body, "bounds", "--select", "bone Head"))!;
        Assert.True((double)head["all"]!["min"]![1]! > body.Mesh.Min.Y + 0.5 * body.Mesh.H);
        var bands = JsonNode.Parse(Run(tunic.Body, "bands", "--select", "bone LeftForeArm", "--axis", "LeftForeArm", "--step", "0.05"))!;
        Assert.True(bands["bands"]!.AsArray().Count >= 2);
        // The depth axis by name: the head sliced front to back, each slice's width (x) and height (y).
        var depth = JsonNode.Parse(Run(tunic.Body, "bands", "--select", "bone Head", "--axis", "depth", "--step", "0.02"))!;
        Assert.Equal("z", (string)depth["axis"]!);
        Assert.Equal(JsonNode.Parse(Run(tunic.Body, "bands", "--select", "bone Head", "--axis", "z", "--step", "0.02"))!["bands"]!.ToJsonString(), depth["bands"]!.ToJsonString());
        Assert.True(depth["bands"]!.AsArray().Count >= 3);
        Assert.NotNull(depth["bands"]![0]!["x"]);
        Assert.NotNull(depth["bands"]![0]!["y"]);
        var standoff = JsonNode.Parse(Run(tunic.Item, "standoff"))!;
        Assert.Equal(0, (int)standoff["all"]!["under"]!);
        Assert.InRange((double)standoff["all"]!["nearestMm"]!, 0.5, 30);
        Assert.NotNull(standoff["regions"]!["top"]);
        var weights = JsonNode.Parse(Run(tunic.Body, "weights", "--near", "0 1.0 0", "--count", "3"))!;
        Assert.Equal(3, (int)weights["n"]!);
        var distance = JsonNode.Parse(Run(tunic.Item, "distance", tunic.Body))!;
        Assert.InRange((double)distance["nearestMm"]!, 0.5, 30);
        var joints = JsonNode.Parse(Run(tunic.Body, "joints", "Head"))!;
        Assert.Single(joints["joints"]!.AsArray());
        var faces = JsonNode.Parse(Run(tunic.Item, "faces"))!;
        Assert.Equal(tunic.Faces.Count, (int)faces["faces"]!);
        Assert.Equal(0, (int)faces["notPlanar"]!["count"]!);
    }

    [Fact]
    public void AKitsSharedStancesGiveEachItemItsOwnNumbers()
    {
        var folder = Folder("shared");
        var second = CopyTunic(folder);
        Assert.Equal(0, Program.Main(["garment", "set", second, "fit gap=0.014", "--check", "0"]));
        var kit = Path.Combine(folder, "pair.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kit, tunic.Body, tunic.Item, second]));
        var worn = Worn.Read(kit)!.Compose();
        var poses = PoseSet.Load(null).Take(3).ToList();
        var subjects = new List<WearSubject> { WearSubject.Make(worn, 0), WearSubject.Make(worn, 1) };
        var shared = GarmentCheck.Rows(worn, subjects, poses, [], 1);
        for (var k = 0; k < 2; k++)
        {
            // Each row as made alone, stance by stance, for this item only.
            var alone = new List<WearNumbers> { subjects[k].AtRest() };
            alone.AddRange(poses.Where(p => p.Name != "rest").Select(p => subjects[k].Pose(p)));
            for (var r = 0; r < alone.Count; r++)
            {
                var a = alone[r].Json();
                var b = shared[k][r].Json();
                a.Remove("name");
                b.Remove("name");
                a.Remove("judged");
                b.Remove("judged");
                Assert.Equal(a.ToJsonString(), b.ToJsonString());
            }
        }
    }

    [Fact]
    public void MirrorKeepsTheOtherSidesOwnSettingsAndColoursGoOntoIt()
    {
        var body = Rigged.Load(tunic.Body);
        var folder = Folder("mirror");
        var bone = body.Need("LeftForeArm");
        var v = new List<System.Numerics.Vector3>();
        var f = new List<int[]>();
        const int around = 16, rings = 6;
        for (var r = 0; r < rings; r++)
            for (var j = 0; j < around; j++)
            {
                var a = 2 * MathF.PI * j / around;
                v.Add(new System.Numerics.Vector3(0.06f * MathF.Cos(a), 0.03f * r, 0.06f * MathF.Sin(a)));
            }
        for (var r = 0; r + 1 < rings; r++)
            for (var j = 0; j < around; j++)
            {
                int a = r * around + j, b = r * around + (j + 1) % around;
                f.Add([a, a + around, b + around, b]);
            }
        var source = Path.Combine(folder, "wrap_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var left = Path.Combine(folder, "wrap_l.mesh");
        var right = Path.Combine(folder, "wrap_r.mesh");
        var middle = (body.Head[bone] + body.Tail[bone]) * 0.5f;
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, left, "--lay", "LeftForeArm", "--offset", $"{middle.X},{middle.Y},{middle.Z}", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "mirror", left, right, "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "set", right, "lay bone=RightForeArm at=0.42", "--check", "0"]));
        // The left changes; the mirror again keeps the right's own `at` and takes the left's gap.
        Assert.Equal(0, Program.Main(["garment", "set", left, "fit gap=0.011", "--check", "0"]));
        Assert.Equal(0, Program.Main(["garment", "mirror", left, right, "--check", "0"]));
        var r2 = GarmentRecipe.Read(GarmentFiles.RecipePathFor(right));
        Assert.Equal(0.42f, r2.Lays.Single().At!.Value, 3);
        Assert.Equal(0.011f, r2.Gap, 5);
        // Colours by face onto the mirrored item.
        var coloured = Path.Combine(folder, "wrap_coloured.mesh");
        File.WriteAllText(coloured, RigBench.StaticText(v, f, f.Select(_ => "cloth_linen").ToList()));
        Assert.Equal(0, Program.Main(["garment", "colours", right, coloured]));
        Assert.All(RigFile.Read(right).FaceGradients, g => Assert.Equal("cloth_linen", g));
    }
}
