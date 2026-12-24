using System.Text.Json;

namespace NoZ.Design;

// One of the user's F11 notes (the engine's docs/Annotate.md "A note"): a folder in a checkout's
// artifacts/notes, done ones in artifacts/notes/done. Read where a todo's files hold one too.
public sealed class Note(string folder)
{
    public string Folder { get; } = folder;
    public string Name => Path.GetFileName(Folder);

    JsonElement? _state;
    bool _read;

    public JsonElement? State
    {
        get
        {
            if (_read) return _state;
            _read = true;
            var file = Path.Combine(Folder, "state.json");
            if (!System.IO.File.Exists(file)) return null;
            try { using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(file)); _state = doc.RootElement.Clone(); }
            catch (JsonException) { }
            return _state;
        }
    }

    public string Place => State is { } s && s.TryGetProperty("place", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";

    string MarkdownText => System.IO.File.Exists(Path.Combine(Folder, "note.md")) ? System.IO.File.ReadAllText(Path.Combine(Folder, "note.md")).Replace("\r\n", "\n") : "";

    // The user's words: state.json's text, else note.md's lines before its first heading.
    public string Words
    {
        get
        {
            if (State is { } s && s.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) return t.GetString()!.Trim();
            var md = MarkdownText;
            var at = md.IndexOf("\n## ", StringComparison.Ordinal);
            return (at < 0 ? md : md[..at]).Trim();
        }
    }

    // note.md's Where section: its first line (the place) and its points.
    public IReadOnlyList<string> Where => Section("Where");

    public IReadOnlyList<(string Box, IReadOnlyList<string> Under)> Marks
    {
        get
        {
            var marks = new List<(string, IReadOnlyList<string>)>();
            if (State is not { } s || !s.TryGetProperty("marks", out var list) || list.ValueKind != JsonValueKind.Array) return marks;
            foreach (var m in list.EnumerateArray())
            {
                var box = m.TryGetProperty("box", out var b) && b.ValueKind == JsonValueKind.Array ? string.Join(",", b.EnumerateArray().Select(v => v.ToString())) : "";
                var under = m.TryGetProperty("under", out var u) && u.ValueKind == JsonValueKind.Array
                    ? u.EnumerateArray().Select(x => x.TryGetProperty("what", out var w) ? w.GetString() ?? "" : "").Where(w => w.Length > 0).ToList()
                    : [];
                marks.Add((box, under));
            }
            return marks;
        }
    }

    public IReadOnlyList<(string Command, string For)> BackThere
    {
        get
        {
            if (State is not { } s || !s.TryGetProperty("goBack", out var list) || list.ValueKind != JsonValueKind.Array) return [];
            return list.EnumerateArray().Select(g => (g.TryGetProperty("command", out var c) ? c.GetString() ?? "" : "", g.TryGetProperty("for", out var f) ? f.GetString() ?? "" : ""))
                .Where(g => g.Item1.Length > 0).ToList();
        }
    }

    // Every point looked at under a mark, as the recorder wrote it (src/game/diagnostics, GameRecorder).
    public IEnumerable<JsonElement> Samples
    {
        get
        {
            if (State is not { } s || !s.TryGetProperty("marks", out var marks) || marks.ValueKind != JsonValueKind.Array) yield break;
            foreach (var m in marks.EnumerateArray())
                if (m.TryGetProperty("under", out var under) && under.ValueKind == JsonValueKind.Array)
                    foreach (var u in under.EnumerateArray())
                        if (u.TryGetProperty("samples", out var samples) && samples.ValueKind == JsonValueKind.Array)
                            foreach (var x in samples.EnumerateArray()) yield return x;
        }
    }

    // The level the note was taken in: the game's own state, else the level editor's marks.
    public string? Level
    {
        get
        {
            if (State is { } s && s.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Object && state.TryGetProperty("level", out var l)
                && (l.ValueKind == JsonValueKind.String ? l.GetString() : Text(l, "name")) is { Length: > 0 } level) return level;
            return Samples.Select(x => Text(x, "level")).FirstOrDefault(l => l != null);
        }
    }

    public bool FromGame => State is { } s && Text(s, "app") == "game";

    public static string? Text(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    IReadOnlyList<string> Section(string heading)
    {
        var md = MarkdownText;
        var start = md.IndexOf("\n## " + heading + "\n", StringComparison.Ordinal);
        if (start < 0) return [];
        var body = md[(start + heading.Length + 5)..];
        var end = body.IndexOf("\n## ", StringComparison.Ordinal);
        if (end >= 0) body = body[..end];
        return body.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.StartsWith("- ", StringComparison.Ordinal) ? l[2..] : l).ToList();
    }

    // The checkouts' open notes, newest first (the names begin with the time; one starting with a
    // dot is still being written).
    public static List<Note> Open(IEnumerable<string> checkouts) =>
        [.. checkouts.Select(c => Path.Combine(c, "artifacts", "notes")).Where(Directory.Exists)
            .SelectMany(Directory.GetDirectories)
            .Where(d => Path.GetFileName(d)[0] != '.' && System.IO.File.Exists(Path.Combine(d, "note.md")))
            .Select(d => new Note(d)).OrderByDescending(n => n.Name, StringComparer.Ordinal)];

    // To artifacts/notes/done: no longer one of the open ones, and still there.
    public string MoveToDone()
    {
        var to = Path.Combine(Path.GetDirectoryName(Folder)!, "done");
        Directory.CreateDirectory(to);
        var folder = Path.Combine(to, Name);
        for (var n = 2; Directory.Exists(folder); n++) folder = Path.Combine(to, $"{Name}-{n}");
        Directory.Move(Folder, folder);
        return folder;
    }
}

