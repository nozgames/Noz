using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace NoZ.Design;

// The tools as agents have them: one list, for the MCP server `design` (DesignSite mcp) and for a
// shell (DesignSite <tool> ...). Rest: the argument that takes what stands without a name in a shell.
public sealed record Tool(string Name, string Description, string Properties, string Rest, Func<SitePaths, JsonObject, string> Run)
{
    public JsonElement Schema => JsonSerializer.Deserialize<JsonElement>("{\"type\":\"object\",\"additionalProperties\":false,\"properties\":{" + Properties + (Properties.Length > 0 ? "," : "") + "\"root\":{\"type\":\"string\",\"description\":\"The checkout, when it isn't the one you work in.\"}}}");
}

public static class Tools
{
    const string Pictures = """
        "pictures":{"type":"array","items":{"type":["string","object"]},"description":"png, jpg, webp, mp4 or wav, 20 MB at most each, copied in. \"path | caption\", or before and now side by side: \"before.png -> now.png | caption\"."}
        """;
    const string Choices = """
        "choices":{"type":"array","items":{"type":["string","object"]},"description":"When they are to choose one: \"name\", \"name | picture path\" or {name, what, picture}; two or more."}
        """;
    const string Commit = """
        "commit":{"type":"boolean","description":"Commit just the files of this call. Only from the main checkout. Never pushes."}
        """;
    const string Page = """
        "page":{"type":["string","array"],"items":{"type":"string"},"description":"The page it is about: id, name or address (play.ball, The ball, /play/ball)."}
        """;
    const string Question = """
        "question":{"type":"string","description":"The one thing to decide, as a question, for someone who has not followed the work. 100 letters at most."}
        ,"pick":{"type":"string","description":"What you would do: they go with it by one click. 80 letters at most."}
        ,"why":{"type":"string","description":"The fact they need to decide, if there is one. One sentence, 180 letters at most."}
        ,
        """ + Page + "," + Choices + "," + Pictures + """
        ,"id":{"type":"string","description":"Only to change a question that is open."}
        """;
    const string ReviewItem = """
        "title":{"type":"string","description":"The thing that was made, by its name: The wider gutter. 60 letters at most."}
        ,"try":{"type":"array","items":{"type":"string"},"description":"How to try it, in order, five lines at most; pictures may do instead. A command starts with \"$ \" and gets a copy button; any other line is a step."}
        ,"what":{"type":"string","description":"What was made and what is different now, for someone who has not followed the work. One sentence, 180 letters at most."}
        ,"look":{"type":"array","items":{"type":"string"},"description":"What to look at, three short points at most."}
        ,"faults":{"type":"array","items":{"type":"string"},"description":"Known faults, so that they need not report them, three at most."}
        ,
        """ + Page + "," + Choices + "," + Pictures + """
        ,"id":{"type":"string","description":"To change one that is open, or with again for its next round."}
        ,"feedback":{"type":["string","array"],"items":{"type":"string"},"description":"The user's notes it is the answer to, by id: finished along with it."}
        ,"again":{"type":"boolean","description":"The next round of id, after the user denied it: their last comment is shown above it."}
        """;
    const string TodoItem = """
        "page":{"type":"string","description":"The page: id, name or address (play.ball, The ball, /play/ball)."}
        ,"text":{"type":"string","description":"What is to be done, on one line."}
        ,"user":{"type":"boolean","description":"The user asked for it: it is marked as theirs, and isn't removed without their word."}
        ,"feedback":{"type":["string","array"],"items":{"type":"string"},"description":"The user's notes it is about, by id: finished along with it. One note alone gives the text and the page too."}
        ,"attach":{"type":"array","items":{"type":"string"},"description":"Files to copy in with it."}
        ,"id":{"type":"string","description":"Only to change a todo that is open."}
        """;

    const string StateItem = """
        "page":{"type":["string","array"],"items":{"type":"string"},"description":"The page, or several: id, name or address."}
        ,"state":{"type":"string","enum":["idea","development","complete","backlog","ruledout"],"description":"Without it: how far the page is now, its parts and its todos."}
        ,"said":{"type":"string","description":"The user's own words. Needed for complete and ruledout: those are theirs to say."}
        ,"note":{"type":"string","description":"Why, one line."}
        ,"parts":{"type":"boolean","description":"Its open parts, and theirs, as well."}
        """;

