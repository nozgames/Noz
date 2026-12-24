//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Shared by mesh and placed-level inspections. Keep the normal and bounds
// with the triangle so comparing many pairs doesn't keep rebuilding them.
public readonly struct SurfaceTriangle
{
    public readonly Vector3 A, B, C, Normal, Min, Max;

    public SurfaceTriangle(Vector3 a, Vector3 b, Vector3 c)
    {
        A = a;
        B = b;
        C = c;
        var n = Vector3.Cross(b - a, c - a);
        Normal = n.LengthSquared() < 1e-20f ? Vector3.Zero : Vector3.Normalize(n);
        Min = Vector3.Min(a, Vector3.Min(b, c));
        Max = Vector3.Max(a, Vector3.Max(b, c));
    }

    // Same-facing surfaces compete for depth. Opposite faces can be flush
    // by design. A common edge alone contributes no area.
    public float CoplanarArea(in SurfaceTriangle other, float tolerance, out Vector3 center, out float distance)
    {
        center = default;
        distance = 0;
        var gap = Vector3.Max(Min - other.Max, other.Min - Max);
        if (gap.X > tolerance || gap.Y > tolerance || gap.Z > tolerance) return 0;
        if (Vector3.Dot(Normal, other.Normal) < 0.99999f) return 0;
        distance = MathF.Max(PlaneGap(this, other), PlaneGap(other, this));
        return distance > tolerance ? 0 : Clip(this, other, out center);
    }

    private static float PlaneGap(in SurfaceTriangle plane, in SurfaceTriangle f) =>
        Math.Max(Math.Abs(Vector3.Dot(plane.Normal, f.A - plane.A)),
            Math.Max(Math.Abs(Vector3.Dot(plane.Normal, f.B - plane.A)), Math.Abs(Vector3.Dot(plane.Normal, f.C - plane.A))));

    // Sutherland-Hodgman in the first triangle's plane. Identical corners
    // on the boundary are inside. A shared edge alone has zero area.
    private static float Clip(in SurfaceTriangle a, in SurfaceTriangle b, out Vector3 center)
    {
        center = default;
        Span<Vector3> p = stackalloc Vector3[8];
        Span<Vector3> q = stackalloc Vector3[8];
        p[0] = b.A; p[1] = b.B; p[2] = b.C;
        ReadOnlySpan<Vector3> edges = [a.A, a.B, a.C, a.A];
        var n = 3;
        for (var e = 0; e < 3; e++)
        {
            var v = edges[e];
            var inward = Vector3.Cross(a.Normal, edges[e + 1] - v);
            var start = p[n - 1];
            var d0 = Vector3.Dot(inward, start - v);
            var m = 0;
            for (var i = 0; i < n; i++)
            {
                var end = p[i];
                var d1 = Vector3.Dot(inward, end - v);
                if ((d0 < 0) != (d1 < 0)) q[m++] = Vector3.Lerp(start, end, d0 / (d0 - d1));
                if (d1 >= 0) q[m++] = end;
                start = end;
                d0 = d1;
            }
            if (m < 3) return 0;
            n = m;
            var swap = p;
            p = q;
            q = swap;
        }
        var twiceArea = Vector3.Zero;
        for (var i = 0; i < n; i++)
        {
            center += p[i];
            if (i >= 2) twiceArea += Vector3.Cross(p[i - 1] - p[0], p[i] - p[0]);
        }
        center /= n;
        return 0.5f * MathF.Abs(Vector3.Dot(twiceArea, a.Normal));
    }
}
