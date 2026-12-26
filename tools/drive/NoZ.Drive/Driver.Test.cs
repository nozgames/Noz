//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NoZ.Drive;

// `test`: a test suite by name (or any test project), built when stale and run to the end however
// long it takes, answered compactly: passed / failed / skipped, the seconds, each failing test's
// name, the first lines of its message and its file and line, build errors as errors.
public static partial class Driver
{
    // `unit` = every suite but those that start the game (Solution); `all` = every suite.
    public static List<Suite> SuitesFor(GameRoot root, string name)
    {
        var list = new List<Suite>();
        foreach (var word in name.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (word.Equals("all", StringComparison.OrdinalIgnoreCase)) { list.AddRange(Game.Suites); continue; }
            if (word.Equals("unit", StringComparison.OrdinalIgnoreCase)) { list.AddRange(Game.Suites.Where(s => !s.Solution)); continue; }
            if (Game.Suites.FirstOrDefault(s => s.Name.Equals(word, StringComparison.OrdinalIgnoreCase)) is { } known) { list.Add(known); continue; }
            // A test project: its .csproj, or a folder holding one.
            var full = Path.GetFullPath(word, root.Path);
            if (Directory.Exists(full))
                full = Directory.GetFiles(full, "*.csproj").FirstOrDefault() ?? throw new ToolException($"No .csproj in {full}.");
            if (!File.Exists(full) || !full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"Unknown suite '{word}'. Suites: {string.Join(", ", Game.Suites.Select(s => s.Name))}, unit (all that start no game), all; or a test project's path.");
            list.Add(new Suite(Path.GetFileNameWithoutExtension(full), Path.GetRelativePath(root.Path, full), 30, "a test project"));
        }
        return list.DistinctBy(s => s.Project).ToList();
    }

    // A bare word or words is a name filter: `Door` = FullyQualifiedName~Door, `Door,Key`
    // = either. Anything with an operator is dotnet test's own filter syntax.
    public static string? FilterExpression(string? filter)
    {
        if (filter is not { Length: > 0 }) return null;
        if (filter.IndexOfAny(['=', '~', '!', '&', '|', '(', ')']) >= 0) return filter;
        var words = filter.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        return string.Join('|', words.Select(w => "FullyQualifiedName~" + w));
    }

    public static List<ToolDef> TestDefs() =>
    [
        new("test",
            "Run a test suite to the end and get a compact answer: passed / failed / skipped, the seconds, each failing test's name with the first lines of its message and its file:line, build errors as errors (a build that fails is an error answer, never exit 0 with `error CS` in the text), and with slow=true the ten slowest tests. Builds first (dotnet build) unless nothing the build reads has changed since its last success (`build: up to date`; build=on builds all the same; every asset imported first when artifacts/assets is missing). The call waits for the end however long it takes (each suite has a generous timeout from measured times; timeoutSeconds= overrides; a suite cut off there still answers: what passed and failed before, and `running`, the tests it was in); from a shell give the Bash call a long timeout (600000) or run it in the background, never sleep-and-poll. Suites: " + string.Join("; ", Game.Suites.Select(s => $"{s.Name} ({s.What})")) + "; unit (all but those that start the game), all (every suite in turn), a comma list, or a path to any test project. While iterating, run with filter= on the area under change (filter=Door runs the tests whose full name contains Door; filter=\"Door,Key\" either; dotnet test's own syntax works too: FullyQualifiedName~X&Category!=Slow); run the whole suites once before handing back. buildOnly=true: build only, the same compact errors.",
            Schema(RootProp + $$"""
                ,"suite":{"type":"string","description":"{{string.Join(" | ", Game.Suites.Select(s => s.Name))}} | unit | all | a comma list | a test project (.csproj or its folder)."}
                ,"filter":{"type":"string","description":"Tests whose full name contains this (several: comma separated), or dotnet test's --filter syntax. The normal way to run while iterating."}
                ,"config":{"type":"string","enum":["Debug","Release"],"description":"Default Debug."}
                ,"slow":{"type":"boolean","description":"Also the ten slowest tests."}
                ,"buildOnly":{"type":"boolean","description":"Build the test project(s) and what they reference, run nothing."}
                ,"build":{"type":"string","enum":["auto","on"],"description":"auto (default): no build when nothing it reads has changed since its last success. on: always."}
                ,"timeoutSeconds":{"type":"number","description":"Per suite (default: the suite's own, 5 to 45 minutes)."}
                ,"failures":{"type":"integer","description":"Most failing tests listed (default 15; the TRX file has all)."}
                ,"lines":{"type":"integer","description":"Lines of each failure's message (default 6)."}
                """, "suite"),
            ["suite"], TestTool),
    ];

