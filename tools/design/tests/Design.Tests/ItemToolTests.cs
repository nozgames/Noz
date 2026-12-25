using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Design.Tests;

// The tools for what is asked, as an agent calls them.
public sealed class ItemToolTests
{
    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    static string[] Files(TestSite site) => Directory.Exists(site.Dir) ? [.. Directory.GetFiles(site.Dir, "*", SearchOption.AllDirectories).Where(f => f.Contains("items")).Select(f => Path.GetRelativePath(site.Dir, f).Replace('\\', '/')).Order(StringComparer.Ordinal)] : [];
    static string Refused(Action call) => Assert.Throws<DesignToolException>(call).Message;

    [Fact]
    public async Task AQuestionIsOneCallAndOneFile()
    {
        await using var site = await TestSite.Sample();
        var said = site.Ask(new { question = "Should the ball roll on?", pick = "yes", why = "It stops dead now.", page = "The throw" });
        Assert.Equal("+ ball-roll: Should the ball roll on?\nFor the user: 1. Answered, to finish: 0. Todos: 0.", said);
        Assert.Equal(["design/items/ball-roll.json"], Files(site));
        var text = File.ReadAllText(Path.Combine(site.Dir, "design", "items", "ball-roll.json"));
        Assert.DoesNotContain("\"\"", text);
        Assert.DoesNotContain("[]", text);
        var a = site.Items.Get("ball-roll")!;
        Assert.True(a.Waits);
        Assert.Equal(("question", "yes", "It stops dead now.", "marble", "chat-1"), (a.Item.Kind, a.Item.Pick, a.Item.What, a.Item.From, a.Item.Chat));
        Assert.Equal(["play.throw"], a.Item.Pages);
        // Asked in the same words again: another item, not over the first.
        Assert.StartsWith("+ ball-roll-2: ", site.Ask(new { question = "Should the ball roll on?", pick = "no" }));
    }

    [Theory]
    [InlineData("play.throw")]
    [InlineData("The throw")]
    [InlineData("the THROW")]
    [InlineData("/play/throw")]
    [InlineData("play/throw")]
    [InlineData("http://127.0.0.1:32123/play/throw")]
    public async Task APageIsFoundByWhatAnAgentHasOfIt(string page)
    {
        await using var site = await TestSite.Sample();
        Assert.Contains("[play.throw]", site.Todo(page, "faster"));
    }

    [Fact]
    public async Task EverythingWrongIsSaidAtOnceAndNothingIsChanged()
    {
        await using var site = await TestSite.Sample();
        var why = Refused(() => site.Ask(new
        {
            questions = new object[]
            {
                new { question = "Good?", pick = "yes" },
                new { question = "Which ball?", page = "play.trow", pictures = new[] { "none.png" }, choices = new[] { "One" }, colour = "red" },
                new { pick = "x" },
            },
        }));
        Assert.StartsWith("Nothing added.\n", why);
        foreach (var said in new[] { "play.throw", "none.png", "one choice is none", "no pick", "no field 'colour'", "no question" }) Assert.Contains(said, why);
        Assert.Empty(Files(site));
    }

    [Fact]
    public async Task SeveralGoInOneCallInTheirOrder()
    {
        await using var site = await TestSite.Sample();
        var said = site.Agent().Todo(TestSite.Args(new { todos = new object[] { "play.throw: faster", new { page = "Goal", text = "wider" } } }));
        Assert.Contains("+ faster: faster [play.throw]\n+ wider: wider [field.goal]\n", said);
        Assert.Contains("Todos: 2.", said);
        // The first of a call is the newest: on top of the page.
        Assert.Equal(["faster", "wider"], site.Items.Asked().Select(a => a.Id));
    }

