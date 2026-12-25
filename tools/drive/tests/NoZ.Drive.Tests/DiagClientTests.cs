//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;
using Xunit;

namespace NoZ.Drive.Tests;

public class DiagClientTests
{
    static string NewPipe() => "sample-test-" + Guid.NewGuid().ToString("N")[..12];
    static readonly TimeSpan T = TimeSpan.FromSeconds(5);

    [Fact, Trait("Binds", "loopback")]
    public async Task RequestGetsMatchingResponse()
    {
        var pipe = NewPipe();
        await using var game = new FakeGame(pipe, (cmd, args) => Task.FromResult<JsonObject?>(FakeGame.Ok(new JsonObject { ["cmd"] = cmd, ["args"] = args?.DeepClone() })));
        await using var client = await DiagClient.ConnectAsync(pipe, T);
        var resp = await client.RequestAsync("players", new JsonObject { ["x"] = 1 }, T);
        Assert.True(resp.Ok);
        Assert.Equal("players", resp.Result!["cmd"]!.GetValue<string>());
        Assert.Equal(1, resp.Result!["args"]!["x"]!.GetValue<int>());

        var line = JsonNode.Parse(game.Requests.Single())!.AsObject();
        Assert.Equal("players", line["cmd"]!.GetValue<string>());
        Assert.True(line["id"]!.GetValue<int>() > 0);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task OutOfOrderResponsesAreMatchedById()
    {
        var pipe = NewPipe();
        var releaseSlow = new TaskCompletionSource();
        await using var game = new FakeGame(pipe, async (cmd, _) =>
        {
            if (cmd == "slow") await releaseSlow.Task;
            return FakeGame.Ok(JsonValue.Create(cmd));
        });
        await using var client = await DiagClient.ConnectAsync(pipe, T);

        var slow = client.RequestAsync("slow", null, T);
        var fast = client.RequestAsync("fast", null, T);
        var fastResp = await fast;
        Assert.False(slow.IsCompleted);
        Assert.Equal("fast", fastResp.Result!.GetValue<string>());

        releaseSlow.SetResult();
        var slowResp = await slow;
        Assert.Equal("slow", slowResp.Result!.GetValue<string>());
        Assert.NotEqual(slowResp.Id, fastResp.Id);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ErrorsAndNewLogErrorsAreSurfaced()
    {
        var pipe = NewPipe();
        await using var game = new FakeGame(pipe, (cmd, _) => Task.FromResult<JsonObject?>(cmd == "bad"
            ? FakeGame.Fail("unknown command 'bad'")
            : new JsonObject { ["ok"] = true, ["result"] = 1, ["errors"] = new JsonArray("warning: thing", "error: other") }));
        await using var client = await DiagClient.ConnectAsync(pipe, T);

        var bad = await client.RequestAsync("bad", null, T);
        Assert.False(bad.Ok);
        Assert.Equal("unknown command 'bad'", bad.Error);
        Assert.StartsWith("error: unknown command", Driver.FormatResponse(bad));

        var good = await client.RequestAsync("x", null, T);
        Assert.True(good.Ok);
        Assert.Equal(2, good.Errors!.Count);
        var text = Driver.FormatResponse(good);
        Assert.Contains("warning: thing", text);
        Assert.Contains("error: other", text);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task ConnectRetriesUntilThePipeAppears()
    {
        var pipe = NewPipe();
        var connecting = DiagClient.ConnectAsync(pipe, TimeSpan.FromSeconds(10));
        await Task.Delay(700);
        Assert.False(connecting.IsCompleted);
        await using var game = new FakeGame(pipe, (_, _) => Task.FromResult<JsonObject?>(FakeGame.Ok(true)));
        await using var client = await connecting;
        Assert.True((await client.RequestAsync("about", null, T)).Ok);
    }

    [Fact]
    public async Task ConnectTimesOut()
    {
        var ex = await Assert.ThrowsAsync<ToolException>(() => DiagClient.ConnectAsync(NewPipe(), TimeSpan.FromMilliseconds(600)));
        Assert.Contains("Timed out", ex.Message);
    }

    [Fact]
    public async Task ConnectGivesUpWhenTheProcessIsGone()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAsync<ProcessGoneException>(() => DiagClient.ConnectAsync(NewPipe(), TimeSpan.FromSeconds(30), () => false));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task NoAnswerTimesOut()
    {
        var pipe = NewPipe();
        await using var game = new FakeGame(pipe, (_, _) => Task.FromResult<JsonObject?>(null));
        await using var client = await DiagClient.ConnectAsync(pipe, T);
        var ex = await Assert.ThrowsAsync<ToolException>(() => client.RequestAsync("never", null, TimeSpan.FromMilliseconds(300)));
        Assert.Contains("no answer", ex.Message);
    }

    [Fact, Trait("Binds", "loopback")]
    public async Task PipeClosingFailsPendingRequests()
    {
        var pipe = NewPipe();
        var game = new FakeGame(pipe, (_, _) => Task.FromResult<JsonObject?>(null));
        await using var client = await DiagClient.ConnectAsync(pipe, T);
        var pending = client.RequestAsync("quit", null, TimeSpan.FromSeconds(10));
        await Task.Delay(200);
        await game.DisposeAsync();
        var ex = await Assert.ThrowsAsync<ToolException>(() => pending);
        Assert.Contains("closed", ex.Message);
    }

    [Fact]
    public void ParseIgnoresLinesWithoutId()
    {
        Assert.Null(DiagClient.Parse("not json"));
        Assert.Null(DiagClient.Parse("{\"ok\":true}"));
        var r = DiagClient.Parse("{\"id\":7,\"ok\":true,\"result\":{\"a\":1}}")!;
        Assert.Equal(7, r.Id);
        Assert.True(r.Ok);
    }
}
