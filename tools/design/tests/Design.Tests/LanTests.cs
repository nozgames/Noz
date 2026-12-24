using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace NoZ.Design.Tests;

// The site on the user's home network. 127.0.0.2 stands for the PC's address there and 127.0.0.x for the others on it:
// nothing here is heard outside this PC.
public sealed class LanTests
{
    static readonly IPAddress Pc = IPAddress.Parse("127.0.0.2");

    // From one address, by a name, with where the browser says the page is from.
    static async Task<HttpStatusCode> Call(string from, WebApplication app, string? host = null, string? origin = null, bool post = false)
    {
        var at = new Uri(app.Urls.First());
        using var http = new HttpClient(new SocketsHttpHandler
        {
            ConnectCallback = async (_, stop) =>
            {
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                socket.Bind(new IPEndPoint(IPAddress.Parse(from), 0));
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Parse(at.Host), at.Port), stop);
                return new NetworkStream(socket, true);
            },
        });
        var ask = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, new Uri(at, post ? "/api/answer/q" : "/for-you"));
        if (post) ask.Content = new StringContent("{\"round\":1,\"answer\":\"pick\"}", System.Text.Encoding.UTF8, "application/json");
        if (host != null) ask.Headers.Host = host.Replace("PORT", at.Port.ToString());
        if (origin != null) ask.Headers.Add("Origin", origin.Replace("PORT", at.Port.ToString()));
        return (await http.SendAsync(ask)).StatusCode;
    }

    static async Task<WebApplication> Serve(TestSite site, int prefix = 29)
    {
        var app = Site.Build(site.Paths, 0, lan: new Lan(Pc, () => [(Pc, prefix)]));
        await app.StartAsync();
        return app;
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ThePhoneReadsAndAnswersAndAStrangerDoesNot()
    {
        await using var site = await TestSite.Sample();
        site.Ask(new { id = "q", question = "Which?", pick = "Red" });
        await using var app = await Serve(site);
        var name = Environment.MachineName;
        Assert.Equal(HttpStatusCode.OK, await Call("127.0.0.5", app));
        Assert.Equal(HttpStatusCode.OK, await Call("127.0.0.5", app, name.ToLowerInvariant() + ":PORT"));
        Assert.Equal(HttpStatusCode.OK, await Call("127.0.0.5", app, name + ".local:PORT"));
        // Another network, another name (a page elsewhere whose name leads here), this PC's own name, another port.
        Assert.Equal(HttpStatusCode.Forbidden, await Call("127.0.0.9", app));
        foreach (var host in new[] { "example.com:PORT", "example.com", "127.0.0.1:PORT", "localhost:PORT", "127.0.0.2:1", "127.0.0.2" })
            Assert.True(await Call("127.0.0.5", app, host) == HttpStatusCode.Forbidden, host);
        // Another site's page open on the phone can't answer.
        foreach (var origin in new[] { "http://example.com", "null", "http://127.0.0.2:1", "https://127.0.0.2:PORT", "http://localhost:PORT" })
            Assert.True(await Call("127.0.0.5", app, origin: origin, post: true) == HttpStatusCode.Forbidden, origin);
        Assert.Equal(HttpStatusCode.Forbidden, await Call("127.0.0.9", app, origin: "http://127.0.0.2:PORT", post: true));
        Assert.True(site.Items.Get("q")!.Waits);
        Assert.Equal(HttpStatusCode.OK, await Call("127.0.0.5", app, origin: "http://127.0.0.2:PORT", post: true));
        Assert.False(site.Items.Get("q")!.Waits);
    }

    // Off, it does not listen there at all.
    [Fact, Trait("Binds", "loopback")]
    public async Task OffItIsHeardOnThisPcOnly()
    {
        await using var site = await TestSite.Sample();
        var port = site.Http.BaseAddress!.Port;
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync(new IPEndPoint(Pc, port)));
    }

    [Fact]
    public async Task TheSwitchIsKeptAndOnlyTheMainCheckoutsAndNeedsTheFirewall()
    {
        await using var site = await TestSite.Start("a");
        var said = new StringWriter();
        Assert.Null(Lan.Of(site.Paths));
        Assert.Equal(1, Lan.Turn(true, site.Paths, 5, said, _ => "The wall is shut."));
        Assert.Contains("The wall is shut.", said.ToString());
        Assert.Null(Lan.Of(site.Paths));
        Assert.Equal(0, Lan.Turn(true, site.Paths, 5, said, _ => null));
        Assert.Equal(IPAddress.Any, Lan.Of(site.Paths)!.Listen);

        site.File("trees/one/.git", $"gitdir: {site.Dir.Replace('\\', '/')}/.git/worktrees/one\n");
        Directory.CreateDirectory(Path.Combine(site.Dir, ".git", "worktrees", "one"));
        var worktree = new SitePaths(Path.Combine(site.Dir, "trees", "one"));
        Assert.Null(Lan.Of(worktree));
        Assert.Equal(1, Lan.Turn(false, worktree, 5, said, _ => null));
        Assert.NotNull(Lan.Of(site.Paths));

        Assert.Equal(0, Lan.Turn(false, site.Paths, 5, said));
        Assert.Equal(0, Lan.Turn(false, site.Paths, 5, said));
        Assert.Null(Lan.Of(site.Paths));

        // On since before 0.8.0: it stays on, and goes off as any.
        File.Delete(site.Paths.Settings);
        site.File("artifacts/design/lan", "");
        Assert.NotNull(Lan.Of(site.Paths));
        Assert.Equal(0, Lan.Turn(false, site.Paths, 5, said));
        Assert.Null(Lan.Of(site.Paths));
    }

    [Theory]
    [InlineData("192.168.20.30", true)]
    [InlineData("10.4.0.1", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("169.254.1.1", false)]
    [InlineData("::1", false)]
    public void OnlyPrivateAddresses(string address, bool itIs) => Assert.Equal(itIs, Lan.IsPrivate(IPAddress.Parse(address)));

    [Theory]
    [InlineData("32100", true)]
    [InlineData("32500, 32100", true)]
    [InlineData("32000-32999", true)]
    [InlineData("*", false)]
    [InlineData(null, false)]
    [InlineData("32500", false)]
    [InlineData("RPC", false)]
    public void AFirewallRulesPorts(string? ports, bool has) => Assert.Equal(has, Lan.Has(ports, 32100));

    [Fact]
    public void ItSaysWhereToOpenIt()
    {
        Assert.StartsWith("On the phone: http://127.0.0.2:5/ (", new Lan(Pc, () => [(Pc, 24)]).Say(5));
        Assert.Contains("no home network", new Lan(Pc, () => []).Say(5));
    }
}
