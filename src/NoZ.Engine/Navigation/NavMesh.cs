//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A navigation mesh: convex polygons (up to NavMesh.MaxPolyVertices corners) over the floor an
//  agent of one size can stand on, joined through portals (the part of an edge two polygons
//  share). Baked from triangle geometry by NavBake (a Recast-style voxel bake), asked by Nav
//  (nearest polygon, A* + funnel, raycast, random point) and walked by NavCrowd's agents.
//
//  Everything lives in NativeMemory and is built once (bake, level load: allocates); queries
//  use the mesh's own scratch arrays and never allocate. One mesh is not thread safe: a query
//  uses its scratch.
//
//  Polygon corners go round with a positive Nav.Cross2 (x right, z up: counter-clockwise as
//  Nav.Cross2 sees it), so a point is over a polygon when it is on the left of every edge.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public struct NavBakeSettings
{
    public float AgentRadius;       // the eroded margin from every wall and ledge (m)
    public float AgentHeight;       // the room an agent needs above the floor (m)
    public float AgentClimb;        // the highest step it walks up (m)
    public float AgentMaxSlope;     // steepest walkable slope (degrees)
    public float CellSize;          // voxel size across (m); 0: AgentRadius / 3
    public float CellHeight;        // voxel size up (m); 0: CellSize / 2
    public float MinRegionArea;     // pieces of floor smaller than this are dropped (m^2)
    public float AgentMaxDrop;      // > 0: drop links off ledges down to floor at most this far below (m)

    public static NavBakeSettings Default => new()
    {
        AgentRadius = 0.45f,
        AgentHeight = 1.9f,
        AgentClimb = 0.5f,
        AgentMaxSlope = 44f,
        CellSize = 0.225f,          // radius / 2: the erosion is exactly 2 cells
        CellHeight = 0.1f,          // the climb is exactly 5
        MinRegionArea = 1f,
    };
}

[Flags]
public enum NavPolyFlags : byte
{
    None = 0,
    Blocked = 1,        // closed off at run time (a closed door): paths go round it
}

public struct NavPoly
{
    public int FirstVertex;
    public int VertexCount;
    public int FirstLink;
    public int LinkCount;
    public int Island;              // polygons joined to each other (ignoring Blocked) share one
    public NavPolyFlags Flags;
    public Vector3 Center;
    public Vector3 Min;             // bounds
    public Vector3 Max;
    public float Area;              // seen from above (m^2)
    public int AreaId;              // the bake's area it covers (NavBakeGeometry.AddArea), 0 none
}

[Flags]
public enum NavLinkFlags : byte
{
    None = 0,
    Drop = 1,           // off a ledge, down onto To: one way, not walked back (NavBake.Drops.cs)
}

// A way from one polygon to another: through the part [From, Until] of its edge Edge.
public struct NavLink
{
    public int To;
    public int Edge;
    public Vector3 From;
    public Vector3 Until;
    public NavLinkFlags Flags;
}

public struct NavBakeStats
{
    public double TotalMs;
    public double VoxelMs;          // geometry into spans
    public double CellsMs;          // floors, joins, erosion
    public double RegionsMs;        // watershed regions
    public double PolygonsMs;       // outlines, triangles, merged polygons, portals
    public int Triangles;
    public int Solids;
    public int Columns;
    public int Spans;
    public int Cells;
    public int OpenCells;
    public int Regions;
    public int GridWidth;
    public int GridDepth;
}

public unsafe struct NavMesh
{
    public const int MaxPolyVertices = 6;

    public NavPoly* Polys;
    public int PolyCount;
    public Vector3* Vertices;
    public int VertexCount;
    public NavLink* Links;
    public int LinkCount;
    public int DropLinkCount;
    public int IslandCount;             // joined by walking (drop links aside)

    public Vector3 Min;
    public Vector3 Max;
    public NavBakeSettings Settings;
    public NavBakeStats Stats;

    // Polygons by the square of the ground they reach (GridCell m a side): the polygons of
    // square s are GridPolys[GridStart[s] .. GridStart[s + 1]).
    public float GridCell;
    public int GridWidth;
    public int GridDepth;
    public int* GridStart;
    public int* GridPolys;
    public int GridEntries;

    // Bumped whenever a polygon's Flags change (agents repath).
    public int FlagsVersion;

