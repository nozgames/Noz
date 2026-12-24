//
//  The item tools: --cut (caps, spikes, places; the openings and the warnings), render --sheet,
//  picture-box (an item's box on the body from its pictures), front-check and --view (which side
//  of a one-picture model its picture shows, turned to the side of the character it showed). On
//  meshes and pictures made here: a tube closed at one end by a fan, a ring sheet with a cone on
//  its hole, rectangles on a grey canvas, an L of two boxes.
//

using System.Numerics;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class ItemToolsTests
{
    private const int Sides = 12;

    // A mesh of polygons, each wound so its normal agrees with `outward` at its centre.
    private sealed class Builder
    {
        public readonly List<Vector3> Vertices = [];
        public readonly List<int[]> Faces = [];

        public int Add(Vector3 v)
        {
            Vertices.Add(v);
            return Vertices.Count - 1;
        }

        public void Face(Func<Vector3, Vector3> outward, params int[] corners)
        {
            var n = Vector3.Zero;
            for (var k = 1; k + 1 < corners.Length; k++)
                n += Vector3.Cross(Vertices[corners[k]] - Vertices[corners[0]], Vertices[corners[k + 1]] - Vertices[corners[0]]);
            var centre = corners.Aggregate(Vector3.Zero, (s, c) => s + Vertices[c]) / corners.Length;
            Faces.Add(Vector3.Dot(n, outward(centre)) >= 0 ? corners : [corners[0], .. corners[1..].Reverse()]);
        }

        public PolyMesh Mesh()
        {
            var mesh = new PolyMesh();
            mesh.Positions.AddRange(Vertices);
            foreach (var f in Faces) mesh.AddFace(f, new Vector2[f.Length], 0);
            return mesh;
        }

        // In an FBX as a generator writes one: the geometry Z up under a node turned -90 about X.
        public string Fbx() => FbxModelTests.FbxText(Vertices.Select(v => new Vector3(v.X, -v.Z, v.Y)).ToList(), Faces,
            [new(0.25f, 0.25f), new(0.75f, 0.25f), new(0.75f, 0.75f), new(0.25f, 0.75f)],
            Faces.SelectMany(f => f.Select((_, k) => k % 4)).ToList(), "ByPolygonVertex", "-90,0,0", "100,100,100", 1, embed: true);
    }

    private static int[] Ring(Builder b, float y, float r) =>
        Enumerable.Range(0, Sides).Select(i => b.Add(new Vector3(r * MathF.Cos(i * MathF.Tau / Sides), y, r * MathF.Sin(i * MathF.Tau / Sides)))).ToArray();

    // A tube 0.3 high, radius 0.1, of three bands of quads; its bottom closed by a flat fan about
    // its centre (a generator's cap), its top open.
    private static Builder Tube()
    {
        var b = new Builder();
        var rings = new[] { 0f, 0.1f, 0.2f, 0.3f }.Select(y => Ring(b, y, 0.1f)).ToArray();
        Vector3 Out(Vector3 c) => new(c.X, 0, c.Z);
        for (var k = 0; k + 1 < rings.Length; k++)
            for (var i = 0; i < Sides; i++)
                b.Face(Out, rings[k][i], rings[k][(i + 1) % Sides], rings[k + 1][(i + 1) % Sides], rings[k + 1][i]);
        var apex = b.Add(Vector3.Zero);
        for (var i = 0; i < Sides; i++) b.Face(_ => -Vector3.UnitY, apex, rings[0][i], rings[0][(i + 1) % Sides]);
        return b;
    }

    // A flat ring (y = 0, radius 0.05 to 0.3) with a cone 0.25 high standing on its hole.
    private static Builder SheetWithSpike()
    {
        var b = new Builder();
        var rings = new[] { 0.05f, 0.15f, 0.3f }.Select(r => Ring(b, 0, r)).ToArray();
        for (var k = 0; k + 1 < rings.Length; k++)
            for (var i = 0; i < Sides; i++)
                b.Face(_ => Vector3.UnitY, rings[k][i], rings[k][(i + 1) % Sides], rings[k + 1][(i + 1) % Sides], rings[k + 1][i]);
        var tip = b.Add(new Vector3(0, 0.25f, 0));
        for (var i = 0; i < Sides; i++) b.Face(c => new Vector3(c.X, 0.1f, c.Z), tip, rings[0][i], rings[0][(i + 1) % Sides]);
        return b;
    }

    private static (List<MeshLoop> Loops, List<MeshFan> Fans, List<MeshPart> Parts, int[] PartOf) Analyse(PolyMesh mesh)
    {
        var (parts, partOf) = Paint.Parts(mesh, mesh.Positions);
        return (Cut.Loops(mesh, mesh.Positions, null, out _), Cut.Fans(mesh, mesh.Positions, partOf), parts, partOf);
    }

    private static (bool[] Remove, JsonArray Report, List<string> Warnings) Select(PolyMesh mesh, string rules)
    {
        var (_, fans, parts, partOf) = Analyse(mesh);
        var warnings = new List<string>();
        var (remove, report) = Cut.Select(Cut.Parse(rules), mesh, mesh.Positions, parts, partOf, fans, null, [], _ => { }, warnings);
        return (remove, report, warnings);
    }

    [Fact]
    public void ATubesCapIsFoundAndItsOpeningListed()
    {
        var mesh = Tube().Mesh();
        var (loops, fans, _, _) = Analyse(mesh);
        // The open top: an opening (its wall looks across its axis), opening up.
        var top = Assert.Single(loops);
        Assert.Equal("opening", top.Kind);
        Assert.Equal(Sides, top.Vertices.Count);
        Assert.Equal(0.3f, top.Centre.Y, 3);
        Assert.Equal(0.1f, top.Radius, 3);
        Assert.True(top.Normal.Y > 0.99f, $"{top.Normal}");
        Assert.True(top.Facing < 0.1f);
        // The bottom fan: a cap, flat, facing down, at the tube's end.
        var cap = Assert.Single(fans);
        Assert.Equal("cap", cap.Kind);
        Assert.True(cap.Closed);
        Assert.Equal(Sides, cap.Faces.Count);
        Assert.Equal(0f, cap.Centre.Y, 3);
        Assert.True(cap.Normal.Y < -0.99f);
        Assert.Equal(0f, cap.Height, 3);
    }

    [Fact]
    public void CutCapsOpensTheTubeWithoutAWarning()
    {
        var mesh = Tube().Mesh();
        var (remove, report, warnings) = Select(mesh, "caps");
        Assert.Equal(Sides, remove.Count(r => r));
        Assert.Equal(Sides, (int)report[0]!["faces"]!);
        Assert.Empty(warnings);
        Assert.Equal(1, Cut.RemoveFaces(mesh, remove));          // the apex
        var (loops, fans, _, _) = Analyse(mesh);
        Assert.Equal(2, loops.Count);
        Assert.All(loops, l => Assert.Equal("opening", l.Kind));
        Assert.Empty(fans);
        // A cap picked by place: only one inside the shape.
        Assert.Equal(Sides, Select(Tube().Mesh(), "caps below 0.05").Remove.Count(r => r));
        Assert.Equal(0, Select(Tube().Mesh(), "caps above 0.05").Remove.Count(r => r));
    }

    [Fact]
    public void AHoleInASurfaceIsWarnedAboutUnlessAsked()
    {
        // One quad of the middle band: a gap in the wall, not an opening.
        var (remove, _, warnings) = Select(Tube().Mesh(), "sphere 0.1 0.15 0.03 0.03");
        Assert.Equal(1, remove.Count(r => r));
        Assert.Contains(warnings, w => w.Contains("hole in a surface"));
        Assert.Empty(Select(Tube().Mesh(), "sphere 0.1 0.15 0.03 0.03 hole").Warnings);
        // A rule that takes nothing.
        Assert.Contains(Select(Tube().Mesh(), "sphere 5 5 5 0.1").Warnings, w => w.Contains("took no face"));
    }

    [Fact]
    public void ASpikeIsFoundAndItsHoleWarnedAbout()
    {
        var mesh = SheetWithSpike().Mesh();
        var (loops, fans, _, _) = Analyse(mesh);
        // The sheet's outer edge: open, its faces look along its axis (a sheet's rim, not a tube's).
        Assert.Equal("hole", Assert.Single(loops).Kind);
        var spike = Assert.Single(fans);
        Assert.Equal("spike", spike.Kind);
        Assert.Equal(0.25f, spike.Height, 3);
        Assert.Equal(0.25f, spike.Tip.Y, 3);
        // Cut, it leaves its base open in the sheet: warned, unless the rule says `hole`.
        var (remove, _, warnings) = Select(mesh, "spikes");
        Assert.Equal(Sides, remove.Count(r => r));
        Assert.Contains(warnings, w => w.Contains("hole in a surface"));
        Assert.Empty(Select(SheetWithSpike().Mesh(), "spikes hole").Warnings);
    }

    [Fact]
    public void CutRulesAreReadAndRefused()
    {
        var rules = Cut.Parse("caps; spikes sphere 0 1 0 0.2 mirror; box 0 0 0 1 1 1 hole; part 0.1 0.2 0.3 colour #ffffff");
        Assert.Equal(4, rules.Count);
        Assert.True(rules[0].Caps && !rules[0].Spikes);
        Assert.True(rules[1].Spikes && rules[1].What.Mirror && rules[1].What.Shapes.Single().Kind == "sphere");
        Assert.True(rules[2].Hole);
        Assert.Equal(["#ffffff"], rules[3].What.Colours);
        Assert.Throws<ArgumentException>(() => Cut.Parse("caps colour #ffffff"));
        Assert.Throws<ArgumentException>(() => Cut.Parse("everything"));
        Assert.Throws<ArgumentException>(() => Cut.Parse("hole"));
    }

    [Fact]
    public void TheConversionCutsBeforeItPlacesAndReportsBeforeAndAfter()
    {
        var fbx = TestPaths.Scratch("tube.fbx");
        File.WriteAllText(fbx, Tube().Fbx());
        var mesh = Path.ChangeExtension(fbx, ".mesh");
        var report = Path.ChangeExtension(fbx, ".json");
        var rules = Path.ChangeExtension(fbx, ".cut");
        File.WriteAllText(rules, "// the generator's cap\ncaps\n");
        Assert.Equal(0, Program.Main(["fbx", fbx, mesh, "--height", "0.6", "--cut", "@" + rules, "--report", report]));
        var json = JsonNode.Parse(File.ReadAllText(report))!;
        var cut = json["cut"]!;
        // Before: the cap in the model placed as without the cut (0.6 m high: the cap at the floor).
        var cap = cut["before"]!["fans"]!.AsArray().Single()!;
        Assert.Equal("cap", (string)cap["kind"]!);
        Assert.Equal(0.0, (double)cap["at"]![1]!, 3);
        Assert.Single(cut["before"]!["loops"]!.AsArray());
        Assert.Equal(Sides, (int)cut["faces"]!["cut"]!);
        Assert.Equal(1, (int)cut["vertices"]!["dropped"]!);
        // After: two openings, and the model as written still 0.6 m high.
        Assert.Equal(2, cut["after"]!["loops"]!.AsArray().Count);
        Assert.Empty(cut["warnings"]!.AsArray());
        Assert.Equal(0.6, (double)json["boundsMax"]![1]!, 3);
        Assert.Equal(3 * Sides, MeshText.Read(mesh).Groups.Single().Faces.Count);
        // Without --cut: the openings and caps are still listed, nothing taken.
        Assert.Equal(0, Program.Main(["fbx", fbx, mesh, "--report", report]));
        json = JsonNode.Parse(File.ReadAllText(report))!;
        Assert.Single(json["cut"]!["before"]!["fans"]!.AsArray());
        Assert.Null(json["cut"]!["after"]);
        Assert.Equal(4 * Sides, MeshText.Read(mesh).Groups.Single().Faces.Count);
        // A cut of every face is refused.
        Assert.Equal(2, Program.Main(["fbx", fbx, mesh, "--cut", "all"]));
    }

    [Fact]
    public void ASheetHasARowAModelAndATileAView()
    {
        var fbx = TestPaths.Scratch("tube.fbx");
        File.WriteAllText(fbx, Tube().Fbx());
        var a = Path.ChangeExtension(fbx, ".mesh");
        var b = Path.Combine(Path.GetDirectoryName(fbx)!, "cut.mesh");
        Assert.Equal(0, Program.Main(["fbx", fbx, a]));
        Assert.Equal(0, Program.Main(["fbx", fbx, b, "--cut", "caps"]));
        var sheet = Path.Combine(Path.GetDirectoryName(fbx)!, "sheet.png");
        var result = Render.Sheet([a, b], ["before", "after"], sheet, 64, ["clay", "wire"], ["a", "d", "t"], TestPaths.Palette, Path.Combine(Path.GetDirectoryName(fbx)!, "tile"));
        using var image = Image.Load<Rgba32>(sheet);
        // Three views across, two models x two modes down, 4 px between, 30 for the title.
        Assert.Equal(3 * (64 + 4) + 4, image.Width);
        Assert.Equal(30 + 4 * (64 + 4), image.Height);
        Assert.Equal(4, result["rows"]!.AsArray().Count);
        Assert.Equal("after", (string)result["rows"]![3]!["label"]!);
        Assert.Equal(12, result["tiles"]!.AsArray().Count);
        Assert.All(result["tiles"]!.AsArray(), t => Assert.True(File.Exists((string)t!)));
        Assert.Equal(Path.GetFullPath(sheet), (string)result["sheet"]!);
        // The command: a model's tiles still work alone, and --sheet takes several.
        Assert.Equal(0, Program.Main(["render", a, Path.Combine(Path.GetDirectoryName(fbx)!, "alone"), "--size", "32", "--views", "d"]));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(fbx)!, "alone_clay_d.png")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(fbx)!, "alone_clay_a.png")));
        Assert.Equal(0, Program.Main(["render", a, b, "--sheet", sheet, "--size", "48", "--modes", "textured"]));
        Assert.Equal(2, Program.Main(["render", a, b, "--sheet", sheet, "--labels", "one"]));
        Assert.Equal(2, Program.Main(["render", a, b, "--sheet", sheet, "--views", "q"]));
    }

    // A canvas 200 x 400 on grey; rectangles (x0, y0, x1, y1: pixel edges) in a colour.
    private static string Picture(string name, params (int X0, int Y0, int X1, int Y1)[] boxes)
    {
        using var image = new Image<Rgb24>(200, 400, new Rgb24(170, 170, 168));
        foreach (var (x0, y0, x1, y1) in boxes)
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++) image[x, y] = new Rgb24(140, 80, 30);
        var path = TestPaths.Scratch(name);
        image.SaveAsPng(path);
        return path;
    }

    [Fact]
    public void PictureBoxPlacesTheItemOnTheBody()
    {
        // The body 300 px high (50 .. 350), its box 60 .. 140 across: its centre line at x 100.
        // 1.2 m: 4 mm a pixel. A speck far off is left out.
        var body = Picture("body.png", (60, 50, 140, 350));
        var item = Picture("item.png", (90, 100, 130, 150), (20, 380, 22, 382));
        var result = PictureBox.Run(1.2, [("front", item, body), ("left", item, body), ("back", item, body)], 40, null, null, _ => { });
        var front = result["views"]!["front"]!;
        Assert.Equal(300, (int)front["bodyPixels"]!["height"]!);
        Assert.Equal(50, (int)front["itemPixels"]!["height"]!);
        Assert.Equal(1, (int)front["specks"]!["item"]!);
        Assert.Equal(0.8, (double)front["bottom"]!, 4);
        Assert.Equal(1.0, (double)front["top"]!, 4);
        // Front: the picture's right is the character's left (+X); back: its right is -X; a view
        // of the left side: the picture's left is the front (+Z).
        Assert.Equal(-0.04, (double)front["min"]!, 4);
        Assert.Equal(0.12, (double)front["max"]!, 4);
        Assert.Equal(-0.12, (double)result["views"]!["back"]!["min"]!, 4);
        Assert.Equal(0.04, (double)result["views"]!["back"]!["max"]!, 4);
        Assert.Equal(-0.12, (double)result["views"]!["left"]!["min"]!, 4);
        Assert.Equal(0.04, (double)result["views"]!["left"]!["max"]!, 4);
        Assert.Equal(0.2, (double)result["convertHeight"]!, 4);
        // The box: X from front and back (they disagree: a note), Z from the side.
        Assert.Equal([-0.08, 0.8, -0.12], result["box"]!["min"]!.AsArray().Select(n => (double)n!));
        Assert.Equal([0.08, 1.0, 0.04], result["box"]!["max"]!.AsArray().Select(n => (double)n!));
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("disagree on x"));
        Assert.Equal([0.0, 0.8, -0.04], result["offset"]!.AsArray().Select(n => (double)n!));
        // One view: no box, and a canvas of another size is refused.
        Assert.Null(PictureBox.Run(1.2, [("front", item, body)], 40, null, null, _ => { })["box"]);
        using (var other = new Image<Rgb24>(100, 100, new Rgb24(170, 170, 168))) other.SaveAsPng(Path.ChangeExtension(item, ".small.png"));
        Assert.Throws<ArgumentException>(() => PictureBox.Run(1.2, [("front", Path.ChangeExtension(item, ".small.png"), body)], 40, null, null, _ => { }));
        Assert.Equal(0, Program.Main(["picture-box", "--height", "1.2", "--front", $"{item},{body}", "--png", Path.ChangeExtension(item, ".check.png")]));
        Assert.True(File.Exists(Path.ChangeExtension(item, ".check.png")));
        Assert.Equal(2, Program.Main(["picture-box", "--front", $"{item},{body}"]));
    }

    // An L in the file: a post 1 m high and an arm along the file's +x at its top, 0.2 thick.
    private static Builder Ell()
    {
        var b = new Builder();
        void Box(Vector3 lo, Vector3 hi)
        {
            var c = (lo + hi) / 2;
            var v = Enumerable.Range(0, 8).Select(i => b.Add(new Vector3((i & 1) != 0 ? hi.X : lo.X, (i & 2) != 0 ? hi.Y : lo.Y, (i & 4) != 0 ? hi.Z : lo.Z))).ToArray();
            int[][] faces = [[0, 1, 3, 2], [4, 5, 7, 6], [0, 1, 5, 4], [2, 3, 7, 6], [0, 2, 6, 4], [1, 3, 7, 5]];
            foreach (var f in faces) b.Face(p => p - c, f.Select(k => v[k]).ToArray());
        }
        Box(new Vector3(0, 0, 0), new Vector3(0.2f, 1, 0.2f));
        Box(new Vector3(0.2f, 0.8f, 0), new Vector3(0.6f, 1, 0.2f));
        return b;
    }

    [Fact]
    public void FrontCheckFindsTheSideThePictureShows()
    {
        var fbx = TestPaths.Scratch("ell.fbx");
        File.WriteAllText(fbx, Ell().Fbx());
        // Seen from the file's +z (the picture's right +X): the arm to the right. 100 px a metre.
        var arm = Picture("arm_right.png", (40, 100, 60, 200), (60, 100, 100, 120));
        var result = FrontCheck.Run(fbx, [("front", arm)], 40, null, _ => { });
        Assert.Equal("+z", (string)result["front"]!);
        Assert.True((double)result["overlap"]! > 0.95);
        Assert.False((bool)result["mirrorAmbiguous"]!);
        // The arm to the left: the picture looks at the file's -z side.
        var left = Picture("arm_left.png", (140, 100, 160, 200), (100, 100, 140, 120));
        Assert.Equal("-z", (string)FrontCheck.Run(fbx, [("front", left)], 40, null, _ => { })["front"]!);
        // The first picture as the character's left side: its front is 90 degrees back from it.
        var side = FrontCheck.Run(fbx, [("left", arm)], 40, null, _ => { });
        Assert.Equal("-x", (string)side["front"]!);
        Assert.Equal("--front +z --view left", (string)side["withView"]!);
        // Turned 30 degrees about the vertical: the angle itself.
        var b = Ell();
        for (var i = 0; i < b.Vertices.Count; i++) b.Vertices[i] = Converter.TurnAngle(b.Vertices[i], -30);
        var turned = TestPaths.Scratch("turned.fbx");
        File.WriteAllText(turned, b.Fbx());
        var t = FrontCheck.Run(turned, [("front", arm)], 40, null, _ => { });
        Assert.Equal("30", (string)t["front"]!);
        Assert.Equal(30, (double)t["offAngle"]!);
    }

    [Fact]
    public void ViewTurnsThePicturedSideToWhereItIsOnTheCharacter()
    {
        // --front turns the file's front to +Z; an angle is the side that far from +z toward +x.
        var p = new Vector3(1, 2, 3);
        Assert.Equal(Converter.TurnFront(p, "+x"), Converter.TurnAngle(p, 90));
        Assert.True(Vector3.Distance(Converter.TurnFront(p, "-z"), Converter.TurnAngle(p, 180)) < 1e-5f);
        Assert.True(Vector3.Distance(Converter.TurnFront(p, "-x"), Converter.TurnAngle(p, 270)) < 1e-5f);
        Assert.Equal(new Vector3(0, 0, 1), Converter.TurnFront(Vector3.UnitX, "+x"));
        // --view: the picture's side (+Z after --front) to the character's left (+X), back (-Z), right (-X).
        Assert.Equal(Vector3.UnitX, Converter.TurnToView(Vector3.UnitZ, "left"));
        Assert.Equal(-Vector3.UnitZ, Converter.TurnToView(Vector3.UnitZ, "back"));
        Assert.Equal(-Vector3.UnitX, Converter.TurnToView(Vector3.UnitZ, "right"));
        // The picture's left in a view of the left side is the character's front.
        Assert.Equal(Vector3.UnitZ, Converter.TurnToView(-Vector3.UnitX, "left"));

        // The L converted: from its +x side drawn as the character's left, the arm (the file's +x)
        // ends up at +X... with --front +x --view left the same as no turn at all.
        var fbx = TestPaths.Scratch("ell.fbx");
        File.WriteAllText(fbx, Ell().Fbx());
        var a = Path.ChangeExtension(fbx, ".a.mesh");
        var b = Path.ChangeExtension(fbx, ".b.mesh");
        Assert.Equal(0, Program.Main(["fbx", fbx, a, "--front", "+x", "--view", "left"]));
        Assert.Equal(0, Program.Main(["fbx", fbx, b]));
        Assert.Equal(MeshText.Read(b).Vertices, MeshText.Read(a).Vertices);
        // And with --front +x alone the arm points at the front (+Z).
        Assert.Equal(0, Program.Main(["fbx", fbx, a, "--front", "+x"]));
        var vertices = MeshText.Read(a).Vertices;
        Assert.True(vertices.Max(v => v.Z) > 0.25f && vertices.Max(v => v.X) < 0.15f);
        Assert.Equal(0, Program.Main(["fbx", fbx, a, "--front", "45"]));
        Assert.Equal(2, Program.Main(["fbx", fbx, a, "--view", "up"]));
    }

    // A channel (the outer half of a tube's section, radius r) bent round `degrees` of a circle of radius R in y = 0.
    private static Builder Channel(float R, float r, float degrees, int along = 40, int around = 6)
    {
        var b = new Builder();
        var rows = new List<int[]>();
        for (var i = 0; i <= along; i++)
        {
            var t = degrees * MathF.PI / 180 * i / along;
            var outward = new Vector3(MathF.Cos(t), 0, MathF.Sin(t));
            rows.Add(Enumerable.Range(0, around + 1).Select(j =>
            {
                var a = -MathF.PI / 2 + MathF.PI * j / around;
                return b.Add(outward * (R + r * MathF.Cos(a)) + Vector3.UnitY * (r * MathF.Sin(a)));
            }).ToArray());
        }
        for (var i = 0; i < along; i++)
            for (var j = 0; j < around; j++)
                b.Face(c => new Vector3(c.X, 0, c.Z), rows[i][j], rows[i][j + 1], rows[i + 1][j + 1], rows[i + 1][j]);
        return b;
    }

    [Fact]
    public void EachLoopSaysItsPartAndWhetherItIsASlitAnEndOrAGap()
    {
        // A channel bent round 300 degrees (a C), a flat sheet beside it, the tube (its open top an end).
        var b = Channel(0.2f, 0.02f, 300);
        var sheet = new[] { new Vector3(0.6f, 0, 0), new Vector3(0.8f, 0, 0), new Vector3(0.8f, 0, 0.2f), new Vector3(0.6f, 0, 0.2f) }.Select(b.Add).ToArray();
        b.Face(_ => Vector3.UnitY, sheet);
        var tube = Tube();
        var start = b.Vertices.Count;
        foreach (var v in tube.Vertices) b.Add(v + new Vector3(0, 0, 0.8f));
        foreach (var f in tube.Faces) b.Faces.Add(f.Select(c => c + start).ToArray());
        var mesh = b.Mesh();
        var (loops, fans, _, partOf) = Analyse(mesh);
        var report = Cut.Describe("openings", loops, fans, _ => { }, mesh, mesh.Positions, partOf);
        var entries = report["loops"]!.AsArray().Select(l => l!).ToList();
        var slit = Assert.Single(entries, l => (string)l["opening"]! == "slit");
        Assert.Equal("C", (string)slit["partShape"]!);
        Assert.InRange((double)slit["gapMm"]!, 150, 230);
        Assert.Single(entries, l => (string)l["opening"]! == "sheet edge");
        var end = Assert.Single(entries, l => (string)l["opening"]! is "end" or "small part");
        Assert.NotEqual((int)slit["part"]!, (int)end["part"]!);
    }

    [Fact]
    public void APictureBoxLeavesOutAViewThatShowsOnlyPartOfTheItemAndSkipsOneByName()
    {
        var body = Picture("pbody.png", (60, 50, 140, 350));
        var item = Picture("pitem.png", (90, 100, 130, 150));
        var half = Picture("phalf.png", (90, 100, 130, 120));
        var result = PictureBox.Run(1.2, [("front", item, body), ("left", item, body), ("back", half, body), ("right", item, body)], 40, null, null, _ => { });
        Assert.Equal(0.2, (double)result["convertHeight"]!, 4);
        Assert.True((bool)result["views"]!["back"]!["partial"]!);
        Assert.DoesNotContain(result["used"]!.AsArray(), v => (string)v! == "back");
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("the back view shows only part of the item"));
        Assert.Contains("height 0.080", (string)result["views"]!["back"]!["text"]!);
        var json = Path.ChangeExtension(item, ".skip.json");
        Assert.Equal(0, Program.Main(["picture-box", "--height", "1.2", "--front", $"{item},{body}", "--back", $"{half},{body}", "--skip", "back", "--json", json]));
        var skipped = JsonNode.Parse(File.ReadAllText(json))!;
        Assert.Null(skipped["views"]!["back"]);
    }

    [Fact]
    public void RenderPlacesModelsTogetherAndClosesUpOnABox()
    {
        var fbx = TestPaths.Scratch("tube_place.fbx");
        File.WriteAllText(fbx, Tube().Fbx());
        var a = Path.ChangeExtension(fbx, ".mesh");
        Assert.Equal(0, Program.Main(["fbx", fbx, a]));
        var folder = Path.GetDirectoryName(fbx)!;
        var sheet = Path.Combine(folder, "placed.png");
        Assert.Equal(0, Program.Main(["render", $"{a}@0,0,0", $"{a}@0.5,0,0", "--sheet", sheet, "--size", "64", "--modes", "clay", "--views", "d"]));
        using (var image = Image.Load<Rgba32>(sheet)) Assert.Equal(30 + 64 + 4, image.Height);
        // A close-up on the right one: only it drawn, its middle in the picture's middle.
        var close = Path.Combine(folder, "close.png");
        Assert.Equal(0, Program.Main(["render", $"{a}@0,0,0", $"{a}@0.5,0,0", "--sheet", close, "--size", "64", "--modes", "clay", "--views", "d", "--at", "0.5,0.15,0", "--span", "0.3"]));
        // The fbx turned to face +z as its mesh does: the same picture of the front.
        var f1 = Path.Combine(folder, "fbx_front.png");
        var f2 = Path.Combine(folder, "mesh_front.png");
        Assert.Equal(0, Program.Main(["render", fbx, "--sheet", f1, "--size", "64", "--modes", "clay", "--views", "d", "--front", "+z"]));
        Assert.Equal(0, Program.Main(["render", a, "--sheet", f2, "--size", "64", "--modes", "clay", "--views", "d"]));
        Assert.Equal(2, Program.Main(["render", fbx, "--sheet", f1, "--front", "up"]));
        Assert.Equal(2, Program.Main(["render", a, "--sheet", f1, "--span", "0.2"]));
    }
}
