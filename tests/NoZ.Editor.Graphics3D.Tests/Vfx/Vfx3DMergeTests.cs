//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .vfx3d put together (Vfx3DMerge), and an open effect whose file another
//  program writes (MergedDocument): reload, save, undo.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(MeshSourceImportTests))]     // the project's documents are shared
public sealed class Vfx3DMergeTests : IDisposable
{
    private const string Base = """
        // A spark burst.
        previewRadius 2

        emitter "sparks" {
            duration 1        // short
            startSpeed 4 .. 6
            startSize 0.1
            emission {
                rateOverTime 0
                burst { time 0; count 30 }
                burst { time 0.5; count 10 }
            }
            shape { shapeType cone; angle 25 }
            subEmitters {
                death "smoke" { inherit color }
            }
        }

        // What is left of it.
        emitter "smoke" {
            duration 2
            startSize 0.5
            emission { rateOverTime 12 }
        }

        """;

    private static string Edit(params (string From, string To)[] edits)
    {
        var text = Base.Replace("\r\n", "\n");
        foreach (var (from, to) in edits)
        {
            Assert.Contains(from, text);
            text = text.Replace(from, to);
        }
        return text;
    }

    private static string Says(string text)
    {
        var errors = new List<Vfx3DDiagnostic>();
        var source = Vfx3DSource.Parse(text, errors);
        Assert.Empty(errors);
        return source.ToText();
    }

    // Both ways round it says `wanted`; the clashes are of the first.
    private static List<string> Check(string mine, string theirs, string wanted, string? turned = null)
    {
        var result = Vfx3DMerge.Merge(Edit(), mine, theirs);
        Assert.Equal("", result.Why);
        Assert.Equal(Says(wanted), Says(result.Text!));
        var other = Vfx3DMerge.Merge(Edit(), theirs, mine);
        Assert.Equal(Says(turned ?? wanted), Says(other.Text!));
        return result.Clashes;
    }

    [Fact]
    public void WhatEitherSideChangedIsThere()
    {
        (string, string)[] mine = [("startSpeed 4 .. 6", "startSpeed 8"), ("time 0.5; count 10", "time 0.5; count 11"), ("angle 25", "angle 40")];
        (string, string)[] theirs = [("duration 1 ", "duration 3 "), ("count 30", "count 60"), ("shapeType cone", "shapeType sphere"), ("rateOverTime 12", "rateOverTime 20")];
        Assert.Empty(Check(Edit(mine), Edit(theirs), Edit([.. mine, .. theirs])));
    }

    [Fact]
    public void TheTextOfBothStays()
    {
        var mine = Edit(("startSpeed 4 .. 6", "startSpeed 8     // faster"));
        var theirs = Edit(("// A spark burst.", "// A spark burst, brighter."), ("    startSize 0.5\n", "    startSize 0.5\n    startColor 1 0.5 0   // glow\n"));
        var text = Vfx3DMerge.Merge(Edit(), mine, theirs).Text!;
        Assert.Equal(Edit(("startSpeed 4 .. 6", "startSpeed 8     // faster"), ("// A spark burst.", "// A spark burst, brighter."),
            ("    startSize 0.5\n", "    startSize 0.5\n    startColor 1 0.5 0   // glow\n")), text);
    }

    [Fact]
    public void OneSideOnlyIsThatText()
    {
        var other = Edit(("startSize 0.1", "startSize 0.2   // big"));
        Assert.Equal(other, Vfx3DMerge.Merge(Edit(), other, Edit()).Text);
        Assert.Equal(other, Vfx3DMerge.Merge(Edit(), Edit(), other).Text);
        Assert.Equal(other, Vfx3DMerge.Merge(Edit(), other, other).Text);
    }

    [Fact]
    public void LineEndingsAreTheFiles()
    {
        var theirs = Edit(("duration 2", "duration 4")).Replace("\n", "\r\n");
        var text = Vfx3DMerge.Merge(Edit(), Edit(("angle 25", "angle 40")), theirs).Text!;
        Assert.Equal(Edit(("angle 25", "angle 40"), ("duration 2", "duration 4")).Replace("\n", "\r\n"), text);
    }

    [Fact]
    public void AValueBothChangedIsMineAndNamed()
    {
        var clashes = Check(Edit(("startSize 0.1", "startSize 0.2")), Edit(("startSize 0.1", "startSize 0.3"), ("angle 25", "angle 30")),
            Edit(("startSize 0.1", "startSize 0.2"), ("angle 25", "angle 30")), Edit(("startSize 0.1", "startSize 0.3"), ("angle 25", "angle 30")));
        Assert.Equal(["emitter \"sparks\" startSize: `0.2` is mine, `0.3` theirs"], clashes);
    }

