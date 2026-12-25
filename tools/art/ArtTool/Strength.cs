//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How strong an effect is, from the pictures a player gets (MomentPictures, the same as a running
//  game's film is measured with): how large, how long it stands, both together, what it hides. In
//  one's own view a share of the picture, else against its owner: from 35 m all is small, and a
//  player sees it beside the one who made it.
//

using NoZ.Diagnostics;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

// An effect, or a moment of the game, from one place, measured.
public sealed record Film(Shown Shown, Seen Seen, List<(float At, MomentNumbers Numbers)> Taken, MomentCourse Course)
{
    // An owner of a few pixels is behind something, and no measure.
    public bool ByOwner => !Seen.Own && Course.Owner > MomentPictures.Speck;
    public float Unit => ByOwner ? Course.Owner : 0.01f;
    public float Size => Course.Largest / Unit;
    public float Sum => Course.Sum / Unit;
    // As a share of the picture, whoever its owner is.
    public Film Bare => ByOwner ? this with { Course = Course with { Owner = 0f } } : this;
    public float Gone => Course.Largest > 0f ? Course.SeenUntil + Shown.Step : 0f;
    public float Last => Taken.FindLast(t => t.Numbers.Seen > (Shown is Filmed ? MomentPictures.Speck : 0f)).At;     // in the running game something always flickers
    public string Sized(float size) => ByOwner ? FormattableString.Invariant($"{size:0.0#} x its owner") : FormattableString.Invariant($"{size:0.0##} % of the picture");
    public static string Ms(float seconds) => FormattableString.Invariant($"{seconds * 1000f:0} ms");

