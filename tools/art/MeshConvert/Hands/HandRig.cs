//
//  The hands of a skeleton, found by name (`<Left|Right>Hand`, `<Side>Hand<Thumb|Index|Middle|Ring|Pinky><1..4>`,
//  any prefix such as `mixamorig:`), with the axes a person's hand has, read from the joints alone
//  at rest: never from the skin, so a new glove or sleeve on the same bones reads the same.
//
//    along    wrist to the knuckles (the mean of the fingers' first joints)
//    radial   across the palm toward the thumb's side (index knuckle minus little finger's)
//    volar    out of the palm, by the hand's side: a right hand's volar is radial x along, a
//             left hand's along x radial (anatomical position: palm forward, thumb out)
//
//  A finger's phalanges are its bones 1..3 (`Index1` the knuckle, MCP; `Index2` the middle joint,
//  PIP; `Index3` the end joint, DIP; a fourth bone is the tip's end, Mixamo's, and is no joint).
//  The thumb's are its metacarpal (`Thumb1`, whose head is the base joint, CMC), its first
//  phalanx (`Thumb2`, the thumb's knuckle, MCP) and its last (`Thumb3`, the end joint, IP).
//  Each phalanx keeps, in its own bone's frame, the way to the next joint and its hinge: the axis
//  a flexion turns it about by the right hand rule (h = along x volar), so flexion is + and a
//  backward bend -. A finger's hinge is the hand's: its first phalanx at rest crossed with the
//  palm's volar. The thumb's comes from its own bend at rest (the larger of its two), turned
//  to the side its pad faces (toward the palm and the little finger), or from that side alone
//  when it rests straight.
//

using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.Rig;

namespace MeshConvert.Hands;

public sealed class HandFinger
{
    public string Name = "";                // thumb, index, middle, ring, little
    public bool Thumb;
    public int[] Bones = [];                // the phalanges (thumb: metacarpal, proximal, distal)
    public int Tip = -1;                    // the bone at the tip's end (no joint), else -1
    public Vector3[] Along = [];            // per phalanx, in its bone's frame: to the next joint
    public Vector3[] Hinge = [];            // per phalanx, in its bone's frame: the flexion axis
    public float[] Length = [];             // per phalanx, metres
    public Vector3 Base;                    // a finger's metacarpal line (the wrist to its knuckle, in the palm's plane), hand frame
    public Vector3 BaseDir, BaseHinge;      // its first phalanx's way and hinge at rest, hand frame: what a roll at its base is told against
    public float Width;                     // the knuckle spacing to its neighbours (a phalanx's thickness is a share of it: Thick)
    public float[] RestTwist = [];          // per joint, the roll at rest (told against: a roll is the change from the rest)

    // A phalanx's thickness: the first 0.85 of the knuckle spacing, the middle 0.75, the last 0.68.
    public float Thick(int k) => Width * (k == 0 ? 0.85f : k == 1 ? 0.75f : 0.68f);

    public string Joint(int k) => Thumb ? k switch { 0 => "base", 1 => "knuckle", _ => "end joint" } : k switch { 0 => "knuckle", 1 => "middle joint", _ => "end joint" };
}

public sealed class Hand
{
    public string Side = "";                // left, right
    public int Bone;
    public Vector3 Along, Radial, Volar;    // in the hand bone's frame
    public List<HandFinger> Fingers = [];   // thumb first when it has one, then index to little
    public float Width;                     // the mean knuckle spacing (a finger's thickness)
    public float KnuckleSpan;               // index knuckle to the little finger's
    public List<string> Notes = [];
    public HandFinger? Thumb => Fingers.Find(f => f.Thumb);
    public IEnumerable<HandFinger> Long => Fingers.Where(f => !f.Thumb);
}

public sealed class HandRig
{
    public IReadOnlyList<RigBone> Bones = [];
    public List<Hand> Hands = [];
    public string Why = "";                 // when there is no hand to judge: why

    private static readonly Regex HandName = new(@"^(Left|Right)Hand$", RegexOptions.Compiled);
    private static readonly Regex DigitName = new(@"^(Left|Right)Hand(Thumb|Index|Middle|Ring|Pinky)(\d)$", RegexOptions.Compiled);
    private static readonly string[] Order = ["Thumb", "Index", "Middle", "Ring", "Pinky"];
    public static string Plain(string digit) => digit switch { "Pinky" => "little", _ => digit.ToLowerInvariant() };

    public const float BaseSpread = 0.55f;  // the metacarpal bases' span over their heads' (a hand's: about 4 cm to 7)

