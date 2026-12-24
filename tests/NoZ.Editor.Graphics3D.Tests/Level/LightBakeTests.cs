//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The light bake (LightBaker, BakeCharts, BakeProbes, LevelBakeFile; docs/BakedLight.md)
//  on scenes whose light is known: an open plane sees the whole sky, a closed box none of it, a
//  red wall reddens the floor beside it, a lamp behind a wall reaches nothing; tiles side by side
//  agree along their joint; a texel buried under a wall never darkens the floor at its foot; the
//  probes keep a dark room dark through a thin wall; any number of threads gives the same file;
//  the file gives back what was baked, and lights a level whose pieces moved since.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LightBakeTests
{
    private static readonly Vector3 Grey = new(0.6f), Red = new(0.9f, 0.1f, 0.1f);
    private static readonly BakeSettings Quick = BakeSettings.Draft with { FinalRays = 512, BounceRays = 128, LampRays = 16, ProbeRays = 256 };

    private static void Floor(BakeSceneBuilder b, string name, float x0, float z0, float x1, float z1, float y = 0f) =>
        b.Quad(name, new(x0, y, z0), new(x0, y, z1), new(x1, y, z1), new(x1, y, z0), Grey);

    private static BakeScene Keyed(BakeSceneBuilder b)
    {
        var scene = b.Build();
        for (var i = 0; i < scene.Instances.Length; i++)
        {
            var instance = scene.Instances[i];
            ulong key = 14695981039346656037;
            for (var v = instance.FirstVertex; v < instance.FirstVertex + instance.VertexCount; v++)
                for (var k = 0; k < 3; k++) key = (key ^ (uint)BitConverter.SingleToInt32Bits(scene.Position[v][k])) * 1099511628211;
            instance.Key = key;
        }
        scene.Key = scene.Instances.SelectMany(i => BitConverter.GetBytes(i.Key)).ToArray();
        return scene;
    }

    // A layer's light at a world point of an instance, as a bilinear read gives it.
    private static Vector3 At(BakeScene scene, BakeCharts charts, Vector3[] layer, string instance, Vector3 p, Vector3 n)
    {
        for (var t = 0; t < scene.TriangleCount; t++)
        {
            if (scene.Instances[scene.TriangleInstance[t]].Name != instance || Vector3.Dot(scene.Normal[scene.Index[t * 3]], n) < 0.9f) continue;
            var chart = charts.Charts[charts.TriangleChart[t]];
            var c = charts.Coordinate(chart, p);
            if (c.X < -0.01f || c.Y < -0.01f || c.X > chart.Width - 0.99f || c.Y > chart.Height - 0.99f) continue;
            int x = Math.Clamp((int)c.X, 0, chart.Width - 2), y = Math.Clamp((int)c.Y, 0, chart.Height - 2);
            float fx = c.X - x, fy = c.Y - y;
            Vector3 L(int i, int j) => layer[chart.FirstTexel + (y + j) * chart.Width + x + i];
            return Vector3.Lerp(Vector3.Lerp(L(0, 0), L(1, 0), fx), Vector3.Lerp(L(0, 1), L(1, 1), fx), fy);
        }
        throw new InvalidOperationException($"no chart of {instance} at {p}");
    }

    private static Vector4 MaskAt(BakeScene scene, BakeResult r, string instance, Vector3 p) =>
        new(At(scene, r.Charts, r.Mask.Select(m => new Vector3((m & 255) / 255f, (m >> 8 & 255) / 255f, (m >> 16 & 255) / 255f)).ToArray(), instance, p, Vector3.UnitY), 0f);

    [Fact]
    public void AnOpenPlaneSeesTheWholeSky()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "floor", -4, -4, 4, 4);
        var scene = b.Build();
        scene.SkyHorizon = new(0.9f, 0.8f, 0.7f);
        scene.SkyZenith = new(0.1f, 0.4f, 0.8f);
        var r = LightBaker.Bake(scene, Quick);
        for (var i = 0; i < r.Sky.Length; i++)
        {
            if (r.Charts.TexelTriangle[i] < 0) continue;
            Assert.InRange(r.Sky[i].X, 0.99f, 1.01f);
            Assert.InRange(r.Sky[i].Z, 0.99f, 1.01f);
            Assert.Equal(Vector3.Zero, r.Sun[i]);
            Assert.Equal(Vector3.Zero, r.Lamp[i]);
        }
    }

    [Fact]
    public void AClosedBoxSeesNone()
    {
        var b = new BakeSceneBuilder();
        b.Box("room", new(-2, 0, -2), new(2, 3, 2), Grey, inward: true);
        var r = LightBaker.Bake(b.Build(), Quick);
        Assert.Contains(true, r.Valid);
        Assert.All(r.Sky, s => Assert.Equal(Vector3.Zero, s));
        Assert.All(r.Sun, s => Assert.Equal(Vector3.Zero, s));
    }

    [Fact]
    public void ARedWallReddensTheFloorBesideIt()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "floor", 0, -4, 6, 4);
        b.Quad("wall", new(0, 0, 4), new(0, 0, -4), new(0, 3, -4), new(0, 3, 4), Red);
        var scene = b.Build();
        scene.SunDirection = Vector3.Normalize(new Vector3(-1, -1, 0));     // onto the wall and the floor
        var r = LightBaker.Bake(scene, Quick);
        var near = At(scene, r.Charts, r.Sun, "floor", new(0.4f, 0, 0), Vector3.UnitY);
        var far = At(scene, r.Charts, r.Sun, "floor", new(5f, 0, 0), Vector3.UnitY);
        Assert.True(near.X > 0.1f && near.X > near.Y * 10f, $"near the wall {near}");
        Assert.True(near.X > far.X * 4f, $"near {near}, far {far}");
        // And the red sky light off it too, where the wall hides half the sky.
        var sky = At(scene, r.Charts, r.Sky, "floor", new(0.4f, 0, 0), Vector3.UnitY);
        Assert.InRange(sky.Y, 0.45f, 0.7f);
        Assert.True(sky.X > sky.Y + 0.1f, $"{sky}");
    }

    private static BakeScene LampAndWall()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "floor", -4, -4, 4, 4);
        b.Box("wall", new(-0.1f, 0, -6), new(0.1f, 6, 6), Grey);
        b.Lamp(new(1.5f, 1.5f, 0), 5f, new(1f, 0.6f, 0.3f));
        var scene = b.Build();
        scene.SkyHorizon = scene.SkyZenith = Vector3.One;
        scene.Walkable = [new(-3, 0, -3), new(3, 0, 3), new(0, 0, 0)];
        return scene;
    }

    [Fact]
    public void ALampBehindAWallReachesNothing()
    {
        var scene = LampAndWall();
        var r = LightBaker.Bake(scene, Quick);
        var channel = r.LampChannel[0];
        Assert.InRange(channel, 0, 3);
        Assert.Equal(1f, MaskAt(scene, r, "floor", new(1.5f, 0, 0))[channel], 3);
        for (var x = -2.5f; x < -0.15f; x += 0.1f)
            Assert.Equal(0f, MaskAt(scene, r, "floor", new(x, 0, 0))[channel], 3);
        // Nothing it lights shows on that side either, but for what goes over the wall (nothing is there).
        Assert.True(At(scene, r.Charts, r.Lamp, "floor", new(-1, 0, 0), Vector3.UnitY).X < 1e-4f);
        Assert.True(At(scene, r.Charts, r.Lamp, "floor", new(0.3f, 0, 0), Vector3.UnitY).X > 0.01f);

        var light = BakedLight.Make(r, BakeLook.Defaults);
        Span<Vector3> cube = stackalloc Vector3[6];
        Assert.True(light.SampleCube(new(1.2f, 1, 0.3f), cube, out var lit));
        Assert.True(lit[channel] > 0.95f, $"{lit}");
        Assert.True(light.SampleCube(new(-0.6f, 1, 0.3f), cube, out var dark));
        Assert.True(dark[channel] < 0.05f, $"{dark}");
    }

    [Fact]
    public void AProbeInADarkRoomSeesNoLightThroughAThinWall()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "ground", -8, -8, 8, 8);
        // Walls into each other, the ground and the roof: no joint for a ray to slip through. A wall
        // needs two texels of thickness, or the roof's texels over it mix the two sides.
        b.Box("roof", new(-0.02f, 3, -3.02f), new(4.02f, 3.1f, 3.02f), Grey);
        b.Box("west", new(0, -0.2f, -3), new(0.25f, 3.05f, 3), Grey);
        b.Box("east", new(3.75f, -0.2f, -3), new(4, 3.05f, 3), Grey);
        b.Box("north", new(0.05f, -0.2f, -3.01f), new(3.95f, 3.05f, -2.75f), Grey);
        b.Box("south", new(0.05f, -0.2f, 2.75f), new(3.95f, 3.05f, 3.01f), Grey);
        var scene = b.Build();
        scene.Walkable = [new(-6, 0, -6), new(6, 0, 6)];
        var light = BakedLight.Make(LightBaker.Bake(scene, Quick with { Texel = 0.1f }), BakeLook.Defaults with { MinLight = 0f });
        Span<Vector3> cube = stackalloc Vector3[6];
        for (var x = 0.35f; x < 3.7f; x += 0.25f)
            for (var y = 0.3f; y < 2.8f; y += 0.5f)
            {
                Assert.True(light.SampleCube(new(x, y, 0.2f), cube, out _));
                foreach (var side in cube) Assert.True(side.X < 0.02f, $"{side} at {x} {y}");
            }
        Assert.True(light.SampleCube(new(-0.4f, 1, 0.2f), cube, out _));
        Assert.True(cube[2].X > 0.4f, $"outside, from above: {cube[2]}");
    }

    [Fact]
    public void TilesSideBySideAgreeAlongTheirJoint()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "left", -3, -3, 0.37f, 3);     // the joint is on no lattice line
        Floor(b, "right", 0.37f, -3, 3, 3);
        b.Box("block", new(-0.5f, 0.4f, -0.5f), new(1.1f, 1f, 0.8f), Red);
        var scene = b.Build();
        scene.SunDirection = Vector3.Normalize(new Vector3(0.4f, -1, 0.2f));
        var r = LightBaker.Bake(scene, Quick);
        for (var z = -2.5f; z < 2.5f; z += 0.13f)
            foreach (var layer in new[] { r.Sky, r.Sun })
            {
                var a = At(scene, r.Charts, layer, "left", new(0.37f, 0, z), Vector3.UnitY);
                var c = At(scene, r.Charts, layer, "right", new(0.37f, 0, z), Vector3.UnitY);
                Assert.True((a - c).Length() < 1e-3f, $"{a} and {c} at z {z}");
            }
    }

    [Fact]
    public void ABuriedTexelNeverDarkensTheFloorAtAWallsFoot()
    {
        var b = new BakeSceneBuilder();
        Floor(b, "floor", -3, -3, 3, 3);
        b.Box("wall", new(-3, -0.5f, 0.07f), new(3, 2, 1.13f), Grey);
        var scene = b.Build();
        var r = LightBaker.Bake(scene, Quick);
        Assert.True(r.Stats.TexelsInside > 0);
        // Half the sky and the wall's own bounce, all the way to it.
        for (var z = -0.5f; z <= 0.07f; z += 0.03f)
            Assert.InRange(At(scene, r.Charts, r.Sky, "floor", new(0.2f, 0, z), Vector3.UnitY).Y, 0.5f, 0.85f);
    }

    private static BakeSceneBuilder Yard(float crateX)
    {
        var b = new BakeSceneBuilder();
        Floor(b, "floor", -4, -4, 4, 4);
        b.Box("crate", new(crateX, 0, -0.5f), new(crateX + 1, 1, 0.5f), Red);
        b.Box("pillar", new(-2, 0, -2), new(-1.5f, 3, -1.5f), Grey);
        b.Lamp(new(0, 2, 2), 4f, new(1f, 0.6f, 0.3f));
        b.Quad("ember", new(2, 0.02f, 2), new(2, 0.02f, 2.4f), new(2.4f, 0.02f, 2.4f), new(2.4f, 0.02f, 2), new(1f, 0.5f, 0.1f), 1.5f);
        return b;
    }

    private static byte[] File(BakeScene scene, BakeSettings settings)
    {
        var stream = new MemoryStream();
        LevelBakeFile.Write(stream, scene, LightBaker.Bake(scene, settings));
        return stream.ToArray();
    }

    [Fact]
    public void AnyNumberOfThreadsGivesTheSameFile()
    {
        var one = File(Keyed(Yard(0.5f)), Quick with { MaxThreads = 1 });
        Assert.Equal(one, File(Keyed(Yard(0.5f)), Quick with { MaxThreads = 7 }));
        Assert.Equal(one, File(Keyed(Yard(0.5f)), Quick));
    }

    // `bake --compare` (LevelBakeCompare): what another machine's rounding does passes, a real difference
    // doesn't, however small a part of the level it is.
    [Fact]
    public void ComparingTwoBakesFindsWhatAPlayerWouldSee()
    {
        var scene = Keyed(Yard(0.5f));
        var world = LevelBake.PreviewWorld(LevelEnvironment.Defaults);
        LevelBakeCompare Compare(byte[] a, byte[] b) => LevelBakeCompare.Run(scene, BakeLook.Defaults, world,
            LevelBakeFile.Read(new MemoryStream(a)), LevelBakeFile.Read(new MemoryStream(b)));
        byte[] Bake(Func<Vector3, int, Vector3>? sky = null, BakeSettings? settings = null)
        {
            var result = LightBaker.Bake(scene, settings ?? Quick);
            if (sky != null)
                for (var i = 0; i < result.Sky.Length; i++) result.Sky[i] = sky(result.Sky[i], i);
            var stream = new MemoryStream();
            LevelBakeFile.Write(stream, scene, result);
            return stream.ToArray();
        }

        var one = Bake();
        var itself = Compare(one, one);
        Assert.True(itself.Same);
        Assert.True(itself.Seen.Count > 1000 && itself.Probes.Count > 0, $"{itself.Seen} {itself.Probes}");
        Assert.Equal(0f, MathF.Max(itself.Seen.Largest, itself.Probes.Largest));

        var rounding = Compare(one, Bake((v, i) => v * (i % 2 == 0 ? 1.00001f : 0.99999f)));
        Assert.True(rounding.Same, $"{rounding.Seen}");

        var draft = Compare(one, Bake(settings: Quick with { FinalRays = 64, BounceRays = 32 }));
        Assert.False(draft.Same, $"{draft.Seen}");

        // One texel of the open floor gone dark, and it says where.
        var fit = LevelBakeFile.Read(new MemoryStream(one)).Fit(scene);
        var floor = Array.FindIndex(fit.Charts.Charts, c => scene.Instances[c.Instance].Name == "floor");
        var chart = fit.Charts.Charts[floor];
        var spot = chart.FirstTexel + 3 * chart.Width + 3;
        var spotted = Compare(one, Bake((v, i) => i == spot ? Vector3.Zero : v));
        Assert.False(spotted.Same);
        Assert.StartsWith("floor at ", spotted.Seen.Where);
        Assert.InRange(spotted.Seen.OverFar, 1, 9);
    }

    [Fact]
    public void AnEmberLightsTheFloorBesideIt()
    {
        var scene = Keyed(Yard(0.5f));
        var r = LightBaker.Bake(scene, Quick with { LampFixture = 0.2f });
        // A glowing face up from the floor lights what stands over it, not the floor beside it in its plane.
        var crate = At(scene, r.Charts, r.Lamp, "pillar", new(-1.5f, 1, -1.75f), Vector3.UnitX);
        Assert.True(crate.X > 0f && crate.X > crate.Z, $"{crate}");
    }

    [Fact]
    public void TheFileGivesBackWhatWasBaked()
    {
        var scene = Keyed(Yard(0.5f));
        var baked = LightBaker.Bake(scene, Quick);
        var stream = new MemoryStream();
        LevelBakeFile.Write(stream, scene, baked);
        stream.Position = 0;
        var file = LevelBakeFile.Read(stream);
        var fit = file.Fit(scene);
        Assert.Equal(LevelBakeState.Current, fit.State);
        Assert.Empty(fit.Plain);
        Assert.Equal(0, fit.Gone);
        Assert.Equal(baked.LampChannel, fit.LampChannel);
        for (var i = 0; i < fit.Sky.Length; i++)
        {
            if (baked.Charts.TexelTriangle[i] < 0) continue;
            Assert.Equal(baked.Mask[i], fit.Mask[i]);
            foreach (var (a, c) in new[] { (baked.Sky[i], fit.Sky[i]), (baked.Sun[i], fit.Sun[i]), (baked.Lamp[i], fit.Lamp[i]) })
                Assert.True((BakeScene.Display(a) - BakeScene.Display(c)).Length() < 0.002f, $"{a} {c}");
        }
        for (var i = 0; i < baked.Probes.Count; i++)
        {
            Assert.Equal(baked.Probes.Valid[i], file.Probes.Valid[i]);
            Assert.Equal(baked.Probes.Mask[i], file.Probes.Mask[i]);
        }
        Assert.Equal(baked.Probes.Depth, file.Probes.Depth);
    }

    // What is baked, the game can load: the same limits on both sides, and a size for nothing at all.
    [Fact]
    public void ABakeTheGameCouldNotLoadIsRefused()
    {
        Assert.Equal(LevelBakedLight.MaxSide, BakeCharts.MaxSide);
        Assert.Equal(LevelBakedLight.MaxProbes, BakeProbes.MaxCount);

        var b = new BakeSceneBuilder();
        for (var i = 0; i < 80; i++) Floor(b, $"floor{i}", -100, -100, 100, 100, i);
        Assert.Contains("light texture", Assert.Throws<InvalidDataException>(() => BakeCharts.Build(b.Build(), 0.1f)).Message);

        var scene = new BakeSceneBuilder().Build();
        scene.Walkable = [new(-200, 0, -200), new(200, 60, 200)];
        Assert.Contains("probes", Assert.Throws<InvalidDataException>(() => BakeProbes.Layout(scene, BakeSettings.Draft)).Message);

        var empty = LevelBakeFile.Read(new MemoryStream(File(Keyed(new BakeSceneBuilder()), Quick)));
        var fit = empty.Fit(Keyed(new BakeSceneBuilder()));
        Assert.Null(LevelBakedLight.TextureProblem(fit.Charts.AtlasWidth, fit.Charts.AtlasHeight));
        Assert.Null(LevelBakedLight.ProbesProblem(empty.Probes.X, empty.Probes.Y, empty.Probes.Z, empty.Probes.Spacing));
    }

    [Fact]
    public void ADamagedFileIsRefused()
    {
        var good = File(Keyed(Yard(0.5f)), Quick);
        static LevelBakeFile Read(byte[] bytes) => LevelBakeFile.Read(new MemoryStream(bytes));
        Assert.NotEmpty(Read(good).Pieces);

        foreach (var at in new[] { 12, good.Length / 3, good.Length / 2, good.Length - 40, good.Length - 1 })
        {
            var flipped = (byte[])good.Clone();
            flipped[at] ^= 0x10;
            Assert.Contains("damaged", Assert.Throws<InvalidDataException>(() => Read(flipped)).Message);
        }
        foreach (var length in new[] { 0, 5, 8, 30, good.Length / 2, good.Length - 1 })
            Assert.Throws<InvalidDataException>(() => Read(good[..length]));

        // The numbers in it are not trusted either, though the hash is right: every field of the
        // header and the first section's, set to what no file has.
        var key = 13 + good[12];            // magic, format, baker, key; then texel, draft, the first section's two lengths
        foreach (var value in new[] { -1, int.MinValue, int.MaxValue, 0 })
            foreach (var at in new[] { key, key + 5, key + 9 })
                Assert.Throws<InvalidDataException>(() => Read(Sealed(good, at, BitConverter.GetBytes(value))));
    }

    // Anything at all in the packed bytes: a file, or InvalidDataException; nothing else comes out.
    [Fact]
    public void ScrambledNumbersNeverLeadFurtherThanARefusal()
    {
        var good = File(Keyed(Yard(0.5f)), Quick);
        var random = new Random(3);
        var refused = 0;
        for (var i = 0; i < 300; i++)
        {
            // Mostly the start, where the counts are.
            var at = 8 + random.Next(i < 200 ? 400 : good.Length - 48);
            try
            {
                LevelBakeFile.Read(new MemoryStream(Sealed(good, at, [(byte)random.Next(256)])));
            }
            catch (InvalidDataException)
            {
                refused++;
            }
        }
        Assert.True(refused > 20, $"{refused} refused");
    }

    // The file with some bytes changed and its hash made right again.
    private static byte[] Sealed(byte[] file, int at, byte[] bytes)
    {
        var changed = (byte[])file.Clone();
        bytes.CopyTo(changed, at);
        System.Security.Cryptography.SHA256.HashData(changed.AsSpan(0, changed.Length - 32)).CopyTo(changed, changed.Length - 32);
        return changed;
    }

    [Fact]
    public void AMovedPieceIsLitByTheProbesAndTheRestKeepTheirLight()
    {
        var before = Keyed(Yard(0.5f));
        var stream = new MemoryStream(File(before, Quick));
        var file = LevelBakeFile.Read(stream);
        var kept = file.Fit(before);
        var after = Keyed(Yard(1.7f));
        var fit = file.Fit(after);
        Assert.Equal(LevelBakeState.Stale, fit.State);
        Assert.Equal(["crate"], fit.Plain);
        Assert.Equal(1, fit.Gone);
        Assert.Equal(At(before, kept.Charts, kept.Sky, "floor", new(-2, 0, 1), Vector3.UnitY), At(after, fit.Charts, fit.Sky, "floor", new(-2, 0, 1), Vector3.UnitY));
        // Open air about it: light, not black, on every face that shows.
        Assert.InRange(At(after, fit.Charts, fit.Sky, "crate", new(2.2f, 1, 0), Vector3.UnitY).Y, 0.7f, 1.1f);
        Assert.InRange(At(after, fit.Charts, fit.Sky, "crate", new(2.7f, 0.6f, 0), Vector3.UnitX).Y, 0.3f, 1f);
        Assert.All(fit.Charts.Charts, c => Assert.True(c.X + c.Width <= fit.Charts.AtlasWidth && c.Y + c.Height <= fit.Charts.AtlasHeight));
    }

    [Fact]
    public void ABakeStopsWhenAskedAndSaysHowFarItIs()
    {
        var cancel = new CancellationTokenSource();
        var last = -1f;
        var scene = Keyed(Yard(0.5f));
        var progress = new Progress(p =>
        {
            Assert.True(p.Fraction >= last - 1e-3f, $"{p.Stage} went back from {last} to {p.Fraction}");
            last = MathF.Max(last, p.Fraction);
            if (p.Stage == "final gather") cancel.Cancel();
        });
        Assert.ThrowsAny<OperationCanceledException>(() => LightBaker.Bake(scene, Quick with { MaxThreads = 1 }, progress, cancel.Token));
        Assert.InRange(last, 0.1f, 0.9f);
    }

    private sealed class Progress(Action<BakeProgress> report) : IProgress<BakeProgress>
    {
        public void Report(BakeProgress value) => report(value);
    }

    [Fact]
    public void TheLookIsTodaysAmbientInTheOpenAndNeverBelowItsMinimum()
    {
        var look = BakeLook.Defaults with { AmbientUp = new(0.6f, 0.65f, 0.75f), SkyStrength = 1f, MinLight = 0f };
        Assert.True((look.Compose(Vector3.One, Vector3.Zero, Vector3.Zero) - look.AmbientUp).Length() < 1e-4f);
        look.MinLight = 0.5f;
        var dark = look.Compose(Vector3.Zero, Vector3.Zero, Vector3.Zero);
        Assert.True((dark - look.AmbientUp * 0.5f).Length() < 1e-4f, $"{dark}");
        var previous = 0f;
        for (var s = 0f; s <= 1f; s += 0.02f)
        {
            var l = BakeScene.Luma(look.Compose(new Vector3(s), Vector3.Zero, Vector3.Zero));
            Assert.True(l >= previous);
            previous = l;
        }
    }

    [Fact]
    public void FiveLampsInOnePlaceShareOneChannel()
    {
        var all = new long[25];
        Array.Fill(all, 10);
        all[3 * 5 + 4] = all[4 * 5 + 3] = 1;
        var channels = LightBaker.Channels(all, 5, out var shared);
        Assert.Equal(1, shared);
        Assert.Equal(4, channels.Distinct().Count());
        Assert.Equal(channels[3], channels[4]);
    }

    [Fact]
    public void LampsThatShareAChannelLeaveNoSeam()
    {
        // Six lamps over one floor, a wall between two of them: more than there are channels.
        var b = new BakeSceneBuilder();
        Floor(b, "floor", -4, -4, 4, 4);
        b.Box("wall", new(-0.1f, 0, -4), new(0.1f, 3, 0), Grey);
        for (var i = 0; i < 6; i++) b.Lamp(new(-2.5f + i, 1.5f, 2.5f - i % 2), 7f, new(1f, 0.8f, 0.6f));
        var scene = b.Build();
        var r = LightBaker.Bake(scene, Quick);
        Assert.True(r.Stats.LampChannelsShared > 0);
        // In front of the wall every lamp is seen: each channel is whole, whoever is nearer.
        for (var x = -3f; x <= 3f; x += 0.25f)
        {
            var seen = MaskAt(scene, r, "floor", new(x, 0, 1.5f));
            Assert.True(seen.X > 0.97f && seen.Y > 0.97f && seen.Z > 0.97f, $"{x}: {seen}");
        }
        // Behind it a shared channel goes over from one lamp's shadow to the next without a jump.
        var last = MaskAt(scene, r, "floor", new(0.6f, 0, -2f));
        for (var x = 0.7f; x <= 3f; x += 0.1f)
        {
            var seen = MaskAt(scene, r, "floor", new(x, 0, -2f));
            Assert.True((seen - last).Length() < 0.6f, $"{x}: {last} to {seen}");
            last = seen;
        }
    }
}
