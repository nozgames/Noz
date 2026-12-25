//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The project's flat switch (editor.cfg `[mesh] flat_normals = true`, MeshNormals.ForceFlat):
//  on, a mesh written smooth (the figure, smooth=#true) imports with every corner's normal its
//  face's own, as does the editor's surface; off, the import is
//  what it was, bit for bit. A mesh that says `shading own` shades by its own marks with the
//  switch on: exactly as it does with the switch off.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshFlatNormalsTests : IDisposable
{
    public void Dispose() => MeshNormals.ResetForceFlat();

    private static MeshFile Figure() => MeshFile.Load(EngineFolder.Figure);

    private static (int X, int Y, int Z) Bits(Vector3 v) =>
        (BitConverter.SingleToInt32Bits(v.X), BitConverter.SingleToInt32Bits(v.Y), BitConverter.SingleToInt32Bits(v.Z));

    // How many corners of the import's normals are not their face's normal, bit for bit.
    private static int OffFace(MeshFile mesh, Vector3[] cornerNormals)
    {
        var faceVertices = mesh.Groups.SelectMany(g => g.Faces).Select(f => f.Vertices).ToList();
        MeshNormals.FaceNormals(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices), faceVertices, out var usable, out var faceNormals);
        var off = 0;
        var c = 0;
        for (var f = 0; f < faceVertices.Count; f++)
            for (var k = 0; k < faceVertices[f].Length; k++, c++)
                if (usable[f] && Bits(cornerNormals[c]) != Bits(faceNormals[f])) off++;
        return off;
    }

    [Fact]
    public void TheSwitchIsReadFromTheConfig()
    {
        var on = new PropertySet();
        on.SetString("mesh", "flat_normals", "true");
        Assert.True(new EditorConfig(on).FlatNormals);
        Assert.False(new EditorConfig(new PropertySet()).FlatNormals);
    }

    [Fact]
    public void OnTheFigureIsFlatEverywhere()
    {
        var mesh = Figure();
        if (mesh == null) return;
        Assert.Contains(mesh.Groups.SelectMany(g => g.Faces.Select(f => f.Smooth ?? g.Smooth)), s => s == true);

        MeshNormals.ForceFlat = true;
        var normals = MeshImporter.ExportCornerNormals(mesh);
        Assert.Equal(0, OffFace(mesh, normals));

        // The editor's surface shades the same way.
        using var surface = new MeshEditSurface(upload: false);
        surface.Prepare(mesh, new MeshSelection(MeshTopology.Build(mesh)), 0, "figure");
        for (var c = 0; c < surface.CornerCount; c++)
            Assert.Equal(Bits(normals[surface.ExportCorner(c)]), Bits(surface.CornerNormal(c)));

        // Every vertex the import writes carries its face's normal: no two faces share one.
        var imported = MeshImporter.Import(mesh, null, "figure", []);
        var smoothVertices = MeshNormalsOff(() => MeshImporter.Import(mesh, null, "figure", []).Vertices.Length);
        Assert.True(imported.Vertices.Length > smoothVertices, $"flat {imported.Vertices.Length} vertices, smooth {smoothVertices}");
    }

    // An octahedron, each triangle cut into four and pushed out onto the ball, four times.
    private static string Ball()
    {
        var points = new List<Vector3> { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
        List<(int A, int B, int C)> faces = [(2, 4, 0), (2, 0, 5), (2, 5, 1), (2, 1, 4), (3, 0, 4), (3, 5, 0), (3, 1, 5), (3, 4, 1)];
        var middles = new Dictionary<(int, int), int>();
        int Middle(int a, int b)
        {
            var edge = (Math.Min(a, b), Math.Max(a, b));
            if (middles.TryGetValue(edge, out var known)) return known;
            points.Add(Vector3.Normalize(points[a] + points[b]));
            return middles[edge] = points.Count - 1;
        }
        for (var n = 0; n < 4; n++)
            faces = [.. faces.SelectMany(f =>
            {
                var (ab, bc, ca) = (Middle(f.A, f.B), Middle(f.B, f.C), Middle(f.C, f.A));
                return new[] { (f.A, ab, ca), (ab, f.B, bc), (ca, bc, f.C), (ab, bc, ca) };
            })];
        return "version 1\npalette palette\nsmooth_angle 180\nvertices {\n"
            + string.Concat(points.Select(p => FormattableString.Invariant($"    v {p.X:0.######} {p.Y:0.######} {p.Z:0.######}\n"))) + "}\nfaces {\n"
            + string.Concat(faces.Select(f => $"    f {f.A} {f.B} {f.C} gradient=skin\n")) + "}\n";
    }

    [Fact]
    public void TheBallIsRound()
    {
        var mesh = MeshFile.Parse(Ball(), "ball.mesh");
        MeshNormals.ForceFlat = false;
        var normals = MeshImporter.ExportCornerNormals(mesh);
        var c = 0;
        foreach (var face in mesh.Groups.SelectMany(g => g.Faces))
            foreach (var v in face.Vertices)
            {
                Assert.True(Vector3.Dot(normals[c++], Vector3.Normalize(mesh.Vertices[v])) > 0.9999f);
            }
    }

    [Fact]
    public void OffTheImportIsUnchanged()
    {
        var mesh = Figure();
        if (mesh == null) return;
        MeshNormals.ResetForceFlat();
        var defaults = MeshImporter.Import(mesh, null, "figure", []);
        var defaultNormals = MeshImporter.ExportCornerNormals(mesh);
        MeshNormals.ForceFlat = false;
        var off = MeshImporter.Import(mesh, null, "figure", []);
        var offNormals = MeshImporter.ExportCornerNormals(mesh);
        Assert.Equal(defaults.Vertices.Length, off.Vertices.Length);
        for (var i = 0; i < off.Vertices.Length; i++)
            Assert.Equal(Bits(defaults.Vertices[i].Normal), Bits(off.Vertices[i].Normal));
        Assert.Equal(defaults.Indices, off.Indices);
        Assert.Equal(defaultNormals.Select(Bits), offNormals.Select(Bits));
        // Smooth: most corners are off their face's normal.
        Assert.True(OffFace(mesh, offNormals) > offNormals.Length / 2);
    }

    // Two quads folded along the edge 1-2 and a third past the marked edge 4-5: smooth over the fold, crisp at the mark.
    private const string Folded = """
        version 1
        palette palette
        smooth_angle 180
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 0 1
            v 0 0 1
            v 2 0.4 0
            v 2 0.4 1
            v 3 0 0
            v 3 0 1
        }
        faces {
            f 0 3 2 1 gradient=skin
            f 1 2 5 4 gradient=skin
            f 4 5 7 6 gradient=skin
        }
        edges {
            sharp 4 5
        }

        """;

    private static MeshFile FoldedMesh(bool own) =>
        MeshFile.Parse(own ? Folded.Replace("smooth_angle 180", "smooth_angle 180\nshading own") : Folded, "folded.mesh");

    [Fact]
    public void AMeshWithItsOwnShadingKeepsItsMarks()
    {
        var own = FoldedMesh(own: true);
        Assert.True(own.OwnShading);
        MeshNormals.ForceFlat = false;
        var before = MeshImporter.ExportCornerNormals(FoldedMesh(own: false));
        Assert.Equal(before.Select(Bits), MeshImporter.ExportCornerNormals(own).Select(Bits));

        MeshNormals.ForceFlat = true;
        var normals = MeshImporter.ExportCornerNormals(own);
        Assert.Equal(before.Select(Bits), normals.Select(Bits));
        Assert.Equal(4, OffFace(own, normals));                                    // the fold's two edges' corners; none at the mark
        Assert.Equal(0, OffFace(FoldedMesh(own: false), MeshImporter.ExportCornerNormals(FoldedMesh(own: false))));

        // The editor's surface and its sharp bands go by the same.
        using var surface = new MeshEditSurface(upload: false);
        var topology = MeshTopology.Build(own);
        surface.Prepare(own, new MeshSelection(topology), 0, "folded");
        for (var c = 0; c < surface.CornerCount; c++)
            Assert.Equal(Bits(normals[surface.ExportCorner(c)]), Bits(surface.CornerNormal(c)));
        Assert.True(topology.OwnShading);
        Assert.True(topology.WithPositions(topology.Positions).OwnShading);
    }

    [Fact]
    public void ItsOwnShadingIsWrittenAndNothingElseIsTaken()
    {
        var text = Folded.Replace("\r\n", "\n").Replace("smooth_angle 180", "smooth_angle 180\nshading own");
        Assert.Equal(text, MeshFile.Parse(text, "folded.mesh").Write());
        Assert.False(MeshFileFormat.SameContent(text, text.Replace("shading own\n", ""), "folded.mesh", out _));
        Assert.ThrowsAny<Exception>(() => MeshFile.Parse(text.Replace("shading own", "shading flat"), "folded.mesh"));
    }

    // A kit's body and items each shade by their own file: only the one that says so keeps its marks.
    [Fact]
    public void InAKitOnlyTheFileThatSaysSoKeepsItsMarks()
    {
        var mesh = FoldedMesh(own: false);
        mesh.Groups = [mesh.Groups[0].CloneShallow(), mesh.Groups[0].CloneShallow()];
        mesh.Groups[1].OwnShading = true;
        MeshNormals.ForceFlat = true;
        var smooth = new bool[6];
        mesh.FaceShading(smooth, new float[6]);
        Assert.Equal([false, false, false, true, true, true], smooth);
    }

    private static T MeshNormalsOff<T>(Func<T> run)
    {
        var was = MeshNormals.ForceFlat;
        MeshNormals.ForceFlat = false;
        try { return run(); }
        finally { MeshNormals.ForceFlat = was; }
    }
}
