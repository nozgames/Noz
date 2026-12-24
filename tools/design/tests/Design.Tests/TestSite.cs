using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;

namespace NoZ.Design.Tests;

// A game's checkout of a test's own, in a temp folder, with the site served from it in this process on
// a free port and the tools run on it as an agent does. Sample() is a small design with a thing of
// every sort; a test writes the pages it is about.
public sealed class TestSite : IAsyncDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "noz-design-tests-" + Guid.NewGuid().ToString("N"));
    public SitePaths Paths { get; }
    public ItemStore Items { get; }
    public HttpClient Http => _http ??= Serve();
    HttpClient? _http;
    WebApplication? _app;

    TestSite()
    {
        Paths = new SitePaths(Dir);
        Items = new ItemStore(Paths);
        Directory.CreateDirectory(Paths.Pages);
        File("src/data/Tables.cs", "");
        File("assets/field_1.txt", "");
    }

    public static Task<TestSite> Start(params string[] areas)
    {
        var site = new TestSite();
        site.Areas(areas);
        return Task.FromResult(site);
    }

    HttpClient Serve()
    {
        _app = Site.Build(Paths, 0);
        Task.Run(() => _app.StartAsync()).GetAwaiter().GetResult();
        return new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    public static async Task<TestSite> Sample()
    {
        var site = await Start("play", "arenas", "look", "screen", "empty");
        site.Page("play.throw", "name: The throw\narea: play\nkind: skill\norder: 1\ngame: ball", "Where you look.\n\n{{tile ball.ThrowSpeed \"It flies\"}}");
        site.Page("play.turbo", "name: Turbo\narea: play\nkind: skill\norder: 2\ngame: turbo", "Faster.");
        site.Page("play.curl", "name: Curl\narea: play\nkind: skill\norder: 3", "A throw round a corner.");
        site.Page("play.catch", "name: Catching\narea: play\norder: 4\ngame: ball, match", "Touch it.");
        site.Page("field.goal", "name: Goal\narea: arenas\norder: 1\ngame: match", "Where it goes in.");
        site.Page("goal.mouth", "name: The mouth\narea: arenas\nkind: piece\norder: 1\nparent: field.goal\ngame: match", "Wide.");
        site.Page("goal.net", "name: The net\narea: arenas\nkind: piece\norder: 2\nparent: field.goal\ngame: src/data", "It holds the ball.");
        site.Page("goal.horn", "name: The horn\narea: arenas\nkind: piece\norder: 3\nparent: field.goal", "Loud.");
        site.Page("field.glass", "name: Glass wall\narea: arenas\norder: 2\ngame: src/data", "You see through it.");
        site.Page("glass.marks", "name: Marks on the glass\narea: arenas\nparent: field.glass", "They stay.");
        site.Page("field.grid", "name: Grid\narea: arenas\norder: 3\ngame: src/data", "Lines.");
        return site;
    }

    public void Areas(params string[] ids) => System.IO.File.WriteAllText(Path.Combine(Paths.Design, "areas.json"),
        "[" + string.Join(", ", ids.Select(a => $$"""{ "id": "{{a}}", "name": "The {{a}}", "line": "All of the {{a}}." }""")) + "]");

    // A file of the game or the design, by its path from the root; its whole path.
    public string File(string path, string text) => File(path, Encoding.UTF8.GetBytes(text));
    public string File(string path, byte[] bytes)
    {
        var file = Path.GetFullPath(Path.Combine(Dir, path));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllBytes(file, bytes);
        return file;
    }

    public void Page(string id, string header, string words) => Write(Paths, id, header, words);

    public static void Write(SitePaths paths, string id, string header, string words) =>
        System.IO.File.WriteAllText(Path.Combine(paths.Pages, id + ".md"), $"---\n{header}\n---\n{words}\n");

    public DesignData Data => DesignData.Load(Paths);
    public Task<string> Get(string path) => Http.GetStringAsync(path);

    // --- the tools, as an agent calls them ---

    public static JsonObject Args(object args) => JsonSerializer.SerializeToNode(args)!.AsObject();
    public ItemTools Agent(string chat = "chat-1", string name = "marble") => new(Paths, new Caller(chat, name));
    public string Ask(object args) => Agent().Ask(Args(args));
    // What was made is needed; a test that is about something else doesn't say it.
    public string Review(object args)
    {
        var a = Args(args);
        if (a.ContainsKey("title") && !a.ContainsKey("what")) a["what"] = "It was made.";
        return Agent().Review(a);
    }
    public string Todo(string page, string text) => Agent().Todo(Args(new { page, text }));
    // Set by an agent; complete and ruled out with the user's word.
    public string State(string page, string state, bool parts = false) => Agent().State(Args(state is "complete" or "ruledout" ? new { page, state, parts, said = "they said so" } : (object)new { page, state, parts }));
    public string State(string page) => Agent().State(Args(new { page }));
    public string Finish(params string[] ids) => Agent().Finish(Args(new { ids, result = "done" }));
    public string Find(object args) => Agent().Find(Args(args));

    // --- the user, on their page ---

    public async Task<(int Status, string Text)> Post(string path, object body)
    {
        var answer = await Http.PostAsync(path, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
        return ((int)answer.StatusCode, await answer.Content.ReadAsStringAsync());
    }
    public Task<(int Status, string Text)> Answer(string id, string answer, string text = "", string chosen = "", int round = 1, string[]? pictures = null) =>
        Post("/api/answer/" + id, new { round, answer, chosen, text, pictures = pictures ?? [] });

    // As if it was given a while ago.
    public void Age(string id, TimeSpan by)
    {
        var a = Items.Get(id)!.Answer!;
        ItemStore.WriteText(Items.AnswerFileOf(id), JsonSerializer.Serialize(a with { Given = a.Given - by }, ItemStore.Json));
    }

    public async ValueTask DisposeAsync()
    {
        _http?.Dispose();
        if (_app != null) await _app.DisposeAsync();
        if (Directory.Exists(Dir)) ItemStore.Again(() => Directory.Delete(Dir, recursive: true));
    }
}
