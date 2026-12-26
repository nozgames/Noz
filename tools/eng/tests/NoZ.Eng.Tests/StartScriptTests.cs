using Xunit;

namespace NoZ.Eng.Tests;

// The launchers hand on what was typed, and their program's exit code. cmd.exe splits a batch file's %1 at = , and ; as
// at a space: once `--fight a:5,b:3 --with perks=big` started five of a, no b and no perk.
public sealed class StartScriptTests
{
    const string Last = "--no-launch-profile --";       // what game.cmd itself says last
    static string After(string said, string last) => said[(said.IndexOf(last, StringComparison.Ordinal) + last.Length)..].Trim();

    // whole: through all of the start; the others through game.cmd without its assets and its restore, which no line reaches.
    static readonly (string Typed, string Configuration, string Got, bool Whole)[] Lines =
    [
        ("--fight a:5,b:3 --with perks=big", "Release", "--fight a:5,b:3 --with perks=big", false),
        ("-c Debug --at -3.5,1,2;90 --with Stock=3", "Debug", "--at -3.5,1,2;90 --with Stock=3", false),
        ("--level one --configuration release", "Release", "--level one", false),
        ("-c Debug -- --name \"Bob & B\" --latency 100", "Debug", "--name \"Bob & B\" --latency 100", true),
        ("--name \"100% !Bob! ^\"", "Release", "--name \"100% !Bob! ^\"", false),
        ("", "Release", "", true),
        // Behind the first -- nothing is the launcher's.
        ("-c Debug -- --a -c Release -- --b", "Debug", "--a -c Release -- --b", false),
        ("-- --configuration Debug", "Release", "--configuration Debug", false),
        ("-c Debug -- -- --a", "Debug", "-- --a", false),
        ("--x -c Debug -c Release -- -c Debug -c Debug", "Release", "--x -c Debug -c Debug", false),
        ("-c Debug --", "Debug", "", false),
        ("--", "Release", "", false),
        ("--name \"a -- b -- c\" -c Debug -- --a -- --b", "Debug", "--name \"a -- b -- c\" --a -- --b", false),
        ("--at 1,2;x=3 -- --name \"Bob & B!\"  --x \"\" a=1,b=2 -- \"100% ^\"", "Release", "--at 1,2;x=3 --name \"Bob & B!\"  --x \"\" a=1,b=2 -- \"100% ^\"", true),
        ("-c Debug --name \"\" --x", "Debug", "--name \"\" --x", false),
    ];

    [Fact]
    public void TheGameGetsWhatWasTyped()
    {
        if (!SampleGame.Windows) return;
        var wrong = new List<string>();
        using var cut = new SampleGame();
        cut.OnlyTheLine();
        foreach (var (typed, configuration, got, whole) in Lines)
        {
            using var own = whole ? new SampleGame() : null;
            var game = own ?? cut;
            var (code, said, err) = game.Run("game.cmd", typed);
            string[] asked = [.. game.Dotnet().Where(d => d is "restore" or "run")];
            if (code != 7 || err != "" || !said.Contains($" -c {configuration} ") || !said.Contains(Last) || After(said, Last) != got || !asked.SequenceEqual(whole ? ["restore", "run"] : ["run"]))
                wrong.Add($"`{typed}`: exit code {code}, asked for {string.Join(' ', asked)}, said: {said}{err}");
        }
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    // The cut behind -- counts letters: long ones, and lengths about a power of two.
    [Fact]
    public void WhatFollowsTheDashesMayBeLong()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        foreach (var length in new[] { 1, 2, 3, 63, 64, 65, 2047, 2048, 5000 })
        {
            var tail = new string('x', length);
            Assert.Equal($"--a {tail}", After(game.Run("game.cmd", $"--a -c Debug -- {tail}").Out, Last));
        }
    }

