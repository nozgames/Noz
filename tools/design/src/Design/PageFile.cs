using System.Globalization;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// What is wrong in the pages' folder: the file under it, the line (0: the file as a whole), the
// words. InPlace: the page shows it where it stands (a directive's), not at its top.
// OfTheGame: it names what the game has not, a number, a table or a file. Folder: as it is called (SitePaths.Called).
public sealed record DesignError(string File, int Line, string Text, bool InPlace = false, bool OfTheGame = false)
{
    public string Folder { get; init; } = "design";
    public override string ToString() => $"{Folder}/{File}{(Line > 0 ? ":" + Line : "")}: {Text}";
}

// A link in a file's words, and its line; the same of what the words show of the game.
public sealed record Link(int Line, string Url);
public sealed record Shown(int Line, Directive Directive);
public sealed record Question(int Line, string Text);

// A thing: a file design/pages/<id>.md (README.md "A page file"). Area "" when the file names none
// that is there: such a thing has no address. Order: its place in its list, +infinity when it has none.
// Parent: "" for none, or for one that isn't there. Game: what of the game it is, as its header names it.
// HeaderLines: the line of each key its header has.
public sealed record Thing(string Id, string Name, string Area, string Kind, double Order, string Parent, IReadOnlyList<string> Game,
    Words Words, IReadOnlyList<Shown> Directives, IReadOnlyList<Link> Links, IReadOnlyList<Question> Questions, IReadOnlyDictionary<string, int> HeaderLines, IReadOnlyList<DesignError> Errors)
{
    // The game has it: it names something of the game.
    public bool InBuild { get; init; } = Game.Count > 0;

    // "play.ball" -> "ball": the page's address in its area.
    public string Slug => Id[(Id.IndexOf('.') + 1)..];
    // One without a page of its own (Made) is on this one.
    public string? On { get; init; }
    public bool HasPage => On == null;
    public string Link => On ?? (Id == Area ? "/" + Area : "/" + Area + "/" + Slug);
    public string File => PageFile.Name(Id);
}

public static partial class PageFile
{
    static readonly string[] Keys = ["name", "area", "kind", "order", "parent", "game"];

    [GeneratedRegex(@"^([A-Za-z][\w-]*)\s*:\s*(.*)$")]
    private static partial Regex HeaderLine { get; }

    // What an address and a todo's line can hold.
    [GeneratedRegex(@"^[a-z0-9_-]+(\.[a-z0-9_-]+)*$")]
    private static partial Regex GoodId { get; }

    public static string Name(string id) => "pages/" + id + ".md";

    // The file on its own; whether its area and its parent are there, and what another page has too,
    // is DesignData's to say.
    public static Thing Parse(string id, string text, GameFiles files)
    {
        var errors = new List<DesignError>();
        void Error(int line, string what) => errors.Add(new DesignError(Name(id), line, what));
        if (!GoodId.IsMatch(id)) Error(0, "a page's file name is lower-case letters, digits, _ and -, with dots between");

        var lines = Words.Lines(text);
        var header = new Dictionary<string, (string Value, int Line)>(StringComparer.Ordinal);
        var start = 0;
        if (lines.Length == 0 || lines[0].Trim() != "---") Error(1, "no header: the first line is ---, then name and area, then ---");
        else
        {
            var end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
            if (end < 0)
            {
                Error(1, "the header has no second ---");
                end = Array.FindIndex(lines, 1, l => l.Trim().Length == 0);
                if (end < 0) end = lines.Length;
            }
            for (var i = 1; i < end; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                var m = HeaderLine.Match(lines[i].Trim());
                if (!m.Success) Error(i + 1, $"not `key: value`: {lines[i].Trim()}");
                else if (!Keys.Contains(m.Groups[1].Value)) Error(i + 1, $"unknown key {m.Groups[1].Value}: {string.Join(", ", Keys)}");
                else if (!header.TryAdd(m.Groups[1].Value, (m.Groups[2].Value.Trim(), i + 1))) Error(i + 1, $"{m.Groups[1].Value} is there twice");
            }
            start = Math.Min(end + 1, lines.Length);
        }

        string Value(string key) => header.TryGetValue(key, out var v) ? v.Value : "";
        int LineOf(string key) => header.TryGetValue(key, out var v) ? v.Line : 1;
        foreach (var key in new[] { "name", "area" })
            if (Value(key).Length == 0) Error(LineOf(key), $"no {key} in the header");
        var order = double.PositiveInfinity;
        if (Value("order").Length > 0 && (!double.TryParse(Value("order"), NumberStyles.Float, CultureInfo.InvariantCulture, out order) || !double.IsFinite(order)))
        {
            order = double.PositiveInfinity;
            Error(LineOf("order"), $"order is not a number: {Value("order")}");
        }
        var game = Value("game").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var name in game)
        {
            var problem = !name.Contains('/') ? Game.Current.NotOfTheGame(name, files.Root) : files.Match(name).Count == 0 ? $"{name}: no such file or folder" : null;
            if (problem != null) errors.Add(new DesignError(Name(id), LineOf("game"), problem, OfTheGame: true));
        }

