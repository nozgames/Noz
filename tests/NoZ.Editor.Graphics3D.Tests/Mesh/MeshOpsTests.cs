//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The topology operators (MeshOps.cs on MeshEdit.cs): delete, dissolve, merge, rotate edge and
//  make face on small hand-made meshes (a quad grid, a cube, an n-gon, per-corner tones and sharp
//  edges, a boundary): counts, renumbered indices, kept attributes, refusals that change nothing,
//  results the format reads back clean, undo through the document's snapshot, the select
//  history, the normals shared by the importer and the editor's surface, and the time an
//  operator takes on a dense mesh.
//

using System.Diagnostics;
using System.Numerics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshOpsTests(ITestOutputHelper output)
{
    // ---- meshes ----

    // An n x n grid of quads on y = 0, facing up: vertex (x, z) is z * (n + 1) + x, face (x, z)
    // is z * n + x with corners (x,z) (x,z+1) (x+1,z+1) (x+1,z).
    private static string Grid(int n, Func<int, int, string>? attributes = null, string extra = "")
    {
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        for (var z = 0; z <= n; z++)
            for (var x = 0; x <= n; x++)
                text.Append($"    v {x} 0 {z}\n");
        text.Append("}\nfaces {\n");
        for (var z = 0; z < n; z++)
            for (var x = 0; x < n; x++)
            {
                int V(int vx, int vz) => vz * (n + 1) + vx;
                text.Append($"    f {V(x, z)} {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} {attributes?.Invoke(x, z) ?? "gradient=stone"}\n");
            }
        text.Append("}\n").Append(extra);
        return text.ToString();
    }

    private const string Cube = """
        version 1
        palette palette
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
        faces {
            f 0 1 2 3 gradient=stone
            f 4 7 6 5 gradient=stone
            f 0 4 5 1 gradient=wood
            f 1 5 6 2 gradient=wood
            f 2 6 7 3 gradient=wood
            f 3 7 4 0 gradient=wood
        }

        """;

    private static MeshFile Parse(string text) => MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh");

    private static MeshSelection Selection(MeshFile mesh, MeshSelectModes modes = MeshSelectModes.Vertex)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(modes);
        return selection;
    }

    private static MeshSelection Select(MeshFile mesh, MeshElementKind kind, params int[] indices)
    {
        var modes = kind switch { MeshElementKind.Vertex => MeshSelectModes.Vertex, MeshElementKind.Edge => MeshSelectModes.Edge, _ => MeshSelectModes.Face };
        var selection = Selection(mesh, modes);
        selection.Apply(kind, indices, MeshSelectOp.Set, lastActive: true);
        return selection;
    }

    private static int Edge(MeshSelection selection, int a, int b) => selection.Topology.FindEdge(a, b);

    private static MeshSelection SelectEdges(MeshFile mesh, params (int A, int B)[] edges)
    {
        var selection = Selection(mesh, MeshSelectModes.Edge);
        selection.Apply(MeshElementKind.Edge, edges.Select(e => Edge(selection, e.A, e.B)), MeshSelectOp.Set, lastActive: true);
        return selection;
    }

    // The result changed the mesh, reads back clean, writes back the same, and its topology and
    // selection fit it.
    private static MeshOpResult Valid(MeshOpResult result)
    {
        Assert.True(result.Changed, result.Message);
        var mesh = result.Mesh!;
        var text = mesh.Write();
        var parsed = MeshFile.Parse(text, "test.mesh");
        // (A test mesh may name no palette; nothing else is reported.)
        Assert.DoesNotContain(parsed.Diagnostics, d => !d.Message.Contains("names no palette"));
        Assert.Equal(text, parsed.Write());
        foreach (var face in parsed.Faces) Assert.True(MeshFile.IsFaceUsable(face, parsed.Vertices.Count));
        Assert.True(result.Topology!.SameShape(MeshTopology.Build(parsed)));
        Assert.Same(result.Topology, result.Selection!.Topology);
        // No float noise: every number written is short.
        foreach (var line in text.Split('\n'))
            foreach (var word in line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (word.Contains('.') && float.TryParse(word, System.Globalization.CultureInfo.InvariantCulture, out _))
                    Assert.True(word.Length <= 8, $"'{word}' in '{line}'");
        return result;
    }

    // A refusal: nothing changed, the source and selection untouched.
    private static void Refused(MeshOpResult result, MeshFile mesh, string before, MeshSelection selection, MeshSelection selectionBefore, string reason)
    {
        Assert.False(result.Changed);
        Assert.Contains(reason, result.Message);
        Assert.Null(result.Mesh);
        Assert.Equal(before, mesh.Write());
        Assert.True(selection.SameAs(selectionBefore));
    }

    private static int[] Corners(MeshFile mesh, int face) => mesh.Faces.ElementAt(face).Vertices;

    private static bool HasFace(MeshFile mesh, params int[] corners)
    {
        foreach (var face in mesh.Faces)
        {
            var v = face.Vertices;
            if (v.Length != corners.Length) continue;
            var at = Array.IndexOf(v, corners[0]);
            if (at < 0) continue;
            var same = true;
            for (var i = 0; i < v.Length; i++) same &= v[(at + i) % v.Length] == corners[i];
            if (same) return true;
        }
        return false;
    }

    private static Vector3 Normal(MeshFile mesh, MeshFace face) =>
        Vector3.Normalize(MeshNormals.Newell(mesh.Vertices, face.Vertices));

    // ---- delete ----

    [Fact]
    public void DeleteVerticesTakesTheirFacesAndLeavesTheOtherCorners()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Vertex, 5)));
        Assert.Equal(15, result.Mesh!.Vertices.Count);
        Assert.Equal(5, result.Mesh.FaceCount);
        // Renumbered: vertex 15 (3,3) is 14 now; the last face (2,2) is 10 14 15 11 -> 9 13 14 10.
        Assert.Equal(new Vector3(3, 0, 3), result.Mesh.Vertices[14]);
        Assert.True(HasFace(result.Mesh, 9, 13, 14, 10));
        Assert.Equal(0, result.Selection!.VertexCount);
    }

    [Fact]
    public void DeleteEdgesTakesTheirFacesAndVerticesLeftWithoutAFace()
    {
        var mesh = Parse(Grid(3));
        // An inner edge: its two faces go, every vertex still has a face.
        var inner = Valid(MeshOps.Delete(mesh, SelectEdges(mesh, (5, 6))));
        Assert.Equal(16, inner.Mesh!.Vertices.Count);
        Assert.Equal(7, inner.Mesh.FaceCount);
        // A corner's boundary edge: its face goes and so does the corner.
        var corner = Valid(MeshOps.Delete(mesh, SelectEdges(mesh, (0, 1))));
        Assert.Equal(15, corner.Mesh!.Vertices.Count);
        Assert.Equal(8, corner.Mesh.FaceCount);
    }

    [Fact]
    public void DeleteFacesKeepsWhatOtherFacesStillUse()
    {
        var mesh = Parse(Grid(3));
        var one = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Face, 4)));
        Assert.Equal(16, one.Mesh!.Vertices.Count);
        Assert.Equal(8, one.Mesh.FaceCount);
        var corner = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Face, 0)));
        Assert.Equal(15, corner.Mesh!.Vertices.Count);
        var all = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Face, 0, 1, 2, 3, 4, 5, 6, 7, 8)));
        Assert.Empty(all.Mesh!.Vertices);
        Assert.Equal(0, all.Mesh.FaceCount);
    }

    [Fact]
    public void DeleteRefusesAnEmptySelection()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var selection = Selection(mesh);
        var snapshot = selection.Clone();
        Refused(MeshOps.Delete(mesh, selection), mesh, before, selection, snapshot, "no vertices selected");
    }

    // ---- dissolve vertices ----

    [Fact]
    public void DissolveAnInnerVertexJoinsItsFaces()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Vertex, 5)));
        Assert.Equal(15, result.Mesh!.Vertices.Count);
        Assert.Equal(6, result.Mesh.FaceCount);
        // Around old 5: 0 4 8 9 10 6 2 1 -> renumbered (above 5 down one) 0 4 7 8 9 5 2 1.
        var joined = result.Mesh.Faces.Single(f => f.Vertices.Length == 8);
        Assert.True(HasFace(result.Mesh, 0, 4, 7, 8, 9, 5, 2, 1), string.Join(' ', joined.Vertices));
        Assert.True(Normal(result.Mesh, joined).Y > 0.99f);
    }

    [Fact]
    public void DissolveABoundaryVertexJoinsItsFacesWithoutIt()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Vertex, 1)));
        Assert.Equal(8, result.Mesh!.FaceCount);
        // Faces 0 (0 4 5 1) and 1 (1 5 6 2) -> 0 4 5 6 2, then renumbered (above 1 down one).
        Assert.True(HasFace(result.Mesh, 0, 3, 4, 5, 1));
    }

    [Fact]
    public void DissolveAVertexBetweenTwoEdgesLeavesItsFace()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Vertex, 0)));
        Assert.Equal(9, result.Mesh!.FaceCount);
        Assert.True(HasFace(result.Mesh, 3, 4, 0));
    }

    [Fact]
    public void DissolveRefusesATriangleCorner()
    {
        var mesh = Parse("version 1\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 0 0 1\n}\nfaces {\n    f 0 2 1\n}\n");
        var before = mesh.Write();
        var selection = Select(mesh, MeshElementKind.Vertex, 1);
        var snapshot = selection.Clone();
        Refused(MeshOps.Dissolve(mesh, selection), mesh, before, selection, snapshot, "2 corners");
    }

    // ---- dissolve edges ----

    [Fact]
    public void DissolveAnEdgeJoinsItsTwoFaces()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, (5, 6))));
        Assert.Equal(8, result.Mesh!.FaceCount);
        Assert.Equal(16, result.Mesh.Vertices.Count);
        // Faces 1 (1 5 6 2) and 4 (5 9 10 6): 1 5 9 10 6 2.
        Assert.True(HasFace(result.Mesh, 1, 5, 9, 10, 6, 2));
        Assert.Equal(1, result.Selection!.FaceCount);
    }

    [Fact]
    public void DissolveAnEdgeLoopDropsTheEndsLeftBetweenTwoEdges()
    {
        var mesh = Parse(Grid(3));
        // The column of edges at x = 1: three regions of two faces; every vertex of the column
        // is left between two edges and goes (1 and 13 on the boundary, 5 and 9 inside).
        var result = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, (1, 5), (5, 9), (9, 13))));
        Assert.Equal(6, result.Mesh!.FaceCount);
        Assert.Equal(12, result.Mesh.Vertices.Count);
        Assert.True(HasFace(result.Mesh, 0, 3, 4, 1));
    }

    // A face by its corners' (x, z) positions, in order, from any start.
    private static bool HasFaceAt(MeshFile mesh, params (float X, float Z)[] corners)
    {
        var index = new int[corners.Length];
        for (var i = 0; i < corners.Length; i++)
        {
            index[i] = -1;
            for (var v = 0; v < mesh.Vertices.Count; v++)
                if (mesh.Vertices[v].X == corners[i].X && mesh.Vertices[v].Z == corners[i].Z) index[i] = v;
            if (index[i] < 0) return false;
        }
        return HasFace(mesh, index);
    }

    [Fact]
    public void DissolveEdgesJoinsAcrossSelectedEdgesOnly()
    {
        // An L of edges on a 3 x 3 grid: up x = 1 from z = 0 to 2, then along z = 2 to x = 3.
        // Three regions ({0,1}, {3,4,7}, {5,8}), never joined across the unselected edges
        // between them; the dissolved edges' ends left between two edges go (Blender's
        // Dissolve Vertices), so an unselected edge through one of them straightens.
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, (1, 5), (5, 9), (9, 10), (10, 11))));
        var m = result.Mesh!;
        Assert.Equal(5, m.FaceCount);
        Assert.Equal(11, m.Vertices.Count);
        Assert.True(HasFaceAt(m, (0, 0), (0, 1), (2, 1), (2, 0)));                 // {0,1}
        Assert.True(HasFaceAt(m, (0, 1), (0, 2), (1, 3), (2, 3), (2, 1)));         // {3,4,7}
        Assert.True(HasFaceAt(m, (2, 1), (2, 3), (3, 3), (3, 1)));                 // {5,8}
        Assert.True(HasFaceAt(m, (1, 0), (2, 1), (3, 1), (3, 0)) || HasFaceAt(m, (2, 0), (2, 1), (3, 1), (3, 0)));
        Assert.True(HasFaceAt(m, (0, 2), (0, 3), (1, 3)));                         // face 6, its corner 9 gone
        Assert.Contains("into 3 faces", result.Message);
        Assert.DoesNotContain("kept", result.Message);
    }

    [Fact]
    public void DissolveEdgesKeepsAnUnselectedEdgeAJoinWouldWrapAround()
    {
        // Three of the four edges round a 2 x 2 grid's middle: joining across all three would
        // close round the middle and leave the fourth (unselected) inside the face, so the last
        // join is skipped and its edge stays with the unselected one.
        var mesh = Parse(Grid(2));
        var result = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, (1, 4), (4, 5), (4, 7))));
        var m = result.Mesh!;
        Assert.Equal(2, m.FaceCount);
        Assert.Contains("kept 1", result.Message);
        var t = MeshTopology.Build(m);
        int At(float x, float z) => Enumerable.Range(0, m.Vertices.Count).Single(v => m.Vertices[v].X == x && m.Vertices[v].Z == z);
        Assert.True(t.FindEdge(At(0, 1), At(1, 1)) >= 0);                       // the unselected edge
        Assert.Equal(2, t.EdgeFaces(t.FindEdge(At(0, 1), At(1, 1))).Length);
        foreach (var face in m.Faces) Assert.True(Normal(m, face).Y > 0.99f);
    }

    // A cylinder of n quads round, `bands` high, open at both ends, wound outward.
    private static string Cylinder(int n, int bands)
    {
        var text = new StringBuilder();
        text.AppendLine("version 1").AppendLine("palette palette").AppendLine("vertices {");
        for (var r = 0; r <= bands; r++)
            for (var i = 0; i < n; i++)
            {
                var angle = i * MathF.Tau / n;
                text.AppendLine(System.FormattableString.Invariant($"    v {MathF.Round(MathF.Cos(angle), 4)} {r} {MathF.Round(MathF.Sin(angle), 4)}"));
            }
        text.AppendLine("}").AppendLine("faces {");
        for (var r = 0; r < bands; r++)
            for (var i = 0; i < n; i++)
                text.AppendLine($"    f {r * n + i} {(r + 1) * n + i} {(r + 1) * n + (i + 1) % n} {r * n + (i + 1) % n} gradient=stone");
        text.AppendLine("}");
        return text.ToString();
    }

    [Fact]
    public void DissolveEdgesOnACylinderNeverCloseARing()
    {
        const int n = 8;
        var mesh = Parse(Cylinder(n, 3));
        Assert.Equal(24, mesh.FaceCount);

        // The ring of upright edges round the middle band: its faces can't become one face (it
        // would be a ring), so the joins that would close it are skipped and two edges stay.
        var ring = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, [.. Enumerable.Range(0, n).Select(i => (n + i, 2 * n + i))])));
        Assert.Equal(16 + 2, ring.Mesh!.FaceCount);
        Assert.Equal(4 * n, ring.Mesh.Vertices.Count);
        Assert.Contains("kept 2", ring.Message);

        // The loop of edges round it at y = 2: each pair of quads above and below joins, and the
        // loop's vertices (left between two edges) go.
        var loop = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, [.. Enumerable.Range(0, n).Select(i => (2 * n + i, 2 * n + (i + 1) % n))])));
        Assert.Equal(16, loop.Mesh!.FaceCount);
        Assert.Equal(3 * n, loop.Mesh.Vertices.Count);
        Assert.All(loop.Mesh.Faces, face => Assert.Equal(4, face.Vertices.Length));
    }

    [Fact]
    public void DissolveEdgesRefusesWhenNoEdgeHasTwoFaces()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var selection = SelectEdges(mesh, (0, 1));
        var snapshot = selection.Clone();
        Refused(MeshOps.Dissolve(mesh, selection), mesh, before, selection, snapshot, "between two faces");
    }

    // Two triangles bent over the edge 0-2, a lining 2 mm under them: over the other diagonal the quad would sink
    // through it. Whichever corners the two begin at, and however they are named.
    [Fact]
    public void ABentQuadKeepsItsDiagonalOverALining()
    {
        int[][] ones = [[0, 1, 2], [1, 2, 0], [2, 0, 1]], twos = [[0, 2, 3], [2, 3, 0], [3, 0, 2]];
        foreach (var one in ones)
            foreach (var two in twos)
                foreach (var flipped in (bool[])[false, true])
                {
                    var (a, b) = flipped ? (two, one) : (one, two);
                    var mesh = MeshFile.Parse("version 1\npalette palette\nvertices {\n    v 0 0.02 0\n    v 0 0 0.1\n    v 0.1 0.02 0.1\n    v 0.1 0 0\n    v 0 0.018 0\n    v 0 -0.002 0.1\n    v 0.1 0.018 0.1\n    v 0.1 -0.002 0\n    v -0.1 0.02 0\n    v 0.2 0.02 0.1\n}\n"
                        + $"faces {{\n    f {string.Join(' ', a)} gradient=stone tone=0.5\n    f {string.Join(' ', b)} gradient=stone tone=0.5\n    f 4 5 6 gradient=wood tone=0.5\n    f 4 6 7 gradient=wood tone=0.5\n    f 1 0 8 gradient=wood tone=0.5\n    f 3 2 9 gradient=wood tone=0.5\n}}\n", "test.mesh");
                    foreach (var selection in (MeshSelection[])[SelectEdges(mesh, (0, 2)), Select(mesh, MeshElementKind.Face, 0, 1)])
                    {
                        var result = Valid(MeshOps.Dissolve(mesh, selection));
                        var quad = Assert.Single(result.Mesh!.Faces, f => f.Gradient == "stone").Vertices;
                        Assert.Contains(quad[0], (int[])[0, 2]);
                        // Over the lining's middle as before: 2 mm.
                        var middle = (result.Mesh.Vertices[quad[0]] + result.Mesh.Vertices[quad[2]]) / 2f;
                        Assert.Equal(0.02f, middle.Y, 1e-6f);
                        Assert.DoesNotContain("moves", result.Message);
                    }
                }
        // A bump that goes can't stay where it was, and that is said.
        var bump = MeshFile.Parse("version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 0 0 0.1\n    v 0.1 0 0.1\n    v 0.1 0 0\n    v 0.05 0.01 0.05\n}\nfaces {\n    f 0 1 4 gradient=stone\n    f 1 2 4 gradient=stone\n    f 2 3 4 gradient=stone\n    f 3 0 4 gradient=stone\n}\n", "test.mesh");
        Assert.Contains("the surface of 1 of them moves, by up to 10.0 mm", Valid(MeshOps.Dissolve(bump, Select(bump, MeshElementKind.Vertex, 4))).Message);
    }

    // ---- dissolve faces ----

    [Fact]
    public void DissolveFacesMakesOneFacePerRegion()
    {
        var mesh = Parse(Grid(4));
        // A 2 x 2 block and, apart, a pair: two regions.
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Face, 0, 1, 4, 5, 3, 7)));
        Assert.Equal(12, result.Mesh!.FaceCount);
        // The block's middle vertex (6) is inside it and goes; the pair's side ones stay.
        Assert.Equal(24, result.Mesh.Vertices.Count);
        Assert.Equal(2, result.Selection!.FaceCount);
        foreach (var face in result.Mesh.Faces) Assert.True(Normal(result.Mesh, face).Y > 0.99f);
    }

    [Fact]
    public void DissolveEveryFaceOfAGridLeavesItsOutline()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Face, 0, 1, 2, 3, 4, 5, 6, 7, 8)));
        Assert.Equal(1, result.Mesh!.FaceCount);
        Assert.Equal(12, result.Mesh.Vertices.Count);
        Assert.Equal(12, result.Mesh.Faces.Single().Vertices.Length);
    }

    [Fact]
    public void DissolveFacesRefusesAHoleASolidAndASingleFace()
    {
        var grid = Parse(Grid(3));
        var before = grid.Write();
        var ring = Select(grid, MeshElementKind.Face, 0, 1, 2, 3, 5, 6, 7, 8);
        var snapshot = ring.Clone();
        Refused(MeshOps.Dissolve(grid, ring), grid, before, ring, snapshot, "hole");

        var cube = Parse(Cube);
        var cubeText = cube.Write();
        var all = Select(cube, MeshElementKind.Face, 0, 1, 2, 3, 4, 5);
        var allSnapshot = all.Clone();
        Refused(MeshOps.Dissolve(cube, all), cube, cubeText, all, allSnapshot, "close a solid");

        var one = Select(grid, MeshElementKind.Face, 4);
        var oneSnapshot = one.Clone();
        Refused(MeshOps.Dissolve(grid, one), grid, before, one, oneSnapshot, "two or more");
    }

    [Fact]
    public void DissolveRefusesFacesThatWindBothWays()
    {
        // Face 1 is wound backwards.
        var mesh = Parse("version 1\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n    v 2 0 1\n    v 2 0 0\n}\nfaces {\n    f 0 1 2 3\n    f 2 3 5 4\n}\n");
        var before = mesh.Write();
        var selection = Select(mesh, MeshElementKind.Face, 0, 1);
        var snapshot = selection.Clone();
        Refused(MeshOps.Dissolve(mesh, selection), mesh, before, selection, snapshot, "same way");
    }

    [Fact]
    public void JoinedFaceTakesTheActiveFaceElseTheLargest()
    {
        // Face 1 is wider (x from 1 to 3) than face 0; different gradients and smoothing.
        var mesh = Parse("""
            version 1
            vertices {
                v 0 0 0
                v 0 0 1
                v 1 0 1
                v 1 0 0
                v 3 0 1
                v 3 0 0
            }
            faces {
                f 0 1 2 3 gradient=small tone=0.2
                f 3 2 4 5 gradient=large tone=0.8 smooth=#true
            }

            """);
        // A box: no active face; face 1 is the larger.
        var box = Selection(mesh, MeshSelectModes.Face);
        box.Apply([new MeshElement(MeshElementKind.Face, 0), new MeshElement(MeshElementKind.Face, 1)], MeshSelectOp.Set);
        var largest = Valid(MeshOps.Dissolve(mesh, box));
        var face = largest.Mesh!.Faces.Single();
        Assert.Equal("large", face.Gradient);
        Assert.Equal(0.8f, face.Tone);
        Assert.True(face.Smooth);

        // Face 0 active (selected last).
        var selection = Select(mesh, MeshElementKind.Face, 1, 0);
        Assert.Equal(new MeshElement(MeshElementKind.Face, 0), selection.Active);
        var withActive = Valid(MeshOps.Dissolve(mesh, selection));
        // The active face is in the region: it stays.
        Assert.Equal("small", withActive.Mesh!.Faces.Single().Gradient);
        Assert.Equal(0.2f, withActive.Mesh.Faces.Single().Tone);
    }

    [Fact]
    public void DissolveKeepsPerCornerTonesForTheCornersThatSurvive()
    {
        var mesh = Parse("""
            version 1
            vertices {
                v 0 0 0
                v 0 0 1
                v 1 0 1
                v 1 0 0
                v 2 0 1
                v 2 0 0
            }
            faces {
                f 0 1 2 3 gradient=a { tone 0.1 0.2 0.3 0.4 }
                f 3 2 4 5 gradient=a tone=0.9
            }

            """);
        var result = Valid(MeshOps.Dissolve(mesh, SelectEdges(mesh, (2, 3))));
        // Ends 2 and 3 are left between two edges: they go; corners 0 1 from face 0, 4 5 from face 1.
        var face = result.Mesh!.Faces.Single();
        Assert.Equal(new[] { 0, 1, 2, 3 }, face.Vertices);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.9f, 0.9f }, face.CornerTones);
    }

    // ---- merge ----

    [Fact]
    public void MergeAtCentreCollapsesTheEdgeAndItsFaces()
    {
        var mesh = Parse(Grid(3, extra: "edges {\n    sharp 5 9\n    sharp 6 10\n}\n"));
        var result = Valid(MeshOps.Merge(mesh, Select(mesh, MeshElementKind.Vertex, 5, 6), MeshMergeAt.Center));
        var m = result.Mesh!;
        Assert.Equal(15, m.Vertices.Count);
        Assert.Equal(9, m.FaceCount);
        Assert.Equal(new Vector3(1.5f, 0, 1), m.Vertices[5]);
        // Faces 1 (1 5 6 2) and 4 (5 9 10 6) are triangles; 6 -> 5, above 6 down one.
        Assert.True(HasFace(m, 1, 5, 2));
        Assert.True(HasFace(m, 5, 8, 9));
        // Sharp edges follow their ends (5 9 -> 5 8, 6 10 -> 5 9).
        Assert.Equal(new[] { (5, 8), (5, 9) }, m.SharpEdges.Select(e => (e.A, e.B)));
        Assert.Equal(1, result.Selection!.VertexCount);
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 5), result.Selection.Active);
    }

    [Fact]
    public void MergeAtFirstUsesTheSelectHistory()
    {
        var mesh = Parse(Grid(3));
        // 6 first, then 5 (a list keeps its order).
        var selection = Select(mesh, MeshElementKind.Vertex, 6, 5);
        Assert.Equal(6, selection.FirstSelected);
        var result = Valid(MeshOps.Merge(mesh, selection, MeshMergeAt.First));
        // 6 stays (renumbered 5, since 5 goes), at its own place.
        Assert.Equal(new Vector3(2, 0, 1), result.Mesh!.Vertices[5]);
        Assert.Equal(15, result.Mesh.Vertices.Count);
    }

    [Fact]
    public void MergeAtFirstAfterABoxFallsBackToTheActiveThenRefuses()
    {
        var mesh = Parse(Grid(3));
        var selection = Selection(mesh);
        selection.Apply([new MeshElement(MeshElementKind.Vertex, 6), new MeshElement(MeshElementKind.Vertex, 5)], MeshSelectOp.Set);
        Assert.Equal(-1, selection.FirstSelected);
        Assert.Equal(2, selection.SelectHistoryCount);
        var before = mesh.Write();
        var snapshot = selection.Clone();
        Refused(MeshOps.Merge(mesh, selection, MeshMergeAt.First), mesh, before, selection, snapshot, "isn't known");

        // Shift+click on 6 makes it active (already selected): it's the fallback (and it moves to
        // the end of the history, ordered, but the first is still the box's).
        selection.Click(new MeshElement(MeshElementKind.Vertex, 6), extend: true);
        Assert.Equal(-1, selection.FirstSelected);
        var result = Valid(MeshOps.Merge(mesh, selection, MeshMergeAt.First));
        Assert.Equal(new Vector3(2, 0, 1), result.Mesh!.Vertices[5]);
    }

    [Fact]
    public void SelectHistoryFollowsClicksAndDeselection()
    {
        var mesh = Parse(Grid(2));
        var selection = Selection(mesh);
        selection.Click(new MeshElement(MeshElementKind.Vertex, 4), extend: false);
        selection.Click(new MeshElement(MeshElementKind.Vertex, 1), extend: true);
        selection.Click(new MeshElement(MeshElementKind.Vertex, 7), extend: true);
        Assert.Equal(new[] { 4, 1, 7 }, selection.SelectHistory);
        Assert.Equal(4, selection.FirstSelected);
        // Shift+click on the active one deselects it: it leaves the history.
        selection.Click(new MeshElement(MeshElementKind.Vertex, 7), extend: true);
        Assert.Equal(new[] { 4, 1 }, selection.SelectHistory);
        // Subtracting the first leaves the next one first.
        selection.Apply(MeshElementKind.Vertex, [4], MeshSelectOp.Subtract);
        Assert.Equal(1, selection.FirstSelected);
        // A clone carries it; deselect all clears it.
        Assert.Equal(new[] { 1 }, selection.Clone().SelectHistory);
        selection.DeselectAll();
        Assert.Equal(0, selection.SelectHistoryCount);
    }

    [Fact]
    public void MergingAQuadsCornersRemovesIt()
    {
        var mesh = Parse(Grid(1));
        var result = MeshOps.Merge(mesh, Select(mesh, MeshElementKind.Vertex, 0, 1, 2, 3), MeshMergeAt.Center);
        Assert.True(result.Changed);
        Assert.Equal(0, result.Mesh!.FaceCount);
        Assert.Single(result.Mesh.Vertices);
        Assert.Equal(new Vector3(0.5f, 0, 0.5f), result.Mesh.Vertices[0]);
    }

    [Fact]
    public void MergingACubesTopMakesAPyramidAndDiagonalsSplitFaces()
    {
        var cube = Parse(Cube);
        var result = Valid(MeshOps.Merge(cube, Select(cube, MeshElementKind.Vertex, 4, 5, 6, 7), MeshMergeAt.Center));
        Assert.Equal(5, result.Mesh!.Vertices.Count);
        Assert.Equal(5, result.Mesh.FaceCount);
        Assert.Equal(new Vector3(0, 1, 0), result.Mesh.Vertices[4]);

        // A quad's diagonal corners merged: it pinches into two triangles... that are degenerate
        // here (2 corners each) and go, its neighbours keep theirs.
        var grid = Parse(Grid(2));
        var diagonal = Valid(MeshOps.Merge(grid, Select(grid, MeshElementKind.Vertex, 0, 4), MeshMergeAt.Center));
        Assert.Equal(3, diagonal.Mesh!.FaceCount);
    }

    [Fact]
    public void MergeKeepsPerCornerTonesOnTheirCorners()
    {
        var mesh = Parse("version 1\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n    v 1.5 0 0\n}\nfaces {\n    f 0 1 2 3 4 gradient=a { tone 0.1 0.2 0.3 0.4 0.5 }\n}\n");
        var result = Valid(MeshOps.Merge(mesh, Select(mesh, MeshElementKind.Vertex, 3, 4), MeshMergeAt.Center));
        var face = result.Mesh!.Faces.Single();
        Assert.Equal(new[] { 0, 1, 2, 3 }, face.Vertices);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f, 0.4f }, face.CornerTones);
        Assert.Equal(new Vector3(1.25f, 0, 0), result.Mesh.Vertices[3]);
    }

    [Fact]
    public void MergeRefusesASingleVertex()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var selection = Select(mesh, MeshElementKind.Vertex, 4);
        var snapshot = selection.Clone();
        Refused(MeshOps.Merge(mesh, selection, MeshMergeAt.Center), mesh, before, selection, snapshot, "two or more");
    }

    // ---- rotate edge ----

    [Fact]
    public void RotateTurnsATrianglePairsDiagonal()
    {
        var mesh = Parse("version 1\nvertices {\n    v 0 0 0\n    v 0 0 1\n    v 1 0 1\n    v 1 0 0\n}\nfaces {\n    f 0 1 2 gradient=a { tone 0.1 0.2 0.3 }\n    f 0 2 3 gradient=b tone=0.9\n}\nedges {\n    sharp 0 2\n}\n");
        var result = Valid(MeshOps.RotateEdges(mesh, SelectEdges(mesh, (0, 2))));
        var m = result.Mesh!;
        // Edge 0-2 becomes 1-3: each face keeps 3 corners and its gradient.
        var t = MeshTopology.Build(m);
        Assert.True(t.FindEdge(1, 3) >= 0);
        Assert.True(t.FindEdge(0, 2) < 0);
        var faces = m.Faces.ToArray();
        Assert.Equal("a", faces[0].Gradient);
        Assert.Equal("b", faces[1].Gradient);
        Assert.Equal(3, faces[0].Vertices.Length);
        Assert.Equal(3, faces[1].Vertices.Length);
        foreach (var face in faces) Assert.True(Normal(m, face).Y > 0.99f);
        // Corners keep their tones: face a has 0.2 at vertex 1; face b takes 3 with 0.9.
        var a = faces[0];
        Assert.Equal(0.2f, a.CornerTone(Array.IndexOf(a.Vertices, 1)));
        // The sharp mark moves with the edge.
        Assert.Equal(new[] { (1, 3) }, m.SharpEdges.Select(e => (e.A, e.B)));
        Assert.Equal(1, result.Selection!.EdgeCount);
    }

    [Fact]
    public void RotateKeepsQuadsQuads()
    {
        var mesh = Parse(Grid(3));
        var result = Valid(MeshOps.RotateEdges(mesh, SelectEdges(mesh, (5, 6))));
        foreach (var face in result.Mesh!.Faces)
        {
            Assert.Equal(4, face.Vertices.Length);
            Assert.True(Normal(result.Mesh, face).Y > 0.99f);
        }
        var t = MeshTopology.Build(result.Mesh);
        Assert.True(t.FindEdge(5, 6) < 0);
        Assert.Equal(MeshTopology.Build(mesh).Edges.Length, t.Edges.Length);
    }

    // A hexagon fan of six triangles round a middle vertex, with a quad on one side.
    private const string Fan = """
        version 1
        vertices {
            v 0 0 0
            v 1 0 0
            v 0.5 0 0.866
            v -0.5 0 0.866
            v -1 0 0
            v -0.5 0 -0.866
            v 0.5 0 -0.866
            v 1.5 0 0.866
            v 2 0 0
        }
        faces {
            f 0 2 1 gradient=a
            f 0 3 2 gradient=a
            f 0 4 3 gradient=a
            f 0 5 4 gradient=a
            f 0 6 5 gradient=a
            f 0 1 6 gradient=a
            f 1 2 7 8 gradient=b
        }

        """;

    [Fact]
    public void NGonsDissolveRotateAndDelete()
    {
        var mesh = Parse(Fan);
        // The middle dissolved: one hexagon beside the quad.
        var hexagon = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Vertex, 0)));
        var faces = hexagon.Mesh!.Faces.ToArray();
        Assert.Equal(2, faces.Length);
        Assert.Equal(6, faces[0].Vertices.Length);
        Assert.True(Normal(hexagon.Mesh, faces[0]).Y > 0.99f);

        // The edge between the hexagon and the quad turns; they stay a hexagon and a quad.
        var selection = new MeshSelection(hexagon.Topology!);
        selection.SetModes(MeshSelectModes.Edge);
        selection.Apply(MeshElementKind.Edge, [hexagon.Topology!.FindEdge(0, 1)], MeshSelectOp.Set);
        var rotated = Valid(MeshOps.RotateEdges(hexagon.Mesh, selection));
        Assert.Equal(new[] { 6, 4 }, rotated.Mesh!.Faces.Select(f => f.Vertices.Length));
        foreach (var face in rotated.Mesh.Faces) Assert.True(Normal(rotated.Mesh, face).Y > 0.99f);
        Assert.Equal(new[] { "a", "b" }, rotated.Mesh.Faces.Select(f => f.Gradient));

        // The hexagon deleted in face mode: the corners only it had go, the quad's stay.
        var delete = Valid(MeshOps.Delete(hexagon.Mesh, Select(hexagon.Mesh, MeshElementKind.Face, 0)));
        Assert.Equal(4, delete.Mesh!.Vertices.Count);
        Assert.Equal(new[] { 0, 1, 2, 3 }, delete.Mesh.Faces.Single().Vertices);
    }

    [Fact]
    public void RotateRefusesABoundaryEdge()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var selection = SelectEdges(mesh, (0, 1));
        var snapshot = selection.Clone();
        Refused(MeshOps.RotateEdges(mesh, selection), mesh, before, selection, snapshot, "boundary");
    }

    // ---- make face ----

    [Fact]
    public void FaceFillsAHoleWoundAsItsNeighbours()
    {
        // The grid without its middle face: a hole bounded by 5 6 10 9.
        var grid = Parse(Grid(3));
        var holed = MeshOps.Delete(grid, Select(grid, MeshElementKind.Face, 4)).Mesh!;
        var selection = Select(holed, MeshElementKind.Vertex, 5, 6, 10, 9);
        var result = Valid(MeshOps.MakeFace(holed, selection));
        Assert.Equal(9, result.Mesh!.FaceCount);
        var face = result.Mesh.Faces.Last();
        Assert.True(Normal(result.Mesh, face).Y > 0.99f);
        Assert.Equal("stone", face.Gradient);
        Assert.Equal(1, result.Selection!.FaceCount);
    }

    [Fact]
    public void FaceOfLooseVerticesSortsThemAroundTheirCentre()
    {
        var mesh = Parse("version 1\nvertices {\n    v 0 0 0\n    v 1 0 1\n    v 1 0 0\n    v 0 0 1\n}\n");
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 0, 1, 2, 3)));
        var face = result.Mesh!.Faces.Single();
        Assert.Equal(4, face.Vertices.Length);
        // Convex (sorted round, not 0 1 2 3, which crosses itself): area 1.
        Assert.Equal(2f, MeshNormals.Newell(result.Mesh.Vertices, face.Vertices).Length(), 3);
    }

    [Fact]
    public void FaceRefusesTwoVerticesAndAnExistingFace()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var two = Select(mesh, MeshElementKind.Vertex, 0, 1);
        var twoSnapshot = two.Clone();
        Refused(MeshOps.MakeFace(mesh, two), mesh, before, two, twoSnapshot, "loose edge");
        var existing = Select(mesh, MeshElementKind.Vertex, 0, 3, 4, 1);
        var existingSnapshot = existing.Clone();
        Refused(MeshOps.MakeFace(mesh, existing), mesh, before, existing, existingSnapshot, "already face");
    }

    [Fact]
    public void FaceTakesTheFirstNeighbourAndRefusesAClosedOutlineWithMore()
    {
        // Two faces either side of a gap, different gradients.
        var mesh = Parse("""
            version 1
            vertices {
                v 0 0 0
                v 0 0 1
                v 1 0 1
                v 1 0 0
                v 2 0 1
                v 2 0 0
                v 3 0 1
                v 3 0 0
            }
            faces {
                f 0 1 2 3 gradient=left
                f 5 4 6 7 gradient=right tone=0.7
            }

            """);
        var gap = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 2, 3, 5, 4)));
        var face = gap.Mesh!.Faces.Last();
        Assert.Equal("left", face.Gradient);    // the first face sharing an edge
        Assert.True(Normal(gap.Mesh, face).Y > 0.99f);

        // Face 1 selected whole (vertex + face modes, active), then 2 and 3 added: its outline
        // closes by itself, so one face over it and 2 3 would lie on it; refused (it used to make
        // a hexagon over face 1).
        var before = mesh.Write();
        var selection = Selection(mesh, MeshSelectModes.Vertex | MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [1], MeshSelectOp.Set, lastActive: true);
        selection.Apply(MeshElementKind.Vertex, [2, 3], MeshSelectOp.Add);
        Assert.Equal(new MeshElement(MeshElementKind.Face, 1), selection.Active);
        var snapshot = selection.Clone();
        Refused(MeshOps.MakeFace(mesh, selection), mesh, before, selection, snapshot, "by themselves");
    }

    // A mesh of these positions and faces (gradient stone).
    private static MeshFile MeshOf(IReadOnlyList<Vector3> positions, params int[][] faces)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        var text = new StringBuilder("version 1\npalette palette\nvertices {\n");
        foreach (var p in positions) text.Append(invariant, $"    v {p.X:0.####} {p.Y:0.####} {p.Z:0.####}\n");
        text.Append("}\nfaces {\n");
        foreach (var f in faces) text.Append("    f ").Append(string.Join(' ', f)).Append(" gradient=stone\n");
        text.Append("}\n");
        return Parse(text.ToString());
    }

    // Two strips of 4 quads on a cylinder (radius 10 cm, 120 degrees round, facing out), rows 0-1
    // and 2-3, with a 5 mm gap between rows 1 and 2: vertex (row, i) is row * 5 + i.
    private static MeshFile CurvedGap()
    {
        var positions = new List<Vector3>();
        float[] heights = [0f, 0.02f, 0.025f, 0.045f];
        foreach (var y in heights)
            for (var i = 0; i <= 4; i++)
            {
                var a = (-60f + 30f * i) * MathF.PI / 180f;
                positions.Add(new Vector3(0.1f * MathF.Sin(a), y, 0.1f * MathF.Cos(a)));
            }
        var faces = new List<int[]>();
        foreach (var row in new[] { 0, 2 })
            for (var i = 0; i < 4; i++) faces.Add([row * 5 + i, row * 5 + i + 1, (row + 1) * 5 + i + 1, (row + 1) * 5 + i]);
        return MeshOf(positions, [.. faces]);
    }

    // The new (last) face: no two of its sides cross, seen along its normal, and every side it
    // shares with another face runs the other way along it.
    private static int[] SoundFace(MeshFile mesh)
    {
        var face = mesh.Faces.Last().Vertices;
        var n = face.Length;
        var normal = Vector3.Normalize(MeshNormals.Newell(mesh.Vertices, face));
        var u = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, normal));
        var w = Vector3.Cross(normal, u);
        var flat = face.Select(v => new Vector2(Vector3.Dot(mesh.Vertices[v], u), Vector3.Dot(mesh.Vertices[v], w))).ToArray();
        static float Orient(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        for (var i = 0; i < n; i++)
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                Vector2 a = flat[i], b = flat[(i + 1) % n], c = flat[j], d = flat[(j + 1) % n];
                var crosses = Orient(c, d, a) * Orient(c, d, b) < 0 && Orient(a, b, c) * Orient(a, b, d) < 0;
                Assert.False(crosses, $"face [{string.Join(' ', face)}] crosses itself: {face[i]}-{face[(i + 1) % n]} and {face[j]}-{face[(j + 1) % n]}");
            }
        foreach (var other in mesh.Faces.SkipLast(1))
        {
            var o = other.Vertices;
            for (var k = 0; k < o.Length; k++)
                for (var i = 0; i < n; i++)
                    Assert.False(o[k] == face[i] && o[(k + 1) % o.Length] == face[(i + 1) % n],
                        $"face [{string.Join(' ', face)}] runs {face[i]}-{face[(i + 1) % n]} the way its neighbour [{string.Join(' ', o)}] does");
        }
        return face;
    }

    [Fact]
    public void FaceBridgesTwoChainsAcrossACurvedGap()
    {
        // The gap's whole row: the two strips' facing edges are two chains of 5. Sorted round
        // their centre in a fitted plane they zigzagged (5 10 6 11 7 12 ...).
        var mesh = CurvedGap();
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14)));
        SoundFace(result.Mesh!);
        Assert.True(HasFace(result.Mesh!, 5, 6, 7, 8, 9, 14, 13, 12, 11, 10));
        // One quad of it.
        var quad = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 6, 7, 12, 11)));
        SoundFace(quad.Mesh!);
        Assert.True(HasFace(quad.Mesh!, 6, 7, 12, 11));
    }

    [Fact]
    public void FaceClosesAChainAndALooseVertexOnACurvedShell()
    {
        // Two sides there (5-6-7 along the lower strip) and 11 across the gap: 5 6 7 11, not the
        // crossed 5 6 11 7.
        var mesh = CurvedGap();
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 5, 6, 7, 11)));
        SoundFace(result.Mesh!);
        Assert.True(HasFace(result.Mesh!, 5, 6, 7, 11));
    }

    [Fact]
    public void FaceOfALooseConcaveRingFollowsItsOutline()
    {
        // An L of loose vertices: its centre is its inner corner, so sorting round it crossed.
        var mesh = MeshOf([new(0, 0, 0), new(2, 0, 0), new(2, 0, 1), new(1, 0, 1), new(1, 0, 2), new(0, 0, 2)]);
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 0, 1, 2, 3, 4, 5)));
        SoundFace(result.Mesh!);
        Assert.True(HasFace(result.Mesh!, 0, 1, 2, 3, 4, 5) || HasFace(result.Mesh!, 5, 4, 3, 2, 1, 0));
        Assert.Equal(6f, MeshNormals.Newell(result.Mesh!.Vertices, result.Mesh.Faces.Single().Vertices).Length(), 3);
    }

    [Fact]
    public void FaceOfManyLooseVerticesGoesRoundThem()
    {
        // 16 loose vertices round a circle, numbered out of order: past 12 pieces the tour is
        // built and improved rather than exact.
        int[] at = [3, 11, 0, 7, 14, 5, 9, 1, 12, 15, 2, 8, 6, 13, 4, 10];
        var positions = new Vector3[16];
        for (var i = 0; i < 16; i++)
        {
            var a = at[i] * MathF.Tau / 16f;
            positions[i] = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
        }
        var mesh = MeshOf(positions);
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, [.. Enumerable.Range(0, 16)])));
        var face = SoundFace(result.Mesh!);
        for (var i = 0; i < 16; i++)
        {
            var step = (at[face[(i + 1) % 16]] - at[face[i]] + 16) % 16;
            Assert.True(step is 1 or 15, $"face [{string.Join(' ', face)}]");
        }
    }

    [Fact]
    public void FaceOfALooseStripRoundACylinder()
    {
        // Six loose vertices, a strip 1 cm high and 100 degrees round a 10 cm cylinder: its
        // fitted plane was the cylinder's cross-section, where each top corner falls on the one
        // under it, and the order zigzagged between them.
        var positions = new List<Vector3>();
        foreach (var d in new[] { -50f, 0f, 50f })
            foreach (var y in new[] { 0f, 0.01f })
            {
                var a = d * MathF.PI / 180f;
                positions.Add(new Vector3(0.1f * MathF.Sin(a), y, 0.1f * MathF.Cos(a)));
            }
        var mesh = MeshOf(positions);
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 0, 1, 2, 3, 4, 5)));
        SoundFace(result.Mesh!);
        Assert.True(HasFace(result.Mesh!, 0, 2, 4, 5, 3, 1) || HasFace(result.Mesh!, 1, 3, 5, 4, 2, 0));
    }

    [Fact]
    public void FaceRefillsARowCutFromTheFigureMask()
    {
        // Three quads of a row of the figure mask by its left eye (as it was being edited by hand,
        // the faces about the 8 corners), deleted with the quads at either end (a hole of five),
        // its 8 corners selected: two chains of sides, 4 and 4. Sorted round their centre the
        // corners came out crossed; now they are the three quads' outline.
        var mesh = MeshOf(
            [
                new(-0.0637f, 1.0796f, 0.1097f), new(-0.0537f, 1.079f, 0.1132f), new(-0.051f, 1.0705f, 0.1141f), new(-0.0501f, 1.0677f, 0.1133f),
                new(-0.0426f, 1.0816f, 0.1173f), new(-0.0283f, 1.0824f, 0.123f), new(-0.0386f, 1.0759f, 0.1201f), new(-0.0366f, 1.0734f, 0.1189f),
                new(-0.0345f, 1.0872f, 0.1206f), new(-0.0316f, 1.084f, 0.1231f), new(-0.0302f, 1.0928f, 0.1243f), new(-0.0318f, 1.0935f, 0.1225f),
                new(-0.0267f, 1.0922f, 0.1252f), new(-0.0337f, 1.1017f, 0.1241f), new(-0.032f, 1.1026f, 0.1265f), new(-0.0314f, 1.0875f, 0.1151f),
                new(-0.0303f, 1.1025f, 0.1178f), new(-0.0293f, 1.0942f, 0.1173f), new(-0.0233f, 1.0915f, 0.1256f), new(-0.0259f, 1.1053f, 0.1259f),
                new(-0.0652f, 1.0641f, 0.1076f), new(-0.0658f, 1.0672f, 0.1085f), new(-0.062f, 1.0785f, 0.1049f), new(-0.0511f, 1.0795f, 0.1088f),
                new(-0.0413f, 1.0834f, 0.1119f),
            ],
            [24, 23, 1, 4], [4, 8, 15, 24], [12, 10, 9], [0, 1, 23, 22], [2, 3, 7, 6], [2, 21, 20, 3], [6, 7, 5, 9],
            [12, 9, 5, 18], [8, 11, 17, 15], [10, 12, 19, 14], [11, 13, 16, 17]);
        var result = Valid(MeshOps.MakeFace(mesh, Select(mesh, MeshElementKind.Vertex, 8, 9, 10, 11, 4, 6, 1, 2)));
        SoundFace(result.Mesh!);
        Assert.True(HasFace(result.Mesh!, 1, 2, 6, 9, 10, 11, 8, 4));
    }

    [Fact]
    public void FaceRefusesWhatCantBeOneFace()
    {
        var grid = Parse(Grid(2));
        var before = grid.Write();
        // 1-4 is between faces 0 and 1 already: a triangle on it would be its third face.
        var third = Select(grid, MeshElementKind.Vertex, 0, 1, 4);
        var thirdSnapshot = third.Clone();
        Refused(MeshOps.MakeFace(grid, third), grid, before, third, thirdSnapshot, "non-manifold");

        // A hole's ring and one more vertex.
        var big = Parse(Grid(3));
        var holed = MeshOps.Delete(big, Select(big, MeshElementKind.Face, 4)).Mesh!;
        var holedBefore = holed.Write();
        var ringAndOne = Select(holed, MeshElementKind.Vertex, 5, 6, 10, 9, 0);
        var ringAndOneSnapshot = ringAndOne.Clone();
        Refused(MeshOps.MakeFace(holed, ringAndOne), holed, holedBefore, ringAndOne, ringAndOneSnapshot, "by themselves");

        // A boundary edge 0-1 and two loose vertices either side of its line: every loop has the
        // side 0-1 and the side between the loose two, which crosses it.
        var crossed = MeshOf(
            [new(-1, 0, 0), new(1, 0, 0), new(3, 0, -3), new(0, 0, 1), new(0, 0, -1)],
            [0, 1, 2]);
        var crossedBefore = crossed.Write();
        var ends = Select(crossed, MeshElementKind.Vertex, 0, 1, 3, 4);
        var endsSnapshot = ends.Clone();
        Refused(MeshOps.MakeFace(crossed, ends), crossed, crossedBefore, ends, endsSnapshot, "cross itself");
    }

    // ---- mark sharp ----

    private static (int, int)[] Sharp(MeshFile mesh) =>
        [.. mesh.SharpEdges.Select(e => MeshTopology.Key(e.A, e.B)).Order()];

    [Fact]
    public void SharpMarksTheSelectedEdgesAndKeepsTheSelection()
    {
        var mesh = Parse(Grid(3));
        var selection = SelectEdges(mesh, (5, 6), (6, 7));
        var result = Valid(MeshOps.ToggleSharp(mesh, selection));
        Assert.Equal("marked 2 sharp", result.Message);
        Assert.Equal(new[] { (5, 6), (6, 7) }, Sharp(result.Mesh!));
        Assert.Contains("sharp 5 6", result.Mesh!.Write());
        // Nothing else changed: the same vertices and faces, the same selection and active edge.
        Assert.Equal(mesh.Write(), result.Mesh.Write().Replace("edges {\n    sharp 5 6\n    sharp 6 7\n}\n", ""));
        var after = result.Selection!;
        Assert.Equal(selection.SelectedEdges().Select(e => selection.Topology.Edges[e]), after.SelectedEdges().Select(e => after.Topology.Edges[e]));
        Assert.Equal(new MeshElement(MeshElementKind.Edge, after.Topology.FindEdge(6, 7)), after.Active);
        Assert.True(after.Topology.EdgeSharp[after.Topology.FindEdge(5, 6)]);
    }

    [Fact]
    public void SharpClearsWhenEveryEdgeIsSharpAndMarksAMixedSelection()
    {
        var mesh = Parse(Grid(3, extra: "edges {\n    sharp 5 6\n    sharp 6 7\n    sharp 1 2\n}\n"));
        var cleared = Valid(MeshOps.ToggleSharp(mesh, SelectEdges(mesh, (5, 6), (6, 7))));
        Assert.Equal("cleared 2 sharp", cleared.Message);
        Assert.Equal(new[] { (1, 2) }, Sharp(cleared.Mesh!));

        // One of the two is sharp: both become sharp.
        var mixed = Parse(Grid(3, extra: "edges {\n    sharp 5 6\n}\n"));
        var marked = Valid(MeshOps.ToggleSharp(mixed, SelectEdges(mixed, (5, 6), (6, 7))));
        Assert.Equal("marked 2 sharp", marked.Message);
        Assert.Equal(new[] { (5, 6), (6, 7) }, Sharp(marked.Mesh!));

        // Again: all sharp now, so cleared; the file has no edges block left.
        var again = Valid(MeshOps.ToggleSharp(marked.Mesh!, marked.Selection!));
        Assert.Equal("cleared 2 sharp", again.Message);
        Assert.Empty(again.Mesh!.SharpEdges);
        Assert.DoesNotContain("edges", again.Mesh.Write());
    }

    [Fact]
    public void SharpTakesTheEdgesTheSelectionFlushesToInVertexAndFaceMode()
    {
        // Vertex mode: the edges with both ends selected (5-6 and 6-10; 5-10 is no edge).
        var mesh = Parse(Grid(3));
        var vertices = Select(mesh, MeshElementKind.Vertex, 5, 6, 10);
        var byVertices = Valid(MeshOps.ToggleSharp(mesh, vertices));
        Assert.Equal(new[] { (5, 6), (6, 10) }, Sharp(byVertices.Mesh!));
        Assert.Equal(new[] { 5, 6, 10 }, byVertices.Selection!.SelectedVertices());
        Assert.Equal(new MeshElement(MeshElementKind.Vertex, 10), byVertices.Selection.Active);
        Assert.Equal(vertices.SelectHistory, byVertices.Selection.SelectHistory);

        // Face mode: the selected faces' edges (face 4's loop 5 9 10 6).
        var faces = Select(mesh, MeshElementKind.Face, 4);
        var byFaces = Valid(MeshOps.ToggleSharp(mesh, faces));
        Assert.Equal("marked 4 sharp", byFaces.Message);
        Assert.Equal(new[] { (5, 6), (5, 9), (6, 10), (9, 10) }, Sharp(byFaces.Mesh!));
        Assert.Equal(new[] { 4 }, byFaces.Selection!.SelectedFaces());
        Assert.Equal(new MeshElement(MeshElementKind.Face, 4), byFaces.Selection.Active);
    }

    [Fact]
    public void SharpWithNoEdgesSelectedIsRefused()
    {
        var mesh = Parse(Grid(2));
        var before = mesh.Write();
        var none = Selection(mesh, MeshSelectModes.Edge);
        Refused(MeshOps.ToggleSharp(mesh, none), mesh, before, none, none.Clone(), "sharp: no edges selected");
        // A lone vertex has no edge with both ends selected.
        var one = Select(mesh, MeshElementKind.Vertex, 4);
        Refused(MeshOps.ToggleSharp(mesh, one), mesh, before, one, one.Clone(), "no edges selected");
    }

    [Fact]
    public void SharpUndoesThroughTheDocument()
    {
        var mesh = Parse(Grid(3, extra: "edges {\n    sharp 1 2\n}\n"));
        var document = new MeshDocument();
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        selection.SetModes(MeshSelectModes.Edge);
        selection.Apply(MeshElementKind.Edge, [topology.FindEdge(5, 6), topology.FindEdge(1, 2)], MeshSelectOp.Set, lastActive: true);
        document.SetTopology(mesh, topology, selection);
        var text = document.Source.Write();

        var snapshot = new MeshDocument();
        snapshot.Clone(document);
        var result = Valid(MeshOps.ToggleSharp(document.Source, document.BoundSelection()));
        document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
        Assert.Equal(new[] { (1, 2), (5, 6) }, Sharp(document.Source));
        document.Clone(snapshot);
        Assert.Equal(text, document.Source.Write());
        Assert.Equal(new[] { (1, 2) }, Sharp(document.Source));
        var restored = document.BoundSelection();
        Assert.Equal(2, restored.EdgeCount);
        Assert.Equal(new MeshElement(MeshElementKind.Edge, restored.Topology.FindEdge(1, 2)), restored.Active);
    }

    [Fact]
    public void SharpSplitsSmoothNormalsAtTheMarkedEdges()
    {
        // A smooth grid folded along the row z = 1 (vertices 4 5 6 7 raised): smooth, each of
        // those vertices has one normal; marked sharp along the fold, two (one each side).
        // (The fold is 53 degrees: the smooth angle off, so only the marks split it.)
        var mesh = Parse(Grid(3, (_, _) => "gradient=a"));
        mesh.SmoothAngle = 180;
        mesh = mesh.WithVertices([.. mesh.Vertices.Select((p, i) => i is >= 4 and <= 7 ? p + new Vector3(0, 0.5f, 0) : p)]);
        int NormalsAt(MeshFile m, int vertex)
        {
            var imported = MeshImporter.Import(m, null, "grid", []);
            return imported.Vertices.Where(v => Vector3.Distance(v.Position, m.Vertices[vertex]) < 1e-5f)
                .Select(v => (MathF.Round(v.Normal.X, 4), MathF.Round(v.Normal.Y, 4), MathF.Round(v.Normal.Z, 4))).Distinct().Count();
        }
        Assert.Equal(1, NormalsAt(mesh, 5));
        Assert.Equal(1, NormalsAt(mesh, 6));

        var marked = Valid(MeshOps.ToggleSharp(mesh, SelectEdges(mesh, (4, 5), (5, 6), (6, 7)))).Mesh!;
        Assert.Equal(2, NormalsAt(marked, 5));
        Assert.Equal(2, NormalsAt(marked, 6));
        // Read back from its text, the same.
        var reread = Parse(marked.Write());
        Assert.Equal(2, NormalsAt(reread, 5));
        // Off the fold nothing changed.
        Assert.Equal(1, NormalsAt(marked, 9));
    }

    // ---- undo through the document ----

    [Fact]
    public void UndoRestoresTopologyAttributesAndSelectionExactly()
    {
        var mesh = Parse(Grid(3, (x, z) => $"gradient=g{x} {(z == 1 ? "{ tone 0.1 0.2 0.3 0.4 }" : "tone=0.3")}", "edges {\n    sharp 5 6\n}\n"));
        var document = new MeshDocument();
        var topology = MeshTopology.Build(mesh);
        var selection = new MeshSelection(topology);
        selection.Apply(MeshElementKind.Vertex, [5, 6], MeshSelectOp.Set, lastActive: true);
        selection.SetModes(MeshSelectModes.Vertex);
        document.SetTopology(mesh, topology, selection);
        var text = document.Source.Write();
        var selectionText = string.Join(',', document.BoundSelection().SelectedVertices()) + "|" + string.Join(',', document.Selection.SelectHistory);

        foreach (var op in new Func<MeshFile, MeshSelection, MeshOpResult>[]
        {
            MeshOps.Delete, MeshOps.Dissolve, (m, s) => MeshOps.Merge(m, s, MeshMergeAt.Center), (m, s) => MeshOps.Merge(m, s, MeshMergeAt.First),
        })
        {
            // Undo.Record's snapshot, the operator, then Undo's restore.
            var snapshot = new MeshDocument();
            snapshot.Clone(document);
            var result = Valid(op(document.Source, document.BoundSelection()));
            document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
            Assert.NotEqual(text, document.Source.Write());
            document.Clone(snapshot);
            Assert.Equal(text, document.Source.Write());
            var restored = document.BoundSelection();
            Assert.Same(snapshot.Topology, restored.Topology);
            Assert.Equal(selectionText, string.Join(',', restored.SelectedVertices()) + "|" + string.Join(',', restored.SelectHistory));
            Assert.Equal(new MeshElement(MeshElementKind.Vertex, 6), restored.Active);
        }
    }

    [Fact]
    public void HiddenElementsStayHiddenThroughAnOperator()
    {
        var mesh = Parse(Grid(3));
        var selection = Select(mesh, MeshElementKind.Face, 8);
        selection.SetModes(MeshSelectModes.Face);
        Assert.True(selection.Hide(unselected: false));
        selection.Apply(MeshElementKind.Face, [0], MeshSelectOp.Set);
        var result = Valid(MeshOps.Delete(mesh, selection));
        // Face 8 is face 7 now, still hidden; vertex 15 (only face 8's) still hidden as 14.
        Assert.True(result.Selection!.IsFaceHidden(7));
        Assert.True(result.Selection.IsVertexHidden(14));
        Assert.Equal(1, result.Selection.HiddenFaceCount);
    }

    // ---- shared normals ----

    [Fact]
    public void ImporterAndEditorSurfaceShadeAlike()
    {
        // Smooth faces with a sharp edge: the importer's welded vertices hold the surface's
        // corner normals exactly.
        var mesh = Parse(Grid(3, (x, z) => x == 1 ? "gradient=a" : "gradient=a smooth=#false", "edges {\n    sharp 5 9\n}\n"));
        // Bend the middle up so normals differ.
        mesh = mesh.WithVertices([.. mesh.Vertices.Select((p, i) => i is 5 or 6 or 9 or 10 ? p + new Vector3(0, 0.5f, 0) : p)]);
        var imported = MeshImporter.Import(mesh, null, "grid", []);
        var normals = new HashSet<Vector3>(imported.Vertices.Select(v => v.Normal));
        var faceVertices = mesh.Faces.Select(f => f.Vertices).ToArray();
        var usable = faceVertices.Select(_ => true).ToArray();
        var smooth = mesh.Faces.Select(f => MeshFile.FaceSmooth(mesh.Groups[0], f)).ToArray();
        var faceNormals = faceVertices.Select(v => Vector3.Normalize(MeshNormals.Newell(mesh.Vertices, v))).ToArray();
        // The default smooth angle too (the bend is 45 degrees: sharp by angle along it).
        var minDot = faceVertices.Select(_ => MeshNormals.MinDot(MeshFile.DefaultSmoothAngle)).ToArray();
        var edgeFaces = MeshNormals.EdgeFaces(faceVertices, usable);
        var sharp = MeshNormals.SharpSet(mesh.SharpEdges);
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices);
        for (var f = 0; f < faceVertices.Length; f++)
            for (var k = 0; k < faceVertices[f].Length; k++)
            {
                var fanFaces = new List<int>();
                var fanCorners = new List<int>();
                MeshNormals.CollectFan(f, k, faceVertices, smooth, edgeFaces, sharp, fanFaces, fanCorners, faceNormals, minDot);
                var normal = smooth[f] ? MeshNormals.FanNormal(span, faceVertices, faceNormals, fanFaces.ToArray(), fanCorners.ToArray(), faceNormals[f]) : faceNormals[f];
                Assert.Contains(normal, normals);
            }
    }

    // ---- performance ----

    // A 150 x 150 grid (22,500 quads, Tripo-dense): each operator on a small selection,
    // including the commit (renumbering, the new topology and selection), stays interactive. A busy PC
    // holds single runs up, not every one: the fastest counts, and only a slow operator misses the limit each time.
    [Fact]
    public void OperatorsOnADenseMeshAreInteractive()
    {
        const int N = 150;
        var mesh = Parse(Grid(N));
        Assert.Equal(N * N, mesh.FaceCount);
        int V(int x, int z) => z * (N + 1) + x;
        int F(int x, int z) => z * N + x;
        var holed = MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Face, F(40, 40))).Mesh!;
        // The selection is made first (a click's work, not the operator's), then timed.
        var cases = new (string Name, MeshFile Mesh, Func<MeshSelection> Select, Func<MeshFile, MeshSelection, MeshOpResult> Op)[]
        {
            ("delete vertex", mesh, () => Select(mesh, MeshElementKind.Vertex, V(75, 75)), MeshOps.Delete),
            ("delete faces", mesh, () => Select(mesh, MeshElementKind.Face, F(10, 10), F(11, 10), F(12, 10)), MeshOps.Delete),
            ("dissolve vertex", mesh, () => Select(mesh, MeshElementKind.Vertex, V(75, 75)), MeshOps.Dissolve),
            ("dissolve edges", mesh, () => SelectEdges(mesh, (V(75, 75), V(76, 75)), (V(75, 76), V(76, 76))), MeshOps.Dissolve),
            ("dissolve faces", mesh, () => Select(mesh, MeshElementKind.Face, F(20, 20), F(21, 20), F(20, 21), F(21, 21)), MeshOps.Dissolve),
            ("merge", mesh, () => Select(mesh, MeshElementKind.Vertex, V(75, 75), V(76, 75)), (m, s) => MeshOps.Merge(m, s, MeshMergeAt.Center)),
            ("rotate", mesh, () => SelectEdges(mesh, (V(75, 75), V(76, 75))), MeshOps.RotateEdges),
            ("face", holed, () => Select(holed, MeshElementKind.Vertex, V(40, 40), V(40, 41), V(41, 41), V(41, 40)), MeshOps.MakeFace),
        };
        var report = new StringBuilder();
        foreach (var (name, source, select, op) in cases)
        {
            var selection = select();
            Assert.True(op(source, selection).Changed, name);   // warm up
            var best = double.MaxValue;
            for (var i = 0; i < 3 || (best >= 50 && i < 60); i++)
            {
                var clock = Stopwatch.StartNew();
                var result = op(source, selection);
                best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
                Assert.True(result.Changed, name);
            }
            report.Append(System.FormattableString.Invariant($"{name} {best:0.0} ms; "));
            Assert.True(best < 50, $"{name}: {best:0.0} ms");
        }
        output.WriteLine(report.ToString());
    }
}
