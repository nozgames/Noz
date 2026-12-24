//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MomentPicturesTests
{
    private const int W = 150, H = 9;       // no whole number of the runs that are passed over at once

    private static CapturedFrame Frame(params (int X, int Y, byte V)[] dots)
    {
        var pixels = new byte[W * H * 4];
        foreach (var (x, y, v) in dots) pixels.AsSpan((y * W + x) * 4, 3).Fill(v);
        return new CapturedFrame(W, H, pixels);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(63, 4)]
    [InlineData(64, 4)]
    [InlineData(127, 8)]
    [InlineData(149, 8)]
    public void Measure_SeesOnePixelWhereverItIs(int x, int y)
    {
        var n = MomentPictures.Measure(Frame((x, y, 255)), Frame(), Frame((x, y, 100), ((x + 70) % W, y, 100)));
        Assert.Equal(1f / (W * H), n.Seen);
        Assert.Equal(2f / (W * H), n.Owner);
        Assert.Equal(0.5f, n.Covers);
        Assert.Equal(new RectInt(x, y, 1, 1), n.Box);
        Assert.Equal(0f, MomentPictures.Measure(Frame((x, y, 20)), Frame(), null).Seen);      // noise
    }

    [Fact]
    public void Over_AFlickerIsNotSeen_AndAStepLastsUntilTheNext()
    {
        static (float, MomentNumbers) At(float at, float seen) => (at, new MomentNumbers(seen, 0f, 0f, 0f, 0f, default));
        var c = MomentPictures.Over([At(0f, 0.1f), At(0.1f, 0.08f), At(0.3f, 0.02f), At(0.5f, 0.00001f)], 0.1f);
        Assert.Equal(0.3f, c.Stands, 5);
        Assert.Equal(0.3f, c.SeenUntil, 5);
        Assert.Equal(0.01f + 0.016f + 0.004f, c.Sum, 4);
    }
}
