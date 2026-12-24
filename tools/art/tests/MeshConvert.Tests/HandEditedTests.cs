//
//  Hand-edited masters (Master.cs, InPlace.cs; README.md "Hand-edited masters"): an asset
//  with no recipe beside it is the file the person edits. `accept` removes the traces of how it was
//  built and leaves it byte for byte; regenerating commands refuse it (exit 3, nothing written); edits
//  in place (weights above all) change only what they name; under a project's assets/ a generator never writes over a file
//  that exists unless told to replace it.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class HandEditedTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "hand_" + name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // A copy of the rigged body with its recipe and .meta (rigged by `rig`, so still built from its recipe).
    private string Body(string folder, string name = "body")
    {
        var body = Path.Combine(folder, name + ".mesh");
        File.Copy(tunic.Body, body);
        File.Copy(AutoRigger.RecipePathFor(tunic.Body), AutoRigger.RecipePathFor(body));
        if (File.Exists(tunic.Body + ".meta")) File.Copy(tunic.Body + ".meta", body + ".meta");
        return body;
    }

    // A loose tube round the trunk, fitted to the body: a worn item with its recipe and source.
    private static string Item(string folder, string body, string name)
    {
        var v = new List<Vector3>();
        var f = new List<int[]>();
        const int around = 32, rings = 10;
        for (var r = 0; r < rings; r++)
            for (var j = 0; j < around; j++)
            {
                var a = 2 * MathF.PI * j / around;
                v.Add(new Vector3(0.27f * MathF.Cos(a), 1.0f + 0.05f * r, 0.21f * MathF.Sin(a)));
            }
        for (var r = 0; r + 1 < rings; r++)
            for (var j = 0; j < around; j++) f.Add([r * around + j, (r + 1) * around + j, (r + 1) * around + (j + 1) % around, r * around + (j + 1) % around]);
        var source = Path.Combine(folder, name + "_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f, f.Select((_, k) => k < 4 * around ? "leather_brown" : "cloth_khaki").ToList()));
        var item = Path.Combine(folder, name + ".mesh");
        Assert.True(Program.Main(["garment", source, body, item, "--check", "0"]) is 0 or 2);
        return item;
    }

    private static List<string> Lines(string path) => [.. File.ReadAllText(path).Replace("\r\n", "\n").Split('\n')];

    private static bool IsVertex(string line) => line.TrimStart().StartsWith("v ", StringComparison.Ordinal);

    private static string Place(string line) => string.Join(' ', line.Trim().Split(' ').Take(4));

    // Every line but the vertices' the same; each vertex in the same place (its x y z as written); the
    // vertices whose lines changed all inside `selected` (by file vertex). Returns how many changed.
    private static int OnlyWeightsOf(List<string> before, List<string> after, bool[] selected)
    {
        Assert.Equal(before.Count, after.Count);
        var vertex = -1;
        var changed = 0;
        for (var k = 0; k < before.Count; k++)
        {
            if (!IsVertex(before[k]))
            {
                Assert.Equal(before[k], after[k]);
                continue;
            }
            vertex++;
            Assert.Equal(Place(before[k]), Place(after[k]));
            if (before[k] == after[k]) continue;
            Assert.True(selected[vertex], $"vertex {vertex} changed outside the selection: `{before[k].Trim()}` -> `{after[k].Trim()}`");
            changed++;
        }
        return changed;
    }

    private static bool[] FileSelection(string mesh, string where)
    {
        var s = InPlace.Surface.Load(mesh);
        var welded = InPlace.Selected(s, InPlace.ParseSelects(where));
        return Enumerable.Range(0, s.File.Vertices.Count).Select(v => welded[s.Mesh.Weld[v]]).ToArray();
    }

    private static string Sphere(Vector3 at, float r) => FormattableString.Invariant($"sphere {at.X} {at.Y} {at.Z} {r}");

    [Fact]
    public void AcceptRemovesTheTracesOfABodyAndAnItemAndLeavesThemByteForByte()
    {
        var folder = Folder("accept");
        var body = Body(folder);
        var item = Item(folder, body, "tunic");
        Directory.CreateDirectory(body + ".checks");
        File.WriteAllText(Path.Combine(body + ".checks", "cached.json"), "{}");
        var work = Path.Combine(folder, "piece");
        Directory.CreateDirectory(Path.Combine(work, "views"));
        File.WriteAllText(Path.Combine(work, "views", "a.png"), "x");
        File.WriteAllText(Path.Combine(work, "model.glb"), "y");
        var bodyBytes = File.ReadAllBytes(body);
        var bodyMeta = File.Exists(body + ".meta") ? File.ReadAllBytes(body + ".meta") : null;
        Assert.Equal(0, Program.Main(["accept", body, "--work", work]));
        Assert.False(File.Exists(AutoRigger.RecipePathFor(body)));
        Assert.False(Directory.Exists(body + ".checks"));
        Assert.False(Directory.Exists(work));
        Assert.Equal(bodyBytes, File.ReadAllBytes(body));
        if (bodyMeta != null) Assert.Equal(bodyMeta, File.ReadAllBytes(body + ".meta"));
        // A second accept: nothing to remove. `rig accept` is the same verb.
        Assert.Equal(0, Program.Main(["rig", "accept", body]));

        var itemBytes = File.ReadAllBytes(item);
        var itemMeta = File.ReadAllBytes(item + ".meta");
        Assert.Equal(0, Program.Main(["garment", "accept", item]));
        Assert.False(File.Exists(GarmentFiles.RecipePathFor(item)));
        Assert.False(File.Exists(GarmentFiles.SourcePathFor(item)));
        Assert.Equal(itemBytes, File.ReadAllBytes(item));
        Assert.Equal(itemMeta, File.ReadAllBytes(item + ".meta"));
        Assert.True(GarmentFinal.Is(item));
        // --work that holds the asset itself is never deleted.
        Assert.NotEqual(0, Program.Main(["accept", item, "--work", folder]));
        Assert.True(File.Exists(item));
    }

    [Fact]
    public void ABodyWithoutItsRecipeRefusesEveryRegeneratingCommand()
    {
        var folder = Folder("body_refuse");
        var body = Body(folder);
        var from = Body(folder, "other");
        Assert.Equal(0, Program.Main(["accept", body]));
        var bytes = File.ReadAllBytes(body);
        string[][] commands =
        [
            ["rig", body], ["rig", "joint", body, "LeftArm", "nudge", "0", "0.01", "0"], ["rig", "extra", body, "find", "ears"],
            ["rig", "weight", body, "bone", "LeftArm", "--reach", "1.2"], ["rig", "weight", body, "region", "--only", "Head Neck", "--select", "above Neck"],
            ["rig", "weight", body, "remove", "edit", "0"], ["rig", "tune", body, "--write", "1", "--joint", "LeftArm", "--seconds", "5"], ["rig", "unpaint", body],
            ["rig", "carry", from, body],
        ];
        foreach (var command in commands)
        {
            Assert.True(Program.Main([.. command]) == 3, $"`{string.Join(' ', command.Take(3))}` on a body without its recipe is not refused");
            Assert.Equal(bytes, File.ReadAllBytes(body));
            Assert.False(File.Exists(AutoRigger.RecipePathFor(body)));
        }
        // Read-only commands work on it.
        Assert.True(Program.Main(["rig", "check", body]) is 0 or 2);
        var json = Path.Combine(folder, "doctor.json");
        Assert.True(Program.Main(["rig", "doctor", body, "--clips", "0", "--json", json]) is 0 or 2);
        // Its faults' fixes are edits in place (or none: by hand), never a re-rig.
        foreach (var fault in JsonNode.Parse(File.ReadAllText(json))!["faults"]!.AsArray())
            if (fault!["fix"]?.GetValue<string>() is { } fix) Assert.True(RigDoctor.InPlaceFix(fix), fix);
        Assert.Equal(0, Program.Main(["measure", body, "bounds"]));
        Assert.Equal(bytes, File.ReadAllBytes(body));
        // Rigged again from the template on purpose: --start-over 1 (a recipe again).
        Assert.Equal(0, Program.Main(["rig", body, "--start-over", "1", "--check", "0"]));
        Assert.True(File.Exists(AutoRigger.RecipePathFor(body)));
    }

    [Fact]
    public void WeightFixesOnABodyWithoutItsRecipeChangeOnlyTheVerticesTheyName()
    {
        var folder = Folder("body_weights");
        var body = Body(folder);
        var reference = Body(folder, "reference");
        Assert.Equal(0, Program.Main(["accept", body]));
        var rig = Rigged.Load(body);
        var elbow = rig.Head[rig.Need("LeftForeArm")];
        var near = Sphere(elbow, 0.07f);
        (string[] Command, string Where)[] fixes =
        [
            (["rig", "weight", body, "smooth", "--select", near, "--iterations", "3"], near),
            (["weights", body, "set", "LeftArm", "0.6", "LeftForeArm", "0.4", "--where", near], near),
            (["rig", "weight", body, "assign", "--bone", "LeftForeArm", "--weight", "0.8", "--select", near], near),
            (["rig", "weight", body, "blend", "--bone", "LeftForeArm", "--width", "0.05", "--select", near], near),
            (["weights", body, "smooth", "2", "--bone", "LeftArm", "--where", "part 0; " + near], "part 0; " + near),
            (["weights", body, "mirror", "--from", "right", "--where", near], near),
            (["rig", "weight", body, "copy", "--from", reference, "--select", near], near),
        ];
        var total = 0;
        foreach (var (command, where) in fixes)
        {
            var before = Lines(body);
            var selected = FileSelection(body, where);
            Assert.True(selected.Any(x => x) && !selected.All(x => x));
            Assert.True(Program.Main([.. command]) == 0, string.Join(' ', command.Take(4)));
            ReadsBack(body);
            total += OnlyWeightsOf(before, Lines(body), selected);
            Assert.False(File.Exists(AutoRigger.RecipePathFor(body)));
        }
        Assert.True(total > 0);
        // Still a body every read-only command takes.
        Assert.True(Program.Main(["rig", "check", body]) is 0 or 2);
        Assert.All(RigFile.Read(body).Weights(), w => Assert.InRange(w.Sum(x => x.W), 0.9985f, 1.0015f));
    }

    [Fact]
    public void AFinalItemIsChangedInPlaceOnlyWhereANamedEditActs()
    {
        var folder = Folder("item_inplace");
        var body = Body(folder);
        var item = Item(folder, body, "tunic");
        Assert.Equal(0, Program.Main(["garment", "accept", item]));

        // Weights again from the body's skin in a band, the border relaxed into the rest.
        var band = "above 1.25";
        var before = Lines(item);
        var selected = FileSelection(item, band);
        Assert.Equal(0, Program.Main(["garment", "reskin", item, "--where", band]));
        ReadsBack(item);
        Assert.True(OnlyWeightsOf(before, Lines(item), selected) >= 0);

        // A smooth in a selection, a part's weights given outright (the old recipe line, in place).
        before = Lines(item);
        selected = FileSelection(item, "below 1.15");
        Assert.Equal(0, Program.Main(["garment", "weight", item, "smooth", "2", "--where", "below 1.15"]));
        ReadsBack(item);
        OnlyWeightsOf(before, Lines(item), selected);
        before = Lines(item);
        selected = FileSelection(item, "part 0; above 1.3");
        Assert.Equal(0, Program.Main(["garment", "part", item, "0", "weights", "Spine", "0.6", "Spine1", "0.4", "--where", "above 1.3"]));
        ReadsBack(item);
        Assert.True(OnlyWeightsOf(before, Lines(item), selected) > 0);
        var weights = RigFile.Read(item).Weights();
        for (var v = 0; v < weights.Length; v++)
            if (selected[v]) Assert.Equal([("Spine", 0.6f), ("Spine1", 0.4f)], weights[v].Select(x => (x.Bone[(x.Bone.LastIndexOf(':') + 1)..], x.W)).OrderBy(x => x.Item1).ToArray());

        // A part moved: only its places, by that much; weights and faces as they were.
        var file = RigFile.Read(item);
        before = Lines(item);
        Assert.Equal(0, Program.Main(["garment", "part", item, "0", "move", "0", "0.01", "0"]));
        ReadsBack(item);
        var after = Lines(item);
        var moved = RigFile.Read(item);
        for (var v = 0; v < file.Vertices.Count; v++) Assert.True((moved.Vertices[v] - file.Vertices[v] - new Vector3(0, 0.01f, 0)).Length() < 2e-4f);
        Assert.Equal(file.Weights().Select(GarmentFiles.WeightKey), moved.Weights().Select(GarmentFiles.WeightKey));
        Assert.Equal(before.Where(l => !IsVertex(l)), after.Where(l => !IsVertex(l)));

        // Gradients renamed on the faces of a selection only.
        var faces = RigFile.Read(item);
        Assert.Equal(0, Program.Main(["gradient", item, "leather_brown=cloth_dark", "--where", "below 1.2"]));
        ReadsBack(item);
        var recoloured = RigFile.Read(item);
        Assert.Equal(faces.Vertices, recoloured.Vertices);
        var renamed = 0;
        for (var k = 0; k < faces.Faces.Count; k++)
        {
            Assert.Equal(faces.Faces[k], recoloured.Faces[k]);
            if (faces.FaceGradients[k] == recoloured.FaceGradients[k]) continue;
            Assert.Equal(("leather_brown", "cloth_dark"), (faces.FaceGradients[k], recoloured.FaceGradients[k]));
            Assert.True(faces.Faces[k].All(c => faces.Vertices[c].Y <= 1.2f));
            renamed++;
        }
        Assert.True(renamed > 0);

        // An opening cut where the arms pass through the item as it stands.
        var count = RigFile.Read(item).Vertices.Count;
        Assert.Equal(0, Program.Main(["garment", "open", item, "LeftArm,RightArm", "--margin", "0.01"]));
        ReadsBack(item);
        Assert.True(GarmentFinal.Is(item));
        Assert.Equal(0, Program.Main(["measure", item, "bounds"]));
        _ = count;

        // A recipe verb is still refused; the checks read it.
        var text = File.ReadAllText(item);
        Assert.Equal(3, Program.Main(["garment", "fit", item, "gap", "0.004"]));
        Assert.Equal(3, Program.Main(["garment", "weight", item, "undo"]));
        Assert.Equal(text, File.ReadAllText(item));
        Assert.True(Program.Main(["garment", "check", item, "--clips", "none"]) is 0 or 2);
    }

    [Fact]
    public void AFinalItemsFaultsNameTheInPlaceCommandWhereThereIsOne()
    {
        var faults = new List<Garment.Fault>
        {
            new() { Fix = "MeshConvert garment weight t.mesh smooth 2 --where \"sphere 0 1 0 0.05\"" },
            new() { Fix = "MeshConvert garment part t.mesh 2 weights Spine 1   (one bone keeps its shape)" },
            new() { Fix = "MeshConvert garment fit t.mesh min 0.006   (or gap 0.008)" },
        };
        GarmentFaults.ForFinal(faults, "t.mesh");
        Assert.StartsWith("MeshConvert garment weight t.mesh smooth", faults[0].Fix);
        Assert.StartsWith("MeshConvert garment part t.mesh 2 weights", faults[1].Fix);
        Assert.StartsWith("by hand in the mesh editor, or in place", faults[2].Fix);
    }

    [Fact]
    public void UnderAProjectsAssetsAGeneratorNeverWritesOverAFileThatExistsUnlessToldToReplaceIt()
    {
        // A project (editor.cfg beside assets/): masters live in its assets folder; anywhere else is drafts.
        var project = Folder("exists");
        File.WriteAllText(Path.Combine(project, "editor.cfg"), "");
        var folder = Path.Combine(project, "assets", "prop");
        var drafts = Path.Combine(project, "artifacts", "art", "gen", "box");
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(drafts);
        Assert.True(Master.InAssets(Path.Combine(folder, "x.mesh")));
        Assert.False(Master.InAssets(Path.Combine(drafts, "x.mesh")));

        // A conversion: in assets refused, then replaced on purpose; elsewhere written over as a draft.
        var glb = new TestGlb().AddBox(new Vector3(0, 0.5f, 0), new Vector3(0.5f)).Save("box.glb");
        var prop = Path.Combine(folder, "box.mesh");
        Assert.Equal(0, Program.Main(["glb", glb, prop]));
        File.AppendAllText(prop, "// a person's edit\n");
        var bytes = File.ReadAllBytes(prop);
        Assert.Equal(3, Program.Main(["glb", glb, prop]));
        Assert.Equal(bytes, File.ReadAllBytes(prop));
        Assert.Equal(0, Program.Main(["glb", glb, prop, "--replace", "1"]));
        Assert.NotEqual(bytes, File.ReadAllBytes(prop));
        var draft = Path.Combine(drafts, "box.mesh");
        Assert.Equal(0, Program.Main(["glb", glb, draft]));
        File.AppendAllText(draft, "// an earlier draft\n");
        Assert.Equal(0, Program.Main(["glb", glb, draft]));
        Assert.DoesNotContain("an earlier draft", File.ReadAllText(draft));

        // An icon.
        var png = Path.Combine(drafts, "glyph.png");
        using (var image = new Image<L8>(64, 64))
        {
            for (var y = 16; y < 48; y++)
                for (var x = 16; x < 48; x++) image[x, y] = new L8(255);
            image.SaveAsPng(png);
        }
        var sprite = Path.Combine(folder, "glyph.sprite");
        Assert.Equal(0, Program.Main(["icon", png, sprite]));
        var spriteBytes = File.ReadAllBytes(sprite);
        Assert.Equal(3, Program.Main(["icon", png, sprite]));
        Assert.Equal(spriteBytes, File.ReadAllBytes(sprite));
        Assert.Equal(0, Program.Main(["icon", png, sprite, "--replace", "1"]));
        var draftSprite = Path.Combine(drafts, "glyph.sprite");
        Assert.Equal(0, Program.Main(["icon", png, draftSprite]));
        Assert.Equal(0, Program.Main(["icon", png, draftSprite]));

        // A clip onto an .anim that exists (its own .anim as the source: the body's test poses).
        var body = Body(folder);
        var other = Body(folder, "other");
        Assert.Equal(0, Program.Main(["rig", "rom", body]));
        var rom = Path.Combine(folder, "body", "rom.anim");
        Assert.Equal(0, Program.Main(["clip", rom, other, "--name", "rom", "--check", "0"]));
        var anim = Path.Combine(folder, "other", "rom.anim");
        var animBytes = File.ReadAllBytes(anim);
        var otherBytes = File.ReadAllBytes(other);
        Assert.Equal(3, Program.Main(["clip", rom, other, "--name", "rom", "--check", "0"]));
        Assert.Equal(animBytes, File.ReadAllBytes(anim));
        Assert.Equal(otherBytes, File.ReadAllBytes(other));
        Assert.Equal(0, Program.Main(["clip", rom, other, "--name", "rom", "--check", "0", "--replace", "1"]));
        var draftBody = Body(drafts, "draft");
        Assert.Equal(0, Program.Main(["clip", rom, draftBody, "--name", "rom", "--check", "0"]));
        Assert.Equal(0, Program.Main(["clip", rom, draftBody, "--name", "rom", "--check", "0"]));

        // A fresh fit and a mirror onto a file in assets that is no item: only on purpose.
        var stranger = Path.Combine(folder, "stranger.mesh");
        File.Copy(prop, stranger);
        var strangerBytes = File.ReadAllBytes(stranger);
        Assert.Equal(3, Program.Main(["garment", prop, body, stranger, "--check", "0"]));
        var band = Item(folder, body, "band");
        Assert.Equal(3, Program.Main(["garment", "mirror", band, stranger, "--check", "0"]));
        Assert.Equal(strangerBytes, File.ReadAllBytes(stranger));

        // Anywhere: a rig onto a rigged file that has lost its recipe is a master's (refused, not only in assets);
        // the first rig of a static mesh in place is no overwrite.
        var stat = Path.Combine(drafts, "static.mesh");
        File.WriteAllText(stat, BipedGen.Make().MeshText());
        File.Delete(AutoRigger.RecipePathFor(draftBody));
        var draftBytes = File.ReadAllBytes(draftBody);
        Assert.Equal(3, Program.Main(["rig", stat, draftBody]));
        Assert.Equal(draftBytes, File.ReadAllBytes(draftBody));
        Assert.Equal(0, Program.Main(["rig", stat, "--check", "0"]));
    }

    [Fact]
    public void AnEditInPlaceSaysWhenTheFileHasChangesGitHasNotCommitted()
    {
        var folder = Folder("git");
        var file = Path.Combine(folder, "a.mesh");
        File.WriteAllText(file, "x");
        var init = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("git", ["init", "-q", folder]) { UseShellExecute = false, CreateNoWindow = true })!;
        init.WaitForExit();
        var note = InPlace.GitNote(file);
        Assert.NotNull(note);
        Assert.Contains("not in git yet", note);
        Assert.Null(InPlace.GitNote(Path.Combine(Path.GetTempPath(), "nowhere_" + Guid.NewGuid().ToString("N"), "b.mesh")));
    }

    // What an in-place edit wrote, the editor reads back unchanged (MeshFile.Write's form:
    // MeshFileTests.ProjectMeshes holds every file in assets/ to it).
    private static void ReadsBack(string mesh)
    {
        var text = File.ReadAllText(mesh);
        Assert.Equal(text, NoZ.Editor.Graphics3D.MeshFile.Parse(text, mesh).Write());
    }
}
