//
//  The place tools: a model placed (`<mesh>@x,y,z[,yaw]`, `@<box.json>`, --place, --other-place)
//  wherever `measure` takes one gives the numbers of a copy moved there; `render`'s back and left
//  views and its close-up rows.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class PlaceToolsTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private static readonly Vector3 Offset = new(0.02f, 0.3f, -0.01f);

    private string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static JsonNode Measure(string folder, params string[] args)
    {
        var json = Path.Combine(folder, Guid.NewGuid().ToString("N")[..6] + ".json");
        Assert.Equal(0, Program.Main(["measure", .. args, "--json", json]));
        return JsonNode.Parse(File.ReadAllText(json))!;
    }

    // The tunic's static source (modelled 0.3 m low) as a file, and a copy of it moved and turned there.
    private (string Source, string Moved) Copies(string folder, float yaw)
    {
        var source = Path.Combine(folder, "tunic_static.mesh");
        File.Copy(tunic.Source, source);
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw * MathF.PI / 180);
        var moved = Path.Combine(folder, "tunic_moved.mesh");
        File.WriteAllText(moved, RigBench.StaticText(tunic.Vertices.Select(v => Vector3.Transform(v, turn) + Offset).ToList(), tunic.Faces, tunic.Gradients));
        return (source, moved);
    }

    private static string At(float yaw = 0) => FormattableString.Invariant($"@{Offset.X},{Offset.Y},{Offset.Z}") + (yaw != 0 ? FormattableString.Invariant($",{yaw}") : "");

    [Fact]
    public void AModelPlacedInMeasureGivesTheNumbersOfACopyMovedThere()
    {
        var folder = Folder("place");
        var (source, moved) = Copies(folder, 0);
        // standoff: the placed source against the body as the moved copy.
        var a = Measure(folder, source + At(), "standoff", tunic.Body, "--by", "box");
        var b = Measure(folder, moved, "standoff", tunic.Body, "--by", "box");
        Assert.Equal(b["all"]!.ToJsonString(), a["all"]!.ToJsonString());
        Assert.Equal(b["regions"]!.ToJsonString(), a["regions"]!.ToJsonString());
        Assert.Equal(Offset.Y, (double)a["place"]!["offset"]![1]!, 4);
        // --place with picture-box's JSON (its offset) is the same thing.
        var box = Path.Combine(folder, "tunic_box.json");
        File.WriteAllText(box, new JsonObject { ["offset"] = new JsonArray(Offset.X, Offset.Y, Offset.Z) }.ToJsonString());
        var c = Measure(folder, source, "standoff", tunic.Body, "--by", "box", "--place", "@" + box);
        Assert.Equal(b["all"]!.ToJsonString(), c["all"]!.ToJsonString());
        Assert.Equal(b["all"]!.ToJsonString(), Measure(folder, source + "@" + box, "standoff", tunic.Body)["all"]!.ToJsonString());
        // distance, the other model placed (in its spec and by --other-place), bands and bounds.
        var d1 = Measure(folder, tunic.Body, "distance", source + At());
        var d2 = Measure(folder, tunic.Body, "distance", moved);
        var d3 = Measure(folder, tunic.Body, "distance", source, "--other-place", At()[1..]);
        Assert.Equal(d2["nearestMm"]!.ToJsonString(), d1["nearestMm"]!.ToJsonString());
        Assert.Equal((int)d2["crossings"]!, (int)d1["crossings"]!);
        Assert.Equal((int)d2["crossings"]!, (int)d3["crossings"]!);
        Assert.Equal(Measure(folder, moved, "bands", "--step", "0.05")["bands"]!.ToJsonString(), Measure(folder, source + At(), "bands", "--step", "0.05")["bands"]!.ToJsonString());
        // A placement that does not read is refused.
        Assert.Equal(2, Program.Main(["measure", source, "bounds", "--place", "1,2"]));
    }

    [Fact]
    public void AYawTurnsTheModelAboutItsOriginBeforeTheMove()
    {
        var folder = Folder("yaw");
        var (source, moved) = Copies(folder, 90);
        var a = Measure(folder, source + At(90), "bounds");
        var b = Measure(folder, moved, "bounds");
        for (var k = 0; k < 3; k++)
        {
            Assert.Equal((double)b["all"]!["min"]![k]!, (double)a["all"]!["min"]![k]!, 3);
            Assert.Equal((double)b["all"]!["max"]![k]!, (double)a["all"]!["max"]![k]!, 3);
        }
        // Turned 90 degrees: the tunic's x extent is now along z.
        var plain = Measure(folder, source, "bounds");
        Assert.Equal((double)plain["all"]!["size"]![0]!, (double)a["all"]!["size"]![2]!, 3);
    }

    [Fact]
    public void RenderDrawsTheBackAndTheLeftSideAndCloseUpRows()
    {
        var folder = Folder("render");
        var (source, _) = Copies(folder, 0);
        string Sheet(string name, params string[] more)
        {
            var png = Path.Combine(folder, name + ".png");
            Assert.Equal(0, Program.Main(["render", tunic.Body + "@0,0,0", source + At(), "--sheet", png, "--size", "64", "--modes", "clay", .. more]));
            return png;
        }
        // Four views in words; then a close-up row with three views of its own: two rows, four columns.
        var png = Sheet("views", "--views", "front,right,back,left", "--close", "0,1.0,0,0.3 front34,back,left");
        using (var image = Image.Load<Rgba32>(png))
        {
            Assert.Equal(4 + 4 * (64 + 4), image.Width);
            Assert.Equal(30 + 2 * (64 + 4), image.Height);
        }
        // The back is the front seen from behind (the tunic's pouch on the wearer's left is on the picture's right
        // from the front, its left from behind): the two pictures differ, and so do the two sides.
        var tiles = Path.Combine(folder, "t");
        Assert.Equal(0, Program.Main(["render", tunic.Body + "@0,0,0", source + At(), "--sheet", Path.Combine(folder, "tiles.png"), "--size", "64", "--modes", "clay",
            "--views", "d,e,c,f", "--labels", "s", "--tiles", tiles]));
        static byte[] Pixels(string file) => File.ReadAllBytes(file);
        Assert.NotEqual(Pixels(tiles + "_s_clay_d.png"), Pixels(tiles + "_s_clay_e.png"));
        Assert.NotEqual(Pixels(tiles + "_s_clay_c.png"), Pixels(tiles + "_s_clay_f.png"));
        // Placed by picture-box's JSON in render too.
        var box = Path.Combine(folder, "tunic_box.json");
        File.WriteAllText(box, new JsonObject { ["offset"] = new JsonArray(Offset.X, Offset.Y, Offset.Z) }.ToJsonString());
        Assert.Equal(0, Program.Main(["render", tunic.Body + "@0,0,0", source + "@" + box, "--sheet", Path.Combine(folder, "json.png"), "--size", "64", "--modes", "clay", "--views", "back"]));
        Assert.Equal(2, Program.Main(["render", source, "--sheet", png, "--views", "behind"]));
        Assert.Equal(2, Program.Main(["render", source, "--sheet", png, "--close", "1,2"]));
        Assert.Equal(2, Program.Main(["render", source, Path.Combine(folder, "single"), "--close", "0,1,0"]));
    }
}

