//
//  A hand taking hold (`arms key`): the hand's frame from where its palm goes, and its fingers
//  closed on the gun until each part of a finger touches (or bent as told). Angles are degrees of
//  curl from the mesh's rest hand, + closing.
//

using System.Numerics;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert.Arms;

public sealed class ArmsHand
{
    private readonly ArmsScene _scene;
    private readonly ArmsScene.Limb _limb;
    private readonly Quaternion[][] _restLocal = new Quaternion[5][];      // per finger and joint, on its parent
    private readonly Vector3[][] _axis = new Vector3[5][];                 // the curl's axis in the joint's own frame
    private readonly Vector3[] _spread = new Vector3[5];                   // the spread's axis (out of the palm) in the first joint's frame
    private readonly Vector3 _oppose;                                      // the thumb's swing in front of the palm, in its first joint's frame
    private readonly Vector3[][] _bone = new Vector3[5][];                 // each joint to the next, in the joint's own frame
    private readonly Vector3[][] _pad = new Vector3[5][];                  // the joint's closing side, in its own frame
    private readonly float[][] _thick = new float[5][];                    // bone to skin on that side
    public readonly Vector3 Palm;                                          // the middle of the palm's skin, in the hand's frame
    private readonly Quaternion _basis;                                    // the hand's rotation when along = +Y, palm = +Z

    // How far a long finger's joints bend from straight (the finger check's comfortable range, Hands/HandLimits), and
    // the thumb's from the rest pose.
    private static readonly float[] Most = [92, 105, 68];
    private static readonly float[] MostThumb = [40, 55, 70];
    private readonly float[][] _bent = new float[5][];                      // how far each joint is bent already in the rest pose (degrees)
    private readonly float _palmDeep;                                       // the palm's skin from the wrist, toward the palm

    public static readonly string[] Names = ["thumb", "index", "middle", "ring", "pinky"];

