//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look curves=true: a clip's curves over its time (ClipCurves): a row a part, its angle and under it its speed, all on one axis with the clip's
//  frames, so that one sees a blow go through the body: the peaks step to the right from row to row, or stand over each other. A second clip or a
//  recording lies over it in step, in a second colour. The same in words, and as rows of numbers when asked for.
//

using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

public static class CurveSheet
{
    public static readonly Param Param = new("curves", ParamKind.Text, "true, with `clip`: its curves over the time, no picture of him: angle and speed of hips, chest, shoulder, elbow, wrist and of the tip of what the hand holds, the frame each is fastest at and in which order, corners (a dead stop, a start at once), markers, and when each foot stands; `rows`: the numbers of every frame as text too. `with=` a second clip or a recording over it, `meet=` in step, `frame=10,40` a stretch, `as=figure` small figures under them, each at its frame");
    public static readonly Param Side = new("side", ParamKind.Text, "with `curves`: left or right, whose arm (default: the faster one's)");

    private const int Wide = 1560, Names = 300, Edge = 16, Line = 20, AngleHigh = 92, SpeedHigh = 64, Gap = 12, Scale = 2;
    private const int MostRows = 61, FigureHigh = 170;
    private static readonly Rgba32 Ground = new(0x20, 0x22, 0x25), Ink = new(0xF0, 0xF0, 0xF0), Soft = new(0xB4, 0xB6, 0xBA), Grid = new(0x33, 0x36, 0x3B), Zero = new(0x55, 0x58, 0x5E);
    private static readonly Rgba32[] Inks = [new(0x39, 0x87, 0xE5), new(0xD9, 0x59, 0x26)];

    // Late: the frames of the first clip by which it lies later on the axis. Fps: the axis's. Met: the moment they were laid over each other by.
    private sealed record Laid(string Name, ClipCurves Curves, float Late, float Fps, string Met = "")
    {
        public float On(float frame) => frame / Curves.Fps * Fps + Late;
        // A frame of its own as it is told: that of the axis, its own in brackets where that is another.
        public string Call(float frame) => (Curves.Call(On(frame)), Curves.Call(frame)) is var (on, own) && on != own ? $"{on} ({own})" : on;
    }

