//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Drive.Tests;

// The editor tools against a fake editor: a record pointing at this test process (nothing is
// launched or killed) and a FakeGame serving the editor's pipe with the live channel's answers.
[Collection("state")]
public class EditorToolTests : IDisposable
{
    readonly string _root = TestRoots.Make();
    readonly GameRoot _gameRoot;

    public EditorToolTests()
    {
        Instances.StateDir = Path.Combine(Path.GetTempPath(), "drive-test-state-" + Guid.NewGuid().ToString("N")[..8]);
        _gameRoot = GameRoot.Resolve(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
        try { Directory.Delete(Instances.StateDir, true); } catch { }
    }

    void Register()
    {
        using var self = Process.GetCurrentProcess();
        Apps.Save(new InstanceRecord
        {
            Name = Driver.EditorName, Root = _gameRoot.Path, Hash = _gameRoot.Hash, Pid = self.Id, StartTicks = self.StartTime.ToUniversalTime().Ticks,
            Pipe = _gameRoot.PipeFor(Driver.EditorName), Config = "", Log = Path.Combine(Instances.StateDir, "editor.log"), StartedUtc = DateTime.UtcNow,
        });
    }

    Task<ToolResult> Call(string tool, JsonObject args)
    {
        args["root"] = _root;
        return Driver.CallAsync(tool, args, CancellationToken.None);
    }

    // What the editor answers a `run`: each step ok, its log, a `shot` step's picture written and listed.
    static JsonObject Answer(JsonObject? args, string? failOn = null, JsonObject? state = null)
    {
        var steps = new JsonArray();
        var shots = new JsonArray();
        var ok = true;
        foreach (var s in args?["steps"] as JsonArray ?? [])
        {
            var line = s!.GetValue<string>();
            var row = new JsonObject { ["step"] = line, ["ok"] = true, ["ms"] = 1.5, ["frames"] = 1 };
            if (line == failOn)
            {
                row["ok"] = false;
                row["error"] = "no widget 'x'";
                steps.Add(row);
                ok = false;
                break;
            }
            if (line.StartsWith("shot ", StringComparison.Ordinal))
            {
                var path = (line.EndsWith(" nogrid", StringComparison.Ordinal) ? line[5..^7] : line[5..]).Trim('"');
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var image = new Image<Rgba32>(64, 40, new Rgba32(10, 20, 30))) image.SaveAsPng(path);
                row["log"] = new JsonArray($"script: saved {path} (64x40)");
                shots.Add(path);
            }
            else if (line == "state") row["result"] = state?.DeepClone() ?? new JsonObject { ["document"] = "crate" };
            else row["log"] = new JsonArray("script: " + line, "warning: something");
            steps.Add(row);
        }
        var o = new JsonObject { ["ok"] = ok, ["ms"] = 12.0, ["frames"] = 3, ["steps"] = steps };
        if (!ok) o["error"] = $"{failOn}: no widget 'x'";
        if (shots.Count > 0) o["shots"] = shots;
        return o;
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LevelCheckKeepsTheOpenDocumentAndChecksThePreview(bool draft)
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        var request = new JsonObject { ["skipBake"] = draft };
        if (!draft) request["effects"] = 9;
        var r = await Call("level_check", request);
        Assert.False(r.IsError, r.Texts[0]);
        var lines = JsonNode.Parse(Assert.Single(editor.Requests))!["args"]!["steps"]!.AsArray().Select(x => x!.ToString()).ToArray();
        Assert.Equal("level expect unmodified", lines[0]);
        Assert.Contains("level expect canonical", lines);
        Assert.Contains("level expect pieces", lines);
        Assert.Contains("view3d shading material", lines);
        Assert.Contains("level effects reload", lines);
        Assert.Contains(draft ? "level effects expect ok" : "level effects expect 9", lines);
        Assert.Equal(!draft, lines.Contains("level expect bake current"));
        Assert.DoesNotContain(lines, s => s.StartsWith("save") || s.StartsWith("open"));
        Assert.Single(r.Images);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task LevelClearanceChecksNamedPropsOrAWorldBoxWithoutChangingTheDocument()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        foreach (var invalid in new[]
        {
            new JsonObject(),
            new JsonObject { ["box"] = new JsonArray(0, 0, 0, 1, 1, 0) },
            new JsonObject { ["box"] = new JsonArray(0, "x", 0, 1, 1, 1) },
            new JsonObject { ["around"] = "a", ["box"] = new JsonArray(0, 0, 0, 1, 1, 1) },
            new JsonObject { ["around"] = "a", ["margin"] = -0.1 },
            new JsonObject { ["around"] = "a", ["against"] = "b\nsave" }
        }) Assert.True((await Call("level_clearance", invalid)).IsError);
        Assert.Empty(editor.Requests);
        var prop = new JsonObject { ["around"] = "truck_1", ["against"] = "case_1, case_2", ["margin"] = 0.25, ["requireClear"] = true };
        Assert.False((await Call("level_clearance", prop)).IsError);
        var box = new JsonObject { ["box"] = new JsonArray(-2, 0, 4, 3, 2.5, 14) };
        Assert.False((await Call("level_clearance", box)).IsError);
        var steps = editor.Requests.Select(r => JsonNode.Parse(r)!["args"]!["steps"]!.AsArray().Select(s => s!.ToString()).ToArray()).ToArray();
        Assert.Equal(["level expect pieces", "level clearance around truck_1 0.25 case_1,case_2 expect-clear"], steps[0]);
        Assert.Equal(["level expect pieces", "level clearance box -2 0 4 3 2.5 14 0 all"], steps[1]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task SeamsAndSupportsValidateGeometryRequestsBeforeUsingTheEditor()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        Assert.True((await Call("level_seams", new JsonObject { ["around"] = "rail", ["against"] = "deck\nsave" })).IsError);
        Assert.True((await Call("level_seams", new JsonObject { ["around"] = "rail", ["margin"] = -1 })).IsError);
        foreach (var invalid in new[] { "*", "rail**", "rail,", "rail,*post", "rail*\nsave" })
            Assert.True((await Call("level_seams", new JsonObject { ["around"] = invalid })).IsError);
        Assert.True((await Call("level_support", new JsonObject { ["points"] = new JsonArray(new JsonArray(0, 1)) })).IsError);
        var check = new JsonObject
        {
            ["points"] = new JsonArray(new JsonArray(1, 2, 3), new JsonArray(-1, 2, 3)),
            ["radius"] = 0.05, ["relativeTo"] = "rail\nsave", ["against"] = "deck", ["requireSupported"] = true
        };
        Assert.True((await Call("level_support", check)).IsError);
        Assert.Empty(editor.Requests);
        check["relativeTo"] = "rail";
        Assert.False((await Call("level_support", check)).IsError);
        Assert.False((await Call("level_seams", new JsonObject { ["around"] = "rail", ["requireClear"] = true,
            ["box"] = new JsonArray(1, 2, -3, 4, 5, 6) })).IsError);
        Assert.False((await Call("level_seams", new JsonObject { ["around"] = "rail, post_*" })).IsError);
        Assert.False((await Call("level_seams", new JsonObject { ["around"] = "all", ["requireClear"] = true })).IsError);
        var steps = editor.Requests.Select(r => JsonNode.Parse(r)!["args"]!["steps"]!.AsArray().Select(s => s!.ToString()).ToArray()).ToArray();
        Assert.Equal(["level expect pieces", "level support rail deck 0.05 0.003 1 2 3 -1 2 3 expect-supported"], steps[0]);
        Assert.Equal(["level expect pieces", "level seams rail 0.0001 all box 1 2 -3 4 5 6 expect-clear"], steps[1]);
        Assert.Equal(["level expect pieces", "level seams rail,post_* 0.0001 all"], steps[2]);
        Assert.Equal(["level expect pieces", "level seams all 0.0001 all expect-clear"], steps[3]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task LevelShotsSendsAnAxisAnEyeOrAMarker()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        foreach (var invalid in new JsonObject[]
        {
            new() { ["from"] = "up" },
            new() { ["from"] = "x", ["eye"] = new JsonArray(1, 2, 3, 4, 5) },
            new() { ["eye"] = new JsonArray(1, 2, 3) },
            new() { ["eye"] = new JsonArray(1, 2, 3, "4\nsave", 5) },
            new() { ["marker"] = "qa_nave\nsave" },
            new() { ["marker"] = "all", ["from"] = "x" },
            new() { ["marker"] = "qa_nave", ["eye"] = new JsonArray(1, 2, 3, 4, 5) },
            new() { ["names"] = "trace_a\nsave" },
            new() { ["min"] = -1 },
            new() { ["box"] = new JsonArray(1, 0, 0, 0, 1, 1) },
            new() { ["recheck"] = true },
            new() { ["from"] = "-x", ["recheck"] = true },
        }) Assert.True((await Call("level_shots", invalid)).IsError);
        Assert.Empty(editor.Requests);
        Assert.False((await Call("level_shots", new JsonObject())).IsError);
        Assert.False((await Call("level_shots", new JsonObject { ["from"] = "-y", ["names"] = "trace_a, pit_gate", ["min"] = 0.2, ["box"] = new JsonArray(0, 0, 0, 1, 1, 1) })).IsError);
        Assert.False((await Call("level_shots", new JsonObject { ["eye"] = new JsonArray(1, 1.6, -3, 90, -5.5) })).IsError);
        Assert.False((await Call("level_shots", new JsonObject { ["marker"] = "qa_nave", ["min"] = 0.3 })).IsError);
        var steps = editor.Requests.Select(r => JsonNode.Parse(r)!["args"]!["steps"]!.AsArray().Select(s => s!.ToString()).ToArray()).ToArray();
        Assert.Equal("level shots marker qa_nave min 0.3", steps[3][1]);
        Assert.Equal(["level expect pieces", "level shots all"], steps[0]);
        Assert.Equal("level shots -y names trace_a,pit_gate min 0.2 box 0 0 0 1 1 1", steps[1][1]);
        Assert.Equal("level shots eye 1 1.6 -3 90 -5.5", steps[2][1]);
        Assert.False((await Call("level_shots", new JsonObject { ["from"] = "walk", ["names"] = "hangar" })).IsError);
        Assert.Equal("level shots walk names hangar", JsonNode.Parse(editor.Requests[^1])!["args"]!["steps"]![1]!.ToString());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task LevelShotsAsksForTheRecheckOnlyWhenTold()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        foreach (var asked in new JsonObject[]
        {
            new() { ["marker"] = "all", ["recheck"] = true },
            new() { ["marker"] = "qa_nave", ["names"] = "trace_a", ["min"] = 0.3, ["box"] = new JsonArray(0, 0, 0, 1, 1, 1), ["recheck"] = true },
            new() { ["eye"] = new JsonArray(1, 1.6, -3, 90, -5.5, 10), ["recheck"] = true },
            new() { ["from"] = "view", ["recheck"] = true },
            new() { ["marker"] = "all", ["recheck"] = false },
        }) Assert.False((await Call("level_shots", asked)).IsError);
        Assert.Equal(
        [
            "level shots marker all recheck",
            "level shots marker qa_nave names trace_a min 0.3 box 0 0 0 1 1 1 recheck",
            "level shots eye 1 1.6 -3 90 -5.5 10 recheck",
            "level shots view recheck",
            "level shots marker all",
        ], editor.Requests.Select(r => JsonNode.Parse(r)!["args"]!["steps"]![1]!.ToString()).ToArray());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task LevelSupportSendsTheWorldNormalSeparatelyFromLocalContactPoints()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        var check = new JsonObject
        {
            ["points"] = new JsonArray(new JsonArray(-0.3, 2, 0), new JsonArray(-0.3, 3, -0.1)),
            ["relativeTo"] = "breaker_1", ["against"] = "wall_4_6", ["radius"] = 0.02, ["requireSupported"] = true
        };
        foreach (var invalid in new[] { "null", "[]", "[0,0]", "[0,0,0]", "[1,0,0,0]", "[1,null,0]",
                     "[0,1e100,0]", """[1,0,"0 save"]""" })
        {
            check["normal"] = JsonNode.Parse(invalid);
            Assert.True((await Call("level_support", check)).IsError);
        }
        Assert.Empty(editor.Requests);
        check["normal"] = new JsonArray(-2, 0, 0);
        Assert.False((await Call("level_support", check)).IsError);
        var steps = JsonNode.Parse(Assert.Single(editor.Requests))!["args"]!["steps"]!.AsArray();
        Assert.Equal("level support breaker_1 wall_4_6 0.02 0.003 normal -2 0 0 -0.3 2 0 -0.3 3 -0.1 expect-supported",
            steps[1]!.ToString());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task LevelCheckPropagatesAFailedEffectCheck()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (_, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args, "level effects expect 2"))));
        var r = await Call("level_check", new JsonObject { ["effects"] = 2 });
        Assert.True(r.IsError);
        Assert.Contains("level effects expect 2", r.Texts[0]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ExecSendsStepsAndReturnsEachStepAndItsPictures()
    {
        Register();
        var sent = new List<JsonObject>();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (cmd, args) =>
        {
            lock (sent) sent.Add(new JsonObject { ["cmd"] = cmd, ["args"] = args?.DeepClone() });
            return Task.FromResult<JsonObject?>(cmd == "run" ? FakeGame.Ok(Answer(args)) : FakeGame.Fail("unknown"));
        });

        var r = await Call("editor_exec", new JsonObject { ["steps"] = new JsonArray("open crate", "state", "shot {out}/a.png") });
        Assert.False(r.IsError, r.Texts[0]);
        var o = JsonNode.Parse(r.Texts[^1])!.AsObject();
        var outDir = o["out"]!.GetValue<string>();
        // {out} became a folder of its own, in the step the editor got.
        Assert.Equal($"shot {outDir}/a.png", sent[0]["args"]!["steps"]![2]!.GetValue<string>());
        var steps = o["steps"]!.AsArray();
        Assert.Equal(3, steps.Count);
        Assert.Equal(["open crate", "warning: something"], steps[0]!["log"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("crate", steps[1]!["result"]!["document"]!.GetValue<string>());
        Assert.Null(steps[2]!["log"]);                       // the editor's own "saved" echo is dropped
        Assert.Single(r.Images);
        Assert.EndsWith("a.png", o["pictures"]![0]!["path"]!.GetValue<string>());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AFailedStepIsTheToolsErrorWithWhatRanBeforeIt()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (cmd, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args, failOn: "clicktext x"))));
        var r = await Call("editor_exec", new JsonObject { ["steps"] = new JsonArray("log a", "clicktext x", "save") });
        Assert.True(r.IsError);
        var o = JsonNode.Parse(r.Texts[^1])!.AsObject();
        Assert.Equal("clicktext x: no widget 'x'", o["error"]!.GetValue<string>());
        Assert.Equal(2, o["steps"]!.AsArray().Count);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ScreenshotIsAFrameThenAShot()
    {
        Register();
        await using var editor = new FakeGame(_gameRoot.PipeFor(Driver.EditorName), (cmd, args) => Task.FromResult<JsonObject?>(FakeGame.Ok(Answer(args))));
        var save = Path.Combine(_root, "artifacts", "shots", "e.png");
        var r = await Call("editor_screenshot", new JsonObject { ["saveTo"] = save, ["frames"] = 3 });
        Assert.False(r.IsError, r.Texts[0]);
        Assert.True(File.Exists(save));
        Assert.Single(r.Images);
        var steps = JsonNode.Parse(r.Texts[^1])!["steps"]!.AsArray().Select(s => s!["step"]!.GetValue<string>()).ToList();
        Assert.Equal(["frames 3", $"shot \"{save}\""], steps);
    }