    public static bool BuildForced(JsonObject a) => Str(a, "build") switch
    {
        null or "auto" => false,
        "on" => true,
        var other => throw new ToolException($"build must be auto or on, not {other}."),
    };

    public static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(10);

    public static async Task<ToolResult> TestTool(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var suites = SuitesFor(root, ReqStr(a, "suite"));
        var config = Config(a);
        var filter = FilterExpression(Str(a, "filter"));
        var buildOnly = Bool(a, "buildOnly");
        var sw = Stopwatch.StartNew();
        var runs = new List<JsonObject>();
        var failed = false;
        foreach (var suite in suites)
        {
            var o = await RunSuiteAsync(root, suite, config, filter, buildOnly, Bool(a, "slow"), Seconds(a, "timeoutSeconds"),
                (int)(Num(a, "failures") ?? 15), (int)(Num(a, "lines") ?? 6), ct, BuildForced(a));
            failed |= o["ok"]?.GetValue<bool>() != true;
            o.Remove("ok");
            runs.Add(o);
        }
        var head = new StringBuilder();
        foreach (var o in runs)
        {
            head.Append(o["said"]!.GetValue<string>()).Append('\n');
            o.Remove("said");
        }
        if (runs.Count > 1) head.Append($"{runs.Count} suites in {sw.Elapsed.TotalSeconds:0.0} s: {(failed ? "NOT all passed" : "all passed")}\n");
        var result = new ToolResult { IsError = failed };
        result.Texts.Add(head.ToString().TrimEnd() + "\n" + (runs.Count == 1 ? Lines(runs[0]) : Lines(new JsonObject { ["suites"] = new JsonArray(runs.Select(r => (JsonNode)r).ToArray()) })));
        return result;
    }