// Webs: a fan hung between two sheets (joined to each at a point) and a fin on an edge two faces
// already share are listed with the --cut line that takes them; a tube's cap stays a cap.
public class WebsTests
{
    private static PolyMesh Mesh(List<Vector3> v, List<int[]> faces)
    {
        var mesh = new PolyMesh();
        mesh.Positions.AddRange(v);
        foreach (var f in faces) mesh.AddFace(f, new Vector2[f.Length], 0);
        return mesh;
    }

    // Two sheets 0.2 apart (z = +-0.1), 0.4 wide and high, joined along the top by a strip; under
    // each side a fan from a point of the front sheet to a point of the back one; a fin on the front
    // sheet; and apart from them a tube closed at the bottom by a fan (a cap).
    private static (PolyMesh Mesh, int FanFaces) Poncho()
    {
        var v = new List<Vector3>();
        var faces = new List<int[]>();
        const int cols = 4, rows = 4;
        int Grid(float z)
        {
            var start = v.Count;
            for (var r = 0; r <= rows; r++)
                for (var c = 0; c <= cols; c++) v.Add(new Vector3(-0.2f + 0.1f * c, 0.1f * r, z));
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                {
                    int a = start + r * (cols + 1) + c;
                    faces.Add(z > 0 ? [a, a + 1, a + cols + 2, a + cols + 1] : [a, a + cols + 1, a + cols + 2, a + 1]);
                }
            return start;
        }
        int front = Grid(0.1f), back = Grid(-0.1f);
        for (var c = 0; c < cols; c++)
        {
            int f0 = front + rows * (cols + 1) + c, b0 = back + rows * (cols + 1) + c;
            faces.Add([f0, f0 + 1, b0 + 1, b0]);
        }
        // A fan under each side: apex between the sheets, its ends on the sheets' side edges at y 0.2.
        const int fan = 5;
        foreach (var side in new[] { 1f, -1f })
        {
            int a = front + 2 * (cols + 1) + (side > 0 ? cols : 0), b = back + 2 * (cols + 1) + (side > 0 ? cols : 0);
            var apex = v.Count;
            v.Add(new Vector3(0.2f * side, 0.3f, 0));
            var rim = new List<int> { a };
            foreach (var (y, z) in new[] { (0.1f, 0.06f), (0.05f, 0.02f), (0.05f, -0.02f), (0.1f, -0.06f) })
            {
                rim.Add(v.Count);
                v.Add(new Vector3(0.2f * side, y, z));
            }
            rim.Add(b);
            for (var k = 0; k + 1 < rim.Count; k++) faces.Add([apex, rim[k], rim[k + 1]]);
        }
        // A fin on the front sheet's edge from (-0.1, 0.1) to (0, 0.1).
        var finTip = v.Count;
        v.Add(new Vector3(-0.05f, 0.1f, 0.2f));
        faces.Add([front + (cols + 1) + 1, front + (cols + 1) + 2, finTip]);
        // A tube apart, its bottom closed by a fan of 12.
        var ring = new int[2][];
        for (var r = 0; r < 2; r++)
            ring[r] = Enumerable.Range(0, 12).Select(i => { v.Add(new Vector3(1 + 0.1f * MathF.Cos(i * MathF.Tau / 12), 0.2f * r, 0.1f * MathF.Sin(i * MathF.Tau / 12))); return v.Count - 1; }).ToArray();
        for (var i = 0; i < 12; i++) faces.Add([ring[0][i], ring[0][(i + 1) % 12], ring[1][(i + 1) % 12], ring[1][i]]);
        var centre = v.Count;
        v.Add(new Vector3(1, 0, 0));
        for (var i = 0; i < 12; i++) faces.Add([centre, ring[0][(i + 1) % 12], ring[0][i]]);
        return (Mesh(v, faces), fan);
    }

