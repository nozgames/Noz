//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class PoseBlend3DTests
{
    private static JointPose Yaw(float degrees, float x = 0f) =>
        new(new Vector3(x, 0f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f), Vector3.One);

    private static float YawOf(in JointPose p)
    {
        var forward = Vector3.Transform(-Vector3.UnitZ, p.Rotation);
        return MathF.Atan2(-forward.X, -forward.Z) * 180f / MathF.PI;
    }

    [Fact]
    public void TwoWayMatchesNlerpAndWeightsNeedNotSumToOne()
    {
        JointPose[] a = [Yaw(0f, 0f)];
        JointPose[] b = [Yaw(60f, 2f)];
        var result = new JointPose[1];
        PoseBlend3D.Blend(result, a, 0.5f, b, 0.5f);
        Assert.Equal(30f, YawOf(result[0]), 2);
        Assert.Equal(1f, result[0].Translation.X, 5);
        Assert.Equal(1f, result[0].Rotation.Length(), 5);

        // 3 : 1 is the same as 0.75 : 0.25.
        PoseBlend3D.Blend(result, a, 3f, b, 1f);
        Assert.Equal(0.5f, result[0].Translation.X, 5);
        var nlerp = Quaternion.Normalize(a[0].Rotation * 0.75f + b[0].Rotation * 0.25f);
        Assert.True(MathF.Abs(Quaternion.Dot(nlerp, result[0].Rotation)) > 0.99999f);
    }

    [Fact]
    public void NWayIsOrderIndependent()
    {
        JointPose[][] poses = [[Yaw(-40f, 1f)], [Yaw(10f, 2f)], [Yaw(35f, 3f)], [Yaw(80f, 4f)]];
        float[] weights = [0.1f, 0.4f, 0.3f, 0.2f];
        var forward = new JointPose[1];
        var backward = new JointPose[1];
        PoseBlend3D.Begin(forward);
        for (var i = 0; i < poses.Length; i++)
            PoseBlend3D.Add(forward, poses[i], weights[i]);
        PoseBlend3D.End(forward, 1f);
        PoseBlend3D.Begin(backward);
        for (var i = poses.Length - 1; i >= 0; i--)
            PoseBlend3D.Add(backward, poses[i], weights[i]);
        PoseBlend3D.End(backward, 1f);
        Assert.True(MathF.Abs(Quaternion.Dot(forward[0].Rotation, backward[0].Rotation)) > 0.99999f);
        Assert.Equal(1f * 0.1f + 2f * 0.4f + 3f * 0.3f + 4f * 0.2f, forward[0].Translation.X, 4);
        // Close to the weighted mean angle for a modest spread.
        Assert.Equal(-40f * 0.1f + 10f * 0.4f + 35f * 0.3f + 80f * 0.2f, YawOf(forward[0]), 0.5f);
    }

    [Fact]
    public void OppositeHemisphereQuaternionsDoNotCancel()
    {
        // q and -q are the same rotation: summed naively they would give zero.
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);
        JointPose[] a = [new(Vector3.Zero, q, Vector3.One)];
        JointPose[] b = [new(Vector3.Zero, -q, Vector3.One)];
        var result = new JointPose[1];
        PoseBlend3D.Blend(result, a, 0.5f, b, 0.5f);
        Assert.True(MathF.Abs(Quaternion.Dot(q, result[0].Rotation)) > 0.99999f);
    }

    [Fact]
    public void AddClipEqualsSampleAndNothingFallsBack()
    {
        // Two joints, three frames at 10 Hz rotating the first joint.
        var samples = new JointPose[6];
        for (var f = 0; f < 3; f++)
        {
            samples[f * 2] = Yaw(f * 20f, f);
            samples[f * 2 + 1] = Yaw(0f, 5f);
        }
        var clip = new AnimationClip3D("turn", 10, 3, 2, 0f, samples);
        var sampled = new JointPose[2];
        clip.Sample(0.13f, loop: false, sampled);
        var acc = new JointPose[2];
        PoseBlend3D.Begin(acc);
        PoseBlend3D.AddClip(acc, clip, 0.13f, loop: false, 0.7f);
        PoseBlend3D.End(acc, 0.7f);
        Assert.True(MathF.Abs(Quaternion.Dot(sampled[0].Rotation, acc[0].Rotation)) > 0.9999f);
        Assert.Equal(sampled[0].Translation.X, acc[0].Translation.X, 4);

        // No weight at all: the fallback pose.
        JointPose[] rest = [Yaw(5f, 9f), Yaw(0f, 8f)];
        PoseBlend3D.Begin(acc);
        PoseBlend3D.AddClip(acc, clip, 0.1f, false, 0f);
        PoseBlend3D.End(acc, 0f, rest);
        Assert.Equal(9f, acc[0].Translation.X);
        Assert.Equal(8f, acc[1].Translation.X);
    }
}
