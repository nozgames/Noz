//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's atmosphere and lights as authored in its .level (the `environment` node and
//  `light`s, docs/LevelFormat.md): sky, sun, ambient, fog and color grade
//  (LevelEnvironment) and point/spot lights (LevelLight). World space, meters, Y up. Colors are
//  display colors used as they are, like material base colors. A client hands them to
//  Environment3D and Lights3D at level load; a server ignores them.
//

using System.Numerics;

namespace NoZ;

public struct LevelEnvironment
{
    // False: the level has no environment and keeps the engine's default look.
    public bool Enabled;

    // Sky gradient: straight up, at the horizon, straight down.
    public Vector3 SkyZenith;
    public Vector3 SkyHorizon;
    public Vector3 SkyGround;
    // Exponent of the zenith blend over elevation (< 1 keeps the zenith color lower).
    public float SkyCurve;

    // Sun: the direction its light travels (normalized), color, intensity (1 = the color as is).
    public Vector3 SunDirection;
    public Vector3 SunColor;
    public float SunIntensity;
    // Sun disc angular radius (degrees) and the strength of the glow around it in the sky.
    public float SunSize;
    public float SunGlow;

    // Hemisphere ambient: faces looking up get AmbientUp, down AmbientDown.
    public Vector3 AmbientUp;
    public Vector3 AmbientDown;

    // Distance fog: none before FogStart, then 1 - exp(-FogDensity * (distance - FogStart)).
    public Vector3 FogColor;
    public float FogStart;
    public float FogDensity;
    // Height fog: density HeightFogDensity at HeightFogBase (world y), thinning by
    // exp(-HeightFogFalloff * (y - base)) above it; integrated along the view ray.
    public float HeightFogDensity;
    public float HeightFogBase;
    public float HeightFogFalloff;
    // How much the fog toward the sun takes the sun's color (0..1).
    public float FogSunScatter;

    // Color grade, applied last: exposure multiplier, saturation (1 = as is), tint multiplier,
    // contrast around mid grey (1 = as is), then a soft shoulder that rolls highlights off.
    public float Exposure;
    public float Saturation;
    public Vector3 Tint;
    public float Contrast;

    // Strength of the 1 m greybox grid on level geometry (0 = none).
    public float Grid;
    // A stronger line every this many metres (Level3D version 12; 0 = the plain grid of 1 m lines).
    // With it the grid is one to build by: fixed to the world on every axis, on the level alone,
    // one set of lines across each slanted face, and lines that go too close together far away fade.
    public float GridMajor;

    // Stylized clouds in the sky: how much of the sky they cover (0 = none, about 0.5 =
    // scattered), their sunlit and shaded colors, and their size (bigger = larger clouds).
    public float CloudCoverage;
    public Vector3 CloudColor;
    public Vector3 CloudShade;
    public float CloudScale;

    // Sun shadows (Shadows3D): how dark they are (0 none .. 1 full sun blocked), how far from
    // the camera they reach (m), how soft (0 hard edges .. 1 the default soft look, more is
    // softer; the penumbra grows with the distance to the caster and the sun's size), and
    // scales of the automatic depth and normal-offset biases (1 = as tuned).
    public float ShadowStrength;
    public float ShadowDistance;
    public float ShadowSoftness;
    public float ShadowBias;
    public float ShadowNormalBias;

    // Look (Level3D version 5; the defaults keep the plain look of older levels):
    // ShadeDesaturation: how much the ambient (shade) term sees a grey version of the base color
    //   (0..1), so every material's shadow leans to the ambient's hue instead of its own.
    // SplitTone: how much dark tones lean toward ShadowTone (luminance kept; 0 = none).
    // Tonemap: the highlight shoulder; Channel rolls each channel off on its own (warm light
    //   slides to yellow), Hue rolls off the largest channel and keeps the hue. TonemapKnee:
    //   where the shoulder starts (0..1).
    // SkyMidDesaturation: how much the mid sky (between horizon and zenith) goes grey-lilac
    //   instead of a clear light blue. SunDiscTint: how much the sun disc takes the sun's color
    //   instead of white.
    public float ShadeDesaturation;
    public float SplitTone;
    public Vector3 ShadowTone;
    public LevelTonemap Tonemap;
    public float TonemapKnee;
    public float SkyMidDesaturation;
    public float SunDiscTint;

