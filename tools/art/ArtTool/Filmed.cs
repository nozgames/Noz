//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A moment of the game, from the film it made of itself (Cinema): its numbers are those of the facts.json,
//  measured there at every step; its pictures are there at the times the game names alone. The places it is
//  seen from are its views: `own` is the owner's own eyes, `12m` so far away, any other just a name.
//

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoZ.Diagnostics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

// One mesh's take in a film: a clip on its own bones. Note: what the clip lacks.
public sealed record FilmTake(string Mesh, string File, string Note)
{
    public string Name => Mesh[(Mesh.LastIndexOf('/') + 1)..];
    public bool Of(string mesh) => Name.Equals(mesh, StringComparison.OrdinalIgnoreCase);
}

public sealed partial class Filmed : Shown
{
    public const string Prefix = "moment:";
    public static bool Means(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);
    // Also `zebra:moment:goal`, of the mesh it names: its take where a clip is asked for, else its film.
    public static bool MeansAny(string name) => Means(name) || name.IndexOf(':' + Prefix, StringComparison.Ordinal) > 0;

    private const float Same = Step * 0.3f;

    public readonly Reel Reel;
    public readonly string Moment;
    public readonly bool Came;                          // its cue; without one there is nothing to judge
    public readonly string[] Plays;                     // the effects the game played, by name
    public readonly string Made;                        // the same in words
    public readonly List<Film> Films = [];
    private readonly Dictionary<Seen, string> _views = [];
    private readonly Dictionary<string, Image<Rgba32>> _pictures = [];
    private readonly Dictionary<Seen, RectInt> _owners = [];

    public Filmed(Game game, Reel reel, string moment, string name, Args args)
    {
        (Reel, Moment, Name, Stem) = (reel, moment, name, reel.Mesh.Length > 0 ? $"{reel.Mesh}_{moment}" : moment);
        var facts = Facts(reel);
        var m = facts["moments"]![moment]!;
        if (TakesOf(reel, moment) is { Length: > 0 } takes)
        {
            var mesh = reel.Mesh.Length > 0 ? reel.Mesh : takes[0].Name;
            var how = $"how he moved in it is a take: `check {mesh}:{Prefix}{moment}`, `look {mesh} clip={Prefix}{moment}`";
            if ((bool?)m["motion"] == true) throw new ArtException($"{name} is there for its motion, no effect of it is measured; {how}");
            Notes.Add(how);
        }
        (Came, Endless, Dropped) = ((bool)m["came"]!, (bool)m["loops"]!, (long)m["dropped"]!);
        var plays = m["effects"]!.AsObject();
        Plays = [.. plays.Select(p => p.Key)];
        Made = Plays.Length == 0 ? "drawn by the game's code, it plays no .vfx3d"
            : $"plays {string.Join(", ", plays.Select(p => (int)p.Value!["plays"]! is > 1 and var n ? $"{p.Key} ({n} times)" : p.Key))}, {(int)m["peak"]!} particles at once at most";
        foreach (var note in facts["notes"]!.AsArray().Select(n => (string)n!))
            // Whoever sees with their own eyes doesn't see themselves.
            if (!m["views"]!.AsObject().Any(v => SeenOf(v.Key).Own && note == $"{moment}, {v.Key}: its owner is not in the picture") && note.StartsWith(moment + ":", StringComparison.Ordinal) || note.StartsWith(moment + ",", StringComparison.Ordinal)) Notes.Add(note[(moment.Length + 1)..].Trim());
        if (Endless) Notes.Add("it goes on until it is stopped, or longer than it was filmed");

        var whole = Setting.Own(game.Art, Prefix + moment, "group");
        (Style, Group) = (Style.Of(game), whole ?? "");
        Rows = Style?.RowsOf(Group) ?? [];

        foreach (var (view, v) in m["views"]!.AsObject())
        {
            var seen = SeenOf(view);
            if (!Asked(args, seen, view)) continue;
            _views[seen] = view;
            var film = Read(seen, v!);
            Films.Add(film);
            Steps = Math.Max(Steps, StepOf(film.Last) + 6);
        }
        foreach (var film in Films)
            if (film.Course.Largest > 0f && _kept[film.Seen].Length > 0 && film.Taken.Where(t => t.Numbers.Box.Width > 0).Select(t => t.Numbers.Seen).DefaultIfEmpty(0f).Max() < film.Course.Largest * MomentPictures.Stand)
                Notes.Add($"{film.Seen.Name}: no picture shows it near its largest, at {Film.Ms(film.Course.LargestAt)}: the game's list of times is Moment.Pictures");
        if (Films.Count == 0) throw new ArtException($"{name} is not filmed from {args.Text("seen")}; its places: {string.Join(", ", m["views"]!.AsObject().Select(v => v.Key))}");
        Steps = Math.Max(Steps, 1);
        if (Films.SelectMany(f => Kept(f.Seen)!).DefaultIfEmpty(-1f).Max() is >= 0f)
        {
            using var picture = Image.Load<Rgba32>(FileOf(Films[0].Seen, Kept(Films[0].Seen)![0]));
            (Width, Height) = (picture.Width, picture.Height);
        }
    }

