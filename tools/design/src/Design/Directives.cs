using System.Text;
using System.Text.RegularExpressions;
using static NoZ.Design.Html;

namespace NoZ.Design;

// A line of a page that shows more than words (design/README.md "Directives"):
//   {{tile <ref> ["<label>"] [<form>]}}         a number of the game (Game.Number)
//   {{proposal "<label>" "<value>"}}            a number the game doesn't have yet
//   {{numbers <table>}}                         a whole table of the game, for the agent notes
//   {{picture <file> "<caption>"}}              a file of design/images
//   {{step "<title>" ["<line>"] [<page>...]}}   a step of an order of work, with its pages' states; {{part ...}}
//                                               the same without a number, for work in no order
//   {{things [<kind>]}}                         the index of an area's things (Pages.cs)
//   {{<a game's own>}}                        what Game.Blocks names
// Among the words and in a table's cell (Words.Inline):
//   {{<ref> [<form>]}}                          a number, its reference alone. The forms: % as a share of 100,
//                                               +% what it adds or takes, - without its unit
//   {{sound <file> ["<words>"]}}                a small player for a file of design/images (Sound.cs)
// One that can't be shown says why (Why): the page shows it in its place, `check` lists it.
public abstract partial record Directive(string Source)
{
    // Why it can't be shown on the page with this id; null: it can.
    public virtual string? Why(DesignData data, string page) => null;

    [GeneratedRegex("\"([^\"]*)\"|([^\\s\"]+)")]
    private static partial Regex Token { get; }

    [GeneratedRegex(@"^\{\{\s*([^\s{}""]*)")]
    private static partial Regex FirstWord { get; }

    [GeneratedRegex(@"^\{\{[^{}]*\}\}$")]
    private static partial Regex Alone { get; }

    static readonly string[] Names = ["tile", "proposal", "numbers", "picture", "step", "part", "things"];

    // Quoted: it stood in quotes, so it is a text, never a name or a form.
    static List<(string Text, bool Quoted)> Tokens(string inside) => [.. Token.Matches(inside).Select(m => m.Groups[1].Success ? (m.Groups[1].Value.Trim(), true) : (m.Value, false))];

    static bool IsReference(string word) => word.Contains('.') || Game.Current.Calculated.Contains(word);

    // The directive a line is; null for a line that is words, also when they begin with a number of the game.
    public static Directive? Of(string line)
    {
        var text = line.Trim();
        if (FirstWord.Match(text) is not { Success: true } start) return null;
        var first = start.Groups[1].Value;
        // A sound is among words, also when it is alone in its line.
        if (first == "sound" && !Game.Current.Blocks.Contains(first)) return null;
        if (!Names.Contains(first) && !Game.Current.Blocks.Contains(first) && (!Alone.IsMatch(text) || IsReference(first))) return null;
        BadDirective Bad(string why, string name = "") => new(text, name, why);

        if (!text.EndsWith("}}", StringComparison.Ordinal) || text.Length < 4) return Bad("no }} at the end of the line");
        var inside = text[2..^2];
        if (inside.Contains("{{", StringComparison.Ordinal) || inside.Contains("}}", StringComparison.Ordinal)) return Bad("one directive a line");
        if (inside.Count(c => c == '"') % 2 != 0) return Bad("a \" is missing");
        var words = Tokens(inside);
        if (words.Count == 0) return Bad("empty");

        var (name, args) = (words[0].Text, words[1..]);
        if (args.Any(a => a.Text.Length == 0)) return Bad("an empty text", name);
        Directive Is(bool good, string form, Func<Directive> made) => good ? made() : Bad($"it is {{{{{form}}}}}", name);
        var names = args.Where(a => !a.Quoted).Select(a => a.Text).ToList();
        var texts = args.Where(a => a.Quoted).Select(a => a.Text).ToList();
        return name switch
        {
            "tile" => Is(args.Count > 0 && !args[0].Quoted && names.Count is 1 or 2 && texts.Count < 2 && names.Skip(1).All(Number.Forms.Contains), "tile <ref> [\"<label>\"] [%|+%|-]",
                () => new TileDirective(text, names[0], texts.ElementAtOrDefault(0) ?? "", names.ElementAtOrDefault(1) ?? "")),
            "proposal" => Is(texts.Count == 2 && names.Count == 0, "proposal \"<label>\" \"<value>\"", () => new ProposalDirective(text, texts[0], texts[1])),
            "numbers" => Is(names.Count == 1 && texts.Count == 0, "numbers <table>", () => new NumbersDirective(text, names[0])),
            "picture" => Is(names.Count == 1 && texts.Count == 1, "picture <file> \"<caption>\"", () => new PictureDirective(text, names[0], texts[0])),
            "step" or "part" => Is(texts.Count is 1 or 2 && args[0].Quoted, name + " \"<title>\" [\"<line>\"] [<page>...]", () => new StepDirective(text, name == "step", texts[0], texts.ElementAtOrDefault(1) ?? "", names)),
            "things" => Is(texts.Count == 0 && names.Count < 2, "things [<kind>]", () => new ThingsDirective(text, names.ElementAtOrDefault(0) ?? "")),
            _ when Game.Current.Blocks.Contains(name) => Game.Current.Block(text, name, names, texts),
            _ => Bad($"no directive {name}: {string.Join(", ", Names.Append("sound").Concat(Game.Current.Blocks))}"),
        };
    }