    // A night's sky (Level3D version 13; 0 = the sky of a day, as every level was before):
    // SkyDeep: how much of the pale band between horizon and zenith is left out (1: straight from the
    //   one to the other). SkyLow: the last light low over the horizon, on one side; black = none.
    //   SkyLowYaw: which side, in degrees as a `yaw` (0 faces -Z). SkyLowHigh: how high it reaches,
    //   the sine of the angle. SkyLowShare: how much of it falls on the stands that face it (Shapes3D.LevelUpper, Crowd3D).
    public float SkyDeep;
    public Vector3 SkyLow;
    public float SkyLowYaw;
    public float SkyLowHigh;
    public float SkyLowShare;

    // Atmosphere (Level3D version 11; 0 = none, as every level was before):
    // SunShafts: how much light comes off the air where the sun gets past something that shades the
    //   rest of it (SunShafts3D). SunShaftDistance: how far from the camera (m). SunShaftFocus: how
    //   much of it gathers toward the sun (smaller = more to the side; none where the view turns away).
    public float SunShafts;
    public float SunShaftDistance;
    public float SunShaftFocus;
    // Glow: how strongly what gives light (flames, lamps, portals) glows (Glow3D).
    public float Glow;

    // Whether the level asks for anything a file older than version 11 can't hold.
    public readonly bool HasAtmosphere => SunShafts > 0f || Glow > 0f;

    // ... or older than version 12.
    public readonly bool HasGridMajor => Grid > 0f && GridMajor > 0f;

    // ... or older than version 13.
    public readonly bool HasNightSky => SkyDeep > 0f || SkyLow != Vector3.Zero;

    // The look a level gets for any value its .level leaves out.
    public static LevelEnvironment Defaults => new()
    {
        Enabled = true,
        SkyZenith = new Vector3(0.30f, 0.48f, 0.78f),
        SkyHorizon = new Vector3(0.78f, 0.84f, 0.90f),
        SkyGround = new Vector3(0.32f, 0.31f, 0.30f),
        SkyCurve = 0.6f,
        SunDirection = Vector3.Normalize(new Vector3(-0.35f, -1f, -0.55f)),
        SunColor = new Vector3(1f, 0.96f, 0.88f),
        SunIntensity = 0.8f,
        SunSize = 1.5f,
        SunGlow = 0.35f,
        AmbientUp = new Vector3(0.45f, 0.50f, 0.58f),
        AmbientDown = new Vector3(0.25f, 0.25f, 0.27f),
        FogColor = new Vector3(0.78f, 0.84f, 0.90f),
        FogStart = 0f,
        FogDensity = 0f,
        HeightFogDensity = 0f,
        HeightFogBase = 0f,
        HeightFogFalloff = 0.5f,
        FogSunScatter = 0.3f,
        Exposure = 1f,
        Saturation = 1f,
        Tint = Vector3.One,
        Contrast = 1f,
        Grid = 0f,
        CloudCoverage = 0f,
        CloudColor = new Vector3(1f, 0.86f, 0.70f),
        CloudShade = new Vector3(0.80f, 0.58f, 0.70f),
        CloudScale = 1f,
        ShadowStrength = 1f,
        ShadowDistance = 80f,
        ShadowSoftness = 1f,
        ShadowBias = 1f,
        ShadowNormalBias = 1f,
        ShadeDesaturation = 0f,
        SplitTone = 0f,
        ShadowTone = new Vector3(0.40f, 0.40f, 0.56f),
        Tonemap = LevelTonemap.Channel,
        TonemapKnee = 0.8f,
        SkyMidDesaturation = 0f,
        SunDiscTint = 0f,
        SunShaftDistance = 40f,
        SunShaftFocus = 4f,
        SkyLowHigh = 0.5f,
    };