    static JsonObject VfxAnswer(JsonObject? args, string effect, string? problem = null)
    {
        var response = Answer(args);
        var time = 0d;
        foreach (var step in response["steps"]!.AsArray())
        {
            var line = step!["step"]!.ToString();
            if (line.StartsWith("vfx at ")) time = double.Parse(line.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
            if (line != "state") continue;
            step["result"] = new JsonObject
            {
                ["document"] = effect,
                ["vfx"] = new JsonObject
                {
                    ["ready"] = true, ["errors"] = 0, ["particles"] = 14, ["trails"] = 2, ["peak"] = 19, ["previewRadius"] = 2.25,
                    ["dropped"] = 0, ["collisions"] = 3, ["time"] = time, ["preview"] = new JsonArray(0, 0, 64, 40),
                    ["hidden"] = problem == "hidden" ? new JsonArray("dust") : new JsonArray(),
                    ["missing"] = problem == "missing" ? new JsonArray("texture/vfx_flash") : new JsonArray()
                }
            };
        }
        return response;
    }

    [Fact]
    public async Task WithoutAnEditorTheToolsSaySo()
    {
        var r = await Call("editor_exec", new JsonObject { ["steps"] = new JsonArray("state") });
        Assert.True(r.IsError);
        Assert.Contains("editor_start first", r.Texts[0]);
        // And game_list shows a running one beside the games.
        Register();
        var list = await Call("game_list", []);
        Assert.Contains("\"name\":\"editor\"", list.Texts[0]);
    }

    [Fact]
    public void ChangesAreWhatGitSeesDifferently()
    {
        var before = new JsonObject { ["a.cs"] = " M 11111111", ["b.meta"] = " M 22222222", ["gone.txt"] = "?? 33333333" };
        var after = new JsonObject { ["a.cs"] = " M 11111111", ["b.meta"] = " M 99999999", ["src/game/GameAssets.cs"] = " M 44444444" };
        Assert.Equal(["b.meta", "gone.txt", "src/game/GameAssets.cs"], Driver.ChangedSince(before, after));
    }
    // editor_start's snapshot: git in the root, its stdin its own and closed (never the server's,
    // the MCP channel, which hung every editor_start: Driver.GitStatusAsync), a new file listed.
    [Fact]
    public async Task GitStatusListsWhatChangedWithItsOwnStdin()
    {
        var git = await Processes.RunAsync("git", ["init", "-q", _root], _root, TimeSpan.FromSeconds(30), default);
        Assert.Equal(0, git.Code);
        File.WriteAllText(Path.Combine(_root, "new.txt"), "x");
        var status = await Driver.GitStatusAsync(_gameRoot, default);
        Assert.StartsWith("?? ", status["new.txt"]!.GetValue<string>());
        // The engine's own repository inside: its files one by one too.
        var engine = Path.Combine(_root, "src", "noz");
        Directory.CreateDirectory(engine);
        Assert.Equal(0, (await Processes.RunAsync("git", ["init", "-q", engine], _root, TimeSpan.FromSeconds(30), default)).Code);
        File.WriteAllText(Path.Combine(engine, "saved.mesh"), "x");
        status = await Driver.GitStatusAsync(_gameRoot, default);
        Assert.StartsWith("?? ", status["src/noz/saved.mesh"]!.GetValue<string>());
        // A child that reads its stdin to the end gets nothing at once: it is not left open.
        var empty = await Processes.RunAsync("git", ["hash-object", "--stdin"], _root, TimeSpan.FromSeconds(20), default);
        Assert.Equal("e69de29bb2d1d6434b8b29ae775ad8c2e48c5391", empty.Stdout.Trim());
    }

    // No helper process of the server inherits its stdin: each is given its own (a closed pipe or NUL).
    [Fact]
    public void NoChildProcessInheritsTheServersStdin()
    {
        var bad = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(TestRepo.Root(), "NoZ.Drive"), "*.cs"))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("new ProcessStartInfo") && !lines[i].Contains("new System.Diagnostics.ProcessStartInfo")) continue;
                var near = string.Join("\n", lines.Skip(i).Take(6));
                if (!near.Contains("RedirectStandardInput = true") && !near.Contains("< /dev/null")) bad.Add($"{Path.GetFileName(file)}:{i + 1}");
            }
        }
        Assert.Empty(bad);
    }
}
