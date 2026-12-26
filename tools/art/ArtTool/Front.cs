//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The program's four faces: `art <call> ...` (asks the running one, starting it when there is
//  none), `art serve` (the running one, from a copy: Away), `art mcp` (the same calls for an MCP client) and
//  `art stop`. One runs for each game folder and each build of the tool, so worktrees and a newer
//  build never share one; it ends by itself after half an hour without a call, and when its game's
//  folder is gone.
//

using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Art;

public static class Front
{
    private static readonly UTF8Encoding Utf8 = new(false);

    public static int Run(string[] args)
    {
        Console.OutputEncoding = Utf8;
        try
        {
            // What the program itself starts, and stopping it, is this build's own business.
            if (args is not ["stop" or "serve" or "import-now", ..] && Upkeep.Newer(args) is { } code) return code;
            var from = Directory.GetCurrentDirectory();
            var command = args.Length > 0 ? args[0] : "help";
            if (args is ["serve", var game, var home]) return Server.Run(game, home);
            if (command == "guide") { Console.WriteLine(Fields.In(Guide.Of(new Args(Args.FromWords(Guide.Call, args.Skip(1)), from).Text("what")))); return 0; }
            if (command is "help" or "--help" or "-h" or "/?") { Console.WriteLine(Fields.In(Help(args.Length > 1 ? args[1] : null))); return 0; }
            var root = Game.FindRoot(from) ?? throw new ArtException("no game here: neither art.cfg nor editor.cfg in this folder or above it");
            switch (command)
            {
                case "import-now": return Edit.ImportNow(root);
                case "mcp": return Mcp.Run(root, from);
                case "stop": Console.WriteLine(Ask(root, Request("stop", [], from), start: false) == null ? "it was not running" : "stopped"); return 0;
            }
            // A game's test asks this often: files alone, no running program.
            if (command == Ready.Call.Name && Args.FromWords(Ready.Call, args.Skip(1)) is var words && new Args(words, from).Flag("kept"))
            {
                Args.Check(Ready.Call, words);
                var kept = Ready.Kept(new Game(root), new Args(words, from).List("mesh"));
                (kept.Code == 0 ? Console.Out : Console.Error).WriteLine(kept.Text);
                return kept.Code;
            }
            var asked = Stopwatch.StartNew();
            var answer = Read(Ask(root, Request(command, Args.FromWords(Calls.Find(command), args.Skip(1)), from), start: true, Console.Error.WriteLine)!);
            var writer = answer.Failed ? Console.Error : Console.Out;
            if (Shell.Note(root, asked.Elapsed) is { Length: > 0 } note) writer.WriteLine(note);
            if (answer.Text.Length > 0) writer.WriteLine(Fields.In(answer.Text));
            foreach (var picture in answer.Pictures) writer.WriteLine(picture);
            return answer.Code != 0 ? answer.Code : answer.Failed ? 1 : 0;
        }
        catch (ArtException e)
        {
            Console.Error.WriteLine(e.Message);
            return Calls.CodeOf(args.Length > 0 ? args[0] : "");
        }
    }

    public static string Help(string? name)
    {
        if (name != null)
        {
            var call = Calls.Find(name);
            return $"{call.Name}: {call.About}\n" + string.Join("\n", call.Params.Select(p => $"  {p.Name,-8}{(p.Main ? "(first word) " : "")}{p.About}"));
        }
        return "art <call> <words> name=value ...   (art help <call> for its entries)\n" + string.Join("\n", Calls.All.Select(c => $"  {c.Name,-9}{c.About}")) +
            "\n  mcp      the same calls for an MCP client, over its standard input and output\n  stop     end the running program (it ends by itself when idle)";
    }

    // ---- the pipe: a line of JSON there, `begun` when it is taken up, a line of JSON back ----
    // Before the answer a line of words where it takes long (Meanwhile), and an empty one in its place where the next program is to do it.

    public const string Meanwhile = "meanwhile ";

    public static string PipeName(string root) =>
        "noz-art-" + Convert.ToHexString(SHA256.HashData(Utf8.GetBytes($"{Path.GetFullPath(root).ToUpperInvariant()}|{Away.Home.ToUpperInvariant()}|{typeof(Front).Module.ModuleVersionId}")))[..24];

