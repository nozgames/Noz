//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Drive.Tests;

// A game on the Mac as the tools see it (MacGame): its address, the ssh command that runs it, and
// DiagClient through a forwarded port, with ssh played by a listener that passes each connection on
// to a FakeGame's pipe, or closes it when there is none yet, as ssh does.
public class MacGameTests
{
    static readonly TimeSpan T = TimeSpan.FromSeconds(5);
    static string NewPipe() => "sample-test-" + Guid.NewGuid().ToString("N")[..12];

    sealed class Forward : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        readonly List<Socket> _swallowed = [];
        public int Refused;
        public int Swallow;     // this many connections taken and never answered, as when the greeting is lost
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public Forward(string pipe, int swallow = 0)
        {
            Swallow = swallow;
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    Socket socket;
                    try { socket = await _listener.AcceptSocketAsync(); }
                    catch { return; }
                    if (Swallow > 0)
                    {
                        Swallow--;
                        _swallowed.Add(socket);
                        continue;
                    }
                    _ = Task.Run(async () =>
                    {
                        await using var here = new NetworkStream(socket, ownsSocket: true);
                        await using var there = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
                        try { await there.ConnectAsync(50); }
                        catch { Interlocked.Increment(ref Refused); return; }
                        await Task.WhenAny(here.CopyToAsync(there), there.CopyToAsync(here));
                    });
                }
            });
        }

        public MacGame Game => new("me@mac", "/Users/me/sample-work/play-x", Port);
        public void Dispose()
        {
            _listener.Stop();
            foreach (var s in _swallowed) s.Dispose();
        }
    }

    // The game's own answer to a request without a command (DiagProtocol.TryParseRequest).
    static JsonObject? Greeting(string cmd) => cmd == "" ? FakeGame.Fail("request needs a string \"cmd\"") : null;

    [Fact]
    public void AnAddressIsReadBackAndAPipesNameIsNotOne()
    {
        var mac = new MacGame("me@192.168.1.9", "/Users/me/sample-work/play-some-task", 61234);
        Assert.Equal(mac, MacGame.Parse(mac.Address));
        Assert.Null(MacGame.Parse("sample-0ffaf8-host"));
        Assert.True(new InstanceRecord { Pipe = mac.Address }.OnMac);
        Assert.False(new InstanceRecord { Pipe = "sample-0ffaf8-host" }.OnMac);
    }

    [Fact]
    public void OnIsMacOrHere()
    {
        Assert.True(MacGame.Wanted("mac"));
        Assert.True(MacGame.Wanted("Mac"));
        Assert.False(MacGame.Wanted("here"));
        Assert.Throws<ToolException>(() => MacGame.Wanted("linux"));
    }

    [Fact]
    public void TheGameIsRunByOneSshThatForwardsItsPipe()
    {
        var root = new GameRoot(TestPaths.Here(@"E:\sample"), "0ffaf8");
        var place = new MacGame.Place("me@mac", "/Users/me/sample-work/play-x", "/Users/me/sample-work/tmp/1a2b3c4d");
        var args = MacGame.SshArgs(place, root, "host", "Debug", 61234, ["--name", "it's me"]);
        var forward = args[args.IndexOf("-L") + 1];
        Assert.Equal("127.0.0.1:61234:/Users/me/sample-work/tmp/1a2b3c4d/CoreFxPipe_sample-0ffaf8-host", forward);
        Assert.Contains("ExitOnForwardFailure=yes", args);
        Assert.Equal("me@mac", args[^2]);
        Assert.Equal("'bash' '/Users/me/sample-work/play-x/tree/src/noz/tools/eng/mac/play-there.sh' '/Users/me/sample-work/play-x' " +
                     "'/Users/me/sample-work/tmp/1a2b3c4d' 'Debug' '--name' 'it'\\''s me'", args[^1]);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ConnectWaitsForTheGameBehindThePortAndKeepsItsWarnings()
    {
        var pipe = NewPipe();
        using var ssh = new Forward(pipe);
        var connecting = DiagClient.ConnectAsync(ssh.Game.Address, T);
        while (Volatile.Read(ref ssh.Refused) == 0) await Task.Delay(10);
        Assert.False(connecting.IsCompleted);

        await using var game = new FakeGame(pipe, (cmd, _) =>
        {
            var answer = Greeting(cmd) ?? FakeGame.Ok(JsonValue.Create(cmd));
            answer["errors"] = cmd == "" ? new JsonArray("[WARN] at start") : cmd == "about" ? new JsonArray("[WARN] since") : null;
            return Task.FromResult<JsonObject?>(answer);
        });
        await using var client = await connecting;
        var about = await client.RequestAsync("about", null, T);
        Assert.Equal("about", about.Result!.GetValue<string>());
        Assert.Equal(["[WARN] at start", "[WARN] since"], about.Errors!.Select(e => e!.GetValue<string>()));
        Assert.Null((await client.RequestAsync("players", null, T)).Errors);
    }

    // One try's greeting never answered: the next try gets through, well inside the time given.
    [Fact, Trait("Binds", "loopback")]
    public async Task ALostGreetingCostsOneTryAndNotAllTheTimeThereIs()
    {
        var pipe = NewPipe();
        await using var game = new FakeGame(pipe, (cmd, _) => Task.FromResult<JsonObject?>(Greeting(cmd) ?? FakeGame.Ok(JsonValue.Create(cmd))));
        using var ssh = new Forward(pipe, swallow: 1);
        await using var client = await DiagClient.ConnectAsync(ssh.Game.Address, T);
        Assert.Equal(0, ssh.Swallow);
        Assert.Equal("about", (await client.RequestAsync("about", null, T)).Result!.GetValue<string>());
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ConnectGivesUpWhenTheGameIsGone()
    {
        using var ssh = new Forward(NewPipe());
        await Assert.ThrowsAsync<ProcessGoneException>(() => DiagClient.ConnectAsync(ssh.Game.Address, T, () => false));
        var late = await Assert.ThrowsAsync<ToolException>(() => DiagClient.ConnectAsync(ssh.Game.Address, TimeSpan.FromMilliseconds(300)));
        Assert.Contains("on the Mac", late.Message);
    }

    [Theory]
    [InlineData("frame", "path", "x.png")]
    [InlineData("burst", "dir", "shots")]
    public void APathThatIsNotAbsoluteIsRefusedBeforeItIsSent(string cmd, string key, string path)
    {
        var mac = new MacGame("me@mac", "/Users/me/sample-work/play-x", 1);
        var e = Assert.Throws<ToolException>(() => mac.Reroute(cmd, new JsonObject { [key] = path }));
        Assert.Contains("must be absolute", e.Message);
        Assert.Null(mac.Reroute(cmd, new JsonObject()));        // the game says what is missing
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task AFramesFileIsWrittenThereAndFetchedToThePathAskedFor()
    {
        var pipe = NewPipe();
        var seen = new List<string>();
        var fetched = new List<(string There, string Here)>();
        await using var game = new FakeGame(pipe, (cmd, args) =>
        {
            if (Greeting(cmd) is { } hello) return Task.FromResult<JsonObject?>(hello);
            var key = cmd == "burst" ? "dir" : "path";
            lock (seen) seen.Add(args![key]!.GetValue<string>());
            return Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { [key] = args![key]!.DeepClone(), ["width"] = args["width"]?.DeepClone() }));
        });
        using var ssh = new Forward(pipe);
        var before = MacGame.Fetch;
        MacGame.Fetch = (_, there, here, _) => { fetched.Add((there, here)); return Task.CompletedTask; };
        try
        {
            await using var client = await DiagClient.ConnectAsync(ssh.Game.Address, T);
            var png = TestPaths.Here(@"E:\shots\a b\x.png");
            var frame = await client.RequestAsync("frame", new JsonObject { ["path"] = png, ["width"] = 640 }, T);
            Assert.Equal(png, frame.Result!["path"]!.GetValue<string>());
            Assert.Equal(640, frame.Result["width"]!.GetValue<int>());
            Assert.StartsWith(ssh.Game.Folder + "/shots/", seen[0]);
            Assert.EndsWith("/x.png", seen[0]);
            Assert.Equal((seen[0][..^"/x.png".Length], Path.GetDirectoryName(png)!), fetched[0]);

            var dir = TestPaths.Here(@"E:\shots\burst");
            var burst = await client.RequestAsync("burst", new JsonObject { ["dir"] = dir }, T);
            Assert.Equal(dir, burst.Result!["dir"]!.GetValue<string>());
            Assert.Equal((seen[1], dir), fetched[1]);
        }
        finally { MacGame.Fetch = before; }
    }
}
