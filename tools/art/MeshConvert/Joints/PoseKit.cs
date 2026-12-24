//
//  Posing a body by a person's directions, for the tests and `pose check --pose stand|crouch|run|
//  swing|throw`: a bone aimed at a way (the least turn of it and everything below it about its
//  joint), a limb rolled so its hinge bends the way asked (as a person's humerus or femur turns), a
//  bone turned about an axis. The poses are the ones a body does every day, inside the comfortable
//  limits, so each reads PASS: what the tests prove the rules do not catch.
//

using System.Numerics;
using MeshConvert.Hands;

namespace MeshConvert.Joints;

public static class PoseKit
{
    public static readonly string[] Names = ["stand", "crouch", "run", "swing", "throw"];

    public static Matrix4x4[] Rest(BodyRig rig) => [.. rig.Bones.Select(b => b.Model)];

    private static bool Below(BodyRig rig, int j, int ancestor)
    {
        for (var p = rig.Bones[j].ParentIndex; p >= 0; p = rig.Bones[p].ParentIndex) if (p == ancestor) return true;
        return false;
    }

    // Turn bone b and everything below it by q about its joint.
    public static void Turn(BodyRig rig, Matrix4x4[] w, int b, Quaternion q)
    {
        if (b < 0) return;
        var at = w[b].Translation;
        var m = Matrix4x4.CreateTranslation(-at) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(at);
        for (var j = 0; j < w.Length; j++)
            if (j == b || Below(rig, j, b)) w[j] *= m;
    }

