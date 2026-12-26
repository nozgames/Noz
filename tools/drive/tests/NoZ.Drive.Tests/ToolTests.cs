//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace NoZ.Drive.Tests;

// The tools end to end against a fake game: an instance record that points at a live process (this
// test process, so nothing is launched or killed) and at a FakeGame serving the instance's pipe.
// One class, so its tests run one after another (Instances.StateDir is static), and one collection
// with the other class that moves it (RigToolsEndToEndTests).
[Collection("state")]
public class ToolTests : IDisposable
{
    readonly string _root = TestRoots.Make();
    readonly GameRoot _gameRoot;

    public ToolTests()
    {
        Instances.StateDir = Path.Combine(Path.GetTempPath(), "drive-test-state-" + Guid.NewGuid().ToString("N")[..8]);
        _gameRoot = GameRoot.Resolve(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
        try { Directory.Delete(Instances.StateDir, true); } catch { }
    }

    InstanceRecord Register(string name, int? pid = null)
    {
        using var self = Process.GetCurrentProcess();
        var rec = new InstanceRecord
        {
            Name = name, Root = _gameRoot.Path, Hash = _gameRoot.Hash, Pid = pid ?? self.Id,
            StartTicks = pid == null ? self.StartTime.ToUniversalTime().Ticks : 0,
            Pipe = _gameRoot.PipeFor(name), Port = _gameRoot.Port, Log = Path.Combine(Instances.StateDir, name + ".log"),
            StartedUtc = DateTime.UtcNow,
        };
        Instances.Save(rec);
        return rec;
    }

    // A shell whose %TEMP% is another one than the server's finds the same games.
    [Fact]
    public void The_list_of_what_runs_does_not_go_by_the_temp_folder()
    {
        var (state, variable) = (Instances.StateDir, OperatingSystem.IsWindows() ? "TMP" : "TMPDIR");
        var temp = Environment.GetEnvironmentVariable(variable);
        try
        {
            Assert.Equal(state, Instances.ListsDir);
            Instances.StateDir = null!;
            var lists = Instances.ListsDir;
            Environment.SetEnvironmentVariable(variable, _root);
            Instances.StateDir = null!;
            Assert.StartsWith(Path.TrimEndingDirectorySeparator(_root), Instances.StateDir);
            Assert.Equal(lists, Instances.ListsDir);
            Assert.StartsWith(lists, Apps.Dir);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, temp);
            Instances.StateDir = state;
        }
    }

    Task<ToolResult> Call(string tool, JsonObject args)
    {
        args["root"] = _root;
        return Driver.CallAsync(tool, args, CancellationToken.None);
    }

