using System.Text;
using static NoZ.Design.Html;

namespace NoZ.Design;

// The pages, made on each request from the design folder (DesignData), the todos and the states. An
// area is an entry of areas.json, a thing a file of pages/: no page kind of its own for either.
public sealed partial class Pages(SitePaths paths, DesignData data, ItemStore items, PageList pages, StateView states, string? stateProblem)
{
    // What is asked, read once a request, newest first.
    IReadOnlyList<Asked>? _asked;
    IReadOnlyList<Asked> AllAsked => _asked ??= items.Asked();
    IReadOnlyList<Item>? _forAgents;
    IReadOnlyList<Item> ForAgents => _forAgents ??= [.. ItemStore.ForAgents([.. AllAsked.Select(a => a.Item)])];
    IEnumerable<Item> ForAgentsOn(string page) => ForAgents.Where(i => i.Pages.Contains(page)).Reverse();
    int Waiting => AllAsked.Count(a => a.Waits);

    // What is open on a page for the agents, beside its state (a link to its list at the bottom) or on its row.
    string TodoCount(string page, bool link)
    {
        var open = ForAgentsOn(page).ToList();
        if (open.Count == 0) return link ? "<a class=\"todocount none\" href=\"#todos\"></a>" : "";
        var words = ItemText.Counted(open);
        return link ? $"<a class=\"todocount\" href=\"#todos\">{words}</a>" : $"<span class=\"todocount\">{words}</span>";
    }

    View View(string page, Func<ThingsDirective, string>? things = null) => new(data, page, things, id => States.Icon(states.Shown(ItemOf(id))));

    Drawing Drawing => new(paths, data, states, id => TodoCount(id, link: false));

    int Rank(string id) => states.Shown(id) is { } s ? Array.IndexOf(States.ListOrder, s) : 0;

    StateItem ItemOf(string id) => states.Find(id) ?? throw new InvalidOperationException("No state item " + id);

    // A list's section heading: its state's icon and name, the icons' legend.
    static string SectionHeading(DevState s) =>
        $"<span class=\"sec s-{States.Key(s)}\">" + States.Icon(s) + $"<b>{States.Heading(s)}</b></span>";

    // The ruled-out things of a list, folded at its end, so one can be brought back.
    static void RuledOutFold(StringBuilder sb, IReadOnlyList<StateItem> items)
    {
        if (items.Count == 0) return;
        sb.Append("<details class=\"ruledout\"><summary>Ruled out (").Append(items.Count).Append(")</summary><ul>");
        foreach (var i in items)
            sb.Append("<li").Append(Spot(i.Id, i.Name, "Ruled out")).Append('>').Append(States.Icon(DevState.RuledOut)).Append("<a href=\"").Append(E(i.Link)).Append("\">").Append(E(i.Name)).Append("</a></li>");
        sb.Append("</ul></details>\n");
    }

    // At the right of a thing's way up, small: its state's icon and name, its kind, its children's progress, whether the
    // game has it, its todos.
    string StateLine(StateItem item, Thing t)
    {
        var shown = states.Shown(item);
        var line = $"<div class=\"stateline\"><span class=\"statename s-{States.Key(shown)}\">{States.Icon(shown)}{States.Name(shown)}</span>";
        if (t.Kind.Length > 0) line += "<span class=\"kindof\">" + E(t.Kind) + "</span>";
        line += States.ProgressOf(states, item);
        if (item.InBuild) line += "<span class=\"inbuild\"" + (t.Game.Count > 0 ? " title=\"" + E(string.Join(", ", t.Game)) + "\"" : "") + ">in the build</span>";
        return line + TodoCount(item.Id, link: true) + "</div>";
    }

    // A page; with a todo page id, its todos at the very bottom.
    string Page(string title, string nav, string body, string? todoPage = null)
    {
        // Every page shows states; without their file those are only the defaults.
        var sb = new StringBuilder();
        if (stateProblem != null) Errors(sb, [stateProblem]);
        sb.Append(body);
        if (todoPage != null) sb.Append(AskedHere(todoPage)).Append(TodoSection(todoPage));
        return Layout(title, nav, sb.ToString(), ForAgents.Count, Waiting, data.Areas, (File.Exists(Path.Combine(paths.Web, "game.css")), File.Exists(Path.Combine(paths.Web, "game.js"))));
    }

