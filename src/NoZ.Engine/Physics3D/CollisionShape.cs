//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public enum CollisionShapeType : byte
{
    Box,
    TriangleMesh,
    // Later: OrientedBox, ConvexHull.
}

// One collision shape. Min/Max are always the shape's world-space bounds, so the broadphase
// never needs to know the shape type. For Box the bounds are the shape. For TriangleMesh the
// triangles live in CollisionWorld's mesh table at MeshIndex.
public struct CollisionShape
{
    public Vector3 Min;
    public Vector3 Max;
    public int Id;
    public uint Contents;
    public CollisionShapeType Type;
    public int MeshIndex;

    public static CollisionShape Box(in Vector3 min, in Vector3 max, int id, uint contents) => new()
    {
        Min = min,
        Max = max,
        Id = id,
        Contents = contents,
        Type = CollisionShapeType.Box,
    };

    // A box of the given extents placed at an origin, e.g. a player's bounds.
    public static CollisionShape BoxAt(in Vector3 origin, in Vector3 mins, in Vector3 maxs, int id, uint contents) =>
        Box(origin + mins, origin + maxs, id, contents);

    public static CollisionShape TriangleMesh(in Vector3 min, in Vector3 max, int meshIndex, int id, uint contents) => new()
    {
        Min = min,
        Max = max,
        Id = id,
        Contents = contents,
        Type = CollisionShapeType.TriangleMesh,
        MeshIndex = meshIndex,
    };
}
