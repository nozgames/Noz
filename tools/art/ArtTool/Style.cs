//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game's style guide says of its effects, read from the tables in it (art.cfg [vfx] guide):
//
//      | Colour | | Family | Kept for |                         the palette: a name, #RRGGBB, its family, what it says
//      | Group | Seen from | Size, least - most | Stands, least - most | Gone after | Hides at most | Approved | Judged |
//
//  A limit is `least - most` with a unit: `0.8 - 1.6 % of the picture`, `1.2 - below 1.7 bodies`,
//  `80 - 300 ms`. `open` on a side: nobody has judged it, the number is told and not judged. `below` and
//  `above` leave the number itself out. What comes after a `;` is for people. A cell that is none of
//  this is named (Unread), never passed over. The tool has no limits of its own.
//

using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public enum Unit { Picture, Owner, Time }

public sealed record Limit(float? Least, bool Above, float? Most, bool Below, Unit Unit)
{
    private const float Slack = 0.02f;                  // a number in a guide is rounded

    public bool Weak(float value) => Least is { } least && (Above ? value <= least * (1f + Slack) : value < least * (1f - Slack));
    public bool Strong(float value) => Most is { } most && (Below ? value >= most * (1f - Slack) : value > most * (1f + Slack));
}

// One row: a group from some places. A limit that isn't there is open.
public sealed record GroupRow(string Group, (string Name, float Distance)[] Seen, Limit? Size, Limit? Stands, Limit? Gone, Limit? Hides, string? Approved, string Judged, string[] Unread, string Line)
{
    public bool Fits(Seen seen) => Seen.Any(s => s.Distance == (seen.Own ? 0f : seen.Distance));
}

public sealed record Tone(string Name, Vector4 Value, string Family, string For)
{
    public bool Grey => MathF.Max(Value.X, MathF.Max(Value.Y, Value.Z)) - MathF.Min(Value.X, MathF.Min(Value.Y, Value.Z)) < 0.06f;
}

public sealed partial class Style
{
    public readonly string File;                        // as art.cfg names it
    public readonly string[] Lines;
    public readonly List<Tone> Palette = [];
    public readonly List<GroupRow> Groups = [];
    public string Head = "";                            // the groups' columns, as they stand there

    // Null when the game names none.
    public static Style? Of(Game game)
    {
        var file = game.Art.GetString("vfx", "guide", "");
        if (file.Length == 0) return null;
        var path = Path.Combine(game.Root, file);
        return System.IO.File.Exists(path) ? new Style(file, System.IO.File.ReadAllLines(path)) : throw new ArtException($"art.cfg [vfx] guide: {file} is not there");
    }

