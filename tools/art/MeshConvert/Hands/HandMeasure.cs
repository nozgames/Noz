//
//  One hand's pose read as a person's joints (HandRig.cs gives the axes), degrees:
//
//    Flex   a finger's joint: bent toward the palm +, backward -. The thumb's base: how far its
//           metacarpal stands out of the palm's plane toward the palm side (palmar abduction).
//    Side   a joint bent sideways, + toward the thumb's side. The thumb's base: the metacarpal's
//           angle in the palm's plane from the line wrist-knuckles toward the thumb (radial abduction).
//    Twist  the phalanx rolled about its own length against the one before (the knuckle and the
//           thumb's base: against the hand), told as the change from the rest pose.
//
//  A knuckle's flexion and sideways bend are against its metacarpal line (the wrist to the knuckle
//  in the palm's plane); a middle or end joint's against the phalanx before it.
//

using System.Numerics;

namespace MeshConvert.Hands;

public struct JointRead
{
    public float Flex, Side, Twist;
}

public sealed class HandRead
{
    public JointRead[][] Joints = [];       // [finger][joint]
    public Vector3[][] Points = [];         // [finger]: each joint's centre, then the tip
    public Vector3[][] Dir = [], Pad = [];  // [finger][phalanx]: its way, its pad's side
    public Vector3 Wrist, Along, Radial, Volar;
    public Quaternion[][] Local = [];       // [finger][joint]: the phalanx's rotation on what it turns on (hand or the phalanx before), for steps between frames
}

public static class HandMeasure
{
    public static HandRead Read(HandRig rig, Hand hand, Matrix4x4[] world)
    {
        var h = world[hand.Bone];
        var read = new HandRead
        {
            Wrist = h.Translation, Along = HandRig.Out(h, hand.Along), Radial = HandRig.Out(h, hand.Radial), Volar = HandRig.Out(h, hand.Volar),
            Joints = new JointRead[hand.Fingers.Count][], Points = new Vector3[hand.Fingers.Count][], Dir = new Vector3[hand.Fingers.Count][],
            Pad = new Vector3[hand.Fingers.Count][], Local = new Quaternion[hand.Fingers.Count][],
        };
        var toThumb = hand.Side == "left" ? -1f : 1f;
        var handQ = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(h));
        for (var i = 0; i < hand.Fingers.Count; i++)
        {
            var f = hand.Fingers[i];
            var n = f.Bones.Length;
            var d = new Vector3[n];
            var hinge = new Vector3[n];
            var pad = new Vector3[n];
            var q = new Quaternion[n];
            for (var k = 0; k < n; k++)
            {
                var w = world[f.Bones[k]];
                d[k] = HandRig.Out(w, f.Along[k]);
                var x = HandRig.Out(w, f.Hinge[k]);
                hinge[k] = Vector3.Normalize(x - d[k] * Vector3.Dot(x, d[k]));
                pad[k] = Vector3.Cross(hinge[k], d[k]);
                q[k] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(w));
            }
            var joints = new JointRead[n];
            // The base: against the hand.
            Vector3 baseDir = HandRig.Out(h, f.BaseDir), baseHinge = HandRig.Out(h, f.BaseHinge);
            var carried = Vector3.Transform(baseHinge, HandMath.Between(baseDir, d[0]));
            joints[0].Twist = HandMath.About(carried, hinge[0], d[0]);
            if (f.Thumb)
            {
                joints[0].Flex = MathF.Asin(Math.Clamp(Vector3.Dot(d[0], read.Volar), -1, 1)) * HandMath.Degrees;
                joints[0].Side = MathF.Atan2(Vector3.Dot(d[0], read.Radial), Vector3.Dot(d[0], read.Along)) * HandMath.Degrees;
            }
            else
            {
                var m = HandRig.Out(h, f.Base);
                var mh = Vector3.Normalize(Vector3.Cross(m, read.Volar));
                var mp = Vector3.Cross(mh, m);
                joints[0].Flex = MathF.Atan2(Vector3.Dot(d[0], mp), Vector3.Dot(d[0], m)) * HandMath.Degrees;
                joints[0].Side = MathF.Asin(Math.Clamp(Vector3.Dot(d[0], mh), -1, 1)) * HandMath.Degrees * toThumb;
            }
            // The middle and end joints: against the phalanx before.
            for (var k = 1; k < n; k++)
            {
                joints[k].Flex = MathF.Atan2(Vector3.Dot(d[k], pad[k - 1]), Vector3.Dot(d[k], d[k - 1])) * HandMath.Degrees;
                joints[k].Side = MathF.Asin(Math.Clamp(Vector3.Dot(d[k], hinge[k - 1]), -1, 1)) * HandMath.Degrees * toThumb;
                var x = Vector3.Transform(hinge[k - 1], HandMath.Between(d[k - 1], d[k]));
                joints[k].Twist = HandMath.About(x, hinge[k], d[k]);
            }
            if (f.RestTwist.Length == n)
                for (var k = 0; k < n; k++) joints[k].Twist = HandMath.Wrap(joints[k].Twist - f.RestTwist[k]);
            var points = new Vector3[n + 1];
            for (var k = 0; k < n; k++) points[k] = world[f.Bones[k]].Translation;
            points[n] = points[n - 1] + d[n - 1] * f.Length[n - 1];
            var local = new Quaternion[n];
            for (var k = 0; k < n; k++) local[k] = Quaternion.Normalize(Quaternion.Conjugate(k == 0 ? handQ : q[k - 1]) * q[k]);
            read.Joints[i] = joints;
            read.Points[i] = points;
            read.Dir[i] = d;
            read.Pad[i] = pad;
            read.Local[i] = local;
        }
        return read;
    }
}
