using Xunit;

namespace NoZ.Design.Tests;

// A design site in a folder of its own: the pages and the items there, the numbers and the notes the game's.
public sealed class OwnFolderTests
{
    // The game's main checkout is site.Dir, "trees/one" a worktree of it, "own" the site's folder.
    static async Task<(TestSite Site, SitePaths Main, SitePaths Worktree)> Make(bool git = false)
    {
        var site = await TestSite.Start("a");
        var own = Path.Combine(site.Dir, "own");
        Directory.CreateDirectory(Path.Combine(own, "content", "pages"));
        Directory.Move(Path.Combine(site.Paths.Design, "areas.json"), Path.Combine(own, "content", "areas.json"));
        Directory.CreateDirectory(Path.Combine(site.Dir, ".git", "worktrees", "one"));
        site.File("trees/one/.git", $"gitdir: {site.Dir.Replace('\\', '/')}/.git/worktrees/one\n");
        if (git)
        {
            site.File("own/.gitignore", "/artifacts/\n*.png\n");
            foreach (var a in new string[][] { ["init", "-q", "-b", "main"], ["config", "user.name", "t"], ["config", "user.email", "t@example.com"] }) Assert.Equal(0, Git.Run(own, a).Code);
        }
        return (site, new SitePaths(site.Dir) { Own = own }, new SitePaths(Path.Combine(site.Dir, "trees", "one")) { Own = own });
    }

