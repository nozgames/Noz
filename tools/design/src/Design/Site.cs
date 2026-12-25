using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace NoZ.Design;

// The web site: pages, pictures, its stylesheet and scripts, and the user's answers.
// 127.0.0.1 only, unless the user put it on their home network (Lan.cs). Port 0 takes a free port (the tests).
public static class Site
{
    public const string HealthText = "noz-design";

    static long _lastRequestTicks = DateTime.UtcNow.Ticks;
    public static DateTime LastRequest => new(Interlocked.Read(ref _lastRequestTicks), DateTimeKind.Utc);

    // messenger: how the user's answers get to the agents; none: this site doesn't bring them.
    public static WebApplication Build(SitePaths paths, int port, IMessenger? messenger = null, Lan? lan = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = paths.Root, Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://{lan?.Listen ?? IPAddress.Loopback}:{port}");
        var app = builder.Build();

        var items = new ItemStore(paths);
        var answers = new Answers(items);
        var states = new StateStore(paths.StateFile);
        if (messenger != null)
            app.Lifetime.ApplicationStarted.Register(() => _ = new Courier(items, messenger).Run(app.Lifetime.ApplicationStopping));
        // Everything is read again on every request: an edit of a page, an item or a state shows at a reload.
        Pages P()
        {
            var data = DesignData.Load(paths);
            var view = new StateView(ItemTree.From(data), states.Read(out var problem));
            return new(paths, data, items, new PageList(data), view, problem);
        }

        app.Use(async (ctx, next) =>
        {
            Interlocked.Exchange(ref _lastRequestTicks, DateTime.UtcNow.Ticks);
            ctx.Response.Headers.CacheControl = "no-cache";
            // Asked for by another name than this machine's own, or from another site's page: a page
            // elsewhere whose name was pointed at 127.0.0.1 would read the design and answer for them.
            var names = NamesFor(ctx, lan);
            if (!Ours(ctx.Request.Host, ctx, names) || !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !FromHere(ctx, names))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            // Said where the site writes (site.log beside the program), and to whoever asked.
            try { await next(); }
            catch (Exception e) when (!ctx.Response.HasStarted)
            {
                Console.Error.WriteLine($"{ctx.Request.Path}: {e}");
                ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await ctx.Response.WriteAsync($"{ctx.Request.Path} can't be shown: {e.Message}");
            }
        });

        app.MapGet("/", () => Page(P().Home()));
        app.MapGet("/health", () => Results.Text(HealthText + " " + paths.Root));
        app.MapGet("/status", () => Page(P().StatusPage()));
        app.MapGet("/style", () => Page(P().StylePage()));
        app.MapGet("/for-agents", () => Page(P().ForAgentsPage()));
        // Their addresses before there were these two.
        app.MapGet("/todos", () => Results.Redirect("/for-agents"));
        app.MapGet("/review", () => Results.Redirect("/for-you"));
        app.MapGet("/for-you", () => Page(P().ForYouPage()));
        // An item's files, a thing's pictures and its concepts, those of no thing: read-only, what ServedFile has.
        foreach (var files in new[] { "/items/{id}/{file}", "/images/{**rest}", "/concepts/{**rest}" })
            app.MapMethods(files, ["GET", "HEAD"], (HttpRequest request) => ServedFile.At(paths, request.Path.ToUriComponent()) is { } file
                ? Results.File(file.Path, file.Type, enableRangeProcessing: true)
                : Results.NotFound());
        app.MapGet("/concepts", () => Page(P().ConceptsPage()));
        // Every area and its things are files of the design folder.
        app.MapGet("/{area}", (string area) => Answer(P(), p => p.AreaPage(area)));
        app.MapGet("/{area}/{slug}", (string area, string slug) => Answer(P(), p => p.Thing(area, slug), p => p.Clash(area, slug)));

        app.MapGet("/site.css", () => Web("site.css", "text/css; charset=utf-8"));
        app.MapGet("/site.js", () => Web("site.js", "text/javascript; charset=utf-8"));
        app.MapGet("/items.js", () => Web("items.js", "text/javascript; charset=utf-8"));
        // What only this game's pages have, from its own files.
        foreach (var (name, type) in new[] { ("game.css", "text/css; charset=utf-8"), ("game.js", "text/javascript; charset=utf-8") })
            app.MapGet("/" + name, () => Path.Combine(paths.Web, name) is var file && File.Exists(file) ? Results.File(file, type) : Results.NotFound());
        // What an open page asks every few seconds: it reads itself again when this changed.
        app.MapGet("/api/live", () => Results.Text(items.Version() + " " + Html.Made));
        app.MapGet("/api/closed/{id}", (string id) => Results.Text(P().Closed(id)));

        // The user's answers (Answers.cs): the one place they are written.
        static IResult Done((int Status, string Why)? no) => no is { } n ? Results.Text(n.Why, statusCode: n.Status) : Results.Text("saved");
        app.MapPost("/api/answer/{id}", async (string id, HttpRequest request) => await Body<Answers.Given>(request) is { } given ? Done(answers.Give(id, given)) : Results.BadRequest("not JSON"));
        app.MapPost("/api/answer/{id}/undo/{round:int}", (string id, int round) => Done(answers.Undo(id, round)));
        app.MapPost("/api/answer/{id}/pictures/{round:int}", async (string id, int round, HttpRequest request) =>
        {
            if (request.ContentLength is not (> 0 and <= Answers.MaxBytes)) return Results.Text("20 MB at most", statusCode: 413);
            using var bytes = new MemoryStream();
            await request.Body.CopyToAsync(bytes);
            var (name, status, why) = answers.AddPicture(id, round, bytes.ToArray());
            return Results.Text(name ?? why, statusCode: status);
        });
        return app;
    }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    static async Task<T?> Body<T>(HttpRequest request) where T : class
    {
        if (!request.HasJsonContentType()) return null;
        try { return await request.ReadFromJsonAsync<T>(Json); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    // What this caller may call the site: this machine's own name, or on the home network the PC's there. None: a stranger.
    static IReadOnlyList<string> NamesFor(HttpContext ctx, Lan? lan) =>
        IPAddress.Loopback.Equals(ctx.Connection.LocalIpAddress) ? ["127.0.0.1", "localhost"] : lan?.NamesFor(ctx.Connection.LocalIpAddress, ctx.Connection.RemoteIpAddress) ?? [];

    // By one of those names, and the port asked.
    static bool Ours(HostString host, HttpContext ctx, IReadOnlyList<string> names) =>
        names.Contains(host.Host, StringComparer.OrdinalIgnoreCase) && (host.Port ?? 80) == ctx.Connection.LocalPort;

    // A browser says which site's page a write comes from; a program that says nothing is no browser.
    static bool FromHere(HttpContext ctx, IReadOnlyList<string> names) => ctx.Request.Headers.Origin is var origin
        && (origin.Count == 0 || origin.Count == 1 && Uri.TryCreate(origin[0], UriKind.Absolute, out var from) && from.Scheme == "http" && Ours(new HostString(from.Host, from.Port), ctx, names));

    static IResult Page(string html, int status = 200) => Results.Content(html, "text/html; charset=utf-8", statusCode: status);

    // A page that may not be there, or be in dispute.
    static IResult Answer(Pages pages, Func<Pages, string?> page, Func<Pages, string?>? clash = null) =>
        page(pages) is { } html ? Page(html) : clash?.Invoke(pages) is { } several ? Page(several, 409) : Page(pages.NotFound(), 404);

    // The look and its scripts are in the library, of its version.
    static IResult Web(string name, string type)
    {
        using var file = typeof(Site).Assembly.GetManifestResourceStream("web/" + name)!;
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        return Results.Bytes(bytes.ToArray(), type);
    }

    // Started by an agent (--no-browser): stops after this long without a request.
    public static async Task StopWhenIdle(WebApplication app, TimeSpan idle)
    {
        while (!app.Lifetime.ApplicationStopping.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(5, idle.TotalSeconds / 2)), app.Lifetime.ApplicationStopping); }
            catch (TaskCanceledException) { return; }
            if (DateTime.UtcNow - LastRequest > idle)
            {
                Console.WriteLine($"No request for {idle.TotalSeconds:0} s: stopping.");
                await app.StopAsync();
                return;
            }
        }
    }

    // Where this checkout's site is or goes. Its port comes from its path, so two checkouts can have the same: who
    // comes second takes the next that is free, and Taken says why. The main checkout's port, which the user's
    // browser and phone know, is left to it even while its site is down. Port null: none is free. asked: that port or none.
    public static async Task<(int? Port, bool Running, string? Taken)> Find(SitePaths paths, int? asked = null)
    {
        const int tries = 20;
        var (first, from, range) = (paths.DefaultPort, Game.Current.PortBase, Game.Current.PortRange);
        // Asked of Windows: to knock at a port where nobody is takes seconds.
        var used = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(l => l.Port).ToHashSet();
        int? free = null;
        string? taken = null;
        for (var i = 0; i < (asked != null ? 1 : Math.Min(tries, range)); i++)
        {
            var port = asked ?? from + (first - from + i) % range;
            string? by = null;
            if (used.Contains(port))
            {
                var whose = await Whose(port);
                // Beyond a free one too: who had the port before may be gone since.
                if (string.Equals(whose, paths.Root, StringComparison.OrdinalIgnoreCase)) return (port, true, null);
                by = whose != null ? $"the design site of {whose}" : "another program";
            }
            else if (asked == null && !string.Equals(paths.Root, paths.Home, StringComparison.OrdinalIgnoreCase) && port == SitePaths.PortFor(paths.Home))
                by = $"the design site of {paths.Home}, also while it is down";
            if (by == null) free ??= port;
            else if (free == null) taken ??= $"Port {port} belongs to {by}.";
        }
        return (free, false, taken);
    }

    // The checkout whose site answers there; null: no design site does.
    static async Task<string?> Whose(int port)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            var text = await http.GetStringAsync($"http://127.0.0.1:{port}/health");
            return text.StartsWith(HealthText + " ", StringComparison.Ordinal) ? text[(HealthText.Length + 1)..].Trim() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }
}
