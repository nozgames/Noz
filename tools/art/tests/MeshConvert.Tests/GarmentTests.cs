//
//  Worn items (Garment/) on a known case: a loose tunic with a pouch, built here, on the generated
//  biped. The fit leaves nothing under the skin and keeps the garment's vertices and faces; the
//  pouch keeps its shape and moves as one piece; the weights are valid and the skirt follows both
//  legs; a run repeats to the byte; a weight painted or a vertex moved by hand survives every run
//  until it is dropped on purpose; colours go over by face index and change nothing else; the kit
//  leaves out the body's faces under the cloth and none at its openings.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using NoZ;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public sealed class TunicFixture
{
    public const int Around = 24, Rings = 13;
    public readonly string Body, Source, Item, Kit;
    public readonly Built First;
    public readonly string ItemText, RecipeText;
    public readonly List<Vector3> Vertices = [];
    public readonly List<int[]> Faces = [];
    public readonly List<string> Gradients = [];
    public readonly int PouchStart;

    // A tube from above the knees to under the arms, a fifth too wide and flaring to its hem, open
    // at both ends, with a closed box on the wearer's left hip. Modelled 0.3 m too low: the
    // offset puts it on.
    public TunicFixture()
    {
        var biped = BipedGen.Make();
        var folder = Path.GetDirectoryName(TestPaths.Scratch("x"))!;
        var bodyStatic = Path.Combine(folder, "body_static.mesh");
        Body = Path.Combine(folder, "body.mesh");
        File.WriteAllText(bodyStatic, biped.MeshText());
        AutoRigger.Run(new RigOptions { In = bodyStatic, Out = Body });

        const float low = 0.66f, high = 1.30f, drop = 0.3f;
        for (var ring = 0; ring < Rings; ring++)
        {
            var t = ring / (float)(Rings - 1);
            var y = low + (high - low) * t;
            float rx = 0.27f - 0.08f * MathF.Min(1, t * 2.2f), rz = 0.22f - 0.07f * MathF.Min(1, t * 2.2f);
            for (var j = 0; j < Around; j++)
            {
                var a = 2 * MathF.PI * j / Around;
                Vertices.Add(new Vector3(rx * MathF.Cos(a), y - drop, rz * MathF.Sin(a)));
            }
        }
        for (var ring = 0; ring + 1 < Rings; ring++)
            for (var j = 0; j < Around; j++)
            {
                int a = ring * Around + j, b = ring * Around + (j + 1) % Around;
                Faces.Add([a, a + Around, b + Around, b]);
                Gradients.Add(ring == 5 ? "leather_dark" : "cloth_khaki");
            }
        PouchStart = Vertices.Count;
        Vector3 lo = new(0.2f, 0.92f - drop, -0.035f), hi = new(0.245f, 1.0f - drop, 0.035f);
        for (var k = 0; k < 8; k++) Vertices.Add(new Vector3((k & 1) == 0 ? lo.X : hi.X, (k & 2) == 0 ? lo.Y : hi.Y, (k & 4) == 0 ? lo.Z : hi.Z));
        foreach (var f in new[] { new[] { 0, 2, 3, 1 }, [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5] })
        {
            Faces.Add(f.Select(i => PouchStart + i).ToArray());
            Gradients.Add("leather_brown");
        }
        Source = Path.Combine(folder, "tunic_static.mesh");
        File.WriteAllText(Source, RigBench.StaticText(Vertices, Faces, Gradients));
        Item = Path.Combine(folder, "items", "tunic.mesh");
        First = GarmentBuild.Run(new BuildOptions { Item = Item, Source = Source, Body = Body, Offset = new Vector3(0, drop, 0) });
        ItemText = File.ReadAllText(Item);
        RecipeText = File.ReadAllText(First.RecipePath);
        Kit = Path.Combine(folder, "body_dressed.mesh");
    }

    // The fixture's item with its sidecars in a folder of its own beside the first (so the body is
    // the same path away), for a test that changes it.
    public string Copy()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Body)!, "copy_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var item = Path.Combine(folder, "tunic.mesh");
        File.WriteAllText(item, ItemText);
        File.WriteAllText(GarmentFiles.RecipePathFor(item), RecipeText);
        File.Copy(GarmentFiles.SourcePathFor(Item), GarmentFiles.SourcePathFor(item));
        File.Copy(Item + ".meta", item + ".meta");
        return item;
    }
}

public abstract class GarmentCases(TunicFixture made)
{
    protected readonly TunicFixture tunic = made;

    protected static string VertexLine(string text, int vertex) => text.Split('\n').Where(l => l.TrimStart().StartsWith("v ", StringComparison.Ordinal)).ElementAt(vertex);

    protected static string WithVertexLine(string text, int vertex, string line)
    {
        var lines = text.Split('\n');
        var seen = -1;
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].TrimStart().StartsWith("v ", StringComparison.Ordinal) && ++seen == vertex)
                lines[i] = line;
        return string.Join('\n', lines);
    }

    protected static WearSubject Subject(string path)
    {
        var worn = Worn.Read(path)!.Compose();
        return WearSubject.Make(worn, 0);
    }

    protected static string WriteText(string path, string text)
    {
        File.WriteAllText(path, text);
        return path;
    }
}

