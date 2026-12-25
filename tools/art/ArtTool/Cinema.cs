//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Films moments of the game (docs/Vfx3D.md, "Moments"): starts it hidden with --moments, as art.cfg says, waits for it
//  and keeps what it wrote under .noz/art/moments, a folder a film. A game someone plays is never touched:
//  each film is a start of its own, and as long as nothing of the game has changed the same film is used.
//
//      [moments]
//      run = bin/game.exe --level field --background --mute       starts the game; {port} is a free one
//      exe = bin/game.exe                  whose age is told (default: what `run` starts)
//      build = build.cmd                   run first when something is newer than that: the code built, the assets imported
//      sources = src, assets               where that is looked for (default: src and the sources of editor.cfg)
//      seconds = 240                       how long it may take
//

using System.Globalization;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace NoZ.Art;

// A film: the folder, the build it is of (UTC) and what makes it another one.
public sealed record Reel(string Folder, string Key, DateTime Filmed, DateTime Built, string Newer)
{
    private const string File = "film.json";

    public string Words
    {
        get
        {
            var text = $"filmed {Ago(Filmed)} from the build of {Built.ToLocalTime():yyyy-MM-dd HH:mm} ({Ago(Built)})";
            return Built == default ? $"a film without a word of its build, {Ago(Filmed)}" : Newer.Length > 0 ? $"{text}. NOT the game as it is now: {Newer} is newer than that build" : text;
        }
    }

    public static string Ago(DateTime time)
    {
        var since = DateTime.UtcNow - time;
        return since.TotalSeconds < 90 ? "just now" : since.TotalMinutes < 90 ? $"{since.TotalMinutes:0} minutes ago" : since.TotalHours < 48 ? $"{since.TotalHours:0} hours ago" : $"{since.TotalDays:0} days ago";
    }

    public void Write() => System.IO.File.WriteAllText(Path.Combine(Folder, File), new JsonObject { ["key"] = Key, ["filmed"] = Filmed.ToString("O"), ["built"] = Built.ToString("O"), ["newer"] = Newer }.ToJsonString());

    // Null: no film lies there. One the game made without this tool has no word of its build.
    public static Reel? Read(string folder)
    {
        var facts = new FileInfo(Path.Combine(folder, "facts.json"));
        if (!facts.Exists) return null;
        var path = Path.Combine(folder, File);
        if (!System.IO.File.Exists(path)) return new Reel(folder, folder, facts.LastWriteTimeUtc, default, "");
        var o = JsonNode.Parse(System.IO.File.ReadAllText(path))!;
        static DateTime Time(JsonNode? n) => DateTime.Parse((string)n!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        return new Reel(folder, (string)o["key"]!, Time(o["filmed"]), Time(o["built"]), (string)o["newer"]!);
    }
}

public sealed class Cinema(Game game)
{
    private const int KeptFilms = 24;
    public const string Before = "before";

    public static readonly Param Build = new("build", ParamKind.Text, "a moment of the game: `false` films the build that is there, though the code is newer; else that is built first (art.cfg [moments])");

    private string Folder => Path.Combine(game.Work, "moments");

    // Each name's films: `moment:goal`, `moment:hit_*`, `moment:goal@before` (the last film of another build),
    // `moment:goal@<folder>`. The game is started at most once.
    public Dictionary<string, List<Filmed>> Open(IReadOnlyList<string> names, Args args)
    {
        var found = new Dictionary<string, List<Filmed>>();
        var wanted = new List<string>();
        foreach (var name in names.Distinct())
        {
            var (moment, which) = Split(name);
            if (which.Length == 0) { wanted.Add(name); continue; }
            found[name] = [.. In(which == Before ? Earlier(moment) : At(which, args.From), moment, name, args)];
        }
        if (wanted.Count == 0) return found;
        var reel = Film([.. wanted.Select(n => Split(n).Moment)], args);
        foreach (var name in wanted) found[name] = [.. In(reel, Split(name).Moment, name, args)];
        return found;
    }

