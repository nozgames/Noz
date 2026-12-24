//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native `.level` format (docs/LevelFormat.md): the text reads and writes back byte for
//  byte, transforms compose exactly at quarter turns, what an import can skip is a located
//  diagnostic, and LevelAssembly places pieces, clips, entities, markers, lights and the
//  environment. ProjectLevels reads every .level of the host project the tests sit in, when
//  there is one.
//

using System.Numerics;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelFileTests
{
    private const string Sample = """
        version 1
        environment {
            sky_horizon 0.9 0.7 0.5
            fog_start 22
            ambient_up 0.5
            tonemap hue
            sun_direction 0 -1 -1
            sun_intensity 1.05
        }
        group kit {
            mesh wall_1 asset=wall_4 { position 2 0 -16; yaw 90 }
            mesh rubble asset=rubble_a collide=#false { position -19.2 2.9473667 11.3; yaw 20; scale 1.5 }
            mesh tilted asset=wall_4 { position 0 1 0; rotation 10 20 30 }
        }
        group collision locked=#true {
            clip ceiling kind=clip { position 0 13.25 0; size 42 0.5 44 }
        }
        entity barrel_1 asset=barrel { position 3 0 -3; props fuse_ms=1500 }
        marker room type=cube { position 0 5 0; size 20 5 21; props enemies=32 mix=grunt:50,sapper:12 }
        marker spawn_1 type=arrows { position -3 0 8; yaw 180; size 0.5 0.5 0.5 }
        light lamp_1 { position -7.5 2.2 -19.5; color 1 0.72 0.42; radius 6; intensity 0.9; flicker 0.1 }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    [Fact]
    public void ItWritesBackAsItReads()
    {
        var text = Lf(Sample);
        var level = LevelFile.Parse(text, "test.level");
        Assert.Empty(level.Diagnostics);
        Assert.Equal(text, level.Write());
        Assert.Equal(10, level.All.Count());
        var rubble = level.Find("rubble")!;
        Assert.Equal(LevelObjectKind.Mesh, rubble.Kind);
        Assert.Equal("rubble_a", rubble.Asset);
        Assert.False(rubble.Collide);
        Assert.Equal(new Vector3(1.5f), rubble.Scale);
        Assert.Equal(LevelCollisionKind.Clip, level.Find("ceiling")!.ClipKind);
        Assert.True(level.Objects.Single(o => o.Name == "collision").Locked);
        Assert.Equal("cube", level.Find("room")!.MarkerType);
        Assert.Equal(["enemies=32", "mix=grunt:50,sapper:12"], level.Find("room")!.PropertyText().Select(p => $"{p.Key}={p.Value}"));
    }

    [Fact]
    public void QuarterTurnsAreExact()
    {
        var m = LevelFile.Compose(new Vector3(2, 0, -16), 90f, null, Vector3.One);
        // A yaw of 90 degrees turns -Z (the facing at 0) to -X, counter-clockwise from above.
        Assert.Equal(new Vector3(-1, 0, 0), Vector3.TransformNormal(-Vector3.UnitZ, m));
        Assert.Equal(new Vector3(2, 0, -17), Vector3.Transform(new Vector3(1, 0, 0), m));
        foreach (var yaw in new[] { -270f, -180f, 180f, 270f, 360f, 450f })
        {
            var r = LevelFile.RotationMatrix(yaw, null);
            foreach (var v in new[] { r.M11, r.M13, r.M31, r.M33 })
                Assert.True(v is 0f or 1f or -1f, $"yaw {yaw}: {v}");
        }
        // rotation 0 y 0 is yaw y; XYZ Euler applies X, then Y, then Z.
        Assert.Equal(LevelFile.RotationMatrix(37f, null), LevelFile.RotationMatrix(0f, new Vector3(0, 37f, 0)));
        var xyz = LevelFile.RotationMatrix(0f, new Vector3(10, 20, 30));
        var expected = Matrix4x4.CreateRotationX(MathF.PI * 10 / 180) * Matrix4x4.CreateRotationY(MathF.PI * 20 / 180) *
                       Matrix4x4.CreateRotationZ(MathF.PI * 30 / 180);
        for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
                Assert.True(MathF.Abs(xyz[i, j] - expected[i, j]) < 1e-6f);
        Assert.Equal(-90f, LevelMarker.YawFromRotation(LevelFile.Orientation(-90f, null)), 3);
    }

    [Fact]
    public void WhatAnImportSkipsIsADiagnostic()
    {
        var level = LevelFile.Parse(Lf("""
            version 1
            environment {
                fog_start 22
                fog_strat 10
                fog_color 1 2
            }
            mesh a asset=x piece=y { position 0 0 0; wobble 1 }
            mesh a asset=x { position 1 0 0 }
            clip b kind=lava { position 0 0 0; size 1 1 1 }
            clip c kind=solid { position 0 0 0; size 0 1 1 }
            portal d
            marker e { position 0 0 0; yaw 90; rotation 0 45 0 }

            """), "test.level");
        var messages = level.Diagnostics.Select(d => d.Message).ToList();
        Assert.Contains(messages, m => m.Contains("fog_strat"));
        Assert.Contains(messages, m => m.Contains("fog_color"));
        Assert.Contains(messages, m => m.Contains("wobble"));
        Assert.Contains(messages, m => m.Contains("property `piece` is ignored"));
        Assert.Contains(messages, m => m.Contains("already used"));
        Assert.Contains(messages, m => m.Contains("lava"));
        Assert.Contains(messages, m => m.Contains("isn't positive"));
        Assert.Contains(messages, m => m.Contains("portal"));
        Assert.Contains(messages, m => m.Contains("both yaw and rotation"));
        Assert.All(level.Diagnostics, d => Assert.True(d.Line > 0));
        Assert.Equal(["a", "e"], level.All.Select(o => o.Name));
        Assert.Single(level.Environment!);

        var missing = Assert.Throws<KdlException>(() => LevelFile.Parse("version 1\nmesh a { position 0 0 0 }\n", "test.level"));
        Assert.Equal(2, missing.Line);
        Assert.Throws<KdlException>(() => LevelFile.Parse("version 1\nclip a { position 0 0 0 }\n", "test.level"));
        Assert.Throws<KdlException>(() => LevelFile.Parse("version 1\nmesh a asset=x { position 0 0 }\n", "test.level"));
    }

    [Fact]
    public void ClipsAreClosedBoxesWoundOutward()
    {
        var level = LevelFile.Parse(Lf(Sample), "test.level");
        var node = LevelAssembly.ClipNode(level.Find("ceiling")!);
        Assert.Equal("clip", node.Extras["noz_collision"]);
        Assert.Equal(36, node.Indices!.Length);
        var centre = new Vector3(0, 13.25f, 0);
        var area = 0f;
        for (var i = 0; i < 36; i += 3)
        {
            Vector3 a = node.Vertices![node.Indices[i]].Position, b = node.Vertices[node.Indices[i + 1]].Position, c = node.Vertices[node.Indices[i + 2]].Position;
            var cross = Vector3.Cross(b - a, c - a);
            Assert.True(Vector3.Dot(cross, (a + b + c) / 3f - centre) > 0, $"triangle {i / 3} faces in");
            area += cross.Length() / 2f;
        }
        Assert.Equal(2 * (42 * 0.5f + 42 * 44 + 0.5f * 44), area, 2);
        Assert.Equal(new Vector3(-21, 13, -22), node.Vertices!.Aggregate(new Vector3(float.MaxValue), (m, v) => Vector3.Min(m, v.Position)));
    }

    [Fact]
    public void TheEnvironmentReadsLikeABlends()
    {
        var level = LevelFile.Parse(Lf(Sample), "test.level");
        var result = LevelAssembly.Assemble(level, _ => null, _ => null);
        var e = result.Environment;
        Assert.True(e.Enabled);
        Assert.Equal(new Vector3(0.9f, 0.7f, 0.5f), e.SkyHorizon);
        Assert.Equal(e.SkyHorizon, e.FogColor);          // fog_color defaults to the horizon
        Assert.Equal(22f, e.FogStart);
        Assert.Equal(new Vector3(0.5f), e.AmbientUp);     // one number: gray
        Assert.Equal(LevelTonemap.Hue, e.Tonemap);
        Assert.Equal(Vector3.Normalize(new Vector3(0, -1, -1)), e.SunDirection);
        Assert.Equal(1.05f, e.SunIntensity);
        Assert.Equal(1.5f, e.SunSize);

        var light = Assert.Single(result.Lights);
        Assert.Equal(new Vector3(-7.5f, 2.2f, -19.5f), light.Position);
        Assert.Equal(6f, light.Radius);
        Assert.Equal(0.1f, light.Flicker);
        var marker = result.Markers.Single(m => m.Name == "room");
        Assert.Equal("CUBE", marker.EmptyType);
        Assert.Equal(new Vector3(20, 5, 21), marker.HalfExtents);
        Assert.Equal("enemies=32\nmix=grunt:50,sapper:12", marker.Properties);
        Assert.Equal(180f, MathF.Abs(result.Markers.Single(m => m.Name == "spawn_1").Yaw), 3);
        // Pieces and entities nobody provides are reported and left out.
        Assert.Equal(4, result.Warnings.Count);
    }

    [Fact]
    public void PiecesArePlacedWithTheInstancesMatrix()
    {
        var box = LevelAssembly.ClipNode(new LevelObject { Kind = LevelObjectKind.Clip, Name = "x", Position = new Vector3(1, 0.5f, 0) });
        var render = new ImportedSceneNode
        {
            Name = "wall@wall_4", World = box.World, Extras = new Dictionary<string, string> { ["noshadow"] = "1" },
            Vertices = box.Vertices, Indices = box.Indices,
        };
        var collision = new ImportedSceneNode
        {
            Name = "wall_col@wall_4", World = box.World, Extras = new Dictionary<string, string> { ["noz_collision"] = "solid" },
            Vertices = box.Vertices, Indices = box.Indices,
        };
        var piece = new ScenePiece
        {
            Name = "wall_4", Library = "wall_4.mesh", Nodes = [render, collision],
            Lights = [new LevelLight { Type = LevelLightType.Point, Position = new Vector3(0, 2, 0), Radius = 3, Intensity = 1 }],
            Entities = [],
        };
        var level = LevelFile.Parse(Lf("""
            version 1
            mesh a asset=wall_4 { position 10 0 0; yaw 90; props tag=7 }
            mesh b asset=wall_4 collide=#false { position 0 0 0 }

            """), "test.level");
        var result = LevelAssembly.Assemble(level, _ => piece, _ => null);
        Assert.Empty(result.Warnings);
        Assert.Equal(["wall@a", "wall_col@a", "wall@b"], result.Nodes.Select(n => n.Name));
        Assert.Equal("7", result.Nodes[0].Extras["tag"]);
        Assert.Equal("1", result.Nodes[0].Extras["noshadow"]);
        // The box around (1, 0.5, 0) turned 90 degrees about +Y lands around (10, 0.5, -1).
        var centre = result.Nodes[0].Vertices!.Aggregate(Vector3.Zero, (s, v) => s + v.Position) / 8f;
        Assert.True(Vector3.Distance(new Vector3(10, 0.5f, -1), centre) < 1e-5f, centre.ToString());
        Assert.Equal(2, result.Lights.Count);
        Assert.Equal(new Vector3(10, 2, 0), result.Lights[0].Position);
    }

    [Fact]
    public void ProjectLevels()
    {
        var dir = EngineFolder.Game;
        if (dir == null) return;
        foreach (var file in Directory.GetFiles(Path.Combine(dir, "assets"), "*" + LevelFile.Extension, SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var level = LevelFile.Parse(text, file);
            Assert.True(level.Diagnostics.Count == 0, string.Join("\n", level.Diagnostics));
            Assert.True(text == level.Write(), $"{file} does not write back as it reads");
        }
    }}
