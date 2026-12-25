//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Agent diagnostics (README.md). Inert (but for --diag-fps) unless the process was started with
//  --diag <pipeName>: then one background thread serves the named pipe \\.\pipe\<pipeName>
//  (current user only, one client at a time) and queues requests, which run on the main thread
//  at DiagHooks.FrameEnd. Being attached changes nothing about the game by itself.
//
//    --diag <pipeName>       attach
//    --diag-idle <seconds>   quit when no request has arrived for that long
//    --diag-parent <pid>     quit when that process exits
//    --diag-fps <n>          at most n frames a second (FrameLimiter.UnwatchedFps): the card is shared.
//                            Holds without a pipe too: a test or a script that only starts the game
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static unsafe class Diag
{
    private const int HardExitAfterQuitMs = 15000;

    private static readonly ConcurrentQueue<DiagRequest> _queue = new();
    private static readonly List<Action> _frameCallbacks = [];
    private static readonly Dictionary<string, bool> _features = new(StringComparer.Ordinal);
    private static readonly object _writeLock = new();
    private static readonly UTF8Encoding Utf8 = new(false);

    private static NamedPipeServerStream? _firstServer;
    private static NamedPipeServerStream? _stream;      // the connected client, under _writeLock
    private static int _connection;                     // bumps per client, under _writeLock
    private static Thread? _thread;
    private static Timer? _watchdog;
    private static Process? _parent;
    private static double _idleSeconds;
    private static long _lastRequestMs;
    private static long _startTimestamp;
    private static long _quitRequestedMs;
    private static volatile bool _quitRequested;
    private static string? _quitReason;
    private static bool _inFrame;

    public static readonly DiagRegistry Commands = new();

    public static bool IsAttached { get; private set; }
    public static string? PipeName { get; private set; }
    public static string Role { get; set; } = "unknown";
    public static long FramesProcessed { get; private set; }

    // ------------------------------------------------------------------ setup

    public static void Init(string[] args)
    {
        if (IsAttached) return;

        string? pipe = null;
        int parentPid = 0;
        for (var i = 0; i < args.Length; i++)
        {
            var hasValue = i + 1 < args.Length;
            switch (args[i])
            {
                case "--diag" when hasValue:
                    pipe = args[++i];
                    break;
                case "--diag-idle" when hasValue:
                    double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _idleSeconds);
                    break;
                case "--diag-parent" when hasValue:
                    int.TryParse(args[++i], out parentPid);
                    break;
                case "--diag-fps" when hasValue:
                    double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fps);
                    FrameLimiter.UnwatchedFps = fps;     // here: it holds also when no pipe comes of it
                    break;
            }
        }
        if (string.IsNullOrWhiteSpace(pipe)) return;
        if (pipe.Contains('\\') || pipe.Contains('/'))
        {
            Log.Error($"diag: bad pipe name '{pipe}'");
            return;
        }

        _startTimestamp = Stopwatch.GetTimestamp();
        _lastRequestMs = Environment.TickCount64;
        Log.Listener = DiagLog.Add;

        try
        {
            _firstServer = CreateServer(pipe);
        }
        catch (Exception e)
        {
            Log.Listener = null;
            Log.Error($"diag: can't create pipe '{pipe}': {e.Message}");
            return;
        }

        PipeName = pipe;
        IsAttached = true;
        DiagBuiltins.Register();
        SetFeature("inputInjection", false);
        SetFeature("fixedDt", false);

        if (parentPid != 0)
        {
            try
            {
                _parent = Process.GetProcessById(parentPid);
            }
            catch (ArgumentException)
            {
                Log.Error($"diag: parent process {parentPid} is not running");
                RequestQuit("parent not running");
            }
        }

        DiagHooks.OnFrameBegin = &OnFrameBegin;
        DiagHooks.OnFrameEnd = &OnFrameEnd;

        _thread = new Thread(ReaderThread) { IsBackground = true, Name = "diag pipe" };
        _thread.Start();
        _watchdog = new Timer(static _ => Watchdog(), null, 500, 500);

        Log.Info($"diag: listening on \\\\.\\pipe\\{pipe}" +
                 (_idleSeconds > 0 ? $", idle quit {_idleSeconds}s" : "") +
                 (parentPid != 0 ? $", parent {parentPid}" : ""));
    }

    public static void AddCommand(string name, string help, DiagHandler handler) => Commands.Add(name, help, handler);

    // Called on the main thread once per frame, after the game's span, before requests run.
    public static void AddFrameCallback(Action callback) => _frameCallbacks.Add(callback);

    // Driven features (input injection, fixed dt, ...) report here so 'about' lists them.
    public static void SetFeature(string name, bool active)
    {
        lock (_features) _features[name] = active;
    }

    public static void RequestQuit(string reason)
    {
        if (_quitRequested) return;
        _quitReason = reason;
        _quitRequestedMs = Environment.TickCount64;
        _quitRequested = true;
    }

    public static double UptimeSeconds => Stopwatch.GetElapsedTime(_startTimestamp).TotalSeconds;

    // ------------------------------------------------------------------ frame seams

    private static void OnFrameBegin()
    {
        if (_inFrame)
        {
            // The previous frame never reached FrameEnd (no frame drawn): still serve requests.
            DiagHooks.BeginWork(GC.GetAllocatedBytesForCurrentThread());
            DoWork();
            DiagHooks.EndWork();
        }
        _inFrame = true;
        DiagPerf.BeginSpan(Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
    }

    private static void OnFrameEnd()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        if (_inFrame)
        {
            DiagPerf.EndSpan(Stopwatch.GetTimestamp(), before);
            _inFrame = false;
        }
        DiagHooks.BeginWork(before);
        DoWork();
        DiagHooks.EndWork();
    }

    // Main thread, between frames. Idle path allocates nothing.
    private static void DoWork()
    {
        FramesProcessed++;
        for (var i = 0; i < _frameCallbacks.Count; i++)
            _frameCallbacks[i]();
        DiagPerf.Update();

        if (!_queue.IsEmpty)
        {
            DiagJit.BeginWork();
            while (_queue.TryDequeue(out var request))
                Commands.Dispatch(request);
            DiagJit.EndWork();
        }

        if (_quitRequested)
            Application.Quit();
    }

    // ------------------------------------------------------------------ pipe

    private static NamedPipeServerStream CreateServer(string pipe) =>
        new(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, 64 * 1024, 64 * 1024);

    private static void ReaderThread()
    {
        var server = _firstServer;
        _firstServer = null;
        while (true)
        {
            try
            {
                server ??= CreateServer(PipeName!);
                server.WaitForConnection();
                Volatile.Write(ref FrameProfiler.PipeThreadBytes, GC.GetAllocatedBytesForCurrentThread());
                int connection;
                lock (_writeLock)
                {
                    _stream = server;
                    connection = ++_connection;
                }

                using var reader = new StreamReader(server, Utf8, false, 4096, leaveOpen: true);
                while (reader.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    Interlocked.Exchange(ref _lastRequestMs, Environment.TickCount64);
                    HandleLine(line, connection);
                    Volatile.Write(ref FrameProfiler.PipeThreadBytes, GC.GetAllocatedBytesForCurrentThread());
                }
            }
            catch (IOException)
            {
                // Client went away mid-read: accept the next one.
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception e)
            {
                Log.Warning($"diag: pipe error: {e.Message}");
                Thread.Sleep(200);
            }
            finally
            {
                lock (_writeLock)
                    _stream = null;
                try { server?.Dispose(); } catch { }
                server = null;
            }
        }
    }

    private static void HandleLine(string line, int connection)
    {
        if (!DiagProtocol.TryParseRequest(line, out var id, out var cmd, out var args, out var error))
        {
            Write(DiagProtocol.Fail(id, error!, DiagLog.TakeNewErrors()), connection);
            return;
        }
        var request = new DiagRequest(id, cmd, args, Send) { Connection = connection };
        _queue.Enqueue(request);
    }

    private static void Send(DiagRequest request, string json) => Write(json, request.Connection);

    private static void Write(string json, int connection)
    {
        var bytes = Utf8.GetBytes(json + "\n");
        lock (_writeLock)
        {
            if (_stream == null || connection != _connection) return;
            try
            {
                _stream.Write(bytes);
                _stream.Flush();
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    // ------------------------------------------------------------------ self-termination

    private static void Watchdog()
    {
        if (_quitRequested)
        {
            // The main loop should have ended by now; if it is stuck, end the process anyway.
            if (Environment.TickCount64 - _quitRequestedMs > HardExitAfterQuitMs)
            {
                Log.Error($"diag: main loop did not exit after quit ({_quitReason}); exiting");
                Environment.Exit(3);
            }
            return;
        }

        if (_idleSeconds > 0 && Environment.TickCount64 - Interlocked.Read(ref _lastRequestMs) > _idleSeconds * 1000)
        {
            Log.Info($"diag: no request for {_idleSeconds}s, quitting");
            RequestQuit("idle");
        }
        else if (_parent != null && _parent.HasExited)
        {
            Log.Info("diag: parent process exited, quitting");
            RequestQuit("parent exited");
        }
    }

    // ------------------------------------------------------------------ about

    internal static JsonObject About()
    {
        var features = new JsonObject();
        lock (_features)
            foreach (var (name, active) in _features)
                features[name] = active;

        var entry = Assembly.GetEntryAssembly();
        var config = entry?.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
#if DEBUG
        config ??= "Debug";
#else
        config ??= "Release";
#endif

        return new JsonObject
        {
            ["pid"] = Environment.ProcessId,
            ["exe"] = Environment.ProcessPath,
            ["cwd"] = Environment.CurrentDirectory,
            ["role"] = Role,
            ["pipe"] = PipeName,
            ["frame"] = Time.FrameCount,
            ["uptimeSeconds"] = Math.Round(UptimeSeconds, 2),
            ["idleQuitSeconds"] = _idleSeconds,
            ["parentPid"] = _parent?.Id,
            ["features"] = features,
            ["mute"] = Audio.Muted,
            ["msaa"] = Graphics.SceneSampleCount,
            ["vsync"] = Application.VSync,
            ["frameCap"] = Math.Round(FrameLimiter.TargetFps, 2),
            // focused: our window has keyboard focus; foreground: it is the OS foreground window.
            ["window"] = new JsonObject
            {
                ["background"] = Application.Config?.Background ?? false,
                ["focused"] = Application.Platform?.HasInputFocus ?? false,
                ["foreground"] = Application.Platform?.IsForegroundWindow ?? false,
            },
            ["build"] = new JsonObject
            {
                ["configuration"] = config,
                ["diagnostics"] = true,
                ["entryAssembly"] = entry?.GetName().Name,
            },
        };
    }
}
