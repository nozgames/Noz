//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  'jitlog': the methods the JIT compiled on the main thread while it was on, by name. What
//  JitWarmup missed is compiled at its first call, in a frame of play: the count and the time are
//  in the frame profiler, here is which. The runtime reports each method with its thread and time
//  (an EventListener, on a thread of its own); what the diagnostics' own requests needed is left
//  out by the time they ran, and the diagnostics' own methods by their name. Off until asked for;
//  allocates.
//
//  The runtime reports nothing unless its events are on (System.Diagnostics.Tracing.EventSource.
//  IsSupported in the program's runtimeconfig.json), and the game's build turns them off:
//  first_fight turns them on in the copy of the game it runs. "supported" says which it is.
//

using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

internal static partial class DiagJit
{
    private const int MaxMethods = 4096;
    private static readonly object _lock = new();
    private readonly record struct Compiled(DateTime At, string Name, bool Loop);
    private readonly record struct Period(DateTime From, DateTime To);
    private static readonly List<Compiled> _methods = [];
    private static readonly List<Period> _work = [];
    private static DateTime _workFrom;
    private static long _mainThread;
    private static long _others;
    private static Listener? _listener;

    public static void Register() =>
        Diag.AddCommand("jitlog", "{on?: bool} The methods the JIT compiled on the main thread since the last jitlog, by name: {on, supported (false: this build's runtime reports nothing, first_fight's copy does), methods [name] (at their first call: what JitWarmup missed, docs/perf.md \"The first fight\"), loops [name] (ready, and compiled again while a long loop of theirs ran: the runtime's own choice), others (compiled on other threads: its second pass over hot code)}. on starts it. The runtime tells of a method up to a moment late. Native AOT has none.",
            static r =>
            {
                if (r.GetBool("on", false) && _listener == null)
                {
                    _mainThread = OperatingSystem.IsWindows() ? GetCurrentThreadId() : OperatingSystem.IsMacOS() ? MacThreadId() : 0;
                    _listener = new Listener();
                }
                var names = new JsonArray();
                var loops = new JsonArray();
                long others;
                lock (_lock)
                {
                    foreach (var m in _methods)
                        if (!DuringWork(m.At)) (m.Loop ? loops : names).Add((JsonNode)m.Name);
                    _methods.Clear();
                    if (_work.Count > 0) _work.RemoveRange(0, _work.Count - 1);
                    others = _others;
                    _others = 0;
                }
                r.Reply(new JsonObject { ["on"] = _listener != null, ["supported"] = !AppContext.TryGetSwitch("System.Diagnostics.Tracing.EventSource.IsSupported", out var supported) || supported, ["methods"] = names, ["loops"] = loops, ["others"] = others });
            });

    // Around the requests of a frame (Diag.DoWork), on the main thread.
    public static void BeginWork()
    {
        if (_listener != null) _workFrom = DateTime.UtcNow;
    }

    public static void EndWork()
    {
        if (_listener == null || _workFrom == default) return;
        lock (_lock) _work.Add(new Period(_workFrom, DateTime.UtcNow));
        _workFrom = default;
    }

    private static bool DuringWork(DateTime at)
    {
        if (_workFrom != default && at >= _workFrom) return true;
        foreach (var span in _work)
            if (at >= span.From && at <= span.To) return true;
        return false;
    }

    private sealed class Listener : EventListener
    {
        private const EventKeywords Jit = (EventKeywords)0x10;
        private const int TierShift = 7, TierMask = 7, TierOsr = 5;     // MethodFlags' tier: 5 is a loop replaced while it runs

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, Jit);
        }

        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The runtime's own events, their payload simple values.")]
        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName?.StartsWith("MethodLoadVerbose", StringComparison.Ordinal) != true || e.Payload is not { Count: > 8 } p) return;
            lock (_lock)
            {
                if (e.OSThreadId != _mainThread)
                {
                    _others++;
                    return;
                }
                var type = p[6] as string ?? "";
                if (_methods.Count >= MaxMethods || type.Contains("Diagnostics", StringComparison.Ordinal)) return;
                var loop = p[5] is uint flags && (flags >> TierShift & TierMask) == TierOsr;
                _methods.Add(new Compiled(e.TimeStamp.ToUniversalTime(), $"{type}.{p[7]}", loop));
            }
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    private static long MacThreadId() => pthread_threadid_np(0, out var id) == 0 ? (long)id : 0;

    [LibraryImport("libSystem.dylib")]
    private static partial int pthread_threadid_np(nint thread, out ulong id);
}