    public ArmsHand(ArmsScene scene, ArmsScene.Limb limb)
    {
        _scene = scene;
        _limb = limb;
        var bones = scene.Bones;
        var handQ = ArmScan.Rotation(bones[limb.Hand].Model);
        Vector3 palm = Vector3.Transform(limb.HandPalm, handQ), thumb = Vector3.Transform(limb.HandThumb, handQ), along = Vector3.Transform(limb.HandAlong, handQ);
        for (var f = 0; f < 5; f++)
        {
            var joints = limb.Fingers[f];
            Vector3 At(int k) => bones[joints[k]].Model.Translation;
            var dir = Vector3.Normalize(At(1) - At(0));
            // A finger closes toward the palm; the thumb across it.
            var close = f == 0 ? Vector3.Normalize(palm * 0.55f - thumb * 0.85f) : palm;
            _restLocal[f] = new Quaternion[4];
            _axis[f] = new Vector3[3];
            _bone[f] = new Vector3[3];
            _pad[f] = new Vector3[3];
            _thick[f] = new float[3];
            for (var k = 0; k < 4; k++)
            {
                var q = ArmScan.Rotation(bones[joints[k]].Model);
                _restLocal[f][k] = Quaternion.Conjugate(ArmScan.Rotation(bones[bones[joints[k]].ParentIndex].Model)) * q;
                if (k == 3) break;
                var inverse = Quaternion.Conjugate(q);
                var bone = At(k + 1) - At(k);
                var axis = Vector3.Normalize(Vector3.Cross(f == 0 ? Vector3.Normalize(bone) : dir, close));
                _axis[f][k] = Vector3.Transform(axis, inverse);
                _bone[f][k] = Vector3.Transform(bone, inverse);
                var pad = Vector3.Normalize(Vector3.Cross(axis, Vector3.Normalize(bone)));
                _pad[f][k] = Vector3.Transform(pad, inverse);
                var off = new List<float>();
                for (var v = 0; v < scene.ArmVertices; v++)
                {
                    var w = scene.Weights[v];
                    if (w.Length == 0 || w.MaxBy(x => x.W) is var top && (top.Bone != joints[k] || top.W < 0.6f)) continue;
                    var d = scene.Rest[v] - At(k);
                    var s = Vector3.Dot(d, bone) / bone.LengthSquared();
                    if (s is < 0.2f or > 0.95f) continue;
                    off.Add(Vector3.Dot(d, pad));
                }
                off.Sort();
                _thick[f][k] = off.Count > 3 ? off[(int)(off.Count * 0.92f)] : 0.009f;
            }
            // Bent already at rest: the knuckle off the palm's plane, the others off the bone before.
            float Off(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), Vector3.Normalize(Vector3.Cross(dir, close))), Vector3.Dot(a, b)) * 180 / MathF.PI;
            _bent[f] = [Off(along, At(1) - At(0)), Off(At(1) - At(0), At(2) - At(1)), Off(At(2) - At(1), At(3) - At(2))];
            _spread[f] = Vector3.Transform(palm, Quaternion.Conjugate(ArmScan.Rotation(bones[joints[0]].Model)));
        }
        _oppose = Vector3.Transform(along, Quaternion.Conjugate(ArmScan.Rotation(bones[limb.Fingers[0][0]].Model)));
        // The palm's middle: two thirds of the way to the knuckles, on the skin.
        var wrist = bones[limb.Hand].Model.Translation;
        var knuckles = Enumerable.Range(1, 4).Aggregate(Vector3.Zero, (sum, f) => sum + bones[limb.Fingers[f][0]].Model.Translation) / 4;
        var centre = Vector3.Lerp(wrist, knuckles, 0.66f);
        var skin = Enumerable.Range(0, scene.ArmVertices).Where(v => (scene.Rest[v] - centre) is var d && (d - palm * Vector3.Dot(d, palm)).Length() < 0.022f && Vector3.Dot(d, palm) > 0 && ArmsView.SideOf(scene, v) == (limb.Left ? 1 : 2))
            .Select(v => Vector3.Dot(scene.Rest[v] - centre, palm)).DefaultIfEmpty(0.02f).Max();
        Palm = Vector3.Transform(centre + palm * skin - wrist, Quaternion.Conjugate(handQ));
        _palmDeep = Vector3.Dot(Palm, limb.HandPalm);
        _basis = Quaternion.Conjugate(Look(limb.HandAlong, limb.HandPalm));
    }

    private static Quaternion Look(Vector3 along, Vector3 palm)
    {
        var z = Vector3.Normalize(palm);
        var y = Vector3.Normalize(along - z * Vector3.Dot(along, z));
        var x = Vector3.Cross(y, z);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    // The hand's frame with the middle of its palm at `at`, facing `palm`, the knuckles toward `along`.
    public Pose Place(Vector3 at, Vector3 palm, Vector3 along)
    {
        var q = Quaternion.Normalize(Look(along, palm) * _basis);
        return new Pose(at - Vector3.Transform(Palm, q), q, Vector3.One);
    }

    // A finger's joints for its curls (degrees), spread (+ toward the thumb; the thumb: in front of the palm).
    public Quaternion[] Bend(int finger, float a, float b, float c, float side)
    {
        const float r = MathF.PI / 180;
        var first = finger == 0 ? Quaternion.CreateFromAxisAngle(_oppose, (_limb.Left ? 1 : -1) * side * r) : Quaternion.CreateFromAxisAngle(_spread[finger], (_limb.Left ? -1 : 1) * side * r);
        return
        [
            Quaternion.Normalize(_restLocal[finger][0] * first * Quaternion.CreateFromAxisAngle(_axis[finger][0], a * r)),
            Quaternion.Normalize(_restLocal[finger][1] * Quaternion.CreateFromAxisAngle(_axis[finger][1], b * r)),
            Quaternion.Normalize(_restLocal[finger][2] * Quaternion.CreateFromAxisAngle(_axis[finger][2], c * r)),
            _restLocal[finger][3],
        ];
    }

    // The middle of the fingertip's pad and the way it faces, for these joints.
    private (Vector3 At, Vector3 Way) Pad(Pose hand, int finger, Quaternion[] joints)
    {
        Matrix4x4.Invert(_scene.Bones[_limb.Hand].Model, out var inverse);
        var q = hand.R;
        var at = hand.T + Vector3.Transform(Vector3.Transform(_scene.Bones[_limb.Fingers[finger][0]].Model.Translation, inverse), q);
        for (var k = 0; ; k++)
        {
            q = Quaternion.Normalize(q * joints[k]);
            var bone = Vector3.Transform(_bone[finger][k], q);
            if (k < 2) { at += bone; continue; }
            var way = Vector3.Transform(_pad[finger][k], q);
            return (at + bone * 0.6f + way * _thick[finger][k], way);
        }
    }

    // A thing of this width (m) held between the thumb and the tips of the index and middle finger: the two
    // fingers bent at the knuckle, the thumb's pad put across from theirs, both as flat on it as they go.
    // Gives the three fingers' curls, the thumb's side, the middle of what is held and how far the thumb is
    // from where it should be (m).
    public (float[] Thumb, float Side, float[] Tips, Vector3 Middle, float Miss) Pinch(Pose hand, float width)
    {
        float[] best = [10, 10, 10, 10, 50, 35];
        var cost = float.MaxValue;
        for (var a = 20f; a <= 76; a += 8)
            for (var b = 10f; b <= 66; b += 8)
                Thumb([10, 15, 15, 10, a, b], 12, 5);
        for (var step = 4f; step >= 0.5f; step /= 2)
        {
            var from = best;
            for (var a = -1; a <= 1; a++)
                for (var b = -1; b <= 1; b++)
                    Thumb([from[0], from[1], from[2], from[3], from[4] + a * step, from[5] + b * step], step, 5);
        }
        var (tips, way) = Tips(best[4], best[5]);
        var thumb = Pad(hand, 0, Bend(0, best[0], best[1], best[2], best[3])).At;
        return (best[..3], best[3], Curl(best[4], best[5]), (tips + thumb) / 2, Vector3.Distance(thumb, tips + way * width));

        static float[] Curl(float a, float b) => [a, b, b * 0.55f];
        (Vector3 At, Vector3 Way) Tips(float a, float b)
        {
            var c = Curl(a, b);
            var (index, indexWay) = Pad(hand, 1, Bend(1, c[0], c[1], c[2], 0));
            var (middle, middleWay) = Pad(hand, 2, Bend(2, c[0], c[1], c[2], 0));
            return ((index + middle) / 2, Vector3.Normalize(indexWay + middleWay));
        }
        // The thumb's four angles round a start, `count` steps each.
        void Thumb(float[] from, float step, int count)
        {
            var (tips, way) = Tips(from[4], from[5]);
            Span<float> at = stackalloc float[4];
            for (var n = 0; n < count * count * count * count; n++)
            {
                for (int k = 0, m = n; k < 4; k++, m /= count) at[k] = from[k] + (m % count - count / 2) * step;
                if (at[0] is < -25 or > 40 || at[1] is < -5 or > 55 || at[2] is < -5 or > 60 || at[3] is < -25 or > 45) continue;
                var (pad, faces) = Pad(hand, 0, Bend(0, at[0], at[1], at[2], at[3]));
                var c = Vector3.Distance(pad, tips + way * width) + 0.01f * (1 + Vector3.Dot(faces, way)) + 0.00002f * (MathF.Abs(at[1] - 20) + MathF.Abs(at[2] - 20) + MathF.Abs(at[3] - 10));
                if (c < cost) (cost, best) = (c, [at[0], at[1], at[2], at[3], from[4], from[5]]);
            }
        }
    }

    // How deep each part of the finger is in the gun (m, + in it) with these curls.
    private float Deep(Pose hand, int finger, float[] curl, float side, TriSurface gun, int part) => Deep(hand, finger, Bend(finger, curl[0], curl[1], curl[2], side), gun, part);

    private float Deep(Pose hand, int finger, Quaternion[] joints, TriSurface gun, int part)
    {
        var q = hand.R;
        var restHand = _scene.Bones[_limb.Hand].Model;
        Matrix4x4.Invert(restHand, out var inverse);
        var at = hand.T + Vector3.Transform(Vector3.Transform(_scene.Bones[_limb.Fingers[finger][0]].Model.Translation, inverse), q);
        var deep = float.MinValue;
        for (var k = 0; k <= part; k++)
        {
            q = Quaternion.Normalize(q * joints[k]);
            var bone = Vector3.Transform(_bone[finger][k], q);
            if (k == part)
                foreach (var s in (float[])[0.3f, 0.55f, 0.8f, 0.98f])
                {
                    // A capsule on the bone, its closing side the skin's.
                    var d = gun.Signed(at + bone * s, out _, 0.05f);
                    deep = MathF.Max(deep, _thick[finger][k] - d);
                }
            at += bone;
        }
        return deep;
    }

    // What a finger bends to with ease: its end joint follows the middle one (the deep tendon bends the middle
    // first), so a finger never lies straight with only its tip hooked. The thumb's joints are freer.
    private (float Low, float High) End(int finger, float middle)
    {
        if (finger == 0) return (0, 55);
        var (straight, own) = (middle + _bent[finger][1], _bent[finger][2]);
        return (straight * 0.25f - own, MathF.Max(straight * 0.25f, MathF.Min(Most[2], straight * 0.6f + 6)) - own);
    }

    // Closes a finger on the gun: the angles, of those a finger has, that bring all three parts of it nearest
    // the gun without going in, into the palm or into the thumb (`thumb`, its joints), the joints bent about alike
    // and like the finger beside it (`beside`, its curls). `press`: how far the skin may sink (m).
    // `Gap`: what is left between (m, summed over the parts). `quick`: to a few degrees, where thousands are tried.
    public (float[] Curl, bool[] Touch, float Gap) Close(Pose hand, int finger, float side, TriSurface gun, float press = 0.0015f, float[]? beside = null, Quaternion[]? thumb = null, bool quick = false)
    {
        // The parts further out matter more: a hand holds with its fingertips.
        float[] weight = [0.6f, 1, 1.2f];
        var bent = _bent[finger];
        var other = thumb == null ? null : Enumerable.Range(1, 3).Select(k => Joint(hand, 0, thumb, k)).ToArray();
        var wrist = hand.T;
        var palm = Vector3.Transform(_limb.HandPalm, hand.R);
        var curl = finger == 0
            ? Search(finger, [-20, 0, 0], [MostThumb[0], MostThumb[1], MostThumb[2]], (a, b, c) => Fit(a, b, c) + 0.00004f * (MathF.Abs(a) + MathF.Abs(b - c)), quick)
            : Search(finger, [-10 - bent[0], 4 - bent[1], 0], [Most[0] - bent[0], Most[1] - bent[1], Most[2]], (a, b, c) =>
            {
                var cost = Fit(a, b, c) + 0.00008f * MathF.Abs(b + bent[1] - a - bent[0] - 10) + 0.0004f * MathF.Max(0, 15 - a - bent[0]);
                if (beside != null) cost += 0.0002f * (MathF.Max(0, MathF.Abs(a - beside[0]) - 6) + MathF.Max(0, MathF.Abs(b - beside[1]) - 6));
                return cost;
            }, quick);
        var joints = Bend(finger, curl[0], curl[1], curl[2], side);
        return (curl, [.. Enumerable.Range(0, 3).Select(k => Deep(hand, finger, joints, gun, k) > press - 0.003f)], Enumerable.Range(0, 3).Sum(k => MathF.Abs(Deep(hand, finger, joints, gun, k) - press)));

        float Fit(float a, float b, float c)
        {
            var cost = 0f;
            var joints = Bend(finger, a, b, c, side);
            for (var k = 0; k < 3; k++)
            {
                var deep = Deep(hand, finger, joints, gun, k) - press;
                cost += deep > 0 ? deep * 4 : MathF.Min(-deep, 0.03f) * weight[k];
            }
            if (finger == 0) return cost;
            var tip = Joint(hand, finger, joints, 3);
            cost += 6 * MathF.Max(0, _palmDeep + _thick[finger][2] - Vector3.Dot(tip - wrist, palm));
            if (other != null)
            {
                var last = Joint(hand, finger, joints, 2);
                for (var i = 0; i < 2; i++)
                    for (var k = 0; k <= 2; k++)
                        for (var j = 0; j <= 2; j++)
                            cost += 1.5f * MathF.Max(0, 0.016f - Vector3.Distance(Vector3.Lerp(last, tip, k / 2f), Vector3.Lerp(other[i], other[i + 1], j / 2f)));
            }
            return cost;
        }
    }

    // The finger as `was` has it (its joints, whatever they are), bent as a finger bends: its tip and its middle
    // joint as near as they go to where they were, out of the gun.
    public (float[] Curl, float Side, float Miss) Same(Pose hand, int finger, Quaternion[] was, TriSurface? gun)
    {
        var (tip, middle) = (Joint(hand, finger, was, 3), Joint(hand, finger, was, 2));
        var knuckle = Joint(hand, finger, was, 1);
        float[] most = finger == 0 ? MostThumb : [Most[0] - _bent[finger][0], Most[1] - _bent[finger][1], Most[2]];
        var best = (Curl: new float[3], Side: 0f, Cost: float.MaxValue);
        var spread = finger == 0 ? 40 : 12;
        for (var side = -spread; side <= spread; side += finger == 0 ? 5 : 3)
        {
            var cost = 0f;
            var curl = Search(finger, [-20, 0, 0], most, Cost);
            cost = Cost(curl[0], curl[1], curl[2]);
            if (cost < best.Cost) best = (curl, side, cost);

            float Cost(float a, float b, float c)
            {
                var joints = Bend(finger, a, b, c, side);
                var miss = Vector3.Distance(Joint(hand, finger, joints, 3), tip) + 0.5f * Vector3.Distance(Joint(hand, finger, joints, 2), middle) + 0.25f * Vector3.Distance(Joint(hand, finger, joints, 1), knuckle);
                if (gun != null)
                    for (var k = 1; k < 3; k++) miss += 1.5f * MathF.Max(0, Deep(hand, finger, [a, b, c], side, gun, k) - 0.004f);
                return miss + 0.00004f * MathF.Abs(side);
            }
        }
        return (best.Curl, best.Side, Vector3.Distance(Joint(hand, finger, Bend(finger, best.Curl[0], best.Curl[1], best.Curl[2], best.Side), 3), tip));
    }

    // How far the thumb's outer half stays from the fingers' (m, bone to bone), for all five fingers' joints.
    public float ThumbApart(Quaternion[][] joints)
    {
        var hand = new Pose(Vector3.Zero, Quaternion.Identity, Vector3.One);
        var apart = float.MaxValue;
        Vector3[] thumb = [Joint(hand, 0, joints[0], 1), Joint(hand, 0, joints[0], 2), Joint(hand, 0, joints[0], 3)];
        for (var f = 1; f < 5; f++)
        {
            Vector3[] finger = [Joint(hand, f, joints[f], 1), Joint(hand, f, joints[f], 2), Joint(hand, f, joints[f], 3)];
            for (var i = 0; i < 2; i++)
                for (var j = 0; j < 2; j++)
                    for (var m = 0; m <= 4; m++)
                        for (var n = 0; n <= 4; n++)
                            apart = MathF.Min(apart, Vector3.Distance(Vector3.Lerp(thumb[i], thumb[i + 1], m / 4f), Vector3.Lerp(finger[j], finger[j + 1], n / 4f)));
        }
        return apart;
    }

    // Where a finger's joint is: 0 the knuckle .. 3 the tip's end.
    private Vector3 Joint(Pose hand, int finger, Quaternion[] joints, int joint)
    {
        Matrix4x4.Invert(_scene.Bones[_limb.Hand].Model, out var inverse);
        var q = hand.R;
        var at = hand.T + Vector3.Transform(Vector3.Transform(_scene.Bones[_limb.Fingers[finger][0]].Model.Translation, inverse), q);
        for (var k = 0; k < joint; k++)
        {
            q = Quaternion.Normalize(q * joints[k]);
            at += Vector3.Transform(_bone[finger][k], q);
        }
        return at;
    }

    // The cheapest three angles within these and End: all over at 12 degrees (quick: 20), then closer round the best few (the best).
    private float[] Search(int finger, float[] low, float[] high, Func<float, float, float, float> cost, bool quick = false)
    {
        var found = new List<(float Cost, float A, float B, float C)>();
        float wide = quick ? 20 : 12;
        var ends = quick ? 1 : 3;
        for (var a = low[0]; a <= high[0]; a += wide)
            for (var b = low[1]; b <= high[1]; b += wide)
            {
                var (from, to) = End(finger, b);
                for (var i = 0; i <= ends; i++)
                {
                    var c = MathF.Min(high[2], from + (to - from) * i / ends);
                    found.Add((cost(a, b, c), a, b, c));
                }
            }
        found.Sort((x, y) => x.Cost.CompareTo(y.Cost));
        var best = found[0];
        foreach (var start in found.Take(quick ? 1 : 4))
        {
            var at = start;
            for (var step = wide / 2; step >= (quick ? 2 : 0.5f); step /= 2)
                for (var moved = true; moved;)
                {
                    moved = false;
                    for (var k = 0; k < 6; k++)
                    {
                        var d = k % 2 == 0 ? step : -step;
                        var a = Math.Clamp(at.A + (k / 2 == 0 ? d : 0), low[0], high[0]);
                        var b = Math.Clamp(at.B + (k / 2 == 1 ? d : 0), low[1], high[1]);
                        var (from, to) = End(finger, b);
                        var c = Math.Clamp(at.C + (k / 2 == 2 ? d : 0), from, MathF.Min(high[2], to));
                        var now = cost(a, b, c);
                        if (now < at.Cost - 1e-7f) (at, moved) = ((now, a, b, c), true);
                    }
                }
            if (at.Cost < best.Cost) best = at;
        }
        return [best.A, best.B, best.C];
    }
}
