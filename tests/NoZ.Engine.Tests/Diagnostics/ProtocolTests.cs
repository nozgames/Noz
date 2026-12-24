//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Unit tests for the diagnostics wire protocol, command registry, log ring and PNG writer.
//

using System.Text.Json;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Engine.Tests;

public class ProtocolTests
{
    [Fact]
    public void ParsesRequestWithArgs()
    {
        Assert.True(DiagProtocol.TryParseRequest("{\"id\":7,\"cmd\":\"cmd\",\"args\":{\"forward\":1,\"frames\":60}}",
            out var id, out var cmd, out var args, out var error));
        Assert.Null(error);
        Assert.Equal(7, id);
        Assert.Equal("cmd", cmd);
        Assert.Equal(60, args["frames"]!.GetValue<int>());
    }

    [Fact]
    public void ArgsAreOptional()
    {
        Assert.True(DiagProtocol.TryParseRequest("{\"id\":1,\"cmd\":\"about\"}", out var id, out var cmd, out var args, out _));
        Assert.Equal(1, id);
        Assert.Equal("about", cmd);
        Assert.Empty(args);
    }

    [Theory]
    [InlineData("not json", -1)]
    [InlineData("[1,2]", -1)]
    [InlineData("{\"cmd\":\"about\"}", -1)]
    [InlineData("{\"id\":\"x\",\"cmd\":\"about\"}", -1)]
    [InlineData("{\"id\":3}", 3)]
    [InlineData("{\"id\":4,\"cmd\":\"\"}", 4)]
    [InlineData("{\"id\":5,\"cmd\":\"about\",\"args\":[1]}", 5)]
    public void RejectsBadRequests(string line, int expectedId)
    {
        Assert.False(DiagProtocol.TryParseRequest(line, out var id, out _, out _, out var error));
        Assert.NotNull(error);
        Assert.Equal(expectedId, id);
    }

    [Fact]
    public void OkResponseIsOneLineOfJson()
    {
        var json = DiagProtocol.Ok(9, new JsonObject { ["x"] = 1.5, ["name"] = "a\nb" }, null);
        Assert.DoesNotContain('\n', json);
        var o = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(9, o["id"]!.GetValue<int>());
        Assert.True(o["ok"]!.GetValue<bool>());
        Assert.Equal(1.5, o["result"]!["x"]!.GetValue<double>());
        Assert.Equal("a\nb", o["result"]!["name"]!.GetValue<string>());
        Assert.Null(o["errors"]);
    }

    [Fact]
    public void NullResultIsWritten()
    {
        var o = JsonNode.Parse(DiagProtocol.Ok(2, null, null))!.AsObject();
        Assert.True(o.ContainsKey("result"));
        Assert.Null(o["result"]);
    }

    [Fact]
    public void FailResponseCarriesErrors()
    {
        var json = DiagProtocol.Fail(3, "nope", ["error: boom"]);
        var o = JsonNode.Parse(json)!.AsObject();
        Assert.False(o["ok"]!.GetValue<bool>());
        Assert.Equal("nope", o["error"]!.GetValue<string>());
        Assert.Equal("error: boom", o["errors"]![0]!.GetValue<string>());
    }
}

public class RegistryTests
{
    private static (DiagRequest request, Func<JsonObject?> response) Request(string line)
    {
        Assert.True(DiagProtocol.TryParseRequest(line, out var id, out var cmd, out var args, out _));
        string? json = null;
        var request = new DiagRequest(id, cmd, args, (_, j) => json = j);
        return (request, () => json == null ? null : JsonNode.Parse(json)!.AsObject());
    }

    [Fact]
    public void DispatchesToHandler()
    {
        var registry = new DiagRegistry();
        registry.Add("echo", "echo x", r => r.Reply(new JsonObject { ["x"] = r.GetInt("x", 0) }));
        var (req, response) = Request("{\"id\":1,\"cmd\":\"echo\",\"args\":{\"x\":42}}");
        registry.Dispatch(req);
        Assert.True(req.IsDone);
        Assert.Equal(42, response()!["result"]!["x"]!.GetValue<int>());
    }

    [Fact]
    public void UnknownCommandFails()
    {
        var registry = new DiagRegistry();
        var (req, response) = Request("{\"id\":1,\"cmd\":\"nope\"}");
        registry.Dispatch(req);
        var r = response()!;
        Assert.False(r["ok"]!.GetValue<bool>());
        Assert.Contains("unknown command", r["error"]!.GetValue<string>());
    }

