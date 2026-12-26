//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a motion goes through the body: hips, chest, shoulder, elbow, wrist and the tip of what the hand holds, each with its angle and its speed at
//  every frame of the clip, where it is fastest in the same blow, in which order that comes, and where it stops or starts with a jerk. One place for
//  it: the picture (CurveSheet), its words, the moment a film's sheet stands at and `check` all read these.
//

using System.Numerics;

namespace NoZ.Art;

public readonly record struct CurveCorner(int Frame, float Before, float After, string Says)        // the speeds on both sides of it; "falling 90 deg/s, then rising 1400"
{
    public string What => After < 0.35f * Before ? "stops dead" : Before < 0.35f * After ? "starts at once" : "changes at once";
}

// One part. Angle: Kind says of what. Speed: how fast hips and chest turn, degrees a second; how fast the arm's joints and the tip go against the hips, metres a second. In that
// order recorded throws reach their fastest; by how fast each joint of the arm turns they come in any (a shoulder turns fastest when the ball is gone).
public readonly record struct CurveTop(float Frame, float Fast);       // a frame with a part of one, -1: none; how fast it is there

public sealed class ClipCurve(string name, string kind, float[] angle, float[] speed, string unit, float least)
{
    public readonly string Name = name, Kind = kind, Unit = unit;
    public readonly float[] Angle = angle, Speed = speed;      // [frame of the clip]
    public readonly float Least = least;                        // a peak below it is none: the part keeps still
    public CurveCorner[] Corners = [];                          // of the angle: the joint's own turn against what carries it; the tip's of its way
    public float Peak = -1f;                                    // the frame of its fastest in the blow, with a part of a frame; -1: it hardly moves
    public float Fastest;                                       // how fast it is there
    public bool Moves => Peak >= 0f;

