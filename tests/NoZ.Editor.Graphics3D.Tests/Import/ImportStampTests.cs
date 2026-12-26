//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The command-line import (ProjectImport, Project.ImportAll) on a small project of its own: a
//  static mesh that exports, one that doesn't (`export = false`, as a kit's item or a level's
//  piece) and a generated manifest. Its stamp (ImportStamp) holds only while nothing it records
//  changed, is not written after a failed export, and the import makes each exported mesh's
//  import once and none for a mesh that isn't exported. Project's statics are shared, so the
//  class runs alone (with MeshSourceImportTests' collection).
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(MeshSourceImportTests))]
public class ImportStampTests : IDisposable
{
    private static readonly MeshPalette Palette = new("palette", 1024, [(0, "wood_weathered_brown")]);

    private const string Box = """
        version 1
        palette palette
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
            f 0 3 2 1 gradient=wood_weathered_brown
            f 4 5 6 7 gradient=wood_weathered_brown
            f 0 1 5 4 gradient=wood_weathered_brown
            f 2 3 7 6 gradient=wood_weathered_brown
            f 1 2 6 5 gradient=wood_weathered_brown
            f 0 4 7 3 gradient=wood_weathered_brown
        }
        """;

    private const string Config = """
        [editor]
        output_path = ./out

        [source]
        assets

        [manifest]
        generate_cs = ./gen/TestAssets.cs
        cs_namespace = StampTest
        cs_class = TestAssets
        """;

    private readonly string _folder;
    private readonly Func<string, MeshPalette?>? _palettes;

