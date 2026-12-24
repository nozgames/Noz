//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A program's start as a timeline in its log (the editor turns it on): milestones (the window
//  shown, the first frame presented, the first interactive frame) with their time since the
//  process started, each named main-thread step that took longer than StepLogMs, and the
//  message pump's gaps. The pump is the window's life line: a window whose thread doesn't read
//  its messages for 5 s is "Not Responding" (can't be moved or closed), so a watchdog thread
//  logs every gap longer than GapLogMs with the step the main thread was in, and End logs the
//  longest.
//
//    StartupTimeline.Begin();                  // as early as possible, on the main thread
//    using (StartupTimeline.Step("graphics"))   // a named step, logged when long
//        ...
//    StartupTimeline.Milestone("window shown");
//    StartupTimeline.Pumped();                  // after every read of the window's messages
//    StartupTimeline.End();                     // startup over: the summary, the watchdog stops
//
//  Off (the default), every call returns at once and nothing is allocated.
//

using System.Diagnostics;

namespace NoZ;

public static class StartupTimeline
{
    public const double StepLogMs = 50;
    public const double GapLogMs = 250;

    private static bool _enabled;
    private static long _processStart;
    private static long _windowShownAt;
    private static long _lastPump;
    private static long _longestGap;
    private static string? _longestGapStep;
    private static volatile string? _step;
    private static Thread? _watchdog;
    private static volatile bool _watching;
    // The runtime's total GC pause at the last pump (TimeSpan ticks): a gap's share of it.
    private static long _gcPauseAtPump;

    public static bool Enabled => _enabled;

    // The longest the main thread went without reading its messages since the window was shown (ms).
    public static double LongestPumpGapMs => _longestGap * 1000.0 / Stopwatch.Frequency;

    public static void Begin()
    {
        if (_enabled) return;
        _enabled = true;
        var now = Stopwatch.GetTimestamp();
        try
        {
            var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
            _processStart = now - (long)(sinceStart.TotalSeconds * Stopwatch.Frequency);
        }
        catch (Exception)
        {
            _processStart = now;
        }
        Log.Info(FormattableString.Invariant($"Startup: +{Ms(now):0} ms timeline begins"));
    }

    // A milestone: logged with its time since the process started.
    public static void Milestone(string name)
    {
        if (!_enabled) return;
        var now = Stopwatch.GetTimestamp();
        Log.Info(FormattableString.Invariant($"Startup: +{Ms(now):0} ms {name}"));
    }

    // The window is on screen: from here on the pump is watched.
    public static void WindowShown()
    {
        if (!_enabled || _windowShownAt != 0) return;
        _windowShownAt = _lastPump = Stopwatch.GetTimestamp();
        _gcPauseAtPump = GC.GetTotalPauseDuration().Ticks;
        Milestone("window shown");
        _watching = true;
        _watchdog = new Thread(Watch) { IsBackground = true, Name = "Startup watchdog", Priority = ThreadPriority.AboveNormal };
        _watchdog.Start();
    }

    // The main thread read the window's messages.
    public static void Pumped()
    {
        if (!_enabled || _windowShownAt == 0) return;
        var now = Stopwatch.GetTimestamp();
        var gap = now - Volatile.Read(ref _lastPump);
        if (gap > _longestGap)
        {
            _longestGap = gap;
            _longestGapStep = _step;
        }
        Volatile.Write(ref _lastPump, now);
        Volatile.Write(ref _gcPauseAtPump, GC.GetTotalPauseDuration().Ticks);
    }

    public readonly struct StepScope : IDisposable
    {
        private readonly string? _name;
        private readonly string? _outer;
        private readonly long _started;

        internal StepScope(string name)
        {
            _name = name;
            _outer = _step;
            _started = Stopwatch.GetTimestamp();
            _step = name;
        }

        public void Dispose()
        {
            if (_name == null) return;
            _step = _outer;
            var now = Stopwatch.GetTimestamp();
            var ms = (now - _started) * 1000.0 / Stopwatch.Frequency;
            if (ms >= StepLogMs)
                Log.Info(FormattableString.Invariant($"Startup: +{Ms(now):0} ms {_name} took {ms:0} ms"));
        }
    }

    // A named step of the main thread's start: logged when it takes StepLogMs or longer, and the
    // name a pump gap is blamed on while it runs.
    public static StepScope Step(string name) => _enabled ? new StepScope(name) : default;

    // A piece of a step worth naming when it alone takes DetailLogMs or longer (a pipeline made,
    // a document loaded): `what` `name` took .. ms, from `started` (a Stopwatch timestamp).
    public const double DetailLogMs = 20;

    public static void Detail(string what, string name, long started)
    {
        if (!_enabled) return;
        var ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        if (ms >= DetailLogMs)
            Log.Info(FormattableString.Invariant($"Startup: {what} {name} took {ms:0} ms (in {_step ?? "(no step)"})"));
    }

    // Startup is over: the summary; the watchdog stops.
    public static void End()
    {
        if (!_enabled) return;
        Pumped();
        _watching = false;
        var now = Stopwatch.GetTimestamp();
        Log.Info(FormattableString.Invariant(
            $"Startup: +{Ms(now):0} ms done, longest pump gap {LongestPumpGapMs:0} ms{(_longestGapStep != null ? $" (in {_longestGapStep})" : "")}; GC paused {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms in all, heap {GC.GetGCMemoryInfo().HeapSizeBytes / 1048576} MB, working set {Environment.WorkingSet / 1048576} MB"));
        _enabled = false;
    }

    private static double Ms(long timestamp) => (timestamp - _processStart) * 1000.0 / Stopwatch.Frequency;

    // Logs a gap once it passes GapLogMs (with the step the main thread is in), and again each
    // second it goes on, so a hang shows in the log while it happens, not only after.
    private static void Watch()
    {
        long reported = 0;
        var next = GapLogMs;
        while (_watching)
        {
            Thread.Sleep(50);
            var last = Volatile.Read(ref _lastPump);
            var gap = (Stopwatch.GetTimestamp() - last) * 1000.0 / Stopwatch.Frequency;
            if (last != reported) { reported = last; next = GapLogMs; }
            if (gap < next) continue;
            var gcMs = (GC.GetTotalPauseDuration().Ticks - Volatile.Read(ref _gcPauseAtPump)) / (double)TimeSpan.TicksPerMillisecond;
            var info = GC.GetGCMemoryInfo(GCKind.Any);
            Log.Warning(FormattableString.Invariant($"Startup: the window's messages unread for {gap:0} ms, in {_step ?? "(no step)"} ({gcMs:0} ms of it paused for GC; last GC gen {info.Generation}{(info.Compacted ? " compacting" : "")}{(info.Concurrent ? " background" : "")}, heap {info.HeapSizeBytes / 1048576} MB)"));
            next = gap + 1000;
        }
    }
}
