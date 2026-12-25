//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

// The part of a move spent inside a convex solid, found slab by slab: the solid is what lies in
// every one of its slabs (an axis, and the range [low, high] it covers along it), and the mover is
// a point, its size already added to the slabs. Each slab the point starts outside of can only be
// entered through the side it starts on, and each one can only be left through the side it moves
// to, so one slab gives at most one time in and one time out. The solid is entered at the last
// time in, and hit when that comes before the first time out.
//
// The times are for a mover that stops Pad short of a surface: in is Pad early, and out is early
// too, by what the caller gives (Pad, or less for a slab thinner than two pads, which would else be
// left before it is entered). So a move that only cuts a solid's corner on its way out misses it:
// what a point went through that way is found by ThinCrossing, and what a box touches by SweepEdge,
// which also says what stops a mover that is in the pads of two sides of an edge. The times
// themselves stay as they are: recorded moves depend on them.
public struct SweepInterval
{
    public const float Pad = 1f / 256f;     // m

    private const float Never = -1f;

    private float _in;
    private float _out;
    private bool _startsOutside;
    private bool _endsOutside;

    public Vector3 Normal;      // of the side entered last; the first slab of equals has it
    public int Slab;            // the caller's number of that slab

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SweepInterval Begin() => new() { _in = Never, _out = 1f };

    // from, to: where the point starts and ends along the axis. False when the move never comes
    // within Pad of the slab: it can't touch the solid.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Cross(in Vector3 axis, float from, float to, float low, float high, float outPad, int slab)
    {
        if (from > high)
        {
            if (!Enter(from - high, to - high, axis, slab)) return false;
            if (to < low) Leave(low - from, low - to, outPad);
        }
        else if (from < low)
        {
            if (!Enter(low - from, low - to, -axis, slab)) return false;
            if (to > high) Leave(from - high, to - high, outPad);
        }
        else if (to > high) Leave(from - high, to - high, outPad);
        else if (to < low) Leave(low - from, low - to, outPad);
        return true;
    }

    // gap, gapAfter: how far in front of the side the point starts (more than 0) and ends.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool Enter(float gap, float gapAfter, in Vector3 normal, int slab)
    {
        _startsOutside = true;
        if (gapAfter >= Pad || gapAfter >= gap) return false;
        var time = gap > Pad ? (gap - Pad) / (gap - gapAfter) : 0f;
        if (time > _in)
        {
            _in = time;
            Normal = normal;
            Slab = slab;
        }
        return true;
    }

    // before, after: the same of the side left by: behind it (0 or less), then in front.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Leave(float before, float after, float outPad)
    {
        _endsOutside = true;
        _out = MathF.Min(_out, (before + outPad) / (before - after));
    }

    // The move starts in the solid: the trace says so, and that it went nowhere if it ends there too.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool StartsInside(ref TraceResult tr, int id, uint contents)
    {
        if (_startsOutside) return false;
        tr.StartSolid = true;
        if (_endsOutside) return true;
        tr.AllSolid = true;
        tr.Fraction = 0f;
        tr.HitId = id;
        tr.Contents = contents;
        return true;
    }

    // When the solid is come to, and whether it is left (early) by then.
    public readonly float In => _in;
    public readonly bool Left => _in >= _out;

    // The solid is hit, sooner than anything the trace has hit yet.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool Shortens(in TraceResult tr) => _in >= 0f && _in < _out && _in < tr.Fraction;

    // Not hit, but it may be by SweepEdge's rules: left early, or as soon as an unsure hit.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool MayTouch(in TraceResult tr) => _in >= 0f && (_in < tr.Fraction || tr.Sure < HitSure.Yes);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Stop(ref TraceResult tr, int id, uint contents)
    {
        tr.Fraction = _in;
        tr.Normal = Normal;
        tr.HitId = id;
        tr.Contents = contents;
        tr.Sure = HitSure.Yes;
    }
}