    // How a moment's owner moved in a film, a clip each mesh he is drawn with (docs/Vfx3D.md, "Takes").
    public (Reel Reel, FilmTake[] Takes) Takes(string name, Args args)
    {
        if (name.Contains('*')) throw new ArtException($"`{name}`: one moment's take at a time");
        var (moment, which) = Split(name);
        var reel = which.Length == 0 ? Film([moment], args) : which == Before ? Earlier(moment) : At(which, args.From);
        if (!Filmed.Names(reel).Contains(moment)) throw new ArtException($"no moment `{moment}` in the film {game.Short(reel.Folder)}; there is {string.Join(", ", Filmed.Names(reel))}");
        var takes = Filmed.TakesOf(reel, moment);
        if (takes.Length == 0) throw new ArtException($"the film of `{moment}` has no take: the moment names no Owner, or he is drawn with no skinned mesh inside `Shapes3D.Owner(number)` from its first view (docs/Vfx3D.md, \"Takes\")");
        return (reel, takes);
    }

    public static (string Moment, string Which) Split(string name)
    {
        var at = name.IndexOf('@');
        return at < 0 ? (name[Filmed.Prefix.Length..], "") : (name[Filmed.Prefix.Length..at], name[(at + 1)..]);
    }

    private IEnumerable<Filmed> In(Reel reel, string moment, string name, Args args)
    {
        var there = Filmed.Names(reel).ToArray();
        var fit = there.Where(n => Fits(moment, n)).ToArray();
        if (fit.Length == 0) throw new ArtException($"no moment `{moment}` in the film {game.Short(reel.Folder)}; there is {string.Join(", ", there)}");
        return fit.Select(n => new Filmed(game, reel, n, fit.Length == 1 && !moment.Contains('*') ? name : Filmed.Prefix + n, args));
    }

    private static bool Fits(string pattern, string name) => pattern.EndsWith('*') ? name.StartsWith(pattern[..^1], StringComparison.Ordinal) : name == pattern;

    private static Reel At(string folder, string from) =>
        Reel.Read(Path.GetFullPath(Path.Combine(from, folder))) ?? throw new ArtException($"{folder} has no film: a folder with a facts.json as `--moments <folder>` writes it, or `{Before}`");

    private IEnumerable<Reel> Films() => !Directory.Exists(Folder) ? [] : Directory.GetDirectories(Folder).Select(Reel.Read).OfType<Reel>().OrderByDescending(r => r.Filmed);

    // The last film of it that is of another build than the last one is.
    private Reel Earlier(string moment)
    {
        var films = Films().Where(r => Filmed.Names(r).Any(n => Fits(moment, n))).ToArray();
        return films.FirstOrDefault(r => r.Key != State(out _, out _)) ?? throw new ArtException($"no earlier film of `{moment}` is kept: `look {Filmed.Prefix}{moment}` before you change it, then `compare`. Or with=<an effect's file>, with=<a folder with a film>");
    }

    // ---- the game ----

    private string Said(string key, string otherwise = "") => game.Art.GetString("moments", key, otherwise);

    private string Run => Said("run") is { Length: > 0 } run ? run
        : throw new ArtException("art.cfg doesn't say how the game is started for a film: [moments], `run = <game> <its arguments, --background>`, `build = ...`. The game has to call MomentFilm.Init and name its moments (docs/Vfx3D.md, \"Moments\")");

    private string Program => Said("exe") is { Length: > 0 } named ? Path.GetFullPath(Path.Combine(game.Root, named)) : Outside.Split(game.Root, Run).Program;

    // Its newest part: the code often lies in a library beside the program.
    private DateTime Built()
    {
        var exe = Program;
        if (!File.Exists(exe)) return default;
        return new DirectoryInfo(Path.GetDirectoryName(exe)!).EnumerateFiles().Where(f => f.FullName == exe || f.Extension is ".dll" or ".exe").Max(f => f.LastWriteTimeUtc);
    }

