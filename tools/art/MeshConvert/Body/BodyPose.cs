//
//  One frame of a body as its keys say it (README "Body keys"), read off a posed skeleton and made
//  back into one:
//
//    hips      where the hips joint is (model metres) and its turn from rest
//    chest     the top spine joint's turn; the joints below it share the turn from the hips' by the
//              track's `share` (measured from the clip; default even)
//    head      the head's turn; the neck takes `share` of it from the chest's
//    shoulder  a collar bone's turn on the chest (none: it rides the chest)
//    hand      the wrist (the hand joint) and the hand's turn; the elbow by two-bone IK
//    elbow     where the elbow points (a direction across the shoulder-to-wrist line), the upper arm's
//              roll and the forearm's twist about their own lengths against the plain fold
//    fingers   each finger's curl (thumb index middle ring pinky), every joint of it alike
//    foot      the ankle (the foot joint), the foot's turn and the toes' bend; the knee by IK
//    knee      as elbow, for the leg
//    bone      any other joint that moves: its own turn (and offset), as a clip keys it
//
//  Turns are from rest, in model axes, applied after the rest turn: world = turn * rest.
//

using System.Numerics;

namespace MeshConvert.Body;

public sealed class LimbFrame
{
    public Vector3 End;                     // wrist or ankle, model space
    public Quaternion Turn = Quaternion.Identity;   // hand or foot, from rest
    public Vector3 Pole;                    // where the elbow or knee points
    public float Roll, Twist;               // upper and lower bone about their lengths, degrees
    public Quaternion Clavicle = Quaternion.Identity;   // on the chest
    public float Toe;                       // the toes' bend about the foot's x
    public float[] Fingers = new float[5];
}

public sealed class BodyFrame
{
    public Vector3 HipsAt;
    public Quaternion Hips = Quaternion.Identity, Chest = Quaternion.Identity, Head = Quaternion.Identity;
    public LimbFrame[] Arms = [new(), new()], Legs = [new(), new()];
    public Quaternion[] Other = [];         // per bone not driven: its basis (local turn on its rest)
    public Vector3[] OtherT = [];
}

// What a clip's hands and toes hold throughout (README "Body keys", "Shapes"): each finger joint's
// own turn and each foot's toe turn at the clip's first frame, less its curl. The fingers' curls and
// the toes' bend are read from these and added to them, so a hand the clip holds still is a shape
// and no keys.
public sealed class BodyShapes
{
    public Quaternion[] Finger = [];        // per bone (identity: none), its basis before the curl
    public Quaternion[] Toe = [Quaternion.Identity, Quaternion.Identity];   // per side, on the foot, before the bend

    public static BodyShapes None(BodyRig rig) => new() { Finger = Enumerable.Repeat(Quaternion.Identity, rig.Bones.Count).ToArray() };

    public static BodyShapes From(BodyRig rig, Matrix4x4[] world)
    {
        var (q, p) = BodyPose.Split(world);
        var o = None(rig);
        for (var s = 0; s < 2; s++)
        {
            var arm = rig.Arms[s];
            for (var k = 0; k < arm.Fingers.Length; k++)
                for (var i = 0; i < arm.Fingers[k].Length; i++)
                {
                    var j = arm.Fingers[k][i];
                    var basis = BodyPose.Basis(rig, q, p, j).Q;
                    var axis = arm.CurlAxes[k][i];
                    var curl = BodyMath.TwistAbout(basis, axis);
                    o.Finger[j] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis, -curl / BodyMath.Deg) * basis);
                }
            var leg = rig.Legs[s];
            if (leg.Toe < 0) continue;
            var foot = q[leg.End] * Quaternion.Inverse(rig.RestQ[leg.End]);
            var t = Quaternion.Normalize(Quaternion.Inverse(foot) * q[leg.Toe] * Quaternion.Inverse(rig.RestQ[leg.Toe]));
            var bend = BodyMath.TwistAbout(t, Vector3.UnitX);
            o.Toe[s] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -bend / BodyMath.Deg) * t);
        }
        return o;
    }
}

