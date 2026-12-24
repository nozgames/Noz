namespace NoZ.Design;

// What holds the design to the game (`check`, and the test that calls it): the errors of the pages,
// the numbers of the game that no page shows, what the game itself finds (Game.Check), what is filed
// under an id no page has.
public static class Check
{
    public sealed record Findings(IReadOnlyList<string> Errors, IReadOnlyList<string> Numbers, IReadOnlyList<string> Own, IReadOnlyList<string> Strays)
    {
        // Said, not counted: in a site that all checkouts share, what a page names and this one's game has not may be on a branch.
        public IReadOnlyList<string> Elsewhere { get; init; } = [];
        public int Count => Errors.Count + Numbers.Count + Own.Count + Strays.Count;
    }

    public static Findings Find(SitePaths paths)
    {
        var data = DesignData.Load(paths);
        bool Branch(DesignError e) => paths.Own != null && e.OfTheGame;
        var errors = data.Errors.Where(e => !Branch(e)).Select(e => e.ToString()).ToList();
        var shown = data.Directives.SelectMany(d => d switch { TileDirective t => [t.Reference], ValueDirective v => [v.Reference], NumbersDirective n => n.References(data), _ => Enumerable.Empty<string>() }).ToHashSet(StringComparer.Ordinal);
        var numbers = Game.Current.MustShow(paths.Root).Where(n => !shown.Contains(n)).ToList();
        var own = Game.Current.Check(data).ToList();
        var missing = Game.Current.Missing(data).ToList();
        if (paths.Own == null) own.AddRange(missing);
        var css = Path.Combine(paths.Web, "game.css");
        if (File.Exists(css)) own.AddRange(Style.Check(File.ReadAllText(css), paths.Called(css)));
        return new Findings(errors, numbers, own, Strays(paths, data, errors)) { Elsewhere = [.. data.Errors.Where(Branch).Select(e => e.ToString()), .. paths.Own != null ? missing : []] };
    }

    // States, pictures and todos whose page is gone, or was renamed.
    static List<string> Strays(SitePaths paths, DesignData data, List<string> errors)
    {
        var strays = new List<string>();
        void Add(IEnumerable<string> ids, string where) => strays.AddRange(ids.Where(id => !data.Ids.Contains(id)).Order(StringComparer.Ordinal).Select(id => where + id));
        Add(new StateStore(paths.StateFile).Read(out var problem).Keys, paths.Called(paths.StateFile) + ": ");
        if (problem != null) errors.Add(problem);
        // A folder with nothing in it is none to git.
        if (Directory.Exists(paths.Images))
            Add(Directory.GetDirectories(paths.Images).Where(d => !data.Areas.Any(a => a.PictureId == Path.GetFileName(d))).Where(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Any()).Select(d => Path.GetFileName(d)), paths.Called(paths.Images) + "/");
        var pages = new PageList(data);
        strays.AddRange(new ItemStore(paths).All().Where(i => i.Open).SelectMany(i => i.Pages.Where(p => !pages.Has(p)).Select(p => $"{paths.Called(paths.Design)}/items/{i.Id}.json: {p}")));
        return strays;
    }

    // `check`: the exit code is 1 when there is anything.
    public static int Run(SitePaths paths, TextWriter output)
    {
        // Pages are written by hand: this is when they come into the site's own history.
        if (Git.Keep(paths, "Pages") is { } not) output.WriteLine(not);
        var found = Find(paths);
        void List(string heading, IReadOnlyList<string> lines)
        {
            if (lines.Count == 0) return;
            output.WriteLine($"{heading} ({lines.Count}):");
            foreach (var line in lines) output.WriteLine("  " + line);
            output.WriteLine();
        }
        List("Errors of the pages", found.Errors);
        List("Numbers of the game that no page shows (a tile, a number among its words, or {{numbers <table>}})", found.Numbers);
        List("The game and the design", found.Own);
        List("Filed under an id no page has", found.Strays);
        if (found.Elsewhere.Count > 0) output.WriteLine($"Not in {paths.Root}, on a branch or wrong ({found.Elsewhere.Count}, not counted):\n{string.Join('\n', found.Elsewhere.Select(e => "- " + e))}\n");
        output.WriteLine(found.Count == 0 ? Game.Current.MustShow(paths.Root).Any() ? "No errors, and every number of the game is on a page." : "No errors." : $"{found.Count} to put right.");
        return found.Count == 0 ? 0 : 1;
    }
}