public class GarmentTests(TunicFixture made) : GarmentCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void TheItemIsTheGarmentVertexForVertexAndFaceForFaceOnTheBodysSkeleton()
    {
        var source = RigFile.Read(tunic.Source);
        var item = RigFile.Read(tunic.Item);
        Assert.Equal(source.Vertices.Count, item.Vertices.Count);
        Assert.Equal(source.Faces.Count, item.Faces.Count);
        for (var f = 0; f < source.Faces.Count; f++) Assert.Equal(source.Faces[f], item.Faces[f]);
        string[] FaceLines(string text) => text.Split('\n').Where(l => l.TrimStart().StartsWith("f ", StringComparison.Ordinal)).Select(l => l.Trim()).ToArray();
        Assert.Equal(FaceLines(File.ReadAllText(tunic.Source)), FaceLines(tunic.ItemText));
        var worn = Worn.Read(tunic.Item)!;
        Assert.False(worn.IsKit);
        Assert.Equal(Path.GetFullPath(tunic.Body), Path.GetFullPath(worn.BodyPath));
        Assert.True(File.Exists(GarmentFiles.SourcePathFor(tunic.Item)));
        Assert.True(GarmentRecipe.IsGarment(tunic.First.RecipePath));
        var meta = File.ReadAllText(tunic.Item + ".meta");
        Assert.Contains("export = false", meta);
        Assert.Contains("show_parent = worn", meta);
        Assert.DoesNotContain("[rig]", meta);
    }

    [Fact]
    public void NothingIsUnderTheSkinAtRestAndTheClothKeepsItsDistance()
    {
        var subject = Subject(tunic.Item);
        var rest = subject.AtRest();
        Assert.Equal(0, rest.Under);
        Assert.Equal(0, rest.Crossings);
        Assert.Equal(0, rest.Holes);
        var facts = GarmentCheck.RestFacts(subject);
        var recipe = tunic.First.Recipe;
        Assert.True(facts["nearest"]!.GetValue<double>() >= recipe.Min - 2e-4, $"nearest {facts["nearest"]}");
        var hug = facts["hug"]!;
        // Modelled 4 to 6 cm off the skin; fitted, it lies at the gap asked for.
        Assert.InRange(hug["mean"]!.GetValue<double>(), 0.5 * recipe.Gap, 2.5 * recipe.Gap);
        Assert.True(hug["p95"]!.GetValue<double>() < 4 * recipe.Gap, $"95% of the gaps under {hug["p95"]}");
        // The hang keeps a flare (the tube was modelled wider at its hem than at its hips).
        Assert.True(facts["hang"]!["flareWidth"]!.GetValue<double>() > 1.0, $"hem against its top {facts["hang"]!["flareWidth"]}");
    }

    [Fact]
    public void ThePouchKeepsItsShapeAndMovesAsOnePiece()
    {
        var subject = Subject(tunic.Item);
        var pouch = subject.Garment.Part[subject.Rig.Mesh.Weld[tunic.PouchStart]];
        Assert.True(subject.Rigid[pouch]);
        Assert.True(subject.Garment.PartClosed[pouch]);
        Assert.True(GarmentCheck.RestFacts(subject)["rigidShapeChange"]!.GetValue<double>() < 3e-4);
        var weights = RigFile.Read(tunic.Item).Weights();
        for (var k = 1; k < 8; k++) Assert.Equal(weights[tunic.PouchStart], weights[tunic.PouchStart + k]);
        // It sits on the cloth, not in the skin and not in the air.
        var skin = new TriSurface(subject.Worn.Body.Mesh.P, subject.Worn.Body.Mesh.Tris);
        var distances = Enumerable.Range(0, 8).Select(k => skin.Signed(subject.Rig.Mesh.P[subject.Rig.Mesh.Weld[tunic.PouchStart + k]], out _)).ToArray();
        Assert.True(distances.Min() > 0, $"pouch nearest the skin {distances.Min()}");
        Assert.True(distances.Min() < 0.03f, $"pouch nearest the skin {distances.Min()}");
    }

    [Fact]
    public void ARigidPartTakesItsWeightsFromTheClothItIsAttachedToOrAsGiven()
    {
        var item = tunic.Copy();
        var subject = Subject(item);
        var pouch = subject.Garment.Part[subject.Rig.Mesh.Weld[tunic.PouchStart]];
        float Share(string file, string bone) => RigFile.Read(file).Weights()[tunic.PouchStart].Where(w => w.Bone.EndsWith(bone, StringComparison.Ordinal)).Sum(w => w.W);

        // As built: the mean of the cloth under all of it. From its top: it hangs from the cloth
        // beside its upper third, which is higher on the body, so less of it goes with the leg.
        var legBefore = Share(item, "UpLeg");
        Assert.True(legBefore > 0, "the fixture's pouch sits on the hip, over cloth the leg moves");
        Assert.Equal(0, Program.Main(["garment", "part", item, pouch.ToString(), "from", "top"]));
        Assert.Contains($"part {pouch} rigid=#true from=top", File.ReadAllText(GarmentFiles.RecipePathFor(item)));
        Assert.True(Share(item, "UpLeg") < legBefore, $"leg share {Share(item, "UpLeg")} from the top, {legBefore} from all");
        var top = RigFile.Read(item).Weights();
        for (var k = 1; k < 8; k++) Assert.Equal(top[tunic.PouchStart], top[tunic.PouchStart + k]);

        // Given outright: exactly those, on every vertex of the part.
        Assert.Equal(0, Program.Main(["garment", "part", item, pouch.ToString(), "weights", "Hips", "0.6", "Spine", "0.4"]));
        var given = RigFile.Read(item).Weights();
        for (var k = 0; k < 8; k++)
        {
            Assert.Equal(2, given[tunic.PouchStart + k].Length);
            Assert.Equal(0.6f, given[tunic.PouchStart + k].Single(w => w.Bone.EndsWith(":Hips", StringComparison.Ordinal) || w.Bone == "Hips").W, 3);
            Assert.Equal(0.4f, given[tunic.PouchStart + k].Single(w => w.Bone.EndsWith(":Spine", StringComparison.Ordinal) || w.Bone == "Spine").W, 3);
        }
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(2, recipe.RigidWeights[pouch].Length);
        Assert.Contains(pouch, recipe.RigidFromTop);
        Assert.NotEqual(0, Program.Main(["garment", "part", item, pouch.ToString(), "weights", "NoSuchBone", "1"]));

        // Both taken back: the first item again, to the byte.
        Assert.Equal(0, Program.Main(["garment", "part", item, pouch.ToString(), "weights", "off", "--apply", "0"]));
        Assert.Equal(0, Program.Main(["garment", "part", item, pouch.ToString(), "from", "all"]));
        Assert.Equal(tunic.ItemText.Replace("\r", ""), File.ReadAllText(item).Replace("\r", ""));
    }

    [Fact]
    public void WeightsAreValidAndTheSkirtFollowsBothLegs()
    {
        var subject = Subject(tunic.Item);
        var facts = GarmentCheck.RestFacts(subject)["weights"]!;
        Assert.True(facts["ok"]!.GetValue<bool>(), facts.ToJsonString());
        var weights = RigFile.Read(tunic.Item).Weights();
        Assert.All(weights, w =>
        {
            Assert.InRange(w.Length, 1, RigMath.MaxInfluences);
            Assert.Equal(1000, w.Sum(x => (int)MathF.Round(x.W * 1000)));
        });
        float Leg(int vertex, string side) => weights[vertex].Where(w => w.Bone.EndsWith(side + "UpLeg", StringComparison.Ordinal)).Sum(w => w.W);
        var share = tunic.First.Recipe.Skirt!.Share;
        // The hem ring: its front middle (a quarter of the way round: +Z) hangs between the legs,
        // its side (x largest) from the left leg alone.
        int front = TunicFixture.Around / 4, side = 0;
        Assert.True(Leg(front, "Left") + Leg(front, "Right") >= share - 0.03f, $"front hem legs {Leg(front, "Left")} + {Leg(front, "Right")}");
        Assert.InRange(Leg(front, "Left") - Leg(front, "Right"), -0.1f, 0.1f);
        Assert.True(Leg(side, "Left") >= share - 0.03f, $"side hem left leg {Leg(side, "Left")}");
        Assert.True(Leg(side, "Right") < 0.02f);
        // No hem vertex follows a shin.
        Assert.DoesNotContain(weights.Take(TunicFixture.Around).SelectMany(w => w), w => w.Bone.EndsWith("Leg", StringComparison.Ordinal) && !w.Bone.EndsWith("UpLeg", StringComparison.Ordinal));
        // Under the arms the cloth follows the trunk as the skin under it does.
        var top = weights[(TunicFixture.Rings - 1) * TunicFixture.Around + front];
        Assert.Contains(top, w => w.Bone.Contains("Spine", StringComparison.Ordinal));
        Assert.Equal(0, Leg((TunicFixture.Rings - 1) * TunicFixture.Around + front, "Left"));
    }

    [Fact]
    public void ARunRepeatsToTheByte()
    {
        var item = tunic.Copy();
        for (var run = 0; run < 3; run++)
        {
            var again = GarmentBuild.Run(new BuildOptions { Item = item });
            Assert.False(again.NewRecipe);
            Assert.Equal(0, again.PaintedTaken + again.MovedTaken);
            Assert.Equal(tunic.ItemText.Replace("\r", ""), File.ReadAllText(item).Replace("\r", ""));
            Assert.Equal(tunic.RecipeText.Replace("\r", ""), File.ReadAllText(again.RecipePath).Replace("\r", ""));
        }
    }

    [Fact]
    public void AWeightPaintedByHandSurvivesEveryRunUntilItIsDropped()
    {
        var item = tunic.Copy();
        var vertex = 7 * TunicFixture.Around + 3;
        var was = VertexLine(tunic.ItemText, vertex);
        var position = was[..was.IndexOf('{')];
        var bones = RigFile.Read(item).Weights()[vertex];
        var prefix = bones[0].Bone[..(bones[0].Bone.LastIndexOf(':') + 1)];
        // What the editor's weight brush leaves in the file: the vertex's own weights rewritten.
        var painted = $"{position}{{ w {prefix}Hips 0.75; w {prefix}Spine 0.25 }}";
        File.WriteAllText(item, WithVertexLine(File.ReadAllText(item), vertex, painted));

        var first = GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(1, first.PaintedTaken);
        Assert.True(first.Recipe.Painted.ContainsKey(vertex));
        Assert.Equal(painted.Trim(), VertexLine(File.ReadAllText(item), vertex).Trim());
        // Only that vertex differs from the tool's own result.
        Assert.Equal(WithVertexLine(tunic.ItemText, vertex, painted).Replace("\r", ""), WithVertexLine(File.ReadAllText(item), vertex, painted).Replace("\r", ""));

        // A change to the recipe and another run: still there, and not taken a second time.
        Assert.Equal(0, Program.Main(["garment", "fit", item, "gap", "0.02"]));
        var second = GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(0, second.PaintedTaken);
        Assert.Single(second.Recipe.Painted);
        Assert.EndsWith(painted[painted.IndexOf('{')..], VertexLine(File.ReadAllText(item), vertex).Trim());

        // Dropped on purpose: the tool's weights again.
        Assert.Equal(0, Program.Main(["garment", "fit", item, "gap", tunic.First.Recipe.Gap.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
        var dropped = GarmentBuild.Run(new BuildOptions { Item = item, ReplacePainted = true });
        Assert.Equal(1, dropped.PaintedDropped);
        Assert.Empty(dropped.Recipe.Painted);
        Assert.Equal(was.Trim(), VertexLine(File.ReadAllText(item), vertex).Trim());
    }

    [Fact]
    public void ABodyWeightedAgainReSkinsTheItemInOneRunAndKeepsWhatWasPainted()
    {
        // The body and the item on their own: this test changes the body.
        var folder = Path.Combine(Path.GetDirectoryName(TestPaths.Scratch("x"))!, "set");
        Directory.CreateDirectory(Path.Combine(folder, "items"));
        var body = Path.Combine(folder, "body.mesh");
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(tunic.Body)!, "body.*")) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        var item = Path.Combine(folder, "items", "tunic.mesh");
        File.WriteAllText(item, tunic.ItemText);
        File.WriteAllText(GarmentFiles.RecipePathFor(item), tunic.RecipeText);
        File.Copy(GarmentFiles.SourcePathFor(tunic.Item), GarmentFiles.SourcePathFor(item));

        var vertex = 9 * TunicFixture.Around + 5;
        var was = VertexLine(tunic.ItemText, vertex);
        Assert.Contains("Spine1", tunic.ItemText);
        var prefix = RigFile.Read(item).Weights()[vertex][0].Bone;
        prefix = prefix[..(prefix.LastIndexOf(':') + 1)];
        var painted = $"{was[..was.IndexOf('{')]}{{ w {prefix}Spine1 0.5; w {prefix}Hips 0.5 }}";
        File.WriteAllText(item, WithVertexLine(tunic.ItemText, vertex, painted));

        // The body's weights change, its vertices don't: everything Spine1 moved now goes with Spine.
        var lines = File.ReadAllText(body).Split('\n');
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].TrimStart().StartsWith("v ", StringComparison.Ordinal) && lines[i].Contains("Spine1", StringComparison.Ordinal))
                lines[i] = lines[i][..lines[i].IndexOf('{')] + $"{{ w {prefix}Spine 1 }}";
        File.WriteAllText(body, string.Join('\n', lines));

        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        var after = File.ReadAllText(item);
        Assert.Equal(painted.Trim(), VertexLine(after, vertex).Trim());
        Assert.Single(after.Split('\n'), l => l.Contains("Spine1", StringComparison.Ordinal));
        Assert.Single(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Painted);
        // The same vertices in the same places: only weights moved.
        Assert.Equal(RigFile.Parse(tunic.ItemText, item).Vertices, RigFile.Read(item).Vertices);
    }

    [Fact]
    public void AVertexMovedByHandStaysWhereItWasPut()
    {
        var item = tunic.Copy();
        var vertex = 9 * TunicFixture.Around;
        var was = VertexLine(tunic.ItemText, vertex);
        var at = RigFile.Read(item).Vertices[vertex];
        var moved = $"    v {at.X + 0.02f:0.####} {at.Y:0.####} {at.Z:0.####} {was[was.IndexOf('{')..]}".Replace(',', '.');
        File.WriteAllText(item, WithVertexLine(File.ReadAllText(item), vertex, moved));
        var run = GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(1, run.MovedTaken);
        Assert.Equal(0, run.PaintedTaken);
        Assert.True(run.Recipe.Moved.ContainsKey(vertex));
        Assert.Equal(at.X + 0.02f, RigFile.Read(item).Vertices[vertex].X, 3);
        var again = GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(0, again.MovedTaken);
        Assert.Equal(at.X + 0.02f, RigFile.Read(item).Vertices[vertex].X, 3);
        var back = GarmentBuild.Run(new BuildOptions { Item = item, ReplaceMoved = true });
        Assert.Equal(1, back.MovedDropped);
        Assert.Equal(at.X, RigFile.Read(item).Vertices[vertex].X, 3);
    }

    [Fact]
    public void AnItemWeightedElsewhereIsNotOverwrittenWithoutBeingTold()
    {
        var item = tunic.Copy();
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        recipe.WrittenWeights = "";
        recipe.WrittenPositions = "";
        File.WriteAllText(GarmentFiles.RecipePathFor(item), recipe.Write());
        var before = File.ReadAllText(item);
        Assert.Throws<GarmentPaintedException>(() => GarmentBuild.Run(new BuildOptions { Item = item }));
        Assert.Equal(GarmentBuild.PaintedExit, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(before, File.ReadAllText(item));
        var kept = GarmentBuild.Run(new BuildOptions { Item = item, KeepUnmarked = true });
        Assert.Equal(RigFile.Read(item).Vertices.Count, kept.Recipe.Painted.Count);
        Assert.Equal(RigFile.Parse(before, item).Weights(), RigFile.Read(item).Weights());
    }

    [Fact]
    public void ColoursGoOverByFaceIndexAndChangeNothingElse()
    {
        var item = tunic.Copy();
        var recipeBefore = File.ReadAllText(GarmentFiles.RecipePathFor(item));
        var coloured = Path.Combine(Path.GetDirectoryName(item)!, "wool.mesh");
        File.WriteAllText(coloured, RigBench.StaticText(tunic.Vertices, tunic.Faces, tunic.Gradients.Select(g => g == "cloth_khaki" ? "cloth_wool" : g == "leather_brown" ? "metal_brass" : g).ToList()));
        Assert.Equal(0, Program.Main(["garment", "colours", item, coloured]));
        var after = File.ReadAllText(item);
        Assert.DoesNotContain("cloth_khaki", after);
        Assert.Contains("gradient=cloth_wool", after);
        Assert.Contains("gradient=metal_brass", after);
        Assert.Equal(tunic.ItemText.Replace("cloth_khaki", "cloth_wool").Replace("gradient=leather_brown", "gradient=metal_brass").Replace("\r", ""), after.Replace(GarmentFiles.Relative(item, tunic.Body), GarmentFiles.Relative(tunic.Item, tunic.Body)).Replace("\r", ""));
        // The recipe's settings as they were; only its marks of the faces say the tool wrote these gradients.
        static string Settings(string recipe) => string.Join('\n', recipe.Replace("\r", "").Split('\n').Where(l => !l.StartsWith("written ", StringComparison.Ordinal)));
        Assert.Equal(Settings(recipeBefore), Settings(File.ReadAllText(GarmentFiles.RecipePathFor(item))));
        Assert.Equal(0, GarmentHand.Guard(item, false).Gradients);
        Assert.Contains("cloth_wool", File.ReadAllText(GarmentFiles.SourcePathFor(item)));
        // The next run keeps them and takes nothing for painted.
        var run = GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(0, run.PaintedTaken + run.MovedTaken);
        Assert.Equal(after.Replace("\r", ""), File.ReadAllText(item).Replace("\r", ""));

        // Another model: refused, nothing written.
        var other = Path.Combine(Path.GetDirectoryName(item)!, "other.mesh");
        File.WriteAllText(other, RigBench.StaticText(tunic.Vertices, tunic.Faces.Take(40).ToList()));
        Assert.Equal(1, Program.Main(["garment", "colours", item, other]));
        Assert.Equal(after, File.ReadAllText(item));
    }

    [Fact]
    public void TheKitLeavesOutTheSkinUnderTheClothAndNoneAtItsOpenings()
    {
        Assert.Equal(0, Program.Main(["garment", "kit", tunic.Kit, tunic.Body, tunic.Item]));
        var read = Worn.Read(tunic.Kit)!;
        Assert.True(read.IsKit);
        Assert.Single(read.Items);
        var kit = read.Compose();
        var body = kit.Body;
        Assert.True(kit.HiddenCount > 20, $"hidden {kit.HiddenCount}");
        Assert.Equal(body.File.Faces.Count - kit.HiddenCount + kit.Items[0].File.Faces.Count, kit.Kit.File.Faces.Count);
        Assert.Equal(body.File.Vertices.Count + kit.Items[0].File.Vertices.Count, kit.Kit.File.Vertices.Count);
        Assert.All(kit.Kit.File.Weights(), w => Assert.NotEmpty(w));
        float low = kit.Items[0].File.Vertices.Min(v => v.Y), high = kit.Items[0].File.Vertices.Max(v => v.Y);
        for (var f = 0; f < kit.Hidden.Length; f++)
        {
            if (!kit.Hidden[f]) continue;
            var ys = body.File.Faces[f].Select(v => body.File.Vertices[v].Y).ToArray();
            Assert.True(ys.Min() > low && ys.Max() < high, $"face {f} at {ys.Min()}..{ys.Max()} is left out, the cloth spans {low}..{high}");
        }
        // No ring kept: more left out, the kit's own faces among them; no cover: none.
        var bare = Worn.HiddenFaces(body, kit.Items, 0);
        Assert.True(bare.Count(h => h) > kit.HiddenCount);
        for (var f = 0; f < bare.Length; f++) Assert.True(bare[f] || !kit.Hidden[f]);
        Assert.Equal(0, Program.Main(["garment", "kit", tunic.Kit, tunic.Body, tunic.Item, "--cover", "0"]));
        Assert.Equal(0, Worn.Read(tunic.Kit)!.Compose().HiddenCount);
        // Written again, a kit keeps its own clips block (layers over the body's clips) as written.
        const string clips = "clips {\n    clip idle \"kit/idle.anim\" over=idle\n}\n";
        File.WriteAllText(tunic.Kit, File.ReadAllText(tunic.Kit) + clips);
        // The kit loads as one rigged model on the body's skeleton, and the pose test runs on it.
        Assert.Equal(0, Program.Main(["garment", "kit", tunic.Kit, tunic.Body, tunic.Item]));
        Assert.EndsWith("}\n" + clips, File.ReadAllText(tunic.Kit).Replace("\r\n", "\n"));
        var rig = Rigged.Load(tunic.Kit);
        Assert.Equal(body.Bones.Count, rig.Bones.Count);
        var subject = WearSubject.Make(Worn.Read(tunic.Kit)!.Compose(), 0);
        foreach (var pose in PoseSet.Load(null).Where(p => p.Name is "t_pose" or "stride"))
        {
            var numbers = subject.Pose(pose);
            // A skirt to the knees between two legs a stride apart stretches: 1.75 measured there.
            Assert.True(numbers.StretchP99 < (pose.Name == "stride" ? 2f : 1.3f), $"{pose.Name}: stretch {numbers.StretchP99}");
            Assert.True(numbers.RigidChange < 0.35f, $"{pose.Name}: rigid {numbers.RigidChange}");
            // Arms out opens nothing; a stride brings a few of the hips' faces out past the skirt's top (16 of 1438 measured).
            Assert.True(pose.Name == "stride" ? numbers.Holes * 50 <= kit.HiddenCount : numbers.Holes == 0, $"{pose.Name}: holes {numbers.Holes} of {kit.HiddenCount} left out");
        }
    }

    // A pose taken from the running game is a pose of the set (each bone's move from rest), a file
    // of one's own can start from the built-in poses, and a body's own <body>.poses.kdl beside it
    // is what its items are checked in with no flag to remember.
    [Fact]
    public void APoseTakenFromTheGameIsCheckedLikeAnyOther()
    {
        var item = tunic.Copy();
        var body = Rigged.Load(tunic.Body);
        var builtIn = PoseSet.Load(null);
        var file = Path.Combine(Path.GetDirectoryName(item)!, "own.poses.kdl");
        // The hips moved 5 cm to the side and nothing else named: every bone follows its parent.
        File.WriteAllText(file, "default\npose rest { turn Spine 1 0 0 10 }\npose game_side {\n    move \"Hips\" 1 0 0 0 0 1 0 0 0 0 1 0 0.05 0 0 1\n}\n");
        var poses = PoseSet.Load(file);
        Assert.Equal(builtIn.Count + 1, poses.Count);
        Assert.Single(poses, p => p.Name == "rest");
        Assert.Single(poses.First(p => p.Name == "rest").Ops);       // the file's rest replaced the built-in one
        var posed = PoseTest.Apply(body, poses.First(p => p.Name == "game_side"));
        for (var v = 0; v < posed.P.Length; v += 37)
            Assert.True((posed.P[v] - body.Mesh.P[v] - new Vector3(0.05f, 0, 0)).Length() < 1e-5f, $"vertex {v}");
        Assert.Throws<KdlException>(() => PoseSet.Load(WriteText(Path.Combine(Path.GetDirectoryName(item)!, "bad.poses.kdl"), "pose p { move \"Hips\" 1 0 0 }\n")));

        // Beside the body: the check runs it (the body in the fixture's folder is the item's).
        var beside = Path.ChangeExtension(tunic.Body, ".poses.kdl");
        try
        {
            File.WriteAllText(beside, "default\npose game_side {\n    move \"Hips\" 1 0 0 0 0 1 0 0 0 0 1 0 0.05 0 0 1\n}\n");
            var folder = Path.Combine(Path.GetDirectoryName(item)!, "gamepose");
            Directory.CreateDirectory(folder);
            Assert.InRange(Program.Main(["garment", "check", item, "--clips", "none", "--json", Path.Combine(folder, "c.json")]), 0, 2);
            var rows = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "c.json")))!["items"]![0]!["rows"]!.AsArray();
            var row = rows.First(r => r!["name"]!.GetValue<string>() == "pose game_side")!;
            // Moved whole, the body and the item with it: as at rest.
            Assert.Equal("pass", row["verdict"]!.GetValue<string>());
            Assert.Equal(0, row["own"]!.GetValue<int>());
        }
        finally
        {
            File.Delete(beside);
        }
    }

    // A hand's fingers through a part are one cause, whichever finger is deepest in a row; and a
    // part already on the trunk alone is not told to take the weights it has.
    [Fact]
    public void AHandThroughAPartIsOneFaultAndATrunkPartIsNotGivenItsOwnWeights()
    {
        var limits = new WearLimits();
        const float h = 1.2f;
        WearNumbers Row(string name, string bone, float depth) => new()
        {
            Name = name, LimbDepth = depth, LimbBone = bone, LimbRoom = 0.023f, LimbRest = 0.0165f, LimbPart = 2, LimbRigid = true,
            LimbWhat = "part 2 (rigid) at rest -0.02 0.64 0.01: Spine1 0.6+Spine 0.4", LimbSet = "Spine1 0.6 Spine 0.4",
        };
        var rows = new List<WearNumbers> { new() { Name = "rest" }, Row("pose game_hold", "RightHandIndex1", 0.0185f), Row("pose game_run_0", "RightHand", 0.0186f), Row("pose game_run_3", "RightHandThumb1", 0.0179f) };
        for (var r = 0; r < rows.Count; r++) rows[r].Verdict = limits.Judge(rows[r], h, r == 0);
        var faults = GarmentFaults.List(rows, limits, new FaultContext { Item = "tunic.mesh", Body = "body.mesh", Height = h, Margin = 0.015f, Gap = 0.006f, KitCommand = "kit" });
        var fault = Assert.Single(faults);
        Assert.Equal("pose game_run_0", fault.Row);
        Assert.Equal(2, fault.Also.Count);
        Assert.DoesNotContain("weights Spine1", fault.Fix);
        // The hand comes to 4.5 mm of the belly past a buckle 23 mm off it: the pose holds it to
        // the body (the trial's game hold: a buckle flattened to a third still had the hand 20 mm through).
        Assert.Equal("clip", fault.Whose);
        Assert.Contains("the pose (game_run_0: where RightHand is held)", fault.Fix);
        Assert.Contains("holds it to the body", fault.Why);
        // Farther from the body it is the part's shape or place.
        rows = [new() { Name = "rest" }, Row("pose game_run_0", "RightHand", 0.012f)];
        rows[1].Verdict = limits.Judge(rows[1], h, false);
        rows[1].LimbDepth = 0.013f;
        var shape = Assert.Single(GarmentFaults.List(rows, limits, new FaultContext { Item = "tunic.mesh", Body = "body.mesh", Height = h, Margin = 0.015f, Gap = 0.006f, KitCommand = "kit" }));
        Assert.Equal("garment", shape.Whose);
        Assert.Contains("MeshConvert garment part tunic.mesh 2 move <dx> <dy> <dz> | scale <sx> <sy> <sz>", shape.Fix);
        Assert.Contains("weighted to the trunk alone", shape.Why);
    }

    // The kit file the tool writes is the one the editor's import composes, and both leave out the
    // same faces of the body: what the checks and pictures here show is what the game draws.
    // MESHCONVERT_KIT=<a kit's .mesh> runs the same comparison on a real one.
    [Fact]
    public void TheImporterComposesTheKitTheToolChecks()
    {
        var kits = new List<string>();
        foreach (var (name, margin) in new[] { ("kit_default", (string?)null), ("kit_m0", "0"), ("kit_m4", "0.04") })
        {
            var kit = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + ".mesh");
            string[] args = ["garment", "kit", kit, tunic.Body, tunic.Item];
            Assert.Equal(0, Program.Main(margin == null ? args : [.. args, "--margin", margin]));
            kits.Add(kit);
        }
        if (Environment.GetEnvironmentVariable("MESHCONVERT_KIT") is { Length: > 0 } real) kits.Add(real);
        foreach (var kit in kits)
        {
            var tool = Worn.Read(kit)!.Compose();
            var editor = MeshFile.LoadResolved(kit);
            Assert.NotNull(editor.Kit);
            var hidden = editor.Kit!.HiddenParentFaces;
            Assert.Equal(tool.Hidden.Length, hidden.Length);
            var differ = Enumerable.Range(0, hidden.Length).Where(f => hidden[f] != tool.Hidden[f]).ToList();
            Assert.True(differ.Count == 0, $"{Path.GetFileName(kit)}: the importer leaves out {hidden.Count(h => h)} faces, the tool {tool.HiddenCount}; they differ at faces {string.Join(' ', differ.Take(12))}");
            Assert.Equal(tool.Margin, editor.Kit.Margin, 5);
            Assert.Equal(tool.Kit.File.Faces.Count, editor.FaceCount);
            Assert.Equal(tool.Items.Count, editor.Kit.Items.Length);
            // Face for face the same corners in the same places, the body's first.
            var mine = tool.Kit.File;
            var theirs = editor.Groups.SelectMany(g => g.Faces).ToList();
            for (var f = 0; f < mine.Faces.Count; f++)
            {
                Assert.Equal(mine.Faces[f].Length, theirs[f].Vertices.Length);
                for (var k = 0; k < mine.Faces[f].Length; k++)
                    Assert.True((mine.Vertices[mine.Faces[f][k]] - editor.Vertices[theirs[f].Vertices[k]]).Length() < 1e-5f, $"{Path.GetFileName(kit)}: face {f} corner {k}");
            }
        }
    }

    // What the tool writes is in the editor's own form: opened and saved there with nothing
    // changed, an item and a kit keep every line (the editor writes a variant's parent before
    // its palette), and an item written palette first is put in that order by the next run.
    [Fact]
    public void TheEditorWritesBackAnItemAndAKitAsTheToolWroteThem()
    {
        var kit = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "kit_writeback.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kit, tunic.Body, tunic.Item]));
        foreach (var path in new[] { tunic.Item, kit })
        {
            var text = File.ReadAllText(path);
            Assert.True(text == MeshFile.Parse(text, path).Write(), $"{Path.GetFileName(path)} does not write back as it reads");
        }

        var item = tunic.Copy();
        var lines = tunic.ItemText.Split('\n');
        var parent = Array.FindIndex(lines, l => l.StartsWith("parent ", StringComparison.Ordinal));
        var palette = Array.FindIndex(lines, l => l.StartsWith("palette ", StringComparison.Ordinal));
        Assert.True(parent >= 0 && parent < palette);
        (lines[parent], lines[palette]) = (lines[palette], lines[parent]);
        File.WriteAllText(item, string.Join('\n', lines));
        GarmentBuild.Run(new BuildOptions { Item = item });
        Assert.Equal(tunic.ItemText, File.ReadAllText(item));
    }

    [Fact]
    public void TheCoverRuleAnswersOnlyForTheFacesAskedAbout()
    {
        var body = Rigged.Load(tunic.Body);
        var item = Rigged.Load(tunic.Item);
        var all = Worn.HiddenFaces(body, [item], 0);
        var triangles = new List<int>();
        foreach (var face in item.File.Faces)
            for (var k = 1; k + 1 < face.Length; k++) triangles.AddRange([face[0], face[k], face[k + 1]]);
        var only = new bool[all.Length];
        for (var f = 0; f < only.Length; f += 2) only[f] = true;
        var some = SurfaceCover.HiddenFaces(body.File.Vertices, body.File.Faces, item.File.Vertices, triangles, 0, only);
        for (var f = 0; f < all.Length; f++) Assert.Equal(only[f] && all[f], some[f]);
    }

    [Fact]
    public void ARecipeReadsBackAsItWasWritten()
    {
        var recipe = GarmentRecipe.Read(tunic.First.RecipePath);
        recipe.Ignore = ["LeftHand", "RightHand"];
        recipe.Rigid[1] = true;
        recipe.Painted[3] = [("mixamorig:Hips", 0.6f), ("mixamorig:Spine", 0.4f)];
        recipe.Moved[5] = new Vector3(0.1f, 0.52f, -0.03f);
        var text = recipe.Write();
        var again = GarmentRecipe.Parse(text, tunic.First.RecipePath);
        Assert.Equal(text, again.Write());
        Assert.Equal(recipe.Gap, again.Gap);
        Assert.Equal(new Vector3(0.1f, 0.52f, -0.03f), again.Moved[5]);
        Assert.Equal("mixamorig:Hips", again.Painted[3][0].Bone);
        Assert.Equal(recipe.Skirt!.Share, again.Skirt!.Share);
    }

    [Fact]
    public void ARigidMoveIsFoundFromItsPoints()
    {
        var turn = Quaternion.CreateFromYawPitchRoll(0.7f, -0.3f, 0.2f);
        var shift = new Vector3(0.3f, -0.1f, 0.05f);
        var from = new List<Vector3> { new(0, 0, 0), new(0.1f, 0, 0), new(0, 0.2f, 0), new(0, 0, 0.3f), new(0.1f, 0.1f, 0.1f) };
        var to = from.Select(p => Vector3.Transform(p, turn) + shift).ToList();
        var move = GarmentFit.RigidMove(from, to);
        foreach (var (p, q) in from.Zip(to))
            Assert.True((Vector3.Transform(p - move.From, move.Turn) + move.To - q).Length() < 1e-4f);
    }

    [Fact]
    public void ASurfaceKnowsItsNearestPointItsSidesAndWhatCrossesIt()
    {
        // A unit cube, faces outward.
        var p = Enumerable.Range(0, 8).Select(k => new Vector3(k & 1, (k >> 1) & 1, (k >> 2) & 1)).ToArray();
        var quads = new[] { new[] { 0, 2, 3, 1 }, [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5] };
        var tris = quads.SelectMany(q => new[] { (q[0], q[1], q[2]), (q[0], q[2], q[3]) }).ToArray();
        var cube = new TriSurface(p, tris);
        Assert.Equal(0.25f, cube.Signed(new Vector3(1.25f, 0.5f, 0.5f), out var hit), 4);
        Assert.Equal(new Vector3(1, 0.5f, 0.5f), hit.Point);
        Assert.Equal(-0.1f, cube.Signed(new Vector3(0.5f, 0.9f, 0.5f), out _), 4);
        Assert.True(cube.Signed(new Vector3(1.2f, 1.2f, 0.5f), out _) > 0);       // off an edge: outside
        Assert.True(cube.Segment(new Vector3(0.5f, 0.5f, 0.5f), new Vector3(0.5f, 0.5f, 2f)) >= 0);
        Assert.True(cube.Segment(new Vector3(0.2f, 0.5f, 0.5f), new Vector3(0.8f, 0.5f, 0.5f)) < 0);
        var near = cube.Closest(new Vector3(0.5f, 0.5f, 3f));
        Assert.Equal(2f, near.Distance, 4);
        Assert.Equal(1f, near.U + near.V + near.W, 4);
    }

    [Fact]
    public void TheFaultListIsOnePerCauseWorstFirstWithWhoseItIsAndWhatToTry()
    {
        var limits = new WearLimits();
        const float h = 1.2f;
        var rows = new List<WearNumbers>
        {
            new() { Name = "rest" },
            // Hard: shown, never a fault.
            new() { Name = "pose overhead_hard", Hard = true, OwnDepth = 0.2f, Holes = 9 },
            new() { Name = "pose squat", Holes = 3, HolesAt = "Hips 0 0.6 -0.15", HoleAt = new Vector3(0, 0.6f, -0.15f), HoleWay = -Vector3.UnitZ },
            // A calf through a flared hem, in two clips: one fault, the deeper row first.
            new() { Name = "walk", LimbDepth = 0.02f, LimbBone = "RightLeg", LimbRoom = 0.05f, LimbRest = 0.045f, LimbPart = 0, LimbFrame = 7, LimbWhat = "part 0 at rest -0.1 0.4 -0.15: RightUpLeg 1", LimbSet = "RightUpLeg 1" },
            new() { Name = "run", LimbDepth = 0.03f, LimbBone = "RightLeg", LimbRoom = 0.05f, LimbRest = 0.045f, LimbPart = 0, LimbFrame = 12, LimbWhat = "part 0 at rest -0.1 0.4 -0.15: RightUpLeg 1", LimbSet = "RightUpLeg 1",
                // and the body's shoulder folding over cloth that is where its skin put it
                OwnDepth = 0.02f, OwnOff = 0.001f, OwnBone = "RightShoulder", OwnPart = 0, OwnFrame = 3, OwnWhat = "part 0 at rest -0.17 0.9 -0.1: RightShoulder 0.5+RightArm 0.5", OwnSet = "RightShoulder 0.5 RightArm 0.5" },
            // A forearm past a body that leaves no room, a pouch the thigh comes through, a pouch that shrinks.
            new() { Name = "swing", LimbDepth = 0.015f, LimbBone = "RightForeArm", LimbRoom = 0.006f, LimbRest = 0.006f, LimbPart = 0, LimbFrame = 5, LimbWhat = "part 0 at rest 0 0.8 0.1: Spine1 1", LimbSet = "Spine1 1",
                OwnDepth = 0.025f, OwnOff = 0.02f, OwnBone = "RightUpLeg", OwnPart = 1, OwnRigid = true, OwnFrame = 9, OwnWhat = "part 1 (rigid) at rest -0.1 0.66 0: RightUpLeg 0.5+Spine 0.5", OwnSet = "RightUpLeg 0.5 Spine 0.5",
                RigidChange = 0.4f, RigidPart = 1, RigidSet = "RightUpLeg 0.5 Spine 0.5", RigidFrame = 9 },
            new() { Name = "idle", OwnDepth = 0.004f, LimbDepth = 0.003f, StretchP99 = 1.3f, RigidChange = 0.1f },
        };
        for (var r = 0; r < rows.Count; r++) rows[r].Verdict = limits.Judge(rows[r], h, r == 0);
        Assert.Equal("pass", rows[^1].Verdict);
        Assert.Equal("holes", rows[2].Verdict);
        Assert.Equal("RightShoulder skin through (body), RightLeg through (garment)", rows[4].Verdict);
        Assert.Equal("RightUpLeg skin through (garment), RightForeArm through (clip), rigid bent", rows[5].Verdict);

        var faults = GarmentFaults.List(rows, limits, new FaultContext { Item = "tunic.mesh", Body = "body.mesh", Height = h, Margin = 0.015f, Gap = 0.006f, KitCommand = "MeshConvert garment kit kit.mesh body.mesh tunic.mesh" });
        Assert.Equal(["holes", "limb", "own", "own", "rigid", "limb"], faults.Select(f => f.Kind).ToArray());
        Assert.True(faults.Zip(faults.Skip(1)).All(pair => pair.First.Score >= pair.Second.Score));

        Assert.Equal(("pose squat", "kit"), (faults[0].Row, faults[0].Whose));
        Assert.Contains("MeshConvert garment kit kit.mesh body.mesh tunic.mesh --margin 0.025", faults[0].Fix);

        Assert.Equal(("run", 12, "garment"), (faults[1].Row, faults[1].Frame, faults[1].Whose));
        Assert.Equal(30f, faults[1].Value, 3);
        Assert.Equal(12f, faults[1].Limit, 3);
        Assert.Equal(["walk f7 20.0 mm"], faults[1].Also);
        Assert.Contains("hang tunic.mesh follow 0.5", faults[1].Fix);

        Assert.Equal(("swing", "garment"), (faults[2].Row, faults[2].Whose));
        Assert.Contains("MeshConvert garment part tunic.mesh 1 weights RightUpLeg 0.6 Spine 0.4", faults[2].Fix);

        Assert.Equal(("run", 3, "body"), (faults[3].Row, faults[3].Frame, faults[3].Whose));
        Assert.Contains("MeshConvert rig weight on body.mesh", faults[3].Fix);
        Assert.Contains("MeshConvert garment tunic.mesh", faults[3].Fix);

        Assert.Contains("MeshConvert garment part tunic.mesh 1 weights RightUpLeg 1", faults[4].Fix);
        Assert.Equal(("swing", "clip"), (faults[5].Row, faults[5].Whose));
        Assert.Contains("swing.anim around frame 5", faults[5].Fix);

        var text = GarmentFaults.Text(faults, 6);
        Assert.StartsWith("faults, worst first (6", text);
        Assert.Contains("  2 FAIL limb 30.0 mm (limit 12.0) in run:12, at (", text);
        Assert.Contains("         RightLeg goes 30.0 mm through the cloth\n", text);
        Assert.Contains("also: walk f7 20.0 mm", text);
        Assert.Contains("         try: ", text);
        Assert.Equal("faults: none in 3 judged rows.\n", GarmentFaults.Text([], 3));
    }
}

