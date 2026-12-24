//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Wire format: UTF-8 JSON, one object per line, LF-terminated.
//    request   {"id":<int>,"cmd":"<name>","args":{...}}            args optional
//    response  {"id":<int>,"ok":true,"result":<any>}
//              {"id":<int>,"ok":false,"error":"<message>"}
//    both may carry "errors":["..."]: warnings/errors logged since the previous response.
//  A line that can't be parsed gets an error response with the id if it was readable, else -1.
//

using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static class DiagProtocol
{
    public const int UnknownId = -1;

    public static bool TryParseRequest(string line, out int id, out string cmd, out JsonObject args, out string? error)
    {
        id = UnknownId;
        cmd = "";
        args = new JsonObject();
        error = null;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(line);
        }
        catch (JsonException e)
        {
            error = $"bad json: {e.Message}";
            return false;
        }

        if (root is not JsonObject obj)
        {
            error = "request must be a JSON object";
            return false;
        }

        if (obj["id"] is not JsonValue idValue || !TryGetInt(idValue, out id))
        {
            id = UnknownId;
            error = "request needs an integer \"id\"";
            return false;
        }

        if (obj["cmd"] is not JsonValue cmdValue || !cmdValue.TryGetValue<string>(out var name) || string.IsNullOrWhiteSpace(name))
        {
            error = "request needs a string \"cmd\"";
            return false;
        }
        cmd = name;

        var argsNode = obj["args"];
        if (argsNode is JsonObject a)
        {
            obj.Remove("args");
            args = a;
        }
        else if (argsNode != null)
        {
            error = "\"args\" must be an object";
            return false;
        }
        return true;
    }

    public static string Ok(int id, JsonNode? result, IReadOnlyList<string>? errors) =>
        Write(id, true, result, null, errors);

    public static string Fail(int id, string error, IReadOnlyList<string>? errors) =>
        Write(id, false, null, error, errors);

    private static string Write(int id, bool ok, JsonNode? result, string? error, IReadOnlyList<string>? errors)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("id", id);
            w.WriteBoolean("ok", ok);
            if (ok)
            {
                w.WritePropertyName("result");
                if (result == null) w.WriteNullValue();
                else result.WriteTo(w);
            }
            else
            {
                w.WriteString("error", error);
            }
            if (errors is { Count: > 0 })
            {
                w.WriteStartArray("errors");
                foreach (var e in errors)
                    w.WriteStringValue(e);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    internal static bool TryGetInt(JsonValue v, out int value)
    {
        if (v.TryGetValue(out value)) return true;
        if (v.TryGetValue<double>(out var d) && d == Math.Floor(d) && d >= int.MinValue && d <= int.MaxValue)
        {
            value = (int)d;
            return true;
        }
        value = 0;
        return false;
    }
}
