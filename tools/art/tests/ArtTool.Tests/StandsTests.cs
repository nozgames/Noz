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
        Assert.StartsWith("no limit", Stands.Tell(quiet, bare, [("runner", figure)], new()).Text);
        var (text, failed) = Stands.Tell(quiet, bare, [("runner", figure)], new() { Against = [("crates", crate)], Least = 0.8f, Lost = 25f, Ahead = 1.5f });
        Assert.True(failed);
        Assert.Contains("times the pull of crates", text);
        Assert.Contains("that is louder", text);
        Assert.False(Stands.Tell(Painted(bare, figure, Red), bare, [("runner", figure)], new() { Least = 0.8f, Lost = 25f }).Failed);
    }

    // The picture without the things is for how it stands off its ground, not for what draws the eye.
    [Fact]
    public void WithoutTheBarePictureThePullIsTheSame()
    {
        var (bare, figure) = (Wall(Grey), Figure(300, 40));
        var with = Painted(bare, figure, Red);
        var thing = new StandOutThing { Pixels = figure };
        var (full, half) = (StandOut.Measure(with, bare, thing), StandOut.Measure(with, null, thing));
        Assert.Equal((full.Pull, full.Detail, full.Size), (half.Pull, half.Detail, half.Size));
        Assert.True(float.IsNaN(half.Stand) && float.IsNaN(half.Lost));
        // Its limits judge nothing then, and the answer says so.
        var (text, failed) = Stands.Tell(with, null, [("runner", figure)], new() { Least = 99f });
        Assert.False(failed);
        Assert.StartsWith("no limit", text);
        Assert.Contains("stand and lost: not judged", text);
        Assert.DoesNotContain("NaN", text);
    }

    [Fact]
    public void AThingSeenByLessThanHalfIsLeftOut()
    {
        var (bare, clear, hidden) = (Wall(Grey), Figure(150, 40), Figure(400, 40));
        var seen = hidden.Select((v, i) => v && i / W < 170).ToArray();
        var with = Painted(Painted(bare, clear, Red), seen, (128, 125, 126));
        (string, bool[])[] things = [("clear", clear), ("hidden", seen)];
        var crate = Enumerable.Range(0, W * H).Select(i => i % W is > 500 and < 540 && i / W is > 250 and < 290).ToArray();
        with = Painted(with, crate, (150, 140, 120));
        var ask = new Stands.Ask { Against = [("crates", crate)], Ahead = 1.2f };
        Assert.True(Stands.Tell(with, null, things, ask).Failed);
        ask.Whole = [clear, hidden];
        var (text, failed) = Stands.Tell(with, null, things, ask);
        Assert.False(failed, text);
        Assert.Contains("less than half", text);
    }

    // A frame round the hall: most of it dull, a stretch of it glaring.
    [Fact]
    public void ALoudPartIsNotHiddenByTheMean()
    {
        bool Rim(int i) => i / W is > 300 and < 306;
        var with = Wall(Grey, (x, y) => Rim(y * W + x) ? x % 200 < 70 ? ((byte)250, (byte)220, (byte)20) : ((byte)122, (byte)122, (byte)125) : null);
        var figure = Figure(300, 40);
        with = Painted(with, figure, Red);
        var rim = Enumerable.Range(0, W * H).Select(Rim).ToArray();
        var (pull, _, loud) = StandOut.Draws(with, rim);
        Assert.True(loud > 1.5f * pull, $"{loud} {pull}");
        Assert.Equal(StandOut.Draws(with, rim, part: 1f).Loud, StandOut.Pull(EyePixels.Lab(with, new RectInt(0, 0, W, H)), H / 1080.0).Colour.Where((_, i) => rim[i]).Max());
        var its = StandOut.Measure(with, null, new StandOutThing { Pixels = figure }).Pull;
        var ahead = its / ((pull + loud) / 2);
        Assert.False(Stands.Tell(with, null, [("runner", figure)], new() { Against = [("rim", rim)], Ahead = ahead }).Failed);
        Assert.True(Stands.Tell(with, null, [("runner", figure)], new() { Loudest = [("rim", rim)], Ahead = ahead }).Failed);
    }

    [Fact]
    public void ColourWeighsWhatTheGameSays()
    {
        var (plain, twice) = (EyePixels.Lab(204, 56, 49, colour: 1f), EyePixels.Lab(204, 56, 49));
        Assert.Equal((plain.L, 2 * plain.A, 2 * plain.B), twice);
        var (bare, figure) = (Wall(Grey), Figure(300, 40));
        float Pull(float colour) => StandOut.Measure(Painted(bare, figure, (127, 127, 60)), null, new StandOutThing { Pixels = figure, Colour = colour }).Pull;
        Assert.True(Pull(2f) > 1.6f * Pull(1f));
    }
}
