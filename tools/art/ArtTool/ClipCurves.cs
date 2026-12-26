//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a motion goes through the body: hips, chest, shoulder, elbow, wrist and the tip of what the hand holds, each with its angle and its speed at
//  every frame of the clip, where it is fastest in the same blow, in which order that comes, and where it stops or starts with a jerk. One place for
//  it: the picture (CurveSheet), its words and `check` all read these.
//

using System.Numerics;

namespace NoZ.Art;

public readonly record struct CurveCorner(int Frame, float Before, float After)        // the speeds on both sides of it
{
    public string What => After < 0.35f * Before ? "stops dead" : Before < 0.35f * After ? "starts at once" : "changes at once";
}

// One part. Angle: Kind says of what. Speed: how fast hips and chest turn, degrees a second; how fast the arm's joints and the tip go against the hips, metres a second. In that
// order recorded throws reach their fastest; by how fast each joint of the arm turns they come in any (a shoulder turns fastest when the ball is gone).
public sealed class ClipCurve(string name, string kind, float[] angle, float[] speed, string unit, float least)
{
    public readonly string Name = name, Kind = kind, Unit = unit;
    public readonly float[] Angle = angle, Speed = speed;      // [frame of the clip]
    public readonly float Least = least;                        // a peak below it is none: the part keeps still
    public CurveCorner[] Corners = [];                          // of the angle: the joint's own turn against what carries it; the tip's of its way
    public float Peak = -1f;                                    // the frame of its fastest in the blow, with a part of a frame; -1: it hardly moves
    public float Fastest;                                       // how fast it is there
    public bool Moves => Peak >= 0f;
}

public sealed class ClipCurves
{
    public static readonly string[] Parts = ["hips", "chest", "shoulder", "elbow", "wrist", "tip"];

    private const float Before = 0.25f, After = 0.15f, Long = 0.45f;        // seconds before the tip sets off and after its fastest that are the same blow, and the longest its own way to there is
    private const float Degrees = 180f / MathF.PI;
    public const float Same = 0.02f;                            // seconds: closer together is one frame

    public readonly Motion Motion;
    public readonly string Side = "";                           // left or right: the arm; "": it has none
    public readonly bool Asked;                                 // ... named by whoever asks, not found
    public readonly string Tip = "";                            // what the tip is the tip of
    public readonly int Count;                                  // frames of the clip, both ends
    public readonly float Fps;
    public readonly ClipCurve[] Rows;                           // of Parts those it has, in their order
    public readonly (string Part, string Why)[] Missing;

    private Vector3 _bent, _plane;                              // the way the wrist bends, and what the tip goes round
    private readonly Quaternion _front;

    public ClipCurve? this[string part] => Array.Find(Rows, r => r.Name == part);
    public string Call(float frame) => FormattableString.Invariant($"{MathF.Floor(frame + 0.5f):0}");

    // The peaks as they come, those in one frame together.
    public ClipCurve[][] Order
    {
        get
        {
            var all = new List<List<ClipCurve>>();
            foreach (var row in Rows.Where(r => r.Moves).OrderBy(r => r.Peak))
                if (all.Count > 0 && ((row.Peak - all[^1][0].Peak) / Fps < Same || Call(row.Peak) == Call(all[^1][0].Peak))) all[^1].Add(row); else all.Add([row]);
            return [.. all.Select(a => a.OrderBy(r => Array.IndexOf(Parts, r.Name)).ToArray())];
        }
    }

    // near: the seconds of the blow that is meant, where a clip has several; else the fastest one's. like: another motion whose angles these are put beside.
    public static ClipCurves Of(Motion motion, string side = "", float? near = null, ClipCurves? like = null) => new(motion, side, near, like);