    const string LinkItem = """
        "ids":{"type":["string","array"],"items":{"type":"string"},"description":"The feedback: ids, or names of notes."}
        ,"to":{"type":["string","array"],"items":{"type":"string"},"description":"A page (id, name or address), or the id of an open todo or review."}
        """;

    static string Several(string name, string item, string types = "\"object\"") =>
        $"\"{name}\":{{\"type\":\"array\",\"description\":\"Several in one call, each with the fields above.\",\"items\":{{\"type\":{types},\"additionalProperties\":false,\"properties\":{{{item}}}}}}}";

    public static readonly IReadOnlyList<Tool> All =
    [
        new("ask", "Ask the user a question: it stands on their page For you with an answer box, and their answer comes to you as a message in this chat. No need to wait or to look. One thing a question. Search with find first: it may be decided already.",
            Question + "," + Several("questions", Question) + "," + Commit, "question", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Ask(a)),
        new("review", "Give the user something that was made to review, once it is ready on the main checkout: it stands on their page For you with Accept and Deny, and their answer comes to you as a message in this chat.",
            ReviewItem + "," + Several("reviews", ReviewItem) + "," + Commit, "title", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Review(a)),
        new("todo", "Write down what is to be done, on the page it is about: what the user asked for in the chat or in a note, or what you want to do later yourself.",
            TodoItem + "," + Several("todos", TodoItem, "[\"object\",\"string\"]") + "," + Commit, "text", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Todo(a)),
        new("link", "Say what the user's feedback is about: put it on its page, or with the todo or the review that deals with it, which then finishes it along. Their F11 notes come in by themselves as feedback, and to the main agent as a message.",
            LinkItem + "," + Several("links", LinkItem) + "," + Commit, "ids", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Link(a)),
        new("state", "Keep how far the things of the design are right as you work: being built is development, put off is backlog; complete and ruledout when the user said so. With a page alone: how far that is. Without anything: counts by area.",
            StateItem + "," + Several("states", StateItem) + "," + Commit.Replace("Only from the main checkout. ", ""), "page", (p, a) => new ItemTools(p, Caller.Of(p.Root)).State(a)),
        new("finish", "Finish feedback, todos, questions and reviews by their ids. They are kept, and found again with their result.",
            """
            "ids":{"type":"array","items":{"type":"string"}}
            ,"result":{"type":"string","description":"What was decided or done, one line: this is what find shows later. Needed for a question the user answered elsewhere."}
            ,
            """ + Commit, "ids", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Finish(a)),
        new("remove", "Take feedback, todos, questions or reviews away for good, as if never asked: for a mistake. What is done or decided is finished instead.",
            """
            "ids":{"type":"array","items":{"type":"string"}}
            ,"force":{"type":"boolean","description":"Also the user's own todos and notes (only when they said so), and finished ones."}
            ,
            """ + Commit, "ids", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Remove(a)),
        new("find", "Search the user's feedback, todos, questions with their answers, and reviews, open and finished, and the design's pages. Without arguments: everything open.",
            """
            "words":{"type":"string","description":"All of them have to be in it."}
            ,"kind":{"type":"string","enum":["question","review","todo","feedback","page"]}
            ,"state":{"type":"string","enum":["open","answered","finished","all"]}
            ,"page":{"type":"string","description":"What is asked about one page: id, name or address."}
            """, "words", (p, a) => new ItemTools(p, Caller.Of(p.Root)).Find(a)),
        new("style", "What to use for what on a page: a table of what you want to show and what to write for it, so that every page looks the same. Before you write or draw something new on one.", "", "", (_, _) => Style.Text()),
    ];

    // One call: its text, and whether it was refused.
    public static (string Text, bool Refused) Call(Tool tool, JsonObject args)
    {
        try
        {
            var asked = args["root"]?.ToString();
            var paths = SitePaths.Resolve(asked is { Length: > 0 } ? asked : null);
            // The site does this too; it may not be running.
            Feedback.TakeIn(new ItemStore(paths));
            var said = tool.Run(paths, args);
            if (tool.Name is not ("find" or "style") && Git.Keep(paths, Courier.Short(said.Split('\n')[0], 200)) is { } not) said = said.TrimEnd() + "\n" + not;
            return (said, false);
        }
        catch (Exception e) when (e is DesignToolException or InvalidOperationException or IOException or UnauthorizedAccessException) { return (e.Message, true); }
    }

