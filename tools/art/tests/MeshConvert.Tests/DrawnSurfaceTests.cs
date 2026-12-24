using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

// `measure overlaps` and `contacts` look at the triangles the importer makes of the parts it draws.
public class DrawnSurfaceTests(TunicFixture tunic) : IClassFixture<TunicFixture>
{
    // A runner of cloth on a floor: six corners in one plane, and its fan from the first folds back on itself.
    private const string Runner = """
        version 1
        vertices {
            v 0.16056 0.015 9.64
            v -0.47158 0.015 10.15
            v -0.00468 0.015 10.58
            v -0.06808 0.015 10.37
            v -0.28158 0.015 10.15
            v 0.1636 0.015 9.84
        }

        """;
    private const string Whole = "faces part=gold noshot=#true {\n    f 0 1 2 3 4 5\n}\n";
    private const string Split = "faces part=gold noshot=#true {\n    f 0 1 4 5\n    f 1 2 3 4\n}\n";

    private static MeasureMesh Load(string text)
    {
        var path = TestPaths.Scratch("surface.mesh");
        File.WriteAllText(path, text);
        return MeasureMesh.Load(path, drawnOnly: true);
    }

    private static JsonObject Overlaps(MeasureMesh m, bool opposing = false) => MeasureOverlaps.Find(m, m.Select(null), .0001f, 50, opposing);
    private static int Count(MeasureMesh m, bool opposing = false) => Overlaps(m, opposing)["count"]!.GetValue<int>();

    [Fact]
    public void AConcaveFaceDoesNotOverlapItself()
    {
        Assert.Equal(0, Count(Load(Runner + Whole)));
        Assert.Equal(0, Count(Load(Runner + Whole), opposing: true));
        Assert.Equal(0, Count(Load(Runner + Split)));
    }

    [Theory]
    [InlineData("role=shot", 0)]
    [InlineData("role=\"shot\"", 0)]
    [InlineData("role=collision kind=clip", 0)]
    [InlineData("kind=clip role=\"collision\"", 0)]
    [InlineData("role=both", 2)]
    [InlineData("role=\"render\" noshot=#true", 2)]
    [InlineData("", 2)]
    public void OnlyWhatIsDrawnCanFight(string role, int pairs)
    {
        var copy = $"faces part=scar {role} {{\n    f 0 1 4 5\n}}\n";
        Assert.Equal(pairs, Count(Load(Runner + Split + copy)));
        Assert.Equal(pairs, Count(Load(Runner + copy + Split)));
    }

    [Fact]
    public void APairNamesItsFaces()
    {
        // The hidden part's face is counted: the number is the face's in the file.
        var m = Load(Runner + "faces part=proxy role=shot {\n    f 0 1 2\n}\n" + Split + "faces part=scar {\n    f 0 1 4 5\n}\n");
        var faces = Overlaps(m)["pairs"]![0]!["faces"]!.AsArray();
        Assert.Equal("""[{"part":"gold","face":1,"line":14},{"part":"scar","face":3,"line":18}]""", faces.ToJsonString());
        Assert.Equal("scar face 3 (line 18)", DrawnFace.Text(faces[1]!));
    }

    [Fact]
    public void ARealCopyOfAConcaveFaceIsFound()
    {
        var copy = Count(Load(Runner + Whole + "faces part=scar {\n    f 2 3 4 5 0 1\n}\n"));
        Assert.True(copy >= 4, $"{copy} pairs");
        Assert.True(Count(Load(Runner + Whole + "faces part=scar {\n    f 5 4 3 2 1 0\n}\n"), opposing: true) >= 4);
    }

    // A beam's bevel, 20 m by 18 mm: its two triangles share a diagonal so long that rounding gave it 13 mm².
    [Fact]
    public void RoundingAlongALongSharedEdgeIsNotAnOverlap()
    {
        const string beam = "version 1\nvertices {\n    v -17 9.072 16.006\n    v 3 9.072 16.006\n    v 3 9.059 15.993\n    v -17 9.059 15.993\n}\n";
        Assert.Equal(0, Count(Load(beam + "faces part=roof {\n    f 0 1 2 3\n}\n")));
        Assert.Equal(2, Count(Load(beam + "faces part=roof {\n    f 0 1 2 3\n}\nfaces part=copy {\n    f 0 1 2 3\n}\n")));
    }

    [Fact]
    public void ContactsAreBetweenDrawnSurfacesToo()
    {
        // A small plate in the runner's notch, where the old fan had a triangle and no surface is.
        const string notch = """
            version 1
            vertices {
                v 0.16056 0.015 9.64
                v -0.47158 0.015 10.15
                v -0.00468 0.015 10.58
                v -0.06808 0.015 10.37
                v -0.28158 0.015 10.15
                v 0.1636 0.015 9.84
                v -0.06 0.015 10.14
                v -0.05 0.015 10.14
                v -0.06 0.015 10.15
            }

            """;
        const string plate = "faces part=plate {\n    f 6 7 8\n}\n";
        static JsonArray Groups(MeasureMesh m) => MeasureContacts.Find(m, m.Select(null), .002f)["groups"]!.AsArray();
        var apart = Groups(Load(notch + Whole + plate));
        Assert.Equal(2, apart.Count);
        Assert.Equal("[\"plate\"]", apart[1]!["names"]!.ToJsonString());
        // A shot surface under both joins nothing, one that is drawn does.
        Assert.Equal(2, Groups(Load(notch + Whole + plate + "faces part=trace role=\"shot\" {\n    f 0 1 2\n}\n")).Count);
        Assert.Single(Groups(Load(notch + Whole + plate + "faces part=trace role=both {\n    f 0 1 2\n}\n")));
    }

