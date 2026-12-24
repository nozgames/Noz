//
//  `close` (Close.cs): a C closed in place. Synthetic Cs round the rigged biped's waist: a tube and a
//  channel (open toward the skin), one arm drooping at its end, as a worn item without a recipe (a
//  hand-edited master) and as a static mesh in a work folder (a draft); the refusals (a closed ring, a
//  sheet, a capped end without --trim); the file kept line for line round the change.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

public class CloseTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    private const int Rings = 40;
    private (float Cx, float Cz, float Rx, float Rz) _ellipse;          // the last C's centre line

    // A C round the waist: `coverage` degrees, its gap at the back (-z), its last quarter drooping
    // `droop` metres; a tube (8 round) or a channel (5 over 220 degrees, open toward the body).
    private string Make(string name, bool channel, bool worn, float coverage = 300, float droop = 0.012f, bool capped = false, bool sheet = false)
    {
        var rig = Rigged.Load(tunic.Body);
        var spine = rig.Need("Spine");
        var y0 = rig.Head[spine].Y;
        // The trunk at that height (not the hands hanging beside it): within twice the hips' half-width.
        var hipX = rig.Head[rig.Need("Hips")].X;
        var half = 2 * MathF.Abs(rig.Head[rig.Need("LeftUpLeg")].X - hipX);
        var near = rig.Mesh.P.Where(p => MathF.Abs(p.Y - y0) < 0.03f && MathF.Abs(p.X - hipX) < half).ToList();
        float x0 = near.Min(p => p.X), x1 = near.Max(p => p.X), z0 = near.Min(p => p.Z), z1 = near.Max(p => p.Z);
        float cx = 0.5f * (x0 + x1), cz = 0.5f * (z0 + z1), rx = 0.5f * (x1 - x0) + 0.03f, rz = 0.5f * (z1 - z0) + 0.03f;
        _ellipse = (cx, cz, rx, rz);
        var v = new List<Vector3>();
        var f = new List<int[]>();
        if (sheet)
        {
            // A flat patch on the back: a sheet, not a tube or a channel.
            for (var i = 0; i < 10; i++)
                for (var j = 0; j < 10; j++) v.Add(new Vector3(cx - 0.05f + 0.01f * i, y0 - 0.05f + 0.01f * j, z0 - 0.02f));
            for (var i = 0; i + 1 < 10; i++)
                for (var j = 0; j + 1 < 10; j++) f.Add([i * 10 + j, (i + 1) * 10 + j, (i + 1) * 10 + j + 1, i * 10 + j + 1]);
        }
        var around = channel ? 5 : 8;
        const float r = 0.008f;
        var start = (-90 + 0.5f * (360 - coverage)) * MathF.PI / 180;
        for (var i = 0; i < (sheet ? 0 : Rings); i++)
        {
            var u = i / (Rings - 1f);
            var a = start + u * coverage * MathF.PI / 180;
            var y = y0 - droop * Smooth((u - 0.75f) / 0.25f);
            var c = new Vector3(cx + rx * MathF.Cos(a), y, cz + rz * MathF.Sin(a));
            var t = Vector3.Normalize(new Vector3(-rx * MathF.Sin(a), 0, rz * MathF.Cos(a)));
            var n = Vector3.Normalize(new Vector3(c.X - cx, 0, c.Z - cz));
            n = Vector3.Normalize(n - Vector3.Dot(n, t) * t);
            var b = Vector3.Cross(t, n);
            for (var j = 0; j < around; j++)
            {
                var th = channel ? (-110 + 220f * j / (around - 1)) * MathF.PI / 180 : 2 * MathF.PI * j / around;
                v.Add(c + r * (MathF.Cos(th) * n + MathF.Sin(th) * b));
            }
        }
        var wrap = !channel;
        for (var i = 0; i + 1 < (sheet ? 0 : Rings); i++)
            for (var j = 0; j < (wrap ? around : around - 1); j++)
            {
                var k = (j + 1) % around;
                f.Add([i * around + j, i * around + k, (i + 1) * around + k, (i + 1) * around + j]);
            }
        if (capped)
            foreach (var ring in new[] { 0, Rings - 1 })
            {
                var centre = Vector3.Zero;
                for (var j = 0; j < around; j++) centre += v[ring * around + j] / around;
                v.Add(centre);
                for (var j = 0; j < around; j++)
                    f.Add(ring == 0 ? [ring * around + (j + 1) % around, ring * around + j, v.Count - 1] : [ring * around + j, ring * around + (j + 1) % around, v.Count - 1]);
            }
        var folder = Path.Combine(Path.GetDirectoryName(tunic.Body)!, "close_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".mesh");
        var text = RigBench.StaticText(v, f, f.Select(_ => "leather_brown").ToList());
        if (worn)
        {
            File.Copy(tunic.Body, Path.Combine(folder, "body.mesh"));
            var bone = rig.Bones[spine].Name;
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimStart().StartsWith("v ", StringComparison.Ordinal) ? l + $" {{ w {RigMath.KdlString(bone)} 1 }}" : l);
            text = string.Join('\n', lines).Replace("version 1\n", "version 1\nparent \"body.mesh\"\n");
        }
        File.WriteAllText(path, text);
        return path;
    }

    private static float Smooth(float x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    private static List<string> Lines(string path) => [.. File.ReadAllText(path).Replace("\r\n", "\n").Split('\n')];

    private static (List<string> V, List<string> F) Of(List<string> lines) =>
        (lines.Where(l => l.TrimStart().StartsWith("v ", StringComparison.Ordinal)).ToList(), lines.Where(l => l.TrimStart().StartsWith("f ", StringComparison.Ordinal)).ToList());

    // The part's edges after: in more than two faces, and open (one face).
    private static (int Over, int Open, float Coverage) Edges(string path)
    {
        var file = RigFile.Read(path);
        var mesh = RigMesh.Build(file.Vertices, file.Faces);
        var count = new Dictionary<(int, int), int>();
        var edges = new List<(int, int)>();
        foreach (var poly in mesh.Faces)
            for (var k = 0; k < poly.Length; k++)
            {
                int a = poly[k], b = poly[(k + 1) % poly.Length];
                edges.Add((a, b));
                var key = a < b ? (a, b) : (b, a);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        return (count.Count(e => e.Value > 2), count.Count(e => e.Value == 1), Cut.PartShapeOf(mesh.P, edges).Coverage);
    }

    // The original lines kept: every face line in order (the new ones after), every vertex line as it
    // was or (the blended stretch) with only its x y z changed; nothing else changed.
    private static int Kept(List<string> before, List<string> after)
    {
        var (bv, bf) = Of(before);
        var (av, af) = Of(after);
        Assert.True(av.Count > bv.Count);
        Assert.True(af.Count > bf.Count);
        Assert.Equal(bf, af.Take(bf.Count).ToList());
        var moved = 0;
        for (var k = 0; k < bv.Count; k++)
        {
            if (bv[k] == av[k]) continue;
            moved++;
            Assert.Equal(string.Join(' ', bv[k].Trim().Split(' ').Skip(4)), string.Join(' ', av[k].Trim().Split(' ').Skip(4)));
        }
        Assert.Equal(before.Where(l => !l.TrimStart().StartsWith("v ", StringComparison.Ordinal) && !l.TrimStart().StartsWith("f ", StringComparison.Ordinal)).ToList(),
                     after.Where(l => !l.TrimStart().StartsWith("v ", StringComparison.Ordinal) && !l.TrimStart().StartsWith("f ", StringComparison.Ordinal)).ToList());
        return moved;
    }

    [Fact]
    public void ATubeOnAMasterIsClosedIntoARingOnTheSkin()
    {
        var item = Make("belt", channel: false, worn: true);
        Assert.True(GarmentFinal.Is(item));
        var before = Lines(item);
        // The drooping stretch is the last quarter of the arm: a blend about as long re-lays it.
        var (result, report) = Close.Run(item, new CloseOptions { Part = 0, Blend = 0.18f }, _ => { });
        Assert.Contains("a C", report.Before);
        InPlace.Write(item, result, _ => { });
        var after = Lines(item);
        var moved = Kept(before, after);
        Assert.True(moved > 0, "the blend re-laid the arms' last stretch");
        Assert.Equal(moved, report.Moved);
        var (over, open, coverage) = Edges(item);
        Assert.Equal(0, over);
        Assert.Equal(0, open);
        Assert.Equal(360, coverage);
        Assert.Equal("a ring (all the way round)", report.After);
        Assert.InRange(report.Section.X / report.BeltSection.X, 0.8f, 1.25f);
        Assert.InRange(report.Section.Y / report.BeltSection.Y, 0.8f, 1.25f);

        // The new vertices: weighted (4 at most, summing to 1), none under the skin, the bridge smooth.
        var body = Rigged.Load(Worn.Read(item)!.BodyPath);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var file = RigFile.Read(item);
        var weights = file.Weights();
        var added = Enumerable.Range(before.Count(l => l.TrimStart().StartsWith("v ", StringComparison.Ordinal)), file.Vertices.Count - Of(before).V.Count).ToList();
        Assert.Equal(report.Added, added.Count);
        foreach (var v in added)
        {
            Assert.InRange(weights[v].Length, 1, 4);
            Assert.InRange(weights[v].Sum(w => w.W), 0.999f, 1.001f);
            Assert.True(skin.Signed(file.Vertices[v], out _) > 0, $"vertex {v} under the skin");
        }
        // Each section's middle along the bridge turns gently (no kink at the joins or between).
        var centres = added.Chunk(8).Select(c => c.Aggregate(Vector3.Zero, (s, v) => s + file.Vertices[v] / c.Length)).ToList();
        for (var k = 1; k + 1 < centres.Count; k++)
        {
            var turn = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(centres[k] - centres[k - 1]), Vector3.Normalize(centres[k + 1] - centres[k])), -1, 1)) * 180 / MathF.PI;
            Assert.True(turn < 25, $"the bridge turns {turn:0} degrees at section {k}");
        }
        // The droop evened out: the bridge's lowest section within a few mm of the belt's height at its start.
        var low = file.Vertices.Take(8).Average(p => p.Y) - centres.Min(c => c.Y);
        Assert.True(low < 0.009f, $"the bridge's lowest section {low * 1000:0.0} mm under the belt's height");
    }

    [Fact]
    public void AChannelKeepsItsOpenSideToTheSkin()
    {
        var item = Make("strap", channel: true, worn: true);
        var before = Lines(item);
        Assert.Equal(0, Program.Main(["garment", "close", item, "--part", "0", "--blend", "0.03"]));
        Kept(before, Lines(item));
        var (over, open, coverage) = Edges(item);
        Assert.Equal(0, over);
        Assert.True(open > 0, "a channel keeps its two lips open");
        Assert.Equal(360, coverage);
        // The bridge's lips are nearer the skin than its middle.
        var body = Rigged.Load(Worn.Read(item)!.BodyPath);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var file = RigFile.Read(item);
        var first = Of(before).V.Count;
        var sections = Enumerable.Range(first, file.Vertices.Count - first).Chunk(5).ToList();
        Assert.NotEmpty(sections);
        foreach (var s in sections)
        {
            float lips = 0.5f * (skin.Signed(file.Vertices[s[0]], out _) + skin.Signed(file.Vertices[s[^1]], out _)), middle = skin.Signed(file.Vertices[s[2]], out _);
            Assert.True(lips < middle, $"lips {lips * 1000:0.0} mm off the skin, middle {middle * 1000:0.0}");
        }
    }

    [Fact]
    public void AStaticCIsClosedAlongItsOwnCurve()
    {
        var mesh = Make("ring_static", channel: false, worn: false, droop: 0);
        var before = Lines(mesh);
        Assert.Equal(0, Program.Main(["close", mesh, "--part", "0", "--blend", "0"]));
        ReadsBack(mesh);
        Assert.Equal(0, Kept(before, Lines(mesh)));
        var (over, open, coverage) = Edges(mesh);
        Assert.Equal((0, 0, 360f), (over, open, coverage));
        // On the C's own ellipse: the bridge's sections as far from its middle as the C's at that angle (within a few mm).
        var file = RigFile.Read(mesh);
        var first = Of(before).V.Count;
        var (cx, cz, rx, rz) = _ellipse;
        var middle = new Vector3(cx, 0, cz);
        foreach (var s in Enumerable.Range(first, file.Vertices.Count - first).Chunk(8))
        {
            var c = s.Aggregate(Vector3.Zero, (sum, v) => sum + file.Vertices[v] / s.Length) - middle;
            var a = MathF.Atan2(c.Z / rz, c.X / rx);
            var want = new Vector2(rx * MathF.Cos(a), rz * MathF.Sin(a)).Length();
            Assert.InRange(new Vector2(c.X, c.Z).Length() / want, 0.95f, 1.05f);
        }
        Assert.DoesNotContain(File.ReadAllText(mesh).Split('\n'), l => l.TrimStart().StartsWith("v ", StringComparison.Ordinal) && l.Contains('{'));
    }

    [Fact]
    public void ARingASheetAndACappedEndAreRefusedATrimOpensTheCap()
    {
        string Refused(string path)
        {
            var text = File.ReadAllText(path);
            var e = Assert.Throws<ArgumentException>(() => Close.Run(path, new CloseOptions { Part = 0 }, _ => { }));
            Assert.Equal(2, Program.Main(["close", path, "--part", "0"]));
            Assert.Equal(text, File.ReadAllText(path));
            return e.Message;
        }
        Assert.Contains("all the way round", Refused(Make("full", channel: false, worn: false, coverage: 360)));
        Assert.Contains("sheet", Refused(Make("flat", channel: false, worn: false, sheet: true)));
        var capped = Make("capped", channel: false, worn: true, capped: true);
        Assert.Contains("--trim", Refused(capped));
        Assert.Contains("has parts 0..0", Assert.Throws<ArgumentException>(() => Close.Run(capped, new CloseOptions { Part = 3 }, _ => { })).Message);

        // Cut back, the cap's vertices are used again by the bridge: every vertex on a face, none appended twice.
        var count = RigFile.Read(capped).Vertices.Count;
        Assert.Equal(0, Program.Main(["close", capped, "--part", "0", "--trim", "0.02", "--blend", "0.03"]));
        ReadsBack(capped);
        var file = RigFile.Read(capped);
        var used = new bool[file.Vertices.Count];
        foreach (var f in file.Faces)
            foreach (var c in f) used[c] = true;
        Assert.All(used, Assert.True);
        Assert.True(file.Vertices.Count > count);
        var (over, open, coverage) = Edges(capped);
        Assert.Equal((0, 0, 360f), (over, open, coverage));
    }

    // What close wrote, the editor reads back unchanged (MeshFile.Write's form).
    private static void ReadsBack(string mesh)
    {
        var text = File.ReadAllText(mesh);
        Assert.Equal(text, NoZ.Editor.Graphics3D.MeshFile.Parse(text, mesh).Write());
    }
}