    // Query scratch, one entry per polygon (Nav.FindPath, Nav.RandomPoint): an entry is this
    // query's where its mark is this query's.
    internal int* Mark;
    internal int* Closed;
    internal float* Cost;
    internal int* Parent;
    internal int* ParentLink;
    internal Vector3* Entry;
    internal int* Heap;
    internal float* HeapKey;
    internal int* HeapIndex;
    internal int CurrentMark;
    internal int OutwardCount;      // Nav.NextOutward: polygons still in the heap
    internal int* Stamp;            // nearest-polygon queries: polygon looked at this query
    internal int CurrentStamp;
    internal int* Scratch;          // BFS / funnel work list, PolyCount + 8

    public readonly bool IsCreated => Polys != null;

    public readonly long MemoryBytes =>
        (long)PolyCount * sizeof(NavPoly) + (long)VertexCount * sizeof(Vector3) + (long)LinkCount * sizeof(NavLink) +
        (long)(GridWidth * GridDepth + 1) * sizeof(int) + (long)GridEntries * sizeof(int) +
        (long)PolyCount * (sizeof(int) * 8 + sizeof(float) * 2 + sizeof(Vector3)) + 8 * sizeof(int);

    public readonly ReadOnlySpan<NavPoly> PolySpan => new(Polys, PolyCount);
    public readonly ReadOnlySpan<NavLink> LinkSpan => new(Links, LinkCount);

    public readonly ReadOnlySpan<Vector3> PolyVertices(int poly) => new(Vertices + Polys[poly].FirstVertex, Polys[poly].VertexCount);

    public void Free()
    {
        void Release(void* p) { if (p != null) NativeMemory.Free(p); }
        Release(Polys);
        Release(Vertices);
        Release(Links);
        Release(GridStart);
        Release(GridPolys);
        Release(Mark);
        Release(Closed);
        Release(Cost);
        Release(Parent);
        Release(ParentLink);
        Release(Entry);
        Release(Heap);
        Release(HeapKey);
        Release(HeapIndex);
        Release(Stamp);
        Release(Scratch);
        this = default;
    }

    public void SetFlags(int poly, NavPolyFlags flags)
    {
        if (Polys[poly].Flags == flags) return;
        Polys[poly].Flags = flags;
        FlagsVersion++;
    }

