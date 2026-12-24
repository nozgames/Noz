//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A variant's (a kit's, an item's) loop button sets its parent's clip flag
//  (MeshEditor.Anim.cs "animation"): the clips' document is the parent's
//  (MeshDocument.ClipOwner), the step is kept on the variant's undo stack
//  (Undo.RecordOn) and marks the parent modified, not the variant; the variant's pose plays with
//  the parent document's flag, unsaved included (its edits wrap); undo and redo in the variant's
//  editor take it back and forth; the parent's save writes only the clip's header line.
//

using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection("Workspace")]
public class AnimVariantLoopTests : IDisposable
{
    public void Dispose()
    {
        MeshPropImports.Documents = null;
        Workspace.EndChainForTests();
    }

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private const string Rigged = """
        version 1
        palette palette
        bones {
            bone hips { head 0 1 0; length 0.5 }
            bone spine parent=hips { head 0 1.5 0; length 0.5 }
            bone arm parent=spine { head 0 2 0; rot 0 0 -90; length 0.5 }
        }
        clips {
            clip wave wave.anim
        }
        vertices {
            v -0.1 1 0 { w hips 1 }
            v 0.1 1 0 { w hips 1 }
            v 0.1 1.5 0 { w spine 1 }
            v -0.1 1.5 0 { w spine 1 }
            v 0.1 2 0 { w arm 1 }
            v -0.1 2 0 { w arm 1 }
        }
        faces {
            f 0 1 2 3 gradient=skin
            f 3 2 4 5 gradient=skin
        }

        """;

    private const string Variant = """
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
            f 0 1 2 3 gradient=skin tone=0.3
        }

        """;

    // Edits at frames 3 and 6 only: past 6 a held clip keeps frame 6's offset, a looping one
    // heads back toward frame 3's.
    private const string Wave = """
        version 1
        anim fps=24 end=12 root_speed=0.5
        bone arm {
            r 0 0 0 0
            r 6 0 0 45
            r 12 0 0 0
        }
        edits {
            bone arm {
                r 3 0 0 -20
                r 6 0 0 30
            }
        }

        """;

    private sealed class Stub(Document document) : DocumentEditor(document) { }

    private static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Lf(text)));
        return path;
    }

    private static void WithPalette(Action action)
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        try { action(); }
        finally { MeshDocument.Palettes = previous; }
    }

    [Fact]
    public void AVariantSetsItsParentsFlagAsItsOwnUndoStep()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_variant_loop_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var parentPath = Write(folder, "rig.mesh", Rigged);
        var variantPath = Write(folder, "rig_variant.mesh", Variant);
        var wavePath = Write(folder, "wave.anim", Wave);
        var parentBytes = File.ReadAllBytes(parentPath);
        var variantBytes = File.ReadAllBytes(variantPath);
        var waveText = File.ReadAllText(wavePath);
        WithPalette(() =>
        {
            var parent = new SkinnedMeshDocument { Path = parentPath, Name = "rig" };
            parent.Load();
            var variant = new SkinnedMeshDocument { Path = variantPath, Name = "rig_variant" };
            variant.Load();
            Assert.Null(variant.SourceError);
            Assert.True(variant.Source.IsResolvedVariant);
            MeshDocument? Find(string path) =>
                MeshFile.SamePath(path, parentPath) ? parent : MeshFile.SamePath(path, variantPath) ? variant : null;

            // The clips' document: the parent's open document for the variant (OpenParentDocument),
            // its own for the parent; none when the parent's document isn't there.
            MeshPropImports.Documents = _ => null;
            Assert.Null(variant.ClipOwner());
            MeshPropImports.Documents = Find;
            Assert.Same(parent, variant.OpenParentDocument);
            Assert.Same(parent, variant.ClipOwner());
            Assert.Same(parent, parent.ClipOwner());

            // The variant's pose, as its editor sets it up: the loop flag from the clips' document.
            var pose = new MeshPose { LoopFor = clip => variant.ClipLoop(clip.Name) ?? variant.ClipOwner()?.ClipLoop(clip.Name) };
            pose.Sync(variant.Source, variant.Rig, null, 30);
            var wave = pose.FindClip("wave");
            Assert.True(pose.Choose(wave, play: false));
            var clip = pose.Clips[wave];
            Assert.False(pose.Loops(clip));
            Assert.True(pose.SetFrame(10));
            pose.Evaluate();
            var held = pose.Local.ToArray();

            // The variant's editor sets it: one step on the variant's stack, the parent modified.
            Workspace.BeginChainForTests(new Stub(variant));
            Assert.False(parent.IsModified);
            Assert.False(variant.IsModified);
            Undo.RecordOn(variant, parent);
            parent.SetClipLoop("wave", true);
            Assert.True(parent.IsModified);
            Assert.False(variant.IsModified);
            Assert.Single(parent.ChangedClipFiles());
            Assert.Empty(variant.ChangedClipFiles());

            // The variant plays it at once (unsaved): it loops and its edits wrap.
            pose.Invalidate();
            Assert.True(pose.Loops(clip));
            Assert.True(pose.Loop);
            pose.Evaluate();
            var wrapped = pose.Local.ToArray();
            var expected = new JointPose[wrapped.Length];
            clip.Sampler.Evaluate(10, clip.Anim.Edits, expected, loops: true);
            Assert.Equal(expected, wrapped);
            Assert.NotEqual(held, wrapped);

            // Ctrl+Z in the variant's editor takes it back on the parent, Ctrl+Y again.
            Assert.True(Undo.DoUndo());
            Assert.Null(parent.ClipLoop("wave"));
            Assert.Empty(parent.ChangedClipFiles());
            pose.Invalidate();
            Assert.False(pose.Loops(clip));
            pose.Evaluate();
            Assert.Equal(held, pose.Local.ToArray());
            Assert.True(Undo.DoRedo());
            Assert.True(parent.ClipLoop("wave"));
            Assert.False(variant.IsModified);

            // The parent's save (Ctrl+S saves every modified document) writes the header line
            // only; the .mesh files are as they were.
            parent.Save();
            var saved = File.ReadAllText(wavePath);
            var before = waveText.Split('\n');
            var after = saved.Split('\n');
            Assert.Equal(before.Length, after.Length);
            Assert.Equal([1], Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]));
            Assert.Equal("anim fps=24 end=12 root_speed=0.5 loop=#true", after[1]);
            Assert.Equal(parentBytes, File.ReadAllBytes(parentPath));
            Assert.Equal(variantBytes, File.ReadAllBytes(variantPath));
            Assert.False(parent.IsModified);
        });
    }
}