    // What the game is made of, in a word: another one when a file is. newest: the last one written.
    private string Sources(out FileInfo? newest)
    {
        FileInfo? last = null;
        var sum = 14695981039346656037ul;
        void Visit(DirectoryInfo folder)
        {
            foreach (var one in folder.EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal))
            {
                if (one.Name.StartsWith('.')) continue;
                if (one is DirectoryInfo inner) { if (inner.Name is not ("bin" or "obj" or "artifacts" or "node_modules")) Visit(inner); continue; }
                var file = (FileInfo)one;
                foreach (var c in file.FullName) sum = (sum ^ c) * 1099511628211ul;
                sum = (sum ^ (ulong)file.LastWriteTimeUtc.Ticks) * 1099511628211ul;
                if (last == null || file.LastWriteTimeUtc > last.LastWriteTimeUtc) last = file;
            }
        }
        var folders = Said("sources") is { Length: > 0 } named ? named.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : ["src", .. game.Config.SourcePaths];
        foreach (var folder in folders.Select(f => new DirectoryInfo(Path.GetFullPath(Path.Combine(game.Root, f)))).Where(f => f.Exists).DistinctBy(f => f.FullName)) Visit(folder);
        newest = last;
        return sum.ToString("x16");
    }

    private string Record => Path.Combine(Folder, "built.txt");

    // What a film of the game as it lies there now would be of; newer: a source that isn't in the build.
    private string State(out DateTime built, out string newer)
    {
        built = Built();
        var sources = Sources(out var newest);
        var known = File.Exists(Record) && File.ReadAllText(Record) == sources;
        newer = known || newest == null || newest.LastWriteTimeUtc <= built ? "" : game.Short(newest.FullName);
        return $"{built.Ticks:x} {sources} {Run}";
    }

    private Reel Film(string[] moments, Args args)
    {
        var key = State(out var built, out var newer);
        Directory.CreateDirectory(Folder);
        if ((newer.Length > 0 || built == default) && !(args.Has(Build.Name) && !args.Flag(Build.Name)))
        {
            if (Said("build") is not { Length: > 0 } build)
            {
                if (built == default) throw new ArtException($"the game is not built: {Program} is not there, and art.cfg [moments] has no `build`");
            }
            else
            {
                var made = Outside.Run(game.Root, build, 1200f);
                if (made.Code != 0 || made.Late) throw new ArtException($"the game does not build ({build}, {made.Seconds:0} s), so nothing was filmed; `build=false` films the build that is there:\n{Wrong(made)}");
                File.WriteAllText(Record, Sources(out _));
                key = State(out built, out newer);
            }
        }
        if (built == default) throw new ArtException($"there is no {Program} to film, though `{Said("build")}` was run: art.cfg [moments] `run`, or `exe` where that doesn't name the game itself");
        if (Films().FirstOrDefault(r => r.Key == key && moments.All(m => Filmed.Names(r).Any(n => Fits(m, n)))) is { } kept) return kept;

        var folder = Path.Combine(Folder, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        for (var n = 2; Directory.Exists(folder); n++) folder = $"{folder.Split('_')[0]}_{n}";
        Directory.CreateDirectory(folder);
        var line = Run;
        if (line.Contains("{port}", StringComparison.Ordinal))
            using (var free = new UdpClient(0)) line = line.Replace("{port}", ((System.Net.IPEndPoint)free.Client.LocalEndPoint!).Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var ended = Outside.Run(game.Root, $"{line} --moments \"{folder}\" --moments-of {string.Join(',', moments)}", game.Art.GetFloat("moments", "seconds", 240f));
        var filmed = Reel.Read(folder);
        if (filmed == null || ended.Late)
        {
            Directory.Delete(folder, recursive: true);
            throw new ArtException($"the game made no film{(ended.Late ? $" in {ended.Seconds:0} s and was ended" : $" (exit code {ended.Code}, {ended.Seconds:0} s)")}:\n{Wrong(ended)}");
        }
        var reel = filmed with { Key = key, Built = built, Newer = newer, Filmed = DateTime.UtcNow };
        reel.Write();
        foreach (var old in Films().Skip(KeptFilms)) Directory.Delete(old.Folder, recursive: true);
        return reel;
    }

    private static string Wrong(Outside.Ended ended)
    {
        var lines = ended.Lines;
        var told = lines.Where(l => l.Contains("moments:", StringComparison.Ordinal) || l.Contains("error", StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        return lines.Length == 0 ? "it said nothing (is its log written to the console?)" : string.Join("\n", (told.Length > 0 ? told : lines).TakeLast(6).Select(l => l.Length > 400 ? l[..400] : l));
    }
}