    // From the bake's polygons (managed, load time): winding made positive, links from the
    // portals, islands, bounds and the ground grid; scratch allocated.
    internal static NavMesh Create(List<Vector3[]> polygons, List<(int Poly, int To, int Edge, Vector3 From, Vector3 Until)> portals, in NavBakeSettings settings,
        List<int>? areas = null)
    {
        var mesh = new NavMesh { Settings = settings };
        var count = polygons.Count;
        mesh.PolyCount = count;
        mesh.Polys = (NavPoly*)NativeMemory.AllocZeroed((nuint)Math.Max(1, count), (nuint)sizeof(NavPoly));

        // Winding: reversed where negative; an edge e of n corners becomes n - 2 - e.
        var reversed = new bool[count];
        var vertexCount = 0;
        for (var p = 0; p < count; p++)
        {
            var v = polygons[p];
            var area = 0f;
            for (var i = 1; i + 1 < v.Length; i++) area += Nav.Cross2(v[i] - v[0], v[i + 1] - v[0]);
            if (area < 0f)
            {
                Array.Reverse(v);
                reversed[p] = true;
            }
            vertexCount += v.Length;
        }

        mesh.VertexCount = vertexCount;
        mesh.Vertices = (Vector3*)NativeMemory.Alloc((nuint)Math.Max(1, vertexCount), (nuint)sizeof(Vector3));
        var linksOf = new List<NavLink>[count];
        foreach (var (poly, to, edge, from, until) in portals)
        {
            var n = polygons[poly].Length;
            var e = reversed[poly] ? ((n - 2 - edge) % n + n) % n : edge;
            (linksOf[poly] ??= new List<NavLink>()).Add(new NavLink { To = to, Edge = e, From = from, Until = until });
        }

        var linkCount = 0;
        foreach (var list in linksOf) linkCount += list?.Count ?? 0;
        mesh.LinkCount = linkCount;
        mesh.Links = (NavLink*)NativeMemory.Alloc((nuint)Math.Max(1, linkCount), (nuint)sizeof(NavLink));

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        int vertex = 0, link = 0;
        for (var p = 0; p < count; p++)
        {
            var v = polygons[p];
            ref var poly = ref mesh.Polys[p];
            poly.FirstVertex = vertex;
            poly.VertexCount = v.Length;
            poly.Min = new Vector3(float.MaxValue);
            poly.Max = new Vector3(float.MinValue);
            var sum = Vector3.Zero;
            for (var i = 0; i < v.Length; i++)
            {
                mesh.Vertices[vertex++] = v[i];
                sum += v[i];
                poly.Min = Vector3.Min(poly.Min, v[i]);
                poly.Max = Vector3.Max(poly.Max, v[i]);
            }
            poly.Center = sum / v.Length;
            var area = 0f;
            for (var i = 1; i + 1 < v.Length; i++) area += Nav.Cross2(v[i] - v[0], v[i + 1] - v[0]);
            poly.Area = area * 0.5f;
            poly.AreaId = areas != null ? areas[p] : 0;
            min = Vector3.Min(min, poly.Min);
            max = Vector3.Max(max, poly.Max);

            poly.FirstLink = link;
            if (linksOf[p] != null)
                foreach (var l in linksOf[p]) mesh.Links[link++] = l;
            poly.LinkCount = link - poly.FirstLink;
        }

        mesh.Min = count > 0 ? min : Vector3.Zero;
        mesh.Max = count > 0 ? max : Vector3.Zero;

        // Islands: polygons reachable from each other.
        var island = new int[count];
        Array.Fill(island, -1);
        var stack = new Stack<int>();
        var islands = 0;
        for (var p = 0; p < count; p++)
        {
            if (island[p] >= 0) continue;
            island[p] = islands;
            stack.Push(p);
            while (stack.Count > 0)
            {
                var at = stack.Pop();
                ref var poly = ref mesh.Polys[at];
                for (var l = 0; l < poly.LinkCount; l++)
                {
                    var to = mesh.Links[poly.FirstLink + l].To;
                    if (island[to] >= 0) continue;
                    island[to] = islands;
                    stack.Push(to);
                }
            }
            islands++;
        }
        for (var p = 0; p < count; p++) mesh.Polys[p].Island = island[p];
        mesh.IslandCount = islands;

        // Ground grid.
        mesh.GridCell = 2f;
        mesh.GridWidth = Math.Max(1, (int)MathF.Ceiling((mesh.Max.X - mesh.Min.X) / mesh.GridCell) + 1);
        mesh.GridDepth = Math.Max(1, (int)MathF.Ceiling((mesh.Max.Z - mesh.Min.Z) / mesh.GridCell) + 1);
        var squares = mesh.GridWidth * mesh.GridDepth;
        var counts = new int[squares + 1];
        for (var pass = 0; pass < 2; pass++)
        {
            for (var p = 0; p < count; p++)
            {
                ref var poly = ref mesh.Polys[p];
                mesh.GridRange(poly.Min, poly.Max, out var x0, out var z0, out var x1, out var z1);
                for (var z = z0; z <= z1; z++)
                    for (var x = x0; x <= x1; x++)
                    {
                        var s = z * mesh.GridWidth + x;
                        if (pass == 0) counts[s + 1]++;
                        else mesh.GridPolys[mesh.GridStart[s] + counts[s]++] = p;
                    }
            }
            if (pass == 0)
            {
                mesh.GridStart = (int*)NativeMemory.Alloc((nuint)(squares + 1), sizeof(int));
                mesh.GridStart[0] = 0;
                for (var s = 0; s < squares; s++) mesh.GridStart[s + 1] = mesh.GridStart[s] + counts[s + 1];
                mesh.GridEntries = mesh.GridStart[squares];
                mesh.GridPolys = (int*)NativeMemory.Alloc((nuint)Math.Max(1, mesh.GridEntries), sizeof(int));
                Array.Clear(counts);
            }
        }

        mesh.AllocateScratch();
        return mesh;
    }

    // The query scratch, one entry per polygon (Create, Read).
    private void AllocateScratch()
    {
        var n1 = (nuint)Math.Max(1, PolyCount);
        Mark = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        Closed = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        Cost = (float*)NativeMemory.AllocZeroed(n1, sizeof(float));
        Parent = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        ParentLink = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        Entry = (Vector3*)NativeMemory.AllocZeroed(n1, (nuint)sizeof(Vector3));
        Heap = (int*)NativeMemory.AllocZeroed(n1 + 1, sizeof(int));
        HeapKey = (float*)NativeMemory.AllocZeroed(n1 + 1, sizeof(float));
        HeapIndex = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        Stamp = (int*)NativeMemory.AllocZeroed(n1, sizeof(int));
        Scratch = (int*)NativeMemory.AllocZeroed(n1 + 8, sizeof(int));
        CurrentMark = 0;
        CurrentStamp = 0;
    }

