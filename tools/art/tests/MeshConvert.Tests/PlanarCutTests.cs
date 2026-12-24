//
//  Faces off their plane cut where the tools write a .mesh (Planar.cs): `MeshConvert planar` in
//  place (only the faces the editor's importer would report, every other line byte for byte; a
//  kit or a variant with no surface refused), the last step of every build of a worn item (the cut
//  recorded in its recipe, so the next command takes it as the tool's own and a build from the
//  recipe writes the same file again), an edit in place that bends faces, and `garment check`'s
//  fault for any left.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class PlanarCutTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    // A static mesh: a flat quad, a quad with a corner lifted (with a tone a corner), a hexagon
    // folded along its corners 0-3 in a second group, a twisted quad under the rule, sharp edges.
    private const string Text =
        "version 1\n" +
        "palette palette\n" +
        "vertices {\n" +
        "    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n" +
        "    v 2 0 0\n    v 3 0 0\n    v 3 1 1.2\n    v 2 1 0\n" +
        "    v 6 0 0\n    v 7 -1 0\n    v 8 -1 0\n    v 9 0 0\n    v 8 0 1\n    v 7 0 1\n" +
        "    v 4 0 0\n    v 5 0 0\n    v 5 1 0.3\n    v 4 1 0\n" +
        "}\n" +
        "faces smooth=#true {\n" +
        "    f 0 1 2 3 gradient=wood_brown\n" +
        "    f 4 5 6 7 gradient=wood_brown tone=0.3 { tone 0.1 0.2 0.3 0.4 }\n" +
        "}\n" +
        "faces part=other {\n" +
        "    f 8 9 10 11 12 13 gradient=cloth_khaki smooth=#true\n" +
        "    f 14 15 16 17 gradient=cloth_khaki\n" +
        "}\n" +
        "edges {\n" +
        "    sharp 4 5\n    sharp 6 7\n" +
        "}\n";

    private static List<MeshDiagnostic> Import(string text, string path)
    {
        var parsed = MeshFile.Parse(text, path);
        Assert.Equal(text, parsed.Write());
        var diagnostics = new List<MeshDiagnostic>(parsed.Diagnostics);
        MeshImporter.Import(parsed, MeshPalette.Load(TestPaths.Palette), "planar", diagnostics);
        return diagnostics;
    }

    [Fact]
    public void PlanarCutsOnlyTheReportedFacesInPlace()
    {
        var path = TestPaths.Scratch("planar.mesh");
        File.WriteAllText(path, Text);
        Assert.Equal(2, Import(Text, path).Count(d => d.Message.Contains("not planar")));

        // --dry: listed, nothing written.
        Assert.Equal(0, Program.Main(["planar", path, "--dry", "1"]));
        Assert.Equal(Text, File.ReadAllText(path));

        Assert.Equal(0, Program.Main(["planar", path]));
        var after = File.ReadAllText(path);
        Assert.Empty(Import(after, path));
        // Every line as it was but the two faces', each now its pieces with the rest of its line.
        var before = Text.Split('\n');
        var lines = after.Split('\n');
        Assert.Equal(before.Length + 2, lines.Length);
        var changed = before.Where(l => !lines.Contains(l)).ToList();
        Assert.Equal(["    f 4 5 6 7 gradient=wood_brown tone=0.3 { tone 0.1 0.2 0.3 0.4 }", "    f 8 9 10 11 12 13 gradient=cloth_khaki smooth=#true"], changed);
        var added = lines.Where(l => !before.Contains(l)).ToList();
        Assert.Equal(
        [
            "    f 4 5 7 gradient=wood_brown tone=0.3 { tone 0.1 0.2 0.4 }",
            "    f 5 6 7 gradient=wood_brown tone=0.3 { tone 0.2 0.3 0.4 }",
            "    f 8 9 10 11 gradient=cloth_khaki smooth=#true",
            "    f 8 11 12 13 gradient=cloth_khaki smooth=#true",
        ], added);
        // In place of the face, in its group.
        Assert.Equal(Array.IndexOf(before, changed[0]), Array.IndexOf(lines, added[0]));
        Assert.Equal(Array.IndexOf(before, changed[1]) + 1, Array.IndexOf(lines, added[2]));

        // Nothing left to cut: nothing written (the file's bytes and time as they were).
        var time = File.GetLastWriteTimeUtc(path);
        Assert.Equal(0, Program.Main(["planar", path]));
        Assert.Equal(after, File.ReadAllText(path));
        Assert.Equal(time, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void PlanarRefusesAKitAndAVariantWithoutASurface()
    {
        var folder = Path.GetDirectoryName(tunic.Body)!;
        var kit = Path.Combine(folder, "planar_kit_" + Guid.NewGuid().ToString("N")[..6] + ".mesh");
        var kitText = $"version 1\nparent \"body.mesh\"\npalette palette\nitems {{\n    item \"{Path.GetRelativePath(folder, tunic.Item).Replace('\\', '/')}\"\n}}\n";
        File.WriteAllText(kit, kitText);
        Assert.Equal(2, Program.Main(["planar", kit]));
        Assert.Equal(kitText, File.ReadAllText(kit));

        var variant = Path.Combine(folder, "planar_variant_" + Guid.NewGuid().ToString("N")[..6] + ".mesh");
        File.WriteAllText(variant, "version 1\nparent \"body.mesh\"\npalette palette\n");
        Assert.Equal(2, Program.Main(["planar", variant]));
    }

    // A vertex of the item's ring `ring`, index `j` round it.
    private static int Vertex(int ring, int j) => ring * TunicFixture.Around + j;

    private static void MoveVertex(string item, int vertex, Vector3 by)
    {
        var file = RigFile.Read(item);
        var positions = file.Vertices.ToArray();
        positions[vertex] += by;
        var only = new bool[positions.Length];
        only[vertex] = true;
        File.WriteAllText(item, file.Write(file.Node("bones") ?? "", file.Weights(), positions, null, only));
    }

    private static int NotPlanar(string item)
    {
        var file = RigFile.Read(item);
        return Measures.NotPlanar(file.Vertices, file.Faces)["count"]!.GetValue<int>();
    }

    [Fact]
    public void ABuildCutsWhatItBendsAndTheNextCommandTakesItAsItsOwn()
    {
        var item = tunic.Copy();
        Assert.Equal(0, NotPlanar(item));
        var sourceFaces = RigFile.Read(GarmentFiles.SourcePathFor(item)).Faces.Count;

        // A vertex moved out by hand, as the editor saves it: the build keeps it (`moved`), which
        // bends the quads round it off their plane; the build cuts them.
        var at = RigFile.Read(item).Vertices[Vertex(6, 3)];
        MoveVertex(item, Vertex(6, 3), Vector3.Normalize(new Vector3(at.X, 0, at.Z)) * 0.06f);
        Assert.True(NotPlanar(item) > 0);
        var json = TestPaths.Scratch("build.json");
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0", "--json", json]));
        var report = JsonNode.Parse(File.ReadAllText(json))!;
        var faces = (int)report["planarCut"]!["faces"]!;
        Assert.True(faces > 0);
        Assert.Equal(2 * faces, (int)report["planarCut"]!["into"]!);
        Assert.Equal(0, NotPlanar(item));
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(faces, Planar.ParseRecord(recipe.WrittenPlanar).Count);
        Assert.Equal(sourceFaces + faces, RigFile.Read(item).Faces.Count);
        Assert.Single(recipe.Moved);

        // Nothing changed by hand since: the next command finds nothing, and a build from the
        // recipe writes the same item and recipe again (from the source's faces, cut the same way).
        Assert.False(GarmentHand.Find(item, recipe, RigFile.Read(GarmentFiles.SourcePathFor(item))).Any);
        var text = File.ReadAllText(item);
        var recipeText = File.ReadAllText(GarmentFiles.RecipePathFor(item));
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(text, File.ReadAllText(item));
        Assert.Equal(recipeText, File.ReadAllText(GarmentFiles.RecipePathFor(item)));

        // The move dropped: the quads are flat again, nothing cut, the source's faces as they were.
        Assert.Equal(0, Program.Main(["garment", "unpin", item]));
        Assert.Equal(0, NotPlanar(item));
        Assert.Equal(sourceFaces, RigFile.Read(item).Faces.Count);
        Assert.Equal("", GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).WrittenPlanar);
        Assert.Equal(tunic.ItemText, File.ReadAllText(item));
    }

    [Fact]
    public void TheCheckFailsFacesOffTheirPlaneAndPlanarPutsThemRight()
    {
        var item = tunic.Copy();
        var at = RigFile.Read(item).Vertices[Vertex(4, 7)];
        MoveVertex(item, Vertex(4, 7), Vector3.Normalize(new Vector3(at.X, 0, at.Z)) * 0.06f);
        var bent = NotPlanar(item);
        Assert.True(bent > 0);

        JsonNode Check()
        {
            var json = TestPaths.Scratch("check.json");
            Program.Main(["garment", "check", item, "--clips", "none", "--json", json]);
            return JsonNode.Parse(File.ReadAllText(json))!["items"]![0]!;
        }
        var check = Check();
        Assert.Equal("fail", (string)check["restStatus"]!);
        var fault = check["faults"]!.AsArray().Single(f => (string)f!["kind"]! == "planar")!;
        Assert.Equal(bent, (int)fault["value"]!);
        Assert.Equal("MeshConvert planar tunic.mesh", (string)fault["fix"]!);

        // The fix: the faces cut in place, recorded as the tool's own (the hand's move still told).
        var before = File.ReadAllText(item);
        var recipeBefore = File.ReadAllText(GarmentFiles.RecipePathFor(item));
        Assert.Equal(0, Program.Main(["planar", item]));
        static string Settings(string recipe) => string.Join('\n', recipe.Split('\n').Where(l => !l.StartsWith("written ", StringComparison.Ordinal) && !l.StartsWith("//", StringComparison.Ordinal)));
        Assert.Equal(Settings(recipeBefore), Settings(File.ReadAllText(GarmentFiles.RecipePathFor(item))));
        Assert.Equal(0, NotPlanar(item));
        Assert.DoesNotContain(Check()["faults"]!.AsArray(), f => (string)f!["kind"]! == "planar");
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Equal(bent, Planar.ParseRecord(recipe.WrittenPlanar).Count);
        var hand = GarmentHand.Find(item, recipe, RigFile.Read(GarmentFiles.SourcePathFor(item)));
        Assert.False(hand.Topology);
        Assert.Equal(0, hand.Gradients);
        Assert.Equal(1, hand.Moved);
        // Only the bent faces' lines changed.
        var was = before.Split('\n');
        var now = File.ReadAllText(item).Split('\n');
        Assert.Equal(bent, was.Count(l => !now.Contains(l)));
        Assert.Equal(2 * bent, now.Count(l => !was.Contains(l)));

        // And the next build takes it (nothing refused; the move kept, which the fit then works
        // round, so the places round it may change), and cuts what it bends itself.
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(0, NotPlanar(item));
        Assert.Single(GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Moved);
    }

    [Fact]
    public void AnEditInPlaceCutsTheFacesItBendsOnly()
    {
        // A flat grid of 4 x 4 quads, and one quad elsewhere already off its plane.
        var v = new List<Vector3>();
        var f = new List<int[]>();
        for (var y = 0; y <= 4; y++)
            for (var x = 0; x <= 4; x++) v.Add(new Vector3(x * 0.1f, y * 0.1f, 0));
        for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++) f.Add([y * 5 + x, y * 5 + x + 1, (y + 1) * 5 + x + 1, (y + 1) * 5 + x]);
        var b = v.Count;
        v.AddRange([new(2, 0, 0), new(2.1f, 0, 0), new(2.1f, 0.1f, 0.12f), new(2, 0.1f, 0)]);
        f.Add([b, b + 1, b + 2, b + 3]);
        var path = TestPaths.Scratch("grid.mesh");
        File.WriteAllText(path, RigBench.StaticText(v, f));
        Assert.Equal(1, NotPlanarStatic(path));

        // The grid's middle vertex lifted 8 cm: its four quads bend and are cut; the old one is left.
        Assert.Equal(0, Program.Main(["move", path, "--where", "sphere 0.2 0.2 0 0.01", "--move", "0 0 0.08"]));
        var file = RigFile.Read(path);
        Assert.Equal(16 + 1 + 4, file.Faces.Count);
        Assert.Equal(1, NotPlanarStatic(path));
        Assert.Contains(file.Faces, face => face.SequenceEqual(new[] { b, b + 1, b + 2, b + 3 }));

        // `planar` takes the one left.
        Assert.Equal(0, Program.Main(["planar", path]));
        Assert.Equal(0, NotPlanarStatic(path));
    }

    private static int NotPlanarStatic(string path)
    {
        var file = RigFile.Read(path);
        return Measures.NotPlanar(file.Vertices, file.Faces)["count"]!.GetValue<int>();
    }

    [Fact]
    public void UncutPutsARecordsPiecesBackAsTheSourcesFaces()
    {
        var path = TestPaths.Scratch("uncut.mesh");
        var cut = Planar.Cut(Text, path);
        Assert.Equal("1:2 2:2", Planar.Record(cut));
        var original = RigFile.Parse(Text, path).Faces;
        Assert.Equal(Text, Planar.Uncut(cut.Text, path, Planar.Record(cut), original));
        // A record that does not match the faces: null.
        Assert.Null(Planar.Uncut(cut.Text, path, "0:2", original));
        // A cut of a cut text merges into the record by the faces as they were.
        Assert.Equal("1:2 2:3", Planar.Merge("1:2 2:2", new PlanarCut { Cut = [new PlanarFace { Face = 3, Pieces = 2 }] }));
        Assert.Equal("1:2 2:2 3:2", Planar.Merge("1:2 2:2", new PlanarCut { Cut = [new PlanarFace { Face = 5, Pieces = 2 }] }));
    }
}
