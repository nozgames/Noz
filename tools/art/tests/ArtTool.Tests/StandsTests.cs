//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Art.Tests;

// Whether a thing stands out, on made pictures: a figure before a wall, in the order a person puts them.
public class StandsTests
{
    private const int W = 640, H = 360;
    private static readonly (byte R, byte G, byte B) Grey = (125, 125, 128), Red = (204, 56, 49), Blue = (46, 107, 203);

    private static CapturedFrame Wall((byte R, byte G, byte B) colour, Func<int, int, (byte, byte, byte)?>? drawn = null)
    {
        var pixels = new byte[W * H * 4];
        for (var i = 0; i < W * H; i++) (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]) = drawn?.Invoke(i % W, i / W) ?? colour;
        return new CapturedFrame(W, H, pixels);
    }

    // A head on shoulders on two legs.
    private static bool[] Figure(int x, int high)
    {
        var o = new bool[W * H];
        var wide = high * 2 / 3;
        for (var py = 0; py < high; py++)
            for (var px = 0; px < wide && x + px < W; px++)
            {
                double u = Math.Abs((px + 0.5) / wide - 0.5), v = (py + 0.5) / high;
                o[(160 + py) * W + x + px] = v < 0.25 ? u < 0.18 : v < 0.6 ? u < 0.42 : u is > 0.08 and < 0.34;
            }
        return o;
    }

    private static CapturedFrame Painted(CapturedFrame bare, bool[] figure, (byte R, byte G, byte B) colour)
    {
        var pixels = (byte[])bare.Pixels.Clone();
        for (var i = 0; i < figure.Length; i++) if (figure[i]) (pixels[i * 4], pixels[i * 4 + 1], pixels[i * 4 + 2]) = colour;
        return new CapturedFrame(W, H, pixels);
    }

    private static StandOutNumbers Of((byte R, byte G, byte B) body, CapturedFrame bare, int x = 300, int high = 40, bool[]? ground = null)
    {
        var figure = Figure(x, high);
        return StandOut.Measure(Painted(bare, figure, body), bare, new StandOutThing { Pixels = figure, Ground = ground });
    }

    [Fact]
    public void AColourStandsOffGreyAndNotOffItsOwn()
    {
        foreach (var body in new[] { Red, Blue })
        {
            var (off, own) = (Of(body, Wall(Grey)), Of(body, Wall(((byte)(body.R * 0.93), (byte)(body.G * 0.93), (byte)(body.B * 0.93)))));
            Assert.Null(off.Skipped);
            Assert.True(off.Stand > 2 && off.Lost < 5, $"{off}");
            Assert.True(own.Stand < 0.4 && own.Lost > 90, $"{own}");
        }
    }

    [Fact]
    public void ALoudGroundTakesFromIt_AndOnlyWhatIsGroundCounts()
    {
        var grid = Wall(Grey, (x, y) => x % 20 < 2 || y % 20 < 2 ? (50, 50, 52) : null);
        Assert.True(Of(Red, Wall(Grey)).Stand > 2 * Of(Red, grid).Stand);
        var hall = Wall(Grey, (x, y) => y < 100 && x / 12 % 2 == y / 12 % 2 ? (120, 40, 160) : null);
        var ground = Enumerable.Range(0, W * H).Select(i => i / W >= 150).ToArray();
        Assert.True(Of(Red, hall, ground: ground).Stand > 1.5 * Of(Red, hall).Stand);
    }

    // A green as light as the red is plain to most, and nearly the same to red-green blind eyes.
    [Fact]
    public void RedOnGreenFailsRedGreenBlindEyes()
    {
        var look = Of(Red, Wall((84, 118, 40)));
        Assert.True(look.Stand > 2 * look.StandRedGreen, $"{look}");
    }

    [Fact]
    public void WhatCannotBeJudgedSaysWhy()
    {
        Assert.Contains("edge", Of(Red, Wall(Grey), x: W - 20).Skipped);
        Assert.Contains("small", Of(Red, Wall(Grey), high: 2).Skipped);
        Assert.Contains("not in", StandOut.Measure(Wall(Grey), Wall(Grey), new StandOutThing { Pixels = new bool[W * H] }).Skipped);
        var whole = Figure(300, 60);
        var seen = whole.Select((v, i) => v && i / W < 175).ToArray();
        Assert.Contains("half", StandOut.Measure(Wall(Grey), Wall(Grey), new StandOutThing { Pixels = seen, Whole = whole }).Skipped);
    }

    [Fact]
    public void TheCallHoldsLimitsAndRivals()
    {
        var bare = Wall(Grey, (x, y) => x is > 420 and < 470 && y is > 150 and < 200 ? (250, 220, 20) : null);
        var (figure, crate) = (Figure(200, 40), Enumerable.Range(0, W * H).Select(i => i % W is > 420 and < 470 && i / W is > 150 and < 200).ToArray());
        var quiet = Painted(bare, figure, (140, 125, 120));
        Assert.StartsWith("no limit", Stands.Tell(quiet, bare, [("runner", figure)], [], 0.32f, null, null, null).Text);
        var (text, failed) = Stands.Tell(quiet, bare, [("runner", figure)], [("crates", crate)], 0.32f, 0.8f, 25f, 1.5f);
        Assert.True(failed);
        Assert.Contains("times the pull of crates", text);
        Assert.Contains("that is louder", text);
        Assert.False(Stands.Tell(Painted(bare, figure, Red), bare, [("runner", figure)], [], 0.32f, 0.8f, 25f, null).Failed);
    }
}
