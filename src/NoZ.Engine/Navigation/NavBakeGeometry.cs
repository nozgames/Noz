//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a navigation mesh is baked from (load time; allocates): loose triangles, which stand
//  for their surface alone, and solids (closed, outward-facing meshes and boxes), which are
//  filled from their lowest face to their highest in each column so that nothing stands
//  inside them (laid as faces alone, a crate standing on the
//  floor has its underside taken for floor and room for an agent within).
//
//  Anything can be added as not walkable (walkable: false): it blocks, but nothing on top of it
//  is floor (an invisible clip brush: the ceiling that keeps players in is not a roof to walk).
//

using System.Numerics;

namespace NoZ;

public sealed class NavBakeGeometry
{
    internal readonly List<Vector3> Loose = new();          // three per triangle
    internal readonly List<Vector3[]> Solids = new();       // three per triangle each
    internal readonly List<bool> SolidWalkable = new();
    internal readonly List<Vector3> Blocking = new();       // loose, never walkable; three per triangle
    internal readonly List<(Vector3 Min, Vector3 Max, int Id)> Areas = new();

    public int TriangleCount
    {
        get
        {
            var count = (Loose.Count + Blocking.Count) / 3;
            foreach (var s in Solids) count += s.Length / 3;
            return count;
        }
    }

    public void Clear()
    {
        Loose.Clear();
        Solids.Clear();
        SolidWalkable.Clear();
        Blocking.Clear();
        Areas.Clear();
    }

    // An area (id > 0): the floor inside the box (seen from above, from a climb below its bottom
    // to its top) gets polygons of its own, never merged with the floor round it, each tagged
    // with the id (NavPoly.AreaId). The floor stays walkable: an area is for what stands there
    // only some of the time (a prop that can be blown away), whose polygons the game blocks
    // while it is there (NavMesh.SetFlags) and frees when it goes.
    public void AddArea(in Vector3 min, in Vector3 max, int id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id), "Area ids start at 1.");
        Areas.Add((min, max, id));
    }

    public void AddTriangle(in Vector3 a, in Vector3 b, in Vector3 c, bool walkable = true)
    {
        var list = walkable ? Loose : Blocking;
        list.Add(a);
        list.Add(b);
        list.Add(c);
    }

    // Positions + triangle indices; solid: a closed mesh whose triangles face outward.
    public void AddMesh(ReadOnlySpan<Vector3> positions, ReadOnlySpan<uint> indices, bool solid, bool walkable = true)
    {
        if (!solid)
        {
            for (var i = 0; i + 2 < indices.Length; i += 3)
                AddTriangle(positions[(int)indices[i]], positions[(int)indices[i + 1]], positions[(int)indices[i + 2]], walkable);
            return;
        }
        var triangles = new Vector3[indices.Length / 3 * 3];
        for (var i = 0; i < triangles.Length; i++) triangles[i] = positions[(int)indices[i]];
        Solids.Add(triangles);
        SolidWalkable.Add(walkable);
    }

    public void AddTriangles(ReadOnlySpan<CollisionTriangle> triangles, bool solid, bool walkable = true)
    {
        if (!solid)
        {
            foreach (ref readonly var t in triangles) AddTriangle(t.V0, t.V1, t.V2, walkable);
            return;
        }
        var list = new Vector3[triangles.Length * 3];
        for (var i = 0; i < triangles.Length; i++)
        {
            list[i * 3] = triangles[i].V0;
            list[i * 3 + 1] = triangles[i].V1;
            list[i * 3 + 2] = triangles[i].V2;
        }
        Solids.Add(list);
        SolidWalkable.Add(walkable);
    }

    // A solid axis-aligned box, its faces turned outward.
    public void AddBox(in Vector3 min, in Vector3 max, bool walkable = true)
    {
        Span<Vector3> c = stackalloc Vector3[8];
        for (var i = 0; i < 8; i++)
            c[i] = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
        ReadOnlySpan<int> faces = [0, 1, 3, 0, 3, 2, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 3, 7, 1, 7, 5];
        var centre = (min + max) * 0.5f;
        var list = new Vector3[36];
        for (var i = 0; i < 36; i += 3)
        {
            Vector3 a = c[faces[i]], b = c[faces[i + 1]], d = c[faces[i + 2]];
            var outward = Vector3.Dot(Vector3.Cross(b - a, d - a), (a + b + d) * (1f / 3f) - centre) >= 0f;
            list[i] = a;
            list[i + 1] = outward ? b : d;
            list[i + 2] = outward ? d : b;
        }
        Solids.Add(list);
        SolidWalkable.Add(walkable);
    }

    // Every shape of the collision world whose contents are in mask: boxes and closed meshes
    // as solids (an inverted shell, a room seen from inside, and open meshes as loose faces).
    // Only those with contents in walkableMask can be stood on; the rest only block.
    public static NavBakeGeometry FromCollisionWorld(uint mask, uint walkableMask = uint.MaxValue)
    {
        var geometry = new NavBakeGeometry();
        foreach (ref readonly var shape in CollisionWorld.Shapes)
        {
            if ((shape.Contents & mask) == 0) continue;
            var walkable = (shape.Contents & walkableMask) != 0;
            if (shape.Type == CollisionShapeType.Box)
            {
                geometry.AddBox(shape.Min, shape.Max, walkable);
                continue;
            }
            ref readonly var mesh = ref CollisionWorld.GetMesh(shape.MeshIndex);
            geometry.AddTriangles(mesh.TriangleSpan, mesh.IsClosed && !mesh.IsInverted, walkable);
        }
        return geometry;
    }
}
