using System.Numerics;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class MeasureContactsTests
{
    static MeasureMesh Mesh(params Vector3[] points)
    {
        var file = new RigFile { Vertices = [.. points] };
        for (var i = 0; i < points.Length; i += 3) file.Faces.Add([i, i + 1, i + 2]);
        var mesh = RigMesh.Build(file.Vertices, file.Faces);
        return new MeasureMesh { File = file, Mesh = mesh, P = mesh.P };
    }

    static int Groups(MeasureMesh m, float tolerance = .002f) =>
        MeasureContacts.Find(m, m.Select(null), tolerance)["groups"]!.AsArray().Count;

    [Fact]
    public void ContactChainsAndDetachedGrip()
    {
        var m = Mesh(
            new(-2, -2, 0), new(2, -2, 0), new(0, 2, 0),
            new(0, -1, -1), new(0, 1, -1), new(0, -1, 2),
            new(-1, -.9f, 1), new(1, -.9f, 1), new(0, 2, 1),
            new(3, 0, 0), new(4, 0, 0), new(3, 1, 0));
        var report = MeasureContacts.Find(m, m.Select(null), .002f);
        Assert.Equal(4, report["partCount"]!.GetValue<int>());
        var groups = report["groups"]!.AsArray();
        Assert.Equal(2, groups.Count);
        Assert.Equal("[0,1,2]", groups[0]!["parts"]!.ToJsonString());
        Assert.Equal("[3]", groups[1]!["parts"]!.ToJsonString());
        Assert.Equal(1, MeasureContacts.Find(m, m.Select("part 3"), 0)["partCount"]!.GetValue<int>());
        Assert.Throws<ArgumentException>(() => Groups(m, -1));
        Assert.Throws<ArgumentException>(() => Groups(m, float.NaN));
        Assert.Throws<ArgumentException>(() => MeasureContacts.Find(m, new bool[m.P.Length], 0));
    }

    [Theory]
    [InlineData(0f, 1)]
    [InlineData(.001f, 1)]
    [InlineData(.004f, 2)]
    public void EdgeInteriorsCanTouchWithoutTouchingCorners(float offset, int expected)
    {
        var m = Mesh(
            new(-2, 0, 0), new(2, 0, 0), new(0, -1, -1),
            new(0, -2, offset), new(0, 2, offset), new(1, 0, 1 + offset));
        Assert.Equal(expected, Groups(m));
    }

    [Fact]
    public void OverlapsMeasureAreaAndIgnoreAbuttingEdgesAndBackFaces()
    {
        var m = Mesh(
            new(0, 0, 0), new(1, 0, 0), new(0, 1, 0),
            new(1, 0, 0), new(1, 1, 0), new(0, 1, 0),
            new(0, 0, 0), new(0, 1, 0), new(1, 0, 0),
            new(0, 0, 0.0002f), new(1, 0, 0.0002f), new(0, 1, 0.0002f));
        var all = m.Select(null);
        Assert.Equal(0, MeasureOverlaps.Find(m, all, 0, 12)["count"]!.GetValue<int>());
        var result = MeasureOverlaps.Find(m, all, .0003f, 10);
        Assert.Equal(1, result["count"]!.GetValue<int>());
        Assert.Equal(500000, result["pairs"]![0]!["areaMm2"]!.GetValue<double>(), 2);
        Assert.Equal(.2, result["pairs"]![0]!["gapMm"]!.GetValue<double>(), 3);
        // Triangle 2 backs onto 0, shares only an edge with 1 and is 0.2 mm from 3.
        var caps = MeasureOverlaps.Find(m, all, 0, 12, opposing: true);
        Assert.Equal("[0,2]", Assert.Single(caps["pairs"]!.AsArray())!["triangles"]!.ToJsonString());
        var nearby = MeasureOverlaps.Find(m, all, .0003f, 12, opposing: true);
        Assert.Equal(2, nearby["count"]!.GetValue<int>());
        Assert.Equal(.2, nearby["pairs"]![1]!["gapMm"]!.GetValue<double>(), 3);
        Assert.Throws<ArgumentException>(() => MeasureOverlaps.Find(m, all, float.NaN, 8));
        Assert.Throws<ArgumentException>(() => MeasureOverlaps.Find(m, all, 0, -1));
    }

    [Fact]
    public void OverlapsFindCrossingsWithoutSharedVerticesAndKeepTheLargest()
    {
        var m = Mesh(
            new(-2, 0, -1), new(2, 0, -1), new(0, 0, 1),
            new(-2, 0, 0), new(0, 0, -2), new(2, 0, 0),
            new(-.01f, 0, 0), new(.01f, 0, 0), new(0, 0, .02f));
        var result = MeasureOverlaps.Find(m, m.Select(null), 0, 1);
        Assert.True(result["count"]!.GetValue<int>() > 1);
        var best = Assert.Single(result["pairs"]!.AsArray())!;
        Assert.True(best["areaMm2"]!.GetValue<double>() > 1000000);
        Assert.Equal(0, MeasureOverlaps.Find(m, m.Select("part 0"), 0, 0)["count"]!.GetValue<int>());
    }

    [Fact]
    public void InvisibleColliderCannotJoinDisconnectedSurfaces()
    {
        var path = Path.Combine(Path.GetTempPath(), $"measure-{Guid.NewGuid():N}.mesh");
        try
        {
            File.WriteAllText(path, """
                version 1
                vertices {
                    v 0 0 0
                    v 1 0 0
                    v 0 1 0
                    v 0 0 0.01
                    v 1 0 0.01
                    v 0 1 0.01
                }
                faces part=body {
                    f 0 1 2
                    f 3 4 5
                }
                faces part=solid role=collision {
                    f 0 1 4 3
                }
                """);
            Assert.Equal(1, Groups(MeasureMesh.Load(path)));
            var draw = MeasureMesh.Load(path, drawnOnly: true);
            Assert.Equal(2, Groups(draw));
            Assert.Equal(1, Groups(draw, .011f));
        }
        finally { File.Delete(path); }
    }
}
