//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two at one clip: the document whose clips' .anim files another program writes while they are
//  edited here (MeshDocument.Clips.cs). The merge itself: AnimMergeTests.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class AnimMergeDocumentTests : IDisposable
{
    private readonly string _path = RigTests.WriteFixture();
    private readonly Func<string, MeshPalette?>? _palettes = MeshDocument.Palettes;
    private readonly SkinnedMeshDocument _document;
    private string Wave => Path.Combine(Path.GetDirectoryName(_path)!, "anims", "wave.anim");

    public AnimMergeDocumentTests()
    {
        MeshDocument.Palettes = _ => RigTests.Palette;
        Write(With(File.ReadAllText(Wave), e => e.WithKey("arm", AnimChannel.Rotation, 2, new Vector3(0, 0, 10))));
        _document = new SkinnedMeshDocument { Path = _path, Name = "rig" };
        _document.Load();
        Assert.Null(_document.SourceError);
    }

    public void Dispose()
    {
        _document.Dispose();
        MeshDocument.Palettes = _palettes;
    }

    private void Write(string text) => File.WriteAllText(Wave, text);
    private static string With(string text, Func<AnimEdits, AnimEdits> change) => AnimFile.WithEdits(text, change(AnimFile.Parse(text, "").Edits));
    private void Theirs(Func<AnimEdits, AnimEdits> change) => Write(With(File.ReadAllText(Wave), change));
    private AnimEdits Saved => AnimFile.Load(Wave).Edits;
    private AnimEdits Shown => _document.ClipEdits("wave") ?? Saved;

    // As the editor's CommitEdits: a snapshot, then the change.
    private SkinnedMeshDocument Step(Func<AnimEdits, AnimEdits> change)
    {
        var snapshot = Snapshot();
        _document.IncrementVersion();
        _document.SetClipEdits("wave", change(Shown));
        return snapshot;
    }

    private SkinnedMeshDocument Snapshot()
    {
        var snapshot = new SkinnedMeshDocument();
        snapshot.Clone(_document);
        return snapshot;
    }

    private static AnimEdits Key(AnimEdits edits, string bone, int frame, float z) => edits.WithKey(bone, AnimChannel.Rotation, frame, new Vector3(0, 0, z));
    private static float? Z(AnimEdits edits, string bone, int frame) => edits.Key(bone, AnimChannel.Rotation, frame)?.Value.Z;

    [Fact]
    public void ASaveKeepsTheKeysAnotherProgramWrote()
    {
        Step(e => Key(e, "arm", 6, 20));
        Theirs(e => Key(Key(e, "arm", 4, 30), "spine", 6, 40));
        _document.Save();
        Assert.Equal(20, Z(Saved, "arm", 6));
        Assert.Equal(30, Z(Saved, "arm", 4));
        Assert.Equal(40, Z(Saved, "spine", 6));
        Assert.Equal(10, Z(Saved, "arm", 2));
    }

    // It couldn't be saved and the editor ends: the clip's file as a save would write it, and
    // nothing written.
    [Fact]
    public void WhatIsKeptOfAnUnsavedClipIsItsFile()
    {
        var was = File.ReadAllText(Wave);
        Step(e => Key(e, "arm", 6, 20));
        var kept = _document.UnsavedFiles().Single(f => f.Path.EndsWith(".anim", StringComparison.Ordinal));
        Assert.DoesNotContain(_document.UnsavedFiles(), f => f.Path.EndsWith(".mesh", StringComparison.Ordinal));
        Assert.Equal(was, File.ReadAllText(Wave));
        _document.Save();
        Assert.Equal(File.ReadAllBytes(Wave), kept.Bytes);
    }

    // Saved here, then written by the other program: a later save of anything else must not put
    // the edits of the first save back.
    [Fact]
    public void ALaterSaveDoesNotPutTheOldKeysBack()
    {
        Step(e => Key(e, "arm", 6, 20));
        _document.Save();
        Theirs(e => Key(e, "arm", 6, 50));
        _document.IncrementVersion();
        _document.Save();
        Assert.Equal(50, Z(Saved, "arm", 6));
    }

    private void Changed() => _document.OnSourceDependencyChanged(Wave);

    [Fact]
    public void AKeyBothChangedIsTheEditorsAndWhatIsUnsavedStaysSo()
    {
        Step(e => Key(e, "arm", 6, 20));
        Theirs(e => Key(Key(e, "arm", 6, 50), "arm", 4, 30));
        var log = new List<string>();
        var listener = Log.Listener;
        Log.Listener = (_, message) => { lock (log) log.Add(message); };
        try { Changed(); }
        finally { Log.Listener = listener; }
        lock (log) Assert.Contains("rig: clip wave: arm edited rotation key at frame 6: 0 0 20 is mine, 0 0 50 theirs", log);
        Assert.True(_document.IsModified);
        Assert.Equal(20, Z(Shown, "arm", 6));
        Assert.Equal(30, Z(Shown, "arm", 4));
        Assert.Equal(50, Z(Saved, "arm", 6));
        Assert.Equal("", _document.OutsideNote);
        _document.Save();
        Assert.Equal(20, Z(Saved, "arm", 6));
        Assert.Equal(30, Z(Saved, "arm", 4));
        Assert.False(File.Exists(Wave + OutsideFile.Extension));
    }

    [Fact]
    public void WhatOneSideTookAwayGoes()
    {
        Step(e => e.WithoutKey("arm", 2));
        Theirs(e => Key(e, "spine", 4, 30));
        _document.Save();
        Assert.Null(Z(Saved, "arm", 2));
        Theirs(e => e.WithoutKey("spine", 4));
        Changed();
        Step(e => Key(e, "arm", 6, 20));
        _document.Save();
        Assert.Null(Z(Saved, "spine", 4));
        Assert.Equal(1, Saved.KeyCount);
    }

    // The header and the clip's own keys: theirs, but for what was set here; not a byte more.
    [Fact]
    public void TheRestOfTheFileIsTheirs()
    {
        _document.SetClipLoop("wave", true);
        _document.SetClipDirection("wave", AnimDirection.Back);
        Step(e => Key(e, "arm", 6, 20));
        var theirs = "// made again\n" + AnimFile.WithRootSpeed(File.ReadAllText(Wave).ReplaceLineEndings("\n"), 1.5f) + "";
        theirs = theirs.Replace("edits {", "bone spine {\n    r 0 0 0 7\n}\nedits {");
        Write(theirs);
        _document.Save();
        var expected = With(AnimFile.WithDirection(AnimFile.WithLoop(theirs, true), AnimDirection.Back), e => Key(e, "arm", 6, 20));
        Assert.Equal(expected, File.ReadAllText(Wave));
        Assert.Empty(_document.ChangedClipFiles());
    }

    [Fact]
    public void AnUndoTakesBackWhatWasDoneHereOnly()
    {
        var first = Step(e => Key(e, "arm", 6, 20));
        Theirs(e => Key(e, "arm", 4, 30));
        Changed();
        var second = Step(e => Key(e, "arm", 8, 40));
        Theirs(e => Key(e, "spine", 4, 50));
        Changed();
        var after = Snapshot();

        _document.Clone(second);
        Assert.Equal((20f, 30f, null, 50f), Four());
        _document.Clone(first);
        Assert.Equal((null, 30f, null, 50f), Four());
        Assert.Empty(_document.ChangedClipFiles());
        _document.Clone(after);
        Assert.Equal((20f, 30f, 40f, 50f), Four());
    }

    private (float?, float?, float?, float?) Four() => (Z(Shown, "arm", 6), Z(Shown, "arm", 4), Z(Shown, "arm", 8), Z(Shown, "spine", 4));

    // The save put the two together: the step before the first edit has the file's keys, not mine.
    [Fact]
    public void AnUndoAfterTheSaveKeepsTheirsAndASaveWritesIt()
    {
        var first = Step(e => Key(e, "arm", 6, 20));
        var after = default(SkinnedMeshDocument);
        Theirs(e => Key(e, "arm", 4, 30));
        _document.Save();
        after = Snapshot();
        _document.Clone(first);
        Assert.Equal((null, 30f, null, null), Four());
        _document.Save();
        Assert.Null(Z(Saved, "arm", 6));
        Assert.Equal(30, Z(Saved, "arm", 4));
        _document.Clone(after);
        Assert.Equal((20f, 30f, null, null), Four());
        // Changed again by the other program after all that.
        Theirs(e => Key(e, "spine", 4, 50));
        Changed();
        _document.Clone(first);
        Assert.Equal((null, 30f, null, 50f), Four());
    }

    // Nothing unsaved: the file is taken as it is, the keys saved from here too.
    [Fact]
    public void WithNothingUnsavedTheFileIsTaken()
    {
        Step(e => Key(e, "arm", 6, 20));
        _document.Save();
        Theirs(e => Key(e.WithoutKey("arm", 2), "arm", 6, 50));
        Changed();
        Assert.Equal(50, Z(Shown, "arm", 6));
        Assert.Null(Z(Shown, "arm", 2));
        Assert.Empty(_document.ChangedClipFiles());
        Assert.False(_document.IsModified);
    }

    // The mesh written too, with nothing unsaved: the clip's edits go on from the file.
    [Fact]
    public void TheMeshReadAgainLosesNoStep()
    {
        var first = Step(e => Key(e, "arm", 6, 20));
        _document.Save();
        Theirs(e => Key(e, "arm", 4, 30));
        File.SetLastWriteTimeUtc(_path, File.GetLastWriteTimeUtc(_path).AddSeconds(1));
        _document.Reload();
        Assert.Equal((20f, 30f, null, null), Four());
        _document.Clone(first);
        Assert.Equal((null, 30f, null, null), Four());
    }

    // The pose read the clip before the other program wrote it, and the first edit is made from that.
    [Fact]
    public void AnEditOfAnOlderReadingTakesNothingAway()
    {
        var read = AnimFile.Load(Wave);
        Theirs(e => Key(e, "arm", 4, 30));
        _document.IncrementVersion();
        _document.SetClipEdits("wave", Key(read.Edits, "arm", 6, 20), read);
        Assert.Equal((20f, 30f, null, null), Four());
        _document.Save();
        Assert.Equal(30, Z(Saved, "arm", 4));
    }

    [Fact]
    public void AFileThatDoesNotReadIsKeptBesideTheSave()
    {
        Step(e => Key(e, "arm", 6, 20));
        var broken = File.ReadAllText(Wave)[..40] + " end=";
        Write(broken);
        Changed();
        Assert.Contains("wave", _document.OutsideNote);
        Assert.Equal(20, Z(_document.ClipEdits("wave")!, "arm", 6));
        _document.Save();
        Assert.Equal(20, Z(Saved, "arm", 6));
        Assert.Equal(10, Z(Saved, "arm", 2));
        Assert.Equal(broken, File.ReadAllText(Wave + OutsideFile.Extension));
        Assert.Equal("", _document.OutsideNote);
    }

    // Half written, then whole: put together as if it had come at once.
    [Fact]
    public void ABrokenFileMadeWholeIsTakenIn()
    {
        Step(e => Key(e, "arm", 6, 20));
        var whole = With(File.ReadAllText(Wave), e => Key(e, "arm", 4, 30));
        Write("version 1\nanim fps=");
        Changed();
        Write(whole);
        Changed();
        Assert.Equal("", _document.OutsideNote);
        Assert.Equal((20f, 30f, null, null), Four());
    }

    [Fact]
    public void AFileTakenAwayIsWrittenAgainWhenItWasEdited()
    {
        var before = File.ReadAllText(Wave);
        Step(e => Key(e, "arm", 6, 20));
        File.Delete(Wave);
        _document.Save();
        Assert.Equal(With(before, e => Key(e, "arm", 6, 20)), File.ReadAllText(Wave));
    }

    [Fact]
    public void TheFileWaitsForADragToEnd()
    {
        var dragging = true;
        _document.InHand = () => dragging;
        Step(e => Key(e, "arm", 6, 20));
        Theirs(e => Key(e, "arm", 4, 30));
        Changed();
        _document.TakeWaitingReload();
        Assert.Null(Z(Shown, "arm", 4));
        dragging = false;
        _document.TakeWaitingReload();
        Assert.Equal((20f, 30f, null, null), Four());
    }
}
