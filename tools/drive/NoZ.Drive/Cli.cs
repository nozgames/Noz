//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NoZ.Drive;

// The stdio MCP server: the same tools as the shell's (Cli below).
public static class Server
{
    // Started by tools/mcp (NOZ_MCP), which starts another one when this ends, and gives it what this did not answer: with this
    // exit code nothing of that was begun.
    static readonly bool Launched = Environment.GetEnvironmentVariable("NOZ_MCP") != null;
    const int Again = 75;
    static int _calls;

    public static async Task ServeAsync()
    {
        Driver.ParentPid = Environment.ProcessId;
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = Driver.Game.Short, Version = "0.1.0" },
            ServerInstructions = Driver.Game.Instructions,
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = ToolList() }),
                CallToolHandler = async (request, ct) =>
                {
                    // Out of date, nothing under way, and no game or editor that would end with it.
                    if (Interlocked.Increment(ref _calls) == 1 && Launched && BuildNote.Outdated() && !Instances.All().Any(r => r.ParentPid == Environment.ProcessId && r.IsAlive())) Environment.Exit(Again);
                    try
                    {
                        var p = request.Params!;
                        var args = new JsonObject();
                        if (p.Arguments != null)
                            foreach (var (key, value) in p.Arguments)
                                args[key] = JsonNode.Parse(value.GetRawText());
                        var result = await Driver.CallAsync(p.Name, args, ct);
                        // A server started before the tools were changed serves the old ones: say so.
                        if (BuildNote.Check() is { } note) result.Texts.Add(note);
                        return ToMcp(result);
                    }
                    finally { Interlocked.Decrement(ref _calls); }
                },
            },
        };
        await using var server = McpServer.Create(new StdioServerTransport(Driver.Game.Short), options);
        await server.RunAsync();
    }

    static List<Tool> ToolList() => Driver.All.Select(t => new Tool
    {
        Name = t.Name,
        Description = t.Description,
        InputSchema = JsonSerializer.Deserialize<JsonElement>(t.Schema.ToJsonString()),
    }).ToList();

    static CallToolResult ToMcp(ToolResult r)
    {
        var content = new List<ContentBlock>();
        foreach (var t in r.Texts) content.Add(new TextContentBlock { Text = t });
        // The picture budget holds for every tool: a larger picture is sent downscaled.
        if (r.Png != null) content.Add(ImageContentBlock.FromBytes(CappedPng(r.Png), "image/png"));
        foreach (var image in r.Images) content.Add(ImageContentBlock.FromBytes(image.Bytes, image.Mime));
        return new CallToolResult { Content = content, IsError = r.IsError };
    }

    static byte[] CappedPng(byte[] png)
    {
        try { return Pictures.Cap(png, Pictures.DefaultMax, out _, out _); }
        catch { return png; }
    }
}

// Whether this process runs the newest build of the tools: an MCP server keeps the run copy it
// started from, so tools added or changed since are not in its list until the session reconnects.
public static class BuildNote
{
    static readonly string Own = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    static string? _toldFor;
    static DateTime _toldAt;
    static readonly Dictionary<string, List<string>> Added = [];

    // The run copy folder (artifacts\temp\<program>\run\<stamp>) this process runs from, or null when it is not one.
    static string? RunDir => Path.GetFileName(Path.GetDirectoryName(Own)) == "run" ? Path.GetDirectoryName(Own) : null;

    public static string? Newer()
    {
        if (RunDir is not { } run) return null;
        try
        {
            var current = File.ReadAllText(Path.Combine(run, "current")).Trim();
            return current.Length > 0 && current != Path.GetFileName(Own) && File.Exists(Path.Combine(run, current, Driver.Game.Program + ".dll")) ? current : null;
        }
        catch { return null; }
    }

    // Whether a newer copy is there, or a source was written since this program began (what was older then is in it, or does not
    // build). drive.cmd leaves the two variables.
    public static bool Outdated()
    {
        if (Newer() != null) return true;
        if (Environment.GetEnvironmentVariable("DRIVE_HERE") is not { Length: > 0 } here || Environment.GetEnvironmentVariable("DRIVE_PROJECT") is not { Length: > 0 } project) return false;
        var began = System.Diagnostics.Process.GetCurrentProcess().StartTime;
        return new[] { Path.GetDirectoryName(Path.Combine(here, project))!, Path.Combine(here, "src", "noz", "tools", "drive", "NoZ.Drive") }
            .Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.cs*", SearchOption.AllDirectories)).Any(f => File.GetLastWriteTime(f) > began);
    }

