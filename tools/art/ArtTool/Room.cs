//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much memory the running program holds. Every agent keeps one of its own on the same PC: what was worked out is worth
//  keeping while somebody works with it, and never more than Most. Looked at between calls, a moment after the last, so that no call waits.
//  A long call, and many without a moment between them, stay under Full: what nobody holds any more is let go while they run.
//

using System.Diagnostics;
using System.Runtime;

namespace NoZ.Art;

public sealed class Room(Studio studio)
{
    public const long Most = 1536L << 20;
    private const long Full = 2048L << 20;
    private const int LeftMeshes = 4;                   // what is being worked on, what it was before, and those it is held against
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(3), Quiet = TimeSpan.FromMinutes(10), Rest = TimeSpan.FromSeconds(2);

    private DateTime _seen;                             // the last call after which it was looked at
    private bool _quiet;                                // all that is large is let go

    // last: when the last call ended.
    public void Between(DateTime last)
    {
        var idle = DateTime.UtcNow - last;
        if (idle > Quiet)
        {
            if (!_quiet) Down(0);
            _quiet = true;
        }
        else if (_seen != last && (idle > Soon || Held > Full))
        {
            (_seen, _quiet) = (last, false);
            if (Held > Most) Down(Most);
        }
    }

    private static long Held { get { using var own = Process.GetCurrentProcess(); return own.PrivateMemorySize64; } }

    // While calls run: the collector by itself goes over all of it once a call or less, and by then as much again is dead.
    public static void Watch() => new Thread(() =>
    {
        while (true)
        {
            Thread.Sleep(500);
            if (Held is var before && before <= Full) continue;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            // It is no garbage: then what the store holds goes, what was not asked for the longest first.
            if (Held > Full / 8 * 7) Kept.Shrink(Kept.Bytes / 2);
            Log.Info(FormattableString.Invariant($"memory in a call: {before >> 20} MB, now {Held >> 20}: {GC.GetTotalMemory(false) >> 20} in use of {GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes >> 20} the collector has, {Kept.Bytes >> 20} in the store"));
            Thread.Sleep(Rest);
        }
    }) { IsBackground = true, Name = "room" }.Start();

    // What nobody asked for the longest goes first, until the program holds no more than this.
    public void Down(long most)
    {
        var before = Held;
        // First what no one holds any more: that alone is often enough.
        Collect();
        while (Held > most && (studio.Models > LeftMeshes || Kept.Bytes > 0))
        {
            // Meshes first: one is read again in no time, and holds more than what was worked out of many. Some 700 MB are the program's own, whatever goes.
            if (studio.Models > LeftMeshes) studio.Forget(Math.Max(LeftMeshes, studio.Models / 2));
            else Kept.Shrink(Kept.Bytes > Kept.Most / 16 ? Kept.Bytes / 4 * 3 : 0);
            Collect();
        }
        if (most == 0) { studio.Forget(0); Collect(); }
        Log.Info(FormattableString.Invariant($"memory: {before >> 20} MB, now {Held >> 20}: {GC.GetTotalMemory(false) >> 20} in use of {GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes >> 20} the collector has, {studio.Models} meshes, {Kept.Bytes >> 20} in the store"));
    }

    private static void Collect()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
