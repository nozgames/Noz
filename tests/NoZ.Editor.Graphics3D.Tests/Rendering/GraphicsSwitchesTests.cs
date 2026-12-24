//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The words of the player's graphics switches (GraphicsSwitches.cs): read back as written, a bad
//  one refused, a render scale put on its step.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class GraphicsSwitchesTests
{
    [Fact]
    public void EveryNameReadsBack()
    {
        foreach (var q in Enum.GetValues<ShadowQuality>())
        {
            Assert.True(GraphicsSwitches.TryParseShadows(GraphicsSwitches.ShadowName(q).ToUpperInvariant(), out var read));
            Assert.Equal(q, read);
        }
        foreach (var m in Enum.GetValues<FrameCapMode>())
        {
            Assert.True(GraphicsSwitches.TryParseFrameCap(GraphicsSwitches.FrameCapName(m).ToUpperInvariant(), out var read));
            Assert.Equal(m, read);
        }
        Assert.False(GraphicsSwitches.TryParseShadows("ultra", out _));
        Assert.False(GraphicsSwitches.TryParseFrameCap("75", out _));
    }

    [Theory]
    [InlineData("off", true, 1)]
    [InlineData("1", true, 1)]
    [InlineData("2x", true, 2)]
    [InlineData("4", true, 4)]
    [InlineData("8X", true, 8)]
    [InlineData("16", false, 0)]
    [InlineData("high", false, 0)]
    public void MsaaParses(string text, bool ok, int samples)
    {
        Assert.Equal(ok, GraphicsSwitches.TryParseMsaa(text, out var s));
        if (ok) Assert.Equal(samples, s);
    }

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0.1f, 0.5f)]
    [InlineData(83f, 0.85f)]        // a percentage, to the 5 % step
    [InlineData(0.77f, 0.75f)]
    [InlineData(250f, 1f)]
    public void ARenderScaleIsPutOnItsStep(float given, float scale) =>
        Assert.Equal(scale, GraphicsSwitches.CleanRenderScale(given), 3);
}
