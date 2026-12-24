//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The engine mixer's spatial voices (SoftwareMixer, SpatialModel): an impulse or noise through a
//  voice placed round the head, measured per ear: the interaural delay and level, front against
//  back, the head shadow, occlusion, ramps without steps, the old pan-only path, no allocation,
//  and the cost of a full mixer (a benchmark: NOZ_BENCH=1). The azimuth
//  table (AzimuthTableIsNearARealHead, printed; NOZ_SPATIAL_REPORT=1 also writes it to
//  %TEMP%/noz_spatial_table.txt) holds the model to a real head's delay and level differences.
//

using System.Diagnostics;
using System.Numerics;
using NoZ.Platform;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Engine.Tests;

// Audio.Muted is one for the process.
[Collection("Alone")]
public class SpatialAudioTests(ITestOutputHelper output)
{
    private const int Rate = SoftwareMixer.SampleRate;

    private static byte[] Pcm16(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var v = (short)Math.Clamp(MathF.Round(samples[i] * 32767f), -32768f, 32767f);
            bytes[i * 2] = (byte)(v & 0xFF);
            bytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        return bytes;
    }

    private static nint Impulse(SoftwareMixer mixer, int length = 4096)
    {
        var s = new float[length];
        s[0] = 1f;
        return mixer.CreateSound(Pcm16(s), Rate, 1, 16);
    }

    private static nint Noise(SoftwareMixer mixer, int length, uint seed = 12345)
    {
        var s = new float[length];
        for (var i = 0; i < length; i++)
        {
            seed = seed * 1664525u + 1013904223u;
            s[i] = ((seed >> 8) / (float)(1 << 24) * 2f - 1f) * 0.25f;
        }
        return mixer.CreateSound(Pcm16(s), Rate, 1, 16);
    }

    private static nint Sine(SoftwareMixer mixer, float hz, float amplitude, int length)
    {
        var s = new float[length];
        for (var i = 0; i < length; i++)
            s[i] = amplitude * MathF.Sin(2f * MathF.PI * hz * i / Rate);
        return mixer.CreateSound(Pcm16(s), Rate, 1, 16);
    }

    private static AudioSpatial At(float azimuthDegrees, float elevationDegrees = 0f, float distance = 1f, float occlusion = 0f)
    {
        var az = azimuthDegrees * MathF.PI / 180f;
        var el = elevationDegrees * MathF.PI / 180f;
        return new AudioSpatial
        {
            Direction = new Vector3(MathF.Sin(az) * MathF.Cos(el), MathF.Sin(el), MathF.Cos(az) * MathF.Cos(el)),
            Distance = distance,
            Occlusion = occlusion,
            Focus = 1f,
        };
    }

    private const float ResponseVolume = 0.25f;

    // The impulse response of one voice at `where`, split into the two ears.
    private static (float[] left, float[] right) Response(AudioSpatial where, SpatialMode mode = SpatialMode.Headphones, int frames = 2048)
    {
        var mixer = new SoftwareMixer { Mode = mode };
        var sound = Impulse(mixer);
        mixer.PlaySpatial(sound, ResponseVolume, 1f, false, where);   // under the soft clip's knee
        var buffer = new float[frames * 2];
        mixer.Mix(buffer);
        var l = new float[frames];
        var r = new float[frames];
        for (var i = 0; i < frames; i++)
        {
            l[i] = buffer[i * 2];
            r[i] = buffer[i * 2 + 1];
        }
        return (l, r);
    }

    private static float Energy(float[] x)
    {
        var e = 0.0;
        foreach (var v in x) e += v * v;
        return (float)e;
    }

    private static float Db(float energyA, float energyB) => 10f * MathF.Log10(energyA / energyB);

    // |H(f)| of a response by a plain DFT at one frequency.
    private static float Magnitude(float[] x, float hz)
    {
        double re = 0, im = 0;
        for (var i = 0; i < x.Length; i++)
        {
            var a = 2 * Math.PI * hz * i / Rate;
            re += x[i] * Math.Cos(a);
            im -= x[i] * Math.Sin(a);
        }
        return (float)Math.Sqrt(re * re + im * im);
    }

