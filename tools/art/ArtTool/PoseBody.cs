//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A body put into a pose said in words (PoseText), on top of the frame a clip has there. From the trunk
//  outward: the hips, the chest (its turn shared by the back), the head (shared with the neck), the
//  shoulders, what points somewhere, then the feet and hands at their places, a hand on something the
//  other one holds last, and the fingers. A limb goes to its place by the elbow or the knee, with the
//  upper bone's roll the bend asks for; the forearm takes a part of what the wrist would have to roll.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;
using AnimRig = NoZ.Editor.Graphics3D.Rig;

namespace NoZ.Art;

// Where a hand or a foot is to be. What it is measured from carries it along: Local and the two ways are in
// that joint's frame once they are found (Joint -1: the ground's). By: from where the clip has it.
public sealed class PosePlace
{
    public string Kind = "to", Anchor = "", Line = "";  // to, on, by
    public string[] Words = [];
    public Vector3 Offset;                              // left, up, ahead; metres
    public int Joint = -1;
    public Vector3? Local;
    public Vector3? Palm, Fingers;                      // `on`: how it lies
}

// What is asked of one part, as it stands at a moment.
public sealed class PoseGoal
{
    public bool Flat;                                   // the sole on the ground, turned as the clip has it
    public PosePlace? Place;
    public string[]? Palm, Fingers, Elbow, Points;
    public string? Shape;
    public float Much = 1f;
    public List<string[]> Turns = [];
    public bool FromRest;
    public string Line = "";
    public PoseGoal Copy() => (PoseGoal)MemberwiseClone();
}

public sealed partial class PoseBody
{
    public sealed record Limb(string Name, int Side, bool Leg, int Collar, int Root, int Mid, int End);

    public static readonly string[] Shapes = ["open", "fist", "grip", "point", "thumb"];
    // Thumb, index, middle, ring, pinky; degrees at each of the three joints.
    private static readonly Dictionary<string, float[][]> Curls = new()
    {
        ["open"] = [[0, 0, 0], [0, 0, 0], [0, 0, 0], [0, 0, 0], [0, 0, 0]],
        ["fist"] = [[25, 35, 45], [75, 95, 60], [80, 95, 60], [80, 95, 60], [80, 95, 60]],
        ["grip"] = [[20, 25, 30], [50, 65, 45], [55, 65, 45], [55, 65, 45], [60, 65, 45]],
        ["point"] = [[25, 35, 45], [0, 0, 0], [80, 95, 60], [80, 95, 60], [80, 95, 60]],
        ["thumb"] = [[0, 0, 0], [75, 95, 60], [80, 95, 60], [80, 95, 60], [80, 95, 60]],
    };

    public readonly AnimRig Rig;
    public readonly Limb[] Limbs;
    public readonly int Hips, Head;
    private readonly Model _model;
    private readonly string[] _names;
    private readonly int[] _back, _neck;                // the back from the hips up to the chest, what is above it up to the head
    private readonly Quaternion[] _rest;
    private readonly Vector3[] _at;
    private readonly Matrix4x4 _his;                    // left, up, ahead of him -> the file's space, metres
    private readonly float _metre;                      // one, in the file's units
    public readonly List<string> Notes = [];
    private const float SameSpot = 0.17f;               // of the leg
    private readonly List<(Limb Limb, bool Flat, Vector3 Offset, Vector3 At)> _stood = [];     // where feet have been put on the ground

    public PoseBody(Model model, SkinnedMesh mesh, AnimRig rig)
    {
        (_model, Rig) = (model, rig);
        _names = [.. rig.BoneNames.Select(ClipNames.Canonical)];
        _rest = new Quaternion[rig.JointCount];
        _at = new Vector3[rig.JointCount];
        for (var j = 0; j < rig.JointCount; j++) (_rest[j], _at[j]) = (BodyMath.Rotation(rig.RestModel[j]), rig.RestModel[j].Translation);
        Matrix4x4.Invert(mesh.RootTransform, out var inverse);
        _his = Matrix4x4.CreateRotationY(model.Yaw * MathF.PI / 180f) * inverse;
        _metre = Vector3.TransformNormal(Vector3.UnitY, inverse).Length();
        (Hips, Head) = (Named("hips"), Named("head"));
        var limbs = new List<Limb>();
        foreach (var (side, sign, letter) in new[] { ("left", 1, "l"), ("right", -1, "r") })
        {
            if (Chain(side + "arm", side + "forearm", side + "hand") is var (a, b, c)) limbs.Add(new Limb("hand_" + letter, sign, false, Named(side + "shoulder"), a, b, c));
            if (Chain(side + "upleg", side + "leg", side + "foot") is var (d, e, f)) limbs.Add(new Limb("foot_" + letter, sign, true, -1, d, e, f));
        }
        Limbs = [.. limbs];
        // The chest is the last of the back that carries an arm.
        var chain = new List<int>();
        for (var j = Head; j >= 0 && j != Hips; j = rig.Parents[j]) chain.Insert(0, j);
        var arm = Array.Find(Limbs, l => !l.Leg);
        var chest = arm == null ? chain.Count - 2 : chain.FindLastIndex(j => Carries(j, arm.Root));
        (_back, _neck) = ([.. chain.Take(chest + 1)], [.. chain.Skip(chest + 1)]);
    }

    private int Named(string canonical) => Array.IndexOf(_names, canonical);

    private (int, int, int)? Chain(string a, string b, string c) =>
        (Named(a), Named(b), Named(c)) is var (x, y, z) && x >= 0 && y >= 0 && z >= 0 && Carries(x, y) && Carries(y, z) ? (x, y, z) : null;

    public bool Carries(int above, int joint)
    {
        for (var j = Rig.Parents[joint]; j >= 0; j = Rig.Parents[j]) if (j == above) return true;
        return false;
    }

    private string Short(int joint) => Rig.BoneNames[joint][(Rig.BoneNames[joint].LastIndexOf(':') + 1)..];
    private Vector3 His(Vector3 way) => Vector3.Normalize(Vector3.TransformNormal(way, _his));
    private Vector3 HisMetres(Vector3 by) => Vector3.TransformNormal(by, _his);
    private Quaternion HisTurn(Quaternion turn) => turn.W is > 0.9999999f ? Quaternion.Identity
        : Quaternion.CreateFromAxisAngle(His(Vector3.Normalize(new Vector3(turn.X, turn.Y, turn.Z))), 2f * MathF.Acos(Math.Clamp(turn.W, -1f, 1f)));

    // ---- what is asked ----

    // The parts there are, and what a line of each takes.
    public const string Parts =
        "hand_l, hand_r, hands: to <joint, socket, prop or ground> left up ahead, on <joint> <way>, on <prop> [0.2 up], by left up ahead, palm <way>, fingers <way>, elbow <way>, turn.., and open, fist [0.8], grip, point, thumb; "
        + "foot_l, foot_r, feet: to ground left up ahead, by.., turn out 20, tip up 15, knee <way>; "
        + "hips: by.., turn.., lean..; chest, head, or any joint by its name: turn left 15, lean ahead 5, tip up 10; shoulder_l, shoulders: up 8; "
        + "arm_l, forearm_l, thigh_l, shin_l, arms, forearms, thighs, shins: points down 40 ahead";