    [Fact]
    public async Task PicturesAreCopiedInFromAnywhere()
    {
        await using var site = await TestSite.Sample();
        var from = site.File("shots/My Shot.png", Png);
        site.File("shots/old.png", Png);
        site.Review(new { title = "The new net", @try = new[] { "$ play goal", "Shoot at it" }, pictures = new[] { from + " | The net", "shots/old.png -> shots/My Shot.png | Both" } });
        var item = site.Items.Get("new-net")!.Item;
        Assert.Equal([new ItemPicture("01-my-shot.png", "The net"), new ItemPicture("03-my-shot.png", "Both", "02-old.png")], item.Pictures);
        // Large ones are no part of the repository.
        Assert.Equal(["artifacts/design/items/new-net/01-my-shot.png", "artifacts/design/items/new-net/02-old.png", "artifacts/design/items/new-net/03-my-shot.png", "design/items/new-net.json"], Files(site));
    }

    [Fact]
    public async Task AnItemIsChangedByItsIdAndKeepsWhatIsNotSaid()
    {
        await using var site = await TestSite.Sample();
        site.Review(new { id = "net", title = "The net", @try = new[] { "Shoot" }, faults = new[] { "No sound" } });
        Assert.StartsWith("~ net: The net", site.Review(new { id = "net", look = new[] { "Does it move?" } }));
        var item = site.Items.Get("net")!.Item;
        Assert.Equal((1, "The net", "Shoot", "No sound", "Does it move?"), (item.Round, item.Title, item.Try[0], item.Faults[0], item.Look[0]));
        Assert.Contains("net is a review", Refused(() => site.Ask(new { id = "net", question = "Q?", pick = "p" })));
    }

    // Denied, put right, and to try again: with what the user said the last time.
    [Fact, Trait("Binds", "loopback")]
    public async Task ANextRoundShowsTheLastAnswer()
    {
        await using var site = await TestSite.Sample();
        site.Review(new { id = "net", title = "The net", @try = new[] { "Shoot" } });
        var answers = new Answers(site.Items);
        Assert.Null(answers.Give("net", new(1, "deny", null, "too stiff", null)));
        Assert.Contains("again=true", Refused(() => site.Review(new { id = "net", what = "Softer." })));
        Assert.Contains("(last time: DENY: too stiff)", site.Review(new { id = "net", again = true, what = "Softer." }));
        var a = site.Items.Get("net")!;
        Assert.True(a.Waits);
        Assert.Equal((2, "too stiff", "Softer."), (a.Item.Round, a.Item.Heard!.Text, a.Item.What));
        // As the page reads it from the file, where nothing stands for what is empty: no picture was pasted.
        var page = await site.Get("/for-you");
        Assert.Contains("Last time you said", page);
        Assert.Contains("too stiff", page);
        // An answer to the round before comes too late.
        Assert.Equal(409, answers.Give("net", new(1, "accept", null, null, null))!.Value.Status);
        Assert.Null(answers.Give("net", new(2, "accept", null, null, null)));
        // Accepted and finished, and wanted again after all.
        Assert.Contains("nobody has read that yet", Refused(() => site.Finish("net")));
        site.Finish("net");
        Assert.StartsWith("~ net: The net (round 3)", site.Review(new { id = "net", again = true }));
        Assert.Contains("there is no goal", Refused(() => site.Review(new { id = "goal", again = true, title = "x", @try = "y" })));
    }

    [Fact]
    public async Task ALongTextIsNotSaidBack()
    {
        await using var site = await TestSite.Sample();
        var text = "Make the whistle " + string.Join(" ", Enumerable.Repeat("much louder", 40));
        var said = site.Todo("play.throw", text);
        Assert.InRange(said.Split('\n')[0].Length, 60, 130);
        Assert.InRange(site.Finish(said[2..said.IndexOf(':')]).Split('\n')[0].Length, 60, 110);
        Assert.Contains(site.Items.All(), i => i.Title == text);
    }