    // What is wrong in the files, at the top of the page it concerns (a directive's error is in its place instead).
    static void Errors(StringBuilder sb, IEnumerable<string> errors)
    {
        foreach (var e in errors) sb.Append("<p class=\"error\">").Append(E(e)).Append("</p>\n");
    }

    // --- Home -----------------------------------------------------------------------------------

    // What the game is, in its own words, how far everything is, and the areas as a table of contents.
    public string Home()
    {
        var words = data.Home;
        var sb = new StringBuilder();
        sb.Append("<h1 class=\"list\"").Append(Spot("home", "Home")).Append('>').Append(E(Game.Current.Name)).Append("</h1>\n");
        Errors(sb, data.Homeless.Select(e => e.ToString()));
        // Its first words and numbers, then where everything is; the sections after that.
        var (lead, sections) = words.Split();
        OwnWords(sb, "home", words with { Body = lead }, View("home"));
        var shown = states.Tree.Top.Select(states.Shown).ToList();
        sb.Append("<div class=\"gameprogress\">").Append(States.Bar(shown)).Append("<a class=\"counts\" href=\"/status\">");
        foreach (var s in States.ListOrder.Where(shown.Contains)) sb.Append("<span>").Append(States.Icon(s)).Append(shown.Count(x => x == s)).Append(' ').Append(States.Heading(s).ToLowerInvariant()).Append("</span>");
        sb.Append("</a>");
        if (Waiting > 0) sb.Append("<a class=\"more\" href=\"/for-you\">").Append(Waiting).Append(" for you</a>");
        sb.Append("</div>\n<div class=\"toc\">\n");
        foreach (var a in data.Areas)
        {
            // The name is the one link, all over its row (site.css): the line can have links of its own.
            sb.Append("<section").Append(Spot(a.PictureId, a.Name)).Append("><a class=\"aname\" href=\"/").Append(E(a.Id)).Append("\">").Append(E(a.Name)).Append("</a><div class=\"aintro\">").Append(Words.Inline(a.Intro, data)).Append("</div>").Append(States.Progress(states.Tree.InArea(a.Id).Select(states.Shown).ToList()));
            if (Pictures.Of(paths, a.PictureId) is { } picture) sb.Append("<img src=\"").Append(E(picture)).Append("\" alt=\"\">");
            sb.Append("</section>\n");
        }
        sb.Append("</div>\n");
        // Concepts of no thing in particular: a small link, not a nav item.
        if (Directory.Exists(paths.Concepts)) sb.Append("<p class=\"sub\"><a class=\"more\" href=\"/concepts\">Concepts</a></p>\n");
        if (sections.Length > 0) sb.Append("<div class=\"words\">").Append(Words.ToHtml(sections, View("home"))).Append("</div>\n");
        AgentNotes(sb, "home", words.AgentNotes, View("home"));
        return Page("Home", "home", sb.ToString(), "home");
    }

    // The words of a page that is no thing's: the first paragraph, then the rest.
    void OwnWords(StringBuilder sb, string id, Words words, View view)
    {
        if (words.HasSummary) sb.Append("<p class=\"lead\"").Append(Spot(id + "/summary", "Summary", words.Summary)).Append('>').Append(Words.Inline(words.Summary, data)).Append("</p>\n");
        if (words.Body.Length > 0) sb.Append("<div class=\"words\"").Append(Spot(id + "/words", "Words")).Append('>').Append(Words.ToHtml(words.Body, view)).Append("</div>\n");
    }

    // --- Status ---------------------------------------------------------------------------------

