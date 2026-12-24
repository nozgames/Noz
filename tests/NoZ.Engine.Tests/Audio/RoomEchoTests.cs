//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The room the spatial voices are heard in (docs/Audio.md "The room"): it answers softly, dies away, and what has no
//  place in the world is not in it. A game's own RoomShape changes how, and a wild one never runs away.
//

using NoZ.Platform;
using Xunit;

namespace NoZ.Engine.Tests;

public sealed class RoomEchoTests
{
    private const int Rate = SoftwareMixer.SampleRate, Block = 441;

    // A burst of noise 50 ms long, and the energy (RMS) of each 100 ms after it began.
    private static float[] Answer(float room, bool spatial, float seconds, RoomShape? shape = null)
    {
        var mixer = new SoftwareMixer { Room = room };
        if (shape != null) mixer.RoomShape = shape;
        var random = new Random(3);
        var pcm = new byte[Rate / 20 * 2];
        for (var i = 0; i < pcm.Length / 2; i++)
            BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)random.Next(-16000, 16000));
        var sound = mixer.CreateSound(pcm, Rate, 1, 16);
        _ = spatial ? mixer.PlaySpatial(sound, 0.5f, 1f, false, new AudioSpatial { Distance = 8f }) : mixer.Play(sound, 0.5f, 1f, false);
        var buffer = new float[Block * 2];
        var tenths = new float[(int)(seconds * 10f)];
        for (var t = 0; t < tenths.Length; t++)
        {
            var sum = 0.0;
            for (var b = 0; b < Rate / 10 / Block; b++)
            {
                mixer.Mix(buffer);
                foreach (var x in buffer)
                    sum += x * x;
            }
            tenths[t] = (float)Math.Sqrt(sum / (Rate / 10 * 2));
        }
        return tenths;
    }

    private static float Db(float a, float b) => 20f * MathF.Log10(a / b);

    [Fact]
    public void ARoomAnswersSoftlyAndDiesAway()
    {
        var room = Answer(0.16f, spatial: true, 4f);
        Assert.InRange(Db(room[2], room[0]), -40f, -18f);
        Assert.InRange(Db(room[10], room[2]), -75f, -45f);     // gone within a second
        Assert.True(Db(room[^1], room[0]) < -90f);
        for (var t = 3; t < room.Length; t++)
            Assert.True(room[t] <= room[t - 1] * 1.05f, $"louder again after {t * 100} ms");
    }

    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.16f, false)]
    public void WithoutARoomOrAPlaceNothingAnswers(float room, bool spatial) =>
        Assert.All(Answer(room, spatial, 1f)[2..], x => Assert.True(x < 1e-9f, $"{x}"));

    [Fact]
    public void AGamesOwnRoomRingsLongerOrShorter()
    {
        var plain = Answer(0.16f, true, 1.5f);
        Assert.Equal(plain, Answer(0.16f, true, 1.5f, new RoomShape()));
        Assert.True(Db(Answer(0.16f, true, 1.5f, new RoomShape { Back = 0.85f })[10], plain[10]) > 20f);
        Assert.True(Db(Answer(0.16f, true, 1.5f, new RoomShape { Back = 0.3f })[7], plain[7]) < -20f);
    }

    [Theory]
    [InlineData(100f)]
    [InlineData(-100f)]
    [InlineData(float.NaN)]
    public void AWildRoomNeverRunsAway(float v)
    {
        var room = Answer(1f, true, 2f, new RoomShape { EchoNear = v, EchoFar = v, Back = v, Damp = v, LowCut = v });
        Assert.All(room, x => Assert.True(x < 1f, $"{x}"));
    }
}
