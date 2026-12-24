using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// A page's file and what the site makes of it. The numbers are read from the game's tables here, never typed.
public sealed class PageTests
{
    // As a page shows a number: from ten up one decimal, below it two.
    static string N(double value) => Math.Round(value, Math.Abs(value) >= 10 ? 1 : 2, MidpointRounding.AwayFromZero).ToString("0.##", CultureInfo.InvariantCulture);

    static string Tile(string html, string id)
    {
        var m = Regex.Match(html, $"data-id=\"{Regex.Escape(id)}\"[^>]*><div class=\"k\">[^<]*(?:<span class=\"calc[^>]*>[^<]*</span>)?</div><div class=\"v[^\"]*\">([^<]*)<");
        Assert.True(m.Success, $"no tile {id}");
        return m.Groups[1].Value;
    }

    static string Section(string html, string from, string to)
    {
        var start = html.IndexOf(from, StringComparison.Ordinal);
        Assert.True(start >= 0, $"no {from}");
        var end = html.IndexOf(to, start, StringComparison.Ordinal);
        Assert.True(end >= 0, $"no {to} after {from}");
        return html[start..end];
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task APageIsItsFile()
    {
        await using var site = await TestSite.Start("play");
        site.Page("play.throw", "name: The throw\narea: play\nkind: skill\norder: 1\ngame: ball, src/data/Tables.cs, assets/field*.txt",
            "Where you look,\nalways as fast.\n\n## What it is for\n\nPassing, see [the list](/play).\n\n## Agent notes\n\nUses `x`.");
        Assert.Empty(site.Data.Errors);
        var html = await site.Get("/play/throw");
        Assert.Contains(">The throw</h1>", html);
        Assert.Contains(">Where you look, always as fast.</p>", html);
        // Its kind is words on the state's line, between the state and "in the build".
        Assert.Matches("<div class=\"stateline\"><span class=\"statename [^\n]*In development</span><span class=\"kindof\">skill</span><span class=\"inbuild\"[^>]*>in the build</span>", html);
        Assert.Contains("What it is for</h2>", html);
        Assert.Contains("<a href=\"/play\">the list</a>", html);
        Assert.Contains("<summary>Agent notes</summary>", html);
        Assert.True(html.IndexOf("What it is for", StringComparison.Ordinal) < html.IndexOf("Uses <code>x</code>.", StringComparison.Ordinal));
        Assert.DoesNotContain("class=\"error\"", html);
        // The file is read again on every request, and one with Windows' line ends is the same.
        File.WriteAllText(Path.Combine(site.Paths.Pages, "play.throw.md"), "---\r\nname: Hurling\r\narea: play\r\n---\r\nAnother sentence.\r\n");
        html = await site.Get("/play/throw");
        Assert.Contains(">Hurling</h1>", html);
        Assert.Contains(">Another sentence.</p>", html);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AThingThatNamesNothingOfTheGameIsAnIdea()
    {
        await using var site = await TestSite.Sample();
        var html = await site.Get("/play/curl");
        Assert.Contains("<div class=\"stateline\"><span class=\"statename s-idea\">", html);
        Assert.DoesNotContain("in the build", html);
        Assert.Contains("<span class=\"statename s-development\">", await site.Get("/play/throw"));
        var list = await site.Get("/status");
        Assert.True(list.IndexOf("<tr data-id=\"play.catch\"", StringComparison.Ordinal) < list.IndexOf("<b>Ideas</b>", StringComparison.Ordinal));
        Assert.True(list.IndexOf("<b>Ideas</b>", StringComparison.Ordinal) < list.IndexOf("<tr data-id=\"play.curl\"", StringComparison.Ordinal));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AListIsInOrderThenByName()
    {
        await using var site = await TestSite.Start("a");
        foreach (var (id, header) in new[] { ("x.zebra", "name: Zebra"), ("x.ant", "name: Ant"), ("x.two", "name: Two\norder: 2"), ("x.one", "name: One\norder: 1") })
            site.Page(id, header + "\narea: a", "Words.");
        Assert.Equal(["x.one", "x.two", "x.ant", "x.zebra"], Regex.Matches(await site.Get("/a"), "<tr data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
    }

    // Beside the picture when they follow the sentence, else a row of their own where they are.
    [Fact, Trait("Binds", "loopback")]
    public async Task ATileShowsANumberOfTheGame()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.tiles", "name: Tiles\narea: a", """
            The sentence.

            {{tile ball.ThrowSpeed "The ball flies"}}
            {{tile turbo.SpeedScale +% "Turbo adds"}}
            {{tile turbo-speed}}
            {{proposal "Slide" "keeps 90 % of its speed"}}

            ## More

            {{tile check.KnockMs "He flies for"}}
            {{tile match.TeamSize}}
            """);
        Assert.Empty(site.Data.Errors);
        var html = await site.Get("/a/tiles");
        Assert.Contains(">The sentence.</p>", html);
        Assert.Equal(N(TestGame.Of("ball.ThrowSpeed")), Tile(html, "ball.ThrowSpeed"));
        Assert.Equal(N((TestGame.Of("turbo.SpeedScale") - 1) * 100), Tile(html, "turbo.SpeedScale"));
        Assert.Equal(N(TestGame.Of("turbo-speed")), Tile(html, "turbo-speed"));
        // A number without a label has the table's.
        Assert.Equal(N(TestGame.Of("check.KnockMs")), Tile(html, "check.KnockMs"));
        Assert.Equal(N(TestGame.Of("match.TeamSize")), Tile(html, "match.TeamSize"));
        Assert.Contains(">With turbo <", html);
        Assert.Equal("keeps 90 % of its speed", Tile(html, "x.tiles/proposal/slide"));
        Assert.Single(Regex.Matches(html, ">proposal</span>"));
        Assert.Single(Regex.Matches(html, ">calculated</span>"));
        Assert.True(html.IndexOf("data-id=\"turbo-speed\"", StringComparison.Ordinal) < html.IndexOf("More</h2>", StringComparison.Ordinal));
        Assert.True(html.IndexOf("data-id=\"match.TeamSize\"", StringComparison.Ordinal) > html.IndexOf("More</h2>", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0.05, "0.05")]
    [InlineData(0, "0")]
    [InlineData(1.0006, "1")]
    [InlineData(8.125f, "8.13")]
    [InlineData(23.4125, "23.4")]
    [InlineData(30, "30")]
    [InlineData(500000, "500,000")]
    [InlineData(9999, "9999")]
    [InlineData(-0.25, "-0.25")]
    [InlineData(-1e-15, "0")]
    [InlineData(double.PositiveInfinity, "–")]
    [InlineData(double.NaN, "–")]
    public void ANumberIsShownShort(double value, string shown) => Assert.Equal(shown, Number.Round(value));

    // Where it stands on the page, with the line.
    [Theory, Trait("Binds", "loopback")]
    [InlineData("{{tile ball.Nope \"Nope\"}}")]
    [InlineData("{{tile nope.ThrowSpeed \"Nope\"}}")]
    [InlineData("{{tile warp-speed \"Speed\"}}")]
    [InlineData("{{tile \"The ball flies\"}}")]
    [InlineData("{{tile ball.ThrowSpeed It flies}}")]
    [InlineData("{{tile ball.ThrowSpeed \"It flies}}")]
    [InlineData("{{tile ball.ThrowSpeed \"It flies\"")]
    [InlineData("{{proposal \"Slide\"}}")]
    [InlineData("{{numbers nope}}")]
    [InlineData("{{numbers}}")]
    [InlineData("{{table nope}}")]
    [InlineData("{{shape round}}")]
    [InlineData("{{step \"One\" \"Two\" x.gone}}")]
    [InlineData("{{step x.bad}}")]
    [InlineData("```")]
    [InlineData("{{picture x.tiles/nope.png \"Nope\"}}")]
    [InlineData("{{picture ../items.png \"Out\"}}")]
    [InlineData("{{picture x.tiles/a.svg \"A drawing\"}}")]
    [InlineData("{{picture x.tiles/a.png}}")]
    [InlineData("{{things}}")]
    [InlineData("{{}}")]
    public async Task ADirectivesErrorIsShownInItsPlace(string line)
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.bad", "name: Bad\narea: a", $"Words.\n\nBefore it.\n\n{line}\n\nAfter it.");
        var html = await site.Get("/a/bad");
        var between = Section(html, "Before it.", "After it.");
        Assert.Contains("class=\"error\"", between);
        Assert.Contains(Html.E(line), between);
        Assert.Single(Regex.Matches(html, "class=\"error\""));
        Assert.Equal(9, Assert.Single(site.Data.Errors).Line);
    }

    // A number among the words: in the sentence, a paragraph (over two lines too), an item, a table, a
    // heading, bold, a link, the agent notes; the sentence in its list and an area's line on Home as well.
    [Fact, Trait("Binds", "loopback")]
    public async Task ANumberAmongTheWordsIsTheGames()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.words", "name: Words\narea: a", """
            Everybody runs at {{movement.RunSpeed}}.

            With turbo {{turbo.SpeedScale
            +%}} more, with the ball **{{movement.CarryScale %}}** of it.

            - Teams of { {{match.TeamSize -}} }
              and {{ball-size}}
            - [{{match.GoalLimit}}](/a)

            | What | How much |
            |---|---|
            | Throw | {{ball.ThrowSpeed}} |

            ## At {{turbo-speed}}

            ## Agent notes

            Ducked: {{movement.DuckScale %}}, not `{{ball.Gravity}}`.
            """);
        File.WriteAllText(Path.Combine(site.Paths.Design, "areas.json"), """[ { "id": "a", "name": "A", "line": "First to {{match.GoalLimit}}." } ]""");
        Assert.Empty(site.Data.Errors);
        var html = await site.Get("/a/words");
        static string Text(string page) => Regex.Replace(Regex.Replace(page, "<[^>]*>", ""), "[ \n]+", " ");
        var text = Text(html);
        Assert.Contains($"Everybody runs at 10 m/s.", text);
        Assert.Contains($"With turbo 35% more, with the ball 85% of it.", text);
        Assert.Contains($"{{ 5 }} and 0.5 m", text);
        Assert.Matches($"<td[^>]*><span [^>]*>23.4 m/s</span></td>", html);
        Assert.Contains($"At 13.5 m/s", text);
        Assert.Contains($"Ducked: 25%, not {{{{ball.Gravity}}}}.", text);
        Assert.Matches($"<b><span [^>]*>85%</span></b>", html);
        Assert.Matches($"<a href=\"/a\"><span [^>]*>15 goals</span></a>", html);
        Assert.Contains($"Everybody runs at 10 m/s.", Text(await site.Get("/a")));
        Assert.Contains($"First to 15 goals.", Text(await site.Get("/")));
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData("{{ball.Nope}}")]
    [InlineData("{{Nope}}")]
    [InlineData("{{nope.ThrowSpeed}}")]
    [InlineData("{{ball.ball.ThrowSpeed.x}}")]
    [InlineData("{{warp-speed}}")]
    [InlineData("{{ball.ThrowSpeed times}}")]
    [InlineData("{{ball.ThrowSpeed % -}}")]
    [InlineData("{{ball.ThrowSpeed \"Speed\"}}")]
    [InlineData("{{tile ball.ThrowSpeed \"Speed\"}}")]
    public async Task ANumberAmongTheWordsThatIsNoneIsAnErrorThere(string value)
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.bad", "name: Bad\narea: a", $"Words.\n\nOne line,\nthen it is {value} metres.");
        var html = await site.Get("/a/bad");
        Assert.Matches("<p>One line, then it is <span class=\"error\"><code>" + Regex.Escape(Html.E(value)) + "</code> [^<]+</span> metres.</p>", html);
        var error = Assert.Single(site.Data.Errors);
        Assert.Equal(8, error.Line);
        Assert.StartsWith(value + ": ", error.Text);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ANumberThatIsNotClosedIsAnError()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.bad", "name: Bad\narea: a", "It has {{ball.ThrowSpeed speed and {{match.TeamSize -}} others.");
        Assert.Equal(5, Assert.Single(site.Data.Errors).Line);
        Assert.Contains($">{N(TestGame.Of("match.TeamSize"))}</span> others.", await site.Get("/a/bad"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ALinkToNoPageIsStruckThroughAndAnError()
    {
        await using var site = await TestSite.Sample();
        Directory.CreateDirectory(Path.Combine(site.Paths.Images, "field.glass"));
        File.WriteAllBytes(Path.Combine(site.Paths.Images, "field.glass", "far.png"), [0x89, 0x50, 0x4E, 0x47]);
        string[] good = ["/", "/arenas", "/arenas/glass", "/arenas/mouth", "/arenas/glass#todos", "/todos", "/concepts", "/images/field.glass/far.png", "https://example.com/x", "#todos"];
        string[] dead = ["/arenas/nosuch", "/nosuch", "/play/glass", "/arenas/glass/deep", "/images/field.glass/near.png", "arena/slow", "//arenas/glass", "javascript:alert%281%29", "JavaScript:alert", "data:text/html,x", "vbscript:x", "file:///C:/x"];
        site.Page("x.links", "name: Links\narea: arenas", "Sentence.\n\n" + string.Join("\n", good.Concat(dead).Select(l => $"- [the page]({l})")) + "\n\nNot `[one](/nosuch)`.");
        site.Page("x.first", "name: First\narea: arenas", "On [a page](/nosuch) in the\nsentence, and [over two\nlines](/arenas/nosuch).");
        var html = await site.Get("/arenas/links");
        foreach (var l in good) Assert.Contains($"<a href=\"{l}\">the page</a>", html);
        foreach (var l in dead) Assert.DoesNotContain($"href=\"{l}\"", html);
        Assert.Equal(dead.Length, Regex.Matches(html, "<s class=\"nolink\" title=\"[^\"]+\">the page</s>").Count);
        Assert.DoesNotContain("class=\"error\"", html);
        foreach (var page in new[] { "/arenas/first", "/arenas" }) Assert.Contains("title=\"/nosuch: no such page\">a page</s>", await site.Get(page));

        var errors = site.Data.Errors;
        Assert.Equal(["5", "6"], errors.Where(e => e.File == "pages/x.first.md").Select(e => e.Line.ToString(CultureInfo.InvariantCulture)));
        var first = 7 + good.Length;
        Assert.Equal(Enumerable.Range(first, dead.Length), errors.Where(e => e.File == "pages/x.links.md").Select(e => e.Line));
        Assert.Equal(2 + dead.Length, errors.Count);
    }

    // What a link may name and what the site serves is one rule (ServedFile).
    [Fact, Trait("Binds", "loopback")]
    public async Task ALinkToAFileIsToOneTheSiteServes()
    {
        await using var site = await TestSite.Sample();
        byte[] png = [0x89, 0x50, 0x4E, 0x47];
        void Put(string file, byte[]? bytes = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(site.Paths.Design, file))!);
            File.WriteAllBytes(Path.Combine(site.Paths.Design, file), bytes ?? png);
        }
        foreach (var file in new[] { "images/field.glass/a b.png", "images/field.glass/concepts/deep/c.jpg", "images/field.glass/clip.mp4", "images/field.glass/concepts.json", "images/field.glass/concepts/prompt.txt", "concepts/mood/dusk.webp", "items/louder/note.md" }) Put(file);
        Put("images/field.glass/main.png", System.Text.Encoding.ASCII.GetBytes("version https://git-lfs.github.com/spec/v1\noid sha256:0\nsize 1\n"));
        string[] good = ["/images/field.glass/a%20b.png", "/images/field.glass/concepts/deep/c.jpg", "/images/field.glass/clip.mp4", "/concepts/mood/dusk.webp", "/items/louder/note.md"];
        string[] dead = ["/images/%2e%2e/areas.json", "/images/%2E%2E/%2e%2e/AGENTS.md", "/images/field.glass%2Fclip.mp4", "/images/field.glass/..%2ffield.glass%2fclip.mp4", "/images/field.glass/concepts.json", "/images/field.glass/concepts/prompt.txt", "/images/field.glass/main.png", "/images/field.glass", "/items/%2e%2e/areas.json"];
        site.Page("x.links", "name: Links\narea: arenas", "Sentence.\n\n" + string.Join("\n", good.Concat(dead).Select(l => $"- [the page]({l})")));
        var html = await site.Get("/arenas/links");
        foreach (var l in good)
        {
            Assert.Contains($"<a href=\"{l}\">", html);
            Assert.Equal(HttpStatusCode.OK, (await site.Http.GetAsync(l)).StatusCode);
        }
        foreach (var l in dead)
        {
            Assert.DoesNotContain($"href=\"{l}\"", html);
            Assert.NotEqual(HttpStatusCode.OK, (await site.Http.GetAsync(l)).StatusCode);
        }
        Assert.Equal(dead.Length, site.Data.Errors.Count);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ADirectiveInCodeIsWords()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.doc", "name: Doc\narea: a", "Words.\n\nA tile is `{{tile ball.X}}`.");
        Assert.Empty(site.Data.Errors);
        Assert.Contains("<code>{{tile ball.X}}</code>", await site.Get("/a/doc"));
    }

    // Also in an area's line, on Home.
    [Theory, Trait("Binds", "loopback")]
    [InlineData("javascript:alert%281%29")]
    [InlineData("data:text/html;base64,PHNjcmlwdD4=")]
    public async Task ALinkThatRunsSomethingIsNone(string url)
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.y", "name: Y\narea: a", $"A [click]({url}) here.\n\n## Agent notes\n\n[click]({url})");
        File.WriteAllText(Path.Combine(site.Paths.Design, "areas.json"), $$"""[ { "id": "a", "name": "A", "line": "See [click]({{url}})." } ]""");
        File.WriteAllText(Path.Combine(site.Paths.Pages, "home.md"), $"Home [click]({url}).\n");
        foreach (var page in new[] { "/", "/a", "/a/y" })
        {
            var html = await site.Get(page);
            Assert.Contains(">click</s>", html);
            Assert.DoesNotMatch("(?i)href=\"\\s*(javascript|data):", html);
        }
        Assert.Equal(4, site.Data.Errors.Count);
    }

    // Two files with one address: neither has it, it says which they are; both stay in the list.
    [Fact, Trait("Binds", "loopback")]
    public async Task AnAddressOfTwoThingsIsNeithers()
    {
        await using var site = await TestSite.Start("a");
        site.Page("one.same", "name: The one\narea: a", "Words of the one.");
        site.Page("two.same", "name: The two\narea: a", "Words of the two.");
        var answer = await site.Http.GetAsync("/a/same");
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        var html = await answer.Content.ReadAsStringAsync();
        Assert.Equal(2, Regex.Matches(html, "<p class=\"error\">").Count);
        Assert.Contains("design/pages/one.same.md", html);
        Assert.Contains("design/pages/two.same.md", html);
        Assert.DoesNotContain("Words of the", html);
        var list = await site.Get("/a");
        Assert.Contains("The one", list);
        Assert.Contains("The two", list);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Http.GetAsync("/a/other")).StatusCode);
    }

    // A part of something that has no page is in its area's list, saying on its page what is wrong.
    [Fact, Trait("Binds", "loopback")]
    public async Task APartOfAPageWithoutAnAreaIsAnError()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.lost", "name: Lost\narea: nowhere", "Words.");
        site.Page("x.part", "name: Part\narea: a\nparent: x.lost", "Words.");
        Assert.Contains("data-id=\"x.part\"", await site.Get("/a"));
        Assert.Contains("<p class=\"error\">its parent x.lost has no area", await site.Get("/a/part"));
        Assert.Equal(["design/pages/x.lost.md:3", "design/pages/x.part.md:4"], site.Data.Errors.Select(e => e.ToString()).Select(e => e[..e.IndexOf(": ", StringComparison.Ordinal)]));
    }

    // The list sorts by a name's data-sort (site.js), not by what else its cell says.
    [Fact, Trait("Binds", "loopback")]
    public async Task ANamesCellSortsByTheName()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.body", "name: Hands & feet\narea: a", "Has 2 of each.");
        Assert.Contains("<td class=\"thing\" data-sort=\"Hands &amp; feet\">", await site.Get("/status"));
        Assert.Contains("td.dataset.sort", await site.Get("/site.js"));
    }

    // The header's errors on the page itself; those of a file no page shows on Home.
    [Fact, Trait("Binds", "loopback")]
    public async Task AHeadersErrorIsShownOnItsPage()
    {
        await using var site = await TestSite.Start("a");
        site.Page("x.bad", "name: Bad\narea: a\ncolour: red\ngame: nope, assets/nobody", "Words.");
        site.Page("x.lost", "name: Lost\narea: nowhere", "Words.");
        var html = await site.Get("/a/bad");
        Assert.Equal(3, Regex.Matches(html, "class=\"error\"").Count);
        foreach (var said in new[] { "colour", "nope", "assets/nobody" }) Assert.Contains(said, html);
        var home = await site.Get("/");
        Assert.Contains("design/pages/x.lost.md", home);
        Assert.Contains("class=\"error\"", home);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task HomesWordsAreAFileWithoutAHeader()
    {
        await using var site = await TestSite.Sample();
        File.WriteAllText(Path.Combine(site.Paths.Pages, "home.md"), "What this is.\n");
        Assert.Empty(site.Data.Errors);
        Assert.Null(site.Data.Thing("home"));
        Assert.Contains("What this is.", await site.Get("/"));
        // What is wrong in them is shown where it is, once; a header is none of its words.
        File.WriteAllText(Path.Combine(site.Paths.Pages, "home.md"), "What this is.\n\n{{tile ball.Nope \"Nope\"}}\n\nWith {{ball.Nothing}} in it.\n");
        Assert.Equal(["design/pages/home.md:3", "design/pages/home.md:5"], site.Data.Errors.Select(e => e.ToString()[..22]));
        var html = await site.Get("/");
        Assert.Equal(2, Regex.Matches(html, "class=\"error\"").Count);
        File.WriteAllText(Path.Combine(site.Paths.Pages, "home.md"), "---\nname: Home\n---\nWhat this is.\n");
        Assert.Contains("<p class=\"error\">design/pages/home.md:1: ", await site.Get("/"));
    }

    // A part has a page of its own, is a row on the page of what it is a part of, and is in no list.
    [Fact, Trait("Binds", "loopback")]
    public async Task APartIsOnItsParentsPageAndNotInTheList()
    {
        await using var site = await TestSite.Sample();
        Assert.Empty(site.Data.Errors);
        site.Todo("goal.net", "too loud");
        var page = await site.Get("/arenas/goal");
        var parts = Section(page, ">Parts</h2>", "<section class=\"todos\"");
        Assert.Equal(["goal.mouth", "goal.net", "goal.horn"], Regex.Matches(parts, "<tr data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        var row = Regex.Match(parts, "<tr data-id=\"goal.net\".*?</tr>", RegexOptions.Singleline).Value;
        Assert.Contains("href=\"/arenas/net\"", row);
        Assert.Contains("<td class=\"kind\">piece</td>", row);
        Assert.Contains(States.Icon(DevState.Development), row);
        Assert.Contains("<span class=\"todocount\">1 todo</span>", row);
        Assert.Contains(States.Icon(DevState.Idea), Regex.Match(parts, "<tr data-id=\"goal.horn\".*?</tr>", RegexOptions.Singleline).Value);
        Assert.Contains("<span class=\"pcount\">0 of 3</span>", page);
        Assert.Equal(["field.goal", "field.glass", "field.grid"], Regex.Matches(await site.Get("/arenas"), "<tr data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value));
        var part = await site.Get("/arenas/net");
        Assert.Contains("<a href=\"/arenas/goal\">Goal</a>", part);
        Assert.Contains("too loud", part);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task APictureIsTheOnePutThere()
    {
        await using var site = await TestSite.Sample();
        // Without one the sentence and the tiles have the width: no box for it.
        var html = await site.Get("/play/throw");
        Assert.DoesNotContain("class=\"hero\"", html);
        Assert.DoesNotContain("class=\"pic", html);
        Assert.Contains("<div class=\"intro\">", html);
        var dir = Path.Combine(site.Paths.Images, "play.throw");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "main.png"), [0x89, 0x50, 0x4E, 0x47]);
        Assert.Contains("<img src=\"/images/play.throw/main.png\"", await site.Get("/play/throw"));
        Assert.Equal(HttpStatusCode.OK, (await site.Http.GetAsync("/images/play.throw/main.png")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await site.Http.SendAsync(new(HttpMethod.Head, "/images/play.throw/main.png"))).StatusCode);
        // Not pulled from Git LFS: none, not a broken picture.
        File.WriteAllText(Path.Combine(dir, "main.png"), "version https://git-lfs.github.com/spec/v1\noid sha256:0\nsize 1\n");
        Assert.DoesNotContain("<img", await site.Get("/play/throw"));
    }
}
