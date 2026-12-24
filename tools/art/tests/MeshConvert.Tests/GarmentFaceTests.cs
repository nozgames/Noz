//
//  The face seat on a known case: a plate, the front half of an egg, modelled narrower than the
//  generated biped's head and set into it. `hold seat=face` (and seat auto, from its shape) widens
//  it and pushes it out of the face to the gap; `under` lets it nearer with points under the skin;
//  a helmet-like cap closed at the back is not taken for a face plate. Held as placed in the head,
//  its rest fault is one fault, not one more in every row the bone carries it into.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using Xunit;

namespace MeshConvert.Tests;

public class GarmentFaceTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    // The head's skin (its dominant bone) as a box.
    private (Vector3 Lo, Vector3 Hi) HeadBox()
    {
        var body = Rigged.Load(tunic.Body);
        var head = body.Need("Head");
        var skin = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == head).Select(v => body.Mesh.P[v]).ToList();
        return (skin.Aggregate(Vector3.Min), skin.Aggregate(Vector3.Max));
    }

    // The front half of an ellipsoid (open at the back) or, `closed`, the whole of it but its bottom.
    private string Plate(string name, bool closed)
    {
        var (lo, hi) = HeadBox();
        var c = 0.5f * (lo + hi);
        var size = hi - lo;
        float rx = 0.38f * size.X, ry = 0.4f * size.Y, rz = 0.45f * size.Z;
        var centre = new Vector3(c.X, c.Y, c.Z + (closed ? 0 : 0.05f * size.Z));
        if (closed) (rx, ry, rz) = (0.62f * size.X, 0.55f * size.Y, 0.62f * size.Z);
        const int across = 16, up = 10;
        var vertices = new List<Vector3>();
        var faces = new List<int[]>();
        float a0 = closed ? -MathF.PI : -0.45f * MathF.PI, a1 = closed ? MathF.PI : 0.45f * MathF.PI;
        float t0 = closed ? -0.1f * MathF.PI : -0.4f * MathF.PI, t1 = closed ? 0.45f * MathF.PI : 0.4f * MathF.PI;
        var columns = closed ? across : across + 1;
        for (var i = 0; i <= up; i++)
            for (var j = 0; j < columns; j++)
            {
                var a = a0 + (a1 - a0) * j / across;
                var t = t0 + (t1 - t0) * i / up;
                vertices.Add(centre + new Vector3(rx * MathF.Sin(a) * MathF.Cos(t), ry * MathF.Sin(t), rz * MathF.Cos(a) * MathF.Cos(t)));
            }
        for (var i = 0; i < up; i++)
            for (var j = 0; j < across; j++)
            {
                int k = i * columns + j, k2 = i * columns + (j + 1) % columns;
                faces.Add([k, k2, k2 + columns, k + columns]);
            }
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "face_" + name);
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, name + "_static.mesh");
        File.WriteAllText(source, RigBench.StaticText(vertices, faces));
        return source;
    }

    private Built Build(string name, bool closed, Action<GarmentRecipe> edit)
    {
        var source = Plate(name, closed);
        var item = Path.Combine(Path.GetDirectoryName(source)!, name + ".mesh");
        return GarmentBuild.Run(new BuildOptions { Item = item, Source = source, Body = tunic.Body, Edit = (r, _, _) => edit(r) });
    }

    [Fact]
    public void APlateSetIntoTheFaceIsWidenedAndPushedOutToTheGap()
    {
        var built = Build("plate", false, r => r.Hold = new HoldRule { Bone = "Head", Seat = "face" });
        var face = built.Fit.Held!.Face!;
        Assert.Equal("face", built.Fit.Held.Seat);
        Assert.Equal(0, face.Under);
        Assert.InRange(face.Clearance, built.Recipe.Gap - 0.0005f, built.Recipe.Gap + 0.002f);
        Assert.True(face.Scale.X > 1.02f, $"not widened: {face.Scale}");
        Assert.Equal(1, face.Scale.Z);
        Assert.Contains(built.Fit.Notes, n => n.StartsWith("face: a face plate on Head", StringComparison.Ordinal));
        Assert.NotNull(face.Standoff!["regions"]);
        // The check holds the plate's shape against the scales the seat gave it, one an axis: wider
        // across than up is the seat's, not a rigid part changing shape.
        var json = Path.Combine(Path.GetDirectoryName(built.Item)!, "plate_check.json");
        Program.Main(["garment", "check", built.Item, "--json", json, "--clips", "none"]);
        var check = JsonNode.Parse(File.ReadAllText(json))!["items"]![0]!;
        Assert.True((double)check["rigidShapeChange"]! <= 0.0003, $"rigid shape change {check["rigidShapeChange"]} m");
        Assert.Equal("pass", (string)check["restStatus"]!);

        // Found from its shape with seat auto; the same seat.
        var auto = Build("plate_auto", false, r => r.Hold = new HoldRule { Bone = "Head" });
        Assert.Equal("face", auto.Fit.Held!.Seat);
        Assert.Equal(face.Push, auto.Fit.Held.Face!.Push, 4);

        // `under` lets it nearer, with that much of it under the skin at its nearest.
        var deep = built.Recipe.Gap + 0.004f;
        var under = Build("plate_under", false, r => r.Hold = new HoldRule { Bone = "Head", Seat = "face", Under = deep });
        Assert.True(under.Fit.Held!.Face!.Push < face.Push, $"{under.Fit.Held.Face.Push} not nearer than {face.Push}");
        Assert.InRange(under.Fit.Held.Face.Clearance, -0.0045f, -0.002f);
        Assert.True(under.Fit.Held.Face.Under > 0);

        // Read back as written.
        var text = under.Recipe.Write();
        Assert.Contains("hold bone=Head seat=face under=", text);
        Assert.Equal(text, GarmentRecipe.Parse(text, under.RecipePath).Write());
    }

    [Fact]
    public void ACapClosedAtTheBackIsNotAFacePlate()
    {
        var built = Build("cap", true, r => r.Hold = new HoldRule { Bone = "Head" });
        Assert.NotEqual("face", built.Fit.Held!.Seat);
        Assert.Null(built.Fit.Held.Face);
    }

    [Fact]
    public void ARigidItemsRestFaultIsOneFaultNotOneInEveryRow()
    {
        // The plate held as placed, set into the head: points under the skin at rest, and the bone
        // carries them into every row at the same depth.
        var built = Build("plate_placed", false, r => r.Hold = new HoldRule { Bone = "Head", Fit = false });
        var json = Path.Combine(Path.GetDirectoryName(built.Item)!, "check.json");
        Program.Main(["garment", "check", built.Item, "--json", json, "--clips", "none"]);
        var result = JsonNode.Parse(File.ReadAllText(json))!;
        var item = result["items"]?[0] ?? result;
        var rows = item["rows"]!.AsArray();
        var rest = rows.First(r => (string)r!["name"]! == "rest")!;
        Assert.True((int)rest["under"]! > 0, "the plate was meant to be in the head at rest");
        var faults = (item["faults"] ?? result["faults"])!.AsArray();
        Assert.DoesNotContain(faults, f => (string)f!["kind"]! == "own");
        Assert.Single(faults, f => (string)f!["kind"]! == "rest");
        Assert.All(rows.Where(r => (string)r!["name"]! != "rest" && (double)r!["ownDepth"]! > 0 && (double)r["ownDepth"]! <= (double)rest["underDepth"]! + 0.001),
            r => Assert.True((bool?)r!["ownIsRest"] == true));
    }
}
