//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures asked for one by one, on one sheet: each from its own side, close on its own place, at rest or
//  at a frame of any clip. A row a mesh, or a version of one, the same pictures under each other; those of
//  the whole thing are all at one scale.
//
//      shots="front; front34 close=Head; run:4 left; throw:14 left close=LeftHand"
//      clip=run:4@left,throw:14@left
//      shots="run:4,9,14 left; moment:chase@films/a:30 front close=LeftHand"     several frames; a take out of a film's folder
//

using System.Numerics;
using System.Text.RegularExpressions;

namespace NoZ.Art;

// One of them. Clip: empty at rest. Close: a Choice's words, empty for the whole.
public sealed partial record Ask(View View, string Clip, float Frame, string Close, string Light = "", float Far = 0f, float? Sun = null, string Bend = "")
{
    public static readonly Param Param = new("shots", ParamKind.Text, "pictures one by one on one sheet, `;` between them: each a view, `clip:frame`, or both, `12m` as small as the game shows it from there, its own `light=` or `bend=LeftArm:90:ahead` (a bone turned at rest), and last its own `close=`: `front; front34 close=Head; run:4 left; throw:14,18 left close=LeftHand; run:4 back close=near:0.2,1.4,0,0.1`; a take is a clip too, `moment:chase:30`, out of a film's folder `moment:chase@films/a:30`. The same words as in `view`, `clip` and `close`; several meshes, or before and after, stand under each other");

    private const int Most = 40;

    public string Label => string.Join(' ', new[] { Clip.Length > 0 ? FormattableString.Invariant($"{Clip} {Frame:0.#}") : "", Bend.Length > 0 ? "bend " + Bend : "", Far > 0f ? FormattableString.Invariant($"{Far:0.#}m") : "", View.Name, Close, Light, Sun is { } side ? Suns.Called(side) : "" }.Where(t => t.Length > 0));

    [GeneratedRegex(@"^(.+):(\d+(?:\.\d+)?(?:,\d+(?:\.\d+)?)*)(?:@([^@]+))?$")]
    private static partial Regex AtFrame();

    // What stands behind an @ and is a version of a clip, not a side.
    [GeneratedRegex(@"^(HEAD([~^]\d*)*|[0-9a-f]{7,40})$")]
    private static partial Regex Revision();

    [GeneratedRegex(@"(?:^|\s)close=")]
    private static partial Regex CloseOn();

    [GeneratedRegex(@"(?:^|\s)light=(\S+)")]
    private static partial Regex LightIn();

