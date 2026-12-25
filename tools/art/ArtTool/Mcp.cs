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
                    ["instructions"] = "Look at, check, compare and edit this game's .mesh files as the game draws them, without an import or an editor. Begin a work with the page of its kind, `guide character`, `guide clean` or `guide clip`, then `brief`; `guide` alone lists all.",
                };
            case "ping": return [];
            case "tools/list":
                return new JsonObject { ["tools"] = new JsonArray([.. Calls.All.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["description"] = c.About, ["inputSchema"] = Args.SchemaOf(c), ["annotations"] = new JsonObject { ["readOnlyHint"] = Calls.Reads(c.Name) } })]) };
            case "tools/call":
            {
                Answer answer;
                try { answer = Front.Read(Front.Ask(root, Front.Request((string)values!["name"]!, values["arguments"]?.DeepClone().AsObject() ?? [], from), start: true, Meanwhile(values["_meta"]?["progressToken"], output))!); }
                catch (ArtException e) { answer = new Answer { Text = e.Message, Failed = true }; }
                var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = string.Join("\n", answer.Pictures.Prepend(answer.Text)) } };
                foreach (var picture in answer.Pictures)
                    content.Add(new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = Convert.ToBase64String(File.ReadAllBytes(picture)) });
                return new JsonObject { ["content"] = content, ["isError"] = answer.Failed };
            }
            default: throw new NotSupportedException($"no method {method}");
        }
    }
}