    public static Answer Run(Studio studio, Args args, Model model, string name)
    {
        foreach (var other in new[] { "film", "close", "bend", "sheet", "numbers", "neighbour", "shots", "clay", "light", "view" }) if (args.Has(other) && !(other == "view" && (Jointed.Asked(args) || Silhouette.Asked(args)))) throw new ArtException($"`{other}` does not go with `curves`, which has no picture of him; `as=figure` puts small figures under them");
        string[] clips = [.. args.List("clip"), .. args.List("with")];
        if (args.List("clip").Length == 0) throw new ArtException("`curves` needs a `clip`");
        if (clips.Length > 2) throw new ArtException($"{clips.Length} clips over each other are too many to read: two at most, `clip=` and `with=`");
        var rows = args.Text(Param.Name)!.ToLowerInvariant() switch { "rows" => true, "true" or "on" or "1" or "yes" => false, var none => throw new ArtException($"curves: `{none}` is true or rows") };
        var motions = clips.Select(c => Motion.Of(studio, model, c, args)).ToArray();
        for (var i = 0; i < motions.Length; i++) if (motions[i].Still) throw new ArtException($"nothing moves in {clips[i]}: it has no curves");
        var side = args.Text(Side.Name)?.ToLowerInvariant() ?? "";
        var first = ClipCurves.Of(motions[0], side);
        string[] called = [.. clips.Select(c => Path.IsPathRooted(c) ? Path.GetFileName(c) : c)];
        var laid = new List<Laid> { new(called[0], first, 0f, first.Fps) };
        if (motions.Length > 1)
        {
            var met = Flipbook.Met(motions, called, [.. motions.Select(m => (0f, m.Course.Length))], args);
            laid.Add(new(called[1], ClipCurves.Of(motions[1], side.Length > 0 ? side : first.Side, like: first), met == null ? 0f : (met[0] - met[1]) * first.Fps, first.Fps,
                met == null ? "both from their first frame" : $"met at {(args.List(Flipbook.Meet.Name) is [var one] && !Text.Number(one, out _) ? one + ", " : "")}{first.Call(met[0] * first.Fps)}, its own {first.Call(met[1] * motions[1].Course.Rate)}"));
        }
        else if (args.Has(Flipbook.Meet.Name)) throw new ArtException("`meet` is for two clips: `with=` names the other");
        if (first.Rows.Length == 0) throw new ArtException($"`{model.Name}` has no joint of those the curves are of: {string.Join(", ", first.Missing.Select(m => m.Part))}");

        var (from, to) = (MathF.Min(0f, laid.Min(l => l.Late)), laid.Max(l => l.On(l.Curves.Count - 1)));
        if (args.List("frame") is { Length: > 0 } asked)
        {
            if (asked.Length != 2 || !Text.Number(asked[0], out var a) || !Text.Number(asked[1], out var b) || b - a < 2f) throw new ArtException("curves: `frame` is the first and the last of a stretch, as frame=10,40");
            (from, to) = (MathF.Max(a, from), MathF.Min(b, to));
            if (to - from < 2f) throw new ArtException($"curves: nothing of it is between {asked[0]} and {asked[1]}");
        }

        var answer = new Answer();
        var text = new StringBuilder();
        for (var i = 0; i < laid.Count; i++) text.Append(Describe($"{name} {laid[i].Name}", laid[i], i)).Append('\n');
        text.Append(Peaks(laid)).Append('\n');
        if (laid.Count > 1) text.Append(Unlike(laid[0], laid[1], from, to)).Append('\n');
        if (rows) foreach (var one in laid) text.Append(Table(one, args.Flag("full"), from, to));
        answer.Text = text.ToString().TrimEnd();
        using var curves = Draw(laid, from, to);
        using var image = Jointed.Asked(args) || Silhouette.Asked(args) ? Stood(studio, args, laid, from, to, curves) : curves.Clone();
        answer.Pictures.Add(studio.Save(image, $"{model.Name}_{string.Join("_", called.Select(c => Path.GetFileNameWithoutExtension(string.Concat(c.Split(':', '@', '~')))))}_curves", args));
        return answer;
    }

    // ---- in words ----

    private static string Describe(string name, Laid of, int index)
    {
        var its = of.Curves;
        var text = new StringBuilder(FormattableString.Invariant($"{name}: {its.Motion.Course.Length:0.00} s, frames 0 to {its.Count - 1}"));
        if (its.Motion.Course.Marks.Count > 0) text.Append($"; markers {string.Join(", ", its.Motion.Course.Marks.Select(m => $"{m.Name} {its.Motion.Course.Call(m.Time)}"))}");
        if (its.Motion.Note.Length > 0) text.Append("; ").Append(its.Motion.Note);
        if (its.Side.Length > 0) text.Append($"\n{its.Side} arm{(its.Asked || index > 0 ? "" : ", the faster one")}{(its.Tip.Length > 0 ? $", the tip is that of {its.Tip}" : "")}");
        if (of.Met.Length > 0) text.Append($"\n{of.Met}; its own frames in brackets");
        text.Append('\n').Append(its.Say(of.Call));
        if (its.Lands(of.Call) is { Length: > 0 } lands) text.Append('\n').Append(lands);
        if (its.Bends(of.Call) is { Length: > 0 } bends) text.Append("\ncorners: ").Append(bends);
        if (its.Missing.Length > 0) text.Append("\nnot known: ").Append(string.Join("; ", its.Missing.GroupBy(m => m.Why).Select(g => $"{string.Join(", ", g.Select(m => m.Part))} ({g.Key})")));
        return text.ToString();
    }

    private static string Fast(ClipCurve row, float speed) => row.Unit == " m/s" ? FormattableString.Invariant($"{speed:0.0}") : FormattableString.Invariant($"{speed:0}");