    [Fact]
    public void AddedAndTakenAway()
    {
        const string Smoke = "// What is left of it.\nemitter \"smoke\" {";
        var mine = Edit((Smoke, "emitter \"flash\" { duration 0.1 }\n\n" + Smoke), ("        burst { time 0.5; count 10 }\n", ""));
        var theirs = Edit(("    duration 2\n", "    duration 2\n    sizeOverLifetime { size 2 }\n"), ("    shape { shapeType cone; angle 25 }\n", ""));
        Assert.Empty(Check(mine, theirs, Edit((Smoke, "emitter \"flash\" { duration 0.1 }\n\n" + Smoke), ("        burst { time 0.5; count 10 }\n", ""),
            ("    duration 2\n", "    duration 2\n    sizeOverLifetime { size 2 }\n"), ("    shape { shapeType cone; angle 25 }\n", ""))));
    }

    [Fact]
    public void TakenAwayHereAndChangedThere()
    {
        var gone = Edit(("    shape { shapeType cone; angle 25 }\n", ""));
        var changed = Edit(("angle 25", "angle 30"));
        Assert.Equal(["emitter \"sparks\" shape: mine took it away, theirs changed it"], Check(gone, changed, gone, changed));
    }

    [Fact]
    public void ARenamedEmitterKeepsTheOthersEditsAndItsLine()
    {
        var mine = Edit(("\"smoke\"", "\"haze\""));                     // the emitter and the line that names it
        var theirs = Edit(("rateOverTime 12", "rateOverTime 20"), ("inherit color", "inherit color size"));
        Assert.Empty(Check(mine, theirs, Edit(("\"smoke\"", "\"haze\""), ("rateOverTime 12", "rateOverTime 20"), ("inherit color", "inherit color size"))));
    }

    [Fact]
    public void TwoNewEmittersOfOneNameBothStay()
    {
        var mine = Edit() + "\nemitter \"flash\" {\n    duration 0.1\n    startSize 2\n}\n";
        var theirs = Edit() + "\nemitter \"flash\" {\n    duration 7\n    startSpeed 9\n}\n";
        var result = Vfx3DMerge.Merge(Edit(), mine, theirs);
        var names = Vfx3DSource.Parse(result.Text!).Emitters.Select(e => e.Name).ToList();
        Assert.Equal(4, names.Count);
        Assert.Contains("flash", names);
        Assert.Contains("flash_2", names);
        Assert.Equal(["emitter \"flash\": both added one; theirs is now \"flash_2\""], result.Clashes);
    }

    [Fact]
    public void AnEmitterTakenAwayGoesWithTheLineThatNamesIt()
    {
        var at = Edit().IndexOf("// What is left", StringComparison.Ordinal);
        const string Line = "    subEmitters {\n        death \"smoke\" { inherit color }\n    }\n";
        var mine = Edit()[..at].Replace(Line, "");
        var result = Vfx3DMerge.Merge(Edit(), mine, Edit(("inherit color", "inherit color size"), ("angle 25", "angle 30")));
        Assert.Equal("", result.Why);
        Assert.Equal(Says(mine.Replace("angle 25", "angle 30")), Says(result.Text!));
        Assert.NotEmpty(result.Clashes);
    }

    [Fact]
    public void ATextWithErrorsIsRefused()
    {
        var result = Vfx3DMerge.Merge(Edit(), Edit(("angle 25", "angle 30")), Edit(("duration 2", "durasion 2")));
        Assert.Null(result.Text);
        Assert.Contains("durasion", result.Why);
    }

    // Many random edits on both sides: what each alone changed is there.
    [Fact]
    public void ManyEditsOnBothSides()
    {
        (string From, string To)[] edits =
        [
            ("previewRadius 2", "previewRadius 3"), ("duration 1 ", "duration 3 "), ("startSpeed 4 .. 6", "startSpeed 1 .. 2"), ("startSize 0.1", "startSize 0.4"),
            ("rateOverTime 0", "rateOverTime 5"), ("time 0; count 30", "time 0; count 31"), ("time 0.5; count 10", "time 0.7; count 10"), ("shapeType cone; angle 25", "shapeType cone; angle 26"),
            ("inherit color", "inherit color size"), ("duration 2", "duration 9"), ("startSize 0.5", "startSize 0.6; startDelay 1"), ("rateOverTime 12", "rateOverTime 13"),
        ];
        var random = new Random(5);
        for (var round = 0; round < 150; round++)
        {
            var side = edits.Select(_ => random.Next(3)).ToArray();
            var mine = edits.Where((_, i) => side[i] == 0).ToArray();
            var theirs = edits.Where((_, i) => side[i] == 1).ToArray();
            Assert.Empty(Check(Edit(mine), Edit(theirs), Edit([.. mine, .. theirs])));
        }
    }

    // ---- an open effect ----

    private readonly string _folder = Directory.CreateTempSubdirectory("noz_vfxmerge_").FullName;
    private readonly Vfx3DDocument _document;