    [Fact]
    public async Task FinishedIsKeptAndFoundWithItsResult()
    {
        await using var site = await TestSite.Sample();
        site.Todo("play.throw", "make it whistle");
        site.Agent().Finish(TestSite.Args(new { ids = new[] { "make-whistle" }, result = "since the ball has a sound" }));
        Assert.Contains("Todos: 0.", site.Find(new { }));
        Assert.DoesNotContain("whistle", site.Find(new { }));
        var found = site.Find(new { words = "whistle" });
        Assert.Contains("make-whistle, todo finished", found);
        Assert.Contains("result: since the ball has a sound", found);
        Assert.Contains("is finished already", Refused(() => site.Finish("make-whistle")));
        Assert.Contains("kept so that nobody asks twice", Refused(() => site.Agent().Remove(TestSite.Args(new { ids = "make-whistle" }))));
    }

    // An open question has to say what came of it.
    // The user goes through them quickly: a question asks, a review says what was made, and both are short.
    [Fact]
    public async Task WhatIsAskedIsShortAndSaysWhatItIs()
    {
        await using var site = await TestSite.Sample();
        var said = Refused(() => site.Ask(new { question = "The marbles are louder", pick = new string('p', 81), why = new string('w', 181) }));
        foreach (var x in new[] { "end with a ?", "pick is 81 letters, 80 at most", "why is 181 letters, 180 at most" }) Assert.Contains(x, said);
        said = Refused(() => site.Review(new { title = new string('t', 61), what = "", look = new[] { "a", "b", "c", "d" } }));
        foreach (var x in new[] { "title is 61 letters", "no what", "no way to judge it", "4 lines of look, 3 at most" }) Assert.Contains(x, said);
        // A command is as long as it is.
        site.Review(new { title = "The net", @try = "$ play " + new string('x', 200) });
    }

