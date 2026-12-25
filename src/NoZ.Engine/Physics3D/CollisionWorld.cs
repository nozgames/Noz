//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// Static collision geometry for the current level. Fixed capacity, allocated once in Init;
// filled at level load with Clear/Add*. Queries never allocate.
//
// This is the default backend behind the trace/contents query surface (TraceResult,
// Trace, PointContents, TestBox). Callers must not depend on how shapes are stored.
// Shapes are boxes and triangle meshes; broadphase is a linear scan over shapes with an AABB
// reject (fine for room-sized levels), and each mesh has its own BVH over its triangles.
//
// The world owns the meshes it builds (AddMesh) and frees them on Clear and Shutdown.
//
// Boxes that come and go while playing (what players build) are a set of their own beside the
// level's shapes: CollisionWorld.Loose.cs. Every query here meets them too.
public static unsafe partial class CollisionWorld
{
    public const int DefaultMeshCapacity = 16;

    private static CollisionShape* _shapes;
    private static int _count;
    private static int _capacity;

    private static CollisionMesh* _meshes;
    private static int _meshCount;
    private static int _meshCapacity;

    // Bumped whenever the world's shapes change (never 0), so a cached trace result can tell it
    // is still of this world.
    public static int Version { get; private set; } = 1;

    // Queries run (Trace, LineHits) since start: counted work for performance tests.
    public static long TraceCount;
    private static void Changed() => Version = Version == int.MaxValue ? 1 : Version + 1;

    public static int Count => _count;
    public static int Capacity => _capacity;
    public static int MeshCount => _meshCount;
    public static int MeshCapacity => _meshCapacity;
    public static bool IsInitialized => _shapes != null;

    public static ReadOnlySpan<CollisionShape> Shapes => new(_shapes, _count);

    public static void Init(int capacity, int meshCapacity = DefaultMeshCapacity)
    {
        Shutdown();
        _capacity = capacity;
        _count = 0;
        _shapes = (CollisionShape*)NativeMemory.AllocZeroed((nuint)capacity, (nuint)sizeof(CollisionShape));
        _meshCapacity = meshCapacity;
        _meshCount = 0;
        _meshes = (CollisionMesh*)NativeMemory.AllocZeroed((nuint)Math.Max(1, meshCapacity), (nuint)sizeof(CollisionMesh));
    }

    public static void Shutdown()
    {
        FreeMeshes();
        if (_shapes != null)
            NativeMemory.Free(_shapes);
        if (_meshes != null)
            NativeMemory.Free(_meshes);
        _shapes = null;
        _meshes = null;
        _count = 0;
        _capacity = 0;
        _meshCapacity = 0;
        FreeLoose();
        Changed();
    }

    public static void Clear()
    {
        FreeMeshes();
        _count = 0;
        ClearLoose();
        Changed();
    }

    private static void FreeMeshes()
    {
        for (var i = 0; i < _meshCount; i++)
            _meshes[i].Free();
        _meshCount = 0;
    }

    public static int Add(in CollisionShape shape)
    {
        if (_count >= _capacity)
        {
            Log.Error($"CollisionWorld is full ({_capacity} shapes)");
            return -1;
        }
        _shapes[_count] = shape;
        Changed();
        return _count++;
    }

    public static int AddBox(in Vector3 min, in Vector3 max, int id, uint contents) =>
        Add(CollisionShape.Box(Vector3.Min(min, max), Vector3.Max(min, max), id, contents));

    // Adds a triangle mesh built elsewhere; the world takes ownership (frees it on Clear).
    // Returns the shape index, or -1 (and frees the mesh) when it is empty or the world is full.
    public static int AddMesh(ref CollisionMesh mesh, int id, uint contents)
    {
        if (mesh.IsEmpty)
        {
            Log.Warning("CollisionWorld.AddMesh: mesh has no triangles");
            mesh.Free();
            return -1;
        }
        if (_meshCount >= _meshCapacity || _count >= _capacity)
        {
            Log.Error($"CollisionWorld is full ({_meshCapacity} meshes, {_capacity} shapes)");
            mesh.Free();
            return -1;
        }
        var meshIndex = _meshCount++;
        _meshes[meshIndex] = mesh;
        mesh = default;
        return Add(CollisionShape.TriangleMesh(_meshes[meshIndex].Min, _meshes[meshIndex].Max, meshIndex, id, contents));
    }

