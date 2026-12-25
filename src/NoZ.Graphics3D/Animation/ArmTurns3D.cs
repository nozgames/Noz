//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an arm's turn is shared between, after its clip and whatever else moved it. A clip turns an arm in its own joint and
//  hardly the collar bone, and a hand that is laid on something turns alone: the skin at the shoulder and the wrist then
//  has all of it to take and is wrung to a thread. Three things mend that, each off until ArmTurns gives it a number:
//
//    the collar bone    goes along with an arm that is lifted, or reaches ahead or behind, as far as the pose has not done it
//                       already. The arm keeps its turn, so the hand goes with the shoulder; as far as `hold` says it stays
//                       where it is, and the arm is solved to it again.
//    the wrist          keeps a little of the hand's turn about the forearm, the forearm takes the rest.
//    the arm's twist    about its own length goes by shares into the shoulder's cap and the upper arm, and whole into the
//                       forearm. The cap is a bone of the body's own on the arm's joint: an arm without one keeps its twist.
//
//  The wrist and the twist move no joint and leave the hand as it lies.
//
//      rig = ArmTurnRig.Of(mesh, left, right);                       once, for a mesh
//      ArmTurns3D.Collar(rig, turns, side, hold, pose, world);       each arm, when the hands are where they go
//      ArmTurns3D.Twist(rig, turns, pose);                           last of all that turns an arm
//      ArmTurns3D.Apply(rig, turns, pose, world);                    or both, for a pose whose hands hold on to nothing
//
//  Not twice on one pose: what is shared would be shared again. What is off leaves the pose as it is, to the bit.
//  A twist is known between half a turn one way and half a turn the other: a motion that crosses that border flicks the
//  shoulder round in one frame. The border is measured from the middle of what arms and hands do (Raised, WristMiddle).
//
//  Plain numbers, nothing kept from frame to frame, no allocation but the rig's.
//

using System.Numerics;

namespace NoZ;

// A game's numbers. Angles in degrees, those that have a side for the right arm; the left's are the other way.
public sealed record ArmTurns
{
    public float Lift { get; init; }                    // the collar bone goes up with an arm straight up; 0: off...
    public float LiftFrom { get; init; } = -40f;        // ...from an arm so far over the level on (under it: less than 0)...
    public float LiftAll { get; init; } = 70f;          // ...all of it from here
    public float Aside { get; init; }                   // it goes ahead or back with an arm straight ahead or behind; 0: off

    public float Cap { get; init; } = 1f;               // shares of the arm's twist: the shoulder's cap...
    public float Upper { get; init; } = 1f;             // ...and the upper arm; both 1: off
    public float Raised { get; init; } = 45f;           // the middle of the twists of an arm that has gone up

    public float Wrist { get; init; } = 180f;           // a hand is turned about its forearm at the most; 180: off
    public float WristMiddle { get; init; } = 50f;      // the middle of what hands do
    public float WristSure { get; init; } = 80f;        // so far off it the forearm takes less and less, to nothing at half a turn
    public float WristBends { get; init; } = 45f;       // a hand folded so far on its arm: less and less of its turn is one about the arm...
    public float WristFolds { get; init; } = 125f;      // ...and from here on none
    public float WristGives { get; init; }              // the upper arm goes along with so much of what the forearm takes over

    public bool MovesCollar => Lift != 0f || Aside != 0f;
    public bool SharesTwist => Cap != 1f || Upper != 1f;
    public bool SharesWrist => Wrist < 180f;
    public bool Off => !MovesCollar && !SharesTwist && !SharesWrist;
}

// An arm's joints: the forearm hangs on the upper arm, the hand on the forearm, the cap on the upper arm (-1: none).
public readonly record struct ArmJoints(int Upper, int Fore, int Hand, int Cap = -1);

public sealed class ArmTurnRig
{
    internal readonly int[] Parents;
    internal readonly JointPose[] Rest;
    internal readonly Matrix4x4 Root;
    internal readonly ArmJoints[] Arms;
    internal readonly int[] Collars = new int[2];
    internal readonly Quaternion[] ChestBack = new Quaternion[2];       // out of the turn at rest of what the collar bone hangs on
    internal readonly Vector3 Right, Ahead;             // the body's, level, at rest, in the model
    internal readonly Vector2[] CollarRest = new Vector2[2];            // up, ahead, radians