    public Vfx3DMergeTests()
    {
        DocumentNotes.Clear();
        Undo.Clear();
        Vfx3DDocument.RegisterDef();
        var path = Path.Combine(_folder, "merge_effect.vfx3d");
        File.WriteAllText(path, Edit());
        _document = (Vfx3DDocument)Project.Create(path)!;
        _document.LoadFromDisk();
        _document.Loaded = true;
        _document.ShouldExport = false;
    }

    public void Dispose()
    {
        Undo.Clear();
        Project.Remove(_document);
        DocumentNotes.Clear();
        Directory.Delete(_folder, recursive: true);
    }

    // Another program's write, of another time than the file read before: within one tick of the clock, and as long,
    // it is taken for that one.
    private void Write(string text)
    {
        var later = File.GetLastWriteTimeUtc(_document.Path).AddSeconds(1);
        File.WriteAllText(_document.Path, text);
        File.SetLastWriteTimeUtc(_document.Path, later);
    }

    private void Theirs(params (string, string)[] edits)
    {
        Write(Edit(edits));
        Changed();
    }

    private void Changed()
    {
        Project.NotifyFilePulled(_document.Path);
        Project.UpdateExports();
    }

    private static void Save()
    {
        AssetManifest.IsModified = false;
        Project.SaveAll();
        Assert.Empty(Project.NotSaved);
    }

    private string[] Kept => Directory.GetFiles(_folder, "*" + OutsideFile.Extension);

    [Fact]
    public void AnOpenEffectTakesTheChangeInAndKeepsItsEdits()
    {
        _document.Edit(Edit(("angle 25", "angle 40")));
        Theirs(("duration 2", "duration 4"));
        Assert.Equal(Edit(("angle 25", "angle 40"), ("duration 2", "duration 4")), _document.Text);
        Assert.True(_document.IsModified);
        Assert.Equal([DocumentNoteKind.Merged], DocumentNotes.Shown.Select(n => n.Kind));

        // Undo: what was done here goes, theirs stays. Redo: both again.
        Assert.True(Undo.DoUndo());
        Assert.Equal(Edit(("duration 2", "duration 4")), _document.Text);
        Assert.True(Undo.DoRedo());
        Assert.Equal(Edit(("angle 25", "angle 40"), ("duration 2", "duration 4")), _document.Text);

        Save();
        Assert.Equal(_document.Text, File.ReadAllText(_document.Path));
        Assert.Empty(Kept);
    }

    [Fact]
    public void ASaveTakesInWhatNoReloadBrought()
    {
        _document.Edit(Edit(("angle 25", "angle 40"), ("startSize 0.1", "startSize 0.2")));
        Write(Edit(("duration 2", "duration 4"), ("startSize 0.1", "startSize 0.3")));
        Save();
        Assert.Equal(Edit(("angle 25", "angle 40"), ("startSize 0.1", "startSize 0.2"), ("duration 2", "duration 4")), File.ReadAllText(_document.Path));
        Assert.Empty(Kept);
        Assert.Contains(DocumentNotes.Shown, n => n.Kind == DocumentNoteKind.Clash && n.Text.Contains("startSize"));
    }

    [Fact]
    public void ABrokenFileIsKeptBesideASave()
    {
        _document.Edit(Edit(("angle 25", "angle 40")));
        Theirs(("duration 2", "durasion 4"));
        Assert.Equal(Edit(("angle 25", "angle 40")), _document.Text);
        Assert.Equal([DocumentNoteKind.Waiting], DocumentNotes.Shown.Select(n => n.Kind));
        Save();
        Assert.Equal(Edit(("angle 25", "angle 40")), File.ReadAllText(_document.Path));
        Assert.Equal(Edit(("duration 2", "durasion 4")), File.ReadAllText(Assert.Single(Kept)));
    }

    [Fact]
    public void ADragIsNotDisturbed()
    {
        var held = true;
        _document.InHand = () => held;
        _document.Edit(Edit(("angle 25", "angle 40")));
        Theirs(("duration 2", "duration 4"));
        Assert.Equal(Edit(("angle 25", "angle 40")), _document.Text);
        _document.TakeWaitingReload();
        Assert.Equal(Edit(("angle 25", "angle 40")), _document.Text);
        held = false;
        _document.TakeWaitingReload();
        Assert.Equal(Edit(("angle 25", "angle 40"), ("duration 2", "duration 4")), _document.Text);
    }

    // The step was made before the file was read again with nothing unsaved.
    [Fact]
    public void AnOldStepHasTheFilesChangeToo()
    {
        _document.Edit(Edit(("angle 25", "angle 40")));
        Save();
        Changed();
        Theirs(("angle 25", "angle 40"), ("duration 2", "duration 4"));
        Assert.False(_document.IsModified);
        Assert.True(Undo.DoUndo());
        Assert.Equal(Edit(("duration 2", "duration 4")), _document.Text);
    }
}
