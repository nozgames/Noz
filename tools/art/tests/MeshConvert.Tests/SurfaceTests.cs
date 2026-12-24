//
//  `surface` (Surface/): a face turned, a hole, a double and a face without area found and mended in
//  place; what an open back, a niche and a cloth are not; nothing worn shows its inside; and every model of the project no worse
//  than surface_known.txt says.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.Surface;
using Xunit;

namespace MeshConvert.Tests;

public class SurfaceTests
{
    private static readonly Vector3[] Corner = [new(0, 0, 0), new(1, 0, 0), new(1, 0, 1), new(0, 0, 1), new(0, 1, 0), new(1, 1, 0), new(1, 1, 1), new(0, 1, 1)];
    // Bottom, top, back, right, front, left: each seen from outside.
    private static readonly int[][] Box = [[0, 1, 2, 3], [4, 7, 6, 5], [0, 4, 5, 1], [1, 5, 6, 2], [2, 6, 7, 3], [3, 7, 4, 0]];

    private static string Mesh(IEnumerable<int[]> faces, IEnumerable<Vector3>? corners = null, string name = "box.mesh")
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        foreach (var c in corners ?? Corner) text.Append(CultureInfo.InvariantCulture, $"    v {c.X} {c.Y} {c.Z}\n");
        text.Append("}\nfaces part=body {\n");
        foreach (var f in faces) text.Append("    f ").AppendJoin(' ', f).Append(" gradient=wood_brown\n");
        var path = TestPaths.Scratch(name);
        File.WriteAllText(path, text.Append("}\n").ToString());
        return path;
    }

    private static int[] Turned(int[] face) => [face[0], .. face.Skip(1).Reverse()];

    private static SurfaceResult Look(string path, bool look = true) => SurfaceCheck.Run([path], look, 2).Results.Single();

    [Fact]
    public void AClosedBoxIsClean()
    {
        var box = Look(Mesh(Box));
        Assert.True(box.Clean, SurfaceCheck.Line(box));
        Assert.True(box.Sight.Count > 0);
    }

    [Fact]
    public void ATurnedFaceIsFoundAndTurnedBack()
    {
        var path = Mesh(Box.Select((f, k) => k == 3 ? Turned(f) : f));
        var found = Look(path);
        Assert.Equal([3], found.Turned);
        Assert.Contains(found.Shows, s => s.Turned && s.Pixels > 1000);
        Assert.Equal(2, Program.Main(["surface", path, "--edges"]));

        Assert.Equal(0, Program.Main(["surface", path, "--turn"]));
        Assert.Equal(File.ReadAllText(Mesh(Box)), File.ReadAllText(path));
        Assert.Equal(0, Program.Main(["surface", path]));
    }

    [Fact]
    public void AClosedPartInsideOutIsTurnedWhole()
    {
        Assert.Equal(6, Look(Mesh(Box.Select(Turned)), look: false).Turned.Count);
    }

    [Fact]
    public void AHoleIsFoundWithItsPlaceAndClosedInItsRimsColour()
    {
        var path = Mesh(Box.Where((_, k) => k != 4));
        var found = Look(path);
        Assert.Empty(found.Turned);
        var hole = Assert.Single(found.Shows);
        Assert.False(hole.Turned);
        Assert.True(Vector3.Distance(hole.At, new(0.5f, 0.5f, 1)) < 1e-4f, $"{hole.At}");

        Assert.Equal(0, Program.Main(["surface", path, "--cap", "0.5,0.5,1"]));
        var closed = Look(path);
        Assert.True(closed.Clean, SurfaceCheck.Line(closed));
        Assert.Equal(Corner.Length, closed.Mesh.File.Positions.Count);
        Assert.All(closed.Mesh.Gradient, g => Assert.Equal("wood_brown", g));
    }

    // A block without its back is a block with a hole, not one turned inside out; and a niche looks inward.
    [Fact]
    public void AnOpenBackAndANicheAreNotTurned()
    {
        Assert.Empty(Look(Mesh(Box.Where((_, k) => k != 2))).Turned);
        Assert.Empty(Look(Mesh(Box.Where((_, k) => k != 4).Select(Turned)), look: false).Turned);
    }

    [Fact]
    public void DoublesAndFacesWithoutAreaAreDropped()
    {
        int[][] extra = [[1, 2, 3, 0], [0, 1, 8]];
        var path = Mesh(Box.Concat(extra), [.. Corner, new(0.5f, 0, 0)]);
        var found = Look(path, look: false);
        Assert.Equal(1, found.SameWay);
        Assert.Single(found.Mesh.Flat);
        Assert.Equal(0, Program.Main(["surface", path, "--drop"]));
        Assert.Equal(Box.Length, Look(path, look: false).Mesh.File.Faces.Count);
    }

    // Two sheets back to back (grass, a cloth seen from both sides) are neither holes nor turned.
    [Fact]
    public void ASheetWithItsOwnBackIsNoFault()
    {
        var sheet = Look(Mesh([Box[4], Turned(Box[4])]));
        Assert.Empty(sheet.Turned);
        Assert.Empty(sheet.Shows);
        Assert.Equal((0, 1), (sheet.SameWay, sheet.BackToBack));
    }
}
