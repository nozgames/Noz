using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// The site as a whole, on the sample design.
public sealed class SiteTests : IAsyncLifetime
{
    TestSite _site = null!;
    HttpClient _http = null!;
    SitePaths Paths => _site.Paths;

    public async Task InitializeAsync()
    {
        _site = await TestSite.Sample();
        _site.Ask(new { question = "Louder?", pick = "yes" });
        _http = _site.Http;
    }

    public async Task DisposeAsync() => await _site.DisposeAsync();

    [Fact, Trait("Binds", "loopback")]
    public async Task EveryPageAnswers()
    {
        var data = DesignData.Load(Paths);
        Assert.NotEmpty(data.Areas);
        Assert.NotEmpty(data.Things);
        foreach (var path in new[] { "/", "/status", "/todos", "/for-agents", "/for-you", "/concepts", "/site.css", "/site.js", "/items.js", "/api/live", "/health" }.Concat(data.Areas.Select(a => "/" + a.Id)).Concat(data.Things.Select(t => t.Link)))
            Assert.True((await _http.GetAsync(path)).StatusCode == HttpStatusCode.OK, path);
    }

    // Home says what there is, Status how far it is.
    [Fact, Trait("Binds", "loopback")]
    public async Task HomeIsATableOfContentsAndStatusCounts()
    {
        var data = DesignData.Load(Paths);
        var (home, status) = (await _http.GetStringAsync("/"), await _http.GetStringAsync("/status"));
        foreach (var a in data.Areas)
        {
            var entry = Regex.Match(home, $"<section data-id=\"area.{a.Id}\">.*?</section>", RegexOptions.Singleline).Value;
            Assert.Contains(Words.Inline(a.Intro, data), entry);
            Assert.Contains($"href=\"/{a.Id}\">{Html.E(a.Name)}</a>", entry);
            var row = Regex.Match(status, $"<tr data-id=\"status/{a.Id}\">.*?</tr>", RegexOptions.Singleline).Value;
            var things = data.ListOf(a.Id).Count();
            if (things > 0) Assert.Contains($"0 of {things}<", row);
        }
        // Home has the counts of all, each with its state's icon.
        var counts = Regex.Match(home, "<a class=\"counts\" href=\"/status\">.*?</a>").Value;
        var top = ItemTree.From(data).Top;
        Assert.Contains($"{top.Count(i => i.InBuild)} in development", counts);
        Assert.Contains($"{top.Count(i => !i.InBuild)} ideas", counts);
        Assert.Contains("href=\"/for-you\"", home);
        Assert.Contains("<a href=\"/status\">Status</a>", home);
        Assert.Contains("<a class=\"on\" href=\"/status\">Status</a>", status);
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData("/nosuch")]
    [InlineData("/play/nosuch")]
    [InlineData("/nosuch/throw")]
    [InlineData("/comments")]
    [InlineData("/images/play.throw/..%2F..%2Fareas.json")]
    [InlineData("/images/play.throw/main.json")]
    [InlineData("/images/%2E/README.png")]
    [InlineData("/items/%2E%20/README.md")]
    [InlineData("/questions")]
    public async Task UnknownPagesAreNotFound(string path) =>
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(path)).StatusCode);

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAreaWithoutPagesSaysSo()
    {
        await using var site = await TestSite.Sample();
        var html = await site.Get("/empty");
        Assert.Contains("No pages yet", html);
        Assert.DoesNotContain("<table", html);
        Assert.Contains("data-id=\"area.empty\"", await site.Get("/"));
    }
}

// Concepts (design/images/<id>/concepts, design/concepts/<topic>) from files of the test's own: the
// throw with pictures captioned by images/play.throw/concepts.json beside their folder, one not
// chosen, a group two folders down; the turbo with a pointer file only; catching with ten (folded past
// eight); one topic of no thing at /concepts, captioned by design/concepts.json.
public sealed class ConceptTests : IAsyncLifetime
{
    TestSite _site = null!;

    // A real PNG's first bytes are enough: the site serves files, it does not read them.
    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    const string Pointer = "version https://git-lfs.github.com/spec/v1\noid sha256:0123456789abcdef\nsize 123456\n";