// What a solve had to give way on (README "Body keys", "Limits").
public sealed class BodyLimits
{
    public int ShortFrames;                 // a wrist or ankle out of reach: the limb straightened toward it
    public float ShortCm;                   // the farthest it fell short
    public string ShortAt = "";
    public int WrongBend;                   // an elbow or knee pointed the way it can't fold
    public string WrongAt = "";
    public float WorstFold = 1;             // the elbow or knee pointing most against its way (cosine; -1 straight against)
    public string WorstFoldAt = "";
    public float TwistMax;                  // the largest forearm or shin twist asked for, degrees
    public string TwistAt = "";
}

public static class BodyPose
{
    public const float Reach = 0.9995f;     // a limb is never drawn fully straight (its fold would be undefined)
    public const float TwistLimit = 110;    // a forearm or shin twisted past this is out of a body's range (reported)

    // Each bone's world turn (row-vector matrices' rotation) and head.
    public static (Quaternion[] Q, Vector3[] P) Split(Matrix4x4[] world)
    {
        var q = new Quaternion[world.Length];
        var p = new Vector3[world.Length];
        for (var j = 0; j < world.Length; j++)
        {
            q[j] = BodyMath.Rotation(world[j]);
            p[j] = world[j].Translation;
        }
        return (q, p);
    }

    private static Quaternion Delta(BodyRig rig, Quaternion[] q, int j) => Quaternion.Normalize(q[j] * Quaternion.Inverse(rig.RestQ[j]));

    // The fold of a two-bone limb from its root to a target with the bend pointing along `pole`:
    // the middle joint, and each bone's turn before its roll or twist.
    public static (Vector3 Mid, Vector3 End, Quaternion Upper, Quaternion Lower, Vector3 D1, Vector3 D2, float Short) Fold(BodyRig rig, BodyLimb limb, Vector3 root, Vector3 target, Vector3 pole)
    {
        float l1 = limb.Upper, l2 = limb.Lower;
        var d = target - root;
        var r = d.Length();
        var axis = r > 1e-6f ? d / r : Vector3.Normalize(rig.RestHead[limb.End] - rig.RestHead[limb.Root]);
        var reach = (l1 + l2) * Reach;
        var shortBy = MathF.Max(0, r - reach);
        r = Math.Clamp(r, MathF.Abs(l1 - l2) * 1.001f + 1e-5f, reach);
        var p = BodyMath.Across(pole, axis);
        if (p.LengthSquared() < 1e-10f) p = BodyMath.Across(limb.Bend, axis);
        if (p.LengthSquared() < 1e-10f) p = BodyMath.Across(Vector3.UnitY, axis);
        p = Vector3.Normalize(p);
        var ca = Math.Clamp((l1 * l1 + r * r - l2 * l2) / (2 * l1 * r), -1f, 1f);
        var mid = root + l1 * (ca * axis + MathF.Sqrt(MathF.Max(0, 1 - ca * ca)) * p);
        var end = root + r * axis;
        var d1 = Vector3.Normalize(mid - root);
        var d2 = Vector3.Normalize(end - mid);
        var hinge = Vector3.Normalize(Vector3.Cross(p, axis));
        var (r1, r2, rh) = RestFold(rig, limb);
        var upper = BodyMath.FromFrames(r1, rh, d1, hinge) * rig.RestQ[limb.Root];
        var lower = BodyMath.FromFrames(r2, rh, d2, hinge) * rig.RestQ[limb.Mid];
        return (mid, end, Quaternion.Normalize(upper), Quaternion.Normalize(lower), d1, d2, shortBy);
    }

    private static (Vector3 D1, Vector3 D2, Vector3 Hinge) RestFold(BodyRig rig, BodyLimb limb)
    {
        Vector3 root = rig.RestHead[limb.Root], mid = rig.RestHead[limb.Mid], end = rig.RestHead[limb.End];
        var axis = Vector3.Normalize(end - root);
        var p = Vector3.Normalize(BodyMath.Across(limb.Bend, axis));
        return (Vector3.Normalize(mid - root), Vector3.Normalize(end - mid), Vector3.Normalize(Vector3.Cross(p, axis)));
    }

    // ---- reading ----