    // On a full PC a game's pipe, or this program, can take seconds: a game that lives is waited for.
    [Fact, Trait("Binds", "loopback")]
    public async Task AGameThatLivesIsWaitedForAndOneThatIsGoneIsNot()
    {
        Register("host");
        var asked = Call("query", new JsonObject { ["name"] = "host", ["cmd"] = "log" });
        await Task.Delay(TimeSpan.FromSeconds(6));
        Assert.False(asked.IsCompleted);
        await using (new FakeGame(_gameRoot.PipeFor("host"), (cmd, args) => Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["echo"] = cmd }))))
            Assert.Equal("""{"echo":"log"}""", (await asked).Texts[0]);

        var lives = true;
        var reached = DiagClient.ConnectAsync(_gameRoot.PipeFor("c1"), TimeSpan.FromMinutes(1), () => lives);
        await Task.Delay(300);
        lives = false;
        await Assert.ThrowsAsync<ProcessGoneException>(() => reached.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    // A tool that builds and starts takes its turn: the next one waits.
    [Fact]
    public async Task ABuildWaitsForTheOneBeforeIt()
    {
        var first = await Instances.BuildTurn(_gameRoot, default);
        var second = Instances.BuildTurn(_gameRoot, default);
        await Task.Delay(400);
        Assert.False(second.IsCompleted);
        first.Dispose();
        (await second.WaitAsync(TimeSpan.FromSeconds(10))).Dispose();
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task QueryPassesAnyCommandThrough()
    {
        Register("host");
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (cmd, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["echo"] = cmd, ["since"] = args?["since"]?.DeepClone() })));
        var r = await Call("query", new JsonObject { ["name"] = "host", ["cmd"] = "log", ["args"] = new JsonObject { ["since"] = 3 } });
        Assert.False(r.IsError, r.Texts[0]);
        Assert.Equal("""{"echo":"log","since":3}""", r.Texts[0]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task CmdCapturesTransientFeedbackOnSuccessOnly()
    {
        Register("host");
        var calls = new List<string>();
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (cmd, args) =>
        {
            calls.Add(cmd);
            if (cmd == "cmd" && args!.ContainsKey("reload"))
                return Task.FromResult<JsonObject?>(FakeGame.Fail("busy"));
            if (cmd == "frame")
            {
                using var image = new Image<Rgba32>(args!["width"]!.GetValue<int>(), 48);
                image.SaveAsPng(args["path"]!.ToString());
            }
            return Task.FromResult<JsonObject?>(FakeGame.Ok(args?.DeepClone().AsObject()));
        });
        var input = new JsonObject
        {
            ["name"] = "host", ["frames"] = 7, ["attack"] = true, ["width"] = 0,
            ["saveTo"] = "shots/hit.png"
        };
        Assert.True((await Call("cmd", input)).IsError);
        Assert.Empty(calls);
        input["width"] = 96;
        var r = await Call("cmd", input);
        Assert.False(r.IsError, r.Texts[0]);
        Assert.Equal(["cmd", "frame"], calls);
        Assert.Equal("""{"attack":true,"frames":7}""", r.Texts[0]);
        Assert.NotNull(r.Png);
        using var shot = Image.Load<Rgba32>(Path.Combine(_root, "shots", "hit.png"));
        Assert.Equal(96, shot.Width);
        var failed = await Call("cmd", new JsonObject { ["name"] = "host", ["reload"] = true, ["capture"] = true });
        Assert.True(failed.IsError);
        Assert.Equal(["cmd", "frame", "cmd"], calls);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TypedCmdAndExecBuildTheirArgs()
    {
        Register("c1");
        await using var game = new FakeGame(_gameRoot.PipeFor("c1"), (cmd, args) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["cmd"] = cmd, ["args"] = args?.DeepClone() })));
        var r = await Call("cmd", new JsonObject { ["name"] = "c1", ["forward"] = 1, ["jump"] = true, ["frames"] = 10 });
        Assert.Equal("""{"cmd":"cmd","args":{"forward":1,"jump":true,"frames":10}}""", r.Texts[0]);
        // In the schema's order, not the call's.
        r = await Call("cmd", new JsonObject { ["name"] = "c1", ["attack"] = "true", ["crouch"] = true, ["frames"] = 5 });
        Assert.Equal("""{"cmd":"cmd","args":{"crouch":true,"attack":true,"frames":5}}""", r.Texts[0]);
        r = await Call("cmd", new JsonObject { ["name"] = "c1", ["weapon"] = "sidearm", ["attack"] = true, ["frames"] = 3 });
        Assert.Equal("""{"cmd":"cmd","args":{"attack":true,"weapon":"sidearm","frames":3}}""", r.Texts[0]);
        r = await Call("cmd", new JsonObject { ["name"] = "c1", ["jump"] = false });
        Assert.Equal("""{"cmd":"cmd","args":{"jump":false,"frames":60}}""", r.Texts[0]);
        r = await Call("exec", new JsonObject { ["name"] = "c1", ["line"] = "setpos 0 1 0" });
        Assert.Equal("""{"cmd":"exec","args":{"line":"setpos 0 1 0"}}""", r.Texts[0]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task GameErrorIsAToolError()
    {
        Register("host");
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (_, _) => Task.FromResult<JsonObject?>(FakeGame.Fail("no such command")));
        var r = await Call("query", new JsonObject { ["name"] = "host", ["cmd"] = "nope" });
        Assert.True(r.IsError);
        Assert.Equal("error: no such command", r.Texts[0]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task WaitPollsUntilTheConditionHolds()
    {
        Register("host");
        var asked = 0;
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (_, _) =>
        {
            var players = new JsonArray { new JsonObject { ["name"] = "host" } };
            if (++asked >= 3) players.Add(new JsonObject { ["name"] = "c1" });
            return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["players"] = players }));
        });
        var r = await Call("wait", new JsonObject
        {
            ["name"] = "host", ["cmd"] = "players", ["path"] = "players.length", ["op"] = ">=", ["value"] = 2, ["timeoutSeconds"] = 60,
        });
        Assert.False(r.IsError, r.Texts[0]);
        var report = JsonNode.Parse(r.Texts[0])!;
        Assert.True(report["met"]!.GetValue<bool>());
        Assert.Equal(2, report["value"]!.GetValue<int>());
        Assert.Equal(3, report["polls"]!.GetValue<int>());
        Assert.True(report["elapsed"]!.GetValue<double>() > 0);
        Assert.True(game.Connections == 1, "wait reuses one connection");
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task WaitReportsNotMetAfterTimeout()
    {
        Register("host");
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (_, _) =>
            Task.FromResult<JsonObject?>(new JsonObject { ["ok"] = true, ["result"] = new JsonObject { ["connected"] = false }, ["errors"] = new JsonArray("warning: still connecting") }));
        var sw = Stopwatch.StartNew();
        var r = await Call("wait", new JsonObject
        {
            ["name"] = "host", ["cmd"] = "net", ["path"] = "connected", ["op"] = "==", ["value"] = true, ["timeoutSeconds"] = 0.5, ["intervalMs"] = 50,
        });
        Assert.True(r.IsError);
        Assert.InRange(sw.Elapsed.TotalSeconds, 0.45, 3);
        Assert.Contains("not met", r.Texts[0]);
        Assert.Contains("\"met\":false", r.Texts[0]);
        Assert.Contains("\"result\":{\"connected\":false}", r.Texts[0]);
        Assert.Contains("warning: still connecting", r.Texts[0]);
    }

    string CameraNote(string fov = "77.5", string app = "game", string id = "20261216-132943-game", string level = "bridge")
    {
        var dir = Path.Combine(_root, "artifacts", "notes", id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "note.md"), "check the rim");
        File.WriteAllText(Path.Combine(dir, "state.json"), $$$"""
            {"app":"{{{app}}}", "goBack":[{"command":"quit"}], "state":{
              "level":{"name":"{{{level}}}"}, "player":{"origin":[1,2,3]},
              "camera":{"origin":[-3.6038,1.3164,7.6246],"angles":[-5.96,-41.47,0],"fovY":{{{fov}}}} }}
            """);
        return dir;
    }

    FakeGame CaptureGame(List<string> actions, bool fail = false, JsonObject? walkthrough = null) =>
        new(_gameRoot.PipeFor("host"), (cmd, args) =>
        {
            if (cmd == "exec")
            {
                var line = args!["line"]!.ToString();
                actions.Add(line);
                return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["reply"] = line + " ok" }));
            }
            if (cmd == "frame" && !fail)
            {
                using var image = new Image<Rgba32>(160, 80, new Rgba32(255, 0, 0));
                for (var y = 0; y < 80; y++)
                for (var x = 40; x < 120; x++)
                    image[x, y] = new Rgba32(0, (byte)(y * 3), 255);
                image.SaveAsPng(args!["path"]!.ToString());
            }
            return Task.FromResult<JsonObject?>(cmd switch
            {
                "mapqa" when walkthrough != null => FakeGame.Ok(walkthrough.DeepClone()),
                "level" => FakeGame.Ok(new JsonObject
                {
                    ["name"] = "bridge",
                    ["generation"] = 42,
                    ["local"] = new JsonObject { ["freecam"] = new JsonArray(1, 2, 3, -4, 5, 0), ["hideHud"] = false,
                        ["hideViewModel"] = false, ["levelChanges"] = 1, ["revision"] = 1, ["stillReady"] = true },
                    ["pictureCamera"] = new JsonArray(7, 8, 9, -3, 30, 50)
                }),
                "frame" when !fail => FakeGame.Ok(null),
                _ => FakeGame.Fail($"failed {cmd}")
            });
        });

    string WriteLevel(string name, string nodes)
    {
        var path = Path.Combine(_root, "assets", "level", "ch1", name + ".level");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "version 1\n" + nodes + "\n");
        return path;
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task SoundTakeChecksOnlyNewEventsPreservesRepeatsAndWritesBrowserPcm()
    {
        Register("host");
        var started = false;
        var trigger = false;
        var inputs = new List<JsonObject>();
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (cmd, args) =>
        {
            if (cmd == "cmd")
            {
                Assert.True(started && trigger);
                inputs.Add(args!);
                return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject()));
            }
            if (cmd == "sounds")
            {
                var rows = new JsonArray();
                foreach (var reason in started ? new[] { "bellOld", "bellReady", "other", "bellPulse", "bellPulse" } : ["bellOld"])
                    rows.Add(new JsonObject { ["reason"] = reason, ["played"] = true });
                return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["total"] = 100 + rows.Count, ["sounds"] = rows }));
            }
            var line = args!["line"]!.ToString();
            var reply = line;
            if (line == "spatial capture 1") { started = true; reply = "spatial capture: recording 1 s"; }
            if (line == "key e") trigger = started;
            const string save = "spatial capture save ";
            if (line.StartsWith(save, StringComparison.Ordinal))
            {
                using var w = new BinaryWriter(File.Create(line[save.Length..]));
                const int bytes = 44100 * 8;
                w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
                w.Write(16); w.Write((short)3); w.Write((short)2);
                w.Write(44100); w.Write(bytes); w.Write((short)8); w.Write((short)32);
                w.Write("data"u8); w.Write(bytes); w.Write(0.75f); w.Write(new byte[bytes - 4]);
            }
            return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["reply"] = reply }));
        });
        var a = new JsonObject { ["name"] = "host", ["seconds"] = 1, ["trigger"] = "key e", ["out"] = "take",
            ["prefix"] = "bell", ["expect"] = "bellReady,bellPulse,bellPulse" };
        foreach (var invalid in new[]
        {
            """[{"atMs":0,"frames":1},{"atMs":10,"frames":8,"name":"c1"}]""",
            """[{"atMs":0,"frames":3,"capture":true}]""", """[{"atMs":0,"frames":3,"width":1200}]""",
            """[{"atMs":45,"frames":2},{"atMs":4,"frames":8}]""",
            """[{"atMs":0,"frames":3,"crouch":true,"jump":true}]""", """[{"atMs":1000,"frames":4}]""", """[{"atMs":8,"attack":true}]""",
            """[{"atMs":0,"frames":1,"attack":"false"}]""", """[{"atMs":0,"frames":3,"pitch":101}]""",
            """[{"atMs":0,"frames":1,"weapon":"sidearm"},{"atMs":10,"frames":1,"weapon":"spoon"}]""",
            """[{"atMs":0,"frames":1,"weapon":"PRIMARY"}]""", """[{"atMs":0,"frames":1,"weapon":" toggle "}]""",
            """[{"atMs":0,"frames":1,"weapon":2}]""", """[{"atMs":0,"frames":1,"weapon":true}]""",
            """[{"atMs":0,"frames":1,"weapon":null}]""", """[{"atMs":0,"frames":1,"weapon":["sidearm"]}]"""
        })
        {
            a["inputs"] = JsonNode.Parse(invalid);
            Assert.True((await Call("sound_take", a)).IsError);
            Assert.False(started);
        }
        a["inputs"] = JsonNode.Parse("""
            [{"atMs":0,"frames":2,"attack":true,"aimAt":42,"weapon":"sidearm"},
             {"atMs":40,"frames":1,"reload":true},{"atMs":80,"frames":2,"weapon":"primary"},
             {"atMs":180,"frames":1,"weapon":"toggle"}]
            """);
        var result = await Call("sound_take", a);
        Assert.False(result.IsError, result.Texts[0]);
        Assert.True(trigger);
        Assert.Equal(4, inputs.Count);
        Assert.Equal(42, inputs[0]["aimAt"]!.GetValue<int>());
        Assert.True(inputs[0]["attack"]!.GetValue<bool>());
        Assert.Equal("sidearm", inputs[0]["weapon"]!.GetValue<string>());
        Assert.True(inputs[1]["reload"]!.GetValue<bool>());
        Assert.Equal("primary", inputs[2]["weapon"]!.GetValue<string>());
        Assert.Equal("toggle", inputs[3]["weapon"]!.GetValue<string>());
        Assert.False(inputs[1].ContainsKey("atMs"));
        var folder = Path.Combine(_root, "take");
        var output = File.ReadAllBytes(Path.Combine(folder, "mix.wav"));
        Assert.Equal(44 + 44100 * 4, output.Length);
        Assert.Equal(1, BitConverter.ToInt16(output, 20));
        Assert.Equal(24575, BitConverter.ToInt16(output, 44));
        var log = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "events.json")))!;
        Assert.Equal(3, log["events"]!.AsArray().Count);
        Assert.Equal(4, log["inputs"]!.AsArray().Count);
        Assert.Equal(40, log["inputs"]![1]!["atMs"]!.GetValue<int>());
        Assert.True((await Call("sound_take", a)).IsError);
        started = false;
        a.Remove("inputs");
        a["out"] = "mismatch";
        a["expect"] = "bellReady,bellPulse";
        Assert.True((await Call("sound_take", a)).IsError);
        Assert.True(File.Exists(Path.Combine(_root, "mismatch", "events.json")));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task CameraSheetValidatesEveryPoseBeforeMovingAndSavesInOrder()
    {
        Register("host");
        List<string> actions = [];
        await using var game = CaptureGame(actions);
        var poses = new JsonArray(new JsonArray(1, 2, 3, -4, 5, 60), new JsonArray(4, 5, 6, 0, 0, "80 quit"));
        var request = new JsonObject { ["name"] = "host", ["level"] = "bridge", ["out"] = "scout", ["cameras"] = poses };
        Assert.True((await Call("camera_sheet", request)).IsError);
        Assert.Empty(actions);
        poses[1]![5] = 70;
        var shot = await Call("camera_sheet", request);
        Assert.False(shot.IsError, shot.Texts[0]);
        Assert.Equal(["hud 0", "viewmodel 0", "freecam 1 2 3 -4 5 60", "freecam 4 5 6 0 0 70",
            "freecam 1 2 3 -4 5", "viewmodel 1", "hud 1"], actions);
        var dir = Path.Combine(_root, "scout");
        Assert.True(JsonNode.DeepEquals(poses, JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "cameras.json")))));
        Assert.Equal(["01.png", "02.png", "sheet.png"], Directory.GetFiles(dir, "*.png").Select(Path.GetFileName).Order());
        actions.Clear();
        Assert.True((await Call("camera_sheet", request)).IsError);
        Assert.Empty(actions);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task RepeatedStillsHoldEachCameraAndRecordSamplingTimes()
    {
        Register("host");
        List<string> actions = [];
        await using var game = CaptureGame(actions);
        var poses = new JsonArray(new JsonArray(1, 2, 3, -4, 5, 60), new JsonArray(4, 5, 6, 0, 0, 70));
        var request = new JsonObject { ["name"] = "host", ["level"] = "bridge", ["out"] = "timed", ["cameras"] = poses, ["intervalMs"] = 1 };
        Assert.True((await Call("camera_sheet", request)).IsError);
        request["samples"] = 7;
        Assert.True((await Call("camera_sheet", request)).IsError);
        request["samples"] = 3;
        request["intervalMs"] = 0.5;
        Assert.True((await Call("camera_sheet", request)).IsError);
        Assert.Empty(actions);
        request["intervalMs"] = 10;
        var result = await Call("camera_sheet", request);
        Assert.False(result.IsError, result.Texts[0]);
        Assert.Equal(["hud 0", "viewmodel 0", "freecam 1 2 3 -4 5 60", "freecam 4 5 6 0 0 70",
            "freecam 1 2 3 -4 5", "viewmodel 1", "hud 1"], actions);
        var dir = Path.Combine(_root, "timed");
        var times = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "timing.json")))!.AsArray();
        Assert.Equal(6, times.Count);
        for (var i = 0; i < times.Count; i++)
        {
            var sample = times[i]!;
            Assert.Equal(i / 3 + 1, sample["camera"]!.GetValue<int>());
            Assert.Equal(i % 3 * 10, sample["targetMs"]!.GetValue<int>());
            Assert.True(sample["endMs"]!.GetValue<long>() >= sample["startMs"]!.GetValue<long>());
            Assert.Equal($"{i + 1:00}.png", sample["file"]!.ToString());
            Assert.True(File.Exists(Path.Combine(dir, sample["file"]!.ToString())));
        }
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task CameraSheetWithHudRestoresTheViewOnFailure()
    {
        Register("host");
        List<string> actions = [];
        await using var game = CaptureGame(actions, fail: true);
        var result = await Call("camera_sheet", new JsonObject { ["name"] = "host", ["level"] = "bridge",
            ["cameras"] = new JsonArray(new JsonArray(0, 0, 0, 0, 0, 60)), ["hud"] = true });
        Assert.True(result.IsError);
        Assert.Equal(["viewmodel 0", "freecam 0 0 0 0 0 60", "freecam 1 2 3 -4 5", "viewmodel 1"], actions);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AReviewPutsBackWhatTheNoteSavedAndClearsOnlyItsGroupEvenIfTheCameraFails()
    {
        Register("host");
        var path = Path.Combine(CameraNote(), "state.json");
        var data = JsonNode.Parse(File.ReadAllText(path))!;
        data["state"]!["lamps"] = new JsonArray("1 0 3; quit");
        File.WriteAllText(path, data.ToJsonString());
        var request = new JsonObject { ["name"] = "host", ["lamps"] = true, ["clean"] = true, ["out"] = "lamps" };
        List<string> actions = [];
        await using var game = CaptureGame(actions, fail: true);
        Assert.True((await Call("note_review", request)).IsError);
        Assert.Empty(actions);
        data["state"]!["lamps"] = new JsonArray("1 0 3");
        File.WriteAllText(path, data.ToJsonString());
        Assert.True((await Call("note_review", request)).IsError);
        var lamp = Assert.Single(actions, s => s.StartsWith("lamp 1 "));
        Assert.StartsWith("lamp 1 0 3 note-", lamp);
        Assert.Contains("lamp clear " + lamp.Split(' ')[^1], actions);
        Assert.DoesNotContain("lamp clear", actions);
        Assert.Contains("freecam 1 2 3 -4 5", actions);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task CleanReviewSelectivelyKeepsTheHudAndRestoresCameraOnReplay()
    {
        Register("host");
        CameraNote(id: "20261216-110000-game");
        var name = Path.GetFileName(CameraNote());
        File.WriteAllText(Path.Combine(_root, "labels.json"), new JsonObject { [name] = new JsonObject { ["hud"] = true } }.ToJsonString());
        List<string> actions = [];
        await using var game = CaptureGame(actions);
        var review = await Call("note_review", new JsonObject { ["name"] = "host", ["clean"] = true, ["captions"] = "labels.json", ["out"] = "first" });
        Assert.False(review.IsError, review.Texts[0]);
        Assert.Equal(["hud 0", "viewmodel 0", "hud 1", "viewmodel 1"], actions.Where(a => !a.StartsWith("freecam ")));
        Assert.Equal("freecam 1 2 3 -4 5", actions[^2]);
        var original = actions.ToArray();
        actions.Clear();
        var replay = await Call("note_review", new JsonObject { ["name"] = "host", ["replay"] = "first", ["out"] = "after" });
        Assert.False(replay.IsError, replay.Texts[0]);
        Assert.Equal(original, actions);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TimeSensitiveCaptureRequiresTheSameCameraAndOverlayStateAndReplaysLive()
    {
        Register("host");
        var name = Path.GetFileName(CameraNote());
        List<string> actions = [];
        await using var game = CaptureGame(actions);
        var request = new JsonObject { ["name"] = "host", ["clean"] = true, ["out"] = "event" };
        Assert.False((await Call("note_review", request)).IsError);
        actions.Clear();
        request["out"] = "batch";
        request["captions"] = "captions.json";
        void Label(string folder, bool hud) => File.WriteAllText(Path.Combine(_root, "captions.json"),
            new JsonObject { [name] = new JsonObject { ["captureFrom"] = folder, ["hud"] = hud } }.ToJsonString());
        Label("../event", false);
        Assert.True((await Call("note_review", request)).IsError);
        Label("event", true);
        Assert.True((await Call("note_review", request)).IsError);
        Label("event", false);
        request["clean"] = false;
        Assert.True((await Call("note_review", request)).IsError);
        request["clean"] = true;
        var source = Path.Combine(_root, "event", "review.json");
        var original = File.ReadAllText(source);
        var tampered = JsonNode.Parse(original)!;
        tampered["views"]![0]!["camera"] = "freecam 1 2 3 4 5 60";
        File.WriteAllText(source, tampered.ToJsonString());
        Assert.True((await Call("note_review", request)).IsError);
        Assert.False(Directory.Exists(Path.Combine(_root, "batch")));
        File.WriteAllText(source, original);
        var result = await Call("note_review", request);
        Assert.False(result.IsError, result.Texts[0]);
        Assert.Contains("0 live views and 1 saved", result.Texts[0]);
        Assert.Empty(actions);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_root, "event", name + ".png")),
            File.ReadAllBytes(Path.Combine(_root, "batch", name + ".png")));
        var replay = await Call("note_review", new JsonObject { ["name"] = "host", ["replay"] = "batch", ["out"] = "fresh" });
        Assert.False(replay.IsError, replay.Texts[0]);
        Assert.Contains("1 live view", replay.Texts[0]);
        Assert.NotEmpty(actions);
    }

    FakeGame ReviewGame() => new(_gameRoot.PipeFor("host"), (cmd, args) =>
    {
        if (cmd == "frame")
        {
            using var image = new Image<Rgba32>(24, 12);
            image.SaveAsPng(args!["path"]!.ToString());
        }
        return Task.FromResult<JsonObject?>(cmd switch
        {
            "level" => FakeGame.Ok(new JsonObject { ["name"] = "bridge" }),
            "exec" when args!["line"]!.ToString().StartsWith("freecam ") => FakeGame.Ok(new JsonObject { ["reply"] = args["line"]!.ToString() }),
            "frame" => FakeGame.Ok(null),
            _ => FakeGame.Fail($"unexpected {cmd}")
        });
    });

    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewCapturesOnlyTheLoadedLevelAndSafelyEmbedsTheNotes()
    {
        Register("host");
        var first = CameraNote(id: "20261216-110000-game");
        var last = CameraNote();
        CameraNote(id: "20261216-110001-editor", app: "editor");
        CameraNote(id: "20261216-110002-game", level: "crypt");
        var state = Path.Combine(first, "state.json");
        var data = JsonNode.Parse(File.ReadAllText(state))!;
        data["text"] = "</script><script>quit()</script>";
        File.WriteAllText(state, data.ToJsonString());
        File.WriteAllText(Path.Combine(first, "shot.png"), "original");
        File.WriteAllText(Path.Combine(first, "marked.png"), "marks");
        await using var game = ReviewGame();
        var r = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "review" });
        Assert.False(r.IsError, r.Texts[0]);
        var dir = Path.Combine(_root, "review");
        var views = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "review.json")))!["views"]!.AsArray();
        Assert.Equal(2, views.Count);
        Assert.Equal(Path.GetFileName(first), views[0]!["id"]!.ToString());
        Assert.Equal(Path.GetFileName(last), views[1]!["id"]!.ToString());
        Assert.Equal("original", File.ReadAllText(Path.Combine(dir, views[0]!["before"]!.ToString())));
        Assert.Equal("marks", File.ReadAllText(Path.Combine(dir, views[0]!["marked"]!.ToString())));
        Assert.Null(views[1]!["before"]);
        Assert.True(File.Exists(Path.Combine(dir, views[1]!["after"]!.ToString())));
        var page = File.ReadAllText(Path.Combine(dir, "index.html"));
        Assert.DoesNotContain("{{REPORT}}", page);
        Assert.DoesNotContain("<script>quit()", page);
        Assert.Contains("quit()", page);
        Assert.Single(r.Images);
        Assert.True(Directory.Exists(first));
        Assert.True(Directory.Exists(last));
        var again = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "review" });
        Assert.True(again.IsError);
        Assert.Contains("empty review folder", again.Texts[0]);
        Assert.Equal(2, game.Requests.Count(line => JsonNode.Parse(line)!["cmd"]!.ToString() == "exec"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewUsesTheNamedBaselineAndDetailForAChosenNote()
    {
        Register("host");
        var name = Path.GetFileName(CameraNote());
        CameraNote(id: "20261216-110000-game");
        Directory.CreateDirectory(Path.Combine(_root, "baseline"));
        File.WriteAllText(Path.Combine(_root, "baseline", name + ".png"), "before");
        File.WriteAllText(Path.Combine(_root, "door.png"), "closer");
        File.WriteAllText(Path.Combine(_root, "labels.json"), new JsonObject
        {
            [name] = new JsonObject { ["title"] = "Exit", ["summary"] = "New rim", ["detail"] = "door.png" }
        }.ToJsonString());
        await using var game = ReviewGame();
        var r = await Call("note_review", new JsonObject
        {
            ["name"] = "host", ["notes"] = new JsonArray("132943"), ["out"] = "review",
            ["baseline"] = "baseline", ["captions"] = "labels.json"
        });
        Assert.False(r.IsError, r.Texts[0]);
        var dir = Path.Combine(_root, "review");
        var view = Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "review.json")))!["views"]!.AsArray())!;
        Assert.Equal("Exit", view["title"]!.ToString());
        Assert.Equal("New rim", view["summary"]!.ToString());
        Assert.Equal("before", File.ReadAllText(Path.Combine(dir, view["before"]!.ToString())));
        Assert.Equal("closer", File.ReadAllText(Path.Combine(dir, view["detail"]!.ToString())));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewCopiesOnlyNamedGalleryFramesBesideTheCaptions()
    {
        Register("host");
        var name = Path.GetFileName(CameraNote());
        var gallery = new JsonObject { ["Sentry"] = "front.png", ["Flask"] = "../side.png" };
        var captions = new JsonObject { [name] = new JsonObject { ["gallery"] = gallery } };
        File.WriteAllText(Path.Combine(_root, "front.png"), "front");
        File.WriteAllText(Path.Combine(_root, "side.png"), "side");
        var path = Path.Combine(_root, "labels.json");
        File.WriteAllText(path, captions.ToJsonString());
        var args = new JsonObject { ["name"] = "host", ["out"] = "review", ["captions"] = "labels.json" };
        await using var game = ReviewGame();
        Assert.True((await Call("note_review", args)).IsError);
        var dir = Path.Combine(_root, "review");
        Assert.False(Directory.Exists(dir));
        gallery["Flask"] = "side.png";
        File.WriteAllText(path, captions.ToJsonString());
        var result = await Call("note_review", args);
        Assert.False(result.IsError, result.Texts[0]);
        var view = Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "review.json")))!["views"]!.AsArray())!;
        var shots = view["gallery"]!.AsArray();
        Assert.Equal(2, shots.Count);
        Assert.Equal(view["detail"]!.ToString(), shots[0]!["image"]!.ToString());
        Assert.Equal("Flask", shots[1]!["label"]!.ToString());
        Assert.Equal("side", File.ReadAllText(Path.Combine(dir, shots[1]!["image"]!.ToString())));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewCapturesACloseupAndLeavesTheOriginalCameraHeld()
    {
        Register("host");
        var name = Path.GetFileName(CameraNote());
        var camera = new JsonArray(-1.3, 2.37, 14.03, -2, 142, 41);
        File.WriteAllText(Path.Combine(_root, "labels.json"), new JsonObject
        {
            [name] = new JsonObject { ["detailCamera"] = camera }
        }.ToJsonString());
        await using var game = ReviewGame();
        var r = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "review", ["captions"] = "labels.json" });
        Assert.False(r.IsError, r.Texts[0]);
        var dir = Path.Combine(_root, "review");
        var view = Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "review.json")))!["views"]!.AsArray())!;
        Assert.True(File.Exists(Path.Combine(dir, view["detail"]!.ToString())));
        Assert.True(JsonNode.DeepEquals(camera, view["detailCamera"]));
        var moves = game.Requests.Select(line => JsonNode.Parse(line)!).Where(r => r["cmd"]!.ToString() == "exec")
            .Select(r => r["args"]!["line"]!.ToString()).ToArray();
        Assert.Equal(["freecam -1.3 2.37 14.03 -2 142 41", view["camera"]!.ToString()], moves);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewReplaysClosedNotesFromNumericStateAndIgnoresNewerNotes()
    {
        Register("host");
        var name = Path.GetFileName(CameraNote());
        await using var game = ReviewGame();
        var original = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "first" });
        Assert.False(original.IsError, original.Texts[0]);
        Assert.False((await Call("notes", new JsonObject { ["note"] = name, ["done"] = true })).IsError);
        var newer = CameraNote(id: "20261216-150000-game");
        var file = Path.Combine(_root, "first", "review.json");
        var manifest = JsonNode.Parse(File.ReadAllText(file))!;
        var prior = manifest["views"]![0]!;
        prior["camera"] = "quit";
        prior["title"] = "Torch";
        prior["detailCamera"] = new JsonArray(0, 1, 2, 10, 20, 40);
        prior["summary"] = "Last time";
        File.WriteAllText(file, manifest.ToJsonString());
        var r = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "second", ["replay"] = "first" });
        Assert.False(r.IsError, r.Texts[0]);
        var dir = Path.Combine(_root, "second");
        var view = Assert.Single(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "review.json")))!["views"]!.AsArray())!;
        Assert.Equal(name, view["id"]!.ToString());
        Assert.Equal("Torch", view["title"]!.ToString());
        Assert.Equal("", view["summary"]!.ToString());
        Assert.Contains("freecam -3.6038", view["camera"]!.ToString());
        Assert.True(File.Exists(Path.Combine(dir, view["detail"]!.ToString())));
        Assert.Equal(File.ReadAllBytes(Path.Combine(_root, "first", name + ".png")),
            File.ReadAllBytes(Path.Combine(dir, view["before"]!.ToString())));
        Assert.True(Directory.Exists(newer));
        Assert.True(Directory.Exists(Path.Combine(_root, "artifacts", "notes", "done", name)));
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData("bridge", "132943")]
    [InlineData("crypt", "20261216-132943-game")]
    public async Task ReplayRequiresTheOriginalNoteAndLevel(string level, string id)
    {
        Register("host");
        CameraNote();
        File.WriteAllText(Path.Combine(_root, "review.json"), new JsonObject
        {
            ["level"] = level, ["views"] = new JsonArray(new JsonObject { ["id"] = id })
        }.ToJsonString());
        await using var game = ReviewGame();
        var r = await Call("note_review", new JsonObject { ["name"] = "host", ["out"] = "review", ["replay"] = "." });
        Assert.True(r.IsError);
        Assert.Contains(level == "bridge" ? "exactly one" : "review of bridge", r.Texts[0]);
        Assert.Single(game.Requests);
        Assert.False(Directory.Exists(Path.Combine(_root, "review")));
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData("mismatch", "crypt")]
    [InlineData("repeated", "Multiple notes")]
    [InlineData("camera", "invalid camera")]
    [InlineData("baseline", "Missing baseline")]
    [InlineData("path", "PNG filename")]
    [InlineData("closeup", "invalid camera")]
    public async Task ReviewValidatesTheFullListBeforeMovingTheCamera(string test, string reason)
    {
        Register("host");
        CameraNote();
        var id = "20261216-133040-game";
        CameraNote(id: id, level: test == "mismatch" ? "crypt" : "bridge", fov: test == "camera" ? "\"80 quit\"" : "80");
        var args = new JsonObject
        {
            ["name"] = "host", ["out"] = "review", ["notes"] = new JsonArray("132943", test == "repeated" ? "132943" : id)
        };
        if (test == "baseline") args["baseline"] = "missing";
        if (test is "path" or "closeup")
        {
            args["captions"] = "labels.json";
            File.WriteAllText(Path.Combine(_root, "labels.json"), new JsonObject
            {
                [id] = test == "path" ? new JsonObject { ["detail"] = "../image.png" }
                    : new JsonObject { ["detailCamera"] = new JsonArray(1, 2, 3, 0, 0, "80 quit") }
            }.ToJsonString());
        }
        await using var game = ReviewGame();
        var r = await Call("note_review", args);
        Assert.True(r.IsError);
        Assert.Contains(reason, r.Texts[0]);
        Assert.Single(game.Requests);
        Assert.False(Directory.Exists(Path.Combine(_root, "review")));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task NoteShotUsesTheEyeAndCapturesTheFrameWithoutPlayingCommandsFromTheNote()
    {
        Register("host");
        var note = CameraNote();
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), async (cmd, args) =>
        {
            if (cmd == "level") return FakeGame.Ok(new JsonObject { ["name"] = "bridge" });
            if (cmd == "exec") return FakeGame.Ok(new JsonObject { ["reply"] = args!["line"]!.ToString() });
            if (cmd != "frame") return FakeGame.Fail($"unexpected {cmd}");
            await File.WriteAllBytesAsync(args!["path"]!.GetValue<string>(), png);
            return FakeGame.Ok(new JsonObject());
        });
        var saveTo = Path.Combine(_root, "after.png");
        var r = await Call("note_shot", new JsonObject { ["name"] = "host", ["note"] = "132943", ["width"] = 960, ["saveTo"] = saveTo });
        Assert.False(r.IsError, r.Texts[0]);
        Assert.Equal(3, game.Requests.Count);
        Assert.Equal("freecam -3.6038 1.3164 7.6246 -5.96 -41.47 77.5", JsonNode.Parse(game.Requests[1])!["args"]!["line"]!.ToString());
        Assert.Equal(960, JsonNode.Parse(game.Requests[2])!["args"]!["width"]!.GetValue<int>());
        Assert.Equal(png, File.ReadAllBytes(saveTo));
        Assert.Equal(png, r.Png);
        Assert.True(Directory.Exists(note));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task NoteShotLeavesAnUnrelatedLevelAlone()
    {
        Register("host");
        CameraNote();
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), (_, _) =>
            Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["name"] = "courtyard" })));
        var r = await Call("note_shot", new JsonObject { ["name"] = "host", ["note"] = "latest" });
        Assert.True(r.IsError);
        Assert.Contains("courtyard", r.Texts[0]);
        Assert.Single(game.Requests);
    }

    [Theory]
    [InlineData("game", "0", "field of view")]
    [InlineData("game", "\"80 quit\"", "invalid camera")]
    [InlineData("editor", "80", "game note")]
    public async Task NoteShotRejectsMalformedCamerasAndEditorNotesBeforeConnecting(string app, string fov, string reason)
    {
        CameraNote(fov, app);
        var r = await Call("note_shot", new JsonObject { ["name"] = "host", ["note"] = "latest" });
        Assert.True(r.IsError);
        Assert.Contains(reason, r.Texts[0]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ScreenshotReturnsThePngAndCopiesIt()
    {
        Register("host");
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3 };
        JsonObject? frameArgs = null;
        await using var game = new FakeGame(_gameRoot.PipeFor("host"), async (cmd, args) =>
        {
            frameArgs = args;
            await File.WriteAllBytesAsync(args!["path"]!.GetValue<string>(), png);
            return FakeGame.Ok(new JsonObject { ["width"] = 640, ["height"] = 360 });
        });
        var saveTo = Path.Combine(Instances.StateDir, "out", "shot.png");
        var r = await Call("screenshot", new JsonObject { ["name"] = "host", ["saveTo"] = saveTo });
        Assert.False(r.IsError, r.Texts[0]);
        Assert.Equal(png, r.Png);
        Assert.Equal(png, File.ReadAllBytes(saveTo));
        Assert.Equal(640, frameArgs!["width"]!.GetValue<int>());
        Assert.True(Path.IsPathRooted(frameArgs["path"]!.GetValue<string>()));
    }

    [Fact]
    public async Task SecondStartOfTheSameInstanceFails()
    {
        Register("host");
        var r = await Call("game_start", new JsonObject { ["name"] = "host" });
        Assert.True(r.IsError);
        Assert.Contains("already running", r.Texts[0]);
    }

    [Fact]
    public async Task AClientRunsWhereItsHostDoes()
    {
        Register("host");
        var r = await Call("game_start", new JsonObject { ["name"] = "c1", ["on"] = "mac" });
        Assert.True(r.IsError);
        Assert.Contains("'host' runs here", r.Texts[0]);
    }

    [Theory]
    [InlineData("foreground")]
    [InlineData("sound")]
    public async Task AGameOnTheMacStaysInTheBackgroundAndMuted(string asked)
    {
        var r = await Call("game_start", new JsonObject { ["name"] = "host", ["on"] = "mac", [asked] = true });
        Assert.True(r.IsError);
        Assert.Contains("always in the background and muted", r.Texts[0]);
    }

    [Fact]
    public async Task ClientNeedsARunningHost()
    {
        var r = await Call("game_start", new JsonObject { ["name"] = "c1" });
        Assert.True(r.IsError);
        Assert.Contains("No 'host' instance is running", r.Texts[0]);
    }

    [Fact]
    public async Task ExitedInstancesAreReportedAndForgotten()
    {
        var gone = Process.Start(new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh", OperatingSystem.IsWindows() ? "/c exit 0" : "-c true") { CreateNoWindow = true, UseShellExecute = false })!;
        gone.WaitForExit();
        Register("c2", gone.Id);
        var list = await Call("game_list", new JsonObject());
        Assert.Contains("\"alive\":false", list.Texts[0]);
        Assert.Null(Instances.Find(_gameRoot, "c2"));

        Register("c2", gone.Id);
        var q = await Call("query", new JsonObject { ["name"] = "c2", ["cmd"] = "about" });
        Assert.True(q.IsError);
        Assert.Contains("has exited", q.Texts[0]);

        Register("c2", gone.Id);
        var stop = await Call("game_stop", new JsonObject { ["name"] = "c2" });
        Assert.Contains("was not running", stop.Texts[0]);
        Assert.Null(Instances.Find(_gameRoot, "c2"));
    }

    [Fact]
    public async Task UnknownInstanceAndToolAreClearErrors()
    {
        var r = await Call("query", new JsonObject { ["name"] = "c3", ["cmd"] = "about" });
        Assert.True(r.IsError);
        Assert.Contains("No instance 'c3' is running", r.Texts[0]);
        r = await Call("query", new JsonObject { ["name"] = "bob", ["cmd"] = "about" });
        Assert.Contains("Unknown instance name", r.Texts[0]);
        r = await Driver.CallAsync("nope", null, CancellationToken.None);
        Assert.True(r.IsError);
    }
}

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute(string why)
    {
        if (!OperatingSystem.IsWindows()) Skip = why;
    }
}

