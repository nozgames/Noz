//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What makes a sound clip look lifeless. Told as advice and never as broken: a machine stops dead, a
//  guard stands still. Each is a number that recorded motion keeps away from; the limits and the ranges told
//  beside them are those of 161 clips of people recorded (standing, running, jumping, hits, dances), held against
//  46 typed as a few poses with one easing between them. In brackets how many of each are past it, of those
//  that can be measured:
//
//      still     the whole body keeps quite still, in that share of the frames        (typed 32 of 46, recorded 1 of 161)
//      stops     each joint goes from pose to pose and rests in between: of its time  (28 of 37, 3 of 155)
//      together  of the joints that move, how many come to rest in the same frame     (24 of 32, 0 of 153)
//      beat      its moves all take equally long: their spread, of their mean         (10 of 38, 0 of 155)
//      alike     both hands do the same at the same time: apart, of how far they go   (7 of 30, 1 of 135)
//      windup    the fastest move of a hand starts without going the other way first  (13 of 25, 0 of 104)
//      settle    ... and stops dead where it ends                                     (5 of 26, 0 of 96)
//      hit       a hand struck and is nearly still where it lands: of its fastest just before    (a blow of a game's lands at 70 % or more)
//      clock     the body turns further than half round at one speed                  (recorded 0 of 161; of two takes
//                of one jump, turned evenly by code and turned as its body curls, the first)
//
//  One or more of them: 43 of 49 typed ones, 4 of 161 recorded ones (a calm shift of weight, both arms thrown up, a duck,
//  one who hangs his head). What did not tell them apart is not here: how soon a move is fastest, how long it takes to slow down.
//  A still or even motion can be meant so: what approved clips of its kind do as well is told as theirs, in a line,
//  and what art.cfg says is meant (`[motion robot:*] dull = still, stops`) as that. A turn the game's code adds is in no clip, only in a take (`zebra:moment:flip`).
//

using System.Numerics;

namespace NoZ.Art;

// Value: past Limit is told, downward where Less. Step: the clip step that mends it.
public sealed record Dull(string Kind, string What, string People, float Value, float Limit, bool Less, float From, float To, string Step)
{
    public bool Told => Past(Limit);
    public float Off => Less ? MathF.Min(Limit / MathF.Max(Value, 0.01f * Limit), 9f) : Value / Limit;      // how far past it, 1: at it
    // One of those does it as well, or a little less.
    public bool As(IEnumerable<Dull> others) => others.Any(o => o.Kind == Kind && !Past(Less ? o.Value * 0.9f - 0.01f : o.Value * 1.1f + 0.01f));
    private bool Past(float limit) => Less ? Value < limit : Value > limit;
    public string Figure => FormattableString.Invariant($"{(Kind == "clock" ? Value * 360f : Kind is "fall" or "crouch" or "statue" ? Value : Kind == "order" ? Value * 1000f : Value * 100f):0.##} {(Kind == "clock" ? "deg" : Kind is "fall" or "crouch" ? "x" : Kind == "statue" ? "s" : Kind == "order" ? "ms" : "%")}");
    // Named only when `clip` has it.
    public string Mend => Step.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(ClipWork.About, $@"\b{Step.Split(' ')[0]}\b") ? Step : "";
}

public static partial class ClipFaults
{
    private const float Quiet = 3f, QuietHips = 0.02f;              // at rest: degrees a second, of the height a second
    private const float Moved = 10f;                                // degrees of a joint that moves, and of a move
    private const float Quick = 1.5f;                               // a move with a wind-up: of the height a second
    private const float Lands = 0.3f, Ahead = 0.5f;                // a blow: so much of its speed it has to have left, and the seconds before it that are its own

    private static readonly (string Name, int Carrier)[] Links =
    [
        ("hips", -1), ("spine", 0), ("spine1", 1), ("spine2", 2), ("neck", 3), ("head", 4),
        ("leftshoulder", 3), ("leftarm", 6), ("leftforearm", 7), ("lefthand", 8), ("rightshoulder", 3), ("rightarm", 10), ("rightforearm", 11), ("righthand", 12),
        ("leftupleg", 0), ("leftleg", 14), ("leftfoot", 15), ("rightupleg", 0), ("rightleg", 17), ("rightfoot", 18),
    ];
    private const int LeftArm = 7, LeftHand = 9, RightArm = 11, RightHand = 13, LeftFoot = 16, RightFoot = 19, Chest = 3;

