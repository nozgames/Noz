//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// How sure a hit is. Not at all at a solid's edge: Edge, by another plane than the triangle's own;
// EdgeFace, by its own; Touches, when the move would really touch it (TraceResult.Touch says when).
internal enum HitSure : byte { Edge, EdgeFace, Touches, Yes }

// A hit at a solid's edge. The pad blurs an edge both ways (SweepInterval): it is come to early and
// left early. A mover that rests before a wall of two solids is within the pad of the hidden side of
// the second as soon as it comes near the seam, and would be stopped by a side it stays in front of
// all the time. And a box turned to the wall, or a point, is out of the first solid by then, though it
// still touches it. So what is hit near an edge is asked again, slab by slab, without the pad:
//   - a mover that stays in front of another side for the whole move isn't stopped;
//   - a solid that was left early but is touched is hit;
//   - what is touched is touched by the side the mover comes to last;
//   - a hit is unsure when the mover is still in front of another side where it is stopped. The surest
//     of the hits it has there gives the normal and the shape, whichever is found first.
// The trace ends at the padded time of the first of them.
internal ref struct SweepEdge
{
    // What rounding can do to a mover at rest a pad before a side, far from the origin too.
    public const float Slack = SweepInterval.Pad / 16f;

    private readonly Vector3 _side;     // that stops the mover, _at along the move
    private readonly float _at;
    private readonly bool _left;
    private float _in, _out;            // when the move is in all slabs, and out of one
    private Vector3 _last;              // the side it touches last on its way in
    private bool _clear, _edge;

    public SweepEdge(in SweepInterval sweep)
    {
        this = default;
        _side = sweep.Normal;
        _at = sweep.In;
        _left = sweep.Left;
        _in = -1f;
        _out = float.MaxValue;
    }

    // A flat box is in a face and out of it at once.
    private readonly bool Touches => _in <= _out + 1e-6f && _in <= 1f;

    // One slab, as in SweepInterval.Cross. False when nothing is hit, whatever the others say.
    public bool Cross(in Vector3 axis, float from, float to, float low, float high)
    {
        if (from > high)
        {
            Enter(from - high, to - high, axis);
            if (to < low) _out = MathF.Min(_out, (from - low) / (from - to));
        }
        else if (from < low)
        {
            Enter(low - from, low - to, -axis);
            if (to > high) _out = MathF.Min(_out, (high - from) / (to - from));
        }
        else if (to > high) _out = MathF.Min(_out, (high - from) / (to - from));
        else if (to < low) _out = MathF.Min(_out, (from - low) / (from - to));
        return !_clear && (!_left || Touches);
    }

    private void Enter(float gap, float gapAfter, in Vector3 normal)
    {
        var closing = gap - gapAfter;
        var time = gap / closing;
        if (time > _in)
        {
            _in = time;
            _last = normal;
        }
        // One side can come as several slabs: a triangle's face, a box axis, an edge's.
        if (Vector3.Dot(normal, _side) > 0.9999f)
            return;
        _clear |= gapAfter > 0f;
        _edge |= gap - _at * closing > 0f;
    }

    // After every slab said true. thin: a line; what it crosses at the start is ThinCrossing's. True
    // when the trace is shorter for it.
    public readonly bool Stop(ref TraceResult tr, in Vector3 delta, bool thin, bool ownFace, int id, uint contents)
    {
        if (thin && _edge)
            return false;
        var sure = !_edge ? HitSure.Yes : Touches ? HitSure.Touches : ownFace ? HitSure.EdgeFace : HitSure.Edge;
        var normal = sure == HitSure.Touches ? _last : _side;
        var shorter = _at < tr.Fraction;
        if (shorter
            ? sure >= tr.Sure || !tr.Hit || tr.Fraction - Early(tr.Normal, delta) > _at
            : (sure > tr.Sure || (sure == HitSure.Touches && tr.Sure == sure && _in < tr.Touch)))
        {
            tr.Normal = normal;
            tr.HitId = id;
            tr.Contents = contents;
            tr.Sure = sure;
            tr.Touch = _in;
        }
        if (shorter)
            tr.Fraction = _at;
        return shorter;
    }

    // As soon as the hit the trace has, but for rounding.
    public static bool AsSoon(in TraceResult tr, in SweepInterval sweep, in Vector3 delta) => tr.Hit && sweep.In - Early(sweep.Normal, delta) <= tr.Fraction;

    // How much sooner rounding can have a mover meet a side.
    private static float Early(in Vector3 normal, in Vector3 delta) => Slack / MathF.Max(-Vector3.Dot(normal, delta), 1e-12f);
}
