//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Drive;

// The docs check, the staleness list and the generated parts of the docs (docs/README.md "Keeping
// the docs current"). Plain file reading, no game and no engine: `docs check` (and the test
// DocsCheckTests) fails with one line per problem, each saying how to fix it; `docs stale` lists
// the docs whose code changed since the doc did (from git; informational); `docs generate`
// rewrites the generated blocks.
//
// What the check holds:
//  - every citation of a doc with a section, `docs/x.md "Section"` or `README.md "A", "B"`, in the
//    code, tests, tools, scripts, CLAUDE.md, AGENTS.md, the design site's pages and the docs, names
//    a file that exists and a heading in it (a heading that starts with the cited words counts);
//  - every path to a .md file named anywhere in them exists, and every bare `x.md` names a file
//    that exists somewhere in the repository (or is allowed in docs/check-allow.txt);
//  - every relative link in a doc resolves, its #anchor too;
//  - every doc is listed in the index, docs/README.md, and every listed doc and code glob exists;
//  - every generated block is current (`docs generate` writes them).
//
// The design site is in a folder of its own, out of the repository and the same for every checkout; design.cmd
// says where. Its files count here by their whole path (C:/site/content/pages/run.md), and what its pages
// name in the repository is checked too: counted in the main checkout, only said in a worktree, where it may be on
// another branch. On a machine without that folder (the Mac, a clone) what names it is left out, and the check says so.
public static class Docs
{
    public sealed record Problem(string File, int Line, string Message)
    {
        public override string ToString() => Line > 0 ? $"{File}:{Line}: {Message}" : $"{File}: {Message}";
    }

    // One row of the index: the doc (root-relative, forward slashes), its kind, what it covers and
    // the code it describes (root-relative globs).
    public sealed record IndexRow(string Doc, string Kind, string Covers, string[] Code, int Line);

    public const string IndexPath = "docs/README.md";
    // The engine is a repository of its own, a submodule: what cites its docs is checked here, what they say is not.
    public const string Engine = "src/noz/";
    public const string AllowPath = "docs/check-allow.txt";
    public static readonly string[] Kinds = ["index", "instructions", "technical", "as-built", "process", "study", "plan", "retired", "record"];