    public static JsonObject Request(string call, JsonObject values, string from) => new() { ["call"] = call, ["args"] = values, ["from"] = from };

    public static JsonObject Write(Answer answer) =>
        new() { ["text"] = answer.Text, ["failed"] = answer.Failed, ["code"] = answer.Code, ["pictures"] = new JsonArray([.. answer.Pictures.Select(p => (JsonNode)p)]) };

    public static Answer Read(JsonNode node)
    {
        var answer = new Answer { Text = (string)node["text"]!, Failed = (bool)node["failed"]!, Code = (int?)node["code"] ?? 0 };
        answer.Pictures.AddRange(node["pictures"]!.AsArray().Select(p => (string)p!));
        return answer;
    }

    // Null: none runs and none was to be started.
    public static JsonNode? Ask(string root, JsonObject request, bool start, Action<string>? meanwhile = null)
    {
        var bytes = Utf8.GetBytes(request.ToJsonString() + "\n");
        var clock = Stopwatch.StartNew();
        var lost = false;
        for (; clock.Elapsed < TimeSpan.FromSeconds(60); Thread.Sleep(50))
        {
            using var pipe = Connect(root, start, out var started);
            if (pipe == null) return null;
            var begun = false;
            try
            {
                pipe.Write(bytes);
                pipe.Flush();
                using var reader = new StreamReader(pipe, Utf8);
                begun = Heard(reader, meanwhile) != null;
                if (begun && Heard(reader, meanwhile) is { } line)
                {
                    if (line.Length > 0) return JsonNode.Parse(line);
                    (begun, clock) = (false, Stopwatch.StartNew());
                }
            }
            catch (IOException) { }
            if (begun)
            {
                // What only reads is asked again, once: a call that ends the program would end the next one too.
                if (lost || !Calls.Reads((string)request["call"]!)) throw new ArtException($"the running program ended before it answered{(lost ? ", twice" : "; whether the change was made, `look` shows")}: it was ended from outside, or .noz/art/log-before.txt says why");
                lost = true;
                clock.Restart();
                continue;
            }
            // It was ending (`stop`, or idle for long) and never took this up: the next one will.
            if (!start) return null;
            if (started != null && started.WaitForExit(500) && started.ExitCode != 0) throw new ArtException($"the program does not start: {LastError(root)}");
        }
        throw new ArtException("the running program does not answer");
    }

    // The answer's line. What comes before it is for whoever waits.
    public static string? Heard(TextReader reader, Action<string>? meanwhile)
    {
        while (reader.ReadLine() is { } line)
            if (line.StartsWith(Meanwhile, StringComparison.Ordinal)) meanwhile?.Invoke(line[Meanwhile.Length..]);
            else return line;
        return null;
    }

    // started: the program, where this started one.
    private static NamedPipeClientStream? Connect(string root, bool start, out Process? started)
    {
        var name = PipeName(root);
        started = null;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(60);)
        {
            // Not asked for by File.Exists: that opens the pipe, and is a caller that says nothing.
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            try { pipe.Connect(50); return pipe; }
            catch (Exception e) when (e is TimeoutException or IOException) { pipe.Dispose(); }
            if (!start) return null;
            if (started == null)
            {
                // Through the shell, so that it holds on to none of the caller's own handles.
                var program = Away.Program();
                // How much it may fill before it is collected, of each heap (ArtTool.csproj): there is no other way to say it.
                Environment.SetEnvironmentVariable("DOTNET_GCgen0MaxBudget", "4000000");
                started = Process.Start(new ProcessStartInfo(program, ["serve", root, Away.Home]) { WorkingDirectory = Path.GetDirectoryName(program)!, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true });
            }
            else if (started.HasExited)
            {
                if (started.ExitCode != 0) throw new ArtException($"the program does not start: {LastError(root)}");
                started = null;                         // another one was there, and may have ended since
            }
        }
        throw new ArtException("the running program does not answer");
    }

    private static string LastError(string root)
    {
        var log = Path.Combine(root, ".noz", "art", "start.txt");
        return File.Exists(log) ? File.ReadAllText(log).Trim() : "no reason given";
    }
}
