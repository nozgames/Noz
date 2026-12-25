//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  art-speed: every call an agent makes while it models, through `art mcp` as an agent makes it, on a body made here
//  (SpeedBody), and a table of how long each took: the first time, again with nothing changed, after an edit of ten
//  faces (the middle and the worst of several). Beside it the last table that was kept, and what each call was made of (Spent).
//
//      art-speed                       in a scratch folder, about a minute
//      art-speed --keep                writes the table to tests/ArtTool.Speed/kept.txt, to be committed
//      art-speed --game <folder> --mesh <name> [--clip <its clip>]    of a copy of a real game: it is edited, never saved
//      --rounds 5     edits a call (default 3)      --only check,rig      these calls       --alone     each call's first in a program of its own
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArtTool.Speed;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string? Word(string name) => Array.IndexOf(args, "--" + name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
bool Flag(string name) => args.Contains("--" + name);

var own = Word("game") == null;
var root = Word("game") ?? Directory.CreateTempSubdirectory("art_speed_").FullName;
var (mesh, clip, rounds) = (Word("mesh") ?? SpeedBody.Name, Word("clip") ?? "move03", int.Parse(Word("rounds") ?? "3"));
var kept = Path.Combine(Source(), "kept.txt");
if (own)
{
    foreach (var (path, text) in SpeedBody.Game.Concat(SpeedBody.Files()))
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
        File.WriteAllText(Path.Combine(root, path), text);
    }
    foreach (var words in new[] { "init -q", "add .", "-c user.name=art -c user.email=art@example.com commit -q -m body" }) Process.Start(new ProcessStartInfo("git", words) { WorkingDirectory = root })!.WaitForExit();
}

// The faces every edit moves, ten that lie together, each time a little elsewhere: a mesh never seen before.
var step = 0;
string Move() => $"move faces:300-309 by=0,0,{(step++ % 2 == 0 ? 1 : -1) * (0.0004 + step * 0.00001):0.#####}";

(string Name, string Call, Func<JsonObject> Args)[] all =
[
    ("brief", "brief", () => new() { ["what"] = mesh }),
    ("look", "look", () => new() { ["mesh"] = mesh, ["view"] = "front" }),
    ("look, four sides", "look", () => new() { ["mesh"] = mesh, ["view"] = "front,right,back,left" }),
    ("look, near", "look", () => new() { ["mesh"] = mesh, ["close"] = "faces:300-309" }),
    ("look, a pose", "look", () => new() { ["mesh"] = mesh, ["clip"] = clip, ["frame"] = "10" }),
    ("look, six poses", "look", () => new() { ["mesh"] = mesh, ["clip"] = clip, ["frame"] = "0,5,10,15,20,25" }),
    ("edit, a step", "edit", () => new() { ["mesh"] = mesh, ["do"] = Move(), ["picture"] = false }),
    ("edit, a step and picture", "edit", () => new() { ["mesh"] = mesh, ["do"] = Move() }),
    ("edit, five steps", "edit", () => new() { ["mesh"] = mesh, ["do"] = string.Join("; ", Enumerable.Range(0, 5).Select(_ => Move())), ["picture"] = false }),
    ("edit, five and picture", "edit", () => new() { ["mesh"] = mesh, ["do"] = string.Join("; ", Enumerable.Range(0, 5).Select(_ => Move())) }),
    ("undo", "edit", () => new() { ["mesh"] = mesh, ["undo"] = "1", ["picture"] = false }),
    ("check", "check", () => new() { ["mesh"] = mesh }),
    ("check since=HEAD", "check", () => new() { ["mesh"] = mesh, ["since"] = "HEAD" }),
    ("check one clip", "check", () => new() { ["mesh"] = $"{mesh}:{clip}" }),
    ("check all clips", "check", () => new() { ["mesh"] = $"{mesh}:*" }),
    ("rig", "rig", () => new() { ["mesh"] = mesh }),
    ("rig since=HEAD", "rig", () => new() { ["mesh"] = mesh, ["since"] = "HEAD" }),
    ("poses", "poses", () => new() { ["mesh"] = mesh }),
    ("ready", "ready", () => new() { ["mesh"] = mesh }),
    ("compare", "compare", () => new() { ["mesh"] = mesh }),
    ("clips", "clips", () => new() { ["words"] = "run", ["on"] = mesh, ["from"] = "game" }),
    ("new", "new", () => new() { ["name"] = $"speed_{step++}", ["from"] = mesh }),
];
if (Word("only") is { } only) all = [.. all.Where(a => only.Split(',').Any(o => a.Name == o || a.Call == o))];