    [Fact]
    public async Task AnUnansweredQuestionIsFinishedOnlyWithWhatWasDecided()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Louder?", pick = "yes" });
        Assert.Contains("has no answer", Refused(() => site.Agent().Finish(TestSite.Args(new { ids = "q" }))));
        Assert.True(site.Items.Get("q")!.Item.Open);
        site.Agent().Finish(TestSite.Args(new { ids = "q", result = "they said yes in the chat" }));
        Assert.False(site.Items.Get("q")!.Item.Open);
    }

    [Fact]
    public async Task TheUsersOwnTodoIsNotTakenAway()
    {
        await using var site = await TestSite.Sample();
        site.Agent().Todo(TestSite.Args(new { page = "play.throw", text = "slower please", user = true }));
        site.Todo("play.throw", "a mistake");
        Assert.Contains("the user's own", Refused(() => site.Agent().Remove(TestSite.Args(new { ids = new[] { "slower-please", "mistake" } }))));
        Assert.Equal(2, site.Items.All().Count);
        site.Agent().Remove(TestSite.Args(new { ids = "mistake" }));
        Assert.Equal(["design/items/slower-please.json"], Files(site));
        // Put in other words by an agent, it is still theirs.
        site.Agent().Todo(TestSite.Args(new { id = "slower-please", page = "play.throw", text = "slower throw" }));
        Assert.Equal("user", site.Items.Get("slower-please")!.Item.From);
    }

    [Fact]
    public async Task FindSearchesItemsAndPages()
    {
        await using var site = await TestSite.Sample();
        Assert.StartsWith("Nothing found.", site.Find(new { words = "zeppelin" }));
        site.Ask(new { id = "corner", question = "Round the corner?", pick = "yes", page = "play.curl" });
        site.Todo("field.goal", "corner flags");
        var all = site.Find(new { words = "corner" });
        foreach (var said in new[] { "corner, question open", "corner-flags, todo open", "page play.curl (Curl, idea): A throw round a corner." }) Assert.Contains(said, all);
        Assert.DoesNotContain("flags", site.Find(new { words = "corner", kind = "question" }));
        Assert.Contains("corner-flags", site.Find(new { page = "Goal" }));
        Assert.DoesNotContain("corner-flags", site.Find(new { page = "Curl" }));
        Assert.Contains("nearest: corner", Refused(() => site.Finish("corne")));
    }

    // From a worktree the item goes to the main checkout, where the user reads it.
    [Fact, Trait("Binds", "loopback")]
    public async Task AWorktreesItemIsTheMainCheckouts()
    {
        await using var site = await TestSite.Sample();
        var worktree = Path.Combine(site.Dir, "trees", "one");
        Directory.CreateDirectory(Path.Combine(site.Dir, ".git", "worktrees", "one"));
        site.File("trees/one/.git", $"gitdir: {site.Dir}/.git/worktrees/one\n");
        site.File("trees/one/design/areas.json", """[ { "id": "play", "name": "Play" } ]""");
        // A page only the worktree has yet.
        site.File("trees/one/design/pages/play.new.md", "---\nname: New\narea: play\n---\nWords.\n");
        var tools = new ItemTools(new SitePaths(worktree), new Caller("chat-2", "one"));
        tools.Ask(TestSite.Args(new { id = "q", question = "New?", pick = "yes", page = "play.new" }));
        Assert.Equal("one", site.Items.Get("q")!.Item.From);
        Assert.False(Directory.Exists(Path.Combine(worktree, "design", "items")));
        Assert.Contains("commit only from", Refused(() => tools.Todo(TestSite.Args(new { page = "play.new", text = "x", commit = true }))));
        // The page is not there on the main checkout: the item is, and says the page's id.
        var html = await site.Get("/for-you");
        Assert.Contains("id=\"i-q\"", html);
        Assert.Contains(">play.new</span>", html);
    }

    // No tool answers for the user: none has a word for it, and none writes the file.
    [Fact]
    public async Task NoToolAnswers()
    {
        await using var site = await TestSite.Sample();
        Assert.Equal(["ask", "review", "todo", "link", "state", "finish", "remove", "find", "style"], Tools.All.Select(t => t.Name));
        site.Ask(new { id = "q", question = "Louder?", pick = "yes" });
        foreach (var word in new[] { "answer", "accept", "chosen", "heard" })
            Assert.Contains("no field", Refused(() => site.Ask(new { questions = new[] { new JsonObject { ["id"] = "q", ["question"] = "Louder?", [word] = "yes" } } })));
        Assert.DoesNotContain("/api/answer", string.Concat(Tools.All.Select(t => t.Schema.ToString())));
        Assert.True(site.Items.Get("q")!.Waits);
    }

    [Fact]
    public async Task ManyAgentsAtOnceLoseNothing()
    {
        await using var site = await TestSite.Sample();
        await Parallel.ForAsync(0, 40, (i, _) => { site.Agent("chat-" + i, "a" + i).Todo(TestSite.Args(new { page = "play.throw", text = "number " + i })); return ValueTask.CompletedTask; });
        Assert.Equal(40, site.Items.All().Count);
        // The same words from all of them at the same moment as well.
        await Parallel.ForAsync(0, 20, (i, _) => { site.Agent("chat-" + i, "a" + i).Todo(TestSite.Args(new { page = "play.throw", text = "the very same" })); return ValueTask.CompletedTask; });
        Assert.Equal(60, site.Items.All().Count);
    }

    [Fact]
    public void EveryToolsSchemaIsOne()
    {
        foreach (var t in Tools.All) Assert.Equal("object", t.Schema.GetProperty("type").GetString());
        foreach (var (name, fields) in new[] { ("ask", ItemTools.QuestionFields), ("review", ItemTools.ReviewFields), ("todo", ItemTools.TodoFields), ("link", ItemTools.LinkFields), ("state", ItemTools.StateFields) })
        {
            var has = Tools.All.Single(t => t.Name == name).Schema.GetProperty("properties");
            foreach (var f in fields) Assert.True(has.TryGetProperty(f, out _), name + " " + f);
        }
    }
}