    // version: the Level3D version the bytes were written with (shadow fields since 3, look
    // fields since 5; older files get the defaults).
    public static LevelEnvironment Read(BinaryReader r, int version = Level3D.Version)
    {
        var d = Defaults;
        var e = new LevelEnvironment
        {
            Enabled = true,
            ShadowStrength = d.ShadowStrength,
            ShadowDistance = d.ShadowDistance,
            ShadowSoftness = d.ShadowSoftness,
            ShadowBias = d.ShadowBias,
            ShadowNormalBias = d.ShadowNormalBias,
            ShadeDesaturation = d.ShadeDesaturation,
            SplitTone = d.SplitTone,
            ShadowTone = d.ShadowTone,
            Tonemap = d.Tonemap,
            TonemapKnee = d.TonemapKnee,
            SkyMidDesaturation = d.SkyMidDesaturation,
            SunDiscTint = d.SunDiscTint,
            SunShaftDistance = d.SunShaftDistance,
            SunShaftFocus = d.SunShaftFocus,
            SkyLowHigh = d.SkyLowHigh,
        };
        e.SkyZenith = ReadVector3(r);
        e.SkyHorizon = ReadVector3(r);
        e.SkyGround = ReadVector3(r);
        e.SkyCurve = r.ReadSingle();
        e.SunDirection = ReadVector3(r);
        e.SunColor = ReadVector3(r);
        e.SunIntensity = r.ReadSingle();
        e.SunSize = r.ReadSingle();
        e.SunGlow = r.ReadSingle();
        e.AmbientUp = ReadVector3(r);
        e.AmbientDown = ReadVector3(r);
        e.FogColor = ReadVector3(r);
        e.FogStart = r.ReadSingle();
        e.FogDensity = r.ReadSingle();
        e.HeightFogDensity = r.ReadSingle();
        e.HeightFogBase = r.ReadSingle();
        e.HeightFogFalloff = r.ReadSingle();
        e.FogSunScatter = r.ReadSingle();
        e.Exposure = r.ReadSingle();
        e.Saturation = r.ReadSingle();
        e.Tint = ReadVector3(r);
        e.Contrast = r.ReadSingle();
        e.Grid = r.ReadSingle();
        e.CloudCoverage = r.ReadSingle();
        e.CloudColor = ReadVector3(r);
        e.CloudShade = ReadVector3(r);
        e.CloudScale = r.ReadSingle();
        if (version >= 3)
        {
            e.ShadowStrength = r.ReadSingle();
            e.ShadowDistance = r.ReadSingle();
            e.ShadowSoftness = r.ReadSingle();
            e.ShadowBias = r.ReadSingle();
            e.ShadowNormalBias = r.ReadSingle();
        }
        if (version >= 5)
        {
            e.ShadeDesaturation = r.ReadSingle();
            e.SplitTone = r.ReadSingle();
            e.ShadowTone = ReadVector3(r);
            e.Tonemap = (LevelTonemap)r.ReadByte();
            e.TonemapKnee = r.ReadSingle();
            e.SkyMidDesaturation = r.ReadSingle();
            e.SunDiscTint = r.ReadSingle();
        }
        if (version >= Level3D.AtmosphereVersion)
        {
            e.SunShafts = r.ReadSingle();
            e.SunShaftDistance = r.ReadSingle();
            e.SunShaftFocus = r.ReadSingle();
            e.Glow = r.ReadSingle();
        }
        if (version >= Level3D.GridVersion)
            e.GridMajor = r.ReadSingle();
        if (version >= Level3D.NightSkyVersion)
        {
            e.SkyDeep = r.ReadSingle();
            e.SkyLow = ReadVector3(r);
            e.SkyLowYaw = r.ReadSingle();
            e.SkyLowHigh = r.ReadSingle();
            e.SkyLowShare = r.ReadSingle();
        }
        return e;
    }

