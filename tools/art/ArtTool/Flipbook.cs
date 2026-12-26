//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  film=true of look and compare: clips side by side as they play, for a person and for one who sees stills alone.
//
//      the film    one .html with all its pictures in it: every browser plays it, nothing is installed or loaded. It
//                  goes at full speed, then at a quarter, stops, steps by a frame, and draws the paths of hands, hips
//                  and head as they come to be
//      the mp4     the same without the paths, for what plays no page: twice at full speed, then once at a quarter, the views under each other
//      the sheet   the same paths with a dot for every thirtieth of a second: wide apart is fast, close together
//                  slow, so one sees how a move starts, ends and whether both hands do the same. The body stands
//                  pale behind them as it is when a hand is fastest
//
//  Clips that travel take the film's camera along; the sheet shows the way itself.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

public static class Flipbook
{
    public static readonly Param Param = new("film", ParamKind.Flag, "with `clip`: a film to play in a browser, up to four clips side by side at full and at quarter speed with the paths of hands, hips and head, the same as an .mp4, and a sheet with a dot on these paths for every thirtieth of a second (wide apart is fast); `frame=20,65`: of these frames alone");

    public static readonly Param Captions = new("captions", ParamKind.List, "with `film`: what stands over each clip in place of its name, in their order: captions=\"as it was;hips lead\"");
    public static readonly Param Meet = new("meet", ParamKind.Text, "with `film`, `curves` or two clips on a sheet: the moment all clips reach together, a marker that each has (meet=contact) or a frame of each (meet=14,18); the earlier ones wait on their first picture. Without it they begin together");

    private const float Rate = 30f;
    private const int Most = 480, Kept = 20;                        // pictures of a film; films in the folder
    private const float Long = 1.5f, Near = 0.7f;                   // seconds: of a longer one the sheet shows so much on either side of the fastest moment
    private static readonly (string Joint, string Name, Rgba32 Ink)[] Traced =
        [("lefthand", "left hand", new(0x2A, 0x78, 0xFF)), ("righthand", "right hand", new(0xFF, 0x7A, 0x10)), ("hips", "hips", new(0xFF, 0xFF, 0xFF)), ("head", "head", new(0xFF, 0xE0, 0x20))];

    private static int[] Joints(Motion motion) => [.. Traced.Select(t => motion.Joint(t.Joint))];

    private static Vector3 At(Motion motion, float time, int joint)
    {
        var f = Math.Clamp(time / motion.Step, 0f, motion.Count - 1);
        var from = (int)f;
        return Vector3.Lerp(motion.At[from][joint], motion.At[Math.Min(from + 1, motion.Count - 1)][joint], f - from);
    }

    // Two frames are a stretch of it.
    private static (float From, float To) Asked(Motion motion, Args args) => Stage.Frames(motion, args) switch
    {
        null => (0f, motion.Course.Length),
        [var a, var b] when b.Time > a.Time => (a.Time, b.Time),
        _ => throw new ArtException("film: `frame` is the first and the last of a stretch, as frame=20,65"),
    };

    public static void Make(Studio studio, Answer answer, Motion[] motions, string[] names, string file, Args args)
    {
        if (motions.Length > 4) throw new ArtException($"{motions.Length} clips in one film are too small to see: four at most");
        if (motions.All(m => m.Still)) throw new ArtException("nothing moves in it: no film");
        if (args.Has("close")) throw new ArtException("a film shows the whole of him, not `close`");
        var spans = motions.Select(m => Asked(m, args)).ToArray();
        names = [.. names.Select(n => Path.IsPathRooted(n) ? Path.GetFileName(n) : n)];
        if (args.Lines(Captions.Name) is { Length: > 0 } said) names = said.Length == names.Length ? said : throw new ArtException($"captions: {said.Length} for {names.Length} clips: {string.Join("; ", names)}");
        Spacing(studio, answer, motions, names, spans, file, args);
        answer.Text += "\n" + Play(studio, motions, names, spans, file, args);
    }

