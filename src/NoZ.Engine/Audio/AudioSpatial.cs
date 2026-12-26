//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Spatial voices: where a sound is relative to the listener's head (AudioSpatial), and the
//  model that turns that into what each ear hears (SpatialModel.Compute: SpatialEars, the
//  targets SoftwareMixer ramps a voice's filters to over each block). docs/Audio.md.
//
//  A spherical head (Brown and Duda's structural model, without the pinna echoes), tuned to the
//  level differences a real head gives (Feddersen et al. 1957, KEMAR): moderate ahead of the ear
//  axis (about 9 dB at 4 kHz at 45 degrees), so a sound ahead-right reads ahead-right and not
//  hard right.
//  - Interaural time difference: Woodworth's path round a sphere of HeadRadius to each ear,
//    a fractional delay per ear (up to ~0.66 ms on the far ear), times ItdScale.
//  - Head shadow: Brown and Duda's one-pole, one-zero shelf per ear. Flat at low frequencies,
//    above ~1 kHz brighter at the ear facing the sound (up to NearBoostDb) and duller at the far
//    one (down to ShadowDb, less at 90 degrees: the sphere's bright spot), both growing with the
//    cosine to the ear's axis.
//  - Interaural level difference: a small constant-power broadband split by the source's side
//    (LevelDepthHeadphones), the 1-3 dB a head gives at low frequencies.
//  - Front and back, graded by the front/back cosine: ahead a presence peak round 3.5 kHz
//    (Blauert's frontal band, PresenceDb), fading out toward the ear axis; from a little ahead
//    of the ear axis (RearStart) to behind a high shelf above RearShelfHz deepening to RearDb
//    and a little quieter overall, so dead behind never reads as dead ahead (the sphere alone
//    is front/back symmetric) and an ahead source is never coloured like a lateral one.
//  - Air absorption: a one-pole low-pass falling with distance (AirDistance), about real air's,
//    so a far sound is a little duller as well as quieter; never as dull as one behind or
//    blocked. Occlusion: quieter and a steeper low-pass, by how blocked the caller found the
//    path (0..1).
//
//  The tuning knobs are static fields (live in a listening session: the game's `spatial set`),
//  read by Compute every block; Defaults() puts them back.
//
//  Off is the old pan-only path (a balance pan from the side alone, nothing filtered), kept for
//  A/B. Speakers keeps the level and front/back cues and drops what only works on headphones
//  (the delay, most of the head shadow).
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ;

public enum SpatialMode : byte
{
    Off,            // pan only, by the side (the old path): for comparison
    Headphones,     // the full head model (the default: the common case for a shooter)
    Speakers,       // no interaural delay, a light head shadow, a full pan law
}

// A voice's place relative to the listener's head. Direction is in listener space: X right,
// Y up, Z ahead (normalized by the model; zero = centred). Focus fades the direction cues in
// near the head (0 = inside the head: centred, 1 = a point source), so a sound at the
// listener's feet doesn't jump from ear to ear.
public struct AudioSpatial
{
    public Vector3 Direction;
    public float Distance;      // metres: air absorption
    public float Occlusion;     // 0 clear .. 1 solid geometry between it and the listener
    public float Focus;

    // From world positions: the listener's eye and its right / up / forward axes.
    public static AudioSpatial FromWorld(in Vector3 listener, in Vector3 right, in Vector3 up, in Vector3 forward, in Vector3 source,
        float nearDistance = 1f, float occlusion = 0f)
    {
        var d = source - listener;
        var length = d.Length();
        if (length < 1e-4f)
            return new AudioSpatial { Direction = default, Distance = 0f, Occlusion = occlusion, Focus = 0f };
        var inv = 1f / length;
        return new AudioSpatial
        {
            Direction = new Vector3(Vector3.Dot(d, right) * inv, Vector3.Dot(d, up) * inv, Vector3.Dot(d, forward) * inv),
            Distance = length,
            Occlusion = Math.Clamp(occlusion, 0f, 1f),
            Focus = nearDistance > 0f ? Math.Clamp(length / nearDistance, 0f, 1f) : 1f,
        };
    }

    // Degrees: 0 ahead, 90 right, -90 left, +-180 behind.
    public readonly float Azimuth => Direction.LengthSquared() < 1e-8f ? 0f : MathF.Atan2(Direction.X, Direction.Z) * (180f / MathF.PI);

