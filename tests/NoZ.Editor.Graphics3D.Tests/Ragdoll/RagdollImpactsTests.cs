//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  RagdollImpacts on RagdollSimTests' capsule chain: the killing hit is the newest near the death
//  and every hit within HitWindow before it stacks with it (older ones don't); a blast pushes
//  only when it went off in its window and its reach meets the body; Release places a pose,
//  gives it the inherited velocity plus the push; a spread shot's pellets lie in its cone and
//  are the same for the same seed; nothing allocates.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public unsafe class RagdollImpactsTests
{
    private static Vector3 Sum(RagdollRig rig, ReadOnlySpan<Vector3> v)
    {
        var p = Vector3.Zero;
        for (var i = 0; i < rig.PointCount; i++) p += v[i] / rig.InverseMass[i];
        return p;
    }

    [Fact]
    public void HitsWithinTheWindowBeforeTheKillStack()
    {
        var rig = RagdollSimTests.Chain();
        var r = RagdollSimTests.AtRest(rig);
        var s = new RagdollSettings();
        var at = r.Pos[1];
        RagdollImpact[] impacts =
        [
            RagdollImpact.Hit(9.0f, at, Vector3.UnitZ, 10f),            // long before the kill: left out
            RagdollImpact.Hit(9.88f, at, Vector3.UnitZ, 10f),           // 120 ms before the kill: stacks
            RagdollImpact.Hit(10.0f, at, Vector3.UnitZ, 10f),           // the kill
        ];
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        v.Clear();
        var result = RagdollImpacts.Push(rig, r, impacts, 10.05f, 10.1f, s, v);
        Assert.True(result.Killed);
        Assert.Equal(10f, result.KillTime);
        Assert.Equal(2, result.Hits);
        Assert.Equal(0, result.Blasts);
        // Momentum is the impulses' sum (each spread over the nearest particles by mass).
        Assert.Equal(20f, Sum(rig, v).Z, 3);

        // A hit long before the death (older than HitKeep) is no kill: nothing pushes.
        v.Clear();
        result = RagdollImpacts.Push(rig, r, [RagdollImpact.Hit(9f, at, Vector3.UnitZ, 10f)], 10f, 10f, s, v);
        Assert.False(result.Killed);
        Assert.Equal(Vector3.Zero, Sum(rig, v));

        // The window is a setting.
        s.HitWindow = 0.05f;
        v.Clear();
        result = RagdollImpacts.Push(rig, r, impacts, 10.05f, 10.1f, s, v);
        Assert.Equal(1, result.Hits);
    }

    [Fact]
    public void ABlastPushesOnlyInItsWindowAndReach()
    {
        var rig = RagdollSimTests.Chain();
        var r = RagdollSimTests.AtRest(rig);
        var s = new RagdollSettings();
        var below = new Vector3(0.75f, 0.2f, 0f);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];

        v.Clear();
        var result = RagdollImpacts.Push(rig, r, [RagdollImpact.Blast(9.95f, below, 100f, 3f)], 10f, 10.05f, s, v);
        Assert.Equal(1, result.Blasts);
        Assert.False(result.Killed);
        Assert.True(Sum(rig, v).Y > 0f, "thrown up, away from below");

        // Too early, after the release, out of reach.
        foreach (var blast in (RagdollImpact[])[RagdollImpact.Blast(9.8f, below, 100f, 3f), RagdollImpact.Blast(10.1f, below, 100f, 3f), RagdollImpact.Blast(10f, below + new Vector3(0f, 0f, 9f), 100f, 3f)])
        {
            v.Clear();
            Assert.Equal(0, RagdollImpacts.Push(rig, r, [blast], 10f, 10.05f, s, v).Blasts);
            Assert.Equal(Vector3.Zero, Sum(rig, v));
        }
        Assert.False(RagdollImpacts.Apply(rig, r, RagdollImpact.Blast(0f, below + new Vector3(0f, 0f, 9f), 100f, 3f), s, v));
        Assert.True(RagdollImpacts.Apply(rig, r, RagdollImpact.Hit(0f, r.Pos[0], Vector3.UnitX, 5f), s, v));
    }

    [Fact]
    public void ReleasePlacesThePoseWithItsVelocityAndThePush()
    {
        var rig = RagdollSimTests.Chain();
        var bind = new Matrix4x4[rig.Mesh!.JointCount];
        for (var j = 0; j < bind.Length; j++) Matrix4x4.Invert(rig.Mesh!.InverseBindMatrices[j], out bind[j]);
        var s = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var place = Matrix4x4.CreateTranslation(0f, 0.5f, 0f);
        var inherited = new Vector3(2f, 0f, 0f);

        var still = new Ragdoll { Scale = 1f };
        RagdollImpacts.Release(ref still, rig, bind, place, inherited, [], 1f, 1f, s, world);
        var pushed = new Ragdoll { Scale = 1f };
        var result = RagdollImpacts.Release(ref pushed, rig, bind, place, inherited, [RagdollImpact.Hit(1f, rig.RestPoint[2] + new Vector3(0f, 0.5f, 0f), Vector3.UnitZ, 8f)], 1f, 1f, s, world);
        Assert.Equal(1, result.Hits);
        for (var i = 0; i < rig.PointCount; i++)
        {
            Assert.True(Vector3.Distance(rig.RestPoint[i] + new Vector3(0f, 0.5f, 0f), still.Pos[i]) < 1e-5f);
            var velocity = (still.Pos[i] - still.Prev[i]) / s.StepSeconds;
            Assert.True(Vector3.Distance(inherited, velocity) < 1e-3f, $"particle {i}: {velocity}");
        }
        var gained = Vector3.Zero;
        for (var i = 0; i < rig.PointCount; i++) gained += (pushed.Pos[i] - pushed.Prev[i] - (still.Pos[i] - still.Prev[i])) / s.StepSeconds / rig.InverseMass[i];
        Assert.Equal(8f, gained.Z, 2);

        // Under the floor: pulled out of it from the root's middle.
        var sunk = new Ragdoll { Scale = 1f };
        RagdollImpacts.Place(ref sunk, rig, bind, Matrix4x4.CreateTranslation(0f, -1.05f, 0f), world, new Vector3(0f, 1f, 0f));
        for (var i = 0; i < rig.PointCount; i++)
            Assert.True(sunk.Pos[i].Y >= RagdollSim.Radius(rig, sunk, i) - 1e-3f, $"particle {i} at {sunk.Pos[i].Y}");
    }

    [Fact]
    public void SpreadPelletsLieInTheCone_SeededTheSame()
    {
        var aim = Vector3.Normalize(new Vector3(0.3f, -0.2f, -1f));
        const float cone = 4.5f;
        var cos = MathF.Cos((cone * 1.05f) * MathF.PI / 180f * MathF.Sqrt(2f));
        for (var k = 0; k < 8; k++)
        {
            var d = RagdollImpacts.SpreadDirection(aim, cone, 8, k, 77u);
            Assert.Equal(1f, d.Length(), 4);
            Assert.True(Vector3.Dot(d, aim) >= cos, $"pellet {k} outside the cone");
            Assert.Equal(d, RagdollImpacts.SpreadDirection(aim, cone, 8, k, 77u));
            if (k == 0) Assert.True(Vector3.Dot(d, aim) > MathF.Cos(cone * 0.3f * MathF.PI / 180f), "the middle pellet");
        }
        Assert.NotEqual(RagdollImpacts.SpreadDirection(aim, cone, 8, 3, 77u), RagdollImpacts.SpreadDirection(aim, cone, 8, 3, 78u));
        Assert.Equal(aim, RagdollImpacts.SpreadDirection(aim, cone, 1, 0, 5u));
    }

    [Fact]
    public void PushAndReleaseAllocateNothing()
    {
        var rig = RagdollSimTests.Chain();
        var bind = new Matrix4x4[rig.Mesh!.JointCount];
        for (var j = 0; j < bind.Length; j++) Matrix4x4.Invert(rig.Mesh!.InverseBindMatrices[j], out bind[j]);
        var s = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var impacts = new[]
        {
            RagdollImpact.Hit(1f, rig.RestPoint[1], Vector3.UnitZ, 30f),
            RagdollImpact.Hit(0.95f, rig.RestPoint[3], Vector3.UnitX, 30f),
            RagdollImpact.Blast(0.98f, Vector3.Zero, 200f, 6f),
        };
        var r = new Ragdoll { Scale = 1f };
        RagdollImpacts.Release(ref r, rig, bind, Matrix4x4.Identity, Vector3.UnitX, impacts, 1f, 1.05f, s, world, Vector3.UnitY);     // JIT
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var n = 0; n < 100; n++)
        {
            r = new Ragdoll { Scale = 1f };
            RagdollImpacts.Release(ref r, rig, bind, Matrix4x4.Identity, Vector3.UnitX, impacts, 1f, 1.05f, s, world, Vector3.UnitY);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
