//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where the engine's sources are: two folders above these tests, on their own or inside a game.
//  And the game around them, when there is one: a folder above with an editor.cfg and assets/.
//  An engine has both too (NoZ.slnx tells it): a worktree kept inside another checkout has no game.
//  Tests on a game's assets are [GameFact]s: skipped, and said so, where no game is.
//

using System.Runtime.CompilerServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

internal static class EngineFolder
{
    public static readonly string Path = Find();
    public static readonly string? Game = FindGame(Path);

    // The tests' own rigged figure: a soft body with its clips beside it, in figure/.
    public static readonly string Figure = File("tests/NoZ.Editor.Graphics3D.Tests/fixtures/character/figure.mesh");
    public static readonly string FigureClips = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Figure)!, "figure");

    private static string Find([CallerFilePath] string here = "") =>
        System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(here)!, "..", ".."));

    internal static string? FindGame(string engine)
    {
        for (var dir = Directory.GetParent(engine); dir != null; dir = dir.Parent)
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "NoZ.slnx"))) return null;
            if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "editor.cfg")) && Directory.Exists(System.IO.Path.Combine(dir.FullName, "assets")))
                return dir.FullName;
        }
        return null;
    }

    // A file of the engine by its path from the engine's folder ("assets/engine/shader/lit3d.hlsl").
    public static string File(string relativePath)
    {
        var path = System.IO.Path.Combine(Path, relativePath);
        Assert.True(System.IO.File.Exists(path), $"{path} is not there");
        return path;
    }
}

internal sealed class GameFactAttribute : FactAttribute
{
    public GameFactAttribute()
    {
        if (EngineFolder.Game == null) Skip = "Reads a game's assets, and there is no game around the engine here.";
    }
}

internal sealed class GameTheoryAttribute : TheoryAttribute
{
    public GameTheoryAttribute()
    {
        if (EngineFolder.Game == null) Skip = "Reads a game's assets, and there is no game around the engine here.";
    }
}
