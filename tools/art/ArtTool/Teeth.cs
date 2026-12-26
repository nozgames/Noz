//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A border or an open rim that ran straight and goes in teeth where the limb bends, since an edit of its weights: its points hang unlike each
//  other along one ring, so every second one stays behind; or in waves, where several beside each other do. The skin past its limits can get less by the same edit, so the sum says "better".
//  Told of a change alone: bodies that everybody likes have borders that no number tells from these, but none that became so at a step.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Moved: it lay elsewhere at rest, a sleeve made wider: how that folds is its form's, and less of it is told.
public sealed record Ragged(string One, string Other, int Teeth, int Were, float Far, float Frame, Vector3 At, int[] Vertices, int[] Points, bool Wavy = false, bool Moved = false)
{
    public string Goes => Wavy ? "waves" : "teeth";
}

public static class Teeth
{
    private const float Far = 0.0028f;                  // of the height, 5 mm: so far a point stands out of its line more than at rest
    private const int Few = 2;                          // of them on one border: one alone is a point off its line
    private const int Swings = 3, Widest = 4;           // to one side and the other: twice is a bend and its way back; points to each side of one that a wave is looked at over
    private const float Beside = 0.03f;                 // of the height: the older one's border is the same where it runs so near

    // Points: places of the skin, in their order. Vertices: of the file.
    private sealed record Border(string One, string Other, int[] Points, int[] Vertices, Vector3 Middle);

    public static List<Ragged> New(Studio studio, Model before, Model after)
    {
        if (!before.Rigged || !after.Rigged || before.Skeleton.Vertices.Length == 0 || after.Skeleton.Vertices.Length == 0) return [];
        if (TestPoses.Of(studio.Game, after) is not { } take || TestPoses.Of(studio.Game, before) is not { } took) return [];
        var (skin, old) = (Skin.Of(after.Skeleton), Skin.Of(before.Skeleton));
        var (its, were) = (Borders(after, skin, true), Borders(before, old, true));
        // Only those that hang otherwise than before, or are new.
        var hung = were.SelectMany(b => b.Points).Distinct().GroupBy(p => Key(old.Rest[p])).ToDictionary(g => g.Key, g => Hangs(before, old, g.First()));
        its.RemoveAll(b => b.Points.All(p => hung.TryGetValue(Key(skin.Rest[p]), out var was) && was == Hangs(after, skin, p)));
        if (its.Count == 0) return [];
        var (now, then) = (Worst(skin, take, its), Worst(old, took, were));
        var found = new List<Ragged>();
        for (var i = 0; i < its.Count; i++)
        {
            var same = Enumerable.Range(0, were.Count).Where(o => were[o].One == its[i].One && were[o].Other == its[i].Other && Vector3.Distance(were[o].Middle, its[i].Middle) < Beside * skin.Height).ToArray();
            foreach (var wavy in new[] { false, true })
            {
                var (count, far, frame, at) = wavy ? now[i].Waves : now[i].Teeth;
                var had = same.Select(o => (wavy ? then[o].Waves : then[o].Teeth).Count).DefaultIfEmpty(0).Max();
                if (count < Math.Max(had * 2, wavy ? Swings : Few)) continue;
                found.Add(new Ragged(its[i].One, its[i].Other, count, had, far, frame, at, its[i].Vertices, its[i].Points, wavy, !Array.TrueForAll(its[i].Points, p => hung.ContainsKey(Key(skin.Rest[p])))));
                break;
            }
        }
        return [.. found.OrderByDescending(r => r.Teeth * r.Far)];
    }

    private const float Lies = 0.035f;                  // of the height, 6 cm: the skin round a tooth
    private const float LeastPixels = 6f, LeastPlain = 12f; // a tooth on the game's screen; between two planes of one colour only their light parts them
    private const float OneTone = 0.06f, Lit = 25f;     // degrees: from here on the light parts two of one colour as well as two colours would
    private const int Row = 4;                          // so many beside each other are a saw, which one sees at two thirds of the size
    private const float InRow = 0.67f;
    private const int Sought = 3;                       // of those one sees, the largest: for these a step is sought

