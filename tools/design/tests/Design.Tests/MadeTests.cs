using Xunit;

namespace NoZ.Design.Tests;

// Pages a game makes from its own tables (Game.Things): the files have only their words.
public sealed class MadeTests
{
    static async Task<TestSite> Guns()
    {
        var site = await TestSite.Start("guns", "perks", "run");
        site.File("src/data/things.json", """
            [{ "id": "gun.rifle", "name": "Rifle", "area": "guns", "kind": "primary", "inBuild": true, "summary": "From the table." },
             { "id": "gun.bow", "name": "Bow", "area": "guns", "summary": "Only in the table." },
             { "id": "part.rifle_holo", "name": "Holo", "area": "guns", "parent": "gun.rifle", "page": false },
             { "id": "part.rifle_long", "name": "Long barrel", "area": "guns", "parent": "gun.rifle", "page": false, "inBuild": true },
             { "id": "perk.fast", "name": "Fast hands", "area": "perks", "page": false },
             { "id": "run", "name": "The run", "area": "run", "inBuild": true }]
            """);
        site.File("design/pages/gun.rifle.md", "Fires [fast](/guns/bow).\n\n## Feel\n\nIt kicks at {{ball.ThrowSpeed}}.\n\n## Agent notes\n\nA note.");
        site.File("design/pages/part.rifle_holo.md", "A red dot.");
        return site;
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AThingHasTheGamesTilesAndBodyAndItsFilesWords()
    {
        await using var site = await Guns();
        Assert.Empty(site.Data.Errors);
        var page = await site.Get("/guns/rifle");
        // In this order: its sentence, its tiles, what the game draws, its sections, the notes.
        var at = new[] { "Fires <a", "data-id=\"gun.rifle/damage\"", "<h2>Mods</h2>", "It kicks at", "Agent notes" }.Select(s => page.IndexOf(s, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, at);
        Assert.Equal(at.Order(), at);
        Assert.Contains("DPS <span class=\"calc\">calculated</span>", page);
        Assert.Contains("A red dot.", page);
        Assert.Contains("0 of 2", page);
        Assert.DoesNotContain("<h2>Parts</h2>", page);
        Assert.DoesNotContain("From the table.", page);
        Assert.Contains("Only in the table.", await site.Get("/guns/bow"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAreaIsDrawnByTheGameOrIsOneThing()
    {
        await using var site = await Guns();
        site.File("design/pages/guns.md", "All that shoots.");
        Assert.Equal(["design/pages/guns.md: guns is an area: its words are design/areas/guns.md"], site.Data.Errors.Select(e => e.ToString()));
        File.Delete(Path.Combine(site.Paths.Pages, "guns.md"));
        site.File("design/areas/guns.md", "All that shoots.\n\n## More\n\nWords after.");
        var guns = await site.Get("/guns");
        Assert.True(guns.IndexOf("All that shoots.", StringComparison.Ordinal) < guns.IndexOf("list own", StringComparison.Ordinal) && guns.IndexOf("list own", StringComparison.Ordinal) < guns.IndexOf("Words after.", StringComparison.Ordinal));
        Assert.DoesNotContain("What it is", guns);
        Assert.Contains("data-id=\"run\"", await site.Get("/run"));
        Assert.Contains("href=\"/run\"", await site.Get("/status"));
        Assert.Empty(site.Data.Errors);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task OneWithoutAPageHasAStateAndIsOnItsParents()
    {
        await using var site = await Guns();
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await site.Http.GetAsync("/guns/rifle_holo")).StatusCode);
        site.State("part.rifle_holo", "ruledout");
        Assert.Contains("Ruled out (1)", await site.Get("/guns/rifle"));
        site.State("part.rifle_long", "complete");
        site.State("gun.rifle", "complete");
        site.State("perk.fast", "development");
        // Its todo is its gun's.
        site.Todo("part.rifle_holo", "A bigger dot");
        Assert.Equal(["gun.rifle"], site.Items.Get("bigger-dot")!.Item.Pages);
        site.Todo("perk.fast", "Faster");
        Assert.Equal(["perks"], site.Items.Get("faster")!.Item.Pages);
        site.File("design/images/part.rifle_holo/main.png", "x");
        Assert.Empty(Check.Find(site.Paths).Strays);
    }

    [Fact]
    public async Task WhatIsWrongWithThemIsSaid()
    {
        await using var site = await Guns();
        site.File("src/data/things.json", """
            [{ "id": "gun.rifle", "name": "Rifle", "area": "guns" }, { "id": "gun.rifle", "name": "Again", "area": "guns" }, { "id": "gun.lost", "name": "Lost", "area": "nowhere" },
             { "id": "Gun Two", "name": "Two", "area": "guns" }, { "id": "guns", "name": "Clash", "area": "run" }]
            """);
        site.File("design/pages/gun.rifle.md", "---\nname: Rifle\narea: guns\n---\nWords.");
        var errors = string.Join('\n', site.Data.Errors);
        Assert.Contains("the game makes 2 pages called gun.rifle", errors);
        Assert.Contains("pages/gun.rifle.md:1: the game makes this page itself", errors);
        Assert.Contains("no area nowhere", errors);
        Assert.Contains("Gun Two.md: the game's own page has an id", errors);
        Assert.Contains("guns is the id of a page of the site itself", errors);
        // One the game no longer makes is a file without a header again.
        Assert.Contains("pages/part.rifle_holo.md:1: no header", errors);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ItsPictureItsLookAndItsNotesAreTheGames()
    {
        await using var site = await Guns();
        Assert.DoesNotContain("game.css", await site.Get("/guns"));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await site.Http.GetAsync("/game.css")).StatusCode);
        site.File("assets/rifle.png", "picture");
        site.File("assets/rifle.json", """{ "source": "generated icon, edited" }""");
        site.File("tools/DesignSite/web/game.css", ".own { }");
        var page = await site.Get("/guns/rifle");
        Assert.Contains("href=\"/game.css\"", page);
        Assert.DoesNotContain("game.js", page);
        Assert.Contains("class=\"pic icon\"", page);
        Assert.Equal("picture", await site.Get("/images/gun.rifle/main.png"));
        Assert.Contains("thumb icon", await site.Get("/guns"));
        Assert.Contains("thumb none", await site.Get("/guns"));
        Assert.Equal(".own { }", await site.Get("/game.css"));
        site.File("artifacts/notes/1/note.md", "Too loud");
        site.File("artifacts/notes/1/state.json", """{ "state": { "level": "range" } }""");
        Assert.Equal(1, Feedback.TakeIn(site.Items));
        Assert.Equal(["gun.rifle"], site.Items.Get("too-loud")!.Item.Pages);
    }
}
