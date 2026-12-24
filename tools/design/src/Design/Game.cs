using System.Globalization;
using System.Text;

namespace NoZ.Design;

// What only a game knows (docs/new-game.md). A game's
// tools/DesignSite has one of these and runs DesignProgram with it. Everything but the name has a
// default, so a game fills in only what it has.
public abstract class Game
{
    // The game this program is of: one a process, set by DesignProgram.
    public static Game Current { get; set; } = new NoGame();

    public abstract string Name { get; }
    // The colour of its name and of what is picked out on its site.
    public virtual string Accent => "#d7e34a";
    // Its sites' addresses: a port of this range for each checkout. Each game on a PC takes a range of its own.
    public virtual int PortBase => 32000;
    public virtual int PortRange => 1000;

    // --- its numbers, from its own code ---

    // The names of those that are worked out and have no dot in them: "boost-height".
    public virtual IReadOnlyCollection<string> Calculated => [];
    // Every number a page can name: "ball.ThrowSpeed", or a calculated one by a name of its own.
    public virtual IEnumerable<string> Numbers(string root) => [];
    // Null, and why, for one it doesn't have.
    public virtual Number? Number(string reference, string root, out string? problem)
    {
        problem = $"no number {reference}";
        return null;
    }
    // Those `check` wants on a page.
    public virtual IEnumerable<string> MustShow(string root) => [];

    // --- its pages ---

    // Why a name a page's `game:` gives (one without a '/', which is a path) is nothing of the game; null: it is.
    public virtual string? NotOfTheGame(string name, string root) => $"{name}: a path from the root has a / in it";
    // Whether the game has this thing, besides what its `game:` says.
    public virtual bool InBuild(string page, string root) => false;
    // What else is wrong between the design and the game, a line each.
    public virtual IEnumerable<string> Check(DesignData data) => [];
    // The same, where a branch may have what is missing (a file of the game that a page names): with a site in a folder of
    // its own it is named and not counted, for that is every checkout's; in the game's repository it counts as any.
    public virtual IEnumerable<string> Missing(DesignData data) => [];

    // --- pages it makes from its own tables ---

    // A thing each, in their order; design/pages/<id>.md has only their words then, without a header.
    public virtual IEnumerable<Made> Things(string root) => [];
    // The numbers at the top of a thing's page, before those its words name.
    public virtual IEnumerable<Tile> Tiles(Thing thing, string root) => [];
    // What only the game can draw of a thing (its attacks, its mods), as HTML: after its tiles, before its parts and
    // the sections of its words. The rest of the page is the site's.
    public virtual string Body(Thing thing, Drawing on) => "";
    // The same of an area's page, in place of the list of its things; null: that list.
    public virtual string? Body(AreaRow area, Drawing on) => null;
    // The file of a thing's picture when it is not design/images/<id>/main.png; null: it has none.
    // paths: for a game that looks among the site's own files (paths.Images), which may not be under the root.
    public virtual string? Picture(string page, SitePaths paths) => Picture(page, paths.Root);
    public virtual string? Picture(string page, string root) => null;
    // The pages an F11 note is about, the likeliest first, before those whose names stand in it.
    // paths: for a game that reads the site's pages for it (DesignData.Load(paths)).
    public virtual IEnumerable<string> About(Note note, SitePaths paths) => About(note, paths.Root);
    public virtual IEnumerable<string> About(Note note, string root) => [];
    // Its own look: tools/DesignSite/web/game.css and game.js, when they are there.

    // --- its own {{...}} lines ---

    public virtual IReadOnlyList<string> Blocks => [];
    // The line as a directive that draws itself; a BadDirective says what is wrong with it.
    // names: its words that stood in no quotes; texts: those that did.
    public virtual Directive Block(string source, string name, IReadOnlyList<string> names, IReadOnlyList<string> texts) => new BadDirective(source, name, "nothing draws it");

    sealed class NoGame : Game { public override string Name => "Design"; }
}

// A thing a game makes from its tables. Page: false for one that has a state and counts for its parent, but no page of
// its own (a gun's mod, a perk): it is on its parent's, else on its area's. One with the id of its area is that area's
// page. Summary: its sentence until its words have one.
public sealed record Made(string Id, string Name, string Area, string Kind = "", string Parent = "", bool InBuild = false, bool Page = true, string Summary = "");

// A number at the top of a page. Key: what it is on that page ("health"). Note: said when pointed at.
public sealed record Tile(string Key, string Label, string Value, string Unit = "", string Note = "", bool Calculated = false, bool Proposal = false);

// A number of the game as a page shows it. Reference: what a page names it by. Unit: "m/s", "s", "×",
// "" for a count. Calculated: worked out, not in a table of the game.
public sealed record Number(string Reference, string Label, double Value, string Unit, bool Calculated = false)
{
    // As a page asks for it: "" as it is, "%" as a share of 100, "+%" what it adds or takes, "-" without its unit.
    public static readonly string[] Forms = ["%", "+%", "-"];

    public (string Value, string Unit) Shown(string form = "") => form switch
    {
        "%" => (Round(Value * 100), "%"),
        "+%" => (Round(Math.Abs(Value - 1) * 100), "%"),
        "-" => (Round(Value), ""),
        // One player, one goal.
        _ => (Round(Value), Value == 1 && Unit.Length > 3 && Unit.EndsWith('s') ? Unit[..^1] : Unit),
    };

    // Among words: "10 m/s", "1.35×", "26%".
    public string InWords(string form = "") => Shown(form) is var (value, unit) && unit.Length > 0 ? value + (unit is "%" or "×" ? "" : " ") + unit : value;

    // A dash for none.
    public const string Unset = "–";

    // As a page shows it: large numbers whole or with one decimal, small ones with two.
    public static string Round(double value) => N(value, Math.Abs(value) >= 10 ? 1 : 2);

    // As the table has it, for the agents.
    public static string Exact(double value) => N(value, 5);

    static string N(double value, int decimals)
    {
        if (!double.IsFinite(value)) return Unset;
        // + 0: what rounds to nothing is 0, not -0.
        var shown = Math.Round(value, decimals, MidpointRounding.AwayFromZero) + 0.0;
        return shown.ToString(Math.Abs(shown) >= 10_000 ? "#,#0.#####" : "0.#####", CultureInfo.InvariantCulture);
    }
}

// A calculated table a game's block can draw: First says what its rows are, every column has its own unit.
public sealed record Grid(string Key, string First, IReadOnlyList<string> Columns, IReadOnlyList<string> Units, IReadOnlyList<string> RowNames, IReadOnlyList<IReadOnlyList<double>> Cells)
{
    public void Draw(StringBuilder sb)
    {
        sb.Append("<table class=\"grid\"").Append(Html.Spot(Key)).Append(">\n<tr><th>").Append(Html.E(First)).Append(" <span class=\"calc\">calculated</span></th>");
        foreach (var c in Columns) sb.Append("<th class=\"n\">").Append(Html.E(c)).Append("</th>");
        sb.Append("</tr>\n");
        for (var r = 0; r < RowNames.Count; r++)
        {
            sb.Append("<tr><td>").Append(Html.E(RowNames[r])).Append("</td>");
            for (var c = 0; c < Columns.Count; c++)
                sb.Append(Html.Cell($"{Key}/{RowNames[r]}/{Columns[c]}", Key, Number.Round(Cells[r][c]) + " " + Units[c]));
            sb.Append("</tr>\n");
        }
        sb.Append("</table>\n");
    }
}
