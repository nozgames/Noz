//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look and compare for effects. A row is one effect from one place, its moments from left to right, each
//  a part of the game's own picture, pixel for pixel where it fits; the first row is close. Under
//  them the size over the time and a line of numbers for each place.
//

using NoZ.Diagnostics;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class EffectSheet
{
    private const int Columns = 7, MostRows = 8;
    private static readonly Rgba32[] Inks = [new(0xFF, 0xD0, 0x40), new(0x50, 0xC8, 0xFF), new(0x90, 0xE0, 0x70), new(0xFF, 0x90, 0xC0), new(0xC8, 0xA0, 0xFF), new(0xFF, 0xA0, 0x50)];

    // ---- look ----

    public static Answer Look(Studio studio, string[] names, Args args)
    {
        if (args.Has(Ask.Param.Name)) throw new ArtException("`shots` is for meshes; an effect's moments are `frame`, its places `seen`");
        if (args.Text("neighbour") is { Length: > 0 } neighbour) names = [.. names, neighbour];
        if (names.Length > MostRows) throw new ArtException($"{names.Length} effects on one sheet are too small to see: {MostRows} at most");
        var effects = names.Select(n => studio.Effect(n, args)).ToArray();
        var several = effects.Length > 1;
        // Several: each from the first place alone. A neighbour: beside it in every row there.
        var alone = names.Length - (args.Has("neighbour") ? 1 : 0) == 1;
        var films = Strength.Measure(studio, effects, args.Text("light"), several && !alone ? 1 : 9);
        var rows = new List<Row>();
        if (!several || alone)
        {
            var own = films.Where(f => f.Effect == effects[0]).ToArray();
            var picks = PicksOf(own[0], args);
            if (Near(own[0]) is { } near) rows.Add(new Row(own[0], "close", picks, near));
            foreach (var film in own) rows.Add(new Row(film, film.Seen.Name, picks, null));
            if (several && films.FirstOrDefault(f => f.Effect == effects[1]) is { } other) rows.Add(new Row(other, other.Effect.Name, PicksOf(other, args), null));
        }
        else foreach (var film in films) rows.Add(new Row(film, film.Effect.Name, PicksOf(film, args), null));

        if (several)
        {
            // From one place all at one scale.
            var first = rows.Where(row => row.Part == null && row.Film.Seen.Name == films[0].Seen.Name && !row.Film.Seen.Own).DefaultIfEmpty(rows[0]).ToArray();
            var (wide, high) = (first.Max(row => row.Whole.Width), first.Max(row => row.Whole.Height));
            foreach (var row in first) row.Whole = new RectInt(row.Whole.X - (wide - row.Whole.Width) / 2, row.Whole.Y - (high - row.Whole.Height) / 2, wide, high);
        }

        var words = films.Select(f => (several ? f.Effect.Name + ", " : "") + f.Line()).ToList();
        var answer = new Answer { Text = string.Join("\n", words.Concat(Notes(studio, effects, args))) };
        if (films.All(f => f.Course.Largest <= 0f)) answer.Text += "\n" + Why(effects[0]);
        else if (!several && EffectCheck.Of(effects[0], films) is { Good: false } judged) answer.Text += $"\nwhat `check` finds: {string.Join("; ", judged.Broken.Concat(judged.Unlike).Take(4))}";
        List<(string, Course, float[])> strips = [.. (several ? films.DistinctBy(f => f.Effect) : films[..1]).Select((f, i) => (several ? f.Effect.Name : "", CourseOf(several ? [f] : films), PicksOf(f, args).Select(p => MathF.Round(p.Time * 1000f) / 1000f).ToArray()))];
        answer.Pictures.Add(Draw(studio, rows, strips, words, string.Join("_", effects.Take(3).Select(e => Path.GetFileNameWithoutExtension(e.File))), args));
        Retire(studio, effects);
        return answer;
    }

    // ---- compare ----

    public static Answer Compare(Studio studio, string name, Args args)
    {
        if (args.Has(Ask.Param.Name)) throw new ArtException("`shots` is for meshes; an effect's moments are `frame`, its places `seen`");
        var now = studio.Effect(name, args);
        var with = args.Text("with") is { Length: > 0 } given ? given : "HEAD";
        // Another effect, when it names one; a revision of this one otherwise.
        var other = with.Contains('@') || with.EndsWith(".vfx3d", StringComparison.OrdinalIgnoreCase) || studio.Game.Source(with, ".vfx3d") != null;
        var before = studio.Effect(other ? with : now.File + "@" + with, args);
        var against = other ? with : NoZ.Art.Compare.Named(now.File, with == "approved" ? studio.ApprovedAt(now.File)! : with);
        if (before.Source.ToText() == now.Source.ToText()) return new Answer { Text = $"{name}: no difference to {against}{NoZ.Art.Compare.Last(now.File)}" };

        var films = Strength.Measure(studio, [before, now], args.Text("light"));
        var places = now.Setting.From.Length;
        var lines = new List<string>();
        for (var i = 0; i < places; i++)
        {
            Strength.Judge(films[i], films[places + i], out var words);
            lines.Add(words);
        }
        if (films.All(f => f.Course.Largest <= 0f)) lines[^1] += "\n" + Why(now);
        var parts = Emitters(before, now);
        var answer = new Answer { Text = string.Join("\n", new[] { $"{name} against {against}:" }.Concat(lines.Concat(parts).Select(l => "- " + l)).Concat(Notes(studio, [before, now], args))) };
        if (args.Flag("words")) { Retire(studio, [before, now]); return answer; }

        // The same times in both, chosen from the one with more to see.
        var picks = PicksOf(films[0].Sum > films[places].Sum ? films[0] : films[places], args);
        var rows = new List<Row>();
        if (Near(films[0], films[places]) is { } near)
            foreach (var (film, label) in new[] { (films[0], "before"), (films[places], "after") }) rows.Add(new Row(film, "close " + label, picks, near));
        for (var i = 0; i < places; i++)
        {
            var together = Whole([films[i], films[places + i]]);
            foreach (var (film, label) in new[] { (films[i], "before"), (films[places + i], "after") }) rows.Add(new Row(film, places > 1 ? $"{film.Seen.Name} {label}" : label, picks, null) { Whole = together });
        }
        float[] times = [.. picks.Select(p => MathF.Round(p.Time * 1000f) / 1000f)];
        answer.Pictures.Add(Draw(studio, rows, [("before", CourseOf([films[0]]), times), ("after", CourseOf([films[places]]), times)], lines, Path.GetFileNameWithoutExtension(now.File) + "_compare", args));
        Retire(studio, [before, now]);
        return answer;
    }

    // ---- check ----

    // From where the worst of each is seen, its approved version beneath it.
    public static string Held(Studio studio, List<(string Name, Film Now, Film? Approved)> held, Args args)
    {
        var (rows, words) = (new List<Row>(), new List<string>());
        foreach (var (name, now, approved) in held)
        {
            var together = Whole(approved != null ? [approved, now] : [now]);
            var picks = PicksOf(approved != null && approved.Sum > now.Sum ? approved : now, args);
            foreach (var (film, label) in new[] { (now, held.Count > 1 || approved == null ? name : "now"), (approved, held.Count > 1 ? name + " approved" : "approved") })
            {
                if (film == null) continue;
                rows.Add(new Row(film, label, picks, null) { Whole = together });
                words.Add($"{label}, {film.Line()}");
            }
        }
        var strips = rows.Select(r => (r.Label, CourseOf([r.Film]), r.Picks.Select(p => MathF.Round(p.Time * 1000f) / 1000f).ToArray())).ToList();
        return Draw(studio, rows, strips, words, (held.Count > 1 ? "several" : Path.GetFileNameWithoutExtension(held[0].Now.Effect.File)) + "_check", args);
    }

    private static IEnumerable<string> Emitters(Effect before, Effect now)
    {
        var (old, today) = (before.Source.Emitters.Select(e => e.Name).ToArray(), now.Source.Emitters.Select(e => e.Name).ToArray());
        if (today.Except(old).ToArray() is { Length: > 0 } more) yield return $"new emitters: {NoZ.Art.Look.Few(more, 8)}";
        if (old.Except(today).ToArray() is { Length: > 0 } gone) yield return $"emitters gone: {NoZ.Art.Look.Few(gone, 8)}";
    }

    // ---- what both have ----

    public static void Retire(Studio studio, IEnumerable<Effect> effects)
    {
        foreach (var effect in effects) effect.Retire(studio.Host);
    }

    public static IEnumerable<string> Notes(Studio studio, IReadOnlyList<Effect> effects, Args args)
    {
        foreach (var effect in effects)
        {
            foreach (var note in effect.Notes.Except(effect.Setting.Notes)) yield return $"{effect.Name}: {note}";
            if (effect.Dropped > 0) yield return $"{effect.Name}: {effect.Dropped} particles or trails were refused, it asks for more than it may have";
        }
        foreach (var note in effects.SelectMany(e => e.Setting.Notes).Distinct()) yield return note;
        studio.Game.Light(args.Text("light"));
        if (studio.Game.Unlit.Length > 0) yield return studio.Game.Unlit;
    }

    // Born by the way it goes, and it goes nowhere.
    public static bool Still(Effect effect) =>
        effect.Setting.For <= 0f && effect.Asset.Emitters.Any(e => VfxMath3D.Evaluate(e.Curves[(int)VfxCurveId3D.RateOverDistance], effect.Asset.Curves, 0f, 1f) > 0f);

    public static string Why(Effect effect) =>
        Still(effect)
            ? "it is born by the way it goes: give it travel=8 (metres a second)" : "its owner or the ground hides it, or it is too small: say where it plays (at=0,1.2,0.4), or [vfx <name>] in art.cfg";

    private static Pick[] PicksOf(Film film, Args args)
    {
        var given = args.List("frame");
        return given.Length == 0 ? Strength.Choose(film, Columns) : [.. given.Take(10).Select(f => Text.Number(f, out var ms) ? new Pick(Math.Clamp(Effect.StepOf(ms / 1000f), 1, Math.Max(film.Effect.Steps, 1)) * Effect.Step, "", 0f) : throw new ArtException($"frame: `{f}` is not a number (milliseconds)"))];
    }

    private static Course CourseOf(IReadOnlyList<Film> films) => new()
    {
        Length = films[0].Effect.Course.Length, Rate = 1000f, Loop = films[0].Effect.Endless,
        Tracks = [.. films.DistinctBy(f => f.ByOwner).Select((f, i) => Strength.Curve(f, Inks[i]))],
    };

    // ---- the pictures ----

    private sealed record Row(Film Film, string Label, Pick[] Picks, RectInt? Part)
    {
        public RectInt Whole = EffectSheet.Whole([Film]);
    }

    // The part of the picture that has all of it and its owner.
    private static RectInt Whole(IReadOnlyList<Film> films)
    {
        if (films[0].Seen.Own) return new RectInt(0, 0, Setting.Width, Setting.Height);
        RectInt all = default;
        foreach (var film in films)
        {
            var seen = Sheet.Around(film.Effect.Setting.ViewOf(film.Seen), Stage.PointsOf(film.Effect.Setting.Owner));
            foreach (var box in new[] { film.Around(), seen })
                if (box.Width > 0) all = all.Width == 0 ? box : Sheet.Both(all, box);
        }
        if (all.Width == 0) all = new RectInt(Setting.Width / 2 - 100, Setting.Height / 2 - 100, 200, 200);
        return Sheet.Grown(all, Math.Max(all.Width, all.Height) / 12 + 4);
    }

    // Close: round the largest moment, when that is a small part of what the first place shows.
    private static RectInt? Near(params Film[] films)
    {
        if (films[0].Seen.Own) return null;
        RectInt all = default;
        foreach (var film in films)
            if (film.Around(largest: true) is { Width: > 0 } box) all = all.Width == 0 ? box : Sheet.Both(all, box);
        if (all.Width == 0) return null;
        all = Sheet.Grown(all, Math.Max(all.Width, all.Height) / 5 + 2);
        return Math.Max(all.Width, all.Height) > 330 ? null : all;
    }

    private static string Draw(Studio studio, List<Row> rows, List<(string Name, Course Course, float[] Shown)> strips, List<string> words, string name, Args args)
    {
        var columns = rows.Max(r => r.Picks.Length);
        var wide = Math.Min((Sheet.Side - 4) / columns - 4, 380);
        var below = Timeline.HighOf(strips.Select(s => s.Course), words) + 40;
        var most = Math.Clamp((Sheet.Side - below) / rows.Count - Sheet.Band - 4, 90, args.Has("size") ? Stage.HeightOf(args, 330) : 330);
        var cells = new List<List<Cell>>();
        var scales = new List<string>();
        foreach (var row in rows)
        {
            var part = row.Part ?? row.Whole;
            // As the game's own pixels; smaller where that does not fit, larger where it leaves nothing to see.
            var fits = MathF.Min(wide / (float)part.Width, most / (float)part.Height);
            var scale = row.Part != null ? MathF.Min(fits, 8f) : fits >= 3f ? 2f : MathF.Min(fits, 1f);
            var high = Math.Clamp((int)(part.Height * scale), Math.Min(90, most), most);
            scale = MathF.Max(scale, MathF.Max(wide / (float)Setting.Width, high / (float)Setting.Height));
            var crop = Sheet.Inside(new RectInt(part.X + part.Width / 2 - (int)(wide / scale) / 2, part.Y + part.Height / 2 - (int)(high / scale) / 2, (int)(wide / scale), (int)(high / scale)), Setting.Width, Setting.Height);
            var view = row.Film.Effect.Setting.ViewOf(row.Film.Seen).Of(crop, scale);
            scales.Add(FormattableString.Invariant($"{(row.Part != null ? "close" : row.Film.Seen.Name)} at {scale:0.0#}"));
            // Whole pixels of its own: the crop's sides are rounded.
            view = view with { Crop = new RectInt(view.Crop.X, view.Crop.Y, wide, high) };
            cells.Add([.. row.Picks.Select((pick, i) =>
            {
                var moment = row.Film.Effect.At(pick.Time, $"{(i == 0 && row.Label.Length > 0 ? row.Label + ": " : "")}{pick.Time * 1000f:0}{(MathF.Abs(pick.Time - row.Film.Course.LargestAt) < 1e-3f ? " largest" : MathF.Abs(pick.Time - row.Film.Last) < 1e-3f && !row.Film.Effect.Endless ? " last" : "")}");
                return new Cell(moment.Label, new Shot { Surfaces = row.Film.Seen.Own ? row.Film.Effect.Setting.Ground : moment.Surfaces, Game = view, Width = wide, Height = high, Effect = moment.Effect }, above: true);
            })]);
        }
        words.Add($"shown {string.Join(", ", scales.Distinct())} of its size in the game's picture of {Setting.Width} x {Setting.Height}");
        return studio.Sheet(cells, name, args, width => Timeline.Draw(strips, width, words));
    }
}
