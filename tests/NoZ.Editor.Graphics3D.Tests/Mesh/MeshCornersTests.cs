//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Named corners: in the file and only there format 3, through the operators, and in a merge of two edits.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshCornersTests
{
    private static readonly string Two = """
        version 3
        palette paint
        vertices {
            v 0 0 0 name=low.L
            v 1 0 0
            v 1 1 0 name="the tip"
            v 0 1 0 name=high.L { w Head 1 }
            v 2 0 0
        }
        faces {
            f 0 1 2 3 gradient=green
            f 1 4 2 gradient=green
        }

        """.ReplaceLineEndings("\n");

    private static MeshFile Parsed(string text) => MeshFile.Parse(text, "a.mesh");
    private static MeshSelection Points(MeshFile mesh, params int[] vertices)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        foreach (var v in vertices) selection.Set(new MeshElement(MeshElementKind.Vertex, v), true);
        return selection;
    }

    [Fact]
    public void ANameIsWrittenAsItWasRead()
    {
        var mesh = Parsed(Two);
        Assert.Equal(["low.L", "", "the tip", "high.L"], mesh.VertexNames);
        Assert.Equal(Two, mesh.Write());
        // Without a name the file is of the format it was.
        var without = mesh.WithNames(new Dictionary<int, string> { [0] = "", [2] = "", [3] = "" });
        Assert.Empty(without.VertexNames);
        Assert.StartsWith("version 1\n", without.Write());
        Assert.DoesNotContain("name=", without.Write());
        Assert.Contains("two vertices are named `low.L`", Assert.Single(Parsed(Two.Replace("high.L", "low.L").Replace(" { w Head 1 }", "")).Diagnostics).Message);
    }

    [Fact]
    public void ANameMeansTheLeftOneAndHasATwin()
    {
        var mesh = Parsed(Two);
        Assert.Equal(0, MeshCorners.Find(mesh, "low"));
        Assert.Equal(0, MeshCorners.Find(mesh, "low.L"));
        Assert.Equal(-1, MeshCorners.Find(mesh, "low.R"));
        Assert.Equal(-1, MeshCorners.Find(mesh, "lo"));
        Assert.Equal("low.R", MeshCorners.Other("low.L"));
        Assert.Equal("", MeshCorners.Other("chin"));
        Assert.True(MeshCorners.IsName("lid_2.R"));
        Assert.False(MeshCorners.IsName("2lid"));
        Assert.False(MeshCorners.IsName("a.b"));
        Assert.False(MeshCorners.IsName(".L"));
    }

    [Fact]
    public void TheOperatorsKeepTheNames()
    {
        var mesh = Parsed(Two);
        // Vertex 1 goes into 0, which has a name; 4 into 1, which hasn't: then into 2, whose name it keeps.
        var merged = MeshOps.Merge(mesh, Points(mesh, 0, 1), MeshMergeAt.Center);
        Assert.True(merged.Changed, merged.Message);
        Assert.Equal(["low.L", "the tip", "high.L"], merged.Mesh!.VertexNames);
        var taken = MeshOps.Weld(mesh, Points(mesh), [.. mesh.Vertices], new Dictionary<int, int> { [0] = 1 });
        Assert.Equal(["low.L", "the tip", "high.L"], taken.Mesh!.VertexNames);

        var renamed = MeshCorners.Rename(mesh, Points(mesh, 1), 1, "foot");
        Assert.Equal("foot", renamed.Mesh!.NameOf(1));
        Assert.Contains("already", MeshCorners.Rename(mesh, Points(mesh, 1), 1, "low.L").Message);
        Assert.Contains("no name", MeshCorners.Rename(mesh, Points(mesh, 1), 1, "4").Message);
    }

    [Fact]
    public void AMergePairsByTheNames()
    {
        // Mine moved a named corner far away, theirs put a vertex before it and painted.
        var mine = Two.Replace("v 0 0 0 name", "v -5 -5 3 name");
        var theirs = Two.Replace("vertices {\n", "vertices {\n    v 2 1 0\n").Replace("f 0 1 2 3 gradient=green", "f 1 2 3 4 gradient=red").Replace("f 1 4 2 gradient=green", "f 2 5 3 gradient=green\n    f 5 0 3 gradient=green");
        var result = MeshMerge.Merge(Two, mine, theirs, "a.mesh");
        Assert.True(result.Merged, result.Why);
        Assert.Empty(result.Clashes);
        var mesh = Parsed(result.Text!);
        Assert.Equal(new Vector3(-5, -5, 3), mesh.Vertices[MeshCorners.Find(mesh, "low.L")]);
        Assert.Equal(3, mesh.FaceCount);
        Assert.Contains(mesh.Faces, f => f.Gradient == "red" && f.Vertices.Contains(MeshCorners.Find(mesh, "low.L")));
    }

    [Fact]
    public void ANameGivenByBothIsMineAndTold()
    {
        var same = MeshMerge.Merge(Two, Two.Replace("low.L", "foot.L"), Two.Replace("low.L", "base.L"), "a.mesh");
        Assert.Equal("foot.L", Parsed(same.Text!).NameOf(0));
        Assert.Contains("named by both (`foot.L` is mine, `base.L` theirs)", Assert.Single(same.Clashes));
        // The one name for two corners.
        var two = MeshMerge.Merge(Two, Two.Replace("v 1 0 0\n", "v 1 0 0 name=new\n"), Two.Replace("v 2 0 0\n", "v 2 0 0 name=new\n"), "a.mesh");
        Assert.Contains("both gave the name `new`", Assert.Single(two.Clashes));
        Assert.Single(Parsed(two.Text!).VertexNames, "new");
    }
}
