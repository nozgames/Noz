//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Engine.Tests.Profiling;

// What other programs drew on the card meanwhile (FrameProfiler.Share.cs), and that the verdict says so.
public class GpuShareTests
{
    // 100 frames of 6 ms with the card busy for 5.8 of them, by the timestamps.
    private static FrameSummary Bound(float own, float others) =>
        new() { Frames = 100, GpuFrames = 100, FrameMs = 6f, GpuMs = 5.8f, GpuWaitMs = 4f, CpuWorkMs = 1f, GpuOwnMs = own, GpuOthers = others };

    [Theory]
    [InlineData(-1f, -1f, FrameVerdict.GpuBound)]       // not known: as before
    [InlineData(5.8f, 0.02f, FrameVerdict.GpuBound)]    // the desktop draws a little too
    [InlineData(2.9f, 0.5f, FrameVerdict.GpuShared)]
    public void AFrameHeldUpByOthersIsNoWorkOfTheGames(float own, float others, FrameVerdict expected)
    {
        var s = Bound(own, others);
        s.Verdict = FrameProfiler.Judge(in s);
        Assert.Equal(expected, s.Verdict);
        var text = FrameProfiler.VerdictText(in s);
        Assert.Equal(others >= FrameProfiler.SharedFrom, text.Contains("other programs had 50 % of the GPU's work, the game's own is 2.90 ms a frame"));
    }

    // Windows counts up to now only when the card's work changes hands, or once a second: what is reported in between
    // stands still, and a share taken from any two reports was nothing or three times too much.
    [Theory]
    [InlineData(2, 1.9, 0.0, 1008)]         // 500 frames a second, alone: a jump a second
    [InlineData(2, 1.0, 0.4, 7)]            // another program in turn with it
    [InlineData(16, 2.0, 0.1, 16)]          // capped, the card at rest between two frames
    public void TheCountersAreReadWhereTheyAreUpToDate(int frameMs, double own, double others, int everyMs)
    {
        FrameProfiler.ReportNoGpuRunning();
        var known = 0;
        for (var ms = 0; ms < 12000; ms += 50)
        {
            var upTo = ms / everyMs * everyMs;
            var (ran, all) = (upTo / (double)frameMs * own, upTo / (double)frameMs * own / (1 - others));
            FrameProfiler.ReportGpuRunning(5_000_000 + (long)(ran * 10000), 9_000_000 + (long)(all * 10000), 100 + ms / frameMs, ms);
            var (ownMs, share) = FrameProfiler.GpuShare;
            if (ownMs < 0f) continue;
            known++;
            Assert.InRange(ownMs, own * 0.93, own * 1.07);
            Assert.InRange(share, others - 0.02, others + 0.02);
        }
        FrameProfiler.ReportNoGpuRunning();
        Assert.True(known > 150, $"known in {known} of 240 reports");
    }

    [Fact]
    public void TheCardRanNoLongerThanTheTimeThatPassed()
    {
        FrameProfiler.ReportNoGpuRunning();
        FrameProfiler.ReportGpuRunning(0, 0, 100, 0);
        FrameProfiler.ReportGpuRunning(10, 10, 101, 50);
        FrameProfiler.ReportGpuRunning(9_000_010, 12_000_010, 601, 1050);     // 1.2 s of work in one second, 500 frames
        var (own, others) = FrameProfiler.GpuShare;
        FrameProfiler.ReportNoGpuRunning();
        Assert.Equal(1.5f, own, 3);
        Assert.Equal(0.25f, others, 3);
    }

    // A game bound by its processor stays that, whoever draws.
    [Fact]
    public void AGameBoundByItsProcessorStaysSo()
    {
        var s = Bound(1f, 0.5f) with { GpuMs = 2f, GpuWaitMs = 0f, CpuWorkMs = 5.5f };
        Assert.Equal(FrameVerdict.CpuMain, FrameProfiler.Judge(in s));
    }
}