    public static BodyFrame Read(BodyRig rig, Matrix4x4[] world, BodyFrame? before, BodyShapes shapes)
    {
        var (q, p) = Split(world);
        var f = new BodyFrame
        {
            HipsAt = p[rig.Hips], Hips = Delta(rig, q, rig.Hips), Chest = Delta(rig, q, rig.Spine[^1]), Head = Delta(rig, q, rig.Head),
            Other = new Quaternion[rig.Bones.Count], OtherT = new Vector3[rig.Bones.Count],
        };
        for (var s = 0; s < 2; s++)
        {
            f.Arms[s] = ReadLimb(rig, rig.Arms[s], q, p, f.Chest, before?.Arms[s], shapes, s);
            f.Legs[s] = ReadLimb(rig, rig.Legs[s], q, p, f.Chest, before?.Legs[s], shapes, s);
        }
        // Every joint's own basis: the bones the body doesn't drive are keyed by it, and a finger
        // or toe the curl can't carry may be too (a `bone` track over its curl).
        for (var j = 0; j < rig.Bones.Count; j++)
        {
            var (basis, t) = Basis(rig, q, p, j);
            f.Other[j] = basis;
            f.OtherT[j] = t;
        }
        return f;
    }

    // A bone's basis (its turn and offset on its rest, in its own frame), as the clip keys it.
    public static (Quaternion Q, Vector3 T) Basis(BodyRig rig, Quaternion[] q, Vector3[] p, int j)
    {
        var parent = rig.Bones[j].ParentIndex;
        Quaternion parentQ = parent >= 0 ? q[parent] : Quaternion.Identity;
        Vector3 parentP = parent >= 0 ? p[parent] : Vector3.Zero;
        var localQ = Quaternion.Inverse(parentQ) * q[j];
        var localT = Vector3.Transform(p[j] - parentP, Quaternion.Inverse(parentQ));
        var basis = Quaternion.Normalize(Quaternion.Inverse(rig.RestLocalQ[j]) * localQ);
        var t = Vector3.Transform(localT - rig.RestLocalT[j], Quaternion.Inverse(rig.RestLocalQ[j]));
        return (basis, t);
    }

    private static LimbFrame ReadLimb(BodyRig rig, BodyLimb limb, Quaternion[] q, Vector3[] p, Quaternion chest, LimbFrame? before, BodyShapes shapes, int side)
    {
        var l = new LimbFrame { End = p[limb.End], Turn = Delta(rig, q, limb.End) };
        if (limb.Clavicle >= 0) l.Clavicle = Quaternion.Normalize(Quaternion.Inverse(chest) * Delta(rig, q, limb.Clavicle));
        var axis = p[limb.End] - p[limb.Root];
        var across = axis.LengthSquared() > 1e-10f ? BodyMath.Across(p[limb.Mid] - p[limb.Root], Vector3.Normalize(axis)) : Vector3.Zero;
        l.Pole = across.Length() > 0.002f * rig.Height ? Vector3.Normalize(across) : before?.Pole ?? Vector3.Normalize(BodyMath.Across(limb.Bend, Vector3.Normalize(axis)));
        var fold = Fold(rig, limb, p[limb.Root], p[limb.End], l.Pole);
        l.Roll = BodyMath.TwistAbout(Quaternion.Normalize(q[limb.Root] * Quaternion.Inverse(fold.Upper)), fold.D1);
        l.Twist = BodyMath.TwistAbout(Quaternion.Normalize(q[limb.Mid] * Quaternion.Inverse(fold.Lower)), fold.D2);
        if (before != null)
        {
            l.Roll = BodyMath.Near(l.Roll, before.Roll);
            l.Twist = BodyMath.Near(l.Twist, before.Twist);
        }
        if (limb.Toe >= 0)
        {
            var toe = Quaternion.Normalize(Quaternion.Inverse(l.Turn) * Delta(rig, q, limb.Toe) * Quaternion.Inverse(shapes.Toe[side]));
            l.Toe = BodyMath.TwistAbout(toe, Vector3.UnitX);
            if (before != null) l.Toe = BodyMath.Near(l.Toe, before.Toe);
        }
        for (var k = 0; k < limb.Fingers.Length; k++)
        {
            var joints = limb.Fingers[k];
            if (joints.Length == 0) continue;
            var sum = 0f;
            for (var i = 0; i < joints.Length; i++)
                sum += BodyMath.TwistAbout(Quaternion.Normalize(Basis(rig, q, p, joints[i]).Q * Quaternion.Inverse(shapes.Finger[joints[i]])), limb.CurlAxes[k][i]);
            l.Fingers[k] = sum / joints.Length;
            if (before != null) l.Fingers[k] = BodyMath.Near(l.Fingers[k], before.Fingers[k]);
        }
        return l;
    }

