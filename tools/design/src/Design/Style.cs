using System.Text;
using System.Text.RegularExpressions;
using static NoZ.Design.Html;

namespace NoZ.Design;

// What to use for what: one table, for whoever writes a page or draws one. Agents read it with the tool `style`, the page
// /style shows it with a sample of each, and `check` holds a game's own css to it. The looks themselves are site.css.
public static partial class Style
{
    // To show this, write that; Looks: a sample, as the site draws it.
    public sealed record Row(string Show, string Write, string Looks);

    public static readonly IReadOnlyList<Row> Words =
    [
        new("What it is, for a player", "the first paragraph, one or two sentences", "<p class=\"lead\">One key pushes your marble the way you look.</p>"),
        new("Its few main numbers", "{{tile <ref> \"Label\"}}, a line each, under the first paragraph", $"<div class=\"stats\">{Tile("Top speed", "6", "m/s")}{Tile("A push lasts", "0.4", "s")}</div>"),
        new("A number that is only proposed", "{{proposal \"Label\" \"value\"}}", $"<div class=\"stats\">{Tile("On ice", "3", "m/s", "proposal")}</div>"),
        new("A number among words", "{{<ref>}}, never typed", "<p>A push is short, 0.4 s, so you give many.</p>"),
        new("Rules or facts in no order", "- a list, its first words bold when each has a name", "<ul><li><b>Bumping:</b> hit another marble and both bounce.</li><li><b>Falling off:</b> you start over from the last flag.</li></ul>"),
        new("What happens in turn", "1. a numbered list", "<ol><li>You press the key.</li><li>The marble rolls.</li></ol>"),
        new("The same few facts of several things", "| a table |, the things down, the facts across", "<table class=\"plain\"><tr><th></th><th>On the track</th><th>On ice</th></tr><tr><td>Heavy</td><td>Holds its line</td><td>Hardly turns</td></tr><tr><td>Light</td><td>Easily pushed</td><td>Slides past a bend</td></tr></table>"),
        new("All numbers of a table of the game", "{{numbers <table>}}", "<table class=\"numbers\"><tr><th>Number</th><th class=\"n\">Value</th><th></th></tr><tr><td>Top speed</td><td class=\"n\">6</td><td class=\"unit\">m/s</td></tr><tr><td>Push</td><td class=\"n\">0.4</td><td class=\"unit\">s</td></tr></table>"),
        new("A sound, also in a table's cell", "{{sound <file>}} among the words, {{sound <file> \"Words\"}} with words beside it; the file (.wav, .ogg) is by its path in the design's images, as a picture's. To compare: a row a sound, the columns Now and New",
            $"<table class=\"plain\"><tr><th></th><th>Now</th><th>New</th></tr><tr><td>Bump</td><td>{Player("0.42 s")}</td><td>{Player("0.38 s")}</td></tr><tr><td>Roll</td><td>{Player("2.10 s")}</td><td>{Player("1.85 s")}</td></tr></table>"),
        new("Pictures and films", "{{picture <file> \"Caption\"}}, a line each; lines together stand side by side. A film (.mp4) starts silent: the loudspeaker in its controls lets it be heard, so say in the caption that it has a sound", $"<div class=\"pictures\"><figure>{Blank}<figcaption>As it was</figcaption></figure><figure>{Blank}<figcaption>As it is now</figcaption></figure></div>"),
        new("Work in its order, with its pages", "{{step \"Title\" <page> \"One line\"}}", "<ol class=\"steps\"><li><div class=\"steptitle\">Roll</div><div class=\"stepline\">One marble, one track, and the push.</div></li></ol>"),
        new("The things of an area", "{{things}} or {{things <kind>}}; without it they follow the words",
            "<table class=\"plain\"><tr><td>The push</td><td>One key pushes your marble the way you look.</td></tr><tr><td>Bumping</td><td>You knock another marble off its line.</td></tr></table>"),
        new("Only for agents (files, code, why)", "## Agent notes, at the end: folded", "<details class=\"agent\" style=\"margin:0\"><summary>Agent notes</summary><ul><li>The push is in Marble.cs.</li></ul></details>"),
    ];

