//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `island_normals` (docs/MeshFormat.md "Island normals"): with it every corner of an island, faces joined
//  through edges that aren't sharp, has the island's one normal, in the import and in the editor's surface alike;
//  and every mesh of the game around that has it: one tone a face, and every line between two tones a mark the editor draws.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshIslandNormalsTests
{
    // Three panels of a smooth strip that turns 40 degrees at each fold; the first fold marked by {0}, all on one part.
    private static string Strip(string marks = "", string setting = "island_normals 1\n") => $$"""
        version 1
        palette palette
        smooth_angle 180
        {{setting}}vertices {
            v 0 0 0
            v 1 0 0
            v 1.766 0.643 0
            v 1.94 1.628 0
            v 0 0 -2
            v 1 0 -2
            v 1.766 0.643 -2
            v 1.94 1.628 -2
        }
        faces smooth=#true {
            f 0 1 5 4 gradient=wood_brown
            f 1 2 6 5 gradient=wood_brown
            f 2 3 7 6 gradient=wood_brown
        }
        edges {
        {{marks}}}
        """.Replace("\r\n", "\n");

    private static (int, int, int) Bits(Vector3 v) =>
        (BitConverter.SingleToInt32Bits(v.X), BitConverter.SingleToInt32Bits(v.Y), BitConverter.SingleToInt32Bits(v.Z));

    // The game's meshes lit wholly by islands, resolved, each with its name.
    private static IEnumerable<(string Name, MeshFile Mesh)> OfTheGame()
    {
        foreach (var path in Directory.EnumerateFiles(Path.Combine(EngineFolder.Game!, "assets"), "*.mesh", SearchOption.AllDirectories).Order())
        {
            if (!File.ReadLines(path).Any(l => l.StartsWith("island_normals 1", StringComparison.Ordinal))) continue;
            var mesh = MeshFile.LoadResolved(path);
            if (mesh.IslandNormals == 1f) yield return (Path.GetFileName(path), mesh);
        }
    }

    [Fact]
    public void AnIslandsCornersShareTheAverageOfItsFaces()
    {
        var normals = MeshImporter.ExportCornerNormals(MeshFile.Parse(Strip(), "strip.mesh"));
        Assert.Equal(12, normals.Length);
        Assert.Single(normals.Select(Bits).Distinct());
        // Three equal panels at 0, 40 and 80 degrees: the middle one's way.
        Assert.True(Vector3.Distance(normals[0], new Vector3(-MathF.Sin(40 * MathF.PI / 180), MathF.Cos(40 * MathF.PI / 180), 0)) < 2e-3f, normals[0].ToString());
    }

    [Fact]
    public void ASharpEdgePartsIt()
    {
        var normals = MeshImporter.ExportCornerNormals(MeshFile.Parse(Strip("    sharp 1 5\n"), "strip.mesh"));
        Assert.Equal([1, 1], new[] { normals[..4], normals[4..] }.Select(n => n.Select(Bits).Distinct().Count()));
        Assert.True(Vector3.Distance(normals[0], Vector3.UnitY) < 1e-5f);
        Assert.NotEqual(Bits(normals[0]), Bits(normals[4]));
    }

    [Fact]
    public void WithoutTheSettingNothingChanges()
    {
        var plain = MeshImporter.ExportCornerNormals(MeshFile.Parse(Strip(setting: ""), "strip.mesh"));
        var none = MeshImporter.ExportCornerNormals(MeshFile.Parse(Strip(setting: "island_normals 0\n"), "strip.mesh"));
        Assert.Equal(plain.Select(Bits), none.Select(Bits));
        Assert.True(plain.Select(Bits).Distinct().Count() > 1);
    }

    [Fact]
    public void AStrengthBetweenLiesBetween()
    {
        Vector3 Last(string setting) => MeshImporter.ExportCornerNormals(MeshFile.Parse(Strip(setting: setting), "strip.mesh"))[^1];
        var (off, half, on) = (Last(""), Last("island_normals 0.5\n"), Last("island_normals 1\n"));
        Assert.True(Vector3.Dot(off, on) < Vector3.Dot(half, on) && Vector3.Dot(off, on) < Vector3.Dot(half, off));
        Assert.Equal(1f, half.Length(), 5);
    }

    [Fact]
    public void ItIsWrittenBack()
    {
        var written = MeshFile.Parse(Strip("    sharp 1 5\n", "island_normals 0.5\n"), "strip.mesh").Write();
        Assert.Contains("island_normals 0.5\n", written.Replace("\r\n", "\n"));
        Assert.Equal(written, MeshFile.Parse(written, "strip.mesh").Write());
    }

    // Every face one tone, the same in the import and in the mesh editor.
    [GameFact]
    public void TheGamesOwnAreLitByIslandsInTheGameAndTheEditor()
    {
        foreach (var (name, mesh) in OfTheGame())
        {
            var normals = MeshImporter.ExportCornerNormals(mesh);
            var corner = 0;
            foreach (var face in mesh.Faces)
            {
                Assert.True(normals[corner..(corner + face.Vertices.Length)].Select(Bits).Distinct().Count() == 1, $"{name}: a face with two tones");
                corner += face.Vertices.Length;
            }
            using var surface = new MeshEditSurface(upload: false);
            surface.Prepare(mesh, new MeshSelection(MeshTopology.Build(mesh)), 0, name);
            for (var c = 0; c < surface.CornerCount; c++)
                Assert.True(Vector3.Distance(normals[surface.ExportCorner(c)], surface.CornerNormal(c)) < 1e-4f, $"{name}: corner {c}");
        }
    }

    // A hard line where the island looks open has a mark behind it, and the editor shows it: every line between two
    // tones is an edge the overlay draws as sharp.
    [GameFact]
    public void EveryHardLineIsAMarkTheEditorShows()
    {
        foreach (var (name, mesh) in OfTheGame())
        {
            var topology = MeshTopology.Build(mesh);
            var normals = MeshImporter.ExportCornerNormals(mesh);
            var tone = new List<Vector3>();
            var corner = 0;
            foreach (var face in mesh.Faces)
            {
                tone.Add(normals[corner]);
                corner += face.Vertices.Length;
            }
            var faces = topology.FaceEdges.SelectMany((edges, f) => edges.Select(e => (e, f))).ToLookup(x => x.e, x => x.f);
            for (var e = 0; e < topology.Edges.Length; e++)
                if (faces[e].ToArray() is [var a, var b] && Bits(tone[a]) != Bits(tone[b]))
                    Assert.True(topology.EdgeSharp[e], $"{name}: the line along {topology.Edges[e]} has no mark");
        }
    }
}