    public static void Turn(BodyRig rig, Matrix4x4[] w, int b, Vector3 axis, float degrees) =>
        Turn(rig, w, b, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), degrees / HandMath.Degrees));

    // Bone b aimed so its way (its joint to `child`'s) is `dir`.
    public static void Aim(BodyRig rig, Matrix4x4[] w, int b, int child, Vector3 dir)
    {
        if (b < 0 || child < 0) return;
        Turn(rig, w, b, HandMath.Between(w[child].Translation - w[b].Translation, dir));
    }

    // A limb's upper bone aimed at `upper`, rolled about itself so its hinge's way (`hinge`, the rest's,
    // carried) leans toward `lower`, and its lower bone aimed at `lower`.
    public static void Limb(BodyRig rig, Matrix4x4[] w, int a, int b, int c, Vector3 hinge, Vector3 upper, Vector3 lower)
    {
        if (a < 0 || b < 0 || c < 0) return;
        Aim(rig, w, a, b, upper);
        var u = Vector3.Normalize(w[b].Translation - w[a].Translation);
        var turns = w.Select(m => BodyRig.Turn(m)).ToArray();
        var now = Flat(rig.Carry(turns, a, hinge), u);
        var want = Flat(lower, u);
        if (now != Vector3.Zero && want != Vector3.Zero) Turn(rig, w, a, u, HandMath.About(now, want, u));
        Aim(rig, w, b, c, lower);
    }

    private static Vector3 Flat(Vector3 v, Vector3 n) { var f = v - n * Vector3.Dot(v, n); return f.LengthSquared() > 1e-10f ? Vector3.Normalize(f) : Vector3.Zero; }

    // A way from hanging down: `forward` degrees toward the front (negative: back), then `outward`
    // degrees toward the limb's outside.
    public static Vector3 Way(BodyRig rig, Limb limb, float forward, float outward)
    {
        float f = forward / HandMath.Degrees, o = outward / HandMath.Degrees;
        var v = -rig.Up * MathF.Cos(f) + rig.Forward * MathF.Sin(f);
        return Vector3.Normalize(v * MathF.Cos(o) + rig.RightAxis * limb.Out * MathF.Sin(o));
    }

    // The same for a leg, from the hip's frame (the world's up at rest: BodyRig.TrunkUp).
    public static Vector3 LegWay(BodyRig rig, Limb limb, float forward, float outward)
    {
        float f = forward / HandMath.Degrees, o = outward / HandMath.Degrees;
        var v = -rig.TrunkUp * MathF.Cos(f) + rig.TrunkForward * MathF.Sin(f);
        return Vector3.Normalize(v * MathF.Cos(o) + rig.RightAxis * limb.Out * MathF.Sin(o));
    }

    // The arm hanging (or as given), its elbow bent `bend` degrees forward of the upper arm's way in
    // the plane of the upper arm and the body's front (or `lower` itself).
    public static void Arm(BodyRig rig, Matrix4x4[] w, Limb l, Vector3 upper, Vector3 lower)
    {
        if (l.Collar < 0 && l.Upper < 0) return;
        Limb(rig, w, l.Upper, l.Fore, l.Hand, l.ElbowFront, upper, lower);
    }

    public static void Leg(BodyRig rig, Matrix4x4[] w, Limb l, Vector3 thigh, Vector3 shin, Vector3? foot = null)
    {
        Limb(rig, w, l.Thigh, l.Shin, l.Foot, l.KneeBack, thigh, shin);
        if (foot is { } f && l.Foot >= 0 && l.Toe >= 0) Aim(rig, w, l.Foot, l.Toe, f);
    }

    // The foot laid flat ahead (its rest way), after the leg moved it.
    public static void FootFlat(BodyRig rig, Matrix4x4[] w, Limb l)
    {
        if (l.Foot < 0 || l.Toe < 0) return;
        var rest = rig.Bones[l.Toe].Model.Translation - rig.Bones[l.Foot].Model.Translation;
        Aim(rig, w, l.Foot, l.Toe, Vector3.Normalize(rest));
    }

    public static Matrix4x4[] Make(BodyRig rig, string name)
    {
        var w = Rest(rig);
        Vector3 U = rig.Up, R = rig.RightAxis, F = rig.Forward;
        var (left, right) = (rig.Left, rig.Right);
        Vector3 Down(Limb l, float fwd, float outward) => Way(rig, l, fwd, outward);
        Vector3 Low(Limb l, float fwd, float outward) => LegWay(rig, l, fwd, outward);
        void Hang(Limb l, float fwd, float bend) => Arm(rig, w, l, Down(l, fwd, 8), Down(l, fwd + bend, 4));
        switch (name)
        {
            case "stand":
                Hang(left, 0, 15);
                Hang(right, 0, 15);
                break;
            case "crouch":
                // Knees 110, hips 95, the chest 25 forward, the arms ready in front.
                foreach (var l in rig.Limbs)
                {
                    Leg(rig, w, l, Low(l, 95, 6), Low(l, 95 - 110, 4));
                    FootFlat(rig, w, l);
                }
                Turn(rig, w, rig.Chest, R, -25);
                Hang(left, 30, 80);
                Hang(right, 30, 80);
                break;
            case "run":
                Leg(rig, w, left, Low(left, 55, 3), Low(left, 55 - 75, 2));
                FootFlat(rig, w, left);
                Leg(rig, w, right, Low(right, -10, 3), Low(right, -10 - 40, 2));
                Turn(rig, w, right.Foot, R, -25);
                Turn(rig, w, rig.Chest, R, 12);
                Hang(right, 40, 85);
                Hang(left, -25, 70);
                break;
            case "swing":
                // A full overhead swing's top: both arms up and forward, the collars risen, the
                // chest back and turned.
                foreach (var l in rig.Limbs)
                {
                    if (l.Collar >= 0 && l.Upper >= 0) Turn(rig, w, l.Collar, Vector3.Cross(Vector3.Normalize(w[l.Upper].Translation - w[l.Collar].Translation), U), 25);
                    Arm(rig, w, l, Down(l, 150, 10), Vector3.Normalize(Down(l, 150, 10) * 0.2f - F + U * 0.2f));
                }
                Turn(rig, w, rig.Chest, R, 10);
                Turn(rig, w, rig.Chest, U, 20);
                break;
            case "throw":
                // The throwing arm cocked: out to the side and rolled back, the forearm up; the
                // chest turned away, the head turned back to the target.
                if (right.Collar >= 0 && right.Upper >= 0) Turn(rig, w, right.Collar, Vector3.Cross(Vector3.Normalize(w[right.Upper].Translation - w[right.Collar].Translation), U), 12);
                Arm(rig, w, right, Down(right, 0, 90), Vector3.Normalize(U * 0.97f + rig.Forward * 0.26f));
                Hang(left, 40, 40);
                Turn(rig, w, rig.Chest, U, -25);
                if (rig.Head >= 0) Turn(rig, w, rig.Neck >= 0 ? rig.Neck : rig.Head, U, 25);
                Leg(rig, w, left, Low(left, 20, 8), Low(left, 20 - 30, 6));
                FootFlat(rig, w, left);
                break;
            default:
                throw new ArgumentException($"--pose {name}: {string.Join(", ", Names)}");
        }
        return w;
    }
}