    // Round all that is seen of it, in the whole picture's pixels; empty: nothing.
    public RectInt Around(bool largest = false)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
        var most = Taken.Where(t => t.Numbers.Box.Width > 0).Select(t => t.Numbers.Seen).DefaultIfEmpty(0f).Max();
        foreach (var (_, n) in Taken)
        {
            if (n.Seen <= 0f || n.Box.Width == 0 || largest && n.Seen < most || Shown is Filmed && n.Seen < most * 0.05f) continue;
            (x0, y0, x1, y1) = (Math.Min(x0, n.Box.X), Math.Min(y0, n.Box.Y), Math.Max(x1, n.Box.X + n.Box.Width), Math.Max(y1, n.Box.Y + n.Box.Height));
        }
        return x1 == 0 ? default : new RectInt(x0, y0, x1 - x0, y1 - y0);
    }

    public float[]? Kept => Shown.Kept(Seen);           // the times a film has pictures of; null: any

    public string Line()
    {
        if (Course.Largest <= 0f) return $"{Seen.Name}: nothing of it is seen";
        var text = $"{Seen.Name}: largest {Sized(Size)}{(ByOwner ? FormattableString.Invariant($" ({Course.Largest * 100f:0.00#} % of the picture)") : "")} at {Ms(Course.LargestAt)}, stands {Ms(Course.Stands)}, sum {FormattableString.Invariant($"{Sum:0.00#}")}{(ByOwner ? "" : " %")} s";
        text += Shown.Endless ? "" : $", gone after {Ms(Gone)}";
        if (ByOwner) text += $", hides its owner {Ms(Course.Hides)}";
        if (Seen.Own) text += FormattableString.Invariant($", covers {Course.Middle * 100f:0.#} % of the middle");
        if (Course.White >= 0.05f) text += FormattableString.Invariant($", {Course.White * 100f:0} % of it white");
        var box = Around();
        if (!Seen.Own && (box.X <= 0 || box.Y <= 0 || box.X + box.Width >= Shown.Width || box.Y + box.Height >= Shown.Height)) text += ", goes out of the picture";
        return text;
    }
}

public static class Strength
{
    private const float Close = 0.25f;                  // every step for so long, then every fourth: as the film of a running game
    private const int Sparse = 4;
    private const float Apart = 2f / 3f;                // a third less is seen at once, and half again as much

    // Each from its places in their order: an effect's are taken now, a moment's the game has taken.
    public static List<Film> Films(Studio studio, IReadOnlyList<Shown> shown, string? level, int places = 9)
    {
        var effects = shown.OfType<Effect>().ToArray();
        var measured = effects.Length > 0 ? Measure(studio, effects, level, places) : [];
        return [.. shown.SelectMany(s => s is Filmed filmed ? filmed.Films.Take(places) : measured.Where(f => f.Shown == s))];
    }

    // The picture without the effect, and its owner painted in it.
    private sealed record Bare(Shot Picture, Shot? Owner);

    private static List<Film> Measure(Studio studio, IReadOnlyList<Effect> effects, string? level, int places = 9)
    {
        var films = new List<(Effect Effect, Seen Seen, List<(float At, Shot Shot, Bare Without)> Shots)>();
        foreach (var effect in effects)
            foreach (var seen in effect.Setting.From.Take(places))
            {
                Shot Of(float at, Func<VfxWorld3D>? playing, int painted = 0)
                {
                    var game = effect.Setting.ViewOf(seen, at);
                    return new Shot { Surfaces = [.. seen.Own ? [] : effect.Setting.OwnerAt(at), .. effect.Setting.Ground], Game = game, Width = game.Width, Height = game.Height, Raw = true, Effect = playing, Painted = painted };
                }
                Bare BareAt(float at) => new(Of(at, null), seen.Own || effect.Setting.Owner.Length == 0 ? null : Of(at, null, effect.Setting.Owner.Length));
                var (bare, along) = (BareAt(0f), default(System.Numerics.Vector3));
                var shots = new List<(float, Shot, Bare)>();
                for (var step = 1; step <= effect.Steps; step += step * Shown.Step < Close ? 1 : Sparse)
                {
                    var time = step * Shown.Step;
                    // Without it, from the same place: a camera that goes along has other ground before it each time.
                    if (effect.Setting.Along(time) is var now && now != along) (bare, along) = (BareAt(time), now);
                    shots.Add((time, Of(time, effect.At(time, "").Effect), bare));
                }
                films.Add((effect, seen, shots));
            }
        var photographer = new Photographer(studio.Host, studio.Game);
        var result = new List<Film>();
        foreach (var (effect, seen, shots) in films)
        {
            static CapturedFrame Frame(Shot shot) => new(shot.Width, shot.Height, shot.Pixels);
            var numbers = new MomentNumbers[shots.Count];
            for (var from = 0; from < shots.Count; from += 24)
            {
                var some = shots.GetRange(from, Math.Min(24, shots.Count - from));
                Bare[] bares = [.. some.Select(s => s.Without).Distinct()];
                photographer.Take([.. some.Select(s => s.Shot), .. bares.Where(b => b.Picture.Pixels.Length == 0).SelectMany(b => new[] { b.Picture, b.Owner }).OfType<Shot>()], level);
                var first = from;
                Parallel.For(0, some.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
                {
                    numbers[first + i] = MomentPictures.Measure(Frame(some[i].Shot), Frame(some[i].Without.Picture), some[i].Without.Owner is { } owner ? Frame(owner) : null);
                    some[i].Shot.Pixels = [];
                });
                foreach (var shot in bares[..^1].SelectMany(b => new[] { b.Picture, b.Owner }).OfType<Shot>()) shot.Pixels = [];     // the last one may be the next ones' too
            }
            List<(float At, MomentNumbers Numbers)> taken = [.. shots.Select((s, i) => (s.At, numbers[i]))];
            result.Add(new Film(effect, seen, taken, MomentPictures.Over(taken, Shown.Step)));
        }
        return result;
    }

    // The moments worth a picture: its first, its largest, its last, and between them where most happens:
    // a flash of 50 ms gets as many as the smoke that takes a second after it.
    public static Pick[] Choose(Film film, int count)
    {
        var taken = film.Taken;
        var (first, last) = (taken.FindIndex(t => t.Numbers.Seen > 0f), taken.FindLastIndex(t => t.Numbers.Seen > 0f));
        if (first < 0) return [new Pick(Shown.Step, "", 0f)];
        var way = new float[taken.Count];
        for (var i = first + 1; i <= last; i++)
            way[i] = way[i - 1] + 0.6f * MathF.Abs(taken[i].Numbers.Seen - taken[i - 1].Numbers.Seen) / film.Course.Largest + (taken[i].At - taken[i - 1].At) / MathF.Max(taken[last].At - taken[first].At, 1e-3f);
        var most = taken.FindIndex(t => t.At == film.Course.LargestAt);
        var picked = new SortedSet<int> { first, most, last };
        while (picked.Count < Math.Min(count, last - first + 1))
        {
            var (at, widest) = (-1, -1f);
            var sorted = picked.ToArray();
            for (var k = 1; k < sorted.Length; k++)
                if (sorted[k] - sorted[k - 1] > 1 && way[sorted[k]] - way[sorted[k - 1]] is var gap && gap > widest)
                {
                    var half = (way[sorted[k]] + way[sorted[k - 1]]) * 0.5f;
                    at = Enumerable.Range(sorted[k - 1] + 1, sorted[k] - sorted[k - 1] - 1).MinBy(i => MathF.Abs(way[i] - half));
                    widest = gap;
                }
            if (at < 0) break;
            picked.Add(at);
        }
        return [.. picked.Select(i => new Pick(taken[i].At, "", 0f))];
    }

    // Its size over the time, evenly, for the strip.
    public static Track Curve(Film film, Rgba32 ink)
    {
        var values = new float[film.Shown.Steps + 1];
        var i = -1;
        for (var step = 0; step < values.Length; step++)
        {
            while (i + 1 < film.Taken.Count && Shown.StepOf(film.Taken[i + 1].At) <= step) i++;
            values[step] = i < 0 ? 0f : film.Taken[i].Numbers.Seen / film.Unit;
        }
        return new Track(film.Seen.Name, ink, values, film.ByOwner ? " x" : " %");
    }

    // ---- two of them ----

    public enum Verdict { Alike, Weaker, Stronger, Other }

    public static Verdict Judge(Film before, Film now, out string words)
    {
        // One without an owner: both as shares of the picture.
        if (before.ByOwner != now.ByOwner) (before, now) = (before.Bare, now.Bare);
        if (before.Course.Largest <= 0f && now.Course.Largest <= 0f)
        {
            words = $"{before.Seen.Name}: nothing is seen of either";
            return Verdict.Alike;
        }
        var (size, stands, sum) = (Share(now.Size, before.Size), Share(now.Course.Stands, before.Course.Stands), Share(now.Sum, before.Sum));
        words = $"{before.Seen.Name}: {Said("as large", size, $"{now.Sized(now.Size)}, before {before.Sized(before.Size)}")}; stands {Film.Ms(now.Course.Stands)}, before {Film.Ms(before.Course.Stands)}; size over time {Percent(sum)} of before";
        if (now.Shown.Endless == before.Shown.Endless && !now.Shown.Endless) words += $"; gone after {Film.Ms(now.Gone)}, before {Film.Ms(before.Gone)}";
        var (less, more) = (new[] { size, stands, sum }.Count(r => r <= Apart), new[] { size, stands, sum }.Count(r => r >= 1f / Apart));
        // A step or two of a flash is nothing that is seen.
        if (MathF.Abs(now.Course.Stands - before.Course.Stands) < 2.5f * Shown.Step) (less, more) = (less - (stands <= Apart ? 1 : 0), more - (stands >= 1f / Apart ? 1 : 0));
        var verdict = less > 0 && more == 0 ? Verdict.Weaker : more > 0 && less == 0 ? Verdict.Stronger : less > 0 ? Verdict.Other : Verdict.Alike;
        words += ": " + verdict switch { Verdict.Weaker => "clearly weaker", Verdict.Stronger => "clearly stronger", Verdict.Other => "another course: more in one, less in another", _ => "about as strong" };
        return verdict;
    }

    private static float Share(float now, float before) => before > 0f ? now / before : now > 0f ? 99f : 1f;
    private static string Percent(float share) => share >= 99f ? "a hundred times that" : FormattableString.Invariant($"{share * 100f:0} %");
    private static string Said(string what, float share, string numbers) => $"{Percent(share)} {what} ({numbers})";
}