    // Both ways of being fast, for every part; Speed is one of them. Turning: the joint's own turn, hips, chest and tip against the world, the others against
    // what carries them, degrees a second. Going: its place against the hips, theirs against the world, metres a second.
    public float[] Turning = [], Going = [], Steps = [];        // Steps: of Speed, from each frame to the next
    public CurveTop Turns = new(-1f, 0f), Goes = new(-1f, 0f);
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
    // Angles that have no part in the order: the collar bone, lifted and ahead; the shoulder's other way, raised or across the chest.
    public readonly ClipCurve[] Extra;
    public readonly (string Name, float Frame)? Hit;            // the marker where the blow lands, if the clip has one near its fastest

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
        var extra = new List<ClipCurve>();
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
            rows.Add(Row(part, kind, values, part == "hips" ? Speeds(Points(joint)) : Speeds([.. Points(joint, hips)]), Spins(turns), least));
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
            var both = new[] { (Kind: "across the chest, 0 ahead", Values: across), (Kind: "raised, 0 hangs down", Values: raised) };
            if (!level) Array.Reverse(both);
            var (goes, turns) = (Way(Points(upper)), Spins(Against(body, arm)));
            rows.Add(Row("shoulder", both[0].Kind, both[0].Values, goes, turns, slow, both[1]));
            // The collar bone carries it: against the chest, from how it lies at rest.
            var collar = J(Side + "shoulder");
            if (collar < 0) missing.Add(("collar", lacks));
            else
            {
                Vector3 Lies(Vector3 d, Quaternion chestTurn) => Vector3.Transform(Vector3.Normalize(d), Quaternion.Conjugate(chestTurn * _front));
                static float Lifted(Vector3 d) => MathF.Asin(Math.Clamp(d.Y, -1f, 1f)) * Degrees;
                static float Fore(Vector3 d) => MathF.Atan2(d.Z, MathF.Abs(d.X)) * Degrees;
                var rest = Lies(motion.Rest[upper] - motion.Rest[collar], Quaternion.Identity);
                var lies = Points(upper, collar).Select((d, f) => Lies(d, body[f])).ToArray();
                var (lifted, ahead) = (lies.Select(d => Lifted(d) - Lifted(rest)).ToArray(), lies.Select(d => Fore(d) - Fore(rest)).ToArray());
                var (moves, spins) = (Way(Points(collar)), Spins(Against(body, Turned(collar))));
                extra.Add(Row("collar", "lifted, 0 as at rest", lifted, moves, spins, 30f, ("ahead, 0 as at rest", ahead)));
                extra.Add(Row("collar", "ahead, 0 as at rest", ahead, moves, spins, 30f, ("lifted, 0 as at rest", lifted)));
            }
            extra.Add(Row("shoulder", both[1].Kind, both[1].Values, goes, turns, slow, both[0]));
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
            rows.Add(Row("tip", "swung " + says, Unwrapped(ways.Select(d => MathF.Atan2(Vector3.Dot(d, aside), Vector3.Dot(d, zero)))), speed, Spins(Turned(end.Joint)), 2f * slow));
        }
        Rows = [.. rows];
        Extra = [.. extra];
        Missing = [.. missing];
        Fastest(near);
        if (Rows.LastOrDefault(r => r.Moves) is { } blow)
            Hit = motion.Course.Marks.Where(m => ClipFits.Blows.Contains(m.Name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').ToLowerInvariant())).Select(m => ((string, float)?)(m.Name, m.Time * Fps))
                .Where(m => MathF.Abs(m!.Value.Item2 - blow.Peak) < 0.5f * Fps).MinBy(m => MathF.Abs(m!.Value.Item2 - blow.Peak));
    }

    // ---- the peaks ----

    // How much of its fastest a part still has as it comes to a frame, 0 to 1; null: it hardly moves, or is not there.
    public float? Left(string part, float frame) => this[part] is { Moves: true } row && row.Steps.Length > 0
        ? MathF.Min(row.Steps[Math.Clamp((int)MathF.Ceiling(frame - 0.01f) - 1, 0, row.Steps.Length - 1)] / row.Fastest, 1f) : null;

    // The frame a hand is fastest at between two times, and how fast: what a film's sheet stands at. Without hands: the hips.
    public static float Fastest(Motion motion, float from, float to)
    {
        var (at, most) = (from, -1f);
        foreach (var row in new[] { "left", "right" }.Where(s => motion.Joint(s + "hand") >= 0).Select(s => Of(motion, s)["wrist"]).DefaultIfEmpty(Of(motion)["hips"]))
            for (var f = 0; row != null && f < row.Going.Length; f++)
                if (f / motion.Course.Rate is var time && time >= from - 1e-4f && time <= to + 1e-4f && row.Going[f] > most) (at, most) = (time, row.Going[f]);
        return at;
    }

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
        foreach (var row in Rows.Concat(Extra))
        {
            var slow = 0.05f * Motion.Height;
            (row.Turns, row.Goes) = (Top(row.Turning, 30f), Top(row.Going, slow));
            (row.Peak, row.Fastest) = Top(row.Speed, row.Least);
        }

        CurveTop Top(float[] speed, float least)
        {
            from = begins;
            var at = Enumerable.Range(from, to - from + 1).MaxBy(f => speed[f]);
            // Hips that were fastest before that: from there up to their top.
            while (at == from && from > 0 && speed[from - 1] > speed[from]) at = --from;
            var most = speed[at];
            if (most < least) return new(-1f, most);
            // As long as it stays there: the middle of that.
            var (a, b) = (at, at);
            while (a > from && speed[a - 1] > 0.985f * most) a--;
            while (b < to && speed[b + 1] > 0.985f * most) b++;
            var peak = (a + b) * 0.5f;
            if (a != b || at == 0 || at == Count - 1) return new(peak, most);
            var (left, right) = (speed[at - 1], speed[at + 1]);
            if (left <= most && right <= most && left + right < 2f * most) peak += 0.5f * (left - right) / (left - 2f * most + right);
            return new(peak, most);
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

    // also: the joint's other angle; a corner is told of the one that has it.
    private ClipCurve Row(string name, string kind, float[] angle, Vector3[] goes, Vector3[] turns, float least, (string Kind, float[] Values)? also = null)
    {
        float[] Fast(Vector3[] its) => [.. Enumerable.Range(0, Count).Select(f => At(its, f).Length())];
        var body = name is "hips" or "chest" or "collar";
        var (turning, going) = (Fast(turns), Fast(goes));
        var row = new ClipCurve(name, kind, angle, body ? turning : going, body ? " deg/s" : " m/s", least) { Turning = turning, Going = going, Steps = [.. (body ? turns : goes).Select(s => s.Length())] };
        var (steps, slight) = name == "tip" ? (goes, 1.5f * least) : (turns, 90f);
        // A corner: the speed is another from one step to the next, and hardly changes just before and after.
        var most = steps.Max(s => s.Length());
        float Change(int f) => f < 1 || f >= steps.Length ? 0f : (steps[f] - steps[f - 1]).Length();
        row.Corners = [.. Enumerable.Range(1, Math.Max(steps.Length - 1, 0)).Where(f => Change(f) is var c && c > MathF.Max(0.4f * most, slight) && MathF.Max(Change(f - 1), Change(f + 1)) < 0.5f * c).Select(f => new CurveCorner(f, steps[f - 1].Length(), steps[f].Length(), Sides(f)))];
        return row;

        // What it does on both sides of a frame, by the angle that changes most there.
        string Sides(int f)
        {
            if (name == "tip") return FormattableString.Invariant($"{steps[f - 1].Length():0.0} m/s, then {steps[f].Length():0.0}");
            var all = new List<(string Kind, float Before, float After)> { Slopes(kind, angle) };
            if (also is { } other) all.Add(Slopes(other.Kind, other.Values));
            var (its, before, after) = all.MaxBy(a => MathF.Abs(a.After - a.Before));
            // Rolled about its own length: no angle has it.
            if (MathF.Abs(after - before) < 0.4f * (steps[f] - steps[f - 1]).Length()) return FormattableString.Invariant($"turning {steps[f - 1].Length():0} deg/s, then {steps[f].Length():0}");
            var (first, then) = (Goes(its, before), Goes(its, after));
            return first == "still" ? FormattableString.Invariant($"still, then {then} {MathF.Abs(after):0} deg/s") : then == "still" ? FormattableString.Invariant($"{first} {MathF.Abs(before):0} deg/s, then still")
                : FormattableString.Invariant($"{first} {MathF.Abs(before):0} deg/s, then {(first == then ? "" : then + " ")}{MathF.Abs(after):0}");

            (string, float, float) Slopes(string of, float[] a) => (of, (a[f] - a[f - 1]) * Fps, (a[f + 1] - a[f]) * Fps);
        }
    }

    // Which way an angle goes, in a word.
    private static string Goes(string kind, float slope)
    {
        if (MathF.Abs(slope) < 20f) return "still";
        var (more, less) = kind[..kind.IndexOfAny([' ', ','])] switch
        {
            "raised" or "lifted" => ("rising", "falling"),
            "across" => ("inward", "outward"),
            "ahead" => ("forward", "back"),
            "turned" or "leaning" => ("to his left", "to his right"),
            "bent" when kind.StartsWith("bent forward", StringComparison.Ordinal) => ("bowing", "straightening"),
            "bent" when kind.StartsWith("bent,", StringComparison.Ordinal) => ("bending", "straightening"),
            _ => ("up the curve", "down the curve"),
        };
        return slope > 0f ? more : less;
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

    public string Says => Say(Call);

    // call: how a frame is written, where it lies on another clip's axis.
    public string Say(Func<float, string> call)
    {
        var order = Order;
        if (order.Length == 0) return "no part of it moves fast enough to have a peak";
        static string Names(ClipCurve[] rows) => rows.Length == 1 ? rows[0].Name : string.Join(", ", rows[..^1].Select(r => r.Name)) + " and " + rows[^1].Name;
        var text = "fastest: " + string.Join(", ", order.Select(o => $"{Names(o)} {call(o[0].Peak)}"));
        if (order.MaxBy(o => o.Length) is { Length: > 2 } many) text += $"; {many.Length} of them in one frame";
        if (Rows.Where(r => !r.Moves).Select(r => r.Name).ToArray() is { Length: > 0 } still) text += $"; hardly moves: {string.Join(", ", still)}";
        return text;
    }

    // "at contact 15: wrist 3 %, tip 5 % of their fastest"; "": no such marker.
    public string Lands(Func<float, string> call) => Hit is { } hit && new[] { "wrist", "tip" }.Where(p => Left(p, hit.Frame) != null).Select(p => FormattableString.Invariant($"{p} {Left(p, hit.Frame) * 100f:0} %")).ToArray() is { Length: > 0 } left
        ? $"at {hit.Name} {call(hit.Frame)}: {string.Join(", ", left)} of {(left.Length > 1 ? "their" : "its")} fastest" : "";

    // "shoulder 12: falling 90 deg/s, then rising 1400", the sharpest first when they are too many.
    public string Bends(Func<float, string> call, int most = 8)
    {
        var all = Rows.Concat(Extra.Where(e => e.Name == "collar").Take(1)).SelectMany(r => r.Corners.Select(c => (r.Name, Corner: c, Sharp: MathF.Abs(c.After - c.Before) / MathF.Max(r.Name == "tip" ? r.Speed.Max() : r.Turning.Max(), 1e-3f)))).ToArray();
        return string.Join("; ", all.OrderByDescending(c => c.Sharp).Take(most).OrderBy(c => c.Corner.Frame).Select(c => $"{c.Name} {call(c.Corner.Frame)}: {c.Corner.Says}")) + (all.Length > most ? $"; {all.Length - most} more" : "");
    }
}
