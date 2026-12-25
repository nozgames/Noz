//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a person holds himself in a clip, in a few plain numbers: what one says of a motion ("too wide",
//  "squatting", "stooped", "stiff") as something that can be put beside another clip's. No limit is in
//  here: a number says nothing alone.
//

using System.Numerics;

namespace NoZ.Art;

// Length: grows with the body, so another body's is told at this one's size. Tells: less than this is
// no difference worth a word.
public sealed record Figure(string Name, float Value, string Unit, float Tells, string More, string Less, bool Length = false)
{
    public string Text(float value) => FormattableString.Invariant($"{(Unit == " m/s" ? MathF.Round(value, 1) : Unit == " s" ? MathF.Round(value, 2) : MathF.Round(value)) + 0f:0.##}{Unit}");
}

public sealed class Stance
{
    private const float Degrees = 180f / MathF.PI;

    public readonly List<Figure> Figures = [];
    public readonly List<int> Passing = [];             // frames where one foot passes the other

    public static Stance? Of(Motion motion, Vector3[] rest)
    {
        int J(string name) => motion.Joint(name);
        int hips = J("hips"), head = J("head"), chest = J("neck") >= 0 ? J("neck") : J("spine2");
        int[] thigh = [J("leftupleg"), J("rightupleg")], shin = [J("leftleg"), J("rightleg")], foot = [J("leftfoot"), J("rightfoot")];
        int[] arm = [J("leftarm"), J("rightarm")], elbow = [J("leftforearm"), J("rightforearm")], hand = [J("lefthand"), J("righthand")];
        if (new[] { hips, head, chest }.Concat(thigh).Concat(shin).Concat(foot).Concat(arm).Concat(elbow).Concat(hand).Any(j => j < 0)) return null;

        var stance = new Stance();
        var count = motion.Count > 1 && motion.Course.Loop ? motion.Count - 1 : motion.Count;       // a loop's end is its start
        float wide = 0, bend = 0, high = 0, lean = 0, ahead = 0, raised = 0, reach = 0, longest = 0;
        var turns = new float[count];
        var along = new float[count];
        for (var f = 0; f < count; f++)
        {
            var at = motion.At[f];
            Vector3 Side(int left, int right) => Motion.Flat(at[left] - at[right]) is var s && s.LengthSquared() > 1e-10f ? Vector3.Normalize(s) : Vector3.UnitX;
            var side = Side(thigh[0], thigh[1]);
            var front = Vector3.Cross(side, Vector3.UnitY);
            var feet = at[foot[0]] - at[foot[1]];
            wide += Vector3.Dot(feet, side);
            along[f] = Vector3.Dot(feet, front);
            longest = MathF.Max(longest, MathF.Abs(along[f]));
            var up = at[chest] - at[hips];
            lean += MathF.Atan2(Vector3.Dot(up, front), up.Y) * Degrees;
            ahead += Vector3.Dot(at[head] - at[hips], front);
            high += at[hips].Y - motion.Ground;
            for (var i = 0; i < 2; i++)
            {
                bend += Angle(at[shin[i]] - at[thigh[i]], at[foot[i]] - at[shin[i]]) * 0.5f;
                raised += Angle(at[elbow[i]] - at[arm[i]], -Vector3.UnitY) * 0.5f;
                reach += Vector3.Dot(at[hand[i]] - at[hips], i == 0 ? side : -side) * 0.5f;
            }
            var shoulders = Side(arm[0], arm[1]);
            turns[f] = MathF.Atan2(Vector3.Dot(shoulders, front), Vector3.Dot(shoulders, side)) * Degrees;
        }
        var h = motion.Height * 100f;
        void Add(string name, float value, string unit, float tells, string more, string less, bool length = false) => stance.Figures.Add(new Figure(name, value, unit, tells, more, less, length));
        Add("feet apart", wide / count * 100f, " cm", 0.03f * h, "the feet are wider apart", "the feet are closer together", true);
        if (longest > 0.08f * motion.Height) Add("step", longest * 100f, " cm", 0.05f * h, "the step is longer", "the step is shorter", true);
        Add("knees bent", bend / count, " deg", 6f, "the knees are bent more", "the legs are straighter");
        Add("hips high", high / count * 100f, " cm", 0.02f * h, "the hips are higher", "the hips are lower", true);
        Add("leans", lean / count, " deg", 4f, "leans further forward", "leans less forward");
        Add("head ahead", ahead / count * 100f, " cm", 0.03f * h, "the head is further out in front", "the head is further back", true);
        Add("arms raised", raised / count, " deg", 8f, "the arms are held further up", "the arms hang lower");
        Add("hands out", reach / count * 100f, " cm", 0.04f * h, "the hands are further from the body", "the hands are nearer the body", true);
        Add("chest turns", turns.Max() - turns.Min(), " deg", 6f, "the chest turns further against the hips", "the chest turns less against the hips");

        if (longest > 0.15f * motion.Height)
            for (var f = 1; f < count; f++)
                if (along[f - 1] < 0f != along[f] < 0f) stance.Passing.Add(MathF.Abs(along[f]) < MathF.Abs(along[f - 1]) ? f : f - 1);
        return stance;
    }

