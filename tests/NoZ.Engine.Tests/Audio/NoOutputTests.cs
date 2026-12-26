//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A system without a sound output: the voices go on by the clock and end, unheard.
//

using System.Diagnostics;
using NoZ.Platform;
using NoZ.Platform.Windows;
using Xunit;

namespace NoZ.Engine.Tests;

// (Reads Audio.Muted, which another test sets.)
[Collection("Alone")]
public class NoOutputTests
{
    private static readonly byte[] Half = new byte[SoftwareMixer.SampleRate];      // half a second, 16 bit

    [Fact]
    public void AVoiceGoesOnByTheTimeThatPasses()
    {
        var mixer = new SoftwareMixer();
        var none = new NoOutput(mixer);
        var voice = mixer.Play(mixer.CreateSound(Half, SoftwareMixer.SampleRate, 1, 16), 1f, 1f, false);
        for (var i = 0; i < 25; i++) none.Pass(0.01);
        Assert.InRange(mixer.GetPlaybackPosition(voice), 0.499f, 0.501f);
        none.Pass(0.3);
        Assert.False(mixer.IsPlaying(voice));
    }

    [Fact]
    public void TheDriverWithoutAnOutputEndsItsVoices()
    {
        if (!OperatingSystem.IsWindows()) return;
        var driver = new WasapiAudioDriver { FindsNone = true };
        driver.Init();
        try
        {
            var voice = driver.Play(driver.CreateSound(Half, SoftwareMixer.SampleRate, 1, 16), 1f, 1f, false);
            Assert.True(driver.IsPlaying(voice));
            var clock = Stopwatch.StartNew();
            while (driver.IsPlaying(voice))
            {
                Assert.True(clock.Elapsed.TotalSeconds < 30);
                Thread.Sleep(10);
            }
            Assert.True(clock.Elapsed.TotalSeconds > 0.3);
        }
        finally { driver.Shutdown(); }
    }
}