    [Fact]
    public void ArgErrorsAndExceptionsBecomeFailures()
    {
        var registry = new DiagRegistry();
        registry.Add("range", "", r => r.GetFloat("v", 0, -1, 1));
        registry.Add("throws", "", _ => throw new InvalidOperationException("bad state"));

        var (a, ra) = Request("{\"id\":1,\"cmd\":\"range\",\"args\":{\"v\":2}}");
        registry.Dispatch(a);
        Assert.Contains("'v' must be in", ra()!["error"]!.GetValue<string>());

        var (b, rb) = Request("{\"id\":2,\"cmd\":\"range\",\"args\":{\"v\":\"x\"}}");
        registry.Dispatch(b);
        Assert.Contains("must be a number", rb()!["error"]!.GetValue<string>());

        var (c, rc) = Request("{\"id\":3,\"cmd\":\"throws\"}");
        registry.Dispatch(c);
        Assert.Contains("bad state", rc()!["error"]!.GetValue<string>());
    }

    [Fact]
    public void LaterReplyAndOnlyFirstAnswerCounts()
    {
        var registry = new DiagRegistry();
        DiagRequest? kept = null;
        registry.Add("later", "", r => kept = r);
        var count = 0;
        Assert.True(DiagProtocol.TryParseRequest("{\"id\":5,\"cmd\":\"later\"}", out var id, out var cmd, out var args, out _));
        var req = new DiagRequest(id, cmd, args, (_, _) => count++);
        registry.Dispatch(req);
        Assert.False(req.IsDone);
        kept!.Reply(1);
        kept.Fail("too late");
        Assert.Equal(1, count);
    }

    [Fact]
    public void HelpListsCommandsInOrder()
    {
        var registry = new DiagRegistry();
        registry.Add("b", "second", _ => { });
        registry.Add("a", "first", _ => { });
        registry.Add("b", "second again", _ => { });
        var help = registry.Help();
        Assert.Equal(2, help.Count);
        Assert.Equal("b", help[0]!["name"]!.GetValue<string>());
        Assert.Equal("second again", help[0]!["help"]!.GetValue<string>());
        Assert.Equal("a", help[1]!["name"]!.GetValue<string>());
    }
}

[Collection("Alone")]
public class LogTests
{
    [Fact]
    public void QueryPagesAndFilters()
    {
        DiagLog.Clear();
        DiagLog.Add(LogLevel.Info, "one");
        DiagLog.Add(LogLevel.Warning, "two");
        DiagLog.Add(LogLevel.Info, "three");
        DiagLog.Add(LogLevel.Error, "four");

        var all = DiagLog.Query(null, 10, false);
        Assert.Equal(4, all["lines"]!.AsArray().Count);
        Assert.Equal(5, all["next"]!.GetValue<long>());

        var newest = DiagLog.Query(null, 2, false);
        Assert.Equal("three", newest["lines"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("four", newest["lines"]![1]!["text"]!.GetValue<string>());

        var page = DiagLog.Query(2, 2, false);
        Assert.Equal(2, page["lines"]![0]!["seq"]!.GetValue<long>());
        Assert.Equal(4, page["next"]!.GetValue<long>());

        var errors = DiagLog.Query(null, 10, true);
        Assert.Equal(2, errors["lines"]!.AsArray().Count);
        Assert.Equal("warning", errors["lines"]![0]!["level"]!.GetValue<string>());

        var taken = DiagLog.TakeNewErrors();
        Assert.Equal(["warning: two", "error: four"], taken!);
        Assert.Null(DiagLog.TakeNewErrors());
    }

    [Fact]
    public void ErrorsPerResponseAreCapped()
    {
        DiagLog.Clear();
        for (var i = 0; i < DiagLog.MaxErrorsPerResponse + 5; i++)
            DiagLog.Add(LogLevel.Error, $"e{i}");
        var taken = DiagLog.TakeNewErrors()!;
        Assert.Equal(DiagLog.MaxErrorsPerResponse + 1, taken.Count);
        Assert.Contains("5 more", taken[^1]);
    }
}

public class PngTests
{
    [Fact]
    public void EncodesValidPngHeader()
    {
        var rgba = new byte[4 * 3 * 4];
        for (var i = 0; i < rgba.Length; i++) rgba[i] = (byte)(i * 7);
        var png = DiagPng.Encode(rgba, 4, 3);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal("IHDR", System.Text.Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(4, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(3, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        Assert.Equal("IEND", System.Text.Encoding.ASCII.GetString(png, png.Length - 8, 4));
    }

    [Fact]
    public void DownscaleKeepsAspectAndAverages()
    {
        var rgba = new byte[8 * 4 * 4];
        for (var p = 0; p < 8 * 4; p++)
        {
            var v = (byte)((p % 2) * 200);
            rgba[p * 4] = v;
            rgba[p * 4 + 3] = 255;
        }
        var small = DiagPng.Downscale(rgba, 8, 4, 4, out var w, out var h);
        Assert.Equal(4, w);
        Assert.Equal(2, h);
        Assert.Equal(100, small[0]);
        Assert.Same(rgba, DiagPng.Downscale(rgba, 8, 4, 640, out w, out _));
        Assert.Equal(8, w);
    }
}