    // The lag (samples) of b behind a that best lines them up.
    private static int Lag(float[] a, float[] b, int maxLag = 48)
    {
        var best = 0;
        var bestScore = double.MinValue;
        for (var lag = -maxLag; lag <= maxLag; lag++)
        {
            double s = 0;
            for (var i = 0; i < a.Length; i++)
            {
                var j = i + lag;
                if (j >= 0 && j < b.Length) s += a[i] * b[j];
            }
            if (s > bestScore)
            {
                bestScore = s;
                best = lag;
            }
        }
        return best;
    }

    // ------------------------------------------------------------------ the azimuth table

    private static readonly float[] Bands = [250f, 500f, 1000f, 2000f, 4000f, 8000f];

    // A third of an octave's power round each band's centre (7 points), in dB.
    private static float BandDb(float[] x, float centre)
    {
        var sum = 0.0;
        for (var k = -3; k <= 3; k++)
        {
            var m = Magnitude(x, centre * MathF.Pow(2f, k / 18f));
            sum += m * m;
        }
        return 10f * MathF.Log10((float)(sum / 7) + 1e-30f);
    }

    // The lag (fractional samples) of b behind a: the cross-correlation's peak, refined by a
    // parabola through its neighbours.
    private static float FractionalLag(float[] a, float[] b, int maxLag = 48)
    {
        double Score(int lag)
        {
            double s = 0;
            for (var i = 0; i < a.Length; i++)
            {
                var j = i + lag;
                if (j >= 0 && j < b.Length) s += a[i] * b[j];
            }
            return s;
        }
        var best = Lag(a, b, maxLag);
        double l = Score(best - 1), c = Score(best), r = Score(best + 1);
        var den = l - 2 * c + r;
        return best + (Math.Abs(den) > 1e-20 ? (float)(0.5 * (l - r) / den) : 0f);
    }

    // Reference interaural level differences (dB, the ear facing the source over the far one) on
    // the horizontal plane, rounded: read off Feddersen, Sandel, Teas and Jeffress, "Localization
    // of high-frequency tones", JASA 29 (1957), fig. 2 (real heads, tones), cross-checked against
    // the MIT KEMAR horizontal-plane set (Gardner and Martin, 1994) smoothed over a third of an
    // octave. Rough by nature (heads and pinnae differ by several dB above 4 kHz); the table is a
    // guide, the test only holds the model to it loosely. Reference ITD: Woodworth's spherical
    // head (a = 8.75 cm): 0.13 ms at 15, 0.26 at 30, 0.38 at 45, 0.49 at 60, 0.66 at 90 degrees.
    private static readonly (int az, float[] ild)[] ReferenceIld =
    [
        //        250  500  1k   2k   4k   8k
        (15, [ 0.5f, 1f,  2f,  3f,  4f,  5f ]),
        (30, [ 1f,   2f,  4f,  5f,  7f,  9f ]),
        (45, [ 1.5f, 3f,  5f,  7f,  9f, 12f ]),
        (60, [ 2f,   3.5f, 6f, 8f, 11f, 14f ]),
        (90, [ 2.5f, 4f,  6f,  8f, 11f, 15f ]),
    ];

    private record struct AzimuthRow(int Az, float ItdMs, float[] Ild, float[] LeftDb, float[] RightDb);

    // Each azimuth through the real mixer (an impulse, Headphones): the interaural delay by
    // cross-correlation, the level difference per band (right ear over left) and each ear's band
    // levels against the same ear for a source dead ahead.
    private static AzimuthRow[] MeasureAzimuths(int[] azimuths)
    {
        var (fl, fr) = Response(At(0f));
        var refL = Bands.Select(b => BandDb(fl, b)).ToArray();
        var refR = Bands.Select(b => BandDb(fr, b)).ToArray();
        var rows = new AzimuthRow[azimuths.Length];
        for (var n = 0; n < azimuths.Length; n++)
        {
            var (l, r) = Response(At(azimuths[n]));
            var lag = FractionalLag(r, l);      // > 0: the left ear hears it later
            var ld = Bands.Select(b => BandDb(l, b)).ToArray();
            var rd = Bands.Select(b => BandDb(r, b)).ToArray();
            rows[n] = new AzimuthRow(azimuths[n], lag * 1000f / Rate,
                Bands.Select((_, k) => rd[k] - ld[k]).ToArray(),
                Bands.Select((_, k) => ld[k] - refL[k]).ToArray(),
                Bands.Select((_, k) => rd[k] - refR[k]).ToArray());
        }
        return rows;
    }

