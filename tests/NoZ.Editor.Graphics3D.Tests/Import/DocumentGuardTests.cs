//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A file another program writes while it is open here, for the types that can't put two edits
//  together (Document.cs "the file, which another program may write too"): nothing is lost and
//  nothing is silent. Changes come the way the watcher's do (Project.NotifyFilePulled, UpdateExports).
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(MeshSourceImportTests))]     // the project's documents are shared
public sealed class DocumentGuardTests : IDisposable
{
    private const string Extension = ".guardtest", FixedExtension = ".guardfixed";

    private class TextFile : Document
    {
        public string Text = "";
        public int Reads;
        public override bool CanSave => true;
        public override void Load() { Text = File.ReadAllText(Path); Reads++; }
        public override void Reload() => Load();
        public override void Save(StreamWriter writer) => writer.Write(Text);
        public void Edit(string text) { IncrementVersion(); Text = text; }
    }

    // A type that doesn't read its file again.
    private sealed class FixedFile : Document
    {
        public string Text = "";
        public override bool CanSave => true;
        public override void Load() => Text = File.ReadAllText(Path);
        public override void Save(StreamWriter writer) => writer.Write(Text);
        public void Edit(string text) { IncrementVersion(); Text = text; }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("noz_guard_").FullName;
    private readonly List<Document> _documents = [];

    public DocumentGuardTests()
    {
        DocumentNotes.Clear();
        Project.RegisterDef(new DocumentDef { Type = AssetType.FromString("GTST"), Name = "GuardTest", Extensions = [Extension], Factory = _ => new TextFile() });
        Project.RegisterDef(new DocumentDef { Type = AssetType.FromString("GFIX"), Name = "GuardFixed", Extensions = [FixedExtension], Factory = _ => new FixedFile() });
    }

    public void Dispose()
    {
        foreach (var document in _documents) Project.Remove(document);
        DocumentNotes.Clear();
        Directory.Delete(_folder, recursive: true);
    }

    private T Open<T>(string extension, string text) where T : Document
    {
        var path = Path.Combine(_folder, $"guard_{_documents.Count}{extension}");
        File.WriteAllText(path, text);
        var document = Project.Create(path)!;
        _documents.Add(document);
        document.LoadFromDisk();
        document.Loaded = true;
        document.ShouldExport = false;
        return (T)document;
    }

    // The other program's write, as the watcher brings it.
    private static void Theirs(Document document, string text)
    {
        File.WriteAllText(document.Path, text);
        Changed(document);
    }

    private static void Changed(Document document)
    {
        Project.NotifyFilePulled(document.Path);
        Project.UpdateExports();
    }

    private static void Save()
    {
        AssetManifest.IsModified = false;
        Project.SaveAll();
        Assert.Empty(Project.NotSaved);
    }

    private string[] Kept => [.. Directory.GetFiles(_folder, "*" + OutsideFile.Extension).Order(StringComparer.Ordinal)];
    private static DocumentNoteKind[] Notes => [.. DocumentNotes.Shown.Select(n => n.Kind)];

    [Fact]
    public void WithNothingUnsavedTheFileIsReadAgain()
    {
        var document = Open<TextFile>(Extension, "one");
        Theirs(document, "theirs");
        Assert.Equal("theirs", document.Text);
        document.Edit("mine");
        Save();
        Assert.Equal("mine", File.ReadAllText(document.Path));
        Assert.Empty(Kept);
        Assert.Empty(Notes);
    }

    [Fact]
    public void UnsavedEditsStayAndASaveKeepsTheOtherVersion()
    {
        var document = Open<TextFile>(Extension, "one");
        document.Edit("mine");
        Theirs(document, "theirs");
        Assert.Equal("mine", document.Text);
        Assert.True(document.IsModified);
        Assert.Equal([DocumentNoteKind.Waiting], Notes);

        Save();
        Assert.Equal("mine", File.ReadAllText(document.Path));
        Assert.Equal(document.Path + OutsideFile.Extension, Assert.Single(Kept).Replace('\\', '/'));
        Assert.Equal("theirs", File.ReadAllText(Kept[0]));
        Assert.Equal([DocumentNoteKind.Kept], Notes);
        Assert.Contains(Path.GetFileName(Kept[0]), DocumentNotes.Shown[0].Text);

        // Its own save, and nothing new after it.
        Changed(document);
        document.Edit("mine again");
        Save();
        Assert.Single(Kept);
    }

    // No reload has brought it: the watcher is late, or misses it.
    [Fact]
    public void ASaveLooksAtTheFileFirst()
    {
        var document = Open<TextFile>(Extension, "one");
        document.Edit("mine");
        File.WriteAllText(document.Path, "theirs");
        Save();
        Assert.Equal("theirs", File.ReadAllText(Assert.Single(Kept)));
    }

