//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Planes: named groups of faces (`plane=`), what naming one does to its border, its inside and its colour
//  (MeshPlanes), and two at one mesh who both name some (MeshMerge).
//

using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPlanesTests
{
    // A strip of `n` squares along x, bent by `degrees` more at each line: face f lies between lines f and f + 1.
    private static MeshFile Strip(int n, float degrees = 0f, string more = "", string edges = "", string faces = "faces")
    {
        var text = new StringBuilder($"version 1\npalette palette\n{more}vertices {{\n");
        float x = 0f, y = 0f;
        for (var i = 0; i <= n; i++)
        {
            text.Append(FormattableString.Invariant($"    v {x:0.####} {y:0.####} 0\n    v {x:0.####} {y:0.####} 1\n"));
            var angle = i * degrees * MathF.PI / 180f;
            (x, y) = (x + MathF.Cos(angle), y - MathF.Sin(angle));
        }
        text.Append($"}}\n{faces} {{\n");
        for (var i = 0; i < n; i++) text.Append(FormattableString.Invariant($"    f {2 * i} {2 * i + 1} {2 * i + 3} {2 * i + 2} gradient=stone tone={0.2f + 0.1f * i:0.#}\n"));
        return MeshFile.Parse(text.Append("}\n").Append(edges).ToString(), "strip.mesh");
    }

    private static MeshOpResult Plane(MeshFile mesh, string name, int[] faces, string? gradient = null, float? tone = null) =>
        MeshPlanes.Assign(mesh, new MeshSelection(MeshTopology.Build(mesh)), faces, name, gradient, tone);

    private static string Sharp(MeshFile mesh) => string.Join(' ', mesh.SharpEdges.Select(e => MeshTopology.Key(e.A, e.B)).Order().Select(e => e.Item1 / 2));

    private static int[] Islands(MeshFile mesh)
    {
        var faces = mesh.Faces.Select(f => f.Vertices).ToArray();
        var (smooth, minDot) = (new bool[faces.Length], new float[faces.Length]);
        mesh.FaceShading(smooth, minDot);
        MeshNormals.FaceNormals(mesh.Vertices.ToArray(), faces, out var usable, out var normals);
        return MeshIslands.Find(faces, smooth, usable, MeshNormals.SharpSet(mesh.SharpEdges), (a, b) => MeshNormals.WithinAngle(a, b, normals, minDot), out _);
    }

    [Fact]
    public void NamingFacesClosesTheirBorderAndClearsTheirInside()
    {
        // A mark inside the plane to be, and one elsewhere that is none of its business.
        var mesh = Strip(6, edges: "edges {\n    sharp 4 5\n    sharp 10 11\n}\n");
        var named = Plane(mesh, "thigh", [1, 2]).Mesh!;
        Assert.Equal("1 3 5", Sharp(named));
        Assert.Equal(["", "thigh", "thigh", "", "", ""], named.Faces.Select(f => f.Plane));

        // A second one beside it: one line between the two, one behind it.
        var both = Plane(named, "shin", [3, 4]).Mesh!;
        Assert.Equal("1 3 5", Sharp(both));
        Assert.Equal([0, 1, 1, 2, 2, 3], Islands(both));

        // A face that goes over takes the line with it.
        var moved = Plane(both, "shin", [2]).Mesh!;
        Assert.Equal("1 2 5", Sharp(moved));
        // And out of any: it is parted from what it left.
        Assert.Equal("1 2 4 5", Sharp(Plane(moved, "", [4]).Mesh!));
    }

    [Fact]
    public void APlaneHasOneColourWhenToldAndGivesItToWhatJoins()
    {
        var mesh = Strip(4);
        Assert.Equal([0.2f, 0.3f, 0.4f, 0.5f], Plane(mesh, "a", [0, 1]).Mesh!.Faces.Select(f => f.Tone));
        var toned = Plane(mesh, "a", [0, 1], "skin", 0.7f).Mesh!;
        Assert.Equal([0.7f, 0.7f, 0.4f, 0.5f], toned.Faces.Select(f => f.Tone));
        var joined = Plane(toned, "a", [2]).Mesh!;
        Assert.Equal(["skin", "skin", "skin", "stone"], joined.Faces.Select(f => f.Gradient));
        Assert.Equal(0.7f, joined.Faces.ElementAt(2).Tone);
        var plane = Assert.Single(MeshPlanes.List(joined));
        Assert.Equal(("a", 3, true, 0.7f), (plane.Name, plane.Faces.Length, plane.OneColour, plane.Tone));
    }

    [Theory]
    [InlineData("faces")]
    [InlineData("faces smooth=#false")]
    public void WhatTheAngleOrAFlatFacePartedIsOneIsland(string faces)
    {
        var mesh = Strip(4, degrees: 40f, faces: faces);
        Assert.Equal([0, 1, 2, 3], Islands(mesh));
        Assert.Equal([0, 0, 0, 1], Islands(Plane(mesh, "a", [0, 1, 2]).Mesh!));
    }

    [Fact]
    public void TheMeshsOwnAngleStaysAndIsSaid()
    {
        var result = Plane(Strip(3, degrees: 40f, more: "smooth_angle 30\n"), "a", [0, 1, 2]);
        Assert.Contains("2 edges inside still part it", result.Message);
    }

    [Fact]
    public void AnotherNameAndOneThatIsThereAlready()
    {
        var mesh = Plane(Plane(Strip(4), "a", [0, 1]).Mesh!, "b", [2, 3]).Mesh!;
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        Assert.Equal(["c", "b"], MeshPlanes.List(MeshPlanes.Rename(mesh, selection, "a", "c").Mesh!).Select(p => p.Name));
        var one = MeshPlanes.Rename(mesh, selection, "a", "b").Mesh!;
        Assert.Equal("", Sharp(one));
        Assert.False(MeshPlanes.Rename(mesh, selection, "x", "y").Changed);
        Assert.False(Plane(mesh, "a", [0, 1]).Changed);
    }

    [Fact]
    public void OnlyAMeshWithPlanesIsOfTheNewVersion()
    {
        var mesh = Strip(3);
        Assert.StartsWith("version 1\n", mesh.Write());
        var text = Plane(mesh, "left thigh", [1]).Mesh!.Write();
        Assert.StartsWith("version 2\n", text);
        Assert.Contains("gradient=stone tone=0.3 plane=\"left thigh\"", text);
        Assert.Equal(text, MeshFile.Parse(text, "strip.mesh").Write());
        Assert.True(MeshFileFormat.SameContent(text.Replace("version 2", "version 1"), text, "strip.mesh", out var why), why);
        Assert.False(MeshFileFormat.SameContent(mesh.Write(), text, "strip.mesh", out _));
    }

    [Fact]
    public void TheEditorsOperatorsAndPaintKeepThem()
    {
        var mesh = Plane(Strip(4), "a", [1, 2], tone: 0.5f).Mesh!;
        Assert.Equal("a", mesh.Faces.ElementAt(1).WithColour("skin", [0.1f, 0.2f, 0.3f, 0.4f]).Plane);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [1, 2], MeshSelectOp.Set);
        Assert.Equal(["", "a", ""], MeshOps.Dissolve(mesh, selection).Mesh!.Faces.Select(f => f.Plane));
    }

    [Fact]
    public void TwoWhoNamePlanesKeepBoth()
    {
        var was = Strip(6).Write();
        MeshFile Read(string text) => MeshFile.Parse(text, "strip.mesh");
        var mine = Plane(Read(was), "thigh", [0, 1], tone: 0.8f).Mesh!.Write();
        var theirs = Plane(Read(was), "shin", [3, 4]).Mesh!.Write();
        var result = MeshMerge.Merge(was, mine, theirs, "strip.mesh");
        Assert.Empty(result.Clashes);
        var mesh = Read(result.Text!);
        Assert.Equal(["thigh", "thigh", "", "shin", "shin", ""], mesh.Faces.Select(f => f.Plane));
        Assert.Equal("2 3 5", Sharp(mesh));
        Assert.Equal(0.8f, mesh.Faces.First().Tone);

        // One painted, the other named the same face: both. Both named it: mine, and said.
        var painted = was.Replace("tone=0.2", "tone=0.9");
        result = MeshMerge.Merge(was, painted, mine.Replace("tone=0.8", "tone=0.2"), "strip.mesh");
        Assert.Equal((0.9f, "thigh"), (Read(result.Text!).Faces.First().Tone, Read(result.Text!).Faces.First().Plane));
        result = MeshMerge.Merge(was, mine, Plane(Read(was), "hip", [0]).Mesh!.Write(), "strip.mesh");
        Assert.Equal("thigh", Read(result.Text!).Faces.First().Plane);
        Assert.Contains(result.Clashes, c => c.Contains("`thigh` is mine, `hip` theirs"));
    }
}
