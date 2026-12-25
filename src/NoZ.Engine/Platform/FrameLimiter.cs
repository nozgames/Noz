//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The frame cap: the platform's run loop calls Wait between frames, which holds the next frame
//  back until its slot on a fixed grid (1 / fps apart). The grid keeps the average rate exact (a
//  late wake does not push every later frame back); a frame that runs over by more than a whole
//  period starts the grid again from now.
//
//  The wait sleeps the thread, not a spin: Windows a high-resolution waitable timer
//  (CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, accurate to a few hundred microseconds, no
//  timeBeginPeriod needed), macOS mach_wait_until (accurate to tens of microseconds). The timer
//  is asked to wake SpinMargin early and the rest is a yield loop, so the frame starts on time
//  for the price of well under a millisecond of a core a frame; the margin follows how late the
//  timer has been waking (WakeLateMs).
//
//  Three caps meet here: Application.PowerMode's (the editor idling at 30 or 60), FrameCap (the
//  player's setting) and UnwatchedFps (a tool's, for a window nobody looks at); the lowest one
//  wins. Nothing allocates.
//

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NoZ;

public static unsafe class FrameLimiter
{
    private static double _capFps;
    private static int _powerFps;
    private static double _unwatchedFps;
    private static long _deadline;
    private static nint _timer;
    private static bool _timerTried;
    private static double _lateTicks;           // how late the timer woke, smoothed (ticks)
    private const double MaxMarginMs = 3.0;     // the most a frame yields instead of sleeping (a Mac with its screen locked wakes ~2 ms late)
    private static double TicksPerMs => Stopwatch.Frequency / 1000.0;     // no static constructor (native AOT runs those lazily)

    // The player's frame cap, frames a second; 0 = none.
    public static double FrameCap
    {
        get => _capFps;
        set => _capFps = value > 0 ? Math.Clamp(value, 10.0, 1000.0) : 0;
    }

    // PowerMode's cap (the platform sets it); 0 = none.
    public static int PowerModeFps
    {
        get => _powerFps;
        set => _powerFps = Math.Max(0, value);
    }

    // What a tool started in the background may take of the graphics card (--diag-fps); 0 = none. Its
    // own, so that a game applying its settings doesn't lift it. A film that goes in steps of its own
    // is waited for: Graphics.PaceOccluded off, and it draws as fast as it can.
    public static double UnwatchedFps
    {
        get => _unwatchedFps;
        set => _unwatchedFps = value > 0 ? Math.Clamp(value, 10.0, 1000.0) : 0;
    }

    // The cap in force: the lowest there is, 0 = none.
    public static double TargetFps => Lower(Lower(_capFps, _powerFps), Graphics.PaceOccluded ? _unwatchedFps : 0);

    private static double Lower(double a, double b) => a > 0 && b > 0 ? Math.Min(a, b) : Math.Max(a, b);

    // How late the timer has been waking, smoothed (ms): the spin margin.
    public static float WakeLateMs => (float)(_lateTicks / TicksPerMs);
    public static bool HighResolutionTimer { get; private set; }

    // Between frames (the platform's run loop): wait for this frame's slot.
    public static void Wait()
    {
        var fps = TargetFps;
        if (fps <= 0)
        {
            _deadline = 0;
            return;
        }
        var period = (long)(Stopwatch.Frequency / fps);
        var now = Stopwatch.GetTimestamp();
        if (_deadline == 0 || now - _deadline > period)
            _deadline = now;    // the first capped frame, or more than a frame behind: start over
        else if (now < _deadline)
            WaitUntil(_deadline, now);
        _deadline += period;
    }

    private static void WaitUntil(long deadline, long now)
    {
        // Sleep until a margin before the slot (what the timer usually overshoots, at least
        // 50 us, at most MaxMarginMs), then yield the last stretch away.
        var margin = (long)Math.Clamp(_lateTicks * 1.5, 0.05 * TicksPerMs, MaxMarginMs * TicksPerMs);
        var wake = deadline - margin;
        if (wake > now)
        {
            var start = now;
            Sleep(wake - now);
            var woke = Stopwatch.GetTimestamp();
            var late = Math.Max(0, woke - wake);
            _lateTicks += (late - _lateTicks) * (late > _lateTicks ? 0.25 : 0.02);   // up fast, down slow
            FrameProfiler.NoteSleep((wake - start) / TicksPerMs, woke - start);
        }
        while (Stopwatch.GetTimestamp() < deadline)
            Thread.Yield();
    }

    private static void Sleep(long ticks)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!_timerTried)
            {
                _timerTried = true;
                _timer = CreateWaitableTimerExW(0, 0, CreateWaitableTimerHighResolution, TimerAllAccess);
                HighResolutionTimer = _timer != 0;
                if (_timer == 0)
                    _timer = CreateWaitableTimerExW(0, 0, 0, TimerAllAccess);
            }
            if (_timer != 0)
            {
                // Relative due time in 100 ns units, negative.
                var due = -Math.Max(1L, ticks * 10_000_000L / Stopwatch.Frequency);
                if (SetWaitableTimerEx(_timer, &due, 0, 0, 0, 0, 0) != 0)
                {
                    WaitForSingleObject(_timer, 0xFFFFFFFF);
                    return;
                }
            }
            Thread.Sleep((int)(ticks / TicksPerMs));
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            if (!_timerTried)
            {
                _timerTried = true;
                MachTimebase tb;
                if (mach_timebase_info(&tb) == 0 && tb.Numer != 0)
                {
                    _machNumer = tb.Numer;
                    _machDenom = tb.Denom;
                    HighResolutionTimer = true;
                }
            }
            if (HighResolutionTimer)
            {
                var ns = (double)ticks * 1e9 / Stopwatch.Frequency;
                mach_wait_until(mach_absolute_time() + (ulong)(ns * _machDenom / _machNumer));
                return;
            }
        }
        Thread.Sleep((int)(ticks / TicksPerMs));
    }

    private static uint _machNumer = 1, _machDenom = 1;

    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerAllAccess = 0x001F0003;

    [StructLayout(LayoutKind.Sequential)]
    private struct MachTimebase
    {
        public uint Numer;
        public uint Denom;
    }

    [DllImport("kernel32.dll")]
    private static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern int SetWaitableTimerEx(nint timer, long* dueTime, int period, nint completion, nint argument, nint wakeContext, uint tolerableDelay);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern int mach_timebase_info(MachTimebase* info);

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern ulong mach_absolute_time();

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern int mach_wait_until(ulong deadline);}