    // Changed after it was read and before the first edit here.
    [Fact]
    public void AChangeBeforeTheFirstEditCounts()
    {
        var document = Open<TextFile>(Extension, "one");
        File.WriteAllText(document.Path, "theirs");
        document.Edit("mine");
        Save();
        Assert.Equal("theirs", File.ReadAllText(Assert.Single(Kept)));
    }

    [Theory]
    [InlineData("one")]         // written again as it was
    [InlineData("mine")]        // just what is saved here
    public void NothingIsKeptWhenTheContentIsTheSame(string theirs)
    {
        var document = Open<TextFile>(Extension, "one");
        document.Edit("mine");
        File.WriteAllText(document.Path, theirs);
        File.SetLastWriteTimeUtc(document.Path, DateTime.UtcNow.AddMinutes(1));
        if (theirs == "one") Changed(document);
        Assert.Empty(Notes);
        Save();
        Assert.Empty(Kept);
        Assert.Empty(Notes);
    }

    // Written right after a save here, before that save's own change was handled: it isn't taken
    // for the save's.
    [Fact]
    public void AWriteRightAfterASaveIsRead()
    {
        var document = Open<TextFile>(Extension, "one");
        document.Edit("mine");
        Save();
        Assert.True(document.SilentExport);
        var reads = document.Reads;
        Theirs(document, "theirs");
        Assert.Equal("theirs", document.Text);
        document.Edit("mine");
        Save();
        Changed(document);
        Assert.Equal(reads + 1, document.Reads);        // the save itself isn't read
    }

    // A second version doesn't replace the first.
    [Fact]
    public void EveryOtherVersionIsKept()
    {
        var document = Open<TextFile>(Extension, "one");
        foreach (var theirs in new[] { "a", "b", "a" })
        {
            document.Edit("mine " + document.Version);
            Theirs(document, theirs);
            Save();
            Changed(document);
        }
        Assert.Equal(["a", "b"], Kept.Select(File.ReadAllText).Order());
    }

    [Fact]
    public void ATypeThatDoesNotReadAgainSaysSoAndKeepsIt()
    {
        var document = Open<FixedFile>(FixedExtension, "one");
        File.SetLastWriteTimeUtc(document.Path, DateTime.UtcNow.AddMinutes(1));
        Changed(document);
        Assert.Empty(Notes);
        Theirs(document, "theirs");
        Assert.Equal("one", document.Text);
        Assert.Equal([DocumentNoteKind.Waiting], Notes);
        document.Edit("mine");
        Save();
        Assert.Equal("theirs", File.ReadAllText(Assert.Single(Kept)));
    }

    [Fact]
    public void AKeptVersionIsNoSource()
    {
        Assert.Null(Project.ResolveDef("a" + Extension + OutsideFile.Extension));
        var document = Open<TextFile>(Extension, "one");
        var before = Project.Documents.Count();
        File.WriteAllText(document.Path + OutsideFile.Extension, "theirs");
        Project.NotifyFilePulled(document.Path + OutsideFile.Extension);
        Project.UpdateExports();
        Assert.Equal(before, Project.Documents.Count());
        Assert.Equal("one", document.Text);
    }

    [Fact]
    public void AFailedSaveIsShownUntilItWorks()
    {
        var document = Open<TextFile>(Extension, "one");
        document.Edit("mine");
        AssetManifest.IsModified = false;
        using (File.Open(document.Path, FileMode.Open, FileAccess.Read, FileShare.Read)) Project.SaveAll();
        Assert.Equal([DocumentNoteKind.Failed], Notes);
        Save();
        Assert.Empty(Notes);
        Assert.Equal("mine", File.ReadAllText(document.Path));
    }

    // Every type of the editor that can be saved either reads its file again or is known not to
    // (the note above): none has a Reload that does nothing.
    [Theory]
    [InlineData(typeof(PaletteDocument), true)]
    [InlineData(typeof(SceneDocument), true)]
    [InlineData(typeof(LevelDocument), true)]
    [InlineData(typeof(VectorSpriteDocument), true)]
    [InlineData(typeof(PixelDocument), true)]
    [InlineData(typeof(VfxDocument), false)]
    [InlineData(typeof(SoundDocument), false)]
    [InlineData(typeof(SkeletonDocument), false)]
    [InlineData(typeof(BundleDocument), false)]
    public void TypesThatReadAgain(Type type, bool reads) =>
        Assert.Equal(reads, type.GetMethod(nameof(Document.Reload), Type.EmptyTypes)!.DeclaringType != typeof(Document));
}