    // The scripts beside it are its own, whatever was typed; one that isn't there ends the start.
    [Theory]
    [InlineData("game.cmd", "restore-if-needed.ps1", "")]
    [InlineData("game.cmd", "restore-if-needed.ps1", "--level one")]
    [InlineData("editor.cmd", "build-if-needed.ps1", "--open one")]
    [InlineData("game.cmd", "cut-options.cmd", "--level one")]
    [InlineData("editor.cmd", "cut-options.cmd", "--open one")]
    public void AScriptThatIsMissingEndsTheStart(string script, string missing, string typed)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        File.Delete(Path.Combine(game.Root, "src", "noz", "tools", "eng", missing));
        var (code, said, _) = game.Run(script, typed);
        Assert.NotEqual(0, code);
        Assert.DoesNotContain("GOT", said);
    }

    // From PowerShell, where a user types it: it makes a list of what has a comma and takes quotes away itself.
    [Theory]
    [InlineData("--fight a:5,b:3 --with perks=big", "--fight a:5,b:3 --with perks=big")]
    [InlineData("--fight \"a:5,b:3\" --with \"perks=big\"", "--fight a:5,b:3 --with perks=big")]
    [InlineData("-c Debug --name 'Bob B' --with perks=big+small", "--name \"Bob B\" --with perks=big+small")]
    public void TheGameGetsWhatWasTypedInPowerShell(string typed, string got)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var (code, said, err) = game.Run("game.cmd", typed, powerShell: true);
        Assert.True(code == 7, said + err);
        Assert.Equal(got, After(said, Last));
    }

    [Theory]
    [InlineData("editor.cmd", "--open a=1,b -c Debug", "Debug", "--open a=1,b", 7)]
    [InlineData("editor.cmd", "--window 1280x720 -- --exec set=1,2", "Release", "--window 1280x720 --exec set=1,2", 7)]
    [InlineData("editor.cmd", "import --only a,b -c Debug", "Debug", "import --only a,b", 0)]
    [InlineData("import.cmd", "--only a=1,b=2", "Release", "import --only a=1,b=2", 0)]
    [InlineData("import.cmd", "-c Debug --clean", "Debug", "import --clean", 0)]
    [InlineData("editor.cmd", "-c Debug -- --a -c Release -- --b", "Debug", "--a -c Release -- --b", 7)]
    [InlineData("editor.cmd", "-c Debug -- import --a -c Release -- --b", "Debug", "import --a -c Release -- --b", 0)]
    [InlineData("editor.cmd", "-c Debug -- --name \"Bob & B!\" --x \"\"", "Debug", "--name \"Bob & B!\" --x \"\"", 7)]
    [InlineData("import.cmd", "-c Debug -- --a -c Release -- --b", "Debug", "import --a -c Release -- --b", 0)]
    public void TheEditorGetsWhatWasTyped(string script, string typed, string configuration, string got, int exit)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        Built(game, configuration);
        var (code, said, err) = game.Run(script, typed);
        Assert.True(code == exit, said + err);
        Assert.Equal($"GOT {got} --project \"{game.Root}\"", said.Replace("  ", " "));
        Assert.DoesNotContain("build", game.Dotnet());
    }

    // Its command is the first word that is no option of the launcher's: an import asked for has none before it.
    [Theory]
    [InlineData("editor.cmd", "-c Debug import --clean", "Debug", "import --clean")]
    [InlineData("editor.cmd", "-- import --clean", "Release", "import --clean")]
    [InlineData("editor.cmd", "--configuration Debug -- import", "Debug", "import")]
    [InlineData("editor.cmd", "import --clean -c Debug", "Debug", "import --clean")]
    [InlineData("import.cmd", "-c Debug", "Debug", "import")]
    public void AnImportIsNotDoneTwice(string script, string typed, string configuration, string got)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame(assets: false);
        Built(game, configuration);
        var (code, said, err) = game.Run(script, typed);
        Assert.True(code == 0, said + err);
        Assert.Equal($"GOT {got} --project \"{game.Root}\"", said.Replace("  ", " "));
    }

    // As if the editor was built just now: its program is the one that says what it got.
    static void Built(SampleGame game, string configuration)
    {
        foreach (var p in new[] { "Lib", "NoZ.Editor.Desktop" }) game.Write($"artifacts/src/{p}/obj/project.assets.json", "");
        game.Write("artifacts/src/NoZ.Editor.Desktop/obj/sample.restore", configuration);
        game.Write($"artifacts/src/NoZ.Editor.Desktop/obj/sample.build.{configuration}", Path.Combine(game.Root, "said.exe"));
    }

    [Theory]
    [InlineData("game.cmd")]
    [InlineData("editor.cmd")]
    public void AFreshCheckoutImportsFirstAndAFailedImportStops(string script)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame(assets: false);
        Built(game, "Release");
        var fail = game.Write("fail", "");
        var (code, said, err) = game.Run(script);
        Assert.Equal(1, code);
        Assert.Contains("GOT import", said);
        Assert.Contains("The import failed (above).", err);
        Assert.DoesNotContain("run", game.Dotnet());

        File.Delete(fail);
        Directory.Delete(Path.Combine(game.Root, "artifacts", "assets"));
        var nothing = game.Write("noassets", "");
        (code, _, err) = game.Run(script);
        Assert.Equal((1, "The import made no artifacts\\assets."), (code, err));

        File.Delete(nothing);
        Built(game, "Release");
        (code, said, _) = game.Run(script);
        Assert.Equal(7, code);
        Assert.Contains("importing every asset first", said);
    }

    // assets.importing: an import is at work or was cut off. The importer waits for it and does what is left.
    [Theory]
    [InlineData("game.cmd")]
    [InlineData("editor.cmd")]
    public void AssetsThatAreNotFinishedAreImportedFirst(string script)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        Built(game, "Release");
        var unfinished = game.Write("artifacts/assets.importing", "process 1");
        var fail = game.Write("fail", "");
        for (var i = 0; i < 2; i++)
        {
            var (failed, _, why) = game.Run(script);
            Assert.Equal((1, "The import did not finish (above)."), (failed, why));
        }
        File.Delete(fail);
        var (code, said, err) = game.Run(script);
        Assert.True(code == 7, said + err);
        Assert.Contains("artifacts\\assets is not finished", said);
        Assert.Equal(1, said.Split("GOT import").Length - 1);
        Assert.False(File.Exists(unfinished));
        Built(game, "Release");
        Assert.DoesNotContain("import", game.Run(script).Out);
    }

    [Theory]
    [InlineData("game.cmd", "-c Shipping", "Expected Debug or Release")]
    [InlineData("editor.cmd", "bake one --on linux", "Expected mac after --on.")]
    public void AWrongWordIsSaid(string script, string typed, string why)
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var (code, said, err) = game.Run(script, typed);
        Assert.Equal((2, ""), (code, said));
        Assert.Contains(why, err);
    }

    [Fact]
    public void ABakeOnTheMacIsTheGamesOwnScript()
    {
        if (!SampleGame.Windows) return;
        using var game = new SampleGame();
        var (code, _, err) = game.Run("editor.cmd", "bake one --on mac");
        Assert.Equal((1, "--on mac needs the game's eng\\mac\\mac.sh, and there is none."), (code, err));
        game.Write("eng/mac/mac.sh", "echo \"MAC $*\"; exit 4\n");
        (code, var said, _) = game.Run("editor.cmd", "bake one --on mac --fast a=1");
        Assert.Equal((4, "MAC bake one --fast a=1"), (code, said));
        (code, said, _) = game.Run("editor.cmd", "-c Debug bake one --on mac -- --on mac -- a");
        Assert.Equal((4, "MAC bake one --on mac -- a"), (code, said));
    }
}
