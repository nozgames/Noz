//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class SkinnedImportTests
{
    [Fact]
    public void Clip_SampleInterpolatesAndLoops()
    {
        // One joint, translation x = frame index, 3 frames at 10 Hz (0.2 s).
        var samples = new JointPose[3];
        for (var f = 0; f < 3; f++)
            samples[f] = new JointPose(new Vector3(f, 0, 0), Quaternion.Identity, Vector3.One);
        var clip = new AnimationClip3D("x", 10, 3, 1, 0, samples);
        Span<JointPose> pose = stackalloc JointPose[1];

        Assert.Equal(0.2f, clip.Duration, 5);
        clip.Sample(0.05f, loop: true, pose);
        Assert.Equal(0.5f, pose[0].Translation.X, 4);
        clip.Sample(0.25f, loop: true, pose);             // wraps to 0.05
        Assert.Equal(0.5f, pose[0].Translation.X, 4);
        clip.Sample(-0.05f, loop: true, pose);            // wraps to 0.15
        Assert.Equal(1.5f, pose[0].Translation.X, 4);
        clip.Sample(0.25f, loop: false, pose);            // clamps to the last frame
        Assert.Equal(2f, pose[0].Translation.X, 4);
    }

    [Fact]
    public void Pose_BlendTakesShortestArc()
    {
        var a = new JointPose(Vector3.Zero, Quaternion.Identity, Vector3.One);
        // The same 90 degree rotation written with a negated quaternion.
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var b = new JointPose(new Vector3(2, 0, 0), -q, Vector3.One);
        Span<JointPose> to = [a];
        Pose3D.Blend(to, [b], 0.5f);
        AssertNear(new Vector3(1, 0, 0), to[0].Translation);
        var angle = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(to[0].Rotation.W)));
        Assert.Equal(MathF.PI / 4, angle, 3);
    }

    [Fact]
    public void ImportOptions_YawHeightAndBaseGoIntoRootTransform()
    {
        // One joint at the origin; a triangle 1 wide and 2 tall, its bottom at y = 1.
        static SkinnedVertex3D V(float x, float y) => new(new Vector3(x, y, 0), Vector3.UnitZ, default, Vector4.One, 0, 0, 0, 0, new Vector4(1, 0, 0, 0));
        var source = new ImportedSkinnedMesh
        {
            Vertices = [V(0, 1), V(1, 1), V(1, 3)],
            Indices = [0, 1, 2],
            JointNames = ["root"],
            Parents = [-1],
            InverseBindMatrices = [Matrix4x4.Identity],
            RestPose = [new JointPose(Vector3.Zero, Quaternion.Identity, Vector3.One)],
            RootTransform = Matrix4x4.Identity,
            Clips = [],
            BoundsMin = new Vector3(0, 1, 0),
            BoundsMax = new Vector3(1, 3, 0),
        };
        var options = new MeshImportOptions { Yaw = 180, Height = 4, Origin = MeshOrigin.Base };
        var mesh = options.Apply(source);
        // Rest height 2 scaled to 4, bottom at y = 0, centered on X/Z.
        AssertNear(new Vector3(-1, 0, 0), mesh.BoundsMin);
        AssertNear(new Vector3(1, 4, 0), mesh.BoundsMax);
        var rest = mesh.SkinRestPositions();
        AssertNear(new Vector3(1, 0, 0), rest[0]);         // x = 0 of a 1 wide mesh, turned 180
        AssertNear(new Vector3(-1, 4, 0), rest[2]);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = 1e-4f)
    {
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");
    }
}