    public static string Short(string name) => name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..] : name;

    public static HandRig Find(IReadOnlyList<RigBone> bones)
    {
        var rig = new HandRig { Bones = bones };
        var names = bones.Select(b => Short(b.Name)).ToArray();
        foreach (var side in new[] { "Right", "Left" })
        {
            var handBone = Array.FindIndex(names, n => n == side + "Hand");
            if (handBone < 0) continue;
            var hand = new Hand { Side = side.ToLowerInvariant(), Bone = handBone };
            var found = new Dictionary<string, List<int>>();
            for (var b = 0; b < names.Length; b++)
                if (DigitName.Match(names[b]) is { Success: true } m && m.Groups[1].Value == side)
                {
                    if (!found.TryGetValue(m.Groups[2].Value, out var list)) found[m.Groups[2].Value] = list = [];
                    list.Add(b);
                }
            foreach (var digit in Order)
            {
                if (!found.TryGetValue(digit, out var list)) continue;
                list.Sort((a, b) => names[a].CompareTo(names[b]));
                if (list.Count < 2) { hand.Notes.Add($"{side.ToLowerInvariant()} {Plain(digit)}: one bone, not judged"); continue; }
                var phalanges = list.Take(3).ToArray();
                hand.Fingers.Add(new HandFinger { Name = Plain(digit), Thumb = digit == "Thumb", Bones = phalanges, Tip = list.Count > 3 ? list[3] : -1 });
            }
            if (hand.Long.Count() == 0) { hand.Notes.Add($"{hand.Side} hand: no finger joints"); continue; }
            Build(rig, hand);
            rig.Hands.Add(hand);
        }
        if (rig.Hands.Count == 0) rig.Why = bones.Any(b => HandName.IsMatch(Short(b.Name))) ? "its hands have no finger joints" : "no hand bones";
        return rig;
    }

    private static Vector3 Head(IReadOnlyList<RigBone> bones, int b) => bones[b].Model.Translation;

    private static Vector3 In(IReadOnlyList<RigBone> bones, int b, Vector3 v) =>
        Matrix4x4.Invert(bones[b].Model, out var inverse) ? Vector3.Normalize(Vector3.TransformNormal(v, inverse)) : v;

    public static Vector3 Out(in Matrix4x4 world, Vector3 local) => Vector3.Normalize(Vector3.TransformNormal(local, world));

    private static Vector3 Flat(Vector3 v, Vector3 n) => Vector3.Normalize(v - n * Vector3.Dot(v, n));

    private static void Build(HandRig rig, Hand hand)
    {
        var bones = rig.Bones;
        var wrist = Head(bones, hand.Bone);
        var longs = hand.Long.ToList();
        var knuckles = longs.Select(f => Head(bones, f.Bones[0])).ToList();
        var along = Vector3.Normalize(knuckles.Aggregate(Vector3.Zero, (a, b) => a + b) / knuckles.Count - wrist);
        Vector3 radial;
        if (longs.Count >= 2) radial = Flat(knuckles[0] - knuckles[^1], along);
        else if (hand.Thumb is { } t) radial = Flat(Head(bones, t.Bones[0]) - wrist, along);
        else radial = Flat(Vector3.UnitX, along);
        var left = hand.Side == "left";
        var volar = Vector3.Normalize(left ? Vector3.Cross(along, radial) : Vector3.Cross(radial, along));
        hand.Along = In(bones, hand.Bone, along);
        hand.Radial = In(bones, hand.Bone, radial);
        hand.Volar = In(bones, hand.Bone, volar);
        hand.KnuckleSpan = (knuckles[0] - knuckles[^1]).Length();
        hand.Width = longs.Count >= 2 ? hand.KnuckleSpan / (longs.Count - 1) : 0.2f * (knuckles[0] - wrist).Length();

        // The thumb's base lies to the palm's side of the knuckles' plane in a person; say so when not.
        if (hand.Thumb is { } thumb)
        {
            var off = Vector3.Dot(Head(bones, thumb.Bones[1]) - wrist, volar);
            if (off < -0.1f * hand.Width) hand.Notes.Add($"{hand.Side} hand: the thumb's knuckle lies {off * 100:0.0} cm behind the palm's plane at rest: the palm side may be read the wrong way");
        }

        for (var i = 0; i < hand.Fingers.Count; i++)
        {
            var f = hand.Fingers[i];
            var n = f.Bones.Length;
            f.Along = new Vector3[n];
            f.Hinge = new Vector3[n];
            f.Length = new float[n];
            var dirs = new Vector3[n];
            for (var k = 0; k < n; k++)
            {
                var b = f.Bones[k];
                var next = k + 1 < n ? f.Bones[k + 1] : f.Tip;
                var to = next >= 0 ? Head(bones, next) - Head(bones, b) : Vector3.TransformNormal(Vector3.UnitY, bones[b].Model) * bones[b].Length;
                f.Length[k] = to.Length();
                dirs[k] = to.LengthSquared() > 1e-12f ? Vector3.Normalize(to) : Out(bones[b].Model, Vector3.UnitY);
                f.Along[k] = In(bones, b, dirs[k]);
            }
            Vector3 hinge;
            if (!f.Thumb)
            {
                hinge = Vector3.Normalize(Vector3.Cross(dirs[0], volar));
                // The metacarpals' bases sit across the wrist about half as far apart as their heads.
                var centre = knuckles.Aggregate(Vector3.Zero, (x, y) => x + y) / knuckles.Count;
                var bottom = wrist + radial * (Vector3.Dot(Head(bones, f.Bones[0]) - centre, radial) * BaseSpread);
                f.Base = In(bones, hand.Bone, Flat(Head(bones, f.Bones[0]) - bottom, volar));
                var k = longs.IndexOf(f);
                var gaps = new List<float>();
                if (k > 0) gaps.Add((knuckles[k] - knuckles[k - 1]).Length());
                if (k + 1 < knuckles.Count) gaps.Add((knuckles[k] - knuckles[k + 1]).Length());
                f.Width = gaps.Count > 0 ? gaps.Average() : hand.Width;
            }
            else
            {
                // The pad faces the palm and the little finger's side (opposition); the rest's own bend
                // says the plane when it has one.
                var pad = Vector3.Normalize(volar * 0.5f - radial * 0.87f);
                var bend = (Angle: 0f, Axis: Vector3.Zero);
                for (var k = 0; k + 1 < n; k++)
                {
                    var a = HandMath.Angle(dirs[k], dirs[k + 1]);
                    if (k > 0 && a > bend.Angle && a > 8) bend = (a, Vector3.Normalize(Vector3.Cross(dirs[k], dirs[k + 1])));
                }
                if (bend.Angle == 0 && n >= 2 && HandMath.Angle(dirs[0], dirs[1]) > 8) bend = (HandMath.Angle(dirs[0], dirs[1]), Vector3.Normalize(Vector3.Cross(dirs[0], dirs[1])));
                if (bend.Angle > 0)
                {
                    hinge = bend.Axis;
                    var d = dirs[^1];
                    if (Vector3.Dot(Vector3.Cross(hinge, d), pad) < -0.3f) { hinge = -hinge; hand.Notes.Add($"{hand.Side} thumb: rests bent backward {bend.Angle:0} degrees"); }
                }
                else hinge = Vector3.Normalize(Vector3.Cross(dirs[^1], pad));
                f.Width = hand.Width;
            }
            for (var k = 0; k < n; k++) f.Hinge[k] = In(bones, f.Bones[k], Flat(hinge, dirs[k]));
            f.BaseDir = In(bones, hand.Bone, dirs[0]);
            f.BaseHinge = In(bones, hand.Bone, Flat(hinge, dirs[0]));
            f.RestTwist = new float[n];
        }
        // The rest's roll at each joint, so a roll is told against the rest.
        var rest = bones.Select(b => b.Model).ToArray();
        var read = HandMeasure.Read(rig, hand, rest);
        for (var i = 0; i < hand.Fingers.Count; i++)
            for (var k = 0; k < hand.Fingers[i].Bones.Length; k++) hand.Fingers[i].RestTwist[k] = read.Joints[i][k].Twist;
    }
}

public static class HandMath
{
    public const float Degrees = 180 / MathF.PI;
    public static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * Degrees;

    // The least rotation taking one direction to another.
    public static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var d = Vector3.Dot(from, to);
        if (d < -0.99999f)
        {
            var side = MathF.Abs(from.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, side)), MathF.PI);
        }
        var c = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1 + d));
    }

    // The signed angle from a to b about an axis (all three about perpendicular), degrees.
    public static float About(Vector3 a, Vector3 b, Vector3 axis) => MathF.Atan2(Vector3.Dot(Vector3.Cross(a, b), axis), Vector3.Dot(a, b)) * Degrees;

    public static float Wrap(float d)
    {
        d %= 360;
        if (d > 180) d -= 360;
        if (d <= -180) d += 360;
        return d;
    }
}