    // A row a part: the frame it turns and the frame it goes fastest at, and how fast; the other clip's behind it.
    private static string Peaks(List<Laid> laid)
    {
        var text = new StringBuilder($"peaks, turning and going{(laid.Count > 1 ? $" | {laid[1].Name}" : "")}:");
        foreach (var part in new[] { "hips", "chest", "collar", "shoulder", "elbow", "wrist", "tip" })
        {
            var its = laid.Select(l => l.Curves[part] ?? Array.Find(l.Curves.Extra, e => e.Name == part)).ToArray();
            if (its.All(r => r == null)) continue;
            text.Append($"\n{part} ").Append(string.Join(" | ", its.Select((r, i) => r == null ? "not known" : string.Join(", ", new[] { Top(laid[i], r.Turns, "0", "deg/s"), Top(laid[i], r.Goes, "0.0", "m/s") }.Where(t => t.Length > 0)) is { Length: > 0 } both ? both : "hardly moves")));
        }
        return text.ToString();

        static string Top(Laid l, CurveTop top, string format, string unit) => top.Frame < 0f ? "" : $"{l.Call(top.Frame)}: {top.Fast.ToString(format, System.Globalization.CultureInfo.InvariantCulture)} {unit}";
    }

    private static bool GoesRound(ClipCurve row) => !row.Kind.StartsWith("raised", StringComparison.Ordinal) && !row.Kind.StartsWith("lifted", StringComparison.Ordinal) && !row.Kind.StartsWith("bent", StringComparison.Ordinal);

    // Where the two are furthest apart: angles, then when each is fastest.
    private static string Unlike(Laid a, Laid b, float from, float to)
    {
        var apart = new List<(float Far, string Says)>();
        var late = new List<string>();
        foreach (var row in a.Curves.Rows.Concat(a.Curves.Extra))
        {
            if (Same(b, row) is not { } other) continue;
            // An angle that goes round is never further off than half a turn.
            float Off(float x) => MathF.Abs(GoesRound(row) ? x - 360f * MathF.Round(x / 360f) : x);
            var (far, at, there) = (-1f, 0, 0f);
            for (var f = Math.Max((int)MathF.Ceiling(from), 0); f <= Math.Min((int)to, a.Curves.Count - 1); f++)
                if (At(b, other.Angle, f) is { } its && Off(row.Angle[f] - its) > far) (far, at, there) = (Off(row.Angle[f] - its), f, row.Angle[f] - (GoesRound(row) ? MathF.IEEERemainder(row.Angle[f] - its, 360f) : row.Angle[f] - its));
            if (far >= 5f) apart.Add((far, FormattableString.Invariant($"{row.Name} at {at} by {far:0} degrees ({row.Angle[at]:0}, there {there:0}; {row.Kind})")));
            if (a.Curves[row.Name] == row && row.Moves && other.Moves && b.On(other.Peak) - row.Peak is var later && MathF.Abs(later) >= 1f) late.Add(FormattableString.Invariant($"{row.Name} {MathF.Abs(later):0} {(MathF.Abs(later) < 1.5f ? "frame" : "frames")} {(later > 0f ? "later" : "earlier")}"));
        }
        var text = $"most unlike {b.Name}: ";
        text += apart.Count == 0 ? "no angle by 5 degrees" : string.Join("; ", apart.OrderByDescending(d => d.Far).Take(3).Select(d => d.Says));
        if (late.Count > 0) text += $"\n{b.Name} is fastest: {string.Join(", ", late)}";
        if (a.Curves.Rows.Where(r => r.Moves && b.Curves[r.Name] is { Moves: true }).Select(r => (Row: r, Other: b.Curves[r.Name]!)).OrderByDescending(p => MathF.Abs(MathF.Log(p.Other.Fastest / p.Row.Fastest))).FirstOrDefault() is { Row: { } mine } pair && MathF.Abs(MathF.Log(pair.Other.Fastest / mine.Fastest)) > 0.2f)
            text += $"\nand how fast differs most at the {mine.Name}: {Fast(mine, mine.Fastest)}, there {Fast(mine, pair.Other.Fastest)}{mine.Unit}";
        return text;
    }

    // The same angle of another clip.
    private static ClipCurve? Same(Laid of, ClipCurve row) => of.Curves[row.Name] is { } its && its.Kind == row.Kind ? its : Array.Find(of.Curves.Extra, e => e.Name == row.Name && e.Kind == row.Kind);

