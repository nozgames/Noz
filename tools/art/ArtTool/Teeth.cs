//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A border or an open rim that ran straight and goes in teeth where the limb bends, since an edit of its weights: its points hang unlike each
//  other along one ring, so every second one stays behind. The skin past its limits can get less by the same edit, so the sum says "better".
//  Told of a change alone: bodies that everybody likes have borders that no number tells from these, but none that became so at a step.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed record Ragged(string One, string Other, int Teeth, int Were, float Far, float Frame, Vector3 At, int[] Vertices);

public static class Teeth
{
    private const float Far = 0.0028f;                  // of the height, 5 mm: so far a point stands out of its line more than at rest
    private const int Few = 2;                          // of them on one border: one alone is a point off its line
    private const float Beside = 0.03f;                 // of the height: the older one's border is the same where it runs so near

    // Points: places of the skin, in their order. Vertices: of the file.
    private sealed record Border(string One, string Other, int[] Points, int[] Vertices, Vector3 Middle);

    public static List<Ragged> New(Studio studio, Model before, Model after)
    {
        if (!before.Rigged || !after.Rigged || before.Skeleton.Vertices.Length == 0 || after.Skeleton.Vertices.Length == 0) return [];
        if (TestPoses.Of(studio.Game, after) is not { } take || TestPoses.Of(studio.Game, before) is not { } took) return [];
        var (skin, old) = (Skin.Of(after.Skeleton), Skin.Of(before.Skeleton));
        var (its, were) = (Borders(after, skin), Borders(before, old));
        // Only those that hang otherwise than before, or are new.
        var hung = were.SelectMany(b => b.Points).Distinct().GroupBy(p => Key(old.Rest[p])).ToDictionary(g => g.Key, g => Hangs(before, old, g.First()));
        its.RemoveAll(b => b.Points.All(p => hung.TryGetValue(Key(skin.Rest[p]), out var was) && was == Hangs(after, skin, p)));
        if (its.Count == 0) return [];
        var (now, then) = (Worst(skin, take, its), Worst(old, took, were));
        var found = new List<Ragged>();
        for (var i = 0; i < its.Count; i++)
        {
            var (teeth, far, frame, at) = now[i];
            if (teeth < Few) continue;
            var had = Enumerable.Range(0, were.Count).Where(o => were[o].One == its[i].One && were[o].Other == its[i].Other && Vector3.Distance(were[o].Middle, its[i].Middle) < Beside * skin.Height).Select(o => then[o].Teeth).DefaultIfEmpty(0).Max();
            if (teeth >= Math.Max(had * 2, Few)) found.Add(new Ragged(its[i].One, its[i].Other, teeth, had, far, frame, at, its[i].Vertices));
        }
        return [.. found.OrderByDescending(r => r.Teeth * r.Far)];
    }

    // In lines, for an edit and for `rig since=`. "": none.
    public static string Said(Studio studio, Model before, Model after)
    {
        var found = New(studio, before, after);
        // The step is told where it mends it, tried on a copy, of the worst alone: teeth can be folds of a wide cloth as well, which no shares take away.
        var told = Together.Of(Math.Min(found.Count, 3), i =>
        {
            var r = found[i];
            var call = FormattableString.Invariant($"edit {after.Name} do=\"weights points near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.1 even=on both=on\"");
            var then = i == 0 && Tried.Made(studio, after, call) is { } made ? New(studio, before, made) : null;
            var mends = then != null && then.Count < found.Count && !then.Any(t => t.One == r.One && t.Other == r.Other && Vector3.Distance(t.At, r.At) < Beside * Skin.Of(after.Skeleton).Height);
            return FormattableString.Invariant($"! the border {r.One}/{r.Other} goes in teeth since: {r.Teeth} of its points stand up to {r.Far * 1000f:0} mm out of its line in `{TestPoses.Name(studio.Game, after, r.Frame)}` (clip=poses frame={r.Frame:0}), {(r.Were == 0 ? "none" : r.Were)} before; near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},0.1. ")
                + (i > 0 ? "\n" : mends ? $"Its points along one ring hang unlike each other; the same shares for all of a ring were tried and mend it: {call}\n" : "The same shares for all of a ring (`weights .. even=on`) were tried there and don't mend it: look at it in that pose, and undo it if it shows\n");
        });
        return string.Concat(told) + (found.Count > 3 ? $"and {found.Count - 3} more borders in teeth\n" : "");
    }

