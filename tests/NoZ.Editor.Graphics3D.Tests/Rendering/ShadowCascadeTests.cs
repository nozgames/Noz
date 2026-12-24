//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class ShadowCascadeTests
{
    private static readonly Matrix4x4 Projection = Matrix4x4.CreatePerspectiveFieldOfView(74f * MathF.PI / 180f, 16f / 9f, 0.05f, 500f);
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(0.77f, -0.34f, -0.54f));
    private static float TanX => 1f / Projection.M11;
    private static float TanY => 1f / Projection.M22;

    // The 8 corners of the view frustum slice [near, far] for a camera at eye looking along forward.
    private static Vector3[] SliceCorners(Vector3 eye, Vector3 forward, float near, float far)
    {
        var view = Matrix4x4.CreateLookAt(eye, eye + forward, Vector3.UnitY);
        Matrix4x4.Invert(view, out var toWorld);
        var corners = new Vector3[8];
        var i = 0;
        foreach (var d in new[] { near, far })
            foreach (var sx in new[] { -1f, 1f })
                foreach (var sy in new[] { -1f, 1f })
                    corners[i++] = Vector3.Transform(new Vector3(sx * d * TanX, sy * d * TanY, -d), toWorld);
        return corners;
    }

    [Theory]
    [InlineData(0.05f, 20f)]
    [InlineData(16f, 80f)]
    [InlineData(1f, 2f)]
    public void SliceSphere_ContainsTheSliceCorners(float near, float far)
    {
        var eye = new Vector3(3, 1.5f, -7);
        var forward = Vector3.Normalize(new Vector3(0.3f, -0.2f, -1f));
        ShadowCascades.SliceSphere(near, far, TanX, TanY, out var depth, out var radius);
        var center = eye + forward * depth;
        foreach (var corner in SliceCorners(eye, forward, near, far))
            Assert.True(Vector3.Distance(corner, center) <= radius + 1e-3f, $"corner {corner} outside r={radius}");
        // Tight: some corner is on the sphere (the sphere is the smallest centered on the axis).
        var farthest = SliceCorners(eye, forward, near, far).Max(c => Vector3.Distance(c, center));
        Assert.True(farthest > radius - 1e-2f);
    }

    [Fact]
    public void Fit_RadiusDoesNotChangeAsTheCameraTurns()
    {
        var light = ShadowCascades.LightView(Sun);
        var eye = new Vector3(0, 1.5f, 0);
        var first = ShadowCascades.Fit(eye, -Vector3.UnitZ, TanX, TanY, 0.05f, 20f, light, 2048, default, default);
        for (var yaw = 0; yaw < 360; yaw += 17)
            for (var pitch = -80; pitch <= 80; pitch += 40)
            {
                var y = yaw * MathF.PI / 180f;
                var p = pitch * MathF.PI / 180f;
                var forward = new Vector3(MathF.Sin(y) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(y) * MathF.Cos(p));
                var c = ShadowCascades.Fit(eye, forward, TanX, TanY, 0.05f, 20f, light, 2048, default, default);
                Assert.Equal(first.Radius, c.Radius);
                Assert.Equal(first.TexelSize, c.TexelSize);
            }
    }

    // Where world point p lands in the cascade's map, in texels.
    private static Vector2 Texel(in ShadowCascade c, Vector3 p, int resolution)
    {
        var clip = Vector4.Transform(new Vector4(p, 1f), c.ViewProjection);
        return new Vector2((clip.X * 0.5f + 0.5f) * resolution, (0.5f - clip.Y * 0.5f) * resolution);
    }

    [Fact]
    public void Fit_SnapsToWholeTexels_SoAFixedPointMovesByWholeTexels()
    {
        const int res = 2048;
        var light = ShadowCascades.LightView(Sun);
        var forward = Vector3.Normalize(new Vector3(0.2f, -0.1f, -1f));
        var point = new Vector3(4.3f, 0.2f, -6.1f);
        var baseCascade = ShadowCascades.Fit(new Vector3(0, 1.5f, 0), forward, TanX, TanY, 0.05f, 20f, light, res, default, default);
        var t0 = Texel(baseCascade, point, res);
        for (var i = 1; i < 40; i++)
        {
            var eye = new Vector3(i * 0.037f, 1.5f + i * 0.011f, -i * 0.053f);
            var c = ShadowCascades.Fit(eye, forward, TanX, TanY, 0.05f, 20f, light, res, default, default);
            var d = Texel(c, point, res) - t0;
            // The same world point is always at the same sub-texel position: no shimmer.
            Assert.True(MathF.Abs(d.X - MathF.Round(d.X)) < 0.02f, $"x moved {d.X} texels");
            Assert.True(MathF.Abs(d.Y - MathF.Round(d.Y)) < 0.02f, $"y moved {d.Y} texels");
        }
    }

    [Fact]
    public void Fit_CoversTheSliceAndReachesCastersTowardTheSun()
    {
        const int res = 2048;
        var light = ShadowCascades.LightView(Sun);
        var eye = new Vector3(2, 1.5f, 5);
        var forward = Vector3.Normalize(new Vector3(-0.4f, -0.1f, -1f));
        var sceneMin = new Vector3(-40, -2, -40);
        var sceneMax = new Vector3(40, 20, 40);
        var c = ShadowCascades.Fit(eye, forward, TanX, TanY, 16f, 80f, light, res, sceneMin, sceneMax);
        foreach (var corner in SliceCorners(eye, forward, 16f, 80f))
        {
            var clip = Vector4.Transform(new Vector4(corner, 1f), c.ViewProjection);
            Assert.InRange(clip.X, -1f, 1f);
            Assert.InRange(clip.Y, -1f, 1f);
            Assert.InRange(clip.Z, 0f, 1f);
        }
        // A caster high above the level toward the sun still has a depth in range (not clipped).
        var caster = c.Center - Sun * 30f;
        caster.Y = MathF.Min(caster.Y, 20f);
        Assert.InRange(Vector4.Transform(new Vector4(caster, 1f), c.ViewProjection).Z, 0f, 1f);
        // Nearer the sun is a smaller depth.
        var a = Vector4.Transform(new Vector4(c.Center, 1f), c.ViewProjection).Z;
        var b = Vector4.Transform(new Vector4(c.Center - Sun, 1f), c.ViewProjection).Z;
        Assert.True(b < a);
        Assert.Equal(1f, c.DepthRange * (a - b), 2);
    }

    [Fact]
    public void Splits_OverlapForTheBlendAndEndAtTheDistance()
    {
        Span<float> nears = stackalloc float[ShadowCascades.Count];
        Span<float> fars = stackalloc float[ShadowCascades.Count];
        ShadowCascades.Splits(0.05f, 80f, ShadowCascades.SplitFractions(ShadowQuality.High), Shadows3D.BlendBand, nears, fars);
        Assert.Equal(0.05f, nears[0]);
        Assert.Equal(6f, fars[0], 4);
        Assert.Equal(16f, fars[1], 4);
        Assert.Equal(36f, fars[2], 4);
        Assert.Equal(80f, fars[3]);
        // Each slice starts inside the previous one, by the blend band of the previous span.
        Assert.Equal(6f - 0.12f * 6f, nears[1], 4);
        Assert.Equal(16f - 0.12f * 10f, nears[2], 4);
        Assert.Equal(36f - 0.12f * 20f, nears[3], 4);
        // Nearest cascade texel at a 70 degree vertical field of view, 16:9: under 1 cm.
        var tanY = MathF.Tan(35f * MathF.PI / 180f);
        var light = ShadowCascades.LightView(Sun);
        var c0 = ShadowCascades.Fit(Vector3.Zero, -Vector3.UnitZ, tanY * 16f / 9f, tanY, nears[0], fars[0], light, ShadowCascades.Resolution(ShadowQuality.High), default, default);
        Assert.True(c0.TexelSize < 0.01f, $"cascade 0 texel {c0.TexelSize}");
    }

    // Each quality's cascades: High exactly as before (4 x 2048, 80 m at the default distance),
    // Medium 4 x 1024 over 60 m, Low 2 x 1024 over 35 m; every slice overlaps the one before by
    // the blend band, the last ends at the distance, and every pixel's slice (by view depth)
    // has its corners inside its cascade's sphere.
    [Theory]
    [InlineData(ShadowQuality.High, 4, 2048, 80f)]
    [InlineData(ShadowQuality.Medium, 4, 1024, 60f)]
    [InlineData(ShadowQuality.Low, 2, 1024, 35f)]
    public void Quality_CascadesCoverTheirDistance(ShadowQuality quality, int count, int resolution, float distance)
    {
        Assert.Equal(count, ShadowCascades.CascadeCount(quality));
        Assert.Equal(resolution, ShadowCascades.Resolution(quality));
        Assert.Equal(distance, 80f * ShadowCascades.DistanceScale(quality), 4);
        var fractions = ShadowCascades.SplitFractions(quality);
        Assert.Equal(count, fractions.Length);
        Assert.Equal(1f, fractions[count - 1]);

        Span<float> nears = stackalloc float[ShadowCascades.Count];
        Span<float> fars = stackalloc float[ShadowCascades.Count];
        ShadowCascades.Splits(0.05f, distance, fractions, Shadows3D.BlendBand, nears[..count], fars[..count]);
        Assert.Equal(0.05f, nears[0]);
        Assert.Equal(distance, fars[count - 1]);
        var eye = new Vector3(2f, 1.6f, -4f);
        var forward = Vector3.Normalize(new Vector3(0.2f, -0.1f, -1f));
        var light = ShadowCascades.LightView(Sun);
        var previousTexel = 0f;
        for (var i = 0; i < count; i++)
        {
            Assert.True(fars[i] > nears[i]);
            if (i > 0)
            {
                Assert.True(nears[i] < fars[i - 1], $"cascade {i} starts inside the one before");
                Assert.Equal(fars[i - 1] - Shadows3D.BlendBand * (fars[i - 1] - (i > 1 ? fars[i - 2] : 0f)), nears[i], 4);
            }
            var c = ShadowCascades.Fit(eye, forward, TanX, TanY, nears[i], fars[i], light, resolution, default, default);
            Assert.Equal(2f * c.Radius / resolution, c.TexelSize, 5);
            Assert.True(c.TexelSize > previousTexel, "farther cascades have coarser texels");
            previousTexel = c.TexelSize;
            foreach (var corner in SliceCorners(eye, forward, nears[i], fars[i]))
            {
                var p = Vector4.Transform(new Vector4(corner, 1f), c.ViewProjection);
                Assert.InRange(p.X, -1.0001f, 1.0001f);
                Assert.InRange(p.Y, -1.0001f, 1.0001f);
            }
        }
        // The nearest cascade's texel stays fine enough for a soft, not blocky, edge near the
        // camera (High under 1 cm, Medium and Low under 2.5 cm); the last (74 degrees, 16:9) is
        // about 12 cm at High, 18 at Medium and 11 at Low.
        var first = ShadowCascades.Fit(eye, forward, TanX, TanY, nears[0], fars[0], light, resolution, default, default);
        var last = ShadowCascades.Fit(eye, forward, TanX, TanY, nears[count - 1], fars[count - 1], light, resolution, default, default);
        Assert.True(first.TexelSize < (quality == ShadowQuality.High ? 0.01f : 0.025f), $"first texel {first.TexelSize}");
        Assert.True(last.TexelSize < 0.2f, $"last texel {last.TexelSize}");
    }

    [Fact]
    public void Quality_OffHasNoCascades()
    {
        Assert.Equal(0, ShadowCascades.CascadeCount(ShadowQuality.Off));
        Assert.True(ShadowCascades.UnusedSplit > 500f * (1f + Shadows3D.BlendBand) * 2f);
    }

    [Fact]
    public void LightView_StraightDownStillWorks()
    {
        var view = ShadowCascades.LightView(-Vector3.UnitY);
        var p = Vector3.Transform(new Vector3(0, -10, 0), view);
        Assert.Equal(-10f, p.Z, 3);
        Assert.False(float.IsNaN(view.M11));
    }

    [Fact]
    public void Environment_OldLevelsGetDefaultShadows()
    {
        var env = LevelEnvironment.Defaults;
        env.ShadowStrength = 0.5f;
        env.ShadowSoftness = 2f;
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            env.Write(w);

        stream.Position = 0;
        using var r = new BinaryReader(stream);
        const int lookBytes = 8 * sizeof(float) + 1;   // the version 5 look fields
        var v2 = LevelEnvironment.Read(r, 2);
        Assert.Equal(stream.Length - lookBytes - 5 * sizeof(float), stream.Position);
        Assert.Equal(1f, v2.ShadowStrength);
        Assert.Equal(80f, v2.ShadowDistance);
        Assert.Equal(1f, v2.ShadowSoftness);

        stream.Position = 0;
        var v3 = LevelEnvironment.Read(r, 3);
        Assert.Equal(stream.Length - lookBytes, stream.Position);
        Assert.Equal(0.5f, v3.ShadowStrength);
        Assert.Equal(2f, v3.ShadowSoftness);
    }

    [Fact]
    public void Level_ReadsShadowProperties()
    {
        const string text = "version 1\nenvironment {\n shadows 0.6\n shadow_distance 120\n shadow_softness 0.5\n shadow_bias 2\n shadow_normal_bias 1.5\n sun_direction 0 -1 0\n}\n";
        var env = LevelAssembly.Environment(LevelFile.Parse(text, "test.level"));
        Assert.Equal(0.6f, env.ShadowStrength, 4);
        Assert.Equal(120f, env.ShadowDistance);
        Assert.Equal(0.5f, env.ShadowSoftness);
        Assert.Equal(2f, env.ShadowBias);
        Assert.Equal(1.5f, env.ShadowNormalBias);

        var defaults = LevelAssembly.Environment(LevelFile.Parse("version 1\nenvironment {\n fog_start 22\n}\n", "test.level"));
        Assert.Equal(1f, defaults.ShadowStrength);
        Assert.Equal(80f, defaults.ShadowDistance);
    }
}
