//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's environment from the `environment` node of a .level (docs/LevelFormat.md,
//  "Environment"): the keys it reads, what each holds (LevelFile checks them), and the
//  LevelEnvironment they make (LevelAssembly.Environment). Anything left out takes
//  LevelEnvironment.Defaults. Sun shadows: `shadows` (strength 0..1), `shadow_distance`,
//  `shadow_softness`, `shadow_bias`, `shadow_normal_bias`. Look: `shade_desaturation`,
//  `split_tone`, `shadow_tone`, `tonemap` ("hue" | "channel"), `tonemap_knee`,
//  `sky_mid_desaturation`, `sun_disc_tint`. A night's sky: `sky_deep`, `sky_low`, `sky_low_yaw`,
//  `sky_low_high`, `sky_low_share`. Atmosphere (none unless asked for): `sun_shafts`,
//  `sun_shaft_distance`, `sun_shaft_focus`, `glow`. Colors are used as they are (display colors).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class LevelEnvironmentKeys
{
    public enum EnvironmentValue { Number, Color, Text, Direction }

    // Every key an environment reads (the `environment` node's children in a .level), and what it
    // holds. `sun_direction` is in engine space: the way the light travels.
    public static readonly IReadOnlyList<(string Key, EnvironmentValue Value)> EnvironmentKeys =
    [
        ("sky_zenith", EnvironmentValue.Color), ("sky_horizon", EnvironmentValue.Color), ("sky_ground", EnvironmentValue.Color),
        ("sky_curve", EnvironmentValue.Number), ("ambient_up", EnvironmentValue.Color), ("ambient_down", EnvironmentValue.Color),
        ("fog_color", EnvironmentValue.Color), ("fog_start", EnvironmentValue.Number), ("fog_density", EnvironmentValue.Number),
        ("height_fog_density", EnvironmentValue.Number), ("height_fog_base", EnvironmentValue.Number),
        ("height_fog_falloff", EnvironmentValue.Number), ("fog_sun_scatter", EnvironmentValue.Number),
        ("exposure", EnvironmentValue.Number), ("saturation", EnvironmentValue.Number), ("tint", EnvironmentValue.Color),
        ("contrast", EnvironmentValue.Number), ("grid", EnvironmentValue.Number), ("grid_major", EnvironmentValue.Number), ("sun_glow", EnvironmentValue.Number),
        ("cloud_coverage", EnvironmentValue.Number), ("cloud_color", EnvironmentValue.Color), ("cloud_shade", EnvironmentValue.Color),
        ("cloud_scale", EnvironmentValue.Number), ("shadows", EnvironmentValue.Number), ("shadow_distance", EnvironmentValue.Number),
        ("shadow_softness", EnvironmentValue.Number), ("shadow_bias", EnvironmentValue.Number),
        ("shadow_normal_bias", EnvironmentValue.Number), ("shade_desaturation", EnvironmentValue.Number),
        ("split_tone", EnvironmentValue.Number), ("shadow_tone", EnvironmentValue.Color), ("tonemap", EnvironmentValue.Text),
        ("tonemap_knee", EnvironmentValue.Number), ("sky_mid_desaturation", EnvironmentValue.Number),
        ("sun_disc_tint", EnvironmentValue.Number),
        ("sky_deep", EnvironmentValue.Number), ("sky_low", EnvironmentValue.Color), ("sky_low_yaw", EnvironmentValue.Number),
        ("sky_low_high", EnvironmentValue.Number), ("sky_low_share", EnvironmentValue.Number),
        ("sun_shafts", EnvironmentValue.Number), ("sun_shaft_distance", EnvironmentValue.Number), ("sun_shaft_focus", EnvironmentValue.Number), ("glow", EnvironmentValue.Number),
        ("sun_direction", EnvironmentValue.Direction), ("sun_color", EnvironmentValue.Color),
        ("sun_intensity", EnvironmentValue.Number), ("sun_size", EnvironmentValue.Number),
        // How baked light is put together (LevelBakeKeys); no part of the LevelEnvironment.
        ("bake_sky", EnvironmentValue.Number), ("bake_bounce", EnvironmentValue.Number), ("bake_bounce_saturation", EnvironmentValue.Number),
        ("bake_lamps", EnvironmentValue.Number), ("bake_min", EnvironmentValue.Number),
    ];

    public static EnvironmentValue? EnvironmentKey(string key)
    {
        foreach (var (k, value) in EnvironmentKeys)
            if (k == key) return value;
        return null;
    }

    // An environment's values by key, however they are stored.
    public interface IEnvironmentValues
    {
        // A number (a bool reads 1/0, a numeric string its number).
        bool TryNumber(string key, out float value);
        // Three numbers (more: the rest ignored).
        bool TryVector(string key, out Vector3 value);
        bool TryText(string key, out string value);
        // One plain number, for a gray color.
        bool TryGray(string key, out float value);
    }

    // The environment from its keys: the sun (Sun) first, then the sun_color / sun_intensity /
    // sun_size keys override it.
    public static LevelEnvironment ReadEnvironment(IEnvironmentValues env)
    {
        var e = LevelEnvironment.Defaults;
        e.SkyHorizon = Color3(env, "sky_horizon", e.SkyHorizon);
        e.FogColor = Color3(env, "fog_color", e.SkyHorizon);
        e.SkyZenith = Color3(env, "sky_zenith", e.SkyZenith);
        e.SkyGround = Color3(env, "sky_ground", e.SkyGround);
        e.SkyCurve = Number(env, "sky_curve", e.SkyCurve);
        e.AmbientUp = Color3(env, "ambient_up", e.AmbientUp);
        e.AmbientDown = Color3(env, "ambient_down", e.AmbientDown);
        e.FogStart = Number(env, "fog_start", e.FogStart);
        e.FogDensity = Number(env, "fog_density", e.FogDensity);
        e.HeightFogDensity = Number(env, "height_fog_density", e.HeightFogDensity);
        e.HeightFogBase = Number(env, "height_fog_base", e.HeightFogBase);
        e.HeightFogFalloff = Number(env, "height_fog_falloff", e.HeightFogFalloff);
        e.FogSunScatter = Number(env, "fog_sun_scatter", e.FogSunScatter);
        e.Exposure = Number(env, "exposure", e.Exposure);
        e.Saturation = Number(env, "saturation", e.Saturation);
        e.Tint = Color3(env, "tint", e.Tint);
        e.Contrast = Number(env, "contrast", e.Contrast);
        e.Grid = Number(env, "grid", e.Grid);
        e.GridMajor = MathF.Max(Number(env, "grid_major", e.GridMajor), 0f);
        e.SunGlow = Number(env, "sun_glow", e.SunGlow);
        e.CloudCoverage = Number(env, "cloud_coverage", e.CloudCoverage);
        e.CloudColor = Color3(env, "cloud_color", e.CloudColor);
        e.CloudShade = Color3(env, "cloud_shade", e.CloudShade);
        e.CloudScale = Number(env, "cloud_scale", e.CloudScale);
        e.ShadowStrength = Math.Clamp(Number(env, "shadows", e.ShadowStrength), 0f, 1f);
        e.ShadowDistance = MathF.Max(Number(env, "shadow_distance", e.ShadowDistance), 5f);
        e.ShadowSoftness = MathF.Max(Number(env, "shadow_softness", e.ShadowSoftness), 0f);
        e.ShadowBias = MathF.Max(Number(env, "shadow_bias", e.ShadowBias), 0f);
        e.ShadowNormalBias = MathF.Max(Number(env, "shadow_normal_bias", e.ShadowNormalBias), 0f);
        e.ShadeDesaturation = Math.Clamp(Number(env, "shade_desaturation", e.ShadeDesaturation), 0f, 1f);
        e.SplitTone = Math.Clamp(Number(env, "split_tone", e.SplitTone), 0f, 1f);
        e.ShadowTone = Color3(env, "shadow_tone", e.ShadowTone);
        e.Tonemap = Tonemap(env, "tonemap", e.Tonemap);
        e.TonemapKnee = Math.Clamp(Number(env, "tonemap_knee", e.TonemapKnee), 0.3f, 0.99f);
        e.SkyMidDesaturation = Math.Clamp(Number(env, "sky_mid_desaturation", e.SkyMidDesaturation), 0f, 1f);
        e.SunDiscTint = Math.Clamp(Number(env, "sun_disc_tint", e.SunDiscTint), 0f, 1f);
        e.SkyDeep = Math.Clamp(Number(env, "sky_deep", e.SkyDeep), 0f, 1f);
        e.SkyLow = Color3(env, "sky_low", e.SkyLow);
        e.SkyLowYaw = Number(env, "sky_low_yaw", e.SkyLowYaw);
        e.SkyLowHigh = Math.Clamp(Number(env, "sky_low_high", e.SkyLowHigh), 0f, 1f);
        e.SkyLowShare = Math.Clamp(Number(env, "sky_low_share", e.SkyLowShare), 0f, 1f);
        e.SunShafts = Math.Clamp(Number(env, "sun_shafts", e.SunShafts), 0f, 4f);
        e.SunShaftDistance = Math.Clamp(Number(env, "sun_shaft_distance", e.SunShaftDistance), 5f, 200f);
        e.SunShaftFocus = Math.Clamp(Number(env, "sun_shaft_focus", e.SunShaftFocus), 0f, 16f);
        e.Glow = Math.Clamp(Number(env, "glow", e.Glow), 0f, 4f);

        e = Sun(env, e);
        e.SunColor = Color3(env, "sun_color", e.SunColor);
        e.SunIntensity = Number(env, "sun_intensity", e.SunIntensity);
        e.SunSize = Number(env, "sun_size", e.SunSize);
        e.Enabled = true;
        return e;
    }

    // The sun: `sun_direction` (normalized; the light's travel) makes one, at intensity 1 and
    // the smallest disc unless the keys say otherwise; without it, no sun.
    private static LevelEnvironment Sun(IEnvironmentValues env, LevelEnvironment e)
    {
        if (env.TryVector("sun_direction", out var direction) && direction.LengthSquared() > 1e-8f)
        {
            e.SunDirection = Vector3.Normalize(direction);
            e.SunIntensity = 1f;
            e.SunSize = 1.5f;
        }
        else
            e.SunIntensity = 0f;
        return e;
    }

    private static float Number(IEnvironmentValues env, string key, float fallback) => env.TryNumber(key, out var v) ? v : fallback;

    // A color: [r, g, b] (or more, alpha ignored), or one number for gray.
    private static Vector3 Color3(IEnvironmentValues env, string key, Vector3 fallback)
    {
        if (env.TryVector(key, out var v))
            return v;
        if (env.TryGray(key, out var gray))
            return new Vector3(gray);
        return fallback;
    }

    // `tonemap`: "hue" or "channel" (or 1 / 0).
    private static LevelTonemap Tonemap(IEnvironmentValues env, string key, LevelTonemap fallback)
    {
        if (env.TryText(key, out var text))
            return text.Trim().ToLowerInvariant() switch
            {
                "hue" => LevelTonemap.Hue,
                "channel" => LevelTonemap.Channel,
                _ => fallback,
            };
        return Number(env, key, (float)fallback) >= 0.5f ? LevelTonemap.Hue : LevelTonemap.Channel;
    }
}