    private static (int, int, int) Key(Vector3 p) => ((int)MathF.Round(p.X * 5e3f), (int)MathF.Round(p.Y * 5e3f), (int)MathF.Round(p.Z * 5e3f));

    private static string Hangs(Model model, Skin skin, int place)
    {
        var v = model.Skeleton.Vertices[skin.First[place]];
        return string.Join(' ', Enumerable.Range(0, 4).Where(k => v.Weights[k] > 0.005f).Select(k => FormattableString.Invariant($"{model.Skeleton.JointNames[v.GetJoint(k)]}:{v.Weights[k]:0.00}")).Order(StringComparer.Ordinal));
    }

    private static List<Border> Borders(Model model, Skin skin)
    {
        var places = new Dictionary<(int, int, int), int>();
        for (var p = 0; p < skin.Rest.Length; p++) places.TryAdd(Key(skin.Rest[p]), p);
        var found = new List<Border>();
        foreach (var (one, other, vertices) in new RoughBorders(model.Body).Rims())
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
        var steps = Evened.Select(e => FormattableString.Invariant($"edit {model.Name} do=\"weights points near:{r.At.X:0.###},{r.At.Y:0.###},{r.At.Z:0.###},{e.Reach * reach:0.##} smooth={e.Times}\"")).ToArray();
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

    // Each border in the test pose where most of its points stand out.
    private static (int Teeth, float Far, float Frame, Vector3 At)[] Worst(Skin skin, Take take, List<Border> borders)
    {
        var rest = borders.Select(b => Outs(b.Points, skin.Rest)).ToArray();
        var frames = Enumerable.Range(0, (int)MathF.Round(take.Last / TestPoses.Step) + 1).Select(p => (float)p * TestPoses.Step).ToArray();
        var posed = Posed(skin, take, frames, borders, rest);
        return [.. borders.Select((_, i) => Enumerable.Range(0, frames.Length).Select(p => (posed[p][i].Teeth, posed[p][i].Far, frames[p], posed[p][i].At)).MaxBy(w => (w.Teeth, w.Far)))];
    }

    // A pose, a border: how many of its points stand out by turns, how far the one that does most, and where that is at rest.
    private static (int Teeth, float Far, Vector3 At)[][] Posed(Skin skin, Take take, float[] frames, List<Border> borders, Vector3[][] rest)
    {
        return Together.Of(frames.Length, p =>
        {
            var (local, world, joints) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
            take.Sample(frames[p] / take.Fps, local, new JointPose[local.Length]);
            take.Mesh.ComputeSkin(local, world, joints);
            var at = new Vector3[skin.Rest.Length];
            foreach (var place in borders.SelectMany(b => b.Points).Distinct()) at[place] = skin.Placed(joints, place);
            return borders.Select((b, i) => Count(b, Outs(b.Points, at), rest[i])).ToArray();
        });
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

    // How far each point stands out of the line between its two neighbours, across it.
    private static Vector3[] Outs(int[] points, Vector3[] at)
    {
        var outs = new Vector3[points.Length];
        for (var i = 1; i + 1 < points.Length; i++)
        {
            var (a, b, p) = (at[points[i - 1]], at[points[i + 1]], at[points[i]]);
            var way = b - a;
            outs[i] = p - a - (way.LengthSquared() > 1e-12f ? way * (Vector3.Dot(p - a, way) / way.LengthSquared()) : Vector3.Zero);
        }
        return outs;
    }
}
