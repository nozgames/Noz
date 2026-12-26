//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// How what happens to somebody is told, each thing once and in its order. An entity has a field for the newest event,
// counted in three bits above its 8, one for its parm, and one Packed for each before it; all of them go in every snapshot
// while they are fresh. So none waits for another, and a lost snapshot takes none with it that the next doesn't have.
// Four in all are enough for a bad line, where that many may come between two snapshots that arrive; three bits count up
// to seven.
public static class NetEvents
{
    public const int EventMask = 0xFF;
    public const int Bits = 11;             // of the newest event's field
    public const int NeverSeen = -1;        // for Since: somebody not seen lately, whatever is fresh is new
    private const int One = 0x100, CountMask = 0x700;

    // The next after `last`, which may be over.
    public static int Next(int last, int ev) => (ev & EventMask) | ((last + One) & CountMask);

    // No longer fresh: only the count stays. The Packed before it are set to 0 with it, or they are told once more.
    public static int Over(int ev) => ev & CountMask;

    public static int Packed(int ev, int parm) => (ev & (EventMask | CountMask)) << 16 | (ushort)parm;
    public static (int Event, int Parm) Unpacked(int packed) => ((packed >> 16) & EventMask, (short)packed);

    // How many are new to one who saw `last` as the newest: at most `kept`, as many as the entity has.
    public static int Since(int last, int now, int kept)
    {
        if (now == last) return 0;
        var n = ((now & CountMask) - (last & CountMask) & CountMask) / One;
        return last == NeverSeen || n == 0 ? kept : Math.Min(n, kept);
    }
}
