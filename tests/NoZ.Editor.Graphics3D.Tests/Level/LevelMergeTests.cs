//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .level put together (LevelMerge), and an open level whose file another
//  program writes (MergedDocument): reload, save, undo.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(MeshSourceImportTests))]     // the project's documents are shared
public sealed class LevelMergeTests : IDisposable
{
    private const string Base = """
        version 1
        environment {
            fog_start 22
            sun_intensity 1.05
        }
        group kit {
            mesh wall_1 asset=wall_4 { position 2 0 -16; yaw 90 }
            mesh wall_2 asset=wall_4 { position 4 0 -16; yaw 90 }
            mesh rubble asset=rubble_a collide=#false { position -19.2 2.5 11.3; yaw 20; scale 1.5 }
        }
        group far {
            mesh rock asset=rock { position 50 0 0 }
        }
        entity barrel_1 asset=barrel { position 3 0 -3; props fuse_ms=1500 }
        marker room type=cube { position 0 5 0; size 20 5 21; props enemies=32 mix=guard }
        light lamp_1 { position -7.5 2.2 -19.5; color 1 0.72 0.42; radius 6 }

        """;

    private static string Edit(params (string From, string To)[] edits)
    {
        var text = Base.Replace("\r\n", "\n");
        foreach (var (from, to) in edits)
        {
            Assert.Contains(from, text);
            text = text.Replace(from, to);
        }
        return LevelFile.Parse(text, "test.level").Write();
    }

    // Both ways round it is `wanted`; the clashes are of the first.
    private static List<string> Check(string mine, string theirs, string wanted, string? turned = null)
    {
        var result = LevelMerge.Merge(Edit(), mine, theirs, "test.level");
        Assert.Equal(wanted, result.Text);
        Assert.Equal(turned ?? wanted, LevelMerge.Merge(Edit(), theirs, mine, "test.level").Text);
        return result.Clashes;
    }

    [Fact]
    public void WhatEitherSideChangedIsThere()
    {
        // The same objects too: one moves what the other turns.
        (string, string)[] mine = [("position 2 0 -16", "position 2 1 -16"), ("fog_start 22", "fog_start 30"), ("enemies=32", "enemies=40"), ("scale 1.5", "scale 2")];
        (string, string)[] theirs = [("sun_intensity 1.05", "sun_intensity 2"), ("radius 6", "radius 9"), ("mix=guard", "mix=digger"), ("yaw 20", "yaw 45"), ("collide=#false ", "")];
        Assert.Empty(Check(Edit(mine), Edit(theirs), Edit([.. mine, .. theirs])));
    }

    [Fact]
    public void AValueBothChangedIsMineAndNamed()
    {
        var clashes = Check(Edit(("position 3 0 -3", "position 4 0 -3")), Edit(("position 3 0 -3", "position 5 0 -3"), ("fuse_ms=1500", "fuse_ms=900")),
            Edit(("position 3 0 -3", "position 4 0 -3"), ("fuse_ms=1500", "fuse_ms=900")), Edit(("position 3 0 -3", "position 5 0 -3"), ("fuse_ms=1500", "fuse_ms=900")));
        Assert.Equal(["barrel_1 position: `4 0 -3` is mine, `5 0 -3` theirs"], clashes);
    }

    [Fact]
    public void AddedAndTakenAway()
    {
        const string Wall2 = "    mesh wall_2 asset=wall_4 { position 4 0 -16; yaw 90 }\n", Rock = "    mesh rock asset=rock { position 50 0 0 }\n";
        (string, string)[] mine = [(Wall2, Wall2 + "    mesh wall_3 asset=wall_4 { position 6 0 -16; yaw 90 }\n"), ("entity barrel_1 asset=barrel { position 3 0 -3; props fuse_ms=1500 }\n", "")];
        (string, string)[] theirs = [(Rock, Rock + "    mesh rock_2 asset=rock { position 55 0 0 }\n"), ("    fog_start 22\n", "    fog_start 22\n    ambient_up 0.5\n")];
        Assert.Empty(Check(Edit(mine), Edit(theirs), Edit([.. mine, .. theirs])));
    }

    [Fact]
    public void TakenAwayHereAndChangedThere()
    {
        var gone = Edit(("entity barrel_1 asset=barrel { position 3 0 -3; props fuse_ms=1500 }\n", ""));
        var changed = Edit(("fuse_ms=1500", "fuse_ms=900"));
        Assert.Equal(["barrel_1: mine took it away, theirs changed it"], Check(gone, changed, gone, changed));
    }

    [Fact]
    public void ARenamedObjectKeepsTheOthersEdits()
    {
        (string, string)[] mine = [("wall_1 ", "gate "), ("group far", "group rocks")];
        (string, string)[] theirs = [("position 2 0 -16; yaw 90", "position 2 0 -16; yaw 180"), ("position 50 0 0", "position 51 0 0")];
        Assert.Empty(Check(Edit(mine), Edit(theirs), Edit([.. mine, .. theirs])));
    }

