//
//  A biped's joints as body keys drive them (README "Body keys"): the hips, the spine up to the
//  chest, the neck and head, each arm (collar, upper arm, forearm, hand, fingers) and each leg
//  (thigh, shin, foot, toes). Found by the template's names (Mixamo's, with or without the
//  `mixamorig:` prefix), so every biped rigged by `rig` or by Mixamo takes them; a rig without one of
//  the joints it needs is refused, saying which.
//

using System.Numerics;
using MeshConvert.Rig;

namespace MeshConvert.Body;

public sealed class BodyLimb
{
    public string Side = "", Kind = "";     // Left|Right, arm|leg
    public int Clavicle = -1, Root, Mid, End, Toe = -1;
    public float Upper, Lower;              // rest lengths, head to head
    public Vector3 Bend;                    // the convention the elbow or knee is read against: arms back, legs forward
    public int[][] Fingers = [];            // thumb, index, middle, ring, pinky: their joints, base first ([] when missing)
    public Vector3[][] CurlAxes = [];       // per finger joint: the axis it curls about, in its own rest frame
}

public sealed class BodyRig
{
    public static readonly string[] FingerNames = ["Thumb", "Index", "Middle", "Ring", "Pinky"];

    public List<RigBone> Bones = [];
    public string[] Short = [];
    public int Hips, Neck = -1, Head;
    public int[] Spine = [];                // above the hips up to the chest (the last)
    public BodyLimb[] Arms = new BodyLimb[2], Legs = new BodyLimb[2];   // 0 left, 1 right
    public Quaternion[] RestQ = [];         // each bone's rest turn in model space
    public Vector3[] RestHead = [];
    public Quaternion[] RestLocalQ = [];
    public Vector3[] RestLocalT = [];
    public bool[] Driven = [];              // set by the body's tracks (the rest: `bone` tracks)
    public float Height;                    // the head's top over the lowest foot joint at rest
    public float Ground;                    // the lowest ball (or ankle) at rest

