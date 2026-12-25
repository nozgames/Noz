//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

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

    // The same on vectors whose fourth lane doesn't count.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Overlaps(Vector128<float> aMin, Vector128<float> aMax, Vector128<float> bMin, Vector128<float> bMax) =>
        ((Vector128.LessThanOrEqual(aMin, bMax) & Vector128.GreaterThanOrEqual(aMax, bMin)).ExtractMostSignificantBits() & 7) == 7;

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
        // A line starts at an edge only when it is within the pad of all it comes to.
        var line = q.Mins == q.Maxs;
        if (sweep.Shortens(tr) && (line ? sweep.In > 0f : !AtEdge(q, sweep, low, high)))
            sweep.Stop(ref tr, id, contents);
        else if (line ? sweep.In != 0f : !sweep.MayTouch(tr))
        {
            if (line && ThinCrossing.Box(q.Start, q.End, low, high, out var at) && ThinCrossing.GoesPast(tr, at, true))
                StopAtCrossing(ref tr, q, sweep, low, high, at, id, contents);
        }
        else
            StopNear(ref tr, q, sweep, low, high, id, contents);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StopNear(ref TraceResult tr, in TraceQuery q, in SweepInterval sweep, in Vector3 low, in Vector3 high, int id, uint contents)
    {
        var soon = sweep.In < tr.Fraction;
        if (q.Mins != q.Maxs)
        {
            if (soon || SweepEdge.AsSoon(tr, sweep, q.End - q.Start))
                StopAtEdge(ref tr, q, sweep, low, high, id, contents);
            return;
        }
        if (soon && !sweep.Left && StopAtEdge(ref tr, q, sweep, low, high, id, contents))
            return;
        if (ThinCrossing.Box(q.Start, q.End, low, high, out var at) && ThinCrossing.GoesPast(tr, at, true))
            StopAtCrossing(ref tr, q, sweep, low, high, at, id, contents);
    }

    private static bool StopAtEdge(ref TraceResult tr, in TraceQuery q, in SweepInterval sweep, in Vector3 low, in Vector3 high, int id, uint contents)
    {
        var edge = new SweepEdge(sweep);
        return edge.Cross(Vector3.UnitX, q.Start.X, q.End.X, low.X, high.X) &&
            edge.Cross(Vector3.UnitY, q.Start.Y, q.End.Y, low.Y, high.Y) &&
            edge.Cross(Vector3.UnitZ, q.Start.Z, q.End.Z, low.Z, high.Z) &&
            edge.Stop(ref tr, q.End - q.Start, q.Mins == q.Maxs, true, id, contents);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StopAtCrossing(ref TraceResult tr, in TraceQuery q, in SweepInterval sweep, in Vector3 low, in Vector3 high, float at, int id, uint contents)
    {
        var side = ThinCrossing.BoxSide(q.Start, q.End, low, high);
        var gap = Vector3.Dot(side, q.Start) - Vector3.Dot(side, side.X + side.Y + side.Z > 0f ? high : low);
        var atStart = gap <= SurfaceEpsilon + SweepEdge.Slack;
        if (!ThinCrossing.GoesPast(tr, at, atStart))
            return;
        var fraction = atStart ? MathF.Min(sweep.In, tr.Fraction) : sweep.In;
        sweep.Stop(ref tr, id, contents);
        if (!atStart)
            return;
        tr.Fraction = fraction;
        tr.Normal = side;
        tr.Sure = HitSure.Touches;
        tr.Touch = at;
    }

    // At an edge where the sweep stops it: in front of another side than the one it is stopped by.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool AtEdge(in TraceQuery q, in SweepInterval sweep, in Vector3 low, in Vector3 high)
    {
        var at = q.Start + (q.End - q.Start) * sweep.In;
        var x = at.X < low.X || at.X > high.X;
        var y = at.Y < low.Y || at.Y > high.Y;
        var z = at.Z < low.Z || at.Z > high.Z;
        return (x && y) || (z && (x || y));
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
