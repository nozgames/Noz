//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A light bake in the level asset (LevelBakePack, Level3D version 10, LevelBakedLight;
//  docs/BakedLight.md): every drawn vertex's place in the light texture reads the light
//  that was baked there, the game's probe sampler says what the bake's own does, cloth gets its
//  light from the probes, and a level without a bake is written as before, byte for byte.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class LevelBakePackTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("noz_bakepack").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static ImportedSceneNode Box(string name, Vector3 min, Vector3 max, Vector3 color, bool cloth = false, string? collision = null)
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        for (var axis = 0; axis < 3; axis++)
            for (var side = 0; side < 2; side++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                var normal = Vector3.Zero;
                normal[axis] = side == 0 ? -1f : 1f;
                var first = (uint)vertices.Count;
                for (var k = 0; k < 4; k++)
                {
                    var p = side == 0 ? min : max;
                    p[u] = k is 1 or 2 ? max[u] : min[u];
                    p[v] = k >= 2 ? max[v] : min[v];
                    vertices.Add(new MeshVertex3D(p, normal, default, new Vector2(0f, cloth ? -65536f : 0f), new Vector4(color, 1f)));
                }
                indices.AddRange(side == 0 ? [first, first + 2, first + 1, first, first + 3, first + 2] : [first, first + 1, first + 2, first, first + 2, first + 3]);
            }
        var extras = new Dictionary<string, string>();
        if (collision != null) extras["noz_collision"] = collision;
        return new ImportedSceneNode { Name = name, World = Matrix4x4.Identity, Extras = extras, Vertices = vertices.ToArray(), Indices = indices.ToArray() };
    }

    private static LevelAssemblyResult Yard(float crate)
    {
        var result = new LevelAssemblyResult { Environment = LevelEnvironment.Defaults };
        result.Environment.Enabled = true;
        result.Nodes.Add(Box("floor", new(-5, -0.2f, -5), new(5, 0, 5), new(0.6f, 0.55f, 0.5f)));
        result.Nodes.Add(Box("floor_col", new(-5, -0.2f, -5), new(5, 0, 5), Vector3.One, collision: "solid"));
        result.Nodes.Add(Box("wall", new(-5, 0, -3), new(5, 3, -2.6f), new(0.8f, 0.3f, 0.2f)));
        result.Nodes.Add(Box("crate", new(crate, 0, 0), new(crate + 1, 1, 1), new(0.5f)));
        result.Nodes.Add(Box("flag", new(-2, 1, -2.5f), new(-1, 2.5f, -2.48f), new(0.8f, 0.1f, 0.1f), cloth: true));
        result.Lights.Add(new LevelLight { Type = LevelLightType.Point, Position = new(2, 1.5f, 2), Radius = 5, Color = new(1, 0.7f, 0.4f), Intensity = 1 });
        return result;
    }

    private static LevelBuildResult Build(LevelAssemblyResult a, LevelBakePack? pack) =>
        LevelBuilder.BuildCollectionRules("yard", a.Nodes, null, [], a.Environment, a.Lights, LevelBuilder.NavConfig("", null), null, null, null, pack);

    private static Level3D Read(LevelBuildResult result) => Level3D.Read(new MemoryStream(result.Bytes), "yard");

    private string Bake(LevelAssemblyResult assembly)
    {
        var path = Path.Combine(_folder, "yard.level");
        var scene = LevelBakeInput.FromAssembly(path, assembly, LevelBuilder.NavConfig("", null)).Scene;
        using var stream = File.Create(LevelBakeFile.PathFor(path));
        LevelBakeFile.Write(stream, scene, LightBaker.Bake(scene, BakeSettings.Draft));
        return path;
    }

    private static LevelBakePack? Load(string path, LevelAssemblyResult assembly) =>
        LevelBakePack.Load(path, new LevelFile(), assembly, LevelBuilder.NavConfig("", null));

    [Fact]
    public void EveryVertexReadsTheLightBakedWhereItIs()
    {
        var path = Bake(Yard(1f));
        var input = LevelBakeInput.FromAssembly(path, Yard(1f), LevelBuilder.NavConfig("", null));
        var file = LevelBakeFile.Load(path)!;
        var light = file.Fit(input.Scene).Light(file.Probes, input.Look);

        var assembly = Yard(1f);
        var pack = Load(path, assembly)!;
        Assert.Equal(LevelBakeState.Current, pack.State);
        var result = Build(assembly, pack);
        var level = Read(result);
        var baked = level.Baked!;
        Assert.Equal(Level3D.BakedVersion, BitConverter.ToUInt16(result.Bytes, 8));
        Assert.Equal(light.Light, baked.Light);
        Assert.Equal(light.Mask, baked.Mask);
        Assert.Equal([0], baked.LampChannel);

        // Each triangle's corners land in one chart, and read what the bake says is there.
        var scene = input.Scene;
        Assert.Equal(scene.TriangleCount * 3, level.Indices.Length);
        var size = new Vector2(baked.Width, baked.Height);
        var checkedCorners = 0;
        for (var t = 0; t < scene.TriangleCount; t++)
        {
            var chart = light.Charts.Charts[light.Charts.TriangleChart[t]];
            for (var k = 0; k < 3; k++)
            {
                var p = scene.Position[scene.Index[t * 3 + k]];
                var expected = light.Charts.AtlasCoordinate(chart, p);
                var match = false;
                foreach (var v in level.Vertices)
                    match |= v.Position == p && Vector2.Distance(v.TexCoord1 * size, expected) < 0.01f;
                Assert.True(match, $"{scene.Instances[scene.TriangleInstance[t]].Name} {p} at {expected}");
                checkedCorners++;
            }
        }
        Assert.Equal(5 * 36 - 36, checkedCorners);
    }

    [Fact]
    public void TheGamesProbesSayWhatTheBakesDo()
    {
        var path = Bake(Yard(1f));
        var input = LevelBakeInput.FromAssembly(path, Yard(1f), LevelBuilder.NavConfig("", null));
        var file = LevelBakeFile.Load(path)!;
        var light = file.Fit(input.Scene).Light(file.Probes, input.Look);
        var assembly = Yard(1f);
        var baked = Read(Build(assembly, Load(path, assembly))).Baked!;

        var random = new Random(5);
        var a = new Vector3[6];
        var b = new Vector3[6];
        for (var i = 0; i < 2000; i++)
        {
            var p = new Vector3(random.NextSingle() * 14 - 7, random.NextSingle() * 6 - 1, random.NextSingle() * 14 - 7);
            var has = light.SampleCube(p, a, out var maskA);
            Assert.Equal(has, baked.Sample(p, b, out var maskB));
            Assert.True((maskA - maskB).Length() < 1e-4f, $"{p}: {maskA} {maskB}");
            for (var k = 0; k < 6; k++)
                Assert.True((a[k] - b[k]).Length() < 2e-3f, $"{p} side {k}: {a[k]} {b[k]}");     // half floats
        }
        Assert.False(baked.Sample(new Vector3(float.NaN, 0, 0), b, out _));
    }

    [Fact]
    public void WithoutABakeTheLevelIsWrittenAsBefore()
    {
        var path = Path.Combine(_folder, "bare.level");
        var assembly = Yard(1f);
        Assert.Null(Load(path, assembly));
        var result = Build(assembly, null);
        Assert.True(BitConverter.ToUInt16(result.Bytes, 8) < Level3D.BakedVersion);
        Assert.Equal(result.Bytes, Build(Yard(1f), null).Bytes);
        Assert.Null(Read(result).Baked);

        // What is no bake is left out, with a warning, and the level is the same.
        File.WriteAllText(LevelBakeFile.PathFor(path), "version https://git-lfs.github.com/spec/v1\n");
        var pack = Load(path, assembly)!;
        Assert.Equal((LevelBakeState.Unreadable, null), (pack.State, pack.Light));
        var without = Read(Build(assembly, pack));
        Assert.Null(without.Baked);
        Assert.Equal(Read(result).Vertices, without.Vertices);
    }

    [Fact]
    public void TheLightingFileIsTheLevelsNameWithItsOwnExtension()
    {
        Assert.Equal(Path.Combine(_folder, "ch1.old_yard.lighting"), LevelBakeFile.PathFor(Path.Combine(_folder, "ch1.old_yard.level")));
        Assert.False(File.Exists(Path.Combine(_folder, "yard.lighting")));
        Bake(Yard(1f));
        Assert.True(File.Exists(Path.Combine(_folder, "yard.lighting")));
    }

    [Fact]
    public void AGitLfsPointerIsRefusedByName()
    {
        var path = Path.Combine(_folder, "bare.level");
        File.WriteAllText(LevelBakeFile.PathFor(path), "version https://git-lfs.github.com/spec/v1\noid sha256:00\nsize 7947687\n");
        Assert.Contains("git lfs pull", Assert.Throws<InvalidDataException>(() => LevelBakeFile.Load(path)).Message);

        // `bake --check` says so and fails; it doesn't throw.
        File.WriteAllText(path, "level");
        Assert.Equal(1, LevelBakeCommand.Run(["--check", path], _folder, new EditorConfig(new PropertySet()), CancellationToken.None));
    }

    [Fact]
    public void AnAssetKnowsWhichBakeItHolds()
    {
        var path = Bake(Yard(1f));
        var assembly = Yard(1f);
        var asset = Path.Combine(_folder, "yard");
        File.WriteAllBytes(asset, Build(assembly, Load(path, assembly)).Bytes);
        Assert.True(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
        File.SetLastWriteTimeUtc(LevelBakeFile.PathFor(path), DateTime.UtcNow.AddDays(-3));       // another, older one put there
        Assert.False(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
        File.Delete(LevelBakeFile.PathFor(path));
        Assert.False(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
        File.WriteAllBytes(asset, Build(Yard(1f), null).Bytes);
        Assert.True(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));

        // One that can't be read: the asset holds nothing of it but knows it, until another comes.
        File.WriteAllText(LevelBakeFile.PathFor(path), "version https://git-lfs.github.com/spec/v1\n");
        Assert.False(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
        assembly = Yard(1f);
        File.WriteAllBytes(asset, Build(assembly, Load(path, assembly)).Bytes);
        Assert.True(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
        Bake(Yard(1f));
        Assert.False(LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(path)));
    }

    // Where players walk decides the texels' density and the probes: its collision is in the key,
    // in any order; what isn't walked on or into is not.
    [Fact]
    public void ChangedCollisionIsStaleAndMovedGameplayIsNot()
    {
        static byte[] Key(LevelAssemblyResult a, LevelNavConfig? nav = null) =>
            LevelBakeInput.FromAssembly("yard.level", a, nav ?? LevelBuilder.NavConfig("", null)).Scene.Key;
        var key = Key(Yard(1f));
        Assert.Equal(key, Key(Yard(1f)));

        var clip = Yard(1f);
        clip.Nodes.Add(Box("clip", new(-5, 0, 2), new(5, 3, 2.2f), Vector3.One, collision: "clip"));
        Assert.NotEqual(key, Key(clip));
        var order = Yard(1f);
        order.Nodes.Insert(0, clip.Nodes[^1]);
        Assert.Equal(Key(clip), Key(order));
        var taller = LevelBuilder.NavConfig("", null);
        taller.Settings.AgentRadius += 0.1f;
        Assert.NotEqual(key, Key(Yard(1f), taller));

        var gameplay = Yard(1f);
        gameplay.Nodes.Add(Box("playerclip", new(-5, 0, 2), new(5, 3, 2.2f), Vector3.One, collision: "playerclip"));     // monsters' mesh: not in it
        gameplay.Markers.Add(new LevelMarker { Name = "spawn_enemy_01", Position = new(2, 0, 2) });
        gameplay.Entities.Add(new LevelEntityRecord { Name = "keg" });
        var drops = LevelBuilder.NavConfig("", null);
        drops.Settings.AgentMaxDrop += 1f;
        Assert.Equal(key, Key(gameplay, drops));
    }

    [Fact]
    public void AMovedPieceIsStaleAndStillLit()
    {
        var path = Bake(Yard(1f));
        var assembly = Yard(-3f);
        var pack = Load(path, assembly)!;
        Assert.Equal(LevelBakeState.Stale, pack.State);
        Assert.Equal(1, pack.Plain);
        var level = Read(Build(assembly, pack));
        var baked = level.Baked!;
        foreach (var v in level.Vertices)
        {
            int x = (int)(v.TexCoord1.X * baked.Width), y = (int)(v.TexCoord1.Y * baked.Height);
            Assert.True(baked.Light[(y * baked.Width + x) * 4 + 1] > 40, $"dark at {v.Position}");
        }
    }
}
