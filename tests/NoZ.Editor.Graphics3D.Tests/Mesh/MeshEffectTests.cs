//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The effects a mesh carries (`effects { effect wisp "x.vfx3d" socket=effect }`,
//  docs/MeshFormat.md "Effects"): the format and its errors, the bindings (sockets, bones,
//  model space, a variant's parent's, a holder's props' as `<prop>/<effect>`), the EFCT chunk on
//  the Mesh and SkinnedMesh assets (left out without effects), a level's placed effects (Level3D
//  version 8, only with effects), the editor's edits (MeshEffectEdit) and the runtime player
//  (MeshEffectPlayer3D).
//

using System.Numerics;
using System.Text.RegularExpressions;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshEffectTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    private const string Looping = """emitter "a" { startLifetime 10; emission { rateOverTime 20 } }""";
    private const string OneShot = """
        emitter "a" {
            looping #false; duration 0.2; startLifetime 0.1; startSpeed 0
            emission { rateOverTime 0; burst { time 0; count 2 } }
        }
        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    // The props fixture with effects on the gun (a socket's, a bone's) and on the magazine (a
    // static prop: a socket's, model space); the holder's path.
    private static string Fixture(out string folder)
    {
        folder = MeshPropTests.NewFolder();
        var arms = MeshPropTests.WriteFixture(folder);
        Directory.CreateDirectory(Path.Combine(folder, "fx"));
        MeshPropTests.Write(folder, "fx/flash.vfx3d", OneShot);
        MeshPropTests.Write(folder, "fx/smoke.vfx3d", Looping);
        var gun = Lf(File.ReadAllText(Path.Combine(folder, "gun.mesh"))).Replace("props {",
            "effects {\n    effect flash \"fx/flash.vfx3d\" socket=muzzle { scale 0.5 }\n    effect smoke \"fx/smoke.vfx3d\" bone=mag { position 0 0.1 0 }\n}\nprops {");
        MeshPropTests.Write(folder, "gun.mesh", gun);
        var magazine = Lf(File.ReadAllText(Path.Combine(folder, "magazine.mesh"))) +
            "effects {\n    effect glint \"fx/flash.vfx3d\" socket=feed\n    effect fire \"fx/smoke.vfx3d\" { position 0 1 0 }\n}\n";
        MeshPropTests.Write(folder, "magazine.mesh", magazine);
        return arms;
    }

    // ---- the format ----

    [Fact]
    public void EffectsReadAndWriteBack()
    {
        Fixture(out var folder);
        var path = Path.Combine(folder, "gun.mesh");
        var mesh = MeshFile.Load(path);
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(["flash", "smoke"], mesh.Effects.Select(e => e.Name));
        var flash = mesh.Effects[0];
        Assert.Equal(("fx/flash.vfx3d", "muzzle", null, 0.5f), (flash.Path, flash.Socket, flash.Bone, flash.Scale));
        Assert.Equal(new Vector3(0, 0.1f, 0), mesh.Effects[1].Position);
        var written = Lf(mesh.Write());
        Assert.Contains("effects {\n    effect flash \"fx/flash.vfx3d\" socket=muzzle { scale 0.5 }\n    effect smoke \"fx/smoke.vfx3d\" bone=mag { position 0 0.1 0 }\n}\n", written);
        var again = MeshFile.Parse(written, path);
        Assert.Equal(written, Lf(again.Write()));
        // The static magazine writes them last.
        var magazine = MeshFile.Load(Path.Combine(folder, "magazine.mesh"));
        Assert.EndsWith("effect fire \"fx/smoke.vfx3d\" { position 0 1 0 }\n}\n", Lf(magazine.Write()));
        // A file without effects writes as it did.
        var plain = MeshFile.Load(Path.Combine(folder, "shotgun.mesh"));
        Assert.DoesNotContain("effects", plain.Write());
    }

    [Fact]
    public void TheBlockAloneIsRewritten()
    {
        Fixture(out var folder);
        var path = Path.Combine(folder, "gun.mesh");
        var text = Lf(File.ReadAllText(path)).Replace("props {", "// a comment kept\nprops {");
        var mesh = MeshFile.Parse(text, path);
        var effects = new List<MeshFileEffect>(mesh.Effects) { new() { Name = "spark", Path = "fx/flash.vfx3d", Bone = "body" } };
        var next = MeshFile.WithEffectsText(text, effects, path);
        Assert.Contains("// a comment kept", next);
        Assert.Contains("    effect spark \"fx/flash.vfx3d\" bone=body\n", next);
        Assert.Equal(text.Replace("effect smoke", "X"), next.Replace("    effect spark \"fx/flash.vfx3d\" bone=body\n", "").Replace("effect smoke", "X"));
        // None: the block goes.
        Assert.DoesNotContain("effects", MeshFile.WithEffectsText(text, [], path));
        // A file that had none gets one.
        var shotgun = Lf(File.ReadAllText(Path.Combine(folder, "shotgun.mesh")));
        var added = MeshFile.WithEffectsText(shotgun, effects, path);
        Assert.Equal(3, MeshFile.Parse(added, path).Effects.Count);
    }

    [Fact]
    public void ErrorsAreAtTheEffectNode()
    {
        Fixture(out var folder);
        var gun = Lf(File.ReadAllText(Path.Combine(folder, "gun.mesh")));
        string Error(string text, string file = "bad.mesh") =>
            Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(MeshPropTests.Write(folder, file, text)).EffectBindings()).Message;

        // At parse: not a .vfx3d, twice named, a bad scale, a `/` in the name, bone= and socket=.
        Assert.Contains("not a .vfx3d", Assert.Throws<KdlException>(() => MeshFile.Parse(gun.Replace("fx/smoke.vfx3d", "fx/smoke.png"), "bad.mesh")).Message);
        Assert.Contains("named twice", Assert.Throws<KdlException>(() => MeshFile.Parse(gun.Replace("effect smoke", "effect flash"), "bad.mesh")).Message);
        Assert.Contains("above 0", Assert.Throws<KdlException>(() => MeshFile.Parse(gun.Replace("scale 0.5", "scale 0"), "bad.mesh")).Message);
        Assert.Contains("`/`", Assert.Throws<KdlException>(() => MeshFile.Parse(gun.Replace("effect smoke", "effect \"a/b\""), "bad.mesh")).Message);
        Assert.Contains("one of them", Assert.Throws<KdlException>(() => MeshFile.Parse(gun.Replace("socket=muzzle", "socket=muzzle bone=body"), "bad.mesh")).Message);

        // At binding, with the file and the node's line and column.
        var missing = Error(gun.Replace("fx/smoke.vfx3d", "fx/none.vfx3d"));
        Assert.Contains("bad.mesh(", missing);
        Assert.Contains("not found", missing);
        Assert.Contains("which the mesh doesn't have", Error(gun.Replace("bone=mag {", "bone=nope {")));
        Assert.Contains("socket `nope`", Error(gun.Replace("socket=muzzle", "socket=nope")));
        var magazine = Lf(File.ReadAllText(Path.Combine(folder, "magazine.mesh")));
        Assert.Contains("no bones", Error(magazine.Replace("socket=feed", "bone=feed"), "static.mesh"));
        // A prop's error names the holder's prop node too.
        MeshPropTests.Write(folder, "gun.mesh", gun.Replace("socket=muzzle", "socket=nope"));
        var through = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(Path.Combine(folder, "arms.mesh")).EffectBindings()).Message;
        Assert.Contains("arms.mesh(", through);
        Assert.Contains("prop `gun`", through);
    }

    // ---- the bindings ----

    [Fact]
    public void EffectsBindToSocketsBonesAndModelSpace()
    {
        Fixture(out var folder);
        var gun = MeshFile.LoadResolved(Path.Combine(folder, "gun.mesh"));
        var bindings = gun.EffectBindings();
        Assert.Equal(["flash", "smoke", "magazine/glint", "magazine/fire"], bindings.Select(b => b.Name));
        var flash = bindings[0];
        Assert.Equal(("body", "muzzle", MeshEffectSource.Own, "flash"), (flash.Bone, flash.Socket, flash.Source, flash.Asset));
        Near(Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateTranslation(0, 0.3f, 0), flash.Local);
        Near(Matrix4x4.CreateTranslation(0, 0.1f, 0), bindings[1].Local);
        // The static magazine's, in its model space on its bind (bone mag).
        var glint = bindings[2];
        Assert.Equal(("mag", "magazine", MeshEffectSource.Prop), (glint.Bone, glint.Prop, glint.Source));
        Near(Matrix4x4.CreateTranslation(0.01f, 0, 0), glint.Local);
        Near(Matrix4x4.CreateTranslation(0, 1, 0), bindings[3].Local);

        // A static mesh's own: model space, a socket's frame.
        var magazine = MeshFile.LoadResolved(Path.Combine(folder, "magazine.mesh"));
        var built = MeshFile.BuildEffects(magazine, null);
        Assert.Equal(["glint", "fire"], built.Select(e => e.Name));
        Assert.All(built, e => Assert.Equal((-1, -1), (e.Joint, e.Prop)));
        Assert.Equal("feed", built[0].Socket);
    }

    [Fact]
    public void AHolderTakesItsPropsEffects()
    {
        var arms = Fixture(out _);
        var resolved = MeshFile.LoadResolved(arms);
        var bindings = resolved.EffectBindings();
        Assert.Equal(["gun/flash", "gun/smoke", "gun/magazine/glint", "gun/magazine/fire"], bindings.Select(b => b.Name));
        Assert.All(bindings, b => Assert.Equal(MeshEffectSource.Prop, b.Source));
        Assert.Equal(("gun/body", "gun"), (bindings[0].Bone, bindings[0].Prop));
        Assert.Equal("gun/muzzle", bindings[0].Socket);
        Assert.Equal(("gun/mag", "gun/magazine"), (bindings[2].Bone, bindings[2].Prop));

        // Imported: joints and props by index; the chunk carries them.
        var mesh = MeshFile.Load(arms);
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        var imported = RigImporter.Import(mesh, Palette, "arms", 10, diagnostics);
        Assert.Equal(4, imported.Effects.Length);
        var joints = imported.JointNames;
        Assert.Equal(Array.IndexOf(joints, "gun/body"), imported.Effects[0].Joint);
        Assert.Equal(Array.IndexOf(joints, "gun/mag"), imported.Effects[2].Joint);
        Assert.Equal(imported.Props.ToList().FindIndex(p => p.Name == "gun"), imported.Effects[0].Prop);
        Assert.Equal(imported.Props.ToList().FindIndex(p => p.Name == "gun/magazine"), imported.Effects[2].Prop);

        var asset = SkinnedAsset(imported, "arms");
        Assert.Equal(["gun/flash", "gun/smoke", "gun/magazine/glint", "gun/magazine/fire"], asset.Effects.Select(e => e.Name));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal((imported.Effects[i].Joint, imported.Effects[i].Prop, imported.Effects[i].Asset), (asset.Effects[i].Joint, asset.Effects[i].Prop, asset.Effects[i].Asset));
            Near(imported.Effects[i].Local, asset.Effects[i].Local);
        }
        Assert.Equal("gun/muzzle", asset.Effects[0].Socket);

        // Where the game draws it: on the posed gun's body joint.
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(asset.RestPose, world);
        var body = Array.IndexOf(joints, "gun/body");
        var expected = asset.Effects[0].Local * world[body];
        Assert.True(Vector3.Distance(expected.Translation, (bindings[0].Local * MeshRestEdit.BoneRest(resolved.Bones[resolved.FindBone("gun/body")])).Translation) < 1e-4f);
    }

    [Fact]
    public void AVariantInheritsItsParentsEffectsAndAddsItsOwn()
    {
        Fixture(out var folder);
        var text = Lf(File.ReadAllText(Path.Combine(folder, "arms.mesh"))).Replace("props {",
            "effects {\n    effect aura \"fx/smoke.vfx3d\" bone=arm\n}\nprops {");
        MeshPropTests.Write(folder, "arms.mesh", text);
        var variant = MeshPropTests.Write(folder, "variant.mesh",
            "version 1\nparent \"arms.mesh\"\npalette palette\neffects {\n    effect trail \"fx/flash.vfx3d\" bone=weapon\n}\nvertices {\n    v 0 1 0 { w arm 1 }\n    v 0.5 1 0 { w arm 1 }\n    v 0.5 1.1 0 { w arm 1 }\n}\nfaces {\n    f 0 1 2 gradient=tan_flat_dark_earth\n}\n");
        var resolved = MeshFile.LoadResolved(variant);
        var bindings = resolved.EffectBindings();
        Assert.Equal("aura", bindings[0].Name);
        Assert.True(bindings[0].Inherited);
        Assert.Contains(bindings, b => b.Name == "gun/flash" && b.Inherited);
        var trail = bindings.Single(b => b.Name == "trail");
        Assert.False(trail.Inherited);
        Assert.Equal(MeshEffectSource.Own, trail.Source);
        // Its own written back after the parent line, before the surface.
        var written = Lf(MeshFile.Load(variant).Write());
        Assert.True(written.IndexOf("effects {", StringComparison.Ordinal) < written.IndexOf("vertices {", StringComparison.Ordinal));
        // A name the parent has already: refused at the node.
        MeshPropTests.Write(folder, "clash.mesh", File.ReadAllText(variant).Replace("effect trail", "effect aura"));
        var error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(Path.Combine(folder, "clash.mesh")).EffectBindings()).Message;
        Assert.Contains("clash.mesh(5,", error);
        Assert.Contains("already", error);
    }

    // ---- the assets ----

    private static SkinnedMesh SkinnedAsset(ImportedSkinnedMesh imported, string name, bool effects = true)
    {
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            imported.Ragdoll, imported.Sockets, imported.Props, imported.Cameras, effects ? imported.Effects : null);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, name);
    }

    [Fact]
    public void WithoutEffectsTheChunksAreLeftOut()
    {
        // A skinned mesh: the same bytes with an empty list as without one.
        var folder = MeshPropTests.NewFolder();
        var mesh = MeshFile.Load(MeshPropTests.WriteFixture(folder));
        var imported = RigImporter.Import(mesh, Palette, "arms", 10, [.. mesh.Diagnostics]);
        Assert.Empty(imported.Effects);
        byte[] Bytes(IReadOnlyList<MeshEffect>? effects)
        {
            using var stream = new MemoryStream();
            SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
                imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
                imported.Ragdoll, imported.Sockets, imported.Props, imported.Cameras, effects);
            return stream.ToArray();
        }
        Assert.Equal(Bytes(null), Bytes([]));
        Assert.Empty(SkinnedAsset(imported, "arms").Effects);

        // A static mesh: the same; with effects the chunk after the texture reads back.
        Graphics3DModule.RegisterAssetTypes();
        MeshVertex3D[] vertices = [new(Vector3.Zero, Vector3.UnitY, default, default, Vector4.One), new(Vector3.UnitX, Vector3.UnitY, default, default, Vector4.One),
            new(Vector3.UnitZ, Vector3.UnitY, default, default, Vector4.One)];
        MeshPrimitive[] primitives = [new("a", "palette", 0, 3, 0, 3)];
        byte[] Static(IReadOnlyList<MeshEffect>? effects)
        {
            using var stream = new MemoryStream();
            Mesh.Write(stream, vertices, [0u, 1u, 2u], primitives, Vector3.Zero, Vector3.One, MeshChannels.Unknown, "palette", effects);
            return stream.ToArray();
        }
        Assert.Equal(Static(null), Static([]));
        var fire = new MeshEffect("fire", "brazier_fire", "", -1, Matrix4x4.CreateTranslation(0, 0.9f, 0), -1);
        var read = Mesh.Read(new MemoryStream(Static([fire])), "brazier");
        var effect = Assert.Single(read.Effects);
        Assert.Equal(("fire", "brazier_fire", "", -1, -1), (effect.Name, effect.Asset, effect.Socket, effect.Joint, effect.Prop));
        Near(fire.Local, effect.Local);
        Assert.Empty(Mesh.Read(new MemoryStream(Static(null)), "plain").Effects);
        // A static mesh's effect is in model space only.
        Assert.ThrowsAny<Exception>(() => Static([new MeshEffect("x", "y", "", 2, Matrix4x4.Identity, -1)]));
    }

    [Fact]
    public void ALevelCarriesItsPlacedEffects()
    {
        MeshVertex3D[] vertices = [new(Vector3.Zero, Vector3.UnitY, default, default, Vector4.One), new(Vector3.UnitX, Vector3.UnitY, default, default, Vector4.One),
            new(Vector3.UnitZ, Vector3.UnitY, default, default, Vector4.One)];
        byte[] Bytes(IReadOnlyList<LevelEffect>? effects)
        {
            using var stream = new MemoryStream();
            Level3D.Write(stream, vertices, [0u, 1u, 2u], [], [], Vector3.Zero, Vector3.One, effects: effects);
            return stream.ToArray();
        }
        var plain = Bytes(null);
        Assert.Equal(plain, Bytes([]));
        var effect = new LevelEffect { Name = "fire@brazier_1", Asset = "brazier_fire", Transform = Matrix4x4.CreateTranslation(3, 1, 2) };
        var level = Level3D.Read(new MemoryStream(Bytes([effect])), "fx");
        var read = Assert.Single(level.Effects);
        Assert.Equal(("fire@brazier_1", "brazier_fire"), (read.Name, read.Asset));
        Near(effect.Transform, read.Transform);
        Assert.Empty(Level3D.Read(new MemoryStream(plain), "plain").Effects);

        // Assembled: each placement its own, `<effect>@<instance>`, at the placement.
        var piece = new ScenePiece
        {
            Name = "cresset", Library = "cresset.mesh", Nodes = [], Lights = [], Entities = [],
            Effects = [new MeshEffect("fire", "brazier_fire", "", -1, Matrix4x4.CreateTranslation(0, 1, 0), -1)],
        };
        var native = LevelFile.Parse(Lf("""
            version 1
            mesh a asset=cresset { position 10 0 0; yaw 90 }
            mesh b asset=cresset { position 0 0 4 }

            """), "test.level");
        var result = LevelAssembly.Assemble(native, _ => piece, _ => null);
        Assert.Equal(["fire@a", "fire@b"], result.Effects.Select(e => e.Name));
        Assert.True(Vector3.Distance(new Vector3(10, 1, 0), result.Effects[0].Transform.Translation) < 1e-5f);
        Assert.True(Vector3.Distance(new Vector3(0, 1, 4), result.Effects[1].Transform.Translation) < 1e-5f);
    }

    // ---- the editor's edits ----

    [Fact]
    public void EditsChangeOnlyTheEffects()
    {
        Fixture(out var folder);
        var path = Path.Combine(folder, "gun.mesh");
        var gun = MeshFile.LoadResolved(path);
        var added = MeshEffectEdit.Add(gun, MeshEffectEdit.DefaultName(gun, Path.Combine(folder, "fx/smoke.vfx3d")), "fx/smoke.vfx3d", null, "grip");
        Assert.Equal("smoke_2", added.Effects[^1].Name);
        Assert.Same(gun.Vertices, added.Vertices);
        Assert.Same(gun.Bones, added.Bones);
        Assert.Equal(2, gun.Effects.Count);

        var moved = MeshEffectEdit.Move(added, "smoke", Matrix4x4.CreateTranslation(0, 0, 0.25f));
        Assert.True(Vector3.Distance(new Vector3(0, 0.1f, 0.25f), moved.Effects[1].Position) < 1e-4f, moved.Effects[1].Position.ToString());
        var scaled = MeshEffectEdit.Scale(moved, "flash", 2f);
        Assert.Equal(1f, scaled.Effects[0].Scale);
        var bound = MeshEffectEdit.SetBind(scaled, "smoke_2", "mag", null);
        Assert.Equal(("mag", null), (bound.Effects[2].Bone, bound.Effects[2].Socket));
        var removed = MeshEffectEdit.Remove(bound, "flash");
        Assert.Equal(["smoke", "smoke_2"], removed.Effects.Select(e => e.Name));

        // Refused: a bind that doesn't exist, a bad scale, a prop's effect, a name taken.
        Assert.Throws<RestEditException>(() => MeshEffectEdit.SetBind(gun, "smoke", "nope", null));
        Assert.Throws<RestEditException>(() => MeshEffectEdit.SetScale(gun, "smoke", 0f));
        Assert.Contains("magazine.mesh", Assert.Throws<RestEditException>(() => MeshEffectEdit.Remove(gun, "magazine/glint")).Message);
        Assert.Throws<RestEditException>(() => MeshEffectEdit.Add(gun, "flash", "fx/flash.vfx3d", null, null));

        // Saved as the block alone: the rest of the file as it was.
        var text = Lf(File.ReadAllText(path));
        var saved = MeshFile.WithEffectsText(text, removed.Effects, path);
        var reread = MeshFile.Parse(saved, path);
        Assert.Equal(["smoke", "smoke_2"], reread.Effects.Select(e => e.Name));
        Assert.Equal("mag", reread.Effects[1].Bone);
        var start = text.IndexOf("effects {", StringComparison.Ordinal);
        Assert.Equal(text[..start], saved[..start]);
    }

    // What the import does to a static mesh (its size, its turn, its origin) is done to its effects' places, and to nothing
    // else of them: a manual one stays manual.
    [Fact]
    public void AnImportMovesAStaticMeshsEffectsAndLeavesTheRestOfThem()
    {
        MeshVertex3D V(float x, float y, float z) => new(new Vector3(x, y, z), Vector3.UnitY, Vector4.Zero, default, Vector4.One);
        var local = Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateTranslation(1, 2, 3);
        var mesh = new ImportedMesh
        {
            BoundsMin = new Vector3(0, 1, 0), BoundsMax = new Vector3(2, 3, 4), Texture = "", Vertices = [V(0, 1, 0), V(2, 1, 0), V(0, 3, 4)], Indices = [0, 1, 2], Primitives = [new MeshPrimitive { IndexCount = 3, VertexCount = 3 }],
            Effects = [new MeshEffect("flash", "a", "muzzle", -1, local, 2, auto: false), new MeshEffect("smoke", "b", "", -1, local, -1)],
        };
        var cropped = new MeshImportOptions { Crop = true, CropMin = new Vector3(-9), CropMax = new Vector3(9), Height = 4, Yaw = 90, Origin = MeshOrigin.Base };
        foreach (var options in new[] { new MeshImportOptions { Height = 4 }, new MeshImportOptions { Yaw = 90 }, new MeshImportOptions { Origin = MeshOrigin.Base }, cropped })
        {
            var moved = options.Apply(mesh);
            Assert.Equal(mesh.Effects.Select(e => (e.Name, e.Asset, e.Socket, e.Joint, e.Prop, e.Auto)), moved.Effects.Select(e => (e.Name, e.Asset, e.Socket, e.Joint, e.Prop, e.Auto)));
            // Its place lies to the mesh's points as before.
            var scale = options.Height > 0 ? 2f : 1f;
            Assert.Equal(Vector3.Distance(local.Translation, mesh.Vertices[2].Position) * scale, Vector3.Distance(moved.Effects[0].Local.Translation, moved.Vertices[2].Position), 1e-4f);
            Assert.Equal(0.5f * scale, new Vector3(moved.Effects[0].Local.M11, moved.Effects[0].Local.M12, moved.Effects[0].Local.M13).Length(), 1e-4f);
        }
    }

    // Alt+G / Alt+R at the Bind Pose (MeshRestEdit.ClearOffset): an own effect's offset position,
    // then its rotation, back to 0 0 0 through SetOffset; a prop's effect refused with its file.
    [Fact]
    public void AnEffectsOffsetIsClearedOnePartAtATime()
    {
        Fixture(out var folder);
        var path = Path.Combine(folder, "gun.mesh");
        var gun = MeshEffectEdit.SetOffset(MeshFile.LoadResolved(path), "smoke", new Vector3(0, 0.1f, 0.2f), new Vector3(0, 0, 30));
        Assert.False(MeshRestEdit.IsOffsetClear(gun, MeshRestKind.Effect, "smoke", rotation: false));

        var placed = MeshRestEdit.ClearOffset(gun, MeshRestKind.Effect, "smoke", rotation: false);
        var smoke = placed.Effects.Find(e => e.Name == "smoke")!;
        Assert.Equal((Vector3.Zero, new Vector3(0, 0, 30)), (smoke.Position, smoke.Rotation));
        Assert.True(MeshRestEdit.IsOffsetClear(placed, MeshRestKind.Effect, "smoke", rotation: false));
        Assert.False(MeshRestEdit.IsOffsetClear(placed, MeshRestKind.Effect, "smoke", rotation: true));
        // On its bone's rest frame exactly once both are off.
        var both = MeshRestEdit.ClearOffset(placed, MeshRestKind.Effect, "smoke", rotation: true);
        var cleared = both.Effects.Find(e => e.Name == "smoke")!;
        Near(MeshEffectEdit.Bind(both, cleared), MeshEffectEdit.Rest(both, cleared));
        Assert.Same(gun.Vertices, both.Vertices);

        Assert.Contains("magazine.mesh", Assert.Throws<RestEditException>(() => MeshRestEdit.ClearOffset(gun, MeshRestKind.Effect, "magazine/glint", rotation: false)).Message);
    }

    // ---- manual effects (`auto=#false`) ----

    [Fact]
    public void AManualEffectIsNamedButNeverStartsByItself()
    {
        Fixture(out var folder);
        var path = Path.Combine(folder, "gun.mesh");
        var gunText = Lf(File.ReadAllText(path)).Replace("effect flash \"fx/flash.vfx3d\" socket=muzzle", "effect flash \"fx/flash.vfx3d\" socket=muzzle auto=#false");
        MeshPropTests.Write(folder, "gun.mesh", gunText);

        // Read and written back: auto=#false only when false.
        var gun = MeshFile.Load(path);
        Assert.Empty(gun.Diagnostics);
        Assert.Equal((false, true), (gun.Effects[0].Auto, gun.Effects[1].Auto));
        var written = Lf(gun.Write());
        Assert.Contains("effect flash \"fx/flash.vfx3d\" socket=muzzle auto=#false { scale 0.5 }\n", written);
        Assert.Contains("effect smoke \"fx/smoke.vfx3d\" bone=mag { position 0 0.1 0 }\n", written);
        // The edit switches it, and only it.
        var resolved = MeshFile.LoadResolved(path);
        var auto = MeshEffectEdit.SetAuto(resolved, "flash", true);
        Assert.True(auto.Effects[0].Auto);
        Assert.DoesNotContain("auto=", MeshFile.EffectsText(auto.Effects));

        // Through a holder, as `<prop>/<effect>`, still manual; the chunk carries it.
        var arms = MeshFile.Load(Path.Combine(folder, "arms.mesh"));
        var imported = RigImporter.Import(arms, Palette, "arms", 10, [.. arms.Diagnostics]);
        var asset = SkinnedAsset(imported, "arms");
        Assert.Equal([false, true, true, true], asset.Effects.Select(e => e.Auto));
        var flash = asset.FindEffect("gun/flash");
        Assert.NotNull(flash);
        Assert.False(flash!.Auto);
        Assert.Null(asset.FindEffect("flash"));

        // The player never starts it and takes no slot for it; its user finds it and its frame.
        var smoke = Vfx3DRuntimeTests.Effect(Looping, "smoke");
        var shot = Vfx3DRuntimeTests.Effect(OneShot, "flash");
        MeshEffect.ResolveAll(asset.Effects, name => name == "smoke" ? smoke : shot);
        using var world = new VfxWorld3D(4096, 64, 16, 64, seed: 1);
        var player = new MeshEffectPlayer3D(16, world);
        var pose = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(asset.RestPose, pose);
        var model = Matrix4x4.CreateTranslation(2, 0, 0);
        player.Update(7, asset, model, pose);
        player.EndFrame();
        Assert.Equal((3, 3), ((int)player.Started, player.Count));
        player.Update(7, new object(), 0, flash, Matrix4x4.Identity);
        Assert.Equal(3, player.Count);
        Assert.True(flash.FrameIn(asset, model, pose, out var at));
        Near(flash.Local * pose[flash.Joint] * model, at);
        Assert.True(world.Play(flash.Resolve(), at, Vector4.One).IsValid);

        // A static mesh: the lookup and the model frame.
        Graphics3DModule.RegisterAssetTypes();
        MeshVertex3D[] vertices = [new(Vector3.Zero, Vector3.UnitY, default, default, Vector4.One), new(Vector3.UnitX, Vector3.UnitY, default, default, Vector4.One),
            new(Vector3.UnitZ, Vector3.UnitY, default, default, Vector4.One)];
        using var stream = new MemoryStream();
        var muzzle = new MeshEffect("muzzle_flash", "rifle_muzzle", "muzzle", -1, Matrix4x4.CreateTranslation(0, 0, 0.5f), -1, auto: false);
        Mesh.Write(stream, vertices, [0u, 1u, 2u], [new("a", "palette", 0, 3, 0, 3)], Vector3.Zero, Vector3.One, MeshChannels.Unknown, "palette", [muzzle]);
        var mesh = Mesh.Read(new MemoryStream(stream.ToArray()), "rifle");
        var read = mesh.FindEffect("muzzle_flash");
        Assert.NotNull(read);
        Assert.False(read!.Auto);
        Near(muzzle.Local * model, read.FrameIn(model));
        player.Update(8, mesh, model);
        Assert.Equal(3, player.Count);

        // A level leaves a placed mesh's manual effects out.
        var piece = new ScenePiece
        {
            Name = "keg", Library = "keg.mesh", Nodes = [], Lights = [], Entities = [],
            Effects = [new MeshEffect("fuse", "embers", "", -1, Matrix4x4.Identity, -1), new MeshEffect("blast", "blast", "", -1, Matrix4x4.Identity, -1, auto: false)],
        };
        var native = LevelFile.Parse("version 1\nmesh a asset=keg { position 1 0 0 }\n", "test.level");
        Assert.Equal(["fuse@a"], LevelAssembly.Assemble(native, _ => piece, _ => null).Effects.Select(e => e.Name));
    }

    // ---- the runtime player ----

    [Fact]
    public void ThePlayerKeepsAnInstancesEffectsAlive()
    {
        using var world = new VfxWorld3D(4096, 64, 16, 64, seed: 1);
        var player = new MeshEffectPlayer3D(4, world);
        var owner = new object();
        var loop = new MeshEffect("smoke", "smoke", "", -1, Matrix4x4.Identity, -1) { Effect = Vfx3DRuntimeTests.Effect(Looping, "smoke"), Resolved = true };
        var shot = new MeshEffect("flash", "flash", "", -1, Matrix4x4.Identity, -1) { Effect = Vfx3DRuntimeTests.Effect(OneShot, "flash"), Resolved = true };
        Assert.True(loop.Effect!.Loops);
        Assert.False(shot.Effect!.Loops);

        void Frame(bool drawn, Vector3 at)
        {
            if (drawn)
            {
                player.Update(1, owner, 0, loop, Matrix4x4.CreateTranslation(at));
                player.Update(1, owner, 1, shot, Matrix4x4.CreateTranslation(at));
            }
            player.EndFrame();
            world.Update(1f / 60f);
        }

        Frame(true, Vector3.Zero);
        Assert.Equal(2, player.Started);
        for (var i = 0; i < 60; i++) Frame(true, new Vector3(i * 0.01f, 0, 0));
        // The looping one plays on, moved; the one-shot played once.
        Assert.Equal(2, player.Started);
        Assert.True(player.IsPlaying(1, owner, 0));
        Assert.False(player.IsPlaying(1, owner, 1));
        Assert.Equal(2, player.Count);

        // Not drawn: stopped; drawn again: a new appearance plays both again.
        Frame(false, Vector3.Zero);
        Assert.Equal(0, player.Count);
        Assert.Equal(1, player.Stopped);                 // the looping one; the one-shot had ended
        Frame(true, Vector3.Zero);
        Assert.Equal(4, player.Started);

        // A full table drops (no throw, no log) and counts it.
        for (ulong k = 2; k < 8; k++) player.Update(k, owner, 0, loop, Matrix4x4.Identity);
        Assert.True(player.Dropped > 0);
        Assert.Equal(4, player.Count);
        player.Clear(kill: true);
        Assert.Equal(0, player.Count);

        // A missing asset is counted once and not tried again.
        var missing = new MeshEffect("none", "no_such_effect", "", -1, Matrix4x4.Identity, -1) { Resolved = true };
        player.Update(9, owner, 0, missing, Matrix4x4.Identity);
        player.Update(9, owner, 0, missing, Matrix4x4.Identity);
        Assert.Equal(1, player.Missing);
    }

    // A mesh gone is an instance its host stops updating: its effects stop, and some seconds later
    // nothing of them is drawn. For every effect of the game but those only a level places and keeps
    // (PlacedByLevels), kept as a manual one and as an automatic one (worn on the mesh). A held particle whose effect ended would hang in mid-air.
    private const float GoneSeconds = 4f;

    public static TheoryData<string> EveryEffect()
    {
        var data = new TheoryData<string>();
        var placed = EngineFolder.Game is { } game ? PlacedByLevels(game) : [];
        foreach (var name in Vfx3DRuntimeTests.AllEffects())
            if (!placed.Contains(name)) data.Add(name);
        return data;
    }

    // The effects whose host never goes while they are seen: on by themselves on a mesh a level places
    // as a fixed piece (a `mesh` line, not an entity), and used by nothing else, neither a mesh no level
    // places so nor the game's code. The level's load clears them.
    private static HashSet<string> PlacedByLevels(string game)
    {
        var assets = Path.Combine(game, "assets");
        var pieces = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(assets, "*.level", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"^\s*mesh \S+ asset=(\S+)", RegexOptions.Multiline))
                pieces.Add(m.Groups[1].Value);
        var placed = new HashSet<string>();
        var elsewhere = new HashSet<string>(StringComparer.OrdinalIgnoreCase);     // code says RoomDust for room_dust
        foreach (var file in Directory.EnumerateFiles(assets, "*.mesh", SearchOption.AllDirectories))
            foreach (var line in File.ReadLines(file))
            {
                if (!line.StartsWith("    effect ", StringComparison.Ordinal)) continue;
                var name = Path.GetFileNameWithoutExtension(line.Split('"')[1]);
                var kept = pieces.Contains(Path.GetFileNameWithoutExtension(file)) && !line.Contains("auto=#false", StringComparison.Ordinal);
                (kept ? placed : elsewhere).Add(name);
            }
        var code = Path.Combine(game, "src", "game");
        if (Directory.Exists(code))
            foreach (var file in Directory.EnumerateFiles(code, "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\bVfx3Ds\.(\w+)"))
                    elsewhere.Add(m.Groups[1].Value);
        placed.RemoveWhere(name => elsewhere.Contains(name) || elsewhere.Contains(name.Replace("_", "")));
        return placed;
    }

    // Worn by a mesh that comes and goes, or played by the game's code though a level's mesh has it too: held to the rule.
    [Fact]
    public void OnlyWhatALevelAlonePlacesIsLetOffTheRule()
    {
        var game = Path.Combine(Path.GetTempPath(), "noz_effect_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(game, "assets"));
        Directory.CreateDirectory(Path.Combine(game, "src", "game"));
        File.WriteAllText(Path.Combine(game, "assets", "room.level"), "version 1\nmesh a asset=wall { position 1 0 0 }\n");
        File.WriteAllText(Path.Combine(game, "assets", "wall.mesh"), "effects {\n    effect a \"room_dust.vfx3d\"\n    effect b \"door_glow.vfx3d\"\n"
            + "    effect c \"eye.vfx3d\"\n    effect d \"tell.vfx3d\" auto=#false\n}\n");
        File.WriteAllText(Path.Combine(game, "assets", "beast.mesh"), "effects {\n    effect a \"eye.vfx3d\"\n}\n");
        File.WriteAllText(Path.Combine(game, "src", "game", "Door.cs"), "Play(Vfx3Ds.DoorGlow);\n");
        try { Assert.Equal(["room_dust"], PlacedByLevels(game)); }
        finally { Directory.Delete(game, true); }
    }

    [Theory]
    [MemberData(nameof(EveryEffect))]
    public void NothingOfAnEffectIsDrawnSecondsAfterItsInstanceIsGone(string name)
    {
        using var effect = Vfx3DRuntimeTests.Effect(Vfx3DRuntimeTests.Sample(name), name);
        using var world = new VfxWorld3D(16384, 1024, 16, 256, seed: 1);
        var player = new MeshEffectPlayer3D(4, world);
        var owner = new object();
        var tell = new MeshEffect("tell", name, "", -1, Matrix4x4.Identity, -1, auto: false) { Effect = effect, Resolved = true };
        var worn = new MeshEffect("worn", name, "", -1, Matrix4x4.Identity, -1) { Effect = effect, Resolved = true };

        // Kept two seconds on an enemy that runs.
        for (var i = 0; i < 120; i++)
        {
            var at = Matrix4x4.CreateTranslation(i * 0.1f, 0f, 0f);
            player.UpdateManual(1, owner, 0, tell, at);
            player.Update(2, owner, 1, worn, at);
            player.EndFrame();
            world.Update(1f / 60f);
        }

        // Gone: not updated any more.
        for (var i = 0; i < 60 * GoneSeconds; i++)
        {
            player.EndFrame();
            world.Update(1f / 60f);
        }
        var left = new VfxParticleState3D[Math.Max(1, world.ParticleCount)];
        var n = world.CopyParticles(left);
        Assert.True(n == 0 && world.TrailCount == 0,
            $"{name}: {n} particles and {world.TrailCount} trails still drawn {GoneSeconds} s after its instance is gone" +
            (n > 0 ? $" (emitter {effect.EmitterNames[left[0].Emitter]}, age {left[0].Age:0.0} of {left[0].Lifetime:0.0} s)" : ""));
        Assert.Equal(0, world.InstanceCount);
    }

    [Fact]
    public void AHiddenEffectIsGoneTheSameFrameAStoppedOnePlaysOut()
    {
        using var world = new VfxWorld3D(4096, 64, 16, 64, seed: 1);
        var player = new MeshEffectPlayer3D(8, world);
        var owner = new object();
        var smoke = Vfx3DRuntimeTests.Effect(Looping, "smoke");
        MeshEffect Loop(string name) => new(name, "smoke", "", -1, Matrix4x4.Identity, -1) { Effect = smoke, Resolved = true };
        var stopped = Loop("stopped");
        var hidden = Loop("hidden");

        // Both shown for a second: particles alive.
        for (var i = 0; i < 60; i++)
        {
            player.Update(1, owner, 0, stopped, Matrix4x4.Identity);
            player.Update(2, owner, 0, hidden, Matrix4x4.Identity);
            player.EndFrame();
            world.Update(1f / 60f);
        }
        var stoppedHandle = player.Handle(1, owner, 0);
        var hiddenHandle = player.Handle(2, owner, 0);
        Assert.True(world.CountParticles(stoppedHandle) > 0);
        Assert.True(world.CountParticles(hiddenHandle) > 0);

        // The game's EndFrame (unchanged): not updated = stopped, what is alive plays out.
        player.Update(2, owner, 0, hidden, Matrix4x4.Identity);
        player.EndFrame();
        world.Update(1f / 60f);
        Assert.Equal((1L, 0L), (player.Stopped, player.Killed));
        Assert.True(world.IsPlaying(stoppedHandle));
        Assert.True(world.CountParticles(stoppedHandle) > 0);

        // An editor's EndFrame(kill): not updated (hidden) = gone in the same frame, no update between.
        var before = world.ParticleCount;
        var hiddenParticles = world.CountParticles(hiddenHandle);
        player.EndFrame(kill: true);
        Assert.False(world.IsPlaying(hiddenHandle));
        Assert.Equal(0, world.CountParticles(hiddenHandle));
        Assert.Equal(before - hiddenParticles, world.ParticleCount);   // only the stopped one's remain
        Assert.Equal((1L, 1L), (player.Stopped, player.Killed));
        Assert.Equal(0, player.Count);

        // Shown again: a fresh play.
        var started = player.Started;
        player.Update(2, owner, 0, hidden, Matrix4x4.Identity);
        player.EndFrame(kill: true);
        Assert.Equal(started + 1, player.Started);
        Assert.NotEqual(hiddenHandle, player.Handle(2, owner, 0));
        world.Update(0.1f);
        Assert.True(world.CountParticles(player.Handle(2, owner, 0)) > 0);

        // Kill(key, mesh, index): that one gone now, the slot forgotten, the next Update plays it fresh.
        var handle = player.Handle(2, owner, 0);
        Assert.True(player.Kill(2, owner, 0));
        Assert.False(world.IsPlaying(handle));
        Assert.Equal(0, world.CountParticles(handle));
        Assert.Equal(2L, player.Killed);
        Assert.Equal(0, player.Count);
        Assert.False(player.Kill(2, owner, 0));
        player.Update(2, owner, 0, hidden, Matrix4x4.Identity);
        Assert.Equal(started + 2, player.Started);
        Assert.True(player.IsPlaying(2, owner, 0));

        // Kill leaves the others: a kept neighbour keeps its slot and its play.
        player.Update(3, owner, 0, stopped, Matrix4x4.Identity);
        var neighbour = player.Handle(3, owner, 0);
        Assert.True(player.Kill(2, owner, 0));
        Assert.True(world.IsPlaying(neighbour));
        Assert.Equal(neighbour, player.Handle(3, owner, 0));
        player.EndFrame(kill: true);
        Assert.True(world.IsPlaying(neighbour));
        player.ResetStats();
        Assert.Equal(0L, player.Killed);
    }

    [Fact]
    public void APropsEffectPlaysOnlyWhereThePropIsDrawn()
    {
        var arms = Fixture(out var folder);
        var mesh = MeshFile.Load(arms);
        var imported = RigImporter.Import(mesh, Palette, "arms", 10, [.. mesh.Diagnostics]);
        var asset = SkinnedAsset(imported, "arms");
        var smoke = Vfx3DRuntimeTests.Effect(Looping, "smoke");
        var flash = Vfx3DRuntimeTests.Effect(OneShot, "flash");
        MeshEffect.ResolveAll(asset.Effects, name => name == "smoke" ? smoke : flash);
        using var world = new VfxWorld3D(4096, 64, 16, 64, seed: 1);
        var player = new MeshEffectPlayer3D(16, world);
        var pose = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(asset.RestPose, pose);

        player.Update(7, asset, Matrix4x4.Identity, pose, MeshEffectPlayer3D.NoProps);
        player.EndFrame();
        Assert.Equal(0, player.Started);
        player.Update(7, asset, Matrix4x4.Identity, pose);
        player.EndFrame();
        Assert.Equal(4, player.Started);
        // Only the gun's (prop 0) drawn: the magazine's left out.
        player.Clear(kill: true);
        var gun = imported.Props.ToList().FindIndex(p => p.Name == "gun");
        player.Update(7, asset, Matrix4x4.Identity, pose, 1UL << gun);
        player.EndFrame();
        Assert.Equal(6, player.Started);
    }
}