    // How far everything is: the game's progress, a row for each area, then each area's things by their state.
    public string StatusPage()
    {
        var sb = new StringBuilder("<h1 class=\"list\">Status</h1>\n");
        sb.Append("<div class=\"gameprogress\">").Append(States.Progress(states.Tree.Top.Select(states.Shown).ToList())).Append("</div>\n");
        DevState[] columns = [.. States.ListOrder, DevState.RuledOut];
        sb.Append("<table class=\"status\">\n<tr><th>Area</th><th>Resolved</th>");
        foreach (var s in columns) sb.Append("<th class=\"n\">").Append(States.Heading(s)).Append("</th>");
        sb.Append("<th class=\"n\">For agents</th></tr>\n");
        foreach (var a in data.Areas)
        {
            var shown = states.Tree.InArea(a.Id).Select(states.Shown).ToList();
            sb.Append("<tr").Append(Spot("status/" + a.Id, a.Name)).Append("><td><a href=\"#").Append(E(a.Id)).Append("\">").Append(E(a.Name)).Append("</a></td><td>").Append(shown.Count > 0 ? States.Progress(shown) : Number.Unset).Append("</td>");
            foreach (var s in columns) sb.Append(Count($"status/{a.Id}/{States.Key(s)}", States.Name(s), shown.Count(x => x == s)));
            sb.Append(Count($"status/{a.Id}/todos", "For agents", ForAgents.Count(t => t.Pages.Any(p => pages.Area(p) == a.Id)))).Append("</tr>\n");
        }
        sb.Append("</table>\n");
        foreach (var a in data.Areas)
        {
            var things = data.ListOf(a.Id).ToList();
            sb.Append("<h2 id=\"").Append(E(a.Id)).Append("\"><a href=\"/").Append(E(a.Id)).Append("\">").Append(E(a.Name)).Append("</a>").Append(TodoCount(a.Id, link: false)).Append("</h2>\n");
            if (things.Count == 0) sb.Append("<p class=\"empty\">No pages yet</p>\n");
            else List(sb, things, a.Name, sections: true);
        }
        sb.Append("<p class=\"sub\"><a class=\"more\" href=\"/style\">Style</a></p>\n");
        return Page("Status", "status", sb.ToString());
    }

    // What to use for what (Style.cs).
    public string StylePage() => Page("Style", "status", Style.Html());

    static string Count(string id, string label, int n) => Cell(id, label, n == 0 ? Number.Unset : n.ToString(System.Globalization.CultureInfo.InvariantCulture));

    // --- An area's page -------------------------------------------------------------------------

    // Its own words (areas/<id>.md), then its things as an index, where the words put it (things directives) or after them.
    public string? AreaPage(string areaId)
    {
        var area = data.Area(areaId);
        if (area == null) return null;
        // An area that is one thing the game makes is that thing's page.
        if (data.Thing(area.Id) is { } only) return ThingPage(only, area);
        var sb = new StringBuilder();
        sb.Append("<h1 class=\"list\"").Append(Spot(area.Id, area.Name)).Append('>').Append(E(area.Name)).Append("</h1>\n");
        Errors(sb, data.Errors.Where(e => e.File == area.File && !e.InPlace).Select(e => e.Text));
        if (Game.Current.Body(area, Drawing) is { } own)
        {
            OwnWords(sb, area.Id, area.Words with { Body = "" }, View(area.Id));
            sb.Append(own);
            OwnWords(sb, area.Id, area.Words with { Summary = "" }, View(area.Id));
            AgentNotes(sb, area.Id, area.Words.AgentNotes, View(area.Id));
            return Page(area.Name, area.Id, sb.ToString(), area.Id);
        }
        // The ruled out are on Status.
        var left = data.ListOf(area.Id).Where(t => t.HasPage && !states.RuledOut(t.Id)).ToList();
        var view = View(area.Id, things =>
        {
            var index = new StringBuilder();
            Index(index, data.ListOf(area.Id).Where(t => t.HasPage && !states.RuledOut(t.Id) && (things.Kind.Length == 0 || t.Kind == things.Kind)).ToList(), area.Name, kinds: things.Kind.Length == 0);
            left.RemoveAll(t => things.Kind.Length == 0 || t.Kind == things.Kind);
            return index.ToString();
        }) with { Placed = id => left.RemoveAll(t => t.Id == id) };
        OwnWords(sb, area.Id, area.Words, view);
        if (left.Count > 0)
        {
            if (area.Words.HasSummary || area.Words.Body.Length > 0) sb.Append("<h2>Pages</h2>\n");
            Index(sb, left, area.Name, kinds: true);
        }
        if (!data.ListOf(area.Id).Any() && !area.Words.HasSummary) sb.Append("<p class=\"empty\">No pages yet: <code>").Append(paths.Called(paths.Pages)).Append("/&lt;id&gt;.md</code></p>\n");
        AgentNotes(sb, area.Id, area.Words.AgentNotes, view);
        return Page(area.Name, area.Id, sb.ToString(), area.Id);
    }

