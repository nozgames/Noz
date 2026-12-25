//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NoZ;

// One collision triangle in world space. Normal is unit length and follows the winding
// (counter-clockwise front face), with mirrored transforms already corrected.
public struct CollisionTriangle
{
    public Vector3 V0;
    public Vector3 V1;
    public Vector3 V2;
    public Vector3 Normal;
}

// What MeshTrace.ClipTriangle works out of a triangle alone, kept beside it (CollisionMesh.Data)
// so a trace doesn't work it out again: its bounds, its plane, and its nine edge x box-axis
// axes, normalized, with the triangle's extent along each. Computed by the same code the trace
// used (MeshTrace.PrepareAxis), so the numbers are the same bit for bit.
public struct TriangleAxis
{
    public Vector3 Axis;            // unit; zero when the edge is parallel to the box axis (no plane)
    public float Min;
    public float Max;
}

[InlineArray(9)]
public struct TriangleAxes { private TriangleAxis _element; }

public struct CollisionTriangleData
{
    public Vector3 Min;
    public Vector3 Max;
    public float Plane;             // Dot(Normal, V0)
    public int Parallel;            // bit i: edge axis i has no plane (skipped)
    public int Repeats;             // bit i: it has none, or that of the face, a box axis or an edge axis before it
    public TriangleAxes Axes;

    // Min and Max with the number behind them in the fourth lane.
    internal readonly Vector128<float> Low => Unsafe.As<Vector3, Vector128<float>>(ref Unsafe.AsRef(in Min));
    internal readonly Vector128<float> High => Unsafe.As<Vector3, Vector128<float>>(ref Unsafe.AsRef(in Max));
}

// Flat BVH node. Interior nodes (Count == 0) have their children at Start and Start + 1;
// leaves own the triangles [Start, Start + Count) of the mesh's triangle array.
public struct CollisionBvhNode
{
    public Vector3 Min;
    public int Start;
    public Vector3 Max;
    public int Count;

    public readonly bool IsLeaf => Count > 0;

    // Min and Max with the int beside them in the fourth lane.
    internal readonly Vector128<float> Low => Unsafe.As<Vector3, Vector128<float>>(ref Unsafe.AsRef(in Min));
    internal readonly Vector128<float> High => Unsafe.As<Vector3, Vector128<float>>(ref Unsafe.AsRef(in Max));
}

// Static triangle soup for collision: world-space triangles reordered into the leaves of an
// AABB tree (binned SAH), all in NativeMemory. Built once at level load, read-only after.
// Triangles are two-sided and zero-thickness: traces collide with either face.
//
// Owns its memory: Free() releases it. CollisionWorld.AddMesh takes ownership of the meshes
// it builds and frees them on Clear/Shutdown.
public unsafe struct CollisionMesh
{
    public const int MaxLeafTriangles = 4;
    public const int MaxDepth = 48;
    private const int BinCount = 12;

    public CollisionTriangle* Triangles;
    public CollisionTriangleData* Data;     // per triangle, same order (MeshTrace's fast path)
    public int TriangleCount;
    public CollisionBvhNode* Nodes;
    public int NodeCount;
    public int Depth;
    public Vector3 Min;
    public Vector3 Max;

    // Every edge is shared by exactly two triangles with opposite winding: the mesh encloses a
    // volume, so PointContents can tell inside from outside.
    public bool IsClosed;

    // Closed with inward-facing triangles (negative volume), e.g. a room shell seen from inside:
    // the solid is everything outside the shell.
    public bool IsInverted;

    // Built compact (BuildCompact): no per-triangle Data and never closed. Line traces take an
    // exact ray path (MeshTrace.ClipTriangleRay); box sweeps work the triangle out each time.
    public bool IsCompact;

    public readonly bool IsEmpty => TriangleCount == 0;

