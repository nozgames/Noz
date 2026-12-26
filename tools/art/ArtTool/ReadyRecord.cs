//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `ready` keeps beside a mesh (zebra.ready) or a clip (run.zebra.ready), in git with it, once somebody accepted, saw or kept something: text, a line a thing, sorted, so
//  that two branches' go together line by line.
//
//      subject zebra
//      part rig 90c1d2e4b5a63f2a                                   what was asked, and the mark of all it was asked of
//      row rig.pinched.LeftArm part=rig state=open size="84px" says="..."
//      accept rig.pinched.LeftArm size="84px" why="..." by="..." from="..." on=2026-12-25
//      seen look.faces saw="..." picture="..." by="..." maker=yes ... asked=1 of="assets/zebra.mesh 3f2a90c1d2e4b5a6; art.cfg#dress 77c0.."      the
//                                                                  question's number, and the files it was said of with their marks then
//      file assets/zebra.mesh 3f2a90c1d2e4b5a6 broken,rig          a file, its mark, and which parts were asked of it
//

using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Words: the reason, or what was seen. Of: the files it was said of, each with its mark then: it holds as long as none of them is another, whatever else the
// tool asks by now. Asked: the number of the question it answers (ReadyRow.Asked), 0 in what an older tool wrote. Maker: whoever said it works where it was made.
public sealed record ReadySaid(string Id, bool Seen, string Words, string By)
{
    public string From = "", On = "", Picture = "", Unit = "";
    public (string Path, string Mark)[] Of = [];
    public bool Lapsed;                                // an older tool wrote it, and it held no more then: its mark is kept
    public string Mark = "", Held = "";                // as that one wrote them: of all of its part's files, and of the row's own
    public int Asked;
    public bool Maker;
    public float Size;
    public Vector3? At;
}

public sealed class ReadyRecord
{
    public const string Extension = ".ready";
    private const string NoMore = "look.game";          // a row older tools asked of every mesh, and what was said of it: read and left out

    public string Subject = "", Wrong = "";             // Wrong: a line nobody wrote so, as a merge leaves them
    public readonly SortedDictionary<string, string> Parts = new(StringComparer.Ordinal);
    public readonly List<(string Part, ReadyRow Row)> Rows = [];
    public readonly List<ReadySaid> Said = [];
    public readonly SortedDictionary<string, (string Mark, SortedSet<string> Parts)> Files = new(StringComparer.Ordinal);

    public void File(string path, string mark, string part)
    {
        if (!Files.TryGetValue(path, out var its)) Files[path] = its = (mark, new(StringComparer.Ordinal));
        its.Parts.Add(part);
    }

    public IEnumerable<string> Paths(string part) => Files.Where(f => f.Value.Parts.Contains(part) && !f.Key.Contains('#')).Select(f => f.Key);

    // The files whose change ends what is said of a row now: its own; without them, where no size says what was accepted, all its part was asked of.
    public (string Path, string Mark)[] About(string part, ReadyRow row, bool seen) =>
        row.Held.Length > 0 ? [.. row.Held.Order(StringComparer.Ordinal).Select(f => (f, Files.TryGetValue(f, out var its) ? its.Mark : "-"))] : seen || row.Size <= 0f ? AskedOf(part) : [];

    public (string Path, string Mark)[] AskedOf(string part) => [.. Files.Where(f => f.Value.Parts.Contains(part)).Select(f => (f.Key, f.Value.Mark))];

    // What an older tool wrote of a row holds one mark of all its part's files and of the part's rule: read as the files it was said of, where they are those of this record.
    private void Older(ReadySaid said)
    {
        if (said.Asked > 0 || said.Mark.Length == 0 && said.Held.Length == 0) return;
        if (Rows.Find(r => r.Row.Id == said.Id) is not { Row: { } row } its) { said.Lapsed = true; return; }
        if (said.Mark.Length > 0)
        {
            var files = AskedOf(its.Part);
            if (said.Mark != Parts[its.Part] && !ReadyMarks.IsOfAnyRule(files, said.Mark)) said.Lapsed = true; else said.Of = files;
        }
        else
        {
            var own = About(its.Part, row, said.Seen);
            if (row.Held.Length == 0 || said.Held != ReadyMarks.Together(own, 0)) said.Lapsed = true; else said.Of = own;
        }
    }

    // ---- the text ----