public class GarmentCommandTests(TunicFixture made) : GarmentCases(made), IClassFixture<TunicFixture>
{
    [Fact]
    public void TheChecksAndPicturesRunFromTheCommandLine()
    {
        var item = tunic.Copy();
        var folder = Path.Combine(Path.GetDirectoryName(item)!, "sheets");
        // 0, or 2 when a row in motion is over a limit (the stride brings hips out past the skirt's top).
        Assert.InRange(Program.Main(["garment", "sheets", item, folder]), 0, 2);
        foreach (var kind in new[] { "rest", "closeups", "weights", "poses", "cover" })
            Assert.True(new FileInfo(Path.Combine(folder, $"tunic_{kind}.png")).Length > 10_000, kind);
        var report = File.ReadAllText(Path.Combine(folder, "tunic_check.txt"));
        Assert.Contains("pass at rest", report);
        Assert.Contains("pose stride", report);
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "tunic_check.json")))!;
        var checkedItem = json["items"]![0]!;
        Assert.Equal("pass", checkedItem["restStatus"]!.GetValue<string>());
        Assert.Contains("own skin through the cloth 17.0 mm", checkedItem["limits"]!.GetValue<string>());
        var rows = checkedItem["rows"]!.AsArray();
        Assert.Equal("pass", rows[0]!["verdict"]!.GetValue<string>());
        Assert.Equal("pass", rows.First(r => r!["name"]!.GetValue<string>() == "pose t_pose")!["verdict"]!.GetValue<string>());
        Assert.False(rows.First(r => r!["name"]!.GetValue<string>() == "pose overhead_hard")!["judged"]!.GetValue<bool>());
        // The status is pass only when every judged row is.
        var over = rows.Where(r => r!["judged"]!.GetValue<bool>() && r["verdict"]!.GetValue<string>() != "pass").Select(r => r!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(over.Count == 0 ? "pass" : "fail", checkedItem["status"]!.GetValue<string>());
        foreach (var name in over) Assert.Contains(name, report);
        // Every failing row is in the fault list, each fault with a place, an owner and something to
        // try, and a close-up under its fixed name.
        var faults = checkedItem["faults"]!.AsArray();
        Assert.Equal(over.Count == 0, faults.Count == 0);
        Assert.Contains(faults.Count == 0 ? "faults: none" : "faults, worst first", report);
        foreach (var name in over)
            Assert.Contains(faults, f => f!["row"]!.GetValue<string>() == name || f["also"]!.AsArray().Any(a => a!.GetValue<string>().StartsWith(name, StringComparison.Ordinal)));
        for (var k = 0; k < faults.Count; k++)
        {
            var fault = faults[k]!;
            Assert.Contains(fault["whose"]!.GetValue<string>(), new[] { "garment", "body", "clip", "kit" });
            Assert.NotEmpty(fault["fix"]!.GetValue<string>());
            Assert.NotEmpty(fault["where"]!.GetValue<string>());
            if (k > 0 && fault["limit"]!.GetValue<double>() > 0 && faults[k - 1]!["limit"]!.GetValue<double>() > 0)
                Assert.True(faults[k - 1]!["value"]!.GetValue<double>() / faults[k - 1]!["limit"]!.GetValue<double>() >= fault["value"]!.GetValue<double>() / fault["limit"]!.GetValue<double>() - 1e-6);
            if (k < 8)
            {
                Assert.Equal($"tunic_fault_{k + 1}.png", fault["picture"]!.GetValue<string>());
                Assert.True(new FileInfo(Path.Combine(folder, $"tunic_fault_{k + 1}.png")).Length > 5_000);
            }
        }
        Assert.Equal(faults.Count > 0, File.Exists(Path.Combine(folder, "tunic_faults.png")));
        // An adjust command changes the recipe and builds again; a bad one changes nothing (exit 1: an error, as the rig's commands; 2 is kept for a check over a limit).
        Assert.Equal(0, Program.Main(["garment", "skirt", item, "share", "0.6"]));
        Assert.Equal(0.6f, GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Skirt!.Share);
        var before = File.ReadAllText(item);
        Assert.Equal(1, Program.Main(["garment", "skirt", item, "legs", "NoSuchBone", "RightUpLeg"]));
        Assert.Equal(before, File.ReadAllText(item));
        // The rig's own weight commands leave a worn item alone and say where to go.
        Assert.Equal(1, Program.Main(["rig", "weight", item, "smooth", "2"]));
        Assert.Equal(before, File.ReadAllText(item));
    }
}