    public readonly ReadOnlySpan<CollisionTriangle> TriangleSpan => new(Triangles, TriangleCount);
    public readonly ReadOnlySpan<CollisionBvhNode> NodeSpan => new(Nodes, NodeCount);

    public void Free()
    {
        if (Triangles != null)
            NativeMemory.Free(Triangles);
        if (Data != null)
            NativeMemory.Free(Data);
        if (Nodes != null)
            NativeMemory.Free(Nodes);
        this = default;
    }

    public static CollisionMesh Build(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, in Matrix4x4 transform)
    {
        fixed (Vector3* p = positions)
            return Build((byte*)p, sizeof(Vector3), positions.Length, indices, transform);
    }

    // Several pieces merged into one mesh (a level's collision of one kind, Level3D): piece p is
    // the triangles from pieceFirstTriangle[p] (the first is 0) up to the next piece's. Vertices
    // weld within a piece only, so pieces that touch (two walls meeting at a corner) don't share
    // edges: the mesh is closed when every piece is.
    public static CollisionMesh Build(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, in Matrix4x4 transform, ReadOnlySpan<int> pieceFirstTriangle)
    {
        fixed (Vector3* p = positions)
            return Build((byte*)p, sizeof(Vector3), positions.Length, indices, transform, pieceFirstTriangle);
    }

    // Builds from any vertex type whose position is a Vector3 at positionOffset bytes, e.g.
    // the graphics3d MeshVertex3D array and index array the .mesh importer produces.
    public static CollisionMesh Build<TVertex>(ReadOnlySpan<TVertex> vertices, ReadOnlySpan<uint> indices, in Matrix4x4 transform, int positionOffset = 0)
        where TVertex : unmanaged
    {
        if (positionOffset < 0 || positionOffset + sizeof(Vector3) > sizeof(TVertex))
            throw new ArgumentOutOfRangeException(nameof(positionOffset));
        fixed (TVertex* p = vertices)
            return Build((byte*)p + positionOffset, sizeof(TVertex), vertices.Length, indices, transform);
    }

    // A mesh for line traces against a lot of triangles (a level's drawn surfaces): triangles and
    // BVH only, about 80 bytes a triangle instead of 300, no inside (IsClosed false).
    public static CollisionMesh BuildCompact(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, in Matrix4x4 transform)
    {
        fixed (Vector3* p = positions)
            return Build((byte*)p, sizeof(Vector3), positions.Length, indices, transform, default, compact: true);
    }

    // Bytes the mesh holds in NativeMemory.
    public readonly long MemoryBytes =>
        (long)TriangleCount * sizeof(CollisionTriangle) + (Data != null ? (long)TriangleCount * sizeof(CollisionTriangleData) : 0) +
        (long)NodeCount * sizeof(CollisionBvhNode);