    // ------------------------------------------------------------------ saving (a level asset's baked mesh)

    public const int MaxSavedElements = 10_000_000;

    // Everything a query reads, field by field (no padding bytes: the same mesh writes the same
    // bytes), so a mesh baked at import loads without baking (Read). Polygon flags are written
    // as they are (a fresh bake has none). Stats aren't saved.
    public readonly void Write(BinaryWriter writer)
    {
        WriteSettings(writer, Settings);
        writer.Write(PolyCount);
        for (var p = 0; p < PolyCount; p++)
        {
            ref readonly var poly = ref Polys[p];
            writer.Write(poly.FirstVertex);
            writer.Write(poly.VertexCount);
            writer.Write(poly.FirstLink);
            writer.Write(poly.LinkCount);
            writer.Write(poly.Island);
            writer.Write((byte)poly.Flags);
            Write(writer, poly.Center);
            Write(writer, poly.Min);
            Write(writer, poly.Max);
            writer.Write(poly.Area);
            writer.Write(poly.AreaId);
        }
        writer.Write(VertexCount);
        for (var v = 0; v < VertexCount; v++) Write(writer, Vertices[v]);
        writer.Write(LinkCount);
        for (var l = 0; l < LinkCount; l++)
        {
            ref readonly var link = ref Links[l];
            writer.Write(link.To);
            writer.Write(link.Edge);
            Write(writer, link.From);
            Write(writer, link.Until);
            writer.Write((byte)link.Flags);
        }
        writer.Write(DropLinkCount);
        writer.Write(IslandCount);
        Write(writer, Min);
        Write(writer, Max);
        writer.Write(GridCell);
        writer.Write(GridWidth);
        writer.Write(GridDepth);
        var squares = GridWidth * GridDepth;
        for (var s = 0; s <= squares; s++) writer.Write(GridStart[s]);
        writer.Write(GridEntries);
        for (var e = 0; e < GridEntries; e++) writer.Write(GridPolys[e]);
    }

    // A mesh Write wrote (allocates: level load). Throws on a malformed one.
    public static NavMesh Read(BinaryReader reader)
    {
        var mesh = new NavMesh { Settings = ReadSettings(reader) };
        try
        {
            mesh.PolyCount = ReadCount(reader);
            mesh.Polys = (NavPoly*)NativeMemory.AllocZeroed((nuint)Math.Max(1, mesh.PolyCount), (nuint)sizeof(NavPoly));
            for (var p = 0; p < mesh.PolyCount; p++)
            {
                ref var poly = ref mesh.Polys[p];
                poly.FirstVertex = reader.ReadInt32();
                poly.VertexCount = reader.ReadInt32();
                poly.FirstLink = reader.ReadInt32();
                poly.LinkCount = reader.ReadInt32();
                poly.Island = reader.ReadInt32();
                poly.Flags = (NavPolyFlags)reader.ReadByte();
                poly.Center = ReadVector3(reader);
                poly.Min = ReadVector3(reader);
                poly.Max = ReadVector3(reader);
                poly.Area = reader.ReadSingle();
                poly.AreaId = reader.ReadInt32();
            }
            mesh.VertexCount = ReadCount(reader);
            mesh.Vertices = (Vector3*)NativeMemory.Alloc((nuint)Math.Max(1, mesh.VertexCount), (nuint)sizeof(Vector3));
            for (var v = 0; v < mesh.VertexCount; v++) mesh.Vertices[v] = ReadVector3(reader);
            mesh.LinkCount = ReadCount(reader);
            mesh.Links = (NavLink*)NativeMemory.AllocZeroed((nuint)Math.Max(1, mesh.LinkCount), (nuint)sizeof(NavLink));
            for (var l = 0; l < mesh.LinkCount; l++)
            {
                ref var link = ref mesh.Links[l];
                link.To = reader.ReadInt32();
                link.Edge = reader.ReadInt32();
                link.From = ReadVector3(reader);
                link.Until = ReadVector3(reader);
                link.Flags = (NavLinkFlags)reader.ReadByte();
                if ((uint)link.To >= (uint)mesh.PolyCount) throw new InvalidDataException($"Navigation link to polygon {link.To} of {mesh.PolyCount}.");
            }
            for (var p = 0; p < mesh.PolyCount; p++)
            {
                ref var poly = ref mesh.Polys[p];
                if (poly.VertexCount is < 3 or > MaxPolyVertices || poly.FirstVertex < 0 || (long)poly.FirstVertex + poly.VertexCount > mesh.VertexCount ||
                    poly.FirstLink < 0 || poly.LinkCount < 0 || (long)poly.FirstLink + poly.LinkCount > mesh.LinkCount)
                    throw new InvalidDataException($"Navigation polygon {p} is out of range.");
            }
            mesh.DropLinkCount = reader.ReadInt32();
            mesh.IslandCount = reader.ReadInt32();
            mesh.Min = ReadVector3(reader);
            mesh.Max = ReadVector3(reader);
            mesh.GridCell = reader.ReadSingle();
            mesh.GridWidth = reader.ReadInt32();
            mesh.GridDepth = reader.ReadInt32();
            if (mesh.GridWidth <= 0 || mesh.GridDepth <= 0 || (long)mesh.GridWidth * mesh.GridDepth > MaxSavedElements || !(mesh.GridCell > 0f))
                throw new InvalidDataException("Navigation grid is out of range.");
            var squares = mesh.GridWidth * mesh.GridDepth;
            mesh.GridStart = (int*)NativeMemory.Alloc((nuint)(squares + 1), sizeof(int));
            for (var s = 0; s <= squares; s++) mesh.GridStart[s] = reader.ReadInt32();
            mesh.GridEntries = ReadCount(reader);
            if (mesh.GridStart[0] != 0 || mesh.GridStart[squares] != mesh.GridEntries) throw new InvalidDataException("Navigation grid doesn't add up.");
            for (var s = 0; s < squares; s++)
                if (mesh.GridStart[s + 1] < mesh.GridStart[s]) throw new InvalidDataException("Navigation grid runs backwards.");
            mesh.GridPolys = (int*)NativeMemory.Alloc((nuint)Math.Max(1, mesh.GridEntries), sizeof(int));
            for (var e = 0; e < mesh.GridEntries; e++)
            {
                mesh.GridPolys[e] = reader.ReadInt32();
                if ((uint)mesh.GridPolys[e] >= (uint)mesh.PolyCount) throw new InvalidDataException("Navigation grid names a polygon it doesn't have.");
            }
            mesh.AllocateScratch();
            return mesh;
        }
        catch
        {
            mesh.Free();
            throw;
        }
    }