    private ArmTurnRig(int[] parents, JointPose[] rest, in Matrix4x4 root, ArmJoints left, ArmJoints right)
    {
        (Parents, Rest, Root, Arms) = (parents, rest, root, [left, right]);
        var world = new Matrix4x4[parents.Length];
        SkinnedMesh.ComputeWorld(parents, root, rest, world);
        Right = Vector3.Normalize((world[right.Upper].Translation - world[left.Upper].Translation) with { Y = 0f });
        Ahead = Vector3.Cross(Vector3.UnitY, Right);
        for (var i = 0; i < 2; i++)
        {
            var collar = Collars[i] = parents[Arms[i].Upper];
            ChestBack[i] = Quaternion.Conjugate(PoseLayers3D.RotationOf(world[parents[collar]]));
            CollarRest[i] = Lies(Vector3.Normalize(world[Arms[i].Upper].Translation - world[collar].Translation), i);
        }
    }

    // How far up a way goes and how far ahead of its own side, radians.
    internal Vector2 Lies(Vector3 way, int side) =>
        new(MathF.Asin(Math.Clamp(way.Y, -1f, 1f)), MathF.Atan2(Vector3.Dot(way, Ahead), Vector3.Dot(way, side == 0 ? -Right : Right)));

    public static ArmTurnRig? Of(SkinnedMesh mesh, ArmJoints left, ArmJoints right) => Of(mesh.Parents, mesh.RestPose, mesh.RootTransform, left, right);

    // Null: these joints are no two arms, each on a collar bone that hangs on something.
    public static ArmTurnRig? Of(int[] parents, JointPose[] rest, in Matrix4x4 root, ArmJoints left, ArmJoints right)
    {
        return Fits(left) && Fits(right) ? new ArmTurnRig(parents, rest, root, left, right) : null;

        bool Fits(ArmJoints a) => a.Upper >= 0 && a.Fore >= 0 && a.Hand >= 0 && parents[a.Fore] == a.Upper && parents[a.Hand] == a.Fore
            && parents[a.Upper] is >= 0 and var collar && parents[collar] >= 0 && (a.Cap < 0 || parents[a.Cap] == a.Upper);
    }
}

public static class ArmTurns3D
{
    private const float ToRadians = MathF.PI / 180f;

    // A pose whose hands hold on to nothing, a clip's above all. world: room for every joint's matrix; what is in it after is not the pose's.
    public static void Apply(ArmTurnRig rig, ArmTurns turns, Span<JointPose> pose, Span<Matrix4x4> world)
    {
        if (turns.MovesCollar)
        {
            SkinnedMesh.ComputeWorld(rig.Parents, rig.Root, pose, world);
            Collar(rig, turns, 0, 0f, pose, world);
            Collar(rig, turns, 1, 0f, pose, world);
        }
        Twist(rig, turns, pose);
    }

