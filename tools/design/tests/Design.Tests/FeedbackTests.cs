using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// The user's F11 notes: taken in, brought to the main agent, dealt with, and found again.
public sealed class FeedbackTests
{
    static readonly byte[] Picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
    static string Refused(Func<string> call) => Assert.Throws<DesignToolException>(call).Message;

    sealed class Chats : IMessenger
    {
        public readonly List<(string Chat, string Text)> Sent = [];
        public bool There = true;
        public Task<bool> Send(string chat, string text) { if (There) Sent.Add((chat, text)); return Task.FromResult(There); }
        public Task<(string Chat, string Name)?> MainChat() => Task.FromResult<(string, string)?>(("main", "testball"));
    }

    static string Name(int secondsAgo = 0) => $"{DateTime.Now.AddSeconds(-secondsAgo):yyyyMMdd-HHmmss}-game";
    static void Leave(TestSite site, string words, string name, string under = "Goal", string at = "")
    {
        site.File($"{at}artifacts/notes/{name}/note.md", words + "\n\n## Where\n\nAt the goal\n");
        site.File($"{at}artifacts/notes/{name}/state.json", $$"""{ "text": "{{words}}", "place": "Game, field", "marks": [{ "box": [1, 2, 3, 4], "under": [{ "what": "{{under}}, at (1, 2)" }] }] }""");
        site.File($"{at}artifacts/notes/{name}/marked.png", Picture);
        site.File($"{at}artifacts/notes/{name}/shot.png", Picture);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ANoteIsTakenInByItself()
    {
        await using var site = await TestSite.Sample();
        var name = Name();
        Leave(site, "The net is too stiff", name);
        site.File("artifacts/notes/.half-written/note.md", "not yet");
        Assert.Equal(1, Feedback.TakeIn(site.Items));
        Assert.Equal(0, Feedback.TakeIn(site.Items));
        var a = site.Items.Get("net-too-stiff")!;
        Assert.Equal(("feedback", "user", "Game, field", name), (a.Item.Kind, a.Item.From, a.Item.What, a.Item.Note));
        Assert.Equal(["field.goal"], a.Item.Pages);
        // In git only its few words; what the game recorded and the picture, a JPEG, beside the pictures of the reviews.
        Assert.False(Directory.Exists(site.Items.FolderOf(a.Id)));
        Assert.Equal(["marked.jpg", "note.md", "state.json"], Directory.GetFiles(site.Items.PicturesOf(a.Id)).Select(Path.GetFileName));
        Assert.Equal([0xFF, 0xD8, 0xFF], File.ReadAllBytes(Path.Combine(site.Items.PicturesOf(a.Id), "marked.jpg"))[..3]);
        Assert.True(File.Exists(Path.Combine(site.Dir, "artifacts", "notes", "done", name, "shot.png")));
        // The user sees that it came in, on the agents' page and on the page it is about.
        foreach (var path in new[] { "/for-agents", "/arenas/goal" })
        {
            var page = await site.Get(path);
            Assert.Contains("<article class=\"item feedback\" id=\"i-net-too-stiff\"", page);
            Assert.Contains("The net is too stiff", page);
            Assert.Contains("/items/net-too-stiff/marked.jpg", page);
            Assert.DoesNotContain(">state.json<", page);
            Assert.Contains("For agents (1)", page);
        }
        Assert.Contains("1 note<", await site.Get("/arenas/goal"));
        Assert.DoesNotContain("net is too stiff", await site.Get("/for-you"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task OneWithoutWordsOrWithABrokenPictureComesInToo()
    {
        await using var site = await TestSite.Sample();
        site.File("artifacts/notes/1/state.json", """{ "text": "" }""");
        site.File("artifacts/notes/1/note.md", "");
        site.File("artifacts/notes/1/marked.png", "no picture");
        Assert.Equal(1, Feedback.TakeIn(site.Items));
        Assert.Equal((Feedback.Wordless, 0), (site.Items.Get("note")!.Item.Title, site.Items.Get("note")!.Item.Pages.Count));
        Assert.True(File.Exists(Path.Combine(site.Items.PicturesOf("note"), "marked.png")));
        Assert.Contains("no words", await site.Get("/for-agents"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task TheMainAgentGetsThemTogetherOnceTheUserPauses()
    {
        await using var site = await TestSite.Sample();
        Leave(site, "Too stiff", Name(30));
        Leave(site, "Too loud", Name(), under: "nothing known");
        var chats = new Chats { There = false };
        var courier = new Courier(site.Items, chats);
        var now = DateTimeOffset.Now;
        await courier.Round(now.AddSeconds(20));
        Assert.Empty(chats.Sent);
        // Nobody there: kept, and tried again.
        await courier.Round(now.AddSeconds(65));
        Assert.True(site.Items.Get("too-stiff")!.Untaken);
        chats.There = true;
        await courier.Round(now.AddSeconds(130));
        var (chat, text) = Assert.Single(chats.Sent);
        Assert.Equal("main", chat);
        Assert.StartsWith("From the design site (Testball): the user left 2 notes in the game.", text);
        Assert.Contains("too-stiff (field.goal; Game, field): Too stiff\n  " + Path.Combine(site.Items.PicturesOf("too-stiff"), "marked.jpg"), text);
        Assert.True(text.IndexOf("Too stiff", StringComparison.Ordinal) < text.IndexOf("Too loud", StringComparison.Ordinal));
        await courier.Round(now.AddSeconds(300));
        Assert.Single(chats.Sent);
        Assert.Contains("testball has it", await site.Get("/for-agents"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ATodoTakesItsNotesAlongAndFinishesThem()
    {
        await using var site = await TestSite.Sample();
        var name = Name(10);
        Leave(site, "Too stiff", name);
        Leave(site, "Still too stiff", Name());
        Feedback.TakeIn(site.Items);
        // One alone gives its words and its page; by the note's name as well.
        Assert.Contains("+ too-stiff-2: Too stiff [field.goal]", site.Agent().Todo(TestSite.Args(new { feedback = name })));
        Assert.Contains("~ still-too-stiff -> too-stiff-2", site.Agent().Link(TestSite.Args(new { ids = "still-too-stiff", to = "too-stiff-2" })));
        var todo = site.Items.Get("too-stiff-2")!.Item;
        Assert.Equal(("user", 2), (todo.From, todo.Feedback.Count));
        // Shown once, with the todo.
        var page = await site.Get("/for-agents");
        Assert.Contains("For agents (1)", page);
        Assert.DoesNotContain("<article class=\"item feedback\"", page);
        Assert.Single(Regex.Matches(page, "<article class=\"item todo\""));
        Assert.Contains("“Still too stiff”", page);
        Assert.Contains("/items/still-too-stiff/marked.jpg", page);
        Assert.Contains("goes with: too-stiff-2", site.Find(new { kind = "feedback" }));
        var said = site.Finish("too-stiff-2");
        Assert.Contains("v still-too-stiff, its note", said);
        Assert.Equal("done", site.Items.Get("too-stiff")!.Item.Result);
        Assert.EndsWith("Todos: 0.", said);
        Assert.DoesNotContain("Feedback:", said);
        Assert.Contains("too-stiff, feedback finished", site.Find(new { words = "stiff", kind = "feedback" }));
    }

    [Fact]
    public async Task OneThatIsInTwoIsFinishedWithTheLast()
    {
        await using var site = await TestSite.Sample();
        Leave(site, "Too stiff", Name());
        Feedback.TakeIn(site.Items);
        site.Agent().Todo(TestSite.Args(new { page = "Goal", text = "Look at the rope", feedback = "too-stiff" }));
        site.Review(new { id = "net", title = "The net", @try = "Shoot", feedback = new[] { "too-stiff" } });
        Assert.Equal(["field.goal"], site.Items.Get("net")!.Item.Pages);
        site.Finish("look-rope");
        Assert.True(site.Items.Get("too-stiff")!.Item.Open);
        // The next round is still about it.
        Assert.Null(new Answers(site.Items).Give("net", new(1, "deny", null, "no", null)));
        site.Review(new { id = "net", again = true });
        Assert.Null(new Answers(site.Items).Give("net", new(2, "accept", null, null, null)));
        site.Find(new { });
        site.Finish("net");
        Assert.False(site.Items.Get("too-stiff")!.Item.Open);
    }

    [Fact]
    public async Task LinkPutsItOnItsPageAndSaysWhatIsWrong()
    {
        await using var site = await TestSite.Sample();
        Leave(site, "Too stiff", Name());
        Feedback.TakeIn(site.Items);
        site.Agent().Link(TestSite.Args(new { ids = "too-stiff", to = "The net" }));
        Assert.Equal(["goal.net"], site.Items.Get("too-stiff")!.Item.Pages);
        site.Ask(new { id = "why", question = "Why?", pick = "x" });
        var no = Refused(() => site.Agent().Link(TestSite.Args(new { ids = new[] { "too-stif", "nope" }, to = new[] { "why", "nowhere" } })));
        Assert.Contains("no feedback 'nope'", no);
        Assert.Contains("why is a question", no);
        Assert.Contains("no todo or review nowhere", no);
        // It is the user's: what came of it is said, and it is not thrown away.
        Assert.Contains("say in result", Refused(() => site.Agent().Finish(TestSite.Args(new { ids = "too-stiff" }))));
        Assert.Contains("the user's own", Refused(() => site.Agent().Remove(TestSite.Args(new { ids = "too-stiff" }))));
        Assert.Contains("1 note", Refused(() => site.State("goal.net", "complete")));
        site.Finish("too-stiff");
        site.State("goal.net", "complete");
    }

    // The user plays a worker's build as well: the note is the main agent's all the same.
    [Fact]
    public async Task OneLeftInAWorktreeIsTheMainAgents()
    {
        await using var site = await TestSite.Sample();
        site.File("trees/one/.git", $"gitdir: {site.Dir}/.git/worktrees/one\n");
        site.File(".git/worktrees/one/gitdir", Path.Combine(site.Dir, "trees", "one", ".git") + "\n");
        site.File(".git/worktrees/gone/gitdir", Path.Combine(site.Dir, "trees", "gone", ".git") + "\n");
        Leave(site, "Too stiff", Name(600), at: "trees/one/");
        Assert.Equal(0, Feedback.TakeIn(new ItemStore(new SitePaths(Path.Combine(site.Dir, "trees", "one")))));
        Assert.Equal(1, Feedback.TakeIn(new ItemStore(new SitePaths(site.Dir))));
        Assert.Equal("Game, field, in one", site.Items.Get("too-stiff")!.Item.What);
        // The worker sees it, and has not taken it from the main agent, who gets it with their next call.
        var worker = new ItemTools(new SitePaths(Path.Combine(site.Dir, "trees", "one")), new Caller("chat-2", "one"));
        Assert.Contains("too-stiff", worker.Find(TestSite.Args(new { kind = "feedback" })));
        Assert.True(site.Items.Get("too-stiff")!.Untaken);
        Assert.Contains("the user left a note in the game", site.Find(new { kind = "todo" }));
        Assert.False(site.Items.Get("too-stiff")!.Untaken);
        Assert.DoesNotContain("the user left a note", site.Find(new { kind = "todo" }));
    }
}
