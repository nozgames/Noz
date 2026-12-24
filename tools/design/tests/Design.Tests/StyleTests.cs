using Xunit;

namespace NoZ.Design.Tests;

public class StyleTests
{
    [Fact, Trait("Binds", "loopback")]
    public async Task OneTableForAgentsAndOnThePage()
    {
        await using var site = await TestSite.Sample();
        var (text, page) = (Style.Text(), await site.Get("/style"));
        foreach (var r in Style.Words.Concat(Style.Drawn))
        {
            Assert.Contains(r.Show, text);
            Assert.Contains(Html.E(r.Show), page);
        }
        Assert.Contains("href=\"/style\"", await site.Get("/status"));
    }

    // Every colour it names is one, and so is every class it tells to use.
    [Fact, Trait("Binds", "loopback")]
    public async Task WhatItNamesIsThere()
    {
        await using var site = await TestSite.Sample();
        var css = await site.Get("/site.css");
        foreach (var (name, _) in Style.Colours) Assert.Contains(name + ":", css);
        foreach (var name in Style.Drawn.SelectMany(r => System.Text.RegularExpressions.Regex.Matches(r.Write, "class=\"([^\"]+)\"")).SelectMany(m => m.Groups[1].Value.Split(' ')).Distinct())
            Assert.True(System.Text.RegularExpressions.Regex.IsMatch(css, @"\." + name + @"\b"), name);
    }

    [Fact]
    public void AGamesOwnCssIsHeldToIt()
    {
        Assert.Empty(Style.Check(":root { --gold: #e9b949; }\n/* #fff */\n.a { color: var(--gold); border: 0; border-radius: 8px; font-size: var(--small); } @media (max-width: 700px) { .b:hover { font-weight: 600; } }", "game.css"));
        var found = Style.Check(".a {\n  color: #fff;\n  border: 1px solid var(--line);\n  font-size: 12px; }\n.b { font-weight: 700; box-shadow: 0 0 4px black; text-transform: uppercase; }", "game.css");
        Assert.Equal(6, found.Count);
        Assert.StartsWith("game.css:2: color: #fff. #fff has no name", found[0]);
        Assert.StartsWith("game.css:3: border", found[1]);
    }
}
