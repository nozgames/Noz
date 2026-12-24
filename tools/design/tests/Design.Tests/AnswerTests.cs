using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Design.Tests;

// The user's page: what is on it, and what their answers do.
public sealed class AnswerTests
{
    static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    static string Entry(string html, string id) => Regex.Match(html, $"<article [^>]*id=\"i-{id}\".*?</article>", RegexOptions.Singleline).Value;
    static List<string> Ids(string html) => [.. Regex.Matches(html, "<article [^>]*data-id=\"([^\"]+)\"").Select(m => m.Groups[1].Value)];

    [Fact, Trait("Binds", "loopback")]
    public async Task QuestionsAndReviewsAreOneListTheNewestOnTop()
    {
        await using var site = await TestSite.Sample();
        Assert.Empty(Ids(await site.Get("/for-you")));
        site.Ask(new { id = "roll", question = "Should it <b>roll</b>?", pick = "yes", why = "It stops at {{ball.ThrowSpeed}}.", page = "play.throw" });
        site.Review(new { id = "net", title = "The net", @try = new[] { "$ play goal", "Shoot at it" }, look = "Does it move?", faults = "No sound" });
        site.Todo("play.throw", "a todo");
        var html = await site.Get("/for-you");
        // A todo is no thing the user is asked.
        Assert.Equal(["net", "roll"], Ids(html));
        var roll = Entry(html, "roll");
        Assert.DoesNotContain("<b>roll</b>", roll);
        Assert.Contains("23.4 m/s", roll);
        Assert.Contains("Go with: yes", roll);
        Assert.Contains("<textarea", roll);
        var net = Entry(html, "net");
        Assert.Contains("<code>play goal</code><button type=\"button\" class=\"copy\" ", net);
        foreach (var said in new[] { "Accept", "Deny", "Shoot at it", "Does it move?", "No sound" }) Assert.Contains(said, net);
        // On the page it is about too, the agents' under it, and counted on every page.
        Assert.Equal(["roll", "todo"], Ids(await site.Get("/play/throw")));
        Assert.Contains("data-count=\"2\"", await site.Get("/status"));
        Assert.DoesNotContain("a todo", html);
        Assert.Contains("a todo", await site.Get("/todos"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AnAnswerIsWrittenShownAndTakenBack()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "roll", question = "Roll?", pick = "yes" });
        var version = await site.Get("/api/live");
        Assert.Equal((200, "saved"), await site.Answer("roll", "own", "only on grass\nand slowly"));
        Assert.NotEqual(version, await site.Get("/api/live"));
        var a = site.Items.Get("roll")!;
        Assert.Equal(("own", "only on grass\nand slowly"), (a.Answer!.Answer, a.Answer.Text));
        Assert.True(File.Exists(Path.Combine(site.Dir, "design", "items", "roll.answer.json")));
        var entry = Entry(await site.Get("/for-you"), "roll");
        Assert.Contains("only on grass<br>and slowly", entry);
        Assert.Contains("Change it", entry);
        Assert.DoesNotContain("<textarea", entry);
        // Twice is once: a second click, or another tab.
        Assert.Equal(409, (await site.Answer("roll", "pick")).Status);
        Assert.Equal(200, (await site.Post("/api/answer/roll/undo/1", new { })).Status);
        Assert.Contains("<textarea", Entry(await site.Get("/for-you"), "roll"));
        Assert.Equal(200, (await site.Answer("roll", "pick")).Status);
        // An agent has it: too late.
        site.Items.Take(site.Items.Get("roll")!, "marble");
        var (status, text) = await site.Post("/api/answer/roll/undo/1", new { });
        Assert.Equal(409, status);
        Assert.Contains("read already", text);
        Assert.Contains("marble has it", Entry(await site.Get("/for-you"), "roll"));
        site.Finish("roll");
        var html = await site.Get("/for-you");
        Assert.Empty(Ids(html));
        Assert.Contains("Finished (1)", html);
        Assert.Contains("Your pick: yes", html);
    }

