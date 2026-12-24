//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The game around the engine (EngineFolder.FindGame), for each place a checkout is kept in.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class EngineFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("noz_engine_folder_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Project(string path, string solution)
    {
        var folder = Path.GetFullPath(Path.Combine(_root, path));
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        File.WriteAllText(Path.Combine(folder, "editor.cfg"), "");
        File.WriteAllText(Path.Combine(folder, solution), "");
        return folder;
    }

    private string Engine(string path) => Project(path, "NoZ.slnx");
    private string Game(string path) => Project(path, "Game.slnx");

    [Fact]
    public void AnEngineInsideAnotherEngineHasNoGame()
    {
        Engine("noz");
        Assert.Null(EngineFolder.FindGame(Engine("noz/worktrees/noz/fix")));
    }

    [Fact]
    public void AnEngineInAGameFindsIt()
    {
        var game = Game("game");
        Assert.Equal(game, EngineFolder.FindGame(Engine("game/src/noz")));
    }

    [Fact]
    public void AnEngineInAGamesWorktreeFindsTheWorktree()
    {
        Game("game");
        var worktree = Game("game/worktrees/game/fix");
        Assert.Equal(worktree, EngineFolder.FindGame(Engine("game/worktrees/game/fix/src/noz")));
    }
}