    private static readonly Dictionary<string, string> Both = new() { ["hands"] = "hand", ["feet"] = "foot", ["shoulders"] = "shoulder", ["arms"] = "arm", ["forearms"] = "forearm", ["thighs"] = "thigh", ["shins"] = "shin",
        ["elbows"] = "hand", ["knees"] = "foot", ["elbow_l"] = "hand_l", ["elbow_r"] = "hand_r", ["knee_l"] = "foot_l", ["knee_r"] = "foot_r" };

    // A line's goals laid over what stood before. The part's own state starts from the moment before's.
    public void Ask(Dictionary<string, PoseGoal> goals, PoseLine line)
    {
        foreach (var (part, side) in Both.TryGetValue(line.Part, out var one) ? new[] { (one + "_l", 1), (one + "_r", -1) } : [(line.Part, line.Part.EndsWith("_l", StringComparison.Ordinal) ? 1 : line.Part.EndsWith("_r", StringComparison.Ordinal) ? -1 : 0)])
        {
            var key = Part(part, line);
            if (line.Off) { goals.Remove(key); continue; }
            var goal = goals.TryGetValue(key, out var before) ? before.Copy() : new PoseGoal();
            goal.Line = line.Text;
            var turned = false;
            foreach (var given in line.Clauses)
            {
                // `elbows down back`, `knee_l ahead`: of the hand, of the foot.
                var clause = line.Part.StartsWith("elbow", StringComparison.Ordinal) ? ["elbow", .. given] : line.Part.StartsWith("knee", StringComparison.Ordinal) ? ["knee", .. given] : given;
                var rest = clause[1..];
                switch (clause[0])
                {
                    case "to" or "on" or "by" when key.StartsWith("hand_", StringComparison.Ordinal) || key.StartsWith("foot_", StringComparison.Ordinal) || key == "hips" && clause[0] == "by":
                        goal.Flat = clause is ["to", "ground"] && key.StartsWith("foot_", StringComparison.Ordinal);
                        goal.Place = PlaceOf(goal.Flat ? [.. clause, "0", "0", "0"] : clause, side, one != null, line.Text);
                        break;
                    case "palm" when key.StartsWith("hand_", StringComparison.Ordinal): goal.Palm = Checked(rest, side, line.Text); break;
                    case "fingers" when key.StartsWith("hand_", StringComparison.Ordinal): goal.Fingers = Checked(rest, side, line.Text); break;
                    case "elbow" when key.StartsWith("hand_", StringComparison.Ordinal): goal.Elbow = Checked(rest, side, line.Text); break;
                    case "knee" when key.StartsWith("foot_", StringComparison.Ordinal): goal.Elbow = Checked(rest, side, line.Text); break;
                    case "points" or "point" when Segment(key) >= 0: goal.Points = Checked(rest, side, line.Text); break;
                    case "up" or "down" when key.StartsWith("shoulder_", StringComparison.Ordinal):
                        if (rest is not [var much] || !Text.Number(much, out _)) throw new ArtException($"`{line.Text}`: how many degrees: shoulders up 8");
                        (goal.Turns, turned) = ([clause], true);
                        break;
                    case "turn" or "lean" or "tip":
                        PoseWords.Turn(clause, side, line.Text);
                        if (!turned) (goal.Turns, turned) = ([], true);
                        goal.Turns.Add(clause);
                        goal.FromRest = line.FromRest;
                        break;
                    case var shape when Shapes.Contains(shape) && key.StartsWith("hand_", StringComparison.Ordinal):
                        var amount = 1f;
                        if (rest.Length > 1 || rest.Length == 1 && (!Text.Number(rest[0], out amount) || amount is < 0f or > 1f)) throw new ArtException($"`{line.Text}`: {shape} 0.8, from 0 to 1");
                        (goal.Shape, goal.Much) = (shape, amount);
                        break;
                    default: throw new ArtException($"`{line.Text}`: `{line.Part}` does not take `{string.Join(' ', clause)}`. The parts: {Parts}");
                }
            }
            goals[key] = goal;
        }
    }

    private static string[] Checked(string[] words, int side, string line)
    {
        PoseWords.Direction(words, side, line);
        return words;
    }

    private string Part(string part, PoseLine line)
    {
        if (part is "hips" && Hips >= 0 || part is "head" && Head >= 0 || part is "chest" && _back.Length > 0) return part;
        if (part.StartsWith("hand_", StringComparison.Ordinal) || part.StartsWith("foot_", StringComparison.Ordinal))
            return Array.Exists(Limbs, l => l.Name == part) ? part : throw new ArtException($"`{line.Text}`: `{_model.Name}` has no arm or leg of three joints there");
        if (part.StartsWith("shoulder_", StringComparison.Ordinal))
            return LimbOf("hand_" + part[^1])?.Collar >= 0 ? part : throw new ArtException($"`{line.Text}`: `{_model.Name}` has no collar bones");
        if (Segment(part) >= 0) return part;
        var canonical = ClipNames.Canonical(part);
        var at = Array.FindIndex(_names, n => n == canonical);
        if (at < 0) throw new ArtException($"`{line.Text}`: `{_model.Name}` has no `{part}`. The parts: {Parts}; its joints: {Look.Few([.. Rig.BoneNames.Select((_, j) => Short(j))], 40)}");
        return at == Hips ? "hips" : at == Head ? "head" : "joint:" + at;
    }

    // What strikes at a moment that names these: the arms, without one the legs, else what of the trunk is named.
    public HashSet<int> Striking(IEnumerable<PoseLine> lines)
    {
        string[] parts = [.. lines.Where(l => !l.Off).SelectMany(l => Both.TryGetValue(l.Part, out var one) ? one.EndsWith("_l", StringComparison.Ordinal) || one.EndsWith("_r", StringComparison.Ordinal) ? new[] { one } : [one + "_l", one + "_r"] : [l.Part])];
        foreach (var leg in new[] { false, true })
            if (Limbs.Where(l => l.Leg == leg && parts.Any(p => p[^1] == l.Name[^1] && (leg ? p[..^1] is "foot_" or "thigh_" or "shin_" : p[..^1] is "hand_" or "arm_" or "forearm_"))).ToArray() is { Length: > 0 } its)
                return [.. its.SelectMany(l => new[] { l.Root, l.Mid, l.End })];
        return [.. Enumerable.Range(0, Rig.JointCount).Where(j => parts.Any(p => p switch { "hips" => j == Hips, "chest" => _back.Contains(j), "head" => _neck.Contains(j), _ => ClipNames.Canonical(p) == _names[j] }))];
    }