    // The skin along the border beside its worst tooth, as the game's camera sees it.
    public static Sighted See(Studio studio, Model model, Ragged r, IReadOnlyList<MeshBacks.Sight> sights)
    {
        if (TestPoses.Of(studio.Game, model) is not { } take) return default;
        var skin = Skin.Of(model.Skeleton);
        var its = r.Points.Where(p => Vector3.Distance(skin.Rest[p], r.At) < Lies * skin.Height).ToHashSet();
        return Sighted.Of(model, take, r.Frame, Enumerable.Range(0, skin.Count).Where(t => its.Contains(skin.Corners[t * 3]) || its.Contains(skin.Corners[t * 3 + 1]) || its.Contains(skin.Corners[t * 3 + 2])), sights);
    }

    // Whether one sees that it is no line.
    private static bool Shows(Ragged r, Sighted seen, bool plain) => seen.Open >= Sighted.Hidden && (seen.Scale <= 0f || seen.Pixels(r.Far) >= (plain ? LeastPlain : LeastPixels) * (r.Teeth >= Row && !r.Moved ? InRow : 1f));

    // Between two planes of one colour that look nearly the same way there: their light hardly parts them.
    private static bool Plain(Studio studio, Model model, Ragged r) => OneColour(model, r) && (r.Moved || Parted(studio, model, r) < Lit);

    // Degrees between the two in that pose, near its worst place.
    private static float Parted(Studio studio, Model model, Ragged r)
    {
        if (TestPoses.Of(studio.Game, model) is not { } take || model.Pose(take, r.Frame / take.Fps)[0] is not { Faces: { } of } surface) return 0f;
        var (mesh, at, reach) = (model.Whole.Mesh, r.At, 0.12f * Skin.Of(model.Skeleton).Height);
        var near = mesh.Faces.Select(f => f.Plane == r.One && Vector3.Distance(Choice.Middle(mesh, f), at) < reach ? 1 : f.Plane == r.Other && Vector3.Distance(Choice.Middle(mesh, f), at) < reach ? 2 : 0).ToArray();
        var ways = new Vector3[3];
        for (var t = 0; t < of.Length; t++)
        {
            if ((uint)of[t] >= (uint)near.Length || near[of[t]] is var side && side == 0) continue;
            Vector3 At(int e) => surface.Vertices.AsSpan()[(int)surface.Indices[t * 3 + e]].Position;
            ways[side] += Vector3.Cross(At(1) - At(0), At(2) - At(0));
        }
        return ways[1].LengthSquared() < 1e-16f || ways[2].LengthSquared() < 1e-16f ? 0f : Leaks.Angle(Vector3.Normalize(ways[1]), Vector3.Normalize(ways[2]));
    }

    private static bool OneColour(Model model, Ragged r)
    {
        (string Gradient, float Tone)? Of(string plane) => model.Whole.Mesh.Faces.Where(f => f.Plane == plane).ToArray() is { Length: > 0 } its ? (its.GroupBy(f => f.Gradient).MaxBy(g => g.Count())!.Key, its.Average(f => f.CornerTones is { Length: > 0 } tones ? tones.Average() : f.Tone)) : null;
        return Of(r.One) is { } one && Of(r.Other) is { } other && one.Gradient == other.Gradient && MathF.Abs(one.Tone - other.Tone) < OneTone;
    }

    // The same on the other side of the body.
    private static bool Twins(Ragged one, Ragged other, float height) => one.At.X * other.At.X < 0f && Vector3.Distance(one.At, other.At with { X = -other.At.X }) < 0.015f * height && MathF.Abs(one.Far - other.Far) < 0.3f * MathF.Max(one.Far, other.Far);

    // How much of the picture they spoil, m2: each tooth as wide as it is long, of those that one sees.
    public static float Spoil(Studio studio, Model before, Model after, IReadOnlyList<MeshBacks.Sight> sights) => New(studio, before, after).Sum(r => Shows(r, See(studio, after, r, sights), Plain(studio, after, r)) ? r.Teeth * r.Far * r.Far : 0f);

    // Those that one sees, the largest first, in words: for `try=`.
    public static List<string> Seen(Studio studio, Model before, Model after, IReadOnlyList<MeshBacks.Sight> sights) =>
        [.. New(studio, before, after).Where(r => Shows(r, See(studio, after, r, sights), Plain(studio, after, r))).Select(r => FormattableString.Invariant($"the border {r.One}/{r.Other} goes in {r.Goes}: up to {r.Far * 1000f:0} mm out of its line in `{TestPoses.Name(studio.Game, after, r.Frame)}` (clip=poses frame={r.Frame:0}); near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.1"))];

