//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Every final frame as a CSV line, for offline analysis (--perf-log <file>, diag "perflog").
//  Lines are formatted into one of two preallocated buffers (UTF-8, invariant culture, nothing
//  allocated); a full buffer is handed to a writer thread that puts it in the file while the
//  other fills, so the main thread never waits on the disk. If the writer is still busy when
//  the second buffer fills, lines are dropped and counted (LogDropped).
//

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace NoZ;

public static partial class FrameProfiler
{
    private const int LogBufferSize = 256 * 1024;
    private const int LogFlushAt = LogBufferSize * 3 / 4;
    private const int LogLineMax = 2048;

    private static FileStream? _logFile;
    private static byte[]? _logFill;
    private static byte[]? _logSpare;
    private static int _logLength;
    private static volatile byte[]? _logPending;
    private static volatile int _logPendingLength;
    private static Thread? _logThread;
    private static volatile bool _logStop;
    private static volatile bool _logFailed;            // the file could not be written: no more of it
    private static readonly AutoResetEvent _logSignal = new(false);
    private static long _logStartTicks;
    private static int _logSections;

    public static bool Logging => _logFile != null && !_logFailed;
    public static string? LogPath { get; private set; }
    public static long LogLines { get; private set; }
    public static long LogDropped { get; private set; }

    // Starts writing every final frame to path (a new file). Allocates: call it outside play.
    public static void StartLog(string path)
    {
        StopLog();
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _logFile = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1, FileOptions.None);
        _logFill = new byte[LogBufferSize];
        _logSpare = new byte[LogBufferSize];
        _logLength = 0;
        _logPending = null;
        _logStop = false;
        _logFailed = false;
        _logStartTicks = Record(Math.Max(1, _analysed + 1)).StartTicks;
        if (_logStartTicks == 0) _logStartTicks = Stopwatch.GetTimestamp();
        _logSections = _sectionCount;
        LogLines = 0;
        LogDropped = 0;
        LogPath = Path.GetFullPath(path);

        var header = new StringBuilder("frame,timeMs,frameMs,cpuMs,cpuWorkMs,preemptMs,gcPauseMs");
        for (var p = CpuPhase.Between; p < CpuPhase.Count; p++) header.Append(',').Append("cpu_").Append(PhaseName(p));
        for (var d = DriverStage.Record; d < DriverStage.Count; d++) header.Append(',').Append("drv_").Append(StageName(d));
        header.Append(",renderWaitMs,renderThreadMs,gpuState,gpuMs,gpuOwnMs,gpuOthers,gpuIdleMs,gpuLatencyMs");
        for (var g = 0; g < _logSections; g++) header.Append(',').Append("gpu_").Append(_sectionNames[g]);
        for (var c = FrameCounter.Pso; c < FrameCounter.Count; c++) header.Append(',').Append("n_").Append(CounterName(c));
        header.Append(",gameAlloc,diagAlloc,pipeAlloc,renderAlloc,otherAlloc,jitMs,jitMainMs,sleepAskedMs,sleepMs,timerResMs,foreground,presentCount,syncRefreshCount,ecore,spike,bar,events\n");
        var bytes = Encoding.UTF8.GetBytes(header.ToString());
        try { _logFile.Write(bytes); }
        catch { _logFailed = true; StopLog(); throw; }          // whoever asked for it hears why

