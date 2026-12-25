//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using Xunit;

namespace NoZ.Tests;

// The caps on the frame rate are the engine's own state, so beside no other test.
[Collection("Alone")]
public class FrameLimiterTests : IDisposable
{
    public void Dispose()
    {
        (FrameLimiter.FrameCap, FrameLimiter.PowerModeFps, FrameLimiter.UnwatchedFps) = (0, 0, 0);
        Graphics.PaceOccluded = true;
        FrameLimiter.Wait();
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 0, 60, 60)]
    [InlineData(144, 0, 60, 60)]        // the player's setting doesn't lift a tool's cap
    [InlineData(30, 0, 60, 30)]
    [InlineData(144, 30, 60, 30)]
    [InlineData(144, 0, 0, 144)]
    public void TheLowestCapHolds(double player, int power, double unwatched, double expected)
    {
        (FrameLimiter.FrameCap, FrameLimiter.PowerModeFps, FrameLimiter.UnwatchedFps) = (player, power, unwatched);
        Assert.Equal(expected, FrameLimiter.TargetFps);
    }

    [Fact]
    public void AFilmIsNotHeldBack()
    {
        (FrameLimiter.UnwatchedFps, Graphics.PaceOccluded) = (60, false);
        Assert.Equal(0, FrameLimiter.TargetFps);
    }

    [Fact]
    public void FramesKeepTheirDistance()
    {
        FrameLimiter.UnwatchedFps = 60;
        FrameLimiter.Wait();
        var began = Stopwatch.GetTimestamp();
        for (var i = 0; i < 12; i++) FrameLimiter.Wait();
        // Never faster than asked; a busy processor may make it slower.
        Assert.True(Stopwatch.GetElapsedTime(began).TotalMilliseconds > 11 * 1000.0 / 60 - 2);
    }
}
