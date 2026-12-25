//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  guide: how to work with the calls. PAGES.md has a page for each kind of work, short enough to be read whole, GUIDE.md
//  all the rest in parts; both `## name: what it is about`. Alone it lists them, a name gives one, any other word (a
//  step's name) what is said of it anywhere.
//

using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static class Guide
{
    public const int Most = 8000;                       // letters of an answer: a shell shows no more than it likes

    public static readonly Call Call = new("guide", "How to work with these calls. Alone: the pages, a line each. `guide character`, `guide clean`, `guide clip`: all the calls of such a work in their order, on one page: read yours first. `guide thicken`: what is said of a step.",
        [new("what", ParamKind.Text, "a page, a part of the long text, or a step or any other word", Main: true)], (_, args) => new Answer { Text = Of(args.Text("what")) });

    public sealed record Part(string Name, string About, string Text);

    public static readonly Part[] Pages = Read("PAGES.md", out _), Parts = Read("GUIDE.md", out Begin);
    private static readonly string Begin;

    private static Part[] Read(string file, out string begin)
    {
        var all = ("\n" + Calls.Read(file)).Split("\n## ");
        begin = all[0].Trim();
        return [.. all.Skip(1).Select(p =>
        {
            var line = p.IndexOf('\n');
            var colon = p.IndexOf(": ", StringComparison.Ordinal);
            return new Part(p[..colon].ToLowerInvariant(), p[(colon + 2)..line].Trim(), p[line..].Trim());
        })];
    }

    public static string Of(string? what)
    {
        what = what?.Trim() ?? "";
        if (what.Length == 0) return Listed();
        return Pages.Concat(Parts).FirstOrDefault(p => p.Name.Equals(what, StringComparison.OrdinalIgnoreCase)) is { } one ? $"# {one.Name}: {one.About}\n\n{one.Text}" : Said(what);
    }

    private static string Listed()
    {
        static string Lines(IEnumerable<Part> parts) => string.Join('\n', parts.Select(p => $"  guide {p.Name,-10} {p.About}"));
        return $"{Begin}\n\nRead the page of your work, whole, before the first call:\n\n{Lines(Pages)}\n\nNone of these: {Parts[0].About}\n\n{Parts[0].Text}\n\nThe long text, a part at a time, when a page is not enough:\n\n{Lines(Parts[1..])}\n\n`guide thicken`, any step or word: what is said of it. Each call is written with its fields; at a shell it is `art.cmd look mesh=zebra`, `art.cmd help look` its entries.";
    }

    // Every paragraph and every line of a list that has the word, as far as there is room; the steps' own line first.
    private static string Said(string word)
    {
        var whole = new Regex($@"(?<!\w){Regex.Escape(word)}(?!\w)", RegexOptions.IgnoreCase);
        var (text, left) = (new StringBuilder(), new List<string>());
        foreach (var part in Parts.OrderByDescending(p => p.Name == "steps").Concat(Pages))
        {
            var its = Regex.Split(part.Text, @"\n\n(?! )|\n(?=- |\d+\. |\| )").Where(b => whole.IsMatch(b)).ToArray();
            if (part.Name == "steps" && its.Where(b => b.Contains($"`{word} ", StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } own) its = own;
            if (its.Length == 0) continue;
            var said = $"guide {part.Name}:\n{string.Join('\n', its)}\n\n";
            if (text.Length + said.Length > Most - 200) left.Add(part.Name); else text.Append(said);
        }
        if (text.Length == 0 && left.Count == 0) throw new ArtException($"the guide says nothing of `{word}`: its pages are {string.Join(", ", Pages.Select(p => p.Name))}, its parts {string.Join(", ", Parts.Select(p => p.Name))}");
        return (text + (left.Count > 0 ? $"also in guide {string.Join(", ", left)}" : "")).TrimEnd();
    }
}
