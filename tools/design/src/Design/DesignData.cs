using System.Text.Json;
using System.Text.RegularExpressions;

namespace NoZ.Design;

// An area of the site, a nav entry: its page at /<Id>, its things' pages at /<Id>/<slug>. Intro: its
// line on Home.
public sealed record AreaRow(string Id, string Name, string Intro)
{
    // What its page says (areas/<Id>.md, without a header; optional).
    public Words Words { get; init; } = Words.None;
    public string File => "areas/" + Id + ".md";
    // Its picture is filed like a thing's: images/area.<Id>/main.png.
    public string PictureId => "area." + Id;
}

// What the site shows, read from the design folder: the areas (areas.json, in the nav's order) and a
// thing for every file of pages/. Nothing of it is in code; read again on every request, so an edit
// shows at a reload. What is wrong in it is an error, shown where it is and listed by `check`.
public sealed partial class DesignData
{
    // Page ids and addresses that are the site's own.
    static readonly string[] Reserved = ["home", "for-you", "for-agents", "status", "todos", "review", "style", "concepts", "images", "items", "api", "health"];

    [GeneratedRegex("^[a-z0-9_-]+$")]
    private static partial Regex GoodArea { get; }

    public IReadOnlyList<AreaRow> Areas { get; }
    // By area, then order, then name. Those with an address only: the others are nothing but errors.
    public IReadOnlyList<Thing> Things { get; private set; } = [];
    // Everything wrong, the areas' first, then by file. Homeless: what no page but Home shows.
    public IReadOnlyList<DesignError> Errors { get; }
    public IReadOnlyList<DesignError> Homeless { get; }
    // Home's own words (design/pages/home.md, without a header; optional), and every directive on any page.
    public Words Home { get; } = Words.None;
    public IReadOnlyList<Directive> Directives { get; }
    // The names of the game's that the pages' headers give.
    public IReadOnlyList<string> GameNames { get; }
    const string NotAsked = "a question to the user is an item, not a paragraph: `ask` it (`convert` turns all of them into items)";

    // Every thing there is, one without an address too.
    public IReadOnlySet<string> Ids { get; }

    public SitePaths Paths { get; }
    readonly GameFiles _files;
    readonly HashSet<string> _addresses;
    Dictionary<string, Thing> _byId = [];
    ILookup<string, Thing> _children = Array.Empty<Thing>().ToLookup(t => "");
    readonly Dictionary<string, (Number? Number, string? Problem)> _numbers = new(StringComparer.Ordinal);

    public static DesignData Load(SitePaths paths) => new(paths);

    DesignData(SitePaths paths)
    {
        Paths = paths;
        var folder = paths.Called(paths.Design);
        var loose = new List<DesignError>();
        Areas = ReadAreas(Path.Combine(paths.Design, "areas.json"), loose);
        var areas = Areas.Select(a => a.Id).ToList();
        _files = new GameFiles(paths.Root);
        var read = new List<Thing>();
        // The words that are no thing's: the areas' lines, their pages', Home's. Page: the one they are on.
        var words = new List<(string File, string Page, List<Shown> Shown, List<Link> Links, List<Question> Questions)>();
        void Loose(string file, string page, string[] lines, int first, bool inline = false)
        {
            var (shown, linked, asked) = PageFile.Scan(lines, first, inline);
            words.Add((file, page, shown, linked, asked));
        }
        // Words without a header, Home's and an area's.
        Words WordsOf(string file, string page, string text, string what)
        {
            if (text.TrimStart().StartsWith("---", StringComparison.Ordinal)) loose.Add(new(file, 1, $"{Path.GetFileName(file)} is {what} words, no thing: it has no header"));
            Loose(file, page, Words.Lines(text), 1);
            return Words.Parse(text);
        }
        foreach (var a in Areas) Loose("areas.json", "home", [a.Intro], 0, inline: true);
        Areas = [.. Areas.Select(a => File.Exists(Path.Combine(paths.Design, a.File)) ? a with { Words = WordsOf(a.File, a.Id, File.ReadAllText(Path.Combine(paths.Design, a.File)), "an area's") } : a)];
        if (Directory.Exists(paths.Areas))
            loose.AddRange(Directory.GetFiles(paths.Areas, "*.md").Select(f => Path.GetFileNameWithoutExtension(f)).Where(id => !areas.Contains(id)).Order(StringComparer.Ordinal)
                .Select(id => new DesignError($"areas/{id}.md", 0, $"no area {id} in {folder}/areas.json")));
        // The game's own things, then the files: a file of one of those has its words.
        var made = Game.Current.Things(paths.Root).ToList();
        foreach (var twice in made.GroupBy(m => m.Id).Where(g => g.Count() > 1).ToList())
        {
            loose.Add(new(PageFile.Name(twice.Key), 0, $"the game makes {twice.Count()} pages called {twice.Key}"));
            foreach (var m in twice.Skip(1)) made.RemoveAt(made.FindLastIndex(o => o.Id == m.Id));
        }
        var ids = made.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        void Add(Thing thing)
        {
            var id = thing.Id;
            if (Reserved.Contains(id) || areas.Contains(id) && !(ids.Contains(id) && thing.Area == id) || Areas.Any(a => a.PictureId == id)) thing = With(thing, $"{id} is the id of a page of the site itself");
            if (thing.Area.Length > 0 && !areas.Contains(thing.Area)) thing = With(thing with { Area = "" }, $"no area {thing.Area} in {folder}/areas.json", "area");
            if (Game.Current.InBuild(id, paths.Root)) thing = thing with { InBuild = true };
            read.Add(thing);
        }
        for (var i = 0; i < made.Count; i++)
        {
            var file = Path.Combine(paths.Design, PageFile.Name(made[i].Id));
            Add(PageFile.Of(made[i], File.Exists(file) ? File.ReadAllText(file) : null, i));
        }
        string[] pages = Directory.Exists(paths.Pages) ? Directory.GetFiles(paths.Pages, "*.md") : [];
        foreach (var file in pages.Order(StringComparer.Ordinal))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (ids.Contains(id)) continue;
            var text = File.ReadAllText(file);
            if (id == "home")
            {
                Home = WordsOf(PageFile.Name(id), id, text, "Home's");
                continue;
            }
            if (areas.Contains(id) && !text.TrimStart().StartsWith("---", StringComparison.Ordinal))
            {
                loose.Add(new(PageFile.Name(id), 0, $"{id} is an area: its words are {folder}/areas/{id}.md"));
                continue;
            }
            Add(PageFile.Parse(id, text, _files));
        }
        Directives = [.. words.SelectMany(w => w.Shown).Concat(read.SelectMany(t => t.Directives)).Select(s => s.Directive)];
        GameNames = [.. read.SelectMany(t => t.Game).Distinct(StringComparer.Ordinal)];