    // A deep copy (its own memory and scratch; the flags as they are).
    public readonly NavMesh Clone()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            Write(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var copy = Read(reader);
        copy.Stats = Stats;
        return copy;
    }

    public static void WriteSettings(BinaryWriter writer, in NavBakeSettings s)
    {
        writer.Write(s.AgentRadius);
        writer.Write(s.AgentHeight);
        writer.Write(s.AgentClimb);
        writer.Write(s.AgentMaxSlope);
        writer.Write(s.CellSize);
        writer.Write(s.CellHeight);
        writer.Write(s.MinRegionArea);
        writer.Write(s.AgentMaxDrop);
    }

    public static NavBakeSettings ReadSettings(BinaryReader reader) => new()
    {
        AgentRadius = reader.ReadSingle(),
        AgentHeight = reader.ReadSingle(),
        AgentClimb = reader.ReadSingle(),
        AgentMaxSlope = reader.ReadSingle(),
        CellSize = reader.ReadSingle(),
        CellHeight = reader.ReadSingle(),
        MinRegionArea = reader.ReadSingle(),
        AgentMaxDrop = reader.ReadSingle(),
    };

    private static int ReadCount(BinaryReader reader)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxSavedElements) throw new InvalidDataException($"Invalid navigation element count {count}.");
        return count;
    }

    private static void Write(BinaryWriter writer, in Vector3 v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }

    private static Vector3 ReadVector3(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    // The grid squares (clamped) a box seen from above reaches.
    public readonly void GridRange(in Vector3 min, in Vector3 max, out int x0, out int z0, out int x1, out int z1)
    {
        var inv = 1f / GridCell;
        x0 = Math.Clamp((int)MathF.Floor((min.X - Min.X) * inv), 0, GridWidth - 1);
        x1 = Math.Clamp((int)MathF.Floor((max.X - Min.X) * inv), 0, GridWidth - 1);
        z0 = Math.Clamp((int)MathF.Floor((min.Z - Min.Z) * inv), 0, GridDepth - 1);
        z1 = Math.Clamp((int)MathF.Floor((max.Z - Min.Z) * inv), 0, GridDepth - 1);
    }
}
