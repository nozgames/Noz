//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Drive;

// A picture in a tool result: the bytes sent (downscaled when the file is larger than the caller's
// limit), and the full file's path.
public sealed record ToolImage(byte[] Bytes, string Mime, string? Path);

public sealed class ToolResult
{
    public List<string> Texts { get; } = [];
    public byte[]? Png { get; set; }
    public string? ImagePath { get; set; }
    // More pictures, after Png, in the order the result's text lists them (MCP: image content; CLI: their paths are in the text).
    public List<ToolImage> Images { get; } = [];
    // The pictures are pieces of one picture, each already at the budget (a montage):
    // from a shell each is its own look file, not shrunk into one sheet.
    public bool LookApart { get; set; }
    public bool IsError { get; set; }
    // What a shell gets back (drive.cmd) when it isn't an error's 1: a check that ran and found something.
    public int Exit { get; set; }

    public static ToolResult Text(string text, bool error = false)
    {
        var r = new ToolResult { IsError = error };
        r.Texts.Add(text);
        return r;
    }
}

// One tool: its MCP schema, its positional parameters for the CLI ("line*" takes the rest), and its handler.
public sealed record ToolDef(string Name, string Description, JsonObject Schema, string[] Positional, Func<JsonObject, CancellationToken, Task<ToolResult>> Run);

public static partial class Driver
{
    // Set in MCP mode: games started by this server quit when it exits (--diag-parent).
    public static int? ParentPid { get; set; }
    public static int IdleSeconds { get; set; } = 600;
    public static TimeSpan StartTimeout { get; set; } = TimeSpan.FromSeconds(90);

    // Every tool: the shared ones, then the game's.
    public static List<ToolDef> All => _all ??= Build();
    static List<ToolDef>? _all;

    // What the game's program says of its game. Set before anything else here is used.
    public static Game Game
    {
        get => _game ?? throw new InvalidOperationException("Driver.Game is not set.");
        set => (_game, _all) = (value, null);
    }
    static Game? _game;

    // The game's program: `mcp` serves, anything else is one tool call.
    public static async Task<int> RunAsync(Game game, string[] args)
    {
        Game = game;
        Console.OutputEncoding = new UTF8Encoding(false);
        // run.cmd asks before each call: 0 when the copy it runs is of today's code, built now if it had to be.
        if (args is [OwnBuild, var project]) return await BuildSelfAsync(project);
        RunCopies.Cleanup();
        if (args is not ["mcp", ..]) return await Cli.RunAsync(args);
        await Server.ServeAsync();
        return 0;
    }

    public const string OwnBuild = "--own-build";

