//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `frame_rate`: how fast a game draws, and what each part of its picture costs. It starts a game of its own
//  without a cap, has it stand and run the same thing every time (FrameRatePlan: a recording, or the lines of
//  exec one gives), lets it write every frame (`perflog`), and reads the numbers from that file. A part is taken
//  away for one run and measured against the runs with everything before and after it, so that what changes
//  slowly on the machine is not taken for its cost.
//

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// What a game says of `frame_rate` (Game.FrameRate). All of it has a default: then the game runs as it starts, and
// `without` takes lines of exec. Game.StartArgs gets the instance's name, `frame-rate` or `frame-rate-mac`: it hosts
// for nobody, on a port of its own.
public sealed class FrameRatePlan
{
    // What `without` takes away by name: the lines of exec that do (with `;`), and those that bring it back.
    public (string Name, string Off, string On)[] Parts { get; init; } = [];
    // What is run, in a sentence, and the tool's further properties, each after a comma.
    public string Says { get; init; } = "Runs the game as it starts, or what `lines` stand it at. ";
    public string Props { get; init; } = "";
    // More for game_start (its instance is `frame-rate`, on the Mac `frame-rate-mac`), and what is said once to the
    // running game, so that nothing holds it back.
    public Func<JsonObject, JsonObject> Start { get; init; } = _ => [];
    public string[] Lines { get; init; } = ["vsync 0"];
    // Once, before the first run: open what is played, set FrameRateRun's What, Longest, Where.
    public Func<FrameRateRun, Task>? Open { get; init; }
    // Before each run: stand at run.From and run on from there. Clock: where it is, in seconds.
    public Func<FrameRateRun, Task>? Play { get; init; }
    public Func<FrameRateRun, Task<double>>? Clock { get; init; }
}

public sealed class FrameRateRun
{
    public required GameRoot Root { get; init; }
    public required JsonObject Args { get; init; }
    public required MacGame? Mac { get; init; }
    public required Func<string, JsonObject, Task<JsonObject>> Ask { get; init; }
    public required double From { get; init; }
    public required double Seconds { get; init; }
    public required CancellationToken Stop { get; init; }

    public string What { get; set; } = "the game as it stands";
    public double Longest { get; set; } = double.PositiveInfinity;      // seconds there are of it
    public Func<double, string>? Where { get; set; }        // which part of it a second belongs to

    public async Task<string> Say(string line) => (await Ask("exec", new JsonObject { ["line"] = line }))["reply"]?.ToString() ?? "";

    // A file of this PC where the game can read it: on the Mac its copy there.
    public async Task<string> Give(string file)
    {
        if (Mac is not { } mac) return file;
        var to = $"{mac.Folder}/frame-rate{Path.GetExtension(file)}";
        var scp = Path.Combine(Path.GetDirectoryName(MacGame.SshExe()) ?? "", "scp");
        var run = await Processes.RunAsync(scp, ["-q", "-o", "BatchMode=yes", file, $"{mac.Host}:{to}"], Root.Path, TimeSpan.FromMinutes(1), Stop);
        return run.Code == 0 ? to : throw new ToolException($"{Path.GetFileName(file)} could not be sent to the Mac: {run.Stderr.Trim()}");
    }
}

public static partial class Driver
{
    public const string FrameRateHere = "frame-rate", FrameRateThere = "frame-rate-mac";     // one for each place: both can measure at once
    const double FrameRateWarm = 0.6;       // of each run left out: the first frames after a jump and a switch

