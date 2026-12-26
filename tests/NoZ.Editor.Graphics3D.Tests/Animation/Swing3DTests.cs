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

    // A ball of hair against a head, thrown about: that it lies there doesn't hold it fast. How far it turns to the head.
    [Fact]
    public void WhatLiesAgainstABodySwingsAllTheSame()
    {
        static float Furthest(uint past)
        {
            int[] parents = [-1, 0];
            JointPose[] rest = [new() { Translation = new(0f, 1.6f, 0f), Rotation = Quaternion.Identity, Scale = Vector3.One }, new() { Translation = new(0.07f, 0.06f, 0f), Rotation = Quaternion.Identity, Scale = Vector3.One }];
            var rig = new SwingRig(parents, rest, Matrix4x4.Identity, [default, new Vector3(0.05f, 0.06f, 0f)]);
            Assert.True(rig.AddBody(new SwingBody { Joint = 0, Radius = 0.085f }));
            Assert.True(rig.Add(new SwingBone { Joint = 1, Rate = 2.8f, Damp = 0.32f, Follows = 0.32f, Most = 0.42f, Thick = 0.06f, Past = past }));
            var (state, pose, most) = (new SwingState(), new JointPose[2], 0f);
            for (var frame = 0; frame < 120; frame++)
            {
                rest.CopyTo(pose, 0);
                Swing3D.Step(rig, ref state, pose, new Vector3(0.1f * MathF.Sin(frame * 0.3f), 0f, 0f), Quaternion.Identity, 1f / 60f);
                most = MathF.Max(most, 2f * MathF.Asin(pose[1].Rotation.Z));
            }
            return most;
        }
        Assert.True(Furthest(1u) > Furthest(0u) * 0.7f, $"{Furthest(1u)} of {Furthest(0u)}");
    }

    private const float Bar = 0.03f;

    // A stick of half a metre that hangs from a hook, its tip a metre down, and a thin bar that comes from behind across it, `down` below
    // the hook, 10 cm further than where it hangs. How near the bar and all of the cloth came at last, and where its end is.
    private static (float Near, Vector3 End) Barred(float down, float reach)
    {
        int[] parents = [-1, 0, 0];
        JointPose[] rest = [Rests(new(0f, 1f, 0f)), Rests(new(0f, -down, -0.3f)), Rests(default)];
        var rig = new SwingRig(parents, rest, Matrix4x4.Identity, [default, default, new Vector3(0f, -0.5f, 0f)], [0f, 0f, reach]);
        Assert.True(rig.AddBody(new SwingBody { Joint = 1, From = new Vector3(-0.3f, 0f, 0f), To = new Vector3(0.3f, 0f, 0f), Radius = Bar, Pushes = true }));
        Assert.True(rig.Add(new SwingBone { Joint = 2, Rate = 1.5f, Damp = 0.6f, Follows = 1f, Most = 1.2f, Thick = Thick, Past = 1u }));
        var (state, pose) = (new SwingState(), new JointPose[3]);
        for (var frame = 0; frame < 90; frame++)
        {
            rest.CopyTo(pose, 0);
            pose[1].Translation.Z += 0.4f * MathF.Min(1f, frame / 60f);
            Swing3D.Step(rig, ref state, pose, Vector3.Zero, Quaternion.Identity, 1f / 60f);
        }
        var points = Vector3.Transform(-Vector3.UnitY, pose[2].Rotation);
        // Before the bar, not behind it: it hasn't gone through.
        Assert.True(reach < down || (points * down / -points.Y).Z > pose[1].Translation.Z);
        return (Swing3D.Distance(default, points * MathF.Max(reach, 0.5f), pose[1].Translation, out _), points * 0.5f);

        static JointPose Rests(Vector3 at) => new() { Translation = at, Rotation = Quaternion.Identity, Scale = Vector3.One };
    }

    [Fact]
    public void ItIsHeldOffBetweenItsEndsAndPastItsEndToo()
    {
        Assert.InRange(Barred(0.3f, 0.5f).Near, Bar + Thick - 0.01f, 0.1f);       // half way down
        Assert.InRange(Barred(0.8f, 1f).Near, Bar + Thick - 0.01f, 0.1f);         // below its end, where its tip is
        Assert.InRange(Barred(0.8f, 0.5f).End.Z, -1e-3f, 1e-3f);                  // nothing hangs there: it isn't touched
    }

    // The same stick, and a leg across it that goes from `from` behind where the stick rests to `to` ahead of it, m and m/s.
    // How far its end goes in a frame at the most, and where it is at last.
    private static (float Quickest, float End) Swept(float from, float to, float speed)
    {
        int[] parents = [-1, 0, 0];
        JointPose[] rest = [Rests(new(0f, 1f, 0f)), Rests(new(0f, -0.4f, -from)), Rests(default)];
        var rig = new SwingRig(parents, rest, Matrix4x4.Identity, [default, default, new Vector3(0f, -0.5f, 0f)], [0f, 0f, 0.5f]);
        Assert.True(rig.AddBody(new SwingBody { Joint = 1, From = new Vector3(-0.3f, 0f, 0f), To = new Vector3(0.3f, 0f, 0f), Radius = Radius, Pushes = true }));
        Assert.True(rig.Add(new SwingBone { Joint = 2, Rate = 1.5f, Damp = 0.6f, Follows = 1f, Most = 1.2f, Thick = Thick, Past = 1u }));
        var (state, pose, end, quickest) = (new SwingState(), new JointPose[3], new Vector3(0f, -0.5f, 0f), 0f);
        for (var frame = 0; frame < 120; frame++)
        {
            rest.CopyTo(pose, 0);
            pose[1].Translation.Z = MathF.Min(to, rest[1].Translation.Z + speed * frame / 60f);
            Swing3D.Step(rig, ref state, pose, Vector3.Zero, Quaternion.Identity, 1f / 60f);
            var now = Vector3.Transform(new Vector3(0f, -0.5f, 0f), pose[2].Rotation);
            (quickest, end) = (MathF.Max(quickest, Vector3.Distance(end, now)), now);
        }
        return (quickest, end.Z);

        static JointPose Rests(Vector3 at) => new() { Translation = at, Rotation = Quaternion.Identity, Scale = Vector3.One };
    }

    // It touches the stick, and in the next frame its middle is past it: the stick goes ahead of it all the same, and not at once.
    [Fact]
    public void AQuickLegPushesItOutWhereTheyMetAndNotInOneFrame()
    {
        var (quickest, end) = Swept(0.04f, 0.08f, 30f);
        Assert.True(end > 0.2f, $"it is on the other side: {end}");
        Assert.InRange(quickest, 0.05f, 0.15f);                                 // 22 cm without Push
    }

    // It lets go of what it has gone by, which comes back to its rest and isn't whipped there.
    [Fact]
    public void WhatALegHasPassedComesBackToItsRest()
    {
        var (quickest, end) = Swept(0.4f, 0.6f, 15f);
        Assert.InRange(end, -0.01f, 0.01f);
        Assert.InRange(quickest, 0.05f, 0.25f);                                 // 47 cm without Push
    }

    // Two that swing, on a hand that is thrown about and on the hips: whichever came first, the same.
    [Fact]
    public void WhatIsAJumpDoesntGoByTheOrderOfItsRows()
    {
        Vector3[] Ends(bool turned)
        {
            int[] parents = [-1, 0, 0, 1];
            JointPose[] rest = [Rest(new(0f, 1f, 0f)), Rest(new(0.3f, 0f, 0f)), Rest(new(0f, 0f, -0.2f)), Rest(new(0f, -0.1f, 0f))];
            var rig = new SwingRig(parents, rest, Matrix4x4.Identity, [default, default, new(0f, -0.4f, 0f), new(0f, -0.2f, 0f)]);
            foreach (var joint in turned ? new[] { 3, 2 } : [2, 3]) Assert.True(rig.Add(new SwingBone { Joint = joint, Rate = 2f, Damp = 0.4f, Follows = 1f, Most = 1f }));
            var (state, pose) = (new SwingState(), new JointPose[4]);
            for (var frame = 0; frame < 30; frame++)
            {
                rest.CopyTo(pose, 0);
                if (frame > 20) pose[1].Translation.Z = 2f;                     // 2 m in a frame: the hand alone
                Swing3D.Step(rig, ref state, pose, new Vector3(0f, 0f, frame * 0.05f), Quaternion.Identity, 1f / 60f);
            }
            return [Vector3.Transform(-Vector3.UnitY, pose[2].Rotation), Vector3.Transform(-Vector3.UnitY, pose[3].Rotation)];
        }
        static JointPose Rest(Vector3 at) => new() { Translation = at, Rotation = Quaternion.Identity, Scale = Vector3.One };
        var (one, other) = (Ends(false), Ends(true));
        Assert.True(Vector3.Distance(one[0], other[0]) < 1e-5f && Vector3.Distance(one[1], other[1]) < 1e-5f, $"{one[0]} {other[0]}, {one[1]} {other[1]}");
    }

    // A model that is turned by a half or a quarter: its numbers are the same to the last bit, only the other way.
    [Fact]
    public void AHalfTurnOfTheModelTurnsItsBodiesExactly()
    {
        JointPose[] rest = [new() { Rotation = Quaternion.Identity, Scale = Vector3.One }];
        var data = new SwingData([new SwingBody { From = new(0.013f, -0.05f, 0.0171f), To = new(0.05f, -0.38f, -0.005f), Radius = 0.1f }], ["thigh"], []);
        SwingBody Turned(float by)
        {
            var rig = new SwingRig([-1], rest, Matrix4x4.CreateFromQuaternion(Quaternion.CreateFromAxisAngle(Vector3.UnitY, by)), [default]);
            data.Into(rig, out _, out _);
            return rig.Bodies[0];
        }
        Assert.Equal((new Vector3(-0.013f, -0.05f, -0.0171f), new Vector3(-0.05f, -0.38f, 0.005f)), (Turned(MathF.PI).From, Turned(MathF.PI).To));
        Assert.Equal(new Vector3(0.0171f, -0.05f, -0.013f), Turned(MathF.PI / 2f).From);
    }
}
