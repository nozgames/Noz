//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Engine.Tests;

// CollisionWorld is one for the process.
[Collection("Alone")]
public class CollisionTests
{
    private const uint Solid = 1, Clip = 2, Body = 4;
    private const float Eps = BoxTrace.SurfaceEpsilon;
    private static readonly Vector3 Point = Vector3.Zero;
    private static readonly Vector3 HalfMeter = new(0.5f);

    public CollisionTests()
    {
        if (!CollisionWorld.IsInitialized)
            CollisionWorld.Init(256);
        CollisionWorld.Clear();
    }

    [Fact]
    public void Trace_EmptyWorld_Misses()
    {
        CollisionWorld.Trace(out var tr, new Vector3(0, 0, 0), new Vector3(10, 0, 0), -HalfMeter, HalfMeter, uint.MaxValue);
        Assert.Equal(1f, tr.Fraction);
        Assert.Equal(new Vector3(10, 0, 0), tr.EndPos);
        Assert.False(tr.StartSolid);
        Assert.Equal(TraceResult.NoHit, tr.HitId);
    }

    [Fact]
    public void Trace_Point_HitsBoxFace()
    {
        CollisionWorld.AddBox(new Vector3(2, -1, -1), new Vector3(3, 1, 1), 7, Solid);
        CollisionWorld.Trace(out var tr, new Vector3(0, 0, 0), new Vector3(5, 0, 0), Point, Point, uint.MaxValue);
        Assert.True(tr.Hit);
        Assert.Equal(7, tr.HitId);
        Assert.Equal(-Vector3.UnitX, tr.Normal);
        Assert.Equal(2f - Eps, tr.EndPos.X, 4);
        Assert.Equal((2f - Eps) / 5f, tr.Fraction, 5);
    }

    [Fact]
    public void Trace_Box_StopsAtExtentsAndBacksOff()
    {
        CollisionWorld.AddBox(new Vector3(2, -1, -1), new Vector3(3, 1, 1), 1, Solid);
        CollisionWorld.Trace(out var tr, new Vector3(0, 0, 0), new Vector3(5, 0, 0), -HalfMeter, HalfMeter, uint.MaxValue);
        Assert.Equal(1.5f - Eps, tr.EndPos.X, 4);
        Assert.True(tr.EndPos.X + 0.5f < 2f, "mover must stop short of the surface");
    }

    [Fact]
    public void Trace_ChoosesNearestOfTwoBoxes()
    {
        CollisionWorld.AddBox(new Vector3(6, -1, -1), new Vector3(7, 1, 1), 2, Solid);
        CollisionWorld.AddBox(new Vector3(3, -1, -1), new Vector3(4, 1, 1), 1, Solid);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(10, 0, 0), Point, Point, uint.MaxValue);
        Assert.Equal(1, tr.HitId);
    }

    [Fact]
    public void Trace_StartInsideAndStayInside_IsAllSolid()
    {
        CollisionWorld.AddBox(new Vector3(-5, -5, -5), new Vector3(5, 5, 5), 3, Solid);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(1, 0, 0), -HalfMeter, HalfMeter, uint.MaxValue);
        Assert.True(tr.StartSolid);
        Assert.True(tr.AllSolid);
        Assert.Equal(0f, tr.Fraction);
        Assert.Equal(Vector3.Zero, tr.EndPos);
    }

    [Fact]
    public void Trace_StartInsideAndLeave_IsStartSolidOnly()
    {
        CollisionWorld.AddBox(new Vector3(-1, -1, -1), new Vector3(1, 1, 1), 3, Solid);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(5, 0, 0), Point, Point, uint.MaxValue);
        Assert.True(tr.StartSolid);
        Assert.False(tr.AllSolid);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Trace_GrazingAlongFaceAtBackoffDistance_DoesNotHit()
    {
        // Floor top at y = 0; a box resting the usual epsilon above it slides along it.
        CollisionWorld.AddBox(new Vector3(-50, -1, -50), new Vector3(50, 0, 50), 1, Solid);
        var start = new Vector3(0, 0.5f + Eps, 0);
        CollisionWorld.Trace(out var tr, start, start + new Vector3(10, 0, 3), -HalfMeter, HalfMeter, uint.MaxValue);
        Assert.False(tr.StartSolid);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Trace_DiagonalIntoCorner_HitsAxisFace()
    {
        CollisionWorld.AddBox(new Vector3(1, -1, 1), new Vector3(2, 1, 2), 1, Solid);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(3, 0, 3), Point, Point, uint.MaxValue);
        Assert.True(tr.Hit);
        Assert.True(tr.Normal == -Vector3.UnitX || tr.Normal == -Vector3.UnitZ);
        Assert.True(tr.EndPos.X < 1f && tr.EndPos.Z < 1f);
    }

    [Fact]
    public void Trace_PastCorner_Misses()
    {
        CollisionWorld.AddBox(new Vector3(1, -1, 1), new Vector3(2, 1, 2), 1, Solid);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(3, 0, 0.9f), Point, Point, uint.MaxValue);
        Assert.Equal(1f, tr.Fraction);
    }

    [Fact]
    public void Trace_MaskAndIgnoreId_FilterShapes()
    {
        CollisionWorld.AddBox(new Vector3(2, -1, -1), new Vector3(3, 1, 1), 1, Clip);
        CollisionWorld.Trace(out var tr, Vector3.Zero, new Vector3(5, 0, 0), Point, Point, Solid);
        Assert.Equal(1f, tr.Fraction);

        ReadOnlySpan<CollisionShape> dynamicShapes =
        [
            CollisionShape.Box(new Vector3(1, -1, -1), new Vector3(1.5f, 1, 1), 5, Body),
        ];
        CollisionWorld.Trace(out tr, Vector3.Zero, new Vector3(5, 0, 0), Point, Point, uint.MaxValue, dynamicShapes, 5);
        Assert.Equal(1, tr.HitId);
        CollisionWorld.Trace(out tr, Vector3.Zero, new Vector3(5, 0, 0), Point, Point, uint.MaxValue, dynamicShapes, TraceResult.NoHit);
        Assert.Equal(5, tr.HitId);
    }

    [Fact]
    public void PointContentsAndTestBox()
    {
        CollisionWorld.AddBox(new Vector3(0, 0, 0), new Vector3(1, 1, 1), 1, Solid);
        CollisionWorld.AddBox(new Vector3(0.5f, 0, 0), new Vector3(2, 1, 1), 2, Clip);
        Assert.Equal(Solid | Clip, CollisionWorld.PointContents(new Vector3(0.75f, 0.5f, 0.5f)));
        Assert.Equal(0u, CollisionWorld.PointContents(new Vector3(5, 5, 5)));
        Assert.True(CollisionWorld.TestBox(new Vector3(-0.2f, 0.5f, 0.5f), -HalfMeter, HalfMeter, Solid));
        Assert.False(CollisionWorld.TestBox(new Vector3(-2f, 0.5f, 0.5f), -HalfMeter, HalfMeter, Solid));
    }
}
