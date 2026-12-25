//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace NoZ;

// Swept AABB against a CollisionMesh.
//
// Each triangle grown by the mover's box (their Minkowski sum) is a convex polytope whose
// face normals are among 13 axes: the triangle normal, the 3 box axes and the 9 cross
// products of a triangle edge with a box axis. Each axis gives a slab, and the mover's center
// is swept as a point through them (SweepInterval), as BoxTrace does for boxes. Triangles are
// two-sided and zero-thickness.
//
// Internal edges: a mover resting SurfaceEpsilon in front of a surface made of several
// triangles is within the padding of their other planes too (box-axis planes at the
// triangle's bounds, edge bevels), so a padded hit can come back with one of those normals
// even though the mover never touches the triangle: a ground probe on a triangulated 60
// degree slope would see the flat top of a triangle's bounds (normal +Y, walkable), and a
// mover sliding across a shared edge could stop on it (a "snag"). A hit on any plane other
// than the triangle's own face is therefore dropped when the mover stays strictly in front of
// that face for the whole move: the exact (unpadded) test says the face separates them, so it
// is not a contact. Real edges (ledges, wall ends, convex and concave creases) still clip,
// because there the mover is not in front of that face, and the face itself keeps its
// padding, so movers still stop SurfaceEpsilon short of it.
//
// The same from the other side, and between two solids whose faces are flush: a mover in front of a
// wall is within the padding of the hidden side of the next solid in it, whose own face that side is.
// SweepEdge sorts out what is hit at a triangle's edges.
//
// Thin traces (a point, no box): the padded slabs leave a strip along a triangle's edges where
// they miss it (SweepInterval), and rounding opens a seam in the exact ray tests. So a triangle
// that a thin trace misses is asked again by ThinCrossing, which has no seams, and when the trace
// would end past such a crossing it stops there instead. Every other result is left as it is.
public static unsafe class MeshTrace
{
    private const float Eps = BoxTrace.SurfaceEpsilon;
    private const int StackSize = CollisionMesh.MaxDepth + 8;

    // Direction of the inside/outside ray for closed meshes; skewed so it rarely runs exactly
    // along an edge of axis-aligned geometry.
    private static readonly Vector3 InsideRayDirection = Vector3.Normalize(new Vector3(0.1234f, 1f, 0.0567f));

    private const int Face = 0, Other = 1;      // SweepInterval.Slab: the triangle's own plane, or any other

    // The slab of one axis: the triangle's projection [pmin, pmax] grown by the box's support
    // radius r. s1/s2 are the mover center's projections at start and end.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CheckSlab(ref SweepInterval c, in Vector3 axis, float s1, float s2, float pmin, float pmax, float r, int slab)
    {
        // A triangle's slab can be thinner than the pad (zero for a ray against the face): padded
        // in full both ways it would be left before it is entered, and the trace would go through.
        var outPad = MathF.Min(Eps, (pmax - pmin) * 0.5f + r);
        return c.Cross(axis, s1, s2, pmin - r, pmax + r, outPad, slab);
    }