    // Builds a mesh from positions + triangle indices placed by transform (load time only: it
    // allocates) and adds it.
    public static int AddMesh(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, in Matrix4x4 transform, int id, uint contents)
    {
        var mesh = CollisionMesh.Build(positions, indices, transform);
        return AddMesh(ref mesh, id, contents);
    }

    // Pieces merged into one mesh, welded piece by piece (CollisionMesh.Build).
    public static int AddMesh(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, in Matrix4x4 transform, ReadOnlySpan<int> pieceFirstTriangle, int id, uint contents)
    {
        var mesh = CollisionMesh.Build(positions, indices, transform, pieceFirstTriangle);
        return AddMesh(ref mesh, id, contents);
    }

    // A compact mesh (CollisionMesh.BuildCompact: line traces, no inside) from world positions.
    public static int AddCompactMesh(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, int id, uint contents)
    {
        var mesh = CollisionMesh.BuildCompact(positions, indices, Matrix4x4.Identity);
        return AddMesh(ref mesh, id, contents);
    }

    // Same from any vertex type with a Vector3 position at positionOffset bytes, e.g. a
    // graphics3d Mesh: AddMesh<MeshVertex3D>(mesh.Vertices, mesh.Indices, transform, ...).
    public static int AddMesh<TVertex>(ReadOnlySpan<TVertex> vertices, ReadOnlySpan<uint> indices, in Matrix4x4 transform, int id, uint contents, int positionOffset = 0)
        where TVertex : unmanaged
    {
        var mesh = CollisionMesh.Build(vertices, indices, transform, positionOffset);
        return AddMesh(ref mesh, id, contents);
    }

    public static ref readonly CollisionMesh GetMesh(int meshIndex) => ref _meshes[meshIndex];

    // Sweeps the box [mins, maxs] from start to end against the world.
    public static void Trace(out TraceResult tr, in Vector3 start, in Vector3 end, in Vector3 mins, in Vector3 maxs, uint mask) =>
        Trace(out tr, start, end, mins, maxs, mask, ReadOnlySpan<CollisionShape>.Empty, TraceResult.NoHit);

    // Sweeps against the world plus caller-supplied dynamic shapes (e.g. other players).
    // Shapes whose Id equals ignoreId are skipped (the mover itself).
    public static void Trace(
        out TraceResult tr,
        in Vector3 start,
        in Vector3 end,
        in Vector3 mins,
        in Vector3 maxs,
        uint mask,
        ReadOnlySpan<CollisionShape> dynamicShapes,
        int ignoreId)
    {
        var q = new TraceQuery(start, end, mins, maxs, mask, ignoreId);
        TraceCount++;
        tr = BoxTrace.Begin(q);
        BoxTrace.ClipShapes(ref tr, q, Shapes);
        if (_looseCount > 0 && !tr.AllSolid)
            ClipLoose(ref tr, q, false);
        if (!tr.AllSolid)
            BoxTrace.ClipShapes(ref tr, q, dynamicShapes);
        BoxTrace.Finish(ref tr, q);
    }

    // True when a trace from start to end (a point, no box) against the world would come out
    // short (Fraction < 1): the same answer as Trace, found sooner, as it stops at the first hit.
    public static bool LineHits(in Vector3 start, in Vector3 end, uint mask)
    {
        var q = new TraceQuery(start, end, Vector3.Zero, Vector3.Zero, mask);
        TraceCount++;
        var tr = BoxTrace.Begin(q);
        for (var i = 0; i < _count; i++)
        {
            ref var shape = ref _shapes[i];
            if ((shape.Contents & q.Mask) == 0 || !BoxTrace.Overlaps(q.SweepMin, q.SweepMax, shape.Min, shape.Max))
                continue;
            if (shape.Type == CollisionShapeType.TriangleMesh)
                MeshTrace.ClipMesh(ref tr, q, _meshes[shape.MeshIndex], shape.Id, shape.Contents, anyHit: true);
            else if (shape.Type == CollisionShapeType.Box)
                BoxTrace.ClipBox(ref tr, q, shape.Min, shape.Max, shape.Id, shape.Contents);
            if (tr.Fraction < 1f)
                return true;
        }
        if (_looseCount > 0)
            ClipLoose(ref tr, q, true);
        return tr.Fraction < 1f;
    }

