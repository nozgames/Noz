//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  unused: which of the game's assets nobody uses. Names are followed from the game's code to the assets it names and
//  from those to what they name. A name can also be put together while the game runs: what fits such a beginning or end
//  is told apart from what nothing names. Everything is read as text, so a word that is an asset's name by chance hides
//  one; nothing in use is called unused as long as its name stands somewhere.
//

using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Unused
{
    public static readonly Call Call = new("unused",
        "Which assets of the game nobody uses, of every kind: meshes, clips, effects, sounds, sprites, textures, levels. Followed from the code (`GameAssets.<Kind>.<Name>`, a name in quotes) through every asset that names another. Told apart: what nothing names, what only tests and tools name, and what may be named by a word put together in the code. Nothing is deleted.",
        [
            new("kind", ParamKind.List, "only these, by their files' ends: mesh, wav, vfx3d", Main: true),
            new("code", ParamKind.List, "the folders of the game's code and of other text that names assets (default: src)"),
            new("aside", ParamKind.List, "folders whose code is no use by itself: a part of a path (default: diagnostics, tests)"),
            new("all", ParamKind.Flag, "every name; otherwise the first 40 of a kind"),
        ], Run);

    private static readonly string[] Text_ = [".mesh", ".anim", ".vfx3d", ".vfx", ".level", ".meta", ".sprite", ".kdl", ".json", ".csv", ".cfg", ".txt", ".keys", ".palette", ".lua", ".xml", ".recipe", ".lighting"];
    private static readonly string[] NoAsset = [".meta", ".md", ".txt", ".svg", ".cs"];

    public enum Use { Used, Aside, Maybe, None }

    public sealed record Asset(string Name, string File, long Bytes) { public Use Use = Use.None; public string Why = ""; }

    private static Answer Run(Studio studio, Args args)
    {
        var game = studio.Game;
        var code = args.List("code") is { Length: > 0 } given ? given : ["src"];
        var aside = args.List("aside") is { Length: > 0 } folders ? folders : ["diagnostics", "tests"];
        var own = game.Sources.Where(s => !IsEngine(s)).ToArray();
        var found = Find(own, [.. code.Select(c => Path.GetFullPath(c, game.Root)), .. Tests(game.Root)], aside,
            game.Config.GenerateCs is { Length: > 0 } generated ? Path.GetFullPath(generated, game.Root) : null, [.. game.Config.BinExtensions]);
        var kinds = args.List("kind").Select(k => "." + k.TrimStart('*', '.').ToLowerInvariant()).ToArray();
        if (kinds.Length > 0) found = [.. found.Where(a => kinds.Contains(Path.GetExtension(a.File).ToLowerInvariant()))];
        return new Answer { Text = Tell(found, game.Short, args.Flag("all") ? int.MaxValue : 40) };

        static bool IsEngine(string source) => Directory.Exists(Path.Combine(source, "..", "..", "src", "NoZ.Engine"));
        static string[] Tests(string root) => Directory.Exists(Path.Combine(root, "tests")) ? [Path.Combine(root, "tests")] : [];
    }

    public static string Tell(List<Asset> found, Func<string, string> brief, int most)
    {
        var o = new StringBuilder();
        o.Append($"{found.Count} assets, {found.Count(a => a.Use == Use.Used)} in use\n");
        foreach (var (use, title) in new[]
        {
            (Use.None, "nothing names them"),
            (Use.Aside, "only tests and tools name them"),
            (Use.Maybe, "perhaps by a name put together in the code: look there"),
        })
        {
            var its = found.Where(a => a.Use == use).ToArray();
            if (its.Length == 0) continue;
            o.Append(FormattableString.Invariant($"\n{title}: {its.Length}, {its.Sum(a => a.Bytes) / 1048576.0:0.0} MB\n"));
            foreach (var kind in its.GroupBy(a => Path.GetExtension(a.File).ToLowerInvariant()).OrderByDescending(g => g.Sum(a => a.Bytes)))
            {
                o.Append(FormattableString.Invariant($"  {kind.Key[1..]}: {kind.Count()}, {kind.Sum(a => a.Bytes) / 1048576.0:0.0} MB\n"));
                foreach (var a in kind.OrderBy(a => a.File, StringComparer.OrdinalIgnoreCase).Take(most)) o.Append($"    {brief(a.File)}{(a.Why.Length > 0 ? "   " + a.Why : "")}\n");
                if (kind.Count() > most) o.Append($"    and {kind.Count() - most} more: all=true\n");
            }
        }
        return o.ToString().TrimEnd();
    }

    // sources: the folders of assets. code: of code and other text. aside: parts of paths whose code is no use by itself.
    public static List<Asset> Find(string[] sources, string[] code, string[] aside, string? generated, string[]? bins = null)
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
        var (used, tested, parts, quoted) = (Set(), Set(), Set(), Set());       // parts: "portal_view_"; quoted: every word in quotes
        var classes = generated != null && File.Exists(generated) ? Classes().Matches(File.ReadAllText(generated)).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal) : [];
        foreach (var folder in code.Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true }))
            {
                var extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension != ".cs" && !text.Contains(extension) || known.Contains(file) || file.Equals(generated, StringComparison.OrdinalIgnoreCase)) continue;
                var rest = Path.GetRelativePath(folder, file).Replace('\\', '/');
                if (rest.Split('/') is var way && (way.Contains("obj") || way.Contains("bin") || way.Contains("noz"))) continue;
                var whole = Path.GetFileName(folder) + "/" + rest;
                var to = aside.Any(a => whole.Contains(a + "/", StringComparison.OrdinalIgnoreCase)) ? tested : used;
                var said = File.ReadAllText(file);
                if (extension != ".cs")
                {
                    to.UnionWith(Words(said, names));
                    if (to == used) quoted.UnionWith(Word().Matches(said).Select(m => m.Value));
                    continue;
                }
                foreach (Match m in Tokens().Matches(said))
                {
                    if (m.Groups[2].Success)            // Kind.Name of the generated class, or any where there is none
                    {
                        if ((classes.Count == 0 || classes.Contains(m.Groups[1].Value)) && symbols.TryGetValue(m.Groups[2].Value, out var its)) to.UnionWith(its);
                    }
                    else if (m.Groups[3].Success)
                    {
                        to.UnionWith(Words(m.Groups[3].Value, names));
                        if (to == tested) continue;
                        foreach (var part in Holes().Split(m.Groups[3].Value)) if (part.Length >= 4 && (part[0] == '_' || part[^1] == '_') && part.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) parts.Add(part);
                        quoted.UnionWith(Word().Matches(m.Groups[3].Value).Select(w => w.Value));
                    }
                }
            }
        Follow(used);
        Follow(tested);

        foreach (var asset in assets)
        {
            if (used.Contains(asset.Name)) asset.Use = Use.Used;
            else if (Composed(asset.Name) is { } why) (asset.Use, asset.Why) = (Use.Maybe, why);
            else if (tested.Contains(asset.Name)) asset.Use = Use.Aside;
        }
        return assets;

        void Follow(HashSet<string> from)
        {
            var open = new Stack<string>(from);
            while (open.TryPop(out var name))
                if (links.TryGetValue(name, out var to))
                    foreach (var next in to)
                        if (from.Add(next)) open.Push(next);
        }

        // bell_03 beside a bell_01 or a bell in use; "portal_view_" + name; a name in use + "_broken", or + "_" + "joy".
        string? Composed(string name)
        {
            if (Stem(name) is { Length: > 0 } stem)
            {
                if (used.Contains(stem)) return $"a take of {stem}";
                if (used.FirstOrDefault(u => u.Length > stem.Length && u.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && u[stem.Length..].All(c => char.IsAsciiDigit(c) || c == '_')) is { } sibling) return $"{sibling} is in use";
            }
            for (var at = name.IndexOf('_'); at > 0; at = name.IndexOf('_', at + 1))
            {
                if (parts.Contains(name[..(at + 1)])) return $"\"{name[..(at + 1)]}\" stands in the code";
                if (!used.Contains(name[..at])) continue;
                if (parts.Contains(name[at..])) return $"\"{name[at..]}\" stands in the code, {name[..at]} is in use";
                if (name.Length - at > 3 && quoted.Contains(name[(at + 1)..])) return $"\"{name[(at + 1)..]}\" stands in the code, {name[..at]} is in use";
            }
            return null;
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

    [GeneratedRegex("""//[^\n]*|/\*[\s\S]*?\*/|\b([A-Z]\w*)\s*\.\s*(?=([A-Za-z_]\w*))|"((?:\\.|[^"\\\n])*)"|'(?:\\.|[^'\\])'""")]
    private static partial Regex Tokens();

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Word();

    [GeneratedRegex("""\{[^{}]*\}""")]
    private static partial Regex Holes();

    [GeneratedRegex("""static (?:partial )?class (\w+)""")]
    private static partial Regex Classes();
}
