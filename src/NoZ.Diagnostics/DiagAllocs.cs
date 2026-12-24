//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  --alloc-check: after a warm-up, reports every frame that allocated managed memory on the main
//  thread, with the phase of the frame it was in (CpuPhase). Report, once the application has run,
//  says PASS or FAIL and sets a failing Environment.ExitCode, which a Main with a result of its own
//  has to return. What is counted, and what is left out: AllocCheck, in the engine. Combine with
//  something that ends the run for automated ones. The `allocs` command has the counts so far.
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

public static unsafe class DiagAllocs
{
    private const int WarmupMs = 5000;
    private const int MaxReports = 10;

    public static bool Enabled { get; private set; }
    public static int FramesChecked { get; private set; }
    public static int FramesAllocating { get; private set; }
    public static long Bytes { get; private set; }

    public static void Init(string[] args)
    {
        if (Array.IndexOf(args, "--alloc-check") >= 0) Enable(true);
    }

    // Counts from zero.
    public static void Enable(bool on)
    {
        Enabled = on;
        FramesChecked = FramesAllocating = 0;
        Bytes = 0;
        AllocCheck.OnFrame = on ? &Frame : null;
    }

    private static void Frame(long bytes, int nowMs)
    {
        if (nowMs < WarmupMs) return;

        FramesChecked++;
        if (bytes <= 0) return;

        FramesAllocating++;
        Bytes += bytes;
        if (FramesAllocating > MaxReports) return;

        // The report allocates (formatting, log sinks) after this frame's sample: count it as
        // tooling work, which the next one subtracts, not as the next frame's allocation.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var where = "";
        for (var i = 0; i < FrameProfiler.PhaseBytes.Length; i++)
            if (FrameProfiler.PhaseBytes[i] != 0) where += $", {FrameProfiler.PhaseBytes[i]} in {(CpuPhase)i}";
        Log.Warning($"alloc-check: frame {Time.FrameCount} allocated {bytes} B{where}");
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    public static void Report()
    {
        if (!Enabled) return;
        if (FramesAllocating == 0)
        {
            Log.Info($"alloc-check: PASS, {FramesChecked} frames, 0 B allocated");
            return;
        }
        Log.Error($"alloc-check: FAIL, {FramesAllocating} of {FramesChecked} frames allocated {Bytes} B");
        Environment.ExitCode = 1;
    }

    internal static JsonObject Json() => new()
    {
        ["on"] = Enabled, ["frames"] = FramesChecked, ["allocating"] = FramesAllocating, ["bytes"] = Bytes,
    };
}
