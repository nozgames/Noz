using Xunit;

namespace NoZ.Design.Tests;

// `check` on a small game and a design of the tests' own: whole, then with each kind of gap.
public sealed class CheckTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "noz-design-check-" + Guid.NewGuid().ToString("N"));
    readonly SitePaths _paths;

    // A whole one: every table of the game on a page, the one arena with its own.
    public CheckTests()
    {
        _paths = new SitePaths(_root);
        Game("assets/level/hall.level");
        Game("assets/sound/bounce_01.wav");
        Directory.CreateDirectory(_paths.Pages);
        File.WriteAllText(Path.Combine(_paths.Design, "areas.json"), """[ { "id": "all", "name": "All", "line": "Everything." } ]""");
        foreach (var t in TestGame.Tables) Page("rule." + t, $"name: {t}\narea: all\ngame: {t}", $"A rule.\n\n## Agent notes\n\n{{{{numbers {t}}}}}");
        Page("arena.hall", "name: The hall\narea: all", "An arena.");
    }

    void Game(string file, string text = "")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_root, file))!);
        File.WriteAllText(Path.Combine(_root, file), text);
    }

    void Page(string id, string header, string words) => TestSite.Write(_paths, id, header, words);
    void Without(string id) => File.Delete(Path.Combine(_paths.Pages, id + ".md"));

    (int Code, string Output) Run()
    {
        var output = new StringWriter();
        return (Check.Run(_paths, output), output.ToString());
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void AWholeDesignHasNothingToList()
    {
        var found = Check.Find(_paths);
        Assert.Empty(found.Errors);
        Assert.Equal(0, found.Count);
        Assert.Equal(0, Run().Code);
    }

    // A tile shows a number, and so do the words; a calculated one shows another, `code` none, and a name in `game:` none.
    [Fact]
    public void ANumberNoPageShowsIsListed()
    {
        Without("rule.turbo");
        Page("rule.fast", "name: Fast\narea: all\ngame: turbo", "Runs {{turbo.SpeedScale}}, {{turbo-speed}}, not `{{turbo.BoostSpeed}}`.\n\n{{tile turbo.Meter \"Meter\"}}\n\n## Agent notes\n\nMore.");
        var found = Check.Find(_paths);
        Assert.Empty(found.Errors);
        Assert.Equal(["turbo.BoostSpeed"], found.Numbers.Order(StringComparer.Ordinal));
        var (code, output) = Run();
        Assert.Equal(1, code);
        Assert.Contains("turbo.BoostSpeed", output);
    }

    // What the game itself finds, and what it says is in the build.
    [Fact]
    public void AnArenaWithoutAPageIsListed()
    {
        Game("assets/level/court.level");
        Assert.Equal(["court.level has no page design/pages/arena.court.md"], Check.Find(_paths).Own);
        Assert.Equal(1, Run().Code);
        Page("arena.court", "name: The court\narea: all", "An arena.");
        Page("arena.planned", "name: Planned\narea: all", "An arena.");
        Assert.Equal(0, Run().Code);
        var states = new StateView(ItemTree.From(DesignData.Load(_paths)), new Dictionary<string, StateEntry>());
        Assert.Equal(DevState.Development, states.Shown("arena.court"));
        Assert.Equal(DevState.Idea, states.Shown("arena.planned"));
    }

    [Fact]
    public void WhatIsFiledUnderNoPageIsListed()
    {
        void Picture(string id) => Game($"design/images/{id}/concepts/a.png");
        void Todo(string page) => new ItemStore(_paths).Write(new Item { Id = page.Replace('.', '-'), Kind = Kinds.Todo, Title = "Words", Pages = [page] });
        Picture("rule.ball");
        Directory.CreateDirectory(Path.Combine(_paths.Images, "left.empty"));
        File.WriteAllText(_paths.StateFile, """{ "rule.ball": { "state": "complete", "date": "2026-12-19" } }""");
        foreach (var page in new[] { "rule.ball", "all", "home", "concepts" }) Todo(page);
        Assert.Equal(0, Run().Code);

        Picture("old.name");
        File.WriteAllText(_paths.StateFile, """{ "rule.ball": { "state": "complete", "date": "2026-12-19" }, "old.name": { "state": "idea", "date": "2026-12-19" } }""");
        Todo("old.name");
        var found = Check.Find(_paths);
        Assert.Equal(["design/state.json: old.name", "design/images/old.name", "design/items/old-name.json: old.name"], found.Strays);
        Assert.Empty(found.Errors);
        var (code, output) = Run();
        Assert.Equal(1, code);
        Assert.Contains("design/images/old.name", output);
        // Its page there again: nothing.
        Page("old.name", "name: Old\narea: all", "Back.");
        Assert.Equal(0, Run().Code);

        foreach (var broken in new[] { "{ no json", "[]" })
        {
            File.WriteAllText(_paths.StateFile, broken);
            Assert.StartsWith("design/state.json: ", Assert.Single(Check.Find(_paths).Errors));
        }
    }

    // Each error with its page and its line: the place, then a piece of what it says.
    [Theory]
    [InlineData("name: X\narea: all\ncolour: red", "Words.", "design/pages/x.y.md:4: ", "colour")]
    [InlineData("name: X\narea: all\nname: Y", "Words.", "design/pages/x.y.md:4: ", "name")]
    [InlineData("name: X\narea: all\njust words", "Words.", "design/pages/x.y.md:4: ", "key")]
    [InlineData("area: all", "Words.", "design/pages/x.y.md", "name")]
    [InlineData("name: X", "Words.", "design/pages/x.y.md", "area")]
    [InlineData("name: X\narea: all\norder: first", "Words.", "design/pages/x.y.md:4: ", "first")]
    [InlineData("name: X\narea: all\norder: NaN", "Words.", "design/pages/x.y.md:4: ", "NaN")]
    [InlineData("name: X\narea: nowhere", "Words.", "design/pages/x.y.md:3: ", "nowhere")]
    [InlineData("name: X\narea: all\nparent: no.such", "Words.", "design/pages/x.y.md:4: ", "no.such")]
    [InlineData("name: X\narea: all\nparent: x.y", "Words.", "design/pages/x.y.md:4: ", "parent")]
    [InlineData("name: X\narea: all\ngame: goals", "Words.", "design/pages/x.y.md:4: ", "goals")]
    [InlineData("name: X\narea: all\ngame: assets/sound/nope_*.wav", "Words.", "design/pages/x.y.md:4: ", "assets/sound/nope_*.wav")]
    [InlineData("name: X\narea: all\ngame: assets/Sound/bounce_01.wav", "Words.", "design/pages/x.y.md:4: ", "assets/Sound/bounce_01.wav")]
    [InlineData("name: X\narea: all", "Words.\n\n{{tile ball.Nope \"Nope\"}}", "design/pages/x.y.md:7: ", "ball.Nope")]
    [InlineData("name: X\narea: all", "It flies at {{ball.Nope}}.", "design/pages/x.y.md:5: ", "ball.Nope")]
    [InlineData("name: X\narea: all", "Words.\n\nSee [it](/all/nosuch).", "design/pages/x.y.md:7: ", "/all/nosuch")]
    [InlineData("name: X\narea: all", "Words.\n\n{{shape round}}", "design/pages/x.y.md:7: ", "shape")]
    [InlineData("name: X\narea: all", "Words.\n\n{{step \"One\" x.gone}}", "design/pages/x.y.md:7: ", "x.gone")]
    [InlineData("name: X\narea: all", "Words.\n\n## Agent notes\n\n{{table nope}}", "design/pages/x.y.md:9: ", "nope")]
    public void APagesErrorIsListedWithItsPlace(string header, string words, string place, string says)
    {
        Page("x.y", header, words);
        var error = Assert.Single(Check.Find(_paths).Errors).ToString();
        Assert.StartsWith(place, error);
        Assert.Contains(says, error[place.Length..]);
        Assert.Equal(1, Run().Code);
    }

    [Fact]
    public void TwoThingsAtOneAddressAreAnError()
    {
        Page("one.same", "name: One\narea: all", "One.");
        Page("two.same", "name: Two\narea: all", "Two.");
        var errors = Check.Find(_paths).Errors;
        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.Contains("/all/same", e.ToString()));
    }

    [Fact]
    public void ACircleOfParentsIsAnErrorAndHidesNothing()
    {
        Page("p.a", "name: A\narea: all\nparent: p.b", "A.");
        Page("p.b", "name: B\narea: all\nparent: p.a", "B.");
        Page("p.c", "name: C\narea: all\nparent: p.a", "C.");
        Assert.Equal(["design/pages/p.a.md:4", "design/pages/p.b.md:4"], Check.Find(_paths).Errors.Select(e => e[..21]));
        var data = DesignData.Load(_paths);
        var reached = new HashSet<string>();
        void Walk(Thing t) { if (reached.Add(t.Id)) foreach (var c in data.ChildrenOf(t.Id)) Walk(c); }
        foreach (var t in data.ListOf("all")) Walk(t);
        Assert.Superset(new HashSet<string> { "p.a", "p.b", "p.c" }, reached);
    }

    [Theory]
    [InlineData("no json")]
    [InlineData("""[ { "id": "all", "name": "All" }, { "id": "all", "name": "Again" } ]""")]
    [InlineData("""[ { "id": "all", "name": "All" }, { "id": "todos", "name": "Todos" } ]""")]
    [InlineData("""[ { "id": "all", "name": "All" }, { "id": "for-you", "name": "For you" } ]""")]
    [InlineData("""[ { "id": "all", "name": "All" }, { "id": "more" } ]""")]
    [InlineData("""[ { "id": "all", "name": "All", "line": "With {{ball.Nope}} of them." } ]""")]
    [InlineData("""[ { "id": "all", "name": "All", "line": "See [it](/nosuch)." } ]""")]
    [InlineData("""[ { "id": "all", "name": "All", "line": "{{tile ball.ThrowSpeed \"Speed\"}}" } ]""")]
    public void TheAreasErrorsAreListedToo(string json)
    {
        File.WriteAllText(Path.Combine(_paths.Design, "areas.json"), json);
        Assert.Contains(Check.Find(_paths).Errors, e => e.ToString().StartsWith("design/areas.json", StringComparison.Ordinal));
    }
}
