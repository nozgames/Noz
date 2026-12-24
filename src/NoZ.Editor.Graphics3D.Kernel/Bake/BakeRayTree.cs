//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Rays against a whole level's triangles for the light bake: a binned-SAH tree collapsed to
//  eight children a node, boxes and triangles tested eight at a time (Vector256). A bake casts
//  a billion rays, several times what MeshRayTree would carry in the same time.
//
//  Read-only after building, any number of threads. The same triangles give the same tree and
//  the same hits on any machine: no fused multiply-add and no reciprocal estimates (Vector256's
//  plain operations are IEEE, emulated where the hardware has no AVX).
//
//  Triangle numbers are the caller's (the order given). A hit is `front` when the triangle's
//  corners are counter-clockwise seen from the origin; a back face first means the ray started
//  inside something closed.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NoZ.Editor.Graphics3D;

public struct BakeHit
{
    public float Distance;
    public int Triangle;
    public float U, V;          // barycentric weights of the second and third corner
    public bool Front;
}

public sealed unsafe class BakeRayTree : IDisposable
{
    private const int Width = 8;
    private const int Bins = 16;
    private const int StackSize = 256;

    // Eight children: their boxes, then each child's node number (Count 0), or its first packet
    // and triangle count (a leaf; Count -1: no child).
    private struct Node
    {
        public fixed float MinX[8], MinY[8], MinZ[8], MaxX[8], MaxY[8], MaxZ[8];
        public fixed int Child[8];
        public fixed int Count[8];
    }

    // Eight triangles: a corner, two edges, the caller's numbers (-1: an empty lane).
    private struct Packet
    {
        public fixed float Ax[8], Ay[8], Az[8], Ux[8], Uy[8], Uz[8], Vx[8], Vy[8], Vz[8];
        public fixed int Id[8];
    }

    private struct Build
    {
        public Vector3 Min, Max;
        public int Left, Right;     // interior: the children
        public int Start, Count;    // leaf: triangles
    }

    private Node* _nodes;
    private Packet* _packets;
    private int _nodeCount, _packetCount;

    public int TriangleCount { get; }
    public int NodeCount => _nodeCount;

    // corners: three positions a triangle.
    public BakeRayTree(ReadOnlySpan<Vector3> corners)
    {
        var count = corners.Length / 3;
        TriangleCount = count;
        if (count == 0) return;
        var order = new int[count];
        var min = new Vector3[count];
        var max = new Vector3[count];
        for (var i = 0; i < count; i++)
        {
            order[i] = i;
            min[i] = Vector3.Min(corners[i * 3], Vector3.Min(corners[i * 3 + 1], corners[i * 3 + 2]));
            max[i] = Vector3.Max(corners[i * 3], Vector3.Max(corners[i * 3 + 1], corners[i * 3 + 2]));
        }
        var tree = new List<Build>(count);
        Split(tree, order, min, max, 0, count);
        _nodes = (Node*)NativeMemory.AlignedAlloc((nuint)(tree.Count * sizeof(Node)), 64);
        _packets = (Packet*)NativeMemory.AlignedAlloc((nuint)((count + 1) * sizeof(Packet)), 64);
        Collapse(tree, 0, order, corners);
        _packets = (Packet*)NativeMemory.AlignedRealloc(_packets, (nuint)(Math.Max(_packetCount, 1) * sizeof(Packet)), 64);
    }

    ~BakeRayTree() => Free();

    public void Dispose()
    {
        Free();
        GC.SuppressFinalize(this);
    }

    private void Free()
    {
        if (_nodes != null) NativeMemory.AlignedFree(_nodes);
        if (_packets != null) NativeMemory.AlignedFree(_packets);
        _nodes = null;
        _packets = null;
    }

    // ---- building ----

    private static float HalfArea(Vector3 min, Vector3 max)
    {
        var d = Vector3.Max(max - min, Vector3.Zero);
        return d.X * d.Y + d.Y * d.Z + d.Z * d.X;
    }

