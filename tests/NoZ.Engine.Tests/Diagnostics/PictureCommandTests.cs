//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What --screenshot and framestrip are asked for (the pictures themselves need a window).
//

using System.Text.Json.Nodes;
using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Tests;

public class PictureCommandTests
{
    private static double[] Times(params string[] args) => [.. ScreenshotArg.Plan(args).Select(p => p.At)];

    [Fact]
    public void EachScreenshotHasItsTime()
    {
        Assert.Empty(Times("--host"));
        Assert.Empty(Times("--screenshot"));                    // no name
        Assert.Equal([5.0], Times("--screenshot", "a.png"));
        Assert.Equal([2.5], Times("--screenshot-after", "2.5", "--screenshot", "a.png"));
        Assert.Equal([3.0, 12.0], Times("--screenshot", "a.png, b.png", "--screenshot-after", "3,12"));
        Assert.Equal([3.0, 5.0, 7.0], Times("--screenshot", "a.png,b.png,c.png", "--screenshot-after", "3"));
        var path = ScreenshotArg.Plan(["--screenshot", "shots/a.png"])[0].Path;
        Assert.Equal(Path.GetFullPath("shots/a.png"), path);
    }

    [Theory]
    [InlineData("framestrip")]
    [InlineData("framestrip dir 10")]
    [InlineData("framestrip dir 0 16")]
    [InlineData("framestrip dir 121 16")]
    [InlineData("framestrip dir ten 16")]
    public void AStripAskedForWrongIsToldHow(string line)
    {
        Assert.True(FrameStrip.TryCommand(line, out var reply));
        Assert.StartsWith("usage: framestrip", reply);
    }

    [Fact]
    public void AnotherCommandIsNotTheStrips()
    {
        Assert.False(FrameStrip.TryCommand("frame a.png", out _));
        Assert.False(FrameStrip.TryCommand("", out _));
    }

    [Fact]
    public void AnArrayTakesANodeAsItIs()
    {
        var array = new JsonArray();
        array.AddNode(new JsonObject { ["a"] = 1 });
        array.AddNode("text");
        array.AddNode(null);
        Assert.Equal("""[{"a":1},"text",null]""", array.ToJsonString());
    }
}
