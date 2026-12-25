//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native `.mesh` format (docs/MeshFormat.md): the text reads and writes back byte for
//  byte, the importer turns polygons into the runtime mesh (triangulation, flat / smooth / sharp
//  normals, palette UVs, sockets as named degenerate triangles) and reports what it skips as
//  located warnings instead of failing. ProjectMeshes runs every .mesh of the host project the
//  tests sit in (assets/**/*.mesh beside an editor.cfg), when there is one.
//

using System.Numerics;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshFileTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "skin"), (5, "wood_brown"), (36, "stone_grey")]);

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
            f 0 1 2 3 gradient=stone_grey tone=0.2
            f 4 7 6 5 gradient=stone_grey tone=0.8
            f 0 4 5 1 gradient=wood_brown
            f 1 5 6 2 gradient=wood_brown { tone 0 0.25 0.5 1 }
            f 2 6 7 3 gradient=wood_brown
            f 3 7 4 0 gradient=wood_brown smooth=#true
        }
        sockets {
            socket top { position 0 1 0 }
            socket side { position 0.5 0.5 0; rotation 0 0 -90 }
        }

        """;

    // The raw strings take this file's line ends (a checkout may make them CRLF): the texts are LF.
    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static MeshFile Parse(string text) => MeshFile.Parse(Lf(text), "test.mesh");

    private static ImportedMesh Import(string text, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = Parse(text);
        diagnostics = [.. mesh.Diagnostics];
        return MeshImporter.Import(mesh, Palette, "test", diagnostics);
    }

    [Fact]
    public void CanonicalTextRoundTrips()
    {
        Assert.Equal(Lf(Cube), Parse(Cube).Write());
        var crlf = Lf(Cube).Replace("\n", "\r\n");
        Assert.Equal(crlf, MeshFile.Parse(crlf, "crlf.mesh").Write());
    }

    [Fact]
    public void EditedMeshWritesCanonically()
    {
        var mesh = Parse(Cube);
        mesh.Vertices[0] = new Vector3(-0.51f, 0, -0.5f);
        mesh.Groups[0].Faces[0].Tone = 0.5f;
        var text = mesh.Write();
        Assert.Contains("    v -0.51 0 -0.5\n", text);
        Assert.Contains("    f 0 1 2 3 gradient=stone_grey\n", text);
        Assert.Equal(text, Parse(text).Write());
    }

    [Fact]
    public void CubeImports()
    {
        var imported = Import(Cube, out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(3, imported.Primitives.Length);            // the faces, then the two sockets
        var faces = imported.Primitives[0];
        Assert.Equal("test", faces.Name);
        Assert.Equal("palette", faces.Material);
        Assert.Equal(6 * 2 * 3, faces.IndexCount);
        Assert.Equal("palette", imported.Texture);
        Assert.Equal(new Vector3(-0.5f, 0, -0.5f), imported.BoundsMin);
        Assert.Equal(new Vector3(0.5f, 1, 0.5f), imported.BoundsMax);

        // Every triangle faces outward (its normal away from the centre) and has the face's normal.
        var centre = new Vector3(0, 0.5f, 0);
        for (var i = faces.IndexOffset; i < faces.IndexOffset + faces.IndexCount; i += 3)
        {
            var a = imported.Vertices[imported.Indices[i]];
            var b = imported.Vertices[imported.Indices[i + 1]];
            var c = imported.Vertices[imported.Indices[i + 2]];
            var n = Vector3.Normalize(Vector3.Cross(b.Position - a.Position, c.Position - a.Position));
            Assert.True(Vector3.Dot(n, (a.Position + b.Position + c.Position) / 3 - centre) > 0, $"triangle {i / 3} faces inward");
        }

        // The bottom (flat) has the gradient's UV at tone 0.2: slot 36 = row 9, column 0.
        var bottom = imported.Vertices[imported.Indices[0]];
        Assert.Equal(Vector3.UnitY * -1, bottom.Normal);
        Assert.Equal((4 + 0.2f * 248) / 1024f, bottom.TexCoord0.X, 5);
        Assert.Equal((9 * 8 + 4) / 1024f, bottom.TexCoord0.Y, 5);

        // The sockets: a degenerate triangle at the position, normal = the rotated up.
        var side = imported.Primitives[2];
        Assert.Equal("side", side.Name);
        Assert.Equal(3, side.VertexCount);
        var socket = imported.Vertices[side.VertexOffset];
        Assert.Equal(new Vector3(0.5f, 0.5f, 0), socket.Position);
        Assert.True(Vector3.Distance(socket.Normal, Vector3.UnitX) < 1e-5f, $"socket up {socket.Normal}");
    }

    [Fact]
    public void SmoothSharesNormalsAndSharpSplits()
    {
        const string head = """
            version 1
            palette palette
            smooth_angle 180
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 0 1
                v 0 0 1
                v 0 1 0
                v 1 1 0
                v 1 1 1
                v 0 1 1
            }
            faces {
                f 0 1 2 3 gradient=skin
                f 4 7 6 5 gradient=skin
                f 0 4 5 1 gradient=skin
                f 1 5 6 2 gradient=skin
                f 2 6 7 3 gradient=skin
                f 3 7 4 0 gradient=skin
            }

            """;
        var smooth = Import(head, out var diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(8, smooth.Vertices.Length);                // one vertex per corner position
        foreach (var vertex in smooth.Vertices)
        {
            var outward = Vector3.Normalize(vertex.Position - new Vector3(0.5f));
            Assert.True(Vector3.Dot(vertex.Normal, outward) > 0.999f, $"{vertex.Position}: {vertex.Normal}");
        }

        // Every edge of the top sharp: the top splits off flat, the sides stay smooth to the bottom.
        var sharp = Import(head + "edges {\n    sharp 4 5\n    sharp 5 6\n    sharp 6 7\n    sharp 7 4\n}\n", out diagnostics);
        Assert.Empty(diagnostics);
        var tops = sharp.Vertices.Where(v => v.Position.Y == 1 && v.Normal == Vector3.UnitY).Count();
        Assert.Equal(4, tops);
        foreach (var vertex in sharp.Vertices.Where(v => v.Position.Y == 1 && v.Normal != Vector3.UnitY))
            Assert.True(MathF.Abs(vertex.Normal.Y) < 1e-6f, $"a side corner at the top bends up: {vertex.Normal}");
    }

    [Fact]
    public void ConcavePolygonTriangulates()
    {
        // An L-shaped hexagon: a fan from corner 0 would cover the notch.
        var positions = new List<Vector3> { new(0, 0, 0), new(2, 0, 0), new(2, 0, -1), new(1, 0, -1), new(1, 0, -2), new(0, 0, -2) };
        int[] polygon = [0, 1, 2, 3, 4, 5];
        var triangles = MeshImporter.Triangulate(positions, polygon, Vector3.UnitY);
        Assert.Equal(4, triangles.Count);
        var area = 0f;
        foreach (var (a, b, c) in triangles)
        {
            var cross = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            Assert.True(cross.Y > 0, "triangle wound against the face");
            area += cross.Length() * 0.5f;
            var centre = (positions[a] + positions[b] + positions[c]) / 3;
            Assert.False(centre.X > 1 && centre.Z < -1, "a triangle covers the notch");
        }
        Assert.Equal(3f, area, 4);
    }

    [Fact]
    public void ProblemsAreLocatedWarnings()
    {
        const string text = """
            version 1
            palette palette
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 0 1
                v 0 0 1
                v 2 0 0
                v 0.5 0.5 0.5
            }
            faces {
                f 0 1 2 3 gradient=skin
                f 0 1 9 gradient=skin
                f 0 1 4 gradient=skin
                f 0 1 2 5 gradient=skin
                f 0 2 3 gradient=no_such_gradient
                f 0 0 1 gradient=skin
            }
            edges {
                sharp 0 4
            }
            colors {}

            """;
        var imported = Import(text, out var diagnostics);
        string At(int line) => string.Join(" | ", diagnostics.Where(d => d.Line == line).Select(d => d.Message));
        Assert.Contains("outside", At(13));             // bad index
        Assert.Contains("no area", At(14));             // corners in a line
        Assert.Contains("not planar", At(15));            // non-planar
        Assert.Contains("no_such_gradient", At(16));    // unknown gradient
        Assert.Contains("twice", At(17));               // repeated vertex
        Assert.Contains("not an edge", At(20));         // sharp edge that is no face's edge
        Assert.Contains("colors", At(22));              // unknown node
        Assert.All(diagnostics, d => Assert.StartsWith("test.mesh(", d.ToString()));
        // What is usable still imports: the quad, the non-planar quad, the unknown-gradient triangle.
        Assert.Equal((2 + 2 + 1) * 3, imported.Primitives[0].IndexCount);
    }

    [Fact]
    public void ErrorsAreLocated()
    {
        var error = Assert.Throws<KdlException>(() => Parse("version 1\nvertices {\n    v 0 0\n}\n"));
        Assert.StartsWith("test.mesh(3,5):", error.Message);
        error = Assert.Throws<KdlException>(() => Parse("version 1\nfaces {\n    f 0 1 gradient=skin\n}\n"));
        Assert.StartsWith("test.mesh(3,5):", error.Message);
        error = Assert.Throws<KdlException>(() => Parse($"version {MeshFile.FormatVersion + 1}\n"));
        Assert.Contains("version", error.Message);
    }

    [Fact]
    public void ProjectMeshes()
    {
        var root = FindProjectRoot();
        if (root == null) return;
        var files = Directory.GetFiles(Path.Combine(root, "assets"), "*" + MeshFile.Extension, SearchOption.AllDirectories);
        var palettes = Directory.GetFiles(Path.Combine(root, "assets"), "*.palette", SearchOption.AllDirectories)
            .Select(p => MeshPalette.Load(p)).ToDictionary(p => p.Name);
        // Every file that does not write back as it reads, each with its first differing line, so
        // one run shows them all (a file written by hand or by a script: `1.0`, `2e-05`, `-0.0`).
        var notCanonical = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var back = MeshFile.Parse(text, file).Write();
            if (text != back) notCanonical.Add(FileFormatCommand.FirstDifference(file, text, back));
        }
        // `editor mesh format <file>` rewrites one into the canonical form, formatting only (MeshFileFormat).
        Assert.True(notCanonical.Count == 0, "does not write back as it reads (`editor mesh format <file>` rewrites it):\n" + string.Join("\n", notCanonical));
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var mesh = MeshFile.Parse(text, file);
            // A variant is imported resolved: its parent's bones under its own surface, and a
            // kit (no surface of its own) as its body and items composed.
            if (mesh.IsVariant) mesh = MeshFile.Resolve(mesh);
            Assert.True(palettes.TryGetValue(mesh.Palette, out var palette), $"{file}: no palette {mesh.Palette}");
            var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
            if (mesh.IsRigged)
            {
                // Its sockets are on its bones (its props' come with them), not primitives.
                var rigged = RigImporter.Import(mesh, palette, Path.GetFileNameWithoutExtension(file), 30, diagnostics);
                Assert.True(diagnostics.Count == 0, file + ":\n" + string.Join("\n", diagnostics));
                Assert.True(rigged.Sockets.Length >= mesh.Sockets.Count(s => s.Prop == null), $"{file}: sockets lost");
                Assert.Equal(mesh.Props.Count, rigged.Props.Count(p => p.Parent < 0));
                Assert.True(rigged.Indices.Length > 0);
                continue;
            }
            var imported = MeshImporter.Import(mesh, palette, Path.GetFileNameWithoutExtension(file), diagnostics);
            Assert.True(diagnostics.Count == 0, file + ":\n" + string.Join("\n", diagnostics));
            Assert.Equal(mesh.Sockets.Count, imported.Primitives.Count(p => p.Material.Length == 0 && p.IndexCount == 3));
            Assert.True(imported.Indices.Length > 0);
        }
    }

    private static string? FindProjectRoot()
    {
        var dir = EngineFolder.Game;
        return dir;
    }
}