    // A note for the answer, once per newer build and again every 10 minutes.
    public static string? Check()
    {
        var newer = Newer();
        if (newer == null) return null;
        lock (Added)
        {
            if (_toldFor == newer && DateTime.UtcNow - _toldAt < TimeSpan.FromMinutes(10)) return null;
            if (!Added.TryGetValue(newer, out var added)) Added[newer] = added = ToolsOf(Path.Combine(RunDir!, newer, Driver.Game.Program + ".dll")).Except(Driver.All.Select(t => t.Name)).ToList();
            (_toldFor, _toldAt) = (newer, DateTime.UtcNow);
            return $"note: this {Driver.Game.Short} MCP server runs an older build of its tools (run copy {Path.GetFileName(Own)}); the checkout has a newer one ({newer})" +
                   (added.Count > 0 ? $" with tools this session does not list: {string.Join(", ", added)}" : "") +
                   $". Reconnect the server (/mcp, {Driver.Game.Short}, Reconnect) or start a new session to use it; from a shell drive.cmd always runs the newest.";
        }
    }

    // The tool names a build lists in its help.
    static List<string> ToolsOf(string dll)
    {
        try
        {
            // Its stdin closed, never the server's own (the MCP channel): see Driver.GitStatusAsync.
            var psi = new System.Diagnostics.ProcessStartInfo(Driver.DotnetExe()) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add(dll);
            psi.ArgumentList.Add("help");
            using var p = System.Diagnostics.Process.Start(psi)!;
            p.StandardInput.Close();
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(15000)) { p.Kill(true); return []; }
            return HelpTools(Processes.RestAsync(text, dll, Processes.OutputWait).GetAwaiter().GetResult());
        }
        catch { return []; }
    }

    public static List<string> HelpTools(string help)
    {
        var names = new List<string>();
        foreach (var line in help.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.StartsWith("Examples", StringComparison.Ordinal)) break;
            if (line.StartsWith("  ", StringComparison.Ordinal) && line.Length > 2 && !char.IsWhiteSpace(line[2]))
                names.Add(line.Trim().Split(' ')[0]);
        }
        return names;
    }
}

public static class Cli
{
    public static async Task<int> RunAsync(string[] argv)
    {
        if (argv.Length == 0 || argv[0] is "help" or "--help" or "-h" or "/?")
        {
            Console.Out.Write(Help(argv.Length > 1 ? argv[1] : null));
            return argv.Length == 0 ? 2 : 0;
        }

        var tool = Driver.Find(argv[0]);
        if (tool == null)
        {
            Console.Error.WriteLine($"Unknown tool '{argv[0]}'.");
            Console.Error.Write(Help(null));
            return 2;
        }

        JsonObject args;
        try { args = ParseArgs(tool, argv.AsSpan(1)); }
        catch (ToolException e)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.Write(Help(tool.Name));
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        var result = await Driver.CallAsync(tool.Name, args, cts.Token);
        foreach (var t in result.Texts)
        {
            (result.IsError ? Console.Error : Console.Out).WriteLine(t);
        }
        if (LookLine(tool.Name, result) is { } look) (result.IsError ? Console.Error : Console.Out).WriteLine(look);
        return result.IsError ? 1 : result.Exit;
    }

