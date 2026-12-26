//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip written out as the text the step `pose` reads (`clip zebra:cheer words=cheer.pose`): what he does at the
//  moments that make the motion, to be read, changed and played from rest again. The first and the last frame, and then
//  whichever is farthest off when the text so far is played, until it is near enough; a part stands at a
//  moment only when it changed. What the text can't say, and how near it comes, the answer tells.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class PoseBody
{
    // A way in the file's space, in his own: left, up, ahead.
    private Vector3 Own(Vector3 way) => Matrix4x4.Invert(_his, out var inverse) ? Vector3.TransformNormal(way, inverse) : way;

    private static string Number(float value, int digits)
    {
        var text = MathF.Round(value, digits).ToString("0.##", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private string Metres(Vector3 way) => Own(way) is var by ? $"{Number(by.X, 2)} {Number(by.Y, 2)} {Number(by.Z, 2)}" : "";

    // `down 40 ahead`: from the direction it is nearest to towards the next.
    private string Direction(Vector3 way)
    {
        way = Vector3.Normalize(Own(way));
        string[] names = ["left", "right", "up", "down", "ahead", "back"];
        float[] along = [way.X, -way.X, way.Y, -way.Y, way.Z, -way.Z];
        var order = Enumerable.Range(0, 6).Where(i => along[i] > 0f).OrderByDescending(i => along[i]).ToArray();
        var text = new StringBuilder(names[order[0]]);
        void Toward(int i, float radians)
        {
            if (MathF.Round(radians * 180f / MathF.PI) is >= 3f and var degrees) text.Append(CultureInfo.InvariantCulture, $" {degrees:0} {names[i]}");
        }
        if (order.Length > 1) Toward(order[1], MathF.Atan2(along[order[1]], along[order[0]]));
        if (order.Length > 2) Toward(order[2], MathF.Asin(Math.Clamp(along[order[2]], 0f, 1f)));
        return text.ToString();
    }

    // A turn from rest as the clauses that make it, one after the other: turn left 20, lean ahead 5, lean right 3.
    private string Turns(Quaternion turn, bool tips)
    {
        var axis = Own(new Vector3(turn.X, turn.Y, turn.Z));
        var length = new Vector3(turn.X, turn.Y, turn.Z).Length();
        var his = length > 1e-7f ? new Quaternion(Vector3.Normalize(axis) * length, turn.W) : Quaternion.Identity;
        var (up, ahead) = (Vector3.Transform(Vector3.UnitY, his), Vector3.Transform(Vector3.UnitZ, Quaternion.Conjugate(his)));
        const float degrees = 180f / MathF.PI;
        var (yaw, bow, side) = (MathF.Atan2(-ahead.X, ahead.Z) * degrees, MathF.Asin(Math.Clamp(up.Z, -1f, 1f)) * degrees, MathF.Atan2(-up.X, up.Y) * degrees);
        var clauses = new List<string>();
        void Say(float value, string more, string less) { if (MathF.Abs(MathF.Round(value)) >= 1f) clauses.Add($"{(value > 0f ? more : less)} {Number(MathF.Abs(value), 0)}"); }
        Say(yaw, "turn left", "turn right");
        Say(bow, tips ? "tip down" : "lean ahead", tips ? "tip up" : "lean back");
        Say(side, "lean right", "lean left");
        return clauses.Count > 0 ? string.Join(", ", clauses) : tips ? "tip up 0" : "lean ahead 0";
    }

    private Quaternion FromRest(JointPose[] at, int joint) => Quaternion.Normalize(at[joint].Rotation * Quaternion.Conjugate(_rest[joint]));

    // What each part does in this frame, as lines to be played on him at rest. `named`: the joints that need a line of their own.
    public List<(string Part, string Text)> Lines(JointPose[] pose, JointPose[] rest, IReadOnlyCollection<int> named)
    {
        var (at, still) = (Models(pose), Models(rest));
        var lines = new List<(string, string)>();
        if (Hips >= 0) lines.Add(("hips", $"hips = by {Metres(at[Hips].Translation - still[Hips].Translation)}, {Turns(FromRest(at, Hips), false)}"));
        if (_back.Length > 0 && !named.Contains(_back[^1])) lines.Add(("chest", $"chest = {Turns(FromRest(at, _back[^1]), false)}"));
        if (Head >= 0) lines.Add(("head", $"head = {Turns(FromRest(at, Head), false)}"));
        foreach (var joint in named.Order()) lines.Add(($"joint {joint}", $"{Short(joint)} = {Turns(FromRest(at, joint), false)}"));
        foreach (var limb in Limbs)
        {
            var (a, b, c) = (at[limb.Root].Translation, at[limb.Mid].Translation, at[limb.End].Translation);
            var bend = BodyMath.Across(b - a, Vector3.Normalize(c - a));
            var pole = bend.Length() > 0.02f * Vector3.Distance(a, b) ? $", {(limb.Leg ? "knee" : "elbow")} {Direction(bend)}" : "";
            if (limb.Leg)
            {
                var hips = at[Math.Max(Hips, 0)].Translation;
                var floor = Limbs.Where(l => l.Leg).Min(l => _at[l.End].Y);
                lines.Add((limb.Name, $"{limb.Name} = to ground {Metres(c - new Vector3(hips.X, floor, hips.Z))}{pole}, {Turns(FromRest(at, limb.End), true)}"));
                continue;
            }
            var (from, on) = _back.Length > 0 ? ("chest", _back[^1]) : (Short(Math.Max(Hips, 0)), Math.Max(Hips, 0));
            var (hand, turn) = (Palm(limb), FromRest(at, limb.End));
            lines.Add((limb.Name, $"{limb.Name} to {from} {Metres(c - at[on].Translation)}{pole}, palm {Direction(Vector3.Transform(hand.Faces, turn))}, fingers {Direction(Vector3.Transform(hand.Along, turn))}{Shape(pose, limb)}"));
        }
        return lines;
    }

    // The shape its fingers are nearest to.
    private string Shape(JointPose[] pose, Limb limb)
    {
        var fingers = Fingers(limb);
        if (fingers.Length == 0) return "";
        var (best, said) = (float.MaxValue, "");
        foreach (var shape in Shapes)
            foreach (var much in shape == "open" ? [1f] : new[] { 0.3f, 0.5f, 0.7f, 0.85f, 1f })
            {
                var tried = (JointPose[])pose.Clone();
                Close(tried, limb, new PoseGoal { Shape = shape, Much = much });
                var off = fingers.Sum(j => MathF.Abs(Quaternion.Dot(tried[j].Rotation, pose[j].Rotation)) is var dot ? 1f - dot : 0f);
                if (off < best) (best, said) = (off, much < 1f ? $", {shape} {Number(much, 2)}" : $", {shape}");
            }
        return said;
    }

    public int[] Fingers(Limb limb) => [.. Enumerable.Range(0, Rig.JointCount).Where(j => Carries(limb.End, j) && _names[j].Contains("hand", StringComparison.Ordinal))];

    // Whether the back turns otherwise than the chest's line would have it, evenly from the hips up.
    public bool Uneven(JointPose[] pose, float degrees)
    {
        if (_back.Length < 2 || Hips < 0) return false;
        var at = Models(pose);
        var (from, to) = (FromRest(at, Hips), FromRest(at, _back[^1]));
        return _back.Where((j, i) => MathF.Abs(Quaternion.Dot(FromRest(at, j), Quaternion.Slerp(from, to, (i + 1f) / _back.Length))) < MathF.Cos(degrees * MathF.PI / 360f)).Any();
    }

    // What the lines of `Lines` set without a line of its own: the back shares its turn, the limbs their ends'.
    public bool Spoken(int joint) => joint == Hips || joint == Head || Array.IndexOf(_back, joint) == _back.Length - 1 && _back.Length > 0
        || Limbs.Any(l => joint == l.Root || joint == l.Mid || joint == l.End || !l.Leg && Fingers(l).Contains(joint));
}

public sealed partial class ClipWork
{
    private const float WordsNear = 0.018f, WordsTurned = 9f;       // of the height, and degrees: as near as the text aims
    private const int WordsMost = 40;

    // The text, and what is to be said of it. standing: a clip in which he is at rest, at as many frames a second as this one.
    public (string Text, string Said) Words(Func<float, Take> standing, string file)
    {
        if (End < 1) throw new ArtException("words: one frame is no motion");
        var body = new PoseBody(_model, _mesh, _rig);
        var rest = _rig.RestPose;
        var goal = _played.Select(Models).ToArray();
        // Joints beside those the lines speak of that turn on their own: a collar bone, a toe, a tail.
        var named = Enumerable.Range(0, _rig.JointCount).Where(j => !body.Spoken(j) && _rig.Parents[j] >= 0 && _played.Any(p => Between(p[j].Rotation, rest[j].Rotation) > 5f)).ToList();
        // The back shares the chest's turn, the neck the head's; a line for each of the back where it does not.
        named.RemoveAll(j => body.Joints("spine").Contains(j) || body.Joints("neck").Contains(j));
        if (_played.Any(p => body.Uneven(p, 6f))) named.AddRange(body.Joints("spine"));
        int[] seen = [Math.Max(body.Hips, 0), .. body.Head >= 0 ? new[] { body.Head } : [], .. body.Limbs.SelectMany(l => new[] { l.Mid, l.End })];
        int[] ends = [.. seen.Except(body.Limbs.Select(l => l.Mid))];

        var frames = new SortedSet<int> { 0, End };
        foreach (var mark in _markers) if (MathF.Round(mark.Frame) is var at && at > 0 && at < End) frames.Add((int)at);
        var (text, near, turned, worst) = ("", 0f, 0f, 0);
        while (true)
        {
            text = Lined(body, frames, rest, named);
            var work = new ClipWork(_studio, _model, standing(Fps), _from);
            work.Pose(PoseText.Read(text, "pose"), "pose", false);
            var off = new float[End + 1];
            (near, turned) = (0f, 0f);
            for (var f = 0; f <= End; f++)
            {
                var its = Models(work._played[Math.Min(f, work.End)]);
                var (far, twist) = (seen.Max(j => Vector3.Distance(its[j].Translation, goal[f][j].Translation)) / _height, ends.Max(j => Between(its[j].Rotation, goal[f][j].Rotation)));
                (near, turned) = (MathF.Max(near, far), MathF.Max(turned, twist));
                off[f] = MathF.Max(far / WordsNear, twist / WordsTurned);
            }
            if (off.Max() <= 1f || frames.Count >= WordsMost) break;
            // The two farthest off that are not beside one another, and not there already.
            var more = Enumerable.Range(0, End + 1).Where(f => off[f] > 1f && !frames.Contains(f)).OrderByDescending(f => off[f]).ToArray();
            if (more.Length == 0) break;
            frames.Add(more[0]);
            if (more.FirstOrDefault(f => Math.Abs(f - more[0]) > 3 && !frames.Contains(f), -1) is >= 0 and var second) frames.Add(second);
            worst = more[0];
        }
        var after = new List<string>();
        if (_loop == true) after.Add("loop on");
        foreach (var mark in _markers) after.Add(FormattableString.Invariant($"marker {mark.Name}={mark.Frame / Fps:0.###}s"));
        var said = FormattableString.Invariant($"{frames.Count} moments; played again from rest it is {near * _height * body.Metres(1f) * 100f:0.#} cm and {turned:0} degrees off at most, in hands, feet, elbows, knees, hips and head")
            + (frames.Count >= WordsMost ? $" (a motion as busy as this one takes more than {WordsMost}: worst at frame {worst})" : "")
            + $"; again: clip {_model.Name}:<name> from=rest do=\"pose {file}{string.Concat(after.Select(a => "; " + a))}\""
            + (MathF.Abs(_speed) > 0f ? FormattableString.Invariant($"; the text has no root_speed ({_speed:0.##})") : "");
        return (text, said);
    }

    private string Lined(PoseBody body, IEnumerable<int> frames, JointPose[] rest, List<int> named)
    {
        var text = new StringBuilder("follow 0\n");
        var before = new Dictionary<string, string>();
        foreach (var f in frames)
        {
            text.Append(CultureInfo.InvariantCulture, $"at {f / Fps:0.###}s\n");
            foreach (var (part, line) in body.Lines(_played[f], rest, named))
            {
                if (before.TryGetValue(part, out var same) && Alike(same, line)) continue;
                before[part] = line;
                text.Append("  ").Append(line).Append('\n');
            }
        }
        return text.ToString();

        // The same words, their numbers a centimetre or two degrees apart.
        static bool Alike(string a, string b)
        {
            if (a == b) return true;
            string[] one = a.Split(' '), two = b.Split(' ');
            if (one.Length != two.Length) return false;
            for (var i = 0; i < one.Length; i++)
            {
                if (one[i] == two[i]) continue;
                if (!Text.Number(one[i].TrimEnd(','), out var x) || !Text.Number(two[i].TrimEnd(','), out var y)) return false;
                if (MathF.Abs(x - y) > (one[i].Contains('.') || two[i].Contains('.') ? 0.0101f : 2f)) return false;
            }
            return true;
        }
    }
}
