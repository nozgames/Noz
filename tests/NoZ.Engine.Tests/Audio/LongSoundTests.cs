//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Long sounds through the engine's mixer: a voice plays at its pitch however far into its sound
//  it is, and across its loop point. A 440 Hz sine goes through SoftwareMixer, is captured and
//  measured a second at a time: its frequency (cents off what the pitch asks for) and everything
//  that isn't the sine (dB under it). The read position was a float once: past 3 s into a sound it
//  had 1/64 of a sample left, past 6 s 1/32, and the pitch was rounded to that (up to 27 cents
//  off past 6 s, a glide in steps), and at 2^24 samples (6 min 20 s) it stood still.
//

using System.Numerics;
using NoZ.Platform;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Engine.Tests;

// (Reads Audio.Muted, which another test sets.)
[Collection("Alone")]
public class LongSoundTests(ITestOutputHelper output)
{
    private const int Rate = SoftwareMixer.SampleRate;
    private const int Block = 441;
    private const double Hz = 440;
    private const int Period = 2205;        // 440 Hz comes round to the same sample every 2205 (22 cycles)

    // A 440 Hz sine, a whole number of cycles long: it loops without a seam.
    private static nint Sine(SoftwareMixer mixer, int periods)
    {
        var pcm = new short[periods * Period];
        for (var i = 0; i < Period; i++)
            pcm[i] = (short)Math.Round(Math.Sin(2 * Math.PI * Hz * i / Rate) * 12000);
        for (var p = 1; p < periods; p++)
            pcm.AsSpan(0, Period).CopyTo(pcm.AsSpan(p * Period));
        return mixer.CreateSound(System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(pcm), Rate, 1, 16);
    }

    private static int Periods(double seconds) => (int)Math.Round(seconds * Rate / Period);

    private static readonly AudioSpatial Ahead = new() { Direction = Vector3.UnitZ, Distance = 1f, Focus = 1f };

    private static ulong Start(SoftwareMixer mixer, nint sound, float pitch, bool loop, bool spatial, float start = 0f) =>
        spatial ? mixer.PlaySpatial(sound, 1f, pitch, loop, Ahead, start) : mixer.Play(sound, 1f, pitch, loop);

    private static void Run(SoftwareMixer mixer, double seconds)
    {
        var block = new float[Block * 2];
        for (var i = (int)Math.Round(seconds * Rate / Block); i > 0; i--)
            mixer.Mix(block);
    }

    private static float[] Record(SoftwareMixer mixer, double seconds)
    {
        var capture = new float[(int)Math.Round(seconds * Rate / Block) * Block * 2];
        mixer.StartCapture(capture);
        Run(mixer, seconds);
        Assert.True(mixer.CaptureDone);
        mixer.StopCapture();
        return capture;
    }

    // The sine in a stretch of the left ear: its frequency by the slope of its phase (a Hann
    // window every 10 ms against the frequency expected, right within 50 Hz of it), in cents off
    // the expected, and what is left when the best sine of that frequency is taken out, in dB under it.
    private static (double cents, double noiseDb) Measure(float[] stereo, double at, double hz, double seconds = 1)
    {
        var from = (int)Math.Round(at * Rate);
        var frames = (int)Math.Round(seconds * Rate);
        double X(int i) => stereo[(from + i) * 2];
        var windows = frames / Block;
        double last = 0, phase = 0, st = 0, sp = 0, stt = 0, stp = 0;
        for (var w = 0; w < windows; w++)
        {
            double re = 0, im = 0;
            for (var i = 0; i < Block; i++)
            {
                var n = w * Block + i;
                var x = X(n) * (0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / Block));
                re += x * Math.Cos(2 * Math.PI * hz * n / Rate);
                im -= x * Math.Sin(2 * Math.PI * hz * n / Rate);
            }
            var p = Math.Atan2(im, re);
            phase = w == 0 ? p : phase + Math.IEEERemainder(p - last, 2 * Math.PI);
            last = p;
            var t = w * (double)Block / Rate;
            st += t;
            sp += phase;
            stt += t * t;
            stp += t * phase;
        }
        var found = hz + (windows * stp - st * sp) / (windows * stt - st * st) / (2 * Math.PI);