    private static float Angle(Vector3 a, Vector3 b) =>
        a.LengthSquared() < 1e-10f || b.LengthSquared() < 1e-10f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * Degrees;
}

// The numbers of a motion, alone and beside another's.
public static class MotionWords
{
    // What of it is a number: how he holds himself, how fast, how far a foot slides.
    public static List<Figure> Figures(Motion motion)
    {
        var figures = new List<Figure>(motion.Stance?.Figures ?? []);
        var speed = motion.Belt.Length() > 0f ? motion.Belt.Length() : motion.Travels ? Motion.Flat(motion.At[^1][motion.Hips] - motion.At[0][motion.Hips]).Length() / MathF.Max(motion.Course.Length, 1e-3f) : 0f;
        if (speed > 0f) figures.Add(new Figure("goes", speed, " m/s", 0.3f, "goes faster", "goes slower"));
        foreach (var track in motion.Course.Tracks.Where(t => t.Name != "hips"))
            figures.Add(new Figure(track.Name + " up to", track.Most, " m/s", MathF.Max(0.25f * track.Most, 0.4f), $"the {(track.Name[0] == 'L' ? "left" : "right")} hand is faster", $"the {(track.Name[0] == 'L' ? "left" : "right")} hand is slower"));
        if (motion.Feet.Any(f => f.Stands.Count > 0)) figures.Add(new Figure("a foot slides", motion.Feet.Max(f => f.Worst) * 100f, " cm", 1.5f, "a foot slides further", "the feet slide less", true));
        return figures;
    }

    // `feet apart 60 cm (27)`: the other's in brackets, at this one's size.
    public static string Line(Motion motion, Motion? beside)
    {
        var others = beside == null ? [] : Figures(beside);
        return string.Join(", ", Figures(motion).Select(f => $"{f.Name} {f.Text(f.Value)}{(others.Find(o => o.Name == f.Name) is { } o ? $" ({(f with { Unit = f.Unit == " m/s" ? " m/s" : "" }).Text(Sized(o, motion, beside!)).Replace(" m/s", "")})" : "")}"));
    }

    private static float Sized(Figure figure, Motion to, Motion from) => figure.Length ? figure.Value * to.Height / from.Height : figure.Value;

    // What is unlike the other's, the most telling first; "" for nothing.
    public static List<string> Unlike(Motion motion, Motion other)
    {
        var others = Figures(other);
        return [.. Figures(motion).Select(f => (Figure: f, Was: others.Find(o => o.Name == f.Name) is { } o ? Sized(o, motion, other) : (float?)null))
            .Where(p => p.Was is { } was && MathF.Abs(p.Figure.Value - was) >= p.Figure.Tells)
            .OrderByDescending(p => MathF.Abs(p.Figure.Value - p.Was!.Value) / p.Figure.Tells)
            .Select(p => $"{(p.Figure.Value > p.Was!.Value ? p.Figure.More : p.Figure.Less)}: {p.Figure.Text(p.Figure.Value)} against {p.Figure.Text(p.Was.Value)}")];
    }

