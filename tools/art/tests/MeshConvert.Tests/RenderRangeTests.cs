//
//  render on kits and poses, and its range sheet: a kit is drawn as composed, --pose/--clip pose
//  every rigged model of the call (its landmarks too), and --range draws the models at their true
//  size for a player at those distances, straight onto the ground colour.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class RenderRangeTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private string Folder(string name)
    {
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, name + "_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    // The RESULT line's JSON of a render call (Log's lines from this thread only: other tests run alongside).
    private static JsonNode Render(params string[] args)
    {
        var thread = Environment.CurrentManagedThreadId;
        string? result = null;
        var old = NoZ.Log.Listener;
        void Listen(NoZ.LogLevel level, string text)
        {
            if (Environment.CurrentManagedThreadId == thread && text.StartsWith("RESULT ", StringComparison.Ordinal)) result = text[7..];
        }
        NoZ.Log.Listener = old + Listen;
        try { Assert.Equal(0, Program.Main(["render", .. args])); }
        finally { NoZ.Log.Listener -= Listen; }
        return JsonNode.Parse(result!)!;
    }

    [Fact]
    public void AKitIsDrawnComposedAndAPoseMovesTheModelAndItsLandmarks()
    {
        var folder = Folder("kitpose");
        // A kit has no surface of its own: drawn as the body under its items and the items.
        var kitPath = Path.Combine(folder, "dressed.mesh");
        Assert.Equal(0, Program.Main(["garment", "kit", kitPath, tunic.Body, tunic.Item]));
        var kit = Render(kitPath, "--sheet", Path.Combine(folder, "kit.png"), "--size", "64", "--modes", "clay", "--views", "front");
        var composed = MeasureMesh.Load(kitPath);
        Assert.True((int)kit["stats"]!.AsObject().First().Value!["tris"]! >= composed.File.Faces.Count);
        Assert.True(composed.File.Faces.Count > 0);
        // Posed: the tile differs from the rest, and a landmark close-up is framed on the posed point.
        var tiles = Path.Combine(folder, "t");
        Render(tunic.Body, "--sheet", Path.Combine(folder, "rest.png"), "--size", "64", "--modes", "clay", "--views", "front", "--labels", "r", "--tiles", tiles);
        var posed = Render(tunic.Body, "--sheet", Path.Combine(folder, "posed.png"), "--size", "64", "--modes", "clay", "--views", "front", "--labels", "p", "--tiles", tiles,
            "--pose", "stride", "--close", "knee_l,0.2 front,left,front34");
        Assert.NotEqual(File.ReadAllBytes(tiles + "_r_clay_d.png"), File.ReadAllBytes(tiles + "_p_clay_d.png"));
        var at = Landmarks.Find(MeasureMesh.Load(tunic.Body, "stride")).Marks.First(m => m.Name == "knee_l").At;
        var rest = Landmarks.Find(MeasureMesh.Load(tunic.Body)).Marks.First(m => m.Name == "knee_l").At;
        Assert.True(Vector3.Distance(at, rest) > 0.01f);
        var box = posed["rows"]!.AsArray().First(r => r!["box"] != null)!["box"]!;
        for (var k = 0; k < 3; k++)
            Assert.True(Math.Abs(at[k] - 0.5 * ((double)box[0]![k]! + (double)box[1]![k]!)) < 0.001);
        // A model without bones cannot be posed.
        Assert.NotEqual(0, Program.Main(["render", tunic.Source, "--sheet", Path.Combine(folder, "x.png"), "--pose", "t_pose"]));
    }

    [Fact]
    public void ARangeSheetDrawsTrueSizeOntoTheGroundWithNothingCutAway()
    {
        var folder = Folder("range");
        // A thin board 1.2 m tall standing on the floor: at 8 m on a 1440 px screen with 74 degrees, 955.5 * 1.2 / 8 = 143.3 px.
        var v = new List<Vector3>();
        var faces = new List<int[]>();
        foreach (var z in new[] { -0.005f, 0.005f })
            foreach (var (x, y) in new[] { (-0.2f, 0f), (0.2f, 0f), (0.2f, 1.2f), (-0.2f, 1.2f) }) v.Add(new Vector3(x, y, z));
        faces.AddRange([[4, 5, 6, 7], [3, 2, 1, 0], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]]);
        var board = Path.Combine(folder, "board.mesh");
        File.WriteAllText(board, RigBench.StaticText(v, faces));
        int Rows(string png, Rgba32 ground, JsonNode result)
        {
            using var image = Image.Load<Rgba32>(png);
            // The first column's middle, the first row's band (from 30 px down to the second row).
            var x = 96 + 60;
            var count = 0;
            for (var y = 30; y < image.Height - 34; y++)
            {
                var p = image[x, y];
                if (Math.Abs(p.R - ground.R) + Math.Abs(p.G - ground.G) + Math.Abs(p.B - ground.B) > 6) count++;
            }
            return count;
        }
        var light = Path.Combine(folder, "light.png");
        var a = Render(board, "--sheet", light, "--range", "8", "--views", "front", "--modes", "clay", "--ground", "20,20,20");
        Assert.Equal(143.3, (double)a["rows"]![0]!["figurePx"]!["board d"]!, 1);
        Assert.Equal(955.5, (double)a["focalPx"]!, 1);
        var lit = Rows(light, new Rgba32(20, 20, 20), a);
        Assert.InRange(lit, 141, 146);
        // Whatever the ground, the board is drawn whole: nothing is cut from a backdrop by colour.
        var pale = Path.Combine(folder, "pale.png");
        var b = Render(board, "--sheet", pale, "--range", "8", "--views", "front", "--modes", "clay", "--ground", "250,250,250");
        Assert.InRange(Rows(pale, new Rgba32(250, 250, 250), b), lit - 1, lit + 1);
        // Two distances: the far row's figure is the near one's times 8/20.
        var c = Render(board, "--sheet", Path.Combine(folder, "two.png"), "--range", "8,20", "--views", "front", "--modes", "clay");
        Assert.Equal(143.3 * 8 / 20, (double)c["rows"]![1]!["figurePx"]!["board d"]!, 0);
        // --fov and the rest go with --range only; a view from above is no view at range.
        Assert.NotEqual(0, Program.Main(["render", board, "--sheet", light, "--fov", "60"]));
        Assert.NotEqual(0, Program.Main(["render", board, "--sheet", light, "--range", "8", "--views", "top"]));
        Assert.NotEqual(0, Program.Main(["render", board, "--sheet", light, "--range", "8", "--close", "0,0.6,0,0.2"]));
    }
}