    static async Task<int> BuildSelfAsync(string project)
    {
        try
        {
            // The game's root: run/<stamp>/ is in its artifacts/temp/<program>.
            var root = Path.GetFullPath("../../../../..", AppContext.BaseDirectory);
            var log = Path.Combine(UpToDate.FolderOf(root), "own-build.log");
            return (await UpToDate.BuildAsync(root, project, ["-c", "Release"], false, log, BuildTimeout, default, "own")).Code ?? 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    public static ToolDef? Find(string name) => All.Find(t => t.Name == name);

    public static async Task<ToolResult> CallAsync(string name, JsonObject? args, CancellationToken ct)
    {
        var tool = Find(name);
        if (tool == null) return ToolResult.Text($"Unknown tool '{name}'. Tools: {string.Join(", ", All.Select(t => t.Name))}.", true);
        try
        {
            return await tool.Run(args ?? [], ct);
        }
        catch (ToolException e)
        {
            return ToolResult.Text(e.Message, true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return ToolResult.Text($"{name} failed: {e.GetType().Name}: {e.Message}", true);
        }
    }

    public const string RootProp = """
        "root":{"type":"string","description":"Worktree to act on (any folder inside it). Default: the working copy whose drive.cmd started the server. Each worktree gets its own pipe names and UDP port."}
        """;
    public static string NameProp => $$"""
        "name":{"type":"string","enum":[{{Enum(Instances.Names)}}],"description":{{JsonSerializer.Serialize(Game.NameSays)}}}
        """;
    static string Enum(IEnumerable<string> words) => string.Join(",", words.Select(w => $"\"{w}\""));

    // cmd's inputs: what every game takes, and the game's own buttons between.
    public static string InputProps => """
        ,"forward":{"type":"number","description":"-1..1, + is forward."}
        ,"right":{"type":"number","description":"-1..1, + is right."}
        """ + Game.InputProps + """
        ,"yawDelta":{"type":"number","description":"Degrees turned per frame."}
        ,"pitch":{"type":"number","description":"Absolute view pitch, degrees."}
        ,"aimAt":{"type":"integer","description":"Entity number to keep the view on every frame, as this instance draws it (overrides yawDelta/pitch)."}
        ,"frames":{"type":"integer","description":"Frames to hold the input. Default 60: a second at game_start's 60 frames a second."}
        """;

    public const string MaxPxProp = """
        "max_px":{"type":"integer","description":"Pictures in the answer are downscaled so their longer side is at most this (default 1024: a picture costs about width x height / 750 tokens; up to 1568, the most a model is shown). The full file's path is always given."}
        """;

    public static string OnProp => $$"""
        "on":{"type":"string","enum":["here","mac"],"description":"Where: this PC (default), or the Mac over ssh, which keeps this PC free (docs/mac.md). Build there before starting there; every other tool then finds the game where it runs. Default: the environment's {{Game.Variable("ON")}}."}
        """;

    public static JsonObject Schema(string properties, params string[] required)
    {
        var json = $$"""{"type":"object","properties":{{{properties}}},"required":[{{string.Join(",", required.Select(r => $"\"{r}\""))}}]}""";
        return JsonNode.Parse(json)!.AsObject();
    }

    public static List<ToolDef> Build() =>
    [
        new("game_build",
            $"Build the game: dotnet build <root>/{Game.Project} -c <config> (imports every asset first when artifacts/assets is missing or not finished); left out when nothing it reads has changed since its last success (build=on: never). Returns success plus the errors and warnings, trimmed. Refuses while instances of the same root and config are running (their files are locked): game_stop first.",
            Schema(RootProp + "," + OnProp + ""","config":{"type":"string","enum":["Debug","Release"],"description":"Default Debug."},"build":{"type":"string","enum":["auto","on"],"description":"auto (default): not when up to date. on: always."}"""),
            [], GameBuild),

        new("game_start",
            "Start a game instance from the last build (dotnet run --no-build) with the diagnostics pipe, and wait until it answers 'about' (cold start can take several seconds). 'host' hosts on 127.0.0.1:<root port>; the clients join it. " + Game.StartSays + "Returns about's result; if the game exits early, returns its log tail. An instance started by the MCP server quits when the server exits; any instance quits after 10 minutes with no requests. Build first with game_build.",
            Schema(RootProp + "," + OnProp + "," + NameProp + """
                ,"connect":{"type":"string","enum":["host"],"description":"Clients only: the instance to join. Default host."}
                ,"latency":{"type":"number","description":"NetSim latency, ms."}
                ,"jitter":{"type":"number","description":"NetSim jitter, ms."}
                ,"loss":{"type":"number","description":"NetSim packet loss 0..1."}
                ,"config":{"type":"string","enum":["Debug","Release"],"description":"Default Debug."}
                ,"foreground":{"type":"boolean","description":"Open a normal window that takes focus. Default false: the window opens in the background (--background), never takes keyboard focus and sits behind other windows; it still renders and screenshots work."}
                ,"sound":{"type":"boolean","description":"Let the game make sound (for a human who wants to listen). Default false: the game runs with --mute, audio works as usual (voices, the 'sounds' query) but the output is silent."}
                ,"fps":{"type":"number","description":"Most frames a second. Default 60 in the background, so that agents' games leave the graphics card to whoever plays on it; none in the foreground. 0: none, for measuring the frame rate."}
                ,"extraArgs":{"type":"array","items":{"type":"string"},"description":"More game arguments, e.g. [\"--udp-local\"]."}
                """ + Game.StartProps, "name"),
            ["name"], GameStart),

        new("game_list",
            "List game instances with name, root, pid, pipe, port, config, alive and log path, and a running editor (editor_start) as name editor. Without root, lists every worktree's. Removes records of instances that have exited.",
            Schema(RootProp),
            [], GameList),

        new("game_stop",
            "Stop an instance (or all of this root's games with name=games; name=all stops the running editor too, as editor_stop): sends 'quit', and kills the process if it hasn't exited after 10 s.",
            Schema(RootProp + $$""","name":{"type":"string","enum":[{{Enum(Instances.Names)}},"games","all"],"description":"Instance name; games: every game instance of the root (the editor keeps running); all: the games and the editor."}""", "name"),
            ["name"], GameStop),

        new("query",
            "Send any diagnostics command to an instance and return its JSON result (new warnings/errors the game logged are appended). Commands: about, help (lists what this build has), quit, log {since?,max?}, errors, frame {path,width?}, perf {frames?}, players, net, exec {line}, cmd {forward?,right?,yawDelta?,pitch?,aimAt?,frames, the buttons of the tool cmd}. New game commands work here without rebuilding the server.",
            Schema(RootProp + "," + NameProp + """
                ,"cmd":{"type":"string","description":"Command name."}
                ,"args":{"type":"object","description":"Command arguments."}
                ,"timeoutSeconds":{"type":"number","description":"Answer timeout. Default 15 (longer for cmd/perf by frame count)."}
                """, "name", "cmd"),
            ["name", "cmd"], Query),

        new("cmd",
            "Drive an instance's player input for N frames (60 are a second, unless game_start had another fps) using the normal UserCmd path and return its result. forward/right are -1..1. Use capture or saveTo to request a rendered frame immediately after a successful input, for example to catch what is gone a moment later.",
            Schema(RootProp + "," + NameProp + InputProps + """
                ,"capture":{"type":"boolean","description":"Request a frame as soon as cmd returns. Default false."}
                ,"width":{"type":"integer","minimum":1,"maximum":4096,"description":"Capture width in pixels. Default 640."}
                ,"saveTo":{"type":"string","description":"Capture and save a PNG. Relative paths start at the worktree root."}
                """, "name"),
            ["name"], Cmd),

        new("exec",
            "Run a console line on an instance (the game's 'exec' command), such as 'setpos 0 1 0'.",
            Schema(RootProp + "," + NameProp + ""","line":{"type":"string"}""", "name", "line"),
            ["name", "line*"], Exec),

        new("screenshot",
            "Capture an instance's rendered frame (the game's 'frame' command) and return it as an image. Default width 640 px.",
            Schema(RootProp + "," + NameProp + """
                ,"width":{"type":"integer","description":"Image width in px. Default 640."}
                ,"saveTo":{"type":"string","description":"Also copy the PNG to this path."}
                """, "name"),
            ["name"], Screenshot),

        new("wait",
            "Poll a command until a condition on its result holds or the timeout passes (never a blind sleep). path is a simple JSON path into the result: 'connected', 'players[0].origin.x', 'players.length', 'players[-1].name'. op: == != > < >= <= exists (or eq ne gt lt ge le). Returns met, elapsed, the value at path and the last result; not met is an error.",
            Schema(RootProp + "," + NameProp + """
                ,"cmd":{"type":"string","description":"Command to poll, e.g. players or net."}
                ,"args":{"type":"object","description":"Command arguments."}
                ,"path":{"type":"string"}
                ,"op":{"type":"string","enum":["==","!=",">","<",">=","<=","exists","eq","ne","gt","lt","ge","le"]}
                ,"value":{"description":"Value to compare with (not needed for exists)."}
                ,"timeoutSeconds":{"type":"number","description":"Default 10."}
                ,"intervalMs":{"type":"integer","description":"Delay between polls. Default 100."}
                """, "name", "cmd", "path", "op"),
            ["name", "cmd", "path", "op", "value"], Wait),

        new("picture",
            "Look at picture files as ONE image at the picture budget's size (default longest side 1024 px: a picture costs about width x height / 750 tokens): several in a near-square grid, each fitted into an equal cell, in the order given; crop= a part of one picture (x,y,w,h in its pixels) to see a detail at full size. Cheaper than opening a whole 2-5 MP sheet, and one call for several crops. The answer lists each file's size. From a shell: drive picture a.png b.png --columns 2 --max_px 1568, drive picture a.png --crop 400,120,300,200.",
            Schema(RootProp + """
                ,"paths":{"type":"array","items":{"type":"string"},"description":"PNG or JPG files (absolute, or relative to the root), in order."}
                ,"columns":{"type":"integer","description":"Columns of the grid (default: near square)."}
                ,"crop":{"type":"string","description":"x,y,w,h: this part of the (single) picture."}
                ,
                """ + MaxPxProp, "paths"),
            ["paths*"], PictureTool),

        .. EditorDefs(),
        .. TestDefs(),
        .. NotesDefs(),
        .. DocsDefs(),
        .. Game.FrameRate != null ? FrameRateDefs() : [],
        .. Game.Tools(),
    ];

    public static Task<ToolResult> PictureTool(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var words = a["paths"] is JsonArray list ? list.Select(x => x?.ToString() ?? "").ToList()
            : (Str(a, "paths") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var paths = words.Where(w => w.Length > 0).Select(w => Path.GetFullPath(w, root.Path)).ToList();
        if (paths.Count == 0) throw new ToolException("Give paths=[...] (one or more picture files).");
        foreach (var p in paths) if (!File.Exists(p)) throw new ToolException($"No file at {p}.");
        var maxPx = Pictures.Limit(Num(a, "max_px"));
        var dir = Path.Combine(Instances.StateDir, "look");
        Directory.CreateDirectory(dir);
        var outPath = Path.Combine(dir, $"picture-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        var images = paths.Select(p => SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(p)).ToList();
        var o = new JsonObject();
        try
        {
            o["files"] = new JsonArray(paths.Zip(images).Select(x => (JsonNode)$"{x.First} ({x.Second.Width}x{x.Second.Height})").ToArray());
            if (Str(a, "crop") is { Length: > 0 } crop)
            {
                if (images.Count != 1) throw new ToolException("crop= takes one picture.");
                var n = crop.Split(',', ' ').Where(x => x.Length > 0).Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                if (n.Length != 4) throw new ToolException("crop=x,y,w,h");
                var rect = SixLabors.ImageSharp.Rectangle.Intersect(new SixLabors.ImageSharp.Rectangle(n[0], n[1], n[2], n[3]), images[0].Bounds);
                if (rect.Width <= 0 || rect.Height <= 0) throw new ToolException($"crop {crop} is outside the picture ({images[0].Width}x{images[0].Height}).");
                SixLabors.ImageSharp.Processing.ProcessingExtensions.Mutate(images[0], x => SixLabors.ImageSharp.Processing.CropExtensions.Crop(x, rect));
                o["crop"] = $"{rect.X},{rect.Y},{rect.Width},{rect.Height}";
            }
            Pictures.Sheet(images, outPath, maxPx, Num(a, "columns") is { } c ? (int)c : null);
        }
        finally { foreach (var i in images) i.Dispose(); }
        var result = new ToolResult();
        o["pictures"] = new JsonArray(Pictures.Attach(result, outPath, maxPx, paths.Count > 1 ? "in the order given, left to right, row by row" : null));
        result.Texts.Add(Lines(o));
        return Task.FromResult(result);
    }

    // ---- arguments ----

    public static string? Str(JsonObject a, string key) => a[key] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        var n => n.ToJsonString(),
    };

    public static string ReqStr(JsonObject a, string key) =>
        Str(a, key) is { Length: > 0 } s ? s : throw new ToolException($"Missing required argument '{key}'.");

    public static double? Num(JsonObject a, string key) => a[key] switch
    {
        null => null,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture),
        JsonValue v when v.GetValueKind() == JsonValueKind.String && double.TryParse(v.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => throw new ToolException($"Argument '{key}' must be a number."),
    };

    public static bool Bool(JsonObject a, string key) => a[key] switch
    {
        null => false,
        JsonValue v when v.GetValueKind() == JsonValueKind.True => true,
        JsonValue v when v.GetValueKind() == JsonValueKind.False => false,
        JsonValue v when v.GetValueKind() == JsonValueKind.String && bool.TryParse(v.GetValue<string>(), out var b) => b,
        // 1 and 0 too.
        JsonValue v when v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<double>(out var d) && d is 0 or 1 => d == 1,
        JsonValue v when v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is "1" or "0" => v.GetValue<string>() == "1",
        _ => throw new ToolException($"Argument '{key}' must be true or false (or 1 or 0)."),
    };

    public static string Inv(double d) => d.ToString(CultureInfo.InvariantCulture);

    public static List<string> StringsOf(JsonNode? n) => n switch
    {
        JsonArray list => list.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList(),
        JsonValue v => [v.ToString()],
        _ => [],
    };

    public static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // A result's JSON: a line a key, and a line an item for a list of objects, so it reads as a table.
    public static string Lines(JsonObject o)
    {
        var sb = new StringBuilder("{\n");
        var n = 0;
        foreach (var (key, value) in o)
        {
            sb.Append(' ').Append(JsonSerializer.Serialize(key, Relaxed)).Append(": ");
            // Objects a line each; so are long lines of text (a row each, a fault each).
            if (value is JsonArray { Count: > 1 } list && (list.All(x => x is JsonObject or JsonArray) || list.All(x => x is JsonValue) && list.ToJsonString(Relaxed).Length > 160))
            {
                sb.Append("[\n");
                for (var k = 0; k < list.Count; k++) sb.Append("  ").Append(list[k]!.ToJsonString(Relaxed)).Append(k + 1 < list.Count ? ",\n" : "\n");
                sb.Append(" ]");
            }
            else sb.Append(value?.ToJsonString(Relaxed) ?? "null");
            sb.Append(++n < o.Count ? ",\n" : "\n");
        }
        return sb.Append('}').ToString();
    }

    public static string NewOutDir(string tool)
    {
        var parent = Path.Combine(Instances.StateDir, "out");
        Directory.CreateDirectory(parent);
        try
        {
            foreach (var d in Directory.GetDirectories(parent))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-24)) Directory.Delete(d, true);
        }
        catch { }
        var dir = Path.Combine(parent, $"{tool}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string Compact(JsonNode? n) => n == null ? "null" : n.ToJsonString();

    // ---- game_build ----

    [GeneratedRegex(@"\b(error|warning) [A-Za-z]+\d+\s*:")]
    public static partial Regex DiagnosticLine();

    // Keep build and run --no-build in the same output directory even when the SDK infers different runtimes.
    public static string[] GameRuntimeArgs(string config, bool windows) =>
        windows && config == "Release" ? ["--runtime", "win-x64"] : [];

    public static async Task<ToolResult> GameBuild(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var config = Config(a);
        var mac = MacGame.Wanted(Str(a, "on"));
        var running = Instances.All().Where(r => r.Hash == root.Hash && r.Config == config && r.OnMac == mac && r.IsAlive()).Select(r => r.Name).ToList();
        if (running.Count > 0)
            throw new ToolException($"Instances of {root.Path} ({config}) are running: {string.Join(", ", running)}. Their files are locked; game_stop them first.");

        // (On the Mac the import is mac.sh's, there.)
        var imported = mac ? null : await EnsureImported(root, ct);
        var log = Path.Combine(Instances.LogsDir, $"{root.Hash}-build{(mac ? "-mac" : "")}.log");
        var sw = Stopwatch.StartNew();
        Built? here = null;
        var code = mac
            ? await Launcher.RunAsync(MacGame.BashExe(), [root.Path.Replace('\\', '/') + "/eng/mac/mac.sh", "play", "build", config], root.Path, log, TimeSpan.FromMinutes(20), ct)
            : (here = await UpToDate.BuildAsync(root.Path, root.Project, ["-c", config, .. GameRuntimeArgs(config, OperatingSystem.IsWindows())], BuildForced(a), log, TimeSpan.FromMinutes(10), ct)).Code;
        if (here is { UpToDate: true }) return ToolResult.Text($"build: up to date ({config}, {root.Path}): nothing it reads has changed since its last success (build=on builds all the same).{(imported != null ? "\n" + imported : "")}");
        var seconds = here?.Seconds ?? sw.Elapsed.TotalSeconds;
        var text = ReadAll(log);

        var (errors, warnings) = BuildDiagnostics(text, root.Path);
        var ok = code == 0;
        var sb = new StringBuilder();
        sb.Append(code == null ? "Build TIMED OUT" : ok ? "Build succeeded" : "Build FAILED")
          .Append($" in {seconds:0.0} s ({config}, {root.Path}{(mac ? ", on the Mac" : "")}): {errors.Count} error(s), {warnings.Count} warning(s).\n");
        if (here != null) sb.Append("built because: ").Append(here.Why).Append('\n');
        if (imported != null) sb.Append(imported).Append('\n');
        // What was sent and imported there.
        if (mac) foreach (var line in text.Split('\n').Where(l => l.StartsWith("sent ") || l.Contains("with the importer's build"))) sb.Append(line.TrimEnd()).Append('\n');
        AppendList(sb, "errors", errors, 30);
        AppendList(sb, "warnings", warnings, 15);
        if (!ok && errors.Count == 0)
            sb.Append("log tail:\n").Append(Instances.LogTail(log, 30)).Append('\n');
        sb.Append("log: ").Append(log);
        return ToolResult.Text(sb.ToString(), !ok);
    }

    public static void AppendList(StringBuilder sb, string title, List<string> items, int max)
    {
        if (items.Count == 0) return;
        sb.Append(items.Count > max ? $"{title} (first {max} of {items.Count}):\n" : $"{title}:\n");
        foreach (var item in items.Take(max)) sb.Append("  ").Append(item).Append('\n');
    }

    public static string ReadAll(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(fs).ReadToEnd();
        }
        catch { return ""; }
    }

    public static string Config(JsonObject a)
    {
        var c = Str(a, "config") ?? "Debug";
        if (c.Equals("debug", StringComparison.OrdinalIgnoreCase)) return "Debug";
        if (c.Equals("release", StringComparison.OrdinalIgnoreCase)) return "Release";
        throw new ToolException("config must be Debug or Release.");
    }

    // The game's imported assets (artifacts/assets, not in git) made from nothing when the folder is
    // missing: a fresh checkout or worktree, or after artifacts/ was cleared. import.cmd builds the
    // editor when needed and imports every asset. The same while an import is at work or after one that was cut
    // off: it waits for that one and does what is left. Otherwise nothing: a changed asset is imported by
    // `import` (or the editor) as before. Returns a line for the answer, or null when nothing ran.
    public static async Task<string?> EnsureImported(GameRoot root, CancellationToken ct)
    {
        if (root.HasImportedAssets) return null;
        var why = Directory.Exists(root.ImportedAssets) ? "was not finished" : "was missing";
        var (seconds, log) = await Import(root, ct);
        return $"imported every asset first ({root.ImportedAssets} {why}): {seconds:0.0} s, log {log}";
    }

    // import.cmd (import.sh off Windows): every stale asset (at once when nothing changed).
    public static async Task<(double Seconds, string Log)> Import(GameRoot root, CancellationToken ct)
    {
        Directory.CreateDirectory(Instances.LogsDir);
        var log = Path.Combine(Instances.LogsDir, $"{root.Hash}-import.log");
        var sw = Stopwatch.StartNew();
        var script = OperatingSystem.IsWindows() ? "import.cmd" : "import.sh";
        var code = OperatingSystem.IsWindows()
            ? await Launcher.RunAsync("cmd", ["/d", "/c", Path.Combine(root.Path, script)], root.Path, log, TimeSpan.FromMinutes(20), ct)
            : await Launcher.RunAsync("bash", [Path.Combine(root.Path, script)], root.Path, log, TimeSpan.FromMinutes(20), ct);
        if (code != 0 || !Directory.Exists(root.ImportedAssets))
            throw new ToolException($"{script} failed (exit {code?.ToString() ?? "timeout"}). {log}:\n{Instances.LogTail(log, 30)}");
        return (sw.Elapsed.TotalSeconds, log);
    }

    public static string DotnetExe()
    {
        var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrEmpty(host) && File.Exists(host)) return host;
        var self = Environment.ProcessPath;
        if (self != null && Path.GetFileNameWithoutExtension(self).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return self;
        return "dotnet";
    }

    // ---- game_start ----

    public static List<string> GameArgs(GameRoot root, string name, string? connect, JsonObject a, int? parentPid)
    {
        var args = new List<string> { "--diag", root.PipeFor(name) };
        if (parentPid != null) args.AddRange(["--diag-parent", parentPid.Value.ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["--diag-idle", IdleSeconds.ToString(CultureInfo.InvariantCulture), "--name", name, "--log-console"]);
        args.AddRange(Game.StartArgs(root, name, a));
        // The user is usually typing elsewhere: agent-started windows never take focus.
        if (!Bool(a, "foreground")) args.Add("--background");
        // The graphics card is the user's too: what nobody watches draws no more than it needs.
        var fps = Num(a, "fps") ?? (Bool(a, "foreground") ? 0 : BackgroundFps);
        if (fps is not (0 or (>= 10 and <= 1000))) throw new ToolException("fps must be 0 (no cap) or from 10 to 1000.");
        if (fps > 0) args.AddRange(["--diag-fps", Inv(fps)]);
        // The user hears whatever plays: agent-started games are silent unless sound is asked for.
        // Audio still runs (voices, the `sounds` query); only the output is muted.
        if (!Bool(a, "sound")) args.Add("--mute");
        if (Num(a, "latency") is { } latency) args.AddRange(["--latency", Inv(Math.Round(latency))]);
        if (Num(a, "jitter") is { } jitter) args.AddRange(["--jitter", Inv(Math.Round(jitter))]);
        if (Num(a, "loss") is { } loss)
        {
            if (loss < 0 || loss > 1) throw new ToolException("loss must be between 0 and 1.");
            args.AddRange(["--loss", Inv(loss)]);
        }
        if (a["extraArgs"] is JsonArray extra)
        {
            foreach (var e in extra)
            {
                var s = e?.ToString() ?? "";
                if (s.Equals("--lan", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException("--lan is not allowed: it triggers a Windows Firewall prompt.");
                if (s is "--host" or "--connect" or "--diag" or "--diag-parent" or "--diag-idle" or "--diag-fps" or "--name" or "--background" or "--mute" || Game.StartOwns.Contains(s))
                    throw new ToolException($"{s} is set by game_start; don't pass it in extraArgs.");
                args.Add(s);
            }
        }
        return args;
    }

    public static List<string> GameRunArgs(GameRoot root, string config, bool windows, List<string> gameArgs) =>
        ["run", "--no-build", "--no-launch-profile", "--project", root.Project, "-c", config,
            .. GameRuntimeArgs(config, windows), "--", .. gameArgs];

    public static async Task<ToolResult> GameStart(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var name = ReqStr(a, "name");
        Instances.ValidateName(name);
        var config = Config(a);

        var existing = Instances.Find(root, name);
        if (existing != null)
        {
            if (existing.IsAlive())
                throw new ToolException($"Instance '{name}' is already running in {root.Path} (pid {existing.Pid}, pipe {existing.Pipe}). game_stop it first, or use it as is.");
            Instances.Remove(existing);
        }

        var mac = MacGame.Wanted(Str(a, "on"));
        string? connect = null;
        if (Game.Joins.Contains(name))
        {
            connect = Str(a, "connect") ?? "host";
            if (connect != "host") throw new ToolException("connect must be 'host'.");
            var host = Instances.Find(root, connect);
            if (host != null && !host.IsAlive()) host = null;
            if (host == null && !(Game.JoinsLater.Length > 0 && Bool(a, Game.JoinsLater)))
                throw new ToolException($"No '{connect}' instance is running in {root.Path}; start it first.");
            // A client runs where its host does: each is on that machine's loopback alone.
            if (host != null)
            {
                if (!string.IsNullOrWhiteSpace(Str(a, "on")) && mac != host.OnMac)
                    throw new ToolException($"'{connect}' runs {(host.OnMac ? "on the Mac" : "here")}: a client has to run where its host does.");
                mac = host.OnMac;
            }
        }
        else if (Str(a, "connect") != null)
        {
            throw new ToolException($"{name} doesn't connect; connect is for {string.Join(", ", Game.Joins)}.");
        }

        var log = Path.Combine(Instances.LogsDir, $"{root.Hash}-{name}.log");
        var pipe = root.PipeFor(name);
        int pid;
        long ticks;
        if (mac)
        {
            if (Bool(a, "foreground") || Bool(a, "sound"))
                throw new ToolException("A game on the Mac is always in the background and muted; foreground and sound are for a game here.");
            var place = MacGame.ReadPlace(root, config);
            var port = MacGame.FreePort();
            pipe = new MacGame(place.Host, place.Folder, port).Address;
            // No --diag-parent: this server's pid means nothing there. The game ends with its ssh, or idle.
            (pid, ticks) = Launcher.Start(MacGame.SshExe(), MacGame.SshArgs(place, root, name, config, port, GameArgs(root, name, connect, a, null)), root.Path, log);
        }
        else
        {
            await EnsureImported(root, ct);
            (pid, ticks) = Launcher.Start(DotnetExe(), GameRunArgs(root, config, OperatingSystem.IsWindows(), GameArgs(root, name, connect, a, ParentPid)), root.Path, log);
        }
        var rec = new InstanceRecord
        {
            Name = name, Root = root.Path, Hash = root.Hash, Pid = pid, StartTicks = ticks,
            Pipe = pipe, Port = root.Port, Config = config, Log = log,
            Connect = connect, ParentPid = ParentPid, StartedUtc = DateTime.UtcNow,
        };
        Instances.Save(rec);

        var sw = Stopwatch.StartNew();
        try
        {
            await using var client = await DiagClient.ConnectAsync(rec.Pipe, StartTimeout, rec.IsAlive, ct);
            var about = await client.RequestAsync("about", null, TimeSpan.FromSeconds(30), ct);
            var r = ToolResult.Text(
                $"{name} started{(mac ? " on the Mac" : "")} in {sw.Elapsed.TotalSeconds:0.0} s: pid {pid}, pipe {rec.Pipe}, port {rec.Port}, {config}{(about.Result?["frameCap"] is JsonValue cap && cap.TryGetValue<double>(out var most) && most > 0 ? $", at most {Inv(most)} frames a second" : "")}, log {log}\n" +
                $"about: {FormatResponse(about)}", !about.Ok);
            return r;
        }
        catch (ProcessGoneException)
        {
            Instances.Remove(rec);
            return ToolResult.Text($"{name} exited after {sw.Elapsed.TotalSeconds:0.0} s, before its diagnostics pipe answered. If it failed to start: did game_build ({config}) succeed, and does this build have --diag? Log tail ({log}):\n{Instances.LogTail(log, 40)}", true);
        }
        catch (Exception e) when (e is ToolException or IOException)
        {
            KillTree(pid);
            Instances.Remove(rec);
            return ToolResult.Text($"{name} didn't answer on pipe {rec.Pipe} ({e.Message}); killed it. Log tail ({log}):\n{Instances.LogTail(log, 40)}", true);
        }
    }

    public const double BackgroundFps = 60;

    public static void KillTree(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            p.WaitForExit(5000);
        }
        catch { }
    }

    // ---- game_list ----

    public static Task<ToolResult> GameList(JsonObject a, CancellationToken ct)
    {
        string? filter = null;
        if (Str(a, "root") != null) filter = GameRoot.Resolve(Str(a, "root")).Hash;
        var arr = new JsonArray();
        foreach (var rec in Instances.All())
        {
            if (filter != null && rec.Hash != filter) continue;
            var alive = rec.IsAlive();
            arr.Add(rec.ToJson(alive));
            if (!alive) Instances.Remove(rec);
        }
        // A kept editor (editor_start) is listed with them.
        foreach (var file in Directory.Exists(Apps.Dir) ? Directory.GetFiles(Apps.Dir, $"*-{EditorName}.json") : [])
        {
            var hash = Path.GetFileName(file).Split('-')[0];
            if (filter != null && hash != filter) continue;
            InstanceRecord? rec;
            try { rec = JsonSerializer.Deserialize<InstanceRecord>(File.ReadAllText(file)); }
            catch { continue; }
            if (rec == null) continue;
            var alive = rec.Pid != 0 && rec.IsAlive();
            var row = rec.ToJson(alive);
            row["config"] = "editor";
            arr.Add(row);
            if (!alive) Apps.Remove(rec);
        }
        string here;
        try { here = GameRoot.Resolve(null).Path; }
        catch { here = GameRoot.DefaultPath + " (not a working copy)"; }
        var header = arr.Count == 0 ? "No instances." : $"{arr.Count} instance(s).";
        return Task.FromResult(ToolResult.Text($"{header} Default root: {here}\n{arr.ToJsonString()}"));
    }

    // ---- game_stop ----

    public static async Task<ToolResult> GameStop(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var name = ReqStr(a, "name");
        List<InstanceRecord> targets;
        if (name == "games")
        {
            targets = Instances.All().Where(r => r.Hash == root.Hash).ToList();
            if (targets.Count == 0) return ToolResult.Text($"No game instances in {root.Path}.");
        }
        else if (name == "all")
        {
            targets = Instances.All().Where(r => r.Hash == root.Hash).ToList();
            // The kept editor goes with them (editor_stop: what it changed in the worktree is said).
            string? editor = null;
            if (RunningEditor(root) != null) editor = "editor: " + (await StopEditorAsync(root, keep: false, ct)).ToJsonString();
            if (targets.Count == 0) return ToolResult.Text(editor ?? $"No instances in {root.Path}.");
            var stopped = await Task.WhenAll(targets.Select(r => StopOne(r, ct)));
            return ToolResult.Text(string.Join('\n', editor == null ? stopped : stopped.Append(editor)));
        }
        else
        {
            Instances.ValidateName(name);
            var rec = Instances.Find(root, name);
            if (rec == null) return ToolResult.Text($"'{name}' is not running in {root.Path}.");
            targets = [rec];
        }

        var lines = await Task.WhenAll(targets.Select(r => StopOne(r, ct)));
        return ToolResult.Text(string.Join('\n', lines));
    }

    public static async Task<string> StopOne(InstanceRecord rec, CancellationToken ct)
    {
        try
        {
            if (!rec.IsAlive()) return $"{rec.Name}: was not running.";
            try
            {
                await using var client = await DiagClient.ConnectAsync(rec.Pipe, TimeSpan.FromSeconds(3), rec.IsAlive, ct);
                await client.RequestAsync("quit", null, TimeSpan.FromSeconds(3), ct);
            }
            catch (Exception e) when (e is ToolException or ProcessGoneException or IOException) { }

            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (!rec.IsAlive()) return $"{rec.Name}: quit in {sw.Elapsed.TotalSeconds:0.0} s.";
                await Task.Delay(100, ct);
            }
            KillTree(rec.Pid);
            return rec.IsAlive() ? $"{rec.Name}: could not kill pid {rec.Pid}." : $"{rec.Name}: didn't quit within 10 s; killed pid {rec.Pid}.";
        }
        finally
        {
            if (!rec.IsAlive()) Instances.Remove(rec);
        }
    }

    // ---- query / cmd / exec ----

    public static string FormatResponse(DiagResponse r)
    {
        var sb = new StringBuilder(r.Ok ? Compact(r.Result) : "error: " + r.Error);
        if (r.Errors is { Count: > 0 })
        {
            sb.Append("\nnew warnings/errors in the game log:");
            foreach (var e in r.Errors) sb.Append("\n  ").Append(e is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : Compact(e));
        }
        return sb.ToString();
    }

    public static TimeSpan DefaultTimeout(string cmd, JsonNode? args)
    {
        var frames = 0;
        if (args is JsonObject o && o["frames"] is JsonValue fv && double.TryParse(fv.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
            frames = (int)f;
        return cmd switch
        {
            "cmd" or "perf" => TimeSpan.FromSeconds(15 + Math.Max(frames, 0) / 20.0),
            "frame" => TimeSpan.FromSeconds(30),
            _ => TimeSpan.FromSeconds(15),
        };
    }

    // A game that lives answers its pipe in milliseconds, however busy it is; but on a full PC this program itself
    // may not run for seconds. One that is gone ends the wait at once.
    public static readonly TimeSpan ReachTimeout = TimeSpan.FromSeconds(60);

    public static async Task<DiagResponse> Ask(JsonObject a, string cmd, JsonNode? args, TimeSpan? timeout, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var rec = Instances.Require(root, ReqStr(a, "name"));
        await using var client = await DiagClient.ConnectAsync(rec.Pipe, ReachTimeout, rec.IsAlive, ct);
        return await client.RequestAsync(cmd, args, timeout ?? DefaultTimeout(cmd, args), ct);
    }

    public static TimeSpan? Seconds(JsonObject a, string key) => Num(a, key) is { } s ? TimeSpan.FromSeconds(s) : null;

    public static async Task<ToolResult> Query(JsonObject a, CancellationToken ct)
    {
        var cmd = ReqStr(a, "cmd");
        var resp = await Ask(a, cmd, a["args"], Seconds(a, "timeoutSeconds"), ct);
        return ToolResult.Text(FormatResponse(resp), !resp.Ok);
    }

    static Dictionary<string, JsonNode> InputFields => JsonNode.Parse("{" + InputProps.TrimStart().TrimStart(',') + "}")!.AsObject().ToDictionary(p => p.Key, p => p.Value!);

    public static async Task<ToolResult> Cmd(JsonObject a, CancellationToken ct)
    {
        var capture = Bool(a, "capture") || Str(a, "saveTo") is { Length: > 0 };
        if (capture && a["width"] != null &&
            (Num(a, "width") is not { } width || !double.IsInteger(width) || width is < 1 or > 4096))
            throw new ToolException("Capture width must be an integer from 1 to 4096.");
        var args = new JsonObject();
        // Each input as its schema says.
        foreach (var (key, field) in InputFields)
        {
            if (a[key] is not { } given) continue;
            if (field["type"]?.ToString() is "number" or "integer") args[key] = Num(a, key);
            else if (field["type"]?.ToString() == "boolean") args[key] = Bool(a, key);
            else if (Str(a, key) is { Length: > 0 } word) args[key] = word;
        }
        args["frames"] = (int)(Num(a, "frames") ?? 60);
        var resp = await Ask(a, "cmd", args, null, ct);
        if (!capture || !resp.Ok) return ToolResult.Text(FormatResponse(resp), !resp.Ok);
        var shot = await Screenshot(a, ct);
        shot.Texts.Insert(0, FormatResponse(resp));
        return shot;
    }

    public static async Task<ToolResult> Exec(JsonObject a, CancellationToken ct)
    {
        var resp = await Ask(a, "exec", new JsonObject { ["line"] = ReqStr(a, "line") }, null, ct);
        return ToolResult.Text(FormatResponse(resp), !resp.Ok);
    }

    // ---- screenshot ----

    public static async Task<ToolResult> Screenshot(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var name = ReqStr(a, "name");
        var width = (int)(Num(a, "width") ?? 640);
        Directory.CreateDirectory(Instances.ShotsDir);
        PruneShots();
        var path = Path.Combine(Instances.ShotsDir, $"{root.Hash}-{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        var resp = await Ask(a, "frame", new JsonObject { ["path"] = path, ["width"] = width }, null, ct);
        if (!resp.Ok) return ToolResult.Text(FormatResponse(resp), true);
        if (!File.Exists(path)) return ToolResult.Text($"The game answered but wrote no file at {path}: {FormatResponse(resp)}", true);

        var png = await File.ReadAllBytesAsync(path, ct);
        var shown = path;
        if (Str(a, "saveTo") is { Length: > 0 } saveTo)
        {
            var dest = Path.GetFullPath(saveTo, root.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(path, dest, overwrite: true);
            shown = dest;
        }
        var r = ToolResult.Text($"{name} frame: {shown}\n{FormatResponse(resp)}");
        r.Png = png;
        r.ImagePath = shown;
        return r;
    }

    public static void PruneShots()
    {
        try
        {
            foreach (var f in Directory.GetFiles(Instances.ShotsDir, "*.png"))
                if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-2)) File.Delete(f);
        }
        catch { }
    }

    // ---- wait ----

    public static async Task<ToolResult> Wait(JsonObject a, CancellationToken ct)
    {
        var cmd = ReqStr(a, "cmd");
        var path = Str(a, "path") ?? throw new ToolException("Missing required argument 'path'.");
        var op = JsonPath.NormalizeOp(ReqStr(a, "op"));
        if (Array.IndexOf(JsonPath.Ops, op) < 0) throw new ToolException($"Unknown op '{op}'. Use one of: {string.Join(" ", JsonPath.Ops)} (or eq ne gt lt ge le).");
        var expected = a["value"]?.DeepClone();
        if (op != "exists" && !a.ContainsKey("value")) throw new ToolException($"op '{op}' needs a value.");
        var timeout = Seconds(a, "timeoutSeconds") ?? TimeSpan.FromSeconds(10);
        var interval = TimeSpan.FromMilliseconds(Num(a, "intervalMs") ?? 100);
        var root = GameRoot.Resolve(Str(a, "root"));
        var rec = Instances.Require(root, ReqStr(a, "name"));

        await using var client = await DiagClient.ConnectAsync(rec.Pipe, ReachTimeout, rec.IsAlive, ct);
        var outcome = await PollAsync(client, cmd, a["args"], path, op, expected, timeout, interval, ct);
        var report = new JsonObject
        {
            ["met"] = outcome.Met,
            ["elapsed"] = Math.Round(outcome.Elapsed.TotalSeconds, 2),
            ["polls"] = outcome.Polls,
            ["value"] = outcome.Value?.DeepClone(),
            ["result"] = outcome.Last?.Result?.DeepClone(),
        };
        if (outcome.Last is { Ok: false }) report["error"] = outcome.Last.Error;
        var text = (outcome.Met ? "" : $"Condition {path} {op} {Compact(expected)} not met within {timeout.TotalSeconds:0.#} s.\n") + report.ToJsonString();
        if (outcome.NewErrors.Count > 0) text += "\nnew warnings/errors in the game log:\n  " + string.Join("\n  ", outcome.NewErrors);
        return ToolResult.Text(text, !outcome.Met);
    }

    public sealed record PollOutcome(bool Met, TimeSpan Elapsed, int Polls, JsonNode? Value, DiagResponse? Last, List<string> NewErrors);

    // Asks `cmd` repeatedly until path/op/value holds on its result or `timeout` passes.
    public static async Task<PollOutcome> PollAsync(DiagClient client, string cmd, JsonNode? args, string path, string op, JsonNode? expected, TimeSpan timeout, TimeSpan interval, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var polls = 0;
        DiagResponse? last = null;
        JsonNode? value = null;
        var newErrors = new List<string>();
        while (true)
        {
            var remaining = timeout - sw.Elapsed;
            var answerTimeout = remaining > TimeSpan.FromSeconds(5) ? remaining : TimeSpan.FromSeconds(5);
            last = await client.RequestAsync(cmd, args, answerTimeout, ct);
            polls++;
            if (last.Errors != null)
                foreach (var e in last.Errors) newErrors.Add(e is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : Compact(e));
            if (last.Ok && JsonPath.Evaluate(last.Result, path, op, expected, out value))
                return new PollOutcome(true, sw.Elapsed, polls, value, last, newErrors);
            if (sw.Elapsed >= timeout)
                return new PollOutcome(false, sw.Elapsed, polls, value, last, newErrors);
            var wait = interval < timeout - sw.Elapsed ? interval : timeout - sw.Elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
        }
    }
}
