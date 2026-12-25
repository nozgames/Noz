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
    private const int Columns = 7, FilmColumns = 5, MostRows = 8;
    private static readonly Rgba32[] Inks = [new(0xFF, 0xD0, 0x40), new(0x50, 0xC8, 0xFF), new(0x90, 0xE0, 0x70), new(0xFF, 0x90, 0xC0), new(0xC8, 0xA0, 0xFF), new(0xFF, 0xA0, 0x50)];

    // ---- look ----

    public static Answer Look(Studio studio, string[] names, Args args)
    {
        if (args.Has(Ask.Param.Name)) throw new ArtException("`shots` is for meshes; an effect's moments are `frame`, its places `seen`");
        if (names.All(Filmed.MeansAny) && (args.Text("neighbour") is not { Length: > 0 } beside || Filmed.MeansAny(beside))) Refuse(args);
        if (args.Text("neighbour") is { Length: > 0 } neighbour) names = [.. names, neighbour];
        if (names.Length > MostRows) throw new ArtException($"{names.Length} effects on one sheet are too small to see: {MostRows} at most");
        var effects = Shown.Open(studio, names, args);
        if (effects.Length > MostRows) throw new ArtException($"{effects.Length} moments on one sheet are too small to see, {MostRows} at most: {string.Join(", ", effects.Select(e => e.Name))}");
        var several = effects.Length > 1;
        // Several: each from the first place alone. A neighbour: beside it in every row there.
        var alone = effects.Length - (args.Has("neighbour") ? 1 : 0) == 1;
        var films = Strength.Films(studio, effects, args.Text("light"), several && !alone ? 1 : 9);
        var rows = new List<Row>();
        if (!several || alone)
        {
            var own = films.Where(f => f.Shown == effects[0]).ToArray();
            var picks = PicksOf(own[0], args);
            if (Near(own[0]) is { } near) rows.Add(new Row(own[0], "close", picks, near));
            foreach (var film in own) rows.Add(new Row(film, film.Seen.Name, picks, null));
            if (several && films.FirstOrDefault(f => f.Shown == effects[1]) is { } other) rows.Add(new Row(other, other.Shown.Name, PicksOf(other, args), null));
        }
        else foreach (var film in films) rows.Add(new Row(film, film.Shown.Name, PicksOf(film, args), null));

        if (several)
        {
            // From one place all at one scale.
            OneScale(rows.Where(row => row.Part == null && row.Film.Seen.Name == films[0].Seen.Name && !row.Film.Seen.Own).DefaultIfEmpty(rows[0]).ToArray());
        }

        var words = films.Select(f => (several ? f.Shown.Name + ", " : "") + f.Line()).ToList();
        var answer = new Answer { Text = string.Join("\n", words.Concat(Notes(studio, effects, args))) };
        if (films.All(f => f.Course.Largest <= 0f)) answer.Text += "\n" + effects[0].Why;
        else if (!several && EffectCheck.Of(effects[0], films) is { Good: false } judged) answer.Text += $"\nwhat `check` finds: {string.Join("; ", judged.Broken.Concat(judged.Unlike).Take(4))}";
        List<(string, Course, float[])> strips = [.. (several ? films.DistinctBy(f => f.Shown) : films[..1]).Select((f, i) => (several ? f.Shown.Name : "", CourseOf(several ? [f] : films), PicksOf(f, args).Select(p => MathF.Round(p.Time * 1000f) / 1000f).ToArray()))];
        answer.Pictures.Add(Draw(studio, rows, strips, words, string.Join("_", effects.Take(3).Select(e => e.Stem)), args));
        Retire(studio, effects);
        return answer;
    }

    // ---- compare ----

    public static Answer Compare(Studio studio, string name, Args args)
    {
        if (args.Has(Ask.Param.Name)) throw new ArtException("`shots` is for meshes; an effect's moments are `frame`, its places `seen`");
        var (before, now, against) = Filmed.MeansAny(name) || Filmed.MeansAny(args.Text("with") ?? "") ? Moments(studio, name, args) : Files(studio, name, args);
        if (before is Effect old && now is Effect today && old.Source.ToText() == today.Source.ToText()) return new Answer { Text = $"{name}: no difference to {against}{NoZ.Art.Compare.Last(studio, today.File)}" };
        if (before is Filmed earlier && now is Filmed later && earlier.Reel.Folder == later.Reel.Folder && earlier.Moment == later.Moment) throw new ArtException($"{name}: both are the same film. with=before is the last one of another build, with=<folder> any other");

        var films = Strength.Films(studio, [before, now], args.Text("light"));
        var pairs = Pairs(films, before, now, out var alone);
        var lines = new List<string>();
        // A file has no before and after in the game.
        var (older, newer) = before is Effect == now is Effect ? ("before", "after") : before is Effect ? ("the file", "the game") : ("the game", "the file");
        foreach (var (was, film) in pairs)
        {
            Strength.Judge(was, film, out var words);
            words = words.Replace("before", older, StringComparison.Ordinal);
            if (before is Filmed one && now is Filmed other)
                words += other.Apart(one, film.Seen, was.Seen) is { } apart
                    ? FormattableString.Invariant($"; the pictures differ in {apart.With * 100f:0.00#} % of all pixels at most ({apart.At * 1000f:0} ms; without the effects in {apart.Bare * 100f:0.00#} %)") : "; the pictures are of other sizes or times, not compared one by one";
            lines.Add(words);
        }
        if (alone.Length > 0) lines.Add($"NOT compared, only one of them is seen from there: {string.Join(", ", alone)}");
        if (films.All(f => f.Course.Largest <= 0f)) lines[^1] += "\n" + now.Why;
        if (before is Effect e && now is Effect n) lines.AddRange(Emitters(e, n));
        else if (before is Effect || now is Effect) lines.Add("the file plays alone, at the place art.cfg or the call gives it; the moment is the game's, with all that happens then: how large and how long can be held against each other, the pictures not pixel by pixel");
        var answer = new Answer { Text = string.Join("\n", new[] { $"{name} against {against}:" }.Concat(lines.Select(l => "- " + l)).Concat(Notes(studio, [before, now], args))) };
        if (args.Flag("words")) { Retire(studio, [before, now]); return answer; }

        // The same times in both, chosen from the one with more to see; a film has only some.
        var (first, second) = pairs[0];
        var picks = PicksOf(second.Kept != null && first.Kept == null ? second : first.Kept != null && second.Kept == null ? first : first.Sum > second.Sum ? first : second, args);
        if (before is Filmed a && now is Filmed b && b.Together(a, second.Seen, first.Seen) is var both)
            picks = picks.Where(p => both.Any(t => MathF.Abs(t - p.Time) < Shown.Step * 0.5f)).ToArray() is { Length: > 0 } common ? common : throw new ArtException("the two films have no picture of the same time: the game's list of times (Moment.Pictures) has changed");
        var rows = new List<Row>();
        var alike = before is Effect == now is Effect && (before.Width, before.Height) == (now.Width, now.Height);     // one camera
        if (alike && Near(first, second) is { } near)
            foreach (var (film, label) in new[] { (first, older), (second, newer) }) rows.Add(new Row(film, "close " + label, picks, near));
        foreach (var (was, film) in pairs.Take(3))
        {
            var pair = new[] { (was, older), (film, newer) }.Select(f => new Row(f.Item1, pairs.Count > 1 ? $"{film.Seen.Name} {f.Item2}" : f.Item2, picks, null)).ToArray();
            if (alike) foreach (var row in pair) row.Whole = Whole([was, film]);
            else OneScale(pair);
            rows.AddRange(pair);
        }
        float[] times = [.. picks.Select(p => MathF.Round(p.Time * 1000f) / 1000f)];
        answer.Pictures.Add(Draw(studio, rows, [(older, CourseOf([first]), times), (newer, CourseOf([second]), times)], lines, now.Stem + "_compare", args));
        Retire(studio, [before, now]);
        return answer;
    }

    private static (Shown Before, Shown Now, string Against) Files(Studio studio, string name, Args args)
    {
        var now = studio.Effect(name, args);
        var with = args.Text("with") is { Length: > 0 } given ? given : "HEAD";
        // Another effect, when it names one; a revision of this one otherwise.
        var other = with.Contains('@') || with.EndsWith(".vfx3d", StringComparison.OrdinalIgnoreCase) || studio.Game.Source(with, ".vfx3d") != null;
        return (studio.Effect(other ? with : now.File + "@" + with, args), now, other ? with : NoZ.Art.Compare.Named(studio, now.File, with == "approved" ? studio.ApprovedAt(now.File)! : with));
    }

    // One of them a moment of the game; the other an effect, another moment, or an earlier film of the same.
    private static (Shown Before, Shown Now, string Against) Moments(Studio studio, string name, Args args)
    {
        var with = args.Text("with") is { Length: > 0 } given ? given : Cinema.Before;
        if (Filmed.MeansAny(name) && !Filmed.MeansAny(with) && !studio.Game.IsEffect(with, args.From)) with = $"{name.Split('@')[0]}@{with}";
        var both = Shown.Open(studio, [with, name], args);
        if (both.Length != 2) throw new ArtException("compare takes one moment and one other");
        return (both[0], both[1], both[0] is Filmed film ? $"{with}, {film.Reel.Words}" : with);
    }

    // Which of the one belongs to which of the other: seen from as far, or from a place of the same name.
    private static List<(Film Before, Film Now)> Pairs(List<Film> films, Shown before, Shown now, out string[] alone)
    {
        var (was, today) = (films.Where(f => f.Shown == before).ToArray(), films.Where(f => f.Shown == now).ToArray());
        alone = [];
        if (before is Effect && now is Effect) return [.. was.Zip(today)];
        var pairs = new List<(Film, Film)>();
        foreach (var film in today)
            if ((was.FirstOrDefault(w => w.Seen.Name == film.Seen.Name) ?? was.FirstOrDefault(w => w.Seen.Distance == film.Seen.Distance)) is { } other) pairs.Add((other, film));
        alone = [.. films.Where(f => !pairs.Any(p => p.Item1 == f || p.Item2 == f)).Select(f => f.Seen.Name).Distinct()];
        return pairs.Count > 0 ? pairs : throw new ArtException($"they are seen from no common place: {string.Join(", ", was.Select(f => f.Seen.Name))}, and {string.Join(", ", today.Select(f => f.Seen.Name))}. A moment's view called `own` or `12m` says where it is");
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
        return Draw(studio, rows, strips, words, (held.Count > 1 ? "several" : held[0].Now.Shown.Stem) + "_check", args);
    }

    private static IEnumerable<string> Emitters(Effect before, Effect now)
    {
        var (old, today) = (before.Source.Emitters.Select(e => e.Name).ToArray(), now.Source.Emitters.Select(e => e.Name).ToArray());
        if (today.Except(old).ToArray() is { Length: > 0 } more) yield return $"new emitters: {NoZ.Art.Look.Few(more, 8)}";
        if (old.Except(today).ToArray() is { Length: > 0 } gone) yield return $"emitters gone: {NoZ.Art.Look.Few(gone, 8)}";
    }

    // ---- what both have ----

    public static void Retire(Studio studio, IEnumerable<Shown> effects)
    {
        foreach (var effect in effects) effect.Retire(studio);
    }

    // What says how a file is played says nothing to a moment: the game has played it.
    public static void Refuse(Args args)
    {
        foreach (var name in new[] { "owner", "ground", "at", "up", "travel", "tint", "light", "view" })
            if (args.Has(name)) throw new ArtException($"`{name}` is for an effect's file; a moment is as the game plays it");
    }

    public static IEnumerable<string> Notes(Studio studio, IReadOnlyList<Shown> effects, Args args)
    {
        foreach (var film in effects.OfType<Filmed>())
        {
            yield return $"{film.Name}: {film.Made}";
            foreach (var note in film.Notes) yield return $"{film.Name}: {note}";
        }
        foreach (var reel in effects.OfType<Filmed>().DistinctBy(f => f.Reel.Folder).Select(f => f.Reel)) yield return $"{studio.Game.Short(reel.Folder)}: {reel.Words}";
        var files = effects.OfType<Effect>().ToArray();
        if (files.Length == 0) yield break;
        foreach (var effect in files)
        {
            foreach (var note in effect.Notes.Except(effect.Setting.Notes)) yield return $"{effect.Name}: {note}";
            if (effect.Dropped > 0) yield return $"{effect.Name}: {effect.Dropped} particles or trails were refused, it asks for more than it may have";
        }
        foreach (var note in files.SelectMany(e => e.Setting.Notes).Distinct()) yield return note;
        studio.Game.Light(args.Text("light"));
        if (studio.Game.Unlit.Length > 0) yield return studio.Game.Unlit;
    }

    private static Pick[] PicksOf(Film film, Args args)
    {
        var given = args.List("frame");
        if (film.Kept is { } kept)
        {
            // Those the film has of what is asked for, or of all that is seen.
            if (kept.Length == 0) throw new ArtException($"{film.Shown.Name}: the film has no picture of it");
            var asked = given.Length > 0 ? [.. given.Select(f => Text.Number(f, out var ms) ? kept.MinBy(k => MathF.Abs(k - ms / 1000f)) : throw new ArtException($"frame: `{f}` is not a number (milliseconds)"))]
                : kept.Where(k => k <= film.Last + Shown.Step).DefaultIfEmpty(kept[0]).ToArray();
            asked = [.. asked.Distinct().Order()];
            // Whole pictures of a game need room: what has the closest neighbours goes, never the first, the last or the largest.
            var most = film.Taken.Where(t => asked.Contains(t.At)).MaxBy(t => t.Numbers.Seen).At;
            while (asked.Length > (given.Length > 0 ? 10 : FilmColumns))
            {
                var least = Enumerable.Range(1, asked.Length - 2).Where(i => asked[i] != most).MinBy(i => MathF.Log((asked[i + 1] + 0.01f) / (asked[i - 1] + 0.01f)));
                asked = [.. asked.Where((_, i) => i != least)];
            }
            return [.. asked.Select(k => new Pick(k, "", 0f))];
        }
        return given.Length == 0 ? Strength.Choose(film, Columns) : [.. given.Take(10).Select(f => Text.Number(f, out var ms) ? new Pick(Math.Clamp(Shown.StepOf(ms / 1000f), 1, Math.Max(film.Shown.Steps, 1)) * Shown.Step, "", 0f) : throw new ArtException($"frame: `{f}` is not a number (milliseconds)"))];
    }

    private static Course CourseOf(IReadOnlyList<Film> films) => new()
    {
        Length = films[0].Shown.Length, Rate = 1000f, Loop = films[0].Shown.Endless,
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
        if (films[0].Seen.Own) return new RectInt(0, 0, films[0].Shown.Width, films[0].Shown.Height);
        RectInt all = default;
        foreach (var film in films)
        {
            foreach (var box in new[] { film.Around(), film.Shown.OwnerIn(film.Seen) })
                if (box.Width > 0) all = all.Width == 0 ? box : Sheet.Both(all, box);
        }
        if (all.Width == 0) all = new RectInt(films[0].Shown.Width / 2 - 100, films[0].Shown.Height / 2 - 100, 200, 200);
        return Sheet.Grown(all, Math.Max(all.Width, all.Height) / 12 + 4);
    }

    // Each its own part of its picture, all of one size.
    private static void OneScale(Row[] rows)
    {
        var (wide, high) = (rows.Max(row => row.Whole.Width), rows.Max(row => row.Whole.Height));
        foreach (var row in rows) row.Whole = new RectInt(row.Whole.X - (wide - row.Whole.Width) / 2, row.Whole.Y - (high - row.Whole.Height) / 2, wide, high);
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
            var (part, shown) = (row.Part ?? row.Whole, row.Film.Shown);
            // As the game's own pixels; smaller where that does not fit, larger where it leaves nothing to see.
            var fits = MathF.Min(wide / (float)part.Width, most / (float)part.Height);
            var scale = row.Part != null ? MathF.Min(fits, 8f) : fits >= 3f ? 2f : MathF.Min(fits, 1f);
            var high = Math.Clamp((int)(part.Height * scale), Math.Min(90, most), most);
            scale = MathF.Max(scale, MathF.Max(wide / (float)shown.Width, high / (float)shown.Height));
            var crop = Sheet.Inside(new RectInt(part.X + part.Width / 2 - (int)(wide / scale) / 2, part.Y + part.Height / 2 - (int)(high / scale) / 2, (int)(wide / scale), (int)(high / scale)), shown.Width, shown.Height);
            scales.Add(FormattableString.Invariant($"{(row.Part != null ? "close" : row.Film.Seen.Name)} at {scale:0.0#}"));
            cells.Add([.. row.Picks.Select((pick, i) => new Cell(
                $"{(i == 0 && row.Label.Length > 0 ? row.Label + ": " : "")}{pick.Time * 1000f:0}{(MathF.Abs(pick.Time - row.Film.Course.LargestAt) < 1e-3f ? " largest" : MathF.Abs(pick.Time - row.Film.Last) < 1e-3f && !shown.Endless ? " last" : "")}",
                shown.Take(row.Film.Seen, pick.Time, crop, scale, wide, high), above: true))]);
        }
        words.Add($"shown {string.Join(", ", scales.Distinct())} of its size in the game's picture of {rows[0].Film.Shown.Width} x {rows[0].Film.Shown.Height}");
        return studio.Sheet(cells, name, args, width => Timeline.Draw(strips, width, words));
    }
}
