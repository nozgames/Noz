//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelLightingTests
{
    private static Level3D RoundTrip(in LevelEnvironment environment, IReadOnlyList<LevelLight>? lights, float emission = 0f) =>
        Level3D.Read(new MemoryStream(Bytes(environment, lights, emission)), "roundtrip");

    private static byte[] Bytes(in LevelEnvironment environment, IReadOnlyList<LevelLight>? lights = null, float emission = 0f)
    {
        static MeshVertex3D V(Vector3 p, float e) => new(p, Vector3.UnitY, new Vector4(1, 0, 0, 1), default, Vector4.One, default, default, e);
        var vertices = new[] { V(Vector3.Zero, emission), V(Vector3.UnitX, emission), V(-Vector3.UnitZ, emission) };
        var stream = new MemoryStream();
        Level3D.Write(stream, vertices, [0u, 1u, 2u], [], [], Vector3.Zero, Vector3.One, environment, lights);
        return stream.ToArray();
    }

    [Fact]
    public void EnvironmentAndLights_RoundTrip()
    {
        var env = LevelEnvironment.Defaults;
        env.SkyZenith = new Vector3(0.1f, 0.56f, 0.74f);
        env.SunDirection = Vector3.Normalize(new Vector3(0.6f, -0.34f, -0.6f));
        env.FogDensity = 0.0025f;
        env.HeightFogBase = -1.5f;
        env.CloudCoverage = 0.44f;
        env.CloudShade = new Vector3(0.86f, 0.58f, 0.7f);
        env.Grid = 0.1f;
        env.Contrast = 1.08f;
        LevelLight[] lights =
        [
            new() { Type = LevelLightType.Point, Position = new Vector3(1, 2, 3), Color = new Vector3(1, 0.5f, 0.2f), Intensity = 1.5f, Radius = 6, Flicker = 0.6f, SpotCosInner = -1, SpotCosOuter = -2 },
            new() { Type = LevelLightType.Spot, Position = new Vector3(-4, 3, 0), Direction = -Vector3.UnitY, Color = Vector3.One, Intensity = 2, Radius = 9, SpotCosInner = 0.9f, SpotCosOuter = 0.8f },
        ];

        var level = RoundTrip(env, lights, emission: 1.6f);

        Assert.True(level.Environment.Enabled);
        Assert.Equal(env.SkyZenith, level.Environment.SkyZenith);
        Assert.Equal(env.SunDirection, level.Environment.SunDirection);
        Assert.Equal(env.FogDensity, level.Environment.FogDensity);
        Assert.Equal(env.HeightFogBase, level.Environment.HeightFogBase);
        Assert.Equal(env.CloudCoverage, level.Environment.CloudCoverage);
        Assert.Equal(env.CloudShade, level.Environment.CloudShade);
        Assert.Equal(env.Grid, level.Environment.Grid);
        Assert.Equal(env.Contrast, level.Environment.Contrast);
        Assert.Equal(2, level.Lights.Length);
        Assert.Equal(lights[0], level.Lights[0]);
        Assert.Equal(lights[1], level.Lights[1]);
        Assert.Equal(1.6f, level.Vertices[0].EmissionStrength);
    }

    [Fact]
    public void NoEnvironment_StaysDisabled()
    {
        var level = RoundTrip(default, null);
        Assert.False(level.Environment.Enabled);
        Assert.Empty(level.Lights);
        Assert.Equal(0f, level.Vertices[0].EmissionStrength);
    }

    [Fact]
    public void LookFields_RoundTrip()
    {
        var env = LevelEnvironment.Defaults;
        env.ShadeDesaturation = 0.15f;
        env.SplitTone = 0.25f;
        env.ShadowTone = new Vector3(0.4f, 0.4f, 0.56f);
        env.Tonemap = LevelTonemap.Hue;
        env.TonemapKnee = 0.75f;
        env.SkyMidDesaturation = 0.5f;
        env.SunDiscTint = 0.8f;

        var e = RoundTrip(env, null).Environment;

        Assert.Equal(env.ShadeDesaturation, e.ShadeDesaturation);
        Assert.Equal(env.SplitTone, e.SplitTone);
        Assert.Equal(env.ShadowTone, e.ShadowTone);
        Assert.Equal(LevelTonemap.Hue, e.Tonemap);
        Assert.Equal(env.TonemapKnee, e.TonemapKnee);
        Assert.Equal(env.SkyMidDesaturation, e.SkyMidDesaturation);
        Assert.Equal(env.SunDiscTint, e.SunDiscTint);
    }

    [Fact]
    public void LookFields_OlderLevelsKeepThePlainLook()
    {
        var env = LevelEnvironment.Defaults;
        env.SplitTone = 0.3f;
        env.Tonemap = LevelTonemap.Hue;
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            env.Write(w);
        stream.Position = 0;
        using var r = new BinaryReader(stream);

        var v4 = LevelEnvironment.Read(r, 4);

        Assert.Equal(0f, v4.ShadeDesaturation);
        Assert.Equal(0f, v4.SplitTone);
        Assert.Equal(LevelTonemap.Channel, v4.Tonemap);
        Assert.Equal(0.8f, v4.TonemapKnee);
        Assert.Equal(0f, v4.SkyMidDesaturation);
        Assert.Equal(0f, v4.SunDiscTint);
    }

    [Fact]
    public void GridMajor_IsWrittenOnlyWhenAskedFor()
    {
        var env = LevelEnvironment.Defaults;
        env.Grid = 0.3f;
        var plain = Bytes(env);
        Assert.True(BitConverter.ToUInt16(plain, 8) < Level3D.GridVersion);
        env.GridMajor = 5f;
        Assert.Equal(Level3D.GridVersion, BitConverter.ToUInt16(Bytes(env), 8));
        var level = RoundTrip(env, [new LevelLight { Position = new Vector3(1, 2, 3), Color = Vector3.One, Radius = 4, Intensity = 1 }]);
        Assert.Equal(0.3f, level.Environment.Grid);
        Assert.Equal(5f, level.Environment.GridMajor);
        Assert.Equal(4f, Assert.Single(level.Lights).Radius);
        env.Grid = 0f;                      // says nothing without a grid
        Assert.True(BitConverter.ToUInt16(Bytes(env), 8) < Level3D.GridVersion);
    }

    [Fact]
    public void NightSky_IsWrittenOnlyWhenAskedFor()
    {
        var env = LevelEnvironment.Defaults;
        Assert.True(BitConverter.ToUInt16(Bytes(env), 8) < Level3D.NightSkyVersion);
        (env.SkyDeep, env.SkyLow, env.SkyLowYaw, env.SkyLowHigh, env.SkyLowShare) = (1f, new Vector3(0.8f, 0.6f, 0.5f), 20f, 0.9f, 0.3f);
        Assert.Equal(Level3D.NightSkyVersion, BitConverter.ToUInt16(Bytes(env), 8));
        var level = RoundTrip(env, [new LevelLight { Position = new Vector3(1, 2, 3), Color = Vector3.One, Radius = 4, Intensity = 1 }]);
        var read = level.Environment;
        Assert.Equal((env.SkyDeep, env.SkyLow, env.SkyLowYaw, env.SkyLowHigh, env.SkyLowShare), (read.SkyDeep, read.SkyLow, read.SkyLowYaw, read.SkyLowHigh, read.SkyLowShare));
        Assert.Equal(4f, Assert.Single(level.Lights).Radius);
    }

    [Fact]
    public void Atmosphere_IsWrittenOnlyWhenAskedFor()
    {
        var env = LevelEnvironment.Defaults;
        Assert.False(env.HasAtmosphere);
        var plain = Bytes(env);
        Assert.True(BitConverter.ToUInt16(plain, 8) < Level3D.AtmosphereVersion);
        env.SunShaftDistance = 25f;         // says nothing without shafts
        Assert.Equal(plain, Bytes(env));

        env.SunShafts = 1.5f;
        env.SunShaftFocus = 6f;
        Assert.Equal(Level3D.AtmosphereVersion, BitConverter.ToUInt16(Bytes(env), 8));
        var level = RoundTrip(env, [new LevelLight { Position = new Vector3(1, 2, 3), Color = Vector3.One, Radius = 4, Intensity = 1 }]);
        Assert.Equal(1.5f, level.Environment.SunShafts);
        Assert.Equal(25f, level.Environment.SunShaftDistance);
        Assert.Equal(6f, level.Environment.SunShaftFocus);
        Assert.Equal(4f, Assert.Single(level.Lights).Radius);
        Assert.Null(level.Baked);
        env.SunShafts = 0f;
        env.Glow = 0.8f;                    // either of them alone
        Assert.Equal(0.8f, RoundTrip(env, null).Environment.Glow);
        // A level without a bake ends as the import's check reads it (LevelBakePack.HeldBy).
        Assert.Equal(0ul, BitConverter.ToUInt64(Bytes(env).AsSpan()[^8..]));
    }

    [Fact]
    public void Level_ReadsAtmosphere()
    {
        var env = Environment("environment {\n sun_shafts 1.5\n sun_shaft_distance 30\n sun_shaft_focus 5\n glow 0.7\n}");
        Assert.Equal(0.7f, env.Glow);
        Assert.Equal((1.5f, 30f, 5f), (env.SunShafts, env.SunShaftDistance, env.SunShaftFocus));
        Assert.Equal(0f, Environment("environment {\n fog_start 22\n}").SunShafts);
    }

    // The environment of a .level (its `environment` node) as LevelAssembly reads it.
    private static LevelEnvironment Environment(string body) =>
        LevelAssembly.Environment(LevelFile.Parse("version 1\n" + body + "\n", "test.level"));

    [Fact]
    public void Level_ReadsKeysAndTheSun()
    {
        var env = Environment("environment {\n sky_horizon 0.9 0.7 0.5\n sky_zenith 0.1 0.5 0.7\n fog_density 0.01\n cloud_coverage 0.4\n height_fog_base 2\n sun_direction 0.6 -0.5291503 -0.6\n sun_color 1 0.8 0.5\n sun_intensity 0.8\n}");
        Assert.True(env.Enabled);
        Assert.Equal(new Vector3(0.9f, 0.7f, 0.5f), env.SkyHorizon);
        Assert.Equal(env.SkyHorizon, env.FogColor);                         // fog defaults to the horizon
        Assert.Equal(new Vector3(0.1f, 0.5f, 0.7f), env.SkyZenith);
        Assert.Equal(0.01f, env.FogDensity);
        Assert.Equal(0.4f, env.CloudCoverage);
        Assert.Equal(2f, env.HeightFogBase);
        Assert.Equal(0.8f, env.SunIntensity);
        Assert.Equal(new Vector3(1f, 0.8f, 0.5f), env.SunColor);
        var sun = Vector3.Normalize(new Vector3(0.6f, -0.5291503f, -0.6f));
        Assert.True(Vector3.Distance(sun, env.SunDirection) < 1e-5f);
        Assert.Equal(LevelEnvironment.Defaults.AmbientUp, env.AmbientUp);    // left out: default

        // No sun_direction: no sun.
        Assert.Equal(0f, Environment("environment {\n fog_start 22\n}").SunIntensity);
    }

    [Fact]
    public void Level_ReadsLookProperties()
    {
        var env = Environment("environment {\n shade_desaturation 0.15\n split_tone 0.25\n shadow_tone 0.4 0.4 0.56\n tonemap hue\n tonemap_knee 0.8\n sky_mid_desaturation 0.5\n sun_disc_tint 0.8\n}");
        Assert.Equal(0.15f, env.ShadeDesaturation, 4);
        Assert.Equal(0.25f, env.SplitTone, 4);
        Assert.Equal(new Vector3(0.4f, 0.4f, 0.56f), env.ShadowTone);
        Assert.Equal(LevelTonemap.Hue, env.Tonemap);
        Assert.Equal(0.8f, env.TonemapKnee, 4);
        Assert.Equal(0.5f, env.SkyMidDesaturation, 4);
        Assert.Equal(0.8f, env.SunDiscTint, 4);

        var plain = Environment("environment {\n tonemap channel\n}");
        Assert.Equal(LevelTonemap.Channel, plain.Tonemap);
        Assert.Equal(0f, plain.ShadeDesaturation);
        Assert.Equal(LevelTonemap.Hue, Environment("environment {\n tonemap 1\n}").Tonemap);
    }

    [Fact]
    public void Level_WithoutEnvironment_HasNoEnvironment()
    {
        Assert.False(Environment("marker spawn { position 0 0 0 }").Enabled);
    }
}
