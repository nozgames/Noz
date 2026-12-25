//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class PoseLayers3DTests
{
    // hips 0 -> spine 1 -> chest 2 -> { arm 3 -> forearm 4 -> hand 5 }, hips -> leg 6
    private static readonly int[] Parents = [-1, 0, 1, 2, 3, 4, 0];

    private static JointPose At(float x, float y, float z) => new(new Vector3(x, y, z), Quaternion.Identity, Vector3.One);

    private static JointPose[] Chain() =>
    [
        At(0f, 1f, 0f),         // hips
        At(0f, 0.2f, 0f),       // spine
        At(0f, 0.3f, 0f),       // chest
        At(0.2f, 0.1f, 0f),     // arm (shoulder)
        At(0.3f, 0f, 0f),       // forearm (elbow), upper arm 0.3 m
        At(0.25f, 0f, 0f),      // hand (wrist), forearm 0.25 m
        At(0f, -0.1f, 0f),      // leg
    ];

    private static void Forward(ReadOnlySpan<JointPose> local, Span<Matrix4x4> world)
    {
        for (var j = 0; j < local.Length; j++)
            world[j] = local[j].ToMatrix() * (Parents[j] < 0 ? Matrix4x4.Identity : world[Parents[j]]);
    }

    [Fact]
    public void AJointIsScaledThenTurnedThenMoved()
    {
        var turn = Quaternion.Normalize(new Quaternion(0.3f, -0.5f, 0.2f, 0.7f));
        var joint = new JointPose(new Vector3(0.4f, -1.2f, 3f), turn, new Vector3(1.5f, 0.5f, 2f));
        Assert.Equal(Matrix4x4.CreateScale(joint.Scale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(joint.Translation), joint.ToMatrix());
    }

    [Fact]
    public void LayerWeightCoversTheSubtreeOnly()
    {
        var weights = new float[Parents.Length];
        PoseLayers3D.SetLayerWeight(Parents, weights, 1, 0.3f);
        PoseLayers3D.SetLayerWeight(Parents, weights, 2, 1f);
        Assert.Equal([0f, 0.3f, 1f, 1f, 1f, 1f, 0f], weights);
        Assert.True(PoseLayers3D.IsDescendant(Parents, 5, 2));
        Assert.False(PoseLayers3D.IsDescendant(Parents, 6, 2));
    }

    [Fact]
    public void BlendMaskedUsesPerJointWeights()
    {
        var to = Chain();
        var from = Chain();
        for (var j = 0; j < from.Length; j++)
            from[j].Translation += new Vector3(1f, 0f, 0f);
        float[] weights = [0f, 0.5f, 1f, 1f, 1f, 1f, 0f];
        PoseLayers3D.BlendMasked(to, from, weights, 0.5f);
        Assert.Equal(Chain()[0].Translation, to[0].Translation);
        Assert.Equal(Chain()[1].Translation.X + 0.25f, to[1].Translation.X, 5);
        Assert.Equal(Chain()[2].Translation.X + 0.5f, to[2].Translation.X, 5);
        Assert.Equal(Chain()[6].Translation, to[6].Translation);
    }

    [Fact]
    public void FromToTurnsOneDirectionOntoAnother()
    {
        var q = PoseLayers3D.FromTo(new Vector3(1, 0, 0), new Vector3(0, 0, -2));
        var v = Vector3.Transform(Vector3.UnitX, q);
        Assert.True(Vector3.Distance(v, -Vector3.UnitZ) < 1e-5f);
        // Opposite directions still give a half turn.
        q = PoseLayers3D.FromTo(Vector3.UnitY, -Vector3.UnitY);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, q), -Vector3.UnitY) < 1e-5f);
    }

    [Fact]
    public void SetAndRotateInModelSpace()
    {
        var local = Chain();
        local[2].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f);
        var world = new Matrix4x4[local.Length];
        Forward(local, world);

        // A model-space rotation lands as that rotation, whatever the parents do.
        var wanted = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f);
        PoseLayers3D.SetModelRotation(ref local[3], world[2], wanted);
        Forward(local, world);
        var got = PoseLayers3D.RotationOf(world[3]);
        Assert.True(MathF.Abs(Quaternion.Dot(got, wanted)) > 0.99999f);

        // A model-space turn applies after the current rotation.
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.3f);
        PoseLayers3D.RotateInModel(ref local[3], world[2], turn);
        Forward(local, world);
        got = PoseLayers3D.RotationOf(world[3]);
        Assert.True(MathF.Abs(Quaternion.Dot(got, Quaternion.Concatenate(wanted, turn))) > 0.99999f);
    }

    [Fact]
    public void TwoBoneReachesTheTargetKeepsLengthsAndBendsTowardThePole()
    {
        var local = Chain();
        var world = new Matrix4x4[local.Length];
        Forward(local, world);
        var shoulder = world[3].Translation;
        var target = shoulder + new Vector3(0.15f, -0.1f, -0.35f);      // in reach (0.55 m)
        var pole = shoulder + new Vector3(0f, -1f, 0.2f);                // elbow down
        var end = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
        PoseLayers3D.SolveTwoBone(local, world, world[2], 3, 4, 5, target, pole, end, setEndRotation: true, weight: 1f);
        Forward(local, world);

        Assert.True(Vector3.Distance(world[5].Translation, target) < 1e-4f, $"{world[5].Translation} vs {target}");
        Assert.Equal(0.3f, Vector3.Distance(world[3].Translation, world[4].Translation), 4);
        Assert.Equal(0.25f, Vector3.Distance(world[4].Translation, world[5].Translation), 4);
        Assert.True(world[4].Translation.Y < (world[3].Translation.Y + target.Y) * 0.5f, "elbow toward the pole");
        Assert.True(MathF.Abs(Quaternion.Dot(PoseLayers3D.RotationOf(world[5]), end)) > 0.9999f);
        // The shoulder itself did not move.
        Assert.True(Vector3.Distance(shoulder, world[3].Translation) < 1e-6f);
    }

    [Fact]
    public void TwoBoneClampsAnOutOfReachTargetAndBlendsByWeight()
    {
        var local = Chain();
        var world = new Matrix4x4[local.Length];
        Forward(local, world);
        var shoulder = world[3].Translation;
        var far = shoulder + new Vector3(0f, 0f, -2f);
        PoseLayers3D.SolveTwoBone(local, world, world[2], 3, 4, 5, far, shoulder + Vector3.UnitY, Quaternion.Identity, false, 1f);
        Forward(local, world);
        var reach = Vector3.Distance(shoulder, world[5].Translation);
        Assert.InRange(reach, 0.54f, 0.55f);
        Assert.True(Vector3.Normalize(world[5].Translation - shoulder).Z < -0.999f);

        // Half weight: each joint half way between its pose and the solve, so the hand is part
        // of the way there.
        local = Chain();
        Forward(local, world);
        var before = world[5].Translation;
        var target = shoulder + new Vector3(0f, -0.3f, -0.3f);
        PoseLayers3D.SolveTwoBone(local, world, world[2], 3, 4, 5, target, shoulder - Vector3.UnitY, Quaternion.Identity, false, 0.5f);
        Forward(local, world);
        var half = world[5].Translation;
        Assert.True(Vector3.Distance(half, target) < Vector3.Distance(before, target) - 0.1f);
        Assert.True(Vector3.Distance(half, target) > 0.05f);
    }

    [Fact]
    public void TwoBoneWeightStartsFromThePoseWithoutAPop()
    {
        // The arm bent with its elbow back, a pole below: as the weight leaves 0 nothing jumps,
        // not even the elbow (only the target used to be blended: the elbow went straight to
        // the pole's plane).
        var start = Chain();
        start[3].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.4f);
        start[4].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -1.2f);
        var world = new Matrix4x4[start.Length];
        Forward(start, world);
        var shoulder = world[3].Translation;
        var target = shoulder + new Vector3(0.1f, -0.25f, -0.3f);
        var pole = shoulder + new Vector3(0f, -1f, 0f);
        var previous = (JointPose[])start.Clone();
        for (var i = 1; i <= 100; i++)
        {
            var local = (JointPose[])start.Clone();
            Forward(local, world);
            PoseLayers3D.SolveTwoBone(local, world, world[2], 3, 4, 5, target, pole, Quaternion.Identity, false, i / 100f);
            for (var j = 3; j <= 4; j++)
            {
                var turn = 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(previous[j].Rotation, local[j].Rotation)))) * (180f / MathF.PI);
                Assert.True(turn < 3f, $"joint {j} turns {turn} degrees at weight {i / 100f}");
            }
            previous = local;
        }
        Forward(previous, world);
        Assert.True(Vector3.Distance(world[5].Translation, target) < 1e-4f);
    }
}
