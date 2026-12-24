//
//  A triangle surface in a box tree, for the two questions a garment asks of a body (and a body of
//  a garment): the closest point on it (which triangle, where on it), and which side of it a point
//  is on. The side comes from the normal of the closest feature (the face, or the edge's or
//  corner's faces together), so a point just off an edge or corner is still judged right.
//

using System.Numerics;

namespace MeshConvert.Garment;

public readonly record struct SurfaceHit(int Tri, Vector3 Point, float U, float V, float W, float Distance)
{
    public bool Found => Tri >= 0;
}

public sealed class TriSurface
{
    public readonly Vector3[] P;
    public readonly (int A, int B, int C)[] Tris;
    public readonly Vector3[] FaceNormal;
    private readonly Vector3[] _vertexNormal;
    private readonly Dictionary<(int, int), int> _edgeIndex;        // each edge's slot in _edgeNormal (shared by a moved copy)
    private readonly Vector3[] _edgeNormal;
    private readonly int[] _order;
    private readonly List<(Vector3 Lo, Vector3 Hi, int Left, int Right, int Start, int Count)> _nodes = [];

    public TriSurface(Vector3[] positions, (int A, int B, int C)[] tris)
    {
        P = positions;
        Tris = tris;
        FaceNormal = new Vector3[tris.Length];
        _vertexNormal = new Vector3[positions.Length];
        _edgeIndex = [];
        foreach (var (a, b, c) in tris)
            foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
                _edgeIndex.TryAdd(i < j ? (i, j) : (j, i), _edgeIndex.Count);
        _edgeNormal = new Vector3[_edgeIndex.Count];
        Normals();
        _order = new int[tris.Length];
        for (var i = 0; i < _order.Length; i++) _order[i] = i;
        if (tris.Length == 0) return;
        var centres = new Vector3[tris.Length];
        for (var t = 0; t < tris.Length; t++) centres[t] = (P[tris[t].A] + P[tris[t].B] + P[tris[t].C]) / 3f;
        Build(0, tris.Length, centres);
    }

    // The same surface with its vertices moved (a pose): the tree's shape kept and its boxes
    // fitted again, the normals the moved surface's own. Closest, Signed, NormalAt and OnRim answer
    // as a surface built at `positions` would; Segment finds a crossing whenever that one would.
    public TriSurface Moved(Vector3[] positions) => new(this, positions);

    private TriSurface(TriSurface rest, Vector3[] positions)
    {
        P = positions;
        Tris = rest.Tris;
        FaceNormal = new Vector3[Tris.Length];
        _vertexNormal = new Vector3[positions.Length];
        _edgeIndex = rest._edgeIndex;
        _edgeNormal = new Vector3[rest._edgeNormal.Length];
        _counts = rest._edgeCount;
        Normals();
        _order = rest._order;
        _nodes = [.. rest._nodes];
        // Nodes come before their children: fit from the last back.
        for (var k = _nodes.Count - 1; k >= 0; k--)
        {
            var (_, _, left, right, start, count) = _nodes[k];
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            if (left >= 0)
            {
                lo = Vector3.Min(_nodes[left].Lo, _nodes[right].Lo);
                hi = Vector3.Max(_nodes[left].Hi, _nodes[right].Hi);
            }
            else
                for (var i = start; i < start + count; i++)
                {
                    var (a, b, c) = Tris[_order[i]];
                    lo = Vector3.Min(lo, Vector3.Min(P[a], Vector3.Min(P[b], P[c])));
                    hi = Vector3.Max(hi, Vector3.Max(P[a], Vector3.Max(P[b], P[c])));
                }
            _nodes[k] = (lo, hi, left, right, start, count);
        }
    }

    private void Normals()
    {
        var tris = Tris;
        for (var t = 0; t < tris.Length; t++)
        {
            var (a, b, c) = tris[t];
            var n = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
            FaceNormal[t] = n.LengthSquared() > 1e-24f ? Vector3.Normalize(n) : Vector3.Zero;
            _vertexNormal[a] += FaceNormal[t] * Angle(P[b] - P[a], P[c] - P[a]);
            _vertexNormal[b] += FaceNormal[t] * Angle(P[c] - P[b], P[a] - P[b]);
            _vertexNormal[c] += FaceNormal[t] * Angle(P[a] - P[c], P[b] - P[c]);
            Edge(a, b, FaceNormal[t]);
            Edge(b, c, FaceNormal[t]);
            Edge(c, a, FaceNormal[t]);
        }
    }