    public static string[] Meant(Game game, Motion motion)
    {
        var kinds = (Said(game, motion, "dull") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return kinds.FirstOrDefault(k => !DullKinds.Contains(k)) is { } none ? throw new ArtException($"art.cfg [motion] dull: `{none}` is none of {string.Join(", ", DullKinds)}") : kinds;
    }

    private static readonly string[] DullKinds = ["still", "stops", "together", "beat", "alike", "windup", "settle", "hit", "clock", "fall", "arc", "about", "over", "landing", "support", "thrust", "hips", "crouch", "statue", "beside", "order"];

    // Its bones are those of a person: only then the measures of what is lifeless mean anything.
    public static bool IsPerson(Motion motion) => new[] { 0, LeftArm, LeftHand, RightArm, RightHand }.All(k => motion.Joint(Links[k].Name) >= 0);

    // Every measure this clip has, told or not; null: its bones are no person's and it has no feet. What has feet and another
    // skeleton falls and is held up as any body is, and only that is measured.
    public static List<Dull>? Dulls(Game game, Motion motion) => Dulls(game, motion, out _);

    public static List<Dull>? Dulls(Game game, Motion motion, out (float From, float To)? unseen)
    {
        unseen = null;
        var joints = Links.Select(p => motion.Joint(p.Name)).ToArray();
        var found = new List<Dull>();
        if (!IsPerson(motion))
        {
            if (motion.Feet.Length < 2) return null;
            Weights(game, motion, found, out unseen);
            Forces(game, motion, found);
            return found;
        }
        // At 30 frames a second, whatever it is baked at: in the same frame is so long.
        var stride = Math.Max((int)MathF.Round(1f / (30f * motion.Step)), 1);
        var step = stride * motion.Step;
        var frames = Enumerable.Range(0, (motion.Count - 1) / stride + 1).Select(i => i * stride).ToArray();
        var steps = frames.Length - 1;
        if (steps < 8) return found;
        // Each against the nearest that carries it and is there.
        int Carrier(int k)
        {
            for (k = Links[k].Carrier; k >= 0 && joints[k] < 0;) k = Links[k].Carrier;
            return k;
        }
        var turns = new Quaternion[joints.Length][];
        var speeds = new float[joints.Length][];
        for (var k = 0; k < joints.Length; k++)
        {
            if (joints[k] < 0) continue;
            var on = Carrier(k);
            turns[k] = [.. frames.Select(f => on < 0 ? motion.Turned(f, joints[k]) : Quaternion.Conjugate(motion.Turned(f, joints[on])) * motion.Turned(f, joints[k]))];
            speeds[k] = [.. Enumerable.Range(0, steps).Select(i => Between(turns[k][i], turns[k][i + 1]) / step)];
        }
        // Feet are held on the ground and shoulders go with the arms: they come to rest when others do.
        var body = Enumerable.Range(0, joints.Length).Where(k => joints[k] >= 0 && k is not (LeftFoot or RightFoot or LeftArm - 1 or RightArm - 1)).ToArray();
        var moving = body.Where(k => Range(turns[k]) > Moved).ToArray();
        float Time(int i) => MathF.Min(i, steps) * step;
        string Call(int i) => motion.Course.Call(Time(i));
        string Called(int k) => Joint(motion, joints[k]);
        Vector3 At(int i, int k) => motion.At[frames[i]][joints[k]];

        bool Quite(int i) => body.All(k => speeds[k][i] < Quiet) && Vector3.Distance(At(i, 0), At(i + 1, 0)) < QuietHips * motion.Height * step;
        // `follow` takes the force out of a blow: he stops before it lands.
        var follow = Blows(game, motion).Length > 0 ? "" : "follow";
        var still = Runs(steps, Quite).Select(r => (r.From, To: r.To + 1)).OrderByDescending(r => r.To - r.From).FirstOrDefault();
        var held = Enumerable.Range(0, steps).Count(Quite) / (float)steps;
        found.Add(new Dull("still", FormattableString.Invariant($"the whole body keeps quite still, here for {(still.To - still.From) * step:0.0} s, in {held * 100f:0} % of its frames"), "recorded ones breathe and sway: 0 to 5 %", held, 0.08f, false, Time(still.From), Time(still.To), $"breathe {Call(still.From)}..{Call(still.To)}"));
        if (moving.Length > 3) Moves();
        Hands();
        Struck();
        Turning();
        Orders(game, motion, found);
        Weights(game, motion, found, out unseen);
        Forces(game, motion, found);
        return found;

        void Moves()
        {
            var rests = moving.Select(k => speeds[k].Count(s => s < Quiet) / (float)steps).ToArray();
            // Calm ones creep slower than that: a body that stands and shifts its weight.
            var hand = MathF.Max(Fastest(LeftHand).Speed, Fastest(RightHand).Speed);
            if (hand > 0.5f)
            {
                var resting = Enumerable.Range(0, steps).Select(i => moving.Count(k => speeds[k][i] < Quiet)).ToArray();
                var run = Runs(steps, i => resting[i] * 2 >= moving.Length).OrderByDescending(r => r.To - r.From).FirstOrDefault();
                found.Add(new Dull("stops", FormattableString.Invariant($"its joints go from pose to pose and rest in between, {rests.Average() * 100f:0} % of the time, {Called(moving[Array.IndexOf(rests, rests.Max())])} {rests.Max() * 100f:0} %"), "recorded ones 0 to 16 %",
                    rests.Average(), 0.25f, false, Time(run.From), Time(run.To + 1), follow));
            }

            var (stops, lengths) = (new List<int>[moving.Length], new List<float>());
            for (var m = 0; m < moving.Length; m++)
            {
                var (own, lows) = (speeds[moving[m]], Lows(speeds[moving[m]]));
                stops[m] = lows.Count > 2 ? lows[1..^1] : [];
                foreach (var (from, to) in lows.Zip(lows.Skip(1)))
                    if (to - from >= 4 && own.AsSpan(from, to - from + 1).ToArray().Sum() * step >= Moved) lengths.Add((to - from + 1) * step);
            }
            // The last frame of a clip is a stop that all of them share: it doesn't count, nor does the first.
            if (stops.Sum(s => s.Count) is >= 4 and var all)
            {
                var share = Enumerable.Range(0, moving.Length).Sum(m => stops[m].Sum(i => Enumerable.Range(0, moving.Length).Count(o => o != m && stops[o].Exists(j => Math.Abs(i - j) <= 1)) / (moving.Length - 1f))) / all;
                var (most, which) = Enumerable.Range(0, steps).Select(i => (Frame: i, Which: Enumerable.Range(0, moving.Length).Where(m => stops[m].Exists(j => Math.Abs(i - j) <= 1)).ToArray())).MaxBy(s => s.Which.Length);
                found.Add(new Dull("together", FormattableString.Invariant($"its joints come to rest in the same frame, {share * 100f:0} % of those that move; here {which.Length}: {Look.Few([.. which.Select(m => Called(moving[m]))], 4)}"), "recorded ones 10 to 45 %",
                    share, 0.5f, false, Time(most), Time(most), follow));
            }
            if (lengths.Count >= 4)
            {
                var (mean, spread) = Spread(lengths);
                var peak = Enumerable.Range(0, steps).MaxBy(i => moving.Sum(k => speeds[k][i]));
                found.Add(new Dull("beat", FormattableString.Invariant($"its moves all take equally long, {mean:0.00} s and {spread * 100f:0} % more or less"), "recorded ones 33 to 77 %", spread, 0.2f, true, Time(peak), Time(peak), $"sharpen {Call(peak)}"));
            }
        }

        // The fastest a hand goes against the hips.
        (float Speed, int Frame) Fastest(int hand) => Enumerable.Range(0, steps).Select(i => (Vector3.Distance(At(i, hand) - At(i, 0), At(i + 1, hand) - At(i + 1, 0)) / (step * motion.Height), i)).Max();

        void Hands()
        {
            // From the shoulder, as the chest sees it; the right one as in a mirror.
            Vector3 Seen(int i, Vector3 way) => Vector3.Transform(way, Quaternion.Conjugate(motion.Turned(frames[i], joints[joints[Chest] >= 0 ? Chest : 0])));
            var across = Vector3.Zero;
            for (var i = 0; i <= steps; i++) across += Seen(i, At(i, LeftArm) - At(i, RightArm));
            if (across.LengthSquared() < 1e-10f) return;
            across = Vector3.Normalize(across);
            var left = Enumerable.Range(0, steps + 1).Select(i => Seen(i, At(i, LeftHand) - At(i, LeftArm))).ToArray();
            var right = Enumerable.Range(0, steps + 1).Select(i => Vector3.Reflect(Seen(i, At(i, RightHand) - At(i, RightArm)), across)).ToArray();
            var (a, b) = (Middle(left), Middle(right));
            var (goes, comes) = (Far(i => left[i] - a), Far(i => right[i] - b));
            float Far(Func<int, Vector3> way) => MathF.Sqrt(Enumerable.Range(0, steps + 1).Average(i => way(i).LengthSquared()));
            if (MathF.Min(goes, comes) > 0.03f * motion.Height)
            {
                var apart = Far(i => left[i] - a - right[i] + b) / ((goes + comes) * 0.5f);
                found.Add(new Dull("alike", FormattableString.Invariant($"both hands do the same at the same time, {apart * 100f:0} % apart of how far they go"), "recorded ones 34 % or more", apart, 0.15f, true, 0f, Time(steps), "uneven"));
            }

            var (l, r) = (Fastest(LeftHand), Fastest(RightHand));
            var (hand, fast) = l.Speed >= r.Speed ? (LeftHand, l) : (RightHand, r);
            if (fast.Speed < Quick) return;
            var way = Vector3.Normalize(At(fast.Frame + 1, hand) - At(fast.Frame + 1, 0) - At(fast.Frame, hand) + At(fast.Frame, 0));
            var along = Enumerable.Range(0, steps + 1).Select(i => Vector3.Dot(At(i, hand) - At(i, 0), way)).ToArray();
            var (from, to) = (fast.Frame, fast.Frame + 1);
            while (from > 0 && along[from - 1] < along[from]) from--;
            while (to < steps && along[to + 1] > along[to]) to++;
            var (move, near) = (along[to] - along[from], (int)MathF.Round(0.6f / step));
            var name = $"the {(hand == LeftHand ? "left" : "right")} hand's fastest move ({MathF.Round(fast.Speed * motion.Height, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)} m/s)";
            if (from * step > 0.1f)
            {
                var back = (along[Math.Max(from - near, 0)..(from + 1)].Max() - along[from]) / move;
                found.Add(new Dull("windup", FormattableString.Invariant($"{name} starts without a wind-up: {back * 100f:0} % of it the other way before"), "recorded ones 4 to 137 %", back, 0.01f, true, Time(from), Time(fast.Frame), $"windup arm_{(hand == LeftHand ? "l" : "r")} {Call(fast.Frame)}"));
            }
            if ((steps - to) * step > 0.15f)
            {
                var back = (along[to] - along[to..Math.Min(to + near + 1, steps + 1)].Min()) / move;
                found.Add(new Dull("settle", FormattableString.Invariant($"{name} stops dead where it ends: {back * 100f:0} % of it back after"), "recorded ones 8 to 119 %", back, 0.01f, true, Time(fast.Frame), Time(to), $"settle arm_{(hand == LeftHand ? "l" : "r")} {Call(fast.Frame)}"));
            }
        }

        // Where he hits something. A kick is a foot's, and one who is hit had no fast hand before.
        void Struck()
        {
            float Speed(int k, int i) => joints[k] < 0 ? 0f : Vector3.Distance(At(i, k) - At(i, 0), At(i + 1, k) - At(i + 1, 0)) / (step * motion.Height);
            foreach (var (name, frame) in Blows(game, motion))
            {
                var at = frame / motion.Take.File.Fps / step;
                // The steps that end there, or have it in them.
                var last = Math.Min((int)MathF.Ceiling(at - 0.01f), steps) - 1;
                var first = Math.Max((int)MathF.Floor(at - 1f + 0.01f), 0);
                if (last < first) continue;
                var (fast, i, k) = new[] { LeftHand, RightHand, LeftFoot, RightFoot }.SelectMany(k => Enumerable.Range(Math.Max(last - (int)MathF.Round(Ahead / step), 0), Math.Min(last + 1, (int)MathF.Round(Ahead / step) + 1)).Select(i => (Speed(k, i), i, k))).Max();
                if (k is LeftFoot or RightFoot || fast < Quick) continue;
                var left = Enumerable.Range(first, last - first + 1).Max(i => Speed(k, i)) / fast;
                found.Add(new Dull("hit", FormattableString.Invariant($"the {(k == LeftHand ? "left" : "right")} hand is nearly still where it hits, frame {motion.Course.Call(MathF.Min(at, steps) * step)}{(name.Length > 0 ? $", marker {name}" : "")}: {left * 100f:0} % of its speed is left, it was fastest at frame {Call(i + 1)} ({fast * motion.Height:0.0} m/s). The blow belongs there, or `pose at .. hit` has him land at full speed (guide poses)"),
                    "a blow lands at its fastest, or nearly", left, Lands, true, Time(i + 1), MathF.Min(at, steps) * step, ""));
            }
        }

        void Turning()
        {
            var ways = Enumerable.Range(0, steps).Select(i =>
            {
                var d = turns[0][i + 1] * Quaternion.Conjugate(turns[0][i]);
                var axis = new Vector3(d.X, d.Y, d.Z) * (d.W < 0f ? -1f : 1f);
                return axis.LengthSquared() < 1e-12f ? Vector3.Zero : Vector3.Normalize(axis) * speeds[0][i];
            }).ToArray();
            // The furthest he turns about one axis with no frame much faster than another.
            var (far, from, to) = (0f, 0, 0);
            for (var i = 0; i < steps; i++)
            {
                if (speeds[0][i] < 90f) continue;
                var (axis, slowest, fastest, sum) = (Vector3.Normalize(ways[i]), float.MaxValue, 0f, 0f);
                for (var end = i; end < steps && speeds[0][end] > 90f && Vector3.Dot(ways[end], axis) > 0.8f * speeds[0][end]; end++)
                {
                    (slowest, fastest) = (MathF.Min(slowest, speeds[0][end]), MathF.Max(fastest, speeds[0][end]));
                    if (fastest > 1.15f * slowest) break;
                    sum += speeds[0][end] * step;
                    if (end - i >= 3 && sum > far) (far, from, to) = (sum, i, end + 1);
                }
            }
            if (far > 90f) found.Add(new Dull("clock", FormattableString.Invariant($"the body turns {far:0} degrees as evenly as a clock, {far / ((to - from) * step):0} a second"), "recorded ones up to 183 degrees at one speed", far / 360f, 200f / 360f, false, Time(from), Time(to), $"sharpen hips {Call((from + to) / 2)}"));
        }
    }

    private static (float Mean, float Spread) Spread(IReadOnlyCollection<float> of)
    {
        var mean = of.Average();
        return (mean, MathF.Sqrt(of.Average(v => (v - mean) * (v - mean))) / mean);
    }

    private static Vector3 Middle(Vector3[] of) => of.Aggregate(Vector3.Zero, (a, b) => a + b) / of.Length;

    // How far a joint turns between any two of its poses, nearly: from the one furthest from the first.
    private static float Range(Quaternion[] turns) => turns.MaxBy(t => Between(turns[0], t)) is var far ? turns.Max(t => Between(far, t)) : 0f;

    // Where a joint comes to rest or nearly, between two moves: its speed down to a third and up again threefold. With both ends.
    private static List<int> Lows(float[] speeds)
    {
        const float Least = 25f;                                    // degrees a second of a move
        var lows = new List<int> { 0 };
        var (rising, most, low) = (true, speeds[0], 0);
        for (var i = 1; i < speeds.Length; i++)
        {
            if (rising)
            {
                most = MathF.Max(most, speeds[i]);
                if (speeds[i] < 0.35f * most && most > Least) (rising, low) = (false, i);
            }
            else if (speeds[i] <= speeds[low]) low = i;
            else if (speeds[i] > MathF.Max(3f * speeds[low], 0.5f * Least))
            {
                lows.Add(low);
                (rising, most) = (true, speeds[i]);
            }
        }
        lows.Add(rising ? speeds.Length - 1 : low);
        return lows;
    }
}