    // Things in their order: the state a small icon, the name, the sentence, and the kind when some have one.
    void Index(StringBuilder sb, IReadOnlyList<Thing> things, string label, bool kinds)
    {
        if (things.Count == 0) return;
        kinds &= things.Any(t => t.Kind.Length > 0);
        sb.Append("<table class=\"list index\">\n<tr><th class=\"mark\"></th><th>Name</th><th>What it is</th>").Append(kinds ? "<th>Type</th>" : "").Append("</tr>\n");
        foreach (var t in things)
        {
            sb.Append("<tr").Append(Spot(t.Id, label + " / " + t.Name, t.Name)).Append("><td class=\"mark\">").Append(States.Icon(states.Shown(ItemOf(t.Id)))).Append("</td><td class=\"name\"><a href=\"").Append(E(t.Link)).Append("\">").Append(E(t.Name)).Append("</a></td><td class=\"what\">")
              .Append(t.Words.HasSummary ? Words.Inline(t.Words.Summary, data) : Number.Unset).Append("</td>");
            if (kinds) sb.Append("<td class=\"kind\">").Append(t.Kind.Length > 0 ? E(t.Kind) : Number.Unset).Append("</td>");
            sb.Append("</tr>\n");
        }
        sb.Append("</table>\n");
    }

    // Things as a list, a row each that opens its page: on Status in sections by the state they show
    // (In development, Ideas, Complete, Backlog), a thing's parts in their own order. The ruled out
    // are folded under it.
    void List(StringBuilder sb, IReadOnlyList<Thing> things, string label, bool sections)
    {
        var listed = things.Where(t => !states.RuledOut(t.Id)).ToList();
        if (sections) listed = [.. listed.OrderBy(t => Rank(t.Id))];
        // A thing's kind is a column of its own, once at least half of them have one.
        var kinded = things.Count(t => t.Kind.Length > 0);
        var hasKind = kinded > 0 && kinded * 2 >= things.Count;
        // Once one thing here has a picture, the others keep its space: the names stay in line.
        var anyPicture = things.Any(t => Pictures.Of(paths, t.Id) != null);
        if (listed.Count > 0)
        {
            sb.Append("<table class=\"list sortable\">\n<tr><th class=\"mark\"></th><th>Name</th>").Append(hasKind ? "<th>Type</th>" : "").Append("</tr>\n");
            DevState? section = null;
            foreach (var t in listed)
            {
                var item = ItemOf(t.Id);
                var shownState = states.Shown(item);
                if (sections && shownState != section)
                {
                    section = shownState;
                    sb.Append("<tr class=\"group\"><td colspan=\"").Append(hasKind ? 3 : 2).Append("\">").Append(SectionHeading(shownState)).Append("</td></tr>\n");
                }
                sb.Append("<tr").Append(Spot(t.Id, label + " / " + t.Name, t.Name)).Append(" class=\"st-").Append(States.Key(shownState)).Append("\"><td class=\"mark\">").Append(States.Icon(shownState)).Append("</td><td class=\"thing\" data-sort=\"").Append(E(t.Name)).Append("\"><div class=\"thing\">");
                sb.Append(Pictures.Thumb(paths, t.Id) ?? (anyPicture ? "<span class=\"thumb none\"></span>" : ""));
                sb.Append("<div><div class=\"row1\"><a href=\"").Append(E(t.Link)).Append("\">").Append(E(t.Name)).Append("</a> ");
                sb.Append(States.RowCount(states, item)).Append(TodoCount(t.Id, link: false)).Append("</div>");
                if (t.Words.HasSummary) sb.Append("<div class=\"line\">").Append(Words.Inline(t.Words.Summary, data)).Append("</div>");
                sb.Append("</div></div></td>");
                if (hasKind) sb.Append("<td class=\"kind\">").Append(E(t.Kind)).Append("</td>");
                sb.Append("</tr>\n");
            }
            sb.Append("</table>\n");
        }
        RuledOutFold(sb, things.Where(t => states.RuledOut(t.Id)).Select(t => ItemOf(t.Id)).ToList());
    }