        var (directives, links, questions) = Scan(lines[start..], start + 1);
        var thing = new Thing(id, Value("name"), Value("area"), Value("kind"), order, Value("parent"), game, Words.Parse(string.Join('\n', lines[start..])), directives, links, questions,
            header.ToDictionary(h => h.Key, h => h.Value.Line, StringComparer.Ordinal), errors);
        return thing.Name.Length > 0 ? thing : thing with { Name = thing.Slug };
    }

    // A thing the game makes, with the words its file has. place: where it stands among the game's.
    public static Thing Of(Made made, string? text, int place)
    {
        var errors = new List<DesignError>();
        if (!GoodId.IsMatch(made.Id)) errors.Add(new(Name(made.Id), 0, "the game's own page has an id of lower-case letters, digits, _ and -, with dots between"));
        var lines = Words.Lines(text ?? "");
        if (lines[0].Trim() == "---") errors.Add(new(Name(made.Id), 1, "the game makes this page itself: the file has only its words, no header"));
        var (directives, links, questions) = Scan(lines, 1);
        var words = Words.Parse(string.Join('\n', lines));
        return new(made.Id, made.Name, made.Area, made.Kind, place, made.Parent, [], words.HasSummary ? words : words with { Summary = made.Summary },
            directives, links, questions, new Dictionary<string, int>(), errors) { InBuild = made.InBuild, On = made.Page ? null : "" };
    }

    // What words show of the game, where they link to and what they ask the user; what is wrong with either is DesignData's to
    // say. first: the line of the file they start at, 0 when its lines say nothing. inline: they are shown in a line
    // (Words.Inline), where a directive that needs one of its own is a mistake.
    public static (List<Shown> Directives, List<Link> Links, List<Question> Questions) Scan(string[] words, int first, bool inline = false)
    {
        var directives = new List<Shown>();
        var links = new List<Link>();
        var questions = new List<Question>();
        foreach (var block in inline ? words.Select((text, i) => new Words.Block(Words.BlockKind.Paragraph, i, text)) : Words.Blocks(words))
        {
            if (block.Kind == Words.BlockKind.Question) questions.Add(new Question(first == 0 ? 0 : first + block.Line, block.Text));
            var marks = block.Directive != null ? [(0, block.Directive, null)] : block.Kind == Words.BlockKind.Code ? [] : Words.Marks(block.Text);
            foreach (var (index, shown, url) in marks)
            {
                var line = first == 0 ? 0 : first + block.Line + block.Text[..index].Count(c => c == '\n');
                if (url != null) links.Add(new Link(line, url));
                if (shown != null) directives.Add(new Shown(line, shown));
            }
        }
        return (directives, links, questions);
    }
}