    [GeneratedRegex(@"(?:^|\s)bend=(\S+)")]
    private static partial Regex BendIn();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)m$")]
    private static partial Regex FromAfar();

    // Those a call asks for; none: it asks for a whole sheet's.
    public static Ask[] Of(Args args)
    {
        var clips = args.List("clip");
        var inClips = clips.Length > 0 && clips.All(AtFrame().IsMatch);
        if (!args.Has(Param.Name) && !inClips) return [];
        if (clips.Length > 0 && !inClips) throw new ArtException("`shots` names a clip with its frame, run:4; a whole `clip` is a sheet of its own");
        if (args.Has("frame")) throw new ArtException("`frame` is for a whole `clip`; here it is run:4");
        var view = args.List("view") switch
        {
            [] => View.Named[0],
            [var one] => View.Parse(one.Replace('/', ',')),
            _ => throw new ArtException("several views and `shots`: name each view in `shots`"),
        };
        var (close, bend) = (args.Text("close") ?? "", args.Text("bend") ?? "");
        Ask[] all = [.. args.Lines(Param.Name).Concat(inClips ? clips : []).SelectMany(text => One(text, view, close, bend))];
        return all.Length > 0 ? all : throw new ArtException($"shots: {Param.About}");
    }

    private static Ask[] One(string text, View view, string close, string bend)
    {
        var (clip, frames, far) = ("", new[] { 0f }, 0f);
        var light = "";
        if (LightIn().Match(text) is { Success: true } lit) (light, text) = (lit.Groups[1].Value, text.Remove(lit.Index, lit.Length));
        var own = BendIn().Match(text) is { Success: true } bent ? bent : null;
        if (own != null) (bend, text) = (own.Groups[1].Value, text.Remove(own.Index, own.Length));
        if (CloseOn().Match(text) is { Success: true } on) (text, close) = (text[..on.Index], text[(on.Index + on.Length)..].Trim());
        else if (text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Choice.Spelt).ToLookup(w => Choice.IsPlace(w) && (w.Contains(',') || !AtFrame().IsMatch(w))) is var words && words[true].Any())
            (text, close) = (string.Join(' ', words[false]), string.Join(' ', words[true]));         // near:0.2,1,0,0.1 is no clip at four frames, inside:6 is one of that name
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = word;
            if (FromAfar().Match(word) is { Success: true } off) { far = float.Parse(off.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture); continue; }
            if (AtFrame().Match(word) is { Success: true } at)
            {
                (clip, frames, name) = (at.Groups[1].Value, [.. at.Groups[2].Value.Split(',').Select(f => float.Parse(f, System.Globalization.CultureInfo.InvariantCulture))], at.Groups[3].Value);
                // moment:chase:30@films/a, run:4@HEAD~3: the film or the version behind the frame.
                if (name.Length > 0 && !clip.Contains('@') && (Revision().IsMatch(name) || Filmed.MeansAny(clip) && !IsView(name))) (clip, name) = ($"{clip}@{name}", "");
                if (name.Length == 0) continue;
            }
            try { view = View.Parse(name.TrimStart('@').Replace('/', ',')); }
            catch (ArtException e) { throw new ArtException($"shots: `{word}` is no clip:frame, and {e.Message}. A shot is `cheer:30 front close=head`, or `cheer:30 back close=near:0.2,1.4,0,0.1` for a place"); }
        }
        // `bend` of the call is that of its shots at rest.
        if (clip.Length > 0 && own != null) throw new ArtException($"shots: `{clip}` and `bend` in one shot: a bone is turned at rest, or a clip is shown");
        return [.. frames.Select(f => new Ask(view, clip, f, close, light, far, Bend: clip.Length > 0 ? "" : bend))];
    }

    private static bool IsView(string name)
    {
        try { View.Parse(name.Replace('/', ',')); return true; }
        catch (ArtException) { return false; }
    }

    // What a mesh, or a version of it, is in each of them.
    public sealed record Row(string Name, float Yaw, Func<Ask, Moment> At, bool[]? Marked = null, Model? Model = null)
    {
        // clip: which clip a name means, when not this mesh's own.
        public static Row Of(Studio studio, Model model, string name, Args args, Func<string, Motion>? clip = null, bool[]? marked = null)
        {
            var motions = new Dictionary<string, Motion>(StringComparer.OrdinalIgnoreCase);
            return new Row(name, model.Yaw, ask =>
            {
                if (ask.Bend.Length > 0) return Art.Bend.MomentOf(model, ask.Bend, ask.Close, args);
                if (ask.Clip.Length == 0) return Stage.MomentOf(model, ask.Close, args);
                if (!motions.TryGetValue(ask.Clip, out var motion)) motions[ask.Clip] = motion = clip?.Invoke(ask.Clip) ?? Motion.Of(studio, model, ask.Clip, args);
                motion.Close = ask.Close.Length > 0 ? new Choice(motion.Model.Whole, ask.Close) : null;
                return ((ISource)motion).At(Math.Clamp(ask.Frame / motion.Course.Rate, 0f, motion.Course.Length), "");
            }, marked, model);
        }
    }

    // apart: the rows are different things, each on its own middle.
    // fov: the game's lens, for what is seen from so many metres.
    public static List<List<Cell>> Rows(Ask[] asks, IReadOnlyList<Row> rows, bool apart, Args args, int height, float fov = 60f)
    {
        var (near, afar) = (asks.Where(a => a.Far <= 0f).ToArray(), asks.Where(a => a.Far > 0f).ToArray());
        var all = near.Length > 0 ? Near(near, rows, apart, args, height) : [];
        if (afar.Length == 0) return all;
        // As many pixels as on a screen 1080 high, no larger: whether it still reads is the question.
        List<Cell> line = [];
        foreach (var row in rows)
        {
            List<Cell> its = [.. afar.Select(ask =>
            {
                var stage = new Stage { Lanes = [new Lane(row.Name, row.Yaw, [row.At(ask)], row.Marked)], Views = [ask.View], Apart = apart };
                var (lanes, cameras) = stage.From(ask.View);
                var (from, lane) = (cameras[0], lanes[0]);
                var high = from.Distance * MathF.Tan(Viewpoint.FieldOfView * 0.5f) * 1080f / (MathF.Tan(fov * MathF.PI / 360f) * ask.Far);
                var moment = lane.Moments[0];
                return new Cell($"{row.Name} {ask.Label}".Trim(), new Shot
                {
                    Surfaces = moment.Surfaces, Points = moment.Points, From = from, Width = Math.Clamp((int)(high * from.AspectOf(lane.Points)), 64, 2048), Height = Math.Clamp((int)high, 8, 1400),
                    Marked = lane.Marked, Clay = args.Flag("clay"), Front = lane.Yaw, Light = ask.Light.Length > 0 ? ask.Light : null, Sun = ask.Sun,
                }, above: true);
            })];
            // Side by side, as many as there is room for: they are small.
            if (line.Count > 0 && line.Concat(its).Sum(c => c.Shot.Width) > Sheet.Side) { all.Add(line); line = []; }
            line.AddRange(its);
        }
        all.Add(line);
        return all;
    }

    private static List<List<Cell>> Near(Ask[] asks, IReadOnlyList<Row> rows, bool apart, Args args, int height)
    {
        if (asks.Length * rows.Count > Most) throw new ArtException($"{asks.Length * rows.Count} pictures on one sheet are too small to see: {Most} at most");
        var seen = asks.Select(ask =>
        {
            var stage = new Stage { Lanes = [.. rows.Select(r => new Lane(r.Name, r.Yaw, [r.At(ask)], r.Marked))], Views = [ask.View], Apart = apart };
            return stage.From(ask.View);
        }).ToArray();
        float Far(int i) => seen[i].From.Max(f => f.Distance);
        var whole = Enumerable.Range(0, asks.Length).Where(i => asks[i].Close.Length == 0).Select(Far).DefaultIfEmpty(0f).Max();
        var from = seen.Select((s, i) => s.From.Select(f => f with { Distance = asks[i].Close.Length == 0 ? whole : Far(i) }).ToArray()).ToArray();
        var aspects = seen.Select((s, i) => s.Lanes.Select((l, r) => from[i][r].AspectOf(l.Points)).Max()).ToArray();

        // A long thing close by would take the sheet for itself.
        const float Widest = 1.4f;
        for (var i = 0; i < asks.Length; i++)
        {
            if (asks[i].Close.Length == 0 || aspects[i] <= Widest) continue;
            var back = aspects[i] / Widest;
            from[i] = [.. from[i].Select(f => f with { Distance = f.Distance * back })];
            aspects[i] = Widest;
        }

        // As many lines as leave them largest, each about as long; what belongs together stays under each other.
        List<int[]>? best = null;
        var high = 0;
        for (var n = 1; n <= asks.Length; n++)
        {
            var (split, line, sum) = (new List<int[]>(), new List<int>(), 0f);
            for (var i = 0; i < asks.Length; i++)
            {
                if (line.Count > 0 && sum + aspects[i] * 0.5f > aspects.Sum() / n * (split.Count + 1)) { split.Add([.. line]); line.Clear(); }
                line.Add(i);
                sum += aspects[i];
            }
            split.Add([.. line]);
            IReadOnlyList<float>[] lines = [.. split.SelectMany(c => Enumerable.Repeat<IReadOnlyList<float>>([.. c.Select(i => aspects[i])], rows.Count))];
            var cell = Sheet.CellHeight(lines, height, lines.Length * Sheet.Band);
            if (best == null || cell > high * 1.15f) (best, high) = (split, cell);
        }
        return [.. best!.SelectMany(chunk => rows.Select((row, r) => chunk.Select(i =>
        {
            var lane = seen[i].Lanes[r];
            var moment = lane.Moments[0];
            return new Cell($"{row.Name} {asks[i].Label}".Trim(), new Shot
            {
                Surfaces = moment.Surfaces, Points = moment.Points, From = from[i][r], Width = Math.Clamp((int)(high * aspects[i]), 32, 2048), Height = high,
                Marked = lane.Marked, Clay = args.Flag("clay"), Front = lane.Yaw, Light = asks[i].Light.Length > 0 ? asks[i].Light : null, Sun = asks[i].Sun,
            }, above: true);
        }).ToList()))];
    }
}
