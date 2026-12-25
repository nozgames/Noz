//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a call was given: a JSON object, from an MCP client as it is, from the command line
//  key=value words (a word without a key belongs to the call's main entry; lists have commas or are
//  given again).
//

using System.Text.Json.Nodes;

namespace NoZ.Art;

public enum ParamKind { Text, Number, Flag, List }

public sealed record Param(string Name, ParamKind Kind, string About, bool Main = false, bool Needed = false);

public sealed class Args(JsonObject values, string from)
{
    public readonly string From = from;                 // the folder the call was made in: paths are from there first

    public string? Text(string name) => values[name] switch
    {
        null => null,
        JsonArray list => string.Join(",", list.Select(One)),
        var one => One(one),
    };

    public string[] List(string name) => values[name] switch
    {
        null => [],
        JsonArray list => [.. list.Select(One).Where(t => t.Length > 0)],
        var one => One(one).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
    };

    // Entries that have commas of their own: a list's, or one text with `;` or a new line between them.
    public string[] Lines(string name) =>
        [.. (values[name] is JsonArray list ? list.Select(One) : [Text(name) ?? ""]).SelectMany(t => t.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];

    public float? Number(string name)
    {
        if (Text(name) is not { Length: > 0 } text) return null;
        return Art.Text.Number(text, out var number) ? number : throw new ArtException($"{name}: `{text}` is not a number");
    }

    public bool Flag(string name) => Text(name)?.ToLowerInvariant() switch
    {
        null or "" or "0" or "false" or "off" or "no" => false,
        "1" or "true" or "on" or "yes" => true,
        var other => throw new ArtException($"{name}: `{other}` is not true or false"),
    };

    public bool Has(string name) => values[name] != null;
    public JsonNode? Node(string name) => values[name];

    public Args With(string name, JsonNode value)
    {
        var all = values.DeepClone().AsObject();
        all[name] = value;
        return new Args(all, From);
    }

    public Args With(string name, IEnumerable<string> lines)
    {
        var all = values.DeepClone().AsObject();
        all[name] = new JsonArray([.. lines.Select(l => (JsonNode)l)]);
        return new Args(all, From);
    }

    // These entries and no others: for a call made out of another, whose words mean other things there.
    public Args Only(params string[] names)
    {
        var all = values.DeepClone().AsObject();
        foreach (var name in all.Select(a => a.Key).Except(names).ToArray()) all.Remove(name);
        return new Args(all, From);
    }

    private static string One(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node?.ToJsonString() ?? "";

    // Refuses what the call doesn't know, so that a misspelt entry is not passed over.
    public static void Check(Call call, JsonObject values)
    {
        foreach (var (name, _) in values)
            if (!call.Params.Any(p => p.Name == name))
                throw new ArtException($"{call.Name} has no `{name}`; it takes {string.Join(", ", call.Params.Select(p => p.Name))}");
        foreach (var param in call.Params)
            if (param.Needed && values[param.Name] == null) throw new ArtException($"{call.Name} needs `{param.Name}`: {param.About}");
    }

    public static JsonObject FromWords(Call call, IEnumerable<string> words)
    {
        var values = new JsonObject();
        foreach (var word in words)
        {
            var equals = word.IndexOf('=');
            var name = equals > 0 ? word[..equals].TrimStart('-') : "";
            var param = equals > 0 ? call.Params.FirstOrDefault(p => p.Name == name) : null;
            if (param == null && equals > 0 && name.Length > 0 && name.All(char.IsAsciiLetter)) throw new ArtException($"{call.Name} has no `{name}`; it takes {string.Join(", ", call.Params.Select(p => p.Name))}");
            // `--flag`, or a word for the main entry.
            var value = param != null ? word[(equals + 1)..] : word;
            if (param == null && word.StartsWith("--", StringComparison.Ordinal) && call.Params.FirstOrDefault(p => p.Kind == ParamKind.Flag && p.Name == word[2..]) is { } flag) (param, value) = (flag, "true");
            param ??= call.Params.FirstOrDefault(p => p.Main) ?? throw new ArtException($"{call.Name}: `{word}`: give it as name=value");
            if (param.Kind == ParamKind.List)
            {
                var list = values[param.Name] as JsonArray ?? [];
                if (list.Parent == null) values[param.Name] = list;
                if (param.Name == "do") list.Add(value);            // an edit's step has commas of its own
                else foreach (var one in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) list.Add(one);
            }
            else if (param.Main && values[param.Name] is { } before) values[param.Name] = before.GetValue<string>() + " " + value;
            else values[param.Name] = value;
        }
        return values;
    }

    public static JsonObject SchemaOf(Call call)
    {
        var properties = new JsonObject();
        foreach (var param in call.Params)
        {
            var one = new JsonObject
            {
                ["type"] = param.Kind switch { ParamKind.Number => "number", ParamKind.Flag => "boolean", ParamKind.List => "array", _ => "string" },
                ["description"] = Fields.In(param.About),
            };
            if (param.Kind == ParamKind.List) one["items"] = new JsonObject { ["type"] = "string" };
            properties[param.Name] = one;
        }
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (call.Params.Any(p => p.Needed)) schema["required"] = new JsonArray([.. call.Params.Where(p => p.Needed).Select(p => (JsonNode)p.Name)]);
        return schema;
    }
}

// A call's answer: few words, and files.
public sealed class Answer
{
    public string Text = "";
    public readonly List<string> Pictures = [];
    public bool Failed;
    public int Code;                                    // the program's exit code, 0: as Failed says. check: 1 a fault, 2 not looked at
}

public sealed record Call(string Name, string About, Param[] Params, Func<Studio, Args, Answer> Run);
