//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip's `loop` flag set from the mesh editor (the ANIMATION section's loop button,
//  `meshanim loop on|off`; docs/MeshFormat.md "Edits"): the header rewrite leaves every
//  other byte alone (AnimFile.WithLoop), the flag is one undo step in the document and a save
//  writes only that line, the edits wrap round the clip's end once it is set (preview and bake
//  alike), and the figure's clips, which have no edits, bake byte for byte as before.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class AnimLoopTests
{
    private static string Lf(string text) => text.Replace("\r\n", "\n");

    // The wave clip without a loop flag, with edits on the arm at frames 3 and 6 only: past 6 a
    // held clip keeps frame 6's offset, a looping one heads back to frame 3's (at 15 = 3 + 12).
    private const string Wave = """
        version 1
        anim fps=24 end=12 root_speed=0.5
        bone spine {
            r 0 0 0 0
            r 6 20 0 10
            r 12 0 0 0
        }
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

    private static string[] Lines(string text) => text.Split('\n');

    // Lines that differ (same line count expected).
    private static List<int> Changed(string a, string b)
    {
        var la = Lines(a);
        var lb = Lines(b);
        Assert.Equal(la.Length, lb.Length);
        return [.. Enumerable.Range(0, la.Length).Where(i => la[i] != lb[i])];
    }

    [Fact]
    public void HeaderRoundTripIsByteStable()
    {
        var text = Lf(Wave);
        var on = AnimFile.WithLoop(text, true, "wave.anim");
        // Only the header line, where the converter puts the flag (after root_speed).
        Assert.Equal([1], Changed(text, on));
        Assert.Equal("anim fps=24 end=12 root_speed=0.5 loop=#true", Lines(on)[1]);
        Assert.True(AnimFile.Parse(on, "wave.anim").Loop);
        // The canonical form: what Write (and the converter) give for that clip.
        Assert.Equal(on, AnimFile.Parse(on, "wave.anim").Write());
        // Set again: the same bytes; off: only the value, and back on: the same bytes again.
        Assert.Equal(on, AnimFile.WithLoop(on, true));
        var off = AnimFile.WithLoop(on, false);
        Assert.Equal("anim fps=24 end=12 root_speed=0.5 loop=#false", Lines(off)[1]);
        Assert.False(AnimFile.Parse(off, "wave.anim").Loop);
        Assert.Equal(on, AnimFile.WithLoop(off, true));
        // The edits survive both ways, and an edits save after it leaves the header alone.
        Assert.True(AnimFile.Parse(on, "w").Edits.SameAs(AnimFile.Parse(text, "w").Edits));
        var edited = AnimFile.WithEdits(on, AnimFile.Parse(on, "w").Edits.WithKey("arm", AnimChannel.Rotation, 9, Vector3.Zero));
        Assert.Equal("anim fps=24 end=12 root_speed=0.5 loop=#true", Lines(edited)[1]);

        // CRLF files keep CRLF; a trailing comment stays after the flag; a header with nothing but
        // fps; a file whose header is its last line without a newline.
        var crlf = text.Replace("\n", "\r\n");
        Assert.Equal(on.Replace("\n", "\r\n"), AnimFile.WithLoop(crlf, true));
        Assert.Equal("version 1\nanim fps=24 end=4 loop=#true // idle\n", AnimFile.WithLoop("version 1\nanim fps=24 end=4 // idle\n", true));
        Assert.Equal("version 1\nanim fps=30 loop=#true\n", AnimFile.WithLoop("version 1\nanim fps=30\n", true));
        Assert.Equal("version 1\nanim fps=30 loop=#true", AnimFile.WithLoop("version 1\nanim fps=30", true));
    }

    // 24 frames at 32 fps are 22.5 baked ones at 30: a loop baked at 30 lost its last half frame and
    // jumped at the seam (the Shieldbearer's walk_back, 2026-12-21).
    [Theory]
    [InlineData(32, 24, true, 23, 22 / 0.75f)]     // 22.5 frames: cut off at 30
    [InlineData(33, 36, true, 34, 33 / (36f / 33f))] // 32.7 frames: held at 30
    [InlineData(24, 24, true, 31, 30f)]             // whole: as asked
    [InlineData(32, 24, false, 23, 30f)]            // a one-shot: as asked
    public void ALoopBakesToEndOnItsLastFrame(int fps, int end, bool loop, int frames, float rate)
    {
        var mesh = MeshFile.Parse(Lf("""
            version 1
            bones {
                bone root { head 0 0 0; length 1 }
            }

            """), "loop.mesh");
        var anim = AnimFile.Parse($"version 1\nanim fps={fps} end={end} loop={(loop ? "#true" : "#false")}\n" +
            $"bone root {{\n    r 0 0 0 0\n    r {end / 2} 0 40 0\n    r {end} 0 0 0\n}}\n", "loop.anim");
        var baked = RigImporter.BakeClip(RigImporter.BuildRig(mesh, [])!, anim, "loop", 30, []);
        Assert.Equal(frames, baked.FrameCount);
        Assert.Equal(rate, baked.SampleRate, 0.001f);
        if (!loop) return;
        Assert.Equal(anim.Duration, (baked.FrameCount - 1) / baked.SampleRate, 0.0001f);
        Assert.True(MathF.Abs(Quaternion.Dot(baked.GetFrame(0)[0].Rotation, baked.GetFrame(baked.FrameCount - 1)[0].Rotation)) > 0.999999f);
    }

    [Fact]
    public void FigureClipHeadersChangeOnlyTheirHeaderLine()
    {
        foreach (var name in (string[])["idle", "walk", "run", "dash"])
        {
            var path = Path.Combine(EngineFolder.FigureClips, name + ".anim");
            var text = File.ReadAllText(path);
            var on = AnimFile.WithLoop(text, true, path!);
            var lines = Changed(text, on);
            // A clip already looping changes nothing.
            if (AnimFile.Parse(text, path!).Loop == true) Assert.Empty(lines);
            else Assert.Equal([1], lines);
            // (A direction= may follow it on the line.)
            Assert.Matches(@" loop=#true( direction=\w+)?$", Lines(on)[1].TrimEnd('\r'));
        }
    }

    private static string WriteFixture(out string wavePath)
    {
        var path = RigTests.WriteFixture();
        wavePath = Path.Combine(Path.GetDirectoryName(path)!, "anims", "wave.anim");
        File.WriteAllText(wavePath, Lf(Wave));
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
    public void TheFlagIsOneUndoStepWrapsTheEditsAndSavesOnlyTheHeader()
    {
        var path = WriteFixture(out var wavePath);
        var folder = Path.GetDirectoryName(path)!;
        var meshBytes = File.ReadAllBytes(path);
        var waveText = File.ReadAllText(wavePath);
        var liftBytes = File.ReadAllBytes(Path.Combine(folder, "lift.anim"));
        WithPalette(() =>
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "rig" };
            document.Load();
            var pose = new MeshPose { EditsFor = clip => document.ClipEdits(clip.Name), LoopFor = clip => document.ClipLoop(clip.Name) };
            pose.Sync(document.Source, document.Rig, null, 30);
            var wave = pose.FindClip("wave");
            Assert.True(pose.Choose(wave, play: false));
            var clip = pose.Clips[wave];
            var arm = document.Rig!.FindJoint("arm");
            var edits = clip.Anim.Edits;

            // The file doesn't say: it plays once and the edits hold past their last key.
            Assert.False(pose.Loops(clip));
            Assert.False(pose.Loop);
            Assert.True(pose.SetFrame(10));
            pose.Evaluate();
            var held = pose.Local.ToArray();
            var at6 = new JointPose[held.Length];
            var base6 = new JointPose[held.Length];
            var base10 = new JointPose[held.Length];
            clip.Sampler.Evaluate(6, edits, at6);
            clip.Sampler.Base(6, base6);
            clip.Sampler.Base(10, base10);
            // Held: frame 10's offset is frame 6's.
            var offset6 = Quaternion.Normalize(Quaternion.Conjugate(base6[arm].Rotation) * at6[arm].Rotation);
            var offset10 = Quaternion.Normalize(Quaternion.Conjugate(base10[arm].Rotation) * held[arm].Rotation);
            Assert.True(MathF.Abs(Quaternion.Dot(offset6, offset10)) > 1 - 1e-5f);

            // Set (one undo step: a clone before the change, as Undo.Record takes).
            var snapshot = new SkinnedMeshDocument();
            snapshot.Clone(document);
            var revision = document.ClipEditsRevision;
            document.SetClipLoop("wave", true);
            Assert.NotEqual(revision, document.ClipEditsRevision);
            pose.Invalidate();
            Assert.True(pose.Loops(clip));
            Assert.True(pose.Loop);
            pose.Evaluate();
            var wrapped = pose.Local.ToArray();
            // The edits wrap now: frame 10 heads back toward frame 3's key, as the looping sampler says.
            Assert.NotEqual(held[arm], wrapped[arm]);
            var expected = new JointPose[held.Length];
            clip.Sampler.Evaluate(10, edits, expected, loops: true);
            Assert.Equal(expected, wrapped);
            // Frame 0 too: it is frame 12, between the last key (6) and the first (3 + 12).
            Assert.True(pose.SetFrame(0));
            pose.Evaluate();
            var at0 = pose.Local.ToArray();
            clip.Sampler.Evaluate(0, edits, expected, loops: false);
            Assert.NotEqual(expected[arm], at0[arm]);
            Assert.Single(document.ChangedClipFiles());

            // Undo: exactly as before, nothing to save.
            document.Clone(snapshot);
            pose.Invalidate();
            Assert.False(pose.Loops(clip));
            Assert.True(pose.SetFrame(10));
            pose.Evaluate();
            Assert.Equal(held, pose.Local.ToArray());
            Assert.Empty(document.ChangedClipFiles());
            // Off on a file that doesn't say: the same as the file, nothing to save either.
            document.SetClipLoop("wave", false);
            Assert.Empty(document.ChangedClipFiles());

            // Redo and save: only the header line of wave.anim; the .mesh and lift.anim as they were.
            document.SetClipLoop("wave", true);
            document.Save();
            var saved = File.ReadAllText(wavePath);
            Assert.Equal([1], Changed(waveText, saved));
            Assert.Equal("anim fps=24 end=12 root_speed=0.5 loop=#true", Lines(saved)[1]);
            Assert.Equal(meshBytes, File.ReadAllBytes(path));
            Assert.Equal(liftBytes, File.ReadAllBytes(Path.Combine(folder, "lift.anim")));
            Assert.Empty(document.ChangedClipFiles());

            // The export bakes what the editor showed: the edits wrapped.
            var source = MeshFile.Load(path);
            var baked = RigImporter.BakeClips(source, RigImporter.BuildRig(source, [])!, 24, []).Single(c => c.Name == "wave");
            Assert.True(pose.SetTime(10 / 24f));
            pose.Evaluate();
            Assert.Equal(baked.GetFrame(10).ToArray(), pose.Local.ToArray());
        });
    }

    private static string CopyFigure(out string folder)
    {
        folder = Path.Combine(Path.GetTempPath(), "noz_animloop_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "figure.mesh");
        File.Copy(EngineFolder.Figure, path);
        File.Copy(EngineFolder.Figure + ".meta", path + ".meta");
        var clips = Path.Combine(folder, "figure");
        Directory.CreateDirectory(clips);
        foreach (var anim in Directory.GetFiles(EngineFolder.FigureClips, "*.anim"))
            File.Copy(anim, Path.Combine(clips, Path.GetFileName(anim)));
        return path;
    }

    [Fact]
    public void FigureRebakeWithTheFlagAddsOnlyItsLoops()
    {
        var path = CopyFigure(out var folder);
        WithPalette(() =>
        {
            var meta = PropertySet.LoadFile(path + ".meta")!;
            var clips = Path.Combine(folder, "figure");
            // The clips as the converter wrote them, before the flag (the repo's now carry it).
            foreach (var file in Directory.GetFiles(clips, "*.anim"))
            {
                var lines = File.ReadAllText(file).Split('\n');
                lines[1] = lines[1].Replace(" loop=#true", "", StringComparison.Ordinal);
                File.WriteAllText(file, string.Join('\n', lines));
                Assert.Null(AnimFile.Parse(File.ReadAllText(file), file).Loop);
            }
            var document = new SkinnedMeshDocument { Path = path, Name = "figure" };
            document.Load();
            var before = Path.Combine(folder, "before.skinnedmesh");
            document.Export(before, meta);

            var texts = new Dictionary<string, string>();
            foreach (var name in (string[])["idle", "walk", "run", "dash"])
                texts[name] = File.ReadAllText(Path.Combine(clips, name + ".anim"));
            var meshBytes = File.ReadAllBytes(path);
            foreach (var name in (string[])["idle", "walk", "run"])
                document.SetClipLoop(name, true);
            Assert.Equal(3, document.ChangedClipFiles().Count);
            document.Save();

            foreach (var (name, text) in texts)
            {
                var now = File.ReadAllText(Path.Combine(clips, name + ".anim"));
                if (name == "dash") Assert.Equal(text, now);
                else
                {
                    Assert.Equal([1], Changed(text, now));
                    Assert.True(AnimFile.Parse(now, name).Loop);
                }
            }
            Assert.Equal(meshBytes, File.ReadAllBytes(path));

            // No edits on the figure's clips: the flag changes nothing else the bake makes, but the
            // rate of a loop that isn't a whole number of baked frames long (his idle), which then
            // ends on its last frame. The bake carries the flag as its last chunk ("CLOP", a byte
            // per clip, written only when a clip loops).
            var reloaded = new SkinnedMeshDocument { Path = path, Name = "figure" };
            reloaded.Load();
            var after = Path.Combine(folder, "after.skinnedmesh");
            reloaded.Export(after, meta);
            var beforeBytes = File.ReadAllBytes(before);
            var afterBytes = File.ReadAllBytes(after);
            Assert.True(afterBytes.Length > beforeBytes.Length);
            Assert.Equal("CLOP"u8.ToArray(), afterBytes[beforeBytes.Length..(beforeBytes.Length + 4)]);
            using var stream = new MemoryStream(afterBytes);
            using var plain = new MemoryStream(beforeBytes);
            var baked = SkinnedMesh.Read(stream, "figure");
            var unflagged = SkinnedMesh.Read(plain, "figure");
            var whole = 0;
            for (var i = 0; i < baked.Clips.Length; i++)
            {
                var clip = baked.Clips[i];
                Assert.Equal(clip.Name is "idle" or "walk" or "run", clip.Loop);
                Assert.Equal(unflagged.Clips[i].FrameCount, clip.FrameCount);
                var length = AnimFile.Parse(File.ReadAllText(Path.Combine(clips, clip.Name + ".anim")), clip.Name).Duration;
                if (clip.Loop && MathF.Abs(length * unflagged.Clips[i].SampleRate - (clip.FrameCount - 1)) > 1e-3f)
                {
                    Assert.Equal(length, (clip.FrameCount - 1) / clip.SampleRate, 0.0001f);
                    continue;
                }
                if (clip.Loop) whole++;
                Assert.Equal(unflagged.Clips[i].SampleRate, clip.SampleRate);
                Assert.Equal(unflagged.Clips[i].Samples, clip.Samples);
            }
            Assert.Equal(1, whole);
        });
    }
}