    [Fact]
    public async Task AllCheckoutsShareTheSiteAndEachHasItsGame()
    {
        var (site, main, worktree) = await Make();
        await using var _ = site;
        foreach (var paths in new[] { main, worktree })
        {
            Assert.Equal(Path.Combine(main.Own!, "content", "pages"), paths.Pages);
            Assert.Equal(Path.Combine(main.Own!, "content", "items"), paths.Items);
            Assert.Equal(Path.Combine(main.Own!, "wwwroot", "items"), paths.ItemPictures);
            Assert.Equal(Path.Combine(main.Own!, "wwwroot", "images"), paths.Images);
            Assert.Equal(Path.Combine(main.Own!, "wwwroot"), paths.Web);
        }
        // The user's site is still the main checkout's, at its address.
        Assert.Equal(main.Root, main.Home);
        Assert.NotEqual(worktree.Root, worktree.Home);
        Assert.Equal(site.Paths.DefaultPort, main.DefaultPort);
        // A picture is given by its path in the checkout or in the site's folder.
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G'];
        site.File("trees/one/new.png", png);
        site.File("own/wwwroot/images/old.png", png);
        new ItemTools(worktree, new Caller("chat", "one")).Review(TestSite.Args(new { id = "r", title = "Look", what = "It was made.", pictures = new[] { "new.png", "wwwroot/images/old.png" } }));
        Assert.Equal(2, new ItemStore(main).Get("r")!.Item.Pictures.Count);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(main.ItemPictures, "r"), "*.png").Length);
        // The user's notes in the game come in to the shared items.
        site.File("artifacts/notes/20261224-101010/note.md", "Too dark");
        Assert.Equal(1, Feedback.TakeIn(new ItemStore(main)));
        Assert.Contains(new ItemStore(worktree).All(), i => i.Title == "Too dark");
    }

    // Two checkouts whose paths give the same port, which some two of a few dozen do: the ports are a hash into a range of 1000.
    static (SitePaths One, SitePaths Two) SamePort(TestSite site)
    {
        var taken = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).ToHashSet();
        var seen = new Dictionary<int, SitePaths>();
        for (var i = 0; ; i++)
        {
            var paths = new SitePaths(Path.Combine(site.Dir, "trees", "t" + i)) { Home = site.Dir };
            if (Enumerable.Range(paths.DefaultPort, 3).Any(p => taken.Contains(p) || p == site.Paths.DefaultPort || p >= Game.Current.PortBase + Game.Current.PortRange)) continue;
            if (seen.TryGetValue(paths.DefaultPort, out var one))
            {
                foreach (var p in new[] { one, paths }) Directory.CreateDirectory(p.Root);
                return (one, paths);
            }
            seen[paths.DefaultPort] = paths;
        }
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TheSecondCheckoutOnTheSamePortTakesTheNext()
    {
        await using var site = await TestSite.Start("a");
        var (one, two) = SamePort(site);
        Assert.Equal(one.DefaultPort, two.DefaultPort);
        var port = one.DefaultPort;
        Assert.Equal((port, false, null), await Site.Find(one));
        await using var second = Site.Build(two, port + 1);
        await using (var first = Site.Build(one, port))
        {
            await first.StartAsync();
            Assert.Equal((port, true, null), await Site.Find(one));
            var taken = $"Port {port} belongs to the design site of {one.Root}.";
            Assert.Equal((port + 1, false, taken), await Site.Find(two));
            Assert.Equal((null, false, taken), await Site.Find(two, port));
            await second.StartAsync();
            Assert.Equal((port + 1, true, null), await Site.Find(two));
        }
        // It is found where it is, though the first port is free now.
        Assert.Equal((port + 1, true, null), await Site.Find(two));
        Assert.Equal((port, false, null), await Site.Find(one));
        // The main checkout's port is no worktree's, whether its site runs or not.
        await second.StopAsync();
        var (beside, _, why) = await Site.Find(two with { Home = one.Root });
        Assert.Equal((port + 1, $"Port {port} belongs to the design site of {one.Root}, also while it is down."), (beside, why));
    }

    [Fact]
    public async Task WhoHasAnAnswerIsWithIt()
    {
        var (site, main, _) = await Make();
        await using var _ = site;
        var store = new ItemStore(main);
        new ItemTools(main, new Caller("chat", "one")).Ask(TestSite.Args(new { id = "q", question = "Which?", pick = "This one" }));
        var asked = store.Get("q")!;
        // Not answered: nothing to be given.
        store.Take(asked, "one");
        Assert.Null(store.Get("q")!.Taken);
        Assert.Null(new Answers(store).Give("q", new(1, "pick", null, null, null)));
        using (store.Hold("q")) Assert.Null(store.Hold("q"));
        store.Take(store.Get("q")!, "one");
        var given = store.Get("q")!;
        Assert.Equal(("one", "pick", false), (given.Taken!.By, given.Answer!.Answer, given.Untaken));
        Assert.Contains("\"taken\"", File.ReadAllText(store.AnswerFileOf("q")));
        Assert.Equal(["artifacts", "content"], Directory.GetDirectories(main.Own!).Select(d => Path.GetFileName(d)).Order());
        Assert.Empty(Directory.GetFiles(main.Locks));
    }

    // Also on the network it is by a setting of its own program, for the main checkout's site alone.
    [Fact]
    public async Task TheNetworkIsASetting()
    {
        var (site, main, worktree) = await Make();
        await using var _ = site;
        site.File("own/src/appsettings.json", "{ \"Other\": 1 }");
        // What the game's checkout had is not this site's.
        site.File("artifacts/design/lan", "");
        Assert.Null(Lan.Of(main));
        Assert.Equal(0, Lan.Turn(true, main, 5, TextWriter.Null, _ => null));
        Assert.NotNull(Lan.Of(main));
        Assert.Null(Lan.Of(worktree));
        Assert.Equal("{\n  \"Other\": 1,\n  \"HomeNetwork\": true\n}\n", File.ReadAllText(main.Settings));
        Assert.Equal(0, Lan.Turn(false, main, 5, TextWriter.Null));
        Assert.Null(Lan.Of(main));
    }

    // The page may be of a branch: named, not counted. What is wrong for everybody still is.
    [Fact]
    public async Task WhatThisGameHasNotIsNamedAndNotCounted()
    {
        var (site, main, _) = await Make();
        await using var _ = site;
        TestSite.Write(main, "a.b", "name: B\narea: a\ngame: src/data/New.cs", "Flies at {{ball.NotYet}}.\n\n{{tile ball.NeitherThis \"New\"}}");
        var found = Check.Find(main);
        Assert.Empty(found.Errors);
        Assert.Equal(3, found.Elsewhere.Count);
        Assert.DoesNotContain("ball.NotYet", string.Join('\n', found.Own.Concat(found.Strays)));
        var said = new StringWriter();
        Check.Run(main, said);
        Assert.Contains("not counted", said.ToString());
        TestSite.Write(main, "a.c", "name: C\narea: a", "[Nowhere](/a/nowhere)");
        Assert.StartsWith("content/pages/a.c.md:", Assert.Single(Check.Find(main).Errors));
        // What the game's own check misses, the same.
        site.File("assets/wanted.txt", "");
        Assert.Contains("no src/New.cs", Check.Find(main).Elsewhere);
        Assert.Empty(Check.Find(main).Own);
        Assert.Contains("no src/New.cs", Check.Find(new SitePaths(main.Root) { DesignDir = main.Design }).Own);
        // In the game's own repository it is an error, as ever.
        Assert.Equal(4, Check.Find(new SitePaths(main.Root) { DesignDir = main.Design }).Errors.Count);
    }

    [Fact]
    public async Task EveryChangeIsInItsHistory()
    {
        var (site, main, _) = await Make(git: true);
        await using var _ = site;
        int Commits() => Git.Run(main.Own!, "log", "--format=%s").Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Null(Git.Keep(main, "First"));
        Assert.Equal(1, Commits());
        Assert.Null(Git.Keep(main, "Nothing new"));
        Assert.Equal(1, Commits());
        // A page written by hand goes with the next check; pictures and the state do not.
        TestSite.Write(main, "a.b", "name: B\narea: a", "Words.");
        site.File("own/wwwroot/images/a.b/main.png", "x");
        new ItemTools(main, new Caller("chat", "marble")).Todo(TestSite.Args(new { text = "Do it", page = "a.b", commit = true }));
        Check.Run(main, new StringWriter());
        Assert.Equal(2, Commits());
        Assert.Equal([".gitignore", "content/areas.json", "content/items/do-it.json", "content/pages/a.b.md"], Git.Run(main.Own!, "ls-files").Out.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        // In a repository of the game's nothing is committed by itself.
        Assert.Null(Git.Keep(site.Paths, "No"));
        // Git's own files are read-only, and the folder goes with the test.
        foreach (var f in Directory.EnumerateFiles(Path.Combine(main.Own!, ".git"), "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
    }
}
