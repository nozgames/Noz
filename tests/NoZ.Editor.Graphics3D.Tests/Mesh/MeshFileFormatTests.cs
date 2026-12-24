//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The canonical form of a .mesh (MeshFileFormat, docs/MeshFormat.md "The canonical form"):
//  what a script writes by hand (numbers as "4.0" / "-8e-05" / "0.9900", a default tone, flags and
//  blocks out of the editor's order, a face's `smooth` the same as its group's, a property twice,
//  an empty `edges`) is rewritten by `mesh format` into MeshFile.Write's text, which imports the
//  same and is proved the same mesh by SameContent; a rewrite that would change the mesh is never
//  written.
//

using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshFileFormatTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "skin"), (5, "wood_brown"), (36, "stone_grey")]);

    // Every non-canonical form the batch of 2026-12-20 found in assets/, in one file.
    private const string ByHand = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 1.0 0 0
            v 1 1 -8e-05
            v 0 1 0
            v 0 0 1
        }
        faces part=shell smooth=#true {
            f 0 1 2 3 gradient=wood_brown tone=0.5 smooth=#true
            f 0 3 4 gradient=stone_grey smooth=#false
        }
        faces part=glow emission=1.5 noshot=#true {
            f 1 2 4 gradient=skin tone=0.25 smooth=#true smooth=#true
        }
        edges {
        }
        lights {
            light lamp { position 0 1 0; color 1 0.8 0.5; radius 2; intensity 0.5 }
        }
        sockets {
            socket tip { position 0 1.0 0 }
        }

        """;

    private const string Canonical = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 -0.00008
            v 0 1 0
            v 0 0 1
        }
        faces part=shell smooth=#true {
            f 0 1 2 3 gradient=wood_brown
            f 0 3 4 gradient=stone_grey smooth=#false
        }
        faces part=glow noshot=#true emission=1.5 {
            f 1 2 4 gradient=skin tone=0.25 smooth=#true
        }
        sockets {
            socket tip { position 0 1 0 }
        }
        lights {
            light lamp { position 0 1 0; color 1 0.8 0.5; radius 2; intensity 0.5 }
        }

        """;

    [Fact]
    public void AFileWrittenByHandBecomesTheEditorsTextAndTheSameMesh()
    {
        var back = MeshFileFormat.Canonical(ByHand, "hand.mesh");
        Assert.Equal(Canonical, back);
        Assert.Null(MeshFileFormat.Canonical(Canonical, "canonical.mesh"));
        Assert.True(MeshFileFormat.SameContent(ByHand, back!, "hand.mesh", out var why), why);

        // The same mesh to the importer: every vertex, index and primitive.
        var a = Import(ByHand);
        var b = Import(back!);
        Assert.Equal(a.Vertices.Length, b.Vertices.Length);
        for (var i = 0; i < a.Vertices.Length; i++) Assert.Equal(a.Vertices[i], b.Vertices[i]);
        Assert.Equal(a.Indices, b.Indices);
        Assert.Equal(a.Primitives.Select(p => (p.Material, p.IndexCount)), b.Primitives.Select(p => (p.Material, p.IndexCount)));
    }

    // A face's `smooth=#true` in a smooth group is the group's: read as smooth, written without
    // (MeshFile.Write leaves out what equals the group), imported smooth either way; a face's own
    // `smooth=#false` there and `smooth=#true` in a flat group are kept.
    [Fact]
    public void AFacesSmoothTheSameAsItsGroupsIsNotLost()
    {
        var file = MeshFile.Parse(ByHand, "hand.mesh");
        Assert.True(file.Groups[0].Faces[0].Smooth ?? file.Groups[0].Smooth);
        Assert.False(file.Groups[0].Faces[1].Smooth ?? file.Groups[0].Smooth);
        Assert.True(file.Groups[1].Faces[0].Smooth ?? file.Groups[1].Smooth);
        var again = MeshFile.Parse(file.Write(), "hand.mesh");
        for (var g = 0; g < file.Groups.Count; g++)
            for (var f = 0; f < file.Groups[g].Faces.Count; f++)
                Assert.Equal(file.Groups[g].Faces[f].Smooth ?? file.Groups[g].Smooth, again.Groups[g].Faces[f].Smooth ?? again.Groups[g].Smooth);
    }

    [Theory]
    [InlineData("v 1 1 -8e-05", "v 1 1 -0.00009")]                                   // a position
    [InlineData("f 0 1 2 3 gradient=wood_brown tone=0.5 smooth=#true", "f 0 1 2 3 gradient=wood_brown tone=0.4")]  // a tone
    [InlineData("f 0 3 4 gradient=stone_grey smooth=#false", "f 0 3 4 gradient=stone_grey")]      // flat in a smooth group
    [InlineData("faces part=glow emission=1.5 noshot=#true {", "faces part=glow emission=1.5 {")]  // a flag
    [InlineData("socket tip { position 0 1.0 0 }", "socket tip { position 0 1.0 0.1 }")]          // a socket
    public void AChangeOfContentIsSeen(string line, string changed)
    {
        Assert.Contains(line, ByHand);
        Assert.False(MeshFileFormat.SameContent(ByHand, ByHand.Replace(line, changed), "hand.mesh", out var why));
        Assert.NotEmpty(why);
    }

    [Fact]
    public void TheCommandRewritesOnlyWhatIsNotCanonicalAndCheckWritesNothing()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_mesh_format_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "kit"));
        try
        {
            var hand = Path.Combine(folder, "kit", "hand.mesh");
            var canonical = Path.Combine(folder, "canonical.mesh");
            File.WriteAllText(hand, ByHand);
            File.WriteAllText(canonical, Canonical);
            var stamp = File.GetLastWriteTimeUtc(canonical);

            Assert.Equal(1, MeshFileFormat.Run([folder, "--check"]));
            Assert.Equal(ByHand, File.ReadAllText(hand));
            Assert.Equal(0, MeshFileFormat.Run([folder]));
            Assert.Equal(Canonical, File.ReadAllText(hand));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(canonical));
            Assert.Equal(0, MeshFileFormat.Run([hand, "--check"]));
            // As editor.cmd calls it, the project last; and what it doesn't know still fails.
            Assert.Equal(0, MeshFileFormat.Run([folder, "--check", "--project", folder]));
            Assert.Equal(1, MeshFileFormat.Run([folder, "--chek"]));

            // A file that doesn't parse fails and is left as it is.
            var broken = Path.Combine(folder, "broken.mesh");
            File.WriteAllText(broken, "version 1\nvertices {\n    v 0 0\n}\n");
            Assert.Equal(1, MeshFileFormat.Run([broken]));
            Assert.Equal("version 1\nvertices {\n    v 0 0\n}\n", File.ReadAllText(broken));
            Assert.Equal(1, MeshFileFormat.Run([Path.Combine(folder, "none.mesh")]));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static ImportedMesh Import(string text)
    {
        var diagnostics = new List<MeshDiagnostic>();
        var mesh = MeshFile.Parse(text, "test.mesh");
        var imported = MeshImporter.Import(mesh, Palette, "test", diagnostics);
        Assert.True(diagnostics.Count == 0, string.Join("\n", diagnostics));
        return imported;
    }
}
