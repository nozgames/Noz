//
//  --cut "lip ...": a hood's opening hemmed inward. The faces between the opening's free edge and
//  the fold where the surface turns back are a lip: listed as a candidate with its --cut line, cut
//  only when asked; a lip behind a cap (the opening came closed) is found once the cap is taken.
//

using System.Numerics;
using Xunit;

namespace MeshConvert.Tests;

public class CutLipTests
{
    private const int N = 16;

    // A tube along z (radius 1, z 0..1, open at z = 0) whose top is turned in: an annulus at z = 1
    // to radius 0.8, then an inner wall back down to z = 0.7, its free edge there (the lip, 2 rows
    // of N faces). With `cap`, a fan closes the free edge.
    private static (PolyMesh Mesh, int LipFaces) Hood(bool cap)
    {
        var v = new List<Vector3>();
        var faces = new List<int[]>();
        int[] Ring(float r, float z) => Enumerable.Range(0, N).Select(i =>
        {
            v.Add(new Vector3(r * MathF.Cos(i * MathF.Tau / N), r * MathF.Sin(i * MathF.Tau / N), z));
            return v.Count - 1;
        }).ToArray();
        var rings = new[] { Ring(1, 0), Ring(1, 0.5f), Ring(1, 1), Ring(0.8f, 1), Ring(0.8f, 0.85f), Ring(0.8f, 0.7f) };
        for (var k = 0; k + 1 < rings.Length; k++)
            for (var i = 0; i < N; i++)
            {
                int a = rings[k][i], b = rings[k][(i + 1) % N], c = rings[k + 1][(i + 1) % N], d = rings[k + 1][i];
                faces.Add([a, b, c, d]);
            }
        if (cap)
        {
            var apex = v.Count;
            v.Add(new Vector3(0, 0, 0.66f));
            var edge = rings[^1];
            for (var i = 0; i < N; i++) faces.Add([apex, edge[i], edge[(i + 1) % N]]);
        }
        var mesh = new PolyMesh();
        mesh.Positions.AddRange(v);
        foreach (var f in faces) mesh.AddFace(f, new Vector2[f.Length], 0);
        return (mesh, 2 * N);
    }

    private static int Cutting(PolyMesh mesh, string rules)
    {
        var (parts, partOf) = Paint.Parts(mesh, mesh.Positions);
        var fans = Cut.Fans(mesh, mesh.Positions, partOf);
        var (remove, _) = Cut.Select(Cut.Parse(rules), mesh, mesh.Positions, parts, partOf, fans, null, [], _ => { }, [], Cut.Webs(mesh, mesh.Positions, partOf));
        return remove.Count(r => r);
    }

    [Fact]
    public void ATurnedInLipIsListedWithItsLineAndCutOnlyWhenAsked()
    {
        var (mesh, lipFaces) = Hood(cap: false);
        var (_, partOf) = Paint.Parts(mesh, mesh.Positions);
        var lip = Assert.Single(Cut.Lips(mesh, mesh.Positions, null, partOf));
        // The lip: the inner wall's two rows, from its free edge up to the fold (the annulus), and
        // no face of the annulus or of the outer wall; the open bottom of the tube is no lip.
        Assert.Equal(lipFaces, lip.Faces.Count);
        Assert.All(lip.Faces, f => Assert.True(Paint.Centre(mesh, mesh.Positions, f).Z < 1 && new Vector2(Paint.Centre(mesh, mesh.Positions, f).X, Paint.Centre(mesh, mesh.Positions, f).Y).Length() < 0.85f));
        Assert.Equal(1f, lip.FoldShare, 3);
        Assert.False(lip.BehindCap);
        Assert.Equal(0.7f, lip.Loop.Centre.Z, 3);
        Assert.InRange(MathF.Abs(lip.DepthMin), 0.07f, 0.08f);
        Assert.InRange(MathF.Abs(lip.DepthMax), 0.22f, 0.23f);
        // "lip sphere 0 0 0.7 <r>", read as numbers: a zero can come as -0 (it does on a Mac).
        Assert.StartsWith("lip sphere ", lip.Cut);
        Assert.Equal([0f, 0f, 0.7f], lip.Cut.Split(' ').Skip(2).Take(3).Select(w => float.Parse(w, System.Globalization.CultureInfo.InvariantCulture)));
        // Cut only when asked: `lip` takes it, so does its own line; a sphere elsewhere nothing.
        Assert.Equal(lipFaces, Cutting(mesh, "lip"));
        Assert.Equal(lipFaces, Cutting(mesh, lip.Cut));
        Assert.Equal(0, Cutting(mesh, "lip sphere 0 0 0 0.1"));
        // The report lists it with its line.
        var report = Cut.Describe("openings", Cut.Loops(mesh, mesh.Positions, null, out _), [], _ => { }, mesh, mesh.Positions, partOf, [], [lip]);
        var listed = Assert.Single(report["lips"]!.AsArray());
        Assert.Equal(lip.Cut, (string)listed!["cut"]!);
        Assert.Equal(lipFaces, (int)listed["faces"]!);
    }

    [Fact]
    public void ALipBehindACapIsFoundOnceTheCapIsTaken()
    {
        var (mesh, lipFaces) = Hood(cap: true);
        var (_, partOf) = Paint.Parts(mesh, mesh.Positions);
        var fans = Cut.Fans(mesh, mesh.Positions, partOf);
        var cap = Assert.Single(fans, f => f.Kind == "cap");
        // Closed, the model has no lip of its own; the candidates name the one the cap hides.
        Assert.Empty(Cut.Lips(mesh, mesh.Positions, null, partOf));
        var lip = Assert.Single(Cut.LipCandidates(mesh, mesh.Positions, partOf, fans));
        Assert.True(lip.BehindCap);
        Assert.Equal(lipFaces, lip.Faces.Count);
        // `lip` alone finds nothing (the cap still closes it); after `caps`, the cap and the lip.
        Assert.Equal(0, Cutting(mesh, "lip"));
        Assert.Equal(cap.Faces.Count, Cutting(mesh, "caps"));
        Assert.Equal(cap.Faces.Count + lipFaces, Cutting(mesh, "caps; lip"));
        Assert.Equal(cap.Faces.Count + lipFaces, Cutting(mesh, "caps; " + lip.Cut));
    }

    [Fact]
    public void ATubeWithoutAFoldHasNoLip()
    {
        var (mesh, _) = Hood(cap: false);
        // Keep the outer wall only (the first two rows): an open tube, nothing turned in.
        var keep = Enumerable.Range(0, mesh.FaceCount).Select(f => f < 2 * N).ToArray();
        var (_, partOf) = Paint.Parts(mesh, mesh.Positions);
        Assert.Empty(Cut.Lips(mesh, mesh.Positions, keep, partOf));
    }
}
