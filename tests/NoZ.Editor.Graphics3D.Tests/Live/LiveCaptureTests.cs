//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class LiveCaptureTests(ITestOutputHelper output)
{
    // ---- OSC ----

    [Fact]
    public void OscMessageRoundTrips()
    {
        var packet = Osc.Message("/VMC/Ext/Bone/Pos", new OscArg("LeftUpperArm"), new OscArg(1.5f), new OscArg(-2f), new OscArg(7));
        Assert.Equal(0, packet.Length % 4);
        var messages = Osc.Parse(packet, out var errors, out var bundle);
        Assert.Equal(0, errors);
        Assert.False(bundle);
        var m = Assert.Single(messages);
        Assert.Equal("/VMC/Ext/Bone/Pos", m.Address);
        Assert.Equal("LeftUpperArm", m.StringAt(0));
        Assert.True(m.TryFloat(1, out var a) && a == 1.5f);
        Assert.True(m.TryFloat(2, out var b) && b == -2f);
        Assert.Equal('i', m.Args[3].Tag);
        Assert.Equal(7, m.Args[3].Int);
    }

    [Fact]
    public void OscPaddingIsToFourBytesWithAtLeastOneNul()
    {
        // "/abc" is 4 bytes: it takes 4 NULs after it; ",f" takes 2.
        var packet = Osc.Message("/abc", new OscArg(3f));
        Assert.Equal(4 + 4 + 4 + 4, packet.Length);
        Assert.Equal(0, packet[4]);
        Assert.Equal(0, packet[7]);
        Assert.Equal((byte)',', packet[8]);
        // A hand-made message with the big-endian float 1.0 after ",f\0\0".
        var raw = new byte[] { (byte)'/', (byte)'x', 0, 0, (byte)',', (byte)'f', 0, 0, 0x3f, 0x80, 0, 0 };
        var m = Assert.Single(Osc.Parse(raw, out var errors, out _));
        Assert.Equal(0, errors);
        Assert.True(m.TryFloat(0, out var v) && v == 1f);
    }

    [Fact]
    public void OscBundlesNestAndKeepOrder()
    {
        var inner = Osc.Bundle([Osc.Message("/b", new OscArg(2f)), Osc.Message("/c", new OscArg("s"))]);
        var outer = Osc.Bundle([Osc.Message("/a", new OscArg(1)), inner, Osc.Message("/d")]);
        var messages = Osc.Parse(outer, out var errors, out var bundle);
        Assert.Equal(0, errors);
        Assert.True(bundle);
        Assert.Equal(["/a", "/b", "/c", "/d"], messages.Select(m => m.Address));
    }

    [Fact]
    public void OscBadPacketsAreCountedNeverThrown()
    {
        var good = Osc.Bundle([Osc.Message("/VMC/Ext/Bone/Pos", new OscArg("Hips"), new OscArg(0f), new OscArg(1f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(1f)), Osc.Message("/VMC/Ext/OK", new OscArg(1))]);
        // Every truncation of a good bundle.
        for (var n = 0; n < good.Length; n++)
            Osc.Parse(good.AsSpan(0, n), out _, out _);
        Osc.Parse([], out var empty, out _);
        Assert.Equal(1, empty);
        // An element size past the end.
        var lying = (byte[])good.Clone();
        BinaryPrimitives.WriteInt32BigEndian(lying.AsSpan(16), 100000);
        Osc.Parse(lying, out var sized, out _);
        Assert.True(sized > 0);
        // No NUL in the address.
        Osc.Parse(Encoding.ASCII.GetBytes("/VMC/Ext/OK"), out var unterminated, out _);
        Assert.Equal(1, unterminated);
        // A float tag with no float.
        Osc.Parse(new byte[] { (byte)'/', (byte)'x', 0, 0, (byte)',', (byte)'f', 0, 0 }, out var shortArg, out _);
        Assert.Equal(1, shortArg);
        // Noise.
        var random = new Random(7);
        var buffer = new byte[256];
        for (var k = 0; k < 2000; k++)
        {
            random.NextBytes(buffer);
            if (k % 3 == 0) Encoding.ASCII.GetBytes("#bundle\0").CopyTo(buffer, 0);
            if (k % 3 == 1) buffer[0] = (byte)'/';
            Osc.Parse(buffer.AsSpan(0, random.Next(buffer.Length)), out _, out _);
        }
        // A receiver fed noise counts it and keeps going.
        var receiver = new VmcReceiver();
        receiver.Feed(lying, 0);
        receiver.Feed(good, 0.1);
        Assert.True(receiver.ParseErrors > 0);
        Assert.Equal(1, receiver.Frames);
    }

    // ---- the receiver ----

    [Fact]
    public void ReceiverCommitsFramesFromBundlesAndSingleMessages()
    {
        var receiver = new VmcReceiver();
        var frame = Frame(("Hips", new Vector3(0, 1, 0), Quaternion.Identity), ("Spine", new Vector3(0, 0.1f, 0), Quaternion.Identity));
        receiver.Feed(VmcSender.Packet(frame, 0.5f), 1.0);
        Assert.Equal(1, receiver.Frames);
        var latest = receiver.Latest(out var serial);
        Assert.NotNull(latest);
        Assert.Equal(1, serial);
        Assert.Equal(2, latest!.BoneCount);
        Assert.Equal(0.5f, latest.SenderTime);
        Assert.Equal(1.0, latest.Time);

        // A sender of single messages: a bone again before OK or T commits the frame before it.
        var single = new VmcReceiver();
        for (var k = 0; k < 3; k++)
            foreach (var name in new[] { "Hips", "Spine", "Head" })
                single.Feed(Osc.Message("/VMC/Ext/Bone/Pos", new OscArg(name), new OscArg(0f), new OscArg(k), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(1f)), k);
        Assert.Equal(2, single.Frames);
        single.Flush(3);
        Assert.Equal(3, single.Frames);

        // Names that aren't Unity's humanoid bones are listed, not mapped.
        receiver.Feed(Osc.Message("/VMC/Ext/Bone/Pos", new OscArg("Tail1"), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(0f), new OscArg(1f)), 2);
        Assert.Contains("Tail1", receiver.UnknownBones);
        Assert.Equal(0, receiver.ParseErrors);
    }

    [Fact, Trait("Binds", "loopback")]
    public void ReceiverListensOnLoopback()
    {
        using var receiver = new VmcReceiver();
        var port = 39000 + Random.Shared.Next(400);
        Assert.True(receiver.Start(port), receiver.Error);
        using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
        var frame = Frame(("Hips", new Vector3(0, 1, 0), Quaternion.Identity));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (receiver.Frames < 3 && DateTime.UtcNow < deadline)
        {
            socket.SendTo(VmcSender.Packet(frame, 0), new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
            Thread.Sleep(20);
        }
        Assert.True(receiver.Frames >= 3);
        Assert.True(receiver.LastFrameAge < 5);
        Assert.Contains("Hips", receiver.BonesSeen);
    }

    [Fact]
    public void LogReplaysAsTheSameFrames()
    {
        var sender = FigureSender("run");
        if (sender == null) return;
        var a = new VmcReceiver();
        var folder = TempFolder();
        var log = Path.Combine(folder, "stream.vmc");
        a.StartLog(log);
        for (var f = 0; f < 10; f++) a.Feed(VmcSender.Packet(sender.FrameAt(f / 30f), f / 30f), f / 30.0);
        a.StopLog();
        var b = new VmcReceiver();
        Assert.Equal(0, VmcLog.Replay(File.ReadAllText(log), b));
        Assert.Equal(a.Frames, b.Frames);
        var fa = a.Latest(out _)!;
        var fb = b.Latest(out _)!;
        Assert.Equal(fa.Have, fb.Have);
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            Assert.Equal(fa.Positions[i], fb.Positions[i]);
            Assert.Equal(fa.Rotations[i], fb.Rotations[i]);
        }
    }

    // ---- the map ----

    [Fact]
    public void FigureMapsByCanonicalNames()
    {
        var rig = FigureRig();
        var live = new LiveRetarget(rig);
        string? Source(string joint) => live.SourceOf(rig.FindJoint("mixamorig:" + joint)) is var s && s >= 0 ? HumanoidNames.Humanoid[s].Name : null;
        Assert.Equal("Hips", Source("Hips"));
        Assert.Equal("Spine", Source("Spine"));
        Assert.Equal("Chest", Source("Spine1"));
        Assert.Equal("UpperChest", Source("Spine2"));
        Assert.Equal("LeftUpperArm", Source("LeftArm"));
        Assert.Equal("RightLowerArm", Source("RightForeArm"));
        Assert.Equal("LeftUpperLeg", Source("LeftUpLeg"));
        Assert.Equal("RightLowerLeg", Source("RightLeg"));
        Assert.Equal("LeftToes", Source("LeftToeBase"));
        Assert.Equal("LeftThumbProximal", Source("LeftHandThumb1"));
        Assert.Equal("RightLittleDistal", Source("RightHandPinky3"));
        Assert.Null(Source("HeadTop_End"));
        Assert.Null(Source("LeftHandIndex4"));
        output.WriteLine($"figure: {live.Mapped} of {rig.JointCount} joints mapped");
        Assert.Equal(52, live.Mapped);   // 6 trunk, 8 arms, 30 fingers, 8 legs
    }

    [Fact]
    public void CanonicalNamesTakeAliases()
    {
        Assert.Equal("leftarm", HumanoidNames.Canonical("LeftUpperArm"));
        Assert.Equal("leftarm", HumanoidNames.Canonical("upperarm_l"));
        Assert.Equal("rightforearm", HumanoidNames.Canonical("mixamorig:RightForeArm"));
        Assert.Equal("spine2", HumanoidNames.Canonical("UpperChest"));
        Assert.Equal("lefttoebase", HumanoidNames.Canonical("LeftToes"));
        Assert.Equal("righthandpinky2", HumanoidNames.Canonical("RightLittleIntermediate"));
    }

    // ---- the retarget ----

    [Fact]
    public void TPosePerformerGivesTheCharacterItsRest()
    {
        var rig = FigureRig();
        var live = new LiveRetarget(rig);
        // Every bone at identity (a T-pose avatar at its rest), the hips somewhere.
        var frame = new VmcFrame { HasRoot = true };
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            frame.Positions[i] = i == 0 ? new Vector3(0.3f, 0.9f, -0.2f) : new Vector3(0, 0.1f, 0);
            frame.Rotations[i] = Quaternion.Identity;
            frame.Have |= 1UL << i;
        }
        var local = new JointPose[rig.JointCount];
        live.Pose(frame, local);
        for (var j = 0; j < rig.JointCount; j++)
        {
            Assert.True(Degrees(local[j].Rotation, rig.RestPose[j].Rotation) < 1e-3, rig.BoneNames[j]);
            Assert.True(Vector3.Distance(local[j].Translation, rig.RestPose[j].Translation) < 1e-5, rig.BoneNames[j]);
        }
    }

    [Fact]
    public void CalibrationTakesTheStreamsRest()
    {
        var rig = FigureRig();
        var sender = FigureSender("idle");
        if (sender == null) return;
        // A performer whose rest isn't identity: every frame turned by a fixed offset per bone
        // (as an A-pose avatar's rest would be). Calibrating on that rest gives our rest.
        var rest = sender.RestFrame();
        var offset = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.25f);
        var skewed = rest.Clone();
        for (var i = 0; i < HumanoidNames.Count; i++) skewed.Rotations[i] = Quaternion.Normalize(rest.Rotations[i] * offset);
        var live = new LiveRetarget(rig);
        var local = new JointPose[rig.JointCount];
        live.Pose(skewed, local);
        var before = WorstDegrees(rig, local, rig.RestPose, live);
        live.Calibrate(skewed);
        Assert.Equal(LiveRest.Stream, live.Conventions.Rest);
        live.Pose(skewed, local);
        var after = WorstDegrees(rig, local, rig.RestPose, live);
        output.WriteLine($"skewed rest: {before:0.0} deg off before Calibrate, {after:0.0000} after");
        Assert.True(before > 10);
        Assert.True(after < 0.01);
    }

    [Theory]
    [InlineData("idle")]
    [InlineData("run")]
    [InlineData("dash")]
    public void RoundTripGivesTheClipBack(string clip)
    {
        var rig = FigureRig();
        var sender = FigureSender(clip);
        if (sender == null) return;
        var (degrees, hipsMm, worstJoint, frames) = RoundTrip(rig, sender, bundled: true);
        output.WriteLine($"figure {clip}: {frames} frames, worst joint {degrees:0.0000} deg ({worstJoint}), hips {hipsMm:0.000} mm");
        Assert.True(degrees < 0.2, $"{worstJoint} {degrees} deg");
        Assert.True(hipsMm < 0.5, $"hips {hipsMm} mm");
        var (d2, h2, _, _) = RoundTrip(rig, sender, bundled: false);
        output.WriteLine($"figure {clip} as single messages: worst {d2:0.0000} deg, hips {h2:0.000} mm");
        Assert.True(d2 < 0.2 && h2 < 0.5);
    }

    [Fact]
    public void RightHandedReadingOfALeftHandedStreamIsWrong()
    {
        var rig = FigureRig();
        var sender = FigureSender("dash");
        if (sender == null) return;
        var live = new LiveRetarget(rig) { Conventions = { LeftHanded = false } };
        live.Pose(sender.RestFrame(), new JointPose[rig.JointCount]);
        var local = new JointPose[rig.JointCount];
        var expected = new JointPose[rig.JointCount];
        var worst = 0.0;
        for (var f = 0; f < 20; f++)
        {
            var t = f / 30f * 2;
            live.Pose(sender.FrameAt(t), local);
            sender.Sample(t, expected);
            worst = Math.Max(worst, WorstDegrees(rig, local, expected, live));
        }
        output.WriteLine($"dash read right-handed: worst {worst:0.0} deg");
        Assert.True(worst > 5);
    }

    // ---- Record ----

    [Fact]
    public void TakeResamplesTo30FpsWithAKeyEveryFrame()
    {
        var rig = FigureRig();
        var sender = FigureSender("run");
        if (sender == null) return;
        var receiver = new VmcReceiver();
        var live = new LiveRetarget(rig);
        receiver.Feed(VmcSender.Packet(sender.RestFrame(), 0), 0);
        live.Pose(receiver.Latest(out _)!, new JointPose[rig.JointCount]);
        receiver.BeginRecord(raw: true);
        // 24 frames a second with jitter, 1.5 s.
        var random = new Random(3);
        var times = new List<double>();
        for (var k = 0; k < 37; k++)
        {
            var time = 0.1 + k / 24.0 + (random.NextDouble() - 0.5) * 0.01;
            times.Add(time);
            receiver.Feed(VmcSender.Packet(sender.FrameAt((float)time), (float)time), time);
        }
        var (frames, raw) = receiver.EndRecord()!.Value;
        Assert.Equal(37, frames.Count);
        Assert.NotNull(raw);
        var folder = TempFolder();
        var first = LiveTake.NextName(folder, null);
        Assert.Equal("take_001", first);
        var written = LiveTake.Write(live, frames, raw, folder, first, "127.0.0.1:5000", "figure");
        Assert.True(File.Exists(written.Anim) && File.Exists(written.Json) && File.Exists(written.Raw));
        Assert.Equal("take_002_swing", LiveTake.NextName(folder, "swing"));
        var anim = AnimFile.Load(written.Anim);
        var expectedFrames = (int)Math.Floor((times[^1] - times[0]) * 30) + 1;
        Assert.Equal(30, anim.Fps);
        Assert.Equal(expectedFrames - 1, anim.End);
        Assert.Equal(live.Mapped, anim.Bones.Count);
        Assert.All(anim.Bones, b => Assert.Equal(expectedFrames, b.Rotation.Count));
        Assert.Equal(expectedFrames, anim.FindBone("mixamorig:Hips")!.Translation.Count);
        // Between received frames a take is their blend: a 24 fps stream of a fast clip is near it.
        var sampler = new AnimSampler(rig, anim);
        var take = new JointPose[rig.JointCount];
        var clip = new JointPose[rig.JointCount];
        var worst = 0.0;
        for (var f = 0; f < expectedFrames; f++)
        {
            sampler.Evaluate(f, null, take);
            sender.Sample((float)(times[0] + f / 30.0), clip);
            worst = Math.Max(worst, WorstDegrees(rig, take, clip, live));
        }
        output.WriteLine($"take of run at 24 fps jittered -> {expectedFrames} frames at 30: worst {worst:0.00} deg from the clip between samples");
        Assert.True(worst < 20, $"{worst} deg");

        // At 60 fps every 30 fps key lands on a received frame: the take is the clip there.
        receiver.BeginRecord(raw: false);
        for (var k = 0; k < 61; k++) receiver.Feed(VmcSender.Packet(sender.FrameAt(k / 60f), k / 60f), 2 + k / 60.0);
        var (exact, none) = receiver.EndRecord()!.Value;
        Assert.Null(none);
        var second = LiveTake.Write(live, exact, null, folder, LiveTake.NextName(folder, "exact"), null, "figure");
        Assert.Null(second.Raw);
        Assert.EndsWith("take_002_exact.anim", second.Anim);
        var exactAnim = AnimFile.Load(second.Anim);
        Assert.Equal(30, exactAnim.End);
        sampler = new AnimSampler(rig, exactAnim);
        var hips = rig.FindJoint("mixamorig:Hips");
        double exactWorst = 0, hipsMm = 0;
        var model = new JointPose[rig.JointCount];
        var clipModel = new JointPose[rig.JointCount];
        for (var f = 0; f <= 30; f++)
        {
            sampler.Evaluate(f, null, take);
            sender.Sample(f / 30f, clip);
            exactWorst = Math.Max(exactWorst, WorstDegrees(rig, take, clip, live));
            AnimSampler.ModelPoses(rig.Parents, take, model);
            AnimSampler.ModelPoses(rig.Parents, clip, clipModel);
            hipsMm = Math.Max(hipsMm, Vector3.Distance(model[hips].Translation, clipModel[hips].Translation) * 1000);
        }
        output.WriteLine($"take of run at 60 fps -> 31 frames at 30: worst {exactWorst:0.0000} deg, hips {hipsMm:0.000} mm from the clip");
        Assert.True(exactWorst < 0.2, $"{exactWorst} deg");
        Assert.True(hipsMm < 0.5, $"{hipsMm} mm");
        Assert.Equal(2, LiveTake.List(folder).Count);
        var json = File.ReadAllText(written.Json);
        Assert.Contains("\"handed\": \"left\"", json);
        Assert.Contains("\"sender\": \"127.0.0.1:5000\"", json);
    }

    // ---- takes in the mesh editor's pose ----

    [Fact]
    public void TakesAreListedAfterTheClipsAndNeverSaved()
    {
        var source = EngineFolder.Figure;
        var sender = FigureSender("walk");
        if (sender == null) return;
        var folder = TempFolder();
        var path = Path.Combine(folder, "figure.mesh");
        File.Copy(source, path);
        File.Copy(source + ".meta", path + ".meta");
        Directory.CreateDirectory(Path.Combine(folder, "figure"));
        foreach (var anim in Directory.GetFiles(EngineFolder.FigureClips, "*.anim"))
            File.Copy(anim, Path.Combine(folder, "figure", Path.GetFileName(anim)));
        var takes = LiveTake.Folder(folder, "figure");

        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        try
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "figure" };
            document.Load();
            var rig = document.Rig!;
            var pose = new MeshPose();
            pose.SetTakesFolder(takes);
            pose.Sync(document.Source, rig, null, 30);
            var clips = pose.Clips.Count;
            Assert.DoesNotContain(pose.Clips, c => c.IsTake);

            // A take recorded: listed after the clips, marked, playable.
            var receiver = new VmcReceiver();
            var live = new LiveRetarget(rig);
            receiver.Feed(VmcSender.Packet(sender.RestFrame(), 0), 0);
            live.Pose(receiver.Latest(out _)!, new JointPose[rig.JointCount]);
            receiver.BeginRecord(raw: true);
            for (var k = 0; k < 31; k++) receiver.Feed(VmcSender.Packet(sender.FrameAt(k / 30f), k / 30f), 1 + k / 30.0);
            var (frames, raw) = receiver.EndRecord()!.Value;
            var written = LiveTake.Write(live, frames, raw, takes, LiveTake.NextName(takes, null), null, "figure");
            Assert.True(pose.RefreshIfChanged());
            Assert.Equal(clips + 1, pose.Clips.Count);
            var take = pose.Clips[^1];
            Assert.True(take.IsTake);
            Assert.Equal("take_001", take.Name);
            Assert.Equal(30, take.EndFrame);
            Assert.False(pose.RefreshIfChanged());
            Assert.True(pose.Choose(pose.Clips.Count - 1, play: false));
            Assert.True(pose.SetFrame(15));
            pose.Evaluate();
            Assert.True(pose.Posed);

            // Edits or a loop flag on a take never reach a file; a save leaves the mesh as it was.
            var meshBytes = File.ReadAllBytes(path);
            var takeText = File.ReadAllText(written.Anim);
            document.SetClipEdits("take_001", AnimEdits.Empty.WithKey("mixamorig:Head", AnimChannel.Rotation, 3, new Vector3(10, 0, 0)));
            document.SetClipLoop("take_001", true);
            Assert.Empty(document.ChangedClipFiles());
            document.Save();
            Assert.Equal(meshBytes, File.ReadAllBytes(path));
            Assert.Equal(takeText, File.ReadAllText(written.Anim));
            Assert.DoesNotContain("take_001", File.ReadAllText(path));

            // Live: the pose shows the source's poses in place of the clip, each a new revision.
            pose.SetLive(true);
            var revision = pose.Revision;
            var local = new JointPose[rig.JointCount];
            live.Pose(receiver.Latest(out _)!, local);
            Assert.True(pose.SetLivePose(local));
            Assert.True(pose.Revision > revision);
            pose.Evaluate();
            var model = new JointPose[rig.JointCount];
            AnimSampler.ModelPoses(rig.Parents, local, model);
            var head = rig.FindJoint("mixamorig:Head");
            Assert.True(Vector3.Distance(model[head].Translation, pose.Head(head)) < 1e-4f);
            pose.SetLive(false);
            pose.Evaluate();
            Assert.True(pose.Posed);                         // the take shows again underneath
        }
        finally { MeshDocument.Palettes = previous; }
    }

    // ---- helpers ----

    private static (double Degrees, double HipsMm, string Joint, int Frames) RoundTrip(Rig rig, VmcSender sender, bool bundled)
    {
        var receiver = new VmcReceiver();
        var live = new LiveRetarget(rig);
        var local = new JointPose[rig.JointCount];
        var expected = new JointPose[rig.JointCount];
        void Send(VmcFrame frame, double time)
        {
            if (bundled) receiver.Feed(VmcSender.Packet(frame, (float)time), time);
            else
            {
                foreach (var packet in VmcSender.Messages(frame, (float)time)) receiver.Feed(packet, time);
            }
        }
        Send(sender.RestFrame(), 0);
        live.Pose(receiver.Latest(out _)!, local);
        int hips = live.HipsJoint, frames = (int)Math.Ceiling(sender.Duration * 30) + 1;
        double worst = 0, hipsWorst = 0;
        var worstJoint = "";
        var model = new JointPose[rig.JointCount];
        var expectedModel = new JointPose[rig.JointCount];
        for (var f = 0; f < frames; f++)
        {
            var t = Math.Min(f / 30f, sender.Duration);
            Send(sender.FrameAt(t), 1 + f / 30.0);
            live.Pose(receiver.Latest(out _)!, local);
            sender.Sample(t, expected);
            AnimSampler.ModelPoses(rig.Parents, local, model);
            AnimSampler.ModelPoses(rig.Parents, expected, expectedModel);
            for (var j = 0; j < rig.JointCount; j++)
            {
                if (live.SourceOf(j) < 0) continue;
                var d = Degrees(model[j].Rotation, expectedModel[j].Rotation);
                if (d > worst) { worst = d; worstJoint = rig.BoneNames[j]; }
            }
            hipsWorst = Math.Max(hipsWorst, Vector3.Distance(model[hips].Translation, expectedModel[hips].Translation) * 1000);
        }
        return (worst, hipsWorst, worstJoint, frames);
    }

    // The worst model-space turn between two poses over the mapped joints.
    private static double WorstDegrees(Rig rig, ReadOnlySpan<JointPose> a, ReadOnlySpan<JointPose> b, LiveRetarget live)
    {
        var ma = new JointPose[rig.JointCount];
        var mb = new JointPose[rig.JointCount];
        AnimSampler.ModelPoses(rig.Parents, a, ma);
        AnimSampler.ModelPoses(rig.Parents, b, mb);
        var worst = 0.0;
        for (var j = 0; j < rig.JointCount; j++)
            if (live.SourceOf(j) >= 0) worst = Math.Max(worst, Degrees(ma[j].Rotation, mb[j].Rotation));
        return worst;
    }

    private static double Degrees(Quaternion a, Quaternion b)
    {
        var dot = Math.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)));
        return 2 * Math.Acos(Math.Min(1.0, dot)) * 180 / Math.PI;
    }

    private static double Angle(Vector3 a, Vector3 b) =>
        Math.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / Math.PI;

    private static VmcFrame Frame(params (string Name, Vector3 P, Quaternion Q)[] bones)
    {
        var frame = new VmcFrame { HasRoot = true };
        foreach (var (name, p, q) in bones)
        {
            var i = HumanoidNames.IndexOf(name);
            frame.Positions[i] = p;
            frame.Rotations[i] = q;
            frame.Have |= 1UL << i;
        }
        return frame;
    }

    private static Rig FigureRig() => RigImporter.BuildRig(MeshFile.LoadResolved(EngineFolder.Figure), []);

    // ---- the performer's cues: countdowns, a timed take, the overlay ----

    [Fact]
    public void CountdownsComeDueOnceTickEverySecondAndCancel()
    {
        var cues = new LiveCues();
        Assert.True(cues.Overlay(0, live: false, 0).IsEmpty);

        // Calibrate in 5 s from t = 10: the number counts down, a tick as each second passes.
        cues.Begin(LiveCue.Calibrate, 5f, 10);
        var ticks = 0;
        for (var t = 10.0; t < 15.0; t += 0.05)
        {
            Assert.Equal(LiveCue.None, cues.Due(t, out var tick));
            if (tick) ticks++;
        }
        Assert.Equal(4, ticks);                                      // 5 -> 4 -> 3 -> 2 -> 1
        var shown = cues.Overlay(12.2, live: true, 0.02);
        Assert.Equal("3", shown.Big);
        Assert.Contains("T-POSE", shown.Line);
        Assert.Null(shown.Rec);
        Assert.Null(shown.Stall);
        Assert.Equal(LiveCue.Calibrate, cues.Due(15.0, out _));
        Assert.Equal(LiveCue.None, cues.Due(15.1, out _));          // once
        cues.Calibrated(15.0);
        Assert.Equal("CALIBRATED", cues.Overlay(15.5, true, 0.02).Big);
        Assert.True(cues.Overlay(16.2, true, 0.02).IsEmpty);         // a second, then gone

        // Pressed again: cancelled, nothing comes due. A new countdown replaces the pending one.
        cues.Begin(LiveCue.Calibrate, 5f, 20);
        cues.Cancel();
        Assert.Equal(LiveCue.None, cues.Due(30, out _));
        cues.Begin(LiveCue.Calibrate, 5f, 40);
        cues.Begin(LiveCue.Record, 3f, 41, "jump", 2f);
        Assert.Contains("RECORD 2 S", cues.Overlay(42, true, 0).Line);
        Assert.Equal(LiveCue.None, cues.Due(43.9, out _));
        Assert.Equal("jump", cues.PendingName);
        Assert.Equal(LiveCue.Record, cues.Due(44.0, out _));
        // 0 s: due at once.
        cues.Begin(LiveCue.Calibrate, 0f, 50);
        Assert.Equal(LiveCue.Calibrate, cues.Due(50, out _));

        // A timed take: REC with its seconds and length, due to stop when it has run.
        cues.Started(60, 2f);
        var rec = cues.Overlay(61.3, true, 0.02);
        Assert.Equal("REC 1.3 / 2", rec.Rec);
        Assert.Null(rec.Big);
        Assert.False(cues.StopDue(61.99));
        Assert.True(cues.StopDue(62.0));
        cues.Stopped();
        Assert.False(cues.StopDue(70));
        // Without a length it runs until Stop.
        cues.Started(80, 0f);
        Assert.False(cues.StopDue(1000));
        Assert.Equal("REC 5.0", cues.Overlay(85, true, 0.02).Rec);
        cues.Stopped();

        // The stream stalled: a line (none yet, or no frame for over a second).
        Assert.Equal("NO TRACKER YET", cues.Overlay(90, true, double.PositiveInfinity).Stall);
        Assert.Null(cues.Overlay(90, true, 0.9).Stall);
        Assert.Equal("NO FRAMES FOR 3 S", cues.Overlay(90, true, 3.2).Stall);
    }

    [Fact, Trait("Binds", "loopback")]
    public void TimedTakeFromTheTestSenderStopsByItself()
    {
        var rig = FigureRig();
        var sender = FigureSender("walk");
        if (sender == null) return;
        using var receiver = new VmcReceiver();
        var port = 39400 + Random.Shared.Next(400);
        Assert.True(receiver.Start(port), receiver.Error);
        sender.Loops = true;
        using var stop = new CancellationTokenSource();
        var thread = new Thread(() => sender.Run(port, 30f, -1f, 0.5f, stop.Token)) { IsBackground = true };
        thread.Start();
        try
        {
            // Record in 0.5 s, for 1 s, as the panel would (the editor's UpdateCues each frame). A busy PC may hold
            // this loop or the sender up for any time, so each is measured by the look before, not by the clock.
            var cues = new LiveCues();
            var begun = receiver.Now;
            cues.Begin(LiveCue.Record, 0.5f, begun, null, 1f);
            double startedAt = 0, stoppedAt = 0, before = begun, beforeStart = 0, beforeStop = 0;
            long atMostFrom = 0, atLeastFrom = 0, atMostTo = 0, atLeastTo = 0;
            string? recShown = null;
            (List<VmcFrame> Frames, string? Raw)? recorded = null;
            var deadline = begun + 60;
            while (recorded == null && receiver.Now < deadline)
            {
                var now = receiver.Now;
                var length = cues.PendingLength;
                if (cues.Due(now, out _) == LiveCue.Record)
                {
                    atMostFrom = receiver.Frames;
                    receiver.BeginRecord(raw: true);
                    atLeastFrom = receiver.Frames;
                    cues.Started(now, length);
                    (startedAt, beforeStart) = (now, before);
                }
                if (cues.Recording) recShown ??= cues.Overlay(now, true, receiver.LastFrameAge).Rec;
                if (cues.StopDue(now))
                {
                    atLeastTo = receiver.Frames;
                    recorded = receiver.EndRecord();
                    atMostTo = receiver.Frames;
                    cues.Stopped();
                    (stoppedAt, beforeStop) = (now, before);
                }
                before = now;
                Thread.Sleep(5);
            }
            Assert.NotNull(recorded);
            // Each at the first look after its time, never before it.
            Assert.True(startedAt - begun >= 0.5 && beforeStart - begun < 0.5, $"started {startedAt - begun} s after Record, looked at {beforeStart - begun}");
            Assert.True(stoppedAt - startedAt >= 1.0 && beforeStop - startedAt < 1.0, $"stopped after {stoppedAt - startedAt} s, looked at {beforeStop - startedAt}");
            Assert.StartsWith("REC 0.", recShown);
            Assert.EndsWith("/ 1", recShown);
            var (frames, raw) = recorded!.Value;
            output.WriteLine($"timed take: started {startedAt - begun:0.000} s after Record, stopped after {stoppedAt - startedAt:0.000} s, {frames.Count} frames received");
            Assert.InRange(frames.Count, Math.Max(2, atLeastTo - atLeastFrom), atMostTo - atMostFrom);   // every frame that came meanwhile
            var live = new LiveRetarget(rig);
            var folder = TempFolder();
            var written = LiveTake.Write(live, frames, raw, folder, LiveTake.NextName(folder, null), receiver.Sender, "figure");
            var anim = AnimFile.Load(written.Anim);
            var span = (frames[^1].Time - frames[0].Time) * 30;
            Assert.InRange(anim.End ?? 0f, span - 1.5, span + 1.5);
            Assert.True(File.Exists(written.Raw));
        }
        finally
        {
            stop.Cancel();
            thread.Join(2000);
        }
    }

    [Fact]
    public void TakesRenameAndDeleteTheirFilesTogether()
    {
        var folder = TempFolder();
        foreach (var extension in LiveTake.Extensions) File.WriteAllText(Path.Combine(folder, "take_001" + extension), extension);
        File.WriteAllText(Path.Combine(folder, "take_002.anim"), "");
        File.WriteAllText(Path.Combine(folder, "take_002.json"), "");

        Assert.Null(LiveTake.Rename(folder, "take_001", " jump high! "));
        foreach (var extension in LiveTake.Extensions)
        {
            Assert.False(File.Exists(Path.Combine(folder, "take_001" + extension)));
            Assert.Equal(extension, File.ReadAllText(Path.Combine(folder, "jumphigh" + extension)));
        }
        Assert.Contains("taken", LiveTake.Rename(folder, "take_002", "jumphigh"));
        Assert.Contains("not a take name", LiveTake.Rename(folder, "take_002", "!!"));
        Assert.Contains("no take", LiveTake.Rename(folder, "take_009", "x"));
        Assert.True(File.Exists(Path.Combine(folder, "take_002.anim")));

        // A take without its raw stream renames and deletes what it has.
        Assert.Null(LiveTake.Rename(folder, "take_002", "land"));
        Assert.True(File.Exists(Path.Combine(folder, "land.json")));
        Assert.Null(LiveTake.Delete(folder, "jumphigh"));
        Assert.Empty(Directory.GetFiles(folder, "jumphigh.*"));
        Assert.Null(LiveTake.Delete(folder, "land"));
        Assert.Empty(Directory.GetFiles(folder));
        Assert.Contains("no take", LiveTake.Delete(folder, "land"));
    }

    // ---- 5c: the stream switches, replay, retake, describe ----

    [Fact]
    public void StreamSwitchesApplyLivePersistAndReset()
    {
        var rig = FigureRig();
        var sender = FigureSender("dash");
        if (sender == null) return;
        var c = LiveCapture.Conventions;
        var saved = (c.LeftHanded, c.Rest, c.Turn, c.Smooth, LiveCapture.Port, LiveCapture.CalibrateIn, LiveCapture.RecordIn, LiveCapture.RecordFor);
        try
        {
            LiveCapture.ResetConventions();
            c.Smooth = false;
            // Applied live: a retarget reading LiveCapture's conventions changes on the next pose.
            var live = new LiveRetarget(rig) { Conventions = LiveCapture.Conventions };
            var frame = sender.FrameAt(0.4f);
            var a = new JointPose[rig.JointCount];
            var b = new JointPose[rig.JointCount];
            live.Pose(frame, a);
            c.LeftHanded = false;
            live.Reset();
            live.Pose(frame, b);
            var mirrored = WorstDegrees(rig, a, b, live);
            c.LeftHanded = true;
            c.Turn = 180;
            live.Reset();
            live.Pose(frame, b);
            var turned = WorstDegrees(rig, a, b, live);
            output.WriteLine($"switches on the next pose: right-handed {mirrored:0.0} deg, turned 180 {turned:0.0} deg from the default reading");
            Assert.True(mirrored > 20, $"{mirrored}");
            Assert.True(turned > 90, $"{turned}");

            // Persisted: written to the per-user file and read back after a "restart".
            c.LeftHanded = false;
            c.Rest = LiveRest.Stream;
            c.Turn = 90;
            c.Smooth = true;
            LiveCapture.Port = 39600;
            LiveCapture.CalibrateIn = 7;
            LiveCapture.RecordIn = 2;
            LiveCapture.RecordFor = 12;
            var props = new PropertySet();
            LiveCapture.SaveSettings(props);
            var file = Path.Combine(TempFolder(), "project.cfg");
            props.Save(file);
            LiveCapture.ResetConventions();
            c.Smooth = false;
            LiveCapture.Port = VmcReceiver.DefaultPort;
            LiveCapture.CalibrateIn = 5;
            LiveCapture.RecordIn = 3;
            LiveCapture.RecordFor = 0;
            output.WriteLine(File.ReadAllText(file));
            LiveCapture.LoadSettings(PropertySet.LoadFile(file)!);
            Assert.False(c.LeftHanded);
            Assert.Equal(LiveRest.Stream, c.Rest);
            Assert.Equal(90, c.Turn);
            Assert.True(c.Smooth);
            Assert.Equal(39600, LiveCapture.Port);
            Assert.Equal(7, LiveCapture.CalibrateIn);
            Assert.Equal(2, LiveCapture.RecordIn);
            Assert.Equal(12, LiveCapture.RecordFor);

            // An empty file (a first start) leaves the defaults; Reset brings the switches back.
            LiveCapture.ResetConventions();
            Assert.True(c.LeftHanded);
            Assert.Equal(LiveRest.TPose, c.Rest);
            Assert.Equal(0, c.Turn);
            Assert.True(c.Smooth);                                   // not one of the stream's switches
            LiveCapture.LoadSettings(new PropertySet());
            Assert.True(c.LeftHanded);
            Assert.Equal(LiveRest.TPose, c.Rest);
        }
        finally
        {
            (c.LeftHanded, c.Rest, c.Turn, c.Smooth, LiveCapture.Port, LiveCapture.CalibrateIn, LiveCapture.RecordIn, LiveCapture.RecordFor) = saved;
        }
    }

    // A recorded stream: the rest (T-pose) for a second, then the clip; raw text and frames.
    private static (List<VmcFrame> Frames, string Raw) Recorded(VmcSender sender, float seconds, bool bundled = true)
    {
        var receiver = new VmcReceiver();
        receiver.BeginRecord(raw: true);
        var n = 0;
        for (var k = 0; k < 30; k++, n++)
            receiver.Feed(VmcSender.Packet(sender.RestFrame(), n / 30f), 1 + n / 30.0, "127.0.0.1:7000");
        for (var k = 0; k <= seconds * 30; k++, n++)
        {
            var frame = sender.FrameAt(k / 30f);
            var time = 1 + n / 30.0;
            if (bundled) receiver.Feed(VmcSender.Packet(frame, n / 30f), time, "127.0.0.1:7000");
            else
            {
                // A message a packet: each arrives a little after the one before.
                var m = 0;
                foreach (var packet in VmcSender.Messages(frame, n / 30f)) receiver.Feed(packet, time + m++ * 2e-5, "127.0.0.1:7000");
            }
        }
        var (frames, raw) = receiver.EndRecord()!.Value;
        return (frames, raw!);
    }

    private static void AssertSameFrame(VmcFrame a, VmcFrame b)
    {
        Assert.Equal(a.Have, b.Have);
        for (var i = 0; i < HumanoidNames.Count; i++)
        {
            if (!a.Has(i)) continue;
            Assert.Equal(a.Positions[i], b.Positions[i]);
            Assert.Equal(a.Rotations[i], b.Rotations[i]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplayGivesThePosesOfTheStreamThatMadeIt(bool bundled)
    {
        var sender = FigureSender("run");
        if (sender == null) return;
        var (frames, raw) = Recorded(sender, 0.6f, bundled);
        var replay = VmcReplay.FromText(raw, "take.vmc");
        Assert.Equal(0, replay.BadLines);
        Assert.Equal(frames.Count, replay.Frames.Count);
        for (var k = 0; k < frames.Count; k++)
        {
            AssertSameFrame(frames[k], replay.Frames[k]);
            Assert.Equal(frames[k].Time, replay.Frames[k].Time, 6);
        }

        // Played into a receiver with its own timing (here at 4x): the same poses in order.
        var receiver = new VmcReceiver();
        receiver.BeginRecord(raw: false);
        replay.Speed = 4f;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        replay.Run(receiver, CancellationToken.None);
        var took = clock.Elapsed.TotalSeconds;
        var (played, _) = receiver.EndRecord()!.Value;
        output.WriteLine($"replay ({(bundled ? "bundled" : "a message a packet")}): {replay.Packets.Count} packets, {replay.Frames.Count} frames, {replay.Duration:0.00} s at x4 in {took:0.00} s; {played.Count} frames received");
        Assert.Equal(frames.Count, played.Count);
        for (var k = 0; k < frames.Count; k++) AssertSameFrame(frames[k], played[k]);
        Assert.InRange(took, replay.Duration / 4 * 0.8, replay.Duration / 4 + 1.0);
        Assert.InRange(played[^1].Time - played[0].Time, replay.Duration / 4 * 0.8, replay.Duration / 4 + 0.5);
        Assert.Equal("replay", receiver.Sender);

        // Speed 0 holds a frame (the calibration frame, say), given again and again.
        var held = VmcReplay.FromText(raw);
        held.Speed = 0;
        held.From = 1.2;
        var target = new VmcReceiver();
        using var stop = new CancellationTokenSource();
        var thread = new Thread(() => held.Run(target, stop.Token));
        thread.Start();
        // By what has come and not by the clock: a busy PC gives it over later.
        bool Given(int past) => SpinWait.SpinUntil(() => target.Latest(out var now) != null && now > past, TimeSpan.FromSeconds(20));
        Assert.True(Given(2), "fewer than three frames given over in 20 s");
        var expectHeld = held.FrameAt(held.Start + 1.2);
        Assert.Equal(expectHeld, held.Held);
        AssertSameFrame(held.Frames[expectHeld], target.Latest(out var serialA)!);
        held.Hold(3);
        Assert.True(Given(serialA + 2), $"the frame held is not given again and again: {serialA} and no more than two after it in 20 s");
        AssertSameFrame(held.Frames[3], target.Latest(out _)!);
        stop.Cancel();
        thread.Join();
    }

    [Fact]
    public void RetakeChangesNothingWithTheSameConventionsAndMirrorsWhenFlipped()
    {
        var rig = FigureRig();
        var sender = FigureSender("dash");
        if (sender == null) return;
        var (frames, raw) = Recorded(sender, 1.0f);
        var folder = TempFolder();
        var live = new LiveRetarget(rig);
        var written = LiveTake.Write(live, frames, raw, folder, "take_001", "127.0.0.1:7000", "figure");
        var rawBytes = File.ReadAllBytes(written.Raw!);
        var animText = File.ReadAllText(written.Anim);

        var same = LiveTake.Retake(live, folder, "take_001", write: false);
        output.WriteLine($"retake, same conventions: worst {same.WorstDegrees} deg ({same.WorstJoint}), mean {same.MeanDegrees}");
        Assert.Null(same.Error);
        Assert.Equal(same.FramesBefore, same.FramesAfter);
        Assert.True(same.WorstDegrees < 0.1, $"{same.WorstDegrees}");     // the .anim's written precision

        var right = new LiveRetarget(rig) { Conventions = new LiveConventions { LeftHanded = false } };
        var flipped = LiveTake.Retake(right, folder, "take_001", write: false);
        output.WriteLine($"retake, right-handed: worst {flipped.WorstDegrees} deg ({flipped.WorstJoint} at {flipped.WorstFrame}), mean {flipped.MeanDegrees}");
        Assert.True(flipped.WorstDegrees > 20, $"{flipped.WorstDegrees}");
        Assert.Equal(animText, File.ReadAllText(written.Anim));         // without write, nothing written

        var json = File.ReadAllText(written.Json);
        var writtenFlip = LiveTake.Retake(right, folder, "take_001", write: true);
        Assert.True(writtenFlip.Written);
        var after = File.ReadAllText(written.Json);
        Assert.Contains("\"handed\": \"right\"", after);
        Assert.Contains("\"conventionsBefore\"", after);
        Assert.Contains("\"retargeted\"", after);
        Assert.Contains("\"raw\": \"take_001.vmc\"", after);
        Assert.Contains("\"sender\": \"127.0.0.1:7000\"", after);
        Assert.NotEqual(json, after);
        Assert.NotEqual(animText, File.ReadAllText(written.Anim));
        Assert.Equal(rawBytes, File.ReadAllBytes(written.Raw!));
        var again = LiveTake.Retake(right, folder, "take_001", write: false);
        output.WriteLine($"retake after writing it right-handed, right-handed again: worst {again.WorstDegrees} deg");
        Assert.True(again.WorstDegrees < 0.1, $"{again.WorstDegrees}");
        Assert.Equal("right", again.ConventionsBefore?["handed"]?.GetValue<string>());

        // A take with no raw stream is refused by name.
        LiveTake.Write(live, frames, null, folder, "take_002", null, "figure");
        var refused = LiveTake.Retake(live, folder, "take_002", write: true);
        Assert.Contains("take_002.vmc", refused.Error);
        Assert.Contains("no take", LiveTake.Retake(live, folder, "take_009", false).Error);
    }

    [Fact]
    public void DescribePicksLeftHandedTPoseOnTheTestSendersStream()
    {
        var rig = FigureRig();
        var sender = FigureSender("idle");
        if (sender == null) return;
        var (_, raw) = Recorded(sender, 2f);
        var path = Path.Combine(TempFolder(), "take_001.vmc");
        File.WriteAllText(path, raw);
        var result = LiveDescribe.DescribeLog(path, rig);
        output.WriteLine(result.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })[..3000]);
        var readings = (System.Text.Json.Nodes.JsonArray)result["readings"]!;
        Assert.Equal(8, readings.Count);
        Assert.Equal("left", readings[0]!["handed"]!.GetValue<string>());
        Assert.Equal("tpose", readings[0]!["rest"]!.GetValue<string>());
        Assert.Equal("tpose", readings[0]!["target"]!.GetValue<string>());
        Assert.Equal(0, readings[0]!["turn"]!.GetValue<int>());
        Assert.True(readings[0]!["score"]!.GetValue<double>() < 5);
        // The calmest half second is the T-pose at the start; the right-handed reading puts the
        // left hand on the right.
        Assert.True(result["moment"]!["toS"]!.GetValue<double>() <= 1.0);
        Assert.Contains(readings, r => r!["handed"]!.GetValue<string>() == "right" && r["sidesOk"]!.GetValue<bool>() == false);
        Assert.True(result["bundled"]!.GetValue<bool>());
        Assert.Equal(1.0, result["packetsPerPose"]!.GetValue<double>(), 2);
        Assert.Empty((System.Text.Json.Nodes.JsonArray)result["bones"]!["unknown"]!);
        Assert.True(result["root"]!["sent"]!.GetValue<bool>());
        Assert.Equal(0, result["rotations"]!["LeftUpperArm"]!["deg"]!.GetValue<double>(), 1);

        // Split into a message a packet, the stream says so.
        var (_, split) = Recorded(sender, 1f, bundled: false);
        File.WriteAllText(path, split);
        var described = LiveDescribe.DescribeLog(path, rig);
        output.WriteLine($"split: packetsPerPose {described["packetsPerPose"]}, best {described["best"]}");
        Assert.False(described["bundled"]!.GetValue<bool>());
        Assert.StartsWith("handed left, rest tpose", described["best"]!.GetValue<string>());
    }

    private static VmcSender? FigureSender(string clip) => VmcSender.Load(EngineFolder.Figure, clip);

    private static string TempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_live_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