    // The importer's own output, triangle by triangle: the parts it draws, the faces it skips, the way
    // it cuts them. Pieces with an L cut otherwise than as a fan, a proxy, sockets, a scar on a wall.
    [Theory]
    [InlineData("plain", "")]
    [InlineData("shot", "role=shot")]
    [InlineData("clip", "role=collision kind=clip")]
    [InlineData("both", "role=both")]
    public void TheTrianglesAreTheImportersOwn(string name, string role)
    {
        // Two posts of 8 corners each, then the floor's.
        var posts = TestProject.BoxText("stone_grey", null, (new(-1, 0, -0.2f), new(1, 2, 0.2f)), (new(1.2f, 0, -0.2f), new(1.4f, 2, 0.2f)));
        var text = "version 1\npalette palette\n" + posts.Replace("}\nfaces", "    v 0 0 1\n    v 2 0 1\n    v 2 0 1.5\n    v 0.5 0 1.5\n    v 0.5 0 3\n    v 0 0 3\n    v 0.5 0.00001 3\n}\nfaces") +
            "faces part=floor {\n    f 21 20 19 18 17 16\n    f 20 22 21\n}\n" +
            $"faces part=proxy {role} {{\n    f 0 2 3 1\n    f 8 10 11 9\n}}\n";
        var path = TestPaths.Scratch(name + ".mesh");
        File.WriteAllText(path, text);
        var native = MeshFile.Load(path);
        var asset = MeshImporter.Import(native, null, "piece", []);
        var theirs = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        for (var i = 0; i < asset.Indices.Length - 3 * native.Sockets.Count; i += 3)
            theirs.Add((asset.Vertices[asset.Indices[i]].Position, asset.Vertices[asset.Indices[i + 1]].Position, asset.Vertices[asset.Indices[i + 2]].Position));
        var m = MeasureMesh.Load(path, drawnOnly: true);
        // Corners closer than the weld are one corner here: such a triangle has no area to compare.
        bool Same(Vector3 a, Vector3 b) => m.Mesh.Weld[native.Vertices.IndexOf(a)] == m.Mesh.Weld[native.Vertices.IndexOf(b)];
        theirs.RemoveAll(t => (t.A - t.B).Length() < 1e-4f && Same(t.A, t.B) || (t.B - t.C).Length() < 1e-4f && Same(t.B, t.C) || (t.C - t.A).Length() < 1e-4f && Same(t.C, t.A));
        Assert.True(theirs.Count == m.Tris.Length, $"{theirs.Count} imported triangles, {m.Tris.Length} measured");
        Assert.Equal(role is "" or "role=both" ? 33 : 29, theirs.Count);
        for (var t = 0; t < theirs.Count; t++)
        {
            var (a, b, c) = m.Tris[t];
            var off = Math.Max((m.P[a] - theirs[t].A).Length(), Math.Max((m.P[b] - theirs[t].B).Length(), (m.P[c] - theirs[t].C).Length()));
            Assert.True(off < 5e-5f, $"triangle {t} of {m.Source(t)}");
        }
        Assert.False(m.Tris.Order().SequenceEqual(m.Mesh.Tris.Order()), "the L is cut as a fan");
    }

    [Fact]
    public void ARiggedBodyAndAKitAreReadTheSameWay()
    {
        var text = File.ReadAllText(tunic.Body);
        var path = TestPaths.Scratch("body.mesh");
        var copy = string.Join('\n', RigFile.Parse(text, path).Faces.Take(40).Select(f => "    f " + string.Join(' ', f)));
        var own = Count(MeasureMesh.Load(tunic.Body, drawnOnly: true));
        File.WriteAllText(path, text + $"\nfaces part=copy role=shot {{\n{copy}\n}}\n");
        var body = MeasureMesh.Load(path, drawnOnly: true);
        Assert.Equal(own, Count(body));
        Assert.Equal(body.P.Length, body.Rig!.W.Length);
        Assert.Equal(MeasureMesh.Load(path).File.Faces.Count - 40, body.File.Faces.Count);
        File.WriteAllText(path, text + $"\nfaces part=copy {{\n{copy}\n}}\n");
        Assert.True(Count(MeasureMesh.Load(path, drawnOnly: true)) >= own + 40);

        Assert.Equal(0, Program.Main(["garment", "kit", tunic.Kit, tunic.Body, tunic.Item]));
        var kit = MeasureMesh.Load(tunic.Kit, drawnOnly: true);
        Assert.Equal(MeasureMesh.Load(tunic.Kit).File.Faces, kit.File.Faces);
        Assert.Equal(Path.GetFileName(tunic.Body), kit.Source(0).File);
        Assert.Equal(Path.GetFileName(tunic.Item), kit.Source(kit.Tris.Length - 1).File);
    }
}
