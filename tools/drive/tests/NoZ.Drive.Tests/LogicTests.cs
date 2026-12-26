//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Drive.Tests;

public class JsonPathTests
{
    static readonly JsonNode Result = JsonNode.Parse("""
        {"connected":true,"role":"host","rtt":42.5,
         "players":[{"name":"host","origin":{"x":1.5,"y":0,"z":-2}},{"name":"c1","origin":{"x":3,"y":0,"z":0}}]}
        """)!;

    [Theory]
    [InlineData("connected", "true")]
    [InlineData("players[0].origin.x", "1.5")]
    [InlineData("players[1].name", "\"c1\"")]
    [InlineData("players[-1].name", "\"c1\"")]
    [InlineData("players.length", "2")]
    [InlineData("$.role", "\"host\"")]
    [InlineData("players[0][\"origin\"].z", "-2")]
    public void Resolves(string path, string expectedJson)
    {
        Assert.True(JsonPath.TryResolve(Result, path, out var v));
        Assert.Equal(expectedJson, v!.ToJsonString());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("players[5].name")]
    [InlineData("players[0].origin.w")]
    [InlineData("role.x")]
    public void MissingPathsDontResolve(string path) => Assert.False(JsonPath.TryResolve(Result, path, out _));

    [Fact]
    public void RootArray()
    {
        var arr = JsonNode.Parse("[{\"a\":1},{\"a\":2}]");
        Assert.True(JsonPath.TryResolve(arr, "[1].a", out var v));
        Assert.Equal("2", v!.ToJsonString());
        Assert.True(JsonPath.TryResolve(arr, "", out var all));
        Assert.Same(arr, all);
    }

    [Theory]
    [InlineData("connected", "==", "true", true)]
    [InlineData("connected", "!=", "true", false)]
    [InlineData("connected", "eq", "false", false)]
    [InlineData("role", "==", "\"host\"", true)]
    [InlineData("role", "==", "host", true)]          // loose CLI text
    [InlineData("rtt", ">", "40", true)]
    [InlineData("rtt", "gt", "50", false)]
    [InlineData("rtt", "<=", "42.5", true)]
    [InlineData("rtt", ">=", "42.5", true)]
    [InlineData("rtt", "lt", "42.5", false)]
    [InlineData("players.length", ">=", "2", true)]
    [InlineData("players.length", "==", "2", true)]
    [InlineData("players[0].origin.x", "==", "1.50", true)]
    [InlineData("players[0].origin.z", "<", "0", true)]
    [InlineData("role", ">", "1", false)]              // not a number
    [InlineData("missing", "!=", "1", false)]          // a missing path never satisfies a comparison
    public void Evaluates(string path, string op, string value, bool expected)
    {
        Assert.Equal(expected, JsonPath.Evaluate(Result, path, op, JsonPath.ParseLoose(value), out _));
    }

    [Fact]
    public void Exists()
    {
        Assert.True(JsonPath.Evaluate(Result, "players[1]", "exists", null, out _));
        Assert.False(JsonPath.Evaluate(Result, "players[2]", "exists", null, out _));
        Assert.True(JsonPath.Evaluate(JsonNode.Parse("{\"a\":null}"), "a", "exists", null, out _));
    }

    [Fact]
    public void UnknownOpThrows() =>
        Assert.Throws<ToolException>(() => JsonPath.Evaluate(Result, "rtt", "~=", JsonValue.Create(1), out _));
}

public class RootTests
{
    [Fact]
    public void HashIsShortStableAndPathInsensitive()
    {
        var a = GameRoot.HashOf(GameRoot.Normalize(TestPaths.Here(@"E:\sample\artifacts\wt\mcp")));
        var b = GameRoot.HashOf(GameRoot.Normalize(TestPaths.Here(@"E:\Sample/Artifacts/wt/mcp/").Replace("E:", "e:")));
        Assert.Equal(a, b);
        Assert.Matches("^[0-9a-f]{6}$", a);
        Assert.NotEqual(a, GameRoot.HashOf(GameRoot.Normalize(TestPaths.Here(@"E:\sample\artifacts\wt\net"))));
    }

