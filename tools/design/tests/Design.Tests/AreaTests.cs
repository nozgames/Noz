using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// Home and an area's page: the design read as a document. Status, the third, is in StateTests.
public sealed class AreaTests
{
    static List<string> Rows(string html) => [.. Regex.Matches(html, "<tr data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value)];
    static int At(string html, string what)
    {
        var at = html.IndexOf(what, StringComparison.Ordinal);
        Assert.True(at >= 0, "no " + what);
        return at;
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAreaWithoutWordsIsItsThingsInTheirOrder()
    {
        await using var site = await TestSite.Sample();
        site.State("play.throw", "backlog");
        site.Todo("play.turbo", "louder");
        var html = await site.Get("/play");
        // Not by state: what is in the backlog stays where it is.
        Assert.Equal(["play.throw", "play.turbo", "play.curl", "play.catch"], Rows(html));
        Assert.DoesNotContain("<h2>Pages", html);
        // The state an icon, the name, the sentence, the kind; a dash for a thing of no kind.
        var row = Regex.Match(html, "<tr data-id=\"play.turbo\">.*?</tr>", RegexOptions.Singleline).Value;
        Assert.Equal($"<tr data-id=\"play.turbo\"><td class=\"mark\">{States.Icon(DevState.Development)}</td><td class=\"name\"><a href=\"/play/turbo\">Turbo</a></td><td class=\"what\">Faster.</td><td class=\"kind\">skill</td></tr>", row);
        Assert.Contains("<td class=\"kind\">–</td>", Regex.Match(html, "<tr data-id=\"play.catch\">.*?</tr>", RegexOptions.Singleline).Value);
        Assert.DoesNotContain("All of the play.", html);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAreasWordsComeFirstAndPutItsThingsWhereTheyWant()
    {
        await using var site = await TestSite.Sample();
        site.File("design/areas/play.md", "What you do.\n\nIt flies at {{ball.ThrowSpeed}}, see [catching](/play/catch).\n\n## Agent notes\n\nUses `x`.\n");
        Assert.Empty(site.Data.Errors);
        var html = await site.Get("/play");
        Assert.True(At(html, ">What you do.</p>") < At(html, ">23.4 m/s</span>"));
        Assert.True(At(html, "see <a href=\"/play/catch\">catching</a>") < At(html, "<h2>Pages</h2>"));
        Assert.True(At(html, "<h2>Pages</h2>") < At(html, "<tr data-id=\"play.throw\""));
        Assert.True(At(html, "<tr data-id=\"play.catch\"") < At(html, "<summary>Agent notes</summary>"));
        // One kind where the words put it, the rest after them.
        site.File("design/areas/play.md", "What you do.\n\n## Skills\n\n{{things skill}}\n\n## After\n\nMore.\n");
        html = await site.Get("/play");
        Assert.Equal(["play.throw", "play.turbo", "play.curl", "play.catch"], Rows(html));
        Assert.True(At(html, "<tr data-id=\"play.curl\"") < At(html, "After</h2>"));
        Assert.True(At(html, "<h2>Pages</h2>") < At(html, "<tr data-id=\"play.catch\""));
        // The kind is said by where they are.
        Assert.DoesNotContain("<td class=\"kind\">skill", html);
        // All of them: none is left for the end.
        site.File("design/areas/play.md", "What you do.\n\n{{things}}\n\n## After\n\nMore.\n");
        html = await site.Get("/play");
        Assert.Equal(4, Rows(html).Count);
        Assert.DoesNotContain("<h2>Pages</h2>", html);
        // The ruled out are on Status only.
        site.State("play.turbo", "ruledout");
        Assert.DoesNotContain("play.turbo", Rows(await site.Get("/play")));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task WhatIsWrongInAnAreasWordsIsOnItsPageAndInCheck()
    {
        await using var site = await TestSite.Sample();
        site.File("design/areas/play.md", "Words.\n\n{{things wheel}}\n\n{{tile ball.Nope \"Nope\"}}\n\nSee [it](/nosuch).\n");
        Assert.Equal(["design/areas/play.md:3", "design/areas/play.md:5", "design/areas/play.md:7"], site.Data.Errors.Select(e => e.ToString()[..22]));
        var html = await site.Get("/play");
        Assert.Equal(2, Regex.Matches(html, "<p class=\"error\">").Count);
        Assert.Contains("nolink", html);
        Assert.DoesNotContain("class=\"error\"", await site.Get("/"));
        // Nothing is lost by a kind that isn't there.
        Assert.Equal(4, Rows(html).Count);
        // A header is none of its words; a file of no area is said on Home.
        site.File("design/areas/play.md", "---\nname: Play\n---\nWords.\n");
        site.File("design/areas/wheels.md", "Words.\n");
        Assert.Contains("<p class=\"error\">", await site.Get("/play"));
        var home = await site.Get("/");
        Assert.Single(Regex.Matches(home, "<p class=\"error\">"));
        Assert.Contains("design/areas/wheels.md", home);
        Assert.Contains(Check.Find(site.Paths).Errors, e => e.Contains("no area wheels", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAreasNumbersCountAsShown()
    {
        await using var site = await TestSite.Sample();
        Assert.Contains("movement.DuckScale", Check.Find(site.Paths).Numbers);
        site.File("design/areas/play.md", "Ducked: {{movement.DuckScale %}}.\n");
        Assert.DoesNotContain("movement.DuckScale", Check.Find(site.Paths).Numbers);
    }

    // An <a> in an <a> is none: a browser ends the first where the second begins.
    [Fact, Trait("Binds", "loopback")]
    public async Task ALinkInAnAreasLineIsNotInsideAnother()
    {
        await using var site = await TestSite.Start("a");
        File.WriteAllText(Path.Combine(site.Paths.Design, "areas.json"), """[ { "id": "a", "name": "The a", "line": "All of it, see [one](/a/one) and {{match.TeamSize}}." } ]""");
        site.Page("x.one", "name: One\narea: a", "Words.");
        Assert.Empty(site.Data.Errors);
        var html = await site.Get("/");
        Assert.Contains("see <a href=\"/a/one\">one</a> and", html);
        var open = 0;
        foreach (Match m in Regex.Matches(html, "<(/?)a[ >]"))
        {
            open += m.Groups[1].Length > 0 ? -1 : 1;
            Assert.InRange(open, 0, 1);
        }
        Assert.Equal(0, open);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAreasPictureIsOnHomeAndNoStray()
    {
        await using var site = await TestSite.Sample();
        Assert.DoesNotContain("<img", await site.Get("/"));
        site.File("design/images/area.play/main.png", [0x89, 0x50, 0x4E, 0x47]);
        site.File("design/images/area.nothing/main.png", [0x89, 0x50, 0x4E, 0x47]);
        Assert.Contains("<img src=\"/images/area.play/main.png\"", await site.Get("/"));
        Assert.Equal(HttpStatusCode.OK, (await site.Http.GetAsync("/images/area.play/main.png")).StatusCode);
        Assert.Equal(["design/images/area.nothing"], Check.Find(site.Paths).Strays);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task HomesFirstWordsAreBeforeTheAreasAndItsSectionsAfter()
    {
        await using var site = await TestSite.Sample();
        site.File("design/pages/home.md", "What this is.\n\n## How\n\nLike this.\n\n## Agent notes\n\nUses `x`.\n");
        var html = await site.Get("/");
        Assert.True(At(html, "What this is.") < At(html, "data-id=\"area.play\""));
        Assert.True(At(html, "data-id=\"area.empty\"") < At(html, "Like this."));
        Assert.True(At(html, "Like this.") < At(html, "<summary>Agent notes"));
    }
}