    // side: 0 left, 1 right. hold: how much the hand stays where it is, 0 to 1; the rest of it goes with the shoulder.
    // world: every joint's matrix as the pose has it, turned with the body in any way; those of the collar bone and the arm are written.
    public static void Collar(ArmTurnRig rig, ArmTurns turns, int side, float hold, Span<JointPose> pose, Span<Matrix4x4> world)
    {
        if (!turns.MovesCollar) return;
        var ((upper, fore, hand, _), collar) = (rig.Arms[side], rig.Collars[side]);
        var above = world[rig.Parents[collar]];
        var body = Quaternion.Concatenate(rig.ChestBack[side], PoseLayers3D.RotationOf(above));     // from standing at rest
        var back = Quaternion.Conjugate(body);
        var limb = Vector3.Transform(Vector3.Normalize(world[fore].Translation - world[upper].Translation), back);
        var bone = Vector3.Transform(Vector3.Normalize(world[upper].Translation - world[collar].Translation), back);
        var off = rig.Lies(bone, side) - rig.CollarRest[side];
        var up = turns.Lift * ToRadians * Smooth((MathF.Asin(Math.Clamp(limb.Y, -1f, 1f)) / ToRadians - turns.LiftFrom) / (turns.LiftAll - turns.LiftFrom));
        up = Math.Clamp(up - off.X, 0f, up);
        var ahead = turns.Aside * ToRadians * Vector3.Dot(limb, rig.Ahead);
        ahead = Math.Clamp(ahead - off.Y, MathF.Min(0f, ahead), MathF.Max(0f, ahead));
        if (up < 1e-3f && MathF.Abs(ahead) < 1e-3f) return;

        var level = Vector3.Normalize(bone with { Y = 0f });
        var turn = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.Cross(level, Vector3.UnitY), up), Quaternion.CreateFromAxisAngle(Vector3.UnitY, side == 0 ? -ahead : ahead));
        var (armTurn, wrist, elbow, handTurn) = (PoseLayers3D.RotationOf(world[upper]), world[hand].Translation, world[fore].Translation, PoseLayers3D.RotationOf(world[hand]));
        PoseLayers3D.RotateInModel(ref pose[collar], above, Quaternion.Concatenate(Quaternion.Concatenate(back, turn), body));
        world[collar] = pose[collar].ToMatrix() * above;
        PoseLayers3D.SetModelRotation(ref pose[upper], world[collar], armTurn);
        world[upper] = pose[upper].ToMatrix() * world[collar];
        world[fore] = pose[fore].ToMatrix() * world[upper];
        world[hand] = pose[hand].ToMatrix() * world[fore];
        if (hold > 0f)
            PoseLayers3D.SolveTwoBone(pose, world, world[collar], upper, fore, hand, Vector3.Lerp(world[hand].Translation, wrist, hold), Vector3.Lerp(world[fore].Translation, elbow, hold), handTurn, true, 1f);
    }

    // The wrists' turns and the arms' twists. Where every joint is and how the hands lie stays.
    public static void Twist(ArmTurnRig rig, ArmTurns turns, Span<JointPose> pose)
    {
        if (!turns.SharesWrist && !turns.SharesTwist) return;
        for (var side = 0; side < 2; side++)
        {
            var takes = turns.SharesWrist ? Wrist(rig, turns, side, pose) : 0f;
            var (upperJoint, foreJoint, _, capJoint) = rig.Arms[side];
            if (capJoint < 0 || !turns.SharesTwist && takes * turns.WristGives == 0f) continue;
            ref var upper = ref pose[upperJoint];
            ref var fore = ref pose[foreJoint];
            var (was, now) = (rig.Rest[upperJoint].Rotation, upper.Rotation);
            var limb = Vector3.Normalize(Vector3.Transform(rig.Rest[foreJoint].Translation, was));      // in the collar bone's axes
            var to = Vector3.Normalize(Vector3.Transform(rig.Rest[foreJoint].Translation, now));
            var swing = PoseLayers3D.FromTo(limb, to);
            var twist = Vector3.Dot(Spring3D.Log(Quaternion.Concatenate(Quaternion.Concatenate(Quaternion.Conjugate(was), now), Quaternion.Conjugate(swing))), limb);
            var middle = (side == 0 ? -turns.Raised : turns.Raised) * ToRadians * Smooth(Vector3.Dot(limb, to) * -2f);
            twist = middle + Wrap((twist - middle) / ToRadians) * ToRadians;
            var forearm = Quaternion.Concatenate(fore.Rotation, now);
            upper.Rotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(was, Quaternion.CreateFromAxisAngle(limb, twist * turns.Upper + takes * turns.WristGives)), swing));
            fore.Rotation = Quaternion.Normalize(Quaternion.Concatenate(forearm, Quaternion.Conjugate(upper.Rotation)));
            var cap = Quaternion.Concatenate(Quaternion.Concatenate(was, Quaternion.CreateFromAxisAngle(limb, twist * turns.Cap)), swing);
            pose[capJoint].Rotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.Concatenate(rig.Rest[capJoint].Rotation, cap), Quaternion.Conjugate(upper.Rotation)));
        }
    }

    // Radians the forearm has been turned.
    private static float Wrist(ArmTurnRig rig, ArmTurns turns, int side, Span<JointPose> pose)
    {
        var (_, foreJoint, handJoint, _) = rig.Arms[side];
        ref var fore = ref pose[foreJoint];
        ref var hand = ref pose[handJoint];
        var bone = Vector3.Normalize(hand.Translation);
        var by = Quaternion.Concatenate(Quaternion.Conjugate(rig.Rest[handJoint].Rotation), hand.Rotation);     // from rest, in the forearm's axes
        var middle = side == 0 ? -turns.WristMiddle : turns.WristMiddle;
        var about = Vector3.Dot(new Vector3(by.X, by.Y, by.Z), bone);
        var roll = middle + Wrap(2f * MathF.Atan2(about, by.W) / ToRadians - middle);
        var bend = 2f * MathF.Acos(Math.Clamp(MathF.Sqrt(by.W * by.W + about * about), 0f, 1f)) / ToRadians;
        var sure = (1f - Smooth((bend - turns.WristBends) / (turns.WristFolds - turns.WristBends))) * (1f - Smooth((MathF.Abs(roll - middle) - turns.WristSure) / (180f - turns.WristSure)));
        var takes = (roll - (turns.Wrist > 0f ? turns.Wrist * MathF.Tanh(roll / turns.Wrist) : 0f)) * sure * ToRadians;
        fore.Rotation = Quaternion.Normalize(Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(bone, takes), fore.Rotation));
        hand.Rotation = Quaternion.Normalize(Quaternion.Concatenate(hand.Rotation, Quaternion.CreateFromAxisAngle(bone, -takes)));
        return takes;
    }

    private static float Wrap(float degrees) => degrees - MathF.Floor((degrees + 180f) / 360f) * 360f;

    private static float Smooth(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