    // An edge x box-axis axis of a triangle: normalized, with the triangle's extent along it.
    // False when the edge is parallel to the box axis (no separating plane). The fast path's
    // CollisionTriangleData is made by this same code, so both paths see the same numbers.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PrepareAxis(ref Vector3 axis, in CollisionTriangle t, out float pmin, out float pmax)
    {
        pmin = pmax = 0f;
        var lengthSq = axis.LengthSquared();
        if (lengthSq < 1e-12f)
            return false;
        axis *= 1f / MathF.Sqrt(lengthSq);
        var p0 = Vector3.Dot(axis, t.V0);
        var p1 = Vector3.Dot(axis, t.V1);
        var p2 = Vector3.Dot(axis, t.V2);
        pmin = MathF.Min(p0, MathF.Min(p1, p2));
        pmax = MathF.Max(p0, MathF.Max(p1, p2));
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CheckAxis(ref SweepInterval c, Vector3 axis, in CollisionTriangle t, in Vector3 start, in Vector3 end, in Vector3 half)
    {
        if (!PrepareAxis(ref axis, t, out var pmin, out var pmax))
            return true;    // edge parallel to this box axis: no separating plane
        var r = MathF.Abs(axis.X) * half.X + MathF.Abs(axis.Y) * half.Y + MathF.Abs(axis.Z) * half.Z;
        return CheckSlab(ref c, axis, Vector3.Dot(axis, start), Vector3.Dot(axis, end), pmin, pmax, r, Other);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CheckAxis(ref SweepInterval c, in TriangleAxis a, in Vector3 start, in Vector3 end, in Vector3 half)
    {
        var axis = a.Axis;
        var r = MathF.Abs(axis.X) * half.X + MathF.Abs(axis.Y) * half.Y + MathF.Abs(axis.Z) * half.Z;
        return CheckSlab(ref c, axis, Vector3.Dot(axis, start), Vector3.Dot(axis, end), a.Min, a.Max, r, Other);
    }

    // A triangle's CollisionTriangleData (CollisionMesh.Build).
    public static void Prepare(in CollisionTriangle t, out CollisionTriangleData d)
    {
        d = default;
        d.Min = Vector3.Min(t.V0, Vector3.Min(t.V1, t.V2));
        d.Max = Vector3.Max(t.V0, Vector3.Max(t.V1, t.V2));
        d.Plane = Vector3.Dot(t.Normal, t.V0);
        var i = 0;
        PrepareEdge(ref d, ref i, t.V1 - t.V0, t);
        PrepareEdge(ref d, ref i, t.V2 - t.V1, t);
        PrepareEdge(ref d, ref i, t.V0 - t.V2, t);
    }

    private static void PrepareEdge(ref CollisionTriangleData d, ref int i, in Vector3 e, in CollisionTriangle t)
    {
        PrepareOne(ref d, i++, new Vector3(0f, e.Z, -e.Y), t);
        PrepareOne(ref d, i++, new Vector3(-e.Z, 0f, e.X), t);
        PrepareOne(ref d, i++, new Vector3(e.Y, -e.X, 0f), t);
    }

    private static void PrepareOne(ref CollisionTriangleData d, int i, Vector3 axis, in CollisionTriangle t)
    {
        if (!PrepareAxis(ref axis, t, out var pmin, out var pmax))
        {
            d.Parallel |= 1 << i;
            d.Repeats |= 1 << i;
            return;
        }
        d.Axes[i] = new TriangleAxis { Axis = axis, Min = pmin, Max = pmax };
        var same = SameLine(axis, t.Normal) || SameLine(axis, Vector3.UnitX) || SameLine(axis, Vector3.UnitY) || SameLine(axis, Vector3.UnitZ);
        for (var k = 0; k < i && !same; k++)
            same = (d.Parallel & (1 << k)) == 0 && SameLine(axis, d.Axes[k].Axis);
        if (same)
            d.Repeats |= 1 << i;
    }

    private static bool SameLine(in Vector3 a, in Vector3 b) => MathF.Abs(Vector3.Dot(a, b)) > 0.999999f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CheckEdge(ref SweepInterval c, in Vector3 e, in CollisionTriangle t, in Vector3 start, in Vector3 end, in Vector3 half)
    {
        // e x X, e x Y, e x Z.
        return CheckAxis(ref c, new Vector3(0f, e.Z, -e.Y), t, start, end, half) &&
               CheckAxis(ref c, new Vector3(-e.Z, 0f, e.X), t, start, end, half) &&
               CheckAxis(ref c, new Vector3(e.Y, -e.X, 0f), t, start, end, half);
    }

    // Clips the running trace against one triangle. start/end are the mover's box center,
    // half its half extents.
    public static void ClipTriangle(ref TraceResult tr, in CollisionTriangle t, in Vector3 start, in Vector3 end, in Vector3 half, int id, uint contents)
    {
        var c = SweepInterval.Begin();

        // Face slab first, so it wins ties (the surface's normal, not an edge's).
        var n = t.Normal;
        var plane = Vector3.Dot(n, t.V0);
        var rn = MathF.Abs(n.X) * half.X + MathF.Abs(n.Y) * half.Y + MathF.Abs(n.Z) * half.Z;
        var s1 = Vector3.Dot(n, start);
        var s2 = Vector3.Dot(n, end);
        if (!CheckSlab(ref c, n, s1, s2, plane, plane, rn, Face))
            return;

        // Box axes.
        var tmin = Vector3.Min(t.V0, Vector3.Min(t.V1, t.V2));
        var tmax = Vector3.Max(t.V0, Vector3.Max(t.V1, t.V2));
        if (!CheckSlab(ref c, Vector3.UnitX, start.X, end.X, tmin.X, tmax.X, half.X, Other)) return;
        if (!CheckSlab(ref c, Vector3.UnitY, start.Y, end.Y, tmin.Y, tmax.Y, half.Y, Other)) return;
        if (!CheckSlab(ref c, Vector3.UnitZ, start.Z, end.Z, tmin.Z, tmax.Z, half.Z, Other)) return;

        // Edge x box axis.
        if (!CheckEdge(ref c, t.V1 - t.V0, t, start, end, half)) return;
        if (!CheckEdge(ref c, t.V2 - t.V1, t, start, end, half)) return;
        if (!CheckEdge(ref c, t.V0 - t.V2, t, start, end, half)) return;

        if (c.StartsInside(ref tr, id, contents) || !c.MayTouch(tr))
            return;
        Prepare(t, out var d);
        StopAt(ref tr, c, t, d, s1, s2, start, end, half, id, contents);
    }

    // What is left when a move comes to all slabs of a triangle. True when the trace is shorter for it.
    // s1, s2: the mover center's projections on the normal.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool StopAt(ref TraceResult tr, in SweepInterval c, in CollisionTriangle t, in CollisionTriangleData d, float s1, float s2, in Vector3 start, in Vector3 end, in Vector3 half, int id, uint contents)
    {
        var hit = c.Shortens(tr);
        var thin = half == Vector3.Zero;
        if (!hit && (thin || (c.In >= tr.Fraction && !SweepEdge.AsSoon(tr, c, end - start))))
            return false;
        var n = t.Normal;
        if (c.Slab != Face)
        {
            // Internal-edge filter: the mover stays strictly in front of one face of the
            // triangle, so it never touches it; only the epsilon padding made this a hit.
            var rn = MathF.Abs(n.X) * half.X + MathF.Abs(n.Y) * half.Y + MathF.Abs(n.Z) * half.Z;
            var front1 = s1 - (d.Plane + rn);
            var front2 = s2 - (d.Plane + rn);
            var back1 = (d.Plane - rn) - s1;
            var back2 = (d.Plane - rn) - s2;
            if ((front1 > 0f && front2 > 0f) || (back1 > 0f && back2 > 0f))
                return false;
        }
        // Not at an edge: a line that comes from farther off than the pad, or a box over the triangle.
        if (hit && ((thin && c.In > 0f) || (c.Slab == Face && Over(t, s1 < d.Plane, start + (end - start) * c.In, half))))
        {
            c.Stop(ref tr, id, contents);
            return true;
        }
        return StopAtEdge(ref tr, c, t, d, start, end, half, id, contents);
    }

    // The box's corner next to the triangle's plane (or the middle, where a side lies along it) is
    // over the triangle.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Over(in CollisionTriangle t, bool behind, in Vector3 center, in Vector3 half)
    {
        var n = t.Normal;
        var way = behind ? n : -n;
        var p = center + new Vector3(Toward(way.X, half.X), Toward(way.Y, half.Y), Toward(way.Z, half.Z));
        return Vector3.Dot(Vector3.Cross(t.V1 - t.V0, p - t.V0), n) >= 0f &&
            Vector3.Dot(Vector3.Cross(t.V2 - t.V1, p - t.V1), n) >= 0f &&
            Vector3.Dot(Vector3.Cross(t.V0 - t.V2, p - t.V2), n) >= 0f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Toward(float n, float half) => MathF.Abs(n) < 1e-3f ? 0f : MathF.CopySign(half, n);

    // A hit that may be at the triangle's edge, or a triangle left early (SweepEdge). True when the
    // trace is shorter for it.
    private static bool StopAtEdge(ref TraceResult tr, in SweepInterval c, in CollisionTriangle t, in CollisionTriangleData d, in Vector3 start, in Vector3 end, in Vector3 half, int id, uint contents)
    {
        var edge = new SweepEdge(c);
        var n = t.Normal;
        var rn = MathF.Abs(n.X) * half.X + MathF.Abs(n.Y) * half.Y + MathF.Abs(n.Z) * half.Z;
        if (!edge.Cross(n, Vector3.Dot(n, start), Vector3.Dot(n, end), d.Plane - rn, d.Plane + rn) ||
            !edge.Cross(Vector3.UnitX, start.X, end.X, d.Min.X - half.X, d.Max.X + half.X) ||
            !edge.Cross(Vector3.UnitY, start.Y, end.Y, d.Min.Y - half.Y, d.Max.Y + half.Y) ||
            !edge.Cross(Vector3.UnitZ, start.Z, end.Z, d.Min.Z - half.Z, d.Max.Z + half.Z))
            return false;
        for (var left = ~d.Repeats & 0x1FF; left != 0; left &= left - 1)
        {
            ref readonly var a = ref d.Axes[BitOperations.TrailingZeroCount(left)];
            var axis = a.Axis;
            var r = MathF.Abs(axis.X) * half.X + MathF.Abs(axis.Y) * half.Y + MathF.Abs(axis.Z) * half.Z;
            if (!edge.Cross(axis, Vector3.Dot(axis, start), Vector3.Dot(axis, end), a.Min - r, a.Max + r))
                return false;
        }
        return edge.Stop(ref tr, end - start, half == Vector3.Zero, c.Slab == Face, id, contents);
    }

    // Of a point trace that never came within the epsilon of a slab, or moved away from it: it
    // started so close that only rounding may say so. From farther off it is sure.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Near(float from, float min, float max) => from >= min - Eps && from <= max + Eps;

    // ClipTriangle with the triangle's CollisionTriangleData: the same tests in the same order,
    // the per-triangle numbers read instead of worked out. True when it isn't hit but a thin trace
    // (no box) may still cross it (NoteCrossing).
    public static bool ClipTriangle(ref TraceResult tr, in CollisionTriangle t, in CollisionTriangleData d, in Vector3 start, in Vector3 end, in Vector3 half, int id, uint contents)
    {
        var c = SweepInterval.Begin();

        var n = t.Normal;
        var plane = d.Plane;
        var rn = MathF.Abs(n.X) * half.X + MathF.Abs(n.Y) * half.Y + MathF.Abs(n.Z) * half.Z;
        var s1 = Vector3.Dot(n, start);
        var s2 = Vector3.Dot(n, end);
        if (!CheckSlab(ref c, n, s1, s2, plane, plane, rn, Face))
            return Near(s1, plane, plane);

        if (!CheckSlab(ref c, Vector3.UnitX, start.X, end.X, d.Min.X, d.Max.X, half.X, Other)) return Near(start.X, d.Min.X, d.Max.X);
        if (!CheckSlab(ref c, Vector3.UnitY, start.Y, end.Y, d.Min.Y, d.Max.Y, half.Y, Other)) return Near(start.Y, d.Min.Y, d.Max.Y);
        if (!CheckSlab(ref c, Vector3.UnitZ, start.Z, end.Z, d.Min.Z, d.Max.Z, half.Z, Other)) return Near(start.Z, d.Min.Z, d.Max.Z);

        for (var i = 0; i < 9; i++)
            if ((d.Parallel & (1 << i)) == 0 && !CheckAxis(ref c, d.Axes[i], start, end, half))
                return Near(Vector3.Dot(d.Axes[i].Axis, start), d.Axes[i].Min, d.Axes[i].Max);

        if (c.StartsInside(ref tr, id, contents))
            return false;
        return !c.MayTouch(tr) || !StopAt(ref tr, c, t, d, s1, s2, start, end, half, id, contents);
    }

    // A line (no box) against one triangle of a compact mesh (CollisionMesh.BuildCompact): where
    // it crosses the triangle, both faces, pulled back SurfaceEpsilon along the face's normal as
    // the box path pulls back (so it ends where a point trace through ClipTriangle would), but with
    // the triangle's edges exact rather than grown by the epsilon: a line goes through a gap as
    // narrow as it is drawn. Like the face slab, a line ending within the epsilon in front of the
    // face hits it. True when it isn't hit though the line comes to its plane, as ClipTriangle.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ClipTriangleRay(ref TraceResult tr, in CollisionTriangle t, in Vector3 start, in Vector3 end, int id, uint contents)
    {
        var n = t.Normal;
        var plane = Vector3.Dot(n, t.V0);
        var d1 = Vector3.Dot(n, start) - plane;
        var d2 = Vector3.Dot(n, end) - plane;
        if (d1 < 0f)
        {
            // Starts behind: the back face, seen from the start's side.
            d1 = -d1;
            d2 = -d2;
            n = -n;
        }
        if (!(d1 > 0f) || d2 >= Eps || d2 >= d1)
            return d1 <= Eps;     // on the plane, moving away, or never within the epsilon of it
        var fraction = (d1 - Eps) / (d1 - d2);
        if (fraction < 0f) fraction = 0f;
        if (fraction >= tr.Fraction)
            return false;
        var cross = d2 < 0f ? d1 / (d1 - d2) : 1f;
        var p = start + (end - start) * cross;
        var normal = t.Normal;
        if (Vector3.Dot(Vector3.Cross(t.V1 - t.V0, p - t.V0), normal) < -EdgeSlack ||
            Vector3.Dot(Vector3.Cross(t.V2 - t.V1, p - t.V1), normal) < -EdgeSlack ||
            Vector3.Dot(Vector3.Cross(t.V0 - t.V2, p - t.V2), normal) < -EdgeSlack)
            return true;
        tr.Fraction = fraction;
        tr.Normal = n;
        tr.HitId = id;
        tr.Contents = contents;
        tr.Sure = HitSure.Yes;
        return false;
    }

    // ClipTriangleRay's slack at a triangle's edges (an edge length times a distance, m^2): a
    // line along the seam of two triangles hits one of them despite rounding (near the origin;
    // farther out the rounding is larger, and ClipMesh's thin crossings hold the seam).
    private const float EdgeSlack = 1e-7f;

    // The nearest triangle a thin trace crosses though the trace's own test missed it.
    private struct Missed
    {
        public int Triangle;
        public float At;        // where the line crosses it, 0..1; 2: none
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NoteCrossing(ref Missed missed, in CollisionTriangle t, int index, in Vector3 start, in Vector3 end)
    {
        var delta = end - start;
        if (!ThinCrossing.Triangle(start, delta, t.V0, t.V1, t.V2, out var at) || at > 1f || at >= missed.At)
            return;
        // A trace that starts on the surface and leaves it doesn't cross it, whichever side
        // rounding puts its start.
        var plane = Vector3.Dot(t.Normal, t.V0);
        var d1 = Vector3.Dot(t.Normal, start) - plane;
        var d2 = Vector3.Dot(t.Normal, end) - plane;
        var leaves = d1 > 0f ? d2 >= d1 : d1 < 0f ? d2 <= d1 : true;
        if (leaves && at * delta.Length() <= Eps)
            return;
        missed.At = at;
        missed.Triangle = index;
    }

    // Stops the trace at a crossing it would end past, where the face's own slab stops it.
    private static void StopAtMissed(ref TraceResult tr, in Missed missed, in CollisionMesh mesh, in Vector3 start, in Vector3 end, int id, uint contents)
    {
        if (missed.At > 1f)
            return;
        ref var t = ref mesh.Triangles[missed.Triangle];
        var n = t.Normal;
        var plane = Vector3.Dot(n, t.V0);
        var d1 = Vector3.Dot(n, start) - plane;
        var d2 = Vector3.Dot(n, end) - plane;
        if (d2 > d1)
        {
            d1 = -d1;
            d2 = -d2;
            n = -n;
        }
        var fraction = missed.At;
        if (d1 > d2)
            fraction = MathF.Min(fraction, MathF.Max((d1 - Eps) / (d1 - d2), 0f));
        var atStart = d1 <= Eps + SweepEdge.Slack;
        if (!ThinCrossing.GoesPast(tr, missed.At, atStart))
            return;
        tr.Fraction = MathF.Min(fraction, atStart ? tr.Fraction : MathF.BitDecrement(1f));
        tr.Normal = n;
        tr.HitId = id;
        tr.Contents = contents;
        tr.Sure = atStart ? HitSure.Touches : HitSure.Yes;
        tr.Touch = missed.At;
    }

    // Entry parameter of the segment origin + t * delta (t in [0, limit]) into [min, max], or
    // -1 when it misses. inv: Inverse(delta), infinite along an axis the segment doesn't move on. The
    // fourth lane doesn't count.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float SegmentEnter(Vector128<float> origin, Vector128<float> inv, Vector128<float> min, Vector128<float> max, float limit)
    {
        var still = Vector128.Equals(Vector128.Abs(inv), Vector128.Create(float.PositiveInfinity));
        var outside = (Vector128.LessThan(origin, min) | Vector128.GreaterThan(origin, max)) & still;
        if ((outside.ExtractMostSignificantBits() & 7) != 0)
            return -1f;
        var a = (min - origin) * inv;
        var b = (max - origin) * inv;
        var turned = Vector128.GreaterThan(a, b);
        var near = Vector128.AndNot(Vector128.ConditionalSelect(turned, b, a), still);
        var far = Vector128.ConditionalSelect(still, Vector128.Create(limit), Vector128.ConditionalSelect(turned, a, b));
        var t0 = MathF.Max(MathF.Max(0f, near.GetElement(0)), MathF.Max(near.GetElement(1), near.GetElement(2)));
        var t1 = MathF.Min(MathF.Min(limit, far.GetElement(0)), MathF.Min(far.GetElement(1), far.GetElement(2)));
        return t0 > t1 ? -1f : t0;
    }

    private static Vector3 Inverse(in Vector3 d) => new(
        d.X != 0f ? 1f / d.X : float.PositiveInfinity,
        d.Y != 0f ? 1f / d.Y : float.PositiveInfinity,
        d.Z != 0f ? 1f / d.Z : float.PositiveInfinity);

    // Clips the running trace against a whole mesh (BVH walk, nearest child first, pruned by
    // the current fraction). Never allocates.
    // anyHit: stop at the first triangle that shortens the trace (the caller only asks whether
    // anything is hit: the fraction only ever shrinks, so it is under 1 at the end iff it is now).
    public static void ClipMesh(ref TraceResult tr, in TraceQuery q, in CollisionMesh mesh, int id, uint contents, bool anyHit = false)
    {
        if (mesh.NodeCount == 0)
            return;

        var half = (q.Maxs - q.Mins) * 0.5f;
        var center = (q.Maxs + q.Mins) * 0.5f;
        var start = q.Start + center;
        var end = q.End + center;
        var delta = end - start;
        var inv = Inverse(delta);
        var grow = half + new Vector3(Eps * 2f);
        var thin = half == Vector3.Zero && delta != Vector3.Zero;
        // A compact mesh's line traces take the exact ray path.
        var ray = mesh.Data == null && half == Vector3.Zero;
        var missed = new Missed { At = 2f };

        var from = start.AsVector128();
        var inverse = inv.AsVector128();
        var wide = grow.AsVector128();
        var sweepMin = q.SweepMin.AsVector128();
        var sweepMax = q.SweepMax.AsVector128();

        var nodes = mesh.Nodes;
        var stack = stackalloc int[StackSize];
        var sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            ref var node = ref nodes[stack[--sp]];
            var nodeMin = node.Low;
            var nodeMax = node.High;
            if (!BoxTrace.Overlaps(sweepMin, sweepMax, nodeMin, nodeMax))
                continue;
            if (SegmentEnter(from, inverse, nodeMin - wide, nodeMax + wide, tr.Fraction) < 0f)
                continue;

            if (node.IsLeaf)
            {
                var tris = mesh.Triangles + node.Start;
                if (ray)
                {
                    for (var i = 0; i < node.Count; i++)
                    {
                        var asks = ClipTriangleRay(ref tr, tris[i], start, end, id, contents);
                        if (anyHit && tr.Fraction < 1f)
                            return;
                        if (asks && thin)
                            NoteCrossing(ref missed, tris[i], node.Start + i, start, end);
                    }
                    continue;
                }
                if (mesh.Data != null)
                {
                    var data = mesh.Data + node.Start;
                    for (var i = 0; i < node.Count; i++)
                    {
                        ref var d = ref data[i];
                        if (!BoxTrace.Overlaps(sweepMin, sweepMax, d.Low, d.High))
                            continue;
                        var asks = ClipTriangle(ref tr, tris[i], d, start, end, half, id, contents);
                        if (tr.AllSolid || (anyHit && tr.Fraction < 1f))
                            return;
                        if (asks && thin)
                            NoteCrossing(ref missed, tris[i], node.Start + i, start, end);
                    }
                    continue;
                }
                for (var i = 0; i < node.Count; i++)
                {
                    ref var t = ref tris[i];
                    if (!BoxTrace.Overlaps(q.SweepMin, q.SweepMax, Vector3.Min(t.V0, Vector3.Min(t.V1, t.V2)), Vector3.Max(t.V0, Vector3.Max(t.V1, t.V2))))
                        continue;
                    ClipTriangle(ref tr, t, start, end, half, id, contents);
                    if (tr.AllSolid || (anyHit && tr.Fraction < 1f))
                        return;
                }
                continue;
            }

            // Visit the child the sweep enters first first (push it last).
            ref var a = ref nodes[node.Start];
            ref var b = ref nodes[node.Start + 1];
            var ta = SegmentEnter(from, inverse, a.Low - wide, a.High + wide, tr.Fraction);
            var tb = SegmentEnter(from, inverse, b.Low - wide, b.High + wide, tr.Fraction);
            if (ta < 0f && tb < 0f)
                continue;
            if (ta < 0f)
                stack[sp++] = node.Start + 1;
            else if (tb < 0f)
                stack[sp++] = node.Start;
            else if (ta <= tb)
            {
                stack[sp++] = node.Start + 1;
                stack[sp++] = node.Start;
            }
            else
            {
                stack[sp++] = node.Start;
                stack[sp++] = node.Start + 1;
            }
        }
        StopAtMissed(ref tr, missed, mesh, start, end, id, contents);
    }

    // Sweeps a box against one mesh on its own (no CollisionWorld), for tools and tests.
    public static void Trace(out TraceResult tr, in CollisionMesh mesh, in Vector3 start, in Vector3 end, in Vector3 mins, in Vector3 maxs, int id = 0, uint contents = 1)
    {
        var q = new TraceQuery(start, end, mins, maxs, uint.MaxValue);
        tr = BoxTrace.Begin(q);
        if (BoxTrace.Overlaps(q.SweepMin, q.SweepMax, mesh.Min, mesh.Max))
            ClipMesh(ref tr, q, mesh, id, contents);
        BoxTrace.Finish(ref tr, q);
    }

    // Exact (unpadded) nearest ray hit, Moller-Trumbore, both faces. Returns the hit distance
    // along dir (dir need not be unit; distance is in units of dir) and the triangle index.
    // A seam that rounding opens in that test is held by ThinCrossing.
    public static bool Raycast(in CollisionMesh mesh, in Vector3 origin, in Vector3 dir, float maxDistance, out float distance, out int triangle)
    {
        distance = maxDistance;
        triangle = -1;
        if (mesh.NodeCount == 0)
            return false;

        var inv = Inverse(dir);
        var lengthSq = dir.LengthSquared();
        var missed = new Missed { At = float.PositiveInfinity };
        var from = origin.AsVector128();
        var inverse = inv.AsVector128();
        var wide = new Vector3(Eps * 2f).AsVector128();
        var nodes = mesh.Nodes;
        var stack = stackalloc int[StackSize];
        var sp = 0;
        stack[sp++] = 0;
        while (sp > 0)
        {
            ref var node = ref nodes[stack[--sp]];
            if (SegmentEnter(from, inverse, node.Low - wide, node.High + wide, distance) < 0f)
                continue;
            if (!node.IsLeaf)
            {
                stack[sp++] = node.Start + 1;
                stack[sp++] = node.Start;
                continue;
            }
            var inNode = SegmentEnter(from, inverse, node.Low, node.High, distance) >= 0f;
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                ref var t = ref mesh.Triangles[i];
                if (!inNode)
                {
                    // Only rounding can have the line in here.
                    NoteRayCrossing(ref missed, t, i, origin, dir);
                    continue;
                }
                var e1 = t.V1 - t.V0;
                var e2 = t.V2 - t.V0;
                var p = Vector3.Cross(dir, e2);
                var det = Vector3.Dot(e1, p);
                if (MathF.Abs(det) < 1e-20f)
                    continue;
                var invDet = 1f / det;
                var s = origin - t.V0;
                var u = Vector3.Dot(s, p) * invDet;
                if (u < 0f || u > 1f)
                {
                    if (NearMiss(u < 0f ? -u : u - 1f, det, lengthSq, s, e1, e2))
                        NoteRayCrossing(ref missed, t, i, origin, dir);
                    continue;
                }
                var qv = Vector3.Cross(s, e1);
                var v = Vector3.Dot(dir, qv) * invDet;
                if (v < 0f || u + v > 1f)
                {
                    if (NearMiss(v < 0f ? -v : u + v - 1f, det, lengthSq, s, e1, e2))
                        NoteRayCrossing(ref missed, t, i, origin, dir);
                    continue;
                }
                var d = Vector3.Dot(e2, qv) * invDet;
                if (d >= 0f && d < distance)
                {
                    distance = d;
                    triangle = i;
                }
            }
        }
        // Within the epsilon of a hit it is that hit, seen from the other side of an edge.
        if (missed.At < distance && (triangle < 0 || (distance - missed.At) * MathF.Sqrt(lengthSq) > Eps))
        {
            distance = missed.At;
            triangle = missed.Triangle;
        }
        return triangle >= 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void NoteRayCrossing(ref Missed missed, in CollisionTriangle t, int index, in Vector3 origin, in Vector3 dir)
    {
        if (!ThinCrossing.Triangle(origin, dir, t.V0, t.V1, t.V2, out var at) || at >= missed.At)
            return;
        missed.At = at;
        missed.Triangle = index;
    }

    // Whether a miss by `outside` (in the triangle's barycentric units) is within what rounding
    // can do to Raycast's test: a few float steps of the products it is made of.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool NearMiss(float outside, float det, float lengthSq, in Vector3 s, in Vector3 e1, in Vector3 e2)
    {
        var miss = outside * det;
        var e1Sq = e1.LengthSquared();
        return miss * miss <= 1e-11f * lengthSq * (s.LengthSquared() + e1Sq) * (e1Sq + e2.LengthSquared());
    }

    // Inside the volume of a closed mesh. Open meshes have no inside.
    // Casts one ray: hitting the back of a face first means inside; for inverted (inward-facing)
    // meshes a miss means outside the shell, which is the solid side.
    public static bool ContainsPoint(in CollisionMesh mesh, in Vector3 point)
    {
        if (!mesh.IsClosed)
            return false;
        if (point.X < mesh.Min.X || point.Y < mesh.Min.Y || point.Z < mesh.Min.Z ||
            point.X > mesh.Max.X || point.Y > mesh.Max.Y || point.Z > mesh.Max.Z)
            return mesh.IsInverted;

        var dir = InsideRayDirection;
        var reach = (mesh.Max - mesh.Min).Length() * 2f + 1f;
        if (!Raycast(mesh, point, dir, reach, out _, out var triangle))
            return mesh.IsInverted;
        return Vector3.Dot(dir, mesh.Triangles[triangle].Normal) > 0f;
    }

    // True if the box [mins, maxs] at position touches any triangle of the mesh.
    public static bool OverlapsBox(in CollisionMesh mesh, in Vector3 position, in Vector3 mins, in Vector3 maxs)
    {
        Trace(out var tr, mesh, position, position, mins, maxs);
        return tr.StartSolid;
    }
}