    public static CollisionMesh Build(byte* positions, int stride, int vertexCount, ReadOnlySpan<uint> indices, in Matrix4x4 transform,
        ReadOnlySpan<int> pieceFirstTriangle = default, bool compact = false)
    {
        if (indices.Length % 3 != 0)
            throw new ArgumentException("Index count must be a multiple of 3.", nameof(indices));
        for (var i = 0; i < indices.Length; i++)
            if (indices[i] >= (uint)vertexCount)
                throw new ArgumentException($"Index {indices[i]} is outside the vertex array.", nameof(indices));

        var mesh = default(CollisionMesh);
        var maxTriangles = indices.Length / 3;
        if (maxTriangles == 0)
            return mesh;

        // A mirroring transform flips the winding; swap two corners so normals stay outward.
        var mirrored = Determinant3x3(transform) < 0f;

        // Weld by exact world position so split vertices (UV seams, hard normals) share edges;
        // with pieces, within each piece only (a vertex is its first triangle's piece's).
        int[]? pieceOf = null;
        if (pieceFirstTriangle.Length > 1)
        {
            pieceOf = new int[vertexCount];
            Array.Fill(pieceOf, -1);
            for (var piece = 0; piece < pieceFirstTriangle.Length; piece++)
            {
                var end = piece + 1 < pieceFirstTriangle.Length ? pieceFirstTriangle[piece + 1] : maxTriangles;
                for (var t = Math.Max(0, pieceFirstTriangle[piece]); t < Math.Min(end, maxTriangles); t++)
                    for (var k = 0; k < 3; k++)
                        if (pieceOf[indices[t * 3 + k]] < 0) pieceOf[indices[t * 3 + k]] = piece;
            }
        }
        var weld = new Dictionary<(int, Vector3), int>(vertexCount);
        var welded = new int[vertexCount];
        var world = new Vector3[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var p = Vector3.Transform(Unsafe.ReadUnaligned<Vector3>(positions + (long)i * stride), transform);
            world[i] = p;
            var key = (pieceOf != null ? pieceOf[i] : 0, p);
            if (!weld.TryGetValue(key, out var id))
            {
                id = weld.Count;
                weld.Add(key, id);
            }
            welded[i] = id;
        }

        var triangles = (CollisionTriangle*)NativeMemory.Alloc((nuint)maxTriangles, (nuint)sizeof(CollisionTriangle));
        var corners = new int[maxTriangles * 3];
        var count = 0;
        var volume = 0.0;
        for (var t = 0; t < maxTriangles; t++)
        {
            var i0 = (int)indices[t * 3];
            var i1 = (int)indices[t * 3 + (mirrored ? 2 : 1)];
            var i2 = (int)indices[t * 3 + (mirrored ? 1 : 2)];
            int w0 = welded[i0], w1 = welded[i1], w2 = welded[i2];
            if (w0 == w1 || w1 == w2 || w2 == w0)
                continue;

            var a = world[i0];
            var b = world[i1];
            var c = world[i2];
            var n = Vector3.Cross(b - a, c - a);
            var length = n.Length();
            if (!(length > 1e-12f))
                continue;   // degenerate (zero area or NaN)

            triangles[count] = new CollisionTriangle { V0 = a, V1 = b, V2 = c, Normal = n / length };
            corners[count * 3] = w0;
            corners[count * 3 + 1] = w1;
            corners[count * 3 + 2] = w2;
            volume += Vector3.Dot(a, Vector3.Cross(b, c));
            count++;
        }

        if (count == 0)
        {
            NativeMemory.Free(triangles);
            return mesh;
        }

        mesh.TriangleCount = count;
        mesh.IsCompact = compact;
        mesh.IsClosed = !compact && IsClosedManifold(corners, count);
        mesh.IsInverted = mesh.IsClosed && volume < 0.0;
        BuildBvh(ref mesh, triangles, prepare: !compact);
        NativeMemory.Free(triangles);
        mesh.Min = mesh.Nodes[0].Min;
        mesh.Max = mesh.Nodes[0].Max;
        return mesh;
    }

    private static float Determinant3x3(in Matrix4x4 m) =>
        m.M11 * (m.M22 * m.M33 - m.M23 * m.M32) -
        m.M12 * (m.M21 * m.M33 - m.M23 * m.M31) +
        m.M13 * (m.M21 * m.M32 - m.M22 * m.M31);

    // Closed (watertight, consistently wound): each directed edge appears exactly once and its
    // reverse appears exactly once.
    private static bool IsClosedManifold(int[] corners, int count)
    {
        var edges = new HashSet<(int, int)>(count * 3);
        for (var t = 0; t < count; t++)
        for (var e = 0; e < 3; e++)
        {
            if (!edges.Add((corners[t * 3 + e], corners[t * 3 + (e + 1) % 3])))
                return false;   // same directed edge twice: inconsistent winding or non-manifold
        }
        for (var t = 0; t < count; t++)
        for (var e = 0; e < 3; e++)
            if (!edges.Contains((corners[t * 3 + (e + 1) % 3], corners[t * 3 + e])))
                return false;   // boundary edge
        return true;
    }