    public static ReadyRecord Load(string path)
    {
        var record = new ReadyRecord();
        if (!System.IO.File.Exists(path)) return record;
        foreach (var line in System.IO.File.ReadAllLines(path))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            try { record.Read(line); }
            catch (Exception e) when (e is FormatException or IndexOutOfRangeException or ArgumentException or KeyNotFoundException) { record.Wrong = line.Length > 60 ? line[..60] + "..." : line; }
        }
        record.Rows.RemoveAll(r => !record.Parts.ContainsKey(r.Part) || r.Row.Id == NoMore);
        record.Said.RemoveAll(s => s.Id == NoMore);
        foreach (var said in record.Said) record.Older(said);
        return record;
    }

    private static readonly Regex Entry = new(@"(\w+)=(?:""([^""]*)""|(\S+))", RegexOptions.CultureInvariant);

    private void Read(string line)
    {
        var words = line.Split(' ', 4);
        var its = Entry.Matches(line).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value);
        string Of(string name) => its.GetValueOrDefault(name) ?? "";
        switch (words[0])
        {
            case "subject": Subject = words[1]; break;
            case "part": Parts[words[1]] = words[2]; break;
            case "file":
                // A path may have spaces of its own.
                var ends = line.Split(' ');
                Files[string.Join(' ', ends[1..^2])] = (ends[^2], new SortedSet<string>(ends[^1].Split(','), StringComparer.Ordinal));
                break;
            case "row":
                var (size, unit) = Sized(Of("size"));
                Rows.Add((Of("part"), new ReadyRow
                {
                    Id = words[1], State = Enum.Parse<ReadyState>(Of("state"), true), Says = Of("says"), Past = Of("past") is { Length: > 0 } past ? Number(past) : 0f, Size = size, Unit = unit, At = Place(Of("at")),
                    Try = Of("try").Replace('`', '"'), Picture = Of("picture").Replace('`', '"'), Shots = Of("shots"), Asked = Of("asked") is { Length: > 0 } asked ? int.Parse(asked, CultureInfo.InvariantCulture) : 1, Since = Of("since"), Firm = Of("firm") == "yes", Fresh = Of("fresh") == "yes", Held = Of("held").Split(',', StringSplitOptions.RemoveEmptyEntries),
                }));
                break;
            case "accept" or "seen":
                (size, unit) = Sized(Of("size"));
                Said.Add(new ReadySaid(words[1], words[0] == "seen", Of(words[0] == "seen" ? "saw" : "why"), its["by"]) { From = Of("from"), On = Of("on"), Picture = Of("picture"), Mark = Of("mark"), Held = Of("held"), Asked = Of("asked") is { Length: > 0 } answered ? int.Parse(answered, CultureInfo.InvariantCulture) : 0,
                    Of = [.. Of("of").Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(f => (f[..f.LastIndexOf(' ')], f[(f.LastIndexOf(' ') + 1)..]))], Maker = Of("maker") == "yes", Size = size, Unit = unit, At = Place(Of("at")) });
                break;
            default: throw new FormatException(line);
        }
    }

    // As they are told and numbered: by what is written of each, so that `accept=3` and `mend=3` mean the third that was shown.
    public IEnumerable<(string Part, ReadyRow Row)> Ranked => Rows.OrderByDescending(r => Number(Past(r.Row))).ThenBy(r => r.Row.Id, StringComparer.Ordinal).ThenBy(r => r.Part, StringComparer.Ordinal);
    private static string Past(ReadyRow row) => FormattableString.Invariant($"{MathF.Min(row.Past, 9999f):0.##}");

    private static float Number(string text) => float.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static (float, string) Sized(string text) => Regex.Match(text, @"^([0-9.]+)(.*)$") is { Success: true } m ? (Number(m.Groups[1].Value), m.Groups[2].Value) : (0f, "");
    private static Vector3? Place(string text) => text.Split(',') is { Length: 3 } p ? new Vector3(Number(p[0]), Number(p[1]), Number(p[2])) : null;

    public void Save(string path)
    {
        var text = new StringBuilder($"# Written by `ready {Subject}`, not by hand: accept= and seen= write here too.\nsubject {Subject}\n");
        foreach (var (id, mark) in Parts) text.Append($"part {id} {mark}\n");
        foreach (var (part, row) in Rows.OrderBy(r => r.Row.Id, StringComparer.Ordinal).ThenBy(r => r.Part, StringComparer.Ordinal))
        {
            text.Append($"row {row.Id} part={part} state={row.State.ToString().ToLowerInvariant()}");
            Put("size", Size(row.Size, row.Unit));
            if (row.Past > 0f) text.Append($" past={Past(row)}");
            Put("at", At(row.At));
            Put("says", Ready.One(row.Says));
            Put("try", row.Try.Replace('"', '`'));
            Put("picture", row.Picture.Replace('"', '`'));
            Put("shots", row.Shots);
            Put("held", string.Join(',', row.Held));
            if (row.Asked > 1) text.Append($" asked={row.Asked}");
            Put("since", row.Since);
            if (row.Firm) text.Append(" firm=yes");
            if (row.Fresh) text.Append(" fresh=yes");
            text.Append('\n');
        }
        foreach (var said in Said.OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            text.Append($"{(said.Seen ? "seen" : "accept")} {said.Id}");
            Put("size", Size(said.Size, said.Unit));
            Put("at", At(said.At));
            Put(said.Seen ? "saw" : "why", said.Words);
            Put("picture", said.Picture);
            Put("by", said.By.Replace('"', '\''));
            Put("from", said.From);
            if (said.Maker) text.Append(" maker=yes");
            text.Append($" on={said.On}");
            // What held no more as an older tool wrote it stays so.
            if (said.Lapsed) { Put("mark", said.Mark); Put("held", said.Held); }
            else
            {
                if (said.Asked > 0 || said.Of.Length > 0) text.Append($" asked={Math.Max(said.Asked, 1)}");
                Put("of", string.Join("; ", said.Of.Select(f => $"{f.Path} {f.Mark}")));
            }
            text.Append('\n');
        }
        foreach (var (file, (mark, parts)) in Files) text.Append($"file {file} {mark} {string.Join(',', parts)}\n");
        // Nothing new: the file keeps its time, and git its peace.
        if (System.IO.File.Exists(path) && System.IO.File.ReadAllText(path).Replace("\r\n", "\n") == text.ToString()) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var beside = path + ".new";
        System.IO.File.WriteAllText(beside, text.ToString());
        Draft.Put(beside, path);

        void Put(string name, string value) { if (value.Length > 0) text.Append($" {name}=\"{value}\""); }
        static string At(Vector3? at) => at is { } p ? FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###},{p.Z:0.###}") : "";
        static string Size(float size, string unit) => size > 0f ? FormattableString.Invariant($"{size:0.###}{unit}") : "";
    }
}

