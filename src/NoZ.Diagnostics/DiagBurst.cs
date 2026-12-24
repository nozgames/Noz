//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  burst {dir, count, intervalMs?, width?, prefix?}: count frames intervalMs apart into dir (prefix_000.png ...),
//  for strips and contact sheets.
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

internal static class DiagBurst
{
    private static DiagRequest? _burst;
    private static string _burstDir = "", _burstPrefix = "";
    private static int _burstCount, _burstRequested, _burstDone, _burstWidth, _burstIntervalMs;
    private static long _burstNextMs, _burstStartMs;
    private static readonly List<JsonObject> _burstFiles = [];
    private static int _burstInFlight;

    public static void Register()
    {
        Diag.AddCommand("burst",
            "{dir: absolute folder, count: n, intervalMs?: 50, width?: 480, prefix?: 'f'} Capture count frames intervalMs apart as dir/prefix_000.png...; " +
            "answers when all are written: {count, dir, pattern, ms [capture time of each]}.",
            Burst);
        Diag.AddFrameCallback(Frame);
    }

    private static void Burst(DiagRequest r)
    {
        if (_burst != null) throw new DiagArgException("a burst is already running");
        var dir = r.RequireString("dir");
        if (!Path.IsPathFullyQualified(dir)) throw new DiagArgException("'dir' must be absolute");
        Directory.CreateDirectory(dir);
        _burstDir = dir;
        _burstPrefix = r.GetString("prefix") ?? "f";
        _burstCount = r.GetInt("count", 10, 1, 400);
        _burstIntervalMs = r.GetInt("intervalMs", 50, 1, 10000);
        _burstWidth = r.GetInt("width", 480, 16, 4096);
        _burstRequested = _burstDone = _burstInFlight = 0;
        _burstFiles.Clear();
        _burstStartMs = _burstNextMs = Environment.TickCount64;
        _burst = r;
    }

    private static void Frame()
    {
        if (_burst == null) return;
        var now = Environment.TickCount64;
        if (_burstRequested < _burstCount && now >= _burstNextMs && Volatile.Read(ref _burstInFlight) < 3)
        {
            var index = _burstRequested++;
            var ms = now - _burstStartMs;
            _burstNextMs += _burstIntervalMs;
            if (_burstNextMs < now) _burstNextMs = now + _burstIntervalMs / 2;
            Interlocked.Increment(ref _burstInFlight);
            var path = Path.Combine(_burstDir, $"{_burstPrefix}_{index:D3}.png");
            var width = _burstWidth;
            Graphics.CaptureFrameAsync().ContinueWith(task =>
            {
                try
                {
                    if (!task.IsFaulted)
                    {
                        var frame = task.Result;
                        var pixels = DiagPng.Downscale(frame.Pixels, frame.Width, frame.Height, width, out var w, out var h);
                        File.WriteAllBytes(path, DiagPng.Encode(pixels, w, h));
                        lock (_burstFiles)
                            _burstFiles.Add(new JsonObject { ["path"] = path, ["ms"] = ms, ["index"] = index });
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _burstInFlight);
                    Interlocked.Increment(ref _burstDone);
                }
            });
        }
        if (Volatile.Read(ref _burstDone) >= _burstCount)
        {
            var ms = new JsonArray();
            lock (_burstFiles)
                foreach (var f in _burstFiles.OrderBy(f => (int)f["index"]!))
                    ms.Add(f["ms"]!.DeepClone());
            var r = _burst;
            _burst = null;
            r.Reply(new JsonObject { ["count"] = ms.Count, ["dir"] = _burstDir, ["pattern"] = _burstPrefix + "_NNN.png", ["ms"] = ms });
        }
    }
}