    private static float Angle(Vector3 u, Vector3 v)
    {
        var l = u.Length() * v.Length();
        return l < 1e-20f ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(u, v) / l, -1f, 1f));
    }

    private void Edge(int a, int b, Vector3 n)
    {
        _edgeNormal[_edgeIndex[a < b ? (a, b) : (b, a)]] += n;
    }

    private int Build(int start, int count, Vector3[] centres)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var i = start; i < start + count; i++)
        {
            var (a, b, c) = Tris[_order[i]];
            lo = Vector3.Min(lo, Vector3.Min(P[a], Vector3.Min(P[b], P[c])));
            hi = Vector3.Max(hi, Vector3.Max(P[a], Vector3.Max(P[b], P[c])));
        }
        var node = _nodes.Count;
        _nodes.Add((lo, hi, -1, -1, start, count));
        if (count <= 6) return node;
        var size = hi - lo;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((x, y) =>
        {
            var c = centres[x][axis].CompareTo(centres[y][axis]);
            return c != 0 ? c : x.CompareTo(y);
        }));
        var half = count / 2;
        var left = Build(start, half, centres);
        var right = Build(start + half, count - half, centres);
        _nodes[node] = (lo, hi, left, right, start, 0);
        return node;
    }

    private static float BoxDistance2(Vector3 lo, Vector3 hi, Vector3 p)
    {
        var d = Vector3.Max(Vector3.Max(lo - p, p - hi), Vector3.Zero);
        return d.LengthSquared();
    }

    // The closest point of triangle abc to p, as weights on a, b, c.
    public static (float U, float V, float W) ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return (1, 0, 0);
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return (0, 1, 0);
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            var t = d1 / (d1 - d3);
            return (1 - t, t, 0);
        }
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return (0, 0, 1);
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            var t = d2 / (d2 - d6);
            return (1 - t, 0, t);
        }
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            var t = (d4 - d3) / (d4 - d3 + (d5 - d6));
            return (0, 1 - t, t);
        }
        var denom = 1f / (va + vb + vc);
        float v = vb * denom, w = vc * denom;
        return (1 - v - w, v, w);
    }

    // The closest point within `max`; `accept` leaves triangles out (null: every triangle).
    public SurfaceHit Closest(Vector3 p, float max = float.MaxValue, Func<int, bool>? accept = null)
    {
        var best = new SurfaceHit(-1, p, 0, 0, 0, max);
        if (_nodes.Count == 0) return best;
        var best2 = max >= 1e18f ? float.MaxValue : max * max;
        Span<int> stack = stackalloc int[96];
        var top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            var (lo, hi, left, right, start, count) = _nodes[stack[--top]];
            if (BoxDistance2(lo, hi, p) >= best2) continue;
            if (left >= 0)
            {
                var dl = BoxDistance2(_nodes[left].Lo, _nodes[left].Hi, p);
                var dr = BoxDistance2(_nodes[right].Lo, _nodes[right].Hi, p);
                if (dl < dr)
                {
                    stack[top++] = right;
                    stack[top++] = left;
                }
                else
                {
                    stack[top++] = left;
                    stack[top++] = right;
                }
                continue;
            }
            for (var i = start; i < start + count; i++)
            {
                var t = _order[i];
                if (FaceNormal[t] == Vector3.Zero || (accept != null && !accept(t))) continue;
                var (a, b, c) = Tris[t];
                var (u, v, w) = ClosestOnTriangle(p, P[a], P[b], P[c]);
                var q = P[a] * u + P[b] * v + P[c] * w;
                var d2 = (q - p).LengthSquared();
                if (d2 >= best2) continue;
                best2 = d2;
                best = new SurfaceHit(t, q, u, v, w, MathF.Sqrt(d2));
            }
        }
        return best;
    }

    // The first triangle found that the segment a..b goes through (its ends excluded), or -1.
    public int Segment(Vector3 a, Vector3 b, Func<int, bool>? accept = null)
    {
        if (_nodes.Count == 0) return -1;
        var d = b - a;
        var inverse = new Vector3(
            MathF.Abs(d.X) > 1e-12f ? 1f / d.X : float.MaxValue,
            MathF.Abs(d.Y) > 1e-12f ? 1f / d.Y : float.MaxValue,
            MathF.Abs(d.Z) > 1e-12f ? 1f / d.Z : float.MaxValue);
        Span<int> stack = stackalloc int[96];
        var top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            var (lo, hi, left, right, start, count) = _nodes[stack[--top]];
            float t0 = 0, t1 = 1;
            var miss = false;
            for (var k = 0; k < 3 && !miss; k++)
            {
                if (inverse[k] == float.MaxValue)
                {
                    miss = a[k] < lo[k] || a[k] > hi[k];
                    continue;
                }
                var x = (lo[k] - a[k]) * inverse[k];
                var y = (hi[k] - a[k]) * inverse[k];
                if (x > y) (x, y) = (y, x);
                t0 = MathF.Max(t0, x);
                t1 = MathF.Min(t1, y);
                miss = t0 > t1;
            }
            if (miss) continue;
            if (left >= 0)
            {
                stack[top++] = left;
                stack[top++] = right;
                continue;
            }
            for (var i = start; i < start + count; i++)
            {
                var t = _order[i];
                if (FaceNormal[t] == Vector3.Zero || (accept != null && !accept(t))) continue;
                var (ia, ib, ic) = Tris[t];
                Vector3 e1 = P[ib] - P[ia], e2 = P[ic] - P[ia];
                var pv = Vector3.Cross(d, e2);
                var det = Vector3.Dot(e1, pv);
                if (MathF.Abs(det) < 1e-14f) continue;
                var inv = 1f / det;
                var sv = a - P[ia];
                var u = Vector3.Dot(sv, pv) * inv;
                if (u < 0 || u > 1) continue;
                var qv = Vector3.Cross(sv, e1);
                var v = Vector3.Dot(d, qv) * inv;
                if (v < 0 || u + v > 1) continue;
                var at = Vector3.Dot(e2, qv) * inv;
                if (at > 1e-5f && at < 1 - 1e-5f) return t;
            }
        }
        return -1;
    }

    // The outward normal at a hit: its face's, or its edge's or corner's faces' together.
    public Vector3 NormalAt(in SurfaceHit hit)
    {
        if (hit.Tri < 0) return Vector3.Zero;
        const float eps = 1e-5f;
        var (a, b, c) = Tris[hit.Tri];
        var n = FaceNormal[hit.Tri];
        var zero = (hit.U < eps ? 1 : 0) + (hit.V < eps ? 1 : 0) + (hit.W < eps ? 1 : 0);
        if (zero == 2) n = _vertexNormal[hit.U >= eps ? a : hit.V >= eps ? b : c];
        else if (zero == 1)
        {
            var (i, j) = hit.U < eps ? (b, c) : hit.V < eps ? (c, a) : (a, b);
            n = _edgeIndex.TryGetValue(i < j ? (i, j) : (j, i), out var e) ? _edgeNormal[e] : n;
        }
        return n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : FaceNormal[hit.Tri];
    }

    // Is the hit on an edge only one triangle has (the rim of an open surface).
    public bool OnRim(in SurfaceHit hit, float eps = 1e-4f)
    {
        if (hit.Tri < 0) return false;
        var (a, b, c) = Tris[hit.Tri];
        bool Open(int i, int j) => _edgeCount.GetValueOrDefault(i < j ? (i, j) : (j, i)) == 1;
        return (hit.U < eps && Open(b, c)) || (hit.V < eps && Open(c, a)) || (hit.W < eps && Open(a, b));
    }

    private Dictionary<(int, int), int> _edgeCount
    {
        get
        {
            if (_counts != null) return _counts;
            var counts = new Dictionary<(int, int), int>();
            foreach (var (a, b, c) in Tris)
                foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
                {
                    var key = i < j ? (i, j) : (j, i);
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            return _counts = counts;
        }
    }

    private Dictionary<(int, int), int>? _counts;

    // The distance to the surface, negative on the inner side, with the hit it was measured at.
    public float Signed(Vector3 p, out SurfaceHit hit, float max = float.MaxValue, Func<int, bool>? accept = null)
    {
        hit = Closest(p, max, accept);
        if (hit.Tri < 0) return max;
        return Vector3.Dot(p - hit.Point, NormalAt(hit)) >= 0 ? hit.Distance : -hit.Distance;
    }

    // The way out of the surface from p: from the closest point toward p when p is outside, the
    // other way when inside; the surface's own normal when p is on it.
    public Vector3 Outward(Vector3 p, in SurfaceHit hit)
    {
        var n = NormalAt(hit);
        var d = p - hit.Point;
        if (d.LengthSquared() < 1e-12f) return n;
        d = Vector3.Normalize(d);
        return Vector3.Dot(d, n) >= 0 ? d : -d;
    }
}