    [Fact]
    public void AFanBetweenTwoSheetsAndAFinAreWebsAndATubesCapIsNot()
    {
        var (mesh, fanFaces) = Poncho();
        var (parts, partOf) = Paint.Parts(mesh, mesh.Positions);
        var webs = Cut.Webs(mesh, mesh.Positions, partOf);
        Assert.Equal(3, webs.Count);
        var fans = webs.Where(w => w.FinEdges == 0).ToList();
        Assert.Equal(2, fans.Count);
        Assert.All(fans, f => Assert.Equal(fanFaces, f.Faces.Count));
        Assert.All(fans, f => Assert.Equal(2, f.Points.Count));
        Assert.All(fans, f => Assert.Equal(0.2f, f.Span, 3));
        // The two fans are twins: one line, with mirror, takes both.
        Assert.Equal(fans[1], webs[fans[0].Twin]);
        Assert.EndsWith(" mirror", fans[0].Cut);
        var fin = Assert.Single(webs, w => w.FinEdges > 0);
        Assert.Equal(1, fin.FinEdges);
        Assert.Single(fin.Faces);
        // The tube's fan is a cap (and no web).
        var caps = Cut.Fans(mesh, mesh.Positions, partOf);
        Assert.Single(caps, c => c.Kind == "cap" && Vector3.Distance(c.Centre, new Vector3(1, 0, 0)) < 0.01f);
        Assert.DoesNotContain(webs, w => w.Faces.Any(f => partOf[f] != partOf[webs[0].Faces[0]]));
        // --cut: `webs` takes all three, the listed line one pair, nothing without a rule.
        int Cutting(string rules)
        {
            var warnings = new List<string>();
            var (remove, _) = Cut.Select(Cut.Parse(rules), mesh, mesh.Positions, parts, partOf, caps, null, [], _ => { }, warnings, webs);
            Assert.Empty(warnings);
            return remove.Count(r => r);
        }
        Assert.Equal(2 * fanFaces + 1, Cutting("webs"));
        Assert.Equal(2 * fanFaces, Cutting(fans[0].Cut));
        Assert.Equal(1, Cutting(fin.Cut));
        Assert.Equal(12 + 2 * fanFaces, Cutting("caps; " + fans[0].Cut));
        // The report: each web with its place, joins and line; each loop with its box, a web's border named.
        var report = Cut.Describe("openings", Cut.Loops(mesh, mesh.Positions, null, out _), caps, _ => { }, mesh, mesh.Positions, partOf, webs);
        var listed = report["webs"]!.AsArray();
        Assert.Equal(3, listed.Count);
        Assert.Equal(fans[0].Cut, (string)listed[webs.IndexOf(fans[0])]!["cut"]!);
        Assert.All(report["loops"]!.AsArray(), l => Assert.Equal(3, l!["min"]!.AsArray().Count));
        Assert.Contains(report["loops"]!.AsArray(), l => l!["web"] != null);
    }
}

