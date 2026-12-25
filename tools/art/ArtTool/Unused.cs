//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  unused: which of the game's assets nobody uses. Names are followed from the game's code to the assets it names and
//  from those to what they name. A name can also be put together while the game runs (CodeNames.cs): whatever fits one,
//  whatever fills its holes, may be in use, and the line of code is told. Everything is read as text, so a word that is an
//  asset's name by chance hides one. Somebody deletes by this: a wrong "may be in use" costs a look, a wrong "nothing names
//  it" costs an asset, so every doubt goes to the first.
//

using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Unused
{
    public static readonly Call Call = new("unused",
        "Which assets of the game nobody uses, of every kind: meshes, clips, effects, sounds, sprites, textures, levels. Followed from the code (`GameAssets.<Kind>.<Name>`, a name in quotes) through every asset that names another. Told apart: what nothing names, what only tests and tools name, and what a name put together in the code may mean, by the line that puts it together. Nothing is deleted.",
        [
            new("kind", ParamKind.List, "only these, by their files' ends: mesh, wav, vfx3d", Main: true),
            new("code", ParamKind.List, "the folders of the game's code and of other text that names assets (default: src)"),
            new("aside", ParamKind.List, "folders whose code is no use by itself: a part of a path (default: diagnostics, tests)"),
            new("all", ParamKind.Flag, "every name; otherwise the first 40 of a kind or a line"),
        ], Run);

    private static readonly string[] Text_ = [".mesh", ".anim", ".vfx3d", ".vfx", ".level", ".meta", ".sprite", ".kdl", ".json", ".csv", ".cfg", ".txt", ".keys", ".palette", ".lua", ".xml", ".recipe", ".lighting"];
    private static readonly string[] NoAsset = [".meta", ".md", ".txt", ".svg", ".cs"];

    public enum Use { Used, Aside, Maybe, Unlikely, None }    // Unlikely: only a name that is nearly all holes fits it, and the code does not speak of it

    public sealed record Asset(string Name, string File, long Bytes) { public Use Use = Use.None; public string By = "", Why = ""; }     // By: the line of code or the like, for many; Why: of this one

    private static Answer Run(Studio studio, Args args)
    {
        var game = studio.Game;
        var code = args.List("code") is { Length: > 0 } given ? given : ["src"];
        var aside = args.List("aside") is { Length: > 0 } folders ? folders : ["diagnostics", "tests"];
        var own = game.Sources.Where(s => !IsEngine(s)).ToArray();
        var engine = game.Sources.Where(IsEngine).Select(s => Path.GetFullPath(Path.Combine(s, "..", "..", "src"))).Distinct().Where(Directory.Exists)
            .SelectMany(Directory.GetDirectories).Where(d => !d.Contains("Editor") && Path.GetFileName(d) is not ("Hosts" or "NoZ.Generators")).ToArray();
        var found = Find(own, [.. code.Select(c => Path.GetFullPath(c, game.Root)), .. Beside(game.Root)], [.. aside, "tools"],
            game.Config.GenerateCs is { Length: > 0 } generated ? Path.GetFullPath(generated, game.Root) : null, [.. game.Config.BinExtensions], engine, game.Root);
        var kinds = args.List("kind").Select(k => "." + k.TrimStart('*', '.').ToLowerInvariant()).ToArray();
        if (kinds.Length > 0) found = [.. found.Where(a => kinds.Contains(Path.GetExtension(a.File).ToLowerInvariant()))];
        return new Answer { Text = Tell(found, game.Short, args.Flag("all") ? int.MaxValue : 40) };

        static bool IsEngine(string source) => Directory.Exists(Path.Combine(source, "..", "..", "src", "NoZ.Engine"));
        static IEnumerable<string> Beside(string root) => new[] { "tests", "tools" }.Select(f => Path.Combine(root, f)).Where(Directory.Exists);
    }

    public static string Tell(List<Asset> found, Func<string, string> brief, int most)
    {
        var o = new StringBuilder();
        o.Append($"{found.Count} assets, {found.Count(a => a.Use == Use.Used)} in use\n");
        foreach (var (use, title) in new[]
        {
            (Use.None, "nothing names them"),
            (Use.Aside, "only tests and tools name them"),
            (Use.Unlikely, "probably not in use, look each one up"),
            (Use.Maybe, "perhaps in use, by a name put together in the code: look at the line"),
        })
        {
            var its = found.Where(a => a.Use == use).ToArray();
            if (its.Length == 0) continue;
            o.Append(FormattableString.Invariant($"\n{title}: {its.Length}, {its.Sum(a => a.Bytes) / 1048576.0:0.0} MB\n"));
            if (use == Use.Unlikely)
            {
                var lines = its.SelectMany(a => a.By.Split('\n')).Where(l => l.Length > 0).GroupBy(l => l).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key).ToArray();
                o.Append($"  Only these lines fit, which fit nearly any name; no word of the asset's stands near them, or one stands nowhere in the code:\n    {string.Join("\n    ", lines.Take(12))}\n");
                if (lines.Length > 12) o.Append($"    and {lines.Length - 12} more\n");
            }
            foreach (var group in its.GroupBy(a => use == Use.Maybe ? a.By : Path.GetExtension(a.File).ToLowerInvariant()[1..]).OrderByDescending(g => g.Sum(a => a.Bytes)))
            {
                o.Append(FormattableString.Invariant($"  {group.Key}: {group.Count()}, {group.Sum(a => a.Bytes) / 1048576.0:0.0} MB\n"));
                foreach (var a in group.OrderBy(a => a.File, StringComparer.OrdinalIgnoreCase).Take(most)) o.Append($"    {brief(a.File)}{(a.Why.Length > 0 ? "   " + a.Why : "")}\n");
                if (group.Count() > most) o.Append($"    and {group.Count() - most} more: all=true\n");
            }
        }
        return o.ToString().TrimEnd();
    }

    // sources: the folders of assets. code: of code and other text. aside: parts of paths whose code is no use by itself.
    // engine: code that names no asset of the game's, and may put a name together (a "_broken" behind a mesh's). Its other
    // words say nothing of the game's assets: the answer must not turn on a word that happens to stand there.
    public static List<Asset> Find(string[] sources, string[] code, string[] aside, string? generated, string[]? bins = null, string[]? engine = null, string root = "")
    {
        var files = sources.SelectMany(s => Directory.EnumerateFiles(s, "*", SearchOption.AllDirectories)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var known = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // What the importer takes has a .meta beside it; clips are read by their meshes.
        var assets = files.Where(f => !NoAsset.Contains(Path.GetExtension(f).ToLowerInvariant()) && (known.Contains(f + ".meta") || f.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)))
            .Select(f => new Asset(Path.GetFileNameWithoutExtension(f), f, new FileInfo(f).Length)).ToList();
        var names = assets.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var symbols = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
            if (symbols.TryGetValue(Symbol(name), out var same)) same.Add(name);
            else symbols[Symbol(name)] = [name];

        // A level asks for crow_caw and gets a take of it, crow_caw_01 or _02.
        foreach (var name in names.ToArray()) if (Stem(name) is { Length: >= 3 } stem) names.Add(stem);

        // The names each asset's own files have in them: x.mesh, x.mesh.meta, x.keys all speak for x.
        string[] text = [.. Text_, .. bins ?? []];
        var links = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(files.Where(f => text.Contains(Path.GetExtension(f).ToLowerInvariant())), new ParallelOptions { MaxDegreeOfParallelism = 4 }, file =>
        {
            var words = Words(File.ReadAllText(file), names);
            var name = Path.GetFileName(file);
            name = name[..(name.IndexOf('.') is > 0 and var dot ? dot : name.Length)];
            lock (links)
            {
                if (!links.TryGetValue(name, out var all)) links[name] = all = new(StringComparer.OrdinalIgnoreCase);
                all.UnionWith(words);
            }
        });

        static HashSet<string> Set() => new(StringComparer.OrdinalIgnoreCase);
        var (used, tested, quoted, spoken) = (Set(), Set(), Set(), Set());      // quoted: every word in quotes; spoken: what the code's words are made of
        var (patterns, asidePatterns) = (new Dictionary<string, NamePattern>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, NamePattern>(StringComparer.OrdinalIgnoreCase));
        var speaks = new Dictionary<NamePattern, HashSet<string>>();            // a loose one, and what the strings of its file are made of
        var heard = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);       // an identifier that is an asset's name, and where
        var classes = generated != null && File.Exists(generated) ? Classes().Matches(File.ReadAllText(generated)).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal) : [];
        var read = code.Where(Directory.Exists).SelectMany(folder => Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true }).Select(file => (folder, file, engine: false)))
            .Concat((engine ?? []).SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories).Select(file => (folder, file, engine: true))));
        if (root.Length > 0) read = read.Concat(Directory.EnumerateFiles(root, "*.cfg").Select(file => (root, file, engine: false)));      // editor.cfg, art.cfg: tools
        Parallel.ForEach(read, new ParallelOptions { MaxDegreeOfParallelism = 4 }, one =>
        {
            var (folder, file, isEngine) = one;
            var extension = Path.GetExtension(file).ToLowerInvariant();
            var script = extension is ".py" or ".sh" or ".cmd" or ".ps1";
            if (extension != ".cs" && !script && !text.Contains(extension) || known.Contains(file) || file.Equals(generated, StringComparison.OrdinalIgnoreCase)) return;
            var rest = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (rest.Split('/') is var way && (way.Contains("obj") || way.Contains("bin") || way.Contains("noz") || way.Contains("artifacts"))) return;
            var whole = Path.GetFileName(folder) + "/" + rest;
            var isAside = script || folder == root || aside.Any(a => whole.Contains(a + "/", StringComparison.OrdinalIgnoreCase));
            var said = File.ReadAllText(file);
            if (extension != ".cs")
            {
                var its = Words(said, names);
                lock (used)
                {
                    (isAside ? tested : used).UnionWith(its);
                    if (isAside) return;
                    foreach (Match m in Word().Matches(said)) { quoted.Add(m.Value); Speak(m.Value); }
                }
                return;
            }
            var names_ = CodeNames.Read(said, root.Length > 0 && file.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? Path.GetRelativePath(root, file).Replace('\\', '/') : whole);
            lock (used)
            {
                HashSet<string>? near = null;
                foreach (var pattern in names_.Patterns)
                {
                    var (all, key) = (isAside ? asidePatterns : patterns, string.Join('*', pattern.Parts) + (pattern.Exact ? "!" : ""));
                    if (pattern.Loose && !isAside)
                    {
                        speaks[pattern] = near ??= names_.Strings.SelectMany(s => Pieces().Matches(s)).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!all.TryGetValue(key, out var other) || First(pattern.Where, other.Where)) all[key] = pattern;
                }
                if (isEngine) return;
                if (!isAside)
                {
                    foreach (var (word, _) in names_.Words) Speak(word);
                    foreach (var words in names_.Strings) foreach (Match m in Word().Matches(words)) { quoted.Add(m.Value); Speak(m.Value); }
                }
                var to = isAside ? tested : used;
                foreach (var words in names_.Strings) to.UnionWith(Words(words, names));
                // Kind.Name of the generated class, or any where there is none.
                foreach (var (kind, name) in names_.Members)
                    if ((classes.Count == 0 ? char.IsAsciiLetterUpper(kind[0]) : classes.Contains(kind)) && symbols.TryGetValue(name, out var its)) to.UnionWith(its);
                if (isAside) return;
                foreach (var (word, at) in names_.Words)
                    if (symbols.TryGetValue(word, out var its))
                        foreach (var name in its) if (!heard.TryGetValue(name, out var other) || First(names_.Where(at), other)) heard[name] = names_.Where(at);
            }
        });
        Follow(used);
        Follow(tested);

        // The surest first, then as they are called: the same answer every time.
        var sorted = Sorted(patterns);
        var sortedAside = Sorted(asidePatterns);
        NamePattern[] loose = [.. speaks.Keys.OrderBy(p => p.Weak).ThenBy(p => p.Where, StringComparer.Ordinal).ThenByDescending(p => p.Says.Length)];
        Parallel.ForEach(assets, new ParallelOptions { MaxDegreeOfParallelism = 4 }, asset =>
        {
            var name = asset.Name;
            if (used.Contains(name)) asset.Use = Use.Used;
            else if (Fitting(sorted, name) is { } p) (asset.Use, asset.By, asset.Why) = (Use.Maybe, $"{p.Where}  {p.Says}", Unheard(name));
            else if (Known(name) is { } why) (asset.Use, asset.By, asset.Why) = (Use.Maybe, "its name, or most of it, stands in the code", why);
            else if (Loosely(name) is var (use, line)) (asset.Use, asset.By, asset.Why) = (use, line, Unheard(name));
            else if (tested.Contains(name)) asset.Use = Use.Aside;
            else if (Fitting(sortedAside, name) is { } q) (asset.Use, asset.Why) = (Use.Aside, $"perhaps, {q.Where}  {q.Says}");
        });

        // What may be in use may use others.
        foreach (var (from, to) in new[] { (Use.Maybe, Use.Maybe), (Use.Unlikely, Use.Unlikely), (Use.Aside, Use.Aside) })
        {
            var open = new Stack<string>(assets.Where(a => a.Use == from).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase));
            while (open.TryPop(out var name))
            {
                if (!links.TryGetValue(name, out var its)) continue;
                foreach (var asset in assets.Where(a => (a.Use == Use.None || a.Use == Use.Aside && from != Use.Aside || a.Use == Use.Unlikely && from == Use.Maybe) && its.Contains(a.Name)))
                {
                    (asset.Use, asset.By, asset.Why) = (to, to == Use.Maybe ? "named by an asset that is perhaps in use" : "", $"{name} names it");
                    open.Push(asset.Name);
                }
            }
        }
        return assets;

        // (The files are read in any order.)
        static bool First(string where, string other) => string.CompareOrdinal(where, other) < 0;

        void Speak(string word) { foreach (var part in Spoken().EnumerateMatches(word)) spoken.Add(word.Substring(part.Index, part.Length)); }

        static NamePattern[] Sorted(Dictionary<string, NamePattern> from) => [.. from.Values.OrderBy(p => p.Weak).ThenByDescending(p => p.Letters).ThenBy(p => p.Where, StringComparer.Ordinal)];

        NamePattern? Fitting(NamePattern[] from, string name) => Array.Find(from, p => p.Fits(name, word => used.Contains(word) || quoted.Contains(word)));

        // Of the lines that fit nearly every name the one whose file knows most of this one ("block", "2"). None does:
        // the lines, all together.
        (Use, string)? Loosely(string name)
        {
            var its = loose.Where(p => p.Fits(name, word => used.Contains(word) || quoted.Contains(word))).ToArray();
            if (its.Length == 0) return null;
            var pieces = Pieces().Matches(name).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var best = its.MaxBy(p => pieces.Count(w => speaks[p].Contains(w)))!;
            if (best.Weak || pieces.Any(w => speaks[best].Contains(w)))
            {
                // arena_block_2 where the line's file has "block_2" and nothing says "arena": that one may come from a file.
                var missing = Missing(name);
                var others = pieces.Where(w => !missing.Contains(w, StringComparer.OrdinalIgnoreCase)).ToArray();
                var likely = missing.Length == 0 || missing.Length == 1 && others.Count(speaks[best].Contains) >= 2
                    && others.All(w => speaks[best].Contains(w) || w.Length == 1 || char.IsAsciiDigit(w[0]));      // (a take's letter or number is counted)
                return (likely ? Use.Maybe : Use.Unlikely, $"{best.Where}  {best.Says}");
            }
            its = [.. its.Where(p => !p.Weak).DistinctBy(p => p.Where)];
            return (Use.Unlikely, string.Join('\n', its.Select(p => $"{p.Where}  {p.Says}")));
        }

        // For whoever looks: what of the name nothing in the code says. It may still come from a file or a number.
        string[] Missing(string name) => [.. Spoken().Matches(name).Select(m => m.Value).Where(w => w.Length >= 3 && !spoken.Contains(w))];

        string Unheard(string name)
        {
            var missing = Missing(name);
            string[] says = [.. tested.Contains(name) ? ["tests or tools name it"] : Array.Empty<string>(), .. missing.Length > 0 ? [$"the code has no \"{string.Join("\", \"", missing)}\""] : Array.Empty<string>()];
            return says.Length > 0 ? $"({string.Join("; ", says)})" : "";
        }

        void Follow(HashSet<string> from)
        {
            var open = new Stack<string>(from);
            while (open.TryPop(out var name))
                if (links.TryGetValue(name, out var to))
                    foreach (var next in to)
                        if (from.Add(next)) open.Push(next);
        }

        // bell_03 beside a bell_01 or a bell in use; a name in use + "_" + "joy"; an enum's Bell, which ToString makes a name.
        string? Known(string name)
        {
            if (Stem(name) is { Length: > 0 } stem)
            {
                if (used.Contains(stem)) return $"a take of {stem}";
                if (used.Where(u => u.Length > stem.Length && u.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && u[stem.Length..].All(c => char.IsAsciiDigit(c) || c == '_')).Min() is { } sibling) return $"{sibling} is in use";
            }
            for (var at = name.IndexOf('_'); at > 0; at = name.IndexOf('_', at + 1))
                if (used.Contains(name[..at]) && quoted.Contains(name[(at + 1)..])) return $"\"{name[(at + 1)..]}\" stands in the code, {name[..at]} is in use";
            return heard.TryGetValue(name, out var where) ? $"a word like it at {where}" : null;
        }
    }

    // Without the number at its end; "" when it has none.
    private static string Stem(string name)
    {
        var stem = name.AsSpan().TrimEnd("0123456789");
        return stem.Length < name.Length ? stem.TrimEnd('_').ToString() : "";
    }

    // The generated class spells pot_broken PotBroken.
    private static string Symbol(string name) => name.Replace("_", "").Replace("-", "").Replace(" ", "");

    // The words of a text that are names; a name can have a dash or a point in it, and be a file's in a path.
    private static HashSet<string> Words(string text, HashSet<string> names)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var look = names.GetAlternateLookup<ReadOnlySpan<char>>();
        var at = 0;
        while (at < text.Length)
        {
            if (!Letter(text[at])) { at++; continue; }
            var end = at;
            while (end < text.Length && (Letter(text[end]) || text[end] is '-' or '.')) end++;
            var word = text.AsSpan(at, end - at);
            at = end;
            if (char.IsAsciiDigit(word[0]) && word.IndexOfAnyExceptInRange('.', '9') < 0) continue;       // most of a mesh
            while (true)
            {
                if (look.TryGetValue(word, out var name)) found.Add(name);
                var dot = word.LastIndexOf('.');
                if (dot <= 0) break;
                word = word[..dot];
            }
        }
        return found;

        static bool Letter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
    }

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Word();

    // What stands between the lines of a name: block_2_b: block, 2, b.
    [GeneratedRegex("[A-Za-z]+|[0-9]+")]
    private static partial Regex Pieces();

    // BigCart_two: Big, Cart, two.
    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z]?[a-z]+")]
    private static partial Regex Spoken();

    [GeneratedRegex("""static (?:partial )?class (\w+)""")]
    private static partial Regex Classes();
}