    public static async Task<JsonObject> RunSuiteAsync(GameRoot root, Suite suite, string config, string? filter, bool buildOnly, bool slow, TimeSpan? timeout, int most, int lines, CancellationToken ct, bool build = false)
    {
        var project = Path.Combine(root.Path, suite.Project);
        if (!File.Exists(project)) throw new ToolException($"No test project at {project}.");
        if (suite.Assets) await EnsureImported(root, ct);
        var wait = timeout ?? TimeSpan.FromMinutes(suite.TimeoutMinutes);
        var buildWait = wait > BuildTimeout ? wait : BuildTimeout;      // a short time is meant for the tests
        var o = new JsonObject { ["suite"] = suite.Name };
        if (filter != null) o["filter"] = filter;
        Directory.CreateDirectory(Instances.LogsDir);
        var stamp = $"{root.Hash}-test-{suite.Name}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";

        // Build: the solution for a suite that starts the game (it starts the game from its build), else the test project.
        var buildLog = Path.Combine(Instances.LogsDir, stamp + "-build.log");
        var target = suite.Solution ? Path.Combine(root.Path, Game.Solution) : project;
        var first = await UpToDate.BuildAsync(root.Path, target, ["-c", config], build, buildLog, buildWait, ct);
        var (built, upToDate, why, buildSeconds) = (first.Code, first.UpToDate, first.Why, first.Seconds);
        var (errors, warnings) = first.Log != null ? BuildDiagnostics(ReadAll(first.Log), root.Path) : ([], []);
        if (suite.Solution && built == 0)
        {
            // The test project itself, when the solution does not hold it.
            var own = await UpToDate.BuildAsync(root.Path, project, ["-c", config], build, buildLog + ".2", buildWait, ct);
            var (e2, w2) = own.Log != null ? BuildDiagnostics(ReadAll(own.Log), root.Path) : ([], []);
            errors.AddRange(e2.Except(errors));
            warnings.AddRange(w2.Except(warnings));
            if (upToDate) why = own.Why;
            (built, buildSeconds, upToDate) = (own.Code, buildSeconds + own.Seconds, upToDate && own.UpToDate);
        }
        if (upToDate) o["build"] = "up to date";
        else o["build"] = new JsonObject { ["seconds"] = Math.Round(buildSeconds, 1), ["errors"] = errors.Count, ["warnings"] = warnings.Count, ["because"] = why };
        if (built != 0 || errors.Count > 0)
        {
            o["ok"] = false;
            o["said"] = built == null ? $"{suite.Name}: BUILD TIMED OUT after {buildWait.TotalMinutes:0} min" : $"{suite.Name}: BUILD FAILED in {buildSeconds:0.0} s ({config}): {errors.Count} error(s)";
            o["errors"] = new JsonArray(errors.Take(20).Select(e => (JsonNode)e).Append(errors.Count > 20 ? $"(+{errors.Count - 20} more in the log)" : null).Where(e => e != null).ToArray());
            if (errors.Count == 0) o["logTail"] = Instances.LogTail(buildLog, 25);
            if (errors.Any(e => e.Contains("MSB3027") || e.Contains("MSB3021") || e.Contains("being used by another process")))
                o["hint"] = "files are locked: a game, editor or test process of this worktree runs from that build (game_list; game_stop all)";
            o["log"] = buildLog;
            return o;
        }
        if (buildOnly)
        {
            o["ok"] = true;
            o["said"] = upToDate ? $"{suite.Name}: build: up to date ({config})" : $"{suite.Name}: built in {buildSeconds:0.0} s ({config}), {warnings.Count} warning(s)";
            if (warnings.Count > 0) o["warnings"] = new JsonArray(warnings.Take(10).Select(w => (JsonNode)w).ToArray());
            return o;
        }

        // Run: a TRX file for the results, the console's normal verbosity in the log (each test as it ends).
        var results = Path.Combine(Instances.StateDir, "tests", stamp);
        Directory.CreateDirectory(results);
        var trx = Path.Combine(results, "results.trx");
        var log = Path.Combine(Instances.LogsDir, stamp + ".log");
        var args = new List<string> { "test", project, "--no-build", "-c", config, "--nologo", "--results-directory", results,
            "--logger", "trx;LogFileName=" + trx, "--logger", "console;verbosity=normal" };
        if (suite.Settings != null) args.AddRange(["--settings", Path.Combine(root.Path, suite.Settings)]);
        if (filter != null) args.AddRange(["--filter", filter]);
        // The limit is dotnet test's own, so that a suite cut off still writes its results; it is killed only when that
        // doesn't end it. xunit names a test in the log every LongTestSeconds it goes on: the ones cut off (StillRunning).
        args.AddRange(["--", string.Create(CultureInfo.InvariantCulture, $"RunConfiguration.TestSessionTimeout={Math.Max(1000L, (long)Math.Min(int.MaxValue, wait.TotalMilliseconds))}"),
            "xUnit.DiagnosticMessages=true", $"xUnit.LongRunningTestSeconds={LongTestSeconds}"]);
        var limit = wait.TotalMinutes < 2 ? $"{wait.TotalSeconds:0} s" : $"{wait.TotalMinutes:0.#} min";
        var run = Stopwatch.StartNew();
        var code = await Launcher.RunAsync(DotnetExe(), args, root.Path, log, wait + TimeSpan.FromSeconds(60), ct);
        var seconds = run.Elapsed.TotalSeconds;
        var cut = code == null || ReadAll(log).Contains("Aborting test run: test run timeout", StringComparison.Ordinal);
        if (cut)
        {
            var running = StillRunning(ReadAll(log));
            o["running"] = running.Count > 0 ? new JsonArray(running.Select(t => (JsonNode)new JsonObject { ["test"] = t.Test, ["forSeconds"] = t.Seconds }).ToArray())
                : $"no test had gone on for {LongTestSeconds} s";
        }
        var summary = File.Exists(trx) ? TrxSummary.Read(trx, root.Path, most, lines) : null;
        // Stopped before the TRX file was written: what the log has of it.
        if (summary == null && TrxSummary.FromLog(ReadAll(log), root.Path, most, lines) is { Total: > 0 } soFar) summary = soFar;
        o["seconds"] = Math.Round(seconds, 1);
        if (summary == null)
        {
            // No results: a timeout, a crash of the test host, or no test matched.
            var text = ReadAll(log);
            var noneMatched = text.Contains("No test matches the given testcase filter", StringComparison.Ordinal) || text.Contains("No test is available", StringComparison.Ordinal);
            o["ok"] = code == 0 && !noneMatched;
            o["said"] = cut ? $"{suite.Name}: TIMED OUT after {limit}, before any test ended (timeoutSeconds= waits longer)"
                : noneMatched ? $"{suite.Name}: no test matches {filter ?? "(no filter)"}"
                : $"{suite.Name}: no results (exit {code})";
            o["logTail"] = Instances.LogTail(log, 25);
            o["log"] = log;
            return o;
        }
        o["passed"] = summary.Passed;
        o["failed"] = summary.Failed;
        o["skipped"] = summary.Skipped;
        if (summary.Failed > 0) o["failures"] = summary.Failures;
        if (slow) o["slowest"] = summary.Slowest;
        if (File.Exists(trx)) o["trx"] = trx;
        o["log"] = log;
        o["ok"] = code == 0 && !cut && summary.Failed == 0 && summary.Total > 0;
        var status = cut ? $"TIMED OUT after {limit} (timeoutSeconds= waits longer), done before" : !File.Exists(trx) ? $"STOPPED (exit {code}), done before" : summary.Failed > 0 ? "FAILED" : summary.Total == 0 ? "NO TESTS" : "passed";
        o["said"] = $"{suite.Name}: {status}: {summary.Passed} passed, {summary.Failed} failed, {summary.Skipped} skipped in {seconds:0.0} s (build{(upToDate ? ": up to date" : $" {buildSeconds:0.0} s")}, {config}{(filter != null ? ", filter " + filter : "")})";
        return o;
    }

