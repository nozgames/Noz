//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ring of recent log lines, fed by Log.Listener from any thread. Sequence numbers start at 1
//  and never repeat, so a reader can page with since = the previous "next".
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static class DiagLog
{
    public const int Capacity = 4096;
    public const int MaxErrorsPerResponse = 20;

    private struct Line
    {
        public long Seq;
        public LogLevel Level;
        public string Text;
    }

    private static readonly object _lock = new();
    private static readonly Line[] _lines = new Line[Capacity];
    private static long _nextSeq = 1;
    private static long _errorCursor = 1;   // first warning/error not yet attached to a response

    public static long NextSeq
    {
        get { lock (_lock) return _nextSeq; }
    }

    public static void Add(LogLevel level, string text)
    {
        lock (_lock)
        {
            ref var line = ref _lines[_nextSeq % Capacity];
            line.Seq = _nextSeq;
            line.Level = level;
            line.Text = text;
            _nextSeq++;
        }
    }

    public static void Clear()
    {
        lock (_lock)
        {
            Array.Clear(_lines);
            _nextSeq = 1;
            _errorCursor = 1;
        }
    }

    // since = null: the newest `max` lines. Otherwise the oldest `max` lines with seq >= since.
    // Returns {lines:[{seq, level, text}], next}; next is the since for the following call.
    public static JsonObject Query(long? since, int max, bool warningsOnly)
    {
        var lines = new JsonArray();
        long next;
        lock (_lock)
        {
            var oldest = Math.Max(1, _nextSeq - Capacity);
            if (since == null)
            {
                // Walk back to find the newest `max` matching lines, then emit them oldest first.
                var start = _nextSeq;
                var count = 0;
                for (var s = _nextSeq - 1; s >= oldest && count < max; s--)
                {
                    if (warningsOnly && _lines[s % Capacity].Level < LogLevel.Warning) continue;
                    start = s;
                    count++;
                }
                for (var s = start; s < _nextSeq && count > 0; s++)
                {
                    ref var line = ref _lines[s % Capacity];
                    if (warningsOnly && line.Level < LogLevel.Warning) continue;
                    lines.Add((JsonNode)ToJson(line));
                    count--;
                }
                next = _nextSeq;
            }
            else
            {
                var s = Math.Max(since.Value, oldest);
                for (; s < _nextSeq && lines.Count < max; s++)
                {
                    ref var line = ref _lines[s % Capacity];
                    if (warningsOnly && line.Level < LogLevel.Warning) continue;
                    lines.Add((JsonNode)ToJson(line));
                }
                next = s;
            }
        }
        return new JsonObject { ["lines"] = lines, ["next"] = next };
    }

    // Warnings and errors logged since the previous call (at most MaxErrorsPerResponse, plus a
    // note if more were skipped). Null when there are none.
    public static List<string>? TakeNewErrors()
    {
        lock (_lock)
        {
            var oldest = Math.Max(1, _nextSeq - Capacity);
            if (_errorCursor < oldest) _errorCursor = oldest;
            List<string>? result = null;
            var skipped = 0;
            for (var s = _errorCursor; s < _nextSeq; s++)
            {
                ref var line = ref _lines[s % Capacity];
                if (line.Level < LogLevel.Warning) continue;
                result ??= [];
                if (result.Count < MaxErrorsPerResponse)
                    result.Add(line.Level == LogLevel.Error ? $"error: {line.Text}" : $"warning: {line.Text}");
                else
                    skipped++;
            }
            _errorCursor = _nextSeq;
            if (skipped > 0)
                result!.Add($"... {skipped} more (see 'errors')");
            return result;
        }
    }

    private static JsonObject ToJson(in Line line) => new()
    {
        ["seq"] = line.Seq,
        ["level"] = LevelName(line.Level),
        ["text"] = line.Text,
    };

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Debug => "debug",
        LogLevel.Info => "info",
        LogLevel.Warning => "warning",
        _ => "error",
    };
}
