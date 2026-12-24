//
//  The planar rule and the cut. MeshConvert never writes a face the editor's importer would
//  report as "not planar": it cuts the polygon instead (Geometry.CutPlanar). The tool references
//  nothing of the editor, so its copy of the importer's rule (Geometry.OffPlane and
//  NonPlanarTolerance against MeshImporter.CheckPlanar) is held to the importer here: the
//  same faces through both, far from the threshold, on either side of it and at it. A change to
//  the importer's rule that the tool does not follow fails TheToolsVerdictIsTheImporters.
//

using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class PlanarTests
{
    private const string Gradient = "wood_brown";

    private static Vector3 Rounded(Vector3 p) => new(MeshText.RoundPosition(p.X), MeshText.RoundPosition(p.Y), MeshText.RoundPosition(p.Z));

    // The importer's verdict on each face: a .mesh of them all (each on vertices of its own)
    // through MeshFile.Parse and MeshImporter.Import, and which faces it reports.
    private static bool[] ImporterReports(IReadOnlyList<Vector3[]> faces)
    {
        var text = new MeshText();
        var group = new MeshGroup();
        foreach (var corners in faces)
        {
            var first = text.Vertices.Count;
            text.Vertices.AddRange(corners);
            group.Faces.Add(new MeshFace { Vertices = Enumerable.Range(first, corners.Length).ToArray(), Gradient = Gradient });
        }
        text.Groups.Add(group);
        var parsed = MeshFile.Parse(text.Write(), "planar.mesh");
        var diagnostics = new List<MeshDiagnostic>();
        MeshImporter.Import(parsed, MeshPalette.Load(TestPaths.Palette), "planar", diagnostics);
        Assert.All(diagnostics, d => Assert.Contains("not planar", d.Message));
        var lines = diagnostics.Select(d => d.Line).ToHashSet();
        var read = parsed.Groups.Single().Faces;
        Assert.Equal(faces.Count, read.Count);
        // (The corners went through the text: what the importer measured is what the tool measures.)
        for (var f = 0; f < faces.Count; f++)
            for (var k = 0; k < faces[f].Length; k++)
                Assert.Equal(faces[f][k], parsed.Vertices[read[f].Vertices[k]]);
        return read.Select(face => lines.Contains(face.Line)).ToArray();
    }

    // A square of edge `size` at `at` with its third corner lifted.
    private static Vector3[] LiftedSquare(Vector3 at, float size, float lift) =>
    [
        Rounded(at), Rounded(at + new Vector3(size, 0, 0)), Rounded(at + new Vector3(size, size, lift)), Rounded(at + new Vector3(0, size, 0)),
    ];

    [Fact]
    public void TheToolsVerdictIsTheImporters()
    {
        var faces = new List<Vector3[]>();
        var column = 0;
        // (Each face somewhere else within a few metres of the origin, where 0.1 mm is well
        // inside a float; faces may lie through one another, they share no vertex.)
        Vector3 Next(float size) => new(column++ % 11 * 0.37f - 2f, size * 3f, column % 7 * 0.53f);

        // Squares from 0.5 mm to 7 m with one corner lifted from nothing to 1.6 of the edge (the
        // rule turns near 0.7: the plane through the centre leaves every corner a quarter of the
        // lift off it), and around the lift where the tool's verdict turns, every 0.1 mm: the
        // nearest a written face comes to the threshold from either side. The smallest ones sit
        // at the rule's 0.1 mm floor.
        foreach (var size in new[] { 0.0005f, 0.002f, 0.01f, 0.05f, 0.3f, 1.5f, 7f })
        {
            var turn = -1f;
            for (var step = 0; step <= 80; step++)
            {
                var lift = size * 1.6f * step / 80f;
                var face = LiftedSquare(Next(size), size, lift);
                faces.Add(face);
                if (turn < 0 && Geometry.OffPlane(face)) turn = lift;
            }
            if (turn < 0) continue;
            for (var step = -8; step <= 8; step++)
                faces.Add(LiftedSquare(Next(size), size, MathF.Max(0, turn + step * 0.0001f)));
        }
        // Polygons of 4 to 7 corners in any plane, their corners pushed off it by a share of
        // their size on both sides of the tolerance.
        var random = new Random(20261208);
        for (var i = 0; i < 600; i++)
        {
            var n = 4 + i % 4;
            var radius = 0.02f + (float)random.NextDouble() * 0.8f;
            var turn = Quaternion.CreateFromYawPitchRoll((float)random.NextDouble() * 6f, (float)random.NextDouble() * 6f, (float)random.NextDouble() * 6f);
            var push = radius * new[] { 0.05f, 0.15f, 0.25f, 0.35f, 0.5f, 0.9f }[i % 6];
            var at = Next(radius);
            var face = new Vector3[n];
            for (var k = 0; k < n; k++)
            {
                var angle = k * MathF.Tau / n;
                var p = new Vector3(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, ((float)random.NextDouble() * 2f - 1f) * push);
                face[k] = Rounded(at + Vector3.Transform(p, turn));
            }
            faces.Add(face);
        }

        var importer = ImporterReports(faces);
        int reported = 0, accepted = 0;
        for (var f = 0; f < faces.Count; f++)
        {
            Assert.True(importer[f] == Geometry.OffPlane(faces[f]),
                $"face {f} ({string.Join(" / ", faces[f])}): the importer {(importer[f] ? "reports" : "accepts")} it, MeshConvert's Geometry.OffPlane says otherwise");
            if (importer[f]) reported++;
            else accepted++;
        }
        // The sweep is on both sides of the rule.
        Assert.True(reported > 200, $"{reported} faces reported");
        Assert.True(accepted > 200, $"{accepted} faces accepted");
    }

    private static void Same(List<int[]> faces, params int[][] expected)
    {
        Assert.True(faces.Count == expected.Length && faces.Zip(expected).All(pair => pair.First.SequenceEqual(pair.Second)),
            $"faces {string.Join(" | ", faces.Select(f => string.Join(' ', f)))}, expected {string.Join(" | ", expected.Select(f => string.Join(' ', f)))}");
    }

    [Fact]
    public void AQuadIsCutOnItsFlatterDiagonal()
    {
        // A unit square with one corner lifted by more than its edge: flat but for the triangle at
        // that corner, so the flatter cut is the diagonal that does not pass through it.
        for (var lifted = 0; lifted < 4; lifted++)
        {
            Vector3[] corners = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)];
            corners[lifted].Z = 1.2f;
            Assert.True(Geometry.OffPlane(corners));
            var pieces = new List<int[]>();
            Geometry.CutPlanar(corners, [10, 11, 12, 13], pieces);
            if (lifted is 1 or 3)
            {
                // the first corner's diagonal, as the importer's fan
                Same(pieces, [10, 11, 12], [10, 12, 13]);
            }
            else
            {
                Same(pieces, [10, 11, 13], [11, 12, 13]);
            }
        }

        // A saddle folds alike on both diagonals: the first corner's, the fan the importer draws.
        Vector3[] saddle = [new(0, 0, 0.3f), new(1, 0, -0.3f), new(1, 1, 0.3f), new(0, 1, -0.3f)];
        Assert.True(Geometry.OffPlane(saddle));
        var cut = new List<int[]>();
        Geometry.CutPlanar(saddle, [0, 1, 2, 3], cut);
        Same(cut, [0, 1, 2], [0, 2, 3]);

        // A quad the importer accepts stays the quad it is, however it is twisted under the rule.
        Vector3[] slight = [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0.3f), new(0, 1, 0)];
        Assert.False(Geometry.OffPlane(slight));
        cut.Clear();
        Geometry.CutPlanar(slight, [4, 5, 6, 7], cut);
        Same(cut, [4, 5, 6, 7]);
    }

    private static Vector3 Newell(IReadOnlyList<Vector3> positions, int[] face) => Geometry.Newell(face.Select(v => positions[v]).ToList());

    // The pieces are the polygon: its corners only, each piece in the polygon's order, as many
    // triangles drawn, every piece facing as the polygon does and none the importer would report.
    private static void AssertPieces(Vector3[] corners, List<int[]> pieces)
    {
        var n = corners.Length;
        var whole = Vector3.Normalize(Geometry.Newell(corners));
        Assert.Equal(n - 2, pieces.Sum(p => p.Length - 2));
        var area = Vector3.Zero;
        foreach (var piece in pieces)
        {
            Assert.True(piece.Length >= 3);
            Assert.Equal(piece.Length, piece.Distinct().Count());
            Assert.All(piece, v => Assert.InRange(v, 0, n - 1));
            // in the polygon's cyclic order: from its lowest corner the indices only rise
            var low = Array.IndexOf(piece, piece.Min());
            for (var k = 1; k < piece.Length; k++)
                Assert.True(piece[(low + k) % piece.Length] > piece[(low + k - 1) % piece.Length], $"piece {string.Join(' ', piece)} is not in the polygon's order");
            var normal = Newell(corners, piece);
            Assert.True(Vector3.Dot(normal, whole) > 0, $"piece {string.Join(' ', piece)} faces the other way");
            Assert.False(Geometry.OffPlane(piece.Select(v => corners[v]).ToList()));
            area += normal;
        }
        // (the vector areas of the pieces add up to the polygon's: nothing outside it, nothing twice)
        Assert.True((area - Geometry.Newell(corners)).Length() < 1e-4f);
    }

    [Fact]
    public void APolygonOfMoreCornersIsCutIntoPlanarPieces()
    {
        // A hexagon folded square along the line through its corners 0 and 3: cut there, into its
        // two flat halves, and no further.
        Vector3[] folded = [new(0, 0, 0), new(1, -1, 0), new(2, -1, 0), new(3, 0, 0), new(2, 0, 1), new(1, 0, 1)];
        Assert.True(Geometry.OffPlane(folded));
        var pieces = new List<int[]>();
        Geometry.CutPlanar(folded, [0, 1, 2, 3, 4, 5], pieces);
        Same(pieces, [0, 1, 2, 3], [0, 3, 4, 5]);
        AssertPieces(folded, pieces);

        // A dome of seven corners, no two in a plane with the rest: pieces the importer accepts.
        var dome = new Vector3[7];
        for (var k = 0; k < 7; k++)
            dome[k] = new Vector3(MathF.Cos(k * MathF.Tau / 7), MathF.Sin(k * MathF.Tau / 7), k % 2 == 0 ? 0.6f : -0.5f + 0.05f * k);
        Assert.True(Geometry.OffPlane(dome));
        pieces.Clear();
        Geometry.CutPlanar(dome, [0, 1, 2, 3, 4, 5, 6], pieces);
        Assert.True(pieces.Count > 1);
        AssertPieces(dome, pieces);

        // An L (concave at its corner 3) with its far end lifted: the cuts stay inside it.
        Vector3[] ell = [new(0, 0, 0), new(2, 0, 0), new(2, 1, 0), new(1, 1, 0), new(1, 2, 1.5f), new(0, 2, 1.5f)];
        Assert.True(Geometry.OffPlane(ell));
        pieces.Clear();
        Geometry.CutPlanar(ell, [0, 1, 2, 3, 4, 5], pieces);
        AssertPieces(ell, pieces);
        // seen from above, no piece reaches into the L's notch (its corner 2 with its corners 4 or 5)
        Assert.DoesNotContain(pieces, p => p.Contains(2) && (p.Contains(4) || p.Contains(5)));
    }

    // Four faces apart from one another in the geometry's space (Z up): a flat quad, a quad with a
    // corner lifted 1.2 of its edge (reported), one lifted 0.3 (twisted, under the rule), and the
    // hexagon folded square along its corners 0-3.
    private static (List<Vector3> Vertices, List<int[]> Polygons) Strip()
    {
        Vector3[][] faces =
        [
            [new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0)],
            [new(2, 0, 0), new(3, 0, 0), new(3, 1, 1.2f), new(2, 1, 0)],
            [new(4, 0, 0), new(5, 0, 0), new(5, 1, 0.3f), new(4, 1, 0)],
            [new(6, 0, 0), new(7, -1, 0), new(8, -1, 0), new(9, 0, 0), new(8, 0, 1), new(7, 0, 1)],
        ];
        var vertices = new List<Vector3>();
        var polygons = new List<int[]>();
        foreach (var face in faces)
        {
            polygons.Add(Enumerable.Range(vertices.Count, face.Length).ToArray());
            vertices.AddRange(face);
        }
        return (vertices, polygons);
    }

    [Fact]
    public void AConversionWritesNoFaceTheImporterReports()
    {
        var (vertices, polygons) = Strip();
        var uvs = vertices.Select(v => new Vector2(0.2f + 0.05f * (v.X % 2), 0.7f + 0.05f * (v.Y % 2))).ToList();
        var fbx = TestPaths.Scratch("strip.fbx");
        File.WriteAllText(fbx, FbxModelTests.FbxText(vertices, polygons, uvs, [], "ByVertice", "-90,0,0", "100,100,100", 1, embed: true));
        var o = new ConvertOptions
        {
            Fbx = fbx, Out = Path.ChangeExtension(fbx, ".mesh"), Name = "strip", Kind = "prop", Height = 0.9, Rows = TestPaths.Rows, Palette = TestPaths.Palette,
            Hints = ["wood"], Median = 0, Report = Path.ChangeExtension(fbx, ".json"),
        };
        var result = Converter.Run(o);

        // Two polygons cut (the lifted quad, the folded hexagon) into two faces each; the report
        // says so, and that nothing written is off its plane.
        Assert.Equal(2, (int)result["planarCut"]!["polygons"]!);
        Assert.Equal(4, (int)result["planarCut"]!["faces"]!);
        Assert.Equal(0, (int)result["nonPlanar"]!);
        Assert.Equal(6, (int)result["faces"]!);
        Assert.Equal(4, (int)result["polygons"]!["quads"]!);
        Assert.Equal(2, (int)result["polygons"]!["triangles"]!);
        Assert.Equal(0, (int)result["polygons"]!["ngons"]!);
        Assert.Equal(10, (int)result["triangles"]!);            // what the four polygons drew as
        Assert.Equal(1, (int)result["source"]!["ngons"]!);

        var mesh = MeshText.Read(o.Out);
        var faces = mesh.Groups.Single().Faces.Select(f => f.Vertices).ToList();
        Same(faces, [0, 1, 2, 3], [4, 5, 7], [5, 6, 7], [8, 9, 10, 11], [12, 13, 14, 15], [12, 15, 16, 17]);
        Assert.Single(mesh.Groups.Single().Faces.Select(f => f.Gradient).Distinct());

        // No vertex added, moved or reordered: vertex i is the file's vertex i, the whole model
        // only scaled and placed (every distance between two vertices the same share of the file's).
        Assert.Equal(vertices.Count, mesh.Vertices.Count);
        var scale = Vector3.Distance(mesh.Vertices[0], mesh.Vertices[9]) / Vector3.Distance(vertices[0], vertices[9]);
        for (var i = 0; i < vertices.Count; i++)
            for (var j = i + 1; j < vertices.Count; j++)
                Assert.True(MathF.Abs(Vector3.Distance(mesh.Vertices[i], mesh.Vertices[j]) - scale * Vector3.Distance(vertices[i], vertices[j])) < 3e-4f, $"vertices {i} and {j}");

        // And the editor's importer has nothing to say about it.
        var text = File.ReadAllText(o.Out);
        var parsed = MeshFile.Parse(text, o.Out);
        Assert.Equal(text, parsed.Write());
        var diagnostics = new List<MeshDiagnostic>();
        var imported = MeshImporter.Import(parsed, MeshPalette.Load(TestPaths.Palette), "strip", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(30, imported.Indices.Length);
    }
}