    // A number or a sound among the words, by what stands between its {{ and }}.
    public static Directive InWords(string inside)
    {
        var text = "{{" + inside + "}}";
        var words = Tokens(inside);
        if (words is [("sound", false), .. var args])
            return inside.Count(c => c == '"') % 2 == 0 && args is [(_, false)] or [(_, false), ({ Length: > 0 }, true)] ? new SoundDirective(text, args[0].Text, args.Count > 1 ? args[1].Text : "")
                : new BadDirective(text, "sound", "it is {{sound <file>}} or {{sound <file> \"<words>\"}}");
        if (words.Count > 0 && (Names.Contains(words[0].Text) || Game.Current.Blocks.Contains(words[0].Text))) return new BadDirective(text, "", "a directive has a line of its own");
        return words.Count is 1 or 2 && !words.Any(w => w.Quoted) && words.Skip(1).All(w => Number.Forms.Contains(w.Text))
            ? new ValueDirective(text, words[0].Text, words.Count == 2 ? words[1].Text : "")
            : new BadDirective(text, "", "a number among words is {{<ref>}} or {{<ref> %}}, a sound {{sound <file>}}");
    }

    // Directives one after another: tiles side by side make one row, pictures stand side by side, steps
    // are one list. tiles: the class of a row of tiles.
    public static string Render(IReadOnlyList<Directive> group, View view, string tiles = "stats wide")
    {
        bool Shows(Directive d) => d.Why(view.Data, view.Page) == null;
        var sb = new StringBuilder();
        for (var i = 0; i < group.Count;)
        {
            List<T> Run<T>() where T : Directive => [.. group.Skip(i).TakeWhile(d => d is T && Shows(d)).Cast<T>()];
            if (group[i].Why(view.Data, view.Page) is { } why)
            {
                sb.Append("<p class=\"error\"><code>").Append(E(group[i].Source)).Append("</code> ").Append(E(why)).Append("</p>\n");
                i++;
                continue;
            }
            switch (group[i])
            {
                case ITile:
                    var row = group.Skip(i).TakeWhile(d => d is ITile && Shows(d)).Cast<ITile>().ToList();
                    sb.Append("<div class=\"").Append(tiles).Append("\">\n");
                    foreach (var t in row) t.Tile(sb, view);
                    sb.Append("</div>\n");
                    i += row.Count;
                    break;
                case PictureDirective:
                    var pictures = Run<PictureDirective>();
                    sb.Append("<div class=\"pictures\">\n");
                    foreach (var p in pictures) p.Figure(sb, view);
                    sb.Append("</div>\n");
                    i += pictures.Count;
                    break;
                case StepDirective:
                    var steps = Run<StepDirective>().TakeWhile(s => s.Numbered == ((StepDirective)group[i]).Numbered).ToList();
                    sb.Append(steps[0].Numbered ? "<ol class=\"steps\">\n" : "<ol class=\"steps parts\">\n");
                    foreach (var s in steps) s.Step(sb, view);
                    sb.Append("</ol>\n");
                    i += steps.Count;
                    break;
                case DrawnDirective drawn:
                    drawn.Draw(sb, view);
                    i++;
                    break;
                case var other: throw new InvalidOperationException("Nothing draws " + other.Source);
            }
        }
        return sb.ToString();
    }

    // A value's key from its label: "Quiet time" -> "quiet_time".
    public static string Key(string text) => Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
}

// Name: the directive it was meant to be, "" when that can't be told.
public sealed record BadDirective(string Source, string Name, string Problem) : Directive(Source)
{
    public override string? Why(DesignData data, string page) => Problem;
}

// Where words are shown: the page's id, what is known of the design, how an area's page draws its things, and a page's
// state as an icon.
public sealed record View(DesignData Data, string Page, Func<ThingsDirective, string>? Things = null, Func<string, string>? StateIcon = null, Action<string>? Placed = null);

// One that stands alone, and draws itself.
public abstract record DrawnDirective(string Source) : Directive(Source)
{
    public abstract void Draw(StringBuilder sb, View view);
}

public interface ITile
{
    void Tile(StringBuilder sb, View view);
}

// Label: "" for the number's own.
public sealed record TileDirective(string Source, string Reference, string Label, string Form) : Directive(Source), ITile
{
    public override string? Why(DesignData data, string page) => data.Number(Reference, out var problem) == null ? problem : null;

    public void Tile(StringBuilder sb, View view)
    {
        var number = view.Data.Number(Reference, out _)!;
        var (value, unit) = number.Shown(Form);
        Stat(sb, Reference, Label.Length > 0 ? Label : number.Label, value, unit, calc: number.Calculated, title: Reference);
    }
}