    [Fact]
    public void TwoNewObjectsOfOneNameBothStay()
    {
        const string Lamp = "light lamp_1 {";
        var mine = Edit((Lamp, "entity crate asset=crate { position 1 0 1 }\n" + Lamp));
        var theirs = Edit((Lamp, "entity crate asset=crate { position 9 0 9 }\n" + Lamp));
        var result = LevelMerge.Merge(Edit(), mine, theirs, "test.level");
        var level = LevelFile.Parse(result.Text!, "test.level");
        Assert.Equal(new Vector3(1, 0, 1), level.Find("crate")!.Position);
        Assert.Equal(new Vector3(9, 0, 9), level.Find("crate_2")!.Position);
        Assert.Equal(["crate: both added one; theirs is now crate_2"], result.Clashes);
        Assert.Equal(mine, LevelMerge.Merge(Edit(), mine, mine, "test.level").Text);       // the same one added by both
    }

    [Fact]
    public void AnObjectMovesBetweenGroupsWithTheOthersEdit()
    {
        const string Rubble = "    mesh rubble asset=rubble_a collide=#false { position -19.2 2.5 11.3; yaw 20; scale 1.5 }\n", Rock = "    mesh rock asset=rock { position 50 0 0 }\n";
        Assert.Empty(Check(Edit((Rubble, ""), (Rock, Rock + Rubble)), Edit(("scale 1.5", "scale 3")),
            Edit((Rubble, ""), (Rock, Rock + Rubble.Replace("scale 1.5", "scale 3")))));
    }

    // The group goes, what the other put into it stays.
    [Fact]
    public void WhatWasPutIntoAGroupThatIsGoneStays()
    {
        const string Far = "group far {\n    mesh rock asset=rock { position 50 0 0 }\n}\n", Rock = "    mesh rock asset=rock { position 50 0 0 }\n";
        var result = LevelMerge.Merge(Edit(), Edit((Far, "")), Edit((Rock, Rock + "    mesh cliff asset=cliff { position 60 0 0 }\n")), "test.level");
        var level = LevelFile.Parse(result.Text!, "test.level");
        Assert.Null(level.Find("far"));
        Assert.Null(level.Find("rock"));
        Assert.Contains(level.Objects, o => o.Name == "cliff");
    }

    // Each moved one of the two groups into the other.
    [Fact]
    public void NoGroupEndsInsideItself()
    {
        static string Into(string group, string other)
        {
            var level = LevelFile.Parse(Edit(), "test.level");
            var moved = level.Find(group)!;
            level.Objects.Remove(moved);
            level.Find(other)!.Children!.Add(moved);
            return level.Write();
        }
        var result = LevelMerge.Merge(Edit(), Into("kit", "far"), Into("far", "kit"), "test.level");
        var merged = LevelFile.Parse(result.Text!, "test.level");
        Assert.Equal(LevelFile.Parse(Edit(), "test.level").All.Select(o => o.Name).Order(), merged.All.Select(o => o.Name).Order());
        Assert.Contains(merged.Find("far")!.Children!, o => o.Name == "kit");
    }

    [Fact]
    public void ATextThatDoesNotReadIsRefused()
    {
        var result = LevelMerge.Merge(Edit(), Edit(), Edit() + "group {", "test.level");
        Assert.Null(result.Text);
        Assert.NotEqual("", result.Why);
    }

    // Many random edits of a big level on both sides, one side an object: all of them are there.
    [Fact]
    public void ManyEditsOfABigLevel()
    {
        var random = new Random(3);
        var from = new LevelFile { File = "test.level" };
        for (var g = 0; g < 20; g++)
        {
            var group = new LevelObject { Kind = LevelObjectKind.Group, Name = $"g{g}", Children = [] };
            for (var i = 0; i < 100; i++) group.Children.Add(new LevelObject { Kind = LevelObjectKind.Mesh, Asset = "wall", Name = $"o{g}_a{i}", Position = new Vector3(i, 0, g) });
            from.Objects.Add(group);
        }
        LevelFile mine = LevelEdit.Clone(from), theirs = LevelEdit.Clone(from), wanted = LevelEdit.Clone(from);
        foreach (var name in from.All.Where(o => !o.IsGroup).Select(o => o.Name).ToList())
        {
            var side = random.Next(3) switch { 0 => mine, 1 => theirs, _ => null };
            if (side == null) continue;
            var what = random.Next(4);
            foreach (var level in new[] { side, wanted })
            {
                var obj = level.Find(name)!;
                if (what == 0) obj.Position += Vector3.UnitY;
                else if (what == 1) obj.Yaw = 90;
                else if (what == 2) LevelEdit.ListOf(level, obj)!.Remove(obj);
                else obj.Asset = "arch";
            }
        }
        var result = LevelMerge.Merge(from.Write(), mine.Write(), theirs.Write(), "test.level");
        Assert.Equal(wanted.Write(), result.Text);
        Assert.Empty(result.Clashes);
    }

