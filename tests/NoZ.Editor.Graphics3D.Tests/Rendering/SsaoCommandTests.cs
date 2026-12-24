//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// `ssao ...` (SsaoDiag): switched the game's own way, tuned, and back to how the game has it.
public class SsaoCommandTests
{
    private static void GamesOwn(bool on)
    {
        Ssao3D.Enabled = on;
        if (on) Ssao3D.Radius = 0.7f;
    }

    private static string Say(string line)
    {
        Assert.True(SsaoDiag.TryCommand(line, out var reply));
        return reply;
    }

    [Fact]
    public void ItIsSwitchedAndTunedAndSetBack()
    {
        SsaoDiag.Init(GamesOwn, static () => true);
        try
        {
            Assert.StartsWith("ssao on: radius 0.7 m", Say("ssao 1"));
            Assert.Contains("strength 2.5", Say("ssao strength 2.5"));
            Assert.Contains("fade 3..9 m", Say("ssao fade 3 9"));
            Say("ssao characters 1");
            Assert.Contains("characters 1, debug depth", Say("ssao debug depth"));
            Assert.Contains($"samples {Ssao3D.MaxSamples}", Say("ssao samples 999"));
            var reset = Say("ssao reset");
            Assert.StartsWith("ssao on: radius 0.7 m, strength 1,", reset);
            Assert.Contains("characters 0, debug 0", reset);
            Assert.StartsWith("ssao off", Say("ssao"));
            Assert.StartsWith("usage: ssao", Say("ssao radius"));
            Assert.StartsWith("usage: ssao", Say("ssao width 3"));
            Assert.False(SsaoDiag.TryCommand("ssaos 1", out _));
        }
        finally
        {
            Ssao3D.Enabled = false;
            Ssao3D.ResetSettings();
        }
    }
}