        double cc = 0, ss = 0, cs = 0, xc = 0, xs = 0, xx = 0;
        for (var i = 0; i < frames; i++)
        {
            var (s, c) = Math.SinCos(2 * Math.PI * found * i / Rate);
            var x = X(i);
            cc += c * c;
            ss += s * s;
            cs += c * s;
            xc += x * c;
            xs += x * s;
            xx += x * x;
        }
        var d = cc * ss - cs * cs;
        var tone = (xc * xc * ss - 2 * xc * xs * cs + xs * xs * cc) / d;
        return (1200 * Math.Log2(Math.Max(found, 1) / hz), 10 * Math.Log10(Math.Max(xx - tone, 1e-12) / Math.Max(tone, 1e-12)));
    }

    private const double CentsLimit = 0.05;     // a hundredth of what an ear tells apart, and more than the measurement's own error
    private const double NoiseLimit = -70;      // the interpolation's own is about -75 beside pitch 1, the 16-bit sine's -89 at it

    // 62 s of a sound 70 s long, and of a 1 s and a 10 s loop (with a second across a late loop
    // point), panned and placed round the head, at pitch 1 and beside it.
    [Theory]
    [InlineData(70, 1f)]
    [InlineData(70, 1.01f)]
    [InlineData(70, 0.94f)]
    [InlineData(10, 1f)]
    [InlineData(10, 1.01f)]
    [InlineData(10, 0.94f)]
    [InlineData(1, 1f)]
    [InlineData(1, 1.01f)]
    public void ASoundKeepsItsPitchAndStaysCleanHoweverLongItPlays(int soundSeconds, float pitch)
    {
        var failed = new List<string>();
        foreach (var spatial in new[] { false, true })
        {
            var mixer = new SoftwareMixer();
            Assert.NotEqual(0ul, Start(mixer, Sine(mixer, Periods(soundSeconds)), pitch, soundSeconds < 62, spatial));
            var mix = Record(mixer, 62);
            var hz = Hz * pitch;
            // The second across the last loop point with half a second left after it.
            var across = Math.Floor(61 * pitch / soundSeconds) * soundSeconds / pitch - 0.5;
            foreach (var at in soundSeconds < 62 ? new[] { 0.1, 2, 4, 8, across, 60.9 } : new[] { 0.1, 2, 4, 8, 30, 60.9 })
            {
                var (cents, noise) = Measure(mix, at, hz);
                var line = $"{(spatial ? "spatial" : "plain  ")} {soundSeconds,2} s sound, pitch {pitch:F2}, at {at,5:F2} s: {cents,8:F3} cents, noise {noise,6:F1} dB";
                output.WriteLine(line);
                if (Math.Abs(cents) > CentsLimit || noise > NoiseLimit)
                    failed.Add(line);
            }
        }
        Assert.True(failed.Count == 0, string.Join("\n", failed));
    }

    // A pitch rising slowly (a charge, a fuse) rises as it is set all through the
    // sound, not in steps of what the position can hold.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlowGlideFarIntoASoundHasNoSteps(bool spatial)
    {
        var mixer = new SoftwareMixer();
        var voice = Start(mixer, Sine(mixer, Periods(20)), 1f, false, spatial);
        Run(mixer, 7);
        var worst = 0.0;
        for (var step = 1; step <= 40; step++)
        {
            var pitch = 1f + step * 0.001f;
            mixer.SetPitch(voice, pitch);
            var (cents, _) = Measure(Record(mixer, 0.2), 0, Hz * pitch, 0.2);
            worst = Math.Max(worst, Math.Abs(cents));
        }
        output.WriteLine($"{(spatial ? "spatial" : "plain")}: at most {worst:F3} cents off the pitch set");
        Assert.True(worst < 0.5, $"{worst:F2} cents off");
    }

    // 2^24 samples, 6 min 20 s: where a float can't count single samples any more. A voice begun
    // just before it, and a music track played all the way there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASoundPlaysOnPastSixMinutes(bool music)
    {
        var mixer = new SoftwareMixer();
        var sound = Sine(mixer, Periods(383));
        if (music)
        {
            mixer.PlayMusic(sound);
            Run(mixer, 379);
        }
        else
            Start(mixer, sound, 1f, false, true, 379f);
        var mix = Record(mixer, 3);
        foreach (var at in new[] { 0.1, 1.8 })
        {
            var (cents, noise) = Measure(mix, at, Hz);
            output.WriteLine($"{(music ? "music" : "voice")} at {379 + at:F1} s: {cents:F3} cents, noise {noise:F1} dB");
            Assert.InRange(cents, -CentsLimit, CentsLimit);
            Assert.InRange(noise, -200, NoiseLimit);
        }
    }
}