    // Degrees: 90 overhead, -90 below.
    public readonly float Elevation
    {
        get
        {
            var l = Direction.Length();
            return l < 1e-4f ? 0f : MathF.Asin(Math.Clamp(Direction.Y / l, -1f, 1f)) * (180f / MathF.PI);
        }
    }
}

// What each ear gets: the targets a voice's filters ramp to over a block.
public struct SpatialEars
{
    public float GainLeft;          // broadband, before the voice's own volume
    public float GainRight;
    public float DelayLeft;         // samples at SoftwareMixer.SampleRate
    public float DelayRight;
    public float ShadowLeft;        // head-shadow shelf above ~1 kHz: >1 brighter, 1 flat, <1 duller
    public float ShadowRight;
    public float RearHigh;          // high shelf above RearShelfHz: 1 ahead .. -RearDb dead behind
    public float Presence;          // the presence peak's added band: 0 flat .. PresenceDb dead ahead (linear, 10^(dB/20) - 1)
    public float AirCutoff;         // Hz
    public float OcclusionCutoff;   // Hz
    public bool Filtered;           // false: plain gains only (Off; the voice skips the filters)
}

public static class SpatialModel
{
    public const float SpeedOfSound = 343f;
    public const float HeadRadius = 0.0875f;

    // ---- the knobs (live: a listening session sets them; Defaults() puts them back)

    // Head shadow, the shelf above ~1 kHz at each ear (Brown and Duda's alpha), both growing
    // with the cosine to that ear's axis: the ear facing the sound up to +NearBoostDb, the far
    // ear down to -ShadowDb, of which the bright spot (behind the sphere, opposite the source)
    // gives back BrightSpot at 90 degrees.
    public const float DefaultNearBoostDb = 3.5f;
    public const float DefaultShadowDb = 11f;
    public const float DefaultBrightSpot = 0.12f;
    public static float NearBoostDb = DefaultNearBoostDb;
    public static float ShadowDb = DefaultShadowDb;
    public static float BrightSpot = DefaultBrightSpot;

    // Broadband level split by side: 0 none .. 1 the far ear silent at 90 degrees. Headphones:
    // the 2 dB a head gives at low frequencies at 90 degrees (the shadow does the highs).
    public const float DefaultLevelDepthHeadphones = 0.25f;
    public static float LevelDepthHeadphones = DefaultLevelDepthHeadphones;
    public const float LevelDepthSpeakers = 1f;            // a constant-power pan
    public const float SpeakerShadow = 0.3f;               // share of the head shadow kept on speakers

    // The interaural delay: 1 = Woodworth's sphere.
    public const float DefaultItdScale = 1f;
    public const float MaxItdScale = 1.05f;                 // the mixer's delay line holds 30 samples
    public static float ItdScale = DefaultItdScale;

    // Front: a presence peak (a band added round PresenceHz, Blauert's frontal band) of
    // PresenceDb dead ahead, by the front/back cosine, none from the ear axis back.
    public const float PresenceHz = 3500f;
    public const float PresenceQ = 1f;
    public const float DefaultPresenceDb = 3f;
    public static float PresenceDb = DefaultPresenceDb;

    // Behind: the pinna's dulling, a high shelf above RearShelfHz down to -RearDb dead behind and
    // RearGainDb broadband, starting where the front/back cosine falls below RearStart (0.3:
    // 73 degrees, a little ahead of the ear axis; 90 degrees gets -1.5 dB of it, 135 -7 dB).
    public const float RearShelfHz = 2500f;
    public const float DefaultRearDb = 10.5f;
    public const float DefaultRearGainDb = 1.4f;
    public const float DefaultRearStart = 0.3f;
    public static float RearDb = DefaultRearDb;
    public static float RearGainDb = DefaultRearGainDb;
    public static float RearStart = DefaultRearStart;

    public static void Defaults()
    {
        NearBoostDb = DefaultNearBoostDb;
        ShadowDb = DefaultShadowDb;
        BrightSpot = DefaultBrightSpot;
        LevelDepthHeadphones = DefaultLevelDepthHeadphones;
        ItdScale = DefaultItdScale;
        PresenceDb = DefaultPresenceDb;
        RearDb = DefaultRearDb;
        RearGainDb = DefaultRearGainDb;
        RearStart = DefaultRearStart;
        AirDistance = DefaultAirDistance;
        OccludedGain = DefaultOccludedGain;
        OccludedCutoff = DefaultOccludedCutoff;
    }

