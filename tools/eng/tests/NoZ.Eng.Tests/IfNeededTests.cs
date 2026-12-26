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

    // 0: nothing is made, 1: a build, 2: a restore too.
    static readonly (string Changed, int What)[] Changes =
    [
        ("nothing", 0),
        ("src/lib/deep/Lib.cs", 1),
        ("src/lib/deep/New.cs", 1),         // (its folder says it)
        ("src/lib/obj/left.txt", 0),
        ("Directory.Build.targets", 1),
        ("artifacts/assets/a.txt", 1),
        ("data/table.txt", 1),
        ("src/other/Other.cs", 0),
        ("src/lib/Lib.csproj", 2),
        ("Directory.Packages.props", 2),
        ("nuget.config", 2),
        ("artifacts/src/Lib/obj/project.assets.json", 2),
        ("nothing", 0),
    ];

    // One after the other in one working copy: what a build has made good is asked for no second time by the next.
    [Fact]
    public void OnlyWhatChangedIsMade()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        game.Write("src/lib/obj/old.txt", "");
        var project = Path.Combine(game.Root, "src", "app", "App.csproj");
        (int Code, string Out, string Err) Run() => game.Script("build-if-needed.ps1", project, "Release");
        var first = Run();
        Assert.True(first.Code == 0, first.Out + first.Err);
        Assert.Equal(All, game.Dotnet());

        var wrong = new List<string>();
        foreach (var (changed, what) in Changes)
        {
            if (changed != "nothing") Touch(game, changed);
            var (code, said, err) = Run();
            var (made, name) = (game.Dotnet(), Path.GetFileName(changed));
            var why = name == "project.assets.json" ? "Lib.csproj was restored by another build" : name.Replace("New.cs", "deep");
            if (code != 0 || err != "" || !made.SequenceEqual(what switch { 0 => Nothing, 1 => Build, _ => All }) || (what == 0 ? said != "" : !said.Contains(why)))
                wrong.Add($"{changed}: exit code {code}, made [{string.Join(' ', made)}], said: {said}{err}");
            // Its date was ahead of the clock: the next one is judged without it.
            if (changed != "nothing") File.SetLastWriteTimeUtc(Path.Combine(game.Root, changed), DateTime.UtcNow.AddMinutes(-1));
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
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

    // One restore or build at a time in a working copy; the second finds nothing left to do.
    [Theory]
    [InlineData("build-if-needed.ps1")]
    [InlineData("restore-if-needed.ps1")]
    public void TwoAtOnceBuildOnce(string script)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var project = Path.Combine(game.Root, "src", "app", "App.csproj");
        var both = new[] { 1, 2 }.Select(_ => Task.Factory.StartNew(() => game.Script(script, project, "Release"), TaskCreationOptions.LongRunning)).ToArray();
        foreach (var (code, said, err) in both.Select(b => b.Result)) Assert.True(code == 0, said + err);
        Assert.Equal(script.StartsWith("build") ? All : ["restore"], game.Dotnet());
    }

    [Theory]
    [InlineData("build-if-needed.ps1")]
    [InlineData("restore-if-needed.ps1")]
    public void ABuildWaitsForTheOneAtWork(string script)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var project = Path.Combine(game.Root, "src", "app", "App.csproj");
        var turn = new FileStream(Path.Combine(game.Root, "artifacts", "build-turn.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        turn.Write("process 12"u8);
        turn.Flush();
        string[]? before = null;
        var (code, said, err) = game.Script(line =>
        {
            if (!line.Contains("waiting for another build in this working copy (process 12)")) return;
            before = game.Dotnet();
            turn.Dispose();
        }, script, project, "Release");
        Assert.True(code == 0, said + err);
        Assert.Equal(Nothing, before);
        Assert.Contains("restore", game.Dotnet());
    }

    [Fact]
    public void ATurnThatCantBeHadIsAnErrorAndNoWait()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var turn = game.Write("artifacts/build-turn.lock", "");
        File.SetAttributes(turn, FileAttributes.ReadOnly);
        var (code, said, err) = game.Script("build-if-needed.ps1", Path.Combine(game.Root, "src", "app", "App.csproj"), "Release");
        File.SetAttributes(turn, FileAttributes.Normal);
        Assert.NotEqual(0, code);
        Assert.DoesNotContain("waiting", said);
        Assert.Contains("build-turn.lock", err);
        Assert.Equal(Nothing, game.Dotnet());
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