    // When each of them is to be where the others are too, from the start of its stretch; null: they begin together.
    public static float[]? Met(Motion[] motions, string[] names, (float From, float To)[] spans, Args args)
    {
        var words = args.List(Meet.Name);
        if (words.Length == 0) return null;
        if (words.Length > 1 && words.Length != motions.Length) throw new ArtException($"meet: one marker for all, or a moment of each of the {motions.Length} clips");
        return [.. motions.Select((m, i) =>
        {
            var word = words[words.Length == 1 ? 0 : i];
            var time = Text.Number(word, out var frame) ? frame / m.Course.Rate
                : m.Course.Marks.Where(k => k.Name.Equals(word, StringComparison.OrdinalIgnoreCase)).Select(k => (float?)k.Time).FirstOrDefault() ?? throw new ArtException($"meet: {names[i]} has no marker `{word}`{(m.Course.Marks.Count > 0 ? $"; it has {string.Join(", ", m.Course.Marks.Select(k => k.Name))}" : "")}: a frame of each says it too, meet=14,18");
            return time >= spans[i].From && time <= spans[i].To ? time - spans[i].From : throw new ArtException($"meet: {word} is not in what is shown of {names[i]}");
        })];
    }

    // Of stills: the moments of the first, with the one they meet in, and those of each other clip that are as far from its own.
    public static Pick[][] InStep(Motion[] motions, string[] names, Pick[] first, Args args)
    {
        var met = Met(motions, names, [.. motions.Select(m => (0f, m.Course.Length))], args)!;
        if (!args.Has("frame") && !Array.Exists(first, p => MathF.Abs(p.Time - met[0]) < 0.5f / motions[0].Course.Rate))
        {
            var near = Enumerable.Range(0, first.Length).MinBy(i => MathF.Abs(first[i].Time - met[0]));
            first = [.. first.Where((_, i) => i != near).Append(new Pick(met[0], "met", 0f)).OrderBy(p => p.Time)];
        }
        return [first, .. motions[1..].Select((m, i) => first.Select(p => p with { Time = Math.Clamp(p.Time - met[0] + met[i + 1], 0f, m.Course.Length) }).ToArray())];
    }

    // ---- the sheet ----

    private static void Spacing(Studio studio, Answer answer, Motion[] motions, string[] names, (float From, float To)[] spans, string file, Args args)
    {
        var fastest = motions.Select((m, i) => ClipCurves.Fastest(m, spans[i].From, spans[i].To)).ToArray();
        var shown = spans.Select((s, i) => s.To - s.From <= Long ? s : (From: MathF.Max(fastest[i] - Near, s.From), To: MathF.Min(fastest[i] + Near, s.To))).ToArray();
        var lanes = motions.Select((m, i) =>
        {
            var moment = ((ISource)m).At(fastest[i], "");
            Vector3[] paths = [.. Joints(m).Where(j => j >= 0).SelectMany(j => Times(shown[i]).Select(t => At(m, t, j)))];
            return new Lane(names[i], m.Yaw, [moment with { Points = [.. moment.Points, .. paths], Shift = default }]);
        }).ToArray();
        var stage = new Stage { Lanes = lanes, Views = Look.ViewsOf(args) };
        var cameras = stage.Views.Select(v => stage.From(v).From).ToArray();
        var aspects = stage.Views.Select((_, v) => lanes.Select((l, i) => cameras[v][i].AspectOf(l.Points)).Max()).ToArray();
        var courses = motions.Select((m, i) => (names[i], m.Course, new[] { fastest[i] })).ToArray();
        string[] words = [$"a dot every 1/30 s, a large one every fifth with its frame: {string.Join(", ", Traced.Select(t => t.Name))}",
            .. motions.Select((m, i) => $"{(names[i].Length > 0 ? names[i] + ": " : "")}frames {m.Course.Call(shown[i].From)} to {m.Course.Call(shown[i].To)}, he stands as at {m.Course.Call(fastest[i])}, a hand's fastest")];
        // A row a clip, or two of them in one: whichever is larger.
        int High(int inRow) => Sheet.CellHeight([.. lanes.Chunk(inRow).Select(some => (IReadOnlyList<float>)[.. some.SelectMany(_ => aspects)])], Stage.HeightOf(args, 760), Timeline.HighOf(motions.Select(m => m.Course), words) + (lanes.Length + inRow - 1) / inRow * Sheet.Band);
        var together = lanes.Length > 1 && High(2) >= High(1) ? 2 : 1;
        var height = High(together);
        var rows = lanes.Select((l, i) => stage.Views.Select((view, v) => new Cell($"{(v == 0 ? l.Name + " " : "")}{view.Name}".Trim(), new Shot
        {
            Surfaces = l.Moments[0].Surfaces, Points = l.Points, From = cameras[v][i], Width = Math.Clamp((int)(height * aspects[v]), 32, 2048), Height = height, Clay = args.Flag("clay"), Front = l.Yaw,
        }, true)).ToList()).ToList();
        studio.Take([.. rows.SelectMany(r => r).Select(c => c.Shot)], args.Text("light"));
        for (var i = 0; i < rows.Count; i++) foreach (var cell in rows[i]) Dots(cell.Shot, motions[i], shown[i]);
        studio.Sheet(answer, [.. rows.Chunk(together).Select(some => some.SelectMany(r => r).ToList())], file + "_film", args, width => Timeline.Draw(courses, width, words));
        answer.Text += "\n" + string.Join("\n", words);
    }

