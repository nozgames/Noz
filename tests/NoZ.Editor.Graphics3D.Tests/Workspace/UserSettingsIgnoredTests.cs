//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor opened on the engine's own project keeps its settings in the engine's folder. Git
//  ignores them there: a game that has the engine as a submodule would see it changed.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class UserSettingsIgnoredTests
{
    [Fact]
    public void TheEnginesOwnEditorSettingsAreIgnoredByGit()
    {
        var folder = UserSettings.Path[..UserSettings.Path.IndexOf('/')];
        Assert.Contains($"/{folder}/", File.ReadAllLines(EngineFolder.File(".gitignore")));
    }
}
