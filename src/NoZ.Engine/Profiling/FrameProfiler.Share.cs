//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What other programs drew meanwhile. GpuMs is the time from a frame's first timestamp to its last:
//  where the card also works for others, their turns are in it. The driver that can (Direct3D 12)
//  reports how long the card ran at all and how long for this program (ReportGpuRunning); a frame carries
//  what that was over the last second or two.
//

namespace NoZ;

public static partial class FrameProfiler
{
    // Over this share of the card's working time for others, its times say little of the game's own.
    public const float SharedFrom = 0.1f;

    // Someone reads the times: the driver watches the card's other users. Never on by itself; it stays on.
    public static bool WatchGpuShare { get; set; }

    // The card's running time comes up to date when its work changes hands or it rests, and once a second
    // where neither happens: it is measured from one such moment to another, a second apart or more.
    internal const long ShareWindowMs = 1000;

    private static volatile float _gpuOwnMs = -1f, _gpuOthers = -1f;
    private static long _shareFrame, _shareMs, _ownBefore, _allBefore, _allLast = -1;

    // Any one thread, often (every 50 ms): running times since whenever, in 100 ns, only what they grew by counts.
    public static void ReportGpuRunning(long own, long all) => ReportGpuRunning(own, all, Volatile.Read(ref _frame), Environment.TickCount64);

    internal static void ReportGpuRunning(long own, long all, long frame, long ms)
    {
        var (last, grew) = (_allLast, all != _allLast);
        _allLast = all;
        if (last < 0) return;
        if (_shareFrame == 0)
        {
            if (grew) (_shareFrame, _shareMs, _ownBefore, _allBefore) = (frame, ms, own, all);
            return;
        }
        var (ownGrew, allGrew, frames, passed) = (own - _ownBefore, all - _allBefore, frame - _shareFrame, ms - _shareMs);
        if (ownGrew < 0 || allGrew < 0 || frames < 0)
        {
            ReportNoGpuRunning();
            return;
        }
        if (passed < ShareWindowMs || frames == 0 || !grew && passed < 3 * ShareWindowMs) return;
        (_shareFrame, _shareMs, _ownBefore, _allBefore) = (frame, ms, own, all);
        // They come up to date unevenly, and one update can hold more than the time between two: no more than that ran.
        var real = Math.Min(1f, passed * 10000f / Math.Max(allGrew, 1));
        _gpuOwnMs = ownGrew * real / 10000f / frames;
        // The two are read one after the other: a little more of its own than of all is none for others.
        _gpuOthers = allGrew > 0 ? Math.Clamp((allGrew - ownGrew) / (float)allGrew, 0f, 1f) : 0f;
    }

    internal static (float OwnMs, float Others) GpuShare => (_gpuOwnMs, _gpuOthers);

    // Not known (any more): what is reported next begins anew.
    public static void ReportNoGpuRunning()
    {
        _gpuOwnMs = _gpuOthers = -1f;
        (_shareFrame, _allLast) = (0, -1);
    }

    // The verdict, with the share of others where it counts.
    public static string VerdictText(in FrameSummary s)
    {
        var name = VerdictName(s.Verdict);
        if (s.Verdict == FrameVerdict.CpuMain) name += ": " + ComponentName(s.MainPhase);
        return s.GpuOthers >= SharedFrom
            ? FormattableString.Invariant($"{name}; other programs had {s.GpuOthers * 100f:0} % of the GPU's work, the game's own is {s.GpuOwnMs:0.00} ms a frame")
            : name;
    }
}