    // ------------------------------------------------------------------ BVH build

    private struct BuildContext
    {
        public CollisionTriangle* Source;
        public int* Order;
        public Vector3* Centroids;
        public Vector3* TriMin;
        public Vector3* TriMax;
        public CollisionBvhNode* Nodes;
        public int NodeCount;
        public int Depth;
    }

    private struct Bin
    {
        public Vector3 Min;
        public Vector3 Max;
        public int Count;
    }

    private static void BuildBvh(ref CollisionMesh mesh, CollisionTriangle* source, bool prepare)
    {
        var n = mesh.TriangleCount;
        var ctx = new BuildContext
        {
            Source = source,
            Order = (int*)NativeMemory.Alloc((nuint)n, sizeof(int)),
            Centroids = (Vector3*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(Vector3)),
            TriMin = (Vector3*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(Vector3)),
            TriMax = (Vector3*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(Vector3)),
            Nodes = (CollisionBvhNode*)NativeMemory.AllocZeroed((nuint)(2 * n), (nuint)sizeof(CollisionBvhNode)),
            NodeCount = 1,
        };

        for (var i = 0; i < n; i++)
        {
            ref var t = ref source[i];
            ctx.Order[i] = i;
            ctx.TriMin[i] = Vector3.Min(t.V0, Vector3.Min(t.V1, t.V2));
            ctx.TriMax[i] = Vector3.Max(t.V0, Vector3.Max(t.V1, t.V2));
            ctx.Centroids[i] = (t.V0 + t.V1 + t.V2) * (1f / 3f);
        }

        BuildNode(ref ctx, 0, 0, n, 1);

        // Reorder triangles into leaf order and shrink the node array to what was used.
        var triangles = (CollisionTriangle*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(CollisionTriangle));
        for (var i = 0; i < n; i++)
            triangles[i] = source[ctx.Order[i]];

        var nodes = (CollisionBvhNode*)NativeMemory.Alloc((nuint)ctx.NodeCount, (nuint)sizeof(CollisionBvhNode));
        Buffer.MemoryCopy(ctx.Nodes, nodes, (long)ctx.NodeCount * sizeof(CollisionBvhNode), (long)ctx.NodeCount * sizeof(CollisionBvhNode));

        NativeMemory.Free(ctx.Order);
        NativeMemory.Free(ctx.Centroids);
        NativeMemory.Free(ctx.TriMin);
        NativeMemory.Free(ctx.TriMax);
        NativeMemory.Free(ctx.Nodes);

        mesh.Triangles = triangles;
        if (prepare)
        {
            mesh.Data = (CollisionTriangleData*)NativeMemory.Alloc((nuint)n, (nuint)sizeof(CollisionTriangleData));
            for (var i = 0; i < n; i++)
                MeshTrace.Prepare(triangles[i], out mesh.Data[i]);
        }
        mesh.Nodes = nodes;
        mesh.NodeCount = ctx.NodeCount;
        mesh.Depth = ctx.Depth;
    }

    private static float HalfArea(in Vector3 min, in Vector3 max)
    {
        var d = max - min;
        return d.X * d.Y + d.Y * d.Z + d.Z * d.X;
    }