public sealed record ProposalDirective(string Source, string Label, string Value) : Directive(Source), ITile
{
    public void Tile(StringBuilder sb, View view) => Stat(sb, view.Page + "/proposal/" + Key(Label), Label, Value, proposal: true);
}

// A number among the words.
public sealed record ValueDirective(string Source, string Reference, string Form) : Directive(Source)
{
    public override string? Why(DesignData data, string page) => data.Number(Reference, out var problem) == null ? problem : null;
}

// Every number of a table (those that begin with its name), exactly as the game has it.
public sealed record NumbersDirective(string Source, string Table) : DrawnDirective(Source)
{
    public override string? Why(DesignData data, string page) => References(data).Any() ? null : $"no numbers {Table}.*";

    public IEnumerable<string> References(DesignData data) => Game.Current.Numbers(data.Paths.Root).Where(n => n.StartsWith(Table + ".", StringComparison.Ordinal));

    public override void Draw(StringBuilder sb, View view)
    {
        sb.Append("<table class=\"numbers\">\n<tr><th>").Append(E(Table)).Append("</th><th>In the code</th><th class=\"n\">Value</th><th></th></tr>\n");
        foreach (var reference in References(view.Data))
        {
            if (view.Data.Number(reference, out _) is not { } n) continue;
            sb.Append("<tr").Append(Spot(reference)).Append("><td>").Append(E(n.Label)).Append("</td><td><code>").Append(E(reference)).Append("</code></td>")
              .Append(Cell(reference + "/value", n.Label, Number.Exact(n.Value))).Append("<td class=\"unit\">").Append(E(n.Unit)).Append("</td></tr>\n");
        }
        sb.Append("</table>\n");
    }
}

// Kind: "" for all of them.
public sealed record ThingsDirective(string Source, string Kind) : DrawnDirective(Source)
{
    public override string? Why(DesignData data, string page) =>
        data.Area(page) == null ? "only an area's page has an index of its things"
        : Kind.Length > 0 && !data.ListOf(page).Any(t => t.Kind == Kind) ? $"nothing in {page} is of the kind {Kind}" : null;

    public override void Draw(StringBuilder sb, View view) => sb.Append(view.Things?.Invoke(this));
}

// Pages: the things it is about, by id. A step has no state of its own: it shows theirs.
public sealed record StepDirective(string Source, bool Numbered, string Title, string Line, IReadOnlyList<string> Pages) : Directive(Source)
{
    public override string? Why(DesignData data, string page) => Pages.FirstOrDefault(p => data.Thing(p) == null) is { } gone ? $"no page {gone}" : null;

    public void Step(StringBuilder sb, View view)
    {
        sb.Append("<li").Append(Spot(view.Page + "/step/" + Key(Title))).Append("><div class=\"steptitle\">").Append(E(Title)).Append("</div>");
        if (Line.Length > 0) sb.Append("<div class=\"stepline\">").Append(E(Line)).Append("</div>");
        if (Pages.Count > 0)
        {
            sb.Append("<div class=\"steppages\">");
            foreach (var t in Pages.Select(p => view.Data.Thing(p)!)) sb.Append("<a href=\"").Append(E(t.Link)).Append("\">").Append(view.StateIcon?.Invoke(t.Id)).Append(E(t.Name)).Append("</a>");
            sb.Append("</div>");
        }
        sb.Append("</li>\n");
    }
}

// File: under design/images, "original.field2/shot.jpg".
public sealed record PictureDirective(string Source, string File, string Caption) : Directive(Source)
{
    // One that Git LFS hasn't brought yet is there: it is named, not shown.
    public override string? Why(DesignData data, string page) =>
        ServedFile.Named(data.Paths, Address(File)) is not { } named ? "a picture is a .png, .jpg, .webp or .mp4 by its path in " + data.Paths.Called(data.Paths.Images)
        : Sound.Is(named) ? $"a sound is {{{{sound {File}}}}}"
        : System.IO.File.Exists(named.Path) ? null : $"no {data.Paths.Called(data.Paths.Images)}/{File}";

    public static string Address(string file) => "/images/" + string.Join('/', file.Split('/').Select(Uri.EscapeDataString));

    public void Figure(StringBuilder sb, View view) => Figure(sb, view.Data.Paths, File, Caption);

    public static void Figure(StringBuilder sb, SitePaths paths, string name, string caption)
    {
        var address = Address(name);
        sb.Append("<figure").Append(Spot("picture/" + name)).Append('>');
        if (ServedFile.At(paths, address) is not { } file) sb.Append("<div class=\"notpulled\">in Git LFS, not pulled: <code>git lfs pull</code></div>");
        else if (file.Type.StartsWith("video/", StringComparison.Ordinal)) sb.Append("<video src=\"").Append(E(address)).Append("\" muted loop playsinline controls preload=\"metadata\"></video>");
        else sb.Append(Zoom(address, E(caption), lazy: false));
        sb.Append("<figcaption>").Append(E(caption)).Append("</figcaption></figure>\n");
    }
}