// These make a mesh anew by themselves: no edit goes before them.
bool Makes(string call) => call is "edit" or "new";

var table = new List<Row>();
try
{
    using (var idle = new Session(root)) idle.Stop();           // one of before
    Console.WriteLine($"{Environment.ProcessorCount} processors, {Session.Busy():0} % of them busy with other work before this began");
    var starts = Stopwatch.StartNew();
    var session = new Session(root);
    session.Ask("clips", new() { ["words"] = "zzz", ["from"] = "game" });
    table.Add(new("the program's start", [starts.Elapsed.TotalSeconds], [], [], "", 0, 0));

    // As every session begins.
    session.Again();
    var five = new[] { ("brief", new JsonObject { ["what"] = mesh }), ("check", new JsonObject { ["mesh"] = mesh }), ("check", new JsonObject { ["mesh"] = mesh, ["since"] = "HEAD" }), ("rig", new JsonObject { ["mesh"] = mesh }), ("poses", new JsonObject { ["mesh"] = mesh }) };
    if (Word("only") == null || Flag("five"))
    {
        foreach (var when in new[] { "in a new program", "after an edit" })
        {
            if (when != "in a new program") session.Ask("edit", new() { ["mesh"] = mesh, ["do"] = Move(), ["picture"] = false });
            var clock = Stopwatch.StartNew();
            var answers = session.All([.. five.Select(f => (f.Item1, f.Item2.DeepClone().AsObject()))]);
            Console.WriteLine($"five at once, {when}: all there after {clock.Elapsed.TotalSeconds:0.0} s");
            foreach (var a in answers) Console.WriteLine($"   {a.Call,-8}{a.Seconds,6:0.0} s   {a.Spent}");
            table.Add(new($"five at once, {when}", [clock.Elapsed.TotalSeconds], [], [], "", 0, 0));
        }
    }

    session.Again();
    foreach (var (name, call, make) in all)
    {
        if (Flag("alone")) session.Again();
        if (name == "undo") session.Ask("edit", new() { ["mesh"] = mesh, ["do"] = Move(), ["picture"] = false });
        var first = session.Ask(call, make());
        if (first.Failed) { Console.WriteLine($"{name}: {first.Text}"); }
        var again = new List<Answer>();
        if (!Makes(call)) for (var i = 0; i < 2; i++) again.Add(session.Ask(call, make()));
        var after = new List<Answer>();
        for (var i = 0; i < rounds; i++)
        {
            if (!Makes(call) || name == "undo") session.Ask("edit", new() { ["mesh"] = mesh, ["do"] = Move(), ["picture"] = false });
            after.Add(session.Ask(call, make()));
        }
        var last = after.OrderBy(a => a.Seconds).ElementAt(after.Count / 2);
        table.Add(new(name, [first.Seconds], [.. again.Select(a => a.Seconds)], [.. after.Select(a => a.Seconds)], last.Spent, last.Bytes, last.Pixels) { First = first.Spent });
        Console.WriteLine(table[^1].Line());
        Console.WriteLine($"      first: {first.Spent}\n      after an edit: {last.Spent}");
    }
    Console.WriteLine($"memory at the end: {session.Memory}");
    session.Stop();
    session.Dispose();
}
finally
{
    if (own)
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"left there: {root}"); }
}

// Beside the last one that was kept.
var before = own && File.Exists(kept) ? File.ReadAllLines(kept).Select(l => Regex.Split(l.Trim(), "  +")).Where(c => c.Length >= 4).ToDictionary(c => c[0], c => c) : [];
Console.WriteLine();
Console.WriteLine($"{"seconds",-34}{"first",8}{"again",8}{"edited",8}{"worst",8}{"KB",7}{"Mpx",6}{(before.Count > 0 ? "   kept: first, again, edited" : "")}");
foreach (var row in table)
    Console.WriteLine(row.Line() + (before.TryGetValue(row.Name, out var was) ? $"   {string.Join(", ", was.Skip(1).Take(3))}" : ""));
if (Flag("keep")) File.WriteAllLines(kept, table.Select(r => r.Line()));
return 0;

