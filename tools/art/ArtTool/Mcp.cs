//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The calls for an MCP client: JSON-RPC, a line a message, over standard input and output. It
//  holds nothing itself: every call goes to the running program, so what an agent edits here is what
//  it sees from the command line too. A picture comes with the answer, not only its path.
//

using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Art;

public static class Mcp
{
    private const string Version = "2025-06-18";

    // What a session is told before its first call: how to work, so that nothing has to be read for it.
    public const string Instructions = """
        This game's meshes, clips and effects, made and checked by these calls alone, as the game draws them. No shell, script, editor, import or running game is needed, and no file has to be opened: pictures come with the answers.
        Begin with the page of the work, `guide what=character` (one from nothing), `guide what=clean` (mend one that is there) or `guide what=clip` (a motion): all its calls in their order. Then `brief` of the mesh or its kind: the game's rules and the approved ones.
        See: `look`: shots="front; front34 close=Head; poses:15 left close=near:0.2,1.4,0,0.1" puts all you want to see on one picture; several meshes, or zebra@HEAD, beside each other; sheet= a drawing. `compare` before and after. `list` what there is, and what is not saved or committed yet; `list what=colours` the palette.
        One call does several: `look` takes many meshes or versions and many shots, each edit try="smooth=4|7|15" shows several values of a step side by side and writes nothing.
        Change: `new`, `edit`, `clip`: many steps in one call, all or none, as a draft that every call shows; undo=1 takes one back; then=["check mesh=zebra since=file","look mesh=zebra shots=card"] does the rest in the same call. A step's words: `guide what=<step>`.
        Judge: `check` what is broken, `rig` how it bends, `ready` all of it in one list, each with the step that mends it. since=file: only what your draft did, since=HEAD all since the commit. Trust the picture above a number.
        Keep: `save`, and `import` once at the end. `config` writes the game's art.cfg.
        """;

    public static int Run(string root, string from)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        return Serve(input, output, root, from, Launched ? Upkeep.Outdated : null) ? 0 : Again;
    }

    // Started by tools/mcp, which answers the client itself and starts this again when it ends. With this exit code it has
    // begun nothing of what it did not answer, and its next one gets that.
    public static readonly bool Launched = Environment.GetEnvironmentVariable("NOZ_MCP") != null;
    private const int Again = 75;

    // False: it is out of date and has stopped before a call.
    public static bool Serve(TextReader input, TextWriter output, string root, string from, Func<bool>? outdated = null)
    {
        // Calls that only read go on side by side, as many as the client sends; another one waits for all before it, and
        // holds up all after it.
        var (game, beside) = ((Game?)null, new List<Task>());
        while (input.ReadLine() is { } line)
        {
            if (outdated?.Invoke() == true) { Task.WaitAll([.. beside]); return false; }
            if (Reading(line) is { } call && Calls.Beside(game ??= new Game(root), (string)call["name"]!, call["arguments"]?.AsObject() ?? [], from))
            {
                beside.RemoveAll(t => t.IsCompleted);
                beside.Add(Task.Factory.StartNew(() => Serve(line, output, root, from), TaskCreationOptions.LongRunning));
                continue;
            }
            Task.WaitAll([.. beside]);
            beside.Clear();
            Serve(line, output, root, from);
        }
        Task.WaitAll([.. beside]);
        return true;
    }

    // What a line calls, when that may only read; what is wrong with it is told where it is answered.
    private static JsonNode? Reading(string line)
    {
        try { return JsonNode.Parse(line) is JsonObject message && (string?)message["method"] == "tools/call" && message["params"] is JsonObject call && Calls.Reads((string)call["name"]!) ? call : null; }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or ArgumentNullException) { return null; }
    }

    // The client's first message, answered before the tool builds itself anew: it waits half a minute for that and
    // no longer. That one line and not a byte more is taken; whoever starts then reads on (art.cmd: greet.ps1).
    public static void Greet(Stream input, Stream output)
    {
        var bytes = new List<byte>();
        for (var b = input.ReadByte(); b >= 0 && b != '\n'; b = input.ReadByte()) bytes.Add((byte)b);
        using var writer = new StreamWriter(output, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
        Serve(Encoding.UTF8.GetString([.. bytes]).Trim(), writer, "", "");
    }

    private static void Serve(string line, TextWriter output, string root, string from)
    {
        if (line.Length == 0) return;
        JsonNode? id = null;
        JsonObject answer;
        try
        {
            var message = JsonNode.Parse(line)!;
            id = message["id"]?.DeepClone();
            if (id == null) return;               // a notification
            answer = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = Answer((string?)message["method"] ?? "", message["params"], root, from, output) };
        }
        catch (NotSupportedException e) { answer = Error(id, -32601, e.Message); }
        catch (Exception e) { answer = Error(id, -32603, e.Message); }
        lock (output) output.WriteLine(answer.ToJsonString());
    }

    // A client that wants to know how far it is gives a token, and hears of a call that takes long.
    public static Action<string>? Meanwhile(JsonNode? token, TextWriter output)
    {
        if (token == null) return null;
        var told = 0;
        return word =>
        {
            var line = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/progress", ["params"] = new JsonObject { ["progressToken"] = token.DeepClone(), ["progress"] = ++told, ["message"] = word } }.ToJsonString();
            lock (output) output.WriteLine(line);
        };
    }

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private static JsonObject Answer(string method, JsonNode? values, string root, string from, TextWriter output)
    {
        switch (method)
        {
            case "initialize":
                return new JsonObject
                {
                    ["protocolVersion"] = (string?)values?["protocolVersion"] ?? Version,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "art", ["version"] = "1" },
                    ["instructions"] = Instructions,
                };
            case "ping": return [];
            case "tools/list":
                return new JsonObject { ["tools"] = new JsonArray([.. Calls.All.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["description"] = Fields.In(c.About), ["inputSchema"] = Args.SchemaOf(c), ["annotations"] = new JsonObject { ["readOnlyHint"] = Calls.Reads(c.Name) } })]) };
            case "tools/call":
            {
                Answer answer;
                try { answer = Front.Read(Front.Ask(root, Front.Request((string)values!["name"]!, values["arguments"]?.DeepClone().AsObject() ?? [], from), start: true, Meanwhile(values["_meta"]?["progressToken"], output))!); }
                catch (ArtException e) { answer = new Answer { Text = e.Message, Failed = true }; }
                var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = string.Join("\n", answer.Pictures.Prepend(Fields.In(answer.Text))) } };
                // Where tools/mcp starts this, it ends itself for the newer one (Launched).
                if (!Launched && Upkeep.Outdated()) content.Add(new JsonObject { ["type"] = "text", ["text"] = "note: the art tool's source has changed since this session's server began, and it goes on as it was: reconnect it (/mcp, art), or start it through tools/mcp, which does so by itself" });
                foreach (var picture in answer.Pictures)
                    content.Add(new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = Convert.ToBase64String(File.ReadAllBytes(picture)) });
                return new JsonObject { ["content"] = content, ["isError"] = answer.Failed };
            }
            default: throw new NotSupportedException($"no method {method}");
        }
    }
}