    [Fact]
    public void PipesAndPortsComeFromTheHash()
    {
        var root = new GameRoot(@"E:\sample\artifacts\wt\mcp", "00a1f3");
        Assert.Equal("sample-00a1f3-host", root.PipeFor("host"));
        Assert.Equal("sample-00a1f3-c2", root.PipeFor("c2"));
        Assert.Equal(28000 + 0xa1f3 % 1000, root.Port);
        Assert.Equal(28000, GameRoot.PortFor("000000"));
        Assert.Equal(28000 + 0xffffff % 1000, GameRoot.PortFor("ffffff"));
        for (var i = 0; i < 200; i++)
        {
            var port = GameRoot.PortFor(GameRoot.HashOf($@"C:\work\tree{i}"));
            Assert.InRange(port, 28000, 28999);
        }
    }

    [Fact]
    public void ResolveWalksUpToTheGameProject()
    {
        var dir = TestRoots.Make();
        var sub = Directory.CreateDirectory(Path.Combine(dir, "src", "game", "shared")).FullName;
        var root = GameRoot.Resolve(sub);
        Assert.Equal(GameRoot.Normalize(dir), root.Path);
        Assert.Equal(GameRoot.HashOf(root.Path), root.Hash);
        Assert.Throws<ToolException>(() => GameRoot.Resolve(Path.GetTempPath()));
    }

    [Fact]
    public void GameBuildAndRunSelectTheSameWindowsReleaseOutput()
    {
        var root = new GameRoot(@"E:\x", "000123");
        Assert.Equal(["--runtime", "win-x64"], Driver.GameRuntimeArgs("Release", true));
        var release = Driver.GameRunArgs(root, "Release", true, ["--hub"]);
        Assert.Equal(["run", "--no-build", "--no-launch-profile", "--project", root.Project,
            "-c", "Release", "--runtime", "win-x64", "--", "--hub"], release);
    }

    [Theory]
    [InlineData("Debug", true)]
    [InlineData("Debug", false)]
    [InlineData("Release", false)]
    public void GameBuildAndRunUseTheDefaultRuntimeElsewhere(string config, bool windows)
    {
        var root = new GameRoot(@"E:\x", "000123");
        Assert.Empty(Driver.GameRuntimeArgs(config, windows));
        Assert.DoesNotContain("--runtime", Driver.GameRunArgs(root, config, windows, []));
    }

    [Fact]
    public void GameArgsForHostAndClient()
    {
        var root = new GameRoot(@"E:\x", "000123");
        var host = Driver.GameArgs(root, "host", null, new JsonObject(), 4242);
        Assert.Equal(["--diag", "sample-000123-host", "--diag-parent", "4242", "--diag-idle", "600", "--name", "host", "--log-console", "--host", "28291", "--background", "--diag-fps", "60", "--mute"], host);

        // Silent unless sound is asked for.
        Assert.DoesNotContain("--mute", Driver.GameArgs(root, "host", null, new JsonObject { ["sound"] = true }, null));
        Assert.Contains("--mute", Driver.GameArgs(root, "host", null, new JsonObject { ["sound"] = false }, null));
        Assert.Throws<ToolException>(() => Driver.GameArgs(root, "host", null, new JsonObject { ["extraArgs"] = new JsonArray("--mute") }, null));

        // A window that takes focus only when asked for.
        Assert.DoesNotContain("--background", Driver.GameArgs(root, "host", null, new JsonObject { ["foreground"] = true }, null));
        Assert.DoesNotContain("--background", Driver.GameArgs(root, "host", null, new JsonObject { ["foreground"] = "true" }, null));
        Assert.Contains("--background", Driver.GameArgs(root, "host", null, new JsonObject { ["foreground"] = false }, null));

        // What nobody watches leaves the graphics card to who plays on it; who measures says so.
        static string? Fps(JsonObject a) => Driver.GameArgs(new GameRoot(@"E:\x", "000123"), "host", null, a, null).SkipWhile(x => x != "--diag-fps").ElementAtOrDefault(1);
        Assert.Null(Fps(new JsonObject { ["fps"] = 0 }));
        Assert.Null(Fps(new JsonObject { ["foreground"] = true }));
        Assert.Equal("144", Fps(new JsonObject { ["fps"] = 144 }));
        Assert.Equal("30", Fps(new JsonObject { ["fps"] = 30, ["foreground"] = true }));
        Assert.Throws<ToolException>(() => Fps(new JsonObject { ["fps"] = 5 }));
        Assert.Throws<ToolException>(() => Fps(new JsonObject { ["extraArgs"] = new JsonArray("--diag-fps", "0") }));

        var c1 = Driver.GameArgs(root, "c1", "host", new JsonObject { ["latency"] = 80, ["loss"] = 0.05, ["extraArgs"] = new JsonArray("--udp-local") }, null);
        Assert.DoesNotContain("--diag-parent", c1);
        Assert.Equal("127.0.0.1:28291", c1[c1.IndexOf("--connect") + 1]);
        Assert.Equal("80", c1[c1.IndexOf("--latency") + 1]);
        Assert.Equal("0.05", c1[c1.IndexOf("--loss") + 1]);
        Assert.Contains("--udp-local", c1);

        Assert.Equal(["--connect", "127.0.0.1:28291", "--title"], Driver.GameArgs(root, "c1", null, new JsonObject { ["title"] = true }, null).SkipWhile(x => x != "--connect").Take(3));
        Assert.Equal("0", Driver.GameArgs(root, "alone", null, [], null).SkipWhile(x => x != "--host").ElementAt(1));

        foreach (var no in new[] { "--lan", "--host", "--title" })
            Assert.Throws<ToolException>(() => Driver.GameArgs(root, "host", null, new JsonObject { ["extraArgs"] = new JsonArray(no) }, null));
        Assert.Throws<ToolException>(() => Driver.GameArgs(root, "host", null, new JsonObject { ["loss"] = 2 }, null));
    }

