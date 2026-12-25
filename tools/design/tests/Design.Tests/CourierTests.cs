using Xunit;

namespace NoZ.Design.Tests;

// How an answer gets to the agent that asked, with Orca played by the test.
public sealed class CourierTests
{
    sealed class Chats : IMessenger
    {
        public readonly List<(string Chat, string Text)> Sent = [];
        public HashSet<string> There = ["chat-1", "main"];
        public (string, string)? Main = ("main", "testball");
        public Func<Task>? During;
        public async Task<bool> Send(string chat, string text)
        {
            if (During != null) await During();
            if (!There.Contains(chat)) return false;
            Sent.Add((chat, text));
            return true;
        }
        public Task<(string Chat, string Name)?> MainChat() => Task.FromResult(Main);
    }

    static void Give(TestSite site, string id, string answer = "pick", string text = "") => Assert.Null(new Answers(site.Items).Give(id, new(1, answer, null, text, null)));
    static DateTimeOffset In(double seconds) => DateTimeOffset.Now.AddSeconds(seconds);
    static Courier Of(TestSite site, Chats chats) => new(site.Items, chats);

    [Fact]
    public async Task AnswersGoTogetherOnceTheUserIsDone()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { questions = new object[] { new { id = "one", question = "One?", pick = "yes" }, new { id = "two", question = "Two?", pick = "no" }, new { id = "three", question = "Three?", pick = "no" } } });
        var (chats, now) = (new Chats(), In(0));
        var courier = Of(site, chats);
        Give(site, "one");
        Give(site, "two", "own", "neither\nof them");
        // They may still change it.
        await courier.Round(In(5));
        Assert.Empty(chats.Sent);
        await courier.Round(In(25));
        var (chat, text) = Assert.Single(chats.Sent);
        Assert.Equal("chat-1", chat);
        Assert.StartsWith("From the design site (Testball): the user answered 2 things.", text);
        Assert.Contains("one (question): One?\n> go with your pick (yes)", text);
        Assert.Contains("two (question): Two?\n> neither\n> of them", text);
        Assert.DoesNotContain("three", text);
        Assert.Equal("marble", site.Items.Get("one")!.Taken!.By);
        // Once.
        await courier.Round(In(60));
        Assert.Single(chats.Sent);
        // And it can be finished without more ado.
        site.Finish("one", "two");
    }

    [Fact]
    public async Task EachAgentGetsItsOwn()
    {
        await using var site = await TestSite.Sample();
        site.Agent("chat-1", "a").Ask(TestSite.Args(new { id = "one", question = "One?", pick = "yes" }));
        site.Agent("chat-2", "b").Ask(TestSite.Args(new { id = "two", question = "Two?", pick = "yes" }));
        Give(site, "one");
        Give(site, "two");
        var chats = new Chats { There = ["chat-1", "chat-2", "main"] };
        await Of(site, chats).Round(In(25));
        Assert.Equal(["chat-1", "chat-2"], chats.Sent.Select(s => s.Chat).Order());
    }

    // The chat that asked is closed: the game's main agent has it.
    [Fact]
    public async Task AClosedChatsAnswerGoesToTheMainAgent()
    {
        await using var site = await TestSite.Sample();
        site.Agent("gone", "worker").Ask(TestSite.Args(new { id = "one", question = "One?", pick = "yes" }));
        Give(site, "one");
        var chats = new Chats();
        await Of(site, chats).Round(In(25));
        var (chat, text) = Assert.Single(chats.Sent);
        Assert.Equal("main", chat);
        Assert.Contains("can't be reached", text);
        Assert.Contains("asked by worker", text);
        Assert.Equal("testball", site.Items.Get("one")!.Taken!.By);
    }

    // Nobody can be reached: tried again now and then, and the next tool call of anybody brings it.
    [Fact]
    public async Task WhatNobodyCouldGetComesWithTheNextCall()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        Give(site, "one", "own", "blue");
        var chats = new Chats { There = [], Main = null };
        var courier = Of(site, chats);
        await courier.Round(In(25));
        Assert.True(site.Items.Get("one")!.Untaken);
        // Not a moment too early: the courier is still at it.
        Assert.DoesNotContain("blue", site.Agent("chat-9", "other").Todo(TestSite.Args(new { page = "play.throw", text = "x" })));
        site.Age("one", TimeSpan.FromMinutes(5));
        var said = site.Agent("chat-9", "other").Todo(TestSite.Args(new { page = "play.throw", text = "y" }));
        Assert.Contains("could not be brought", said);
        Assert.Contains("one (question, asked by marble): One?\n> blue", said);
        Assert.Equal("other", site.Items.Get("one")!.Taken!.By);
        Assert.DoesNotContain("blue", site.Agent("chat-8", "third").Todo(TestSite.Args(new { page = "play.throw", text = "z" })));
        // Orca is back: nothing is left to bring.
        chats.There = ["chat-1"];
        await courier.Round(In(200));
        Assert.Empty(chats.Sent);
    }

    [Fact]
    public async Task AfterAFailureItWaitsAMinute()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        Give(site, "one");
        var chats = new Chats { There = [], Main = null };
        var courier = Of(site, chats);
        await courier.Round(In(25));
        chats.There = ["chat-1"];
        await courier.Round(In(50));
        Assert.Empty(chats.Sent);
        await courier.Round(In(90));
        Assert.Single(chats.Sent);
    }

    // Taken back while it is on its way: the user is told it is too late, and never that it worked.
    [Fact]
    public async Task ItCantBeTakenBackWhileItIsOnItsWay()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        Give(site, "one");
        (int Status, string Why)? undo = null;
        var chats = new Chats { During = () => { undo = new Answers(site.Items).Undo("one", 1); return Task.CompletedTask; } };
        await Of(site, chats).Round(In(25));
        Assert.Equal(409, undo!.Value.Status);
        Assert.NotNull(site.Items.Get("one")!.Taken);
        Assert.Single(chats.Sent);
    }

    // They were in its box when an agent finished it: their word still goes to the agent, once.
    [Fact, Trait("Binds", "loopback")]
    public async Task WhatTheySendToAFinishedOneStillArrives()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes", page = "play.throw" });
        site.Agent().Finish(TestSite.Args(new { ids = "one", result = "said in the chat" }));
        Assert.Equal("Closed by marble: said in the chat. What you send still reaches them.", await site.Get("/api/closed/one"));
        var version = site.Items.Version();
        Give(site, "one", "own", "and louder");
        Assert.NotEqual(version, version = site.Items.Version());
        Assert.Equal(409, new Answers(site.Items).Give("one", new(1, "own", null, "again", null))!.Value.Status);
        // Seen to be on its way, on both pages.
        foreach (var page in new[] { "/for-you", "/play/throw" }) Assert.Matches("(?s)<article class=\"item question answered\" id=\"i-one\".*and louder.*Going to marble", await site.Get(page));
        var chats = new Chats();
        await Of(site, chats).Round(In(25));
        var (chat, text) = Assert.Single(chats.Sent);
        Assert.Equal("chat-1", chat);
        Assert.Contains("one (question, play.throw): One?\n(finished before they sent this: said in the chat)\n> and louder", text);
        Assert.Contains("see whether that still stands", text);
        Assert.NotEqual(version, site.Items.Version());
        await Of(site, chats).Round(In(200));
        Assert.Single(chats.Sent);
        Assert.DoesNotContain("id=\"i-one\"", await site.Get("/for-you"));
        // An answer that it was finished with is not given out again.
        Assert.Contains("one, question finished", site.Find(new { words = "louder", state = "all" }));
    }

    // Removed under their hands: a note for the main agent.
    [Fact, Trait("Binds", "loopback")]
    public async Task WhatTheySendToARemovedOneIsANote()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        site.Agent().Remove(TestSite.Args(new { ids = "one" }));
        Assert.StartsWith("An agent removed this.", await site.Get("/api/closed/one"));
        Assert.Equal(404, (await site.Answer("one", "own", "keep it")).Status);
        Assert.Equal(400, (await site.Post("/api/answer/one", new { round = 1, answer = "own", text = " ", title = "One?" })).Status);
        Assert.Equal(202, (await site.Post("/api/answer/one", new { round = 1, answer = "own", text = "keep it", title = "One?" })).Status);
        var chats = new Chats();
        await Of(site, chats).Round(In(70));
        var (chat, text) = Assert.Single(chats.Sent);
        Assert.Equal("main", chat);
        Assert.Contains("re-one: keep it (their answer to “One?”, which an agent had removed)\n\n", text);
    }

    // The agent reads it in the refusal, so the next call goes through, though the site is bringing it to a chat just then.
    [Fact]
    public async Task FinishRefusesOnceWhileTheAnswerIsOnItsWay()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        Give(site, "one");
        using (site.Items.Hold("one"))
        {
            Assert.Null(site.Items.Hold("one"));
            Assert.Contains("Now you have", Assert.Throws<DesignToolException>(() => site.Finish("one")).Message);
            site.Finish("one");
        }
        // What a PC that lost its power left behind holds nothing.
        File.WriteAllText(Path.Combine(site.Paths.Locks, "one"), "");
        using var hold = site.Items.Hold("one");
        Assert.NotNull(hold);
    }

    // The user's answers often say "I left a note": the letter has it.
    [Fact]
    public async Task TheLetterHasTheNotesLeftSince()
    {
        await using var site = await TestSite.Sample();
        site.File("artifacts/notes/20261201-080000-game/note.md", "An old one");
        site.Review(new { id = "net", title = "The net", @try = "Shoot" });
        site.File($"artifacts/notes/{DateTime.Now.AddSeconds(1):yyyyMMdd-HHmmss}-game/note.md", "Too stiff here");
        Give(site, "net", "deny", "i left a note");
        var chats = new Chats();
        await Of(site, chats).Round(In(25));
        // The notes themselves are the main agent's; the old one was left long ago enough.
        var text = Assert.Single(chats.Sent, m => m.Chat == "chat-1").Text;
        Assert.Contains("net (review): The net\n> DENY: i left a note", text);
        Assert.Contains("- too-stiff-here: Too stiff here", text);
        Assert.DoesNotContain("An old one", text);
    }
}