    public ImportStampTests()
    {
        _palettes = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        _folder = Path.Combine(Path.GetTempPath(), "noz_import_stamp_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_folder, "assets"));
        File.WriteAllText(Path.Combine(_folder, "editor.cfg"), Config);
        WriteAsset("crate.mesh", Box);
        WriteAsset("piece.mesh", Box);
        WriteAsset("piece.mesh.meta", "[editor]\nexport = false\n");
    }

    public void Dispose()
    {
        MeshDocument.Palettes = _palettes;
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Asset(string name) => Path.Combine(_folder, "assets", name);
    private void WriteAsset(string name, string text) => File.WriteAllText(Asset(name), text);
    private string Output => Path.Combine(_folder, "out");
    private string StampPath => ImportStamp.PathFor(Output);
    private string Generated => Path.Combine(_folder, "gen", "TestAssets.cs");

    private EditorConfig LoadConfig() => new(PropertySet.LoadFile(Path.Combine(_folder, "editor.cfg"))!);

    private static void Register() => Graphics3DEditor.RegisterDocumentTypes(new MeshPreviewSettings("lit3d_textured"));

    private ProjectImport.Outcome Import(out ImportReport? report, bool force = false, bool clean = false) =>
        ProjectImport.Run(_folder, LoadConfig(), Register, new ImportOptions { Force = force, Clean = clean }, out report);

    private ProjectImport.Outcome Import(bool force = false) => Import(out _, force);

    private bool Holds() => ImportStamp.Holds(StampPath, ImportStamp.Take(_folder, LoadConfig()));

    // A write time later than anything the import wrote (a file saved after it): written again,
    // so the time is the file system's own, as the import's outputs' are. DateTime.UtcNow is the
    // precise clock, which runs up to a timer tick ahead of the one files are stamped with, so a
    // source stamped with it could look newer than the export written just after it.
    private static void Touch(string path)
    {
        Thread.Sleep(20);
        File.WriteAllBytes(path, File.ReadAllBytes(path));
    }

    private static string[] Exported(ImportReport? report) =>
        [.. report!.Exports.Select(e => e.Kind + "/" + e.Name).Order()];

    // The editor stands never still for an import: what it would export waits in its queue, and it lets go of
    // the output after each frame.
    [Fact]
    public void AnOpenEditorExportsWhenNoImportIsAtWork()
    {
        var crate = Path.Combine(Output, "mesh", "crate");
        var held = ImportLock.TryTake(Output)!;
        Assert.Null(ImportLock.TryTake(Output));
        Assert.Contains("waited", Assert.Throws<ImportException>(() => ImportLock.Wait(Output, TimeSpan.Zero, out _)).Message);
        try
        {
            CollectionManager.Init(LoadConfig());
            Project.Init(_folder, LoadConfig(), Register);
            PaletteManager.Init();
            Project.LoadAll();
            foreach (var document in Project.Documents) Project.QueueExport(document);
            Project.UpdateExports();
            Project.GenerateManifest(force: true);
            Assert.False(File.Exists(crate));
            Assert.False(File.Exists(Generated));

            held.Dispose();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!(File.Exists(crate) && File.Exists(Generated)))
            {
                Assert.True(clock.Elapsed.TotalSeconds < 60);
                Thread.Sleep(5);
                Project.UpdateExports();
            }
            using var after = ImportLock.TryTake(Output);
            Assert.NotNull(after);
        }
        finally
        {
            held.Dispose();
            PaletteManager.Shutdown();
            Project.Shutdown();
        }
    }

    [Fact]
    public void HoldsWhenNothingChanged()
    {
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(["mesh/crate"], Exported(report));
        Assert.True(File.Exists(StampPath));
        Assert.False(StampPath.StartsWith(Path.GetFullPath(Output) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Generated));
        Assert.True(Holds());

        var generatedTime = File.GetLastWriteTimeUtc(Generated);
        var outputTime = File.GetLastWriteTimeUtc(Path.Combine(Output, "mesh", "crate"));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());

        // A forced import checks everything, finds nothing and writes nothing, the manifest too.
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out report, force: true));
        Assert.Empty(report!.Exports);
        Assert.Equal(generatedTime, File.GetLastWriteTimeUtc(Generated));
        Assert.Equal(outputTime, File.GetLastWriteTimeUtc(Path.Combine(Output, "mesh", "crate")));
        Assert.True(Holds());
    }

    // The editor's start (Program.EnsureEditorAssets): the stamp without the importer's code
    // holds across another build of the editor and breaks on a source as the whole stamp does.
    [Fact]
    public void WithoutTheImportersCodeItHoldsAcrossABuild()
    {
        Import();
        Assert.True(ImportStamp.HoldsWithoutCode(StampPath, ImportStamp.Take(_folder, LoadConfig(), code: false)));
        // Another build: the code line differs.
        var lines = File.ReadAllLines(StampPath).Select(l => l.StartsWith("code ", StringComparison.Ordinal) ? "code another 3" : l);
        File.WriteAllText(StampPath, string.Join('\n', lines) + "\n");
        Assert.False(Holds());
        Assert.True(ImportStamp.HoldsWithoutCode(StampPath, ImportStamp.Take(_folder, LoadConfig(), code: false)));
        // A new source (a pull bringing a new icon): stale.
        WriteAsset("barrel.mesh", Box);
        Assert.False(ImportStamp.HoldsWithoutCode(StampPath, ImportStamp.Take(_folder, LoadConfig(), code: false)));
        // No stamp at all: stale.
        File.Delete(StampPath);
        Assert.False(ImportStamp.HoldsWithoutCode(StampPath, ImportStamp.Take(_folder, LoadConfig(), code: false)));
    }

    [Fact]
    public void TouchedSourceBreaksIt()
    {
        Import();
        Touch(Asset("crate.mesh"));
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(["mesh/crate"], Exported(report));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    [Fact]
    public void TouchedMetaOrUnexportedSourceBreaksIt()
    {
        Import();
        Touch(Asset("piece.mesh"));
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Empty(report!.Exports);
        Assert.True(Holds());

        File.AppendAllText(Asset("piece.mesh.meta"), "\n");
        Assert.False(Holds());
    }

    [Fact]
    public void AddedSourceBreaksIt()
    {
        Import();
        WriteAsset("barrel.mesh", Box);
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(["mesh/barrel"], Exported(report));
        Assert.Contains("Barrel", File.ReadAllText(Generated));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    [Fact]
    public void RemovedSourceBreaksIt()
    {
        WriteAsset("barrel.mesh", Box);
        Import();
        File.Delete(Asset("barrel.mesh"));
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import());
        Assert.DoesNotContain("Barrel", File.ReadAllText(Generated));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    // What the importer wrote goes with its source; what something else put there stays.
    [Fact]
    public void ADeletedSourcesAssetIsDeletedAndNoOther()
    {
        string At(string name) => Path.Combine(Output, "mesh", name);
        WriteAsset("barrel.mesh", Box);
        WriteAsset("box.mesh", Box);
        Import();
        File.WriteAllText(At("stranger"), "not the importer's");
        File.Delete(Asset("barrel.mesh"));
        WriteAsset("box.mesh.meta", "[editor]\nexport = false\n");
        var said = new List<string>();
        var listener = Log.Listener;
        Log.Listener = (_, message) => said.Add(message);
        try { Import(); }
        finally { Log.Listener = listener; }
        Assert.Single(said, "Deleted 2 asset(s) that no source exports any more: mesh/barrel, mesh/box");
        Assert.Equal(["crate", "stranger"], Directory.GetFiles(Path.Combine(Output, "mesh")).Select(f => Path.GetFileName(f)).Order().ToArray());
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    // Not while a source folder is missing or its type is unknown, and nothing outside the output.
    [Fact]
    public void WhatMayStillHaveASourceIsNotDeleted()
    {
        var crate = Path.Combine(Output, "mesh", "crate");
        Import();
        ProjectImport.Run(_folder, LoadConfig(), null, new ImportOptions { Force = true });
        Assert.True(File.Exists(crate));

        Directory.Move(Path.Combine(_folder, "assets"), Path.Combine(_folder, "away"));
        Import();
        Assert.True(File.Exists(crate));
        Directory.Move(Path.Combine(_folder, "away"), Path.Combine(_folder, "assets"));

        File.AppendAllText(WrittenAssets.PathFor(Output), "../editor.cfg\nmesh/../../editor.cfg\nmesh\n\n");
        Import(force: true);
        Assert.True(File.Exists(crate) && File.Exists(Path.Combine(_folder, "editor.cfg")));
    }

    // A level that other code of the import made (its navigation's bake changed), its source untouched
    // since: the next import makes it again, once, and nothing but the level (LevelImportCode).
    [Fact]
    public void ALevelMadeByOtherCodeIsImportedAgain()
    {
        WriteAsset("yard.level", "version 1\nmesh crate asset=crate { position 0 0 0 }\n");
        Import();
        var level = Path.Combine(Output, "level", "yard");
        var made = File.ReadAllBytes(level);
        var old = (byte[])made.Clone();
        Assert.Equal(LevelImportCode.Hash, BitConverter.ToUInt16(made, 10));
        old[10] ^= 1;
        File.WriteAllBytes(level, old);
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(["level/yard"], Exported(report));
        Assert.Equal(made, File.ReadAllBytes(level));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    // A level's lighting file: baked, replaced by what can't be read, put back, taken away. Each
    // is imported once and the next import has nothing to do.
    [Fact]
    public void ALightingFileIsImportedOnceWhateverItHolds()
    {
        WriteAsset("crate.mesh.meta", "[mesh]\nambient_occlusion = false\n");
        WriteAsset("yard.level", "version 1\nmesh crate asset=crate { position 0 0 0 }\n");
        Import();
        string Level() => Path.Combine(Output, "level", "yard");
        bool HasLight() { using var stream = File.OpenRead(Level()); return Level3D.Read(stream, "yard").Baked != null; }
        Assert.False(HasLight());

        Assert.Equal(0, LevelBakeCommand.Run([Asset("yard.level"), "--draft"], _folder, LoadConfig(), CancellationToken.None));
        Assert.True(File.Exists(Asset("yard.lighting")) && !File.Exists(Asset("yard.lighting.tmp")));
        var good = File.ReadAllBytes(Asset("yard.lighting"));
        void Once(bool light)
        {
            Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
            Assert.Equal(["level/yard"], Exported(report));
            Assert.Equal(light, HasLight());
            Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
            Assert.False(File.Exists(Asset("yard.lighting.meta")));
        }
        Once(light: true);

        // Current, but a draft: --check fails, as for a stale one; a full bake passes.
        int Check() => LevelBakeCommand.Run(["--check", "--all"], _folder, LoadConfig(), CancellationToken.None);
        Assert.Equal(1, Check());
        Assert.Equal(0, LevelBakeCommand.Run([Asset("yard.level")], _folder, LoadConfig(), CancellationToken.None));
        Assert.Equal(0, Check());
        Once(light: true);
        File.WriteAllText(Asset("yard.lighting"), "version https://git-lfs.github.com/spec/v1\n");
        Once(light: false);
        File.WriteAllBytes(Asset("yard.lighting"), good);
        Once(light: true);
        good[^40] ^= 1;
        File.WriteAllBytes(Asset("yard.lighting"), good);
        Once(light: false);
        File.Delete(Asset("yard.lighting"));
        Once(light: false);
    }

    [Fact]
    public void RemovedOutputBreaksIt()
    {
        Import();
        File.Delete(Path.Combine(Output, "mesh", "crate"));
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(["mesh/crate"], Exported(report));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    // The atlas is no document's: gone, or older than a sprite it should hold, it is made again.
    [Fact]
    public void AMissingOrOlderAtlasIsMadeAgain()
    {
        const string Square = "version 1\npath {\n    fill \"#FFFFFF\"\n    contour {\n        a 0 0\n        a 0.5 0\n        a 0.5 0.5\n        a 0 0.5\n    }\n}\n";
        var atlas = Path.Combine(Output, "atlas", AtlasManager.GameAtlasName);
        WriteAsset("square.sprite", Square);
        Import();
        var made = File.ReadAllBytes(atlas);
        File.Delete(atlas);
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Empty(report!.Exports);
        Assert.Equal(made, File.ReadAllBytes(atlas));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());

        File.WriteAllBytes(atlas, new byte[made.Length]);
        File.SetLastWriteTimeUtc(atlas, DateTime.UtcNow.AddHours(-1));
        Import();
        Assert.Equal(made, File.ReadAllBytes(atlas));
    }

    [Fact]
    public void RemovedOrTouchedGeneratedFileBreaksIt()
    {
        Import();
        File.Delete(Generated);
        Assert.False(Holds());
        Assert.Equal(ProjectImport.Outcome.Imported, Import());
        Assert.True(File.Exists(Generated));
        Assert.True(Holds());

        Touch(Generated);
        Assert.False(Holds());
    }

    [Fact]
    public void ChangedConfigBreaksIt()
    {
        Import();
        File.AppendAllText(Path.Combine(_folder, "editor.cfg"), "\n[atlas]\nsize = 1024\n");
        Assert.False(Holds());
    }

    [Fact]
    public void CopiedProjectDoesNotHold()
    {
        Import();
        var copy = _folder + "_copy";
        try
        {
            foreach (var file in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(copy, Path.GetRelativePath(_folder, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
            }
            Assert.True(File.Exists(ImportStamp.PathFor(Path.Combine(copy, "out"))));
            Assert.False(ImportStamp.Holds(ImportStamp.PathFor(Path.Combine(copy, "out")), ImportStamp.Take(copy, LoadConfig())));
        }
        finally { try { Directory.Delete(copy, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void FailedExportWritesNoStamp()
    {
        Import();
        WriteAsset("broken.mesh", "version 1\nvertices {\n");
        Assert.Equal(ProjectImport.Outcome.ImportedWithFailures, Import(out var report));
        Assert.Equal(1, report!.ExportFailures);
        Assert.False(File.Exists(StampPath));
        Assert.NotEqual(ProjectImport.Outcome.UpToDate, Import());

        File.Delete(Asset("broken.mesh"));
        Assert.Equal(ProjectImport.Outcome.Imported, Import());
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    private sealed class HalfDocument : Document
    {
        public static bool Fails, Writes;

        public static void Register()
        {
            ImportStampTests.Register();
            DocumentDef<HalfDocument>.Register(new DocumentDef
            {
                Type = AssetType.FromString("HALF"), Name = "Half", Extensions = [".half"], Factory = _ => new HalfDocument(),
            });
        }

        public override void Export(string outputPath, PropertySet meta)
        {
            if (Fails && !Writes) throw new InvalidDataException("before it wrote");
            using var stream = File.Create(outputPath);
            stream.Write(new byte[12]);
            if (Fails) throw new InvalidDataException("in the middle");
            stream.Write(new byte[12]);
        }
    }

    // An export that fails in the middle leaves no asset that looks made; one that fails before it
    // wrote anything leaves the last good one. Either is tried again by the next import.
    [Fact]
    public void AFailedExportIsNotDone()
    {
        ImportReport Run()
        {
            ProjectImport.Run(_folder, LoadConfig(), HalfDocument.Register, new ImportOptions(), out var report);
            return report!;
        }
        var made = Path.Combine(Output, "half", "thing");
        WriteAsset("thing.half", "1");
        (HalfDocument.Fails, HalfDocument.Writes) = (false, true);
        Run();
        Assert.Equal(24, new FileInfo(made).Length);

        Touch(Asset("thing.half"));
        (HalfDocument.Fails, HalfDocument.Writes) = (true, false);
        var failed = Run();
        Assert.Equal((1, 1), (failed.ExportFailures, failed.StillStale));
        Assert.Equal(24, new FileInfo(made).Length);

        HalfDocument.Writes = true;
        failed = Run();
        Assert.Equal((1, 1), (failed.ExportFailures, failed.StillStale));
        Assert.False(File.Exists(made));

        HalfDocument.Fails = false;
        Assert.Contains("half/thing", Exported(Run()));
        Assert.Equal(24, new FileInfo(made).Length);
    }

    // A source dated in the future stays newer than its export: the full check would export it
    // again every time, so no stamp says otherwise.
    [Fact]
    public void SourceStillStaleAfterItsExportWritesNoStamp()
    {
        File.SetLastWriteTimeUtc(Asset("crate.mesh"), DateTime.UtcNow.AddHours(1));
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report));
        Assert.Equal(1, report!.StillStale);
        Assert.False(File.Exists(StampPath));
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out report));
        Assert.Equal(["mesh/crate"], Exported(report));
    }

    [Fact]
    public void ForceAndCleanImportInFull()
    {
        Import();
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out var report, force: true));
        Assert.Empty(report!.Exports);
        Assert.Equal(ProjectImport.Outcome.Imported, Import(out report, clean: true));
        Assert.Equal(["mesh/crate"], Exported(report));
        Assert.Equal(ProjectImport.Outcome.UpToDate, Import());
    }

    // Exported again shorter, an asset is as a fresh one: nothing of the longer is left behind it.
    [Fact]
    public void AShorterExportKeepsNothingOfTheLongerOne()
    {
        var data = Path.Combine(Output, "bin", "table");
        File.WriteAllBytes(Asset("table.bin"), new byte[100]);
        Import();
        var longer = new FileInfo(data).Length;
        Thread.Sleep(20);
        File.WriteAllBytes(Asset("table.bin"), new byte[10]);
        Import();
        Assert.Equal(longer - 90, new FileInfo(data).Length);
    }

    // The load imports nothing: the export imports the mesh it writes once, and the mesh that
    // isn't exported is never imported.
    [Fact]
    public void ImportsEachExportedMeshOnceAndAnUnexportedOneNotAtAll()
    {
        var before = MeshDocument.SourceImports;
        Import(out var report);
        Assert.Equal(["mesh/crate"], Exported(report));
        Assert.Equal(1, MeshDocument.SourceImports - before);

        before = MeshDocument.SourceImports;
        Import(out report, force: true);
        Assert.Empty(report!.Exports);
        Assert.Equal(0, MeshDocument.SourceImports - before);
        Assert.False(Project.DefersLoadImports);
    }
}