    // --- A thing's page -------------------------------------------------------------------------

    public string? Thing(string areaId, string slug) => data.At(areaId, slug) is [var t] && data.Area(t.Area) is { } area ? ThingPage(t, area) : null;

    // Its picture, when it has one, beside its sentence, the game's tiles and those that follow in its words; the rest of
    // what comes before its first section; what the game draws of it; its parts; its concepts; its sections; the agent
    // notes, folded.
    string ThingPage(Thing t, AreaRow area)
    {
        var n = t.Name;
        var sb = new StringBuilder();
        var view = View(t.Id);
        sb.Append("<div class=\"top\"><div class=\"crumb\">");
        // The page of an area itself has nothing above it.
        var itself = t.Id == area.Id;
        if (!itself) sb.Append("<a href=\"/").Append(E(area.Id)).Append("\">").Append(E(area.Name)).Append("</a> / ");
        var above = new List<Thing>();
        for (var p = data.Parent(t); p != null; p = data.Parent(p)) above.Insert(0, p);
        foreach (var p in above) sb.Append("<a href=\"").Append(E(p.Link)).Append("\">").Append(E(p.Name)).Append("</a> / ");
        sb.Append(itself ? "" : E(n)).Append("</div>").Append(StateLine(ItemOf(t.Id), t)).Append("</div>\n");
        sb.Append("<h1").Append(Spot(t.Id, n)).Append('>').Append(E(n)).Append("</h1>\n");
        Errors(sb, t.Errors.Where(e => !e.InPlace).Select(e => e.Text));

        var (lead, sections) = t.Words.Split();
        var (tiles, rest) = LeadingTiles(lead);
        var picture = Pictures.Of(paths, t.Id);
        sb.Append(picture != null ? "<div class=\"hero\">\n" + Picture(picture, t.Id + "/picture", n, Pictures.IsIcon(paths, t.Id)) + "<div>\n" : "<div class=\"intro\">\n");
        Summary(sb, t.Id, n, t.Words);
        var own = Game.Current.Tiles(t, paths.Root).ToList();
        if (own.Count > 0)
        {
            sb.Append(picture != null ? "<div class=\"stats\">\n" : "<div class=\"stats wide\">\n");
            foreach (var s in own) Stat(sb, t.Id + "/" + s.Key, s.Label, s.Value, s.Unit, s.Calculated, s.Note.Length > 0 ? s.Note : null, s.Proposal);
            sb.Append("</div>\n");
        }
        sb.Append(Directive.Render(tiles, view, picture != null ? "stats" : "stats wide"));
        sb.Append(picture != null ? "</div>\n</div>\n" : "</div>\n");

        if (rest.Length > 0) sb.Append("<div class=\"words\">").Append(Words.ToHtml(rest, view)).Append("</div>\n");
        sb.Append(Game.Current.Body(t, Drawing));
        var children = data.ChildrenOf(t.Id).Where(c => c.HasPage).ToList();
        if (children.Count > 0)
        {
            sb.Append("<h2>Parts</h2>\n");
            List(sb, children, n, sections: false);
        }
        ConceptsSection(sb, t.Id, n);
        if (sections.Length > 0) sb.Append("<div class=\"words\"").Append(Spot(t.Id + "/words", "Words")).Append('>').Append(Words.ToHtml(sections, view)).Append("</div>\n");
        AgentNotes(sb, t.Id, t.Words.AgentNotes, view);
        return Page(n, t.Area, sb.ToString(), t.Id);
    }

