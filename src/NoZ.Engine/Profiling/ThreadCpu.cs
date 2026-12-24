//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The calling thread's own CPU time, apart from the wall clock: QueryThreadCycleTime counts
//  only the cycles the thread ran (the time-stamp counter between its context switches), so wall
//  minus CPU is the time the OS gave the core to someone else. Also whether the thread is on an
//  efficiency core now (Intel hybrid: E-cores are much slower per thread than P-cores, and Windows
//  moves background and throttled work onto them). For profilers: nothing here allocates after
//  the first call. On macOS Cycles is the thread's CPU time in nanoseconds
//  (CLOCK_THREAD_CPUTIME_ID) and IsEfficiencyCore false; elsewhere Cycles is 0.
//

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NoZ;

public static unsafe class ThreadCpu
{
    private static double _cyclesPerUs;
    private static byte* _efficiency;      // per logical processor (group 0): its EfficiencyClass
    private static uint* _setIds;          // per logical processor (group 0): its CPU set id
    private static int _processors;
    private static byte _bestClass;
    private static bool _hybrid;
    private static bool _ready;

    public static bool Available => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    public static bool Hybrid { get { Init(); return _hybrid; } }

    // Cycles this thread has run (time-stamp counter rate), 0 when not available.
    public static ulong Cycles()
    {
        if (OperatingSystem.IsMacOS()) return MacThreadCpuNs();
        if (!OperatingSystem.IsWindows()) return 0;
        return WindowsThreadCycles();
    }

