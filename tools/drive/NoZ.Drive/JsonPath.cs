//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// A small path into a JSON result: `players[0].origin.x`, `connected`, `[1].name`, `players.length`,
// `players[-1]` (last). Empty or `$` is the result itself.
public static class JsonPath
{
    public static bool TryResolve(JsonNode? root, string path, out JsonNode? value)
    {
        value = root;
        var p = path.Trim();
        if (p.StartsWith('$')) p = p[1..];
        var i = 0;
        while (i < p.Length)
        {
            if (p[i] == '.') { i++; continue; }
            if (p[i] == '[')
            {
                var end = p.IndexOf(']', i);
                if (end < 0) throw new ToolException($"Bad path '{path}': missing ']'.");
                var inner = p[(i + 1)..end].Trim();
                i = end + 1;
                if (int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    if (value is not JsonArray arr) return false;
                    if (index < 0) index += arr.Count;
                    if (index < 0 || index >= arr.Count) return false;
                    value = arr[index];
                }
                else
                {
                    if (!Member(ref value, inner.Trim('"', '\''))) return false;
                }
                continue;
            }
            var start = i;
            while (i < p.Length && p[i] != '.' && p[i] != '[') i++;
            if (!Member(ref value, p[start..i])) return false;
        }
        return true;
    }

    static bool Member(ref JsonNode? value, string name)
    {
        if (value is JsonObject obj)
        {
            if (!obj.TryGetPropertyValue(name, out var child)) return false;
            value = child;
            return true;
        }
        if (value is JsonArray arr && (name == "length" || name == "count"))
        {
            value = JsonValue.Create(arr.Count);
            return true;
        }
        return false;
    }

    public static readonly string[] Ops = ["==", "!=", ">", "<", ">=", "<=", "exists"];

    // Word forms for shells where > and < are redirections.
    public static string NormalizeOp(string op) => op.Trim().ToLowerInvariant() switch
    {
        "eq" or "=" => "==",
        "ne" => "!=",
        "gt" => ">",
        "lt" => "<",
        "ge" => ">=",
        "le" => "<=",
        var o => o,
    };

    public static bool Evaluate(JsonNode? result, string path, string op, JsonNode? expected, out JsonNode? actual)
    {
        op = NormalizeOp(op);
        var found = TryResolve(result, path, out actual);
        if (op == "exists") return found;
        if (!found) return false;
        switch (op)
        {
            case "==": return AreEqual(actual, expected);
            case "!=": return !AreEqual(actual, expected);
            case ">":
            case "<":
            case ">=":
            case "<=":
                if (!TryNumber(actual, out var a) || !TryNumber(expected, out var b)) return false;
                return op switch { ">" => a > b, "<" => a < b, ">=" => a >= b, _ => a <= b };
            default:
                throw new ToolException($"Unknown op '{op}'. Use one of: {string.Join(" ", Ops)}.");
        }
    }

    static bool AreEqual(JsonNode? a, JsonNode? b)
    {
        if (a == null || b == null) return a == null && b == null;
        if (TryNumber(a, out var x, strict: true) && TryNumber(b, out var y, strict: true)) return x == y;
        if (a.GetValueKind() == JsonValueKind.String || b.GetValueKind() == JsonValueKind.String)
            return Text(a) == Text(b);
        return JsonNode.DeepEquals(a, b);
    }

    static string Text(JsonNode n) => n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();

    static bool TryNumber(JsonNode? n, out double d, bool strict = false)
    {
        d = 0;
        if (n is not JsonValue v) return false;
        switch (v.GetValueKind())
        {
            case JsonValueKind.Number:
                return double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            case JsonValueKind.String when !strict:
                return double.TryParse(v.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            default:
                return false;
        }
    }

    // A value typed on a command line: JSON if it parses (5, true, "x", null), otherwise the text itself.
    public static JsonNode? ParseLoose(string text)
    {
        try { return JsonNode.Parse(text); }
        catch (JsonException) { return JsonValue.Create(text); }
    }
}