        // A parent that isn't there or has no page, or a thing that is in the end a part of itself.
        var parents = read.ToDictionary(t => t.Id, t => t.Parent, StringComparer.Ordinal);
        for (var i = 0; i < read.Count; i++)
        {
            var t = read[i];
            if (t.Parent.Length == 0) continue;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var up = t.Parent;
            while (up != t.Id && seen.Add(up) && parents.TryGetValue(up, out var next) && next.Length > 0) up = next;
            if (!parents.ContainsKey(t.Parent)) read[i] = With(t with { Parent = "" }, $"no page {t.Parent} for its parent", "parent");
            else if (up == t.Id) read[i] = With(t with { Parent = "" }, $"its parent {t.Parent} is a part of it", "parent");
            else if (read.First(p => p.Id == t.Parent).Area.Length == 0) read[i] = With(t with { Parent = "" }, $"its parent {t.Parent} has no area, so no page to be on", "parent");
        }
        // One without a page is on that of the nearest it is a part of, else on its area's.
        string PageOf(Thing t) => t.HasPage ? t.Link : read.Find(p => p.Id == t.Parent) is { } p ? PageOf(p) : "/" + t.Area;
        for (var i = 0; i < read.Count; i++)
            if (!read[i].HasPage) read[i] = read[i] with { On = PageOf(read[i]) };
        foreach (var same in read.Where(t => t.Area.Length > 0 && t.HasPage).GroupBy(t => t.Link).Where(g => g.Count() > 1).ToList())
            foreach (var t in same)
                read[read.FindIndex(r => r.Id == t.Id)] = With(t, $"its address {t.Link} is {string.Join(" and ", same.Where(o => o.Id != t.Id).Select(o => o.Id))}'s too");