    private static int Split(List<Build> tree, int[] order, Vector3[] min, Vector3[] max, int start, int count)
    {
        var self = tree.Count;
        tree.Add(default);
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        var clo = lo;
        var chi = hi;
        for (var i = start; i < start + count; i++)
        {
            var t = order[i];
            lo = Vector3.Min(lo, min[t]);
            hi = Vector3.Max(hi, max[t]);
            var c = (min[t] + max[t]) * 0.5f;
            clo = Vector3.Min(clo, c);
            chi = Vector3.Max(chi, c);
        }
        var node = new Build { Min = lo, Max = hi, Start = start, Count = count };
        var size = chi - clo;
        if (count <= 2 || MathF.Max(size.X, MathF.Max(size.Y, size.Z)) <= 1e-7f)
        {
            if (count > Width)
            {
                // More triangles at one spot than a packet holds: halved as they come.
                node.Count = 0;
                node.Left = Split(tree, order, min, max, start, count / 2);
                node.Right = Split(tree, order, min, max, start + count / 2, count - count / 2);
            }
            tree[self] = node;
            return self;
        }

        var bestCost = float.MaxValue;
        int bestAxis = -1, bestBin = 0;
        Span<int> binCount = stackalloc int[Bins];
        Span<Vector3> binMin = stackalloc Vector3[Bins];
        Span<Vector3> binMax = stackalloc Vector3[Bins];
        Span<float> rightCost = stackalloc float[Bins];
        for (var axis = 0; axis < 3; axis++)
        {
            var extent = size[axis];
            if (extent <= 1e-7f) continue;
            var scale = Bins / extent;
            binCount.Clear();
            binMin.Fill(new Vector3(float.MaxValue));
            binMax.Fill(new Vector3(float.MinValue));
            for (var i = start; i < start + count; i++)
            {
                var t = order[i];
                var b = Math.Clamp((int)(((min[t][axis] + max[t][axis]) * 0.5f - clo[axis]) * scale), 0, Bins - 1);
                binCount[b]++;
                binMin[b] = Vector3.Min(binMin[b], min[t]);
                binMax[b] = Vector3.Max(binMax[b], max[t]);
            }
            var rlo = new Vector3(float.MaxValue);
            var rhi = new Vector3(float.MinValue);
            var rn = 0;
            for (var b = Bins - 1; b > 0; b--)
            {
                rn += binCount[b];
                rlo = Vector3.Min(rlo, binMin[b]);
                rhi = Vector3.Max(rhi, binMax[b]);
                rightCost[b] = rn == 0 ? float.MaxValue : HalfArea(rlo, rhi) * rn;
            }
            var llo = new Vector3(float.MaxValue);
            var lhi = new Vector3(float.MinValue);
            var ln = 0;
            for (var b = 0; b < Bins - 1; b++)
            {
                ln += binCount[b];
                llo = Vector3.Min(llo, binMin[b]);
                lhi = Vector3.Max(lhi, binMax[b]);
                if (ln == 0 || ln == count) continue;
                var cost = HalfArea(llo, lhi) * ln + rightCost[b + 1];
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestAxis = axis;
                    bestBin = b;
                }
            }
        }
        // A leaf when splitting costs more than testing them together.
        if (count <= Width && (bestAxis < 0 || bestCost + HalfArea(lo, hi) * 2f >= HalfArea(lo, hi) * count))
        {
            tree[self] = node;
            return self;
        }
        int middle;
        if (bestAxis < 0)
            middle = start + count / 2;
        else
        {
            var scale = Bins / size[bestAxis];
            middle = start;
            // Stable, so the order never depends on anything but the input.
            var right = new List<int>(count);
            for (var i = start; i < start + count; i++)
            {
                var t = order[i];
                var b = Math.Clamp((int)(((min[t][bestAxis] + max[t][bestAxis]) * 0.5f - clo[bestAxis]) * scale), 0, Bins - 1);
                if (b <= bestBin) order[middle++] = t;
                else right.Add(t);
            }
            right.CopyTo(order, middle);
        }
        node.Count = 0;
        node.Left = Split(tree, order, min, max, start, middle - start);
        node.Right = Split(tree, order, min, max, middle, start + count - middle);
        tree[self] = node;
        return self;
    }

    private int Collapse(List<Build> tree, int root, int[] order, ReadOnlySpan<Vector3> corners)
    {
        var self = _nodeCount++;
        Span<int> children = stackalloc int[Width];
        var n = 0;
        if (tree[root].Count > 0) children[n++] = root;
        else
        {
            children[n++] = tree[root].Left;
            children[n++] = tree[root].Right;
            // Open the largest interior child until eight.
            while (n < Width)
            {
                var best = -1;
                var area = 0f;
                for (var i = 0; i < n; i++)
                {
                    var c = tree[children[i]];
                    if (c.Count > 0) continue;
                    var a = HalfArea(c.Min, c.Max);
                    if (best < 0 || a > area) { best = i; area = a; }
                }
                if (best < 0) break;
                var open = tree[children[best]];
                children[best] = open.Left;
                children[n++] = open.Right;
            }
        }
        for (var i = 0; i < Width; i++)
        {
            ref var node = ref _nodes[self];
            if (i >= n)
            {
                node.MinX[i] = node.MinY[i] = node.MinZ[i] = float.PositiveInfinity;
                node.MaxX[i] = node.MaxY[i] = node.MaxZ[i] = float.NegativeInfinity;
                node.Child[i] = 0;
                node.Count[i] = -1;
                continue;
            }
            var c = tree[children[i]];
            node.MinX[i] = c.Min.X; node.MinY[i] = c.Min.Y; node.MinZ[i] = c.Min.Z;
            node.MaxX[i] = c.Max.X; node.MaxY[i] = c.Max.Y; node.MaxZ[i] = c.Max.Z;
            if (c.Count > 0)
            {
                node.Child[i] = AddPacket(order.AsSpan(c.Start, c.Count), corners);
                node.Count[i] = c.Count;
            }
            else
            {
                var child = Collapse(tree, children[i], order, corners);
                _nodes[self].Child[i] = child;
                _nodes[self].Count[i] = 0;
            }
        }
        return self;
    }

    private int AddPacket(ReadOnlySpan<int> triangles, ReadOnlySpan<Vector3> corners)
    {
        ref var p = ref _packets[_packetCount];
        for (var i = 0; i < Width; i++)
        {
            if (i >= triangles.Length)
            {
                p.Ax[i] = p.Ay[i] = p.Az[i] = 0f;
                p.Ux[i] = p.Uy[i] = p.Uz[i] = p.Vx[i] = p.Vy[i] = p.Vz[i] = 0f;
                p.Id[i] = -1;
                continue;
            }
            var t = triangles[i];
            var a = corners[t * 3];
            var u = corners[t * 3 + 1] - a;
            var v = corners[t * 3 + 2] - a;
            p.Ax[i] = a.X; p.Ay[i] = a.Y; p.Az[i] = a.Z;
            p.Ux[i] = u.X; p.Uy[i] = u.Y; p.Uz[i] = u.Z;
            p.Vx[i] = v.X; p.Vy[i] = v.Y; p.Vz[i] = v.Z;
            p.Id[i] = t;
        }
        return _packetCount++;
    }

    // ---- rays ----

    private static float Inverse(float d) => MathF.Abs(d) > 1e-20f ? 1f / d : d < 0f ? -1e20f : 1e20f;

    // The nearest hit nearer than maxDistance.
    public bool Closest(Vector3 origin, Vector3 direction, float maxDistance, out BakeHit hit) =>
        Trace(origin, direction, maxDistance, null, null, false, out hit);

    // Whether anything is nearer than maxDistance.
    public bool Occluded(Vector3 origin, Vector3 direction, float maxDistance) =>
        Trace(origin, direction, maxDistance, null, null, true, out _);

    // The same, going through the triangles whose group `ignore` marks.
    public bool Occluded(Vector3 origin, Vector3 direction, float maxDistance, int[] triangleGroup, bool[] ignore) =>
        Trace(origin, direction, maxDistance, triangleGroup, ignore, true, out _);

    [SkipLocalsInit]
    private bool Trace(Vector3 origin, Vector3 direction, float maxDistance, int[]? group, bool[]? ignore, bool any, out BakeHit hit)
    {
        hit = default;
        hit.Distance = maxDistance;
        hit.Triangle = -1;
        if (_nodes == null) return false;

        var ox = Vector256.Create(origin.X);
        var oy = Vector256.Create(origin.Y);
        var oz = Vector256.Create(origin.Z);
        var dx = Vector256.Create(direction.X);
        var dy = Vector256.Create(direction.Y);
        var dz = Vector256.Create(direction.Z);
        var ix = Vector256.Create(Inverse(direction.X));
        var iy = Vector256.Create(Inverse(direction.Y));
        var iz = Vector256.Create(Inverse(direction.Z));
        var epsilon = Vector256.Create(1e-6f);
        var one = Vector256.Create(1.000001f);
        var zero = Vector256<float>.Zero;

        var stack = stackalloc int[StackSize];      // a node: its number; a packet: ~number
        var entry = stackalloc float[StackSize];
        var near = stackalloc float[8];
        var t8 = stackalloc float[8];
        var u8 = stackalloc float[8];
        var v8 = stackalloc float[8];
        var det8 = stackalloc float[8];
        var sp = 0;
        stack[sp] = 0;
        entry[sp++] = 0f;
        while (sp > 0)
        {
            sp--;
            if (entry[sp] >= hit.Distance) continue;
            var at = stack[sp];
            if (at >= 0)
            {
                var node = _nodes + at;
                var x1 = (Vector256.Load(node->MinX) - ox) * ix;
                var x2 = (Vector256.Load(node->MaxX) - ox) * ix;
                var y1 = (Vector256.Load(node->MinY) - oy) * iy;
                var y2 = (Vector256.Load(node->MaxY) - oy) * iy;
                var z1 = (Vector256.Load(node->MinZ) - oz) * iz;
                var z2 = (Vector256.Load(node->MaxZ) - oz) * iz;
                var enter = Vector256.Max(Vector256.Max(Vector256.Min(x1, x2), Vector256.Min(y1, y2)), Vector256.Max(Vector256.Min(z1, z2), zero));
                var exit = Vector256.Min(Vector256.Min(Vector256.Max(x1, x2), Vector256.Max(y1, y2)), Vector256.Min(Vector256.Max(z1, z2), Vector256.Create(hit.Distance)));
                // A hair of slack, so a ray along a box's face never slips between two nodes.
                var mask = Vector256.LessThanOrEqual(enter, exit * one).ExtractMostSignificantBits();
                if (mask == 0) continue;
                enter.Store(near);
                var first = sp;
                while (mask != 0)
                {
                    var i = BitOperations.TrailingZeroCount(mask);
                    mask &= mask - 1;
                    if (node->Count[i] < 0) continue;
                    var value = node->Count[i] == 0 ? node->Child[i] : ~node->Child[i];
                    // Farthest at the bottom: the nearest is popped first.
                    var e = near[i];
                    var j = sp++;
                    while (j > first && entry[j - 1] < e)
                    {
                        entry[j] = entry[j - 1];
                        stack[j] = stack[j - 1];
                        j--;
                    }
                    entry[j] = e;
                    stack[j] = value;
                }
                continue;
            }

            var p = _packets + ~at;
            var ux = Vector256.Load(p->Ux);
            var uy = Vector256.Load(p->Uy);
            var uz = Vector256.Load(p->Uz);
            var vx = Vector256.Load(p->Vx);
            var vy = Vector256.Load(p->Vy);
            var vz = Vector256.Load(p->Vz);
            var px = dy * vz - dz * vy;
            var py = dz * vx - dx * vz;
            var pz = dx * vy - dy * vx;
            var det = ux * px + uy * py + uz * pz;
            var inv = Vector256<float>.One / det;
            var sx = ox - Vector256.Load(p->Ax);
            var sy = oy - Vector256.Load(p->Ay);
            var sz = oz - Vector256.Load(p->Az);
            var u = (sx * px + sy * py + sz * pz) * inv;
            var qx = sy * uz - sz * uy;
            var qy = sz * ux - sx * uz;
            var qz = sx * uy - sy * ux;
            var v = (dx * qx + dy * qy + dz * qz) * inv;
            var t = (vx * qx + vy * qy + vz * qz) * inv;
            var inside = Vector256.GreaterThanOrEqual(u, -epsilon) & Vector256.GreaterThanOrEqual(v, -epsilon) &
                         Vector256.LessThanOrEqual(u + v, one) & Vector256.GreaterThanOrEqual(t, zero) &
                         Vector256.LessThan(t, Vector256.Create(hit.Distance)) &
                         Vector256.GreaterThan(Vector256.Abs(det), Vector256.Create(1e-20f));
            var bits = inside.ExtractMostSignificantBits();
            if (bits == 0) continue;
            if (any && ignore == null) return true;
            t.Store(t8);
            u.Store(u8);
            v.Store(v8);
            det.Store(det8);
            while (bits != 0)
            {
                var i = BitOperations.TrailingZeroCount(bits);
                bits &= bits - 1;
                var id = p->Id[i];
                if (id < 0) continue;
                if (ignore != null && ignore[group![id]]) continue;
                if (any) return true;
                // Coincident faces: the lowest number, whatever order they are met in.
                if (t8[i] > hit.Distance || (t8[i] == hit.Distance && id > hit.Triangle)) continue;
                hit.Distance = t8[i];
                hit.Triangle = id;
                hit.U = u8[i];
                hit.V = v8[i];
                hit.Front = det8[i] > 0f;
            }
        }
        return hit.Triangle >= 0;
    }
}