    // What carries them there: the shoulder, the back, the hips.
    public HashSet<int> Carrying(HashSet<int> striking) => [.. Enumerable.Range(0, Rig.JointCount).Where(j => !striking.Contains(j) && striking.Any(s => Carries(j, s)))];

    private Limb? LimbOf(string name) => Array.Find(Limbs, l => l.Name == name);

    private int Segment(string part)
    {
        if (part.Length < 3 || part[^2] != '_') return -1;
        var (arm, leg) = (LimbOf("hand_" + part[^1]), LimbOf("foot_" + part[^1]));
        return part[..^2] switch { "arm" => arm?.Root ?? -1, "forearm" => arm?.Mid ?? -1, "thigh" => leg?.Root ?? -1, "shin" => leg?.Mid ?? -1, _ => -1 };
    }

    private PosePlace PlaceOf(string[] clause, int side, bool both, string line)
    {
        var place = new PosePlace { Kind = clause[0], Line = line };
        var rest = clause[1..];
        if (place.Kind != "by")
        {
            if (rest.Length == 0) throw new ArtException($"`{line}`: {place.Kind} what?");
            (place.Anchor, rest) = (rest[0], rest[1..]);
        }
        if (place.Kind == "on") { place.Words = rest; Holder(place.Anchor, line); return place; }
        if (place.Anchor.Length > 0 && place.Anchor != "ground") Holder(place.Anchor, line);
        var by = new float[3];
        if (rest.Length != 3 || !rest.Select((w, i) => Text.Number(w, out by[i])).ToArray().All(b => b)) throw new ArtException($"`{line}`: three numbers in metres: to his left, up, ahead ({(place.Kind == "by" ? "by 0 0.1 0" : $"to {place.Anchor} 0.25 0.1 0")})");
        // Of both the first is outward.
        place.Offset = new Vector3(both ? by[0] * side : by[0], by[1], by[2]);
        return place;
    }

    // What a place is measured from: a joint, or a socket's or a prop's.
    private (int Joint, Matrix4x4 Local, int Prop) Holder(string name, string line)
    {
        if (LimbOf(name) is { } limb) return (limb.End, Matrix4x4.Identity, -1);
        if (name == "chest" && _back.Length > 0) return (_back[^1], Matrix4x4.Identity, -1);
        var source = _model.Source;
        var prop = source.PropBindings.FindIndex(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (prop >= 0) return (source.PropBindings[prop].Bone is { } bone ? Rig.FindJoint(bone) : -1, Matrix4x4.Identity, prop);
        if (source.Sockets.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Bone: { } on } socket) return (Rig.FindJoint(on), socket.Local, -1);
        var canonical = ClipNames.Canonical(name);
        var at = Array.FindIndex(_names, n => n == canonical);
        if (at >= 0) return (at, Matrix4x4.Identity, -1);
        throw new ArtException($"`{line}`: `{_model.Name}` has no `{name}`; there is ground, its joints {Look.Few([.. Rig.BoneNames.Select((_, j) => Short(j))], 30)}"
            + (source.Sockets.Count > 0 ? $", its sockets {Look.Few([.. source.Sockets.Select(s => s.Name)], 12)}" : "") + (source.PropBindings.Count > 0 ? $", what it holds: {Look.Few([.. source.PropBindings.Select(p => p.Name)], 12)}" : ", and it holds nothing"));
    }

    // ---- the pose ----

    public JointPose[] Models(JointPose[] pose)
    {
        var model = new JointPose[pose.Length];
        AnimSampler.ModelPoses(Rig.Parents, pose, model);
        return model;
    }