    private static readonly int[] TableAzimuths = [0, 15, -15, 30, -30, 45, -45, 60, -60, 90, -90, 120, -120, 150, -150, 180];

    private string PrintTable(AzimuthRow[] rows)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("az     itd ms | ILD R-L dB: 250   500    1k    2k    4k    8k | left ear vs 0 deg: 250  500   1k   2k   4k   8k | right ear vs 0 deg");
        foreach (var row in rows)
        {
            sb.Append($"{row.Az,4} {row.ItdMs,7:F3} |");
            foreach (var v in row.Ild) sb.Append($" {v,5:F1}");
            sb.Append(" |");
            foreach (var v in row.LeftDb) sb.Append($" {v,5:F1}");
            sb.Append(" |");
            foreach (var v in row.RightDb) sb.Append($" {v,5:F1}");
            sb.AppendLine();
        }
        sb.AppendLine("reference ILD (Feddersen et al. 1957 / KEMAR, rounded):");
        foreach (var (az, ild) in ReferenceIld)
            sb.AppendLine($"{az,4} {0.0875f / 343f * (az * MathF.PI / 180f + MathF.Sin(az * MathF.PI / 180f)) * 1000f,7:F3} | {string.Join(" ", ild.Select(v => $"{v,5:F1}"))}");
        output.WriteLine(sb.ToString());
        return sb.ToString();
    }

    // The table the model is tuned by (printed): left and right mirror each other, the delay is
    // Woodworth's, the level difference grows with the angle and stays near the reference ahead
    // of the ear axis (moderate at 30 and 45 degrees: the old model gave ~20 dB at 45, a hard
    // side), and the front/back colour changes steadily from ahead to behind.
    [Fact]
    public void AzimuthTableIsNearARealHead()
    {
        var rows = MeasureAzimuths(TableAzimuths);
        var table = PrintTable(rows);
        if (Environment.GetEnvironmentVariable("NOZ_SPATIAL_REPORT") == "1")
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "noz_spatial_table.txt"), table);
        AzimuthRow Row(int az) => rows.First(r => r.Az == az);

        // Left and right mirror each other.
        foreach (var row in rows.Where(r => r.Az > 0 && r.Az < 180))
        {
            var mirror = Row(-row.Az);
            Assert.Equal(row.ItdMs, -mirror.ItdMs, 3);
            for (var k = 0; k < Bands.Length; k++)
                Assert.Equal(row.Ild[k], -mirror.Ild[k], 1);
        }

        // The delay is Woodworth's sphere; the level differences near a real head's, never the
        // hard side the old model gave at 45 degrees (20 dB at 8 kHz, 4 dB at 250 Hz).
        foreach (var (az, ild) in ReferenceIld)
        {
            var row = Row(az);
            var a = az * MathF.PI / 180f;
            Assert.InRange(row.ItdMs, 0.0875f / 343f * (a + MathF.Sin(a)) * 1000f - 0.03f, 0.0875f / 343f * (a + MathF.Sin(a)) * 1000f + 0.03f);
            for (var k = 0; k < Bands.Length; k++)
                Assert.InRange(row.Ild[k], ild[k] - 3f, ild[k] + 3f);
        }

        // Front to back, the two ears together grow steadily duller above 2 kHz (the presence
        // peak fading, then the rear shelf): no step at the ear axis, dead behind the dullest.
        var previous = new float[Bands.Length];
        var first = new float[Bands.Length];
        var colour = new System.Text.StringBuilder("both ears vs 0 deg (2k 4k 8k):");
        for (var az = 0; az <= 180; az += 15)
        {
            var (l, r) = Response(At(az));
            colour.Append($" {az}:");
            for (var k = 3; k < Bands.Length; k++)
            {
                var both = 10f * MathF.Log10((MathF.Pow(10f, BandDb(l, Bands[k]) / 10f) + MathF.Pow(10f, BandDb(r, Bands[k]) / 10f)) / 2f);
                if (az == 0) first[k] = both;
                colour.Append($" {both - first[k]:F1}");
                if (az > 0) Assert.True(both <= previous[k] + 0.75f, $"{Bands[k]} Hz at {az}: {both:F1} after {previous[k]:F1}");
                previous[k] = both;
            }
        }
        output.WriteLine(colour.ToString());
        var ahead = Row(0);
        var behind = Row(180);
        Assert.True(behind.LeftDb[4] < ahead.LeftDb[4] - 6f);     // 4 kHz
        Assert.True(behind.LeftDb[5] < ahead.LeftDb[5] - 8f);     // 8 kHz
        Assert.InRange(behind.LeftDb[0], -2.5f, 0f);              // the lows nearly alike
    }

    [Fact]
    public void ASoundOnTheRightReachesTheRightEarFirstAndLouder()
    {
        var (l, r) = Response(At(90f));
        var lag = Lag(r, l);
        output.WriteLine($"right: left ear lags {lag} samples ({lag * 1000f / Rate:F2} ms), right louder by {Db(Energy(r), Energy(l)):F1} dB");
        Assert.InRange(lag, 22, 32);                        // ~0.66 ms round the head
        Assert.True(Db(Energy(r), Energy(l)) > 8f);
        // The far ear is dull: its highs fall well below its lows.
        Assert.True(Magnitude(l, 8000f) < 0.5f * Magnitude(l, 300f));
        Assert.True(Magnitude(r, 8000f) >= Magnitude(r, 300f));

        var (l2, r2) = Response(At(-90f));
        Assert.InRange(Lag(l2, r2), 22, 32);
        Assert.True(Db(Energy(l2), Energy(r2)) > 8f);
    }

    [Fact]
    public void AheadAndBehindAreCentredButBehindIsDuller()
    {
        var (fl, fr) = Response(At(0f));
        var (bl, br) = Response(At(180f));
        Assert.Equal(0, Lag(fl, fr));
        Assert.Equal(0, Lag(bl, br));
        Assert.Equal(Energy(fl), Energy(fr), 4);
        Assert.Equal(Energy(bl), Energy(br), 4);

        // Same lows, clearly less above the rear shelf: dead behind never sounds like dead ahead.
        var lowRatio = Magnitude(bl, 200f) / Magnitude(fl, 200f);
        var highRatio = Magnitude(bl, 8000f) / Magnitude(fl, 8000f);
        output.WriteLine($"behind/ahead: 200 Hz {20 * MathF.Log10(lowRatio):F1} dB, 8 kHz {20 * MathF.Log10(highRatio):F1} dB");
        Assert.InRange(lowRatio, 0.75f, 1.01f);
        Assert.True(highRatio < 0.45f);

        // Front-left and back-left: the same side cues, the back one duller.
        var (fll, flr) = Response(At(-45f));
        var (bll, blr) = Response(At(-135f));
        Assert.Equal(Lag(fll, flr), Lag(bll, blr));
        Assert.True(Magnitude(bll, 8000f) < 0.6f * Magnitude(fll, 8000f));
    }

    [Fact]
    public void TheModelIsFlatAheadAndShadowsTheFarSide()
    {
        Assert.Equal(1f, SpatialModel.Shadow(0f), 3);                       // 90 degrees from the ear
        Assert.Equal(SpatialModel.FromDb(SpatialModel.NearBoostDb), SpatialModel.Shadow(1f), 3);  // facing it
        Assert.Equal(SpatialModel.FromDb(-SpatialModel.ShadowDb * (1f - SpatialModel.BrightSpot)), SpatialModel.Shadow(-1f), 3);
        // The far ear's shadow deepens steadily, the deepest short of the far pole (the bright spot).
        for (var c = 0f; c < 0.95f; c += 0.05f)
            Assert.True(SpatialModel.Shadow(-c - 0.05f) < SpatialModel.Shadow(-c));
        SpatialModel.Compute(At(0f), SpatialMode.Headphones, out var ahead);
        Assert.Equal(1f, ahead.ShadowLeft, 3);
        Assert.Equal(1f, ahead.RearHigh, 3);
        Assert.Equal(SpatialModel.FromDb(SpatialModel.PresenceDb) - 1f, ahead.Presence, 3);
        Assert.Equal(ahead.GainLeft, ahead.GainRight, 4);
        SpatialModel.Compute(At(180f), SpatialMode.Headphones, out var behind);
        Assert.Equal(SpatialModel.RearHighGain, behind.RearHigh, 3);
        Assert.True(behind.GainLeft < ahead.GainLeft);
        SpatialModel.Compute(At(90f), SpatialMode.Headphones, out var right);
        Assert.Equal(0f, right.DelayRight, 3);
        Assert.InRange(right.DelayLeft, 27f, 30f);
        // Inside the head: centred.
        SpatialModel.Compute(At(90f) with { Focus = 0f }, SpatialMode.Headphones, out var inside);
        Assert.Equal(inside.GainLeft, inside.GainRight, 4);
        Assert.Equal(0f, inside.DelayLeft);
    }

    [Fact]
    public void OverheadIsCentred()
    {
        var (l, r) = Response(At(0f, 90f));
        Assert.Equal(0, Lag(l, r));
        Assert.Equal(Energy(l), Energy(r), 4);
    }

    [Fact]
    public void LateralCuesGrowSmoothlyWithAzimuth()
    {
        var previousLag = -1;
        var previousDb = -1f;
        for (var az = 0; az <= 90; az += 15)
        {
            var (l, r) = Response(At(az));
            var lag = Lag(r, l);
            var db = Db(Energy(r), Energy(l));
            output.WriteLine($"az {az}: lag {lag}, ild {db:F1} dB");
            Assert.True(lag >= previousLag);
            // The level difference grows to ~75 degrees, then dips a little: the sphere's bright
            // spot on the far ear (Brown and Duda).
            Assert.True(az > 60 ? db >= previousDb - 3f : db >= previousDb - 0.01f);
            previousLag = lag;
            previousDb = db;
        }
    }

    [Fact]
    public void OcclusionAndDistanceMuffle()
    {
        var (cl, _) = Response(At(0f, 0f, 5f));
        var (ol, _) = Response(At(0f, 0f, 5f, occlusion: 1f));
        var (fl, _) = Response(At(0f, 0f, 100f));
        Assert.True(Energy(ol) < 0.5f * Energy(cl));
        Assert.InRange(Magnitude(ol, 4000f) / Magnitude(cl, 4000f), 0.06f, 0.2f);      // duller, not a blanket
        Assert.True(Magnitude(fl, 8000f) < 0.7f * Magnitude(cl, 8000f));      // air absorption: gentle
        Assert.InRange(Magnitude(fl, 200f) / Magnitude(cl, 200f), 0.95f, 1.01f);
    }

    [Fact]
    public void OffIsTheOldBalancePan()
    {
        var (l, r) = Response(At(90f), SpatialMode.Off);
        Assert.Equal(0, Lag(r, l));
        Assert.Equal(ResponseVolume, r.Max(), 3);
        Assert.Equal(ResponseVolume * (1f - SpatialModel.PanOnlyWidth), l.Max(), 3);
        var (fl, fr) = Response(At(0f), SpatialMode.Off);
        var (bl, br) = Response(At(180f), SpatialMode.Off);
        Assert.Equal(Energy(fl), Energy(bl), 4);     // what the old path couldn't tell apart
        Assert.Equal(Energy(fr), Energy(br), 4);
    }

    [Fact]
    public void SpeakersHaveNoDelayButStillSaySide()
    {
        var (l, r) = Response(At(60f), SpatialMode.Speakers);
        Assert.Equal(0, Lag(r, l));
        Assert.True(Db(Energy(r), Energy(l)) > 10f);
        var (l90, r90) = Response(At(90f), SpatialMode.Speakers);
        Assert.True(Energy(l90) < 1e-6f * Energy(r90));        // a hard pan: one speaker
    }

    [Fact]
    public void PlainPanIsEqualPowerWithTheCentreUnchanged()
    {
        Audio.PanGains(0f, out var l, out var r);
        Assert.Equal((1f, 1f), (l, r));
        for (var p = -1f; p <= 1f; p += 0.125f)
        {
            Audio.PanGains(p, out l, out r);
            Assert.Equal(2f, l * l + r * r, 4);
        }
        Audio.PanGains(1f, out l, out r);
        Assert.Equal(0f, l);
        Audio.PanGains(-3f, out l, out r);      // held at the far left
        Assert.Equal(MathF.Sqrt(2f), l, 5);
        Assert.Equal(0f, r);
    }

    // A sine swung from hard left to hard right between two blocks, and its volume cut: every
    // change ramps across the block, so no sample steps further than the sine itself moves.
    [Fact]
    public void ChangesRampWithoutSteps()
    {
        foreach (var spatial in new[] { true, false })
        {
            var mixer = new SoftwareMixer { Mode = SpatialMode.Headphones };
            var sound = Sine(mixer, 200f, 0.5f, Rate);
            var handle = spatial ? mixer.PlaySpatial(sound, 1f, 1f, true, At(-90f)) : mixer.Play(sound, 1f, 1f, true, -1f);
            var buffer = new float[441 * 2];
            var last = (l: 0f, r: 0f);
            var maxStep = 0f;
            for (var block = 0; block < 40; block++)
            {
                if (block == 10) { if (spatial) mixer.SetSpatial(handle, At(90f)); else mixer.SetPan(handle, 1f); }
                if (block == 20) mixer.SetVolume(handle, 0.1f);
                if (block == 30) { if (spatial) mixer.SetSpatial(handle, At(180f, 0f, 60f, 1f)); else mixer.SetPan(handle, 0f); }
                mixer.Mix(buffer);
                for (var i = 0; i < 441; i++)
                {
                    if (block > 0 || i > 0)
                        maxStep = MathF.Max(maxStep, MathF.Max(MathF.Abs(buffer[i * 2] - last.l), MathF.Abs(buffer[i * 2 + 1] - last.r)));
                    last = (buffer[i * 2], buffer[i * 2 + 1]);
                }
            }
            output.WriteLine($"{(spatial ? "spatial" : "pan")}: largest step {maxStep:F4} (the sine's own: {2 * MathF.PI * 200 / Rate * 0.5f * MathF.Sqrt(2):F4})");
            Assert.True(maxStep < 0.03f, $"step {maxStep}");
        }
    }

    [Fact]
    public void MixAllocatesNothing()
    {
        var mixer = new SoftwareMixer();
        var noise = Noise(mixer, Rate);
        var handles = new ulong[48];
        for (var i = 0; i < handles.Length; i++)
            handles[i] = i % 2 == 0 ? mixer.PlaySpatial(noise, 0.2f, 1f, true, At(i * 7.5f)) : mixer.Play(noise, 0.2f, 1f, true, 0.3f);
        var buffer = new float[441 * 2];
        for (var i = 0; i < 20; i++) mixer.Mix(buffer);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var block = 0; block < 200; block++)
        {
            for (var i = 0; i < handles.Length; i += 2)
                mixer.SetSpatial(handles[i], At(block * 3f + i, 0f, 10f, (block % 10) / 10f));
            mixer.Mix(buffer);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void CaptureRecordsTheMixEvenMuted()
    {
        var mixer = new SoftwareMixer();
        var noise = Noise(mixer, Rate);
        mixer.PlaySpatial(noise, 1f, 1f, true, At(30f));
        var capture = new float[1000 * 2];
        mixer.StartCapture(capture);
        var muted = Audio.Muted;
        Audio.Muted = true;
        try
        {
            var buffer = new float[441 * 2];
            for (var i = 0; i < 3; i++) mixer.Mix(buffer);
            Assert.All(buffer, v => Assert.Equal(0f, v));
        }
        finally { Audio.Muted = muted; }
        Assert.True(mixer.CaptureDone);
        Assert.True(Energy(capture) > 1f);
    }

    // 96 spatial voices of noise, every one moving each block, mixed in 10 ms blocks; the same
    // 96 as plain panned voices for comparison.
    [BenchmarkFact]
    public void AFullMixerCostsWellUnderAMillisecondPerBlock()
    {
        const int blocks = 6000;
        var (plainMean, plainMedian, _) = Bench(blocks, spatial: false);
        var (meanUs, medianUs, worstUs) = Bench(blocks, spatial: true);
#if DEBUG
        const string config = "Debug";
        const double budget = 4000;
#else
        const string config = "Release";
        const double budget = 1000;
#endif
        output.WriteLine($"{config}: {SoftwareMixer.MaxSources} spatial voices, 441-frame blocks: median {medianUs:F0} us, mean {meanUs:F0} us, worst {worstUs:F0} us per block ({medianUs / 100:F1}% of a 10 ms block); {SoftwareMixer.MaxSources} plain panned voices: median {plainMedian:F0} us, mean {plainMean:F0} us");
        Assert.True(medianUs < budget, $"median {medianUs:F0} us");
    }

    // The cap is hard: a full mixer refuses a new voice (all a game's voices have to fit
    // under it), and a stopped one's slot is free again.
    [Fact]
    public void EveryVoiceUpToTheCapPlaysAndTheNextIsRefused()
    {
        var mixer = new SoftwareMixer();
        var noise = Noise(mixer, Rate);
        var handles = new ulong[SoftwareMixer.MaxSources];
        for (var i = 0; i < handles.Length; i++)
            Assert.NotEqual(0ul, handles[i] = mixer.PlaySpatial(noise, 0.05f, 1f, true, At(i * 3f, 0f, 5f)));
        Assert.Equal(handles.Length, handles.Distinct().Count());
        Assert.Equal(0ul, mixer.PlaySpatial(noise, 0.05f, 1f, true, At(0f, 0f, 5f)));

        var buffer = new float[441 * 2];
        mixer.Mix(buffer);
        Assert.Equal(SoftwareMixer.MaxSources, mixer.LastVoices);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 20; i++) mixer.Mix(buffer);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.All(buffer, x => Assert.InRange(x, -1f, 1f));

        var last = handles[^1];
        mixer.Stop(last);
        var again = mixer.PlaySpatial(noise, 0.05f, 1f, true, At(0f, 0f, 5f));
        Assert.NotEqual(0ul, again);
        Assert.NotEqual(last, again);
        Assert.False(mixer.IsPlaying(last));
        Assert.True(mixer.IsPlaying(again));
    }

    private static (double mean, double median, double worst) Bench(int blocks, bool spatial)
    {
        var mixer = new SoftwareMixer();
        var noise = Noise(mixer, Rate * 2);
        var handles = new ulong[SoftwareMixer.MaxSources];
        for (var i = 0; i < handles.Length; i++)
            handles[i] = spatial
                ? mixer.PlaySpatial(noise, 0.05f, 0.9f + i * 0.002f, true, At(i * 3.75f, 0f, 5f + i))
                : mixer.Play(noise, 0.05f, 0.9f + i * 0.002f, true, (i % 9 - 4) / 4f);
        var buffer = new float[441 * 2];
        for (var i = 0; i < 200; i++) mixer.Mix(buffer);

        var mixTicks = 0L;
        var worst = 0L;
        var each = new long[blocks];
        for (var block = 0; block < blocks; block++)
        {
            for (var i = 0; i < handles.Length; i++)
                if (spatial) mixer.SetSpatial(handles[i], At(i * 3.75f + block, 0f, 5f + i, (i + block) % 7 == 0 ? 0.6f : 0f));
                else mixer.SetPan(handles[i], MathF.Sin(block * 0.01f + i));
            var t = Stopwatch.GetTimestamp();
            mixer.Mix(buffer);
            t = Stopwatch.GetTimestamp() - t;
            mixTicks += t;
            each[block] = t;
            worst = Math.Max(worst, t);
        }
        Assert.Equal(SoftwareMixer.MaxSources, mixer.LastVoices);
        Array.Sort(each);
        var us = 1e6 / Stopwatch.Frequency;
        return (mixTicks * us / blocks, each[blocks / 2] * us, worst * us);
    }

    // A voice begun part way in: that much shorter, and ramped in, no step at its first sample.
    [Fact]
    public void AVoiceBegunPartWayInIsRampedInAndEndsSooner()
    {
        var pcm = new short[SoftwareMixer.SampleRate / 2];
        Array.Fill(pcm, (short)16000);
        var mixer = new SoftwareMixer();
        var sound = mixer.CreateSound(System.Runtime.InteropServices.MemoryMarshal.AsBytes<short>(pcm), SoftwareMixer.SampleRate, 1, 16);
        var where = new AudioSpatial { Direction = new Vector3(0, 0, 1), Distance = 5f, Focus = 1f };
        Assert.Equal(0ul, mixer.PlaySpatial(sound, 1f, 1f, false, where, 0.6f));      // past its end
        var voice = mixer.PlaySpatial(sound, 1f, 1f, false, where, 0.4f);
        var block = new float[SoftwareMixer.SampleRate / 100 * 2];
        mixer.Mix(block);
        Assert.InRange(MathF.Abs(block[0]), 0f, 0.01f);
        Assert.True(mixer.IsPlaying(voice));
        for (var i = 0; i < 11; i++) mixer.Mix(block);
        Assert.False(mixer.IsPlaying(voice));
    }
}