    [Fact]
    public void QuoteFollowsWindowsRules()
    {
        Assert.Equal("plain", Launcher.Quote("plain"));
        Assert.Equal("\"a b\"", Launcher.Quote("a b"));
        Assert.Equal("\"\"", Launcher.Quote(""));
        Assert.Equal("\"C:\\a b\\\\\"", Launcher.Quote("C:\\a b\\"));
        Assert.Equal("\"say \\\"hi\\\"\"", Launcher.Quote("say \"hi\""));
    }
}

public class LauncherTests
{
    static readonly bool Windows = OperatingSystem.IsWindows();
    static readonly string Shell = Windows ? "cmd.exe" : "/bin/sh";
    static readonly string[] ShellArgs = Windows ? ["/d", "/c"] : ["-c"];

    [Fact]
    public async Task RunCapturesOutputAndExitCode()
    {
        var log = Path.Combine(Path.GetTempPath(), "drive-test-" + Guid.NewGuid().ToString("N")[..8] + ".log");
        var code = await Launcher.RunAsync(Shell, [.. ShellArgs, Windows ? "echo out-line& echo err-line 1>&2& exit 3" : "echo out-line; echo err-line 1>&2; exit 3"], Path.GetTempPath(), log, TimeSpan.FromSeconds(20), CancellationToken.None);
        Assert.Equal(3, code);
        // Read shared, as the tools do: a process another test starts meanwhile can hold the log's handle.
        var text = Instances.LogTail(log, 20);
        Assert.Contains("out-line", text);
        Assert.Contains("err-line", text);
        File.Delete(log);
    }

