//
//  `islands` (IslandMap.cs, Program.Islands.cs): a tube in one island turns all the way round and is listed; the
//  proposed sharp edges part it into planes under the limit that run along it, never round it, and change nothing in
//  the file but `sharp` lines; --mark and --unmark. What is inside a box doesn't count, a plane with a face folded off
//  is told from a bent one, and two halves of one form that meet on x = 0 are named.
//

using System.Text;
using Xunit;

namespace MeshConvert.Tests;

public class IslandTests
{
    private const int Sides = 12, Rings = 6;

    // A smooth open tube along Y, 1 m long.
    private static string Tube()
    {
        var text = new StringBuilder("version 1\npalette palette\nsmooth_angle 180\nvertices {\n");
        for (var r = 0; r < Rings; r++)
            for (var s = 0; s < Sides; s++)
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"    v {MathF.Cos(s * MathF.Tau / Sides) * 0.1f:0.#####} {r * 0.2f:0.#} {MathF.Sin(s * MathF.Tau / Sides) * 0.1f:0.#####}\n");
        text.Append("}\nfaces smooth=#true {\n");
        for (var r = 0; r + 1 < Rings; r++)
            for (var s = 0; s < Sides; s++)
                text.Append($"    f {r * Sides + s} {(r + 1) * Sides + s} {(r + 1) * Sides + (s + 1) % Sides} {r * Sides + (s + 1) % Sides} gradient=wood_brown\n");
        return text.Append("}\n").ToString();
    }

    private static string TubeFile()
    {
        var path = TestPaths.Scratch("tube.mesh");
        File.WriteAllText(path, Tube());
        return path;
    }

    [Fact]
    public void ALimbInOneIslandIsListedAndPartedAlongItself()
    {
        var path = TubeFile();
        Assert.True(Assert.Single(IslandMap.Load(path).Islands).Turn > 80);
        // Bent as a whole; a hint, so no failure.
        Assert.Null(IslandMap.Load(path).Folded(IslandMap.Load(path).Islands[0], 40));
        Assert.Equal(0, Program.Run(["islands", path]));

        Assert.Equal(0, Program.Run(["islands", path, "--split", "1"]));
        var map = IslandMap.Load(path);
        Assert.InRange(map.Islands.Count, 4, 6);
        Assert.All(map.Islands, i => Assert.True(i.Turn <= 40, i.Text));
        // Each plane runs the tube's whole length, and every line along it.
        Assert.All(map.Islands, i => Assert.Equal(1f, i.Hi.Y - i.Lo.Y, 3));
        Assert.All(map.Mesh.SharpEdges, e => Assert.NotEqual(map.Mesh.Vertices[e.A].Y, map.Mesh.Vertices[e.B].Y));

        Assert.Equal(0, Program.Run(["islands", path, "--unmark", "box:-1,-1,-1,1,2,1"]));
        Assert.DoesNotContain("sharp", File.ReadAllText(path));
    }

    private static IslandMap Map(string vertices, string faces, string edges = "")
    {
        var path = TestPaths.Scratch("form.mesh");
        File.WriteAllText(path, $"version 1\npalette palette\nsmooth_angle 180\nvertices {{\n{string.Concat(vertices.Split(';').Select(v => $"    v {v.Trim()}\n"))}}}\nfaces smooth=#true {{\n{string.Concat(faces.Split(';').Select(f => $"    f {f.Trim()} gradient=wood_brown\n"))}}}\n{edges}");
        return IslandMap.Of(MeshText.Read(path));
    }

    [Fact]
    public void WhatNobodySeesDoesNotCount()
    {
        var box = Map("-1 0 -1; 1 0 -1; 1 0 1; -1 0 1; -1 2 -1; 1 2 -1; 1 2 1; -1 2 1; -0.5 1 0; 0.5 1 0; 0.5 1.4 0; -0.5 1.4 0; 0.5 1.4 0.4; -0.5 1.4 0.4",
            "0 1 2 3; 7 6 5 4; 0 4 5 1; 1 5 6 2; 2 6 7 3; 3 7 4 0; 8 9 10 11; 11 10 12 13");
        var inside = box.Islands[box.Face[6]];
        Assert.Equal((0f, 0f), (inside.Seen, inside.Turn));
        Assert.Equal(box.Islands[box.Face[0]].Area, box.Islands[box.Face[0]].Seen, 3);
        // The same bend with nothing round it.
        var bare = Map("-0.5 1 0; 0.5 1 0; 0.5 1.4 0; -0.5 1.4 0; 0.5 1.4 0.4; -0.5 1.4 0.4", "0 1 2 3; 3 2 4 5");
        Assert.Equal(45f, Assert.Single(bare.Islands).Turn, 1);
        Assert.Null(bare.Folded(bare.Islands[0], 40));
    }

    [Fact]
    public void AFewFoldedFacesAreNoBentPlane()
    {
        // A plate a metre square, a strip of a tenth of it stood up at its edge.
        var map = Map("0 0 0; 1 0 0; 1 0 1; 0 0 1; 1 0.1 1; 0 0.1 1", "0 3 2 1; 3 5 4 2");
        var island = Assert.Single(map.Islands);
        Assert.InRange(island.Turn, 80, 90);
        Assert.Equal([1], map.Folded(island, 40)!);
        Assert.Null(map.Folded(island, 89));
    }

    [Theory]
    [InlineData(0.05f, true, 0f)]           // 5.7 degrees between the halves
    [InlineData(0.5f, false, 0f)]           // a ridge: meant
    [InlineData(0.05f, true, 0.0034f)]      // its middle not at 0
    public void ASeamDownTheMiddleIsNamed(float rise, bool seam, float x)
    {
        var at = FormattableString.Invariant($"{x - 1} 0 0; {x} {rise} 0; {x + 1} 0 0; {x - 1} 0 1; {x} {rise} 1; {x + 1} 0 1; {x} -1 0");
        const string Faces = "0 3 4 1; 1 4 5 2";
        var seams = Map(at, Faces, "edges {\n    sharp 1 4\n}\n").Seams(15);
        Assert.Equal(seam ? 1 : 0, seams.Count);
        if (seam) Assert.Equal(1f, seams[0].Length, 3);
        // One island over the middle has none; two that only lie against each other there do.
        Assert.Empty(Map(at, Faces).Seams(15));
        Assert.Equal(seam ? 1 : 0, Map(at + FormattableString.Invariant($"; {x} {rise} 0; {x} {rise} 1"), "0 3 4 1; 7 8 5 2").Seams(15).Count);
    }

    [Fact]
    public void MarksAreTheOnlyLinesItWrites()
    {
        var path = TubeFile();
        File.WriteAllText(path, File.ReadAllText(path) + "edges {\n    sharp 0 12\n}\n");
        var before = File.ReadAllText(path);
        Program.Run(["islands", path, "--mark", "1,13,25;0,12"]);
        var after = File.ReadAllText(path);
        Assert.Equal(before, after.Replace("    sharp 1 13\n    sharp 13 25\n", ""));
        // An edge that is sharp already gets no second mark.
        Assert.Equal([(0, 12), (1, 13), (13, 25)], IslandMap.Load(path).Mesh.SharpEdges.Select(e => (e.A, e.B)));
        Program.Run(["islands", path, "--unmark", "1,13"]);
        Assert.Equal([(0, 12), (13, 25)], IslandMap.Load(path).Mesh.SharpEdges.Select(e => (e.A, e.B)));
        // No edge of a face: refused, the file as it was.
        after = File.ReadAllText(path);
        Assert.NotEqual(0, Program.Run(["islands", path, "--mark", "0,30"]));
        Assert.Equal(after, File.ReadAllText(path));
    }
}
