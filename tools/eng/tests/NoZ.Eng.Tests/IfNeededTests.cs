using Xunit;

namespace NoZ.Eng.Tests;

// What makes a restore and a build needed, and that nothing else does.
public sealed class IfNeededTests
{
    // Written a moment later than what was there.
    static void Touch(SampleGame game, string path)
    {
        if (!File.Exists(Path.Combine(game.Root, path))) game.Write(path, "");
        File.SetLastWriteTimeUtc(Path.Combine(game.Root, path), DateTime.UtcNow.AddSeconds(2));
    }

    static readonly string[] Build = ["build", "msbuild"], All = ["restore", "build", "msbuild"], Nothing = [];

    [Theory]
    [InlineData("nothing", 0)]
    [InlineData("src/lib/deep/Lib.cs", 1)]
    [InlineData("src/lib/deep/New.cs", 1)]      // (its folder says it)
    [InlineData("Directory.Build.targets", 1)]
    [InlineData("artifacts/assets/a.txt", 1)]
    [InlineData("data/table.txt", 1)]
    [InlineData("src/lib/obj/left.txt", 0)]
    [InlineData("src/other/Other.cs", 0)]
    [InlineData("src/lib/Lib.csproj", 2)]
    [InlineData("Directory.Packages.props", 2)]
    [InlineData("nuget.config", 2)]
    [InlineData("artifacts/src/Lib/obj/project.assets.json", 2)]
    public void OnlyWhatChangedIsMade(string changed, int what)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        game.Write("src/lib/obj/old.txt", "");
        var project = Path.Combine(game.Root, "src", "app", "App.csproj");
        (int Code, string Out, string Err) Run() => game.Script("build-if-needed.ps1", project, "Release");
        var first = Run();
        Assert.True(first.Code == 0, first.Out + first.Err);
        Assert.Equal(All, game.Dotnet());
        Assert.Equal((0, "", ""), Run());
        Assert.Equal(Nothing, game.Dotnet());

        if (changed != "nothing") Touch(game, changed);
        var (code, said, err) = Run();
        Assert.True(code == 0, said + err);
        Assert.Equal(what switch { 0 => Nothing, 1 => Build, _ => All }, game.Dotnet());
        if (what > 0) Assert.Contains(Path.GetFileName(changed) is "project.assets.json" ? "Lib.csproj was restored by another build" : Path.GetFileName(changed).Replace("New.cs", "deep"), said);
    }

    [Fact]
    public void ABuildThatFailsIsTriedAgainAndAnotherConfigurationIsRestored()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        // By a path from the folder it is called from, too.
        var project = Path.Combine(game.Root, "src", "noz", "src", "Hosts", "NoZ.Editor.Desktop", "NoZ.Editor.Desktop.csproj");
        var broken = game.Write("broken", "");
        Assert.Equal(5, game.Script("build-if-needed.ps1", project, "Release").Code);
        Assert.Equal(["restore"], game.Dotnet());
        File.Delete(broken);
        Assert.Equal(0, game.Script("build-if-needed.ps1", project, "Release").Code);
        Assert.Equal(All, game.Dotnet());
        // The assets are in the game's program, not in the editor.
        Touch(game, "artifacts/assets/a.txt");
        Assert.Equal((0, "", ""), game.Script("build-if-needed.ps1", project, "Release"));
        Assert.Contains("another configuration", game.Script("build-if-needed.ps1", project, "Debug").Out);
    }

    [Fact]
    public void CleanTakesTheBuildOutputAndNothingElse()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        foreach (var top in new[] { "src", "tests", "tools", "other", "notes" }) game.Write($"artifacts/{top}/x/obj/a.txt", "");
        Assert.Equal(0, game.Script("clean.ps1").Code);
        Assert.Equal(["assets", "notes"], Directory.GetDirectories(Path.Combine(game.Root, "artifacts")).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void WithoutItsFileTheGameIsNotFound()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        File.Delete(Path.Combine(game.Root, "eng", "game.env"));
        var (code, _, err) = game.Script("clean.ps1");
        Assert.NotEqual(0, code);
        Assert.Contains("game.env", err);
        Assert.True(Directory.Exists(Path.Combine(game.Root, "artifacts", "assets")));
    }
}
