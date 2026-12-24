//
//  An arm behind a hand (`arms key`): the hand is where it is; the forearm is put as
//  near its natural way as the wrist's comfort allows, the whole roll follows the hand (none is
//  wrung at the wrist or the elbow) and ends in the upper arm, whose top is off the screen, and the
//  shoulder comes to where the elbow needs it (nobody sees it in first person).
//

using System.Numerics;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public static class ArmsSolve
{
    // How far the wrist bends before the forearm gives way, degrees: toward the palm or back, to the
    // thumb's side, to the little finger's.
    public const float Flex = 36, Thumb = 14, Little = 20;
    public const float MostElbow = 95;
    // The elbow is a hinge: the least it is bent (a nearly straight arm turns its hinge about at a touch, or
    // bends backward), and the most the upper arm lies beside the hinge's plane and rolls against the forearm, degrees.
    public const float LeastElbow = 14, Beside = 24, MostRoll = 34;

    public readonly record struct Arm(Quaternion Fore, Vector3 Elbow, Quaternion Upper, Vector3 Shoulder);

    // natural: the way from the wrist to the elbow the arm likes (model space); shoulder: where it
    // would sit; hinged: the shoulder gives until the elbow bends its own way.
    public static Arm Solve(ArmsScene scene, ArmsScene.Limb limb, Vector3 wrist, Quaternion hand, Vector3 natural, Vector3 shoulder, bool hinged = true)
    {
        Vector3 along = Vector3.Transform(limb.HandAlong, hand), thumb = Vector3.Transform(limb.HandThumb, hand), palm = Vector3.Transform(limb.HandPalm, hand);
        natural = Vector3.Normalize(natural);
        var fore = -natural;
        const float degrees = 180 / MathF.PI;
        var flex = MathF.Atan2(Vector3.Dot(fore, palm), Vector3.Dot(fore, along)) * degrees;
        var dev = -MathF.Asin(Math.Clamp(Vector3.Dot(fore, thumb), -1, 1)) * degrees;
        var x = flex / Flex;
        var y = dev / (dev > 0 ? Thumb : Little);
        var bend = MathF.Sqrt(x * x + y * y);
        var keep = MathF.Pow(1 + MathF.Pow(bend, 4), -0.25f);
        var straight = -along;
        // Straight behind the hand, turned back toward the natural way as far as is comfortable.
        var turn = ArmsScene.Between(straight, natural);
        var d = Vector3.Normalize(Vector3.Transform(straight, Quaternion.Slerp(Quaternion.Identity, turn, keep)));

        var foreQ = hand * Quaternion.Conjugate(limb.Straight);
        foreQ = Quaternion.Normalize(ArmsScene.Between(Vector3.Normalize(Vector3.Transform(limb.ForeAlong, foreQ)), -d) * foreQ);
        var elbow = wrist + d * limb.ForeLength;
        var u = Vector3.Normalize(elbow - shoulder);
        var most = MostElbow / degrees;
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(u, -d), -1, 1));
        if (angle > most * 0.6f)
        {
            // Eased into its limit, so it never stops with a jerk.
            var room = most * 0.4f;
            var want = most * 0.6f + room * (1 - MathF.Exp(-(angle - most * 0.6f) / room));
            u = Vector3.Normalize(Vector3.Transform(-d, Quaternion.Slerp(Quaternion.Identity, ArmsScene.Between(-d, u), want / angle)));
        }
        var rest = Quaternion.Conjugate(ArmScan.Rotation(scene.Bones[limb.Arm].Model)) * ArmScan.Rotation(scene.Bones[limb.Fore].Model);
        var upper = foreQ * Quaternion.Conjugate(rest);
        if (hinged) (upper, u) = Hinged(-d, upper, limb.ArmAlong, u);
        upper = Quaternion.Normalize(ArmsScene.Between(Vector3.Normalize(Vector3.Transform(limb.ArmAlong, upper)), u) * upper);
        return new Arm(foreQ, elbow, upper, elbow - u * limb.ArmLength);
    }

    // The upper arm with the forearm bent as the elbow goes: `upper` is its rotation as in the rest pose, bent a little
    // toward the front, the forearm lying along `fore`; `way` where it would lie. First it rolls, as far as the skin
    // at the elbow takes, then it moves (nobody sees the shoulder). Smooth everywhere, so nothing jumps between frames.
    public static (Quaternion Upper, Vector3 Way) Hinged(Vector3 fore, Quaternion upper, Vector3 armAlong, Vector3 way)
    {
        const float degrees = 180 / MathF.PI, ease = 8;
        var rest = Vector3.Transform(armAlong, upper);
        var front = Vector3.Normalize(rest - fore * Vector3.Dot(rest, fore));
        var side = Vector3.Cross(fore, front);
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(way, fore), -1, 1)) * degrees;
        Vector2 at = new(Vector3.Dot(way, front), Vector3.Dot(way, side));
        at = at.LengthSquared() < 1e-10f ? Vector2.Zero : Vector2.Normalize(at) * angle;
        var roll = MostRoll * at.Y / MathF.Sqrt(at.LengthSquared() + 100) / degrees;
        var turned = Quaternion.CreateFromAxisAngle(fore, roll);
        (front, side) = (Vector3.Transform(front, turned), Vector3.Transform(side, turned));
        at = new(at.X * MathF.Cos(roll) + at.Y * MathF.Sin(roll), at.Y * MathF.Cos(roll) - at.X * MathF.Sin(roll));
        at.X = LeastElbow + ease * MathF.Log(1 + MathF.Exp(MathF.Min((at.X - LeastElbow) / ease, 40)));
        at.Y = Beside * MathF.Tanh(at.Y / Beside);
        var bend = MathF.Min(at.Length(), MostElbow + 5) / degrees;
        at = Vector2.Normalize(at) * MathF.Sin(bend);
        return (Quaternion.Normalize(turned * upper), Vector3.Normalize(fore * MathF.Cos(bend) + front * at.X + side * at.Y));
    }

    public static Matrix4x4 At(Quaternion q, Vector3 t)
    {
        var m = Matrix4x4.CreateFromQuaternion(q);
        m.Translation = t;
        return m;
    }

    // Writes an arm into the world matrices: the upper arm, the forearm, the hand; the bones under
    // the hand follow with their locals.
    public static void Put(ArmsScene.Limb limb, in Arm arm, Vector3 wrist, Quaternion hand, Matrix4x4[] world)
    {
        world[limb.Arm] = At(arm.Upper, arm.Shoulder);
        world[limb.Fore] = At(arm.Fore, arm.Elbow);
        world[limb.Hand] = At(hand, wrist);
    }
}