    // clip: the frame as it is without. Places a goal measures from the pose are found at its first frame and kept.
    public JointPose[] Solve(JointPose[] clip, Dictionary<string, PoseGoal> goals)
    {
        var pose = (JointPose[])clip.Clone();
        var before = Models(clip);
        if (goals.GetValueOrDefault("hips") is { } hips)
        {
            Turn(pose, [Hips], hips, 0);
            if (hips.Place is { } way)
            {
                var by = HisMetres(way.Offset);
                var parent = Rig.Parents[Hips];
                if (parent >= 0) by = Vector3.Transform(by, Quaternion.Conjugate(before[parent].Rotation)) / before[parent].Scale;
                pose[Hips].Translation += by;
            }
        }
        if (goals.GetValueOrDefault("chest") is { } chest) Turn(pose, _back, chest, 0);
        // Of the back by name, before what it carries.
        void Named(Func<int, bool> which)
        {
            foreach (var (key, goal) in goals.Where(g => g.Key.StartsWith("joint:", StringComparison.Ordinal)).Select(g => (int.Parse(g.Key[6..]), g.Value)).Where(g => which(g.Item1)).OrderBy(g => g.Item1))
                Turn(pose, [key], goal, _names[key].StartsWith("left", StringComparison.Ordinal) ? 1 : _names[key].StartsWith("right", StringComparison.Ordinal) ? -1 : 0);
        }
        Named(_back.Contains);
        if (goals.GetValueOrDefault("head") is { } head) Turn(pose, _neck, head, 0);
        foreach (var limb in Limbs.Where(l => l.Collar >= 0))
            if (goals.GetValueOrDefault("shoulder_" + limb.Name[^1]) is { Turns: [var clause] })
            {
                Text.Number(clause[1], out var degrees);
                Turned(pose, limb.Collar, HisTurn(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, degrees * limb.Side * (clause[0] == "up" ? 1f : -1f) * MathF.PI / 180f)));
            }
        foreach (var limb in Limbs) Point(pose, limb, goals);
        Named(j => !_back.Contains(j));
        foreach (var limb in Ordered(goals))
        {
            var goal = goals.GetValueOrDefault(limb.Name);
            if (goal == null && limb.Leg && goals.ContainsKey("hips") && !goals.ContainsKey("thigh_" + limb.Name[^1]) && !goals.ContainsKey("shin_" + limb.Name[^1])) goal = Stands;
            if (goal != null) Reach(pose, before, limb, goal);
        }
        foreach (var limb in Limbs) if (goals.GetValueOrDefault(limb.Name) is { } goal) Close(pose, limb, goal);
        return pose;
    }

    // A foot not spoken of stays where the clip has it when the hips go elsewhere.
    public static readonly PoseGoal Stands = new() { Place = new PosePlace { Kind = "by" } };

    // The limbs that have a place in these goals.
    public IEnumerable<(Limb Limb, PoseGoal Goal)> Placed(Dictionary<string, PoseGoal> goals) => Limbs.Select(l => (l, goals.GetValueOrDefault(l.Name)
        ?? (l.Leg && goals.ContainsKey("hips") && !goals.ContainsKey("thigh_" + l.Name[^1]) && !goals.ContainsKey("shin_" + l.Name[^1]) ? Stands : null))).Where(x => x.Item2?.Place != null).Select(x => (x.l, x.Item2!));

    // One limb alone brought back to its place in a frame that has the rest already.
    public JointPose[] Held(JointPose[] posed, JointPose[] clip, Limb limb, PoseGoal goal)
    {
        var pose = (JointPose[])posed.Clone();
        Reach(pose, Models(clip), limb, goal);
        return pose;
    }

    // A limb's end so much higher, turned as it is.
    public JointPose[] Raised(JointPose[] posed, Limb limb, float by)
    {
        var (pose, at) = ((JointPose[])posed.Clone(), Models(posed));
        To(pose, limb, at[limb.End].Translation + new Vector3(0f, by, 0f), Stands, true);
        Put(pose, limb.End, at[limb.End].Rotation);
        return pose;
    }

    // One that is measured from the other hand, or from what that holds, comes after it.
    public IEnumerable<Limb> Ordered(Dictionary<string, PoseGoal> goals) => Limbs.OrderBy(l => !l.Leg).ThenBy(l => Carried(l, goals.GetValueOrDefault(l.Name)));

    public bool Carried(Limb limb, PoseGoal? goal) => goal?.Place is { Kind: not "by", Anchor: not "ground" } place && Holder(place.Anchor, place.Line).Joint is >= 0 and var on && Limbs.Any(o => o != limb && (o.Root == on || Carries(o.Root, on)));

    private void Turned(JointPose[] pose, int joint, Quaternion by)
    {
        var parent = Rig.Parents[joint] is >= 0 and var p ? Models(pose)[p].Rotation : Quaternion.Identity;
        pose[joint].Rotation = Quaternion.Normalize(Quaternion.Conjugate(parent) * by * parent * pose[joint].Rotation);
    }

    private void Put(JointPose[] pose, int joint, Quaternion world)
    {
        var parent = Rig.Parents[joint] is >= 0 and var p ? Models(pose)[p].Rotation : Quaternion.Identity;
        pose[joint].Rotation = Quaternion.Normalize(Quaternion.Conjugate(parent) * world);
    }

    // A turn shared evenly by a row of joints.
    private void Turn(JointPose[] pose, int[] joints, PoseGoal goal, int side)
    {
        if (goal.Turns.Count == 0) return;
        var turn = Quaternion.Identity;
        foreach (var clause in goal.Turns) turn = HisTurn(PoseWords.Turn(clause, side, goal.Line)) * turn;
        if (goal.FromRest) turn = turn * _rest[joints[^1]] * Quaternion.Conjugate(Models(pose)[joints[^1]].Rotation);
        foreach (var joint in joints) Turned(pose, joint, BodyMath.Part(Quaternion.Normalize(turn), 1f / joints.Length));
    }

    private void Point(JointPose[] pose, Limb limb, Dictionary<string, PoseGoal> goals)
    {
        var (upper, lower) = (goals.GetValueOrDefault((limb.Leg ? "thigh_" : "arm_") + limb.Name[^1])?.Points, goals.GetValueOrDefault((limb.Leg ? "shin_" : "forearm_") + limb.Name[^1])?.Points);
        if (upper == null && lower == null) return;
        Vector3 Way(string[] words) => His(PoseWords.Direction(words, limb.Side, ""));
        var at = Models(pose);
        var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
        if (upper != null && lower != null)
        {
            var (one, two) = (Way(upper), Way(lower));
            Bend(pose, limb, a + one * Vector3.Distance(a, b), a + one * Vector3.Distance(a, b) + two * Vector3.Distance(b, c));
        }
        else if (upper != null) Turned(pose, limb.Root, BodyMath.Swing(Vector3.Normalize(b - a), Way(upper)));
        else Turned(pose, limb.Mid, BodyMath.Swing(Vector3.Normalize(c - b), Way(lower!)));
    }

    // The bend's axis as the upper bone carries it at rest: elbows open backward, knees ahead.
    private Vector3 Hinge(JointPose[] at, Limb limb)
    {
        var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
        var bent = Vector3.Cross(Vector3.Normalize(b - a), Vector3.Normalize(c - b));
        if (bent.Length() > 0.2f) return Vector3.Normalize(bent);
        var axis = Vector3.Normalize(_at[limb.End] - _at[limb.Root]);
        var hinge = Vector3.Normalize(Vector3.Cross(BodyMath.Across(His(limb.Leg ? Vector3.UnitZ : -Vector3.UnitZ), axis), axis));
        return Vector3.Transform(hinge, Quaternion.Normalize(at[limb.Root].Rotation * Quaternion.Conjugate(_rest[limb.Root])));
    }

    // The two bones laid from the root over mid to end; the end's joint keeps its turn against the lower bone.
    private void Bend(JointPose[] pose, Limb limb, Vector3 mid, Vector3 end)
    {
        var at = Models(pose);
        var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
        var hinge = Hinge(at, limb);
        var (one, two) = (Vector3.Normalize(mid - a), Vector3.Normalize(end - mid));
        var now = Vector3.Cross(one, two);
        if (now.Length() < 0.02f) now = Vector3.Transform(hinge, BodyMath.Swing(Vector3.Normalize(b - a), one));
        var (upper, lower) = (BodyMath.FromFrames(b - a, hinge, one, now) * at[limb.Root].Rotation, BodyMath.FromFrames(c - b, hinge, two, now) * at[limb.Mid].Rotation);
        Put(pose, limb.Root, upper);
        Put(pose, limb.Mid, lower);
    }

    // Where a limb's end is to be with this pose, as its goal says: what a hand holds on to has moved with it.
    public Vector3 Wanted(JointPose[] at, JointPose[] clip, Limb limb, PosePlace place)
    {
        if (place.Kind == "by")
        {
            // A foot from where the clip has it; a hand from where the trunk, posed too, has carried it.
            var from = clip[limb.End].Translation;
            if (!limb.Leg && Rig.Parents[limb.Root] is >= 0 and var on)
                from = at[on].Translation + Vector3.Transform(from - clip[on].Translation, Quaternion.Normalize(at[on].Rotation * Quaternion.Conjugate(clip[on].Rotation)));
            return from + HisMetres(place.Offset);
        }
        return place.Joint < 0 ? place.Local!.Value : at[place.Joint].Translation + Vector3.Transform(place.Local!.Value * at[place.Joint].Scale, at[place.Joint].Rotation);
    }

    // The palm's middle on a surface that faces `way`.
    private static Vector3 Wrist(Vector3 surface, Vector3 way, Vector3 fingers, float hand) => surface + way * (hand * 0.22f) - fingers * (hand * 0.7f);

    public static bool SamePlace(PosePlace? a, PosePlace? b) => ReferenceEquals(a, b) || a is { Anchor: "ground", Local: { } one } && b is { Anchor: "ground", Local: { } other } && one == other;

    private void Find(JointPose[] pose, JointPose[] at, Limb limb, PosePlace place, PoseGoal goal)
    {
        if (place.Kind == "by" || place.Local != null) return;
        Vector3 spot;
        if (place.Anchor == "ground")
        {
            var floor = Limbs.Where(l => l.Leg).Select(l => _at[l.End].Y).DefaultIfEmpty(0f).Min();
            var hips = at[Math.Max(Hips, 0)].Translation;
            // A foot stands on it: up is over how its ankle is when it does.
            // No numbers: flat on it where the clip has it.
            place.Local = goal.Flat ? new Vector3(at[limb.End].Translation.X, floor, at[limb.End].Translation.Z) : new Vector3(hips.X, limb.Leg ? floor : 0f, hips.Z) + HisMetres(place.Offset);
            if (!limb.Leg) return;
            // The same words again and the hips nearly where they were: the same spot, not one a finger beside it.
            if (_stood.Find(s => s.Limb == limb && s.Flat == goal.Flat && s.Offset == place.Offset && Vector3.Distance(s.At, place.Local.Value) < SameSpot * Vector3.Distance(_at[limb.Root], _at[limb.End])) is { Limb: not null } there) place.Local = there.At;
            else _stood.Add((limb, goal.Flat, place.Offset, place.Local.Value));
            return;
        }
        var (joint, local, prop) = Holder(place.Anchor, place.Line);
        place.Joint = joint;
        if (place.Kind == "to")
        {
            var on = joint < 0 ? Vector3.Zero : Vector3.Transform(local.Translation * at[joint].Scale, at[joint].Rotation) + at[joint].Translation;
            spot = on + HisMetres(place.Offset);
        }
        else
        {
            var hand = Palm(limb);
            Vector3 way, fingers;
            if (prop >= 0) (spot, way, fingers) = OnProp(pose, at, limb, prop, place, goal);
            else
            {
                way = His(PoseWords.Direction(place.Words, limb.Side, place.Line));
                var surface = Surface(at, at[joint].Translation, way) ?? throw new ArtException($"`{place.Line}`: nothing of the body lies that way from {place.Anchor}");
                // The palm lies on it, the fingers go on as the forearm does.
                fingers = BodyMath.Across(Vector3.Normalize(at[limb.End].Translation - at[limb.Mid].Translation), way);
                fingers = fingers.Length() > 0.1f ? Vector3.Normalize(fingers) : Vector3.Normalize(BodyMath.Across(His(-Vector3.UnitY), way));
                spot = Wrist(surface, way, fingers, hand.Long);
            }
            (place.Palm, place.Fingers) = (-way, fingers);
        }
        if (joint < 0) { place.Local = spot; return; }
        var back = Quaternion.Conjugate(at[joint].Rotation);
        place.Local = Vector3.Transform(spot - at[joint].Translation, back) / at[joint].Scale;
        if (place.Palm is { } p) (place.Palm, place.Fingers) = (Vector3.Transform(p, back), Vector3.Transform(place.Fingers!.Value, back));
    }

    private void Reach(JointPose[] pose, JointPose[] before, Limb limb, PoseGoal goal)
    {
        var at = Models(pose);
        if (goal.Place is { } place)
        {
            Find(pose, at, limb, place, goal);
            To(pose, limb, Wanted(at, before, limb, place), goal, place.Kind == "by");
            // Moved from where it is, and a foot wherever it goes, it stays turned as it is: a sole stays level.
            if (limb.Leg) Put(pose, limb.End, goal.Flat ? Level(before[limb.End].Rotation, limb.End) : before[limb.End].Rotation);
            else if (place.Kind == "by") Put(pose, limb.End, Rig.Parents[limb.Root] is >= 0 and var trunk ? Quaternion.Normalize(at[trunk].Rotation * Quaternion.Conjugate(before[trunk].Rotation) * before[limb.End].Rotation) : before[limb.End].Rotation);
        }
        else if (goal.Elbow != null) To(pose, limb, at[limb.End].Translation, goal, false);
        if (limb.Leg)
        {
            if (goal.Turns.Count > 0) Turn(pose, [limb.End], goal, limb.Side);
            return;
        }
        // How the hand lies.
        var (palm, fingers) = (goal.Palm is { } p ? His(PoseWords.Direction(p, limb.Side, goal.Line)) : (Vector3?)null, goal.Fingers is { } f ? His(PoseWords.Direction(f, limb.Side, goal.Line)) : (Vector3?)null);
        at = Models(pose);
        if (goal.Place is { Palm: { } lies } on)
        {
            var carried = on.Joint < 0 ? Quaternion.Identity : at[on.Joint].Rotation;
            // On what is held `palm` and `fingers` have chosen the side of it, and it lies there as the thing runs.
            var thing = on.Joint >= 0 && Holder(on.Anchor, on.Line).Prop >= 0;
            if (thing || palm == null) palm = Vector3.Transform(lies, carried);
            if (thing || fingers == null) fingers = Vector3.Transform(on.Fingers!.Value, carried);
        }
        if (palm != null || fingers != null)
        {
            var hand = Palm(limb);
            var now = at[limb.End].Rotation * Quaternion.Conjugate(_rest[limb.End]);
            var world = palm != null ? BodyMath.FromFrames(hand.Faces, hand.Along, palm.Value, fingers ?? Vector3.Transform(hand.Along, now))
                : BodyMath.FromFrames(hand.Along, hand.Faces, fingers!.Value, Vector3.Transform(hand.Faces, now));
            Rolled(pose, limb, Quaternion.Normalize(world * _rest[limb.End]));
        }
        if (goal.Turns.Count > 0) Turn(pose, [limb.End], goal, limb.Side);
    }

    // Turned as at rest but for the way it points.
    private Quaternion Level(Quaternion world, int joint)
    {
        var turn = Quaternion.Normalize(world * Quaternion.Conjugate(_rest[joint]));
        var way = Vector3.Transform(His(Vector3.UnitZ), turn);
        var (rest, flat) = (His(Vector3.UnitZ), BodyMath.Across(way, Vector3.UnitY));
        if (flat.Length() < 0.1f) return _rest[joint];
        return Quaternion.Normalize(BodyMath.FromFrames(rest, Vector3.UnitY, Vector3.Normalize(flat), Vector3.UnitY) * _rest[joint]);
    }

    // The end's turn, with the forearm taking two thirds of the roll between them.
    private void Rolled(JointPose[] pose, Limb limb, Quaternion world)
    {
        Put(pose, limb.End, world);
        var (roll, along) = (Roll(pose, limb.End, limb), Vector3.Normalize(Rig.RestPose[limb.End].Translation));
        Turned(pose, limb.Mid, Quaternion.CreateFromAxisAngle(Vector3.Transform(along, Models(pose)[limb.Mid].Rotation), roll * 0.66f * MathF.PI / 180f));
        Put(pose, limb.End, world);
    }

    // How far a hand, or the forearm itself, is turned about the forearm's length against its rest, in degrees.
    private float Roll(JointPose[] pose, int joint, Limb limb)
    {
        var turn = Quaternion.Normalize(pose[joint].Rotation * Quaternion.Conjugate(Rig.RestPose[joint].Rotation));
        var along = Vector3.Normalize(Rig.RestPose[limb.End].Translation);
        return BodyMath.TwistAbout(turn, joint == limb.End ? along : Vector3.Transform(along, Rig.RestPose[limb.Mid].Rotation));
    }

    private void To(JointPose[] pose, Limb limb, Vector3 end, PoseGoal goal, bool keep)
    {
        var at = Models(pose);
        var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
        var (one, two) = (Vector3.Distance(a, b), Vector3.Distance(b, c));
        var way = end - a;
        var far = Math.Clamp(way.Length(), MathF.Abs(one - two) * 1.001f + 1e-5f, (one + two) * BodyPose.Reach);
        var axis = way.Length() > 1e-6f ? Vector3.Normalize(way) : Vector3.Normalize(c - a);
        // Where the bend goes: as said; as the clip has it; or as an arm hangs, down and outward.
        var pole = goal.Elbow != null ? His(PoseWords.Direction(goal.Elbow, limb.Side, goal.Line))
            : keep || limb.Leg ? BodyMath.Across(b - a, Vector3.Normalize(c - a)) is var bent && bent.Length() > 0.03f * one ? Vector3.Transform(bent, BodyMath.Swing(Vector3.Normalize(c - a), axis)) : His(limb.Leg ? Vector3.UnitZ : -Vector3.UnitZ)
            : His(new Vector3(limb.Side * 0.55f, -1f, -0.3f));
        pole = BodyMath.Across(pole, axis);
        if (pole.Length() < 1e-4f) pole = BodyMath.Across(His(limb.Leg ? Vector3.UnitZ : new Vector3(limb.Side, 0f, -0.5f)), axis);
        pole = Vector3.Normalize(pole);
        var cos = Math.Clamp((one * one + far * far - two * two) / (2f * one * far), -1f, 1f);
        Bend(pose, limb, a + one * (cos * axis + MathF.Sqrt(1f - cos * cos) * pole), a + far * axis);
    }

    // ---- hands ----

    // At rest: the way of its fingers and of its palm in the file's space, and how long it is to the knuckles.
    private (Vector3 Along, Vector3 Faces, float Long) Palm(Limb limb)
    {
        var side = limb.Side > 0 ? "left" : "right";
        int Finger(string name) => Named($"{side}hand{name}1");
        var (index, pinky, middle) = (Finger("index"), Finger("pinky") is >= 0 and var small ? small : Finger("ring"), Finger("middle"));
        var hand = _at[limb.End];
        if (index >= 0 && pinky >= 0)
        {
            var knuckles = middle >= 0 ? _at[middle] : (_at[index] + _at[pinky]) * 0.5f;
            var faces = Vector3.Cross(_at[index] - hand, _at[pinky] - hand) * -limb.Side;
            var along = Vector3.Normalize(knuckles - hand);
            return (along, Vector3.Normalize(BodyMath.Across(faces, along)), Vector3.Distance(knuckles, hand));
        }
        // Without fingers: the forearm goes on, the palm down, or inward when the arm hangs.
        var way = Vector3.Normalize(hand - _at[limb.Mid]);
        var down = His(-Vector3.UnitY);
        var palm = MathF.Abs(Vector3.Dot(way, down)) > 0.8f ? His(new Vector3(-limb.Side, 0f, 0f)) : down;
        return (way, Vector3.Normalize(BodyMath.Across(palm, way)), Vector3.Distance(hand, _at[limb.Mid]) * 0.35f);
    }

    private void Close(JointPose[] pose, Limb limb, PoseGoal goal)
    {
        var shape = goal.Shape ?? (goal.Place is { Kind: "on" } place && Holder(place.Anchor, place.Line).Prop >= 0 ? "grip" : null);
        if (shape == null || limb.Leg) return;
        var side = limb.Side > 0 ? "left" : "right";
        var hand = Palm(limb);
        var found = false;
        string[] names = ["thumb", "index", "middle", "ring", "pinky"];
        for (var f = 0; f < names.Length; f++)
            for (var k = 0; k < 3; k++)
            {
                var joint = Named($"{side}hand{names[f]}{k + 1}");
                if (joint < 0) continue;
                found = true;
                var tip = Enumerable.Range(0, Rig.JointCount).FirstOrDefault(j => Rig.Parents[j] == joint, -1);
                var along = Vector3.Normalize(tip >= 0 && Vector3.Distance(_at[tip], _at[joint]) > 1e-5f ? _at[tip] - _at[joint] : Vector3.TransformNormal(Vector3.UnitY, Rig.RestModel[joint]));
                // The thumb closes over the palm's middle, the others onto it.
                var toward = f == 0 ? _at[limb.End] + hand.Along * hand.Long * 0.8f + hand.Faces * hand.Long * 0.5f - _at[joint] : hand.Faces;
                var axis = Vector3.Cross(along, toward);
                if (axis.Length() < 1e-5f) continue;
                axis = Vector3.Transform(Vector3.Normalize(axis), Quaternion.Conjugate(_rest[joint]));
                pose[joint].Rotation = Quaternion.Normalize(Rig.RestPose[joint].Rotation * Quaternion.CreateFromAxisAngle(axis, Curls[shape][f][k] * goal.Much * MathF.PI / 180f));
            }
        if (!found && goal.Shape != null && !Notes.Contains("it has no fingers to close")) Notes.Add("it has no fingers to close");
    }

    // ---- surfaces ----

    // The outermost of the trunk and the head from a place that way.
    private Vector3? Surface(JointPose[] at, Vector3 from, Vector3 way)
    {
        var mesh = _model.Whole.Mesh;
        var skin = new Matrix4x4[at.Length];
        for (var j = 0; j < at.Length; j++)
        {
            Matrix4x4.Invert(Rig.RestModel[j], out var inverse);
            skin[j] = inverse * Matrix4x4.CreateScale(at[j].Scale) * Matrix4x4.CreateFromQuaternion(at[j].Rotation) * Matrix4x4.CreateTranslation(at[j].Translation);
        }
        var arm = new bool[at.Length];
        for (var j = 0; j < at.Length; j++) arm[j] = Limbs.Any(l => !l.Leg && (l.Root == j || Carries(l.Root, j)));
        var (points, arms) = (new Vector3[mesh.Vertices.Count], new bool[mesh.Vertices.Count]);
        for (var v = 0; v < points.Length; v++)
        {
            var (sum, weight, its) = (Vector3.Zero, 0f, 0f);
            foreach (var w in mesh.WeightsOf(v) ?? [])
                if (Rig.FindJoint(w.Bone) is >= 0 and var joint)
                {
                    sum += Vector3.Transform(mesh.Vertices[v], skin[joint]) * w.Weight;
                    weight += w.Weight;
                    if (arm[joint]) its += w.Weight;
                }
            (points[v], arms[v]) = (weight > 0f ? sum / weight : mesh.Vertices[v], its > 0.3f * weight);
        }
        return Farthest(mesh.Groups.Where(g => g.Drawn).SelectMany(g => g.Faces).Where(f => !f.Vertices.Any(v => arms[v])).Select(f => f.Vertices), points, from, way);
    }

    private static Vector3? Farthest(IEnumerable<int[]> faces, Vector3[] points, Vector3 from, Vector3 way)
    {
        var best = 0f;
        foreach (var face in faces)
            for (var i = 1; i + 1 < face.Length; i++)
            {
                var (a, ab, ac) = (points[face[0]], points[face[i]] - points[face[0]], points[face[i + 1]] - points[face[0]]);
                var h = Vector3.Cross(way, ac);
                var det = Vector3.Dot(ab, h);
                if (MathF.Abs(det) < 1e-14f) continue;
                var s = from - a;
                var u = Vector3.Dot(s, h) / det;
                var q = Vector3.Cross(s, ab);
                var v = Vector3.Dot(way, q) / det;
                if (u < -1e-4f || v < -1e-4f || u + v > 1.0002f) continue;
                best = MathF.Max(best, Vector3.Dot(ac, q) / det);
            }
        return best > 0f ? from + way * best : null;
    }

    // A spot on what is held, so far along it from the hand that holds it, and round it the way the wrist is least
    // bent and the forearm least wrung.
    private (Vector3 Spot, Vector3 Way, Vector3 Fingers) OnProp(JointPose[] pose, JointPose[] at, Limb limb, int prop, PosePlace place, PoseGoal goal)
    {
        var (mesh, piece) = (_model.Whole.Mesh, _model.Whole.Props[prop]);
        var joint = place.Joint;
        var skin = Matrix4x4.Identity;
        if (joint >= 0)
        {
            Matrix4x4.Invert(Rig.RestModel[joint], out var inverse);
            skin = inverse * Matrix4x4.CreateScale(at[joint].Scale) * Matrix4x4.CreateFromQuaternion(at[joint].Rotation) * Matrix4x4.CreateTranslation(at[joint].Translation);
        }
        var points = mesh.Vertices.Select(v => Vector3.Transform(v, skin)).ToArray();
        var faces = mesh.Groups.SelectMany(g => g.Faces).Skip(piece.First).Take(piece.Count).Select(f => f.Vertices).ToArray();
        var its = faces.SelectMany(f => f).Distinct().Select(v => points[v]).ToArray();
        if (its.Length < 3) throw new ArtException($"`{place.Line}`: {place.Anchor} has no surface to hold");
        var middle = its.Aggregate(Vector3.Zero, (a, b) => a + b) / its.Length;
        // The way it is longest: its two points farthest apart, then the row through them.
        var one = its.MaxBy(p => Vector3.DistanceSquared(p, middle));
        var two = its.MaxBy(p => Vector3.DistanceSquared(p, one));
        var along = Vector3.Normalize(two - one);
        for (var i = 0; i < 12; i++) along = Vector3.Normalize(its.Aggregate(Vector3.Zero, (sum, p) => sum + (p - middle) * Vector3.Dot(p - middle, along)));
        var (low, high) = (its.Min(p => Vector3.Dot(p - middle, along)), its.Max(p => Vector3.Dot(p - middle, along)));
        var held = Vector3.Dot((joint >= 0 ? at[joint].Translation : at[limb.End].Translation) - middle, along);
        var hand = Palm(limb);
        float[] spots;
        // A hand's breadth and a half beside the other, on either side.
        if (place.Words.Length == 0) spots = [.. new[] { held + hand.Long * 2.2f, held - hand.Long * 2.2f }.Where(x => x > low && x < high)];
        else
        {
            if (!Text.Number(place.Words[0], out var metres) || place.Words.Length < 2) throw new ArtException($"`{place.Line}`: on {place.Anchor} 0.25 up: metres along it from where it is held, and towards its end that is up, ahead, left..");
            var to = Vector3.Dot(His(PoseWords.Direction(place.Words[1..], limb.Side, place.Line)), along);
            spots = [held + metres * _metre * (to < 0f ? -1f : 1f)];
            if (spots[0] < low || spots[0] > high)
                Notes.Add(FormattableString.Invariant($"{limb.Name}: {place.Anchor} ends {MathF.Max(low - spots[0], spots[0] - high) / _metre * 100f:0} cm before that, so it is at its end"));
        }
        if (spots.Length == 0) spots = [held];
        Vector3? facing = goal.Palm is { } p && BodyMath.Across(His(PoseWords.Direction(p, limb.Side, goal.Line)), along) is var q && q.Length() > 0.3f ? Vector3.Normalize(q) : null;
        Vector3? pointing = goal.Fingers is { } f && BodyMath.Across(His(PoseWords.Direction(f, limb.Side, goal.Line)), along) is var g && g.Length() > 0.3f ? Vector3.Normalize(g) : null;
        if (goal.Palm != null && facing == null) Notes.Add($"{limb.Name}: {place.Anchor} runs the way the palm is to face there, so the palm lies against it as it can");
        var best = (Cost: float.MaxValue, Spot: Vector3.Zero, Way: Vector3.Zero, Fingers: Vector3.Zero);
        foreach (var asked in spots)
        {
            var axis = middle + along * Math.Clamp(asked, low + (high - low) * 0.03f, high - (high - low) * 0.03f);
            // Its shoulder's side of it, and up to so far round.
            var near = BodyMath.Across(at[limb.Root].Translation - axis, along);
            near = near.Length() > 1e-4f ? Vector3.Normalize(near) : Vector3.Normalize(BodyMath.Across(His(-Vector3.UnitZ), along));
            for (var round = -165; round <= 180; round += 15)
            {
                var way = Vector3.Transform(near, Quaternion.CreateFromAxisAngle(along, round * MathF.PI / 180f));
                var surface = Farthest(faces, points, axis, way) ?? axis;
                foreach (var fingers in new[] { Vector3.Cross(along, way), Vector3.Cross(way, along) })
                {
                    var (tried, spot) = ((JointPose[])pose.Clone(), Wrist(surface, way, fingers, hand.Long));
                    To(tried, limb, spot, goal, false);
                    Rolled(tried, limb, Quaternion.Normalize(BodyMath.FromFrames(hand.Faces, hand.Along, -way, fingers) * _rest[limb.End]));
                    var there = Models(tried);
                    var bent = MathF.Acos(Math.Clamp(Vector3.Dot(fingers, Vector3.Normalize(there[limb.End].Translation - there[limb.Mid].Translation)), -1f, 1f)) * 180f / MathF.PI;
                    var wrung = MathF.Abs(Roll(tried, limb.End, limb) + Roll(tried, limb.Mid, limb));
                    var cost = bent + 0.5f * wrung + MathF.Max(bent - 60f, 0f) * 3f + MathF.Max(wrung - 80f, 0f) * 3f + Vector3.Distance(there[limb.End].Translation, spot) / _metre * 1000f
                        // As it was asked to lie, as far as the thing lets it.
                        + (facing is { } faced ? 4f * MathF.Acos(Math.Clamp(Vector3.Dot(-way, faced), -1f, 1f)) * 180f / MathF.PI : 0f)
                        + (pointing is { } pointed ? 2f * MathF.Acos(Math.Clamp(Vector3.Dot(fingers, pointed), -1f, 1f)) * 180f / MathF.PI : 0f)
                        // Nobody holds it before his face when he has the choice.
                        + 60f * MathF.Max(Vector3.Dot(spot - at[limb.Root].Translation, His(Vector3.UnitY)) / Vector3.Distance(at[limb.Root].Translation, at[limb.Mid].Translation) + 0.2f, 0f);
                    if (cost < best.Cost) best = (cost, spot, way, fingers);
                }
            }
        }
        return (best.Spot, best.Way, best.Fingers);
    }

    // A chain's joints with what hangs on them; none named: all.
    public int[] Joints(string? chain)
    {
        var limb = chain is { Length: 5 } ? LimbOf((chain.StartsWith("arm", StringComparison.Ordinal) ? "hand_" : "foot_") + chain[^1]) : null;
        return chain switch
        {
            null => [.. Enumerable.Range(0, Rig.JointCount)], "hips" => Hips >= 0 ? [Hips] : [], "spine" => _back, "neck" => _neck,
            _ => limb == null ? [] : [.. Enumerable.Range(0, Rig.JointCount).Where(j => j == limb.Root || Carries(limb.Root, j))],
        };
    }

    // What tells how fast a chain is: its end, and what that is measured against (-1: nothing).
    public (int Tip, int On)[] Tips(string? chain)
    {
        if (chain == null) return [(Math.Max(Hips, 0), -1), .. Limbs.Select(l => (l.End, Math.Max(Hips, 0)))];
        if (chain == "hips") return [(Hips, -1)];
        if (chain is "spine" or "neck") return [(Joints(chain)[^1], -1)];
        return [(LimbOf((chain.StartsWith("arm", StringComparison.Ordinal) ? "hand_" : "foot_") + chain[^1])!.End, Rig.Parents[Joints(chain)[0]])];
    }

    // Degrees about his left, up and ahead.
    public void Lean(JointPose[] pose, int joint, Vector3 degrees)
    {
        if (degrees.Length() < 1e-4f) return;
        Turned(pose, joint, Quaternion.CreateFromAxisAngle(His(Vector3.Normalize(degrees)), degrees.Length() * MathF.PI / 180f));
    }

    // Whether an elbow or a knee is bent the way it bends, or straight.
    public bool Folds(JointPose[] pose, Limb limb)
    {
        var at = Models(pose);
        var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
        var bent = Vector3.Cross(Vector3.Normalize(b - a), Vector3.Normalize(c - b));
        if (bent.Length() < 0.02f) return true;
        var axis = Vector3.Normalize(_at[limb.End] - _at[limb.Root]);
        var hinge = Vector3.Normalize(Vector3.Cross(BodyMath.Across(His(limb.Leg ? Vector3.UnitZ : -Vector3.UnitZ), axis), axis));
        return Vector3.Dot(Vector3.Transform(hinge, Quaternion.Normalize(at[limb.Root].Rotation * Quaternion.Conjugate(_rest[limb.Root]))), bent) > -0.02f;
    }

    // One hand to the other as the clip had them.
    public JointPose[] Along(JointPose[] posed, JointPose[] clip, Limb limb, Limb other)
    {
        var (pose, now, then) = ((JointPose[])posed.Clone(), Models(posed), Models(clip));
        var turn = Quaternion.Normalize(now[other.End].Rotation * Quaternion.Conjugate(then[other.End].Rotation));
        To(pose, limb, now[other.End].Translation + Vector3.Transform(then[limb.End].Translation - then[other.End].Translation, turn), Stands, true);
        Put(pose, limb.End, Quaternion.Normalize(turn * then[limb.End].Rotation));
        return pose;
    }

    // How late a joint is in a motion that goes through the body: hips, back, head and arms, forearms, hands, fingers.
    public int Order(int joint)
    {
        if (joint == Hips) return 0;
        if (Array.IndexOf(_back, joint) >= 0) return 1;
        if (Array.IndexOf(_neck, joint) >= 0) return 2;
        foreach (var limb in Limbs)
        {
            if (joint == limb.Collar) return 1;
            if (joint == limb.Root) return limb.Leg ? 1 : 2;
            if (joint == limb.Mid) return limb.Leg ? 2 : 3;
            if (joint == limb.End) return limb.Leg ? 3 : 4;
        }
        return Rig.Parents[joint] is >= 0 and var parent ? Math.Min(Order(parent) + 1, 5) : 0;
    }

    // ---- what is wrong with it ----

    // How far a joint has to go that no body does.
    public IEnumerable<string> Strained(JointPose[] pose)
    {
        var at = Models(pose);
        foreach (var limb in Limbs.Where(l => !l.Leg))
        {
            var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
            var rest = Vector3.Transform(Palm(limb).Along, Quaternion.Normalize(at[limb.End].Rotation * Quaternion.Conjugate(_rest[limb.End])));
            var wrist = MathF.Acos(Math.Clamp(Vector3.Dot(rest, Vector3.Normalize(c - b)), -1f, 1f)) * (180f / MathF.PI);
            if (wrist > 80f) yield return FormattableString.Invariant($"the wrist of {limb.Name} is bent {wrist:0} degrees, 80 is what one can (fingers.., or another place)");
            var whole = MathF.Abs(Roll(pose, limb.End, limb) + Roll(pose, limb.Mid, limb));
            if (whole > BodyPose.TwistLimit) yield return FormattableString.Invariant($"the forearm of {limb.Name} is wrung by {whole:0} degrees, {BodyPose.TwistLimit:0} is what one can (another way of the palm, or of the elbow)");
            var pole = BodyMath.Across(b - a, Vector3.Normalize(c - a));
            var (one, chest) = (Vector3.Distance(a, b), _back.Length > 0 ? at[_back[^1]].Rotation * Quaternion.Conjugate(_rest[_back[^1]]) : Quaternion.Identity);
            if (pole.Length() > 0.1f * one && Vector3.Dot(Vector3.Normalize(b - a), Vector3.Transform(His(Vector3.UnitY), chest)) < BodyLimitsTable.RaisedArm
                && Vector3.Dot(Vector3.Normalize(pole), Vector3.Transform(His(Vector3.UnitZ), chest)) > -BodyLimitsTable.WrongBendCos + 0.3f) yield return $"the elbow of {limb.Name} points ahead, where it cannot fold (elbow out down)";
        }
    }

    public float Metres(float units) => units / _metre;
}
