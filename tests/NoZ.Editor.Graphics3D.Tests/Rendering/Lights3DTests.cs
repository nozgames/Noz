//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

// The engine's modules are static and single-threaded (Lights3D, the asset registry that
// Level3D.Read, the mesh importers and others register their types in): no test class runs in
// parallel with another. In parallel, two classes registering asset types at once corrupted the
// registry's Dictionary (LevelImportTests.ShadowChunks_RoundTrip, now and then).
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace NoZ.Editor.Graphics3D.Tests;

public class Lights3DTests
{
    private static readonly Matrix4x4 Projection = Matrix4x4.CreatePerspectiveFieldOfView(74f * MathF.PI / 180f, 16f / 9f, 0.05f, 500f);

    private static Matrix4x4 View(Vector3 eye, Vector3 target) => Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY);

    private static LevelLight Point(Vector3 position, float radius) => new()
    {
        Type = LevelLightType.Point,
        Position = position,
        Color = Vector3.One,
        Intensity = 1f,
        Radius = radius,
        SpotCosInner = -1f,
        SpotCosOuter = -2f,
    };

    private static bool ClusterHas(int cluster, int visibleIndex)
    {
        Span<int> list = stackalloc int[Lights3D.MaxVisible];
        var n = Lights3D.GetClusterLights(cluster, list);
        for (var i = 0; i < n; i++)
            if (list[i] == visibleIndex) return true;
        return false;
    }

    private static int VisibleIndexOf(Vector3 position)
    {
        for (var i = 0; i < Lights3D.VisibleCount; i++)
            if (Lights3D.GetVisible(i).Position == position) return i;
        return -1;
    }

    // Every surface point a light reaches finds that light in its cluster (conservative), for
    // lights in front of, beside and around the camera, and lights entirely behind the camera
    // or off to the side are culled.
    [Fact]
    public void Build_AssignsLightsToTheCellsTheyReach()
    {
        var eye = new Vector3(-2f, 1.7f, 7f);
        var view = View(eye, eye + new Vector3(-1f, -0.1f, 0f));      // looking down -X
        LevelLight[] lights =
        [
            Point(new Vector3(-7.5f, 3.15f, 7.5f), 5.5f),   // wall torch ahead, sphere reaching the camera
            Point(new Vector3(-7.5f, 3.15f, 1.5f), 5.5f),   // wall torch ahead-left
            Point(new Vector3(-20f, 2f, 7f), 3f),            // far ahead
            Point(new Vector3(-2.5f, 1.5f, 7.5f), 1f),       // right in front, small
            Point(new Vector3(12f, 2f, 7f), 4f),             // behind the camera
            Point(new Vector3(-6f, 2f, 40f), 3f),            // far off to the side
        ];
        Lights3D.Allocate();
        Lights3D.Enabled = true;
        Lights3D.SetLevelLights(lights);
        Lights3D.Build(view, Projection, 0f);

        Assert.Equal(4, Lights3D.VisibleCount);
        Assert.Equal(-1, VisibleIndexOf(lights[4].Position));
        Assert.Equal(-1, VisibleIndexOf(lights[5].Position));

        var viewProjection = view * Projection;
        var random = new Random(7);
        for (var l = 0; l < 4; l++)
        {
            var index = VisibleIndexOf(lights[l].Position);
            Assert.True(index >= 0, $"light {l} culled");
            var checkedPoints = 0;
            for (var k = 0; k < 4000; k++)
            {
                var dir = Vector3.Normalize(new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1));
                var p = lights[l].Position + dir * (lights[l].Radius * MathF.Cbrt(random.NextSingle()) * 0.999f);
                var clip = Vector4.Transform(new Vector4(p, 1f), viewProjection);
                if (clip.W <= 0.05f || MathF.Abs(clip.X) > clip.W || MathF.Abs(clip.Y) > clip.W)
                    continue;                                   // not on screen
                checkedPoints++;
                var cluster = Lights3D.ClusterOf(p, view, Projection);
                Assert.True(ClusterHas(cluster, index), $"light {l} missing from cluster {cluster} at {p}");
            }
            Assert.True(checkedPoints > 100, $"light {l}: only {checkedPoints} points on screen");
        }
        Assert.Equal(0, Lights3D.DroppedIndices);
        Lights3D.ClearLevelLights();
    }

    // A hall of 40 torches whose spheres reach the camera: every on-screen point near each
    // torch still finds it (nothing dropped), and the lists stay well under the limit.
    [Fact]
    public void Build_CryptHall_NoDropsAndConservative()
    {
        var lights = new List<LevelLight>();
        for (var k = 0; k < 12; k++)
        {
            lights.Add(Point(new Vector3(-7.5f, 3.15f, 16.5f - 3f * k), 5.5f));
            lights.Add(Point(new Vector3(7.5f, 3.15f, 16.5f - 3f * k), 5.5f));
        }
        for (var k = 0; k < 6; k++)
        {
            lights.Add(Point(new Vector3(-2.9f, 2.85f, 15f - 6f * k), 5.5f));
            lights.Add(Point(new Vector3(2.9f, 2.85f, 15f - 6f * k), 5.5f));
        }
        lights.Add(Point(new Vector3(0f, 1.9f, 6f), 10f));
        lights.Add(Point(new Vector3(0f, 1.9f, -6f), 10f));
        var eye = new Vector3(0f, 1.7f, 15f);
        var view = View(eye, eye + new Vector3(0f, -0.05f, -1f));
        Lights3D.Allocate();
        Lights3D.SetLevelLights(lights.ToArray());
        Lights3D.Build(view, Projection, 0f);

        Assert.Equal(0, Lights3D.DroppedIndices);
        Assert.True(Lights3D.IndexCount < Lights3D.MaxIndices / 2, $"{Lights3D.IndexCount} entries");
        var viewProjection = view * Projection;
        var random = new Random(3);
        for (var i = 0; i < Lights3D.VisibleCount; i++)
        {
            ref readonly var light = ref Lights3D.GetVisible(i);
            for (var k = 0; k < 400; k++)
            {
                var dir = Vector3.Normalize(new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1));
                var p = light.Position + dir * (light.Radius * MathF.Cbrt(random.NextSingle()) * 0.999f);
                var clip = Vector4.Transform(new Vector4(p, 1f), viewProjection);
                if (clip.W <= 0.05f || MathF.Abs(clip.X) > clip.W || MathF.Abs(clip.Y) > clip.W)
                    continue;
                Assert.True(ClusterHas(Lights3D.ClusterOf(p, view, Projection), i), $"light at {light.Position} missing at {p}");
            }
        }
        Lights3D.ClearLevelLights();
    }

    // Tight enough to matter: a small light far ahead stays out of most clusters.
    [Fact]
    public void Build_SmallFarLight_TouchesFewClusters()
    {
        var eye = Vector3.Zero;
        var view = View(eye, new Vector3(0, 0, -1));
        Lights3D.Allocate();
        Lights3D.SetLevelLights([Point(new Vector3(0f, 0f, -30f), 1f)]);
        Lights3D.Build(view, Projection, 0f);
        Assert.Equal(1, Lights3D.VisibleCount);
        Assert.InRange(Lights3D.IndexCount, 1, 16);
        Lights3D.ClearLevelLights();
    }

    [Fact]
    public void Build_DynamicLightsLastOneFrame()
    {
        var view = View(Vector3.Zero, new Vector3(0, 0, -1));
        Lights3D.Allocate();
        Lights3D.ClearLevelLights();
        Lights3D.Add(new Vector3(0, 0, -3), Vector3.One, 4f, 2f);
        Lights3D.Build(view, Projection, 0f);
        Assert.Equal(1, Lights3D.VisibleCount);
        Assert.Equal(new Vector3(2f), Lights3D.GetVisible(0).Color);
        Lights3D.Build(view, Projection, 0f);
        Assert.Equal(0, Lights3D.VisibleCount);
    }

    // The shader's reading of a light's second texel w (lighting3d.hlsli point_lights): above 24 a
    // level's lamp, whose colour cast characters lose in part (Environment3D.CharacterLampNeutral);
    // then the lamp channel and the spot's inner cosine as before.
    private static (bool Level, int Channel, float Inner) ReadLampWord(float w)
    {
        var level = w > 24f;
        var inner = level ? w - 32f : w;
        var channel = (int)MathF.Floor((inner + 2f) * 0.25f);
        return (level, channel, inner - 4f * channel);
    }

    // A level's lamps are told from a frame's lights in the texture, for every lamp channel and
    // spot cone, and the channel and cone still read back exactly (the goblins under the
    // Cloister's warm sconces turned lime: characters take a level lamp's colour in part).
    [Fact]
    public void Build_MarksLevelLampsApartFromFrameLights()
    {
        var view = View(Vector3.Zero, new Vector3(0, 0, -1));
        Lights3D.Allocate();
        foreach (var inner in new[] { -1f, 0f, 0.7f, 0.999f })
        for (var channel = -1; channel <= 3; channel++)
        {
            var lamp = Point(new Vector3(0, 0, -4), 3f);
            if (inner > -1f)
            {
                lamp.Type = LevelLightType.Spot;
                lamp.Direction = new Vector3(0, 0, -1);
                lamp.SpotCosInner = inner;
                lamp.SpotCosOuter = inner - 0.1f;
            }
            Lights3D.SetLevelLights([lamp], [(sbyte)channel]);
            Lights3D.Add(new Vector3(1, 0, -4), Vector3.One, 3f);
            Lights3D.Build(view, Projection, 0f);
            Assert.Equal(2, Lights3D.VisibleCount);

            var level = ReadLampWord(Lights3D.GetStagedTexel(0, 1).W);
            Assert.True(level.Level);
            Assert.Equal(channel + 1, level.Channel);
            Assert.Equal(inner, level.Inner, 4);

            var frame = ReadLampWord(Lights3D.GetStagedTexel(1, 1).W);
            Assert.False(frame.Level);
            Assert.Equal(0, frame.Channel);
            Assert.Equal(-1f, frame.Inner, 4);
        }
        Lights3D.ClearLevelLights();
    }

    [Fact]
    public void Build_DoesNotAllocate()
    {
        var lights = new LevelLight[100];
        for (var i = 0; i < lights.Length; i++)
            lights[i] = Point(new Vector3((i % 10) * 3f - 15f, 2f, -(i / 10) * 3f - 2f), 5f) with { Flicker = 0.5f };
        var view = View(new Vector3(0, 1.7f, 4f), new Vector3(0, 1.5f, -10f));
        Lights3D.Allocate();
        Lights3D.SetLevelLights(lights);
        Lights3D.Build(view, Projection, 0.5f);         // warm up (JIT)
        Lights3D.Add(Vector3.Zero, Vector3.One, 4f);
        Lights3D.Build(view, Projection, 0.6f);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 100; frame++)
        {
            Lights3D.Add(new Vector3(0, 1.5f, 2f), Vector3.One, 4f, 1f);
            Lights3D.Build(view, Projection, frame * 0.016f);
        }
        var after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
        Assert.True(Lights3D.VisibleCount > 50);
        Lights3D.ClearLevelLights();
    }

    [Fact]
    public void FlickerScale_StaysInRange()
    {
        for (var t = 0f; t < 10f; t += 0.01f)
        {
            var s = Lights3D.FlickerScale(1f, 1.3f, t);
            Assert.InRange(s, 0.4f - 1e-4f, 1f + 1e-4f);
        }
        Assert.Equal(1f, Lights3D.FlickerScale(0f, 1f, 3f));
    }

    [Fact]
    public void ClusterOf_UsesLogSlices()
    {
        Assert.Equal(0, Lights3D.SliceOf(0.5f));
        Assert.Equal(1, Lights3D.SliceOf(1.0f));
        Assert.Equal(Lights3D.Slices - 1, Lights3D.SliceOf(1000f));
        Assert.True(Lights3D.SliceOf(10f) < Lights3D.SliceOf(50f));
    }
}