    // Air: the cutoff has halved at AirDistance metres (20 kHz at the head; with 16: 12.3 kHz at
    // 10 m, 8.9 at 20) and stops at AirFloor. About real air (3 dB at 10 kHz over 20 m). It was 4
    // until 2026-12-23, ten times real air, and took the edge off a shot from a few metres on. Mild enough that one 25 m ahead keeps more top end than the
    // same one 3 m behind (RearDb), and nothing like an occluded one.
    public const float OpenCutoff = 20000f;
    public const float AirFloor = 2500f;
    public const float DefaultAirDistance = 16f;
    public static float AirDistance = DefaultAirDistance;

    // Occlusion: fully blocked is OccludedGain and a 12 dB/octave low-pass at OccludedCutoff. The defaults
    // (-3 dB, 1800 Hz) say there is a wall and lays no
    // blanket over the sound (-6 dB and 800 Hz until 2026-12-23).
    public const float DefaultOccludedGain = 0.7f;
    public const float DefaultOccludedCutoff = 1800f;
    public static float OccludedGain = DefaultOccludedGain;
    public static float OccludedCutoff = DefaultOccludedCutoff;

    // Off: the old balance pan's width (never fully one ear).
    public const float PanOnlyWidth = 0.75f;

    private const float DbToLn = 0.115129255f;      // ln(10) / 20

    public static float FromDb(float db) => MathF.Exp(db * DbToLn);

    // The high shelf's gain dead behind (-RearDb).
    public static float RearHighGain => FromDb(-RearDb);

    // 0 ahead (and anywhere the front/back cosine is at least RearStart) .. 1 dead behind.
    public static float RearWeight(float frontBack)
    {
        var start = Math.Clamp(RearStart, -0.99f, 0.99f);
        return Math.Clamp((start - frontBack) / (start + 1f), 0f, 1f);
    }

    public static void Compute(in AudioSpatial s, SpatialMode mode, out SpatialEars ears)
    {
        var dir = s.Direction;
        var length = dir.Length();
        // What is not a number counts as nothing (Math.Clamp and MathF.Max let NaN through): a delay
        // made from one would have the mixer read outside its line.
        var placed = length > 1e-6f && length < float.PositiveInfinity;
        dir = placed ? dir / length : default;
        var focus = placed ? Unit(s.Focus) : 0f;

        ears = default;
        ears.ShadowLeft = 1f;
        ears.ShadowRight = 1f;
        ears.RearHigh = 1f;
        ears.AirCutoff = OpenCutoff;
        ears.OcclusionCutoff = OpenCutoff;

        if (mode == SpatialMode.Off)
        {
            var pan = Math.Clamp(dir.X * focus * PanOnlyWidth, -1f, 1f);
            ears.GainLeft = pan > 0f ? 1f - pan : 1f;
            ears.GainRight = pan < 0f ? 1f + pan : 1f;
            return;
        }

        ears.Filtered = true;
        var side = dir.X * focus;           // -1 left .. 1 right
        // Front/back, faded in with the rest of the direction (a sound inside the head is flat).
        var back = RearWeight(dir.Z) * focus;
        var front = MathF.Max(0f, dir.Z) * focus;

        var depth = mode == SpatialMode.Speakers ? LevelDepthSpeakers : Math.Clamp(LevelDepthHeadphones, 0f, 1f);
        var gain = 1f + (FromDb(-RearGainDb) - 1f) * back;
        var occlusion = Unit(s.Occlusion);
        gain *= 1f + (OccludedGain - 1f) * occlusion;
        ears.GainLeft = gain * MathF.Sqrt(MathF.Max(0f, 1f - depth * side));
        ears.GainRight = gain * MathF.Sqrt(MathF.Max(0f, 1f + depth * side));

        // Each ear's angle to the source: the right ear's axis is +X, the left's -X.
        var shadowScale = mode == SpatialMode.Speakers ? SpeakerShadow * focus : focus;
        ears.ShadowLeft = 1f + (Shadow(-dir.X) - 1f) * shadowScale;
        ears.ShadowRight = 1f + (Shadow(dir.X) - 1f) * shadowScale;

        if (mode == SpatialMode.Headphones)
        {
            var left = Woodworth(-dir.X);
            var right = Woodworth(dir.X);
            var min = MathF.Min(left, right);
            var scale = Math.Clamp(ItdScale, 0f, MaxItdScale) * focus * SoftwareMixer.SampleRate;
            ears.DelayLeft = (left - min) * scale;
            ears.DelayRight = (right - min) * scale;
        }

        ears.RearHigh = 1f + (RearHighGain - 1f) * back;
        ears.Presence = (FromDb(PresenceDb * front) - 1f);
        ears.AirCutoff = MathF.Max(AirFloor, OpenCutoff / (1f + (s.Distance > 0f ? s.Distance : 0f) / MathF.Max(0.1f, AirDistance)));
        ears.OcclusionCutoff = MathF.Exp(MathF.Log(OpenCutoff) + (MathF.Log(OccludedCutoff) - MathF.Log(OpenCutoff)) * occlusion);
    }