// Runs the real server (`SampleDrive mcp`) and speaks MCP to it over stdio.
public class McpStdioTests
{
    static ProcessStartInfo Stdio(string exe, string? cwd, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
        };
        if (cwd != null) psi.WorkingDirectory = cwd;
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    [Fact]
    public async Task InitializeAndListTools()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "SampleDrive.dll");
        Assert.True(File.Exists(dll), dll);
        await Handshake(Stdio(Driver.DotnetExe(), null, dll, "mcp"));
    }

    static async Task Handshake(ProcessStartInfo psi)
    {
        using var p = Process.Start(psi)!;
        var stderr = p.StandardError.ReadToEndAsync();
        try
        {
            async Task<JsonObject> Rpc(int id, string method, JsonObject? @params)
            {
                var req = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params ?? new JsonObject() };
                await p.StandardInput.WriteLineAsync(req.ToJsonString());
                await p.StandardInput.FlushAsync();
                while (true)
                {
                    var line = await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20));
                    if (line == null)
                    {
                        p.WaitForExit(5000);
                        Assert.Fail($"The server closed its output (exit {(p.HasExited ? p.ExitCode : -1)}). stderr:\n{await stderr}");
                    }
                    var msg = JsonNode.Parse(line)!.AsObject();
                    if (msg["id"]?.GetValue<int>() == id) return msg;
                }
            }

            var init = await Rpc(1, "initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
            });
            Assert.Equal("sample", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());
            Assert.NotNull(init["result"]!["capabilities"]!["tools"]);

            await p.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            var list = await Rpc(2, "tools/list", null);
            // A stale run copy can still answer the original game commands.
            var tools = list["result"]!["tools"]!.AsArray().ToDictionary(t => t!["name"]!.GetValue<string>());
            foreach (var name in new[] { "game_build", "game_start", "game_list", "game_stop", "query", "cmd", "exec",
                         "screenshot", "wait", "note_review", "note_export", "camera_sheet", "sound_take", "hello" })
                Assert.Contains(name, tools.Keys);
            Assert.Equal(Driver.All.Select(t => t.Name).Order(), tools.Keys.Order());
            foreach (var tool in Driver.All)
            {
                var schema = tools[tool.Name]!["inputSchema"]!;
                Assert.Equal("object", schema["type"]!.GetValue<string>());
                Assert.True(JsonNode.DeepEquals(tool.Schema, schema), $"Stale schema for {tool.Name}");
            }

            var call = await Rpc(3, "tools/call", new JsonObject
            {
                ["name"] = "query",
                ["arguments"] = new JsonObject { ["name"] = "bob", ["cmd"] = "about", ["root"] = TestRoots.Make() },
            });
            Assert.True(call["result"]!["isError"]!.GetValue<bool>());
            Assert.Contains("Unknown instance name", call["result"]!["content"]![0]!["text"]!.GetValue<string>());
        }
        finally
        {
            p.StandardInput.Close();
            if (!p.WaitForExit(5000)) p.Kill(true);
        }
        Assert.DoesNotContain("Unhandled", await stderr);
    }
}
