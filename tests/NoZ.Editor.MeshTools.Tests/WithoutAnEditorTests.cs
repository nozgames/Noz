//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a tool without an editor does with one small mesh: loads it, edits it, checks it, puts two
//  edits of it together, writes it and imports the project it is in.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.MeshTools.Tests;

public sealed class WithoutAnEditorTests : IDisposable
{
    private const string Palette = """
        version 2
        size 1024
        gradient_size 256 8
        filter linear

        gradient 0 wood
            role crate
            stop 0 #3a2a18
            stop 1 #a07848
        """;

    private const string Box = """
        version 1
        palette colours
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
            v 0 0 1
            v 1 0 1
            v 1 1 1
            v 0 1 1
        }
        faces {
            f 0 3 2 1 gradient=wood
            f 4 5 6 7 gradient=wood
            f 0 1 5 4 gradient=wood
            f 2 3 7 6 gradient=wood
            f 1 2 6 5 gradient=wood
            f 0 4 7 3 gradient=wood
        }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "noz_without_an_editor_tests", Guid.NewGuid().ToString("N"));
    private string Crate => Path.Combine(_folder, "assets", "crate.mesh");

    public WithoutAnEditorTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "assets"));
        File.WriteAllText(Path.Combine(_folder, "editor.cfg"), "[editor]\noutput_path = ./out\n\n[source]\nassets\n");
        File.WriteAllText(Path.Combine(_folder, "assets", "colours.palette"), Palette);
        File.WriteAllText(Crate, Box);
    }

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static MeshOpResult DeleteFace(MeshFile mesh, int face)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        selection.Apply(MeshElementKind.Face, [face], MeshSelectOp.Set);
        return MeshOps.Delete(mesh, selection);
    }

    private static MeshFile Moved(MeshFile mesh, int vertex, Vector3 by)
    {
        var positions = mesh.Vertices.ToArray();
        positions[vertex] += by;
        return mesh.WithVertices(positions);
    }

    [Fact]
    public void AMeshIsLoadedEditedCheckedAndImported()
    {
        // Load and check: a closed box.
        var mesh = MeshFile.Load(Crate);
        Assert.Empty(mesh.Diagnostics);
        Assert.Empty(MeshHoles.Find(mesh));

        // Edit: the top off, which the check finds.
        var open = DeleteFace(mesh, 3);
        Assert.True(open.Changed, open.Message);
        Assert.Equal(5, open.Mesh!.FaceCount);
        Assert.NotEmpty(MeshHoles.Find(open.Mesh));

        // Two edits of the box put together: both are in it.
        var merged = MeshMerge.Merge(mesh.Write(), Moved(mesh, 6, new Vector3(0.5f, 0f, 0f)).Write(), Moved(mesh, 0, new Vector3(-0.5f, 0f, 0f)).Write(), Crate);
        Assert.True(merged.Merged, merged.Why);
        var result = MeshFile.Parse(merged.Text!, Crate);
        Assert.Equal(-0.5f, result.Vertices.Min(v => v.X));
        Assert.Equal(1.5f, result.Vertices.Max(v => v.X));

        // Import: the assets a game loads.
        File.WriteAllText(Crate, result.Write());
        var config = new EditorConfig(PropertySet.LoadFile(Path.Combine(_folder, "editor.cfg"))!);
        var outcome = ProjectImport.Run(_folder, config, Graphics3DImport.RegisterDocumentTypes, new ImportOptions(), out var report);
        Assert.Equal(ProjectImport.Outcome.Imported, outcome);
        Assert.Equal(["mesh/crate", "texture/colours"], report!.Exports.Select(e => e.Kind + "/" + e.Name).Order());
        using var stream = File.OpenRead(Path.Combine(_folder, "out", "mesh", "crate"));
        var asset = Mesh.Read(stream, "crate");
        Assert.Equal(12 * 3, asset.Indices.Length);
        Assert.Equal("colours", asset.Texture);
        Assert.Equal(1.5f, asset.Vertices.Max(v => v.Position.X));
    }
}
