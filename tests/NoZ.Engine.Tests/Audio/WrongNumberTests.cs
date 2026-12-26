//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Numbers no caller should send the mixer: they are refused or held, no voice reads outside its
//  sound, none keeps its slot for ever and nothing of them stays in the room.
//

using System.Numerics;
using NoZ.Platform;
using Xunit;

namespace NoZ.Engine.Tests;

// (Reads Audio.Muted, which another test sets.)
[Collection("Alone")]
public class WrongNumberTests
{
    private static readonly AudioSpatial Ahead = new() { Direction = Vector3.UnitZ, Distance = 1f, Focus = 1f };

    private static nint Sound(SoftwareMixer mixer, int samples) =>
        mixer.CreateSound(System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(Enumerable.Repeat((short)8000, samples).ToArray()), SoftwareMixer.SampleRate, 1, 16);

    private static float[] Mix(SoftwareMixer mixer, int blocks = 1)
    {
        var block = new float[882 * blocks];
        for (var i = 0; i < blocks; i++) mixer.Mix(block.AsSpan(882 * i, 882));
        return block;
    }

    [Fact]
    public void AVoiceThatIsNoNumberIsRefused()
    {
        var mixer = new SoftwareMixer();
        var sound = Sound(mixer, 4410);
        Assert.Equal(0ul, mixer.Play(sound, float.NaN, 1f, false));
        Assert.Equal(0ul, mixer.Play(sound, 1f, float.NaN, false));
        Assert.Equal(0ul, mixer.PlaySpatial(sound, 1f, 1f, false, Ahead, float.NaN));
        Assert.NotEqual(0ul, mixer.Play(sound, 1f, 1f, false, float.NaN));
        Assert.All(Mix(mixer, 2), x => Assert.True(float.IsFinite(x)));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-3f)]
    public void APitchThatStandsOrRunsBackwardsStillEnds(float pitch)
    {
        var mixer = new SoftwareMixer();
        var voice = mixer.PlaySpatial(Sound(mixer, 4410), 1f, pitch, false, Ahead, -5f);
        Assert.Equal(SoftwareMixer.MinPitch, mixer.GetPitch(voice));
        Assert.All(Mix(mixer, 21), x => Assert.InRange(x, -1f, 1f));
        Assert.False(mixer.IsPlaying(voice));
    }

    [Fact]
    public void ASettingThatIsNoNumberChangesNothing()
    {
        var mixer = new SoftwareMixer { MasterVolume = 0.5f, Room = 0.25f };
        var voice = mixer.Play(Sound(mixer, 4410), 0.7f, 1.5f, true);
        mixer.MasterVolume = mixer.Room = float.NaN;
        mixer.SetVolume(voice, float.NaN);
        mixer.SetPitch(voice, float.NaN);
        Assert.Equal((0.5f, 0.25f, 0.7f, 1.5f), (mixer.MasterVolume, mixer.Room, mixer.GetVolume(voice), mixer.GetPitch(voice)));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void APlaceThatIsNoNumberLeavesNothingBehind(float v)
    {
        var mixer = new SoftwareMixer { Room = 1f };
        var sound = Sound(mixer, 44100);
        var voice = mixer.PlaySpatial(sound, 1f, 1f, true, new AudioSpatial { Direction = new Vector3(v, 0f, 1f), Distance = v, Occlusion = v, Focus = v });
        Assert.All(Mix(mixer, 5), x => Assert.InRange(x, -1f, 1f));
        mixer.SetSpatial(voice, new AudioSpatial { Direction = Vector3.UnitX, Distance = v, Occlusion = v, Focus = v });
        Assert.All(Mix(mixer, 5), x => Assert.InRange(x, -1f, 1f));
        mixer.Stop(voice);
        mixer.PlaySpatial(sound, 1f, 1f, false, Ahead);
        var after = Mix(mixer, 5);
        Assert.All(after, x => Assert.InRange(x, -1f, 1f));
        Assert.Contains(after, x => MathF.Abs(x) > 0.05f);
    }
}