        Ids = read.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        _addresses = read.Where(t => t.Area.Length > 0).Select(t => t.Link).Concat(areas.Select(a => "/" + a)).Concat(["/", "/for-you", "/for-agents", "/status", "/todos", "/concepts"]).ToHashSet(StringComparer.Ordinal);
        void Order()
        {
            Things = [.. read.Where(t => t.Area.Length > 0).OrderBy(t => areas.IndexOf(t.Area)).ThenBy(t => t.Order).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Id, StringComparer.Ordinal)];
            _byId = Things.ToDictionary(t => t.Id, StringComparer.Ordinal);
            _children = Things.Where(t => Parent(t) != null).ToLookup(t => t.Parent, StringComparer.Ordinal);
        }
        // What is wrong in the words can depend on every page (a link, an index): looked at once they are all there.
        Order();
        loose.AddRange(words.SelectMany(w => InWords(w.File, w.Page, w.Shown, w.Links)));
        read = [.. read.Select(t => t with { Errors = [.. t.Errors, .. InWords(t.File, t.Id, t.Directives, t.Links)] })];
        Order();
        loose.AddRange(words.SelectMany(w => w.Questions.Select(q => new DesignError(w.File, q.Line, NotAsked, InPlace: true))));
        read = [.. read.Select(t => t with { Errors = [.. t.Errors, .. t.Questions.Select(q => new DesignError(t.File, q.Line, NotAsked, InPlace: true))] })];
        loose = [.. loose.Select(e => e with { Folder = folder })];
        read = [.. read.Select(t => t with { Errors = [.. t.Errors.Select(e => e with { Folder = folder })] })];
        Order();
        Errors = [.. loose, .. read.SelectMany(t => t.Errors)];
        Homeless = [.. loose.Where(e => !e.InPlace && !Areas.Any(a => a.File == e.File)), .. read.Where(t => t.Area.Length == 0).SelectMany(t => t.Errors)];
    }

    // A number a page names: the game's own, or a calculated one. Null, and why.
    public Number? Number(string reference, out string? problem)
    {
        if (!_numbers.TryGetValue(reference, out var found))
        {
            var number = Game.Current.Number(reference, Paths.Root, out var why);
            found = _numbers[reference] = (number, why);
        }
        problem = found.Problem;
        return found.Number;
    }

    // Why a link leads nowhere; null: it is a page of the site, a file it has, or an address elsewhere.
    public string? NoPage(string url)
    {
        if (url.StartsWith("https://", StringComparison.Ordinal) || url.StartsWith("http://", StringComparison.Ordinal) || url.StartsWith('#')) return null;
        if (!url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal)) return $"{url}: a link is /area/page, or starts with https://";
        var path = url.Split('#', '?')[0];
        if (path.Length > 1) path = path.TrimEnd('/');
        if (_addresses.Contains(path)) return null;
        return ServedFile.At(Paths, path) != null ? null : $"{url}: no such page";
    }

    // What can't be shown, and the links that lead nowhere, each where it stands.
    IEnumerable<DesignError> InWords(string file, string page, IEnumerable<Shown> shown, IEnumerable<Link> links) =>
        shown.Select(s => (s.Line, Text: s.Directive.Why(this, page) is { } why ? $"{s.Directive.Source}: {why}" : null, Game: s.Directive is TileDirective or ValueDirective or NumbersDirective))
            .Concat(links.Select(l => (l.Line, Text: NoPage(l.Url) is { } why ? "link to " + why : null, Game: false)))
            .Where(e => e.Text != null).OrderBy(e => e.Line).Select(e => new DesignError(file, e.Line, e.Text!, InPlace: true, OfTheGame: e.Game));

    // key: the one of its header that is wrong; "": the file is.
    static Thing With(Thing t, string error, string key = "") => t with { Errors = [.. t.Errors, new DesignError(t.File, t.HeaderLines.GetValueOrDefault(key), error)] };

    static List<AreaRow> ReadAreas(string file, List<DesignError> errors)
    {
        var areas = new List<AreaRow>();
        void Error(string what) => errors.Add(new DesignError("areas.json", 0, what));
        if (!File.Exists(file))
        {
            Error("no such file");
            return areas;
        }
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) Error("not a list of areas");
            else
                foreach (var a in doc.RootElement.EnumerateArray())
                {
                    string Text(string key) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
                    var area = new AreaRow(Text("id"), Text("name"), Text("line"));
                    if (area.Id.Length == 0 || area.Name.Length == 0) Error($"an area has an id and a name: {a.GetRawText()}");
                    else if (!GoodArea.IsMatch(area.Id) || Reserved.Contains(area.Id)) Error($"{area.Id} can't be an area's id: lower-case letters, digits, _ and -, and none of {string.Join(", ", Reserved)}");
                    else if (areas.Any(o => o.Id == area.Id)) Error($"the area {area.Id} is there twice");
                    else areas.Add(area);
                }
        }
        catch (JsonException e) { Error(e.Message); }
        return areas;
    }

    public Thing? Thing(string id) => _byId.GetValueOrDefault(id);
    public AreaRow? Area(string id) => Areas.FirstOrDefault(a => a.Id == id);
    public Thing? Parent(Thing t) => Thing(t.Parent);
    public IEnumerable<Thing> ChildrenOf(string id) => _children[id];
    // An area's things: not the parts of another, which that one's page lists.
    public IEnumerable<Thing> ListOf(string area) => Things.Where(t => t.Area == area && Parent(t) == null);
    // One; several are an error, and none of them is there (Pages.Clash).
    public IReadOnlyList<Thing> At(string area, string slug) => [.. Things.Where(t => t.Area == area && t.HasPage && t.Id != area && t.Slug == slug)];
}
