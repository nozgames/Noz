using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// The game's numbers in their forms, and the lines that draw something, on a page as it
// is served. A line that can't be shown is in PageTests.
public sealed class DirectiveTests
{
    const string Lfs = "version https://git-lfs.github.com/spec/v1\noid sha256:0\nsize 1\n";
    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    // A page with these lines in the area a.
    static async Task<string> Page(TestSite site, string lines)
    {
        site.Page("x.page", "name: Page\narea: a", "Words.\n\n" + lines);
        Assert.Empty(site.Data.Errors);
        return await site.Get("/a/page");
    }

    // --- numbers ---

    [Theory]
    [InlineData("ball.ThrowSpeed", "", "23.4 m/s")]
    [InlineData("turbo.SpeedScale", "", "1.35×")]
    [InlineData("turbo.SpeedScale", "+%", "35%")]
    [InlineData("movement.CarryScale", "%", "85%")]
    [InlineData("movement.CarryScale", "+%", "15%")]
    [InlineData("match.TeamSize", "", "5 players")]
    [InlineData("match.TeamSize", "-", "5")]
    [InlineData("match.Goalies", "", "1 player")]
    public void ANumberIsTheTablesInPlainUnits(string reference, string form, string words) =>
        Assert.Equal(words, Game.Current.Number(reference, "", out _)!.InWords(form));

    [Fact, Trait("Binds", "loopback")]
    public async Task ATableOfTheGameIsShownWhole()
    {
        await using var site = await TestSite.Start("a");
        var html = await Page(site, "{{numbers ball}}\n\n{{table throws}}");
        foreach (var field in new[] { "ThrowSpeed", "Gravity" }) Assert.Contains($"<tr data-id=\"ball.{field}\">", html);
        // Exact there: it is for the agents.
        Assert.Contains("data-id=\"ball.ThrowSpeed/value\">23.4125<", html);
        // The game's own block.
        Assert.Contains("data-id=\"throws/45°/Highest\"", WebUtility.HtmlDecode(html));
    }

    // --- steps, tables of words ---

    [Fact, Trait("Binds", "loopback")]
    public async Task AStepShowsTheStatesOfItsPages()
    {
        await using var site = await TestSite.Sample();
        site.File("design/areas/look.md", "The order.\n\n{{step \"First\" \"The <ball>.\" play.throw play.curl}}\n{{step \"Then\"}}\n{{part \"Any time\" field.glass}}\n");
        Assert.Empty(site.Data.Errors);
        site.State("play.curl", "backlog");
        var html = await site.Get("/look");
        // Steps are one list with numbers, parts one without.
        Assert.Equal([2, 1], Regex.Matches(html, "<ol class=\"steps.*?</ol>", RegexOptions.Singleline).Select(m => Regex.Matches(m.Value, "<li").Count));
        Assert.Single(Regex.Matches(html, "<ol class=\"steps parts\">"));
        Assert.Contains("The &lt;ball&gt;.", html);
        Assert.Contains($"<a href=\"/play/throw\">{States.Icon(DevState.Development)}The throw</a>", html);
        Assert.Contains($"<a href=\"/play/curl\">{States.Icon(DevState.Backlog)}Curl</a>", html);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task WordsHaveTablesAndNumberedLists()
    {
        await using var site = await TestSite.Start("a");
        var html = await Page(site, "| Old | New |\n|---|---|\n| **The speeds** | 3 |\n| [here](/a) | <i> |\n\n1. One\n2. Two\n   and more\n\nAfter.");
        Assert.Contains("<th>Old</th>", html);
        Assert.Contains("<b>The speeds</b>", html);
        Assert.Contains("<a href=\"/a\">here</a>", html);
        Assert.Contains("&lt;i&gt;", html);
        Assert.DoesNotContain("---", html);
        Assert.Matches("<ol>\\s*<li>One</li>\\s*<li>Two and more</li>\\s*</ol>", html);
        Assert.Contains("<p>After.</p>", html);
    }

    // --- pictures ---

    [Fact, Trait("Binds", "loopback")]
    public async Task PicturesStandSideBySideUnderTheirWords()
    {
        await using var site = await TestSite.Start("a");
        foreach (var f in new[] { "one.png", "two.jpg", "run.mp4" }) site.File("design/images/x.page/" + f, Png);
        site.File("design/images/x.page/far.png", System.Text.Encoding.UTF8.GetBytes(Lfs));
        var html = await Page(site, "{{picture x.page/one.png \"The <first>\"}}\n{{picture x.page/run.mp4 \"Running\"}}\n\n{{picture x.page/two.jpg \"Alone\"}}\n\n{{picture x.page/far.png \"Not here\"}}");
        var rows = Regex.Matches(html, "<div class=\"pictures\">.*?\n</div>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.Equal([2, 1, 1], rows.Select(r => Regex.Matches(r, "<figure").Count));
        Assert.Contains("<img src=\"/images/x.page/one.png\" alt=\"The &lt;first&gt;\">", rows[0]);
        Assert.Contains("<figcaption>The &lt;first&gt;</figcaption>", rows[0]);
        Assert.Contains("<video src=\"/images/x.page/run.mp4\"", rows[0]);
        Assert.DoesNotContain("autoplay", html);
        // Not pulled from Git LFS: it is there, and says so.
        Assert.Contains("git lfs pull", rows[2]);
        Assert.DoesNotContain("<img", rows[2]);
        File.Delete(Path.Combine(site.Paths.Images, "x.page", "two.jpg"));
        Assert.Contains("no design/images/x.page/two.jpg", Assert.Single(site.Data.Errors).Text);
    }
}