    [Fact]
    public async Task RunTimesOutAndKills()
    {
        var log = Path.Combine(Path.GetTempPath(), "drive-test-" + Guid.NewGuid().ToString("N")[..8] + ".log");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var code = await Launcher.RunAsync(Shell, [.. ShellArgs, Windows ? "ping -n 30 127.0.0.1" : "sleep 30; true"], Path.GetTempPath(), log, TimeSpan.FromMilliseconds(500), CancellationToken.None);
        Assert.Null(code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void StartedProcessIsAliveUntilKilled()
    {
        var log = Path.Combine(Path.GetTempPath(), "drive-test-" + Guid.NewGuid().ToString("N")[..8] + ".log");
        var (pid, ticks) = Launcher.Start(Shell, [.. ShellArgs, Windows ? "ping -n 30 127.0.0.1" : "sleep 30; true"], Path.GetTempPath(), log);
        var rec = new InstanceRecord { Pid = pid, StartTicks = ticks };
        Assert.True(ticks != 0);
        Assert.True(rec.IsAlive());
        using (var p = System.Diagnostics.Process.GetProcessById(pid))
        {
            p.Kill(entireProcessTree: true);
            Assert.True(p.WaitForExit(5000));
        }
        Assert.False(rec.IsAlive());
        Assert.False(new InstanceRecord { Pid = pid, StartTicks = ticks + 1 }.IsAlive());
    }
}

public class CliTests
{
    [Fact]
    public void PositionalsAndOptions()
    {
        var a = Cli.ParseArgs(Driver.Find("game_start")!, ["c1", "--latency", "80", "--config=Release", "--root", @"E:\r"]);
        Assert.Equal("c1", a["name"]!.GetValue<string>());
        Assert.Equal(80, a["latency"]!.GetValue<int>());
        Assert.Equal("Release", a["config"]!.GetValue<string>());
        Assert.Equal(@"E:\r", a["root"]!.GetValue<string>());
    }

    [Fact]
    public void QueryExtraOptionsBecomeArgs()
    {
        var a = Cli.ParseArgs(Driver.Find("query")!, ["host", "log", "--since", "5", "--max", "20", "--level", "warn"]);
        Assert.Equal("log", a["cmd"]!.GetValue<string>());
        Assert.Equal("""{"since":5,"max":20,"level":"warn"}""", a["args"]!.ToJsonString());
    }

    [Fact]
    public void ExecTakesTheRestOfTheLine()
    {
        var a = Cli.ParseArgs(Driver.Find("exec")!, ["host", "setpos", "0", "1.5", "0"]);
        Assert.Equal("setpos 0 1.5 0", a["line"]!.GetValue<string>());
    }

    [Fact]
    public void WaitValueIsLooseJsonAndFlagsAreTrue()
    {
        var w = Cli.ParseArgs(Driver.Find("wait")!, ["c1", "net", "connected", "==", "true"]);
        Assert.True(w["value"]!.GetValue<bool>());
        var c = Cli.ParseArgs(Driver.Find("cmd")!, ["host", "--jump", "--forward", "1", "--frames", "30"]);
        Assert.True(c["jump"]!.GetValue<bool>());
        Assert.Equal(30, c["frames"]!.GetValue<int>());
    }

    [Fact]
    public void UnknownOptionIsAnErrorWhereThereIsNoArgs() =>
        Assert.Throws<ToolException>(() => Cli.ParseArgs(Driver.Find("game_stop")!, ["host", "--bogus", "1"]));

    [Fact]
    public void AnOptionWithoutItsDashesIsRefused()
    {
        Assert.Contains("--latency 80", Assert.Throws<ToolException>(() => Cli.ParseArgs(Driver.Find("game_start")!, ["latency=80"])).Message);
        Assert.Throws<ToolException>(() => Cli.ParseArgs(Driver.Find("game_start")!, ["c1", "--latency", "much"]));
        // Another program's words are its own.
        Assert.Equal("set name=x", Cli.ParseArgs(Driver.Find("exec")!, ["host", "set", "name=x"])["line"]!.GetValue<string>());
    }

    [Fact]
    public void EveryToolHasAValidSchemaAndHelp()
    {
        foreach (var t in Driver.All)
        {
            Assert.Equal("object", t.Schema["type"]!.GetValue<string>());
            var props = t.Schema["properties"]!.AsObject();
            foreach (var p in t.Positional) Assert.True(props.ContainsKey(p.TrimEnd('*')), $"{t.Name}: {p}");
            foreach (var r in t.Schema["required"]!.AsArray()) Assert.True(props.ContainsKey(r!.GetValue<string>()));
            Assert.Contains(t.Name, Cli.Help(t.Name));
        }
    }

    // A game's own build script goes before the engine's.
    [Fact]
    public void TheEditorIsBuiltByTheEnginesScriptUnlessTheGameHasItsOwn()
    {
        var root = new GameRoot(TestRoots.Make(), "000123");
        Assert.Equal(Path.Combine(root.Path, "src", "noz", "tools", "eng", "build-if-needed.ps1"), Driver.BuildScript(root));
        var own = Path.Combine(root.Path, "eng", "build-if-needed.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        File.WriteAllText(own, "");
        Assert.Equal(own, Driver.BuildScript(root));
        Directory.Delete(root.Path, true);
    }

    // An import at work, or one that was cut off, leaves assets.importing: nothing starts on such assets.
    [Fact]
    public async Task AssetsThatAreNotFinishedAreImported()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = GameRoot.Resolve(TestRoots.Make());
        File.WriteAllText(Path.Combine(root.Path, "import.cmd"), "@del \"%~dp0artifacts\\assets.importing\"\r\n");
        Assert.Null(await Driver.EnsureImported(root, default));
        File.WriteAllText(root.ImportedAssets + ".importing", "process 1");
        Assert.Contains("was not finished", await Driver.EnsureImported(root, default));
        Assert.Null(await Driver.EnsureImported(root, default));
        Directory.Delete(root.Path, true);
    }
}

public static class TestRoots
{
    // A folder that looks like a Sample working copy (it has the game project file), its assets
    // imported (artifacts/assets, so no tool imports first).
    public static string Make()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drive-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(dir, "src", "platform", "desktop"));
        File.WriteAllText(Path.Combine(dir, "src", "platform", "desktop", "Sample.Desktop.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(dir, "artifacts", "assets"));
        return dir;
    }
}