    public const int LongTestSeconds = 5;

    // The tests a cut off run was in, longest first: those xunit last named as going on (`[Long Running Test] 'name',
    // Elapsed: 00:00:35`) with no line of their end after it (`  Passed name [36 s]`).
    public static List<(string Test, int Seconds)> StillRunning(string log)
    {
        var on = new Dictionary<string, int>();
        foreach (var raw in log.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (LongTestLine().Match(line) is { Success: true } going)
                on[going.Groups[1].Value] = (int)TimeSpan.Parse(going.Groups[2].Value, CultureInfo.InvariantCulture).TotalSeconds;
            else if (EndedTestLine().Match(line) is { Success: true } ended)
                on.Remove(ended.Groups[1].Value);
        }
        return on.OrderByDescending(t => t.Value).Select(t => (t.Key, t.Value)).ToList();
    }

    [GeneratedRegex(@"\[Long Running Test\] '(.+)', Elapsed: ([\d.:]+)$")]
    public static partial Regex LongTestLine();

    [GeneratedRegex(@"^\s*(?:Passed|Failed|Skipped) (.+?)(?: \[[^\[\]]+\])?$")]
    public static partial Regex EndedTestLine();

    // The console logger's lines: "  Passed A.Tests.Fast [12 ms]".
    public static IEnumerable<(string Outcome, string Name, string Took, int From, int To)> Results(string log)
    {
        var lines = Regex.Matches(log, @"^  (Passed|Failed|Skipped) (.+?)(?: \[([^\[\]]+)\])?\r?$", RegexOptions.Multiline);
        for (var i = 0; i < lines.Count; i++)
            yield return (lines[i].Groups[1].Value, lines[i].Groups[2].Value, lines[i].Groups[3].Value, lines[i].Index + lines[i].Length, i + 1 < lines.Count ? lines[i + 1].Index : log.Length);
    }

    // `error XX123: ...` / `warning XX123: ...` lines, deduplicated, the project suffix and the root's path cut.
    public static (List<string> Errors, List<string> Warnings) BuildDiagnostics(string text, string rootPath)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            var m = DiagnosticLine().Match(line);
            if (!m.Success) continue;
            line = Regex.Replace(line, @"\s*\[[^\]]+\.(cs|sln|vcx)proj(::[^\]]*)?\]$", "");
            line = line.Replace(rootPath + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase);
            var list = m.Groups[1].Value == "error" ? errors : warnings;
            if (!list.Contains(line)) list.Add(line);
        }
        return (errors, warnings);
    }
}

// A TRX file read down to what an agent needs.
public sealed class TrxSummary
{
    public int Total, Passed, Failed, Skipped;
    public JsonArray Failures { get; } = [];
    public JsonArray Slowest { get; } = [];

    public static readonly XNamespace Ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";

    public static TrxSummary Read(string trxPath, string rootPath, int most, int lines) => Parse(File.ReadAllText(trxPath), rootPath, most, lines);

