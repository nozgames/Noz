using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// What a page says under its header (design/pages/<id>.md). Its first paragraph is the summary a
// player reads; "## Agent notes" is shown folded at the bottom; anything else is shown between the
// two, the lines that show numbers (Directives.cs) where they stand.
public sealed partial record Words(string Summary, string Body, string AgentNotes)
{
    public static readonly Words None = new("", "", "");

    public bool HasSummary => Summary.Length > 0;

    // The body before its first section ("## "), and from there on.
    public (string Lead, string Sections) Split()
    {
        var lines = Lines(Body);
        var i = 0;
        while (i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal)) i = Math.Max(i, FenceEnd(lines, i)) + 1;
        return (string.Join('\n', lines.Take(i)).Trim(), string.Join('\n', lines.Skip(i)).Trim());
    }

    public static string[] Lines(string text) => text.TrimStart('\uFEFF').Replace("\r\n", "\n").Split('\n');

    public static Words Parse(string text)
    {
        var lines = Lines(text);
        var summary = new List<string>();
        var body = new StringBuilder();
        var notes = new StringBuilder();
        var i = 0;
        while (i < lines.Length && lines[i].Trim().Length == 0) i++;
        // The first paragraph, unless the words start with a heading, a list or a directive.
        if (i < lines.Length && !lines[i].StartsWith('#') && !IsItem(lines[i]) && !IsNumbered(lines[i]) && !IsQuestion(lines[i]) && !IsTableLine(lines[i]))
            for (; i < lines.Length && lines[i].Trim().Length > 0 && Directive.Of(lines[i]) == null && !Fence.IsMatch(lines[i]); i++) summary.Add(lines[i].Trim());
        var inNotes = false;
        for (; i < lines.Length; i++)
        {
            var line = lines[i];
            // What is in a fence is no heading.
            for (var end = FenceEnd(lines, i); i < end; line = lines[++i]) (inNotes ? notes : body).Append(line).Append('\n');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                inNotes = line[3..].Trim().Equals("Agent notes", StringComparison.OrdinalIgnoreCase);
                if (inNotes) continue;
            }
            (inNotes ? notes : body).Append(line).Append('\n');
        }
        return new Words(string.Join(' ', summary), body.ToString().Trim(), notes.ToString().Trim());
    }

    static bool IsItem(string line) => line.TrimStart().StartsWith("- ", StringComparison.Ordinal) || line.TrimStart().StartsWith("* ", StringComparison.Ordinal);

    // "1. ": an item of a numbered list; the number itself isn't shown, the order is.
    [GeneratedRegex(@"^\s*\d+\. ")]
    private static partial Regex NumberedItem { get; }
    static bool IsNumbered(string line) => NumberedItem.IsMatch(line);

    // "? ": a question to the user, as pages had them: now an item (ItemTools.Ask), and `convert` makes it one.
    static bool IsQuestion(string line) => line.StartsWith("? ", StringComparison.Ordinal);

    public static bool IsTableLine(string line) => line.TrimStart().StartsWith('|') && line.TrimEnd().EndsWith('|') && line.Trim().Length > 1;
    public static string[] CellsOf(string line) => [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];

    [GeneratedRegex(@"^\s*\|(\s*:?-+:?\s*\|)+\s*$")]
    private static partial Regex TableRule { get; }

    // A cell that is a number and nothing else, one of the game's too: its column stands right.
    [GeneratedRegex(@"^([-+]?\d[\d.,]*( ?(%|m|s|ms|m/s|×))?|\{\{(?!\s*sound\s)[^{}]*\}\}|–)$")]
    private static partial Regex NumberCell { get; }

    // The line that opens a fenced block.
    [GeneratedRegex(@"^\s*```[^`]*$")]
    private static partial Regex Fence { get; }

    // The line that closes the fence this one opens; -1: it opens none, or nothing closes it.
    static int FenceEnd(IReadOnlyList<string> lines, int at)
    {
        if (!Fence.IsMatch(lines[at])) return -1;
        for (var i = at + 1; i < lines.Count; i++)
            if (lines[i].Trim() == "```") return i;
        return -1;
    }

    // The Markdown the pages need: paragraphs, "-" and "1." lists, | tables |, ## and ### headings, fenced code, "? "
    // questions to the user, and the lines that are a directive. Line: its first, from 0; Text: its lines, without
    // what marks it.
    public sealed record Block(BlockKind Kind, int Line, string Text, Directive? Directive = null);

    public enum BlockKind { Paragraph, Item, Numbered, Question, Table, Section, Heading, Directive, Code }

    public static List<Block> Blocks(IReadOnlyList<string> lines)
    {
        var blocks = new List<Block>();
        // A paragraph or an item its next line still belongs to.
        var open = false;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i].TrimEnd();
            if (Fence.IsMatch(line))
            {
                var end = FenceEnd(lines, i);
                blocks.Add(end < 0 ? new(BlockKind.Directive, i, line, new BadDirective(line, "", "no ``` after it")) : new(BlockKind.Code, i, string.Join('\n', lines.Skip(i + 1).Take(end - i - 1))));
                i = Math.Max(i, end);
                open = false;
            }
            else if (Directive.Of(line) is { } directive) { blocks.Add(new(BlockKind.Directive, i, line, directive)); open = false; }
            else if (line.Length == 0) open = false;
            else if (line.StartsWith("### ", StringComparison.Ordinal)) { blocks.Add(new(BlockKind.Heading, i, line[4..])); open = false; }
            else if (line.StartsWith("## ", StringComparison.Ordinal)) { blocks.Add(new(BlockKind.Section, i, line[3..])); open = false; }
            else if (IsTableLine(line))
            {
                if (blocks.Count > 0 && blocks[^1].Kind == BlockKind.Table && blocks[^1].Line + blocks[^1].Text.Count(c => c == '\n') + 1 == i) blocks[^1] = blocks[^1] with { Text = blocks[^1].Text + "\n" + line };
                else blocks.Add(new(BlockKind.Table, i, line));
                open = false;
            }
            else if (IsQuestion(line)) { blocks.Add(new(BlockKind.Question, i, line[2..].Trim())); open = true; }
            else if (IsItem(line)) { blocks.Add(new(BlockKind.Item, i, line.TrimStart()[2..])); open = true; }
            else if (IsNumbered(line)) { blocks.Add(new(BlockKind.Numbered, i, line[NumberedItem.Match(line).Length..])); open = true; }
            else if (open && (blocks[^1].Kind is BlockKind.Paragraph or BlockKind.Question || line.StartsWith("  ", StringComparison.Ordinal)))
                blocks[^1] = blocks[^1] with { Text = blocks[^1].Text + "\n" + line.Trim() };
            else { blocks.Add(new(BlockKind.Paragraph, i, line.Trim())); open = true; }
        }
        return blocks;
    }

    public static string ToHtml(string markdown, View view)
    {
        var html = new StringBuilder();
        var blocks = Blocks(Lines(markdown));
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            var text = block.Kind is BlockKind.Directive or BlockKind.Code or BlockKind.Table or BlockKind.Question ? "" : Inline(block.Text, view.Data);
            switch (block.Kind)
            {
                case BlockKind.Directive:
                    // Those on the lines right after it belong to its row or table.
                    var group = new List<Directive> { block.Directive! };
                    for (; i + 1 < blocks.Count && blocks[i + 1].Directive is { } next && blocks[i + 1].Line == blocks[i].Line + 1; i++) group.Add(next);
                    html.Append(Directive.Render(group, view));
                    break;
                case BlockKind.Item or BlockKind.Numbered:
                    var list = block.Kind == BlockKind.Item ? "ul" : "ol";
                    if (i == 0 || blocks[i - 1].Kind != block.Kind) html.Append('<').Append(list).Append(">\n");
                    html.Append("<li>").Append(text).Append("</li>\n");
                    if (i + 1 == blocks.Count || blocks[i + 1].Kind != block.Kind) html.Append("</").Append(list).Append(">\n");
                    break;
                case BlockKind.Table: Table(html, block.Text.Split('\n'), view.Data); break;
                case BlockKind.Question: html.Append("<p class=\"question\">").Append(Inline(block.Text, view.Data)).Append("</p>\n"); break;
                case BlockKind.Code: html.Append("<pre class=\"code\"><code>").Append(Html.E(block.Text)).Append("</code></pre>\n"); break;
                case BlockKind.Section: html.Append("<h2>").Append(text).Append("</h2>\n"); break;
                case BlockKind.Heading: html.Append("<h3>").Append(text).Append("</h3>\n"); break;
                default: html.Append("<p>").Append(text).Append("</p>\n"); break;
            }
        }
        return html.ToString();
    }

    // "| a | b |" lines, a "|---|---|" rule under the heading, if it has one. A column of numbers stands right.
    static void Table(StringBuilder html, IReadOnlyList<string> lines, DesignData data)
    {
        var head = lines.Count > 1 && TableRule.IsMatch(lines[1]) ? CellsOf(lines[0]) : [];
        var rows = lines.Skip(head.Length > 0 ? 2 : 0).Select(CellsOf).ToList();
        bool Number(int c) => c > 0 && rows.Count > 0 && rows.All(r => c >= r.Length || NumberCell.IsMatch(r[c]));
        // A cell's row and column, for a sound in it: "Bump, Now".
        string Plain(string cell) => WebUtility.HtmlDecode(Regex.Replace(Inline(cell, data), "<[^>]*>", "")).Trim();
        string Place(string[] cells, int c) => !cells[c].Contains("{{", StringComparison.Ordinal) ? "" : string.Join(", ", new[] { c > 0 ? cells[0] : "", c < head.Length ? head[c] : "" }.Select(Plain).Where(s => s.Length > 0));
        void Row(string[] cells, string tag)
        {
            html.Append("<tr>");
            for (var c = 0; c < cells.Length; c++) html.Append('<').Append(tag).Append(Number(c) ? " class=\"n\">" : ">").Append(Inline(cells[c], data, Place(cells, c))).Append("</").Append(tag).Append('>');
            html.Append("</tr>\n");
        }
        html.Append("<table class=\"plain\">\n");
        if (head.Any(c => c.Length > 0)) Row(head, "th");
        foreach (var row in rows) Row(row, "td");
        html.Append("</table>\n");
    }

    // Inside a block: `code`, a number of the game or a sound, a {{ without its }}, a [link](url).
    [GeneratedRegex(@"`(?<code>[^`]+)`|\{\{(?<value>(?:(?!\{\{|\}\}).)*)\}\}|(?<open>\{\{)|\[(?<text>[^\]]+)\]\((?<url>[^)\s]+)\)", RegexOptions.Singleline)]
    private static partial Regex Mark { get; }

    static Directive Open => new BadDirective("{{", "", "no }} after it");

    // The numbers of the game, the sounds and the links in a text, and where each starts.
    public static IEnumerable<(int Index, Directive? Value, string? Url)> Marks(string text)
    {
        foreach (Match m in Mark.Matches(text))
        {
            if (m.Groups["value"].Success) yield return (m.Index, Directive.InWords(m.Groups["value"].Value), null);
            else if (m.Groups["open"].Success) yield return (m.Index, Open, null);
            else if (m.Groups["url"].Success)
            {
                yield return (m.Index, null, m.Groups["url"].Value);
                foreach (var (index, value, url) in Marks(m.Groups["text"].Value)) yield return (m.Groups["text"].Index + index, value, url);
            }
        }
    }

    // A text with its marks and **bold**. place: where it stands, for a sound's name.
    public static string Inline(string text, DesignData data, string place = "")
    {
        // Bold goes round the other marks, and is nothing inside them: they are put in after it.
        var marks = new List<string>();
        var s = Mark.Replace(text.Replace('\n', ' ').Replace("\u0001", ""), m =>
        {
            marks.Add(Shown(m, data, place));
            return "\u0001";
        });
        s = Regex.Replace(WebUtility.HtmlEncode(s), @"\*\*(.+?)\*\*", "<b>$1</b>");
        var n = 0;
        return Regex.Replace(s, "\u0001", _ => marks[n++]);
    }

    static string Shown(Match m, DesignData data, string place)
    {
        if (m.Groups["code"].Success) return "<code>" + Html.E(m.Groups["code"].Value) + "</code>";
        if (m.Groups["url"].Success)
        {
            var (words, url) = (Inline(m.Groups["text"].Value, data), m.Groups["url"].Value);
            return data.NoPage(url) is { } why ? $"<s class=\"nolink\" title=\"{Html.E(why)}\">{words}</s>" : $"<a href=\"{Html.E(url)}\">{words}</a>";
        }
        var value = m.Groups["open"].Success ? Open : Directive.InWords(m.Groups["value"].Value);
        if (value is SoundDirective sound && sound.Why(data, "") == null) return sound.Player(data, place);
        return value is ValueDirective v && data.Number(v.Reference, out _) is { } number
            ? $"<span class=\"num\"{Html.Spot(v.Reference)} title=\"{Html.E(v.Reference)}\">{Html.E(number.InWords(v.Form))}</span>"
            : $"<span class=\"error\"><code>{Html.E(value.Source)}</code> {Html.E(value.Why(data, ""))}</span>";
    }
}