        WatchGpuShare = true;
        _logThread = new Thread(LogWriter) { IsBackground = true, Name = "perf log" };
        _logThread.Start();
    }

    public static void StopLog()
    {
        if (_logFile == null) return;
        _logStop = true;
        _logSignal.Set();
        _logThread?.Join(2000);
        _logThread = null;
        var pending = _logPending;
        if (pending != null) PutLog(pending, _logPendingLength);
        if (_logFill != null && _logLength > 0) PutLog(_logFill, _logLength);
        try { _logFile.Dispose(); }
        catch (IOException) { }                 // on a full disk, or one that is gone
        _logFile = null;
        _logFill = _logSpare = null;
        _logPending = null;
        _logLength = 0;
    }

    // A full or locked disk ends the log, not the game: said once.
    private static void PutLog(byte[] bytes, int length)
    {
        if (_logFailed) return;
        try { _logFile?.Write(bytes, 0, length); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _logFailed = true;
            Log.Error($"perf log: written no further: {e.Message}");
        }
    }

    private static void LogWriter()
    {
        while (true)
        {
            _logSignal.WaitOne(500);
            var pending = _logPending;
            if (pending != null)
            {
                PutLog(pending, _logPendingLength);
                _logSpare = pending;
                _logPending = null;
            }
            if (_logStop) return;
        }
    }

    private static void WriteLogLine(in FrameRecord r)
    {
        var fill = _logFill;
        if (fill == null) return;
        if (_logFailed)
        {
            LogDropped++;
            return;
        }
        if (_logLength + LogLineMax > fill.Length)
        {
            // Both buffers full: the writer is behind (a slow disk).
            if (!HandOff())
            {
                LogDropped++;
                return;
            }
            fill = _logFill!;
        }

        var span = fill.AsSpan(_logLength);
        var w = new CsvWriter(span);
        w.Int(r.Frame);
        w.Num((float)((r.StartTicks - _logStartTicks) * _msPerTick));
        w.Num(r.FrameMs);
        w.Num(r.CpuMs);
        w.Num(r.CpuWorkMs);
        w.Num(r.PreemptMs);
        w.Num(r.GcPauseMs);
        for (var p = 0; p < (int)CpuPhase.Count; p++) w.Num(r.Cpu[p]);
        for (var d = 0; d < (int)DriverStage.Count; d++) w.Num(r.Driver[d]);
        w.Num(r.RenderWaitMs);
        w.Num(r.RenderThreadMs);
        w.Int(r.GpuState);
        w.Num(r.GpuMs);
        w.Num(r.GpuOwnMs);
        w.Num(r.GpuOthers);
        w.Num(r.GpuIdleMs);
        w.Num(r.GpuLatencyMs);
        for (var g = 0; g < _logSections; g++) w.Num(r.Gpu[g]);
        for (var c = 0; c < (int)FrameCounter.Count; c++) w.Int(r.Counts[c]);
        w.Int(r.GameAllocBytes);
        w.Int(r.DiagAllocBytes);
        w.Int(r.PipeAllocBytes);
        w.Int(r.RenderAllocBytes);
        w.Int(r.OtherAllocBytes);
        w.Num(r.JitMs);
        w.Num(r.JitMainMs);
        w.Num(r.SleepAskedMs);
        w.Num(r.SleepMs);
        w.Num(r.TimerResMs);
        w.Int(r.Foreground);
        w.Int(r.PresentCount);
        w.Int(r.SyncRefreshCount);
        w.Int(r.ECore);
        w.Int(r.Final == 2 ? 1 : 0);
        w.Int((int)BarKind(in r));
        w.Events(r.Frame);
        w.End();
        _logLength += w.Length;
        LogLines++;

        if (_logLength >= LogFlushAt)
            HandOff();
    }

    // The filled buffer to the writer, the spare to fill; false while the writer still has one.
    private static bool HandOff()
    {
        if (_logPending != null || _logSpare == null) return false;
        _logPendingLength = _logLength;
        _logPending = _logFill;
        _logFill = _logSpare;
        _logSpare = null;
        _logLength = 0;
        _logSignal.Set();
        return true;
    }

    private ref struct CsvWriter(Span<byte> buffer)
    {
        private readonly Span<byte> _buffer = buffer;
        private int _at;
        private bool _first = true;

        public readonly int Length => _at;

        private void Comma()
        {
            if (!_first) _buffer[_at++] = (byte)',';
            _first = false;
        }

        public void Int(long value)
        {
            Comma();
            value.TryFormat(_buffer[_at..], out var n, default, CultureInfo.InvariantCulture);
            _at += n;
        }

        public void Num(float value)
        {
            Comma();
            value.TryFormat(_buffer[_at..], out var n, "0.###", CultureInfo.InvariantCulture);
            _at += n;
        }

        // What the frame made, by name (FrameProfiler.Note), oldest first: "pso shell3d 3.2; ...".
        // As many as fit in the line.
        public void Events(long frame)
        {
            Comma();
            var last = -1;
            for (var i = 0; TryGetEvent(i, out var e) && e.Frame >= frame; i++)
                if (e.Frame == frame) last = i;
            var written = 0;
            for (var i = last; i >= 0 && _at < LogLineMax - 128; i--)
            {
                if (!TryGetEvent(i, out var e) || e.Frame != frame) continue;
                if (written++ > 0) Text("; ");
                Text(CounterName(e.Kind));
                Text(" ");
                Text(e.Name ?? "?");
                Text(" ");
                e.Ms.TryFormat(_buffer[_at..], out var n, "0.#", CultureInfo.InvariantCulture);
                _at += n;
            }
        }

        private void Text(string text)
        {
            foreach (var c in text.AsSpan(0, Math.Min(text.Length, 64)))
                _buffer[_at++] = c is > ' ' and < (char)127 and not ',' and not '"' || c == ' ' ? (byte)c : (byte)'_';
        }

        public void End() => _buffer[_at++] = (byte)'\n';
    }
}
