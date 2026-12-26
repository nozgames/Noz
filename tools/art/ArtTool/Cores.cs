//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How many cores the running program's loops take (Share): half of those that nobody else uses at the moment, so that one agent alone has his answer
//  sooner and several get along; a few at least, and never more than half of the PC.
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Cores
{
    private const int Least = 6;                        // with the one that asks
    private const int Every = 500;                      // ms

    // all: the PC's. free: those that did nothing, and those this program had itself.
    public static int Of(int all, float free) => Math.Clamp((int)(free / 2f), Math.Min(Least, Math.Max(all / 2, 2)), Math.Max(all / 2, 2));

    public static void Watch()
    {
        var all = Environment.ProcessorCount;
        Share.Helpers = Of(all, 0f) - 1;
        if (!OperatingSystem.IsWindows()) return;
        new Thread(() =>
        {
            var last = Now();
            while (true)
            {
                Thread.Sleep(Every);
                var now = Now();
                var each = (now.Idle + now.Busy - last.Idle - last.Busy) / (float)all;      // of one core
                if (each <= 0f) continue;
                var of = Of(all, (now.Idle - last.Idle + now.Own - last.Own) / each) - 1;
                last = now;
                if (Share.Helpers != of) Share.Helpers = of;
            }
        }) { IsBackground = true, Name = "cores" }.Start();
    }

    // Since the PC began, in ticks, of all cores together.
    private static (long Idle, long Busy, long Own) Now()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return default;
        using var own = Process.GetCurrentProcess();
        // The kernel's has the idle one in it.
        return (idle, kernel + user - idle, own.TotalProcessorTime.Ticks);
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);
}
