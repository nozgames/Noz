using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class MeasureFacesTests
{
    static JsonObject Measure(Vector3[] points, params int[][] faces)
    {
        var file = new RigFile { Vertices = [.. points], Faces = [.. faces] };
        var mesh = RigMesh.Build(file.Vertices, file.Faces);
        return Measures.Faces(new MeasureMesh { File = file, Mesh = mesh, P = mesh.P });
    }

    [Fact]
    public void CollapsedFansUseSourceIndicesEvenWhenTheWeldDropsAFace()
    {
        var report = Measure([Vector3.Zero, Vector3.UnitX, new(2, 0, 0), Vector3.UnitY, Vector3.Zero],
            [0, 3, 2, 1], [0, 4, 3]);
        Assert.Equal(4, (int)report["welded"]!);
        Assert.Equal(3, (int)report["fanTriangles"]!);
        Assert.Equal(2, (int)report["collapsedTriangles"]!["count"]!);
        Assert.Equal(0, (int)report["thinTriangles"]!["count"]!);
        var examples = report["collapsedTriangles"]!["examples"]!.AsArray();
        Assert.Equal(0, (int)examples[0]!["face"]!);
        Assert.Equal(1, (int)examples[0]!["fan"]!);
        Assert.Equal("[0,2,1]", examples[0]!["vertices"]!.ToJsonString());
        Assert.Equal("[1,0,0]", examples[0]!["at"]!.ToJsonString());
        Assert.Equal(1, (int)examples[1]!["face"]!);
        Assert.Equal("[0,4,3]", examples[1]!["vertices"]!.ToJsonString());
    }

    [Fact]
    public void EntirelyCollapsedMeshStillReportsItsFans()
    {
        var report = Measure([Vector3.Zero, Vector3.Zero, Vector3.Zero], [0, 1, 2]);
        Assert.Empty(report["parts"]!.AsArray());
        Assert.Equal(1, (int)report["collapsedTriangles"]!["count"]!);
    }

    [Fact]
    public void DecimalCollinearVerticesSurviveFloatRoundingAsACollapse()
    {
        var report = Measure([new(.0338f, .0564f, -.153f), new(.0338f, .056f, -.1526f), new(.0338f, .0556f, -.1522f)], [0, 1, 2]);
        Assert.Equal(1, (int)report["collapsedTriangles"]!["count"]!);
        Assert.Equal(0, (int)report["thinTriangles"]!["count"]!);
    }

    [Fact]
    public void CopiesMatchWeldedRotationsAndReversalsButKeepCornerOrder()
    {
        var report = Measure([Vector3.Zero, Vector3.UnitX, new(1, 1, 0), Vector3.UnitY, new(.000001f, 0, 0)],
            [0, 1, 2, 3], [2, 3, 4, 1], [1, 4, 3, 2], [0, 2, 1, 3]);
        Assert.Equal(2, (int)report["duplicateFaces"]!["count"]!);
        var copies = report["duplicateFaces"]!["examples"]!.AsArray();
        Assert.Equal(1, (int)copies[0]!["face"]!);
        Assert.Equal(2, (int)copies[1]!["face"]!);
        Assert.All(copies, copy => Assert.Equal(0, (int)copy!["firstFace"]!));
        Assert.Equal(2, (int)report["openEdges"]!);
        Assert.Equal(4, (int)report["edgesOver2Faces"]!);
        Assert.Equal(0, (int)report["notPlanar"]!["count"]!);
    }

    [Theory]
    [InlineData(3.99f, 1f, 1)]
    [InlineData(3.99f, .001f, 1)]
    [InlineData(4.01f, 1f, 0)]
    [InlineData(4.01f, .001f, 0)]
    public void ThinAdvisoryUsesTheSmallestAngleAtAnyScale(float degrees, float size, int count)
    {
        var height = size * MathF.Tan(degrees * MathF.PI / 180);
        var report = Measure([Vector3.Zero, new(size, 0, 0), new(size, 0, height)], [1, 2, 0]);
        var thin = report["thinTriangles"]!;
        Assert.True((bool)thin["advisory"]!);
        Assert.Equal(4, (int)thin["belowDegrees"]!);
        Assert.Equal(count, (int)thin["count"]!);
        Assert.Equal(count, thin["examples"]!.AsArray().Count);
        if (count > 0) Assert.Equal(degrees, (double)thin["examples"]![0]!["minAngleDegrees"]!, 3);
        Assert.Equal(0, (int)report["collapsedTriangles"]!["count"]!);
    }

    [Fact]
    public void ReportsAllCountsAndKeepsExamplesBounded()
    {
        var faces = Enumerable.Range(0, 12).SelectMany(_ => new int[][] { [0, 1, 2], [0, 1, 3] }).ToArray();
        var report = Measure([Vector3.Zero, Vector3.UnitX, new(2, 0, 0), new(1, .01f, 0)], faces);
        Assert.Equal(24, (int)report["fanTriangles"]!);
        Assert.Equal(12, (int)report["collapsedTriangles"]!["count"]!);
        Assert.Equal(12, (int)report["thinTriangles"]!["count"]!);
        Assert.Equal(22, (int)report["duplicateFaces"]!["count"]!);
        foreach (var key in new[] { "collapsedTriangles", "thinTriangles", "duplicateFaces" })
            Assert.Equal(6, report[key]!["examples"]!.AsArray().Count);
    }
}
