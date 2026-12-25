//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class ArmTurns3DTests
{
    private const float ToRadians = MathF.PI / 180f;
    private const int Chest = 1, Collar = 0, Upper = 1, Fore = 2, Hand = 3, Cap = 4;       // of a side, from 2 and from 7 on

    // hips 0 -> chest 1 -> two arms straight out, each collar bone, upper arm, forearm, hand, and the cap on the upper arm.
    private static readonly int[] Parents = [-1, 0, 1, 2, 3, 4, 3, 1, 7, 8, 9, 8];
    private static readonly ArmTurns Shared = new() { Cap = 0.45f, Upper = 0.78f };
    private static readonly ArmTurns All = Shared with { Lift = 32f, Aside = 18f, Wrist = 40f, WristGives = 0.35f };

    private static int Joint(int side, int which) => (side == 0 ? 2 : 7) + which;

    // It looks along +Z, so its left is at +X. Every joint's own axes are turned some way at rest.
    private static JointPose[] Rest()
    {
        Vector3[] at = [new(0f, 1f, 0f), new(0f, 0.4f, 0f), new(0.05f, 0.1f, 0f), new(0.15f, 0f, 0f), new(0.28f, 0f, 0f), new(0.25f, 0f, 0f), default, new(-0.05f, 0.1f, 0f), new(-0.15f, 0f, 0f), new(-0.28f, 0f, 0f), new(-0.25f, 0f, 0f), default];
        var (pose, turned) = (new JointPose[at.Length], new Quaternion[at.Length]);
        for (var j = 0; j < at.Length; j++)
        {
            var above = Parents[j] < 0 ? Quaternion.Identity : turned[Parents[j]];
            turned[j] = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.3f * j, 0.2f * j, -0.1f * j));
            pose[j] = new JointPose(Vector3.Transform(at[j], Quaternion.Conjugate(above)), Quaternion.Normalize(Quaternion.Concatenate(turned[j], Quaternion.Conjugate(above))), Vector3.One);
        }
        return pose;
    }

    private static ArmTurnRig Rig(Matrix4x4 root, bool caps = true) =>
        ArmTurnRig.Of(Parents, Rest(), root, new(Joint(0, Upper), Joint(0, Fore), Joint(0, Hand), caps ? Joint(0, Cap) : -1), new(Joint(1, Upper), Joint(1, Fore), Joint(1, Hand), caps ? Joint(1, Cap) : -1))!;

    private static Matrix4x4[] World(JointPose[] pose, Matrix4x4 root)
    {
        var world = new Matrix4x4[pose.Length];
        SkinnedMesh.ComputeWorld(Parents, root, pose, world);
        return world;
    }

    // The joint and all that hangs on it, turned about an axis of the model.
    private static void Turn(JointPose[] pose, int joint, Vector3 axis, float degrees) =>
        PoseLayers3D.RotateInModel(ref pose[joint], World(pose, Matrix4x4.Identity)[Parents[joint]], Quaternion.CreateFromAxisAngle(axis, degrees * ToRadians));

    // Degrees a joint has been turned about X since rest, against the chest, which stays.
    private static float AboutX(Matrix4x4[] world, int joint)
    {
        var by = Quaternion.Concatenate(Quaternion.Conjugate(PoseLayers3D.RotationOf(World(Rest(), Matrix4x4.Identity)[joint])), PoseLayers3D.RotationOf(world[joint]));
        return 2f * MathF.Atan(by.X / by.W) / ToRadians;
    }

    private static void Same(Matrix4x4[] was, Matrix4x4[] now)
    {
        for (var j = 0; j < was.Length; j++) Assert.InRange(Vector3.Distance(was[j].Translation, now[j].Translation), 0f, 1e-5f);
        for (var side = 0; side < 2; side++) Assert.InRange(Spring3D.Between(PoseLayers3D.RotationOf(was[Joint(side, Hand)]), PoseLayers3D.RotationOf(now[Joint(side, Hand)])).Length(), 0f, 1e-3f);
    }

    [Fact]
    public void Off_it_leaves_the_pose_to_the_bit()
    {
        var pose = Rest();
        Turn(pose, Joint(0, Upper), Vector3.UnitX, 130f);
        Turn(pose, Joint(1, Upper), Vector3.UnitZ, -80f);
        var was = pose.ToArray();
        Assert.True(new ArmTurns().Off);
        ArmTurns3D.Apply(Rig(Matrix4x4.Identity), new ArmTurns(), pose, new Matrix4x4[pose.Length]);
        Assert.Equal(was, pose);
    }

    [Theory, InlineData(0, 100f), InlineData(1, 100f), InlineData(0, -150f), InlineData(1, 60f)]
    public void An_arms_twist_is_shared_and_no_joint_moves(int side, float degrees)
    {
        var pose = Rest();
        Turn(pose, Joint(side, Upper), Vector3.UnitX, degrees);
        var was = World(pose, Matrix4x4.Identity);
        ArmTurns3D.Twist(Rig(Matrix4x4.Identity), Shared, pose);
        var now = World(pose, Matrix4x4.Identity);
        Same(was, now);
        Assert.Equal(degrees * 0.45f, AboutX(now, Joint(side, Cap)), 0.05f);
        Assert.Equal(degrees * 0.78f, AboutX(now, Joint(side, Upper)), 0.05f);
        Assert.Equal(degrees, AboutX(now, Joint(side, Fore)), 0.05f);
    }

    [Fact]
    public void An_arm_without_a_cap_keeps_its_twist()
    {
        var pose = Rest();
        Turn(pose, Joint(0, Upper), Vector3.UnitX, 100f);
        var was = pose.ToArray();
        ArmTurns3D.Twist(Rig(Matrix4x4.Identity, caps: false), Shared, pose);
        Assert.Equal(was, pose);
    }

    // Laid the other way round a hand is turned as far, in the left's mirror.
    [Theory, InlineData(0, -120f), InlineData(1, 120f)]
    public void A_wrist_keeps_little_of_its_hands_turn(int side, float degrees)
    {
        var pose = Rest();
        Turn(pose, Joint(side, Hand), side == 0 ? Vector3.UnitX : -Vector3.UnitX, degrees);
        var was = World(pose, Matrix4x4.Identity);
        ArmTurns3D.Twist(Rig(Matrix4x4.Identity), new ArmTurns { Wrist = 40f, WristGives = 0.35f }, pose);
        var now = World(pose, Matrix4x4.Identity);
        Same(was, now);
        var (hand, fore, upper) = (MathF.Abs(AboutX(now, Joint(side, Hand))), MathF.Abs(AboutX(now, Joint(side, Fore))), MathF.Abs(AboutX(now, Joint(side, Upper))));
        Assert.Equal(120f, hand, 0.05f);
        Assert.InRange(hand - fore, 35f, 40.1f);
        Assert.Equal(fore * 0.35f, upper, 0.05f);
    }

    // However the model is turned, and as one side as the other.
    [Theory, InlineData(0, 0f), InlineData(1, 0f), InlineData(0, 180f), InlineData(1, 65f)]
    public void A_collar_bone_goes_with_its_arm_and_a_hand_that_holds_on_stays(int side, float yaw)
    {
        var root = Matrix4x4.CreateRotationY(yaw * ToRadians);
        var pose = Rest();
        Turn(pose, Joint(side, Upper), Vector3.UnitZ, side == 0 ? 80f : -80f);
        // The hand not at the arm's end: else it can't be held.
        Turn(pose, Joint(side, Fore), Vector3.UnitX, 60f);
        var (rig, was) = (Rig(root), World(pose, root));
        var (free, held) = (pose.ToArray(), pose.ToArray());
        ArmTurns3D.Collar(rig, All, side, 0f, free, World(pose, root));
        ArmTurns3D.Collar(rig, All, side, 1f, held, World(pose, root));
        var (now, kept) = (World(free, root), World(held, root));
        float Up(Matrix4x4[] world) => MathF.Asin(Vector3.Normalize(world[Joint(side, Upper)].Translation - world[Joint(side, Collar)].Translation).Y) / ToRadians;
        Assert.Equal(32f, Up(now), 0.05f);
        Assert.Equal(32f, Up(kept), 0.05f);
        Assert.InRange(Spring3D.Between(PoseLayers3D.RotationOf(was[Joint(side, Upper)]), PoseLayers3D.RotationOf(now[Joint(side, Upper)])).Length(), 0f, 1e-3f);
        Assert.True(now[Joint(side, Hand)].Translation.Y > was[Joint(side, Hand)].Translation.Y + 0.05f);
        Assert.InRange(Vector3.Distance(was[Joint(side, Hand)].Translation, kept[Joint(side, Hand)].Translation), 0f, 1e-3f);
        // What the pose has done already is not done again.
        var again = free.ToArray();
        ArmTurns3D.Collar(rig, All, side, 0f, again, World(free, root));
        Assert.Equal(32f, Up(World(again, root)), 0.05f);
    }

    [Fact]
    public void An_arm_that_reaches_ahead_takes_its_collar_bone_ahead()
    {
        for (var side = 0; side < 2; side++)
        {
            var pose = Rest();
            Turn(pose, Joint(side, Upper), Vector3.UnitY, side == 0 ? -90f : 90f);
            ArmTurns3D.Collar(Rig(Matrix4x4.Identity), new ArmTurns { Aside = 18f }, side, 0f, pose, World(pose, Matrix4x4.Identity));
            var world = World(pose, Matrix4x4.Identity);
            var bone = Vector3.Normalize(world[Joint(side, Upper)].Translation - world[Joint(side, Collar)].Translation);
            Assert.Equal(MathF.Sin(18f * ToRadians), bone.Z, 1e-3f);
        }
    }

    [Fact]
    public void Joints_that_are_no_arm_have_no_rig()
    {
        Assert.Null(ArmTurnRig.Of(Parents, Rest(), Matrix4x4.Identity, new(3, 4, 5), new(8, 9, -1)));
        Assert.Null(ArmTurnRig.Of(Parents, Rest(), Matrix4x4.Identity, new(3, 4, 5, Chest), new(8, 9, 10)));
        Assert.Null(ArmTurnRig.Of(Parents, Rest(), Matrix4x4.Identity, new(3, 5, 4), new(8, 9, 10)));
    }

    [Fact]
    public void It_allocates_nothing()
    {
        var (rig, pose, world) = (Rig(Matrix4x4.Identity), Rest(), new Matrix4x4[Parents.Length]);
        Turn(pose, Joint(0, Upper), Vector3.UnitZ, 70f);
        ArmTurns3D.Apply(rig, All, pose, world);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            ArmTurns3D.Collar(rig, All, 0, 0.5f, pose, world);
            ArmTurns3D.Apply(rig, All, pose, world);
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
