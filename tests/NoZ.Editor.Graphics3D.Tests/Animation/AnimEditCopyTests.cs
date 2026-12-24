//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Copy and paste of Animate's edits between clips (AnimEditCopy; the mesh editor's Ctrl+C /
//  Ctrl+V, MeshEditor.AnimCopy.cs): one bone's track pasted into another clip replaces that
//  bone's edits there and leaves the other bones alone, one undo step restores it; every bone's
//  edits copied and pasted; a bone the target rig lacks is skipped (none left: refused); keys past
//  the target's end are dropped (a channel with all of them past it keeps its last on the end); a
//  paste onto a variant's clip of its parent's goes onto its layer (none yet: from no edits). Fixtures: fixtures/props (arms, prop bones
//  `gun/mag`, `shotgun/shell`) and RigTests' rig.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class AnimEditCopyTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "skin"), (5, "wood_brown"), (1, "tan_flat_dark_earth"), (2, "metal_iron_dark"), (3, "wood_weathered_brown")]);

    private static AnimKey Key(float frame, float x, float y, float z) => new(frame, new Vector3(x, y, z));

    private static AnimEdits Edits(params AnimEditBone[] bones) => new(bones);

    private static AnimEditBone Bone(string name, AnimKey[] rotation, AnimKey[] translation) => new(name, rotation, translation);

    private static void WithPalette(Action action)
    {
        var previous = MeshDocument.Palettes;
        var previousClipboard = AnimEditCopy.Clipboard;
        MeshDocument.Palettes = _ => Palette;
        try { action(); }
        finally
        {
            MeshDocument.Palettes = previous;
            AnimEditCopy.Clipboard = previousClipboard;
        }
    }

    private static (SkinnedMeshDocument Document, MeshPose Pose) Open(string path)
    {
        var document = new SkinnedMeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        document.Load();
        Assert.Null(document.SourceError);
        var pose = new MeshPose { EditsFor = clip => document.ClipEdits(clip.Name) };
        pose.Sync(document.Source, document.Rig, null, 30);
        return (document, pose);
    }

    private static MeshPoseClip Clip(MeshPose pose, string name) => pose.Clips[pose.FindClip(name)];

    private static AnimEdits Saved(MeshDocument document, MeshPoseClip clip) => document.ClipEdits(clip.Name) ?? clip.Anim.Edits;

    private static void SameTrack(AnimEditBone? expected, AnimEditBone? actual)
    {
        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.Equal(expected!.Rotation, actual!.Rotation);
        Assert.Equal(expected.Translation, actual.Translation);
    }

    // The arms fixture with edits on reload (gun/mag, arm) and on pump (gun/mag, arm, shotgun/shell).
    private static (SkinnedMeshDocument, MeshPose) Arms()
    {
        var path = MeshPropTests.WriteFixture(MeshPropTests.NewFolder());
        var (document, pose) = Open(path);
        document.SetClipEdits("reload", Edits(
            Bone("gun/mag", [Key(0, 0, 0, 0), Key(2, 10, 0, -5)], [Key(1, 0, 0.02f, 0)]),
            Bone("arm", [Key(1, 0, 0, 15)], [])));
        document.SetClipEdits("pump", Edits(
            Bone("gun/mag", [], [Key(2, 0, -0.01f, 0)]),
            Bone("arm", [Key(0, 5, 0, 0)], []),
            Bone("shotgun/shell", [Key(1, 0, 30, 0)], [])));
        return (document, pose);
    }

    [Fact]
    public void OneBonePastedIntoAnotherClipReplacesItsEditsAndUndoesInOneStep() => WithPalette(() =>
    {
        var (document, pose) = Arms();
        var reload = Clip(pose, "reload");
        var pump = Clip(pose, "pump");
        var source = Saved(document, reload);
        var before = Saved(document, pump);

        // Nothing to copy on a bone without edits.
        Assert.Null(AnimEditCopy.Take("arms", "reload", source, "shotgun/shell"));
        var copy = AnimEditCopy.Take("arms", "reload", source, "gun/mag")!;
        Assert.Equal("3 keys of gun/mag from reload", copy.Text);
        Assert.Equal(3, copy.KeyCount);

        var paste = copy.PasteInto(document, pump);
        Assert.Null(paste.Refused);
        Assert.True(paste.Changed);
        Assert.Equal(["gun/mag"], paste.Pasted);
        Assert.Equal(3, paste.Keys);
        Assert.Equal(0, paste.Dropped);
        // Copying left the source alone; the paste itself changes nothing until it is set.
        Assert.Same(source, Saved(document, reload));
        Assert.Same(before, Saved(document, pump));

        // One undo step: a snapshot, then one change.
        var snapshot = new SkinnedMeshDocument();
        snapshot.Clone(document);
        document.SetClipEdits("pump", paste.Edits);
        var after = Saved(document, pump);
        SameTrack(source.Find("gun/mag"), after.Find("gun/mag"));
        SameTrack(before.Find("arm"), after.Find("arm"));
        SameTrack(before.Find("shotgun/shell"), after.Find("shotgun/shell"));
        Assert.Equal(3, after.Bones.Count);
        Assert.True(Saved(document, reload).SameAs(source));

        document.Clone(snapshot);
        Assert.True(Saved(document, pump).SameAs(before));

        // Pasted onto the clip it came from: nothing changes.
        var again = copy.PasteInto(document, reload);
        Assert.False(again.Changed);
        Assert.True(again.Edits.SameAs(source));
    });

    [Fact]
    public void EveryBonesEditsCopyAndPaste() => WithPalette(() =>
    {
        var (document, pose) = Arms();
        var reload = Clip(pose, "reload");
        var pump = Clip(pose, "pump");
        var source = Saved(document, reload);
        var before = Saved(document, pump);
        var copy = AnimEditCopy.Take("arms", "reload", source, bone: null)!;
        Assert.Null(copy.Bone);
        Assert.Equal(4, copy.KeyCount);
        Assert.Equal("4 keys on 2 bones from reload", copy.Text);

        var paste = copy.PasteInto(document, pump);
        Assert.True(paste.Changed);
        Assert.Equal(["gun/mag", "arm"], paste.Pasted);
        SameTrack(source.Find("gun/mag"), paste.Edits.Find("gun/mag"));
        SameTrack(source.Find("arm"), paste.Edits.Find("arm"));
        // A bone the copy doesn't name keeps its edits.
        SameTrack(before.Find("shotgun/shell"), paste.Edits.Find("shotgun/shell"));
        // An empty clip's edits: nothing to copy.
        Assert.Null(AnimEditCopy.Take("arms", "x", AnimEdits.Empty, null));
    });

    [Fact]
    public void BonesTheTargetRigLacksAreSkipped() => WithPalette(() =>
    {
        // Copied in RigTests' rig (arm, spine), pasted into the arms (arm, no spine).
        var rigEdits = Edits(
            Bone("arm", [Key(1, 0, 0, 20)], []),
            Bone("spine", [Key(0, 5, 0, 0), Key(2, 0, 0, 0)], []));
        var (document, pose) = Arms();
        var pump = Clip(pose, "pump");
        var before = Saved(document, pump);

        var copy = AnimEditCopy.Take("rig", "wave", rigEdits, null)!;
        var paste = copy.PasteInto(document, pump);
        Assert.Null(paste.Refused);
        Assert.Equal(["arm"], paste.Pasted);
        Assert.Equal(["spine"], paste.Skipped);
        Assert.Contains("skipped (not in this rig): spine", paste.Message);
        SameTrack(rigEdits.Find("arm"), paste.Edits.Find("arm"));
        Assert.Null(paste.Edits.Find("spine"));
        SameTrack(before.Find("gun/mag"), paste.Edits.Find("gun/mag"));

        // Only bones it lacks: refused, the edits as they were.
        var spine = AnimEditCopy.Take("rig", "wave", rigEdits, "spine")!;
        var refused = spine.PasteInto(document, pump);
        Assert.NotNull(refused.Refused);
        Assert.False(refused.Changed);
        Assert.Same(before, refused.Edits);
    });

    [Fact]
    public void KeysPastTheEndAreDroppedAndAChannelAllPastItEndsOnTheLastFrame() => WithPalette(() =>
    {
        // wave ends at 12, lift at 10.
        var (document, pose) = Open(RigTests.WriteFixture());
        var wave = Clip(pose, "wave");
        var lift = Clip(pose, "lift");
        Assert.Equal(12, wave.EndFrame);
        Assert.Equal(10, lift.EndFrame);
        document.SetClipEdits("wave", Edits(Bone("arm",
            [Key(2, 0, 0, 10), Key(8, 0, 0, 20), Key(11, 0, 0, 30), Key(12, 0, 0, 0)],
            [Key(11, 0, 0.01f, 0), Key(12, 0, 0.03f, 0)])));
        var copy = AnimEditCopy.Take("rig", "wave", Saved(document, wave), "arm")!;
        Assert.Equal(6, copy.KeyCount);

        var paste = copy.PasteInto(document, lift);
        var arm = paste.Edits.Find("arm")!;
        Assert.Equal([Key(2, 0, 0, 10), Key(8, 0, 0, 20)], arm.Rotation);
        Assert.Equal([Key(10, 0, 0.03f, 0)], arm.Translation);
        Assert.Equal(3, paste.Dropped);
        Assert.Equal(1, paste.Clamped);
        Assert.Equal(3, paste.Keys);
        Assert.Contains("3 keys past frame 10 dropped", paste.Message);
        Assert.Contains("1 channel past the end keyed at frame 10", paste.Message);

        // Back onto the longer clip: every key as copied.
        var back = AnimEditCopy.Take("rig", "lift", paste.Edits, "arm")!.PasteInto(document, wave);
        Assert.Equal(0, back.Dropped);
        Assert.Equal(arm.Rotation, back.Edits.Find("arm")!.Rotation);
    });

    [Fact]
    public void APasteOntoAVariantsClipStartsFromItsLayer() => WithPalette(() =>
    {
        var parentPath = RigTests.WriteFixture();
        var folder = Path.GetDirectoryName(parentPath)!;
        var variantPath = Path.Combine(folder, "variant.mesh");
        File.WriteAllText(variantPath, """
            version 1
            parent "rig.mesh"
            palette palette
            vertices {
                v -0.2 1 0 { w hips 1 }
                v 0.2 1 0 { w hips 1 }
                v 0.2 1.5 0 { w spine 1 }
                v -0.2 1.5 0 { w spine 1 }
            }
            faces {
                f 0 1 2 3 gradient=skin
            }

            """.Replace("\r\n", "\n"));
        var (document, pose) = Open(variantPath);
        Assert.True(document.Source.IsResolvedVariant);
        var wave = Clip(pose, "wave");
        var before = Saved(document, wave);

        // The parent's edits are the layer's base, not the layer: a paste starts from none.
        Assert.True(before.IsEmpty);
        Assert.Equal(MeshClipKind.Inherited, wave.Kind);
        var copy = AnimEditCopy.Take("rig", "lift", Edits(Bone("arm", [Key(1, 0, 0, 20)], [])), "arm")!;
        var paste = copy.PasteInto(document, wave);
        Assert.Null(paste.Refused);
        Assert.True(paste.Changed);
        Assert.Equal([Key(1, 0, 0, 20)], paste.Edits.Find("arm")!.Rotation);
        Assert.Single(paste.Edits.Bones);
    });
}
