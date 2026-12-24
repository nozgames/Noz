//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The engine's ragdoll solver (src/NoZ.Graphics3D/Ragdoll) on a plain capsule chain: four
//  bones lying along +X a metre up, each with a 0.5 m capsule and a ball joint to the one
//  before. Dropped on RagdollCollision.Plane's floor it lands, keeps its links and sleeps; an
//  impulse moves the body it lands nearest most; settings without a step step nothing; a step
//  allocates nothing.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public unsafe class RagdollSimTests
{
    private const int Bones = 4;
    private const float BoneLength = 0.5f;
    private const float Radius = 0.08f;

    internal static RagdollRig Chain()
    {
        var names = new string[Bones];
        var parents = new int[Bones];
        var inverseBind = new Matrix4x4[Bones];
        var rest = new JointPose[Bones];
        var bodies = new RagdollBody[Bones];
        var joints = new RagdollJoint[Bones];
        var turn = Matrix4x4.CreateRotationZ(-MathF.PI / 2f);      // the bone's Y along +X
        for (var j = 0; j < Bones; j++)
        {
            names[j] = "link" + j;
            parents[j] = j - 1;
            var world = turn * Matrix4x4.CreateTranslation(j * BoneLength, 1f, 0f);
            Matrix4x4.Invert(world, out inverseBind[j]);
            rest[j] = new JointPose(j == 0 ? new Vector3(0f, 1f, 0f) : new Vector3(0f, BoneLength, 0f),
                j == 0 ? Quaternion.CreateFromRotationMatrix(turn) : Quaternion.Identity, Vector3.One);
            bodies[j] = new RagdollBody { Bone = j, Radius = Radius, EndRadius = Radius, Length = BoneLength, Mass = 2f };
            joints[j] = j == 0 ? default : new RagdollJoint
            {
                Type = RagdollJointType.Ball, Axis = Vector3.UnitY, SwingAngle = 60f * MathF.PI / 180f,
                MinAngle = -30f * MathF.PI / 180f, MaxAngle = 30f * MathF.PI / 180f,
            };
        }
        var data = new RagdollData(bodies, joints, parents, inverseBind);
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, Array.Empty<SkinnedVertex3D>(), Array.Empty<uint>(), names, parents, inverseBind, rest, Matrix4x4.Identity,
            Array.Empty<AnimationClip3D>(), new Vector3(-0.2f, 0f, -0.2f), new Vector3(Bones * BoneLength + 0.2f, 1.2f, 0.2f), null, data);
        stream.Position = 0;
        var mesh = SkinnedMesh.Read(stream, "chain");
        var rig = RagdollRig.Build(mesh, mesh.Ragdoll!);
        Assert.NotNull(rig);
        return rig!;
    }

    internal static Ragdoll AtRest(RagdollRig rig)
    {
        var bind = new Matrix4x4[rig.JointCount];
        if (rig.Mesh == null)
            bind[0] = rig.StaticBind;       // RagdollRig.ForProp's one joint
        else
            for (var j = 0; j < bind.Length; j++)
                Matrix4x4.Invert(rig.Mesh.InverseBindMatrices[j], out bind[j]);
        var r = new Ragdoll { Scale = 1f };
        RagdollSim.PlaceFromPose(ref r, rig, bind, Matrix4x4.Identity);
        r.Prev = r.Pos;
        RagdollSim.CaptureTwist(ref r, rig, bind, Matrix4x4.Identity);
        return r;
    }

    [Fact]
    public void Chain_IsOneParticlePerJointPlusTheTip()
    {
        var rig = Chain();
        Assert.Equal(Bones, rig.BodyCount);
        Assert.Equal(Bones + 1, rig.PointCount);
        Assert.Equal(Bones - 1, rig.Joints.Length);
        Assert.Equal(Bones, rig.Links.Length);
        var r = AtRest(rig);
        for (var i = 0; i < rig.PointCount; i++)
            Assert.True(Vector3.Distance(r.Pos[i], rig.RestPoint[i]) < 1e-5f, $"particle {i} at {r.Pos[i]}, rest {rig.RestPoint[i]}");
    }

    [Fact]
    public void DroppedOnFloor_Lands_KeepsLinks_Sleeps()
    {
        var rig = Chain();
        var settings = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var r = AtRest(rig);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        for (var i = 0; i < rig.PointCount; i++)
            v[i] = new Vector3(0f, 0f, 0.6f * i);       // a slight turn as it falls
        RagdollSim.SetVelocities(ref r, rig, v, settings.StepSeconds);
        for (var f = 0; f < 600 && !r.Sleeping; f++)
            RagdollSim.Advance(ref r, rig, 1f / 60f, settings, world);
        Assert.True(r.Sleeping, $"still awake after {r.Steps} steps");
        for (var i = 0; i < rig.PointCount; i++)
        {
            Assert.True(r.Pos[i].Y >= Radius * 0.5f, $"particle {i} sank to {r.Pos[i].Y:0.000}");
            Assert.True(r.Pos[i].Y < Radius * 2f, $"particle {i} at {r.Pos[i].Y:0.000}: the chain should lie on the floor");
        }
        foreach (var link in rig.Links)
        {
            var length = Vector3.Distance(r.Pos[link.A], r.Pos[link.B]);
            Assert.True(MathF.Abs(length - link.Min) < link.Min * 0.05f, $"link {link.A}-{link.B} {length:0.000} m, rest {link.Min:0.000} m");
        }
    }

    // The flip-flop this used to have: a particle resting on the floor isn't swept into it (the
    // sweep stops short of a surface), so it lost its contact (its plane, its friction) every
    // other step and the body crept. Lying on the floor, every particle touches it every step.
    [Fact]
    public void LyingOnFloor_KeepsEveryContactEveryStep()
    {
        var rig = Chain();
        var settings = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var r = AtRest(rig);
        for (var i = 0; i < rig.PointCount; i++)
            r.Pos[i].Y = Radius + 0.002f;
        r.Prev = r.Pos;
        var all = (1u << rig.PointCount) - 1u;
        RagdollSim.Step(ref r, rig, settings.StepSeconds, settings, world);
        for (var n = 0; n < 60; n++)
        {
            RagdollSim.Step(ref r, rig, settings.StepSeconds, settings, world);
            Assert.True(r.ContactMask == all, $"step {r.Steps}: contacts {r.ContactMask:x}, all {all:x}");
        }
        for (var i = 0; i < rig.PointCount; i++)
            Assert.True(Vector3.Distance(r.Pos[i], r.Prev[i]) < 1e-4f, $"particle {i} still moving {Vector3.Distance(r.Pos[i], r.Prev[i]) / settings.StepSeconds:0.000} m/s");
    }

    // Dropped and turning, it sleeps soon after it lands (its first touch), then steps nothing
    // and stays where it lies; an impulse (AddVelocities) wakes it, and so does its floor going.
    [Fact]
    public void DroppedOnFloor_SleepsSoonAfterLanding_WakesOnAPushOrItsFloorGone()
    {
        var rig = Chain();
        var settings = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var r = AtRest(rig);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        for (var i = 0; i < rig.PointCount; i++)
            v[i] = new Vector3(0.4f, 0f, 0.6f * i);
        RagdollSim.SetVelocities(ref r, rig, v, settings.StepSeconds);
        var landed = -1f;
        var t = 0f;
        const float Frame = 1f / 60f;
        for (; t < 6f && !r.Sleeping; t += Frame)
        {
            RagdollSim.Advance(ref r, rig, Frame, settings, world);
            if (landed < 0f && r.ContactMask != 0) landed = t;
        }
        Assert.True(r.Sleeping, $"still awake after {r.Steps} steps");
        Assert.True(t - landed < 1.5f, $"asleep {t - landed:0.00} s after landing");

        // Asleep: no steps, nothing moves.
        var lying = r;
        for (var f = 0; f < 120; f++)
            Assert.Equal(0, RagdollSim.Advance(ref r, rig, Frame, settings, world));
        Assert.Equal(lying.Steps, r.Steps);
        for (var i = 0; i < rig.PointCount; i++)
            Assert.Equal(lying.Pos[i], r.Pos[i]);

        // A push wakes it.
        v.Clear();
        RagdollSim.ImpulseAt(rig, r.Pos, r.Scale, r.Pos[0], new Vector3(0f, 0f, 8f), v);
        RagdollSim.AddVelocities(ref r, rig, v, settings.StepSeconds);
        Assert.False(r.Sleeping);
        Assert.Equal(1, r.Wakes);
        for (t = 0f; t < 6f && !r.Sleeping; t += Frame)
            RagdollSim.Advance(ref r, rig, Frame, settings, world);
        Assert.True(r.Sleeping, "pushed, it should sleep again");
        Assert.True(r.Pos[0].Z - lying.Pos[0].Z > 0.02f, $"the push moved it {r.Pos[0].Z - lying.Pos[0].Z:0.000} m");

        // Its floor drops away: within a support check it wakes and falls onto the new one.
        plane.Distance = -0.5f;
        var steps = r.Steps;
        for (t = 0f; t < settings.SupportCheckSeconds + 2f * Frame && r.Steps == steps; t += Frame)
            RagdollSim.Advance(ref r, rig, Frame, settings, world);
        Assert.True(r.Steps > steps, "its floor went and it never woke");
        Assert.Equal(2, r.Wakes);
        for (t = 0f; t < 6f && !r.Sleeping; t += Frame)
            RagdollSim.Advance(ref r, rig, Frame, settings, world);
        Assert.True(r.Sleeping);
        for (var i = 0; i < rig.PointCount; i++)
            Assert.True(r.Pos[i].Y < -0.5f + Radius * 2f, $"particle {i} at {r.Pos[i].Y:0.000}: it should lie on the lower floor");
    }

    [Fact]
    public void ImpulseAt_MovesTheNearestBodyMost()
    {
        var rig = Chain();
        var settings = new RagdollSettings { Gravity = 0f };
        var r = AtRest(rig);
        var start = r;
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        ref readonly var last = ref rig.Bodies[Bones - 1];
        var at = (r.Pos[last.Head] + r.Pos[last.Tail]) * 0.5f;
        RagdollSim.ImpulseAt(rig, r.Pos, r.Scale, at, new Vector3(0f, 0f, 10f), v, settings.SpreadPoints);
        Assert.True(v[last.Tail].Z > 0f && v[last.Head].Z > 0f);
        RagdollSim.SetVelocities(ref r, rig, v, settings.StepSeconds);
        for (var f = 0; f < 6; f++)
            RagdollSim.Advance(ref r, rig, 1f / 60f, settings, RagdollCollision.None);
        float Moved(int body) => ((r.Pos[rig.Bodies[body].Head] + r.Pos[rig.Bodies[body].Tail]) * 0.5f -
                                  (start.Pos[rig.Bodies[body].Head] + start.Pos[rig.Bodies[body].Tail]) * 0.5f).Z;
        for (var b = 0; b < Bones - 1; b++)
            Assert.True(Moved(Bones - 1) > Moved(b), $"the hit body moved {Moved(Bones - 1):0.000} m, body {b} {Moved(b):0.000} m");
        Assert.True(Moved(Bones - 1) > 0.05f, $"the hit body moved {Moved(Bones - 1):0.000} m");
    }

    [Fact]
    public void BlastAt_PushesAwayFromTheCentre()
    {
        var rig = Chain();
        var r = AtRest(rig);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        RagdollSim.BlastAt(rig, r.Pos, new Vector3(1f, 0f, 0f), 3f, 50f, v);
        for (var i = 0; i < rig.PointCount; i++)
            Assert.True(Vector3.Dot(v[i], r.Pos[i] - new Vector3(1f, 0f, 0f)) > 0f, $"particle {i} pushed {v[i]}");
    }

    // `default` settings have no step (StepSeconds 0, MaxSteps 0): Advance steps nothing and
    // returns (it looped forever before), the state untouched.
    [Fact]
    public void Advance_WithoutAStep_StepsNothing()
    {
        var rig = Chain();
        var r = AtRest(rig);
        var start = r;
        Assert.Equal(0, RagdollSim.Advance(ref r, rig, 1f / 60f, default, RagdollCollision.None));
        Assert.Equal(0, RagdollSim.Advance(ref r, rig, 1f / 60f, new RagdollSettings { MaxSteps = 0 }, RagdollCollision.None));
        Assert.Equal(0, RagdollSim.Advance(ref r, rig, 1f / 60f, new RagdollSettings { StepSeconds = float.NaN }, RagdollCollision.None));
        Assert.Equal(0, r.Steps);
        Assert.Equal(start.Accum, r.Accum);
        for (var i = 0; i < rig.PointCount; i++)
            Assert.Equal(start.Pos[i], r.Pos[i]);
        Assert.True(RagdollSim.Advance(ref r, rig, 1f / 60f, RagdollSettings.Default, RagdollCollision.None) > 0);
    }

    [Fact]
    public void Step_AllocatesNothing()
    {
        var rig = Chain();
        var settings = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        var r = AtRest(rig);
        RagdollSim.Advance(ref r, rig, 1f / 60f, settings, world);      // JIT
        r = AtRest(rig);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var f = 0; f < 240; f++)
        {
            if (f == 120)
            {
                v.Clear();
                RagdollSim.ImpulseAt(rig, r.Pos, r.Scale, r.Pos[0], new Vector3(5f, 20f, 0f), v);
                RagdollSim.BlastAt(rig, r.Pos, Vector3.Zero, 4f, 40f, v);
                RagdollSim.SetVelocities(ref r, rig, v, settings.StepSeconds);
                RagdollSim.Wake(ref r);
            }
            RagdollSim.Advance(ref r, rig, 1f / 60f, settings, world);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(r.Steps > 60, $"{r.Steps} steps");
        Assert.Equal(0, allocated);
    }
}
