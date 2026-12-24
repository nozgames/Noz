//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A variant's own clips (docs/MeshFormat.md "A variant's own clips"; MeshFile.Variant.cs):
//  a layer (`clip <n> "<file>" over=<m>`, its .anim edits only) is the parent's clip with the
//  layer's edits on top, follows the parent's clip as it changes and may key the variant's own
//  props' bones; a clip without over= is one of its own. Same name: in the parent clip's place;
//  a new name: after the parent's clips; a held prop's baked clips last. The text round-trips,
//  the errors say file(line,col), a variant without the block imports as before, and the mesh
//  editor's document makes a layer on an edit, saves only the `clips` block and the layer's file,
//  and takes it away again (MeshDocument.AdjustClip / RemoveOwnClip).
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshVariantClipsTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown"), (3, "skin")]);

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    // A variant of the props fixture's arms (bones root, arm, weapon; clips reload, pump; its
    // gun plays its own clip wobble): its own surface, a prop of its own (gun2, bones gun2/...)
    // and the clips block given.
    private static string Variant(string clips) => Lf($$"""
        version 1
        parent "arms.mesh"
        palette palette
        {{clips}}props {
            prop gun2 "gun.mesh" bone=weapon
        }
        vertices {
            v -0.1 0 0 { w root 1 }
            v 0.1 0 0 { w root 1 }
            v 0.1 0.9 0 { w root 1 }
            v -0.1 0.9 0 { w root 1 }
        }
        faces {
            f 0 1 2 3 gradient=tan_flat_dark_earth
        }

        """);

    private const string OwnClips = """
        clips {
            clip reload "arms_v/reload.anim" over=reload
            clip flourish "arms_v/flourish.anim"
            clip arm_reload "arms_v/arm_reload.anim" over=reload
        }

        """;

    // The layer: the arm turned 30 degrees at frame 1, the own prop's mag 0.2 m up at frame 1.
    private const string ReloadLayer = """
        version 1
        anim fps=10
        edits {
            bone arm {
                r 1 0 0 30
            }
            bone "gun2/mag" {
                t 1 0 0.2 0
            }
        }

        """;

    private const string Flourish = """
        version 1
        anim fps=10 end=4
        bone arm {
            r 0 0 0 0
            r 4 0 0 90
        }

        """;

    // The props fixture, the gun playing wobble (MeshPropClipTests), and the variant beside it.
    private static string Fixture(out string folder, string clips = OwnClips)
    {
        folder = MeshPropTests.NewFolder();
        var arms = MeshPropTests.WriteFixture(folder);
        MeshPropTests.Write(folder, "wobble.anim", "version 1\nanim fps=10 end=10 loop=#true\nbone mag {\n    t 0 0 0 0\n    t 5 0.1 0 0\n    t 10 0 0 0\n}\n");
        var gun = Lf(File.ReadAllText(Path.Combine(folder, "gun.mesh"))).Replace("props {", "clips {\n    clip wobble wobble.anim\n}\nprops {");
        MeshPropTests.Write(folder, "gun.mesh", gun);
        MeshPropTests.Write(folder, "arms.mesh", Lf(File.ReadAllText(arms)).Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon clip=wobble"));
        Directory.CreateDirectory(Path.Combine(folder, "arms_v"));
        MeshPropTests.Write(folder, "arms_v/reload.anim", ReloadLayer);
        MeshPropTests.Write(folder, "arms_v/arm_reload.anim", ReloadLayer);
        MeshPropTests.Write(folder, "arms_v/flourish.anim", Flourish);
        return MeshPropTests.Write(folder, "arms_v.mesh", Variant(clips));
    }

    private static ImportedSkinnedMesh Import(string path, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = MeshFile.LoadResolved(path);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, Path.GetFileNameWithoutExtension(path), 10, diagnostics);
    }

    private static JointPose[] Pose(ImportedSkinnedMesh imported, string clip, float time)
    {
        var asset = MeshSocketTests.Asset(imported, "x");
        var local = new JointPose[asset.JointCount];
        asset.FindClip(clip)!.Sample(time, false, local);
        return local;
    }

    private static void Same(JointPose a, JointPose b, string what)
    {
        Assert.True(Vector3.Distance(a.Translation, b.Translation) < 1e-5f, $"{what}: {a.Translation} vs {b.Translation}");
        Assert.True(MathF.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > 1 - 1e-6f, $"{what}: {a.Rotation} vs {b.Rotation}");
    }

    // ---- the text ----

    [Fact]
    public void HideRestoreRoundTripKeepsTheParentAndItsKeys()
    {
        var path = Fixture(out var folder, clips: "");
        var parent = Path.Combine(folder, "arms.mesh");
        var original = File.ReadAllBytes(parent);
        WithPalette(() =>
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "arms_v" };
            document.Load();
            Assert.True(document.SetInheritedClipHidden("pump", true));
            document.Save();
            Assert.Null(MeshFile.LoadResolved(path).FindClip("pump"));
            Assert.True(document.SetInheritedClipHidden("pump", false));
            document.Save();
            Assert.NotNull(MeshFile.LoadResolved(path).FindClip("pump"));
            Assert.Equal(original, File.ReadAllBytes(parent));
        });
    }

    [Fact]
    public void HiddenParentClipCanStillSupplyALayer()
    {
        var path = Fixture(out _, "clips { hide reload; clip arm_reload \"arms_v/arm_reload.anim\" over=reload }\n");
        var mesh = MeshFile.LoadResolved(path);
        Assert.Equal(["pump", "arm_reload"], mesh.Clips.Select(c => c.Name));
        Assert.Equal("reload", mesh.FindClip("arm_reload")!.Base!.Name);
        Assert.Null(mesh.WithClipLayer("reload"));
        Assert.Contains("hide reload", MeshFile.ClipsText(mesh.OwnClips));
        Assert.DoesNotContain(Import(path, out _).Clips, c => c.Name == "reload");
    }

    [Fact]
    public void AdditivePreviewChangesBaseWithoutBakingIt()
    {
        var path = Fixture(out var folder, "clips { clip recoil \"arms_v/recoil.anim\" }\n");
        MeshPropTests.Write(folder, "arms_v/recoil.anim",
            "version 1\nanim fps=10 end=2 additive=reload\nedits { bone arm { r 0 8 0 0; r 2 0 0 0 } }\n");
        var baked = Assert.Single(Import(path, out _).Clips, c => c.Name == "recoil");
        Assert.True(baked.Additive);
        Assert.All(baked.GetFrame(2).ToArray(), p => Same(JointPose.Identity, p, "end"));
        Assert.Contains(baked.GetFrame(0).ToArray(), p => !p.Rotation.IsIdentity);
        WithPalette(() =>
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "arms_v" };
            document.Load();
            var pose = new MeshPose();
            pose.Sync(document.Source, document.Rig, null, 10);
            var recoil = pose.Clips[pose.FindClip("recoil")];
            foreach (var name in new[] { "reload", "pump" })
            {
                recoil.PreviewBase = name;
                var basis = pose.Clips[pose.FindClip(name)];
                Assert.Same(basis.Sampler, pose.SamplerOf(recoil).PreviewBase);
            }
        });
    }

    [Fact]
    public void TheBlockRoundTripsAndResolvesInPlaceThenAfter()
    {
        var path = Fixture(out _);
        var own = MeshFile.Load(path);
        Assert.Equal(Variant(OwnClips), own.Write());
        Assert.Equal(["reload", "flourish", "arm_reload"], own.OwnClips.Select(c => c.Name));
        Assert.Equal(["reload", null, "reload"], own.OwnClips.Select(c => c.Over));
        Assert.Empty(own.Clips);

        var mesh = MeshFile.LoadResolved(path);
        // The parent's reload replaced in its place by the layer, pump the parent's, the new names after.
        Assert.Equal(["reload", "pump", "flourish", "arm_reload"], mesh.Clips.Select(c => c.Name));
        Assert.Equal([true, false, true, true], mesh.Clips.Select(c => c.Own));
        Assert.Equal(["reload", null, null, "reload"], mesh.Clips.Select(c => c.Base?.Name));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(path)!, "arms_v", "reload.anim"), mesh.ClipPath(mesh.Clips[0]));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(path)!, "reload.anim"), mesh.ClipPath(mesh.Clips[0].Base!));
        Assert.True(mesh.IsOwnClip("reload"));
        Assert.False(mesh.IsOwnClip("pump"));
        // The variant's export depends on its layers' files and the parent's clips under them.
        Assert.Contains(Path.Combine(Path.GetDirectoryName(path)!, "arms_v", "reload.anim"), mesh.AllClipFiles());
        Assert.Contains(Path.Combine(Path.GetDirectoryName(path)!, "reload.anim"), mesh.AllClipFiles());
        // Written again as read.
        Assert.Equal(Variant(OwnClips), mesh.Write());
    }

    [Fact]
    public void AVariantWithoutTheBlockIsAsBefore()
    {
        var path = Fixture(out _, clips: "");
        var mesh = MeshFile.LoadResolved(path);
        Assert.Equal(["reload", "pump"], mesh.Clips.Select(c => c.Name));
        Assert.All(mesh.Clips, c => Assert.False(c.Own));
        Assert.Equal(Variant(""), mesh.Write());
        Assert.DoesNotContain("clips", mesh.Write());
    }

    [Fact]
    public void EveryErrorSaysWhere()
    {
        var twice = Fixture(out var folder, "clips {\n    clip flourish \"arms_v/flourish.anim\"\n    clip flourish \"arms_v/flourish.anim\"\n}\n");
        var e = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(twice));
        Assert.Contains("arms_v.mesh(6,5)", e.Message);
        Assert.Contains("listed twice", e.Message);

        var unknown = MeshPropTests.Write(folder, "arms_v.mesh", Variant("clips {\n    clip idle \"arms_v/idle.anim\" over=idle\n}\n"));
        e = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(unknown));
        Assert.Contains("arms_v.mesh(5,5)", e.Message);
        Assert.Contains("over `idle`, which the parent `arms.mesh` doesn't have (its clips: reload, pump)", e.Message);

        // over= on a body: a body's clips are its own.
        var body = Lf(File.ReadAllText(Path.Combine(folder, "arms.mesh"))).Replace("clip pump pump.anim", "clip pump pump.anim over=reload");
        var k = Assert.Throws<KdlException>(() => MeshFile.Parse(body, "arms.mesh"));
        Assert.Contains("this mesh has no parent", k.Message);

        // A layer with keys of its own: the import fails at its first bone.
        var keyed = Fixture(out folder);
        MeshPropTests.Write(folder, "arms_v/reload.anim", Flourish);
        e = Assert.Throws<InvalidDataException>(() => Import(keyed, out _));
        Assert.Contains("reload.anim(3,1)", e.Message);
        Assert.Contains("keys bone `arm`", e.Message);
    }

    // ---- the import ----

    [Fact]
    public void ALayerIsTheParentsClipWithItsEditsOnTop()
    {
        var path = Fixture(out var folder);
        var parent = Import(Path.Combine(folder, "arms.mesh"), out _);
        var variant = Import(path, out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("left out"));
        // Its clips in order, the held prop's baked clip last.
        Assert.Equal(["reload", "pump", "flourish", "arm_reload", "gun/wobble"], variant.Clips.Select(c => c.Name));
        // Length and loop are the parent clip's.
        Assert.Equal(parent.Clips[0].Duration, variant.Clips[0].Duration);

        var joints = parent.JointNames.Length;
        var mag2 = Array.IndexOf(variant.JointNames, "gun2/mag");
        var arm = Array.IndexOf(variant.JointNames, "arm");
        Assert.True(mag2 >= joints, "the variant's own prop's bones come after the parent's joints");
        // Frame 0: the layer's edits are 0 there (one key each, at frame 1, held): its keys
        // equal on every parent joint but those it keys.
        var p1 = Pose(parent, "reload", 0.1f);
        var v1 = Pose(variant, "reload", 0.1f);
        for (var j = 0; j < joints; j++)
            if (j != arm) Same(p1[j], v1[j], parent.JointNames[j]);
        // The arm turned 30 degrees about Z on the parent's pose; the own prop's mag 0.2 m up.
        var turned = p1[arm].Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 6);
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(turned), v1[arm].Rotation)) > 1 - 1e-4f, $"arm {v1[arm].Rotation}");
        var rest = MeshSocketTests.Asset(variant, "v").RestPose;
        Assert.True(Vector3.Distance(v1[mag2].Translation, rest[mag2].Translation) > 0.15f, "the own prop's bone is keyed by the layer");
        // A layer under another name is the same clip.
        var a1 = Pose(variant, "arm_reload", 0.1f);
        for (var j = 0; j < a1.Length; j++) Same(v1[j], a1[j], variant.JointNames[j]);
        // A clip of its own is its own file's.
        Assert.Equal(0.4f, variant.Clips[2].Duration, 4);
    }

    [Fact]
    public void AChangeOfTheParentsClipFlowsIntoTheLayer()
    {
        var path = Fixture(out var folder);
        var before = Pose(Import(path, out _), "reload", 0.1f);
        // The parent's reload gets an edit of its own: the root moved.
        MeshPropTests.Write(folder, "reload.anim", Lf(File.ReadAllText(Path.Combine(folder, "reload.anim"))) + "edits {\n    bone root {\n        t 1 0.5 0 0\n    }\n}\n");
        var parent = Pose(Import(Path.Combine(folder, "arms.mesh"), out _), "reload", 0.1f);
        var variant = Import(path, out _);
        var after = Pose(variant, "reload", 0.1f);
        var root = Array.IndexOf(variant.JointNames, "root");
        Same(parent[root], after[root], "root");
        Assert.True(Vector3.Distance(before[root].Translation, after[root].Translation) > 0.4f);
        // The layer's own edit is still on top.
        var arm = Array.IndexOf(variant.JointNames, "arm");
        Assert.False(MathF.Abs(Quaternion.Dot(parent[arm].Rotation, after[arm].Rotation)) > 1 - 1e-4f);
    }

    [Fact]
    public void EditsPastTheParentClipsEndAreDroppedWithAWarning()
    {
        var path = Fixture(out var folder);
        MeshPropTests.Write(folder, "arms_v/reload.anim", ReloadLayer.Replace("r 1 0 0 30", "r 1 0 0 30\n        r 9 0 0 10"));
        Import(path, out var diagnostics);
        Assert.Contains(diagnostics, d => d.Message.Contains("1 edit key past `reload`'s last frame 2 dropped"));
    }

    // ---- the editor's document ----

    private static void WithPalette(Action action)
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try { action(); }
        finally { MeshDocument.Palettes = previous; }
    }

    [Fact]
    public void AnEditMakesALayerAndTheSaveWritesOnlyItsBlockAndFile()
    {
        var path = Fixture(out var folder, clips: "");
        var meshBytes = File.ReadAllBytes(path);
        var parentReload = File.ReadAllBytes(Path.Combine(folder, "reload.anim"));
        var layerPath = Path.Combine(folder, "arms_v", "pump.anim");
        WithPalette(() =>
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "arms_v" };
            document.Load();
            Assert.Null(document.SourceError);

            // The editor's pose: an inherited clip is the parent's as a layer with no edits.
            var pose = new MeshPose { EditsFor = c => document.ClipEdits(c.Name) };
            pose.Sync(document.Source, document.Rig, null, 10);
            var pump = pose.Clips[pose.FindClip("pump")];
            Assert.Equal(MeshClipKind.Inherited, pump.Kind);
            Assert.True(pump.Anim.Edits.IsEmpty);

            // The first edit: its layer (the editor's CommitEdits does both in one undo step).
            Assert.True(document.AdjustClip("pump"));
            Assert.False(document.AdjustClip("pump"));
            var edits = AnimEdits.Empty.WithKey("arm", AnimChannel.Rotation, 1, new Vector3(0, 0, 20));
            document.SetClipEdits("pump", edits);
            pose.Sync(document.Source, document.Rig, null, 10);
            pump = pose.Clips[pose.FindClip("pump")];
            Assert.Equal(MeshClipKind.Adjusted, pump.Kind);
            Assert.Equal("pump", pump.BaseName);
            Assert.Equal(layerPath, pump.Path);

            // The save: the .mesh gains the clips block alone, the layer's file holds the edits
            // alone, the parent's clip is untouched.
            var changed = document.ChangedClipFiles();
            Assert.Equal(layerPath, Assert.Single(changed).Path);
            document.Save();
            var saved = Lf(File.ReadAllText(path));
            Assert.Equal(Variant("clips {\n    clip pump \"arms_v/pump.anim\" over=pump\n}\n"), saved);
            Assert.Equal(parentReload, File.ReadAllBytes(Path.Combine(folder, "reload.anim")));
            var layer = AnimFile.Load(layerPath);
            Assert.Empty(layer.Bones);
            Assert.Null(layer.Loop);
            Assert.True(layer.Edits.SameAs(edits));

            // It reads back as the layer.
            var again = MeshFile.LoadResolved(path);
            Assert.Equal("pump", again.FindClip("pump")!.Base!.Name);

            // Remove adjustments: the line goes, the file stays, the parent's clip plays again.
            Assert.True(document.RemoveOwnClip("pump"));
            Assert.Null(document.ClipEdits("pump"));
            Assert.Empty(document.ChangedClipFiles());
            document.Save();
            Assert.Equal(meshBytes, File.ReadAllBytes(path));
            Assert.True(File.Exists(layerPath));
        });
    }

    // A layer is put together with another program's as a clip is; one made anew replaces the file
    // left of the adjustments that were removed.
    [Fact]
    public void ALayerAnotherProgramWroteIsPutTogetherAndARemovedOneStaysGone()
    {
        var path = Fixture(out var folder, clips: "");
        var layerPath = Path.Combine(folder, "arms_v", "pump.anim");
        static AnimEdits Key(AnimEdits edits, int frame) => edits.WithKey("arm", AnimChannel.Rotation, frame, new Vector3(0, 0, 20));
        WithPalette(() =>
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "arms_v" };
            document.Load();
            Assert.True(document.AdjustClip("pump"));
            document.SetClipEdits("pump", Key(AnimEdits.Empty, 1));
            MeshPropTests.Write(folder, "arms_v/pump.anim", AnimFile.LayerText(10, Key(AnimEdits.Empty, 0)));
            document.Save();
            Assert.Equal([0, 1], AnimFile.Load(layerPath).Edits.Frames());

            Assert.True(document.RemoveOwnClip("pump"));
            document.Save();
            var inherited = document.Source.LoadClipForEditing(document.Source.FindClip("pump")!);
            Assert.True(document.AdjustClip("pump"));
            document.SetClipEdits("pump", Key(inherited.Edits, 2), inherited);
            document.Save();
            Assert.Equal([2], AnimFile.Load(layerPath).Edits.Frames());
        });
    }
}
