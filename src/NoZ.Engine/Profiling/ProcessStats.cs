//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The process's counters FrameProfiler reads each frame, from the system without allocating:
//  page faults (Windows: GetProcessMemoryInfo; macOS: getrusage, soft + hard), involuntary
//  context switches (macOS getrusage; Windows keeps them per thread only in the system's process
//  list, too costly a frame, so there wall minus CPU time (PreemptMs) stands for them), and the
//  system timer's resolution (Windows NtQueryTimerResolution: 1 ms with timeBeginPeriod(1),
//  15.6 ms without, which is how late a Sleep can wake).
//

using System.Runtime.InteropServices;

namespace NoZ;

internal static unsafe class ProcessStats
{
    private static nint _process;

    public static void Init()
    {
        if (OperatingSystem.IsWindows()) _process = GetCurrentProcess();
        Sample(out _, out _);
        TimerResolutionMs();
    }

    public static void Sample(out long pageFaults, out long ctxSwitches)
    {
        pageFaults = 0;
        ctxSwitches = 0;
        if (OperatingSystem.IsWindows())
        {
            ProcessMemoryCounters c;
            c.Size = (uint)sizeof(ProcessMemoryCounters);
            if (K32GetProcessMemoryInfo(_process, &c, c.Size) != 0)
                pageFaults = c.PageFaultCount;
        }
        else if (OperatingSystem.IsMacOS())
        {
            // struct rusage: two timevals (32 bytes), then 14 longs: maxrss ixrss idrss isrss
            // minflt majflt nswap inblock oublock msgsnd msgrcv nsignals nvcsw nivcsw.
            var buffer = stackalloc long[18];
            if (getrusage(0, buffer) == 0)
            {
                pageFaults = buffer[4 + 4] + buffer[4 + 5];
                ctxSwitches = buffer[4 + 13];
            }
        }
    }

    public static float TimerResolutionMs()
    {
        if (!OperatingSystem.IsWindows()) return 0f;
        uint min, max, current;
        return NtQueryTimerResolution(&min, &max, &current) >= 0 ? current / 10000f : 0f;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        public uint Size;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage,
            QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern int K32GetProcessMemoryInfo(nint process, ProcessMemoryCounters* counters, uint size);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryTimerResolution(uint* minimum, uint* maximum, uint* current);

    [DllImport("/usr/lib/libSystem.B.dylib")]
    private static extern int getrusage(int who, long* usage);
}