    private static float? At(Laid of, float[] values, float frame)
    {
        var f = (frame - of.Late) / of.Fps * of.Curves.Fps;
        if (f < -0.01f || f > values.Length - 0.99f) return null;
        f = Math.Clamp(f, 0f, values.Length - 1);
        var a = (int)f;
        return a + 1 >= values.Length ? values[^1] : values[a] + (values[a + 1] - values[a]) * (f - a);
    }

    private static string Table(Laid of, bool full, float from, float to)
    {
        var its = of.Curves;
        var text = new StringBuilder($"{of.Name}, a frame a row: {string.Join(", ", its.Rows.Select(r => $"{r.Name} ({r.Kind})"))}, each: angle, turning deg/s, going m/s; then {string.Join(", ", its.Extra.Select(r => $"{r.Name} ({r.Kind})"))}\nframe {string.Join(' ', its.Rows.Concat(its.Extra).Select(r => $"| {r.Name}"))}\n");
        var frames = Enumerable.Range(0, its.Count).Where(f => of.On(f) >= from - 0.01f && of.On(f) <= to + 0.01f).ToArray();
        var every = full ? 1 : (frames.Length + MostRows - 1) / MostRows;
        foreach (var f in frames.Where((_, i) => i % every == 0)) text.Append(FormattableString.Invariant($"{f} {string.Join(' ', its.Rows.Select(r => FormattableString.Invariant($"| {r.Angle[f]:0} {r.Turning[f]:0} {r.Going[f]:0.0}")))}{string.Concat(its.Extra.Select(r => FormattableString.Invariant($" | {r.Angle[f]:0}")))}\n"));
        if (every > 1) text.Append($"every {every}th frame; all of them with `full=true`, a stretch with `frame=`\n");
        return text.ToString();
    }

    // ---- the picture ----