    private static IEnumerable<float> Times((float From, float To) span) => Enumerable.Range(0, (int)MathF.Floor((span.To - span.From) * Rate + 1e-3f) + 1).Select(i => span.From + i / Rate);

    private static void Dots(Shot shot, Motion motion, (float From, float To) span)
    {
        var image = shot.Image!;
        // Pale: half way to the paper.
        var paper = (R: (int)(Photographer.Paper.R * 255f), G: (int)(Photographer.Paper.G * 255f), B: (int)(Photographer.Paper.B * 255f));
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
                foreach (ref var p in rows.GetRowSpan(y)) p = new Rgba32((byte)((p.R + paper.R) / 2), (byte)((p.G + paper.G) / 2), (byte)((p.B + paper.B) / 2));
        });
        var times = Times(span).ToArray();
        var dark = new Rgba32(0x20, 0x22, 0x26);
        var written = new List<Vector2>();
        foreach (var (joint, k) in Joints(motion).Select((j, k) => (j, k)))
        {
            if (joint < 0) continue;
            var ink = Traced[k].Ink;
            var at = times.Select(t => shot.From.On(At(motion, t, joint), shot.Width, shot.Height)).ToArray();
            for (var i = 1; i < at.Length; i++) if (at[i - 1] is { } a && at[i] is { } b) Timeline.Stroke(image, a.X, a.Y, b.X, b.Y, ink, 1);
            for (var i = 0; i < at.Length; i++)
            {
                if (at[i] is not { } p) continue;
                var half = i % 5 == 0 ? 3 : 1;
                Letters.Fill(image, (int)p.X - half - 1, (int)p.Y - half - 1, 2 * half + 3, 2 * half + 3, dark);
                Letters.Fill(image, (int)p.X - half, (int)p.Y - half, 2 * half + 1, 2 * half + 1, ink);
                if (i % 5 != 0 || written.Exists(w => MathF.Abs(w.X - p.X) < 22f && MathF.Abs(w.Y - p.Y) < 12f)) continue;
                written.Add(p);
                Letters.Draw(image, (int)p.X + 6, (int)p.Y - 4, motion.Course.Call(times[i]), 1, dark);
            }
        }
    }

    // ---- the film ----

    private static string Play(Studio studio, Motion[] motions, string[] names, (float From, float To)[] spans, string file, Args args)
    {
        var met = Met(motions, names, spans, args);
        var views = Stage.ViewsOf(args, motions.Length > 2 ? ["front34"] : ["front34", "right"]);
        var every = 1f / Rate;
        while (spans.Sum(s => (int)((s.To - s.From) / every) + 1) * views.Length > Most) every *= 2f;
        var times = spans.Select(s => Enumerable.Range(0, (int)MathF.Floor((s.To - s.From) / every + 1e-3f) + 1).Select(i => s.From + i * every).ToArray()).ToArray();
        // One camera a view for all of it, from what its joints reach: the skin is a hand's breadth further.
        var lanes = motions.Select((m, i) => new Lane(names[i], m.Yaw, [new Moment("", [], [.. times[i].SelectMany(t => Reached(m, t))])])).ToArray();
        var stage = new Stage { Lanes = lanes, Views = views };
        var cameras = views.Select(v => stage.From(v).From).ToArray();
        var aspects = views.Select((_, v) => lanes.Select((l, i) => cameras[v][i].AspectOf(l.Points)).Max()).ToArray();
        var height = Math.Clamp((int)(args.Number("size") ?? (views.Length > 1 ? 420 : 620)), 120, 1000);
        var cells = Enumerable.Range(0, views.Length).SelectMany(v => Enumerable.Range(0, motions.Length).Select(i => (View: v, Lane: i, Wide: Math.Clamp((int)(height * aspects[v]), 80, 1600), Frames: new string[times[i].Length]))).ToArray();
        // A few at a time: every pose is a mesh of its own.
        foreach (var some in cells.SelectMany(c => c.Frames.Select((_, f) => (Cell: c, Frame: f))).GroupBy(p => (p.Cell.Lane, p.Frame)).Chunk(12))
        {
            var shots = some.SelectMany(g =>
            {
                var moment = ((ISource)motions[g.Key.Lane]).At(times[g.Key.Lane][g.Key.Frame], "");
                return g.Select(p => (p.Cell, p.Frame, Shot: new Shot
                {
                    Surfaces = moment.Surfaces, Points = moment.Points, From = cameras[p.Cell.View][p.Cell.Lane] with { Target = cameras[p.Cell.View][p.Cell.Lane].Target + moment.Shift },
                    Width = p.Cell.Wide, Height = height, Clay = args.Flag("clay"), Front = motions[p.Cell.Lane].Yaw,
                }));
            }).ToArray();
            studio.Take([.. shots.Select(s => s.Shot)], args.Text("light"));
            foreach (var (cell, frame, shot) in shots)
            {
                using var jpeg = new MemoryStream();
                using (var image = shot.Image!) image.SaveAsJpeg(jpeg, new JpegEncoder { Quality = 80 });
                cell.Frames[frame] = Convert.ToBase64String(jpeg.ToArray());
            }
        }

        var loops = motions.Select((m, i) => m.Course.Loop && spans[i] == (0f, m.Course.Length)).ToArray();
        var waits = motions.Select((_, i) => met == null ? 0 : (int)MathF.Round((met.Max() - met[i]) / every)).ToArray();
        static float[] Numbers(Vector3 v) => [MathF.Round(v.X, 4), MathF.Round(v.Y, 4), MathF.Round(v.Z, 4)];
        var data = JsonSerializer.Serialize(new
        {
            every, height,
            inks = Traced.Select(t => $"#{t.Ink.R:x2}{t.Ink.G:x2}{t.Ink.B:x2}"),
            names = Traced.Select(t => t.Name),
            clips = motions.Select((m, i) => new
            {
                name = names[i].Length > 0 ? names[i] : m.Name, loop = loops[i],
                waits = waits[i],
                frames = times[i].Select(m.Course.Call),
                shifts = times[i].Select(t => Numbers(m.Followed(t))),
                paths = Joints(m).Select(j => j < 0 ? [] : times[i].Select(t => Numbers(At(m, t, j))).ToArray()),
            }),
            cells = cells.Select(c =>
            {
                var from = cameras[c.View][c.Lane];
                from.Axes(out var right, out var up);
                return new
                {
                    clip = c.Lane, view = views[c.View].Name, wide = c.Wide, frames = c.Frames,
                    target = Numbers(from.Target), right = Numbers(right), up = Numbers(up), eye = Numbers(from.ToEye), distance = from.Distance,
                    scale = height * 0.5f / MathF.Tan(Viewpoint.FieldOfView * 0.5f),
                };
            }),
        });
        var path = Place(studio, file, args);
        File.WriteAllText(path, Calls.Read("Flipbook.html").Replace("/*columns*/", motions.Length.ToString(CultureInfo.InvariantCulture)).Replace("/*data*/null", data), new UTF8Encoding(false));
        var video = Path.ChangeExtension(path, ".mp4");
        var none = Video();
        return FormattableString.Invariant($"film: {path} (opens in a browser: full speed, then a quarter; space stops, arrows step){(every > 1.01f / Rate ? $"; so long that it has {1f / every:0.#} pictures a second, not 30: `frame=20,65` for a stretch of it" : "")}")
            + (none.Length == 0 ? $"\nmp4: {video} (twice at full speed, then once at a quarter)" : $"\nno mp4: {none}; the page has all of it");

        // A column a clip, a row a view; over each picture its clip and frame, below all how fast it plays and how far it is.
        string Video()
        {
            const int Band = 22, Hold = 10;
            var wide = Enumerable.Range(0, motions.Length).Select(i => cells.Where(c => c.Lane == i).Max(c => c.Wide) + 4).ToArray();
            var (across, down) = ((wide.Sum() + 1) / 2 * 2, (views.Length * (height + Band) + Band + 1) / 2 * 2);
            if (across > 4096 || down > 2304) return $"{across}x{down} is more than such a film can be; `size=` makes it smaller";
            // The last picture of a loop is its first.
            var ends = times.Select((t, i) => loops[i] ? Math.Max(t.Length - 1, 1) : t.Length).ToArray();
            var ticks = ends.Select((n, i) => n + waits[i]).Max();
            var each = (int)MathF.Round(every * Rate);
            // A loop of half a second is gone before one looks.
            var again = Array.TrueForAll(loops, l => l) ? Math.Max(2, (int)MathF.Ceiling(2f / (ticks * every))) : 2;
            return Mp4.Write(video, across, down, (int)Rate, Played());

            IEnumerable<(Image<Rgba32>, int)> Played()
            {
                using var page = new Image<Rgba32>(across, down);
                var ink = new Rgba32(0xF0, 0xF0, 0xF0);
                for (var round = 0; round <= again; round++)
                    for (var tick = 0; tick < ticks; tick++)
                    {
                        var slow = round == again;
                        Letters.Fill(page, 0, 0, across, down, new Rgba32(0x20, 0x22, 0x25));
                        foreach (var c in cells)
                        {
                            var f = loops[c.Lane] ? (tick - waits[c.Lane] + ends[c.Lane] * ticks) % ends[c.Lane] : Math.Clamp(tick - waits[c.Lane], 0, ends[c.Lane] - 1);
                            var (x, y) = (wide[..c.Lane].Sum(), c.View * (height + Band));
                            using (var picture = Image.Load<Rgba32>(Convert.FromBase64String(c.Frames[f]))) page.Mutate(m => m.DrawImage(picture, new Point(x, y + Band), 1f));
                            var frame = motions[c.Lane].Course.Call(times[c.Lane][f]);
                            var room = (wide[c.Lane] - 16) / (Letters.Wide * 2) - frame.Length - 1;
                            var called = c.View > 0 || names[c.Lane].Length == 0 ? views[c.View].Name : names[c.Lane];
                            Letters.Draw(page, x + 4, y + 4, $"{(called.Length > room ? called[..Math.Max(room, 0)] : called)} {frame}", 2, ink);
                        }
                        Letters.Draw(page, 4, down - Band + 4, slow ? "a quarter" : "full speed", 2, ink);
                        Letters.Fill(page, 140, down - Band / 2 - 2, (across - 150) * (tick + 1) / ticks, 4, ink);
                        yield return (page, each * (slow ? 4 : 1) + (tick == ticks - 1 && !Array.TrueForAll(loops, l => l) ? Hold : 0));
                    }
            }
        }
    }

    private static IEnumerable<Vector3> Reached(Motion motion, float time)
    {
        var shift = motion.Followed(time);
        var (at, more) = (motion.At[Math.Clamp((int)MathF.Round(time / motion.Step), 0, motion.Count - 1)], 0.1f * motion.Height);
        foreach (var p in at)
            foreach (var aside in new Vector3[] { new(more, 0f, 0f), new(-more, 0f, 0f), new(0f, more, 0f), new(0f, -more, 0f), new(0f, 0f, more), new(0f, 0f, -more) })
                yield return p + aside - shift;
    }

    private static string Place(Studio studio, string file, Args args)
    {
        if (args.Text("out") is { Length: > 0 } wanted) return Path.ChangeExtension(Path.GetFullPath(Path.Combine(args.From, wanted)), ".html");
        var folder = Directory.CreateDirectory(Path.Combine(studio.Game.Work, "films"));
        var old = folder.GetFiles("*.html").OrderBy(f => f.LastWriteTimeUtc).ToArray();
        foreach (var one in old.Take(Math.Max(old.Length - Kept + 1, 0)))
        {
            File.Delete(Path.ChangeExtension(one.FullName, ".mp4"));
            one.Delete();
        }
        var last = old.Select(f => int.TryParse(f.Name.Split('_')[0], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return Path.Combine(folder.FullName, $"{last + 1:0000}_{file}.html");
    }
}
