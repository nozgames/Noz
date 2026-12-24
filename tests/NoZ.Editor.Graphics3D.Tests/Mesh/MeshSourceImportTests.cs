//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh document's import is the one import of its file (MeshSourceImport): the load's (or the
//  export's) is kept and read by everything, the props a holder's editor draws included
//  (MeshPropImports), and a file is imported again only when it changes: on disk, or by the
//  editor's own save (Project.SaveAll; once, by the export or for a mesh not exported by the
//  save itself, MeshDocument.OnSaved). On the props fixture
//  (fixtures/props, MeshPropTests): arms hold gun (with its magazine) and shotgun.
//  The statics these tests set (where imports run, the documents and palettes) are shared, so
//  the class runs alone.
//

using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[CollectionDefinition(nameof(MeshSourceImportTests), DisableParallelization = true)]
public class MeshSourceImportCollection { }

[Collection(nameof(MeshSourceImportTests))]
public class MeshSourceImportTests : IDisposable
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    private readonly string _folder;
    private readonly Dictionary<string, MeshDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, MeshPalette?>? _palettes;

    public MeshSourceImportTests()
    {
        _palettes = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        MeshPropImports.Documents = file => _documents.GetValueOrDefault(Path.GetFullPath(file));
        _folder = MeshPropTests.NewFolder();
        MeshPropTests.WriteFixture(_folder);
    }

    public void Dispose()
    {
        MeshDocument.Palettes = _palettes;
        MeshPropImports.Documents = null;
        MeshDocument.ImportOnWorkers = null;
        MeshDocument.PostToEditorThread = null;
        foreach (var document in _inProject) Project.Remove(document);       // disposes it
        foreach (var document in _documents.Values)
            if (!_inProject.Contains(document)) document.Dispose();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string File(string name) => Path.Combine(_folder, name);

    private MeshDocument Open(string name)
    {
        var path = File(name);
        var rigged = SkinnedMeshDocument.HasBones(path);
        MeshDocument document = rigged
            ? new SkinnedMeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) }
            : new MeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        _documents[Path.GetFullPath(path)] = document;
        document.Load();
        return document;
    }

    private void OpenProps()
    {
        foreach (var name in new[] { "gun.mesh", "shotgun.mesh", "magazine.mesh" }) Open(name);
    }

    // The export's import of the file (MeshImporter).
    private static (ImportedMesh Mesh, List<int> Sources) ExportImport(string path)
    {
        var mesh = MeshFile.Resolve(MeshFile.LoadShared(path));
        var sources = new List<int>();
        var imported = MeshImporter.Import(mesh, Palette, Path.GetFileNameWithoutExtension(path), [], sources);
        return (imported, sources);
    }

    [Fact]
    public async Task LoadImportIsTheExportsGeometryAndSources()
    {
        var before = MeshDocument.SourceImports;
        var gun = Open("gun.mesh");
        Assert.Equal(1, MeshDocument.SourceImports - before);
        Assert.True(gun.IsSourceImportCurrent);
        var import = gun.SourceImport!;
        var (expected, sources) = ExportImport(gun.Path);
        Assert.Equal(expected.Vertices, import.Mesh.Vertices);
        Assert.Equal(expected.Indices, import.Mesh.Indices);
        Assert.Equal(sources, import.Sources);
        Assert.All(import.Mesh.Vertices, v => Assert.Equal(1f, v.Color0.W));     // no AO: every vertex open
        Assert.Equal(1, gun.SourceImportRevision);

        // Asking again is the same import at once, nothing run.
        var again = gun.RequestSourceImport();
        Assert.True(again.IsCompleted);
        Assert.Same(import, await again);
        Assert.Equal(1, MeshDocument.SourceImports - before);
    }

    [Fact]
    public void PropsTakeTheirDocumentsImportsWithoutImporting()
    {
        OpenProps();
        var arms = Open("arms.mesh");
        var before = MeshDocument.SourceImports;
        var importedHere = MeshPropImports.ImportedHere;
        var bindings = arms.Source.PropBindings;
        Assert.True(bindings.Count >= 3);
        for (var round = 0; round < 3; round++)        // opening the editor, and opening it again
            foreach (var binding in bindings)
            {
                var import = MeshPropImports.Take(binding, out var document);
                Assert.NotNull(document);
                Assert.Same(document!.SourceImport, import);
                Assert.True(import!.Fits(binding.Mesh));
            }
        Assert.Equal(0, MeshDocument.SourceImports - before);
        Assert.Equal(importedHere, MeshPropImports.ImportedHere);
    }

    [Fact]
    public void AChangedPropFileIsImportedOnceAndTheHolderTakesIt()
    {
        OpenProps();
        var arms = Open("arms.mesh");
        var gun = _documents[Path.GetFullPath(File("gun.mesh"))];
        var old = gun.SourceImport!;
        var revision = gun.SourceImportRevision;

        // The gun's first vertex moves (a save in its editor, or on disk).
        var text = System.IO.File.ReadAllText(gun.Path);
        var mesh = MeshFile.Parse(text, gun.Path);
        var moved = mesh.WithVertices([.. mesh.Vertices.Select((p, i) => i == 0 ? p + new Vector3(0, 0.25f, 0) : p)]);
        System.IO.File.WriteAllBytes(gun.Path, Encoding.UTF8.GetBytes(moved.Write()));
        var before = MeshDocument.SourceImports;
        gun.Reload();
        arms.OnSourceDependencyChanged(gun.Path);
        Assert.False(gun.IsSourceImportCurrent);
        Assert.Equal(0, MeshDocument.SourceImports - before);       // nothing until it's needed (here: no export queued)

        var binding = arms.Source.PropBindings.First(b => b.Name == "gun");
        var import = MeshPropImports.Take(binding, out _);
        Assert.NotNull(import);
        Assert.NotSame(old, import);
        Assert.Equal(revision + 1, gun.SourceImportRevision);
        Assert.Equal(1, MeshDocument.SourceImports - before);
        Assert.Equal(ExportImport(gun.Path).Mesh.Vertices, import!.Mesh.Vertices);

        // Every other prop and a second ask: nothing again.
        foreach (var other in arms.Source.PropBindings) MeshPropImports.Take(other, out _);
        Assert.Equal(1, MeshDocument.SourceImports - before);
    }

    [Fact]
    public void TheExportsImportIsTheDocuments()
    {
        var gun = (SkinnedMeshDocument)Open("gun.mesh");
        var load = gun.SourceImport!;
        var before = MeshDocument.SourceImports;
        var output = File("gun.skinnedmesh");
        gun.Export(output, new PropertySet());
        Assert.Equal(1, MeshDocument.SourceImports - before);
        Assert.Equal(2, gun.SourceImportRevision);
        Assert.NotSame(load, gun.SourceImport);
        Assert.Equal(load.Mesh.Vertices, gun.SourceImport!.Mesh.Vertices);
        Assert.Equal(load.Sources, gun.SourceImport.Sources);
        Assert.True(System.IO.File.Exists(output));
    }

    // The editor's way: imports on workers, landed by the test's own pump.
    private readonly ConcurrentQueue<Action> _posted = new();

    private void RunOnWorkers()
    {
        MeshDocument.ImportOnWorkers = true;
        MeshDocument.PostToEditorThread = _posted.Enqueue;
    }

    private void Pump()
    {
        while (_posted.TryDequeue(out var action)) action();
    }

    private async Task Settle(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        Pump();
        while (!done() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
            Pump();
        }
        Assert.True(done());
    }

    // The document type a .meta names picks the document over what the file holds, by its name or
    // by the name it had before the types lost their Native prefix (.meta files written then).
    [Theory]
    [InlineData("Mesh", "arms.mesh", "Mesh")]
    [InlineData("NativeMesh", "arms.mesh", "Mesh")]
    [InlineData("SkinnedMesh", "magazine.mesh", "SkinnedMesh")]
    [InlineData("NativeSkinnedMesh", "magazine.mesh", "SkinnedMesh")]
    public void MetaDocumentTypePicksTheDocument(string stored, string name, string expected)
    {
        SkinnedMeshDocument.RegisterDef();
        MeshDocument.RegisterDef();
        var path = File(name);
        System.IO.File.WriteAllText(path + ".meta", $"[editor]\ndocument_type = {stored}\n");
        Assert.Equal(expected, Project.ResolveDef(path)!.Name);
    }

    // A document of the project (Project.SaveAll saves the project's documents), as its load
    // makes it: the .meta's export switch and document type, then the load's import.
    private MeshDocument OpenInProject(string name, bool exported)
    {
        SkinnedMeshDocument.RegisterDef();
        MeshDocument.RegisterDef();
        var path = File(name);
        var rigged = SkinnedMeshDocument.HasBones(path);
        System.IO.File.WriteAllText(path + ".meta",
            $"[editor]\nexport = {(exported ? "true" : "false")}\ndocument_type = {(rigged ? "SkinnedMesh" : "Mesh")}\n");
        var document = (MeshDocument)Project.Create(path)!;
        Assert.Equal(rigged, document is SkinnedMeshDocument);
        document.ShouldExport = exported;
        _documents[Path.GetFullPath(path)] = document;
        _inProject.Add(document);
        document.Load();
        return document;
    }

    private readonly List<Document> _inProject = [];

    // An edit in the mesh editor (a transform's commit: every vertex half as far again from the
    // origin) and the save
    // leaving the editor makes (Workspace -> Project.SaveAll).
    private static void EditAndSave(MeshDocument document)
    {
        document.SetVertexPositions([.. document.Source.Vertices.Select(p => p * 1.5f)]);
        document.IncrementVersion();
        Assert.True(document.IsModified);
        AssetManifest.IsModified = false;       // nothing for the manifest here
        Project.SaveAll();
        Assert.False(document.IsModified);
    }

    // A file that can't be written (another program holds it): the document stays modified, the
    // others are saved, and the next save writes what the first couldn't.
    [Fact]
    public void ASaveThatFailsLeavesTheDocumentModifiedAndSavesTheOthers()
    {
        var gun = OpenInProject("gun.mesh", exported: false);
        var magazine = OpenInProject("magazine.mesh", exported: false);
        foreach (var document in new[] { gun, magazine })
        {
            document.SetVertexPositions([.. document.Source.Vertices.Select(p => p * 1.5f)]);
            document.IncrementVersion();
        }
        AssetManifest.IsModified = false;
        var before = System.IO.File.ReadAllText(gun.Path);
        using (System.IO.File.Open(gun.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Project.SaveAll();
            Assert.StartsWith("gun: ", Assert.Single(Project.NotSaved));
            Assert.True(gun.IsModified);
            Assert.False(gun.SilentExport);
            Assert.False(magazine.IsModified);
        }
        Assert.Equal(before, System.IO.File.ReadAllText(gun.Path));

        Project.SaveAll();
        Assert.Empty(Project.NotSaved);
        Assert.False(gun.IsModified);
        Assert.Equal(gun.Source.Vertices, MeshFile.Load(gun.Path).Vertices);

        // The file is written and its .meta isn't: not saved either.
        gun.IncrementVersion();
        using (System.IO.File.Open(gun.Path + ".meta", FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Project.SaveAll();
            Assert.Single(Project.NotSaved);
            Assert.True(gun.IsModified);
        }
        Project.SaveAll();
        Assert.Empty(Project.NotSaved);
        Assert.False(gun.IsModified);
    }

    // The editor's own save of a mesh that is not exported (a kit's item: a rigged variant; a kit
    // piece only levels place: a static mesh). The save is not reloaded (SilentExport) and no
    // export imports it, so the save itself renews the import: once, on a worker; the thumbnail
    // is drawn again once and a holder's prop view takes the new import. It used to keep the
    // import from before the edit until the editor restarted.
    [Theory]
    [InlineData("magazine.mesh")]
    [InlineData("gun.mesh")]
    public async Task TheEditorsSaveOfAMeshNotExportedImportsItOnce(string name)
    {
        RunOnWorkers();
        var document = OpenInProject(name, exported: false);
        var arms = Open("arms.mesh");
        await Settle(() => document.IsSourceImportCurrent && arms.IsSourceImportCurrent);
        var old = document.SourceImport!;
        var revision = document.SourceImportRevision;
        var invalidations = document.Thumbnail.Invalidations;
        var bounds = document.ImportedBounds!.Value;
        var before = MeshDocument.SourceImports;

        EditAndSave(document);
        Assert.False(document.IsSourceImportCurrent);       // stale at once, its import running
        Assert.True(document.IsSourceImportPending);
        await Settle(() => document.IsSourceImportCurrent);
        for (var frame = 0; frame < 5; frame++) { await Task.Delay(10); Pump(); }

        Assert.Equal(1, MeshDocument.SourceImports - before);
        Assert.Equal(revision + 1, document.SourceImportRevision);
        Assert.Equal(invalidations + 1, document.Thumbnail.Invalidations);
        Assert.NotSame(old, document.SourceImport);
        Assert.Equal(ExportImport(document.Path).Mesh.Vertices, document.SourceImport!.Mesh.Vertices);
        Assert.NotEqual(old.Mesh.Vertices, document.SourceImport.Mesh.Vertices);
        // The statistics read it too: the size grew with the vertices.
        var size = document.ImportedBounds!.Value.Max - document.ImportedBounds.Value.Min;
        Assert.Equal((bounds.Max - bounds.Min).Y * 1.5f, size.Y, 3);

        // A holder drawing the gun takes the saved one, importing nothing itself.
        if (name == "gun.mesh")
        {
            var binding = arms.Source.PropBindings.First(b => b.Name == "gun");
            Assert.Same(document.SourceImport, MeshPropImports.Take(binding, out _));
            Assert.Equal(1, MeshDocument.SourceImports - before);
        }
    }

    // An exported mesh's save imports nothing by itself: its export (which the file change
    // queues) is its one import, as before.
    [Fact]
    public async Task TheEditorsSaveOfAnExportedMeshLeavesTheImportToItsExport()
    {
        RunOnWorkers();
        var document = OpenInProject("magazine.mesh", exported: true);
        await Settle(() => document.IsSourceImportCurrent);
        var revision = document.SourceImportRevision;
        var before = MeshDocument.SourceImports;

        EditAndSave(document);
        for (var frame = 0; frame < 5; frame++) { await Task.Delay(10); Pump(); }
        Assert.Equal(0, MeshDocument.SourceImports - before);

        document.Export(File("magazine.mesh.out"), PropertySet.LoadFile(document.Path + ".meta")!);
        Assert.Equal(1, MeshDocument.SourceImports - before);
        Assert.Equal(revision + 1, document.SourceImportRevision);
        Assert.Equal(ExportImport(document.Path).Mesh.Vertices, document.SourceImport!.Mesh.Vertices);
    }

    [Fact]
    public async Task APendingPropAppearsWhenItsImportLands()
    {
        var posted = new ConcurrentQueue<Action>();
        MeshDocument.ImportOnWorkers = true;
        MeshDocument.PostToEditorThread = posted.Enqueue;
        void Pump()
        {
            while (posted.TryDequeue(out var action)) action();
        }

        var arms = Open("arms.mesh");
        OpenProps();
        var binding = arms.Source.PropBindings.First(b => b.Name == "gun");
        var gun = _documents[Path.GetFullPath(File("gun.mesh"))];
        Assert.Null(gun.SourceImport);                   // the load's import starts on the first frame
        Assert.Null(MeshPropImports.Take(binding, out _));
        Assert.True(gun.IsSourceImportPending);           // asked: started at once

        Pump();                                           // the loads' starts: the gun's runs already
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!gun.IsSourceImportCurrent && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
            Pump();
        }
        Assert.True(gun.IsSourceImportCurrent);
        var import = MeshPropImports.Take(binding, out _);
        Assert.NotNull(import);
        Assert.Same(gun.SourceImport, import);
        Assert.Equal(1, gun.SourceImportCount);           // one import for the load and the ask
    }
}