    // atmosphere: with version 11's fields; gridMajor: with those and version 12's; nightSky: with those and version 13's.
    public readonly void Write(BinaryWriter w, bool atmosphere = false, bool gridMajor = false, bool nightSky = false)
    {
        WriteVector3(w, SkyZenith);
        WriteVector3(w, SkyHorizon);
        WriteVector3(w, SkyGround);
        w.Write(SkyCurve);
        WriteVector3(w, SunDirection);
        WriteVector3(w, SunColor);
        w.Write(SunIntensity);
        w.Write(SunSize);
        w.Write(SunGlow);
        WriteVector3(w, AmbientUp);
        WriteVector3(w, AmbientDown);
        WriteVector3(w, FogColor);
        w.Write(FogStart);
        w.Write(FogDensity);
        w.Write(HeightFogDensity);
        w.Write(HeightFogBase);
        w.Write(HeightFogFalloff);
        w.Write(FogSunScatter);
        w.Write(Exposure);
        w.Write(Saturation);
        WriteVector3(w, Tint);
        w.Write(Contrast);
        w.Write(Grid);
        w.Write(CloudCoverage);
        WriteVector3(w, CloudColor);
        WriteVector3(w, CloudShade);
        w.Write(CloudScale);
        w.Write(ShadowStrength);
        w.Write(ShadowDistance);
        w.Write(ShadowSoftness);
        w.Write(ShadowBias);
        w.Write(ShadowNormalBias);
        w.Write(ShadeDesaturation);
        w.Write(SplitTone);
        WriteVector3(w, ShadowTone);
        w.Write((byte)Tonemap);
        w.Write(TonemapKnee);
        w.Write(SkyMidDesaturation);
        w.Write(SunDiscTint);
        if (!atmosphere && !gridMajor && !nightSky) return;
        w.Write(SunShafts);
        w.Write(SunShaftDistance);
        w.Write(SunShaftFocus);
        w.Write(Glow);
        if (!gridMajor && !nightSky) return;
        w.Write(GridMajor);
        if (!nightSky) return;
        w.Write(SkyDeep);
        WriteVector3(w, SkyLow);
        w.Write(SkyLowYaw);
        w.Write(SkyLowHigh);
        w.Write(SkyLowShare);
    }

    internal static Vector3 ReadVector3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    internal static void WriteVector3(BinaryWriter w, Vector3 v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }
}

public enum LevelTonemap : byte
{
    Channel = 0,    // per-channel shoulder (the original look)
    Hue = 1,        // shoulder on the largest channel: hue and saturation kept
}

public enum LevelLightType : byte
{
    Point = 0,
    Spot = 1,
}

// A light of the level: lights what is within Radius of Position, fading smoothly to nothing
// at Radius. Color is premultiplied by nothing: the shader adds Color * Intensity * falloff.
public struct LevelLight
{
    public const int MaxPerLevel = 1024;

    public LevelLightType Type;
    public Vector3 Position;
    public Vector3 Direction;       // spot: the way it points (normalized); point: zero
    public Vector3 Color;
    public float Intensity;
    public float Radius;            // meters; the light is exactly zero beyond it
    public float Flicker;           // 0 steady .. 1 strong torch flicker
    public float SpotCosInner;      // spot: full strength inside this cone (cosine of half angle)
    public float SpotCosOuter;      // spot: nothing outside this cone

    public static LevelLight Read(BinaryReader r) => new()
    {
        Type = (LevelLightType)r.ReadByte(),
        Position = LevelEnvironment.ReadVector3(r),
        Direction = LevelEnvironment.ReadVector3(r),
        Color = LevelEnvironment.ReadVector3(r),
        Intensity = r.ReadSingle(),
        Radius = r.ReadSingle(),
        Flicker = r.ReadSingle(),
        SpotCosInner = r.ReadSingle(),
        SpotCosOuter = r.ReadSingle(),
    };

    public readonly void Write(BinaryWriter w)
    {
        w.Write((byte)Type);
        LevelEnvironment.WriteVector3(w, Position);
        LevelEnvironment.WriteVector3(w, Direction);
        LevelEnvironment.WriteVector3(w, Color);
        w.Write(Intensity);
        w.Write(Radius);
        w.Write(Flicker);
        w.Write(SpotCosInner);
        w.Write(SpotCosOuter);
    }
}
