//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A cloth that hangs behind a leg, and the leg swings back into the place where it rests.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Swing3DTests
{
    private const int Leg = 1, Cloth = 2;
    private const float Radius = 0.1f, Thick = 0.02f, Behind = 0.16f;

    // The nearest the cloth's end comes to the leg's middle line while the leg goes back by `turn` and stays there.
    private static float Nearest(bool firm, bool pushes = false, float behind = Behind, float turn = 0.5f)
    {
        int[] parents = [-1, 0, 0];
        JointPose[] rest =
        [
            new() { Translation = new Vector3(0f, 1f, 0f), Rotation = Quaternion.Identity, Scale = Vector3.One },
            new() { Rotation = Quaternion.Identity, Scale = Vector3.One },
            new() { Translation = new Vector3(0f, 0.1f, -behind), Rotation = Quaternion.Identity, Scale = Vector3.One },
        ];
        var rig = new SwingRig(parents, rest, Matrix4x4.Identity, [default, default, new Vector3(0f, -0.5f, 0f)]);
        Assert.True(rig.AddBody(new SwingBody { Joint = Leg, To = new Vector3(0f, -0.8f, 0f), Radius = Radius, Pushes = pushes }));
        Assert.True(rig.Add(new SwingBone { Joint = Cloth, Rate = 1.5f, Damp = 0.4f, Weight = 0.2f, Follows = 0.3f, Most = 1.2f, Thick = Thick, Past = 1u, Firm = firm }));

        var state = new SwingState();
        var pose = new JointPose[3];
        var nearest = float.MaxValue;
        for (var frame = 0; frame < 60; frame++)
        {
            rest.CopyTo(pose, 0);
            var back = Quaternion.CreateFromAxisAngle(Vector3.UnitX, turn * MathF.Min(1f, frame / 12f));
            if (Vector3.Transform(-Vector3.UnitY, back).Z > 0f) back = Quaternion.Conjugate(back);
            pose[Leg].Rotation = back;
            Swing3D.Step(rig, ref state, pose, Vector3.Zero, Quaternion.Identity, 1f / 60f);
            var end = pose[Cloth].Translation + Vector3.Transform(new Vector3(0f, -0.5f, 0f), pose[Cloth].Rotation);
            // In its first frame it hangs as it was modelled, whatever is there.
            if (frame > 0) nearest = MathF.Min(nearest, Swing3D.Distance(Vector3.Zero, Vector3.Transform(new Vector3(0f, -0.8f, 0f), back), end, out _));
        }
        return nearest;
    }

    [Fact]
    public void ALegTakesAFirmClothAlong()
    {
        Assert.InRange(Nearest(true), Radius + Thick - 0.015f, Behind + 0.01f);
        Assert.True(Nearest(false) < Radius, "without Firm it follows its rest: nothing to hold Firm against any more");
    }

    [Fact]
    public void ABodyThatPushesTakesALooseClothAlong() => Assert.InRange(Nearest(false, pushes: true), Radius + Thick - 0.015f, Behind + 0.01f);

    // Modelled into the leg, which stands still: it may stay as deep as that, firm or not, but not in one that pushes.
    [Fact]
    public void OutOfABodyThatPushesItGoesAllTheWay()
    {
        const float into = Radius * 0.8f;
        Assert.InRange(Nearest(false, behind: into, turn: 0f), into - 0.005f, into + 0.005f);
        Assert.InRange(Nearest(true, behind: into, turn: 0f), into - 0.005f, into + 0.005f);
        Assert.InRange(Nearest(false, pushes: true, behind: into, turn: 0f), Radius + Thick - 0.015f, Radius + Thick + 0.015f);
    }
}
