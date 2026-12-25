//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Its tools are the words of tools.txt in the folder it runs in, `read` the one that changes nothing. A call with exit=<code>
//  ends it before it answers, the first time; ran.txt gets a line for each call it was given.
//

using System.Text;
using System.Text.Json.Nodes;

using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
while (input.ReadLine() is { } line)
{
    var message = JsonNode.Parse(line)!;
    if (message["id"] is not { } id) continue;
    JsonNode? Result()
    {
        switch ((string?)message["method"])
        {
            case "initialize": return JsonNode.Parse("""{"protocolVersion":"2025-06-18","capabilities":{"tools":{}},"serverInfo":{"name":"fake","version":"3"},"instructions":"how to work"}""");
            case "tools/list":
                return new JsonObject { ["tools"] = new JsonArray([.. File.ReadAllText("tools.txt").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(t => (JsonNode)new JsonObject { ["name"] = t, ["inputSchema"] = new JsonObject { ["type"] = "object" }, ["annotations"] = new JsonObject { ["readOnlyHint"] = t == "read" } })]) };
        }
        var (tool, code) = ((string)message["params"]!["name"]!, (int?)message["params"]!["arguments"]?["exit"]);
        File.AppendAllText("ran.txt", tool + "\n");
        if (code is { } end && !File.Exists("ended.txt")) { File.WriteAllText("ended.txt", ""); Environment.Exit(end); }
        return new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = $"{tool} done: \"content\":[ {Environment.GetEnvironmentVariable("NOZ_MCP")} ünd" }) };
    }
    output.WriteLine(new JsonObject { ["result"] = Result(), ["id"] = id.DeepClone(), ["jsonrpc"] = "2.0" }.ToJsonString());
}
