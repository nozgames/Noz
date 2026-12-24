//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The project tree (ProjectTree): folders as on disk with every source after the first in a
//  folder of its own, folds kept by path across rebuilds and restarts, the search and its scroll.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class ProjectTreeTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "noz_project_tree");

    private static readonly string[] Sources = ["assets", "src/noz/engine/assets", "src/noz/engine/ext/graphics3d/assets"];

    private static readonly string[] Files =
    [
        "assets/character/figure.mesh", "assets/character/figure/idle.anim", "assets/character/figure/items/helmet.mesh",
        "assets/character/giant.mesh", "assets/character/giant/items/cleaver.mesh",
        "assets/kit/castle/wall.mesh", "assets/kit/home/home_wall.mesh", "assets/kit/home/lamp.mesh",
        "assets/palette.png",
        "src/noz/engine/assets/shader/ui.hlsl", "src/noz/engine/assets/sprite/white.png",
        "src/noz/engine/ext/graphics3d/assets/shader/lit3d.hlsl",
    ];

    private static ProjectTree Tree(string[]? files = null, string[]? sources = null)
    {
        var tree = new ProjectTree();
        Fill(tree, files, sources);
        return tree;
    }

    private static void Fill(ProjectTree tree, string[]? files = null, string[]? sources = null) =>
        tree.SetFiles(Project, [.. (sources ?? Sources).Select(s => Path.Combine(Project, s))],
            (files ?? Files).Select(f => new ProjectTree.File(Path.Combine(Project, f))));

    // The rows as text: two spaces a depth, + an open folder, - a closed one.
    private static string[] Rows(ProjectTree tree) =>
        [.. tree.Rows.Select(r => new string(' ', r.Depth * 2) + (r.Folder is { } f ? (r.Open ? "+" : "-") + f.Name : r.File!.Name))];

    [Fact]
    public void TheFirstSourceIsTheTopAndTheOthersAreFoldersAfterIt()
    {
        var tree = Tree();
        Assert.Equal(["-character", "-kit", "-engine", "-graphics3d", "palette"], Rows(tree));
        tree.SetOpen("src/noz/engine/assets", true);
        tree.SetOpen("src/noz/engine/ext/graphics3d/assets", true);
        Assert.Equal(["-character", "-kit", "+engine", "  -shader", "  -sprite", "+graphics3d", "  -shader", "palette"], Rows(tree));
    }

    [Fact]
    public void OneSourceIsJustItsFolders()
    {
        var tree = Tree(["assets/a/one.mesh", "assets/two.mesh", "elsewhere/three.mesh"], ["assets"]);
        Assert.Equal(["-a", "two"], Rows(tree));
    }

    [Fact]
    public void ASourceInsideAnotherHoldsItsOwnFiles()
    {
        var tree = Tree(["mine/a.mesh", "lib/assets/b.mesh"], [".", "lib/assets"]);
        Assert.Equal(["-mine", "-assets"], Rows(tree));
        tree.SetOpen("lib/assets", true);
        Assert.Equal(["-mine", "+assets", "  b"], Rows(tree));
    }

    [Fact]
    public void SourcesAreNamedByWhatTellsThemApart()
    {
        Assert.Equal("engine,graphics3d", string.Join(",", ProjectTree.SourceNames(Sources).Skip(1)));
        // The editor on its own sources (src/noz/editor.cfg).
        Assert.Equal("engine,widgets", string.Join(",", ProjectTree.SourceNames(["editor/assets", "engine/assets", "widgets/assets"]).Skip(1)));
        Assert.Equal("shared", ProjectTree.SourceNames(["content", "lib/shared"])[1]);
        Assert.Equal("a/lib,b/lib", string.Join(",", ProjectTree.SourceNames(["assets", "a/lib/assets", "b/lib/assets"]).Skip(1)));
        Assert.Equal("shared", ProjectTree.SourceNames(["assets", "../shared/assets"])[1]);
        // The same folder twice: no longer name tells them apart, and it ends.
        Assert.Equal(3, ProjectTree.SourceNames(["assets", "lib", "lib"]).Length);
    }

    [Fact]
    public void AFoldBelongsToItsFolder()
    {
        var tree = Tree();
        tree.SetOpen("assets/kit", true);
        // Opening a folder above it (more rows before it) leaves it open, and opens nothing else.
        tree.SetOpen("assets/character", true);
        Assert.Equal(["+character", "  -figure", "  -giant", "  figure", "  giant", "+kit", "  -castle", "  -home", "-engine", "-graphics3d", "palette"], Rows(tree));

        // The same folder name in two places is two folds.
        tree.SetOpen("assets/character/giant", true);
        tree.SetOpen("assets/character/figure", true);
        tree.SetOpen("assets/character/giant/items", true);
        Assert.False(tree.IsOpen("assets/character/figure/items"));
        Assert.True(tree.IsOpen("ASSETS/character/giant/items"));
    }

    [Fact]
    public void FoldsSurviveTheTreeBeingMadeAgain()
    {
        var tree = Tree();
        tree.SetOpen("assets/kit", true);
        tree.SetOpen("assets/kit/home", true);
        Fill(tree, ["assets/aaa/new.mesh", .. Files]);
        Assert.Equal(["-aaa", "-character", "+kit", "  -castle", "  +home", "    home_wall", "    lamp", "-engine", "-graphics3d", "palette"], Rows(tree));
        // Closing a folder keeps the folds in it.
        tree.Toggle(tree.Rows[2].Folder!);
        Assert.DoesNotContain("  +home", Rows(tree));
        tree.Toggle(tree.Rows[2].Folder!);
        Assert.Contains("  +home", Rows(tree));
    }

    [Fact]
    public void FoldsAreSavedWithTheUserSettings()
    {
        var tree = Tree();
        tree.SetOpen("assets/kit", true);
        tree.SetOpen("assets/odd name (2) = x", true);
        tree.SetOpen("assets/deleted", true);
        tree.SetOpen("src/noz/engine/ext/graphics3d/assets", true);
        var props = new PropertySet();
        tree.Save(props, folder => folder != "assets/deleted");

        var again = Tree();
        again.SetOpen("assets/character", true);       // what it had goes
        again.Load(PropertySet.Load(props.SaveToString())!);
        Assert.Equal(["assets/kit", "assets/odd name (2) = x", "src/noz/engine/ext/graphics3d/assets"], again.OpenFolders);

        again.Load(PropertySet.Load("[workspace]\nshow_grid = true\n")!);
        Assert.Empty(again.OpenFolders);
    }

    [Fact]
    public void ASearchShowsTheMatchesUnderTheirOpenFolders()
    {
        var tree = Tree();
        tree.Search = "WALL";
        Assert.Equal(["+kit", "  +castle", "    wall", "  +home", "    home_wall"], Rows(tree));
        tree.Search = "lit3d";
        Assert.Equal(["+graphics3d", "  +shader", "    lit3d"], Rows(tree));
        tree.Search = "no such thing";
        Assert.Empty(tree.Rows);
    }

    [Fact]
    public void EveryWordMustMatchTheNameOrAFolder()
    {
        var tree = Tree();
        tree.Search = "  wall   home ";
        Assert.Equal(["+kit", "  +home", "    home_wall"], Rows(tree));
        // A folder found by name shows all it holds.
        tree.Search = "home";
        Assert.Equal(["+kit", "  +home", "    home_wall", "    lamp"], Rows(tree));
        tree.Search = "figure";
        Assert.Equal(["+character", "  +figure", "    +items", "      helmet", "    idle", "  figure"], Rows(tree));
        tree.Search = "figure giant";
        Assert.Empty(tree.Rows);
    }

    [Fact]
    public void TheTypeIsOnlyLookedAtForAWordWithADot()
    {
        var tree = Tree();
        tree.Search = "mesh";
        Assert.Empty(tree.Rows);
        tree.Search = "figure .anim";
        Assert.Equal(["+character", "  +figure", "    idle"], Rows(tree));
        tree.Search = "giant.mesh";
        Assert.Equal(["+character", "  giant"], Rows(tree));
    }

    [Fact]
    public void ASearchNeverChangesTheKeptFolds()
    {
        var tree = Tree();
        tree.SetOpen("assets/kit", true);
        var before = Rows(tree);

        tree.Search = "wall";
        tree.Toggle(tree.Rows[1].Folder!);              // castle, folded in the search
        Assert.Equal(["+kit", "  -castle", "  +home", "    home_wall"], Rows(tree));
        tree.Toggle(tree.Rows[0].Folder!);
        Assert.Equal(["-kit"], Rows(tree));
        Assert.Equal(["assets/kit"], tree.OpenFolders);

        tree.Search = "wal";                             // other words: all open again
        Assert.Equal(["+kit", "  +castle", "    wall", "  +home", "    home_wall"], Rows(tree));
        tree.Search = "";
        Assert.Equal(before, Rows(tree));
    }

    [Fact]
    public void TheRowsAreMadeOnlyWhenSomethingChanged()
    {
        var tree = Tree();
        _ = tree.Rows;
        var builds = tree.RowBuilds;
        for (var i = 0; i < 5; i++) _ = tree.Rows;
        tree.Search = " ";                               // no words
        tree.SetOpen("assets/kit", false);               // closed already
        _ = tree.Rows;
        Assert.Equal(builds, tree.RowBuilds);

        tree.Search = "wall";
        _ = tree.Rows;
        tree.Search = "wall ";
        for (var i = 0; i < 5; i++) _ = tree.Rows;
        Assert.Equal(builds + 1, tree.RowBuilds);
        Fill(tree);
        _ = tree.Rows;
        Assert.Equal(builds + 2, tree.RowBuilds);
    }

    [Fact]
    public void TheScrollComesBackAfterAnEditorAndAfterASearch()
    {
        var tree = Tree();
        Assert.Equal(0, tree.UpdateScroll(shown: false, 0));
        Assert.Equal(120, tree.UpdateScroll(shown: true, 120));
        // Away (an editor's outliner in its place), the scrollable starts again at 0.
        Assert.Equal(120, tree.UpdateScroll(shown: false, 0));

        tree.Search = "wall";
        Assert.Equal(0, tree.UpdateScroll(shown: true, 120));
        Assert.Equal(40, tree.UpdateScroll(shown: true, 40));
        Assert.Equal(40, tree.UpdateScroll(shown: false, 0));
        tree.Search = "walls";
        Assert.Equal(0, tree.UpdateScroll(shown: true, 40));
        tree.Search = "";
        Assert.Equal(120, tree.UpdateScroll(shown: true, 0));
        Assert.Equal(130, tree.UpdateScroll(shown: true, 130));
    }

    [Fact]
    public void ARowIsFoundByItsPathOrAsShown()
    {
        var tree = Tree();
        tree.SetOpen("assets/character", true);
        tree.SetOpen("src/noz/engine/assets", true);
        Assert.Equal("assets/character/figure", tree.Rows[tree.FindRow("character/figure")].Folder?.Path);
        Assert.Equal("src/noz/engine/assets/shader", tree.Rows[tree.FindRow("engine/shader")].Folder?.Path);
        Assert.Equal("figure.mesh", tree.Rows[tree.FindRow("figure.mesh")].File?.FileName);
        Assert.Equal("giant.mesh", tree.Rows[tree.FindRow("assets/character/giant.mesh")].File?.FileName);
        Assert.Equal(-1, tree.FindRow("kit/home"));      // kit is closed
    }

    private sealed class Doc : Document { }

    [Fact]
    public void ADocumentsFolderIsTheOneTheTreeShowsItIn()
    {
        var tree = new ProjectTree();
        Doc wall = new(), palette = new(), shader = new(), gone = new();
        void Set(params (string Path, Document Document)[] files) =>
            tree.SetFiles(Project, [.. Sources.Select(s => Path.Combine(Project, s))],
                files.Select(f => new ProjectTree.File(Path.Combine(Project, f.Path), f.Document)));

        Set(("assets/kit/home/home_wall.mesh", wall), ("assets/palette.png", palette),
            ("src/noz/engine/assets/shader/ui.hlsl", shader), ("assets/kit/gone.mesh", gone));
        Assert.Equal("kit/home", tree.FolderOf(wall));
        Assert.Equal("", tree.FolderOf(palette));
        Assert.Equal("engine/shader", tree.FolderOf(shader));
        Assert.Equal("kit", tree.FolderOf(gone));

        Set(("assets/kit/fort/home_wall.mesh", wall));
        Assert.Equal("kit/fort", tree.FolderOf(wall));
        Assert.Equal("", tree.FolderOf(gone));
    }
}