    public async Task InitializeAsync()
    {
        _site = await TestSite.Sample();
        var dir = _site.Paths.Design;
        var thrown = Path.Combine(dir, "images", "play.throw", "concepts");
        Directory.CreateDirectory(Path.Combine(thrown, "body", "views"));
        File.WriteAllBytes(Path.Combine(thrown, "a_side.png"), Png);
        File.WriteAllBytes(Path.Combine(thrown, "b_front.jpg"), Png);
        File.WriteAllBytes(Path.Combine(thrown, "c_old.png"), Png);
        File.WriteAllBytes(Path.Combine(thrown, "body", "views", "front.png"), Png);
        File.WriteAllText(Path.Combine(thrown, "prompt.txt"), "not shown");
        File.WriteAllText(Path.Combine(thrown, "sheet.html"), "<html></html>");
        File.WriteAllText(Path.Combine(dir, "images", "play.throw", "concepts.json"), """
            [
              { "file": "b_front.jpg", "title": "The chosen front", "note": "picked 2026-12-01" },
              { "file": "c_old.png", "title": "An old one", "note": "Not chosen: too long" },
              { "file": "body/views/front.png", "title": "Body front" }
            ]
            """);
        var turbo = Path.Combine(dir, "images", "play.turbo", "concepts");
        Directory.CreateDirectory(turbo);
        File.WriteAllText(Path.Combine(turbo, "turbo.png"), Pointer);
        var catching = Path.Combine(dir, "images", "play.catch", "concepts");
        Directory.CreateDirectory(catching);
        for (var i = 0; i < 10; i++) File.WriteAllBytes(Path.Combine(catching, $"mark_{i}.png"), Png);
        var topic = Path.Combine(dir, "concepts", "mood");
        Directory.CreateDirectory(topic);
        File.WriteAllBytes(Path.Combine(topic, "dusk.png"), Png);
        File.WriteAllText(Path.Combine(topic, "pointer.png"), Pointer);
        File.WriteAllText(Path.Combine(dir, "concepts.json"), """[ { "file": "mood/dusk.png", "title": "Dusk on the walls" } ]""");
    }

    public async Task DisposeAsync() => await _site.DisposeAsync();