    // In lines, for an edit and for `rig since=`. "": none. Those that one sees begin with "! ", the largest first, each with the step that mends it or
    // together where none does; the others are one line that says how each is named (again: that call; all: they are named).
    public static string Said(Studio studio, Model before, Model after, IReadOnlyList<MeshBacks.Sight> sights, string again, bool all = false)
    {
        var found = New(studio, before, after);
        if (found.Count == 0) return "";
        var seen = Together.Of(found.Count, i => See(studio, after, found[i], sights));
        var plain = found.Select(r => Plain(studio, after, r)).ToArray();
        var order = Enumerable.Range(0, found.Count).OrderByDescending(i => (seen[i].Scale > 0f ? seen[i].Pixels(found[i].Far) : found[i].Far) * (plain[i] ? 0.5f : 1f)).ToArray();
        var height = Skin.Of(after.Skeleton).Height;
        // Both sides are one, unless each is asked for.
        List<int> told = [.. order.Where(i => Shows(found[i], seen[i], plain[i]))], hidden = [.. order.Except(told)];
        var both = new HashSet<int>();
        if (!all)
            foreach (var its in new[] { told, hidden })
                for (var n = 0; n < its.Count; n++)
                    if (told.Concat(hidden).FirstOrDefault(o => o != its[n] && !both.Contains(o) && Twins(found[its[n]], found[o], height), -1) is >= 0 and var twin) { both.Add(its[n]); if (its.IndexOf(twin) is var at and >= 0 && at < n) n--; told.Remove(twin); hidden.Remove(twin); }
        var reach = Round * height;
        // Tried on a copy: teeth can be folds of a wide cloth as well, which no shares take away.
        string[] ways = ["even=on both=on", "smooth=5 both=on"];
        var made = Together.Of(Math.Min(told.Count, Sought) * ways.Length, n =>
        {
            var r = found[told[n / ways.Length]];
            var call = FormattableString.Invariant($"edit {after.Name} do=\"weights points near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.1 {ways[n % ways.Length]}\"");
            if (Tried.Made(studio, after, call) is not { } copy) return "";
            var then = New(studio, before, copy);
            return then.Count < found.Count && !then.Exists(t => t.One == r.One && t.Other == r.Other && Vector3.Distance(t.At, r.At) < Beside * height)
                && Tried.Holds(studio, after, copy, r.At, reach, Tried.Past(studio, after, r.At, reach)) ? call : "";
        });
        string Step(int n) => n < Sought ? made.Skip(n * ways.Length).Take(ways.Length).FirstOrDefault(m => m.Length > 0) ?? "" : "";
        string Size(int i) => FormattableString.Invariant($"{found[i].Far * 1000f:0} mm{(seen[i].Scale > 0f ? $", {seen[i].Pixels(found[i].Far):0} px" : "")}{(both.Contains(i) ? " on both sides" : "")}");
        string At(int i) => FormattableString.Invariant($"near:{found[i].At.X:0.###},{found[i].At.Y:0.###},{found[i].At.Z:0.###},0.1");
        string Pose(int i) => $"`{TestPoses.Name(studio.Game, after, found[i].Frame)}`";
        string Whole(int i) => FormattableString.Invariant($"the border {found[i].One}/{found[i].Other} goes in {found[i].Goes} since: {(found[i].Wavy ? $"{found[i].Teeth} times it swings to one side and the other, up to" : $"{found[i].Teeth} of its points stand up to")} {found[i].Far * 1000f:0} mm out of its line in {Pose(i)} (clip=poses frame={found[i].Frame:0}), {(found[i].Were == 0 ? "none" : found[i].Were)} before{(seen[i].Scale > 0f ? $"; {seen[i].Pixels(found[i].Far):0} px on the game's screen" : "")}{(both.Contains(i) ? "; the other side too" : "")}; {At(i)}");
        var text = new System.Text.StringBuilder();
        var (mended, without) = (new List<string>(), new List<int>());
        for (var n = 0; n < told.Count; n++)
            // One step may take along what lies beside it.
            if (Step(n) is not { Length: > 0 } step) without.Add(told[n]);
            else
            {
                var same = mended.Contains(step);
                mended.Add(step);
                text.Append($"! {Whole(told[n])}. {(step.Contains("even=on") ? "Its points along one ring hang unlike each other; the same shares for all of a ring were" : "Its points hang unlike each other; smoothing them was")} tried and mend{(step.Contains("even=on") ? "" : "s")} it{(same ? ", as above" : $": {step}")}\n");
            }
        const string None = "no even or smoothed shares mend it (tried)";
        if (without.Count == 1 || all) foreach (var i in without) text.Append($"! {Whole(i)}. {(told.IndexOf(i) < Sought ? char.ToUpperInvariant(None[0]) + None[1..] : "Not tried what mends it")}: look at it in that pose, and undo it if it shows\n");
        else if (without.Count > 1)
            text.Append($"! {(mended.Count > 0 ? $"{without.Count} more borders go" : $"{without.Count} borders go")} in teeth or waves since, and {(without.TrueForAll(i => told.IndexOf(i) < Sought) ? "" : "of the largest ")}{None.Replace(" it ", " them ")}: ")
                .AppendJoin("; ", without.Take(Named).Select(i => FormattableString.Invariant($"{found[i].One}/{found[i].Other} {Size(i)} in {Pose(i)} (clip=poses frame={found[i].Frame:0}) {At(i)}"))).Append(without.Count > Named ? $"; and {without.Count - Named} more ({again} all=true)" : "").Append(". Look at them in that pose, and undo it if it shows\n");
        if (hidden.Count > 0 && all) foreach (var i in hidden) text.Append($"hardly seen: {Whole(i)}{(seen[i].Open < Sighted.Hidden ? ", covered in that pose" : plain[i] ? ", between two planes of one colour" : "")}\n");
        else if (hidden.Count > 0)
            text.Append($"hardly seen, {Steps.Of(hidden.Count, "borders")} in teeth or waves since, covered in that pose, too small on the game's screen, or between two planes of one colour: {string.Join(", ", hidden.Take(3).Select(i => $"{found[i].One}/{found[i].Other} {Size(i)}"))}{(hidden.Count > 3 ? $" and {hidden.Count - 3} more" : "")} ({again} all=true)\n");
        return text.ToString();
    }

    private const int Named = 4;                         // of those that no step mends, by name

    private static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 5e3f), (int)MathF.Round(p.Y * 5e3f), (int)MathF.Round(p.Z * 5e3f));

    private static string Hangs(Model model, Skin skin, int place)
    {
        var v = model.Skeleton.Vertices[skin.First[place]];
        return string.Join(' ', Enumerable.Range(0, 4).Where(k => v.Weights[k] > 0.005f).Select(k => FormattableString.Invariant($"{model.Skeleton.JointNames[v.GetJoint(k)]}:{v.Weights[k]:0.00}")).Order(StringComparer.Ordinal));
    }

    private static List<Border> Borders(Model model, Skin skin, bool bent = false)
    {
        var places = new Dictionary<(int, int, int), int>();
        for (var p = 0; p < skin.Rest.Length; p++) places.TryAdd(Key(skin.Rest[p]), p);
        var found = new List<Border>();
        foreach (var (one, other, vertices) in new RoughBorders(model.Body).Rims(bent))
        {
            var points = vertices.Select(v => places.GetValueOrDefault(Key(model.Body.Vertices[v]), -1)).ToArray();
            if (points.Length >= 5 && points.All(p => p >= 0)) found.Add(new(one, other, points, vertices, points.Aggregate(Vector3.Zero, (sum, p) => sum + skin.Rest[p]) / points.Length));
        }
        return found;
    }

    // ---- with the arms raised ----

    private const float Round = 0.1f;                   // of the height, from an arm's joint: the seams of a sleeve, a collar, a strap
    private const int High = 3;                         // of the clips where an arm is highest, and as many where it is widest

    public sealed record Raised(string One, string Other, int Teeth, float Far, string Clip, float Frame, Vector3 At, int[] Vertices, float Rest, float Long);

    // Straight at rest, three teeth are a fault: the shoulder that was turned down for it had three on either side, sound ones have two at most. One
    // that bends at rest has them sooner: five, where sound ones have four.
    private const float Straight = 0.002f;              // of the height, 3.5 mm
    private const int Straights = 3, Bents = 5;

    public static List<Raised> Faults(Studio studio, Model model) => [.. OfRaised(studio, model).Where(r => r.Teeth >= (r.Rest <= Straight * Skin.Of(model.Skeleton).Height ? Straights : Bents))];

    // Those an earlier one had not, or with fewer teeth.
    public static List<Raised> Since(Studio studio, Model before, Model after)
    {
        var found = Faults(studio, after);
        if (found.Count > 0 && before.Rigged && Faults(studio, before) is var had) found.RemoveAll(r => had.Exists(h => h.One == r.One && h.Other == r.Other && h.At.X * r.At.X >= 0f && h.Teeth >= r.Teeth));
        return found;
    }

    public static string Describe(Studio studio, Model model, Raised r) => FormattableString.Invariant($"the border {r.One}/{r.Other} goes in teeth with the arm raised: {r.Teeth} of its {r.Vertices.Length} points there stand up to {r.Far * 1000f:0} mm out of its line, {(r.Rest <= Straight * Skin.Of(model.Skeleton).Height ? "straight" : "a bend")} at rest, in {(r.Clip == TestPoses.Called ? $"`{TestPoses.Name(studio.Game, model, r.Frame)}` (clip=poses)" : r.Clip)} frame {r.Frame:0}; near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.1. Its points hang unlike each other from one to the next");

    public static string Picture(Model model, Raised r) => FormattableString.Invariant($"look {model.Name} clip={r.Clip} frame={r.Frame:0} close=near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.15");

    // Its points' shares evened, where that mends it on a copy, and neither opens the shoulder nor takes a joint's form. "": it doesn't.
    public static string Step(Studio studio, Model model, Raised r)
    {
        var reach = Round * Skin.Of(model.Skeleton).Height;
        var was = Tried.Past(studio, model, r.At, reach);
        var its = model.Source.Vertices;
        var both = BothSides.Are(model.Source, Enumerable.Range(0, its.Count).Where(v => Vector3.Distance(its[v], r.At) < Evened[0].Reach * reach)) ? " both=on" : "";
        var steps = Evened.Select(e => FormattableString.Invariant($"edit {model.Name} do=\"weights points near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},{e.Reach * reach:0.##} smooth={e.Times}{both}\"")).ToArray();
        var made = Together.Of(steps.Length, i => Tried.Made(studio, model, steps[i]) is { } after && !Faults(studio, after).Exists(f => f.One == r.One && f.Other == r.Other && f.At.X * r.At.X >= 0f) && Tried.Holds(studio, model, after, r.At, reach, was));
        return Array.IndexOf(made, true) is >= 0 and var at ? steps[at] : "";
    }

    private static readonly (float Reach, int Times)[] Evened = [(0.5f, 3), (0.5f, 10), (0.8f, 5), (0.8f, 15)];

    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var (studio, model) = (work.Studio, work.Subject.Model);
        var found = model.Rigged && !Skeleton.Of(studio.Game, model).Stiff ? Faults(studio, model) : [];
        if (found.Count == 0) yield return new ReadyRow { Id = "raised", State = ReadyState.Passed };
        foreach (var r in found)
            yield return new ReadyRow { Id = $"raised.{(r.At.X >= 0f ? "Left" : "Right")}", Says = Describe(studio, model, r), At = r.At, Past = r.Teeth / (float)Straights, Size = r.Far * 1000f, Unit = " mm", Try = Step(studio, model, r), Picture = Picture(model, r) };
    }

    // The borders one sees round each shoulder, in the poses that raise its arm highest and widest.
    public static List<Raised> OfRaised(Studio studio, Model model)
    {
        var found = new List<Raised>();
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return found;
        var skin = Skin.Of(model.Skeleton);
        var all = Borders(model, skin);
        foreach (var side in new[] { "left", "right" })
        {
            var (arm, fore) = (Array.IndexOf(skin.Canonical, side + "arm"), Array.IndexOf(skin.Canonical, side + "forearm"));
            if (arm < 0 || fore < 0) continue;
            // Only the piece of a border that lies there.
            var its = all.SelectMany(b => Near(b, p => Vector3.Distance(skin.Rest[p], skin.Heads[arm]) < Round * skin.Height)).Select(b => b with { Middle = b.Points.Aggregate(Vector3.Zero, (sum, p) => sum + skin.Rest[p]) / b.Points.Length }).ToList();
            if (its.Count == 0) continue;
            var poses = Arms(studio, model, skin, arm, fore, side == "left" ? 1f : -1f);
            var rest = its.Select(b => Outs(b.Points, skin.Rest)).ToArray();
            var worst = new (int Teeth, float Far, Vector3 At, Take? Take, float Frame)[its.Count];
            foreach (var group in poses.GroupBy(p => p.Take))
                foreach (var (now, frame) in Posed(skin, group.Key, [.. group.Select(p => p.Frame)], its, rest).Zip(group.Select(p => p.Frame)))
                    for (var i = 0; i < its.Count; i++)
                        if (now[i].Teeth > worst[i].Teeth || now[i].Teeth == worst[i].Teeth && now[i].Far > worst[i].Far) worst[i] = (now[i].Teeth, now[i].Far, now[i].At, group.Key, frame);
            for (var i = 0; i < its.Count; i++)
                if (worst[i].Teeth > 0) found.Add(new Raised(its[i].One, its[i].Other, worst[i].Teeth, worst[i].Far, worst[i].Take!.Reference.Name, worst[i].Frame, worst[i].At, its[i].Vertices, rest[i].Max(o => o.Length()), Enumerable.Range(1, its[i].Points.Length - 1).Sum(k => Vector3.Distance(skin.Rest[its[i].Points[k]], skin.Rest[its[i].Points[k - 1]]))));
        }
        return [.. found.OrderByDescending(r => r.Teeth * r.Far)];
    }

    private static IEnumerable<Border> Near(Border border, Func<int, bool> there)
    {
        for (var i = 0; i < border.Points.Length; i++)
        {
            var from = i;
            while (i < border.Points.Length && there(border.Points[i])) i++;
            if (i - from >= 4) yield return border with { Points = border.Points[from..i], Vertices = border.Vertices[from..i] };
        }
    }

    // Where the upper arm points highest, and where farthest to its side, one a clip; the test poses are a clip too.
    private static List<(Take Take, float Frame)> Arms(Studio studio, Model model, Skin skin, int arm, int fore, float out_)
    {
        var takes = model.Played.Select(c => { try { return model.Take(c); } catch (ArtException) { return null; } }).OfType<Take>().ToList();
        if (TestPoses.Of(studio.Game, model) is { } poses) takes.Add(poses);
        var each = Together.Of(takes.Count, t =>
        {
            var take = takes[t];
            var (local, world, joints) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
            var (high, wide) = ((Way: float.MinValue, Frame: 0f), (Way: float.MinValue, Frame: 0f));
            for (var frame = 0f; frame <= take.Last; frame += TestPoses.Step)
            {
                take.Sample(frame / take.Fps, local, new JointPose[local.Length]);
                take.Mesh.ComputeSkin(local, world, joints);
                var way = Vector3.Normalize(Vector3.Transform(skin.Heads[fore], joints[arm]) - Vector3.Transform(skin.Heads[arm], joints[arm]));
                if (way.Y > high.Way) high = (way.Y, frame);
                if (way.X * out_ > wide.Way) wide = (way.X * out_, frame);
            }
            return (Take: take, High: high, Wide: wide);
        });
        return [.. each.OrderByDescending(e => e.High.Way).Take(High).Select(e => (e.Take, e.High.Frame)).Concat(each.OrderByDescending(e => e.Wide.Way).Take(High).Select(e => (e.Take, e.Wide.Frame))).Distinct()];
    }

    // Each border in the test pose where most of its points stand out, and in the one where it swings most.
    private static ((int Count, float Far, float Frame, Vector3 At) Teeth, (int Count, float Far, float Frame, Vector3 At) Waves)[] Worst(Skin skin, Take take, List<Border> borders)
    {
        var rest = borders.Select(b => Outs(b.Points, skin.Rest)).ToArray();
        var frames = Enumerable.Range(0, (int)MathF.Round(take.Last / TestPoses.Step) + 1).Select(p => (float)p * TestPoses.Step).ToArray();
        var posed = Posed(skin, take, frames, borders, rest);
        // By how many points to each side it is looked at: what lies out of its line at rest by the same.
        var still = borders.Select(b => Enumerable.Range(2, Widest - 1).Select(wide => Outs(b.Points, skin.Rest, wide)).ToArray()).ToArray();
        var waves = At(skin, take, frames, borders, (b, i, at) => Enumerable.Range(2, Widest - 1).Select(wide => Swung(b, Outs(b.Points, at, wide), still[i][wide - 2], wide)).MaxBy(w => (w.Count, w.Far)));
        return [.. borders.Select((_, i) => (Enumerable.Range(0, frames.Length).Select(p => (posed[p][i].Teeth, posed[p][i].Far, frames[p], posed[p][i].At)).MaxBy(w => (w.Teeth, w.Far)),
            Enumerable.Range(0, frames.Length).Select(p => (waves[p][i].Count, waves[p][i].Far, frames[p], waves[p][i].At)).MaxBy(w => (w.Count, w.Far))))];

        // How often it goes out one way and then the other, each time farther than at rest, with no long straight piece between.
        (int Count, float Far, Vector3 At) Swung(Border border, Vector3[] outs, Vector3[] rests, int wide)
        {
            var (most, count, last, lastAt, far, place) = (0, 0, Vector3.Zero, 0, 0f, Vector3.Zero);
            for (var i = wide; i + wide < outs.Length; i++)
            {
                if (outs[i].Length() - rests[i].Length() is var size && size < Far * skin.Height) continue;
                if (count > 0 && i - lastAt <= wide * 3 && Vector3.Dot(outs[i], last) >= 0f) { if (outs[i].LengthSquared() > last.LengthSquared()) (last, lastAt) = (outs[i], i); }
                else (count, last, lastAt) = (count > 0 && i - lastAt <= wide * 3 ? count + 1 : 1, outs[i], i);
                most = Math.Max(most, count);
                if (size > far) (far, place) = (size, skin.Rest[border.Points[i]]);
            }
            return (most, far, place);
        }
    }

    // A pose, a border: how many of its points stand out by turns, how far the one that does most, and where that is at rest.
    private static (int Teeth, float Far, Vector3 At)[][] Posed(Skin skin, Take take, float[] frames, List<Border> borders, Vector3[][] rest)
    {
        return At(skin, take, frames, borders, (b, i, at) => Count(b, Outs(b.Points, at), rest[i]));
        (int Teeth, float Far, Vector3 At) Count(Border border, Vector3[] outs, Vector3[] still)
        {
            var (teeth, far, at) = (0, 0f, Vector3.Zero);
            for (var i = 1; i + 1 < outs.Length; i++)
            {
                // Out one way, and a neighbour out the other: a border that bends as a whole goes one way.
                var out_ = outs[i].Length() - still[i].Length();
                if (out_ < Far * skin.Height || Vector3.Dot(outs[i], outs[i - 1]) >= 0f && Vector3.Dot(outs[i], outs[i + 1]) >= 0f) continue;
                teeth++;
                if (out_ > far) (far, at) = (out_, skin.Rest[border.Points[i]]);
            }
            return (teeth, far, at);
        }
    }

    // A pose, a border: what is asked of it there.
    private static T[][] At<T>(Skin skin, Take take, float[] frames, List<Border> borders, Func<Border, int, Vector3[], T> asked)
    {
        int[] places = [.. borders.SelectMany(b => b.Points).Distinct()];
        return Together.Of(frames.Length, p =>
        {
            var (local, world, joints) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
            take.Sample(frames[p] / take.Fps, local, new JointPose[local.Length]);
            take.Mesh.ComputeSkin(local, world, joints);
            var at = new Vector3[skin.Rest.Length];
            foreach (var place in places) at[place] = skin.Placed(joints, place);
            return borders.Select((b, i) => asked(b, i, at)).ToArray();
        });
    }

    // How far each point stands out of the line between its two neighbours, or those so many points away, across it.
    private static Vector3[] Outs(int[] points, Vector3[] at, int wide = 1)
    {
        var outs = new Vector3[points.Length];
        for (var i = wide; i + wide < points.Length; i++)
        {
            var (a, b, p) = (at[points[i - wide]], at[points[i + wide]], at[points[i]]);
            var way = b - a;
            outs[i] = p - a - (way.LengthSquared() > 1e-12f ? way * (Vector3.Dot(p - a, way) / way.LengthSquared()) : Vector3.Zero);
        }
        return outs;
    }
}