    public static readonly IReadOnlyList<Row> Drawn =
    [
        new("Main numbers out of the code", "Tiles(thing): the site draws them", $"<div class=\"stats\">{Tile("DPS", "120", "", "calculated")}</div>"),
        new("Things with their numbers", "<table class=\"list\">; a row: <td class=\"mark\">{on.Icon(id)}</td><td class=\"thing\">{on.Named(id)}</td> then Cell(...) a number; its unit once, in the head: <th class=\"n\">Speed <span class=\"unit\">m/s</span></th>",
            $"<table class=\"list\"><tr><th class=\"mark\"></th><th>Marble</th><th class=\"n\">Speed <span class=\"unit\">m/s</span></th></tr><tr><td class=\"mark\">{States.Icon(DevState.Development)}</td><td class=\"thing\"><div class=\"row1\"><b>Glass</b></div><div class=\"line\">Quick, and easily pushed.</div></td><td class=\"n\">6</td></tr><tr><td class=\"mark\">{States.Icon(DevState.Idea)}</td><td class=\"thing\"><div class=\"row1\"><b>Steel</b></div><div class=\"line\">Starts slowly, holds its line.</div></td><td class=\"n\">4</td></tr></table>"),
        new("A few columns", "<table class=\"fit\">: as wide as it needs; numbers are <td class=\"n\">", "<table class=\"fit\" style=\"min-width:0\"><tr><th>Marble</th><th class=\"n\">Pushes</th></tr><tr><td>Glass</td><td class=\"n\">3</td></tr></table>"),
        new("Small things without a page (mods, perks)", "<div class=\"cards\">, each <div class=\"card\">{on.Icon(id)}<div class=\"square\"><img></div><div><div class=\"name\">..</div><div class=\"fx\">..</div></div></div>; class=\"cards two\" for short ones",
            $"<div class=\"cards two\"><div class=\"card\">{States.Icon(DevState.Development)}<div><div class=\"name\">Wax</div><div class=\"fx\"><b>+10%</b> speed</div></div></div><div class=\"card\">{States.Icon(DevState.Idea)}<div><div class=\"name\">Grip</div><div class=\"fx\">Holds on ice</div></div></div></div>"),
        new("Two or three facts on a line", "<div class=\"facts\"><span class=\"fact\"><span class=\"k\">Theme</span> ice</span>...</div>", "<div class=\"facts\"><span class=\"fact\"><span class=\"k\">Theme</span> ice</span><span class=\"fact\"><span class=\"k\">Marbles</span> 2 to 4</span></div>"),
        new("A word beside a heading", "<h2>Title <span class=\"note\">..</span></h2>, <span class=\"calc\">calculated</span> when worked out from other numbers", "<h2 style=\"margin:0\">Shots to kill <span class=\"calc\">calculated</span> <span class=\"note\">12 damage a hit</span></h2>"),
        new("How far a thing is", "on.Icon(id) at the left edge, on.Counts(id) after its name", $"<div>{string.Join(" &nbsp; ", States.ListOrder.Select(s => $"<span class=\"statename s-{States.Key(s)}\">{States.Icon(s)}{E(States.Name(s))}</span>"))}</div>"),
        new("What few will read", "<details><summary>..</summary>..</details>", "<details style=\"margin:0\"><summary>Ruled out (2)</summary><p>Square marbles.</p></details>"),
    ];

    // The variables of site.css, and what each is for.
    public static readonly IReadOnlyList<(string Name, string For)> Colours =
    [
        ("--text", "what is read"), ("--soft", "words on a card"), ("--dim", "labels, units, what can wait"), ("--accent", "what is chosen or waits, a link's underline"),
        ("--card", "the surface of a card or a table"), ("--panel", "a table's head, a square on a card"), ("--panel2", "a button, code"), ("--well", "behind a picture or an icon"),
    ];

    public const string Rules = """
        A page is flat: no outlines, shadows, gradients or capitals. Space keeps things apart; a surface (--card) holds a table or a card, never words.
        Sizes: var(--small) for labels, 16px for words, var(--big) and var(--title) for titles. Weight 400, or 600 for a name.
        A name is said once. No heading over a single thing. No sentence that says what the page shows.
        """;

    // The tool: all of it, a line each.
    public static string Text()
    {
        var sb = new StringBuilder("To show -> write. A page of the site shows each: /style\n\nIn a page's words:\n");
        foreach (var r in Words) sb.Append("- ").Append(r.Show).Append(" -> ").Append(r.Write).Append('\n');
        sb.Append("\nIn what the game draws (Game.Body, with the classes of site.css; on is its Drawing):\n");
        foreach (var r in Drawn) sb.Append("- ").Append(r.Show).Append(" -> ").Append(r.Write).Append('\n');
        sb.Append("\nThe look:\n").Append(Rules).Append("\nColours: ").Append(string.Join("; ", Colours.Select(c => $"{c.Name} {c.For}")));
        return sb.Append("\nA game's own css is only for what is not here; tell the agent design when something is missing, so that every game gets it.").ToString();
    }

    public static string Html()
    {
        var sb = new StringBuilder("<h1 class=\"list\">Style</h1>\n<p class=\"lead\">What to use for what, so that every page looks the same.</p>\n");
        foreach (var (heading, rows) in new[] { ("In a page's words", Words), ("In what the game draws", Drawn) })
        {
            sb.Append("<h2>").Append(heading).Append("</h2>\n<div class=\"looks\">\n");
            foreach (var r in rows) sb.Append("<section><div><h3>").Append(E(r.Show)).Append("</h3><p>").Append(E(r.Write)).Append("</p></div><div>").Append(r.Looks).Append("</div></section>\n");
            sb.Append("</div>\n");
        }
        sb.Append("<h2>The look</h2>\n<ul>").Append(string.Concat(Rules.ReplaceLineEndings("\n").Split('\n').Select(l => $"<li>{E(l)}</li>"))).Append("</ul>\n<table class=\"fit\">\n<tr><th>Colour</th><th>For</th></tr>\n");
        foreach (var (name, use) in Colours) sb.Append($"<tr><td><span class=\"swatch\" style=\"background:var({name})\"></span><code>{name}</code></td><td>{E(use)}</td></tr>\n");
        return sb.Append("</table>\n").ToString();
    }

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment { get; }
    [GeneratedRegex(@"([\w-]+)\s*:\s*([^;{}]+)")]
    private static partial Regex Declared { get; }
    [GeneratedRegex(@"#[0-9a-f]{3,8}\b|\b(?:rgb|hsl)a?\([^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Colour { get; }

    // A game's own css: what goes against the look. A colour of its own has a name, in :root.
    public static List<string> Check(string css, string file)
    {
        var found = new List<string>();
        css = Comment.Replace(css, m => new string('\n', m.Value.Count(c => c == '\n')));
        foreach (Match m in Declared.Matches(css))
        {
            var (name, value) = (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value.Trim());
            if (name.StartsWith("--", StringComparison.Ordinal)) continue;
            var why = name switch
            {
                "font-size" when value is not ("16px" or "inherit" or "var(--small)" or "var(--big)" or "var(--title)") => "sizes are var(--small), 16px, var(--big) and var(--title)",
                "font-weight" when value is not ("400" or "600" or "inherit") => "weights are 400 and 600",
                "text-transform" when value == "uppercase" => "no capitals",
                "box-shadow" or "text-shadow" when value != "none" => "no shadows",
                "border" or "outline" or "border-top" or "border-bottom" or "border-left" or "border-right" when value is not ("0" or "none") => "no outlines: a surface (var(--card)) or space keeps things apart",
                _ when value.Contains("gradient(", StringComparison.Ordinal) => "no gradients",
                _ when Colour.Match(value) is { Success: true } c => $"{c.Value} has no name: use a colour of the site, or name it in :root",
                _ => null,
            };
            if (why != null) found.Add($"{file}:{css.AsSpan(0, m.Index).Count('\n') + 1}: {name}: {value}. {char.ToUpperInvariant(why[0])}{why[1..]} (style says what there is)");
        }
        return found;
    }

    const string Blank = "<svg viewBox=\"0 0 16 9\" style=\"display:block;width:100%;border-radius:8px;background:var(--panel2)\"></svg>";

    static string Player(string length) => $"<span class=\"sound\"><button type=\"button\" class=\"play\" disabled>{Sound.Look(length)}</button></span>";

    static string Tile(string label, string value, string unit, string beside = "")
    {
        var sb = new StringBuilder();
        Stat(sb, "style/" + label, label, value, unit, beside == "calculated", null, beside == "proposal");
        return sb.ToString();
    }
}