    private ClipCurves(Motion motion, string side, float? near, ClipCurves? like)
    {
        Motion = motion;
        Fps = motion.Course.Rate;
        Count = Math.Max((int)MathF.Round(motion.Course.Length * Fps) + 1, 1);
        _front = Quaternion.CreateFromAxisAngle(Vector3.UnitY, motion.Yaw / Degrees);
        int J(params string[] names) => names.Select(motion.Joint).FirstOrDefault(j => j >= 0, -1);
        var (hips, chest) = (motion.Hips, J("spine2", "spine1", "chest", "spine"));
        var rows = new List<ClipCurve>();
        var missing = new List<(string, string)>();

        // The farthest joint each arm has by name: the hand, else what is there of it.
        int Last(string s) => J(s + "hand", s + "forearm", s + "arm");
        var arms = new[] { "left", "right" }.Where(s => Last(s) >= 0).ToArray();
        Asked = side.Length > 0;
        if (Asked && side is not ("left" or "right")) throw new ArtException($"side: `{side}` is left or right");
        var ends = arms.Where(s => J(s + "hand") >= 0).ToDictionary(s => s, EndOf);
        if (Asked) Side = arms.Contains(side) ? side : "";
        else if (arms.Length > 0)
        {
            float Fast(string s) => Speeds(Points(Last(s), hips)).Max(v => v.Length());
            bool Holds(string s) => ends.TryGetValue(s, out var end) && end.Holds;
            var order = arms.OrderByDescending(Fast).ToArray();
            Side = order.Length > 1 && Fast(order[1]) > 0.9f * Fast(order[0]) && Holds(order[1]) && !Holds(order[0]) ? order[1] : order[0];
        }

        // ---- the body ----

        void Body(string part, int joint, float least)
        {
            if (joint < 0) { missing.Add((part, "no such joint")); return; }
            var turns = Turned(joint);
            var ways = turns.Select(t => Quaternion.Conjugate(_front) * t * _front).ToArray();
            var angles = new (string Kind, float[] Values)[]
            {
                ("turned, + to his left", Unwrapped(ways.Select(w => Vector3.Transform(Vector3.UnitZ, w)).Select(z => MathF.Atan2(z.X, z.Z)))),
                ("bent forward", Unwrapped(ways.Select(w => (Up: Vector3.Transform(Vector3.UnitY, w), Ahead: Ahead(w))).Select(w => MathF.Atan2(Vector3.Dot(w.Up, w.Ahead), w.Up.Y)))),
                ("leaning, + to his left", Unwrapped(ways.Select(w => (Up: Vector3.Transform(Vector3.UnitY, w), Ahead: Ahead(w))).Select(w => MathF.Atan2(Vector3.Dot(w.Up, Vector3.Cross(Vector3.UnitY, w.Ahead)), w.Up.Y)))),
            };
            var (kind, values) = like?[part] is { } its ? angles.First(a => a.Kind == its.Kind) : angles.MaxBy(a => a.Values.Max() - a.Values.Min());
            rows.Add(Row(part, kind, values, Spins(turns), null, least));
        }

        static Vector3 Ahead(Quaternion w) => Motion.Flat(Vector3.Transform(Vector3.UnitZ, w)) is var z && z.LengthSquared() > 1e-6f ? Vector3.Normalize(z) : Vector3.UnitZ;

        Body("hips", hips, 30f);
        if (chest == hips) missing.Add(("chest", "no joint over the hips")); else Body("chest", chest, 30f);

        // ---- the arm ----

        var middle = Points(hips);
        Vector3[] Way(Vector3[] at) => Speeds([.. at.Select((p, f) => p - middle[f])]);
        var slow = 0.2f * motion.Height;

        int upper = Side.Length > 0 ? J(Side + "arm") : -1, fore = Side.Length > 0 ? J(Side + "forearm") : -1, hand = Side.Length > 0 ? J(Side + "hand") : -1;
        var lacks = Side.Length == 0 ? "no arm it knows by its joints' names" : $"no such joint in the {Side} arm";
        if (upper < 0 || fore < 0) missing.Add(("shoulder", lacks));
        else
        {
            var on = chest >= 0 ? chest : hips;
            var (body, arm) = (Turned(on), Turned(upper));
            var ways = Points(fore, upper).Select((d, f) => Vector3.Transform(Vector3.Normalize(d), Quaternion.Conjugate(body[f] * _front))).ToArray();
            float[] raised = [.. ways.Select(d => MathF.Acos(Math.Clamp(-d.Y, -1f, 1f)) * Degrees)], across = Across(ways, Side == "right" ? 1f : -1f);
            var far = ways.Average(d => MathF.Sqrt(MathF.Max(1f - d.Y * d.Y, 0f)));
            var level = like?["shoulder"] is { } row ? row.Kind.StartsWith("across", StringComparison.Ordinal) : (across.Max() - across.Min()) * far * far > raised.Max() - raised.Min();
            rows.Add(Row("shoulder", level ? "across the chest, 0 ahead" : "raised, 0 hangs down", level ? across : raised, Way(Points(upper)), Spins(Against(body, arm)), slow));
        }
        if (upper < 0 || fore < 0 || hand < 0) missing.Add(("elbow", lacks));
        else
        {
            var (a, b) = (Points(fore, upper), Points(hand, fore));
            rows.Add(Row("elbow", "bent, 0 straight", [.. a.Select((d, f) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(d), Vector3.Normalize(b[f])), -1f, 1f)) * Degrees)], Way(Points(fore)), Spins(Against(Turned(upper), Turned(fore))), slow));
        }
        if (fore < 0 || hand < 0) missing.Add(("wrist", lacks));
        else
        {
            var rest = Vector3.Normalize(motion.Rest[hand] - motion.Rest[fore]);
            var turns = Against(Turned(fore), Turned(hand));
            var off = turns.Select(t => Vector3.Transform(rest, t)).Select(d => Vector3.Cross(rest, d) is var axis && axis.Length() is var sin && sin > 1e-5f ? axis / sin * MathF.Atan2(sin, Vector3.Dot(rest, d)) * Degrees : Vector3.Zero).ToArray();
            _bent = like is { _bent: var known } && known != default ? known : Longest(off);
            rows.Add(Row("wrist", "bent to and fro, 0 as at rest", [.. off.Select(o => Vector3.Dot(o, _bent))], Way(Points(hand)), Spins(turns), slow));
        }

        // ---- what the hand holds ----

        if (hand < 0) missing.Add(("tip", lacks));
        else
        {
            var end = ends[Side];
            Tip = end.Name;
            var at = Frames(f => Vector3.Transform(end.Rest, motion.SkinAt(f)[end.Joint]));
            var from = Points(hand);
            var ways = at.Select((p, f) => Vector3.Normalize(p - from[f])).ToArray();
            var speed = Way(at);
            var fast = Enumerable.Range(0, Count).MaxBy(f => At(speed, f).Length());
            var round = Vector3.Zero;
            for (var f = Math.Max(fast - (int)(0.15f * Fps), 0); f < Math.Min(fast + (int)(0.1f * Fps), Count - 1); f++) round += Vector3.Cross(ways[f], ways[f + 1]);
            _plane = like is { _plane: var plane } && plane != default ? plane : round.Length() > 1e-4f ? Vector3.Normalize(round) : Vector3.Transform(Vector3.UnitX, _front);
            var up = Vector3.UnitY - _plane * _plane.Y;
            var (zero, says) = up.Length() > 0.5f ? (Vector3.Normalize(up), "from upright") : (Vector3.Normalize(Vector3.Transform(Vector3.UnitZ, _front) is var z ? z - _plane * Vector3.Dot(z, _plane) : default), "from ahead");
            var aside = Vector3.Cross(_plane, zero);
            rows.Add(Row("tip", "swung " + says, Unwrapped(ways.Select(d => MathF.Atan2(Vector3.Dot(d, aside), Vector3.Dot(d, zero)))), speed, speed, 2f * slow));
        }
        Rows = [.. rows];
        Missing = [.. missing];
        Fastest(near);
    }

    // ---- the peaks ----

    // Of one blow: from a little before what goes last sets off until it is past its fastest.
    private void Fastest(float? near)
    {
        if (Rows.Length == 0 || Count < 3) return;
        var last = Rows[^1].Speed;
        var (from, to) = (0, Count - 1);
        if (near is { } time) (from, to) = (Math.Clamp((int)((time - 0.5f) * Fps), 0, Count - 1), Math.Clamp((int)((time + 0.3f) * Fps), 0, Count - 1));
        var fast = Enumerable.Range(from, to - from + 1).MaxBy(f => last[f]);
        var (off, first) = (fast, Math.Max(fast - (int)MathF.Round(Long * Fps), 0));
        while (off > first && last[off] > 0.3f * last[fast]) off--;
        (from, to) = (Math.Max(off - (int)MathF.Round(Before * Fps), 0), Math.Min(fast + (int)MathF.Round(After * Fps), Count - 1));
        var begins = from;
        foreach (var row in Rows)
        {
            from = begins;
            var at = Enumerable.Range(from, to - from + 1).MaxBy(f => row.Speed[f]);
            // Hips that were fastest before that: from there up to their top.
            while (at == from && from > 0 && row.Speed[from - 1] > row.Speed[from]) at = --from;
            row.Fastest = row.Speed[at];
            if (row.Fastest < row.Least) continue;
            // As long as it stays there: the middle of that.
            var (a, b) = (at, at);
            while (a > from && row.Speed[a - 1] > 0.985f * row.Fastest) a--;
            while (b < to && row.Speed[b + 1] > 0.985f * row.Fastest) b++;
            row.Peak = (a + b) * 0.5f;
            if (a != b || at == 0 || at == Count - 1) continue;
            var (left, right) = (row.Speed[at - 1], row.Speed[at + 1]);
            if (left <= row.Fastest && right <= row.Fastest && left + right < 2f * row.Fastest) row.Peak += 0.5f * (left - right) / (left - 2f * row.Fastest + right);
        }
    }

    // ---- at the clip's own frames ----

    private T[] Frames<T>(Func<int, T> of, Func<T, T, float, T> between)
    {
        var all = new T[Count];
        for (var i = 0; i < Count; i++)
        {
            var f = Math.Clamp(i / Fps / Motion.Step, 0f, Motion.Count - 1);
            var (a, part) = ((int)f, f - (int)f);
            all[i] = part < 0.01f || a + 1 >= Motion.Count ? of(a) : part > 0.99f ? of(a + 1) : between(of(a), of(a + 1), part);
        }
        return all;
    }

    private Vector3[] Frames(Func<int, Vector3> of) => Frames(of, Vector3.Lerp);
    private Vector3[] Points(int joint) => Frames(f => Motion.At[f][joint]);
    private Vector3[] Points(int joint, int from) => Frames(f => Motion.At[f][joint] - Motion.At[f][from]);
    private Quaternion[] Turned(int joint) => Frames(f => Motion.Turned(f, joint), Quaternion.Slerp);
    private static Quaternion[] Against(Quaternion[] carrier, Quaternion[] turned) => [.. turned.Select((t, f) => Quaternion.Conjugate(carrier[f]) * t)];

    // From each frame to the next, a second.
    private Vector3[] Speeds(Vector3[] at) => [.. Enumerable.Range(0, Math.Max(Count - 1, 0)).Select(f => (at[f + 1] - at[f]) * Fps).DefaultIfEmpty(Vector3.Zero)];
    private Vector3[] Spins(Quaternion[] turns) => [.. Enumerable.Range(0, Math.Max(Count - 1, 0)).Select(f =>
    {
        var d = turns[f + 1] * Quaternion.Conjugate(turns[f]);
        if (d.W < 0f) d = -d;
        var axis = new Vector3(d.X, d.Y, d.Z);
        var sin = axis.Length();
        return sin < 1e-7f ? Vector3.Zero : axis / sin * (2f * MathF.Atan2(sin, d.W) * Degrees * Fps);
    }).DefaultIfEmpty(Vector3.Zero)];

    // At a frame: the mean of the steps to it and from it; a loop's end is its start.
    private Vector3 At(Vector3[] steps, int f) => f > 0 && f < steps.Length ? (steps[f - 1] + steps[f]) * 0.5f : Motion.Course.Loop && steps.Length > 1 ? (steps[^1] + steps[0]) * 0.5f : steps[Math.Min(f, steps.Length - 1)];

    // turns: the joint's own, for the corners; null: they are its speed.
    private ClipCurve Row(string name, string kind, float[] angle, Vector3[] speed, Vector3[]? turns, float least)
    {
        var row = new ClipCurve(name, kind, angle, [.. Enumerable.Range(0, Count).Select(f => At(speed, f).Length())], name is "hips" or "chest" ? " deg/s" : " m/s", least);
        var (steps, slight) = (turns ?? speed, name == "tip" ? 1.5f * least : 90f);
        // A corner: the speed is another from one step to the next, and hardly changes just before and after.
        var most = steps.Max(s => s.Length());
        float Change(int f) => f < 1 || f >= steps.Length ? 0f : (steps[f] - steps[f - 1]).Length();
        row.Corners = [.. Enumerable.Range(1, Math.Max(steps.Length - 1, 0)).Where(f => Change(f) is var c && c > MathF.Max(0.4f * most, slight) && MathF.Max(Change(f - 1), Change(f + 1)) < 0.5f * c).Select(f => new CurveCorner(f, steps[f - 1].Length(), steps[f].Length()))];
        return row;
    }

    // ---- angles ----

    private static float[] Unwrapped(IEnumerable<float> radians)
    {
        var all = radians.Select(r => r * Degrees).ToArray();
        for (var i = 1; i < all.Length; i++) all[i] -= 360f * MathF.Round((all[i] - all[i - 1]) / 360f);
        var turns = 360f * MathF.Round(all.Average() / 360f);
        return [.. all.Select(a => a - turns)];
    }

    // Round the chest. An arm that hangs down or points up has no such way: as just before.
    private static float[] Across(Vector3[] ways, float inward)
    {
        var last = ways.Select(d => (float?)(MathF.Sqrt(d.X * d.X + d.Z * d.Z) > 0.3f ? MathF.Atan2(d.X * inward, d.Z) : null)).FirstOrDefault(a => a != null) ?? 0f;
        return Unwrapped(ways.Select(d => last = MathF.Sqrt(d.X * d.X + d.Z * d.Z) > 0.3f ? MathF.Atan2(d.X * inward, d.Z) : last).ToArray());
    }

    // The way these go to and fro most.
    private static Vector3 Longest(Vector3[] of)
    {
        var middle = of.Aggregate(Vector3.Zero, (a, b) => a + b) / of.Length;
        var way = of.Select(o => o - middle).MaxBy(o => o.LengthSquared());
        for (var i = 0; i < 12 && way.LengthSquared() > 1e-10f; i++) way = Vector3.Normalize(of.Aggregate(Vector3.Zero, (sum, o) => sum + (o - middle) * Vector3.Dot(o - middle, way)) is var next && next.LengthSquared() > 1e-10f ? next : way);
        return way.LengthSquared() > 1e-10f ? Vector3.Normalize(way) : Vector3.UnitX;
    }

    // ---- the tip ----

    public readonly record struct End(string Name, int Joint, Vector3 Rest, bool Holds);

    // Of what a hand holds, as a prop or as skin of its own on a bone in the hand, the place farthest from the wrist; of an empty hand its fingertips, which go with the hand.
    private End EndOf(string side)
    {
        var mesh = Motion.Take.Mesh;
        var hand = Motion.Joint(side + "hand");
        bool In(int j) { while (j >= 0 && j != hand) j = mesh.Parents[j]; return j == hand; }
        var own = Fingers(mesh, side);
        var still = new Matrix4x4[mesh.JointCount];
        mesh.ComputeSkin(mesh.RestPose, new Matrix4x4[mesh.JointCount], still);
        var best = new End($"{side} hand", hand, Motion.Rest[hand], false);
        var far = 0f;
        void Try(Vector3 rest, Vector3 kept, int joint, string name, bool holds)
        {
            var reach = Vector3.Distance(rest, Motion.Rest[hand]);
            // What he holds goes before the hand itself, however short.
            if (best.Holds && !holds || best.Holds == holds && reach <= far) return;
            (best, far) = (new End(name, joint, kept, holds), reach);
        }
        foreach (ref readonly var v in mesh.Vertices.AsSpan())
        {
            var (joint, most) = (-1, 0f);
            for (var k = 0; k < 4; k++) if (v.Weights[k] > most) (joint, most) = (v.GetJoint(k), v.Weights[k]);
            if (joint < 0 || !In(joint)) continue;
            var rest = SkinnedMesh.SkinPosition(v.Position, v.Joint0, v.Joint1, v.Joint2, v.Joint3, v.Weights, still);
            var on = own[joint] ? hand : joint;
            Try(rest, Matrix4x4.Invert(still[on], out var back) ? Vector3.Transform(rest, back) : v.Position, on, own[joint] ? $"{side} hand" : mesh.JointNames[joint][(mesh.JointNames[joint].LastIndexOf(':') + 1)..], !own[joint]);
        }
        if (mesh.Props.Any(p => In(p.Joint)))
        {
            var surfaces = Motion.Model.Pose(mesh.RestPose, props: true);
            foreach (var prop in mesh.Props.Where(p => In(p.Joint)))
                foreach (var v in surfaces.Where(s => s.Name == prop.Name).SelectMany(s => s.Vertices))
                    Try(v.Position, Matrix4x4.Invert(still[prop.Joint], out var back) ? Vector3.Transform(v.Position, back) : v.Position, prop.Joint, prop.Name, true);
        }
        return best;
    }

    // Which joints are the hand's own: itself and its fingers.
    private static bool[] Fingers(SkinnedMesh mesh, string side) => [.. mesh.JointNames.Select(n => MeshConvert.AutoRig.ClipNames.Canonical(n).StartsWith(side + "hand", StringComparison.Ordinal))];

    // ---- in words ----

    public string Says
    {
        get
        {
            var order = Order;
            if (order.Length == 0) return "no part of it moves fast enough to have a peak";
            static string Names(ClipCurve[] rows) => rows.Length == 1 ? rows[0].Name : string.Join(", ", rows[..^1].Select(r => r.Name)) + " and " + rows[^1].Name;
            var text = "fastest: " + string.Join(", ", order.Select(o => $"{Names(o)} {Call(o[0].Peak)}"));
            if (order.MaxBy(o => o.Length) is { Length: > 2 } many) text += $"; {many.Length} of them in one frame";
            if (Rows.Where(r => !r.Moves).Select(r => r.Name).ToArray() is { Length: > 0 } still) text += $"; hardly moves: {string.Join(", ", still)}";
            return text;
        }
    }
}
