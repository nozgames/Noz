//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The corner normals the import writes and the editor's surface shades with (MeshNormals) on
//  small meshes whose answers are known: Blender's split normals with sharp edges. Around a
//  vertex its smooth faces split into fans at sharp and boundary edges; each fan gets the
//  corner-angle-weighted sum of its faces' normals. A sharp chain's vertex gets one normal a
//  side, each side's own; a chain's end in the middle of a surface (one sharp edge at it) stays
//  one fan, smooth; a junction of three gets three; n-gons weigh by their corner's angle. Those
//  fixtures turn the smooth angle off (`smooth_angle 180`) to hold the fans to the marks alone;
//  the angle's own tests are at the end (Blender's Smooth by Angle: faces smooth by default, an
//  edge sharper than 30 degrees sharp as if marked).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshNormalsTests
{
    private const float Tolerance = 1e-5f;

    // A 4 x 4 grid of quads folded along its middle row of vertices (j = 2): the half below in
    // z = 0 (normal +z), the half above turned up by `fold` degrees about the row.
    private static (MeshFile Mesh, Func<int, int, int> At, Vector3 Below, Vector3 Above) FoldedGrid(float fold = 60, float? smoothAngle = 180)
    {
        var mesh = new MeshFile { File = "fold.mesh", Palette = "palette", SmoothAngle = smoothAngle };
        var a = fold * MathF.PI / 180;
        int At(int i, int j) => j * 5 + i;
        for (var j = 0; j <= 4; j++)
            for (var i = 0; i <= 4; i++)
                mesh.Vertices.Add(j <= 2
                    ? new Vector3(i, j, 0)
                    : new Vector3(i, 2 + (j - 2) * MathF.Cos(a), (j - 2) * MathF.Sin(a)));
        var group = new MeshFaceGroup();
        mesh.Groups.Add(group);
        for (var j = 0; j < 4; j++)
            for (var i = 0; i < 4; i++)
                group.Faces.Add(Face(At(i, j), At(i + 1, j), At(i + 1, j + 1), At(i, j + 1)));
        var above = Vector3.Normalize(new Vector3(0, -MathF.Sin(a), MathF.Cos(a)));
        return (mesh, At, Vector3.UnitZ, above);
    }

    private static MeshFace Face(params int[] v) => new() { Vertices = v, Gradient = "skin", Line = 1 };

    private static void Sharp(MeshFile mesh, int a, int b) => mesh.SharpEdges.Add(new MeshEdge(a, b, 1, 1));

    // Every corner normal the import writes at `vertex`, by face.
    private static List<(int Face, Vector3 Normal)> At(MeshFile mesh, int vertex)
    {
        var normals = MeshImporter.ExportCornerNormals(mesh);
        var result = new List<(int, Vector3)>();
        var c = 0;
        var f = 0;
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                for (var k = 0; k < face.Vertices.Length; k++, c++)
                    if (face.Vertices[k] == vertex) result.Add((f, normals[c]));
                f++;
            }
        return result;
    }

    private static Vector3 FaceNormal(MeshFile mesh, int face)
    {
        var f = 0;
        foreach (var group in mesh.Groups)
            foreach (var each in group.Faces)
                if (f++ == face) return Vector3.Normalize(MeshNormals.Newell(mesh.Vertices, each.Vertices));
        throw new ArgumentOutOfRangeException(nameof(face));
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"expected {expected}, got {actual}");

    private static int Distinct(IEnumerable<Vector3> normals)
    {
        var seen = new List<Vector3>();
        foreach (var n in normals)
            if (!seen.Any(s => Vector3.Distance(s, n) < Tolerance)) seen.Add(n);
        return seen.Count;
    }

    [Fact]
    public void UnmarkedFoldIsSmooth()
    {
        var (mesh, at, below, above) = FoldedGrid();
        // Two quads a side meet at (2, 2), each corner 90 degrees: the halfway normal.
        foreach (var (_, n) in At(mesh, at(2, 2))) Near(Vector3.Normalize(below + above), n);
        foreach (var (_, n) in At(mesh, at(2, 1))) Near(below, n);
        foreach (var (_, n) in At(mesh, at(2, 3))) Near(above, n);
    }

    [Fact]
    public void SharpChainAcrossGridSplitsEachVertexInTwo()
    {
        var (mesh, at, below, above) = FoldedGrid();
        for (var i = 0; i < 4; i++) Sharp(mesh, at(i, 2), at(i + 1, 2));
        for (var i = 0; i <= 4; i++)
        {
            var corners = At(mesh, at(i, 2));
            Assert.Equal(2, Distinct(corners.Select(c => c.Normal)));
            foreach (var (face, n) in corners)
                Near(face < 8 ? below : above, n);   // faces 0..7 are the rows below the chain
        }
        // A row away from the chain keeps its own smooth normals.
        foreach (var (_, n) in At(mesh, at(2, 1))) Near(below, n);
        foreach (var (_, n) in At(mesh, at(2, 3))) Near(above, n);
    }

    [Fact]
    public void ChainEndingMidSurfaceStaysSmoothAtItsEnd()
    {
        var (mesh, at, below, above) = FoldedGrid();
        Sharp(mesh, at(0, 2), at(1, 2));
        Sharp(mesh, at(1, 2), at(2, 2));
        // (2, 2): one sharp edge arrives, its four faces still join round the vertex: one fan.
        var end = At(mesh, at(2, 2));
        Assert.Equal(1, Distinct(end.Select(c => c.Normal)));
        Near(Vector3.Normalize(below + above), end[0].Normal);
        // (1, 2): on the chain, a normal a side.
        foreach (var (face, n) in At(mesh, at(1, 2))) Near(face < 8 ? below : above, n);
        // (0, 2): the chain meets the boundary, which splits as a sharp edge does.
        foreach (var (face, n) in At(mesh, at(0, 2))) Near(face < 8 ? below : above, n);
        // (3, 2): past the end, untouched.
        foreach (var (_, n) in At(mesh, at(3, 2))) Near(Vector3.Normalize(below + above), n);
    }

    // A vertex at the apex of six triangles at different slopes, spokes 0, 2 and 4 sharp: three
    // fans of two faces, each its own two faces' angle-weighted normal, none mixing another's.
    [Fact]
    public void JunctionOfThreeSharpEdgesMakesThreeFans()
    {
        var mesh = new MeshFile { File = "junction.mesh", Palette = "palette", SmoothAngle = 180 };
        mesh.Vertices.Add(new Vector3(0, 0.3f, 0));
        float[] heights = [0f, -0.2f, 0.1f, -0.4f, 0.05f, -0.1f];
        for (var s = 0; s < 6; s++)
        {
            var a = s * MathF.PI / 3;
            mesh.Vertices.Add(new Vector3(MathF.Cos(a), heights[s], -MathF.Sin(a)));
        }
        var group = new MeshFaceGroup { Smooth = true };
        mesh.Groups.Add(group);
        for (var s = 0; s < 6; s++) group.Faces.Add(Face(0, 1 + s, 1 + (s + 1) % 6));
        Sharp(mesh, 0, 1);
        Sharp(mesh, 0, 3);
        Sharp(mesh, 0, 5);

        var corners = At(mesh, 0);
        Assert.Equal(3, Distinct(corners.Select(c => c.Normal)));
        for (var fan = 0; fan < 3; fan++)
        {
            var (f0, f1) = (2 * fan, 2 * fan + 1);
            var expected = Vector3.Normalize(Weight(mesh, f0, 0) + Weight(mesh, f1, 0));
            Near(expected, corners.Single(c => c.Face == f0).Normal);
            Near(expected, corners.Single(c => c.Face == f1).Normal);
        }
    }

    private static Vector3 Weight(MeshFile mesh, int face, int vertex)
    {
        var v = mesh.Groups.SelectMany(g => g.Faces).ElementAt(face).Vertices;
        var k = Array.IndexOf(v, vertex);
        var p = mesh.Vertices;
        return FaceNormal(mesh, face) * MeshNormals.CornerAngle(p[v[k]], p[v[(k + v.Length - 1) % v.Length]], p[v[(k + 1) % v.Length]]);
    }

    // One face with a 90 degree corner in z = 0 and three thin ones of 10 degrees each in x = 0:
    // weighted by angle the normal is (pi/6, 0, pi/2) normalised; by count it would lean to +x,
    // by area otherwise again.
    [Fact]
    public void FacesWeighByTheirCornerAngle()
    {
        var mesh = new MeshFile { File = "angle.mesh", Palette = "palette", SmoothAngle = 180 };
        mesh.Vertices.Add(Vector3.Zero);
        mesh.Vertices.Add(new Vector3(1, 0, 0));
        mesh.Vertices.Add(new Vector3(0, 1, 0));
        for (var s = 1; s <= 3; s++)
        {
            var a = s * 10 * MathF.PI / 180;
            mesh.Vertices.Add(new Vector3(0, MathF.Cos(a), MathF.Sin(a)) * (s == 3 ? 3 : 1));
        }
        var group = new MeshFaceGroup { Smooth = true };
        mesh.Groups.Add(group);
        group.Faces.Add(Face(0, 1, 2));
        group.Faces.Add(Face(0, 2, 3));
        group.Faces.Add(Face(0, 3, 4));
        group.Faces.Add(Face(0, 4, 5));
        var expected = Vector3.Normalize(new Vector3(MathF.PI / 6, 0, MathF.PI / 2));
        foreach (var (_, n) in At(mesh, 0)) Near(expected, n);
    }

    // Two regular hexagons folded 90 degrees along a shared edge: its ends have a 120 degree
    // corner in each, so the halfway normal; marked sharp, each hexagon's own.
    [Fact]
    public void NgonsWeighByTheirCorner()
    {
        var mesh = new MeshFile { File = "hex.mesh", Palette = "palette", SmoothAngle = 180 };
        // The shared edge from (-0.5, 0, 0) to (0.5, 0, 0); one hexagon in z = 0 (y < 0), normal
        // +z, the other the same outline in y = 0 (z < 0), normal +y.
        Vector3[] outline = [new(0.5f, 0, 0), new(1, -0.866f, 0), new(0.5f, -1.732f, 0), new(-0.5f, -1.732f, 0), new(-1, -0.866f, 0), new(-0.5f, 0, 0)];
        foreach (var p in outline) mesh.Vertices.Add(p);
        for (var k = 1; k <= 4; k++) mesh.Vertices.Add(new Vector3(outline[k].X, 0, outline[k].Y));
        var group = new MeshFaceGroup { Smooth = true };
        mesh.Groups.Add(group);
        group.Faces.Add(Face(5, 4, 3, 2, 1, 0));            // in z = 0, wound to face +z
        group.Faces.Add(Face(0, 6, 7, 8, 9, 5));            // in y = 0, sharing the edge 0-5 the other way
        var n0 = FaceNormal(mesh, 0);
        var n1 = FaceNormal(mesh, 1);
        Assert.True(MathF.Abs(Vector3.Dot(n0, n1)) < Tolerance);
        foreach (var v in (int[])[0, 5])
            foreach (var (_, n) in At(mesh, v)) Near(Vector3.Normalize(n0 + n1), n);
        foreach (var (_, n) in At(mesh, 2)) Near(n0, n);

        Sharp(mesh, 0, 5);
        foreach (var v in (int[])[0, 5])
            foreach (var (face, n) in At(mesh, v)) Near(face == 0 ? n0 : n1, n);
    }

    // The editor's live surface shades the fixtures with the import's normals, bit for bit.
    [Fact]
    public void EditSurfaceMatchesTheImportOnTheFixtures()
    {
        var (mesh, at, _, _) = FoldedGrid();
        Sharp(mesh, at(0, 2), at(1, 2));
        Sharp(mesh, at(1, 2), at(2, 2));
        using var surface = new MeshEditSurface(upload: false);
        surface.Prepare(mesh, new MeshSelection(MeshTopology.Build(mesh)), 0, "s");
        var normals = MeshImporter.ExportCornerNormals(mesh);
        Assert.True(surface.CornerCount > 0);
        for (var c = 0; c < surface.CornerCount; c++)
            Assert.Equal(normals[surface.ExportCorner(c)], surface.CornerNormal(c));
    }

    // ---- smooth by default, sharp by angle ----

    // A unit box as text: its six quads with no `smooth` flag, `extra` (a group flag), `head` lines
    // before the vertices (`smooth_angle 180`), `tail` after the faces (`edges { ... }`).
    private static MeshFile Box(string extra = "", string head = "", string tail = "") => MeshFile.Parse($$"""
        version 1
        palette palette
        {{head}}
        vertices {
            v -0.5 0 -0.5
            v 0.5 0 -0.5
            v 0.5 0 0.5
            v -0.5 0 0.5
            v -0.5 1 -0.5
            v 0.5 1 -0.5
            v 0.5 1 0.5
            v -0.5 1 0.5
        }
        faces {{extra}} {
            f 0 1 2 3 gradient=skin
            f 4 7 6 5 gradient=skin
            f 0 4 5 1 gradient=skin
            f 1 5 6 2 gradient=skin
            f 2 6 7 3 gradient=skin
            f 3 7 4 0 gradient=skin
        }
        {{tail}}
        """.Replace("\r\n", "\n"), "box.mesh");

    private static int ImportedVertices(MeshFile mesh) => MeshImporter.Import(mesh, null, "m", []).Vertices.Length;

    [Fact]
    public void ABoxWithNoFlagsIsCrispByAngle()
    {
        // Smooth by default, but every edge is 90 degrees: sharp by the 30 degree angle, so each
        // corner keeps its face's normal (24 vertices, three a corner), as a flat box.
        var box = Box();
        Assert.Null(box.Groups[0].Smooth);
        Assert.True(MeshFile.FaceSmooth(box.Groups[0], box.Groups[0].Faces[0]));
        Assert.Equal(24, ImportedVertices(box));
        foreach (var (face, n) in At(box, 6)) Near(FaceNormal(box, face), n);
    }

    [Fact]
    public void SmoothAngle180SmoothsABox()
    {
        // No edge is sharp by angle: one normal a corner (8 vertices), pointing out of the corner.
        var box = Box(head: "smooth_angle 180");
        Assert.Equal(180f, box.SmoothAngle);
        Assert.Equal(8, ImportedVertices(box));
        foreach (var (_, n) in At(box, 6)) Near(Vector3.Normalize(new Vector3(1, 1, 1)), n);
    }

    [Fact]
    public void FlatStaysFlat()
    {
        // `smooth=#false` on the group or on a face: the face's own normal, whatever the angle.
        var flat = Box("smooth=#false", head: "smooth_angle 180");
        Assert.Equal(24, ImportedVertices(flat));
        var (fold, at, below, above) = FoldedGrid(fold: 10, smoothAngle: null);
        fold.Groups[0].Smooth = false;
        foreach (var (face, n) in At(fold, at(2, 2))) Near(face < 8 ? below : above, n);
        // One face flat in a smooth fold: it keeps its normal, its neighbours blend without it.
        var (one, at1, below1, _) = FoldedGrid(fold: 10, smoothAngle: null);
        one.Groups[0].Faces[0].Smooth = false;
        foreach (var (face, n) in At(one, at1(0, 0))) Near(below1, n);
    }

    [Fact]
    public void TheAngleDecidesAFold()
    {
        // 30 degrees by default: a fold of 29 stays smooth (one normal at the fold), 31 is sharp
        // (one a side); a mesh's own angle moves the line.
        foreach (var (fold, angle, smooth) in new (float, float?, bool)[] { (29, null, true), (31, null, false), (31, 45, true), (50, 45, false), (89, 180, true) })
        {
            var (mesh, at, below, above) = FoldedGrid(fold, angle);
            var corners = At(mesh, at(2, 2));
            if (smooth)
            {
                Assert.True(Distinct(corners.Select(c => c.Normal)) == 1, $"fold {fold}, angle {angle}: smooth");
                Near(Vector3.Normalize(below + above), corners[0].Normal);
            }
            else
            {
                Assert.True(Distinct(corners.Select(c => c.Normal)) == 2, $"fold {fold}, angle {angle}: sharp");
                foreach (var (face, n) in corners) Near(face < 8 ? below : above, n);
            }
            // Away from the fold, the halves' own normals.
            foreach (var (_, n) in At(mesh, at(2, 1))) Near(below, n);
        }
    }

    [Fact]
    public void AMarkedSharpEdgeUnderTheAngleIsSharp()
    {
        // A 10 degree fold is smooth by angle; marked, it splits all the same.
        var (mesh, at, below, above) = FoldedGrid(fold: 10, smoothAngle: null);
        Assert.Equal(1, Distinct(At(mesh, at(2, 2)).Select(c => c.Normal)));
        for (var i = 0; i < 4; i++) Sharp(mesh, at(i, 2), at(i + 1, 2));
        foreach (var (face, n) in At(mesh, at(2, 2))) Near(face < 8 ? below : above, n);
        // Read back from its text, the same.
        var text = mesh.Write();
        Assert.Contains("sharp ", text);
        var reread = MeshFile.Parse(text, "fold.mesh");
        foreach (var (face, n) in At(reread, at(2, 2))) Near(face < 8 ? below : above, n);
    }

    [Fact]
    public void ACylindersSidesShareSmoothNormalsAndItsCapsStayHard()
    {
        // 16 sides (22.5 degrees apart: under the angle) and two 16-gon caps (90 degrees off the
        // sides: over it), no flags at all.
        const int Sides = 16;
        var mesh = new MeshFile { File = "cylinder.mesh", Palette = "palette" };
        for (var ring = 0; ring < 2; ring++)
            for (var i = 0; i < Sides; i++)
            {
                var a = i * 2 * MathF.PI / Sides;
                mesh.Vertices.Add(new Vector3(MathF.Cos(a), ring, -MathF.Sin(a)));
            }
        var group = new MeshFaceGroup();
        mesh.Groups.Add(group);
        for (var i = 0; i < Sides; i++)
        {
            var j = (i + 1) % Sides;
            group.Faces.Add(Face(i, j, Sides + j, Sides + i));
        }
        group.Faces.Add(Face([.. Enumerable.Range(0, Sides).Reverse()]));                 // the bottom, facing -y
        group.Faces.Add(Face([.. Enumerable.Range(Sides, Sides)]));                       // the top, facing +y
        // A side vertex: one smooth radial normal over its two side faces, the cap's own on the cap.
        for (var v = 0; v < 2 * Sides; v++)
        {
            var p = mesh.Vertices[v];
            var radial = Vector3.Normalize(new Vector3(p.X, 0, p.Z));
            var cap = v < Sides ? -Vector3.UnitY : Vector3.UnitY;
            foreach (var (face, n) in At(mesh, v)) Near(face < Sides ? radial : cap, n);
        }
        // 32 side vertices (one a rim vertex) and 32 cap vertices.
        Assert.Equal(4 * Sides, ImportedVertices(mesh));
    }

    [Fact]
    public void TheSmoothAngleIsWrittenOnlyWhenSet()
    {
        var box = Box();
        Assert.Null(box.SmoothAngle);
        Assert.Equal(MeshFile.DefaultSmoothAngle, box.EffectiveSmoothAngle);
        Assert.DoesNotContain("smooth_angle", box.Write());
        var set = Box(head: "smooth_angle 45");
        var text = set.Write();
        Assert.Contains("palette palette\nsmooth_angle 45\nvertices", text);
        Assert.Equal(text, MeshFile.Parse(text, "box.mesh").Write());
        Assert.Throws<KdlException>(() => Box(head: "smooth_angle 200"));
        Assert.Throws<KdlException>(() => Box(head: "smooth_angle"));
    }

    [Fact]
    public void SmoothTrueIsSmoothToTheMarkedEdgesWithNoAngle()
    {
        // `smooth=#true` (what every smooth face was written as before 2026-12-20): smooth up to
        // the marked edges, no angle, as it always shaded: the box's eight vertices, where no
        // flag gives it 24 (sharp by the default angle).
        var marked = Box("smooth=#true");
        Assert.True(marked.Groups[0].Smooth);
        Assert.Contains("faces smooth=#true {", marked.Write());
        Assert.Equal(8, ImportedVertices(marked));
        Assert.Equal(24, ImportedVertices(Box()));
        Assert.Equal(180f, marked.MarkedSmoothAngle);
        // A face's own `smooth=#true` in a group without a flag: that face has no angle, the
        // others the default's.
        var text = """
            version 1
            palette palette
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 0 1
                v 0 0 1
            }
            faces {
                f 0 1 2 3 gradient=skin smooth=#true
                f 0 3 2 gradient=skin smooth=#false
            }

            """.Replace("\r\n", "\n");
        Assert.Equal(text, MeshFile.Parse(text, "old.mesh").Write());
        Assert.Null(MeshFileFormat.Canonical(text, "old.mesh"));
        // Three meanings: none, #true and #false differ, so neither flag is a default.
        Assert.False(MeshFileFormat.SameContent(text, text.Replace(" smooth=#true", ""), "old.mesh", out _));
        Assert.False(MeshFileFormat.SameContent(text, text.Replace(" smooth=#false", ""), "old.mesh", out _));
        var grouped = "version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 0 1\n}\nfaces smooth=#true {\n    f 0 1 2 gradient=skin\n}\n";
        Assert.False(MeshFileFormat.SameContent(grouped, grouped.Replace(" smooth=#true", ""), "old.mesh", out _));
        // A face's flag equal to its group's is the group's.
        Assert.True(MeshFileFormat.SameContent(grouped, grouped.Replace("gradient=skin", "gradient=skin smooth=#true"), "old.mesh", out _));
    }

    [Fact]
    public void AMeshsOwnSmoothAngleAppliesToItsSmoothTrueFaces()
    {
        // The mesh sets its angle: its smooth=#true faces take it too (45: the box's right angles
        // are sharp), and 180 smooths every face but the marked edges.
        var set = Box("smooth=#true", head: "smooth_angle 45");
        Assert.Equal(45f, set.MarkedSmoothAngle);
        Assert.Equal(24, ImportedVertices(set));
        Assert.Equal(8, ImportedVertices(Box("smooth=#true", head: "smooth_angle 180")));
        // Mixed in one mesh: a #true face has no angle, its neighbours with no flag 30 degrees.
        var smooth = new bool[6];
        var minDot = new float[6];
        Box("smooth=#true").FaceShading(smooth, minDot);
        Assert.All(minDot, d => Assert.Equal(MeshNormals.MinDot(180f), d));
        Box().FaceShading(smooth, minDot);
        Assert.All(minDot, d => Assert.Equal(MeshNormals.MinDot(30f), d));
        Assert.All(smooth, Assert.True);
    }
}
