//
//  `islands` (IslandMap.cs, Program.Islands.cs): a tube in one island turns all the way round and is listed; the
//  proposed sharp edges part it into planes under the limit that run along it, never round it, and change nothing in
//  the file but `sharp` lines; --mark and --unmark.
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
        Assert.Equal(2, Program.Run(["islands", path]));

        Assert.Equal(0, Program.Run(["islands", path, "--split", "1"]));
        var map = IslandMap.Load(path);
        Assert.InRange(map.Islands.Count, 4, 6);
        Assert.All(map.Islands, i => Assert.True(i.Turn <= 40, i.Text));
        // Each plane runs the tube's whole length, and every line along it.
        Assert.All(map.Islands, i => Assert.Equal(1f, i.Hi.Y - i.Lo.Y, 3));
        Assert.All(map.Mesh.SharpEdges, e => Assert.NotEqual(map.Mesh.Vertices[e.A].Y, map.Mesh.Vertices[e.B].Y));

        Assert.Equal(2, Program.Run(["islands", path, "--unmark", "box:-1,-1,-1,1,2,1"]));
        Assert.DoesNotContain("sharp", File.ReadAllText(path));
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
