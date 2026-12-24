//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Rays against a mesh's triangles, each tagged with the polygon it came from: an AABB tree
//  (median split on the longest axis of the centroids, at most LeafSize triangles a leaf, flat
//  nodes) over the triangles given, read-only after building. The mesh paint brush asks it
//  whether a vertex is hidden behind the surface and which face is under the cursor
//  (MeshPaint); the knife, auto-merge and a level's shot check use it too. Both faces of a
//  triangle are hit (Moller-Trumbore). In the kernel assembly (optimized in every configuration).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshRayTree
{
    private const int LeafSize = 4;

    private struct Node
    {
        public Vector3 Min;
        public Vector3 Max;
        public int Start;       // leaf: first triangle; interior: first child (the second follows)
        public int Count;       // leaf: triangles; interior: 0
    }

    private readonly Vector3[] _a, _b, _c;
    private readonly int[] _face;
    private readonly Node[] _nodes;
    private int _nodeCount;

    public int TriangleCount => _face.Length;

    // Triangles as corners in positions, three a triangle, and the face each came from.
    public MeshRayTree(IReadOnlyList<Vector3> positions, IReadOnlyList<int> corners, IReadOnlyList<int> faces)
    {
        var count = faces.Count;
        if (corners.Count != count * 3) throw new ArgumentException("three corners a triangle", nameof(corners));
        var order = new int[count];
        var centers = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            order[i] = i;
            centers[i] = (positions[corners[i * 3]] + positions[corners[i * 3 + 1]] + positions[corners[i * 3 + 2]]) / 3f;
        }
        _nodes = new Node[Math.Max(1, 2 * count)];
        if (count > 0) Split(order, centers, new float[count], 0, count, positions, corners, NewNode());
        _a = new Vector3[count];
        _b = new Vector3[count];
        _c = new Vector3[count];
        _face = new int[count];
        for (var i = 0; i < count; i++)
        {
            var t = order[i];
            _a[i] = positions[corners[t * 3]];
            _b[i] = positions[corners[t * 3 + 1]];
            _c[i] = positions[corners[t * 3 + 2]];
            _face[i] = faces[t];
        }
    }

    private int NewNode() => _nodeCount++;

    private void Split(int[] order, Vector3[] centers, float[] keys, int start, int count, IReadOnlyList<Vector3> positions, IReadOnlyList<int> corners, int node)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var cmin = min;
        var cmax = max;
        for (var i = start; i < start + count; i++)
        {
            var t = order[i];
            for (var k = 0; k < 3; k++)
            {
                var p = positions[corners[t * 3 + k]];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            cmin = Vector3.Min(cmin, centers[t]);
            cmax = Vector3.Max(cmax, centers[t]);
        }
        _nodes[node].Min = min;
        _nodes[node].Max = max;
        var size = cmax - cmin;
        if (count <= LeafSize || MathF.Max(size.X, MathF.Max(size.Y, size.Z)) <= 0f)
        {
            _nodes[node].Start = start;
            _nodes[node].Count = count;
            return;
        }
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        // By the centroids along the axis (keys and order sorted together: no comparer calls).
        for (var i = start; i < start + count; i++)
            keys[i] = Axis(centers[order[i]], axis);
        Array.Sort(keys, order, start, count);
        var half = count / 2;
        var left = NewNode();
        var right = NewNode();
        _nodes[node].Start = left;
        _nodes[node].Count = 0;
        Split(order, centers, keys, start, half, positions, corners, left);
        Split(order, centers, keys, start + half, count - half, positions, corners, right);
    }

    private static float Axis(Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    // The nearest hit along origin + t * direction for 0 <= t < maxDistance (t in units of
    // direction): its distance and face, or false.
    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out float distance, out int face) =>
        Raycast(origin, direction, maxDistance, out distance, out face, out _);

    // The same, and whether the hit triangle faces the ray (its corners counter-clockwise seen
    // from the origin, so its normal points back at it): a back face hit means the ray started
    // inside a closed surface or went through an open one from behind.
    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out float distance, out int face, out bool front)
    {
        distance = maxDistance;
        face = -1;
        front = false;
        if (_face.Length == 0) return false;
        var inverse = new Vector3(Inverse(direction.X), Inverse(direction.Y), Inverse(direction.Z));
        // Nearer child first, each with the distance it is entered at: a node entered past the
        // nearest hit so far is skipped when it is popped.
        Span<int> stack = stackalloc int[64];
        Span<float> entry = stackalloc float[64];
        var sp = 0;
        if (!Enters(origin, inverse, _nodes[0].Min, _nodes[0].Max, distance, out var rootEntry)) return false;
        entry[sp] = rootEntry;
        stack[sp++] = 0;
        var hit = -1;
        while (sp > 0)
        {
            sp--;
            if (entry[sp] > distance) continue;
            ref var node = ref _nodes[stack[sp]];
            if (node.Count == 0)
            {
                if (sp + 2 > stack.Length) continue;
                var left = node.Start;
                var right = left + 1;
                var inLeft = Enters(origin, inverse, _nodes[left].Min, _nodes[left].Max, distance, out var leftEntry);
                var inRight = Enters(origin, inverse, _nodes[right].Min, _nodes[right].Max, distance, out var rightEntry);
                if (inLeft && inRight)
                {
                    var (near, far, nearEntry, farEntry) = leftEntry <= rightEntry
                        ? (left, right, leftEntry, rightEntry) : (right, left, rightEntry, leftEntry);
                    entry[sp] = farEntry; stack[sp++] = far;
                    entry[sp] = nearEntry; stack[sp++] = near;
                }
                else if (inLeft) { entry[sp] = leftEntry; stack[sp++] = left; }
                else if (inRight) { entry[sp] = rightEntry; stack[sp++] = right; }
                continue;
            }
            for (var i = node.Start; i < node.Start + node.Count; i++)
            {
                var e1 = _b[i] - _a[i];
                var e2 = _c[i] - _a[i];
                var p = Vector3.Cross(direction, e2);
                var det = Vector3.Dot(e1, p);
                if (MathF.Abs(det) < 1e-24f) continue;
                var invDet = 1f / det;
                var s = origin - _a[i];
                var u = Vector3.Dot(s, p) * invDet;
                if (u < 0f || u > 1f) continue;
                var q = Vector3.Cross(s, e1);
                var v = Vector3.Dot(direction, q) * invDet;
                if (v < 0f || u + v > 1f) continue;
                var t = Vector3.Dot(e2, q) * invDet;
                if (t < 0f || t >= distance) continue;
                distance = t;
                hit = i;
                front = det > 0f;      // det = -dot(direction, (b - a) x (c - a))
            }
        }
        if (hit < 0) return false;
        face = _face[hit];
        return true;
    }

    private static float Inverse(float d) => MathF.Abs(d) > 1e-30f ? 1f / d : (d < 0 ? -1e30f : 1e30f);

    // Slab test: the ray enters the box before limit.
    private static bool Enters(Vector3 origin, Vector3 inverse, Vector3 min, Vector3 max, float limit, out float enter)
    {
        var t1 = (min - origin) * inverse;
        var t2 = (max - origin) * inverse;
        var near = Vector3.Min(t1, t2);
        var far = Vector3.Max(t1, t2);
        enter = MathF.Max(MathF.Max(near.X, near.Y), MathF.Max(near.Z, 0f));
        var exit = MathF.Min(MathF.Min(far.X, far.Y), MathF.Min(far.Z, limit));
        return enter <= exit;
    }
}