    // A trace against given world shapes (a Gather of the world's) plus dynamic shapes. The
    // same result as Trace with every world shape when the shapes left out don't overlap the
    // query's sweep (ClipShape would skip them anyway): Gather a region that holds the sweep.
    // Given Shapes itself, the level's, it meets the loose boxes too (a Gather holds them already).
    public static void Trace(out TraceResult tr, in TraceQuery q, ReadOnlySpan<CollisionShape> worldShapes, ReadOnlySpan<CollisionShape> dynamicShapes)
    {
        TraceCount++;
        tr = BoxTrace.Begin(q);
        BoxTrace.ClipShapes(ref tr, q, worldShapes);
        if (_looseCount > 0 && !tr.AllSolid && worldShapes == Shapes)
            ClipLoose(ref tr, q, false);
        if (!tr.AllSolid)
            BoxTrace.ClipShapes(ref tr, q, dynamicShapes);
        BoxTrace.Finish(ref tr, q);
    }

    // The world's shapes whose box overlaps [min, max], in the world's order, copied to dst (at
    // most capacity). Returns how many, or -1 when they don't fit.
    public static int Gather(in Vector3 min, in Vector3 max, CollisionShape* dst, int capacity)
    {
        var n = 0;
        for (var i = 0; i < _count; i++)
        {
            ref var s = ref _shapes[i];
            if (!BoxTrace.Overlaps(min, max, s.Min, s.Max)) continue;
            if (n == capacity) return -1;
            dst[n++] = s;
        }
        return _looseCount > 0 ? GatherLoose(min, max, dst, n, capacity) : n;
    }

    // OR of the contents of every shape containing the point. Meshes contain a point only
    // when they are closed and the point is inside their volume.
    public static uint PointContents(in Vector3 point, uint mask = uint.MaxValue) =>
        PointContents(point, mask, ReadOnlySpan<CollisionShape>.Empty, TraceResult.NoHit);

    public static uint PointContents(in Vector3 point, uint mask, ReadOnlySpan<CollisionShape> dynamicShapes, int ignoreId)
    {
        uint contents = 0;
        var shapes = Shapes;
        for (var i = 0; i < shapes.Length; i++)
            if ((shapes[i].Contents & mask) != 0 && BoxTrace.ContainsPoint(shapes[i], point))
                contents |= shapes[i].Contents;
        if (_looseCount > 0)
            contents |= LooseContents(point, mask);
        for (var i = 0; i < dynamicShapes.Length; i++)
            if (dynamicShapes[i].Id != ignoreId && (dynamicShapes[i].Contents & mask) != 0 && BoxTrace.ContainsPoint(dynamicShapes[i], point))
                contents |= dynamicShapes[i].Contents;
        return contents;
    }

    // True if the box [mins, maxs] placed at position overlaps anything in the mask: a box
    // shape, a mesh triangle, or the inside of a closed mesh.
    public static bool TestBox(in Vector3 position, in Vector3 mins, in Vector3 maxs, uint mask)
    {
        Trace(out var tr, position, position, mins, maxs, mask);
        if (tr.StartSolid)
            return true;

        // Not touching any triangle, so the box is wholly inside or outside each closed mesh.
        var center = position + (mins + maxs) * 0.5f;
        var shapes = Shapes;
        for (var i = 0; i < shapes.Length; i++)
            if (shapes[i].Type == CollisionShapeType.TriangleMesh && (shapes[i].Contents & mask) != 0 &&
                MeshTrace.ContainsPoint(_meshes[shapes[i].MeshIndex], center))
                return true;
        return false;
    }
}
