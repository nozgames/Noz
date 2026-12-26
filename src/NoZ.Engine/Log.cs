//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public enum LogLevel : byte
{
    Debug,
    Info,
    Warning,
    Error,
}

public static class Log
{
    private static readonly object _lock = new();
    private static bool _initialized;
    private static string? _failedPath;             // a file that could not be written (a full or locked disk): left alone from then on

    public static string? Path { get; set; }
    public static bool Muted { get; set; }
    public static bool ConsoleOutput { get; set; }

    private static void EnsureInitialized()
    {
        if (_initialized || Path == null)
            return;

        lock (_lock)
        {
            if (_initialized || Path == null)
                return;

            File.WriteAllText(Path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Log started\n");
            _initialized = true;
        }
    }

    private static void WriteToFile(string message)
    {
        var path = Path;
        if (path == null || path == _failedPath) return;
        try
        {
            EnsureInitialized();
            lock (_lock) File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            lock (_lock)
            {
                if (path == _failedPath) return;
                _failedPath = path;
            }
            Warning($"the log is written no further: {e.Message}");
        }
    }

    private static void Write(string message)
    {
        if (Muted) return;

        if (ConsoleOutput || OperatingSystem.IsBrowser())
            Console.WriteLine(message);

        System.Diagnostics.Debug.WriteLine(message);

        if (Path != null)
            WriteToFile(message);
    }

    // Diagnostics log capture. Null unless a diagnostics module is attached. May be called from
    // any thread.
    public static Action<LogLevel, string>? Listener;

    // Managed bytes Log itself allocated on the calling thread (the line's text, the sinks, the
    // listener), so an allocation check can tell logging apart from the caller's own work. Only
    // grows. A caller that formats into a stack buffer and passes a span allocates nothing itself.
    [ThreadStatic] private static long t_bytes;

    public static long ThreadBytes => t_bytes;

    public static void Info(string message)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        Listener?.Invoke(LogLevel.Info, message);
        Write($"[INFO] {message}");
        t_bytes += GC.GetAllocatedBytesForCurrentThread() - start;
    }

    public static void Debug(string message)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        Listener?.Invoke(LogLevel.Debug, message);
        Write($"[DEBUG] {message}");
        t_bytes += GC.GetAllocatedBytesForCurrentThread() - start;
    }

    public static void Warning(string message)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        Listener?.Invoke(LogLevel.Warning, message);
        Write($"[WARNING] {message}");
        t_bytes += GC.GetAllocatedBytesForCurrentThread() - start;
    }

    public static void Error(string message)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        Listener?.Invoke(LogLevel.Error, message);
        Write($"[ERROR] {message}");
        t_bytes += GC.GetAllocatedBytesForCurrentThread() - start;
    }

    // A line formatted into the caller's buffer: the string is made here, counted in ThreadBytes.
    public static void Info(ReadOnlySpan<char> message)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        var text = new string(message);
        t_bytes += GC.GetAllocatedBytesForCurrentThread() - start;
        Info(text);
    }

    public static string Params((string name, object? value, bool condition)[]? values)
    {
        if (values == null)
            return string.Empty;

        var stringBuilder = new System.Text.StringBuilder(1024);
        foreach (var (name, value, condition) in values)
            if (condition)
                stringBuilder.Append($"  {name}={value}");  

        return stringBuilder.ToString();
    }

    public static string Param(string name, object? value, bool condition=true) =>
        condition ? $"  {name}={value}" : "";
}
