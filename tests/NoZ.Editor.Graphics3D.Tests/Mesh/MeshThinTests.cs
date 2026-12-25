//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Rows taken out of one island (MeshThin.cs): quads stay quads, nothing opens, the border keeps its points or
//  loses them on both sides at once, and what a joint or the shape needs stays and is named.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshThinTests
{
    // n by n quads, one by one, from x0 on. Bones a and b when there are weights: how much of b at x.
    private static MeshFile Grid(int n, Func<float, float, float>? rise = null, Func<int, int, string>? paint = null, Func<float, float>? weight = null, string more = "", int deep = 0)
    {
        if (deep == 0) deep = n;
        var text = new StringBuilder("version 1\npalette palette\n");
        if (weight != null) text.Append("bones {\n    bone a { head 0 0 0; rot 0 0 0; length 1 }\n    bone b parent=a { head 4 0 0; rot 0 0 0; length 1 }\n}\n");
        text.Append("vertices {\n");
        for (var z = 0; z <= deep; z++)
            for (var x = 0; x <= n; x++)
            {
                var b = weight?.Invoke(x) ?? 0f;
                text.Append(FormattableString.Invariant($"    v {x} {rise?.Invoke(x, z) ?? 0f} {z}{(weight == null ? "" : b <= 0f ? " { w a 1 }" : b >= 1f ? " { w b 1 }" : $" {{ w a {1f - b}; w b {b} }}")}\n"));
            }
        text.Append("}\nfaces {\n");
        for (var z = 0; z < deep; z++)
            for (var x = 0; x < n; x++)
                text.Append($"    f {z * (n + 1) + x} {(z + 1) * (n + 1) + x} {(z + 1) * (n + 1) + x + 1} {z * (n + 1) + x + 1} {paint?.Invoke(x, z) ?? "gradient=stone tone=0.5"}\n");
        return MeshFile.Parse(text.Append("}\n").Append(more).ToString(), "test.mesh");
    }

    private static MeshThinResult Thin(MeshFile mesh, Func<MeshFace, bool>? which = null, MeshThinOptions? options = null)
    {
        var made = MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [.. mesh.Faces.Select(which ?? (_ => true))], options);
        Assert.Equal(mesh.Faces.Count(f => f.Vertices.Length != 4), made.Mesh.Faces.Count(f => f.Vertices.Length != 4));
        Assert.Equal(Area(mesh), Area(made.Mesh), Area(mesh) * 0.01f);
        Assert.Equal(made.Mesh.Write(), MeshFile.Parse(made.Mesh.Write(), "test.mesh").Write());
        // Open edges are where they were: nowhere but on its four sides.
        var t = made.Topology;
        var (most, deepest) = (mesh.Vertices.Max(v => v.X), mesh.Vertices.Max(v => v.Z));
        for (var e = 0; e < t.Edges.Length; e++)
            if (t.EdgeFaces(e).Length == 1)
                Assert.True(Side(t.Positions[t.Edges[e].A], t.Positions[t.Edges[e].B]), $"open between {t.Positions[t.Edges[e].A]} and {t.Positions[t.Edges[e].B]}");
            else Assert.Equal(2, t.EdgeFaces(e).Length);
        return made;

        bool Side(Vector3 a, Vector3 b) => (a.X == b.X && (a.X == 0f || a.X == most)) || (a.Z == b.Z && (a.Z == 0f || a.Z == deepest));
        static float Area(MeshFile mesh) => mesh.Faces.Sum(f => MathF.Abs(MeshNormals.Newell(mesh.Vertices, f.Vertices).Y)) / 2f;
    }

    private static bool OnSide(Vector3 v, float n) => v.X == 0f || v.Z == 0f || v.X == n || v.Z == n;

    [Fact]
    public void TheBorderKeepsItsPoints()
    {
        var mesh = Grid(12);
        var made = Thin(mesh);
        Assert.True(made.Changed && made.FacesAfter < 100, $"{made.FacesAfter} faces are left");
        Assert.Equal((144, made.FacesAfter), (made.Faces, made.Mesh.FaceCount));
        Assert.Equal(mesh.Vertices.Where(v => OnSide(v, 12)).ToHashSet(), made.Mesh.Vertices.Where(v => OnSide(v, 12)).ToHashSet());
        Assert.True(made.Furthest < 1e-4f);
        // Along one way only: the other lines are all there still.
        var some = Thin(Grid(12, (x, _) => MathF.Abs(x - 6f) * 0.5f));
        Assert.True(some.Changed && some.Left[MeshThinLeft.Shape] > 0);
        Assert.Contains(some.Mesh.Vertices, v => v.X == 6f && v.Y == 0f);
    }

    [Fact]
    public void ItStopsAtTheChosenFaces()
    {
        // Two colours, side by side.
        var mesh = Grid(8, paint: (x, _) => x < 4 ? "gradient=stone tone=0.5" : "gradient=wood tone=0.5");
        var made = Thin(mesh, f => f.Gradient == "stone", new MeshThinOptions { Border = true });
        // The lines along z within the left one go, from open edge to open edge; those along x would run on into the right one.
        Assert.Equal((32, 8), (made.Faces, made.FacesAfter));
        Assert.Equal(Told(mesh, "wood"), Told(made.Mesh, "wood"));
        Assert.Equal([0f, 4f], made.Mesh.Faces.Where(f => f.Gradient == "stone").SelectMany(f => f.Vertices).Select(v => made.Mesh.Vertices[v].X).Distinct().Order());
        // With both chosen they go, over the border between the two.
        Assert.Equal(2, Thin(mesh, options: new MeshThinOptions { Border = true }).FacesAfter);
        // No further than asked.
        var some = Thin(mesh, f => f.Gradient == "stone", new MeshThinOptions { Border = true, To = 16 });
        Assert.Equal(16, some.FacesAfter);

        static string[] Told(MeshFile mesh, string of) => [.. mesh.Faces.Where(f => f.Gradient == of).Select(f => string.Join(' ', f.Vertices.Select(v => mesh.Vertices[v]).OrderBy(v => v.X).ThenBy(v => v.Z)))];
    }

    [Fact]
    public void OnlyRowsOfOneWay()
    {
        var mesh = Grid(8, deep: 6);
        // 8 wide and 6 deep: along is x.
        foreach (var (rows, left) in ((MeshThinRows, int)[])[(MeshThinRows.Along, 8), (MeshThinRows.Across, 6)])
            Assert.Equal(left, Thin(mesh, options: new MeshThinOptions { Border = true, Rows = rows }).FacesAfter);
    }

    // The weights go from one bone to the other between x 4 and 8.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RowsThatAJointStretchesStay(bool border)
    {
        var made = Thin(Grid(12, weight: x => Math.Clamp((x - 4f) / 4f, 0f, 1f)), options: new MeshThinOptions { Border = border });
        Assert.True(made.Changed);
        // Each of its lines is there from end to end; only what runs over the bend, along the limb, goes.
        for (var x = 4; x <= 8; x++)
        {
            var line = made.Mesh.Vertices.Where(v => v.X == x).Select(v => v.Z).Order().ToArray();
            Assert.Equal((0f, 12f), (line[0], line[^1]));
            Assert.Equal(made.Mesh.Vertices.Count(v => v.X == 6f), line.Length);
        }
        Assert.True(made.Left[MeshThinLeft.Joint] >= 3);
        Assert.All(made.Joints.Keys, j => Assert.True(j is "a" or "b"));
        Assert.Contains("held by a joint: ", made.Say());
        Assert.True(made.Furthest < 1e-4f);
        // Weights are on every vertex still, one in sum.
        for (var v = 0; v < made.Mesh.Vertices.Count; v++) Assert.Equal(1f, made.Mesh.WeightsOf(v)!.Sum(w => w.Weight), 1e-3f);
    }

    // ---- in motion ----

    // A clip of the two bones: what b does at each frame, a stays.
    private static MeshMotionClip Clip(string name, int frames, Func<int, Matrix4x4> b) =>
        new(name, ["a", "b"], [.. Enumerable.Range(0, frames).Select(f => (float)f)], [.. Enumerable.Range(0, frames).Select(f => (Matrix4x4[])[Matrix4x4.Identity, b(f)])]);

    private static Matrix4x4 Bent(float degrees, float x = 6f) => Matrix4x4.CreateRotationZ(degrees * (MathF.PI / 180f), new Vector3(x, 0f, 0f));

    private static Vector3 At(MeshFile mesh, int v, MeshMotionClip clip, int frame) =>
        mesh.WeightsOf(v)!.Aggregate(Vector3.Zero, (sum, w) => sum + Vector3.Transform(mesh.Vertices[v], clip.Skin[frame][Array.IndexOf(clip.Joints, w.Bone)]) * w.Weight);

    // How far any point of the old surface is from the new one: every point against every face, one pose after the other.
    private static float Furthest(MeshFile old, MeshFile now, params MeshMotionClip[] clips)
    {
        var most = 0f;
        foreach (var clip in clips)
            for (var f = 0; f < clip.Frames.Length; f++)
            {
                Vector3[] was = [.. old.Vertices.Select((_, v) => At(old, v, clip, f))], its = [.. now.Vertices.Select((_, v) => At(now, v, clip, f))];
                foreach (var p in was) most = MathF.Max(most, now.Faces.Min(q => q.Vertices is var v ? MathF.Min(MeshDistance.Squared(p, its[v[0]], its[v[1]], its[v[2]]), MeshDistance.Squared(p, its[v[0]], its[v[2]], its[v[3]])) : 0f));
            }
        return MathF.Sqrt(most);
    }

    // The weights change over five rows. Where the bones go together nothing is seen of that and all rows go; where one bends, those
    // stay that make the bend, and what went is nowhere further off than allowed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARowStaysForWhatMovesAndNotForItsWeights(bool border)
    {
        var mesh = Grid(12, weight: x => Math.Clamp((x - 4f) / 4f, 0f, 1f));
        var still = Clip("walk", 50, _ => Matrix4x4.Identity);
        var made = Thin(mesh, options: new MeshThinOptions { Border = border, Clips = [still] });
        Assert.True(border ? made.FacesAfter == 1 : made.FacesAfter < 100, made.Say());
        Assert.Equal((1, 50), (made.Clips, made.Frames));
        var bend = Clip("bend", 300, f => Bent(MathF.Max(0f, f - 200f)));
        made = Thin(mesh, options: new MeshThinOptions { Border = border, Clips = [still, bend] });
        Assert.True(made.Changed && made.Left[MeshThinLeft.Motion] >= 3, made.Say());
        Assert.InRange(Furthest(mesh, made.Mesh, bend), 0f, 0.00205f);
        Assert.Contains("would show in motion, as by", made.Say());
        for (var x = 4; x <= 8; x++) Assert.Contains(made.Mesh.Vertices, v => v.X == x);
        Assert.All(made.Mesh.Vertices.Select((_, v) => made.Mesh.WeightsOf(v)!.Sum(w => w.Weight)), sum => Assert.Equal(1f, sum, 1e-3f));
    }

    // One frame in thousands is enough for a row, and where something went it is named with the frame that shows it most.
    [Fact]
    public void OneFrameOfOneClipKeepsARow()
    {
        var mesh = Grid(8, weight: x => x == 4f ? 0.1f : 0f);
        MeshMotionClip Lift(float by) => Clip("dive", 3000, f => Matrix4x4.CreateTranslation(0f, f == 1234 ? by : 0f, 0f));
        var kept = Thin(mesh, options: new MeshThinOptions { Border = true, Clips = [Lift(0.148f)] });
        Assert.Contains(kept.Mesh.Vertices, v => v.X == 4f);
        Assert.Equal((0.0148f, "dive", 1234f), (MathF.Round(kept.Worst.Off, 4), kept.Worst.Clip, kept.Worst.Frame));
        Assert.Contains("14.8 mm in dive:1234 (over a", kept.Say().Replace("(over b", "(over a"));
        var gone = Thin(mesh, options: new MeshThinOptions { Border = true, Clips = [Lift(0.017f)] });
        Assert.Equal(1, gone.FacesAfter);
        Assert.Contains("14 rows of 14 out, 64 faces are 1, most 1.7 mm in dive:1234 (1 clips, 3000 frames looked at)", gone.Say());
    }

    // An arch whose every row alone is hardly off the line between its neighbours: many out are.
    [Fact]
    public void RowsAreJudgedTogether()
    {
        var mesh = Grid(24, (x, _) => 0.0015f * (x - 12f) * (x - 12f), weight: x => x / 24f);
        var clip = Clip("wave", 40, f => Bent(f * 0.01f, 12f));
        var made = Thin(mesh, options: new MeshThinOptions { Border = true, Clips = [clip] });
        Assert.True(made.Changed && made.FacesAfter > 4, made.Say());
        var off = Furthest(mesh, made.Mesh, clip);
        Assert.InRange(off, 0.0005f, 0.00205f);
        Assert.True(MathF.Abs(off - made.Posed) < 2e-4f, $"{off} {made.Say()}");
    }

    // A dent in an outline or in the border of two colours lies on the surface there is left: it shows all the same.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void AnOutlineAndABorderAreHeldAsLines(int z)
    {
        foreach (var (dent, stays) in ((float, bool)[])[(0.01f, true), (0.001f, false)])
        {
            var mesh = Grid(8, paint: (_, row) => row < 4 ? "gradient=stone tone=0.5" : "gradient=wood tone=0.5");
            for (var v = 0; v < mesh.Vertices.Count; v++) if (mesh.Vertices[v] is { X: 4f } p && p.Z == z) mesh.Vertices[v] = p with { Z = z + dent };
            var made = MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [.. mesh.Faces.Select(_ => true)], new MeshThinOptions { Border = true });
            Assert.Equal(stays, made.Mesh.Vertices.Any(v => v.X == 4f));
            // The points beside it stay too: the line from there to the dent is another one than the line there was.
            Assert.Equal(stays ? 8 : 2, made.FacesAfter);
        }
    }

    // What only one side's motion needs stays on both.
    [Fact]
    public void BothSidesStayAlike()
    {
        var mesh = Grid(12, weight: x => x is >= 8f and <= 10f ? 0.5f : 0f);
        for (var v = 0; v < mesh.Vertices.Count; v++) mesh.Vertices[v] -= new Vector3(6f, 0f, 0f);
        var made = MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [.. mesh.Faces.Select(_ => true)], new MeshThinOptions { Border = true, Clips = [Clip("one", 30, f => Matrix4x4.CreateTranslation(0f, f * 0.01f, 0f))] });
        var rows = made.Mesh.Vertices.Select(v => v.X).Distinct().Order().ToArray();
        Assert.True(made.Changed && rows.Length > 2, made.Say());
        Assert.Equal(rows, rows.Select(x => -x).Order());
    }

    [Fact]
    public void NothingGoesOverAMarkOrUnevenPaintAndItSaysWhy()
    {
        var marks = "edges {\n" + string.Concat(Enumerable.Range(0, 8).Select(z => $"    sharp {z * 9 + 4} {(z + 1) * 9 + 4}\n")) + "}\n";
        var made = Thin(Grid(8, more: marks), options: new MeshThinOptions { Border = true });
        Assert.Equal(2, made.Mesh.FaceCount);
        var edge = Assert.Single(made.Mesh.SharpEdges);
        Assert.Equal((4f, 4f), (made.Mesh.Vertices[edge.A].X, made.Mesh.Vertices[edge.B].X));
        // A corner of another tone in the middle.
        var spot = Grid(8, paint: (x, z) => (x, z) switch { (3, 3) => "gradient=stone { tone 0.5 0.5 0.9 0.5 }", _ => "gradient=stone tone=0.5" });
        made = Thin(spot, options: new MeshThinOptions { Border = true });
        Assert.Contains(made.Mesh.Vertices, v => v is { X: 4f, Z: 4f });
        Assert.True(made.Left[MeshThinLeft.Paint] > 0);
    }

    // A second layer that ends on the same open edge: thinned alone, light would come through between the two.
    [Fact]
    public void AnOpenEdgeWithALiningKeepsItsPoints()
    {
        var text = Grid(6).Write();
        var mesh = MeshFile.Parse(text, "test.mesh");
        var first = mesh.Vertices.Count;
        for (var x = 0; x <= 6; x++) mesh.Vertices.Add(new Vector3(x, 0f, 0f));
        for (var x = 0; x <= 6; x++) mesh.Vertices.Add(new Vector3(x, -1f, 0f));
        for (var x = 0; x < 6; x++) mesh.Groups[0].Faces.Add(MeshFile.Parse(text, "test.mesh").Faces.First() is var face ? With(face, [first + x, first + x + 1, first + 8 + x, first + 7 + x]) : null!);
        var made = MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [.. mesh.Faces.Select((_, f) => f < 36)], new MeshThinOptions { Border = true });
        for (var x = 0; x <= 6; x++) Assert.Equal(2, made.Mesh.Vertices.Count(v => v == new Vector3(x, 0f, 0f)));

        static MeshFace With(MeshFace face, int[] vertices)
        {
            face.Vertices = vertices;
            return face;
        }
    }

    [Fact]
    public void WhatIsKeptStaysWhateverTheMeasureSays()
    {
        var mesh = Grid(12);
        var made = Thin(mesh, options: new MeshThinOptions { Border = true, Kept = [.. mesh.Vertices.Select(v => v.X == 6f)] });
        // All its points stay, and with them every row across.
        Assert.Equal(13, made.Mesh.Vertices.Count(v => v.X == 6f));
        Assert.Equal((24, 12), (made.FacesAfter, made.Left[MeshThinLeft.Joint]));
    }

    [Fact]
    public void ANamedCornerHoldsItsRows()
    {
        var mesh = Grid(12).WithNames(new Dictionary<int, string> { [6 * 13 + 6] = "brow" });
        foreach (var border in (bool[])[false, true])
        {
            var made = Thin(mesh, options: new MeshThinOptions { Border = border });
            Assert.True(made.Changed && made.Left.ContainsKey(MeshThinLeft.Named), $"border {border}: {made.Say()}");
            Assert.Equal(new Vector3(6f, 0f, 6f), made.Mesh.Vertices[MeshCorners.Find(made.Mesh, "brow")]);
        }
    }

    // Rings round a tube, each closed over four edges a point but for one, where a mark comes along the tube from its end and stops: the
    // ring is not round there. From whichever of its points it is followed.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public void ARingThatAMarkEndsOnKeepsThatPoint(int turn)
    {
        const int Round = 16, Rows = 6;
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var y = 0; y <= Rows; y++)
            for (var x = 0; x < Round; x++) text.Append(FormattableString.Invariant($"    v {MathF.Cos(x * MathF.Tau / Round)} {y} {MathF.Sin(x * MathF.Tau / Round)}\n"));
        text.Append("}\nfaces {\n");
        for (var y = 0; y < Rows; y++)
            for (var i = 0; i < Round; i++)
            {
                var x = (i + turn) % Round;
                text.Append($"    f {y * Round + x} {(y + 1) * Round + x} {(y + 1) * Round + (x + 1) % Round} {y * Round + (x + 1) % Round} gradient=stone tone=0.5\n");
            }
        var mark = 3 * Round + 3;
        var mesh = MeshFile.Parse(text.Append($"}}\nedges {{\n    sharp {mark - Round} {mark}\n    sharp {mark - 2 * Round} {mark - Round}\n    sharp {mark - 3 * Round} {mark - 2 * Round}\n}}\n").ToString(), "test.mesh");
        foreach (var border in (bool[])[false, true])
        {
            var made = MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [.. mesh.Faces.Select(_ => true)], new MeshThinOptions { Border = border });
            Assert.True(!border || made.Changed, made.Say());
            Assert.Contains(mesh.Vertices[mark], made.Mesh.Vertices);
            Assert.Equal(made.Mesh.Write(), MeshFile.Parse(made.Mesh.Write(), "test.mesh").Write());
            // Open at both ends alone, and nowhere three faces on an edge.
            var t = made.Topology;
            for (var e = 0; e < t.Edges.Length; e++)
                if (t.EdgeFaces(e).Length == 1) Assert.True(t.Positions[t.Edges[e].A].Y == t.Positions[t.Edges[e].B].Y && t.Positions[t.Edges[e].A].Y is 0f or Rows);
                else Assert.Equal(2, t.EdgeFaces(e).Length);
        }
    }

    [Fact]
    public void TheEditorsCommandTakesSelectedFacesOnly()
    {
        var mesh = Grid(12);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        Assert.False(MeshOps.Thin(mesh, selection).Changed);
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, Enumerable.Range(0, 72), MeshSelectOp.Set);
        foreach (var made in (MeshOpResult[])[MeshOps.Thin(mesh, selection), MeshOps.ThinBorder(mesh, selection)])
        {
            Assert.True(made.Changed);
            Assert.InRange(made.Selection!.FaceCount, 1, 71);
            Assert.All(made.Selection.SelectedFaces(), f => Assert.True(made.Topology!.FaceCenter(f).Z < 6f));
        }
        // Triangles have no rows, and that is what it says.
        var uncut = MeshFile.Parse("version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n}\nfaces {\n    f 0 1 2 gradient=stone tone=0.5\n}\n", "test.mesh");
        Assert.Contains("make quads of them first", Thin1(uncut).Say());

        static MeshThinResult Thin1(MeshFile mesh) => MeshThin.Make(mesh, new MeshSelection(MeshTopology.Build(mesh)), [true]);
    }
}