static string Source([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

sealed record Row(string Name, double[] Once, double[] Again, double[] After, string Spent, long Bytes, long Pixels)
{
    public string First = "";
    public string Line() => $"{Name,-34}{Of(Once.FirstOrDefault(-1)),8}{Of(Middle(Again)),8}{Of(Middle(After)),8}{Of(After.DefaultIfEmpty(-1).Max()),8}{(Bytes > 0 ? Bytes / 1024 : 0),7}{Pixels / 1e6,6:0.0}";
    private static string Of(double s) => s < 0 ? "-" : s.ToString("0.00");
    private static double Middle(double[] all) => all.Length == 0 ? -1 : all.Order().ElementAt(all.Length / 2);
}

sealed record Answer(string Call, double Seconds, string Text, bool Failed, long Bytes, long Pixels) { public string Spent = ""; }

// One `art mcp`, as an agent's client holds it.
sealed class Session(string root) : IDisposable
{
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "art.exe");
    private Process _process = Start(root);
    private int _id;
    public string Memory = "";

    private static Process Start(string root) =>
        Process.Start(new ProcessStartInfo(Program, "mcp") { WorkingDirectory = root, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false) })!;

    public Answer Ask(string call, JsonObject args) => All([(call, args)])[0];

    // Sent together; each answer's seconds are those until it came.
    public Answer[] All((string Call, JsonObject Args)[] calls)
    {
        var (first, clock) = (_id + 1, Stopwatch.StartNew());
        foreach (var (call, its) in calls)
            _process.StandardInput.WriteLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = call, ["arguments"] = its } }.ToJsonString());
        _process.StandardInput.Flush();
        var answers = new Answer[calls.Length];
        for (var i = 0; i < calls.Length; i++)
        {
            var line = _process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("the program ended");
            var seconds = clock.Elapsed.TotalSeconds;
            var node = JsonNode.Parse(line)!;
            var (n, content) = ((int)node["id"]! - first, node["result"]?["content"]?.AsArray() ?? []);
            var (bytes, pixels) = (0L, 0L);
            foreach (var picture in content.Where(c => (string?)c!["type"] == "image"))
            {
                var data = Convert.FromBase64String((string)picture!["data"]!);
                bytes += data.Length;
                pixels += (long)System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16)) * System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
            }
            answers[n] = new(calls[n].Call, seconds, (string?)content.FirstOrDefault()?["text"] ?? line, (bool?)node["result"]?["isError"] ?? true, bytes, pixels);
        }
        // What the program says of them, in the order they ended.
        Thread.Sleep(30);
        var said = Log().Where(l => l.Contains("spent ")).TakeLast(calls.Length).Select(l => Regex.Match(l, @"spent (\d+): (\w+); (.*)")).OrderBy(m => int.Parse(m.Groups[1].Value)).ToArray();
        foreach (var kind in calls.Select((c, i) => (c.Call, i)).GroupBy(c => c.Call))
            foreach (var (one, i) in kind.Zip(said.Where(m => m.Groups[2].Value == kind.Key))) answers[one.i].Spent = i.Groups[3].Value;
        if (said.Length > 0 && Regex.Match(said[^1].Value, @"memory (\d+ MB)") is { Success: true } memory) Memory = memory.Groups[1].Value;
        return answers;
    }

    private string[] Log()
    {
        try
        {
            using var file = new StreamReader(new FileStream(Path.Combine(root, ".noz", "art", "log.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return file.ReadToEnd().Split('\n');
        }
        catch (IOException) { return []; }
    }

    // A program that has seen nothing yet.
    public void Again()
    {
        Stop();
        Dispose();
        _process = Start(root);
        Ask("clips", new() { ["words"] = "zzz", ["from"] = "game" });
    }

    public void Stop() => Process.Start(new ProcessStartInfo(Program, "stop") { WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true })!.WaitForExit();

    public void Dispose()
    {
        try { _process.StandardInput.Close(); _process.WaitForExit(5000); _process.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or IOException) { }
    }

    // How much of the processors is at work, over half a second.
    public static double Busy()
    {
        GetSystemTimes(out var idle, out var kernel, out var user);
        Thread.Sleep(500);
        GetSystemTimes(out var idle2, out var kernel2, out var user2);
        var all = kernel2 - kernel + (user2 - user);
        return all > 0 ? 100.0 * (all - (idle2 - idle)) / all : 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