    // From a shell the pictures cannot come back with the answer: the ones MCP would send are
    // written as ONE file at the picture budget's size (several in one sheet, in the order the
    // answer lists them), so a look costs one read of a small picture. Pieces of one picture
    // (ToolResult.LookApart) are a look line each instead. Null without pictures.
    public static string? LookLine(string tool, ToolResult result)
    {
        var sent = new List<byte[]>();
        if (result.Png != null) sent.Add(result.Png);
        sent.AddRange(result.Images.Select(i => i.Bytes));
        if (sent.Count == 0) return null;
        try
        {
            var dir = Path.Combine(Instances.StateDir, "look");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.png"))
                if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-2)) File.Delete(old);
            var path = Path.Combine(dir, $"{tool}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
            if (result.LookApart && sent.Count > 1 && result.Png == null)
            {
                // Pieces of one picture, each at the budget already: a look line each (the file itself
                // when it is what was sent), so none is shrunk below what MCP shows.
                var lines = new List<string>();
                for (var k = 0; k < sent.Count; k++)
                {
                    var bytes = Pictures.Cap(sent[k], Pictures.MaxShown, out var w, out var h);
                    var own = result.Images[k].Path;
                    var file = own != null && File.Exists(own) && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(own)) ? own : Path.ChangeExtension(path, null) + $"_{k + 1}.png";
                    if (file != own) File.WriteAllBytes(file, bytes);
                    lines.Add($"look: {file} ({w}x{h}: piece {k + 1} of {sent.Count}, in the order listed)");
                }
                return string.Join(Environment.NewLine, lines);
            }
            if (sent.Count == 1)
            {
                // A picture the tool already sized to its caller's budget (max_px, up to 1568) stays that size.
                var info0 = SixLabors.ImageSharp.Image.Identify(sent[0]);
                var longest0 = Math.Max(info0.Width, info0.Height);
                var bytes = Pictures.Cap(sent[0], longest0 <= Pictures.MaxShown && result.Images.Count == 1 && result.Png == null ? longest0 : Pictures.DefaultMax, out var w, out var h);
                // The file itself when it is what was sent (not downscaled): no copy.
                var own = result.Png != null ? result.ImagePath : result.Images[0].Path;
                if (own != null && File.Exists(own) && bytes.AsSpan().SequenceEqual(File.ReadAllBytes(own))) return $"look: {own} ({w}x{h})";
                File.WriteAllBytes(path, bytes);
                return $"look: {path} ({w}x{h})";
            }
            var images = sent.Select(b => SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Rgba32>(b)).ToList();
            try { Pictures.Sheet(images, path, Pictures.DefaultMax); }
            finally { foreach (var i in images) i.Dispose(); }
            var info = SixLabors.ImageSharp.Image.Identify(path);
            return $"look: {path} ({info.Width}x{info.Height}: the {sent.Count} pictures in one sheet, in the order listed)";
        }
        catch (Exception e) { return $"look: (no picture file: {e.Message})"; }
    }

    // Positionals fill the tool's positional parameters in order ("line*" takes the words up to the
    // next --option: a list parameter as a list, more words after options appended; "argv**" takes
    // every remaining word, --options too, for another program's command line);
    // --key value sets a parameter (a bare --flag is true; a list parameter appends, and takes the
    // words after it too when the tool has no positional left); for tools with an `args` object, unknown
    // --key value pairs go into it. Values are typed by the schema: strings stay text, others parse as JSON.
    public static JsonObject ParseArgs(ToolDef tool, ReadOnlySpan<string> argv)
    {
        var props = tool.Schema["properties"]!.AsObject();
        var result = new JsonObject();
        JsonObject? extra = null;
        var positional = 0;
        string? starList = null;
        for (var i = 0; i < argv.Length; i++)
        {
            var a = argv[i];
            if (a.StartsWith("--") && a.Length > 2)
            {
                var key = a[2..];
                string? text = null;
                var eq = key.IndexOf('=');
                if (eq >= 0) { text = key[(eq + 1)..]; key = key[..eq]; }
                else if (i + 1 < argv.Length && !argv[i + 1].StartsWith("--")) text = argv[++i];
                if (props.ContainsKey(key))
                {
                    // A list given word by word: --try "a: x" --try "b: y" appends (a JSON array sets it whole).
                    if (props[key]?["type"]?.GetValue<string>() == "array" && text != null && !text.TrimStart().StartsWith('['))
                    {
                        if (result[key] is not JsonArray list) result[key] = list = [];
                        list.Add(text);
                        // With no positional left to fill the words after it are the list's too
                        // (picture_sheet --items "@Row" a.png b.png "@Row 2" c.png).
                        if (eq < 0 && positional >= tool.Positional.Length && starList == null)
                            while (i + 1 < argv.Length && !argv[i + 1].StartsWith("--")) list.Add(argv[++i]);
                    }
                    else result[key] = Typed(props[key], text ?? "true");
                }
                else if (props.ContainsKey("args"))
                {
                    extra ??= [];
                    extra[key] = text == null ? true : JsonPath.ParseLoose(text);
                }
                else
                {
                    throw new ToolException($"{tool.Name} has no parameter '{key}'.");
                }
                continue;
            }
            if (positional >= tool.Positional.Length)
            {
                // More words for a list taken word by word, after an option between them (picture a.png --crop .. b.png).
                if (starList != null) { ((JsonArray)result[starList]!).Add(a); continue; }
                throw new ToolException($"Too many arguments for {tool.Name}: '{a}'.");
            }
            var name = tool.Positional[positional];
            // `size=3` for `--size 3`: taken as the next word's value it would be lost without a sound.
            if (!name.EndsWith('*') && a.IndexOf('=') is > 0 and var sign && a[..sign] is var meant && props.ContainsKey(meant))
                throw new ToolException($"{tool.Name} takes '{a}' as --{meant} {a[(sign + 1)..]}.");
            if (name.EndsWith("**", StringComparison.Ordinal))
            {
                // Another program's command line: every remaining word as it is, its --options too.
                name = name[..^2];
                var rest = argv[i..].ToArray();
                i = argv.Length;
                if (props[name]?["type"]?.GetValue<string>() == "array") result[name] = new JsonArray(rest.Select(r => (JsonNode)r).ToArray());
                else result[name] = string.Join(' ', rest.Select(Quoted));
            }
            else if (name.EndsWith('*'))
            {
                name = name[..^1];
                var rest = new List<string> { a };
                while (i + 1 < argv.Length && !argv[i + 1].StartsWith("--")) rest.Add(argv[++i]);
                // A list parameter keeps its words apart (paths with spaces stay whole); its own options may follow.
                if (props[name]?["type"]?.GetValue<string>() == "array")
                {
                    result[name] = new JsonArray(rest.Select(r => (JsonNode)r).ToArray());
                    starList = name;
                }
                else result[name] = string.Join(' ', rest);
            }
            else
            {
                result[name] = Typed(props[name], a);
            }
            positional++;
        }
        if (extra != null)
        {
            if (result["args"] is JsonObject given)
                foreach (var (k, v) in extra) given[k] = v?.DeepClone();
            else
                result["args"] = extra;
        }
        return result;
    }

    // A word put back into one command line (CommandLine.Split reads it again).
    static string Quoted(string word) =>
        word.Length > 0 && !word.Any(c => char.IsWhiteSpace(c) || c == '"') ? word : "\"" + word.Replace("\"", "\\\"") + "\"";

    static JsonNode? Typed(JsonNode? schema, string text)
    {
        var type = schema?["type"]?.GetValue<string>();
        if (type == "string") return JsonValue.Create(text);
        if (type == "object" || type == "array")
        {
            try { return JsonNode.Parse(text); }
            catch (JsonException) { throw new ToolException($"Expected JSON {type}, got '{text}'."); }
        }
        var value = JsonPath.ParseLoose(text);
        if (type is "integer" or "number" && value?.GetValueKind() != JsonValueKind.Number) throw new ToolException($"Expected a number, got '{text}'.");
        return value;
    }

    public static string Help(string? toolName)
    {
        var sb = new StringBuilder();
        var tool = toolName != null ? Driver.Find(toolName) : null;
        if (tool == null)
        {
            sb.Append("drive <tool> [args] [--key value ...]   (drive help <tool> for one tool)\n\n");
            foreach (var t in Driver.All)
                sb.Append($"  {Usage(t),-48} {FirstSentence(t.Description)}\n");
            sb.Append("\nExamples:\n  drive game_build\n  drive game_start host\n  drive game_start c1 --latency 80\n" +
                      "  drive query host players\n  drive query host log --since 0 --max 50\n" +
                      "  drive wait c1 net connected == true --timeoutSeconds 20\n" +
                      "  drive wait host players players.length ge 2   (ge/gt/le/lt: no shell quoting needed)\n" +
                      "  drive cmd host --forward 1 --frames 120\n  drive exec host setpos 0 1 0\n" +
                      "  drive screenshot host --saveTo shots\\x.png\n  drive game_stop all\n" +
                      string.Concat(Driver.Game.Examples.Select(e => $"  drive {e}\n")) +
                      "  drive editor_start --open crate\n" +
                      "  drive editor_exec \"open crate\" \"shot {out}/s.png\"\n" +
                      "  drive editor_screenshot\n  drive editor_stop\n" +
                      "Every tool takes --root <worktree>; default: the working copy this drive.cmd is in.\n");
            return sb.ToString();
        }
        sb.Append($"drive {Usage(tool)}\n\n{tool.Description}\n\nParameters:\n");
        var required = tool.Schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToHashSet();
        foreach (var (name, prop) in tool.Schema["properties"]!.AsObject())
        {
            var type = prop?["type"]?.GetValue<string>() ?? "any";
            var desc = prop?["description"]?.GetValue<string>() ?? "";
            var options = prop?["enum"] is JsonArray e ? " (" + string.Join("|", e.Select(x => x!.GetValue<string>())) + ")" : "";
            sb.Append($"  --{name,-15} {type}{(required.Contains(name) ? ", required" : "")}{options}  {desc}\n");
        }
        return sb.ToString();
    }

    static string Usage(ToolDef t) =>
        t.Name + string.Concat(t.Positional.Select(p => p.EndsWith('*') ? $" <{p.TrimEnd('*')}...>" : $" <{p}>"));

    static string FirstSentence(string s)
    {
        var i = s.IndexOf(". ", StringComparison.Ordinal);
        return i < 0 ? s : s[..(i + 1)];
    }
}
