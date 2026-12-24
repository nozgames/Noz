//
//  Gradients where the texture's colour cannot tell: a character's glow rows are not handed out
//  by colour alone, and --paint gives a gradient to a place, a connected part or a colour, the
//  same on the other side with `mirror` (Paint.cs). On ASCII FBX files made here: two boxes
//  standing mirrored across x = 0 and a small one between them, each face its own colour of a
//  strip of colour cells.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class PaintTests
{
    // The picture's cells, left to right: green skin, the glow yellow of an eye, iron.
    private const int Skin = 0, Yellow = 1, Iron = 2;
    private static readonly Rgba32[] Cells = [new(0x8c, 0x9a, 0x30), new(0xff, 0xc8, 0x24), new(0x4a, 0x4c, 0x56)];
    private const string YellowHex = "#ffc824";

    private static byte[] Picture()
    {
        using var image = new Image<Rgba32>(8 * Cells.Length, 8);
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < image.Width; x++)
                image[x, y] = Cells[x / 8];
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        return png.ToArray();
    }

    // Boxes of 6 quads in the geometry's space (Z up, as an FBX's), each face on a cell.
    private sealed class Model
    {
        public readonly List<Vector3> Vertices = [];
        public readonly List<int[]> Polygons = [];
        public readonly List<int> UvIndex = [];

        // Faces in order: front (-Y), top (+Z), right (+X), back (+Y), bottom (-Z), left (-X).
        public Model Box(Vector3 centre, Vector3 half, int cell, int top = -1)
        {
            var first = Vertices.Count;
            for (var i = 0; i < 8; i++)
                Vertices.Add(centre + half * new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1));
            int[][] faces = [[0, 1, 5, 4], [4, 5, 7, 6], [1, 3, 7, 5], [3, 2, 6, 7], [0, 2, 3, 1], [0, 4, 6, 2]];
            for (var f = 0; f < 6; f++)
            {
                Polygons.Add(faces[f].Select(v => first + v).ToArray());
                for (var k = 0; k < 4; k++) UvIndex.Add((f == 1 && top >= 0 ? top : cell) * 4 + k);
            }
            return this;
        }

        public string Fbx()
        {
            var uvs = new List<Vector2>();
            for (var cell = 0; cell < Cells.Length; cell++)
            {
                var u = cell / (float)Cells.Length;
                var w = 1f / Cells.Length;
                uvs.AddRange([new(u + 0.2f * w, 0.3f), new(u + 0.8f * w, 0.3f), new(u + 0.8f * w, 0.7f), new(u + 0.2f * w, 0.7f)]);
            }
            return FbxModelTests.FbxText(Vertices, Polygons, uvs, UvIndex, "ByPolygonVertex", "-90,0,0", "100,100,100", 1, embed: true, picture: Picture());
        }
    }

    // Faces 0-5: the left box (x < 0), its top (face 1) yellow; 6-11: the right box, all skin;
    // 12-17: the small iron box between and above them.
    private const int LeftTop = 1, RightTop = 7;
    private static Model Twins() => new Model()
        .Box(new Vector3(-1, 0, 0.5f), new Vector3(0.4f, 0.4f, 0.5f), Skin, top: Yellow)
        .Box(new Vector3(1, 0, 0.5f), new Vector3(0.4f, 0.4f, 0.5f), Skin)
        .Box(new Vector3(0, 0, 1.2f), new Vector3(0.1f), Iron);

    // No smoothing (a face keeps its own colour's material), as a test of one face needs.
    private static (JsonObject Result, List<string> Gradients, ConvertOptions Options) Convert(Model model, string kind, string paint = "", params string[] hints)
    {
        var fbx = TestPaths.Scratch("twins.fbx");
        File.WriteAllText(fbx, model.Fbx());
        var o = new ConvertOptions
        {
            Fbx = fbx, Out = Path.ChangeExtension(fbx, ".mesh"), Name = "twins", Kind = kind, Height = 0.9, Rows = TestPaths.Rows, Palette = TestPaths.Palette,
            Hints = [.. hints], Median = 0, Passes = 0, MinRegion = 1, Paint = paint, Report = Path.ChangeExtension(fbx, ".json"),
        };
        var result = Converter.Run(o);
        var faces = MeshText.Read(o.Out).Groups.Single().Faces;
        Assert.Equal(model.Polygons.Count, faces.Count);
        return (result, faces.Select(f => f.Gradient).ToList(), o);
    }

    private static string N(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    private static Vector3 V(JsonNode node) => new((float)(double)node[0]!, (float)(double)node[1]!, (float)(double)node[2]!);
    private static string P(Vector3 v) => $"{N(v.X)} {N(v.Y)} {N(v.Z)}";

    [Fact]
    public void ACharactersGlowRowsNeedMoreThanAColour()
    {
        // A prop's yellow face is a lamp: glow by its colour, as ever.
        var (_, prop, _) = Convert(Twins(), "prop");
        Assert.StartsWith("glow_", prop[LeftTop]);
        Assert.Single(prop, g => g.StartsWith("glow_"));

        // A character's is not: no glow row in the match, no glow gradient on a face.
        var (result, character, _) = Convert(Twins(), "character");
        Assert.DoesNotContain(character, g => g.StartsWith("glow_"));
        Assert.DoesNotContain(result["materials"]!.AsArray(), m => Converter.IsGlowRow((string)m!["row"]!));

        // Unless the caller names the row (--materials) ...
        var (_, hinted, _) = Convert(Twins(), "character", "", "glow_yellow");
        Assert.StartsWith("glow_", hinted[LeftTop]);
        Assert.Single(hinted, g => g.StartsWith("glow_"));

        // ... or gives the gradient by rule.
        var (_, painted, _) = Convert(Twins(), "character", $"glow_eye colour {YellowHex}");
        Assert.Equal("glow_eye", painted[LeftTop]);
        Assert.Single(painted, g => g.StartsWith("glow_"));
    }

    [Fact]
    public void ThePartsAreListedWithWhatARuleNeeds()
    {
        var (result, gradients, o) = Convert(Twins(), "character");
        // Largest first, equals in the file's order: the left box, the right box, the small one.
        Assert.Equal(3, (int)result["partsTotal"]!);
        var parts = result["parts"]!.AsArray();
        Assert.Equal([6, 6, 6], parts.Select(p => (int)p!["faces"]!));
        Assert.Equal([0, 1, 2], parts.Select(p => (int)p!["index"]!));
        Assert.All(parts, p => Assert.Equal(8, (int)p!["vertices"]!));
        var (left, right, small) = (parts[0]!, parts[1]!, parts[2]!);
        // In the model as written: 0.9 m high on the floor, the boxes either side of x = 0.
        Assert.True(V(left["boundsMax"]!).X < 0 && V(right["boundsMin"]!).X > 0);
        Assert.Equal(-V(left["boundsMin"]!).X, V(right["boundsMax"]!).X, 4);
        Assert.Equal(0f, V(left["boundsMin"]!).Y, 4);
        Assert.Equal(0.9f, V(small["boundsMax"]!).Y, 4);
        Assert.True(V(small["boundsMin"]!).Y > V(left["boundsMax"]!).Y);
        // Each part's gradients, as its faces carry them.
        for (var i = 0; i < 3; i++)
        {
            var counts = parts[i]!["gradients"]!.AsObject();
            Assert.Equal(6, counts.Sum(kv => (int)kv.Value!));
            foreach (var (gradient, count) in counts)
                Assert.Equal(gradients.Skip(i * 6).Take(6).Count(g => g == gradient), (int)count!);
        }
        // And `at`: a point `part x y z` finds the part by, on it.
        var mesh = Fbx.FbxModel.Load(o.Fbx).Mesh;
        var written = MeshText.Read(o.Out).Vertices;
        var (_, partOf) = Paint.Parts(mesh, written);
        for (var i = 0; i < 3; i++)
        {
            var at = V(parts[i]!["at"]!);
            Assert.Equal(i, Paint.NearestPart(mesh, written, partOf, at));
            Assert.True(Vector3.Min(at, V(parts[i]!["boundsMin"]!)) == V(parts[i]!["boundsMin"]!) && Vector3.Max(at, V(parts[i]!["boundsMax"]!)) == V(parts[i]!["boundsMax"]!));
        }
    }

    [Fact]
    public void RulesTakePlacesAndPartsALaterOneOverAnEarlierOne()
    {
        var parts = Convert(Twins(), "character").Result["parts"]!.AsArray();
        var (left, small) = (parts[0]!, parts[2]!);
        var top = V(left["boundsMax"]!).Y;
        var pad = new Vector3(0.01f);
        var smallCentre = (V(small["boundsMin"]!) + V(small["boundsMax"]!)) * 0.5f;
        var leftHalf = (V(left["boundsMin"]!) + V(left["boundsMax"]!)) * 0.5f;
        string[] rules =
        [
            "cloth_khaki all",
            $"leather_brown part {P(V(left["at"]!))} mirror",
            $"bone_ivory part {P(V(small["at"]!))}",
            $"metal_brass above {N(top - 0.01f)} below {N(top + 0.01f)}",
            $"metal_iron whole box {P(V(small["boundsMin"]!) - pad)} {P(V(small["boundsMax"]!) + pad)}",
            $"skin_olive whole box {P(V(left["boundsMin"]!) - pad)} {P(leftHalf)}",
            $"cloth_drab sphere {P(smallCentre)} 0.1",
            $"skin_green box {P(V(left["boundsMin"]!) - pad)} {P(V(left["boundsMax"]!) + pad)}",
        ];
        var (result, gradients, _) = Convert(Twins(), "character", string.Join("; ", rules));

        var report = result["paint"]!.AsArray();
        Assert.Equal(rules, report.Select(r => (string)r!["rule"]!));
        Assert.Equal([18, 12, 6, 2, 6, 0, 6, 6], report.Select(r => (int)r!["faces"]!));
        // all: every face, whatever the colour match gave them
        Assert.Equal(18, report[0]!["was"]!.AsObject().Sum(kv => (int)kv.Value!));
        // a part by a point on it, and with mirror the part at the mirrored point too
        Assert.Equal(6, (int)report[1]!["mirrored"]!);
        Assert.Equal([0, 1], report[1]!["parts"]!.AsArray().Select(p => (int)p!));
        Assert.Equal(12, (int)report[1]!["was"]!["cloth_khaki"]!);
        Assert.Equal([2], report[2]!["parts"]!.AsArray().Select(p => (int)p!));
        // between two heights: the two boxes' tops (a face is where its centre is)
        Assert.Equal(2, (int)report[3]!["was"]!["leather_brown"]!);
        // whole: the parts that lie wholly inside the box (the small one; half the left box is none)
        Assert.Equal([2], report[4]!["parts"]!.AsArray().Select(p => (int)p!));
        Assert.Equal(6, (int)report[4]!["was"]!["bone_ivory"]!);
        Assert.Null(report[5]!["parts"]);
        Assert.Equal(6, (int)report[6]!["was"]!["metal_iron"]!);
        // a box without `whole`: the faces inside it, of whatever part
        Assert.Equal(5, (int)report[7]!["was"]!["leather_brown"]!);
        Assert.Equal(1, (int)report[7]!["was"]!["metal_brass"]!);

        for (var f = 0; f < 18; f++)
            Assert.Equal(f < 6 ? "skin_green" : f == RightTop ? "metal_brass" : f < 12 ? "leather_brown" : "cloth_drab", gradients[f]);
        // The parts list is of the model as the rules left it.
        Assert.Equal(6, (int)result["parts"]![0]!["gradients"]!["skin_green"]!);
        Assert.Equal(5, (int)result["parts"]![1]!["gradients"]!["leather_brown"]!);
        Assert.Equal(6, (int)result["parts"]![2]!["gradients"]!["cloth_drab"]!);

        // `part` takes the part nearest its point, and says how far that is: nothing for a part's
        // own point, and for numbers written for a model of another size the distance (the log
        // warns past Paint.PartReach of the model's size).
        Assert.Equal(0, (double)report[1]!["partDistance"]!, 3);
        Assert.Null(report[3]!["partDistance"]);
        var above = V(small["boundsMax"]!) + new Vector3(0, 2, 0);
        (result, gradients, _) = Convert(Twins(), "character", $"bone_ivory part {P(above)}");
        Assert.Equal([2], result["paint"]![0]!["parts"]!.AsArray().Select(p => (int)p!));
        Assert.Equal(2, (double)result["paint"]![0]!["partDistance"]!, 3);
        Assert.Equal(6, gradients.Skip(12).Count(g => g == "bone_ivory"));
    }

    [Fact]
    public void MirrorMakesAPickByColourSymmetric()
    {
        var parts = Convert(Twins(), "character").Result["parts"]!.AsArray();
        var top = V(parts[0]!["boundsMax"]!).Y;
        var tops = $"above {N(top - 0.01f)} below {N(top + 0.01f)}";

        // The texture has the yellow on the left box's top only: by colour, that face alone.
        var (result, gradients, o) = Convert(Twins(), "character", $"glow_eye {tops} colour {YellowHex}");
        Assert.Equal(1, (int)result["paint"]![0]!["faces"]!);
        Assert.Equal(YellowHex, (string)result["paint"]![0]!["clusters"]![0]!);
        Assert.Equal("glow_eye", gradients[LeftTop]);
        Assert.NotEqual("glow_eye", gradients[RightTop]);

        // With mirror the right box's top too: its twin across x = 0 is of the colour.
        (result, gradients, _) = Convert(Twins(), "character", $"glow_eye {tops} colour {YellowHex} mirror");
        Assert.Equal(2, (int)result["paint"]![0]!["faces"]!);
        Assert.Equal(1, (int)result["paint"]![0]!["mirrored"]!);
        Assert.Equal("glow_eye", gradients[LeftTop]);
        Assert.Equal("glow_eye", gradients[RightTop]);
        Assert.Equal(2, gradients.Count(g => g == "glow_eye"));

        // A place mirrored: a box about the left box alone, and with mirror the right one as well.
        var (lo, hi) = (V(parts[0]!["boundsMin"]!) - new Vector3(0.01f), V(parts[0]!["boundsMax"]!) + new Vector3(0.01f));
        (result, gradients, _) = Convert(Twins(), "character", $"bone_ivory box {P(lo)} {P(hi)} mirror");
        Assert.Equal(12, (int)result["paint"]![0]!["faces"]!);
        Assert.Equal(6, (int)result["paint"]![0]!["mirrored"]!);
        Assert.Equal(12, gradients.Take(12).Count(g => g == "bone_ivory"));

        // The twins themselves: a face of the left box and the same face of the right one; a face
        // across the mirror plane (the small box's top) is its own.
        var twin = Paint.Twins(Fbx.FbxModel.Load(o.Fbx).Mesh, MeshText.Read(o.Out).Vertices);
        Assert.Equal(RightTop, twin[LeftTop]);
        Assert.Equal(LeftTop, twin[RightTop]);
        Assert.Equal(13, twin[13]);
        for (var f = 0; f < 18; f++) Assert.True(twin[f] >= 0 && twin[twin[f]] == f);
    }

    [Fact]
    public void ARuleThatCannotBeReadIsRefused()
    {
        var palette = Palette.Load(TestPaths.Palette);
        var rows = PaletteRows.Load(TestPaths.Rows);
        string Refused(string rule) => Assert.Throws<ArgumentException>(() => Paint.Parse(rule, palette, rows)).Message;

        // A row of the colour match is not a gradient: the message says which gradient it has.
        Assert.Contains("leather_brown", Refused("leather part 0 0 0"));
        Assert.Contains("no gradient", Refused("no_such_gradient all"));
        Assert.Contains("sphere takes 4", Refused("bone_ivory sphere 0 1 2"));
        Assert.Contains("not one", Refused("bone_ivory box 0 0 0 1 1 x"));
        Assert.Contains("near", Refused("bone_ivory near 0 0 0"));
        Assert.Contains("whole needs", Refused("bone_ivory whole"));
        Assert.Contains("#rrggbb", Refused("bone_ivory colour yellow"));
        Assert.Contains("#rrggbb", Refused("bone_ivory colour #ffc8"));
        Assert.Contains("which faces", Refused("bone_ivory mirror"));
        Assert.Contains("no rule", Refused(" ; "));

        var rules = Paint.Parse("bone_ivory part 0.1 1 -0.2 mirror; glow_eye box 1 2 3 0 0 0 colour #FFC824 #ad960c", palette, rows);
        Assert.Equal(2, rules.Count);
        Assert.True(rules[0].Mirror && rules[0].Part == new Vector3(0.1f, 1, -0.2f));
        Assert.Equal([0f, 0, 0, 1, 2, 3], rules[1].Shapes.Single().N);
        Assert.Equal(["#ffc824", "#ad960c"], rules[1].Colours);
    }

    [Fact]
    public void RulesFromAFileBesideTheModel()
    {
        var fbx = TestPaths.Scratch("twins.fbx");
        File.WriteAllText(fbx, Twins().Fbx());
        var rules = Path.ChangeExtension(fbx, ".paint");
        File.WriteAllText(rules, "// the twins' gradients\ncloth_khaki all   // everything first\n\nglow_eye colour " + YellowHex + " mirror\n");
        var mesh = Path.ChangeExtension(fbx, ".mesh");
        string[] args = ["fbx", fbx, mesh, "--name", "twins", "--kind", "character", "--height", "0.9", "--median", "0", "--passes", "0", "--min-region", "1"];
        Assert.Equal(0, Program.Main([.. args, "--paint", "@" + rules]));
        var gradients = MeshText.Read(mesh).Groups.Single().Faces.Select(f => f.Gradient).ToList();
        for (var f = 0; f < 18; f++) Assert.Equal(f is LeftTop or RightTop ? "glow_eye" : "cloth_khaki", gradients[f]);

        // A file that is not there, a rule that cannot be read: an error, nothing written over.
        var before = File.ReadAllText(mesh);
        Assert.Equal(2, Program.Main([.. args, "--paint", "@" + rules + ".missing"]));
        Assert.Equal(2, Program.Main([.. args, "--paint", "cloth_khaki everywhere"]));
        Assert.Equal(before, File.ReadAllText(mesh));
    }

    [Fact]
    public void AGlbsReportIsAsItWasWithoutRules()
    {
        // The parts and the rules' takes are in a report only when the model has polygons or
        // rules were given: a prop from a GLB converts to what it did, byte for byte.
        var glb = new TestGlb().AddBox(new Vector3(0, 0.5f, 0), new Vector3(0.5f)).Save("box.glb");
        ConvertOptions Options(string paint) => new()
        {
            Glb = glb, Out = Path.ChangeExtension(glb, ".mesh"), Name = "box", Kind = "prop", Height = 0.8, Rows = TestPaths.Rows, Palette = TestPaths.Palette,
            Hints = ["wood", "metal_dark"], Median = 0, Paint = paint,
        };
        var plain = Converter.Run(Options(""));
        Assert.Null(plain["parts"]);
        Assert.Null(plain["partsTotal"]);
        Assert.Null(plain["paint"]);
        Assert.Null(plain["planarCut"]);
        Assert.Null(plain["nonPlanar"]);
        var before = File.ReadAllText(Path.ChangeExtension(glb, ".mesh"));
        Assert.Contains("wood_brown", before);

        // With a rule it has both, and the rule's gradient.
        var painted = Converter.Run(Options("metal_brass all"));
        Assert.Equal(12, (int)painted["paint"]![0]!["faces"]!);
        Assert.NotNull(painted["parts"]);
        var faces = MeshText.Read(Path.ChangeExtension(glb, ".mesh")).Groups.Single().Faces;
        Assert.All(faces, f => Assert.Equal("metal_brass", f.Gradient));
    }
}