    private static Image<Rgba32> Draw(List<Laid> laid, float from, float to)
    {
        var fps = laid[0].Curves.Fps;
        // The collar bone's angles and the shoulder's second way stand over the shoulder's own row, without a speed.
        var rows = new List<(string Part, bool Speed, ClipCurve?[] Its)>();
        foreach (var part in ClipCurves.Parts)
        {
            if (part == "shoulder") foreach (var one in laid[0].Curves.Extra) rows.Add((one.Name, false, [.. laid.Select(l => Same(l, one))]));
            if (laid.Any(l => l.Curves[part] != null)) rows.Add((part, true, [.. laid.Select(l => l.Curves[part])]));
        }
        var feet = laid.SelectMany((l, i) => l.Curves.Motion.Course.Bars.Select(b => (Laid: l, Index: i, Bar: b))).ToArray();
        var marks = laid.SelectMany((l, i) => l.Curves.Motion.Course.Marks.Select(m => (On: l.On(m.Time * l.Curves.Fps), m.Name, Index: i))).Where(m => m.On >= from && m.On <= to).OrderBy(m => m.On).ToArray();
        var heads = laid.SelectMany((l, i) => Heads(l, l.Met.Length > 0).Select((text, k) => (Index: k == 0 ? i : -1, Text: text))).ToArray();
        var top = 8 + heads.Length * Line + Line * 2 + 6;       // the head lines, the markers' names, the frames
        static int High(bool speed) => AngleHigh + (speed ? SpeedHigh + 4 + Gap : 4);
        var image = new Image<Rgba32>(Wide, top + rows.Sum(r => High(r.Speed)) + feet.Length * Line + Line + 10, Ground);
        var foot = image.Height - Line - 4;
        int X(float frame) => Names + (int)MathF.Round((frame - from) / (to - from) * (Wide - Names - Edge));

        for (var i = 0; i < heads.Length; i++)
        {
            if (heads[i].Index >= 0) Letters.Fill(image, 6, 8 + i * Line + 5, 18, 4, Inks[heads[i].Index]);
            Letters.Draw(image, 30, 8 + i * Line, heads[i].Text, Scale, Ink);
        }
        // The frames, on one grid for all rows.
        var step = new[] { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000 }.First(s => (to - from) / s * 44f <= Wide - Names - Edge || s == 1000);
        Letters.Draw(image, 6, top - Line, "frame", Scale, Soft);
        for (var f = (int)MathF.Ceiling(from / step) * step; f <= to; f += step)
        {
            Letters.Fill(image, X(f), top, 1, foot - top, Grid);
            foreach (var y in new[] { top - Line, foot + 2 }) Middle(image, X(f), y, $"{f}", Soft);
        }
        var free = 0;
        foreach (var (on, called, index) in marks)
        {
            for (var y = top; y < foot; y += 8) Letters.Fill(image, X(on), y, 2, 5, laid.Count > 1 ? Inks[index] : Soft);
            var left = Math.Clamp(X(on) - Letters.Width(called, Scale) / 2, Math.Max(Names, free), Wide - Letters.Width(called, Scale));
            if (left > X(on) + 40) continue;
            Letters.Draw(image, left, top - 2 * Line - 2, called, Scale, Ink);
            free = left + Letters.Width(called, Scale) + 10;
        }

        var bar = top;
        foreach (var (part, fast, its) in rows)
        {
            var y = bar;
            bar += High(fast);
            var any = its.First(r => r != null)!;
            Letters.Fill(image, 0, y, Wide, 1, Zero);
            Letters.Draw(image, 6, y + 6, part == "tip" ? Fit($"tip of {laid.First(l => l.Curves["tip"] != null).Curves.Tip}", Names - 60) : part, Scale, Ink);
            var words = Wrapped(any.Kind, (Names - 70) / (Letters.Wide * Scale));
            for (var i = 0; i < words.Length; i++) Letters.Draw(image, 6, y + 6 + (i + 1) * Line, words[i], Scale, Soft);
            var (low, high) = (Values(r => r.Angle).Min(), Values(r => r.Angle).Max());
            // Little stays little.
            if (high - low < 30f) (low, high) = ((low + high) * 0.5f - 15f, (low + high) * 0.5f + 15f);
            Panel(y + 4, AngleHigh - 4, low, high, r => r.Angle, false);
            if (!fast) continue;
            var below = y + AngleHigh + 4;
            Panel(below, SpeedHigh, 0f, MathF.Max(Values(r => r.Speed).Max(), any.Least), r => r.Speed, true);
            for (var i = 0; i < its.Length; i++)
                Letters.Draw(image, 30, below + SpeedHigh - (its.Length - i) * Line, its[i] is { } r ? r.Moves ? $"{Fast(r, r.Fastest)}{r.Unit}" : "hardly moves" : "no such joint", Scale, Ink);
            if (its.Length > 1) for (var i = 0; i < its.Length; i++) Letters.Fill(image, 6, below + SpeedHigh - (its.Length - i) * Line + 5, 18, 4, Inks[i]);

            IEnumerable<float> Values(Func<ClipCurve, float[]> of) => its.OfType<ClipCurve>().SelectMany(of);

            void Panel(int y0, int tall, float least, float most, Func<ClipCurve, float[]> of, bool speed)
            {
                int Y(float v) => y0 + 3 + (int)MathF.Round((most - v) / MathF.Max(most - least, 1e-6f) * (tall - 7));
                if (least <= 0f && most >= 0f) Letters.Fill(image, Names, Y(0f), Wide - Names - Edge, 1, Zero);
                foreach (var (v, at) in speed ? [(most, y0)] : new[] { (most, y0), (least, y0 + tall - 15) })
                {
                    var word = speed ? Fast(any, v) : FormattableString.Invariant($"{v:0}");
                    Letters.Draw(image, Names - 8 - Letters.Width(word, Scale), at, word, Scale, Soft);
                }
                for (var i = its.Length - 1; i >= 0; i--)
                {
                    if (its[i] is not { } r) continue;
                    var (l, values) = (laid[i], of(r));
                    for (var f = 1; f < values.Length; f++)
                    {
                        var (a, b) = (l.On(f - 1), l.On(f));
                        if (a >= from - 0.01f && b <= to + 0.01f) Timeline.Stroke(image, X(a), Y(values[f - 1]), X(b), Y(values[f]), Inks[i], 3);
                    }
                    if (speed) continue;
                    foreach (var corner in r.Corners)
                        if (l.On(corner.Frame) is var on && on >= from && on <= to) Diamond(image, X(on), Y(values[corner.Frame]), Inks[i]);
                }
                if (!speed) return;
                var taken = new List<(int Left, int Right, int Y)>();
                for (var i = 0; i < its.Length; i++)
                {
                    if (its[i] is not { Moves: true } r || laid[i].On(r.Peak) is var on && (on < from || on > to)) continue;
                    var (x, at) = (X(on), Y(r.Fastest));
                    Letters.Fill(image, x - 5, at - 5, 11, 11, Ground);
                    Letters.Fill(image, x - 4, at - 4, 9, 9, Inks[i]);
                    Letters.Fill(image, x, at, 1, y0 + tall - at, Inks[i]);
                    // Beside its line, right, else left, else a line further up: never on another's.
                    var word = laid[i].Call(r.Peak);
                    var wide = Letters.Width(word, Scale);
                    var places = Enumerable.Range(0, 4).SelectMany(k => new[] { (Left: x + 9, Y: y0 + tall - 18 - 17 * k), (Left: x - 9 - wide, Y: y0 + tall - 18 - 17 * k) });
                    var (left, under) = places.FirstOrDefault(p => p.Left >= Names && p.Left + wide < Wide && !taken.Exists(t => t.Left < p.Left + wide + 6 && p.Left < t.Right + 6 && Math.Abs(t.Y - p.Y) < 16), (Left: x + 9, Y: y0 + tall - 18));
                    taken.Add((left, left + wide, under));
                    Letters.Draw(image, left, under, word, Scale, Ink);
                }
            }
        }

        foreach (var (l, index, its) in feet)
        {
            Letters.Draw(image, 30, bar + 1, Fit($"{its.Name} stands", Names - 36), Scale, Soft);
            if (laid.Count > 1) Letters.Fill(image, 6, bar + 6, 18, 4, Inks[index]);
            foreach (var span in its.Spans)
                if ((From: MathF.Max(l.On(span.From * l.Curves.Fps), from), To: MathF.Min(l.On(span.To * l.Curves.Fps), to)) is var stands && stands.To > stands.From)
                    Letters.Fill(image, X(stands.From), bar + 3, Math.Max(X(stands.To) - X(stands.From), 2), Line - 7, laid.Count > 1 ? Inks[index] : Soft);
            bar += Line;
        }
        return image;
    }

