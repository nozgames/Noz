using Xunit;

namespace NoZ.Design.Tests;

// The old questions and todos of a game that switches, as they are in the games.
public sealed class ConvertTests
{
    static (int Code, string Output) Convert_(SitePaths paths)
    {
        var output = new StringWriter();
        return (OldItems.Run(paths, output), output.ToString());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task QuestionParagraphsBecomeItemsAndLeaveThePage()
    {
        await using var site = await TestSite.Start("look");
        site.Page("look.animation", "name: Animation\narea: look", "How they move.\n\n1. One.\n\n## For you\n\n? How high does it bounce? We would say to the knee,\nat {{ball.ThrowSpeed}}: enough.\n\n? One bounce or two?\n\n## Agent notes\n\n`? ` is code.");
        site.Page("look.characters", "name: Characters\narea: look", "Who they are.\n\n? Which first? It matters. We’d try Red and Blue. You can pick them out.\n\nMore words.");
        Assert.Equal(3, site.Data.Errors.Count);
        var (code, said) = Convert_(site.Paths);
        Assert.Equal(0, code);
        Assert.Contains("3 questions, 0 todos and 0 reviews", said);
        Assert.Contains("\"One bounce or two?\" says no pick", said);
        Assert.Empty(site.Data.Errors);
        Assert.Equal("---\nname: Animation\narea: look\n---\nHow they move.\n\n1. One.\n\n## Agent notes\n\n`? ` is code.\n", File.ReadAllText(Path.Combine(site.Paths.Pages, "look.animation.md")));
        Assert.Equal("---\nname: Characters\narea: look\n---\nWho they are.\n\nMore words.\n", File.ReadAllText(Path.Combine(site.Paths.Pages, "look.characters.md")));
        var all = site.Items.Asked();
        Assert.Equal(["How high does it bounce?", "One bounce or two?", "Which first?"], all.Select(a => a.Item.Title));
        Assert.Equal("We would say to the knee, at {{ball.ThrowSpeed}}: enough.", all[0].Item.Pick);
        Assert.Equal(("It matters. We’d try Red and Blue. You can pick them out.", "We’d try Red and Blue."), (all[2].Item.What, all[2].Item.Pick));
        Assert.All(all, a => Assert.True(a.Waits));
        Assert.Contains("23.4 m/s", await site.Get("/for-you"));
        // Again: nothing is left to do, and nothing is done twice.
        Assert.Contains("0 questions, 0 todos and 0 reviews", Convert_(site.Paths).Output);
        Assert.Equal(3, site.Items.All().Count);
    }

    [Fact]
    public async Task TodosOfBothKindsBecomeItemsWithTheirFiles()
    {
        await using var site = await TestSite.Sample();
        site.File("design/todos/20261219-101500-000-play.throw-aa11.md", "- [ ] 2026-12-19 play.throw user: fly faster\n");
        site.File("design/todos/20261219-101501-000-play.throw-bb22.md", "- [ ] 2026-12-19 play.throw note: too stiff here [files: 20261219-101501-game]\n");
        site.File("design/todos/20261219-101501-game/note.md", "too stiff here");
        site.File("design/todos/20261219-999999-game/note.md", "nobody's");
        site.File("design/todos.md", "# Todos\n\nOne a line: `- [ ] <date> <page id> ...`.\n\n- [ ] 2026-12-20 gone.page agent: Later: an API [files: nowhere]\n");
        var (code, said) = Convert_(site.Paths);
        Assert.Equal(0, code);
        Assert.Contains("0 questions, 3 todos and 0 reviews", said);
        Assert.Contains("gone.page, which is no page", said);
        Assert.Contains("nowhere are not there", said);
        Assert.Contains("of no todo: 20261219-999999-game", said);
        Assert.Equal(["fly faster", "too stiff here"], site.Items.Todos("play.throw").Select(t => t.Title));
        var note = site.Items.Todos("play.throw")[1];
        Assert.Equal(("user", "20261219-101501-game"), (note.From, note.Note));
        Assert.True(File.Exists(Path.Combine(site.Items.FolderOf(note.Id), "note.md")));
        Assert.Equal(new DateTime(2026, 12, 19), note.Added.LocalDateTime.Date);
        Assert.False(File.Exists(Path.Combine(site.Dir, "design", "todos.md")));
        Assert.Equal(["20261219-999999-game"], Directory.GetFileSystemEntries(Path.Combine(site.Dir, "design", "todos")).Select(Path.GetFileName));
    }

    // As some games had them: a folder each, the done ones named after their time.
    [Fact, Trait("Binds", "loopback")]
    public async Task ReviewsBecomeItemsWithTheirAnswersAndPictures()
    {
        await using var site = await TestSite.Sample();
        var longer = new string('x', 300);
        site.File("artifacts/review/the-net/item.json", $$"""{ "id": "the-net", "round": 2, "added": "2026-12-23T15:20:00-06:00", "title": "The net", "what": "{{longer}}", "try": ["$ game", "Look"], "look": ["a", "b", "c", "d"], "pictures": [{ "file": "01-net.mp4", "caption": "The net", "before": "" }], "faults": [], "links": ["goal.net", "gone.page"], "choices": [], "worker": "nets", "heard": { "answer": "change", "choice": "", "comment": "stiffer", "pictures": ["mine-ab.png"] } }""");
        site.File("artifacts/review/the-net/01-net.mp4", "film");
        site.File("artifacts/review/the-net/mine-ab.png", "pasted");
        site.File("artifacts/review/half/item.json", """{ "id": "half", "round": 1, "added": "2026-12-23T15:00:00-06:00", "title": "Half answered", "what": "w", "try": ["$ game"] }""");
        site.File("artifacts/review/half/answer.json", """{ "round": 1, "answer": "", "comment": "Rather" }""");
        site.File("artifacts/review/sent/item.json", """{ "id": "sent", "round": 1, "added": "2026-12-23T14:00:00-06:00", "title": "Sent", "what": "w", "try": ["$ game"] }""");
        site.File("artifacts/review/sent/answer.json", """{ "round": 1, "answer": "change", "comment": "no", "sent": "2026-12-23T14:30:00-06:00" }""");
        site.File("artifacts/review/done/20261223-120000-000-the-net/item.json", """{ "id": "the-net", "round": 1, "added": "2026-12-23T11:50:00-06:00", "title": "The net", "what": "w", "choices": [{ "name": "Rope", "what": "", "file": "" }, { "name": "Wire" }] }""");
        site.File("artifacts/review/done/20261223-120000-000-the-net/answer.json", """{ "round": 1, "answer": "accept", "choice": "Rope", "comment": "good", "pictures": [], "sent": "2026-12-23T11:59:00-06:00" }""");
        site.File("artifacts/review/done/20261223-120000-000-the-net/taken", "2026-12-23T17:59:00Z");
        var (code, said) = Convert_(site.Paths);
        Assert.Equal(0, code);
        Assert.Contains("0 todos and 3 reviews", said);
        Assert.Contains("the review the-net was about gone.page", said);
        Assert.Contains("the review half is left as it was", said);
        var net = site.Items.Get("the-net")!;
        Assert.True(net.Waits);
        Assert.Equal((2, longer, 4, "nets", "deny", "stiffer"), (net.Item.Round, net.Item.What, net.Item.Look.Count, net.Item.From, net.Item.Heard!.Answer, net.Item.Heard.Text));
        Assert.Equal(["goal.net"], net.Item.Pages);
        Assert.Equal(["01-net.mp4", "mine-ab.png"], Directory.GetFiles(site.Items.PicturesOf("the-net")).Select(Path.GetFileName));
        // Sent, and nobody has had it: it is still to be brought.
        Assert.True(site.Items.Get("sent")!.Untaken);
        var done = site.Items.Get("the-net-2")!;
        Assert.Equal(("finished", "ACCEPT, chose Rope: good", "accept"), (done.State, done.Item.Result, done.Answer!.Answer));
        Assert.Equal(["half"], Directory.GetDirectories(Path.Combine(site.Dir, "artifacts", "review")).Select(Path.GetFileName));
        var page = await site.Get("/for-you");
        Assert.Contains("stiffer", page);
        Assert.Contains("01-net.mp4", page);
        // The user has sent the rest since.
        site.File("artifacts/review/half/answer.json", """{ "round": 1, "answer": "accept", "comment": "Rather yes", "sent": "2026-12-23T16:00:00-06:00" }""");
        Assert.Contains("0 todos and 1 reviews", Convert_(site.Paths).Output);
        Assert.Equal("Rather yes", site.Items.Get("half")!.Answer!.Text);
        Assert.False(Directory.Exists(Path.Combine(site.Dir, "artifacts", "review")));
    }

    [Fact]
    public async Task ALineThatIsNoTodoStopsAllOfIt()
    {
        await using var site = await TestSite.Sample();
        site.Page("x.ask", "name: Ask\narea: play", "Words.\n\n? Well? We would.");
        var file = site.File("design/todos.md", "- [ ] 2026-12-20 play.throw agent: Later\n- [ ] yesterday someone: what\n");
        var (code, said) = Convert_(site.Paths);
        Assert.Equal(1, code);
        Assert.Contains("design/todos.md:2 is no todo", said);
        Assert.Empty(site.Items.All());
        Assert.True(File.Exists(file));
        Assert.Single(site.Data.Errors);
    }
}
