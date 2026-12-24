//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// A box sweep: the box [Mins, Maxs] around an origin moving from Start to End.
public readonly struct TraceQuery
{
    public readonly Vector3 Start;
    public readonly Vector3 End;
    public readonly Vector3 Mins;
    public readonly Vector3 Maxs;
    public readonly uint Mask;
    public readonly int IgnoreId;

    // World-space bounds of the whole sweep, padded by the surface epsilon, for broadphase rejects.
    public readonly Vector3 SweepMin;
    public readonly Vector3 SweepMax;

    public TraceQuery(in Vector3 start, in Vector3 end, in Vector3 mins, in Vector3 maxs, uint mask, int ignoreId = TraceResult.NoHit)
    {
        Start = start;
        End = end;
        Mins = mins;
        Maxs = maxs;
        Mask = mask;
        IgnoreId = ignoreId;
        var pad = new Vector3(BoxTrace.SurfaceEpsilon * 2f);
        SweepMin = Vector3.Min(start, end) + mins - pad;
        SweepMax = Vector3.Max(start, end) + maxs + pad;
    }

    public bool IsPointTest => Start == End;
}

// Swept-AABB math shared by collision backends: the target box is grown by the mover's extents
// (Minkowski sum) and the mover's origin swept as a point through its three slabs (SweepInterval).
// Hits are pulled back SurfaceEpsilon so a mover never comes to rest exactly on a surface.
public static class BoxTrace
{
    public const float SurfaceEpsilon = SweepInterval.Pad;

    public static TraceResult Begin(in TraceQuery q) => TraceResult.Empty(q.End);

    public static void Finish(ref TraceResult tr, in TraceQuery q)
    {
        if (tr.Fraction >= 1f)
            tr.EndPos = q.End;
        else
            tr.EndPos = q.Start + (q.End - q.Start) * tr.Fraction;
    }

    public static bool Overlaps(in Vector3 aMin, in Vector3 aMax, in Vector3 bMin, in Vector3 bMax) =>
        aMin.X <= bMax.X && aMax.X >= bMin.X &&
        aMin.Y <= bMax.Y && aMax.Y >= bMin.Y &&
        aMin.Z <= bMax.Z && aMax.Z >= bMin.Z;

    // Clips the running trace against one shape. Only shortens the trace (or marks it solid).
    public static void ClipShape(ref TraceResult tr, in TraceQuery q, in CollisionShape shape)
    {
        if ((shape.Contents & q.Mask) == 0)
            return;
        if (shape.Id == q.IgnoreId && q.IgnoreId != TraceResult.NoHit)
            return;
        if (!Overlaps(q.SweepMin, q.SweepMax, shape.Min, shape.Max))
            return;

        switch (shape.Type)
        {
            case CollisionShapeType.Box:
                ClipBox(ref tr, q, shape.Min, shape.Max, shape.Id, shape.Contents);
                break;
            case CollisionShapeType.TriangleMesh:
                MeshTrace.ClipMesh(ref tr, q, CollisionWorld.GetMesh(shape.MeshIndex), shape.Id, shape.Contents);
                break;
        }
    }

    public static void ClipShapes(ref TraceResult tr, in TraceQuery q, ReadOnlySpan<CollisionShape> shapes)
    {
        for (var i = 0; i < shapes.Length; i++)
        {
            ClipShape(ref tr, q, shapes[i]);
            if (tr.AllSolid)
                return;
        }
    }

    public static void ClipBox(ref TraceResult tr, in TraceQuery q, in Vector3 boxMin, in Vector3 boxMax, int id, uint contents)
    {
        var low = boxMin - q.Maxs;
        var high = boxMax - q.Mins;
        var sweep = SweepInterval.Begin();
        if (!sweep.Cross(Vector3.UnitX, q.Start.X, q.End.X, low.X, high.X, SurfaceEpsilon, 0) ||
            !sweep.Cross(Vector3.UnitY, q.Start.Y, q.End.Y, low.Y, high.Y, SurfaceEpsilon, 1) ||
            !sweep.Cross(Vector3.UnitZ, q.Start.Z, q.End.Z, low.Z, high.Z, SurfaceEpsilon, 2))
            return;
        if (sweep.StartsInside(ref tr, id, contents))
            return;
        if (sweep.Shortens(tr) ||
            (q.Mins == q.Maxs && ThinCrossing.Box(q.Start, q.End, low, high, out var at) && ThinCrossing.GoesPast(tr, at)))
            sweep.Stop(ref tr, id, contents);
    }

    public static bool ContainsPoint(in CollisionShape shape, in Vector3 point) => shape.Type switch
    {
        CollisionShapeType.Box =>
            point.X >= shape.Min.X && point.X <= shape.Max.X &&
            point.Y >= shape.Min.Y && point.Y <= shape.Max.Y &&
            point.Z >= shape.Min.Z && point.Z <= shape.Max.Z,
        CollisionShapeType.TriangleMesh => MeshTrace.ContainsPoint(CollisionWorld.GetMesh(shape.MeshIndex), point),
        _ => false,
    };
}