    // The address of several things: none of them, and what is wrong in their files. Null: there is one, or none.
    public string? Clash(string areaId, string slug)
    {
        var same = data.At(areaId, slug);
        if (same.Count < 2) return null;
        var sb = new StringBuilder("<h1>").Append(E(same[0].Link)).Append("</h1>\n");
        Errors(sb, same.SelectMany(t => t.Errors).Select(e => e.ToString()));
        return Page(same[0].Link, areaId, sb.ToString());
    }

    // The tiles (and proposals) the text begins with, and what comes after them.
    static (List<Directive> Tiles, string Remaining) LeadingTiles(string text)
    {
        var tiles = new List<Directive>();
        var lines = text.Split('\n');
        var i = 0;
        for (; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            if (Directive.Of(lines[i]) is not { } d || d is not (TileDirective or ProposalDirective or BadDirective { Name: "tile" or "proposal" })) break;
            tiles.Add(d);
        }
        return (tiles, string.Join('\n', lines[i..]));
    }

    void Summary(StringBuilder sb, string id, string name, Words words)
    {
        if (words.HasSummary) sb.Append("<p class=\"lead\"").Append(Spot(id + "/summary", name + " / Summary", words.Summary)).Append('>').Append(Words.Inline(words.Summary, data)).Append("</p>\n");
        else sb.Append("<p class=\"lead missing\"").Append(Spot(id + "/summary", name + " / Summary", "")).Append(">No words yet: <code>").Append(paths.Called(paths.Pages)).Append('/').Append(E(id)).Append(".md</code></p>\n");
    }

    // A thing's concepts (design/images/<id>/concepts, captioned by images/<id>/concepts.json).
    void ConceptsSection(StringBuilder sb, string id, string name)
    {
        var groups = Concepts.Read(Path.Combine(paths.Images, id, "concepts"), Path.Combine(paths.Images, id, "concepts.json"), "/images/" + Uri.EscapeDataString(id) + "/concepts");
        if (groups.Count == 0) return;
        sb.Append("<h2>Concepts</h2>\n");
        Concepts.Grid(sb, groups, id + "/concepts/", name, g => g.Path);
    }

    // Concepts that belong to no thing: design/concepts/<topic>/..., captioned by design/concepts.json
    // ("file": "mood/dusk.png"); a topic a section, its sub folders groups in it.
    public string ConceptsPage()
    {
        var sb = new StringBuilder();
        sb.Append("<h1 class=\"list\">Concepts</h1>\n");
        var groups = Concepts.Read(paths.Concepts, Path.Combine(paths.Design, "concepts.json"), "/concepts");
        static string Topic(Concepts.Group g) => g.Path.Split('/')[0];
        foreach (var topic in groups.GroupBy(Topic))
        {
            if (topic.Key.Length > 0) sb.Append("<h2>").Append(E(topic.Key)).Append("</h2>\n");
            Concepts.Grid(sb, topic, "concepts/", "Concepts", g => g.Path.Length > topic.Key.Length ? g.Path[(topic.Key.Length + 1)..] : null);
        }
        if (groups.Count == 0) sb.Append("<p class=\"empty\">None yet: <code>").Append(paths.Called(paths.Concepts)).Append("/&lt;topic&gt;/</code></p>\n");
        return Page("Concepts", "", sb.ToString(), "concepts");
    }

    // Folded, at the end of a page's words.
    static void AgentNotes(StringBuilder sb, string id, string notes, View view)
    {
        if (notes.Length > 0)
            sb.Append("<details class=\"agent\"><summary>Agent notes</summary><div").Append(Spot(id + "/notes", "Agent notes")).Append('>').Append(Words.ToHtml(notes, view)).Append("</div></details>\n");
    }

    public string NotFound() => Page("Not found", "", "<h1>Not found</h1><p class=\"sub\">No such page. <a href=\"/\">Home</a></p>");
}