    private static void BuildNode(ref BuildContext ctx, int nodeIndex, int start, int count, int depth)
    {
        if (depth > ctx.Depth)
            ctx.Depth = depth;

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var cmin = new Vector3(float.MaxValue);
        var cmax = new Vector3(float.MinValue);
        for (var i = start; i < start + count; i++)
        {
            var t = ctx.Order[i];
            min = Vector3.Min(min, ctx.TriMin[t]);
            max = Vector3.Max(max, ctx.TriMax[t]);
            cmin = Vector3.Min(cmin, ctx.Centroids[t]);
            cmax = Vector3.Max(cmax, ctx.Centroids[t]);
        }

        ref var node = ref ctx.Nodes[nodeIndex];
        node.Min = min;
        node.Max = max;

        if (count <= MaxLeafTriangles || depth >= MaxDepth)
        {
            node.Start = start;
            node.Count = count;
            return;
        }

        var extent = cmax - cmin;
        var axis = extent.X >= extent.Y && extent.X >= extent.Z ? 0 : extent.Y >= extent.Z ? 1 : 2;
        var axisMin = Component(cmin, axis);
        var axisExtent = Component(extent, axis);

        var mid = -1;
        if (axisExtent > 1e-9f)
        {
            // Binned SAH along the widest centroid axis.
            var bins = stackalloc Bin[BinCount];
            for (var b = 0; b < BinCount; b++)
                bins[b] = new Bin { Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue) };

            var scale = BinCount / axisExtent;
            for (var i = start; i < start + count; i++)
            {
                var t = ctx.Order[i];
                var b = BinIndex(Component(ctx.Centroids[t], axis), axisMin, scale);
                bins[b].Count++;
                bins[b].Min = Vector3.Min(bins[b].Min, ctx.TriMin[t]);
                bins[b].Max = Vector3.Max(bins[b].Max, ctx.TriMax[t]);
            }

            // Sweep from the right to get the cost of every right-hand side.
            var rightArea = stackalloc float[BinCount];
            var rightCount = stackalloc int[BinCount];
            var rmin = new Vector3(float.MaxValue);
            var rmax = new Vector3(float.MinValue);
            var rc = 0;
            for (var b = BinCount - 1; b > 0; b--)
            {
                rc += bins[b].Count;
                if (bins[b].Count > 0)
                {
                    rmin = Vector3.Min(rmin, bins[b].Min);
                    rmax = Vector3.Max(rmax, bins[b].Max);
                }
                rightCount[b] = rc;
                rightArea[b] = rc > 0 ? HalfArea(rmin, rmax) : 0f;
            }

            var lmin = new Vector3(float.MaxValue);
            var lmax = new Vector3(float.MinValue);
            var lc = 0;
            var bestCost = float.MaxValue;
            var bestSplit = -1;
            for (var b = 1; b < BinCount; b++)
            {
                lc += bins[b - 1].Count;
                if (bins[b - 1].Count > 0)
                {
                    lmin = Vector3.Min(lmin, bins[b - 1].Min);
                    lmax = Vector3.Max(lmax, bins[b - 1].Max);
                }
                if (lc == 0 || rightCount[b] == 0)
                    continue;
                var cost = lc * HalfArea(lmin, lmax) + rightCount[b] * rightArea[b];
                if (cost < bestCost)
                {
                    bestCost = cost;
                    bestSplit = b;
                }
            }

            if (bestSplit > 0)
            {
                // Partition the order array: bins below the split to the left.
                int lo = start, hi = start + count - 1;
                while (lo <= hi)
                {
                    var t = ctx.Order[lo];
                    if (BinIndex(Component(ctx.Centroids[t], axis), axisMin, scale) < bestSplit)
                        lo++;
                    else
                    {
                        ctx.Order[lo] = ctx.Order[hi];
                        ctx.Order[hi] = t;
                        hi--;
                    }
                }
                mid = lo;
            }
        }

        // All centroids coincide (or the bins could not split them): halve the range.
        if (mid <= start || mid >= start + count)
            mid = start + count / 2;

        var left = ctx.NodeCount;
        ctx.NodeCount += 2;
        node.Start = left;
        node.Count = 0;
        BuildNode(ref ctx, left, start, mid - start, depth + 1);
        BuildNode(ref ctx, left + 1, mid, start + count - mid, depth + 1);
    }

    private static int BinIndex(float value, float min, float scale)
    {
        var b = (int)((value - min) * scale);
        return b < 0 ? 0 : b >= BinCount ? BinCount - 1 : b;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float Component(in Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
}