// The marks of a run's files, each read once.
public sealed class ReadyMarks(Game game, Drafts? drafts)
{
    private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);
    // Read once: a draft reads its files each time it is asked, and a run asks for some hundred names.
    private readonly (string Path, string Current, string Text)[] _drafts = drafts == null ? [] : [.. drafts.Unsaved().Select(d => (d.Path, Current: Path.GetFullPath(d.Current))).Select(d => (d.Path, d.Current, System.IO.File.ReadAllText(d.Current)))];

    // As the record names it: from the game's folder; a draft's own file as what it is a draft of.
    public string Named(string path)
    {
        if (path.StartsWith("art.cfg#", StringComparison.Ordinal) || path == Turned) return path;
        var full = Path.GetFullPath(Path.Combine(game.Root, path));
        return game.Short(_drafts.FirstOrDefault(d => d.Current.Equals(full, StringComparison.OrdinalIgnoreCase)).Path ?? full);
    }

    public string Of(string named)
    {
        if (_known.TryGetValue(named, out var mark)) return mark;
        if (named == Turned) return _known[named] = Hash($"island_weights = {(game.Config.IslandWeights ? "mean" : "off")}");
        if (named.StartsWith("art.cfg#", StringComparison.Ordinal))
        {
            // `art.cfg#ready mesh zebra*#menu`: one line of one section.
            var (section, line) = named["art.cfg#".Length..].Split('#', 2) is { Length: 2 } two ? (two[0], two[1]) : (named["art.cfg#".Length..], "");
            if (line.Length > 0) return _known[named] = Hash($"[{section}] {line} = {game.Art.GetString(section, line, "")}");
            var groups = game.Art.GetGroups().Where(g => g.Equals(section, StringComparison.OrdinalIgnoreCase) || g.StartsWith(section + " ", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal);
            mark = Hash(string.Join('\n', groups.SelectMany(g => game.Art.GetKeys(g).Order(StringComparer.Ordinal).Select(k => $"[{g}] {k} = {game.Art.GetString(g, k, "")}"))));
        }
        else
        {
            var full = Path.GetFullPath(Path.Combine(game.Root, named));
            // What isn't saved yet counts as it is: once it is saved, the mark is the file's.
            mark = _drafts.FirstOrDefault(d => d.Path.Equals(full, StringComparison.OrdinalIgnoreCase)).Text is { } text ? Hash(text) : OfFile(full);
        }
        return _known[named] = mark;
    }

    // Among a part's files while the project's planes turn as one (editor.cfg [mesh] island_weights) and one of its meshes has such: without the
    // setting nothing names it, so what was kept before there was one still holds.
    public const string Turned = "editor.cfg#mesh#island_weights";

    public bool Turns(IEnumerable<string> named) => game.Config.IslandWeights && named.Any(f => f.EndsWith(MeshFile.Extension, StringComparison.OrdinalIgnoreCase) && HasIslands(f));

    private readonly Dictionary<string, bool> _islands = new(StringComparer.Ordinal);

    private bool HasIslands(string named)
    {
        if (_islands.TryGetValue(named, out var has)) return has;
        var full = Path.GetFullPath(Path.Combine(game.Root, named));
        var text = _drafts.FirstOrDefault(d => d.Path.Equals(full, StringComparison.OrdinalIgnoreCase)).Text ?? (System.IO.File.Exists(full) ? System.IO.File.ReadAllText(full) : "");
        return _islands[named] = text.Contains("island_normals", StringComparison.Ordinal);
    }

    private static readonly ConcurrentDictionary<string, (string Mark, string Text)> _texts = new(StringComparer.OrdinalIgnoreCase);

    // By what it says and not by its line ends, which differ from checkout to checkout.
    public static string OfFile(string path)
    {
        var mark = MeshConvert.FileMark.Of(path);
        if (mark == "-") return mark;
        if (_texts.TryGetValue(path, out var known) && known.Mark == mark) return known.Text;
        var bytes = System.IO.File.ReadAllBytes(path);
        var n = 0;
        for (var i = 0; i < bytes.Length; i++) if (bytes[i] != '\r' || i + 1 == bytes.Length || bytes[i + 1] != '\n') bytes[n++] = bytes[i];
        var text = Hash(bytes.AsSpan(0, n));
        _texts[path] = (mark, text);
        return text;
    }

    public static string Together(IEnumerable<(string Path, string Mark)> files, int rule) => Hash($"{rule}\n" + string.Join('\n', files.Select(f => $"{f.Path} {f.Mark}")));

    // Whether a mark is of these files, by whichever rule of a part a tool had: ReadyPart.Rule, and those of a shared clip's bodies.
    public static bool IsOfAnyRule((string, string)[] files, string mark) => Enumerable.Range(0, 200).Any(rule => Together(files, rule) == mark);

    public static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")));
    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();
}