    public Style(string file, string[] lines)
    {
        (File, Lines) = (file, lines);
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith('|') || !Rule().IsMatch(lines[i + 1])) continue;
            var head = Cells(lines[i]).Select(c => c.ToLowerInvariant()).ToArray();
            var rows = lines.Skip(i + 2).TakeWhile(l => l.TrimStart().StartsWith('|')).ToArray();
            if (head[0] == "group" && head.Contains("seen from"))
            {
                Head = lines[i].Trim();
                foreach (var row in rows) Groups.Add(Row(head, row.Trim()));
            }
            else if (Array.IndexOf(head, "family") is >= 0 and var family)
                foreach (var cells in rows.Select(Cells))
                    if (cells.Length > family && cells.Select(c => Setting.ColourOf(c.Trim('`'))).FirstOrDefault(c => c != null) is { } value)
                        Palette.Add(new Tone(cells[0].Trim('`'), value, cells[family], cells[^1]));
            i += rows.Length + 1;
        }
    }

    // Greys, what the game colours itself, and what broke off count for no family of an effect's.
    public bool Neutral(string family) => family is "matter" or "tint" || Palette.Count(t => t.Family == family && t.Grey) * 2 > Palette.Count(t => t.Family == family);

    public GroupRow[] RowsOf(string group) => [.. Groups.Where(g => g.Group.Equals(group, StringComparison.OrdinalIgnoreCase))];

    [GeneratedRegex(@"^\s*\|[\s:|-]+\|\s*$")]
    private static partial Regex Rule();

    private static string[] Cells(string line) => [.. line.Trim().Trim('|').Split('|').Select(c => c.Trim())];

    private static GroupRow Row(string[] head, string line)
    {
        var cells = Cells(line);
        var unread = new List<string>();
        string Cell(string begins) => Array.FindIndex(head, h => h.StartsWith(begins, StringComparison.Ordinal)) is >= 0 and var i && i < cells.Length ? cells[i] : "open";
        // What is for the tool: before the `;`, without the marks of the text.
        static string Bare(string cell) => cell.Split(';')[0].Replace("*", "").Replace("`", "").Trim();
        Limit? Read(string column, bool time)
        {
            var cell = Cell(column);
            if (LimitOf(Bare(cell), time, column is "gone" or "hides", out var limit)) return limit;
            unread.Add($"{column} `{cell}`");
            return null;
        }

        var seen = new List<(string, float)>();
        foreach (var place in Bare(Cell("seen")).Split(',', StringSplitOptions.TrimEntries))
            if (place.Equals("own view", StringComparison.OrdinalIgnoreCase)) seen.Add(("own view", 0f));
            else if (Text.Number(place.TrimEnd('m', ' '), out var metres) && metres > 0f) seen.Add((place, metres));
            else unread.Add($"seen from `{place}`");
        var approved = Bare(Cell("approved"));
        string? commit = null;
        if (Commit().Match(approved) is { Success: true } hash) commit = hash.Value;
        else if (approved.ToLowerInvariant() is not ("none" or "open" or "none yet" or "")) unread.Add($"approved `{approved}`");
        return new GroupRow(cells[0].Replace("`", ""), [.. seen], Read("size", false), Read("stands", true), Read("gone", true), Read("hides", true), commit, Cell("judged"), [.. unread], line);
    }

    [GeneratedRegex("^[0-9a-f]{7,40}\\b")]
    private static partial Regex Commit();

    [GeneratedRegex(@"^(?:(?<how>below|under|at most|above|over|at least)\s+)?(?<n>\d+(?:\.\d+)?)\s*(?<unit>%.*|[a-z][a-z ]*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Side();

    [GeneratedRegex(@"\s+(?:-|\u2013|\u2014|to)\s+|(?<=\d)\s*[-\u2013\u2014]\s*(?=\d)")]
    private static partial Regex Between();

    // alone: a single number is the most.
    public static bool LimitOf(string text, bool time, bool alone, out Limit? limit)
    {
        limit = null;
        if (text.Equals("open", StringComparison.OrdinalIgnoreCase)) return true;
        var sides = Between().Split(text);
        if (sides.Length > 2) return false;
        var numbers = new (float? Value, string How, string Unit)[sides.Length];
        for (var i = 0; i < sides.Length; i++)
        {
            if (sides[i].Trim().Equals("open", StringComparison.OrdinalIgnoreCase)) { numbers[i] = (null, "", ""); continue; }
            if (Side().Match(sides[i].Trim()) is not { Success: true } side) return false;
            numbers[i] = (float.Parse(side.Groups["n"].Value, CultureInfo.InvariantCulture), side.Groups["how"].Value.ToLowerInvariant(), side.Groups["unit"].Value.Trim().ToLowerInvariant());
        }
        if (numbers.All(n => n.Value == null)) return true;
        // `0.8 - 1.6 %`: the unit once, at the end.
        var last = numbers[^1].Unit.Length > 0 ? numbers[^1].Unit : numbers[0].Unit;
        (float Scale, Unit Unit)? Of(string unit) => time
            ? unit switch { "ms" => (0.001f, Unit.Time), "s" or "sec" or "second" or "seconds" => (1f, Unit.Time), _ => null }
            : unit.StartsWith('%') ? (1f, Unit.Picture) : unit.Length > 0 && unit is not ("ms" or "s" or "m") ? (1f, Unit.Owner) : null;
        var read = numbers.Select(n => Of(n.Unit.Length > 0 ? n.Unit : last)).ToArray();
        if (read.Any(r => r == null) || read.Any(r => r!.Value.Unit != read[0]!.Value.Unit)) return false;
        float? Value(int i) => numbers[i].Value * read[i]!.Value.Scale;
        static bool Up(string how) => how is "above" or "over" or "at least";
        static bool Down(string how) => how is "below" or "under" or "at most";
        if (sides.Length == 1)
        {
            var how = numbers[0].How;
            if (how.Length == 0 && !alone) return false;
            limit = Up(how) ? new Limit(Value(0), how != "at least", null, false, read[0]!.Value.Unit) : new Limit(null, false, Value(0), how is "below" or "under", read[0]!.Value.Unit);
            return true;
        }
        if (Down(numbers[0].How) || Up(numbers[1].How) || Value(0) > Value(1)) return false;
        limit = new Limit(Value(0), numbers[0].How is "above" or "over", Value(1), numbers[1].How is "below" or "under", read[0]!.Value.Unit);
        return true;
    }
}
