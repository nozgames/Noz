using System.Text;
using static NoZ.Design.Html;

namespace NoZ.Design;

// What a game draws with (Game.Body): the design as this request sees it, and the small pieces that look the same on
// every page. For HTML of its own: Html.
public sealed class Drawing(SitePaths paths, DesignData data, StateView states, Func<string, string> open)
{
    public SitePaths Paths { get; } = paths;
    public DesignData Data { get; } = data;
    public StateView States { get; } = states;

    public DevState Shown(string id) => States.Shown(Item(id));
    public Words Words(string id) => Data.Thing(id)?.Words ?? Design.Words.None;
    // Words in a line, with their links and numbers.
    public string Inline(string text) => Design.Words.Inline(text, Data);

    // Its state, a small icon: at the left edge of its row or card.
    public string Icon(string id) => Design.States.Icon(Shown(id));
    // How many of its parts are done, and what is open of it for the agents: after its name.
    public string Counts(string id) => Design.States.RowCount(States, Item(id)) + open(id);
    // Its picture, small; space: an empty place when it has none, so that the names stay in line.
    public string Thumb(string id, bool space = false) => Pictures.Thumb(Paths, id) ?? (space ? "<span class=\"thumb none\"></span>" : "");

    // Its name (a link, when it has a page), counts and sentence with its picture: the first cell of a list's row.
    public string Named(string id, bool space = false)
    {
        var t = Data.Thing(id) ?? throw new InvalidOperationException($"No thing {id}");
        return $"<div class=\"thing\">{Thumb(id, space)}<div><div class=\"row1\">{(t.HasPage ? $"<a href=\"{E(t.Link)}\">{E(t.Name)}</a>" : E(t.Name))} {Counts(id)}</div>{(t.Words.HasSummary ? $"<div class=\"line\">{Inline(t.Words.Summary)}</div>" : "")}</div></div>";
    }

    // Those that are put off and those ruled out, folded: at the end of a list, so that one can be brought back.
    public string Folds(IEnumerable<string> ids, params DevState[] which)
    {
        var sb = new StringBuilder();
        var all = ids.Select(Item).ToList();
        foreach (var state in which.Length > 0 ? which : [DevState.Backlog, DevState.RuledOut])
        {
            var items = all.Where(i => States.Shown(i) == state).ToList();
            if (items.Count == 0) continue;
            sb.Append("<details class=\"ruledout\"><summary>").Append(Design.States.Name(state)).Append(" (").Append(items.Count).Append(")</summary><ul>");
            foreach (var i in items)
                sb.Append("<li").Append(Spot(i.Id)).Append('>').Append(Design.States.Icon(state)).Append(Data.Thing(i.Id) is { HasPage: true } ? $"<a href=\"{E(i.Link)}\">{E(i.Name)}</a>" : E(i.Name)).Append("</li>");
            sb.Append("</ul></details>\n");
        }
        return sb.ToString();
    }

    StateItem Item(string id) => States.Find(id) ?? throw new InvalidOperationException($"No thing {id}");
}
