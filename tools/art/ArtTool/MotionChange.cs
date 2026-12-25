//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is another in one motion than in another, as they play in step. A place alone doesn't tell a hand
//  rolled about its forearm, so every joint is held against its other self in its place, its turn against what
//  carries it and its size; then the way over the ground, and what the clip's file says beside its keys. What is
//  too little to be seen is no line, but is said (Small): "no difference" is only said when there is none.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class MotionChange
{
    private const float Degrees = 180f / MathF.PI;
    private const float FarTold = 0.002f, TurnTold = 1f, SizeTold = 0.01f;       // of the height; degrees; a share
    private const float FarNone = 1e-5f, TurnNone = 0.05f, SizeNone = 1e-3f;     // what reading a file twice may make
    private const float Shown = 0.02f;                  // of the height: a joint gone so far is seen in the whole picture

    // What it goes by, for an answer that says there is nothing.
    public const string Looked = "held against each other in every frame: each joint's place, turn and size, the way over the ground, markers, loop, speed and frame rate. Not looked at: how the game blends and plays it, and what it adds to it";

    public readonly List<string> Lines = [];
    public string Small { get; private set; } = "";
    public (int Joint, float Time, string Label)? Turned { get; private set; }     // the most turned joint, and when
    public bool Hidden { get; private set; }            // ... which no joint's place tells: only close is it seen

    private readonly Motion _before, _after;

    public MotionChange(Motion before, Motion after)
    {
        (_before, _after) = (before, after);
        File();
        Lines.AddRange(MotionWords.Unlike(after, before));
        var (was, now) = (before.Take.File, after.Take.File);
        if (MathF.Abs(was.RootSpeed - now.RootSpeed) > 0.0005f && !Lines.Exists(l => l.StartsWith("goes ", StringComparison.Ordinal))) Lines.Add(FormattableString.Invariant($"root_speed {now.RootSpeed:0.###} instead of {was.RootSpeed:0.###}"));
        foreach (var (a, b) in before.Feet.Join(after.Feet, f => f.Name, f => f.Name, (f, g) => (f, g)))
            if (a.Stands.Count != b.Stands.Count) Lines.Add($"the {b.Name.Replace("L foot", "left foot").Replace("R foot", "right foot")} stands {b.Stands.Count} times instead of {a.Stands.Count}");
        Joints();
    }

    private void File()
    {
        var (a, b) = (_before.Course, _after.Course);
        var (was, now) = (_before.Take.File, _after.Take.File);
        if (MathF.Abs(a.Length - b.Length) > 0.001f) Lines.Add(FormattableString.Invariant($"{MathF.Abs(b.Length - a.Length):0.00} s {(b.Length > a.Length ? "longer" : "shorter")}: {b.Length:0.00} s against {a.Length:0.00}"));
        if (a.Loop != b.Loop) Lines.Add(b.Loop ? "it loops now" : "it no longer loops");
        if (MathF.Abs(was.Fps - now.Fps) > 0.001f) Lines.Add(FormattableString.Invariant($"{now.Fps:0.##} frames a second instead of {was.Fps:0.##}"));
        if ((was.Direction ?? AnimDirection.Forward) != (now.Direction ?? AnimDirection.Forward)) Lines.Add($"its direction is {AnimFile.DirectionName(now.Direction ?? AnimDirection.Forward)} instead of {AnimFile.DirectionName(was.Direction ?? AnimDirection.Forward)}");
        if ((was.Additive == null) != (now.Additive == null)) Lines.Add(now.Additive != null ? "it is laid on another clip now (additive)" : "it is no longer laid on another clip (additive)");
        if (was.Travels != now.Travels) Lines.Add(now.Travels ? "it goes over the ground itself now (travels)" : "it no longer goes over the ground itself (travels)");
        foreach (var name in b.Marks.Concat(a.Marks).Select(m => m.Name).Distinct())
        {
            float[] then = [.. a.Marks.Where(m => m.Name == name).Select(m => m.Time).Order()], here = [.. b.Marks.Where(m => m.Name == name).Select(m => m.Time).Order()];
            static string All(float[] times) => string.Join(", ", times.Select(t => FormattableString.Invariant($"{t:0.00}")));
            if (then.Length == here.Length && then.Zip(here).All(p => MathF.Abs(p.First - p.Second) <= 0.001f)) continue;
            Lines.Add(then.Length == 0 ? $"`{name}` at {All(here)} s is new" : here.Length == 0 ? $"`{name}` is gone" : $"`{name}` at {All(here)} s instead of {All(then)}");
        }
    }

    // ---- joint by joint ----

    private struct Most
    {
        public float Far, FarAt, Turn, TurnAt, Size, SizeAt;
        public bool About;                              // the turn: about the way the limb points
    }

    private void Joints()
    {
        var (names, theirs) = (_after.Take.Mesh.JointNames, _before.Take.Mesh.JointNames);
        var pairs = Enumerable.Range(0, names.Length).Select(j => (Now: j, Was: Array.IndexOf(theirs, names[j]))).Where(p => p.Was >= 0).ToArray();
        var alone = names.Except(theirs).Concat(theirs.Except(names)).Select(Short).ToArray();
        if (alone.Length > 0) Lines.Add($"only one of the two has {Look.Few(alone, 6)}: not compared");
        var size = _after.Height / _before.Height;
        var (restNow, restWas) = (RestTurns(_after), RestTurns(_before));
        var lengths = Lengths(_after);
        var most = new Most[names.Length];
        var turns = new float[names.Length][];
        foreach (var (now, _) in pairs) turns[now] = new float[_after.Count];
        var (ground, groundAt) = (0f, 0f);
        for (var f = 0; f < _after.Count; f++)
        {
            var time = f * _after.Step;
            var g = Math.Clamp((int)MathF.Round(Moments.InStep(_after.Course, _before.Course, time) / _before.Step), 0, _before.Count - 1);
            Vector3 here = Motion.Flat(_after.At[f][_after.Hips]), there = Motion.Flat(_before.At[g][_before.Hips]);
            if (Vector3.Distance(here, there * size) is var off && off > ground) (ground, groundAt) = (off, time);
            foreach (var (now, was) in pairs)
            {
                ref var it = ref most[now];
                // Against the hips: where he is over the ground is one line, not every joint's.
                var far = Vector3.Distance(_after.At[f][now] - here, (_before.At[g][was] - there) * size);
                if (far > it.Far) (it.Far, it.FarAt) = (far, time);
                var (a, b) = (TurnOf(_before, g, was, restWas), TurnOf(_after, f, now, restNow));
                var between = Quaternion.Normalize(b * Quaternion.Conjugate(a));
                var axis = new Vector3(between.X, between.Y, between.Z);
                // Not by the cosine: a float has no small angles there.
                var turn = turns[now][f] = 2f * MathF.Atan2(axis.Length(), MathF.Abs(between.W)) * Degrees;
                if (turn > it.Turn)
                {
                    (it.Turn, it.TurnAt) = (turn, time);
                    it.About = turn > TurnNone && lengths[now] != Vector3.Zero && MathF.Abs(Vector3.Dot(Vector3.Normalize(axis), Vector3.Transform(lengths[now], a))) > 0.9f;
                }
                var grown = Grown(_after, f, now) / Grown(_before, g, was) - 1f;
                if (MathF.Abs(grown) > MathF.Abs(it.Size)) (it.Size, it.SizeAt) = (grown, time);
            }
        }
        Tell(pairs.Select(p => p.Now).ToArray(), most, turns, ground, groundAt);
    }

    private void Tell(int[] joints, Most[] most, float[][] turns, float ground, float groundAt)
    {
        var (names, parents, height, course) = (_after.Take.Mesh.JointNames, _after.Take.Mesh.Parents, _after.Height, _after.Course);
        if (joints.Length == 0) return;
        if (ground > FarTold * height) Lines.Add(FormattableString.Invariant($"he is elsewhere over the ground: {ground * 100f:0.#} cm at {course.Call(groundAt)}"));

        var furthest = joints.OrderByDescending(j => most[j].Far).ToArray();
        // Not a hand and all its fingers: what carries the most of it along.
        var told = new List<int>();
        foreach (var far in furthest.TakeWhile(j => most[j].Far > FarTold * height))
        {
            var joint = far;
            while (parents[joint] is >= 0 and var parent && most[parent].Far > 0.6f * most[far].Far) joint = parent;
            if (told.Count < 3 && told.All(t => Vector3.Distance(_after.At[0][t], _after.At[0][joint]) > 0.12f * height)) told.Add(joint);
        }
        if (told.Count > 0) Lines.Add("furthest from where they were: " + string.Join(", ", told.Select(j => FormattableString.Invariant($"{Short(names[j])} {most[j].Far * 100f:0.#} cm at {course.Call(most[j].FarAt)}"))));

        var turned = joints.OrderByDescending(j => most[j].Turn).ToArray();
        var worst = turned[0];
        if (most[worst].Turn >= TurnTold)
        {
            string Said(int j)
            {
                // Where it is at least half as much.
                int[] on = [.. Enumerable.Range(0, turns[j].Length).Where(f => turns[j][f] >= 0.5f * most[j].Turn)];
                var span = on.Length < 2 ? "" : on.Length == turns[j].Length ? ", all through" : $", from {course.Call(on[0] * _after.Step)} to {course.Call(on[^1] * _after.Step)}";
                return FormattableString.Invariant($"{Short(names[j])} {most[j].Turn:0.#} degrees{(most[j].About ? " about its length" : "")} at {course.Call(most[j].TurnAt)}{span}");
            }
            Lines.Add("most turned against what carries it: " + string.Join("; ", turned.Take(3).Where(j => most[j].Turn >= MathF.Max(TurnTold, 0.25f * most[worst].Turn)).Select(Said)));
            Turned = (worst, most[worst].TurnAt, FormattableString.Invariant($"{Short(names[worst])} {most[worst].Turn:0} degrees"));
            Hidden = most[furthest[0]].Far < Shown * height;
        }

        int[] grown = [.. joints.Where(j => MathF.Abs(most[j].Size) > SizeTold).OrderByDescending(j => MathF.Abs(most[j].Size)).Take(3)];
        if (grown.Length > 0) Lines.Add("another size: " + string.Join(", ", grown.Select(j => FormattableString.Invariant($"{Short(names[j])} {MathF.Abs(most[j].Size) * 100f:0.#} % {(most[j].Size > 0f ? "larger" : "smaller")} at {course.Call(most[j].SizeAt)}"))));

        var little = new List<string>();
        if (most[furthest[0]].Far is var most1 && most1 > FarNone * height) little.Add(FormattableString.Invariant($"{Short(names[furthest[0]])} {most1 * 1000f:0.##} mm"));
        if (most[worst].Turn > TurnNone) little.Add(FormattableString.Invariant($"{Short(names[worst])} {most[worst].Turn:0.##} degrees"));
        if (ground > FarNone * height) little.Add(FormattableString.Invariant($"{ground * 1000f:0.##} mm over the ground"));
        if (joints.Max(j => MathF.Abs(most[j].Size)) is var larger && larger > SizeNone) little.Add(FormattableString.Invariant($"{larger * 100f:0.##} % in size"));
        Small = string.Join(", ", little);
    }

    // The most turned joint close, at that moment, in both.
    public List<List<Cell>> Close(View[] views, bool clay, int height)
    {
        if (Turned is not var (joint, time, _)) return [];
        var then = Moments.InStep(_after.Course, _before.Course, time);
        var around = new List<Vector3>();
        Around(_after, joint, time);
        if (Array.IndexOf(_before.Take.Mesh.JointNames, _after.Take.Mesh.JointNames[joint]) is >= 0 and var was) Around(_before, was, then);
        Lane Of(Motion motion, string name, float at) => new(name, motion.Yaw, [((ISource)motion).At(at, motion.Course.Call(at)) with { Points = [.. around], Paths = [] }]);
        return new Stage { Lanes = [Of(_before, "close before", then), Of(_after, "close after", time)], Views = views, Clay = clay, Height = height }.Rows();

        void Around(Motion motion, int joint, float at)
        {
            var (f, parents, r) = (Math.Clamp((int)MathF.Round(at / motion.Step), 0, motion.Count - 1), motion.Take.Mesh.Parents, 0.05f * motion.Height);
            // It and what hangs on it next.
            for (var j = 0; j < parents.Length; j++)
                if (j == joint || parents[j] == joint)
                    for (var c = 0; c < 8; c++) around.Add(motion.At[f][j] + new Vector3((c & 1) == 0 ? r : -r, (c & 2) == 0 ? r : -r, (c & 4) == 0 ? r : -r));
        }
    }

    // ---- a joint ----

    private static string Short(string name) => name[(name.LastIndexOf(':') + 1)..];

    // How each rests, in the model's axes.
    private static Quaternion[] RestTurns(Motion motion)
    {
        var mesh = motion.Take.Mesh;
        var turns = new Quaternion[mesh.JointCount];
        Matrix4x4.Decompose(mesh.RootTransform, out _, out var root, out _);
        for (var j = 0; j < turns.Length; j++) turns[j] = Quaternion.Normalize((mesh.Parents[j] < 0 ? root : turns[mesh.Parents[j]]) * mesh.RestPose[j].Rotation);
        return turns;
    }

    // How it is turned from its rest against what carries it, in the model's axes: also held against one that rests otherwise.
    private static Quaternion TurnOf(Motion motion, int frame, int joint, Quaternion[] rest) =>
        rest[joint] * (Quaternion.Conjugate(motion.Take.Mesh.RestPose[joint].Rotation) * motion.Poses[frame][joint].Rotation) * Quaternion.Conjugate(rest[joint]);

    private static float Grown(Motion motion, int frame, int joint) =>
        MathF.Max(motion.Poses[frame][joint].Scale.Length(), 1e-6f) / MathF.Max(motion.Take.Mesh.RestPose[joint].Scale.Length(), 1e-6f);

    // Where each points at rest: to what hangs on it, else away from what carries it.
    private static Vector3[] Lengths(Motion motion)
    {
        var parents = motion.Take.Mesh.Parents;
        var ways = new Vector3[parents.Length];
        for (var j = 0; j < parents.Length; j++) if (parents[j] >= 0) ways[parents[j]] += motion.Rest[j] - motion.Rest[parents[j]];
        for (var j = 0; j < parents.Length; j++)
        {
            if (ways[j].Length() < 1e-4f * motion.Height && parents[j] >= 0) ways[j] = motion.Rest[j] - motion.Rest[parents[j]];
            ways[j] = ways[j].Length() < 1e-4f * motion.Height ? Vector3.Zero : Vector3.Normalize(ways[j]);
        }
        return ways;
    }
}