// measure <body> inside <item>: a box (the body part) in an open-bottomed box (the item) 20 mm
// wider and 30 mm shorter each side: the scale per axis about the item's centre, by size, the open
// side, and an inner wall measured where the item has one.
public class InsideTests
{
    private static void Box(List<Vector3> v, List<int[]> faces, Vector3 half, Vector3 centre, bool bottom, bool inward)
    {
        var index = new Dictionary<Vector3, int>();
        int At(Vector3 p)
        {
            if (!index.TryGetValue(p, out var i)) { i = v.Count; v.Add(p); index[p] = i; }
            return i;
        }
        for (var a = 0; a < 3; a++)
            foreach (var s in new[] { 1, -1 })
            {
                if (a == 1 && s < 0 && !bottom) continue;
                int u = (a + 1) % 3, w = (a + 2) % 3;
                var quad = new List<int>();
                foreach (var (du, dw) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                {
                    var p = Vector3.Zero;
                    p[a] = s * half[a];
                    p[u] = du * half[u];
                    p[w] = dw * half[w];
                    quad.Add(At(centre + p));
                }
                if (s < 0 ^ inward) quad.Reverse();
                faces.Add([.. quad]);
            }
    }

    private static JsonNode Inside(string folder, string body, string item)
    {
        var json = Path.Combine(folder, Guid.NewGuid().ToString("N")[..6] + ".json");
        Assert.Equal(0, Program.Main(["measure", body, "inside", item + "@0,1,0", "--json", json]));
        return JsonNode.Parse(File.ReadAllText(json))!;
    }

    [Fact]
    public void ABodyInAnItemGetsTheScalePerAxisByItsSidesAndBySize()
    {
        var folder = TestPaths.Scratch("inside_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        List<Vector3> bv = [], iv = [], wv = [];
        List<int[]> bf = [], @if = [], wf = [];
        Box(bv, bf, new Vector3(0.08f, 0.08f, 0.13f), new Vector3(0, 1, 0), true, false);
        Box(iv, @if, new Vector3(0.1f), Vector3.Zero, false, false);
        var body = Path.Combine(folder, "body.mesh");
        var item = Path.Combine(folder, "item.mesh");
        File.WriteAllText(body, RigBench.StaticText(bv, bf));
        File.WriteAllText(item, RigBench.StaticText(iv, @if));
        var r = Inside(folder, body, item);
        var axes = r["axes"]!;
        // x: 20 mm of room each side: (80 + 3) / 100; z: 30 mm beyond each side: (130 + 3) / 100.
        Assert.Equal(0.83, (double)axes["x"]!["scale"]!, 2);
        Assert.Equal(1.33, (double)axes["z"]!["scale"]!, 2);
        Assert.Equal(-20, (double)axes["x"]!["+x"]!["mostBeyondMm"]!, 0);
        Assert.Equal(30, (double)axes["z"]!["-z"]!["mostBeyondMm"]!, 0);
        // By size the same (the body is centred), no move.
        Assert.Equal(1.33, (double)axes["z"]!["bySize"]!["scale"]!, 2);
        Assert.Equal(0, (double)axes["z"]!["bySize"]!["moveMm"]!, 0);
        Assert.Equal(200, (double)axes["z"]!["itemInnerMm"]!, 0);
        Assert.Equal(260, (double)axes["z"]!["bodyMm"]!, 0);
        // y: the top holds (20 mm of room), the bottom is open.
        Assert.True((bool)axes["y"]!["-y"]!["open"]!);
        Assert.Equal(0.83, (double)axes["y"]!["scale"]!, 2);
        Assert.Equal("part 0 scale=\"0.83 0.83 1.33\"", (string)r["scale"]!);

        // The same with an inner wall 5 mm in: the room is the inner wall's.
        Box(wv, wf, new Vector3(0.1f), Vector3.Zero, false, false);
        Box(wv, wf, new Vector3(0.095f), Vector3.Zero, false, true);
        var walled = Path.Combine(folder, "walled.mesh");
        File.WriteAllText(walled, RigBench.StaticText(wv, wf));
        var w = Inside(folder, body, walled)["axes"]!;
        Assert.Equal(83 / 95.0, (double)w["x"]!["scale"]!, 2);
        Assert.Equal("inner", (string)w["x"]!["+x"]!["wall"]!);
        Assert.Equal(190, (double)w["z"]!["itemInnerMm"]!, 0);
    }
}

// measure <body> landmarks: the bones' points and the head's top on a rigged biped, by name in
// render; a body without the biped's bones refused with that said.
public class LandmarkTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    [Fact]
    public void ABipedsLandmarksComeFromItsBonesAndTheHeadsTop()
    {
        var m = MeasureMesh.Load(tunic.Body);
        var (marks, missing) = Landmarks.Find(m);
        var byName = marks.ToDictionary(x => x.Name, x => x.At);
        Assert.Equal(m.Heads![m.Bone("LeftArm")], byName["shoulder_l"]);
        Assert.Equal(m.Heads[m.Bone("RightForeArm")], byName["elbow_r"]);
        Assert.Equal(m.Heads[m.Bone("LeftLeg")], byName["knee_l"]);
        var head = m.Select("bone Head,HeadTop_End");
        Assert.Equal(Enumerable.Range(0, m.P.Length).Where(v => head[v]).Max(v => m.P[v].Y), byName["head_top"].Y, 4);
        Assert.Contains(missing, x => x.StartsWith("chin, nose_tip"));
        // render takes one by name as a close-up's point.
        var sheet = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "landmark_" + Guid.NewGuid().ToString("N")[..6] + ".png");
        Assert.Equal(0, Program.Main(["render", tunic.Body, "--sheet", sheet, "--modes", "clay", "--views", "front", "--size", "64", "--close", "shoulder_l,0.2 front"]));
        Assert.True(File.Exists(sheet));
        Assert.NotEqual(0, Program.Main(["render", tunic.Body, "--sheet", sheet, "--modes", "clay", "--views", "front", "--size", "64", "--close", "nose_tip front"]));
        // A static mesh (no bones) is no biped.
        Assert.Throws<ArgumentException>(() => Landmarks.Find(MeasureMesh.Load(tunic.Source)));
    }
}
