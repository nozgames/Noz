//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal static class MeshDistance
{
    // Squared, from a point to a triangle.
    public static float Squared(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var (ab, ac, ap) = (b - a, c - a, p - a);
        var (d1, d2) = (Vector3.Dot(ab, ap), Vector3.Dot(ac, ap));
        if (d1 <= 0f && d2 <= 0f) return ap.LengthSquared();
        var bp = p - b;
        var (d3, d4) = (Vector3.Dot(ab, bp), Vector3.Dot(ac, bp));
        if (d3 >= 0f && d4 <= d3) return bp.LengthSquared();
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return Vector3.DistanceSquared(p, a + ab * (d1 / (d1 - d3)));
        var cp = p - c;
        var (d5, d6) = (Vector3.Dot(ab, cp), Vector3.Dot(ac, cp));
        if (d6 >= 0f && d5 <= d6) return cp.LengthSquared();
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return Vector3.DistanceSquared(p, a + ac * (d2 / (d2 - d6)));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return Vector3.DistanceSquared(p, b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6))));
        var sum = va + vb + vc;
        return sum <= 0f ? ap.LengthSquared() : Vector3.DistanceSquared(p, a + ab * (vb / sum) + ac * (vc / sum));
    }
}