    public static List<ToolDef> FrameRateDefs() =>
    [
        new("frame_rate",
            "How fast the game draws, and what a part of the picture costs. " + Game.FrameRate!.Says + "The same thing every time, no frame cap, no vsync, as one table: frames a second, frame time p50/p95/p99/worst, the slowest hundredth, graphics card, processor, which of them sets the pace; then where it is slow and the longest frames with their cause. `without` takes parts away one at a time, each between two runs with everything. Needs a Release build (game_build, with the same `on`); starts and ends a game of its own. Compare only runs of one machine, one size and little other load (it says the load, and how much of the card's work was other programs').",
            Schema(RootProp + "," + OnProp + """
                ,"config":{"type":"string","enum":["Debug","Release"],"description":"Default Release."}
                ,"sizes":{"type":"string","description":"Window sizes, with commas: 1920x1080,2560x1440. Default 2560x1440. A Mac's window is never taller than its screen."}
                ,"from":{"type":"number","description":"Seconds into what is played. Default 0."}
                ,"seconds":{"type":"number","description":"How long each run is. Default 45, with without 8."}
                ,"runs":{"type":"integer","description":"How often each is run (default 1)."}
                """ + $$"""
                ,"without":{"type":"string","description":"Parts to take away one at a time, with commas{{(Game.FrameRate!.Parts.Length > 0 ? $", or all: {string.Join(", ", Game.FrameRate!.Parts.Select(p => p.Name))}. Or" : ":")}} lines of exec, 'glow 0 / glow 1' (what to do / how it was; several with ;)."}
                ,"lines":{"type":"string","description":"Lines of exec said before the first run, with ;. For example where to stand."}
                ,"vsync":{"type":"boolean","description":"Leave vsync on: what a player has. Default off."}
                ,"extraArgs":{"type":"array","items":{"type":"string"},"description":"More of the game's arguments."}
                """ + Game.FrameRate!.Props),
            [], FrameRate),
    ];

    public sealed record PerfFrame(double At, double Ms, double Work, double Gpu, bool Spike, string Cause, string Events)
    {
        public double Others { get; init; } = double.NaN;       // 0..1 of the card's work that was other programs'
    }

    public sealed record FrameRateSum(int Frames, double Fps, double P50, double P95, double P99, double Worst, double LowFps, double Gpu, double Work, double Others, string Bound);

    sealed record FrameRatePass(string Size, string What, double Load, List<PerfFrame> Frames);

    static async Task<ToolResult> FrameRate(JsonObject a, CancellationToken ct)
    {
        var plan = Game.FrameRate!;
        var root = GameRoot.Resolve(Str(a, "root"));
        var config = Str(a, "config") ?? "Release";
        var mac = MacGame.Wanted(Str(a, "on"));
        var parts = FrameRateWithout(Str(a, "without"));
        var sizes = (Str(a, "sizes") ?? "2560x1440").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var from = Num(a, "from") ?? 0;
        var seconds = Num(a, "seconds") ?? (parts.Count > 0 ? 8 : 45);
        var runs = Math.Max(1, (int)(Num(a, "runs") ?? 1));
        var instance = mac ? FrameRateThere : FrameRateHere;
        if (Instances.Find(root, instance) is { } other && other.IsAlive())
            throw new ToolException($"The frame rate is being measured there from this checkout already: wait for it, or game_stop {instance}.");
        var folder = Path.Combine(root.Path, "artifacts", "frame-rate", DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        var load = await FrameRateLoad(root, config, mac, ct);

        var start = plan.Start(a);
        var extra = new JsonArray("--window", sizes[0]);
        foreach (var more in new[] { start["extraArgs"], a["extraArgs"] })
            if (more is JsonArray words) foreach (var word in words) extra.Add(word!.ToString());
        foreach (var (key, value) in new JsonObject { ["root"] = root.Path, ["name"] = instance, ["config"] = config, ["on"] = mac ? "mac" : "here", ["fps"] = 0, ["extraArgs"] = extra })
            start[key] = value!.DeepClone();
        var started = await GameStart(start, ct);
        if (started.IsError) throw new ToolException(string.Join('\n', started.Texts));
        var rec = Instances.Require(root, instance);
        try
        {
            await using var game = await DiagClient.ConnectAsync(rec.Pipe, ReachTimeout, rec.IsAlive, ct);
            var run = new FrameRateRun
            {
                Root = root, Args = a, Mac = MacGame.Parse(rec.Pipe), From = from, Seconds = seconds, Stop = ct,
                Ask = async (cmd, args) => await game.RequestAsync(cmd, args, TimeSpan.FromSeconds(30), ct) is var r && r.Ok ? r.Result as JsonObject ?? [] : throw new ToolException($"{cmd}: {r.Error}"),
            };
            async Task SayAll(string lines)
            {
                foreach (var line in lines.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) await run.Say(line);
            }

            // Where the game writes its frames: on the Mac there.
            var there = run.Mac is { } m ? $"{m.Folder}/shots/{Guid.NewGuid():N}" : folder;
            foreach (var line in plan.Lines)
                if (!Bool(a, "vsync") || !line.StartsWith("vsync", StringComparison.Ordinal)) await run.Say(line);
            if (plan.Open != null) await plan.Open(run);
            if (from + seconds > run.Longest) throw new ToolException($"There are {Inv(Math.Round(run.Longest, 1))} s of it.");
            await SayAll(Str(a, "lines") ?? "");

            var passes = new List<(string Size, string What, string File, double Began, double Load)>();
            async Task Pass(string size, string what)
            {
                if (plan.Play != null) await plan.Play(run);
                await Task.Delay(TimeSpan.FromSeconds(FrameRateWarm), ct);
                var name = $"{passes.Count:00}.csv";
                await run.Ask("perflog", new JsonObject { ["path"] = $"{there}/{name}" });
                var at = plan.Clock != null ? await plan.Clock(run) : 0;
                var before = WindowsLoad();
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, seconds - FrameRateWarm)), ct);
                var busy = mac ? double.NaN : LoadSince(before);
                await run.Ask("perflog", new JsonObject { ["stop"] = true });
                passes.Add((size, what, Path.Combine(folder, name), at, busy));
            }

