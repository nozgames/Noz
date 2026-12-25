//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Per-frame samples for 'perf'. Each frame records its frame time (FrameBegin to the next
//  FrameBegin) and the game's span (FrameBegin to FrameEnd): wall time and main-thread managed
//  bytes. Diagnostics work runs after FrameEnd, so it is outside the span; tooling work that runs
//  inside it (frame capture) reports its bytes through DiagHooks.AddWorkBytes and is taken out of
//  the span. Both are counted as diagAllocBytes. Recording writes into preallocated arrays only.
//

using System.Diagnostics;
using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

internal static class DiagPerf
{
    public const int Capacity = 8192;
    public const int MaxWindow = 4000;

    private static readonly double[] _frameMs = new double[Capacity];
    private static readonly double[] _spanMs = new double[Capacity];
    private static readonly long[] _spanBytes = new long[Capacity];
    private static long _count;
    private static long _lastBeginTicks;
    private static long _beginTicks;
    private static long _beginBytes;
    private static long _beginWorkBytes;
    private static double _pendingFrameMs;

    private sealed class Window
    {
        public required DiagRequest Request;
        public long Start;
        public int Frames;
        public long DiagBytesStart;
        public long CapturesStart;
        public int Gen0, Gen1, Gen2;
    }

    private static readonly List<Window> _windows = [];

    public static long Captures;            // frame captures requested

    // Main-thread bytes allocated by diagnostics and tooling work.
    private static long DiagBytesTotal => DiagHooks.WorkBytesTotal;

    public static void BeginSpan(long ticks, long bytes)
    {
        _pendingFrameMs = _lastBeginTicks != 0 ? (ticks - _lastBeginTicks) * 1000.0 / Stopwatch.Frequency : 0;
        _lastBeginTicks = ticks;
        _beginTicks = ticks;
        _beginBytes = bytes;
        _beginWorkBytes = DiagHooks.WorkBytesTotal;
    }

    public static void EndSpan(long ticks, long bytes)
    {
        var i = (int)(_count % Capacity);
        _frameMs[i] = _pendingFrameMs;
        _spanMs[i] = (ticks - _beginTicks) * 1000.0 / Stopwatch.Frequency;
        _spanBytes[i] = bytes - _beginBytes - (DiagHooks.WorkBytesTotal - _beginWorkBytes);
        _count++;
    }

    public static void Start(DiagRequest request, int frames)
    {
        _windows.Add(new Window
        {
            Request = request,
            Start = _count,
            Frames = frames,
            DiagBytesStart = -1,    // set next frame, so this request's own handling isn't counted
            CapturesStart = Captures,
            Gen0 = GC.CollectionCount(0),
            Gen1 = GC.CollectionCount(1),
            Gen2 = GC.CollectionCount(2),
        });
    }

    // Main thread, once per frame after the span is recorded.
    public static void Update()
    {
        for (var w = _windows.Count - 1; w >= 0; w--)
        {
            var window = _windows[w];
            if (window.DiagBytesStart < 0) window.DiagBytesStart = DiagBytesTotal;
            if (_count - window.Start < window.Frames) continue;
            _windows.RemoveAt(w);
            window.Request.Reply(Summarize(window));
        }
    }

    private static JsonObject Summarize(Window w)
    {
        var n = w.Frames;
        var frame = new double[n];
        var span = new double[n];
        long bytesTotal = 0, bytesMax = 0;
        var allocating = 0;
        for (var k = 0; k < n; k++)
        {
            var i = (int)((w.Start + k) % Capacity);
            frame[k] = _frameMs[i];
            span[k] = _spanMs[i];
            var b = _spanBytes[i];
            bytesTotal += b;
            if (b > bytesMax) bytesMax = b;
            if (b > 0) allocating++;
        }
        var frameSum = frame.Sum();

        return new JsonObject
        {
            ["frames"] = n,
            ["fps"] = frameSum > 0 ? Math.Round(n * 1000.0 / frameSum, 1) : 0,
            ["frameMs"] = Percentiles(frame),
            ["gameSpanMs"] = Percentiles(span),
            ["allocBytesPerFrame"] = Math.Round((double)bytesTotal / n, 1),
            ["allocBytesMax"] = bytesMax,
            ["framesAllocating"] = allocating,
            ["diagAllocBytes"] = DiagBytesTotal - w.DiagBytesStart,
            ["captures"] = Captures - w.CapturesStart,
            ["msaa"] = Graphics.SceneSampleCount,
            ["vsync"] = Application.VSync,
            ["frameCap"] = Math.Round(FrameLimiter.TargetFps, 2),     // 0: none. With one, fps says nothing of the game's speed
            ["renderSize"] = $"{Graphics.RenderSize.X}x{Graphics.RenderSize.Y}",
            ["gc"] = new JsonObject
            {
                ["gen0"] = GC.CollectionCount(0) - w.Gen0,
                ["gen1"] = GC.CollectionCount(1) - w.Gen1,
                ["gen2"] = GC.CollectionCount(2) - w.Gen2,
            },
            ["profile"] = DiagFrameProfile.Summarize(Math.Min(n, FrameProfiler.RingSize - 16)),
        };
    }

    private static JsonObject Percentiles(double[] values)
    {
        var sorted = (double[])values.Clone();
        Array.Sort(sorted);
        return new JsonObject
        {
            ["p50"] = Round(At(sorted, 0.50)),
            ["p95"] = Round(At(sorted, 0.95)),
            ["p99"] = Round(At(sorted, 0.99)),
            ["max"] = Round(sorted.Length > 0 ? sorted[^1] : 0),
        };
    }

    private static double At(double[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        var i = (int)Math.Ceiling(p * sorted.Length) - 1;
        return sorted[Math.Clamp(i, 0, sorted.Length - 1)];
    }

    private static double Round(double ms) => Math.Round(ms, 3);
}
