//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor kept running for an agent (--live <pipe>): started once, then driven call by call
//  instead of a launch a script. The pipe speaks the game's diagnostics line protocol (UTF-8 JSON,
//  an object a line; request {"id","cmd","args"}, answer {"id","ok","result"|"error"}), so the
//  same client reaches both:
//
//    about                     ready (the project loaded and the workspace settled), loading,
//                              project, pid, busy, calls, idle seconds, the idle limit
//    run {"steps":[...]}       EditorAutomation's steps (the --script vocabulary and every
//                              registered verb), run on the main thread from the next frame, one
//                              after another; the answer comes when they are done: per step its
//                              line, ok or error, the log lines it wrote (the main thread's, and
//                              warnings and errors from other threads), a JSON verb's result, ms
//                              and frames; the screenshots written; the call stops at its first
//                              failed step and the editor goes on (nothing latched, nothing quits)
//    log {"lines":n}           the last n log lines (all threads)
//    quit                      the editor quits (nothing is saved that a `save` step did not save)
//
//  Calls before the project is ready are refused with "not ready". The editor quits by itself
//  after --live-idle seconds without a request (default 600). Tooling: it allocates freely.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Editor;

public static class EditorLive
{
    public sealed class StepResult
    {
        public string Line = "";
        public string? Error;
        public readonly List<string> Log = [];
        public JsonNode? Result;
        public double Ms;
        public int Frames;
    }

    public sealed class Call
    {
        public required List<string> Steps;
        public readonly List<StepResult> Results = [];
        public readonly List<string> Shots = [];
        public readonly List<string> Elsewhere = [];      // warnings and errors from other threads
        public readonly Stopwatch Watch = new();
        public int Frames;
        public readonly TaskCompletionSource<JsonObject> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public StepResult? Current;
        public int Index = -1;          // the step line running (or the last run) in Steps
    }

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly ConcurrentQueue<Call> _calls = new();
    private static readonly object _logLock = new();
    private static readonly LinkedList<string> _recent = new();
    private const int RecentMax = 2000;

    private static string? _pipe;
    private static float _idleSeconds;
    private static long _lastRequestMs;
    private static int _mainThread;
    private static volatile bool _ready;
    private static volatile bool _loading = true;
    private static volatile Call? _active;
    private static int _finished;
    private static volatile bool _quit;

    public static bool Enabled => _pipe != null;
    public static bool Ready => _ready;

    internal static void Start(string pipe, float idleSeconds)
    {
        _pipe = pipe;
        _idleSeconds = idleSeconds;
        _lastRequestMs = Environment.TickCount64;
        Listen();
        new Thread(ServeThread) { IsBackground = true, Name = "editor live pipe" }.Start();
        Log.Info($"live: listening on \\\\.\\pipe\\{pipe}" + (idleSeconds > 0 ? $", idle quit {idleSeconds:0}s" : ""));
    }

    // The log lines a call's steps write are taken from here (chained after any listener before).
    private static bool _listening;

    private static void Listen()
    {
        _mainThread = Environment.CurrentManagedThreadId;
        if (_listening) return;
        _listening = true;
        var previous = Log.Listener;
        Log.Listener = (level, message) =>
        {
            previous?.Invoke(level, message);
            Capture(level, message);
        };
    }

    // For tests (EditorAutomation.RunLiveSteps): a call run on this thread, without the pipe.
    internal static void BeginNow(Call call)
    {
        Listen();
        call.Watch.Start();
        _active = call;
    }

    // Main thread, once a frame (EditorAutomation.LateUpdate): readiness, the idle limit, and the
    // next call to run when none is running.
    internal static Call? Frame(bool settled)
    {
        _loading = !Project.IsInitialized || EditorApplication.IsLoading;
        _ready = settled;
        if (_active is { } running) running.Frames++;
        if (_quit || (_idleSeconds > 0 && _active == null && _calls.IsEmpty &&
                      Environment.TickCount64 - Interlocked.Read(ref _lastRequestMs) > _idleSeconds * 1000))
        {
            if (!_quit) Log.Info($"live: no request for {_idleSeconds:0} s: quitting");
            _quit = false;
            _idleSeconds = 0;
            Application.Quit();
            return null;
        }
        // Between two calls nobody waits for it and nobody looks: a playing effect need not draw at the display's rate.
        FrameLimiter.UnwatchedFps = settled && _active == null && _calls.IsEmpty ? 60 : 0;
        if (_active != null || !settled || !_calls.TryDequeue(out var call)) return null;
        call.Watch.Start();
        _active = call;
        return call;
    }

    internal static void BeginStep(Call call, string line, int index)
    {
        call.Index = index;
        call.Current = new StepResult { Line = line };
        call.Results.Add(call.Current);
    }

    internal static void EndStep(Call call, string? error, JsonNode? result, double ms, int frames)
    {
        if (call.Current == null) return;
        call.Current.Error = error;
        call.Current.Result = result;
        call.Current.Ms = ms;
        call.Current.Frames = frames;
    }

    internal static void Shot(string path)
    {
        if (_active is { } call) lock (_logLock) call.Shots.Add(path);
    }

