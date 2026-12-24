//
//  A bounding-volume tree over a triangle mesh for "is anything in the way" rays: the concept
//  projection (--project) asks whether a face's sample point is seen by a view's camera.
//

using System.Numerics;

namespace MeshConvert;

public sealed class RayTree
{
    private readonly Vector3[] _a, _b, _c;
    private readonly List<Node> _nodes = [];
    private readonly int[] _order;

    private struct Node
    {
        public Vector3 Lo, Hi;
        public int Left, Right, Start, Count;
    }

    public RayTree(PolyMesh source)
    {
        // A polygon as its triangles.
        var mesh = source.Triangles ? source : source.Triangulated().Mesh;
        var n = mesh.FaceCount;
        _a = new Vector3[n];
        _b = new Vector3[n];
        _c = new Vector3[n];
        for (var f = 0; f < n; f++)
        {
            _a[f] = mesh.Positions[mesh.V(f, 0)];
            _b[f] = mesh.Positions[mesh.V(f, 1)];
            _c[f] = mesh.Positions[mesh.V(f, 2)];
        }
        _order = Enumerable.Range(0, n).ToArray();
        Build(0, n);
    }

    private int Build(int start, int count)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = start; i < start + count; i++)
        {
            var f = _order[i];
            lo = Vector3.Min(lo, Vector3.Min(_a[f], Vector3.Min(_b[f], _c[f])));
            hi = Vector3.Max(hi, Vector3.Max(_a[f], Vector3.Max(_b[f], _c[f])));
        }
        var index = _nodes.Count;
        _nodes.Add(new Node { Lo = lo, Hi = hi, Left = -1, Right = -1, Start = start, Count = count });
        if (count <= 4) return index;
        var size = hi - lo;
        var axis = size.X > size.Y && size.X > size.Z ? 0 : size.Y > size.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((x, y) =>
            Centre(x, axis).CompareTo(Centre(y, axis))));
        var half = count / 2;
        var left = Build(start, half);
        var right = Build(start + half, count - half);
        var node = _nodes[index];
        node.Left = left;
        node.Right = right;
        _nodes[index] = node;
        return index;
    }

    private float Centre(int f, int axis) => axis switch
    {
        0 => _a[f].X + _b[f].X + _c[f].X,
        1 => _a[f].Y + _b[f].Y + _c[f].Y,
        _ => _a[f].Z + _b[f].Z + _c[f].Z,
    };

    public bool Hits(Vector3 origin, Vector3 direction, float maxDistance)
    {
        var inv = new Vector3(1f / direction.X, 1f / direction.Y, 1f / direction.Z);
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var node = _nodes[stack.Pop()];
            if (!Box(origin, inv, node.Lo, node.Hi, maxDistance)) continue;
            if (node.Left < 0)
            {
                for (var i = node.Start; i < node.Start + node.Count; i++)
                {
                    var f = _order[i];
                    if (Triangle(origin, direction, _a[f], _b[f], _c[f], maxDistance)) return true;
                }
                continue;
            }
            stack.Push(node.Left);
            stack.Push(node.Right);
        }
        return false;
    }

    private static bool Box(Vector3 o, Vector3 inv, Vector3 lo, Vector3 hi, float max)
    {
        var t1 = (lo - o) * inv;
        var t2 = (hi - o) * inv;
        var tmin = Vector3.Min(t1, t2);
        var tmax = Vector3.Max(t1, t2);
        var near = MathF.Max(MathF.Max(tmin.X, tmin.Y), tmin.Z);
        var far = MathF.Min(MathF.Min(tmax.X, tmax.Y), tmax.Z);
        return far >= MathF.Max(near, 0) && near <= max;
    }

    // Möller-Trumbore, both sides.
    private static bool Triangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, float max)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return false;
        var invDet = 1f / det;
        var s = o - a;
        var u = Vector3.Dot(s, p) * invDet;
        if (u < 0 || u > 1) return false;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(d, q) * invDet;
        if (v < 0 || u + v > 1) return false;
        var t = Vector3.Dot(e2, q) * invDet;
        return t > 0 && t <= max;
    }
}
