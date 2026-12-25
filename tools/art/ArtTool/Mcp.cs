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
        Serve(input, output, root, from);
        return 0;
    }

    public static void Serve(TextReader input, TextWriter output, string root, string from)
    {
        while (input.ReadLine() is { } line) Serve(line, output, root, from);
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
            answer = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = Answer((string?)message["method"] ?? "", message["params"], root, from) };
        }
        catch (NotSupportedException e) { answer = Error(id, -32601, e.Message); }
        catch (Exception e) { answer = Error(id, -32603, e.Message); }
        output.WriteLine(answer.ToJsonString());
    }

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private static JsonObject Answer(string method, JsonNode? values, string root, string from)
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
                return new JsonObject { ["tools"] = new JsonArray([.. Calls.All.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["description"] = c.About, ["inputSchema"] = Args.SchemaOf(c) })]) };
            case "tools/call":
            {
                Answer answer;
                try { answer = Front.Read(Front.Ask(root, Front.Request((string)values!["name"]!, values["arguments"]?.DeepClone().AsObject() ?? [], from), start: true)!); }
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