            foreach (var size in sizes)
            {
                await run.Say($"window {size.Replace('x', ' ')}");
                await Task.Delay(500, ct);
                var shown = await run.Say("window");
                var render = shown.IndexOf("(render ", StringComparison.Ordinal) is >= 0 and var r ? shown[(r + 8)..].Split(',', ')')[0] : size;
                await Pass(render, "everything");
                for (var n = 0; n < runs; n++)
                {
                    if (n > 0 && parts.Count == 0) await Pass(render, "everything");
                    foreach (var (name, off, on) in parts)
                    {
                        await SayAll(off);
                        await Pass(render, name);
                        await SayAll(on);
                        await Pass(render, "everything");
                    }
                }
            }
            var about = (await run.Ask("about", []))["build"]?["configuration"]?.ToString();
            var perf = await run.Ask("perf", new JsonObject { ["frames"] = 60 });
            if (run.Mac is { } place) await MacGame.Fetch(place, there, folder, ct);

            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{(mac ? "on the Mac" : "on this PC")}, {about}, seconds {from:0.#} to {from + seconds:0.#} of {run.What}, vsync {(perf["vsync"]?.ToString() == "true" ? "on" : "off")}");
            if (Num(perf, "frameCap") is > 0 and var cap) text.Append(CultureInfo.InvariantCulture, $", HELD TO {cap:0} FRAMES A SECOND: the frames a second say nothing");
            text.Append(CultureInfo.InvariantCulture, $"; processor {load:0} % busy before the game started\n");
            var numbers = FrameRateReport(text, [.. passes.Select(p => new FrameRatePass(p.Size, p.What, p.Load, ReadPerfLog(p.File, p.Began)))], parts, run.Where);
            text.Append($"\nthe profiler at the end: {perf["profile"]?["verdict"]}\nevery frame: {folder}");
            await File.WriteAllTextAsync(Path.Combine(folder, "answer.txt"), text.ToString(), ct);
            await File.WriteAllTextAsync(Path.Combine(folder, "numbers.json"), numbers.ToJsonString(), ct);
            return ToolResult.Text(text.ToString());
        }
        finally
        {
            await StopOne(rec, CancellationToken.None);
        }
    }

    static JsonArray FrameRateReport(StringBuilder text, List<FrameRatePass> all, List<(string Name, string Off, string On)> parts, Func<double, string>? where)
    {
        var numbers = new JsonArray();
        text.Append("size       what             fps  1% low   p50   p95   p99  worst ms |  card  proc. ms | paced by\n");
        foreach (var p in all)
        {
            var sum = SumFrames(p.Frames);
            text.Append(FrameRateLine(p.Size, p.What, sum));
            if (!double.IsNaN(p.Load)) text.Append(CultureInfo.InvariantCulture, $" (PC {p.Load:0} % busy)");
            if (sum.Others >= 0.02) text.Append(CultureInfo.InvariantCulture, $" ({sum.Others * 100:0} % of the card's work was other programs')");
            text.Append('\n');
            numbers.Add(FrameRateJson(p, sum));
        }
        foreach (var size in all.Select(p => p.Size).Distinct())
        {
            var here = all.Where(p => p.Size == size).ToList();
            if (parts.Count > 0)
            {
                text.Append($"\n{size}: what each costs, ms a frame against the runs before and after it (mean frame; card; processor)\n");
                foreach (var (name, _, _) in parts)
                {
                    var costs = FrameRateCosts([.. here.Select(p => (p.What, SumFrames(p.Frames)))], name);
                    if (costs.Count > 0)
                        text.Append(CultureInfo.InvariantCulture, $"  {name,-14} {costs.Average(c => c.Ms),6:0.00} ({costs.Min(c => c.Ms):0.00} to {costs.Max(c => c.Ms):0.00}); {costs.Average(c => c.Gpu),6:0.00}; {costs.Average(c => c.Work),6:0.00}; without it {costs.Average(c => c.Fps):0} fps\n");
                }
                continue;
            }
            var frames = here.SelectMany(p => p.Frames).ToList();
            if (where != null)
            {
                text.Append($"\n{size}: where\n");
                foreach (var group in frames.GroupBy(f => where(f.At)).OrderBy(g => g.Key, StringComparer.Ordinal))
                    text.Append(FrameRateLine(size, group.Key, SumFrames([.. group]))).Append('\n');
            }
            var slow = frames.GroupBy(f => (int)f.At).Where(g => g.Sum(f => f.Ms) > 700).OrderByDescending(g => g.Average(f => f.Ms)).Take(3);
            text.Append("  slowest seconds: ").AppendJoin("; ", slow.Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} s, {1000 / g.Average(f => f.Ms):0} fps"))).Append('\n');
            text.Append("  longest frames: ").AppendJoin("; ", frames.OrderByDescending(f => f.Ms).Take(4).Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Ms:0.0} ms at {f.At:0.0} s ({f.Cause}{(f.Events.Length > 0 ? ": " + f.Events : "")})")))
                .Append(CultureInfo.InvariantCulture, $"; {frames.Count(f => f.Spike)} spikes in {frames.Count} frames\n");
        }
        return numbers;
    }

    // What a part costs in each run without it, against the mean of the runs just before and after.
    public static List<(double Ms, double Gpu, double Work, double Fps)> FrameRateCosts(List<(string What, FrameRateSum Sum)> passes, string name)
    {
        var costs = new List<(double, double, double, double)>();
        for (var i = 1; i < passes.Count - 1; i++)
        {
            if (passes[i].What != name) continue;
            var (was, its, then) = (passes[i - 1].Sum, passes[i].Sum, passes[i + 1].Sum);
            if (was.Frames == 0 || its.Frames == 0 || then.Frames == 0) continue;
            costs.Add(((1000 / was.Fps + 1000 / then.Fps) / 2 - 1000 / its.Fps, (was.Gpu + then.Gpu) / 2 - its.Gpu, (was.Work + then.Work) / 2 - its.Work, its.Fps));
        }
        return costs;
    }

    public static List<(string Name, string Off, string On)> FrameRateWithout(string? asked)
    {
        var known = Game.FrameRate!.Parts;
        var list = new List<(string, string, string)>();
        foreach (var word in (asked ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (word == "all" && known.Length > 0) list.AddRange(known);
            else if (word.Split('/', 2, StringSplitOptions.TrimEntries) is [var off, var on]) list.Add((off, off, on));
            else if (Array.FindIndex(known, p => p.Name == word) is >= 0 and var i) list.Add(known[i]);
            else throw new ToolException($"without: no part '{word}'. {string.Join(", ", known.Select(p => p.Name).Append("all").Where(_ => known.Length > 0).Append("'line / line that undoes it'"))}.");
        }
        return list;
    }

    // A second's processor load of everybody, in percent of the whole machine, before the game starts.
    static async Task<double> FrameRateLoad(GameRoot root, string config, bool mac, CancellationToken ct)
    {
        if (!mac)
        {
            var before = WindowsLoad();
            await Task.Delay(1000, ct);
            return LoadSince(before);
        }
        var place = MacGame.ReadPlace(root, config);
        var said = await Processes.RunAsync(MacGame.SshExe(), ["-o", "BatchMode=yes", "-o", "ConnectTimeout=15", place.Host, "top -l 2 -n 0 -s 1 | grep 'CPU usage' | tail -1"], root.Path, TimeSpan.FromSeconds(30), ct);
        var idle = System.Text.RegularExpressions.Regex.Match(said.Stdout, @"([\d.]+)% idle");
        return idle.Success ? 100 - double.Parse(idle.Groups[1].Value, CultureInfo.InvariantCulture) : double.NaN;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    static (long Idle, long All) WindowsLoad() =>
        OperatingSystem.IsWindows() && GetSystemTimes(out var idle, out var kernel, out var user) ? (idle, kernel + user) : (0, 0);

    static double LoadSince((long Idle, long All) before)
    {
        var now = WindowsLoad();
        return now.All > before.All ? 100.0 * (1 - (double)(now.Idle - before.Idle) / (now.All - before.All)) : double.NaN;
    }

    // ---- the frames ----

    // began: where the played thing stood when the log began.
    public static List<PerfFrame> ReadPerfLog(string file, double began)
    {
        var lines = File.ReadAllLines(file);
        var names = lines[0].Split(',');
        int Col(string name) => Array.IndexOf(names, name);
        var (time, ms, work, gpu, others, spike, events) = (Col("timeMs"), Col("frameMs"), Col("cpuWorkMs"), Col("gpuMs"), Col("gpuOthers"), Col("spike"), Col("events"));
        var phases = Enumerable.Range(0, names.Length).Where(i => names[i].StartsWith("cpu_") || names[i].StartsWith("gpu_") || names[i] is "drv_fenceWait" or "preemptMs" or "gcPauseMs").ToArray();
        var rows = lines.Skip(1).Select(l => l.Split(',', names.Length)).Where(r => r.Length == names.Length).ToList();
        double V(string[] r, int i) => double.TryParse(r[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        var usual = phases.ToDictionary(i => i, i => Percentile([.. rows.Select(r => V(r, i)).Order()], 0.5));
        var frames = new List<PerfFrame>(rows.Count);
        foreach (var r in rows)
        {
            var grew = phases.MaxBy(i => V(r, i) - usual[i]);
            frames.Add(new(began + V(r, time) / 1000, V(r, ms), V(r, work), V(r, gpu), r[spike] == "1", names[grew], r[events].Trim('"', ' '))
                { Others = others >= 0 && V(r, others) is >= 0 and var share ? share : double.NaN });
        }
        return frames;
    }

    public static FrameRateSum SumFrames(List<PerfFrame> frames)
    {
        if (frames.Count == 0) return new(0, 0, 0, 0, 0, 0, 0, 0, 0, double.NaN, "-");
        var ms = frames.Select(f => f.Ms).Order().ToArray();
        var slowest = ms.Skip(ms.Length - Math.Max(1, ms.Length / 100)).Average();
        var (gpu, work) = (frames.Average(f => f.Gpu), frames.Average(f => f.Work));
        var mean = ms.Average();
        var others = frames.Select(f => f.Others).Where(o => !double.IsNaN(o)).DefaultIfEmpty(double.NaN).Average();
        var bound = gpu >= 0.85 * mean ? others >= 0.1 ? "the card, shared" : "the card" : work >= 0.85 * mean ? "the processor" : "waiting";
        return new(ms.Length, 1000 / mean, Percentile(ms, 0.5), Percentile(ms, 0.95), Percentile(ms, 0.99), ms[^1], 1000 / slowest, gpu, work, others, bound);
    }

    static double Percentile(double[] sorted, double p) => sorted.Length == 0 ? 0 : sorted[Math.Min(sorted.Length - 1, (int)(p * sorted.Length))];

    static string FrameRateLine(string size, string what, FrameRateSum s) =>
        string.Create(CultureInfo.InvariantCulture, $"{size,-10} {what,-14} {s.Fps,5:0} {s.LowFps,7:0} {s.P50,6:0.00}{s.P95,6:0.00}{s.P99,6:0.00}{s.Worst,7:0.0}    |{s.Gpu,6:0.00}{s.Work,6:0.00}     | {s.Bound}");

    static JsonObject FrameRateJson(FrameRatePass p, FrameRateSum s) => new()
    {
        ["size"] = p.Size, ["what"] = p.What, ["load"] = double.IsNaN(p.Load) ? null : Math.Round(p.Load), ["othersOnCard"] = double.IsNaN(s.Others) ? null : Math.Round(s.Others, 3), ["frames"] = s.Frames, ["fps"] = Math.Round(s.Fps, 1), ["low"] = Math.Round(s.LowFps, 1),
        ["p50"] = Math.Round(s.P50, 3), ["p95"] = Math.Round(s.P95, 3), ["p99"] = Math.Round(s.P99, 3), ["worst"] = Math.Round(s.Worst, 2), ["gpu"] = Math.Round(s.Gpu, 3), ["work"] = Math.Round(s.Work, 3), ["bound"] = s.Bound,
    };
}