    // Folders never read: output, other worktrees, git, LFS art, third-party test data.
    static readonly string[] SkipDirs = ["artifacts", ".orca", ".git", "bin", "obj", "node_modules", ".vs", ".idea", ".noz"];
    static string[] SkipPaths => ["src/noz/tests/NoZ.Editor.Graphics3D.Tests/kdl", .. Driver.Game.DocsSkip];
    // The same in the design site's folder: what its tools write, its pictures with their prompts, and its tests, which make names up.
    static readonly string[] SkipInSite = ["src/engine", "content/items", "content/mockup", "wwwroot/items", "wwwroot/images", "art/models", "tests"];
    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".md", ".sh", ".ps1", ".cmd", ".bat", ".csproj", ".props", ".targets", ".slnx", ".encounters",
        ".hlsl", ".hlsli", ".metal", ".metali", ".py", ".html", ".js", ".yaml", ".yml", ".txt", ".steps",
        ".cfg", ".template", ".palette", ".json", ".gitattributes", ".gitignore", ".lfsconfig",
    };

    // ---------------------------------------------------------------- files

    public sealed class Tree
    {
        public required string Root { get; init; }
        // The design site's folder with '/' at its end ("" when design.cmd names none), and whether this machine has it.
        public required string Site { get; init; }
        public required bool SiteThere { get; init; }
        public bool InSite(string path) => Site.Length > 0 && path.StartsWith(Site, StringComparison.OrdinalIgnoreCase);
        public required List<string> TextFiles { get; init; }       // root-relative, forward slashes
        public required HashSet<string> AllFiles { get; init; }     // every file, root-relative, case-insensitive
        public required HashSet<string> AllDirs { get; init; }
        public required ILookup<string, string> MdByName { get; init; } // every .md by its file name
        readonly Dictionary<string, string[]> _lines = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, List<Heading>> _headings = new(StringComparer.OrdinalIgnoreCase);

        public string[] Lines(string rel)
        {
            if (!_lines.TryGetValue(rel, out var l))
                _lines[rel] = l = File.Exists(Path.Combine(Root, rel)) ? File.ReadAllLines(Path.Combine(Root, rel)) : [];
            return l;
        }

        public List<Heading> Headings(string rel)
        {
            if (_headings.TryGetValue(rel, out var h)) return h;
            h = [];
            var slugs = new Dictionary<string, int>();
            var fence = false;
            foreach (var line in Lines(rel))
            {
                if (line.TrimStart().StartsWith("```")) { fence = !fence; continue; }
                if (fence) continue;
                // An explicit anchor (<a id="particle-effects"></a>) is a link's target as a heading is.
                foreach (Match a in AnchorRx.Matches(line)) h.Add(new Heading("", "", a.Groups[1].Value));
                var m = HeadingRx.Match(line);
                if (!m.Success)
                {
                    // A paragraph's bold label (**Doors** (oak, ...) ...) is a place a citation may name too.
                    var label = LabelRx.Match(line);
                    if (label.Success) h.Add(new Heading(label.Groups[1].Value, Norm(label.Groups[1].Value), ""));
                    continue;
                }
                var text = m.Groups[2].Value.Trim().TrimEnd('#').Trim();
                var slug = Slug(text);
                if (slugs.TryGetValue(slug, out var n)) { slugs[slug] = n + 1; slug = $"{slug}-{n + 1}"; }
                else slugs[slug] = 0;
                h.Add(new Heading(text, Norm(text), slug));
            }
            return _headings[rel] = h;
        }

        public bool Exists(string rel) => AllFiles.Contains(rel) || AllDirs.Contains(rel.TrimEnd('/'));
    }

    public sealed record Heading(string Text, string Norm, string Slug);

    static readonly Regex HeadingRx = new(@"^(#{1,6})\s+(.+)$", RegexOptions.Compiled);
    static readonly Regex LabelRx = new(@"^\s*(?:[-*+]\s+|\d+\.\s+|\|\s*)?\*\*(.+?)\*\*", RegexOptions.Compiled);
    static readonly Regex AnchorRx = new(@"<a\s+(?:id|name)=""([^""]+)""", RegexOptions.Compiled);

    public static Tree Read(string root)
    {
        root = Path.GetFullPath(root);
        var text = new List<string>();
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // prefix: what a file is called here before its path from the folder.
        void Walk(string folder, string prefix, string[] skip)
        {
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    if (SkipDirs.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) continue;
                    dirs.Add(prefix + Rel(folder, d));
                    stack.Push(d);
                }
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    var rel = Rel(folder, f);
                    all.Add(prefix + rel);
                    if (skip.Any(p => rel.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase))) continue;
                    if (!TextExtensions.Contains(Path.GetExtension(f)) && !TextExtensions.Contains(Path.GetFileName(f))) continue;
                    if (new FileInfo(f).Length > 2_000_000) continue;
                    text.Add(prefix + rel);
                }
            }
        }
        Walk(root, "", SkipPaths);
        var site = SiteOf(root);
        var there = site.Length > 0 && Directory.Exists(site);
        if (there) Walk(site, site, SkipInSite);
        text.Sort(StringComparer.Ordinal);
        var md = all.Where(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).ToLookup(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        return new Tree { Root = root, Site = site, SiteThere = there, TextFiles = text, AllFiles = all, AllDirs = dirs, MdByName = md };
    }

    // Where design.cmd says the design site is, with '/' at its end; "" when it doesn't.
    static string SiteOf(string root)
    {
        var launcher = Path.Combine(root, "design.cmd");
        var m = File.Exists(launcher) ? Regex.Match(File.ReadAllText(launcher), @"DESIGN_SITE=([^""\r\n]+)") : Match.Empty;
        return m.Success ? m.Groups[1].Value.Trim().Replace('\\', '/').TrimEnd('/') + "/" : "";
    }

    static string Rel(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    // The docs that must be in the index: every .md under docs/, every README.md and every other
    // .md of the code's folders, CLAUDE.md and AGENTS.md. Not the engine's, the design site's nor third-party files.
    public static List<string> DocSet(Tree t) => t.AllFiles
        .Where(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        .Where(f => !SkipPaths.Any(p => f.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase)))
        .Where(f => !t.InSite(f))
        .Where(f => !f.StartsWith(Engine, StringComparison.OrdinalIgnoreCase))
        .Where(f => !f.Contains('/') ? f is "CLAUDE.md" or "AGENTS.md" or "README.md" : true)
        .OrderBy(f => f, StringComparer.Ordinal)
        .ToList();

    // ---------------------------------------------------------------- normalizing

    public static string Norm(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            switch (c)
            {
                case '*' or '`' or '★': continue;
                case '’' or '‘': b.Append('\''); break;
                case '“' or '”': b.Append('"'); break;
                case '–' or '—': b.Append('-'); break;
                default: b.Append(char.ToLowerInvariant(c)); break;
            }
        }
        var r = Regex.Replace(b.ToString(), @"\s+", " ").Trim();
        // Markdown link text: [words](target) -> words.
        r = Regex.Replace(r, @"\[([^\]]*)\]\([^)]*\)", "$1");
        return r.TrimEnd(':', '.').Trim();
    }

    // GitHub's anchor for a heading.
    public static string Slug(string heading)
    {
        var text = Regex.Replace(heading, @"\[([^\]]*)\]\([^)]*\)", "$1").ToLowerInvariant();
        var b = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-') b.Append(c);
            else if (c == ' ') b.Append('-');
        }
        return b.ToString();
    }

    // A cited section matches a heading that is the same words, or begins with them (the date or
    // protocol after them left out), or that the citation's "…" ends.
    public static bool Matches(Heading h, string cited)
    {
        var c = Norm(cited);
        var prefix = false;
        if (c.EndsWith("...")) { c = c[..^3].TrimEnd(); prefix = true; }
        else if (c.EndsWith('…')) { c = c[..^1].TrimEnd(); prefix = true; }
        if (c.Length == 0) return false;
        if (h.Norm == c) return true;
        // "HUD (lean layout)" names "HUD (lean layout, 2026-12-03)", "As built (third wave)" names "As built (third wave: ...)".
        if (c.EndsWith(')') && h.Norm.Length > c.Length - 1 && h.Norm.StartsWith(c[..^1], StringComparison.Ordinal) && h.Norm[c.Length - 1] is ',' or ':' or ';') return true;
        if (!h.Norm.StartsWith(c, StringComparison.Ordinal)) return false;
        return prefix || !char.IsLetterOrDigit(h.Norm[c.Length]);
    }

    // ---------------------------------------------------------------- citations

    public sealed record Citation(string File, int Line, string Path, List<string> Sections);

    static readonly Regex PathRx = new(@"(?<![\w/.<{*$%-])((?:[A-Za-z]:/|(?:\.\.?/)*)(?:[\w.-]+/)*[\w][\w.-]*\.md)(?![\w])", RegexOptions.Compiled);

    // Every `x.md "Section"` in a file: the path, then (after a closing backtick or bracket and
    // spaces, or an opening bracket) one or more quoted sections joined by , ; / and or. A quote
    // may run on to the next line (a comment wrapped mid-name).
    public static IEnumerable<Citation> Citations(string file, string[] lines)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            foreach (Match m in PathRx.Matches(line))
            {
                var path = m.Groups[1].Value;
                var pos = m.Index + m.Length;
                var sections = new List<string>();
                var text = line;
                var lineIx = i;
                // after the path: optional ` or ) , then spaces, then an optional (
                while (pos < text.Length && text[pos] is '`' or ')') pos++;
                var spaces = 0;
                while (pos < text.Length && text[pos] is ' ' or '\t') { pos++; spaces++; }
                if (spaces == 0) continue;
                if (pos < text.Length && text[pos] == '(') pos++;
                while (true)
                {
                    if (!ReadQuoted(lines, ref lineIx, ref text, ref pos, out var section)) break;
                    sections.Add(section);
                    // a separator and another quote, or stop
                    var save = pos;
                    while (pos < text.Length && text[pos] is ' ' or '\t') pos++;
                    var sep = Regex.Match(text[pos..], @"^(,\s*and|,|;|/|and|or)\s*");
                    if (!sep.Success) { pos = save; break; }
                    pos += sep.Length;
                    if (pos >= text.Length || !IsOpenQuote(text, pos)) { pos = save; break; }
                }
                if (sections.Count > 0) yield return new Citation(file, i + 1, path, sections);
            }
        }
    }

    static bool IsOpenQuote(string text, int pos) =>
        text[pos] is '"' or '“' || (text[pos] == '\\' && pos + 1 < text.Length && text[pos + 1] == '"');

    static bool ReadQuoted(string[] lines, ref int lineIx, ref string text, ref int pos, out string section)
    {
        section = "";
        if (pos >= text.Length || !IsOpenQuote(text, pos)) return false;
        var escaped = text[pos] == '\\';
        pos += escaped ? 2 : 1;
        var b = new StringBuilder();
        var wraps = 0;
        while (true)
        {
            if (pos >= text.Length)
            {
                // run on to the next line, its comment marker left out
                if (wraps++ > 0 || lineIx + 1 >= lines.Length) return false;
                lineIx++;
                text = lines[lineIx];
                var lead = Regex.Match(text, @"^\s*(?:///?|#|\*|--|rem\b)?\s*");
                pos = lead.Length;
                b.Append(' ');
                continue;
            }
            var c = text[pos];
            if (c is '"' or '”' || (c == '\\' && pos + 1 < text.Length && text[pos + 1] == '"'))
            {
                pos += c == '\\' ? 2 : 1;
                break;
            }
            b.Append(c);
            pos++;
            if (b.Length > 160) return false;
        }
        section = b.ToString().Trim();
        return section.Length > 0;
    }

    static bool Whole(string path) => path.Length > 1 && path[1] == ':';

    // One this machine can't look at: the design site's where it isn't, another place's always.
    static bool Unseen(Tree t, string path) => Whole(path) && !(t.InSite(path) && t.SiteThere);

    // The files a cited path may mean: the path from the root or from the citing file (the design site's own
    // files name each other from its folder); a bare name
    // from the citing file's folder and those above it, docs/ and src/noz/docs/; failing those, any
    // file of that name.
    public static List<string> Candidates(Tree t, string citing, string path)
    {
        var dir = System.IO.Path.GetDirectoryName(citing)?.Replace('\\', '/') ?? "";
        var found = new List<string>();
        void Try(string rel)
        {
            rel = Clean(rel);
            if (rel.Length > 0 && t.AllFiles.Contains(rel) && !found.Contains(rel, StringComparer.OrdinalIgnoreCase)) found.Add(rel);
        }
        if (Whole(path)) { Try(path); return found; }
        if (path.StartsWith("./") || path.StartsWith("../")) { Try(Join(dir, path)); return found; }
        if (path.Contains('/'))
        {
            Try(path);
            Try(Join(dir, path));
            if (t.InSite(citing)) Try(t.Site + path);
            return found;
        }
        for (var d = dir; ; d = System.IO.Path.GetDirectoryName(d)?.Replace('\\', '/') ?? "")
        {
            Try(Join(d, path));
            if (d.Length == 0) break;
        }
        Try("docs/" + path);
        Try(Engine + "docs/" + path);
        if (found.Count == 0 || path.Equals("README.md", StringComparison.OrdinalIgnoreCase))
            foreach (var f in t.MdByName[path]) Try(f);
        return found;
    }

    static string Join(string dir, string rel) => dir.Length == 0 ? rel : dir + "/" + rel;

    // a/b/../c -> a/c
    public static string Clean(string rel)
    {
        var parts = new List<string>();
        foreach (var p in rel.Replace('\\', '/').Split('/'))
        {
            if (p is "" or ".") continue;
            if (p == "..") { if (parts.Count == 0) return ""; parts.RemoveAt(parts.Count - 1); continue; }
            parts.Add(p);
        }
        return string.Join('/', parts);
    }

    // ---------------------------------------------------------------- the check

    // Problems: to put right. Elsewhere: what the design site's pages name and this worktree has not, not counted.
    // Note: what it could not look at, "" when nothing.
    public sealed record Result(List<Problem> Problems, List<Problem> Elsewhere, string Note);

    public static Result Look(string root)
    {
        var t = Read(root);
        var all = Check(t);
        // A worktree's .git is a file.
        var worktree = File.Exists(Path.Combine(t.Root, ".git"));
        var elsewhere = worktree ? all.Where(p => t.InSite(p.File)).ToList() : [];
        return new(all.Except(elsewhere).ToList(), elsewhere, t.Site.Length > 0 && !t.SiteThere ? $"The design site ({t.Site}) is not on this machine: what names its files was not checked." : "");
    }

    public static List<Problem> Check(string root) => Look(root).Problems;

    static List<Problem> Check(Tree t)
    {
        var problems = new List<Problem>();
        var allow = ReadAllow(t);
        var docSet = DocSet(t);
        var docSetLookup = new HashSet<string>(docSet, StringComparer.OrdinalIgnoreCase);

        foreach (var file in t.TextFiles)
        {
            if (!Scanned(file)) continue;
            var lines = t.Lines(file);
            // sections
            foreach (var c in Citations(file, lines))
            {
                if (Unseen(t, c.Path)) continue;
                var cands = Candidates(t, file, c.Path);
                if (cands.Count == 0)
                {
                    if (!allow.Allows(file, c.Path))
                        problems.Add(new(file, c.Line, allow.Moved(c.Path) is { } to
                            ? $"cites {c.Path} \"{c.Sections[0]}\", which moved: {to}"
                            : $"cites {c.Path} \"{c.Sections[0]}\": no such file{Suggest(t, c.Path)}"));
                    continue;
                }
                foreach (var s in c.Sections)
                {
                    if (cands.Any(f => t.Headings(f).Any(h => Matches(h, s)))) continue;
                    if (allow.Allows(file, $"{c.Path} \"{s}\"")) continue;
                    problems.Add(new(file, c.Line, $"cites {c.Path} \"{s}\": {cands[0]} has no such heading{SuggestHeading(t, cands[0], s)}"));
                }
            }
            // paths and names of .md files
            var md = file.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in PathRx.Matches(lines[i]))
                {
                    var path = m.Groups[1].Value;
                    if (path.Contains("://") || Unseen(t, path)) continue;
                    // A link target in a doc is checked with the links, below.
                    if (md && m.Index > 1 && lines[i][m.Index - 1] == '(' && lines[i][m.Index - 2] == ']') continue;
                    // Bare names are checked only against the docs that moved; outputs are not files in git.
                    var moved = allow.Moved(path);
                    if (!path.Contains('/') && moved == null) continue;
                    if (path.StartsWith("artifacts/", StringComparison.OrdinalIgnoreCase) || path.Contains("/artifacts/")) continue;
                    if (Candidates(t, file, path).Count > 0) continue;
                    if (allow.Allows(file, path)) continue;
                    problems.Add(new(file, i + 1, moved != null ? $"names {path}, which moved: {moved}" : $"names {path}: no such file{Suggest(t, path)}"));
                }
            }
        }

        // links in the docs, the design site's too but for its pages and areas, whose links are its own check's
        foreach (var doc in docSet.Concat(t.TextFiles.Where(f => t.InSite(f) && f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && !f.StartsWith(t.Site + "content/pages/", StringComparison.OrdinalIgnoreCase) && !f.StartsWith(t.Site + "content/areas/", StringComparison.OrdinalIgnoreCase))))
        {
            var lines = t.Lines(doc);
            var dir = System.IO.Path.GetDirectoryName(doc)?.Replace('\\', '/') ?? "";
            var fence = false;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("```")) { fence = !fence; continue; }
                if (fence) continue;
                foreach (Match m in LinkRx.Matches(lines[i]))
                {
                    var target = m.Groups[1].Value;
                    if (Regex.IsMatch(target, @"^[a-z][a-z0-9+.-]+:", RegexOptions.IgnoreCase) || Unseen(t, target)) continue;
                    var hash = target.IndexOf('#');
                    var path = hash >= 0 ? target[..hash] : target;
                    var anchor = hash >= 0 ? target[(hash + 1)..] : null;
                    path = Uri.UnescapeDataString(path);
                    string rel;
                    if (path.Length == 0) rel = doc;
                    else
                    {
                        rel = Clean(Whole(path) ? path : path.StartsWith('/') ? path.TrimStart('/') : Join(dir, path));
                        if (rel.Length == 0 || !t.Exists(rel))
                        {
                            if (!allow.Allows(doc, target))
                                problems.Add(new(doc, i + 1, $"links to {target}: no such file{Suggest(t, System.IO.Path.GetFileName(path))}"));
                            continue;
                        }
                    }
                    if (anchor is { Length: > 0 } && rel.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                        && !t.Headings(rel).Any(h => h.Slug.Length > 0 && h.Slug == anchor.ToLowerInvariant()) && !allow.Allows(doc, target))
                        problems.Add(new(doc, i + 1, $"links to {target}: {rel} has no heading with the anchor #{anchor}"));
                }
            }
        }

        // the index
        var index = ReadIndex(t, problems);
        var listed = new HashSet<string>(index.Select(r => r.Doc), StringComparer.OrdinalIgnoreCase);
        foreach (var doc in docSet)
            if (!listed.Contains(doc))
                problems.Add(new(IndexPath, 0, $"{doc} is not in the index: add a row for it (its kind, what it covers, the code it describes)"));
        foreach (var row in index)
        {
            if (Unseen(t, row.Doc)) continue;
            if (!t.AllFiles.Contains(row.Doc))
                problems.Add(new(IndexPath, row.Line, $"lists {row.Doc}, which does not exist: remove the row or fix the path"));
            else if (!docSetLookup.Contains(row.Doc) && !row.Doc.StartsWith(Engine, StringComparison.OrdinalIgnoreCase) && !t.InSite(row.Doc))
                problems.Add(new(IndexPath, row.Line, $"lists {row.Doc}, which is not a doc the check knows"));
            if (!Kinds.Contains(row.Kind))
                problems.Add(new(IndexPath, row.Line, $"{row.Doc}: kind '{row.Kind}' is not one of {string.Join(", ", Kinds)}"));
            foreach (var g in row.Code)
                if (!Glob(t, g).Any())
                    problems.Add(new(IndexPath, row.Line, $"{row.Doc}: its code `{g}` matches no file: fix the glob"));
        }

        // generated blocks
        foreach (var g in Generated)
        {
            var have = ReadBlock(t, g);
            if (have == null) { problems.Add(new(g.File, 0, $"has no generated block '{g.Name}' (<!-- generated:{g.Name} --> ... <!-- /generated:{g.Name} -->): run `drive.cmd docs generate`")); continue; }
            var want = g.Make(t);
            if (Normalize(have) != Normalize(want))
                problems.Add(new(g.File, 0, $"its generated block '{g.Name}' is out of date: run `drive.cmd docs generate` and commit the result"));
        }

        return problems
            .GroupBy(p => p.ToString()).Select(g => g.First())
            .OrderBy(p => p.File, StringComparer.Ordinal).ThenBy(p => p.Line).ToList();
    }

    // Read for citations: everything but the third-party and generated files.
    static bool Scanned(string file) =>
        !file.EndsWith("/LICENSE.md", StringComparison.OrdinalIgnoreCase)
        && !file.StartsWith(Engine, StringComparison.OrdinalIgnoreCase)
        && !file.EndsWith("packages.lock.json", StringComparison.OrdinalIgnoreCase)
        && file != AllowPath;

    static readonly Regex LinkRx = new(@"!?\[[^\]]*\]\(\s*<?([^)\s>]+)>?(?:\s+""[^""]*"")?\s*\)", RegexOptions.Compiled);

    static string Suggest(Tree t, string path)
    {
        var name = System.IO.Path.GetFileName(path);
        var same = t.MdByName[name].Take(3).ToList();
        return same.Count > 0 ? $" (a file of that name: {string.Join(", ", same)})" : ": point it at the doc that holds it now (docs/README.md lists them) or drop it";
    }

    static string SuggestHeading(Tree t, string file, string cited)
    {
        var c = Norm(cited);
        var words = c.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 3).ToArray();
        var best = t.Headings(file)
            .Select(h => (h, score: words.Count(w => h.Norm.Contains(w))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).Take(2).Select(x => $"\"{x.h.Text}\"").ToList();
        return best.Count > 0 ? $"; its nearest: {string.Join(", ", best)}" : ": cite a heading it has, or the doc the section moved to";
    }

    // ---------------------------------------------------------------- allowances

    sealed class Allow(List<(string File, string Text)> rows, List<(string From, string To)> moved)
    {
        // Where a doc that is gone went: by its path, or by its file name for a bare mention.
        public string? Moved(string path)
        {
            var clean = Clean(path);
            foreach (var (from, to) in moved)
                if (from.Equals(clean, StringComparison.OrdinalIgnoreCase) || from.EndsWith("/" + clean, StringComparison.OrdinalIgnoreCase)
                    || (!clean.Contains('/') && Path.GetFileName(from).Equals(clean, StringComparison.OrdinalIgnoreCase)))
                    return to;
            return null;
        }

        public bool Allows(string file, string text) => rows.Any(r =>
            (r.File == "*" || r.File.Equals(file, StringComparison.OrdinalIgnoreCase)
             || (r.File.EndsWith("/*") && file.StartsWith(r.File[..^1], StringComparison.OrdinalIgnoreCase)))
            && (r.Text.Equals(text, StringComparison.OrdinalIgnoreCase)
                || (r.Text.EndsWith('*') && text.StartsWith(r.Text[..^1], StringComparison.OrdinalIgnoreCase))));
    }

    // docs/check-allow.txt: `<file or folder/* or *> | <what is cited> | <why>`, and
    // `moved | <a doc that is gone> | <where it went>`; # comments.
    static Allow ReadAllow(Tree t)
    {
        var rows = new List<(string, string)>();
        var moved = new List<(string, string)>();
        foreach (var raw in t.Lines(AllowPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts.Length >= 3 && parts[0] == "moved") moved.Add((Clean(parts[1]), parts[2]));
            else if (parts.Length >= 2) rows.Add((parts[0], parts[1]));
        }
        return new Allow(rows, moved);
    }

    // ---------------------------------------------------------------- the index

    public static List<IndexRow> ReadIndex(string root) => ReadIndex(Read(root), []);

    // Rows of every table in docs/README.md whose first cell links a doc: | [doc](path) | kind | covers | `globs` |
    static List<IndexRow> ReadIndex(Tree t, List<Problem> problems)
    {
        var rows = new List<IndexRow>();
        var lines = t.Lines(IndexPath);
        if (lines.Length == 0) { problems.Add(new(IndexPath, 0, "the index is missing: it lists every doc")); return rows; }
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (!line.StartsWith('|')) continue;
            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 4) continue;
            var link = LinkRx.Match(cells[0]);
            if (!link.Success) continue;
            var at = Uri.UnescapeDataString(link.Groups[1].Value);
            var doc = Clean(Whole(at) ? at : Join("docs", at));
            var code = Regex.Matches(cells[3], "`([^`]+)`").Select(m => m.Groups[1].Value.Trim()).Where(g => g.Length > 0 && g != "-").ToArray();
            rows.Add(new IndexRow(doc, cells[1].Trim('`', '*').ToLowerInvariant(), cells[2], code, i + 1));
        }
        return rows;
    }

    // Root-relative glob: * within a name, ** across folders; a folder means everything in it.
    public static IEnumerable<string> Glob(Tree t, string glob)
    {
        glob = glob.Trim().TrimStart('/');
        if (t.AllDirs.Contains(glob.TrimEnd('/'))) glob = glob.TrimEnd('/') + "/**";
        var rx = GlobRx(glob);
        return t.AllFiles.Where(f => rx.IsMatch(f));
    }

    public static Regex GlobRx(string glob)
    {
        var b = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
            {
                i++;
                if (i + 1 < glob.Length && glob[i + 1] == '/') { i++; b.Append("(?:.*/)?"); }
                else b.Append(".*");
            }
            else if (c == '*') b.Append("[^/]*");
            else if (c == '?') b.Append("[^/]");
            else b.Append(Regex.Escape(c.ToString()));
        }
        return new Regex(b.Append('$').ToString(), RegexOptions.IgnoreCase);
    }

    // ---------------------------------------------------------------- staleness

    public sealed record StaleRow(string Doc, string Kind, DateTimeOffset? DocChanged, int Commits, int Files, DateTimeOffset? CodeChanged, List<string> TopFiles);

    // Each indexed doc with code: the commits that changed its code since the doc last changed
    // (merges left out), the files they touched, and when. Most commits first.
    public static List<StaleRow> Stale(string root, string? only = null)
    {
        var t = Read(root);
        var rows = new List<StaleRow>();
        foreach (var r in ReadIndex(t, []))
        {
            // The design site's have a git of their own.
            if (r.Code.Length == 0 || Whole(r.Doc) || r.Kind is "retired" or "study" or "record" or "index") continue;
            if (only != null && !r.Doc.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            var last = Git(root, "log", "-1", "--format=%H %ct", "--", r.Doc).Trim();
            if (last.Length == 0) { rows.Add(new(r.Doc, r.Kind, null, 0, 0, null, [])); continue; }
            var parts = last.Split(' ');
            var docTime = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[1]));
            var specs = r.Code.Select(g => $":(glob){(t.AllDirs.Contains(g.TrimEnd('/')) ? g.TrimEnd('/') + "/**" : g)}").ToList();
            // the doc's own changes are not its code's, nor are other docs'
            specs.Add($":(exclude){r.Doc}");
            specs.Add(":(exclude,glob)**/*.md");
            var log = Git(root, ["log", "--no-merges", "--format=@%ct", "--name-only", $"{parts[0]}..HEAD", "--", .. specs]);
            // The engine's part of its code: that repository's commits, since the doc's.
            var inEngine = r.Code.Where(g => g.StartsWith(Engine, StringComparison.OrdinalIgnoreCase)).Select(g => g[Engine.Length..])
                .Select(g => $":(glob){(t.AllDirs.Contains(Engine + g.TrimEnd('/')) ? g.TrimEnd('/') + "/**" : g)}").ToList();
            if (inEngine.Count > 0)
                log += "\n" + Git(Path.Combine(root, Engine), ["log", "--no-merges", "--format=@%ct", "--name-only", "--relative", $"--since={docTime:O}", "--", .. inEngine, ":(exclude,glob)**/*.md"]);
            var commits = 0;
            DateTimeOffset? newest = null;
            var files = new Dictionary<string, int>();
            foreach (var line in log.Split('\n'))
            {
                var l = line.Trim();
                if (l.Length == 0) continue;
                if (l.StartsWith('@'))
                {
                    commits++;
                    var at = DateTimeOffset.FromUnixTimeSeconds(long.Parse(l[1..]));
                    if (newest == null || at > newest) newest = at;
                    continue;
                }
                files[l] = files.GetValueOrDefault(l) + 1;
            }
            rows.Add(new(r.Doc, r.Kind, docTime, commits, files.Count, newest,
                files.OrderByDescending(kv => kv.Value).Take(4).Select(kv => $"{kv.Key} ({kv.Value})").ToList()));
        }
        return rows.OrderByDescending(r => r.Commits).ThenBy(r => r.Doc, StringComparer.Ordinal).ToList();
    }

    static string Git(string root, params string[] args)
    {
        // Its stdin closed, never the server's own (the MCP channel): see Driver.GitStatusAsync.
        var psi = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("git did not start");
        p.StandardInput.Close();
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(120_000))
        {
            p.Kill(true);
            throw new InvalidOperationException($"git {string.Join(' ', args.Take(3))} did not end within 120 s");
        }
        var what = $"git {string.Join(' ', args.Take(3))}";
        var said = Processes.RestAsync(err, what, Processes.OutputWait).GetAwaiter().GetResult();
        if (p.ExitCode != 0) throw new InvalidOperationException($"{what} failed: {said.Trim()}");
        return Processes.RestAsync(output, what, Processes.OutputWait).GetAwaiter().GetResult();
    }

    // ---------------------------------------------------------------- generated blocks

    // A block of a doc written from the code: between <!-- generated:<name> --> and
    // <!-- /generated:<name> -->. `docs generate` rewrites it; the check fails while it differs.
    public sealed record GeneratedBlock(string File, string Name, Func<Tree, string> Make);

    public static GeneratedBlock[] Generated => Driver.Game.Knobs.Length == 0 ? [] : [new(Driver.Game.Knobs, "knobs", Knobs)];

    static string? ReadBlock(Tree t, GeneratedBlock g)
    {
        var text = string.Join('\n', t.Lines(g.File));
        var (start, end) = (BlockStart(g.Name), BlockEnd(g.Name));
        var a = text.IndexOf(start, StringComparison.Ordinal);
        var b = text.IndexOf(end, StringComparison.Ordinal);
        if (a < 0 || b < a) return null;
        return text[(a + start.Length)..b];
    }

    static string BlockStart(string name) => $"<!-- generated:{name} (docs generate; do not edit by hand) -->";
    static string BlockEnd(string name) => $"<!-- /generated:{name} -->";
    static string Normalize(string s) => s.Replace("\r", "").Trim();

    // Rewrites every generated block; returns the files changed.
    public static List<string> Generate(string root)
    {
        var t = Read(root);
        var changed = new List<string>();
        foreach (var g in Generated)
        {
            var path = Path.Combine(t.Root, g.File);
            if (!File.Exists(path)) throw new InvalidOperationException($"{g.File} is missing: it holds the generated block '{g.Name}'.");
            var text = File.ReadAllText(path).Replace("\r\n", "\n");
            var (start, end) = (BlockStart(g.Name), BlockEnd(g.Name));
            var block = start + "\n" + g.Make(t).Trim() + "\n" + end;
            var a = text.IndexOf(start, StringComparison.Ordinal);
            var b = text.IndexOf(end, StringComparison.Ordinal);
            var next = a >= 0 && b > a ? text[..a] + block + text[(b + end.Length)..] : text.TrimEnd() + "\n\n" + block + "\n";
            if (next == text) continue;
            File.WriteAllText(path, next);
            changed.Add(g.File);
        }
        return changed;
    }

    static Regex KnobRx => _knobRx ??= new(@"\b" + Driver.Game.Variable("") + @"[A-Z0-9]+(?:_[A-Z0-9]+)*\b", RegexOptions.Compiled);
    static Regex? _knobRx;

    // Every <GAME>_* environment knob the tests and their scripts read, and where.
    static string Knobs(Tree t)
    {
        var beside = Driver.Game.Knobs[..(Driver.Game.Knobs.LastIndexOf('/') + 1)];
        var where = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var f in t.TextFiles)
        {
            if (!f.StartsWith("tests/", StringComparison.Ordinal) || f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            if (!(f.EndsWith(".cs") || f.EndsWith(".sh") || f.EndsWith(".runsettings"))) continue;
            foreach (var line in t.Lines(f))
                foreach (Match m in KnobRx.Matches(line))
                {
                    if (!where.TryGetValue(m.Value, out var s)) where[m.Value] = s = new(StringComparer.Ordinal);
                    s.Add(f.StartsWith(beside, StringComparison.Ordinal) ? f[beside.Length..] : f);
                }
        }
        var b = new StringBuilder();
        b.Append("| Knob | Read in |\n|---|---|\n");
        foreach (var (k, files) in where)
            b.Append($"| `{k}` | {string.Join(", ", files.Select(f => $"`{f}`"))} |\n");
        return b.ToString();
    }
}