    // Each platform's imports in a method of their own: the JIT binds the [SuppressGCTransition]
    // imports a method calls when it compiles it, so with both in Cycles a JIT build failed to
    // load libSystem on Windows (Release) and kernel32 on macOS.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ulong MacThreadCpuNs() => clock_gettime_nsec_np(ClockThreadCpuTime);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static ulong WindowsThreadCycles()
    {
        QueryThreadCycleTime(GetCurrentThread(), out var cycles);
        return cycles;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static nint CurrentThread() => GetCurrentThread();

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static uint CurrentProcessor() => GetCurrentProcessorNumber();

    // Cycle counts (Cycles' differences) as microseconds.
    public static double CyclesToUs(ulong cycles)
    {
        if (OperatingSystem.IsMacOS()) return cycles / 1000.0;
        Init();
        return _cyclesPerUs > 0 ? cycles / _cyclesPerUs : 0;
    }

    // On a core of a lower efficiency class than the best the machine has (an E-core).
    public static bool IsEfficiencyCore()
    {
        if (!OperatingSystem.IsWindows()) return false;
        Init();
        if (!_hybrid) return false;
        var n = (int)CurrentProcessor();
        return n < _processors && _efficiency[n] < _bestClass;
    }

    public static void Init()
    {
        if (_ready) return;
        _ready = true;
        if (OperatingSystem.IsMacOS()) MacThreadCpuNs();    // its import, called once here as Windows' are below
        if (!OperatingSystem.IsWindows()) return;
        Calibrate();
        ReadCpuSets();
        IsEfficiencyCore();     // every import called once here: a first call's stub is made (and allocated) now
    }

    // Opts the process out of Windows' power throttling (EcoQoS, "efficiency mode"): Windows 11
    // runs a process whose window isn't in the foreground at lower clocks and prefers efficiency
    // cores for it. A host whose player has alt-tabbed still runs everyone's server. True if set.
    // SetPowerThrottling(true) gives the decision back to the system (A/B).
    public static bool DisablePowerThrottling() => SetPowerThrottling(false);

    public static bool SetPowerThrottling(bool systemDecides)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var state = stackalloc uint[3];
        state[0] = 1;                       // PROCESS_POWER_THROTTLING_CURRENT_VERSION
        state[1] = systemDecides ? 0u : 1u; // ControlMask: PROCESS_POWER_THROTTLING_EXECUTION_SPEED
        state[2] = 0;                       // StateMask: not throttled
        var ok = SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, state, 12) != 0;
        PowerThrottlingOff = ok && !systemDecides;
        return ok;
    }

    public static bool PowerThrottlingOff { get; private set; }

    // Keeps the calling thread on one kind of core (benchmarks: P-core and E-core numbers apart):
    // 1 performance cores, 2 efficiency cores, 0 any again. False if the machine has one kind.
    public static bool PinThread(int kind)
    {
        if (!OperatingSystem.IsWindows()) return false;
        Init();
        if (kind == 0)
            return SetThreadSelectedCpuSets(CurrentThread(), null, 0) != 0;
        if (!_hybrid) return false;
        var ids = stackalloc uint[_processors];
        var n = 0;
        for (var i = 0; i < _processors; i++)
            if ((_efficiency[i] == _bestClass) == (kind == 1))
                ids[n++] = _setIds[i];
        return n > 0 && SetThreadSelectedCpuSets(CurrentThread(), ids, (uint)n) != 0;
    }

    // Time-stamp counter cycles per microsecond: the most of a few short spins (a spin the OS
    // interrupted counts fewer cycles than it took, so the most is the uninterrupted rate).
    private static void Calibrate()
    {
        var best = 0.0;
        for (var i = 0; i < 5; i++)
        {
            var c0 = Cycles();
            var t0 = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(t0).Ticks < 20_000) { }      // 2 ms
            var c1 = Cycles();
            var us = (Stopwatch.GetTimestamp() - t0) * 1_000_000.0 / Stopwatch.Frequency;
            if (us > 0) best = Math.Max(best, (c1 - c0) / us);
        }
        _cyclesPerUs = best;
    }

    // SYSTEM_CPU_SET_INFORMATION: Size(4) Type(4) Id(4) Group(2) LogicalProcessorIndex(1)
    // CoreIndex(1) LastLevelCacheIndex(1) NumaNodeIndex(1) EfficiencyClass(1) ...
    private static void ReadCpuSets()
    {
        uint length = 0;
        GetSystemCpuSetInformation(null, 0, out length, 0, 0);
        if (length == 0) return;
        var buffer = (byte*)NativeMemory.Alloc(length);
        try
        {
            if (GetSystemCpuSetInformation(buffer, length, out length, 0, 0) == 0) return;
            var max = 0;
            for (uint at = 0; at < length;)
            {
                var size = *(uint*)(buffer + at);
                if (size == 0) break;
                if (*(int*)(buffer + at + 4) == 0 && *(ushort*)(buffer + at + 12) == 0)
                    max = Math.Max(max, buffer[at + 14] + 1);
                at += size;
            }
            _processors = max;
            _efficiency = (byte*)NativeMemory.AllocZeroed((nuint)Math.Max(1, max));
            _setIds = (uint*)NativeMemory.AllocZeroed((nuint)Math.Max(1, max), sizeof(uint));
            byte lo = 255, hi = 0;
            for (uint at = 0; at < length;)
            {
                var size = *(uint*)(buffer + at);
                if (size == 0) break;
                if (*(int*)(buffer + at + 4) == 0 && *(ushort*)(buffer + at + 12) == 0)
                {
                    var cls = buffer[at + 18];
                    _efficiency[buffer[at + 14]] = cls;
                    _setIds[buffer[at + 14]] = *(uint*)(buffer + at + 8);
                    lo = Math.Min(lo, cls);
                    hi = Math.Max(hi, cls);
                }
                at += size;
            }
            _bestClass = hi;
            _hybrid = max > 0 && lo < hi;
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    [DllImport("kernel32.dll")]
    [SuppressGCTransition]
    private static extern nint GetCurrentThread();

    private const uint ClockThreadCpuTime = 16;     // CLOCK_THREAD_CPUTIME_ID (macOS <time.h>)

    [DllImport("/usr/lib/libSystem.B.dylib")]
    [SuppressGCTransition]
    private static extern ulong clock_gettime_nsec_np(uint clock);

    [DllImport("kernel32.dll")]
    [SuppressGCTransition]
    private static extern uint GetCurrentProcessorNumber();

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern int SetProcessInformation(nint process, int informationClass, void* information, uint size);

    [DllImport("kernel32.dll")]
    private static extern int SetThreadSelectedCpuSets(nint thread, uint* ids, uint count);

    [DllImport("kernel32.dll")]
    private static extern int QueryThreadCycleTime(nint thread, out ulong cycles);

    [DllImport("kernel32.dll")]
    private static extern int GetSystemCpuSetInformation(byte* information, uint length, out uint returned, nint process, uint flags);
}