    public int Find(string name)
    {
        for (var i = 0; i < Short.Length; i++)
            if (string.Equals(Short[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    // A joint the body drives by a rule (a finger's curl, a toe's bend, a spine or neck joint's
    // share of the turn above it), which a `bone` track may key instead when the rule can't carry it.
    public bool Overridable(int j) => j == Neck || Array.IndexOf(Spine, j) is var i && i >= 0 && i < Spine.Length - 1
        || Legs.Any(l => l.Toe == j) || Arms.Any(a => a.Fingers.Any(x => x.Contains(j)));

    public static string Bare(string name) => name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..] : name;

    public static BodyRig Of(List<RigBone> bones, string what)
    {
        var rig = new BodyRig { Bones = bones, Short = bones.Select(b => Bare(b.Name)).ToArray() };
        var missing = new List<string>();
        int Need(string name)
        {
            var k = rig.Find(name);
            if (k < 0) missing.Add(name);
            return k;
        }
        rig.Hips = Need("Hips");
        rig.Head = Need("Head");
        var arms = new[] { "Left", "Right" }.Select(s => (s, Need(s + "Arm"), Need(s + "ForeArm"), Need(s + "Hand"))).ToArray();
        var legs = new[] { "Left", "Right" }.Select(s => (s, Need(s + "UpLeg"), Need(s + "Leg"), Need(s + "Foot"))).ToArray();
        if (missing.Count > 0)
            throw new ArgumentException($"{what}: body keys need a biped's joints by the template's names (Hips, Spine..., Head, Left/Right Arm ForeArm Hand, UpLeg Leg Foot); it has no {string.Join(", ", missing)}");
        var count = bones.Count;
        rig.RestQ = new Quaternion[count];
        rig.RestHead = new Vector3[count];
        rig.RestLocalQ = new Quaternion[count];
        rig.RestLocalT = new Vector3[count];
        for (var j = 0; j < count; j++)
        {
            rig.RestQ[j] = BodyMath.Rotation(bones[j].Model);
            rig.RestHead[j] = bones[j].Model.Translation;
            rig.RestLocalQ[j] = BodyMath.Rotation(bones[j].RestLocal);
            rig.RestLocalT[j] = bones[j].RestLocal.Translation;
        }
        bool Below(int bone, int above)
        {
            for (var p = bones[bone].ParentIndex; p >= 0; p = bones[p].ParentIndex)
                if (p == above) return true;
            return false;
        }

        // The spine: the head's ancestors above the hips; the chest is the one the arms hang from.
        var chain = new List<int>();
        for (var p = bones[rig.Head].ParentIndex; p >= 0 && p != rig.Hips; p = bones[p].ParentIndex) chain.Add(p);
        chain.Reverse();
        var shoulderOf = bones[arms[0].Item2].ParentIndex;
        var chest = chain.FindLastIndex(j => j == shoulderOf || Below(arms[0].Item2, j));
        if (chest < 0) throw new ArgumentException($"{what}: the arms don't hang from the head's spine");
        rig.Spine = chain.Take(chest + 1).ToArray();
        var aboveChest = chain.Skip(chest + 1).ToList();
        if (aboveChest.Count > 1) throw new ArgumentException($"{what}: {aboveChest.Count} joints between the chest ({rig.Short[chain[chest]]}) and the head: body keys take one neck");
        rig.Neck = aboveChest.Count == 1 ? aboveChest[0] : -1;
        if (rig.Spine.Length == 0) throw new ArgumentException($"{what}: no spine joint between the hips and the head");

        for (var s = 0; s < 2; s++)
        {
            var (side, root, mid, end) = arms[s];
            var limb = new BodyLimb { Side = side, Kind = "arm", Root = root, Mid = mid, End = end, Bend = new Vector3(0, 0, -1) };
            var up = bones[root].ParentIndex;
            if (up >= 0 && up != rig.Spine[^1] && bones[up].ParentIndex == rig.Spine[^1]) limb.Clavicle = up;
            else if (up != rig.Spine[^1]) throw new ArgumentException($"{what}: {side}Arm hangs from {rig.Short[up]}, not from the chest or a collar bone on it");
            limb.Fingers = FingerNames.Select(f => Enumerable.Range(1, 3).Select(k => rig.Find($"{side}Hand{f}{k}")).Where(k => k >= 0).ToArray()).ToArray();
            rig.Arms[s] = limb;
        }
        for (var s = 0; s < 2; s++)
        {
            var (side, root, mid, end) = legs[s];
            var toe = rig.Find(side + "ToeBase");
            rig.Legs[s] = new BodyLimb { Side = side, Kind = "leg", Root = root, Mid = mid, End = end, Toe = toe >= 0 && bones[toe].ParentIndex == end ? toe : -1, Bend = new Vector3(0, 0, 1) };
        }
        foreach (var limb in rig.Arms.Concat(rig.Legs))
        {
            limb.Upper = (rig.RestHead[limb.Mid] - rig.RestHead[limb.Root]).Length();
            limb.Lower = (rig.RestHead[limb.End] - rig.RestHead[limb.Mid]).Length();
            if (bones[limb.Mid].ParentIndex != limb.Root || bones[limb.End].ParentIndex != limb.Mid)
                throw new ArgumentException($"{what}: {rig.Short[limb.Root]}, {rig.Short[limb.Mid]}, {rig.Short[limb.End]} are not one chain (a twist bone between them?): body keys take two-bone limbs");
        }

        rig.Driven = new bool[count];
        void Drive(int j) { if (j >= 0) rig.Driven[j] = true; }
        Drive(rig.Hips);
        Drive(rig.Head);
        Drive(rig.Neck);
        foreach (var j in rig.Spine) Drive(j);
        foreach (var limb in rig.Arms.Concat(rig.Legs))
        {
            Drive(limb.Clavicle); Drive(limb.Root); Drive(limb.Mid); Drive(limb.End); Drive(limb.Toe);
            foreach (var finger in limb.Fingers) foreach (var j in finger) Drive(j);
        }
        foreach (var arm in rig.Arms) arm.CurlAxes = arm.Fingers.Select(f => f.Select(j => rig.CurlAxis(arm, j)).ToArray()).ToArray();

        var top = rig.RestHead[rig.Head] + Vector3.TransformNormal(Vector3.UnitY, bones[rig.Head].Model) * bones[rig.Head].Length;
        rig.Ground = rig.Legs.Min(l => rig.RestHead[l.Toe >= 0 ? l.Toe : l.End].Y);
        rig.Height = MathF.Max(0.2f, top.Y - rig.Legs.Min(l => rig.RestHead[l.End].Y) + 0.05f);
        return rig;
    }

    // The axis a finger joint curls about, in its own rest frame: across the finger, signed so the
    // tip goes toward the palm (AutoRig/PoseTest.cs CurlAxis, the pose test's `curl`).
    private Vector3 CurlAxis(BodyLimb arm, int bone)
    {
        int Get(string n) => Find(arm.Side + n);
        int hand = arm.End, index = Get("HandIndex1"), pinky = Get("HandPinky1"), thumb = Get("HandThumb3");
        var along = Vector3.TransformNormal(Vector3.UnitY, Bones[bone].Model);
        Vector3 axis;
        if (index < 0 || pinky < 0 || thumb < 0) axis = Vector3.Cross(along, Vector3.UnitY);
        else
        {
            var palm = Vector3.Cross(RestHead[index] - RestHead[hand], RestHead[pinky] - RestHead[hand]);
            axis = Vector3.Cross(along, palm);
            if (axis.LengthSquared() > 1e-12f)
            {
                axis = Vector3.Normalize(axis);
                var toward = Vector3.Cross(axis, along);
                var thumbTip = RestHead[thumb] + Vector3.TransformNormal(Vector3.UnitY, Bones[thumb].Model) * Bones[thumb].Length;
                if (Vector3.Dot(toward, thumbTip - (RestHead[index] + RestHead[pinky]) * 0.5f) < 0) axis = -axis;
            }
        }
        if (axis.LengthSquared() < 1e-12f) axis = Vector3.UnitX;
        return Vector3.Normalize(Vector3.Transform(Vector3.Normalize(axis), Quaternion.Inverse(RestQ[bone])));
    }
}