    public static TrxSummary Parse(string xml, string rootPath, int most, int lines)
    {
        var doc = XDocument.Parse(xml);
        var s = new TrxSummary();
        var results = doc.Descendants(Ns + "UnitTestResult").ToList();
        var timed = new List<(string Name, double Seconds)>();
        foreach (var r in results)
        {
            var name = (string?)r.Attribute("testName") ?? "?";
            var outcome = (string?)r.Attribute("outcome") ?? "";
            if (TimeSpan.TryParse((string?)r.Attribute("duration"), CultureInfo.InvariantCulture, out var d)) timed.Add((name, d.TotalSeconds));
            s.Total++;
            switch (outcome)
            {
                case "Passed": s.Passed++; break;
                case "Failed": case "Error": case "Timeout": case "Aborted":
                    s.Failed++;
                    if (s.Failures.Count < most)
                    {
                        var info = r.Descendants(Ns + "ErrorInfo").FirstOrDefault();
                        var message = info?.Element(Ns + "Message")?.Value ?? outcome;
                        var stack = info?.Element(Ns + "StackTrace")?.Value ?? "";
                        var row = new JsonObject { ["test"] = name, ["message"] = FirstLines(message, lines) };
                        if (At(stack, rootPath) is { } at) row["at"] = at;
                        if (outcome != "Failed") row["outcome"] = outcome;
                        s.Failures.Add(row);
                    }
                    break;
                default: s.Skipped++; break;
            }
        }
        foreach (var (name, seconds) in timed.OrderByDescending(t => t.Seconds).Take(10))
            s.Slowest.Add(new JsonObject { ["test"] = name, ["seconds"] = Math.Round(seconds, 2) });
        return s;
    }

    // The same out of the console's lines, for a run that was stopped before it wrote its TRX file.
    public static TrxSummary FromLog(string log, string rootPath, int most, int lines)
    {
        var s = new TrxSummary();
        var timed = new List<(string Name, double Seconds)>();
        foreach (var (outcome, name, took, from, to) in Driver.Results(log))
        {
            s.Total++;
            timed.Add((name, Regex.Matches(took, @"(\d+) (h|ms|m|s)").Sum(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * m.Groups[2].Value switch { "h" => 3600, "m" => 60, "s" => 1, _ => 0.001 })));
            if (outcome == "Passed") { s.Passed++; continue; }
            if (outcome == "Skipped") { s.Skipped++; continue; }
            s.Failed++;
            if (s.Failures.Count >= most) continue;
            // Another thread's lines may stand between.
            var said = string.Join('\n', log[from..to].Split('\n').Where(l => !l.StartsWith("[xUnit.net", StringComparison.Ordinal)));
            var message = Regex.Match(said, @"^  Error Message:\s*\n(.*?)(?=^  (Stack Trace|Standard Output Messages):|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
            var stack = Regex.Match(said, @"^  Stack Trace:(.*?)(?=^  Standard Output Messages:|\z)", RegexOptions.Multiline | RegexOptions.Singleline);
            var row = new JsonObject { ["test"] = name, ["message"] = message.Success ? FirstLines(message.Groups[1].Value, lines) : "" };
            if (At(stack.Groups[1].Value, rootPath) is { } at) row["at"] = at;
            s.Failures.Add(row);
        }
        foreach (var (name, seconds) in timed.OrderByDescending(t => t.Seconds).Take(10))
            s.Slowest.Add(new JsonObject { ["test"] = name, ["seconds"] = Math.Round(seconds, 2) });
        return s;
    }

    public static string FirstLines(string text, int lines)
    {
        var all = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        var kept = string.Join("\n", all.Take(Math.Max(1, lines)));
        if (kept.Length > 1200) kept = kept[..1200] + " ...";
        return all.Count > lines ? kept + $"\n(+{all.Count - lines} lines)" : kept;
    }

    // The first stack frame with a source line, file:line relative to the root; when that is not in
    // the test's own code, the first frame that is (a file under a tests folder) after it.
    public static string? At(string stack, string rootPath)
    {
        var frames = new List<string>();
        foreach (Match m in Regex.Matches(stack, @" in (?<file>.+?):line (?<line>\d+)"))
        {
            var file = m.Groups["file"].Value.Trim();
            if (file.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase)) file = Path.GetRelativePath(rootPath, file);
            frames.Add($"{file}:{m.Groups["line"].Value}");
        }
        if (frames.Count == 0) return null;
        static bool InTests(string f) => f.Contains("tests\\", StringComparison.OrdinalIgnoreCase) || f.Contains("tests/", StringComparison.OrdinalIgnoreCase) || f.Contains(".Tests", StringComparison.Ordinal);
        if (InTests(frames[0])) return frames[0];
        return frames.FirstOrDefault(InTests) is { } test ? $"{frames[0]} (from {test})" : frames[0];
    }
}
