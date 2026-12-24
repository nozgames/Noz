//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

// Handlers run on the main thread between frames. A handler either answers right away
// (Reply / Fail, or by throwing DiagArgException) or keeps the request and answers later from
// any thread; responses are matched by id, so they may arrive out of order.
public delegate void DiagHandler(DiagRequest request);

public sealed class DiagArgException(string message) : Exception(message);

public sealed class DiagRequest
{
    private int _done;

    public int Id { get; }
    public string Cmd { get; }
    public JsonObject Args { get; }
    public bool IsDone => Volatile.Read(ref _done) != 0;

    // Where the answer goes: the pipe connection that sent it, or a test.
    internal Action<DiagRequest, string>? Sink;
    internal int Connection;

    public DiagRequest(int id, string cmd, JsonObject? args = null, Action<DiagRequest, string>? sink = null)
    {
        Id = id;
        Cmd = cmd;
        Args = args ?? new JsonObject();
        Sink = sink;
    }

    public void Reply(JsonNode? result)
    {
        if (Interlocked.Exchange(ref _done, 1) != 0) return;
        Sink?.Invoke(this, DiagProtocol.Ok(Id, result, DiagLog.TakeNewErrors()));
    }

    public void Fail(string error)
    {
        if (Interlocked.Exchange(ref _done, 1) != 0) return;
        Sink?.Invoke(this, DiagProtocol.Fail(Id, error, DiagLog.TakeNewErrors()));
    }

    // ------------------------------------------------------------------ args

    public bool Has(string name) => Args[name] != null;

    public bool TryGetDouble(string name, out double value)
    {
        value = 0;
        var node = Args[name];
        if (node == null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue(out value)) return true;
            if (v.TryGetValue<int>(out var i)) { value = i; return true; }
            if (v.TryGetValue<long>(out var l)) { value = l; return true; }
            if (v.TryGetValue<float>(out var f)) { value = f; return true; }
        }
        throw new DiagArgException($"'{name}' must be a number");
    }

    public float GetFloat(string name, float defaultValue) =>
        TryGetDouble(name, out var d) ? (float)d : defaultValue;

    public float GetFloat(string name, float defaultValue, float min, float max)
    {
        var f = GetFloat(name, defaultValue);
        if (f < min || f > max) throw new DiagArgException($"'{name}' must be in {min}..{max}");
        return f;
    }

    public int GetInt(string name, int defaultValue)
    {
        var node = Args[name];
        if (node == null) return defaultValue;
        if (node is JsonValue v && DiagProtocol.TryGetInt(v, out var i)) return i;
        throw new DiagArgException($"'{name}' must be an integer");
    }

    public int GetInt(string name, int defaultValue, int min, int max)
    {
        var i = GetInt(name, defaultValue);
        if (i < min || i > max) throw new DiagArgException($"'{name}' must be in {min}..{max}");
        return i;
    }

    public long GetLong(string name, long defaultValue)
    {
        var node = Args[name];
        if (node == null) return defaultValue;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) return (long)d;
        }
        throw new DiagArgException($"'{name}' must be an integer");
    }

    public bool GetBool(string name, bool defaultValue)
    {
        var node = Args[name];
        if (node == null) return defaultValue;
        if (node is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        throw new DiagArgException($"'{name}' must be true or false");
    }

    public string? GetString(string name)
    {
        var node = Args[name];
        if (node == null) return null;
        if (node is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        throw new DiagArgException($"'{name}' must be a string");
    }

    public string RequireString(string name) =>
        GetString(name) is { Length: > 0 } s ? s : throw new DiagArgException($"'{name}' is required");
}

public sealed class DiagRegistry
{
    private readonly Dictionary<string, (string Help, DiagHandler Handler)> _commands = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];

    public int Count => _order.Count;

    public void Add(string name, string help, DiagHandler handler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(handler);
        if (!_commands.ContainsKey(name))
            _order.Add(name);
        _commands[name] = (help ?? "", handler);
    }

    public bool TryGet(string name, out DiagHandler handler)
    {
        if (_commands.TryGetValue(name, out var c))
        {
            handler = c.Handler;
            return true;
        }
        handler = null!;
        return false;
    }

    public JsonArray Help()
    {
        var list = new JsonArray();
        foreach (var name in _order)
            list.Add((JsonNode)new JsonObject { ["name"] = name, ["help"] = _commands[name].Help });
        return list;
    }

    // Runs a request's handler. Anything it throws becomes the error response.
    public void Dispatch(DiagRequest request)
    {
        if (!TryGet(request.Cmd, out var handler))
        {
            request.Fail($"unknown command '{request.Cmd}' (try 'help')");
            return;
        }
        try
        {
            handler(request);
        }
        catch (DiagArgException e)
        {
            request.Fail(e.Message);
        }
        catch (Exception e)
        {
            request.Fail($"{e.GetType().Name}: {e.Message}");
        }
    }
}
