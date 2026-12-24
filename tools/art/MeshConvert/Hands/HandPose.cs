//
//  Posing a hand by a person's angles: a joint set to a flexion, sideways bend and roll (the
//  measures HandMeasure reads), the phalanx and everything below it turned about the joint. Used
//  to draw a joint at its nearest allowed angle (HandSheet), to bring joints back inside their
//  limits (HandFix), and to make the known poses the tests check (flat, fist, point, pinch, grip).
//

using System.Numerics;

namespace MeshConvert.Hands;

public static class HandPose
{
    // Turn bone `top` and every bone below it by `q` about the point `at` (world matrices, in place).
    public static void Turn(HandRig rig, Matrix4x4[] world, int top, Quaternion q, Vector3 at)
    {
        var m = Matrix4x4.CreateTranslation(-at) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(at);
        for (var j = 0; j < world.Length; j++)
            if (j == top || Below(rig, j, top)) world[j] *= m;
    }

    public static bool Below(HandRig rig, int j, int ancestor)
    {
        for (var p = rig.Bones[j].ParentIndex; p >= 0; p = rig.Bones[p].ParentIndex) if (p == ancestor) return true;
        return false;
    }

    // Set one joint's angles (degrees, as HandMeasure reads them).
    public static void Set(HandRig rig, Hand hand, int finger, int joint, Matrix4x4[] world, float flex, float side, float twist)
    {
        var f = hand.Fingers[finger];
        var bone = f.Bones[joint];
        var toThumb = hand.Side == "left" ? -1f : 1f;
        for (var pass = 0; pass < 3; pass++)
        {
            var r = HandMeasure.Read(rig, hand, world);
            var d = r.Dir[finger][joint];
            Vector3 want;
            float fl = flex / HandMath.Degrees, s = side / HandMath.Degrees;
            if (f.Thumb && joint == 0)
                want = MathF.Cos(fl) * (MathF.Cos(s) * r.Along + MathF.Sin(s) * r.Radial) + MathF.Sin(fl) * r.Volar;
            else
            {
                Vector3 dp, hp, pp;
                if (joint == 0)
                {
                    var h = world[hand.Bone];
                    dp = HandRig.Out(h, f.Base);
                    hp = Vector3.Normalize(Vector3.Cross(dp, r.Volar));
                    pp = Vector3.Cross(hp, dp);
                }
                else
                {
                    dp = r.Dir[finger][joint - 1];
                    pp = r.Pad[finger][joint - 1];
                    hp = Vector3.Cross(dp, pp);
                }
                want = MathF.Cos(s) * (MathF.Cos(fl) * dp + MathF.Sin(fl) * pp) + MathF.Sin(s) * toThumb * hp;
            }
            var at = world[bone].Translation;
            Turn(rig, world, bone, HandMath.Between(d, want), at);
            var now = HandMeasure.Read(rig, hand, world).Joints[finger][joint].Twist;
            var roll = HandMath.Wrap(twist - now);
            if (MathF.Abs(roll) > 0.01f) Turn(rig, world, bone, Quaternion.CreateFromAxisAngle(Vector3.Normalize(want), roll / HandMath.Degrees), at);
        }
    }

    // Every joint of a hand set from a table [finger][joint] = (flex, side, twist), fingers in the hand's order.
    public static void Shape(HandRig rig, Hand hand, Matrix4x4[] world, Func<HandFinger, int, (float Flex, float Side, float Twist)?> of)
    {
        for (var i = 0; i < hand.Fingers.Count; i++)
            for (var k = 0; k < hand.Fingers[i].Bones.Length; k++)
                if (of(hand.Fingers[i], k) is { } a) Set(rig, hand, i, k, world, a.Flex, a.Side, a.Twist);
    }
}
