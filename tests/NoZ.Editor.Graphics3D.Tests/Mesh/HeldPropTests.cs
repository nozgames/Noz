//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A held prop as its own instance (SkinnedMesh.ComputeHeldPropWorld, HolderPoseToProp), its own
//  clip player (Animator3D: the default on its own clock, a one-shot back to it by itself, a
//  looping clip until stopped, the blend), a clip's own loop flag through the binary (the CLOP
//  chunk) and the ragdoll a prop without one drops as (RagdollRig.ForProp).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public unsafe class HeldPropTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    private static ImportedSkinnedMesh Import(string path)
    {
        var mesh = MeshFile.Load(path);
        List<MeshDiagnostic> diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, Path.GetFileNameWithoutExtension(path), 10, diagnostics);
    }

    private static SkinnedMesh Holder(out SkinnedMesh gun, string? gunScale = null)
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshPropTests.WriteFixture(folder);
        if (gunScale != null)
            MeshPropTests.Write(folder, "arms.mesh", File.ReadAllText(arms).Replace("\r\n", "\n")
                .Replace("prop gun \"gun.mesh\" bone=weapon", $"prop gun \"gun.mesh\" bone=weapon {{ scale {gunScale} }}"));
        gun = MeshSocketTests.Asset(Import(Path.Combine(folder, "gun.mesh")), "gun");
        return MeshSocketTests.Asset(Import(arms), "arms");
    }

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-4f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2")]
    public void AtItsRestTheInstanceIsWhereTheBakedPropIs(string? scale)
    {
        var holder = Holder(out var gun, scale);
        var prop = holder.FindProp("gun");
        // The holder posed by a clip (the arm turned): the prop at its own rest follows it.
        foreach (var clip in new[] { "rest", "pump" })
        {
            var local = new JointPose[holder.JointCount];
            if (clip == "rest") holder.RestPose.CopyTo(local);
            else holder.FindClip(clip)!.Sample(0.05f, false, local);
            // The baked prop joints at their rest under this pose (pump keys only the arm).
            var map = holder.Props[prop].JointMap;
            foreach (var j in map) local[j] = holder.RestPose[j];
            var world = new Matrix4x4[holder.JointCount];
            holder.ComputeWorld(local, world);
            var baked = new Matrix4x4[gun.JointCount];
            holder.ComputePropWorld(prop, world, baked);

            var own = new Matrix4x4[gun.JointCount];
            holder.ComputeHeldPropWorld(prop, world, gun, gun.RestPose, own, out var root);
            Near(holder.PropMatrix(prop, world), root);
            for (var k = 0; k < gun.JointCount; k++)
                Near(baked[k], own[k]);

            // The holder's local pose of the baked joints, turned into the prop's own: its rest.
            for (var k = 0; k < gun.JointCount; k++)
            {
                var mine = holder.HolderPoseToProp(prop, k, gun.Parents, holder.RestPose[map[k]]);
                Assert.True(Vector3.Distance(gun.RestPose[k].Translation, mine.Translation) < 1e-4f, $"{clip} joint {k}: {mine.Translation} vs {gun.RestPose[k].Translation}");
                Assert.True(MathF.Abs(Quaternion.Dot(gun.RestPose[k].Rotation, mine.Rotation)) > 0.9999f);
            }
        }
    }

    [Fact]
    public void AHolderClipKeyingThePropComesThroughAsThePropsOwnPose()
    {
        // reload keys gun/mag: the holder's pose of it, as the prop's, gives the same joints as the bake.
        var holder = Holder(out var gun);
        var prop = holder.FindProp("gun");
        var map = holder.Props[prop].JointMap;
        var local = new JointPose[holder.JointCount];
        holder.FindClip("reload")!.Sample(0.4f, false, local);
        var world = new Matrix4x4[holder.JointCount];
        holder.ComputeWorld(local, world);
        var baked = new Matrix4x4[gun.JointCount];
        holder.ComputePropWorld(prop, world, baked);

        var mine = new JointPose[gun.JointCount];
        for (var k = 0; k < mine.Length; k++)
            mine[k] = holder.HolderPoseToProp(prop, k, gun.Parents, local[map[k]]);
        var own = new Matrix4x4[gun.JointCount];
        holder.ComputeHeldPropWorld(prop, world, gun, mine, own, out _);
        for (var k = 0; k < gun.JointCount; k++)
            Near(baked[k], own[k]);
    }

    // ------------------------------------------------------------------ Animator3D

    private const int Joints = 2;

    // A clip of `seconds` at 10 fps turning joint 1 about Y from 0 to `degrees` (linear).
    private static AnimationClip3D Turn(string name, float seconds, float degrees, bool loop)
    {
        var frames = (int)MathF.Round(seconds * 10f) + 1;
        var samples = new JointPose[frames * Joints];
        for (var f = 0; f < frames; f++)
        {
            samples[f * Joints] = JointPose.Identity;
            var angle = degrees * (f / (float)(frames - 1)) * (MathF.PI / 180f);
            samples[f * Joints + 1] = new JointPose(new Vector3(0, 1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle), Vector3.One);
        }
        return new AnimationClip3D(name, 10f, frames, Joints, 0f, samples) { Loop = loop };
    }

    private static readonly JointPose[] Rest = [JointPose.Identity, new(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One)];

    private static float Angle(in Animator3D a, AnimationClip3D[] clips)
    {
        var pose = new JointPose[Joints];
        a.Sample(clips, Rest, pose);
        var q = pose[1].Rotation;
        return 2f * MathF.Atan2(q.Y, q.W) * (180f / MathF.PI);
    }

    private static void Step(ref Animator3D a, AnimationClip3D[] clips, float seconds, float dt = 0.01f)
    {
        for (var t = 0f; t < seconds - 1e-5f; t += dt)
            a.Update(clips, dt);
    }

    [Fact]
    public void TheDefaultLoopsOnItsOwnClock()
    {
        AnimationClip3D[] clips = [Turn("bob", 1f, 90f, loop: true)];
        var a = Animator3D.Start(0);
        Step(ref a, clips, 0.5f);
        Assert.Equal(45f, Angle(a, clips), 1);
        Step(ref a, clips, 1f);
        Assert.Equal(45f, Angle(a, clips), 1);      // a cycle on
        Assert.True(a.DefaultTime < 1f);
    }

    [Fact]
    public void AOneShotBlendsInPlaysToItsEndAndBlendsBackByItself()
    {
        AnimationClip3D[] clips = [Turn("bob", 2f, 20f, loop: true), Turn("cast", 0.6f, -60f, loop: false)];
        var a = Animator3D.Start(0);
        Step(ref a, clips, 1f);                     // bob at 10 degrees
        Assert.Equal(10f, Angle(a, clips), 1);
        a.Play(clips, 1);
        Assert.True(a.Blending);
        Assert.Equal(10f, Angle(a, clips), 1);      // the blend starts from what showed
        Step(ref a, clips, Animator3D.Blend * 0.5f);
        // Half way: half bob (its clock running on), half the cast (its own clock from 0).
        var bob = 20f * ((1f + Animator3D.Blend * 0.5f) / 2f);
        var cast = -60f * (Animator3D.Blend * 0.5f / 0.6f);
        Assert.Equal((bob + cast) * 0.5f, Angle(a, clips), 0);
        Step(ref a, clips, 0.6f - Animator3D.Blend * 0.5f - 0.02f);
        Assert.False(a.Blending);
        Assert.Equal(1, a.Clip);
        Assert.True(Angle(a, clips) < -50f);
        // Its end: back to bob by itself, bob where its own clock is (it ran under the cast).
        Step(ref a, clips, 0.04f);
        Assert.Equal(0, a.Clip);
        Assert.Equal(1, a.Returns);
        Assert.True(a.Blending);
        Step(ref a, clips, Animator3D.Blend + 0.02f);
        Assert.False(a.Blending);
        Assert.Equal(20f * (a.DefaultTime / 2f), Angle(a, clips), 1);
        Assert.Equal(1.6f + Animator3D.Blend + 0.02f, a.DefaultTime, 1);
    }

    [Fact]
    public void StopBlendsBackEarlyAndALoopingClipLoopsUntilStopped()
    {
        AnimationClip3D[] clips = [Turn("bob", 1f, 0f, loop: true), Turn("cast", 1f, 80f, loop: false), Turn("spin", 0.5f, 40f, loop: true)];
        var a = Animator3D.Start(0);
        a.Play(clips, 1);
        Step(ref a, clips, 0.3f);
        a.Stop();                                   // the cast cancelled
        Assert.Equal(0, a.Clip);
        Assert.True(a.Blending);
        var mid = Angle(a, clips);
        Assert.True(mid > 1f, $"{mid}");            // still on its way back
        Step(ref a, clips, Animator3D.Blend + 0.02f);
        Assert.Equal(0f, Angle(a, clips), 2);
        Assert.Equal(0, a.Returns);

        a.Play(clips, 2);
        Step(ref a, clips, 2.1f);
        Assert.Equal(2, a.Clip);                    // still spinning
        Assert.Equal(40f * (0.1f / 0.5f), Angle(a, clips), 1);
        a.Stop();
        Step(ref a, clips, Animator3D.Blend + 0.02f);
        Assert.True(a.PlayingDefault);
        Assert.Equal(0f, Angle(a, clips), 2);
    }

    [Fact]
    public void ADefaultThatDoesntLoopPlaysOnceAndHolds()
    {
        AnimationClip3D[] clips = [Turn("raise", 0.5f, 30f, loop: false)];
        var a = Animator3D.Start(0);
        Step(ref a, clips, 3f);
        Assert.Equal(30f, Angle(a, clips), 1);
        Assert.Equal(0.5f, a.DefaultTime, 3);
        // No default: the rest pose.
        var none = Animator3D.Start(Animator3D.Rest);
        Assert.Equal(0f, Angle(none, clips), 3);
        none.Play(clips, 0);
        Step(ref none, clips, 1f);
        Assert.Equal(Animator3D.Rest, none.Clip);
        Assert.Equal(0f, Angle(none, clips), 3);
    }

    [Fact]
    public void TheAnimatorAllocatesNothing()
    {
        AnimationClip3D[] clips = [Turn("bob", 1f, 20f, loop: true), Turn("cast", 0.4f, 40f, loop: false)];
        var a = Animator3D.Start(0);
        var pose = new JointPose[Joints];
        a.Update(clips, 0.01f);
        a.Sample(clips, Rest, pose);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 200; i++)
        {
            if (i % 50 == 0) a.Play(clips, 1);
            if (i % 70 == 0) a.Stop();
            a.Update(clips, 0.016f);
            a.Sample(clips, Rest, pose);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void AClipsLoopFlagRoundTripsThroughTheBinary()
    {
        var vertex = new SkinnedVertex3D(Vector3.Zero, Vector3.UnitY, Vector2.Zero, Vector4.One, 0, 0, 0, 0, new Vector4(1, 0, 0, 0));
        AnimationClip3D[] clips = [Turn("bob", 1f, 20f, loop: true), Turn("cast", 0.4f, 40f, loop: false)];
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [vertex, vertex, vertex], [0, 1, 2], ["a", "b"], [-1, 0], [Matrix4x4.Identity, Matrix4x4.Identity], Rest,
            Matrix4x4.Identity, clips, Vector3.Zero, Vector3.One, "palette");
        Assert.NotEqual(-1, stream.ToArray().AsSpan().IndexOf("CLOP"u8));
        stream.Position = 0;
        var read = SkinnedMesh.Read(stream, "loops");
        Assert.True(read.Clips[0].Loop);
        Assert.False(read.Clips[1].Loop);

        // No clip loops: no chunk.
        using var none = new MemoryStream();
        SkinnedMesh.Write(none, [vertex, vertex, vertex], [0, 1, 2], ["a", "b"], [-1, 0], [Matrix4x4.Identity, Matrix4x4.Identity], Rest,
            Matrix4x4.Identity, [Turn("cast", 0.4f, 40f, loop: false)], Vector3.Zero, Vector3.One, "palette");
        Assert.Equal(-1, none.ToArray().AsSpan().IndexOf("CLOP"u8));
    }

    [Fact]
    public void ImportKeepsAClipsLoopFlagAndWarnsOfAPropClipThatDoesntLoop()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshPropTests.WriteFixture(folder);
        MeshPropTests.Write(folder, "once.anim", "version 1\nanim fps=10 end=10\nbone mag {\n    t 0 0 0 0\n    t 10 0.1 0 0\n}\n");
        MeshPropTests.Write(folder, "spin.anim", "version 1\nanim fps=10 end=10 loop=#true\nbone mag {\n    t 0 0 0 0\n    t 5 0.1 0 0\n    t 10 0 0 0\n}\n");
        var gun = File.ReadAllText(Path.Combine(folder, "gun.mesh")).Replace("\r\n", "\n")
            .Replace("props {", "clips {\n    clip once once.anim\n    clip spin spin.anim\n}\nprops {");
        MeshPropTests.Write(folder, "gun.mesh", gun);
        var asset = MeshSocketTests.Asset(Import(Path.Combine(folder, "gun.mesh")), "gun");
        Assert.False(asset.FindClip("once")!.Loop);
        Assert.True(asset.FindClip("spin")!.Loop);

        MeshPropTests.Write(folder, "arms.mesh", File.ReadAllText(arms).Replace("\r\n", "\n").Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon clip=once"));
        var mesh = MeshFile.Load(arms);
        List<MeshDiagnostic> diagnostics = [.. mesh.Diagnostics];
        RigImporter.Import(mesh, Palette, "arms", 10, diagnostics);
        Assert.Contains(diagnostics, d => d.Message.Contains("doesn't loop"));
    }

    // ------------------------------------------------------------------ the derived ragdoll

    // A staff: a shaft 1.1 m up Y (radius 2 cm) with a skull at its top (radius 8 cm).
    private static Vector3[] Staff()
    {
        var points = new List<Vector3>();
        for (var i = 0; i <= 10; i++)
            for (var a = 0; a < 8; a++)
            {
                var t = a * MathF.PI / 4f;
                points.Add(new Vector3(MathF.Cos(t) * 0.02f, i * 0.11f, MathF.Sin(t) * 0.02f));
            }
        for (var a = 0; a < 8; a++)
        {
            var t = a * MathF.PI / 4f;
            points.Add(new Vector3(MathF.Cos(t) * 0.08f, 1.2f, MathF.Sin(t) * 0.08f));
        }
        points.Add(new Vector3(0, 1.3f, 0));
        return [.. points];
    }

    [Fact]
    public void AStaffDropsAsOneCapsuleAlongItsLength()
    {
        var rig = RagdollRig.ForProp("staff", Staff());
        Assert.NotNull(rig);
        Assert.Null(rig.Mesh);
        Assert.Equal(1, rig.BodyCount);
        Assert.Equal(1, rig.JointCount);
        Assert.Equal(1.3f, rig.Height, 3);
        var body = rig.Def.Bodies[0];
        Assert.Equal(1.3f, body.Length, 3);
        Assert.Equal(0.02f, body.Radius, 3);         // the shaft's end
        Assert.Equal(0.08f, body.EndRadius, 3);      // the skull's
        Assert.Equal(RagdollRig.PropKgPerMeter * 1.3f, rig.TotalMass, 2);
        // Along Y already: its frame is the box centre, unturned.
        Assert.Equal(new Vector3(0, 0.65f, 0), rig.StaticBind.Translation);
        Assert.Equal(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, rig.StaticBind));
    }

    [Fact]
    public void ALongPropLyingAlongXTurnsItsCapsuleOntoX()
    {
        var points = Staff();
        for (var i = 0; i < points.Length; i++)
            points[i] = new Vector3(points[i].Y, points[i].X, points[i].Z);
        var rig = RagdollRig.ForProp("spear", points)!;
        var along = Vector3.TransformNormal(Vector3.UnitY, rig.StaticBind);
        Assert.True(MathF.Abs(along.X) > 0.999f, $"{along}");
        Assert.Equal(1.3f, rig.Def.Bodies[0].Length, 3);
        // The capsule's ends are the prop's ends (in its own space).
        var r = RagdollSimTests.AtRest(rig);
        var xs = new List<float>();
        for (var i = 0; i < rig.PointCount; i++) xs.Add(r.Pos[i].X);
        Assert.Equal(0f, xs.Min(), 3);
        Assert.Equal(1.3f, xs.Max(), 3);
        Assert.Null(RagdollRig.ForProp("none", []));
    }

    [Fact]
    public void ADroppedStaffLandsAndComesToRestOnTheFloor()
    {
        var rig = RagdollRig.ForProp("staff", Staff())!;
        var settings = new RagdollSettings();
        var plane = RagdollPlane.Floor();
        var world = RagdollCollision.Plane(&plane);
        var r = RagdollSimTests.AtRest(rig);
        // Held upright a metre up, falling and tipping.
        for (var i = 0; i < rig.PointCount; i++)
        {
            r.Pos[i].Y += 1f;
            r.Prev[i] = r.Pos[i];
        }
        Span<Vector3> v = stackalloc Vector3[RagdollRig.MaxPoints];
        for (var i = 0; i < rig.PointCount; i++)
            v[i] = new Vector3(0.8f * (r.Pos[i].Y - 1f), 0f, 0f);
        RagdollSim.SetVelocities(ref r, rig, v, settings.StepSeconds);
        for (var f = 0; f < 900 && !r.Sleeping; f++)
            RagdollSim.Advance(ref r, rig, 1f / 60f, settings, world);
        Assert.True(r.Sleeping, $"still awake after {r.Steps} steps");
        for (var i = 0; i < rig.PointCount; i++)
        {
            var radius = RagdollSim.Radius(rig, r, i);
            Assert.True(r.Pos[i].Y >= radius * 0.5f, $"particle {i} sank to {r.Pos[i].Y:0.000}");
            Assert.True(r.Pos[i].Y < radius * 2f + 0.02f, $"particle {i} at {r.Pos[i].Y:0.000}: it should lie on the floor");
        }
    }
}