    // What one reads first: the order, what is left at the blow, the sharpest corners; three lines at most.
    private static string[] Heads(Laid l, bool met)
    {
        var bends = l.Curves.Bends(l.Call, 4);
        var all = string.Join("; ", new[] { $"{l.Name}{(met ? $" ({l.Met})" : "")}: {l.Curves.Say(l.Call)}", l.Curves.Lands(l.Call), bends.Length > 0 ? "corners: " + bends : "" }.Where(t => t.Length > 0));
        return Wrapped(all, (Wide - 36) / (Letters.Wide * Scale)) is var lines && lines.Length > 3 ? lines[..3] : lines;
    }

    // Under them, at its frame each, the jointed figure: where the parts are fastest and at the markers first, then wherever there is room; a second
    // clip's in the same moments under those.
    private static Image<Rgba32> Stood(Studio studio, Args args, List<Laid> laid, float from, float to, Image<Rgba32> curves)
    {
        var fps = laid[0].Curves.Fps;
        var one = laid[0].Curves;
        float X(float frame) => Names + (frame - from) / (to - from) * (Wide - Names - Edge);
        float? Time(Laid l, float frame) => (frame - l.Late) / fps is var time && time > -1e-3f && time < l.Curves.Motion.Course.Length + 1e-3f ? Math.Clamp(time, 0f, l.Curves.Motion.Course.Length) : null;
        var peaks = one.Rows.Where(r => r.Moves).Reverse().Select(r => r.Peak);
        var marks = one.Motion.Course.Marks.Select(m => m.Time * fps);
        Lane Stands(Laid l, IEnumerable<float> frames) => new(l.Name, l.Curves.Motion.Yaw, [.. frames.Select(f => Time(l, f)).OfType<float>().Select(t => ((ISource)l.Curves.Motion).At(t, ""))]);
        // One camera for all of them, so that both clips' are of one size.
        var view = Stage.ViewsOf(args, "front34")[..1];
        var ends = Enumerable.Range(0, 9).Select(i => from + (to - from) * i / 8f).ToArray();
        var stage = new Stage { Lanes = [.. laid.Select(l => Stands(l, ends))], Views = view };
        var cameras = stage.From(view[0]).From;
        var wide = Math.Clamp((int)(FigureHigh * stage.Lanes.Select((l, i) => cameras[i].AspectOf(l.Points)).Max()), 40, 400);
        float Left(float frame) => Math.Clamp(X(frame) - wide / 2, 0f, Wide - wide);
        var at = new List<float>();
        foreach (var f in peaks.Concat(marks).Append(from).Append(to).Select(f => MathF.Round(f)))
            if (f >= from && f <= to && at.TrueForAll(o => MathF.Abs(Left(o) - Left(f)) >= wide + 2)) at.Add(f);
        at.Sort();
        foreach (var (a, b) in at.Zip(at.Skip(1)).ToArray())
            for (var (more, i) = ((int)((Left(b) - Left(a)) / (wide + 6)), 1); i < more; i++)
                if (MathF.Round(a + (b - a) * i / more) is var f && at.TrueForAll(o => MathF.Abs(Left(o) - Left(f)) >= wide + 2)) at.Add(f);

        var shots = new List<(Shot Shot, int X, int Row)>();
        for (var i = 0; i < laid.Count; i++)
            foreach (var f in at)
            {
                if (Time(laid[i], f) is not { } time) continue;
                var moment = ((ISource)laid[i].Curves.Motion).At(time, "");
                shots.Add((new Shot { Surfaces = moment.Surfaces, Points = moment.Points, From = cameras[i] with { Target = cameras[i].Target + moment.Shift }, Width = wide, Height = FigureHigh, Front = laid[i].Curves.Motion.Yaw }, (int)Left(f), i));
            }
        studio.Take([.. shots.Select(s => s.Shot)], null);
        var row = FigureHigh + Line;
        var image = new Image<Rgba32>(Wide, curves.Height + laid.Count * row, Ground);
        image.Mutate(m =>
        {
            m.DrawImage(curves, new Point(0, 0), 1f);
            foreach (var (shot, x, i) in shots) using (shot.Image) m.DrawImage(shot.Image!, new Point(x, curves.Height + i * row), 1f);
        });
        for (var i = 0; i < laid.Count; i++)
        {
            Letters.Draw(image, 30, curves.Height + i * row + 4, Fit(laid[i].Name, Names - wide / 2 - 36), Scale, Ink);
            Letters.Fill(image, 6, curves.Height + i * row + 9, 18, 4, Inks[i]);
        }
        for (var i = 0; i < laid.Count; i++)
            foreach (var f in at)
            {
                if (Time(laid[i], f) == null) continue;
                Letters.Fill(image, (int)X(f), curves.Height + i * row - 3, 2, 6, Ink);
                Middle(image, (int)X(f), curves.Height + i * row + FigureHigh + 2, i == 0 ? $"{f:0}" : $"{f:0} ({laid[i].Curves.Call((f - laid[i].Late) / fps * laid[i].Curves.Fps)})", Soft);
            }
        return image;
    }

    private static void Middle(Image<Rgba32> image, int x, int y, string text, Rgba32 ink) =>
        Letters.Draw(image, Math.Clamp(x - Letters.Width(text, Scale) / 2, 0, Wide - Letters.Width(text, Scale)), y, text, Scale, ink);

    // A corner: white with its curve's colour in it.
    private static void Diamond(Image<Rgba32> image, int x, int y, Rgba32 ink)
    {
        foreach (var (half, its) in new[] { (9, Ground), (7, Ink), (3, ink) })
            for (var d = -half; d <= half; d++) Letters.Fill(image, x - half + Math.Abs(d), y + d, 2 * (half - Math.Abs(d)) + 1, 1, its);
    }

    private static string Fit(string text, int width) => text.Length * Letters.Wide * Scale <= width ? text : text[..(width / (Letters.Wide * Scale))];

    private static string[] Wrapped(string text, int most)
    {
        var lines = new List<string> { "" };
        foreach (var word in text.Split(' ')) if (lines[^1].Length + word.Length < most) lines[^1] = (lines[^1] + " " + word).TrimStart(); else lines.Add(word);
        return [.. lines];
    }
}
