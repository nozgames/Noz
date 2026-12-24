//
//  Ropes, straps and belts (Garment/GarmentRope.cs: `part <n> kind=rope`), a gap per part, a part
//  that rides another, a ring held round a bone (Garment/GarmentHold.cs: GarmentRing), the place of
//  a crossing fault, and the measures that follow a rope (`measure section`, `measure edges`), on
//  the generated biped: a rope loop round the trunk as a closed tube and as a channel, two loops in
//  an X, a strip hanging from a belt, a band round the head.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using Xunit;

namespace MeshConvert.Tests;

public class GarmentRopeTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string F(float v) => v.ToString(CultureInfo.InvariantCulture);

    // The body's half-width, half-depth and middle (x, z) at a height.
    private static (float Rx, float Rz, float Cx, float Cz) Section(Rigged body, float y, float band = 0.02f)
    {
        var near = body.Mesh.P.Where(p => MathF.Abs(p.Y - y) < band).ToList();
        float x0 = near.Min(p => p.X), x1 = near.Max(p => p.X), z0 = near.Min(p => p.Z), z1 = near.Max(p => p.Z);
        // The trunk only: the arms hang beside it at this height.
        var trunk = near.Where(p => MathF.Abs(p.X - 0.5f * (x0 + x1)) < 0.6f * (z1 - z0) + 0.05f).ToList();
        x0 = trunk.Min(p => p.X); x1 = trunk.Max(p => p.X);
        return (0.5f * (x1 - x0), 0.5f * (z1 - z0), 0.5f * (x0 + x1), 0.5f * (z0 + z1));
    }

    // A loop round an ellipse (rx, rz) at height y, tilted `tilt` radians about z (an X when two are
    // tilted apart), its section a circle of radius r (`channel`: the outer half only, open toward
    // the middle), `along` sections of `around` corners.
    private static void Loop(List<Vector3> v, List<int[]> f, float rx, float rz, float y, float r, float tilt, bool channel, int along = 64, int around = 10)
    {
        var start = v.Count;
        var arc = channel ? MathF.PI : 2 * MathF.PI;
        var corners = channel ? around + 1 : around;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, tilt);
        for (var i = 0; i < along; i++)
        {
            var t = 2 * MathF.PI * i / along;
            var centre = new Vector3(rx * MathF.Sin(t), 0, rz * MathF.Cos(t));
            var outward = Vector3.Normalize(new Vector3(MathF.Sin(t) / rx, 0, MathF.Cos(t) / rz));
            for (var j = 0; j < corners; j++)
            {
                var a = -0.5f * arc + arc * j / (channel ? around : around);
                var q = centre + (outward * MathF.Cos(a) + Vector3.UnitY * MathF.Sin(a)) * r;
                v.Add(Vector3.Transform(q, turn) + new Vector3(0, y, 0));
            }
        }
        for (var i = 0; i < along; i++)
            for (var j = 0; j < (channel ? around : around); j++)
            {
                int i2 = (i + 1) % along, j2 = channel ? j + 1 : (j + 1) % around;
                f.Add([start + i * corners + j, start + i * corners + j2, start + i2 * corners + j2, start + i2 * corners + j]);
            }
    }

    private static JsonObject Json(string path) => (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;

    private static JsonNode Part(JsonNode rest, int part) => rest["partFit"]!.AsArray().First(p => (int)p!["part"]! == part)!;

    [Fact]
    public void ARopeLoopKeepsItsSectionWhereTheClothFitCrushesItAndAChannelLiesOpenSideToTheSkin()
    {
        var body = Rigged.Load(tunic.Body);
        var (rx, rz, cx, cz) = Section(body, 1.05f);
        var v = new List<Vector3>();
        var f = new List<int[]>();
        // A closed tube loop (part 0, the larger) and a channel loop lower down (part 1), both too big for the trunk.
        Loop(v, f, rx * 1.5f, rz * 1.7f, 1.10f, 0.012f, 0, false, 160);
        Loop(v, f, rx * 1.4f, rz * 1.6f, 0.95f, 0.012f, 0, true, 160);
        var folder = Folder("rope");
        var source = Path.Combine(folder, "rope_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v.Select(p => p + new Vector3(cx, 0, cz)).ToList(), f));
        var item = Path.Combine(folder, "rope.mesh");
        // The cloth fit: the loops are squeezed per height.
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--check", "0"]));
        var cloth = Path.Combine(folder, "cloth.json");
        Assert.Equal(0, Program.Main(["measure", item, "section", "--against", source, "--json", cloth]));
        var clothHeight = (double)Json(cloth)["parts"]![0]!["heightRatio"]!["median"]!;
        // The rope kind, each part its own gap.
        var json = Path.Combine(folder, "rope.json");
        Program.Main(["garment", "set", item, "part 0 kind=rope gap=0.003", "part 1 kind=rope gap=0.002", "--json", json]);
        var report = Json(json);
        var log = string.Join("\n", report["log"]!.AsArray().Select(l => (string)l!));
        Assert.Contains("rope part 0: a closed tube", log);
        Assert.Contains("rope part 1: a channel", log);
        var rest = report["rest"]!;
        foreach (var part in new[] { 0, 1 })
        {
            var p = Part(rest, part);
            Assert.Equal("rope", (string)p["kind"]!);
            var height = (double)p["section"]!["heightRatio"]!["median"]!;
            Assert.InRange(height, 0.9, 1.1);
            Assert.InRange((double)p["section"]!["girthRatio"]!, 0.9, 1.1);
        }
        var ropeHeight = (double)Part(rest, 0)["section"]!["heightRatio"]!["median"]!;
        Assert.True(Math.Abs(ropeHeight - 1) < Math.Abs(clothHeight - 1), $"the cloth fit's section x{clothHeight} against the rope's x{ropeHeight}");
        // A try's table names the section's numbers: thickness, width, girth.
        var tryJson = Path.Combine(folder, "try.json");
        Assert.Equal(0, Program.Main(["garment", "try", item, "--rows", "rest", "--work", Path.Combine(folder, "try"), "--json", tryJson, "--size", "400"]));
        var t = Json(tryJson);
        var section = t["fit"]!["now"]!["parts"]!.AsArray().First(p => (int)p!["part"]! == 0)!["section"]!;
        Assert.Equal(ropeHeight, (double)section["thick"]!, 3);
        Assert.NotNull(section["wide"]);
        Assert.NotNull(section["girth"]);
        Assert.Matches(@"part 0 section t/w/g +t[0-9.]+ w[0-9.]+ g[0-9.]+", (string)t["text"]!);
        // Each part at its own gap: the tube's nearest point and the channel's open edges near it.
        Assert.InRange((double)Part(rest, 0)["nearestMm"]!, 2.0, 6.0);
        Assert.True((bool)Part(rest, 1)["gapOwn"]!);
        var edges = Part(rest, 1)["openEdges"]!["all"]!;
        Assert.InRange((double)edges["medianMm"]!, 1.0, 8.0);
        Assert.Equal(0, (int)edges["under"]!);
        // The same numbers from `measure edges`, and a rebuild repeats to the byte.
        var measured = Path.Combine(folder, "edges.json");
        Assert.Equal(0, Program.Main(["measure", item, "edges", "--json", measured]));
        Assert.Equal((double)edges["medianMm"]!, (double)Json(measured)["parts"]!.AsArray().First(p => (int)p!["part"]! == 1)!["all"]!["medianMm"]!);
        var text = File.ReadAllText(item);
        Assert.Equal(0, Program.Main(["garment", item, "--check", "0"]));
        Assert.Equal(text, File.ReadAllText(item));
        // The recipe line reads back.
        var recipe = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item));
        Assert.Contains(0, recipe.Ropes);
        Assert.Equal(0.002f, recipe.PartGap[1]);
        Assert.Contains("kind=rope gap=0.003", recipe.Write());
    }

    [Fact]
    public void TwoLoopsInAnXAreStoodOffOneAnotherAtTheCrossings()
    {
        var body = Rigged.Load(tunic.Body);
        var (rx, rz, cx, cz) = Section(body, 1.05f);
        var v = new List<Vector3>();
        var f = new List<int[]>();
        Loop(v, f, rx * 1.5f, rz * 1.6f, 1.05f, 0.012f, 0.45f, false);
        Loop(v, f, rx * 1.45f, rz * 1.65f, 1.05f, 0.012f, -0.45f, false, 62);
        var folder = Folder("ropex");
        var source = Path.Combine(folder, "x_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v.Select(p => p + new Vector3(cx, 0, cz)).ToList(), f));
        var item = Path.Combine(folder, "x.mesh");
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--check", "0"]));
        var json = Path.Combine(folder, "x.json");
        Program.Main(["garment", "set", item, "part 0 kind=rope gap=0.003", "part 1 kind=rope gap=0.003", "--json", json]);
        var log = string.Join("\n", Json(json)["log"]!.AsArray().Select(l => (string)l!));
        Assert.Equal(2, log.Split('\n').Count(l => l.StartsWith("rope crossing:", StringComparison.Ordinal)));
        // Nothing of one loop through the other.
        var distance = Path.Combine(folder, "d.json");
        Assert.Equal(0, Program.Main(["measure", item, "distance", item, "--select", "part 0", "--other-select", "part 1", "--json", distance]));
        Assert.Equal(0, (int)Json(distance)["crossings"]!);
    }

    [Fact]
    public void AStripRidesItsBeltThroughTheFitAndTakesItsWeightsAtTheTop()
    {
        var body = Rigged.Load(tunic.Body);
        var (rx, rz, cx, cz) = Section(body, 0.95f);
        var v = new List<Vector3>();
        var f = new List<int[]>();
        Loop(v, f, rx * 1.4f, rz * 1.6f, 0.95f, 0.012f, 0, false);
        // A strip hanging in front of the belt, 2 mm below it, not joined to it.
        var top = 0.95f - 0.012f - 0.002f;
        var start = v.Count;
        const int rows = 8, cols = 5;
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
                v.Add(new Vector3(-0.06f + 0.03f * c, top - 0.03f * r, rz * 1.6f));
        for (var r = 0; r + 1 < rows; r++)
            for (var c = 0; c + 1 < cols; c++)
                f.Add([start + r * cols + c, start + (r + 1) * cols + c, start + (r + 1) * cols + c + 1, start + r * cols + c + 1]);
        var folder = Folder("ride");
        var source = Path.Combine(folder, "belt_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v.Select(p => p + new Vector3(cx, 0, cz)).ToList(), f));
        var item = Path.Combine(folder, "belt.mesh");
        Assert.Equal(0, Program.Main(["garment", source, tunic.Body, item, "--check", "0"]));
        var json = Path.Combine(folder, "ride.json");
        Program.Main(["garment", "set", item, "part 0 kind=rope gap=0.003", "part 1 ride=0", "--check", "0", "--json", json]);
        var log = string.Join("\n", Json(json)["log"]!.AsArray().Select(l => (string)l!));
        Assert.Contains("part 1 hangs from part 0", log);
        // The strip's top is as near the belt as it was modelled; without the ride it is left where it was.
        var near = Path.Combine(folder, "near.json");
        Assert.Equal(0, Program.Main(["measure", item, "distance", item, "--select", "part 1", "--other-select", "part 0", "--json", near]));
        Assert.InRange((double)Json(near)["nearestMm"]!, 0.5, 6.0);
        // Its top row has the belt's weights there.
        var fitted = Rigged.Load(item);
        var stripTop = Enumerable.Range(0, fitted.File.Vertices.Count).Where(i => i >= start && i < start + cols).ToList();
        foreach (var i in stripTop)
        {
            var w = fitted.Mesh.Weld[i];
            var beltNearest = Enumerable.Range(0, start).OrderBy(b => (fitted.File.Vertices[b] - fitted.File.Vertices[i]).LengthSquared()).First();
            var mine = fitted.W[w].ToDictionary(x => x.Bone, x => x.W);
            var belt = fitted.W[fitted.Mesh.Weld[beltNearest]];
            Assert.All(belt.Where(x => x.W > 0.2f), x => Assert.InRange(mine.GetValueOrDefault(x.Bone), x.W - 0.15f, x.W + 0.15f));
        }
    }

    [Fact]
    public void ABandRoundTheHeadIsSeatedAsARingClearByTheGapAllRound()
    {
        var body = Rigged.Load(tunic.Body);
        var head = body.Need("Head");
        var skin = Enumerable.Range(0, body.Mesh.P.Length).Where(i => body.Dominant(i) == head).Select(i => body.Mesh.P[i]).ToList();
        float bottom = skin.Min(p => p.Y), top = skin.Max(p => p.Y);
        var y = bottom + 0.45f * (top - bottom);
        var (rx, rz, cx, cz) = Section(body, y, 0.01f);
        var v = new List<Vector3>();
        var f = new List<int[]>();
        // A band too round for the head, too small across and too large front to back, 12 mm high.
        const int around = 40;
        for (var r = 0; r < 2; r++)
            for (var j = 0; j < around; j++)
            {
                var t = 2 * MathF.PI * j / around;
                v.Add(new Vector3(0.9f * rz * MathF.Sin(t), 0.012f * r, 1.3f * rz * MathF.Cos(t)));
            }
        for (var j = 0; j < around; j++) f.Add([j, (j + 1) % around, around + (j + 1) % around, around + j]);
        var folder = Folder("ring");
        var source = Path.Combine(folder, "band_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, f));
        var item = Path.Combine(folder, "band.mesh");
        var json = Path.Combine(folder, "band.json");
        Program.Main(["garment", source, tunic.Body, item, "--hold", "Head", "--offset", $"{F(cx)},{F(y)},{F(cz)}", "--json", json]);
        var held = Json(json)["held"]!;
        Assert.Equal("ring", (string)held["seat"]!);
        var ring = held["ring"]!;
        var gap = GarmentRecipe.Read(GarmentFiles.RecipePathFor(item)).Gap * 1000;
        foreach (var side in new[] { "left", "right", "front", "back" })
            Assert.InRange((double)ring["sidesMm"]![side]!, gap - 1.0, gap + 1.0);
        Assert.True((bool)ring["perAxis"]!);
        Assert.NotEqual((double)ring["scaleAcross"]!, (double)ring["scaleDepth"]!);
        // At the height it was placed, every vertex on the head.
        var fitted = Rigged.Load(item);
        Assert.InRange(fitted.Mesh.P.Min(p => p.Y), y - 0.002f, y + 0.002f);
        Assert.All(fitted.W, w => Assert.Equal([(head, 1f)], w));
        // A cap (the skin does not reach past it above) is not a ring.
        var seat = GarmentRing.Detect(v.Select(p => p + new Vector3(cx, top - 0.005f, cz)).ToArray(), GarmentMesh.Build(RigFile.Read(source)), body, head);
        Assert.False(seat.IsRing);
        // seat=cap keeps the old fit.
        Program.Main(["garment", "hold", item, "Head", "--seat", "cap", "--check", "0", "--json", json]);
        Assert.Equal("cap", (string)Json(json)["held"]!["seat"]!);
    }

    [Fact]
    public void ACrossingFaultHasThePlaceOfItsCrossings()
    {
        var body = Rigged.Load(tunic.Body);
        var y = 1.05f;
        var (rx, rz, cx, cz) = Section(body, y);
        // One triangle whose corners and middle are outside the body and whose long edge passes through it.
        var v = new List<Vector3> { new(cx - 3 * rx, y, cz), new(cx + 3 * rx, y, cz), new(cx, y, cz + 9 * rz) };
        var folder = Folder("cross");
        var source = Path.Combine(folder, "tri_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(v, [[0, 1, 2]]));
        var item = Path.Combine(folder, "tri.mesh");
        Program.Main(["garment", source, tunic.Body, item, "--hold", "Spine", "--check", "0"]);
        Program.Main(["garment", "hold", item, "Spine", "--fit", "0", "--check", "0"]);
        var subject = WearSubject.Make(Worn.Read(item)!.Compose(), 0);
        var rest = subject.AtRest();
        Assert.Equal(0, rest.Under);
        Assert.True(rest.Crossings > 0);
        // On the edge through the body (y, z), within the body's width: not at 0 0 0.
        Assert.InRange(rest.CrossAt.Y, y - 0.01f, y + 0.01f);
        Assert.InRange(rest.CrossAt.Z, cz - rz, cz + rz);
        Assert.InRange(rest.CrossAt.X, cx - 1.2f * rx, cx + 1.2f * rx);
        var faults = GarmentFaults.List([rest], subject.Limits, new FaultContext { Item = "tri.mesh", Body = "body.mesh", Height = body.Mesh.H, Gap = 0.006f });
        var fault = Assert.Single(faults);
        Assert.Equal(rest.CrossAt, fault.At);
        Assert.Contains("crossings at rest", fault.What);
        Assert.Contains("crossings within", fault.Where);
    }

    [Fact]
    public void MeasureSectionFollowsATubeAndBoundsGiveAPartsCentre()
    {
        var v = new List<Vector3>();
        var f = new List<int[]>();
        Loop(v, f, 0.2f, 0.15f, 1.0f, 0.01f, 0, false);
        var folder = Folder("section");
        var a = Path.Combine(folder, "a.mesh");
        File.WriteAllText(a, RigBench.StaticText(v, f));
        // The same loop with its section flattened to half its height (y) about its own middle.
        var b = Path.Combine(folder, "b.mesh");
        File.WriteAllText(b, RigBench.StaticText(v.Select(p => new Vector3(p.X, 1.0f + 0.5f * (p.Y - 1.0f), p.Z)).ToList(), f));
        var json = Path.Combine(folder, "s.json");
        Assert.Equal(0, Program.Main(["measure", b, "section", "--against", a, "--json", json]));
        var part = Json(json)["parts"]![0]!;
        Assert.InRange((double)part["heightMm"]!["before"]!["median"]!, 14, 26);
        Assert.InRange((double)part["heightRatio"]!["median"]!, 0.4, 0.6);
        Assert.InRange((double)part["acrossRatio"]!["median"]!, 0.9, 1.1);
        Assert.InRange((double)part["lengthRatio"]!, 0.95, 1.05);
        var bounds = Path.Combine(folder, "b.json");
        Assert.Equal(0, Program.Main(["measure", a, "bounds", "--by", "part", "--json", bounds]));
        var mean = Json(bounds)["parts"]![0]!["mean"]!.AsArray().Select(x => (double)x!).ToArray();
        Assert.InRange(mean[1], 0.999, 1.001);
    }

    [Fact]
    public void AShotWithoutItsCaption()
    {
        var folder = Folder("caption");
        string Shot(string name, string caption)
        {
            var png = Path.Combine(folder, name);
            Assert.Equal(0, Program.Main(["garment", "shot", tunic.Item, png, "--view", "front", "--size", "200x240", "--caption", caption]));
            return png;
        }
        using var with = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgb24>(Shot("with.png", "1"));
        using var without = SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgb24>(Shot("without.png", "0"));
        // The caption's corner differs; the rest is the same picture.
        var differ = 0;
        for (var y = 0; y < 20; y++)
            for (var x = 0; x < 60; x++)
                if (!with[x, y].Equals(without[x, y])) differ++;
        Assert.True(differ > 20);
        Assert.Equal(with[150, 200], without[150, 200]);
    }
}
