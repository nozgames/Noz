//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Where a line without thickness crosses a triangle or a box, with no epsilon and no seams: a line
// through a closed surface always crosses one of its triangles, edges and corners too. The traces
// ask it about what their own padded or rounded tests miss.
//
// A triangle is looked at along the line: its corners are moved so the line starts at the origin,
// then sheared so it runs down one axis, and the line crosses the triangle when the origin of the
// plane that is left lies in it. What is done to a corner depends on the corner and the line alone,
// so triangles that share it see the same point. The points are rounded to float and the edge tests
// done in double, where the product of two floats is exact: each test's sign is exact, the two
// triangles of an edge get opposite signs, and a line right on the edge is in both.
//
// Plain scalar arithmetic, not Vector3's: that may fuse a multiply and an add where the processor
// can, which breaks the symmetry, and a server and its clients must get the same bits.
internal static class ThinCrossing
{
    // The trace, as it stands, ends beyond a crossing at `at` (0..1 along it). atStart: the line
    // starts within the pad of it and is stopped there, maybe as soon as by a later crossing.
    public static bool GoesPast(in TraceResult tr, float at, bool atStart) => at < tr.Fraction || !tr.Hit ||
        (atStart && tr.Sure == HitSure.Touches && at < tr.Touch);

    // at: where the line start + at * delta crosses, more than 0; it can be past the line's end.
    public static bool Triangle(in Vector3 start, in Vector3 delta, in Vector3 v0, in Vector3 v1, in Vector3 v2, out float at)
    {
        at = 0f;
        // The axis the line runs along most, then the other two.
        float ax = MathF.Abs(delta.X), ay = MathF.Abs(delta.Y), az = MathF.Abs(delta.Z);
        var k = ax >= ay && ax >= az ? 0 : ay >= az ? 1 : 2;
        var i = k == 2 ? 0 : k + 1;
        var j = i == 2 ? 0 : i + 1;
        double dk = CollisionMesh.Component(delta, k);
        if (dk == 0.0)
            return false;
        var si = CollisionMesh.Component(delta, i) / dk;
        var sj = CollisionMesh.Component(delta, j) / dk;
        double oi = CollisionMesh.Component(start, i), oj = CollisionMesh.Component(start, j), ok = CollisionMesh.Component(start, k);

        var k0 = CollisionMesh.Component(v0, k) - ok;
        var k1 = CollisionMesh.Component(v1, k) - ok;
        var k2 = CollisionMesh.Component(v2, k) - ok;
        double x0 = (float)(CollisionMesh.Component(v0, i) - oi - si * k0), y0 = (float)(CollisionMesh.Component(v0, j) - oj - sj * k0);
        double x1 = (float)(CollisionMesh.Component(v1, i) - oi - si * k1), y1 = (float)(CollisionMesh.Component(v1, j) - oj - sj * k1);
        double x2 = (float)(CollisionMesh.Component(v2, i) - oi - si * k2), y2 = (float)(CollisionMesh.Component(v2, j) - oj - sj * k2);

        var w0 = x2 * y1 - y2 * x1;
        var w1 = x0 * y2 - y0 * x2;
        var w2 = x1 * y0 - y1 * x0;
        if ((w0 < 0.0 || w1 < 0.0 || w2 < 0.0) && (w0 > 0.0 || w1 > 0.0 || w2 > 0.0))
            return false;
        var sum = w0 + w1 + w2;
        if (sum == 0.0)
            return false;   // seen edge on: the triangles beside it have the line
        // The weights have one sign, so this lies between the corners however thin the triangle.
        at = (float)((w0 * k0 + w1 * k1 + w2 * k2) / (sum * dk));
        return at > 0f;
    }

    // at: where the line from start (outside the box) to end enters the box, 0..1.
    public static bool Box(in Vector3 start, in Vector3 end, in Vector3 min, in Vector3 max, out float at)
    {
        double enter = 0.0, leave = 1.0;
        at = 0f;
        for (var axis = 0; axis < 3; axis++)
        {
            double from = CollisionMesh.Component(start, axis), to = CollisionMesh.Component(end, axis);
            double low = CollisionMesh.Component(min, axis), high = CollisionMesh.Component(max, axis);
            if ((from < low && to < low) || (from > high && to > high))
                return false;
            if (from < low) enter = Math.Max(enter, (low - from) / (to - from));
            else if (from > high) enter = Math.Max(enter, (from - high) / (from - to));
            if (to > high) leave = Math.Min(leave, (high - from) / (to - from));
            else if (to < low) leave = Math.Min(leave, (from - low) / (from - to));
        }
        at = (float)enter;
        return enter <= leave;
    }

    // The normal of the side by which such a line enters the box.
    public static Vector3 BoxSide(in Vector3 start, in Vector3 end, in Vector3 min, in Vector3 max)
    {
        var enter = 0.0;
        var side = Vector3.Zero;
        for (var axis = 0; axis < 3; axis++)
        {
            double from = CollisionMesh.Component(start, axis), to = CollisionMesh.Component(end, axis);
            double low = CollisionMesh.Component(min, axis), high = CollisionMesh.Component(max, axis);
            if (from >= low && from <= high)
                continue;
            var time = from < low ? (low - from) / (to - from) : (from - high) / (from - to);
            if (time <= enter)
                continue;
            enter = time;
            var way = from < low ? -1f : 1f;
            side = new Vector3(axis == 0 ? way : 0f, axis == 1 ? way : 0f, axis == 2 ? way : 0f);
        }
        return side;
    }
}
