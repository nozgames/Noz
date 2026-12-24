//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Additive clip edits (AnimEdits, AnimSampler; docs/MeshFormat.md "Edits"): the
//  curve between keys (through every key, held outside them, wrapped on a loop, C1, no overshoot,
//  large rotations), the `edits` section's text (round trip, a save that leaves every other byte
//  alone), the offset maths (posing a bone to a model-space pose gives that pose whatever the base
//  does), the bake and the editor's preview giving the same pose bit for bit, and a clip without
//  edits (or with only "no change" keys) baking exactly as it did. The rig is RigTests'.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class AnimEditsTests
{
    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static AnimKey[] Keys(params (float Frame, float X, float Y, float Z)[] keys) =>
        [.. keys.Select(k => new AnimKey(k.Frame, new Vector3(k.X, k.Y, k.Z)))];

    // The angle between two rotations (robust near 0: from the chord, not acos of the dot).
    private static float Angle(Quaternion a, Quaternion b)
    {
        a = Quaternion.Normalize(a);
        b = Quaternion.Normalize(b);
        if (Quaternion.Dot(a, b) < 0) b = -b;
        var minus = (a - b).Length();
        var plus = (a + b).Length();
        return 4f * MathF.Atan2(minus, plus);
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void NearRotation(Quaternion expected, Quaternion actual, float radians = 1e-5f) =>
        Assert.True(Angle(expected, actual) <= radians, $"expected {expected}, got {actual} ({Angle(expected, actual)} rad apart)");

    // ---- the curve ----

    [Fact]
    public void CurveGoesThroughEveryKeyAndHoldsOutsideThem()
    {
        var keys = Keys((10, 1, -2, 0), (20, 4, 3, 0), (35, 2, 3, 1));
        var curve = AnimCurve.Translation(keys, period: 0);
        foreach (var key in keys) Assert.Equal(key.Value, curve.Value(key.Frame));
        Assert.Equal(keys[0].Value, curve.Value(0));
        Assert.Equal(keys[0].Value, curve.Value(-5));
        Assert.Equal(keys[^1].Value, curve.Value(36));
        Assert.Equal(keys[^1].Value, curve.Value(1000));
        // One key: that value everywhere.
        var single = AnimCurve.Translation(Keys((7, 1, 2, 3)), 0);
        Assert.Equal(new Vector3(1, 2, 3), single.Value(0));
        Assert.Equal(new Vector3(1, 2, 3), single.Value(50));
        // A rotation key gives its own rotation exactly.
        var rotation = AnimCurve.Rotation(Keys((5, 10, 20, 30), (9, -40, 0, 75)), 0);
        Assert.Equal(Quaternion.Normalize(RigImporter.EulerXyz(new Vector3(-40, 0, 75))), rotation.RotationAt(9));
        Assert.Equal(Quaternion.Normalize(RigImporter.EulerXyz(new Vector3(10, 20, 30))), rotation.RotationAt(0));
    }

    [Fact]
    public void CurveNeverOvershootsAndIsFlatAtTurningPoints()
    {
        // Uneven spacing, a sharp step and a turn: on each span every component stays between the
        // span's two keys.
        var keys = Keys((0, 0, 0, 0), (3, 10, 1, -5), (4, 10.5f, 8, -5), (20, -6, 8, 5), (22, -6, -3, 6));
        var curve = AnimCurve.Translation(keys, 0);
        for (var k = 0; k + 1 < keys.Length; k++)
        {
            var (a, b) = (keys[k], keys[k + 1]);
            for (var f = a.Frame; f <= b.Frame; f += 0.05f)
            {
                var v = curve.Value(f);
                for (var c = 0; c < 3; c++)
                {
                    var lo = MathF.Min(a.Value[c], b.Value[c]) - 1e-5f;
                    var hi = MathF.Max(a.Value[c], b.Value[c]) + 1e-5f;
                    Assert.InRange(v[c], lo, hi);
                }
            }
        }
        // At a component's turning point (x rises to 10.5 at frame 4, then falls) the slope is 0.
        const float h = 1e-3f;
        Assert.True(MathF.Abs(curve.Value(4 + h).X - curve.Value(4).X) / h < 0.05f);
        Assert.True(MathF.Abs(curve.Value(4).X - curve.Value(4 - h).X) / h < 0.05f);
    }

    [Fact]
    public void CurveIsSmoothThroughKeys()
    {
        // C1: the slope just before a key matches the slope just after it.
        var keys = Keys((0, 0, 0, 0), (5, 1, 2, 0), (12, 4, 3, 0), (30, 9, 4, 0));
        var curve = AnimCurve.Translation(keys, 0);
        const float h = 1e-2f;
        foreach (var key in keys[1..^1])
        {
            var before = (curve.Value(key.Frame) - curve.Value(key.Frame - h)) / h;
            var after = (curve.Value(key.Frame + h) - curve.Value(key.Frame)) / h;
            Near(before, after, 0.02f);
            Assert.True(after.X > 0.1f, "a rising run keeps rising through its keys (not flat)");
        }
        // Rotation: the angular speed is continuous through a key too.
        var rotation = AnimCurve.Rotation(Keys((0, 0, 0, 0), (10, 0, 0, 60), (20, 0, 0, 90)), 0);
        var q = rotation.RotationAt(10);
        var speedBefore = Angle(rotation.RotationAt(10 - h), q) / h;
        var speedAfter = Angle(q, rotation.RotationAt(10 + h)) / h;
        Assert.True(MathF.Abs(speedBefore - speedAfter) < 0.01f, $"{speedBefore} vs {speedAfter}");
    }

    [Fact]
    public void LargeRotationsTurnTheSameWayRound()
    {
        // 0, 170, 340 degrees about Z: each step the short way is +170, so the curve keeps turning
        // the same way through 180 (no swing back the long way round).
        var curve = AnimCurve.Rotation(Keys((0, 0, 0, 0), (10, 0, 0, 170), (20, 0, 0, 340)), 0);
        var previous = 0f;
        for (var f = 0.25f; f <= 20f; f += 0.25f)
        {
            var z = curve.Value(f).Z * 180f / MathF.PI;
            Assert.True(z >= previous - 1e-3f, $"frame {f}: {z} after {previous}");
            previous = z;
        }
        Assert.InRange(previous, 339.9f, 340.1f);
        // Halfway between 170 and 340 lies past 180.
        var mid = curve.RotationAt(15);
        var angle = 2f * MathF.Atan2(mid.Z, mid.W) * 180f / MathF.PI;
        if (angle < 0) angle += 360f;
        Assert.InRange(angle, 230f, 280f);
    }

    [Fact]
    public void LoopingCurveWrapsFromTheLastKeyToTheFirst()
    {
        const float period = 40;
        var keys = Keys((10, 0, 0, 0), (20, 1, 0, 0), (30, 0.5f, 0, 0));
        var loop = AnimCurve.Translation(keys, period);
        var hold = AnimCurve.Translation(keys, 0);
        // The clip's end is its start again.
        Near(loop.Value(0), loop.Value(period));
        // Holding: before the first key it is the first; wrapping: on the way from 0.5 (frame 30)
        // to 0 (frame 50 = 10), so frame 40 (= 0) is between them.
        Assert.Equal(0f, hold.Value(0).X);
        Assert.InRange(loop.Value(0).X, 0.0001f, 0.4999f);
        Assert.InRange(loop.Value(35).X, 0.0001f, 0.4999f);
        // Smooth through the wrap: the slope at frame 0 (from frame 40's side) is continuous.
        const float h = 1e-2f;
        var before = (loop.Value(period) - loop.Value(period - h)) / h;
        var after = (loop.Value(h) - loop.Value(0)) / h;
        Near(before, after, 0.02f);
        // The first key is no longer flat: it comes in from the last key's side.
        Assert.Equal(0f, hold.Value(10 + h).X - hold.Value(10).X, 2);
        // A looping rotation wraps the short way too.
        var turn = AnimCurve.Rotation(Keys((0, 0, 0, 10), (20, 0, 0, 170)), period);
        NearRotation(turn.RotationAt(0), turn.RotationAt(period));
    }

    // ---- Euler ----

    [Fact]
    public void EulerConversionRoundTrips()
    {
        var random = new Random(4);
        for (var i = 0; i < 200; i++)
        {
            var euler = new Vector3(random.NextSingle() * 360 - 180, random.NextSingle() * 170 - 85, random.NextSingle() * 360 - 180);
            var q = Quaternion.Normalize(RigImporter.EulerXyz(euler));
            var back = RigImporter.ToEulerXyz(q);
            NearRotation(q, Quaternion.Normalize(RigImporter.EulerXyz(back)), 1e-5f);
            // With a previous, the nearest equivalent: the same angles back.
            Near(euler, RigImporter.ToEulerXyz(q, euler), 2e-3f);
        }
        // Near an earlier set of angles past 180: no jump.
        var wrapped = RigImporter.ToEulerXyz(Quaternion.Normalize(RigImporter.EulerXyz(new Vector3(0, 0, 190))), new Vector3(0, 0, 185));
        Near(new Vector3(0, 0, 190), wrapped, 1e-3f);
    }

    // ---- text ----

    private const string Clip = """
        version 1
        anim fps=24 end=40 loop=#true
        markers {
            marker contact 5
        }
        bone arm {
            r 0 0 0 0
            r 20 0 0 45
            r 40 0 0 0
        }
        edits {
            bone arm {
                r 10 0 0 0
                r 20 0 0 30.5
                t 20 0 0.01 0
            }
            bone spine {
                r 3 1 2 3
            }
        }

        """;

    [Fact]
    public void EditsAndLoopRoundTrip()
    {
        var anim = AnimFile.Parse(Lf(Clip), "clip.anim");
        Assert.Empty(anim.Diagnostics);
        Assert.True(anim.Loop);
        Assert.Equal(2, anim.Edits.Bones.Count);
        Assert.Equal([3, 10, 20], anim.Edits.Frames());
        Assert.Equal([10, 20], anim.Edits.Frames("arm"));
        Assert.Equal(["arm"], anim.Edits.BonesAt(20));
        Assert.Equal(new Vector3(0, 0, 30.5f), anim.Edits.Key("arm", AnimChannel.Rotation, 20)!.Value.Value);
        var written = anim.Write();
        Assert.True(Lf(Clip) == written, written);
        // Without a loop property the file doesn't say (taken as not looping).
        Assert.Null(AnimFile.Parse("version 1\nanim fps=24 end=4\n", "a.anim").Loop);
        Assert.False(AnimFile.Parse("version 1\nanim fps=24 end=4 loop=#false\n", "a.anim").Loop);
        // Fractional frames are rounded (a warning); `s` is ignored (a warning).
        var odd = AnimFile.Parse("version 1\nanim fps=24 end=4\nedits {\n    bone arm {\n        r 1.4 0 0 1\n        s 2 1\n    }\n}\n", "odd.anim");
        Assert.Equal(2, odd.Diagnostics.Count);
        Assert.Equal([1], odd.Edits.Frames("arm"));
    }

    [Fact]
    public void SavingEditsChangesOnlyTheEditsSection()
    {
        var text = Lf(Clip);
        var anim = AnimFile.Parse(text, "clip.anim");
        var start = text.IndexOf("edits {", StringComparison.Ordinal);
        var head = text[..start];

        // Changed: the base above is byte for byte the same.
        var changed = anim.Edits.WithKey("arm", AnimChannel.Rotation, 30, new Vector3(0, 0, -12.34567f));
        var saved = AnimFile.WithEdits(text, changed);
        Assert.StartsWith(head, saved, StringComparison.Ordinal);
        Assert.Contains("r 30 0 0 -12.346", saved, StringComparison.Ordinal);
        Assert.True(AnimFile.Parse(saved, "clip.anim").Edits.SameAs(changed));
        // Saving the same edits again changes nothing.
        Assert.Equal(saved, AnimFile.WithEdits(saved, AnimFile.Parse(saved, "c").Edits));

        // Taken out: the base alone.
        Assert.Equal(head, AnimFile.WithEdits(text, AnimEdits.Empty));
        // Added to a file without one: appended, the rest untouched; and back out exactly.
        var added = AnimFile.WithEdits(head, changed);
        Assert.StartsWith(head, added, StringComparison.Ordinal);
        Assert.Equal(head, AnimFile.WithEdits(added, AnimEdits.Empty));
        // A file whose last line has no newline gets one before the section.
        var bare = head.TrimEnd('\n');
        Assert.StartsWith(bare + "\n", AnimFile.WithEdits(bare, changed), StringComparison.Ordinal);

        // CRLF files keep CRLF.
        var crlf = text.Replace("\n", "\r\n");
        var crlfSaved = AnimFile.WithEdits(crlf, changed);
        Assert.StartsWith(head.Replace("\n", "\r\n"), crlfSaved, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\r", crlfSaved, StringComparison.Ordinal);
        Assert.Equal(crlfSaved.Length, crlfSaved.Replace("\r\n", "").Length + 2 * crlfSaved.Count(c => c == '\n'));

        // A section that isn't last: what follows it is kept.
        var middle = head + "edits {\n    bone arm {\n        r 1 0 0 1\n    }\n}\nbone tail {\n    r 0 0 0 0\n}\n";
        var moved = AnimFile.WithEdits(middle, changed);
        Assert.EndsWith("bone tail {\n    r 0 0 0 0\n}\n", moved, StringComparison.Ordinal);
        Assert.StartsWith(head, moved, StringComparison.Ordinal);
    }

    [Fact]
    public void EditChangesAreNewSets()
    {
        var empty = AnimEdits.Empty;
        var one = empty.WithKey("arm", AnimChannel.Rotation, 10, new Vector3(0, 0, 45));
        Assert.True(empty.IsEmpty);
        var two = one.WithKey("arm", AnimChannel.Translation, 10, new Vector3(0, 0.1f, 0))
                     .WithKey("spine", AnimChannel.Rotation, 10, Vector3.Zero)
                     .WithKey("arm", AnimChannel.Rotation, 4, new Vector3(1, 0, 0));
        Assert.Equal(1, one.KeyCount);
        Assert.Equal(4, two.KeyCount);
        Assert.Equal([4, 10], two.Frames("arm"));
        Assert.Equal(["arm", "spine"], two.BonesAt(10));
        // Retimed: one bone's, or every bone's at that frame (the summary row).
        var moved = two.Retimed("arm", 10, 12);
        Assert.Equal([4, 12], moved.Frames("arm"));
        Assert.Equal([10], moved.Frames("spine"));
        var all = two.Retimed(null, 10, 15);
        Assert.Equal([4, 15], all.Frames("arm"));
        Assert.Equal([15], all.Frames("spine"));
        // Onto a frame with keys: the moved ones replace them.
        var onto = two.Retimed("arm", 4, 10);
        Assert.Equal([10], onto.Frames("arm"));
        Assert.Equal(new Vector3(1, 0, 0), onto.Key("arm", AnimChannel.Rotation, 10)!.Value.Value);
        // Deleted: a bone's, or every bone's at that frame; a bone left without keys goes.
        Assert.Equal([4], two.WithoutKey("arm", 10).Frames("arm"));
        var gone = two.WithoutFrame(10);
        Assert.Equal([4], gone.Frames());
        Assert.Null(gone.Find("spine"));
        Assert.True(two.WithoutFrame(10).WithoutFrame(4).IsEmpty);
        Assert.Same(two, two.WithoutKey("nobody", 10));
    }

    // ---- the offset maths and the bake ----

    private const string Wave = """
        version 1
        anim fps=24 end=12 loop=#true
        bone hips {
            t 0 0 0 0
            t 12 0 0.2 0
        }
        bone spine {
            r 0 0 0 0
            r 6 20 0 10
            r 12 0 0 0
        }
        bone arm {
            r 0 0 0 0
            r 6 0 0 45
            r 12 0 0 0
            s 0 1
            s 12 2
        }

        """;

    private static (Rig Rig, AnimFile Anim) WaveRig(string? edits = null)
    {
        var mesh = MeshFile.Load(RigTests.WriteFixture());
        var rig = RigImporter.BuildRig(mesh, []);
        var anim = AnimFile.Parse(Lf(Wave) + (edits ?? ""), "wave.anim");
        Assert.Empty(anim.Diagnostics);
        return (rig, anim);
    }

    [Fact]
    public void PosingABoneGivesThatPoseWhateverTheBaseDoes()
    {
        var (rig, anim) = WaveRig();
        var sampler = new AnimSampler(rig, anim);
        var arm = rig.FindJoint("arm");
        var parent = rig.Parents[arm];
        var local = new JointPose[rig.JointCount];
        var model = new JointPose[rig.JointCount];
        var edits = AnimEdits.Empty;

        foreach (var frame in new[] { 3, 6, 9 })
        {
            // The final pose at this frame (earlier edits included), and where the arm is wanted:
            // turned and moved in model space.
            sampler.Evaluate(frame, edits, local);
            AnimSampler.ModelPoses(rig.Parents, local, model);
            var wantedRotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(0.3f, 0.2f, 1)), 1.1f + frame * 0.1f) * model[arm].Rotation);
            var wantedHead = model[arm].Translation + new Vector3(0.05f, -0.02f, 0.03f * frame);

            // Solve: the local pose under the parent, then the offset on the base's local.
            var wantedLocal = AnimSampler.LocalFor(model[parent], wantedRotation, wantedHead, local[arm].Scale);
            var basePose = new JointPose[rig.JointCount];
            sampler.Base(frame, basePose);
            var (offsetRotation, offsetTranslation) = AnimSampler.OffsetFor(basePose[arm], wantedLocal);
            // Unrounded: exact to float precision.
            local[arm] = AnimSampler.Apply(basePose[arm], offsetRotation, offsetTranslation);
            AnimSampler.ModelPoses(rig.Parents, local, model);
            NearRotation(wantedRotation, model[arm].Rotation, 1e-5f);
            Near(wantedHead, model[arm].Translation, 1e-5f);

            // As keys (Euler degrees rounded to 0.001, metres to 0.00001), through the curve: the
            // same pose to the written precision.
            var euler = RigImporter.ToEulerXyz(offsetRotation);
            edits = edits.WithKey("arm", AnimChannel.Rotation, frame, euler)
                         .WithKey("arm", AnimChannel.Translation, frame, offsetTranslation);
            sampler.Evaluate(frame, edits, local);
            AnimSampler.ModelPoses(rig.Parents, local, model);
            NearRotation(wantedRotation, model[arm].Rotation, 5e-5f);
            Near(wantedHead, model[arm].Translation, 2e-5f);
        }

        // The model poses are the runtime's (SkinnedMesh.ComputeWorld) ones.
        var world = new Matrix4x4[rig.JointCount];
        var skin = new Matrix4x4[rig.JointCount];
        sampler.Evaluate(6, edits, local);
        AnimSampler.ModelPoses(rig.Parents, local, model);
        SkinnedMesh.ComputeSkin(rig.Parents, Matrix4x4.Identity, rig.InverseBind, local, world, skin);
        for (var j = 0; j < rig.JointCount; j++)
        {
            Near(world[j].Translation, model[j].Translation, 1e-5f);
            Near(Vector3.Transform(Vector3.UnitY, world[j]) - world[j].Translation, Vector3.Transform(Vector3.UnitY * model[j].Scale.Y, model[j].Rotation), 1e-5f);
        }
    }

    [Fact]
    public void OffsetsAreInTheBonesOwnFrame()
    {
        var (rig, anim) = WaveRig();
        var sampler = new AnimSampler(rig, anim);
        var arm = rig.FindJoint("arm");
        var basePose = new JointPose[rig.JointCount];
        var edited = new JointPose[rig.JointCount];
        sampler.Base(6, basePose);
        var edits = AnimEdits.Empty
            .WithKey("arm", AnimChannel.Rotation, 6, new Vector3(0, 0, 30))
            .WithKey("arm", AnimChannel.Translation, 6, new Vector3(0, 0.1f, 0));
        sampler.Evaluate(6, edits, edited);
        var r = Quaternion.Normalize(RigImporter.EulerXyz(new Vector3(0, 0, 30)));
        Assert.Equal(Quaternion.Normalize(basePose[arm].Rotation * r), edited[arm].Rotation);
        Assert.Equal(basePose[arm].Translation + Vector3.Transform(new Vector3(0, 0.1f, 0) * basePose[arm].Scale, basePose[arm].Rotation), edited[arm].Translation);
        Assert.Equal(basePose[arm].Scale, edited[arm].Scale);
        // Every other joint: the base's.
        for (var j = 0; j < rig.JointCount; j++)
            if (j != arm) Assert.Equal(basePose[j], edited[j]);
    }

    [Fact]
    public void ClipsWithoutEditsOrWithOnlyNoChangeKeysBakeAsBefore()
    {
        var (rig, plain) = WaveRig();
        var (_, zeros) = WaveRig("edits {\n    bone arm {\n        r 2 0 0 0\n        t 2 0 0 0\n        r 9 0 0 0\n    }\n    bone spine {\n        t 5 0 0 0\n    }\n}\n");
        var a = RigImporter.BakeClip(rig, plain, "wave", 30, []);
        var b = RigImporter.BakeClip(rig, zeros, "wave", 30, []);
        Assert.Equal(a.Samples, b.Samples);
        // The base by hand: rest * key, exactly what the bake gave before edits existed.
        var local = new JointPose[rig.JointCount];
        for (var f = 0; f < a.FrameCount; f++)
        {
            var frame = MathF.Min(f / 30f, plain.Duration) * plain.Fps;
            rig.RestPose.CopyTo(local, 0);
            foreach (var bone in plain.Bones)
            {
                var joint = rig.FindJoint(bone.Name);
                var (rotation, translation, scale) = AnimFile.Sample(bone, frame);
                var rest = rig.RestPose[joint];
                local[joint] = new JointPose(rest.Translation + Vector3.Transform(translation * rest.Scale, rest.Rotation),
                    Quaternion.Normalize(rest.Rotation * rotation), rest.Scale * scale);
            }
            Assert.Equal(local, a.Samples.AsSpan(f * rig.JointCount, rig.JointCount).ToArray());
        }
        // Edits on a bone the mesh lacks: a diagnostic, nothing else.
        var (_, ghost) = WaveRig("edits {\n    bone ghost {\n        r 2 0 0 10\n    }\n}\n");
        var diagnostics = new List<MeshDiagnostic>();
        Assert.Equal(a.Samples, RigImporter.BakeClip(rig, ghost, "wave", 30, diagnostics).Samples);
        Assert.Contains(diagnostics, d => d.Message.Contains("ghost", StringComparison.Ordinal));
    }

    [Fact]
    public void PreviewAndBakeAreTheSamePose()
    {
        var path = RigTests.WriteFixture();
        var folder = Path.GetDirectoryName(path)!;
        File.WriteAllText(Path.Combine(folder, "anims", "wave.anim"),
            Lf(Wave) + "edits {\n    bone arm {\n        r 2 10 0 0\n        r 8 0 -20 35\n        t 8 0 0.05 0\n    }\n    bone hips {\n        r 4 0 15 0\n    }\n}\n");
        var mesh = MeshFile.Load(path);
        var rig = RigImporter.BuildRig(mesh, []);
        const float rate = 30;
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, rate);
        Assert.True(pose.Choose(pose.FindClip("wave"), play: false));
        var clip = pose.Clip!;
        Assert.False(clip.Anim.Edits.IsEmpty);

        // The export (the import pipeline's bake of the files on disk).
        var diagnostics = new List<MeshDiagnostic>();
        var baked = RigImporter.BakeClips(mesh, rig, rate, diagnostics).Single(c => c.Name == "wave");
        for (var f = 0; f < baked.FrameCount; f++)
        {
            Assert.True(pose.SetTime(f / rate));
            pose.Evaluate();
            Assert.Equal(baked.Samples.AsSpan(f * rig.JointCount, rig.JointCount).ToArray(), pose.Local.ToArray());
        }
        // An edit's whole frame (SetFrame) is evaluated on it exactly: the key's own rotation.
        Assert.True(pose.SetFrame(8));
        Assert.Equal(8f, pose.Frame);
        pose.Evaluate();
        var basePose = new JointPose[rig.JointCount];
        clip.Sampler.Base(8, basePose);
        var arm = rig.FindJoint("arm");
        var key = Quaternion.Normalize(RigImporter.EulerXyz(new Vector3(0, -20, 35)));
        Assert.Equal(Quaternion.Normalize(basePose[arm].Rotation * key), pose.Local[arm].Rotation);

        // Edits off (compare): the generated clip alone.
        pose.SetEditsOn(false);
        pose.Evaluate();
        Assert.Equal(basePose, pose.Local.ToArray());
        // The document's edits instead of the file's.
        pose.SetEditsOn(true);
        pose.EditsFor = _ => AnimEdits.Empty;
        pose.Invalidate();
        pose.Evaluate();
        Assert.Equal(basePose, pose.Local.ToArray());
    }
    // ---- the document: undo and save ----

    [Fact]
    public void DocumentEditsUndoExactlyAndSaveOnlyTheEditsSection()
    {
        var path = RigTests.WriteFixture();
        var folder = Path.GetDirectoryName(path)!;
        var wavePath = Path.Combine(folder, "anims", "wave.anim");
        File.WriteAllText(wavePath, Lf(Wave));
        var meshBytes = File.ReadAllBytes(path);
        var waveBytes = File.ReadAllBytes(wavePath);
        var liftBytes = File.ReadAllBytes(Path.Combine(folder, "lift.anim"));
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        try
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "rig" };
            document.Load();
            var pose = new MeshPose { EditsFor = clip => document.ClipEdits(clip.Name) };
            pose.Sync(document.Source, document.Rig, null, 30);
            Assert.True(pose.Choose(pose.FindClip("wave"), play: false));
            Assert.True(pose.SetFrame(6));
            pose.Evaluate();
            var before = pose.Local.ToArray();
            var positions = (Vector3[])pose.Positions.Clone();

            // Three steps (as Undo.Record snapshots: a clone before each change).
            var snapshots = new List<SkinnedMeshDocument>();
            void Step(Func<AnimEdits, AnimEdits> change)
            {
                var snapshot = new SkinnedMeshDocument();
                snapshot.Clone(document);
                snapshots.Add(snapshot);
                document.SetClipEdits("wave", change(document.ClipEdits("wave") ?? AnimEdits.Empty));
            }
            Step(e => e.WithKey("arm", AnimChannel.Rotation, 6, new Vector3(0, 0, 60)));
            Step(e => e.WithKey("arm", AnimChannel.Rotation, 2, Vector3.Zero).WithKey("arm", AnimChannel.Rotation, 10, Vector3.Zero));
            Step(e => e.WithKey("spine", AnimChannel.Translation, 6, new Vector3(0, 0.02f, 0)));
            pose.Invalidate();
            pose.Evaluate();
            Assert.NotEqual(before, pose.Local.ToArray());
            var edited = document.ClipEdits("wave")!;

            // Undo all three: the pose is the one before, bit for bit.
            for (var i = snapshots.Count - 1; i >= 0; i--) document.Clone(snapshots[i]);
            pose.Invalidate();
            pose.Evaluate();
            Assert.Equal(before, pose.Local.ToArray());
            Assert.Equal(positions, pose.Positions);
            // Nothing to save: the files stay as they are.
            Assert.Empty(document.ChangedClipFiles());

            // Redo (the edits back) and save: the .mesh and the untouched clip byte for byte, the
            // edited clip only gains its edits section.
            document.SetClipEdits("wave", edited);
            Assert.Single(document.ChangedClipFiles());
            document.Save();
            Assert.Equal(meshBytes, File.ReadAllBytes(path));
            Assert.Equal(liftBytes, File.ReadAllBytes(Path.Combine(folder, "lift.anim")));
            var saved = File.ReadAllText(wavePath);
            Assert.StartsWith(System.Text.Encoding.UTF8.GetString(waveBytes), saved, StringComparison.Ordinal);
            Assert.True(AnimFile.Parse(saved, wavePath).Edits.SameAs(edited));
            Assert.Empty(document.ChangedClipFiles());
            // The export bakes what the editor showed.
            var baked = RigImporter.BakeClips(document.Source, document.Rig!, 30, []).Single(c => c.Name == "wave");
            pose.Invalidate();
            Assert.True(pose.SetTime(9 / 30f));
            pose.Evaluate();
            Assert.Equal(baked.Samples.AsSpan(9 * document.Rig!.JointCount, document.Rig.JointCount).ToArray(), pose.Local.ToArray());
        }
        finally { MeshDocument.Palettes = previous; }
    }
}