    // The call is over (all steps run, or the first failed one, or an exception from a step).
    internal static void Finish(Call call)
    {
        call.Watch.Stop();
        var failed = call.Results.FindIndex(r => r.Error != null);
        var o = new JsonObject
        {
            ["ok"] = failed < 0,
            ["ms"] = Math.Round(call.Watch.Elapsed.TotalMilliseconds, 1),
            ["frames"] = call.Frames,
        };
        if (failed >= 0)
        {
            o["failedAt"] = failed;
            o["error"] = $"{call.Results[failed].Line}: {call.Results[failed].Error}";
            var skipped = call.Steps.Skip(call.Index + 1).Count(s => s.Trim() is { Length: > 0 } t && !t.StartsWith('#'));
            if (skipped > 0) o["skipped"] = skipped;
        }
        var steps = new JsonArray();
        lock (_logLock)
        {
            foreach (var r in call.Results)
            {
                var s = new JsonObject { ["step"] = r.Line, ["ok"] = r.Error == null };
                if (r.Error != null) s["error"] = r.Error;
                if (r.Log.Count > 0) s["log"] = new JsonArray(r.Log.Select(l => (JsonNode)l).ToArray());
                if (r.Result != null) s["result"] = r.Result.DeepClone();
                s["ms"] = Math.Round(r.Ms, 1);
                s["frames"] = r.Frames;
                steps.Add((JsonNode)s);
            }
            o["steps"] = steps;
            if (call.Shots.Count > 0) o["shots"] = new JsonArray(call.Shots.Select(p => (JsonNode)p).ToArray());
            if (call.Elsewhere.Count > 0) o["otherThreads"] = new JsonArray(call.Elsewhere.Select(l => (JsonNode)l).ToArray());
        }
        _active = null;
        Interlocked.Increment(ref _finished);
        Interlocked.Exchange(ref _lastRequestMs, Environment.TickCount64);
        call.Done.TrySetResult(o);
    }

    private static void Capture(LogLevel level, string message)
    {
        var tag = level switch { LogLevel.Warning => "warning: ", LogLevel.Error => "error: ", _ => "" };
        lock (_logLock)
        {
            _recent.AddLast(tag + message);
            if (_recent.Count > RecentMax) _recent.RemoveFirst();
            if (_active is not { } call) return;
            // The step's own echo is in the answer already.
            if (message.StartsWith("live: ", StringComparison.Ordinal)) return;
            if (Environment.CurrentManagedThreadId == _mainThread)
                call.Current?.Log.Add(tag + message);
            else if (level is LogLevel.Warning or LogLevel.Error)
                call.Elsewhere.Add(tag + message);
        }
    }

    // ------------------------------------------------------------------ pipe

    private static void ServeThread()
    {
        while (true)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(_pipe!, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 64 * 1024, 64 * 1024);
                server.WaitForConnection();
                using var reader = new StreamReader(server, Utf8, false, 4096, leaveOpen: true);
                using var writer = new StreamWriter(server, Utf8, 4096, leaveOpen: true) { NewLine = "\n", AutoFlush = true };
                while (reader.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    Interlocked.Exchange(ref _lastRequestMs, Environment.TickCount64);
                    writer.WriteLine(Answer(line).ToJsonString());
                    Interlocked.Exchange(ref _lastRequestMs, Environment.TickCount64);
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (Exception e)
            {
                Log.Warning($"live: pipe error: {e.Message}");
                Thread.Sleep(200);
            }
            finally
            {
                try { server?.Dispose(); } catch { }
            }
        }
    }

    private static JsonObject Answer(string line)
    {
        JsonObject? request;
        try { request = JsonNode.Parse(line) as JsonObject; }
        catch (JsonException e) { return new JsonObject { ["id"] = 0, ["ok"] = false, ["error"] = "not JSON: " + e.Message }; }
        var id = request?["id"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;
        try
        {
            var cmd = request?["cmd"]?.GetValue<string>() ?? "";
            var args = request?["args"] as JsonObject;
            JsonNode result = cmd switch
            {
                "about" => About(),
                "ping" => About(),
                "run" => Run(args),
                "log" => Recent(args?["lines"] is JsonValue lv && lv.TryGetValue<int>(out var lines) ? lines : 100),
                "quit" => Quit(),
                _ => throw new ArgumentException($"unknown command '{cmd}': about, run, log, quit"),
            };
            return new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = result };
        }
        catch (Exception e)
        {
            return new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = e.Message };
        }
    }

    private static JsonObject About() => new()
    {
        ["ready"] = _ready,
        ["loading"] = _loading,
        ["project"] = Project.Path,
        ["pid"] = Environment.ProcessId,
        ["busy"] = _active != null,
        ["queued"] = _calls.Count,
        ["calls"] = _finished,
        ["idleSeconds"] = Math.Round((Environment.TickCount64 - Interlocked.Read(ref _lastRequestMs)) / 1000.0, 1),
        ["idleLimit"] = _idleSeconds,
        ["document"] = Workspace.ActiveEditor?.Document.Name,
    };

    private static JsonNode Run(JsonObject? args)
    {
        if (!_ready)
            throw new InvalidOperationException(_loading ? "not ready: the project is still loading (about says when it is ready)" : "not ready: the workspace is settling or a --script run is still going");
        var steps = args?["steps"] switch
        {
            JsonArray list => list.Select(x => x?.GetValue<string>() ?? "").ToList(),
            JsonValue one when one.TryGetValue<string>(out var text) => text.Split('\n').Select(l => l.TrimEnd('\r')).ToList(),
            _ => throw new ArgumentException("run: steps = a list of step lines (or one text, a step a line)"),
        };
        var call = new Call { Steps = steps };
        _calls.Enqueue(call);
        // The pipe thread waits: a call's answer is its result.
        return call.Done.Task.GetAwaiter().GetResult();
    }

    private static JsonObject Recent(int lines)
    {
        lock (_logLock)
            return new JsonObject { ["lines"] = new JsonArray(_recent.Skip(Math.Max(0, _recent.Count - lines)).Select(l => (JsonNode)l).ToArray()) };
    }

    private static JsonObject Quit()
    {
        _quit = true;
        return new JsonObject { ["quitting"] = true };
    }
}