    [Fact, Trait("Binds", "loopback")]
    public async Task AThingShowsItsConceptsCaptionedAndInOrder()
    {
        var html = await _site.Get("/play/throw");
        var at = html.IndexOf("<h2>Concepts</h2>", StringComparison.Ordinal);
        Assert.True(at > html.IndexOf("data-id=\"ball.ThrowSpeed\"", StringComparison.Ordinal));
        // The listed ones first, in the captions' order, each folder a group where its first file
        // comes; then the one no entry names, under its file name.
        var b = html.IndexOf("data-id=\"play.throw/concepts/b_front.jpg\"", StringComparison.Ordinal);
        var v = html.IndexOf("data-id=\"play.throw/concepts/body/views/front.png\"", StringComparison.Ordinal);
        var a = html.IndexOf("data-id=\"play.throw/concepts/a_side.png\"", StringComparison.Ordinal);
        Assert.True(at < b && b < a && a < v, $"{at} {b} {a} {v}");
        Assert.Contains("<span class=\"ctitle\">The chosen front</span>", html);
        Assert.Contains("<span class=\"cnote\">picked 2026-12-01</span>", html);
        Assert.Contains("<span class=\"ctitle\">a_side.png</span>", html);
        Assert.Contains("<h3 class=\"cgroup\">body/views</h3>", html);
        // A concept not chosen is left out; prompts and sheets are never items.
        Assert.DoesNotContain("c_old.png", html);
        Assert.DoesNotContain("prompt.txt", html);
        Assert.DoesNotContain("sheet.html", html);
        Assert.Contains("<a class=\"zoom\" href=\"/images/play.throw/concepts/b_front.jpg\"><img ", html);
        Assert.DoesNotContain("_blank", html);
        var file = await _site.Http.GetAsync("/images/play.throw/concepts/body/views/front.png");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal("image/png", file.Content.Headers.ContentType?.MediaType);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AThingWithOnlyAPointerHasNoConcepts()
    {
        Assert.DoesNotContain("Concepts", await _site.Get("/play/turbo"));
        Assert.Equal(HttpStatusCode.NotFound, (await _site.Http.GetAsync("/images/play.turbo/concepts/turbo.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _site.Http.GetAsync("/images/play.throw/concepts/prompt.txt")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _site.Http.GetAsync("/images/play.throw/concepts/..%2F..%2Fplay.throw")).StatusCode);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ConceptsFoldPastEight()
    {
        var html = await _site.Get("/play/catch");
        Assert.Equal(10, Regex.Matches(html, "data-id=\"play.catch/concepts/mark_\\d\\.png\"").Count);
        var fold = html.IndexOf("<summary>Show all 10</summary>", StringComparison.Ordinal);
        Assert.True(fold > html.IndexOf("mark_7.png", StringComparison.Ordinal) && fold < html.IndexOf("mark_8.png", StringComparison.Ordinal));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TheConceptsPageListsEachTopic()
    {
        Assert.Contains("href=\"/concepts\"", await _site.Get("/"));
        var html = await _site.Get("/concepts");
        Assert.Contains("<h2>mood</h2>", html);
        Assert.Contains("data-id=\"concepts/mood/dusk.png\"", html);
        Assert.Contains(">Dusk on the walls<", html);
        Assert.DoesNotContain("pointer.png", html);
        Assert.Equal(HttpStatusCode.OK, (await _site.Http.GetAsync("/concepts/mood/dusk.png")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _site.Http.GetAsync("/concepts/mood/pointer.png")).StatusCode);
    }
}

public sealed class WordsAndPathsTests
{
    [Fact]
    public void TheFirstParagraphIsTheSummaryAndAgentNotesAreApart()
    {
        var w = Words.Parse("One sentence\nover two lines.\n\nMore words.\n\n## Agent notes\n\n- **Role:** baseline.\n- uses `x`\n");
        Assert.Equal("One sentence over two lines.", w.Summary);
        Assert.Equal("More words.", w.Body);
        var notes = Words.ToHtml(w.AgentNotes, new View(DesignData.Load(new SitePaths(Path.Combine(Path.GetTempPath(), "noz-design-tests-none"))), "x"));
        Assert.Contains("<li><b>Role:</b> baseline.</li>", notes);
        Assert.Contains("<code>x</code>", notes);
    }

    [Fact]
    public void WordsAreEscaped() => Assert.Equal("&lt;script&gt; <b>a</b>", Words.Inline("<script> **a**", DesignData.Load(new SitePaths(Path.Combine(Path.GetTempPath(), "noz-design-tests-none")))));

    [Theory]
    [InlineData("C:/Program Files/Git/play/throw", "/play/throw")]
    [InlineData("C:/Program Files/Git/play?x=1", "/play?x=1")]
    [InlineData("C:/Program Files/Git/todos", "/todos")]
    [InlineData("C:/Program Files/Git/", "/")]
    [InlineData("/play/throw", "/play/throw")]
    [InlineData("play/throw", "play/throw")]
    public void AShellRewrittenPathIsTakenBack(string given, string meant) => Assert.Equal(meant, Shot.UndoShellPath(given, ["play", "arenas"]));

    [Fact]
    public async Task AWorktreeSharesTheMainCheckoutsItemsAndNotes()
    {
        await using var site = await TestSite.Start("a");
        var worktree = Path.Combine(site.Dir, "trees", "one");
        Directory.CreateDirectory(Path.Combine(site.Dir, ".git", "worktrees", "one"));
        site.File("trees/one/.git", $"gitdir: {site.Dir.Replace('\\', '/')}/.git/worktrees/one\n");
        var paths = new SitePaths(worktree);
        Assert.Equal(site.Dir, paths.Home);
        Assert.Equal(site.Paths.Items, paths.Items);
        Assert.Equal(Path.Combine(worktree, "design", "pages"), paths.Pages);
        Assert.Equal([site.Dir, worktree], paths.NoteCheckouts);
        Assert.Equal([site.Dir], site.Paths.NoteCheckouts);
    }

    [Theory]
    [InlineData("1", 1, false)]
    [InlineData("500", 500, false)]
    [InlineData("0", 7, true)]
    [InlineData("-5", 7, true)]
    [InlineData("501", 7, true)]
    [InlineData("99999999999", 7, true)]
    [InlineData("ten", 7, true)]
    public void AnOptionsNumberIsInItsRange(string given, int value, bool refused)
    {
        var args = new List<string> { "a", "--idle", given, "b" };
        string? problem = null;
        Assert.Equal(value, Arguments.TakeNumber(args, "--idle", 7, 500, ref problem));
        Assert.Equal(["a", "b"], args);
        Assert.Equal(refused ? $"--idle is a number from 1 to 500, not {given}" : null, problem);
        // Not there: the fallback; without its value it stays, for the usage to refuse.
        Assert.Equal(7, Arguments.TakeNumber(args, "--idle", 7, 500, ref problem));
        args.Add("--idle");
        Assert.Equal(7, Arguments.TakeNumber(args, "--idle", 7, 500, ref problem));
        Assert.Equal(["a", "b", "--idle"], args);
    }

    [Fact]
    public void ThePortComesFromThePath()
    {
        var port = SitePaths.PortFor(@"C:\games\marbles");
        Assert.InRange(port, Game.Current.PortBase, Game.Current.PortBase + Game.Current.PortRange - 1);
        Assert.Equal(port, SitePaths.PortFor(@"c:\GAMES\MARBLES\"));
        Assert.NotEqual(port, SitePaths.PortFor(@"C:\games\marbles\.claude\worktrees\design-site"));
    }
}