    private static float Unit(float value) => value > 0f ? MathF.Min(value, 1f) : 0f;

    // Seconds from the head's centre to the ear whose axis has this cosine with the source
    // (Woodworth: straight to the near side, round the sphere to the far side).
    public static float Woodworth(float cosine)
    {
        var theta = MathF.Acos(Math.Clamp(cosine, -1f, 1f));
        const float r = HeadRadius / SpeedOfSound;
        return theta < MathF.PI / 2f ? r * (1f - cosine) : r * (1f + theta - MathF.PI / 2f);
    }

    // The head-shadow shelf's alpha for the ear whose axis has this cosine with the source: flat
    // (1) for a source ahead or behind (90 degrees from both ears), rising with the cosine to
    // +NearBoostDb on the side facing it, falling on the far side to -ShadowDb times (u - BrightSpot
    // u^4), u the cosine's size: about -2.8 dB at 15 degrees, -5.4 at 30, -7.4 at 45, -8.8 at 60,
    // -9.7 at 90 (the sphere's bright spot).
    public static float Shadow(float cosine)
    {
        var c = Math.Clamp(cosine, -1f, 1f);
        if (c >= 0f)
            return 1f + (FromDb(NearBoostDb) - 1f) * c;
        var u = -c;
        var u2 = u * u;
        return FromDb(-ShadowDb * (u - BrightSpot * u2 * u2));
    }

    // The presence band-pass (RBJ's constant 0 dB peak band-pass, b1 = 0, b2 = -b0):
    // y = b0 (x - x2) - a1 y1 - a2 y2; the mixer adds Presence times it to the line.
    public static void PresenceBandPass(out float b0, out float a1, out float a2)
    {
        var w0 = 2.0 * Math.PI * PresenceHz / SoftwareMixer.SampleRate;
        var alpha = Math.Sin(w0) / (2.0 * PresenceQ);
        var a0 = 1.0 + alpha;
        b0 = (float)(alpha / a0);
        a1 = (float)(-2.0 * Math.Cos(w0) / a0);
        a2 = (float)((1.0 - alpha) / a0);
    }

    // The head-shadow shelf as a first-order filter (bilinear transform of Brown and Duda's
    // (1 + j alpha w / 2w0) / (1 + j w / 2w0), w0 = c / a): y = b0 x + b1 x1 - A1 y1 with
    // b0 = P + Q alpha, b1 = P - Q alpha. The pole doesn't depend on alpha, so alpha alone can
    // ramp. Flat (1) at DC, alpha at Nyquist.
    public const float ShadowW0 = SpeedOfSound / HeadRadius;
    public const float ShadowA1 = (2f * ShadowW0 - 2f * SoftwareMixer.SampleRate) / (2f * ShadowW0 + 2f * SoftwareMixer.SampleRate);
    public const float ShadowP = 2f * ShadowW0 / (2f * ShadowW0 + 2f * SoftwareMixer.SampleRate);
    public const float ShadowQ = 2f * SoftwareMixer.SampleRate / (2f * ShadowW0 + 2f * SoftwareMixer.SampleRate);

    // A one-pole low-pass's coefficient (y += c (x - y)), blended to 1 (no filter) toward the
    // open cutoff so an unfiltered voice is exactly unfiltered.
    public static float OnePole(float cutoff)
    {
        if (cutoff >= OpenCutoff) return 1f;
        var c = 1f - MathF.Exp(-2f * MathF.PI * cutoff / SoftwareMixer.SampleRate);
        const float blendFrom = 10000f;
        if (cutoff > blendFrom)
        {
            var t = (cutoff - blendFrom) / (OpenCutoff - blendFrom);
            c += (1f - c) * t * t;
        }
        return c;
    }
}
