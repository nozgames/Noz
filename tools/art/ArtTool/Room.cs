//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much memory the running program holds. Every agent keeps one of its own on the same PC: what was worked out is worth
//  keeping while somebody works with it, and never more than Most. Looked at between calls, a moment after the last, so that no call waits.
//

using System.Diagnostics;
using System.Runtime;

namespace NoZ.Art;

public sealed class Room(Studio studio)
{
    public const long Most = 1536L << 20;
    private const int LeftMeshes = 2;                   // what is being worked on, and what it was before
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(3), Quiet = TimeSpan.FromMinutes(10);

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
        else if (idle > Soon && _seen != last)
        {
            (_seen, _quiet) = (last, false);
            if (Held > Most) Down(Most);
        }
    }

    private static long Held => Process.GetCurrentProcess().PrivateMemorySize64;

    // What nobody asked for the longest goes first, until the program holds no more than this.
    public void Down(long most)
    {
        var before = Held;
        // First what no one holds any more: that alone is often enough.
        Collect();
        while (Held > most && (studio.Models > LeftMeshes || Kept.Bytes > 0))
        {
            studio.Forget(Math.Max(LeftMeshes, studio.Models / 2));
            Kept.Shrink(Kept.Bytes > Kept.Most / 16 ? Kept.Bytes / 2 : 0);
            Collect();
        }
        if (most == 0) { studio.Forget(0); Collect(); }
        Log.Info(FormattableString.Invariant($"memory: {before >> 20} MB, now {Held >> 20}: {GC.GetTotalMemory(false) >> 20} in use, {studio.Models} meshes, {Kept.Bytes >> 20} in the store"));
    }

    private static void Collect()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }
}