// Whoever says something of a mesh may have made it: git knows on which branch its files were changed last, and an agent works on one of its
// own. That is all it knows: two who share a branch are one, one who takes another branch is not found out, and what was changed
// on main itself is nobody's. `by` is what they say themselves.
public static class ReadyMaker
{
    private static string MainOf(Func<string[], string> git) => new[] { "origin/main", "main", "origin/master", "master" }.FirstOrDefault(b => git(["rev-parse", "--verify", "--quiet", b]).Length > 0) ?? "";

    // What a change is held against: the last commit; on a branch of one's own the one it began at, for its commits are the maker's work as much as what lies uncommitted.
    public static string Before(string root)
    {
        string Git(params string[] words) => MeshPast.Git(root, words) is (0, var text, _) ? text.Trim() : "";
        return Git("symbolic-ref", "--short", "-q", "HEAD") is not ("" or "main" or "master") && MainOf(Git) is { Length: > 0 } main && Git("merge-base", "HEAD", main) is { Length: > 0 } began ? began : "HEAD";
    }

    public static (string Branch, bool Maker) Who(string root, string record, IEnumerable<string> files)
    {
        string Git(params string[] words) => MeshPast.Git(root, words) is (0, var text, _) ? text.Trim() : "";
        var here = Git("symbolic-ref", "--short", "-q", "HEAD");
        if (here.Length == 0) return ("", false);
        // Only the mesh's or the clip's own: the parent of all bodies is everybody's.
        var name = Path.GetFileName(record).Split('.')[0];
        string[] own = [.. files.Where(f => Path.GetFileName(f).Split('.')[0].Equals(name, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(f))];
        if (own.Length == 0) return (here, false);
        if (Git(["status", "--porcelain", "--", .. own]).Length > 0) return (here, true);
        var last = Git(["log", "-1", "--format=%H", "--", .. own]);
        var main = MainOf(Git);
        if (last.Length == 0 || main.Length == 0 || here is "main" or "master") return (here, false);
        if (MeshPast.Git(root, "merge-base", "--is-ancestor", last, main).Code != 0)
            // One that takes another's branch into its own didn't make what came with it.
            return (here, Git("rev-list", "--first-parent", $"{main}..HEAD").Split('\n').Any(c => c.Trim() == last));
        // On main since: by a merge that names the branch, where there was one.
        var merged = Git("log", "--merges", "--ancestry-path", "--reverse", "--format=%s", $"{last}..{main}").Split('\n')[0];
        return (here, merged.Contains($"'{here}'", StringComparison.Ordinal));
    }
}