    public static IEnumerable<string> Loose(string folder) => !Directory.Exists(folder) ? [] : Directory.EnumerateFiles(folder, "*-*.anim").Order(StringComparer.Ordinal);

    private static JsonObject OfLoose(string folder)
    {
        var moments = new JsonObject();
        foreach (var file in Loose(folder))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var dash = name.LastIndexOf('-');
            if (moments[name[..dash]] is not JsonObject one) moments[name[..dash]] = one = new JsonObject { ["takes"] = new JsonArray(), ["motion"] = true };
            one["takes"]!.AsArray().Add((JsonNode)new JsonObject { ["mesh"] = name[(dash + 1)..], ["file"] = Path.GetFileName(file) });
        }
        return new JsonObject { ["moments"] = moments, ["notes"] = new JsonArray() };
    }

    private static JsonNode Facts(Reel reel) => !File.Exists(Path.Combine(reel.Folder, "facts.json")) ? OfLoose(reel.Folder) : JsonNode.Parse(File.ReadAllText(Path.Combine(reel.Folder, "facts.json"))) ?? throw new ArtException($"{reel.Folder}: facts.json is empty");
    public static FilmTake[] TakesOf(Reel reel, string moment) => [.. (Facts(reel)["moments"]![moment]!["takes"]?.AsArray() ?? []).Select(t => new FilmTake((string)t!["mesh"]!, Path.Combine(reel.Folder, (string)t["file"]!), (string?)t["note"] ?? ""))];
    public static IEnumerable<string> Names(Reel reel) => Facts(reel)["moments"]?.AsObject().Select(m => m.Key) ?? [];

    [GeneratedRegex(@"^(\d+(?:[._]\d+)?)m(?:$|[_-])")]
    private static partial Regex Metres();

    public static Seen SeenOf(string view)
    {
        if (view is "own" or "eye" or "eyes" or "own_view" or "own-view") return new Seen("own view", 0f, 0f, 0f);
        if (Metres().Match(view) is not { Success: true } far) return new Seen(view, float.NaN, 0f, 0f);
        var metres = float.Parse(far.Groups[1].Value.Replace('_', '.'), CultureInfo.InvariantCulture);
        return new Seen(far.Length == view.Length && !view.EndsWith('_') ? FormattableString.Invariant($"{metres:0.##} m") : view, metres, 0f, 0f);
    }

    private static bool Asked(Args args, Seen seen, string view) =>
        args.List("seen") is not { Length: > 0 } asked || asked.Any(a => a.Equals(view, StringComparison.OrdinalIgnoreCase) || a.Equals("own", StringComparison.OrdinalIgnoreCase) && seen.Own
            || Text.Number(a.Split('/')[0].TrimEnd('m', ' '), out var metres) && metres > 0f && metres == seen.Distance);

    private Film Read(Seen seen, JsonNode v)
    {
        float Of(string name) => v[name] is { } n ? (float)n : 0f;
        var pictures = v["pictures"]!.AsArray().Select(p => (At: (float)p!["at"]!, Numbers: new MomentNumbers((float)p["seen"]!, (float?)p["owner"] ?? 0f, (float?)p["covers"] ?? 0f, (float)p["white"]!, (float)p["middle"]!,
            default))).ToList();
        Parallel.For(0, pictures.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            if (pictures[i].Numbers.Seen > MomentPictures.Speck) pictures[i] = (pictures[i].At, pictures[i].Numbers with { Box = Where(Picture(FileOf(seen, pictures[i].At)), Picture(FileOf(seen, pictures[i].At, "-bare"))) });
        });
        var taken = pictures.ToList();
        // The steps between the pictures: their size alone.
        foreach (var step in v["course"]?.AsArray() ?? [])
            if ((float)step![0]! is var at && !pictures.Any(p => MathF.Abs(p.At - at) < Same)) taken.Add((at, new MomentNumbers((float)step[1]!, 0f, (float)step[2]!, 0f, 0f, default)));
        taken.Sort((a, b) => a.At.CompareTo(b.At));
        _kept[seen] = [.. pictures.Select(p => p.At)];
        // A few pixels that flicker are the game's.
        if (Of("largest") <= MomentPictures.Speck) return new Film(this, seen, [.. taken.Select(t => (t.At, new MomentNumbers(0f, t.Numbers.Owner, 0f, 0f, 0f, default)))], new MomentCourse(0f, 0f, 0f, 0f, 0f, Of("owner"), 0f, 0f, 0f, 0f));
        var course = new MomentCourse(Of("largest"), Of("largest_at"), Of("stands"), Of("sum"), Of("seen_until"), Of("owner"), Of("times_owner"), Of("hides"), Of("white"), Of("middle"));
        return new Film(this, seen, taken, course);
    }

    // Where two pictures differ. The film's own box has every pixel that flickers somewhere: a hundredth is left out on each side.
    private static RectInt Where(Image<Rgba32> with, Image<Rgba32> bare)
    {
        if (with.Size != bare.Size) return default;
        var (columns, rows) = (new int[with.Width], new int[with.Height]);
        with.ProcessPixelRows(bare, (a, b) =>
        {
            for (var y = 0; y < a.Height; y++)
            {
                var p = a.GetRowSpan(y);
                var q = b.GetRowSpan(y);
                for (var x = 0; x < p.Length; x++)
                {
                    if (Math.Abs(p[x].R - q[x].R) <= MomentPictures.Changed && Math.Abs(p[x].G - q[x].G) <= MomentPictures.Changed && Math.Abs(p[x].B - q[x].B) <= MomentPictures.Changed) continue;
                    columns[x]++;
                    rows[y]++;
                }
            }
        });
        var (left, right) = Most(columns);
        var (top, bottom) = Most(rows);
        return right < left ? default : new RectInt(left, top, right - left + 1, bottom - top + 1);

        static (int, int) Most(int[] counts)
        {
            var spare = counts.Sum() / 100;
            var (from, to) = (0, counts.Length - 1);
            for (var left = spare; from <= to && (left -= counts[from]) >= 0;) from++;
            for (var left = spare; to >= from && (left -= counts[to]) >= 0;) to--;
            return (from, to);
        }
    }

    private readonly Dictionary<Seen, float[]> _kept = [];
    public override float[]? Kept(Seen seen) => _kept[seen];

    // ---- its pictures ----

    private string FileOf(Seen seen, float at, string which = "") => Path.Combine(Reel.Folder, string.Create(CultureInfo.InvariantCulture, $"{Moment}-{_views[seen]}-{at * 1000f:0000}{which}.png"));

    private Image<Rgba32> Picture(string file)
    {
        lock (_pictures) if (_pictures.TryGetValue(file, out var known)) return known;
        if (!File.Exists(file)) throw new ArtException($"the film has no {Path.GetFileName(file)}");
        var picture = Image.Load<Rgba32>(file);
        lock (_pictures) _pictures[file] = picture;
        return picture;
    }

    private static CapturedFrame Frame(Image<Rgba32> picture)
    {
        var pixels = new byte[picture.Width * picture.Height * 4];
        picture.CopyPixelDataTo(pixels);
        return new CapturedFrame(picture.Width, picture.Height, pixels);
    }

    private float Nearest(Seen seen, float time) => _kept[seen].MinBy(k => MathF.Abs(k - time));

    public override Shot Take(Seen seen, float time, RectInt part, float scale, int wide, int high)
    {
        var picture = Picture(FileOf(seen, Nearest(seen, time)));
        var (w, h) = (Math.Min(part.Width, picture.Width), Math.Min(part.Height, picture.Height));
        var crop = new Rectangle(Math.Clamp(part.X, 0, picture.Width - w), Math.Clamp(part.Y, 0, picture.Height - h), Math.Max(w, 1), Math.Max(h, 1));
        return new Shot { Surfaces = [], Width = wide, Height = high, Image = picture.Clone(p => p.Crop(crop).Resize(wide, high)) };
    }

    // Round where it stands painted, in all the pictures: it may move.
    public override RectInt OwnerIn(Seen seen)
    {
        if (_owners.TryGetValue(seen, out var known)) return known;
        RectInt all = default;
        var gate = new Lock();
        Parallel.ForEach(_kept[seen].Where(k => File.Exists(FileOf(seen, k, "-owner"))), new ParallelOptions { MaxDegreeOfParallelism = 6 }, k =>
        {
            using var painted = Image.Load<Rgba32>(FileOf(seen, k, "-owner"));
            var box = Where(painted, Picture(FileOf(seen, k, "-bare")));
            lock (gate) if (box.Width > 0) all = all.Width == 0 ? box : Sheet.Both(all, box);
        });
        return _owners[seen] = all;
    }

    // How much of the picture is another at a time both have: with the effects, and of the scene alone.
    public (float At, float With, float Bare)? Apart(Filmed other, Seen mine, Seen theirs)
    {
        if ((Width, Height) != (other.Width, other.Height)) return null;
        var both = Together(other, mine, theirs);
        return both.Length == 0 ? null : both.Select(at =>
        {
            float Of(string which) => MomentPictures.Measure(Frame(Picture(FileOf(mine, at, which))), Frame(other.Picture(other.FileOf(theirs, other.Nearest(theirs, at), which))), null).Seen;
            return (at, Of(""), Of("-bare"));
        }).MaxBy(d => d.Item2);
    }

    public float[] Together(Filmed other, Seen mine, Seen theirs) => [.. _kept[mine].Where(k => other._kept[theirs].Any(o => MathF.Abs(o - k) < Same))];

    public override string Why => !Came ? "its cue never came, so nothing was filmed" : "what the game draws in code has to be marked, `using (Shapes3D.Effect())`, or it counts as the scene; or it doesn't play, or is hidden";

    public override void Retire(Studio studio)
    {
        foreach (var picture in _pictures.Values) picture.Dispose();
        _pictures.Clear();
    }
}