    public static async Task<int> Serve()
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "design", Version = typeof(Tools).Assembly.GetName().Version!.ToString(3) },
            ServerInstructions = $"The design site of {Game.Current.Name}: what is asked of the user and of the agents. To ask the user something: ask. Something ready to try: review. Both wake you with the answer: go on or end your turn. The user's F11 notes in the game come to the main agent as feedback: act on it and finish it, or put it in a todo or a review (feedback). What is to be done: todo, on the page it is about. How far a thing is: state, whenever that changes. What was decided or is open: find. Done: finish. What a page uses to show something: style. No tool answers for the user.",
            Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
            Handlers = new McpServerHandlers
            {
                ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = [.. All.Select(t => new ModelContextProtocol.Protocol.Tool { Name = t.Name, Description = t.Description, InputSchema = t.Schema })] }),
                CallToolHandler = (request, _) =>
                {
                    var p = request.Params!;
                    var args = new JsonObject();
                    foreach (var (key, value) in p.Arguments ?? new Dictionary<string, JsonElement>()) args[key] = JsonNode.Parse(value.GetRawText());
                    var (text, refused) = All.FirstOrDefault(t => t.Name == p.Name) is { } tool ? Call(tool, args) : ($"No tool {p.Name}.", true);
                    return ValueTask.FromResult(new CallToolResult { Content = [new TextContentBlock { Text = text }], IsError = refused });
                },
            },
        };
        await using var server = McpServer.Create(new StdioServerTransport("design"), options);
        await server.RunAsync();
        return 0;
    }

    // From a shell: --name value (again for a list), --json <file> with the arguments, or what stands alone.
    public static int Shell(Tool tool, List<string> args)
    {
        var json = new JsonObject();
        var alone = new List<string>();
        try
        {
            if (Arguments.Take(args, "--json") is { } file) json = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (Exception e) when (e is IOException or JsonException) { Console.Error.WriteLine("--json: " + e.Message); return 2; }
        for (var i = 0; i < args.Count; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) { alone.Add(args[i]); continue; }
            var key = args[i][2..];
            var value = i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
            if (json[key] is JsonArray list) list.Add(value);
            else if (json[key] is { } one) json[key] = new JsonArray(one.DeepClone(), value);
            else json[key] = value;
        }
        if (alone.Count > 0) json[tool.Rest] = tool.Rest == "ids" ? new JsonArray([.. alone.Select(a => (JsonNode)a)]) : string.Join(' ', alone);
        var (text, refused) = Call(tool, json);
        (refused ? Console.Error : Console.Out).WriteLine(refused ? $"{text}\n(help {tool.Name}: its arguments)" : text);
        return refused ? 1 : 0;
    }

    // One tool: what it is for, and each argument as a shell gives it.
    public static string Help(Tool tool)
    {
        var sb = new StringBuilder(tool.Description).Append("\n\n");
        foreach (var p in tool.Schema.GetProperty("properties").EnumerateObject())
        {
            string? Of(string key) => p.Value.TryGetProperty(key, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText() : null;
            var type = Of("type") ?? "";
            // Whole objects go in a file.
            var how = p.Value.TryGetProperty("items", out var items) && items.GetRawText().Contains("\"properties\"") ? $"--json <file> with {p.Name}: [...]" : "--" + p.Name + (type == "boolean" ? "" : " <" + (p.Value.TryGetProperty("enum", out var one) ? string.Join("|", one.EnumerateArray().Select(e => e.GetString())) : p.Name) + ">");
            sb.Append("  ").Append(how).Append(p.Name == tool.Rest ? " (or without its name)" : "").Append(type.Contains("array") && !how.StartsWith("--json", StringComparison.Ordinal) ? p.Name is "ids" or "feedback" ? " (several: with commas)" : " (several: again for each)" : "");
            if (Of("description") is { } what) sb.Append(": ").Append(what);
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static string Help()
    {
        var sb = new StringBuilder();
        foreach (var t in All) sb.Append(t.Name.PadRight(8)).Append(t.Description.Split(". ")[0].TrimEnd('.')).Append(".\n");
        sb.Append("help <tool>: its arguments.\n");
        return sb.ToString();
    }
}