    // What changed from one to the other as they play in step: the course, then the numbers, then where
    // a joint is farthest from what it was.
    public static List<string> Changes(Motion before, Motion after)
    {
        var lines = new List<string>();
        var (a, b) = (before.Course, after.Course);
        if (MathF.Abs(a.Length - b.Length) > 0.001f) lines.Add(FormattableString.Invariant($"{MathF.Abs(b.Length - a.Length):0.00} s {(b.Length > a.Length ? "longer" : "shorter")}: {b.Length:0.00} s against {a.Length:0.00}"));
        if (a.Loop != b.Loop) lines.Add(b.Loop ? "it loops now" : "it no longer loops");
        foreach (var (time, name) in b.Marks)
        {
            var was = a.Marks.Where(m => m.Name == name).Select(m => (float?)m.Time).FirstOrDefault();
            if (was == null) lines.Add(FormattableString.Invariant($"`{name}` at {time:0.00} s is new"));
            else if (MathF.Abs(was.Value - time) > 0.001f) lines.Add(FormattableString.Invariant($"`{name}` at {time:0.00} s instead of {was:0.00}"));
        }
        foreach (var (_, name) in a.Marks.Where(m => b.Marks.All(n => n.Name != m.Name))) lines.Add($"`{name}` is gone");
        lines.AddRange(Unlike(after, before));
        foreach (var (was, now) in before.Feet.Join(after.Feet, f => f.Name, f => f.Name, (f, g) => (f, g)))
            if (was.Stands.Count != now.Stands.Count) lines.Add($"the {now.Name.Replace("L foot", "left foot").Replace("R foot", "right foot")} stands {now.Stands.Count} times instead of {was.Stands.Count}");

        // In step, against the hips: where they stand is told above.
        var names = after.Take.Mesh.JointNames;
        var pairs = Enumerable.Range(0, names.Length).Select(j => (Now: j, Was: Array.IndexOf(before.Take.Mesh.JointNames, names[j]))).Where(p => p.Was >= 0).ToArray();
        var size = after.Height / before.Height;
        var far = new Dictionary<int, (float Way, float Time)>();
        int hipsNow = after.Hips, hipsWas = before.Hips;
        for (var f = 0; f < after.Count; f++)
        {
            var time = f * after.Step;
            var g = Math.Clamp((int)MathF.Round(Moments.InStep(b, a, time) / before.Step), 0, before.Count - 1);
            foreach (var (now, was) in pairs)
            {
                var way = Vector3.Distance(after.At[f][now] - Motion.Flat(after.At[f][hipsNow]), (before.At[g][was] - Motion.Flat(before.At[g][hipsWas])) * size);
                if (way > far.GetValueOrDefault(now).Way) far[now] = (way, time);
            }
        }
        var worst = far.Where(p => p.Value.Way > 0.002f * after.Height).OrderByDescending(p => p.Value.Way).ToArray();
        if (worst.Length > 0)
        {
            static string Short(string name) => name[(name.LastIndexOf(':') + 1)..];
            // Not a hand and all its fingers: what carries the most of it along.
            var told = new List<int>();
            var parents = after.Take.Mesh.Parents;
            foreach (var (furthest, value) in worst)
            {
                var joint = furthest;
                while (parents[joint] is >= 0 and var parent && far.GetValueOrDefault(parent).Way > 0.6f * value.Way) joint = parent;
                if (told.Count < 3 && told.All(t => Vector3.Distance(after.At[0][t], after.At[0][joint]) > 0.12f * after.Height)) told.Add(joint);
            }
            lines.Add("furthest from where they were: " + string.Join(", ", told.Select(j => FormattableString.Invariant($"{Short(names[j])} {far[j].Way * 100f:0.#} cm at {b.Call(far[j].Time)}"))));
        }
        return lines;
    }
}