    [Theory, Trait("Binds", "loopback")]
    [InlineData("q", "own", "", "", 400)]
    [InlineData("q", "accept", "", "", 400)]
    [InlineData("q", "choice", "", "Blue", 400)]
    [InlineData("q", "choice", "", "", 400)]
    [InlineData("q", "choice", "", "Red", 200)]
    [InlineData("r", "own", "words", "", 400)]
    [InlineData("r", "deny", "", "", 200)]
    [InlineData("nothing", "own", "words", "", 404)]
    [InlineData("todo", "own", "words", "", 404)]
    public async Task OnlyAnAnswerThatFitsIsOne(string id, string answer, string text, string chosen, int status)
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Which?", pick = "Red", choices = new[] { "Red", "Green" } });
        site.Review(new { id = "r", title = "It", @try = "Look" });
        site.Todo("play.throw", "todo");
        Assert.Equal(status, (await site.Answer(id, answer, text, chosen)).Status);
        Assert.Equal(status == 200, File.Exists(site.Items.AnswerFileOf(id)));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AReviewWithChoicesIsAcceptedWithOne()
    {
        await using var site = await TestSite.Sample();
        site.File("a.png", Png);
        site.Review(new { id = "r", title = "Three balls", @try = "Look", choices = new[] { "Red | a.png", "Green | a.png" } });
        Assert.Equal((400, "Choose one first"), await site.Answer("r", "accept"));
        Assert.Equal(200, (await site.Answer("r", "accept", chosen: "Red", text: "darker")).Status);
        Assert.Equal("ACCEPT, chose Red: darker", ItemText.Said(site.Items.Get("r")!.Item, site.Items.Get("r")!.Answer!));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task APastedPictureGoesWithTheAnswer()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Which?", pick = "Red" });
        async Task<(int, string)> Paste(byte[] bytes)
        {
            var res = await site.Http.PostAsync("/api/answer/q/pictures/1", new ByteArrayContent(bytes));
            return ((int)res.StatusCode, await res.Content.ReadAsStringAsync());
        }
        Assert.Equal(400, (await Paste("<svg onload=alert(1)>"u8.ToArray())).Item1);
        var (status, name) = await Paste(Png);
        Assert.Equal(200, status);
        Assert.Equal(400, (await site.Answer("q", "own", pictures: ["../../areas.json"])).Status);
        Assert.Equal(400, (await site.Answer("q", "own", pictures: ["mine-00000000.png"])).Status);
        Assert.Equal(200, (await site.Answer("q", "own", pictures: [name])).Status);
        Assert.Equal(HttpStatusCode.OK, (await site.Http.GetAsync($"/items/q/{name}")).StatusCode);
        Assert.Contains($"src=\"/items/q/{name}\"", Entry(await site.Get("/for-you"), "q"));
        // An agent is told where it is.
        Assert.Contains(Path.Combine("q", name), site.Find(new { }));
    }

    // Another site's page open in the same browser can't answer for the user.
    [Theory, Trait("Binds", "loopback")]
    [InlineData("https://example.com")]
    [InlineData("null")]
    [InlineData("http://127.0.0.1:1")]
    public async Task AnotherSitesPageCannotAnswer(string origin)
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Which?", pick = "Red" });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/answer/q") { Content = new StringContent("{\"round\":1,\"answer\":\"pick\"}", System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Http.SendAsync(request)).StatusCode);
        var renamed = new HttpRequestMessage(HttpMethod.Get, "/for-you");
        renamed.Headers.Host = "example.com";
        Assert.Equal(HttpStatusCode.Forbidden, (await site.Http.SendAsync(renamed)).StatusCode);
        Assert.True(site.Items.Get("q")!.Waits);
    }

    // Todos come from the agents' tool: a page shows its own, and has nothing to type one into.
    [Fact, Trait("Binds", "loopback")]
    public async Task APageShowsTheTodosAttachedToIt()
    {
        await using var site = await TestSite.Sample();
        site.Agent().Todo(TestSite.Args(new { page = "play.throw", text = "louder <now>", user = true }));
        site.Todo("play.throw", "look at it again");
        var html = await site.Get("/play/throw");
        Assert.Contains("louder &lt;now&gt;", html);
        // Whose idea it was: an agent's own say so.
        Assert.Single(Regex.Matches(html, "<div class=\"sent\">marble, "));
        Assert.DoesNotContain("<input", html);
        Assert.NotEqual(200, (await site.Post("/api/todos", new { page = "play.throw", text = "x" })).Status);
        Assert.Contains("by user: louder <now>", site.Find(new { }));
        Assert.DoesNotContain("<article class=\"item todo\"", await site.Get("/play/turbo"));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AFileCutOffTakesNothingDown()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Which?", pick = "Red" });
        site.File("design/items/broken.json", "{ \"kind\": \"quest");
        site.File("design/items/q.answer.json", "<<<<<<< HEAD\n");
        Assert.Equal(["q"], Ids(await site.Get("/for-you")));
        Assert.Contains("q, question open", site.Find(new { }));
    }

    // Before 0.8.0 who was given an answer or a note was in a file of its own: it is not brought again, and convert puts it with the answer.
    [Fact]
    public async Task WhoWasGivenItBeforeIsStillKnown()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "one", question = "One?", pick = "yes" });
        Assert.Null(new Answers(site.Items).Give("one", new(1, "pick", null, null, null)));
        site.Items.Write(new Item { Id = "note", Kind = Kinds.Feedback, Title = "Too dark", From = "user", Added = DateTimeOffset.Now });
        foreach (var id in new[] { "one", "note" })
        {
            Assert.True(site.Items.Get(id)!.Untaken);
            site.File($"artifacts/design/items/{id}/taken.json", $$"""{ "given": "{{site.Items.Get(id)!.Given:O}}", "by": "marble", "at": "2026-12-24T10:00:00-06:00" }""");
        }
        void Known() { foreach (var id in new[] { "one", "note" }) Assert.Equal(("marble", false), (site.Items.Get(id)!.Taken?.By, site.Items.Get(id)!.Untaken)); }
        Known();
        Assert.Equal(0, OldItems.Run(site.Paths, TextWriter.Null));
        Assert.False(File.Exists(site.Items.OldTakenFileOf("one")) || File.Exists(site.Items.OldTakenFileOf("note")));
        Known();
        // Another answer is another matter.
        site.File("artifacts/design/items/one/taken.json", """{ "given": "2026-12-01T10:00:00-06:00", "by": "marble", "at": "2026-12-01T10:00:00-06:00" }""");
        site.Items.WriteAnswer("one", site.Items.Get("one")!.Answer! with { Taken = null });
        Assert.True(site.Items.Get("one")!.Untaken);
    }
}