    // ---- an open level ----

    private readonly string _folder = Directory.CreateTempSubdirectory("noz_levelmerge_").FullName;
    private readonly LevelDocument _document;

    public LevelMergeTests()
    {
        DocumentNotes.Clear();
        Undo.Clear();
        LevelDocument.RegisterDef();
        var path = Path.Combine(_folder, "merge_level.level");
        File.WriteAllText(path, Edit());
        _document = (LevelDocument)Project.Create(path)!;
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

    private void Move(string name, Vector3 to)
    {
        Undo.Record(_document);
        _document.Level.Find(name)!.Position = to;
        _document.MarkChanged();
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
        Project.NotifyFilePulled(_document.Path);
        Project.UpdateExports();
    }

    private static void Save()
    {
        AssetManifest.IsModified = false;
        Project.SaveAll();
        Assert.Empty(Project.NotSaved);
    }

    private string Shown => _document.Level.Write();
    private string[] Kept => Directory.GetFiles(_folder, "*" + OutsideFile.Extension);

    private static readonly (string, string) Mine = ("position 3 0 -3", "position 4 0 -3"), Its = ("radius 6", "radius 9");

    [Fact]
    public void AnOpenLevelTakesTheChangeInAndKeepsItsEdits()
    {
        _document.Selected.Add("barrel_1");
        _document.Active = "barrel_1";
        Move("barrel_1", new Vector3(4, 0, -3));
        Theirs(Its);
        Assert.Equal(Edit(Mine, Its), Shown);
        Assert.True(_document.IsModified);
        Assert.Equal("barrel_1", _document.Active);
        Assert.Equal([DocumentNoteKind.Merged], DocumentNotes.Shown.Select(n => n.Kind));

        Assert.True(Undo.DoUndo());
        Assert.Equal(Edit(Its), Shown);
        Assert.True(Undo.DoRedo());
        Assert.Equal(Edit(Mine, Its), Shown);

        Save();
        Assert.Equal(Edit(Mine, Its), File.ReadAllText(_document.Path));
        Assert.Empty(Kept);
    }

    [Fact]
    public void WithNothingUnsavedTheFileIsReadAgain()
    {
        _document.Selected.UnionWith(["barrel_1", "rock"]);
        _document.Active = "barrel_1";
        Theirs(Its, ("entity barrel_1 asset=barrel { position 3 0 -3; props fuse_ms=1500 }\n", ""));
        Assert.Equal(9f, _document.Level.Find("lamp_1")!.Radius);
        Assert.False(_document.IsModified);
        Assert.Equal(["rock"], _document.Selected);
        Assert.Null(_document.Active);
        Assert.Empty(DocumentNotes.Shown);
    }

    [Fact]
    public void ASaveTakesInWhatNoReloadBrought()
    {
        Move("barrel_1", new Vector3(4, 0, -3));
        Write(Edit(Its, ("position 3 0 -3", "position 8 0 -3")));
        Save();
        Assert.Equal(Edit(Mine, Its), File.ReadAllText(_document.Path));
        Assert.Empty(Kept);
        Assert.Contains(DocumentNotes.Shown, n => n.Kind == DocumentNoteKind.Clash && n.Text.Contains("barrel_1 position"));
    }

    [Fact]
    public void ABrokenFileIsKeptBesideASave()
    {
        Move("barrel_1", new Vector3(4, 0, -3));
        Write("version 1\ngroup {");
        Project.NotifyFilePulled(_document.Path);
        Project.UpdateExports();
        Assert.Equal(Edit(Mine), Shown);
        Save();
        Assert.Equal(Edit(Mine), File.ReadAllText(_document.Path));
        Assert.Equal("version 1\ngroup {", File.ReadAllText(Assert.Single(Kept)));
    }

    // Broken for a moment with nothing unsaved (an agent halfway): read again once it reads, and an
    // old step has the change too.
    [Fact]
    public void AFileBrokenForAMomentIsReadAgain()
    {
        Move("barrel_1", new Vector3(4, 0, -3));
        Save();
        Write("version 1\ngroup {");
        _document.Reload();
        Assert.NotNull(_document.SourceError);
        Assert.False(_document.CanSave);
        Write(Edit(Mine, Its));
        _document.Reload();
        Assert.Null(_document.SourceError);
        Assert.Equal(Edit(Mine, Its), Shown);
        Assert.True(Undo.DoUndo());
        Assert.Equal(Edit(Its), Shown);
    }
}