    // ---- making ----

    // The skeleton the frame says: every bone's world matrix. `spine` shares the turn from the hips'
    // to the chest's among the spine joints below the chest, `neck` the head's from the chest's.
    public static Matrix4x4[] Solve(BodyRig rig, BodyFrame f, float[] spine, float neck, BodyShapes shapes, BodyLimits? limits = null, string at = "")
    {
        var count = rig.Bones.Count;
        var q = new Quaternion[count];
        var p = new Vector3[count];
        var world = new Matrix4x4[count];
        var role = Roles(rig);
        var rel = Quaternion.Normalize(Quaternion.Inverse(f.Hips) * f.Chest);
        var headRel = Quaternion.Normalize(Quaternion.Inverse(f.Chest) * f.Head);
        for (var j = 0; j < count; j++)
        {
            var parent = rig.Bones[j].ParentIndex;
            var fk = parent >= 0 ? p[parent] + Vector3.Transform(rig.RestLocalT[j], q[parent]) : rig.RestLocalT[j];
            var (kind, side, index) = role[j];
            // A joint the body drives by a rule, keyed as a bone over it.
            if (kind != Role.Other && f.Other.Length > j && f.Other[j] != default && rig.Overridable(j)) kind = Role.Other;
            switch (kind)
            {
                case Role.Hips:
                    q[j] = f.Hips * rig.RestQ[j];
                    p[j] = f.HipsAt;
                    break;
                case Role.Spine:
                    var share = index == rig.Spine.Length - 1 ? 1 : index < spine.Length ? spine[index] : (index + 1f) / rig.Spine.Length;
                    q[j] = f.Hips * BodyMath.Part(rel, share) * rig.RestQ[j];
                    p[j] = fk;
                    break;
                case Role.Neck:
                    q[j] = f.Chest * BodyMath.Part(headRel, neck) * rig.RestQ[j];
                    p[j] = fk;
                    break;
                case Role.Head:
                    q[j] = f.Head * rig.RestQ[j];
                    p[j] = fk;
                    break;
                case Role.Clavicle:
                    q[j] = f.Chest * f.Arms[side].Clavicle * rig.RestQ[j];
                    p[j] = fk;
                    break;
                case Role.Root:
                    {
                        var limb = index == 0 ? rig.Arms[side] : rig.Legs[side];
                        var lf = index == 0 ? f.Arms[side] : f.Legs[side];
                        p[j] = fk;
                        var fold = Fold(rig, limb, fk, lf.End, lf.Pole);
                        q[j] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(fold.D1, lf.Roll / BodyMath.Deg) * fold.Upper);
                        var mid = limb.Mid;
                        q[mid] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(fold.D2, lf.Twist / BodyMath.Deg) * fold.Lower);
                        if (limits != null)
                        {
                            var name = $"{(side == 0 ? "left" : "right")} {limb.Kind} at {at}";
                            if (fold.Short > 0.001f)
                            {
                                limits.ShortFrames++;
                                if (fold.Short * 100 > limits.ShortCm) { limits.ShortCm = fold.Short * 100; limits.ShortAt = name; }
                            }
                            // The fold must open the anatomical way: a knee forward of the hips, an elbow
                            // back of the chest or out to the side, unless the arm is raised past level
                            // (then an elbow points forward or up as well) or reaches across the body.
                            var facing = Vector3.Transform(limb.Bend, index == 0 ? f.Chest : f.Hips);
                            var reachAxis = fold.End - fk;
                            var across = reachAxis.LengthSquared() > 1e-10f ? BodyMath.Across(fold.Mid - fk, Vector3.Normalize(reachAxis)) : Vector3.Zero;
                            var upper = Vector3.Transform(Vector3.Normalize(fold.Mid - fk), Quaternion.Inverse(f.Chest));
                            var raised = index == 0 && upper.Y > BodyLimitsTable.RaisedArm;
                            var bent = across.Length() > 0.1f * limb.Upper;
                            var dot = bent ? Vector3.Dot(Vector3.Normalize(across), facing) : 1;
                            if (!raised && bent && dot < limits.WorstFold) { limits.WorstFold = dot; limits.WorstFoldAt = name; }
                            if (!raised && bent && dot < BodyLimitsTable.WrongBendCos)
                            {
                                limits.WrongBend++;
                                if (limits.WrongAt.Length == 0) limits.WrongAt = name;
                            }
                            if (MathF.Abs(lf.Twist) > limits.TwistMax) { limits.TwistMax = MathF.Abs(lf.Twist); limits.TwistAt = name; }
                        }
                        break;
                    }
                case Role.Mid:
                    p[j] = fk;      // its turn was set with the root's
                    break;
                case Role.End:
                    {
                        var lf = index == 0 ? f.Arms[side] : f.Legs[side];
                        q[j] = lf.Turn * rig.RestQ[j];
                        p[j] = fk;
                        break;
                    }
                case Role.Toe:
                    q[j] = f.Legs[side].Turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, f.Legs[side].Toe / BodyMath.Deg) * shapes.Toe[side] * rig.RestQ[j];
                    p[j] = fk;
                    break;
                case Role.Finger:
                    {
                        var arm = rig.Arms[side];
                        var (finger, joint) = (index / 8, index % 8);
                        var basis = Quaternion.CreateFromAxisAngle(arm.CurlAxes[finger][joint], f.Arms[side].Fingers[finger] / BodyMath.Deg) * shapes.Finger[j];
                        q[j] = Quaternion.Normalize(q[parent] * rig.RestLocalQ[j] * basis);
                        p[j] = fk;
                        break;
                    }
                default:
                    {
                        var basis = j < f.Other.Length && f.Other[j] != default ? f.Other[j] : Quaternion.Identity;
                        var t = j < f.OtherT.Length ? f.OtherT[j] : Vector3.Zero;
                        Quaternion parentQ = parent >= 0 ? q[parent] : Quaternion.Identity;
                        q[j] = Quaternion.Normalize(parentQ * rig.RestLocalQ[j] * basis);
                        p[j] = fk + Vector3.Transform(Vector3.Transform(t, rig.RestLocalQ[j]), parentQ);
                        break;
                    }
            }
            q[j] = Quaternion.Normalize(q[j]);
            world[j] = BodyMath.World(q[j], p[j]);
        }
        return world;
    }

    private enum Role { Other, Hips, Spine, Neck, Head, Clavicle, Root, Mid, End, Toe, Finger }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BodyRig, (Role, int, int)[]> RoleCache = [];

    private static (Role Kind, int Side, int Index)[] Roles(BodyRig rig)
    {
        if (RoleCache.TryGetValue(rig, out var done)) return done;
        var roles = new (Role, int, int)[rig.Bones.Count];
        roles[rig.Hips] = (Role.Hips, 0, 0);
        for (var i = 0; i < rig.Spine.Length; i++) roles[rig.Spine[i]] = (Role.Spine, 0, i);
        if (rig.Neck >= 0) roles[rig.Neck] = (Role.Neck, 0, 0);
        roles[rig.Head] = (Role.Head, 0, 0);
        for (var s = 0; s < 2; s++)
        {
            var arm = rig.Arms[s];
            if (arm.Clavicle >= 0) roles[arm.Clavicle] = (Role.Clavicle, s, 0);
            roles[arm.Root] = (Role.Root, s, 0);
            roles[arm.Mid] = (Role.Mid, s, 0);
            roles[arm.End] = (Role.End, s, 0);
            for (var k = 0; k < arm.Fingers.Length; k++)
                for (var i = 0; i < arm.Fingers[k].Length; i++) roles[arm.Fingers[k][i]] = (Role.Finger, s, k * 8 + i);
            var leg = rig.Legs[s];
            roles[leg.Root] = (Role.Root, s, 1);
            roles[leg.Mid] = (Role.Mid, s, 1);
            roles[leg.End] = (Role.End, s, 1);
            if (leg.Toe >= 0) roles[leg.Toe] = (Role.Toe, s, 1);
        }
        RoleCache.AddOrUpdate(rig, roles);
        return roles;
    }
}
