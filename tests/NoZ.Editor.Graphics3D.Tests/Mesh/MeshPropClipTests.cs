//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A prop's own clip (`prop gun "gun.mesh" bone=weapon clip=wobble`): the format, its errors, the
//  bake onto the holder (`gun/wobble`, the PCLP chunk), SkinnedMesh.SamplePropClip (the prop's
//  joints on its own clock, a holder clip keying the prop winning), and the editor's pose.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPropClipTests
{
    private static readonly MeshPalette Palette = new("palette", 1024,
        [(0, "tan_flat_dark_earth"), (1, "metal_iron_dark"), (2, "wood_weathered_brown")]);

    // The gun's own clip: its mag 0.1 m along its X at frame 5, back at 10; loops.
    private const string Wobble = "version 1\nanim fps=10 end=10 loop=#true\nbone mag {\n    t 0 0 0 0\n    t 5 0.1 0 0\n    t 10 0 0 0\n}\n";

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    // The props fixture with the gun given its clip and the arms' gun prop playing it; the
    // holder's path.
    private static string Fixture(out string folder, string clip = " clip=wobble", string? gunScale = null)
    {
        folder = MeshPropTests.NewFolder();
        var arms = MeshPropTests.WriteFixture(folder);
        MeshPropTests.Write(folder, "wobble.anim", Wobble);
        var gun = Lf(File.ReadAllText(Path.Combine(folder, "gun.mesh"))).Replace("props {", "clips {\n    clip wobble wobble.anim\n}\nprops {");
        MeshPropTests.Write(folder, "gun.mesh", gun);
        var text = Lf(File.ReadAllText(arms)).Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon" + clip + (gunScale != null ? $" {{ scale {gunScale} }}" : ""));
        return MeshPropTests.Write(folder, "arms.mesh", text);
    }

    private static ImportedSkinnedMesh Import(string path, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = MeshFile.Load(path);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, Path.GetFileNameWithoutExtension(path), 10, diagnostics);
    }

    [Fact]
    public void TheClipRoundTripsOnThePropNode()
    {
        var path = Fixture(out _);
        var mesh = MeshFile.Load(path);
        Assert.Equal("wobble", mesh.Props.Find(p => p.Name == "gun")!.Clip);
        Assert.Null(mesh.Props.Find(p => p.Name == "shotgun")!.Clip);
        var written = Lf(mesh.Write());
        Assert.Contains("prop gun \"gun.mesh\" bone=weapon clip=wobble\n", written);
        Assert.Contains("prop shotgun \"shotgun.mesh\" bone=weapon\n", written);
        Assert.Equal("wobble", MeshFile.Parse(written, path).Props.Find(p => p.Name == "gun")!.Clip);
        // The props block alone (a variant's or a kit's save) carries it too.
        Assert.Contains("clip=wobble", MeshFile.PropsText(mesh.Props));
        // Resolved: the binding has it.
        var resolved = MeshFile.LoadResolved(path);
        Assert.Equal("wobble", resolved.PropBindings.Find(b => b.Name == "gun")!.Clip);
    }

    [Fact]
    public void ErrorsAreAtThePropNode()
    {
        var path = Fixture(out var folder, " clip=nope");
        var error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(path)).Message;
        Assert.Contains("arms.mesh(13,5)", error);
        Assert.Contains("clip=nope", error);
        Assert.Contains("its clips: wobble", error);
        // A static prop has no clips.
        var text = Lf(File.ReadAllText(path)).Replace("clip=nope", "").Replace("props {\n", "props {\n    prop mag2 \"magazine.mesh\" bone=weapon clip=spin\n");
        error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(MeshPropTests.Write(folder, "static.mesh", text))).Message;
        Assert.Contains("static.mesh(13,5)", error);
        Assert.Contains("static mesh", error);
        // An empty clip= at parse.
        Assert.Throws<KdlException>(() => MeshFile.Parse(Lf(File.ReadAllText(path)).Replace("clip=nope", "clip=\"\""), "bad.mesh"));
    }

    [Fact]
    public void ImportBakesTheClipOntoTheHolder()
    {
        var imported = Import(Fixture(out _), out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("wobble"));
        var names = imported.Clips.Select(c => c.Name).ToArray();
        Assert.Equal(["reload", "pump", "gun/wobble"], names);
        var wobble = imported.Clips[2];
        Assert.Equal(imported.JointNames.Length, wobble.JointCount);
        Assert.Equal(1f, wobble.Duration, 4);
        var gun = imported.Props.First(p => p.Name == "gun");
        Assert.Equal(2, gun.Clip);
        Assert.True(gun.ClipLoops);
        Assert.Equal([Array.IndexOf(imported.JointNames, "gun/mag")], gun.ClipJoints);
        // reload keys gun/mag (it wins), pump keys the arm alone.
        Assert.True(gun.IsKeyedBy(0));
        Assert.False(gun.IsKeyedBy(1));
        Assert.Equal(-1, imported.Props.First(p => p.Name == "shotgun").Clip);
        Assert.Equal(-1, imported.Props.First(p => p.Name == "gun/magazine").Clip);

        // Through the binary: the PCLP chunk carries it.
        var asset = MeshSocketTests.Asset(imported, "arms");
        var read = asset.Props[asset.FindProp("gun")];
        Assert.Equal(2, read.Clip);
        Assert.True(read.ClipLoops);
        Assert.Equal(gun.ClipJoints, read.ClipJoints);
        Assert.Equal([true, false, true], read.KeyedBy);
        Assert.False(asset.Props[asset.FindProp("shotgun")].HasClip);
    }

    [Fact]
    public void WithoutClipsTheChunkIsLeftOut()
    {
        var folder = MeshPropTests.NewFolder();
        var imported = Import(MeshPropTests.WriteFixture(folder), out _);
        Assert.Equal(["reload", "pump"], imported.Clips.Select(c => c.Name));
        Assert.All(imported.Props, p => Assert.False(p.HasClip));
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            imported.Ragdoll, imported.Sockets, imported.Props);
        var bytes = stream.ToArray();
        Assert.Equal(-1, bytes.AsSpan().IndexOf("PCLP"u8));
        Assert.NotEqual(-1, bytes.AsSpan().IndexOf("PROP"u8));
    }

    [Fact]
    public void SamplePropClipRunsThePropsJointsOnItsOwnClock()
    {
        var holder = MeshSocketTests.Asset(Import(Fixture(out _), out _), "arms");
        var gun = holder.FindProp("gun");
        var mag = Array.IndexOf(holder.JointNames, "gun/mag");
        var pump = holder.FindClipIndex("pump");
        var reload = holder.FindClipIndex("reload");
        var local = new JointPose[holder.JointCount];
        var rest = holder.RestPose[mag].Translation;

        // Under pump (keys only the arm): the gun's clip moves its mag, at its own time.
        holder.Clips[pump].Sample(0f, false, local);
        Assert.True(holder.SamplePropClip(gun, pump, 0.5f, local));
        Assert.Equal(0.1f, Vector3.Distance(rest, local[mag].Translation), 4);
        Assert.True(holder.SamplePropClip(gun, pump, 1.0f, local));
        Assert.Equal(0f, Vector3.Distance(rest, local[mag].Translation), 4);
        // Looping: 1.25 s is 0.25 s in.
        Assert.True(holder.SamplePropClip(gun, pump, 1.25f, local));
        Assert.Equal(0.05f, Vector3.Distance(rest, local[mag].Translation), 4);
        // The arm is pump's, untouched.
        var arm = Array.IndexOf(holder.JointNames, "arm");
        var pumped = new JointPose[holder.JointCount];
        holder.Clips[pump].Sample(0f, false, pumped);
        Assert.Equal(pumped[arm].Rotation, local[arm].Rotation);

        // Under reload (keys gun/mag itself): reload wins, nothing written.
        holder.Clips[reload].Sample(0f, false, local);
        var reloaded = local[mag];
        Assert.False(holder.SamplePropClip(gun, reload, 0.5f, local));
        Assert.Equal(reloaded.Translation, local[mag].Translation);
        // No holder clip (-1): the prop's clip runs. A prop without a clip: nothing.
        Assert.True(holder.SamplePropClip(gun, -1, 0.5f, local));
        Assert.False(holder.SamplePropClip(holder.FindProp("shotgun"), pump, 0.5f, local));

        // Allocation-free.
        var sum = 0f;
        holder.SamplePropClip(gun, pump, 0f, local);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var n = 0; n < 100; n++)
        {
            holder.Clips[pump].Sample(n * 0.01f, false, local);
            holder.SamplePropClip(gun, pump, n * 0.013f, local);
            sum += local[mag].Translation.X;
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(float.IsFinite(sum));
    }

    [Fact]
    public void AScaledPropsClipMovesInItsSize()
    {
        var holder = MeshSocketTests.Asset(Import(Fixture(out _, gunScale: "2"), out _), "arms");
        var mag = Array.IndexOf(holder.JointNames, "gun/mag");
        var local = new JointPose[holder.JointCount];
        var pump = holder.FindClipIndex("pump");
        holder.Clips[pump].Sample(0f, false, local);
        Assert.True(holder.SamplePropClip(holder.FindProp("gun"), pump, 0.5f, local));
        Assert.Equal(0.2f, Vector3.Distance(holder.RestPose[mag].Translation, local[mag].Translation), 4);
    }

    [Fact]
    public void TheEditorsPoseRunsThePropClipUnderAHolderClip()
    {
        var mesh = MeshFile.LoadResolved(Fixture(out _));
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 30);
        Assert.Single(pose.PropClips);
        var mag = rig.FindJoint("gun/mag");
        var body = rig.FindJoint("gun/body");

        float Lift(float time)
        {
            pose.HoldPropTime(time);
            pose.Evaluate();
            return Vector3.Distance(pose.Head(mag), pose.Head(body));
        }

        // Under pump the mag's head moves away from the body's and back.
        Assert.True(pose.Choose(pose.FindClip("pump"), play: false));
        var atRest = Lift(0f);
        var out1 = Lift(0.5f);
        Assert.Equal(1, pose.PropClipsApplied);
        Assert.True(MathF.Abs(out1 - atRest) > 0.01f, $"{atRest} vs {out1}");
        Assert.Equal(atRest, Lift(1f), 4);
        // Its own clock runs while the clip is posed, paused or not.
        pose.HoldPropTime(null);
        var revision = pose.Revision;
        Assert.True(pose.Advance(0.1f));
        Assert.NotEqual(revision, pose.Revision);
        // Under reload (keys gun/mag) reload wins.
        Assert.True(pose.Choose(pose.FindClip("reload"), play: false));
        Lift(0.5f);
        Assert.Equal(0, pose.PropClipsApplied);
        // At rest nothing runs.
        pose.Rest();
        Assert.False(pose.Advance(0.1f));
    }

    [Fact]
    public void SettingTheClipChecksThePropsClips()
    {
        var mesh = MeshFile.LoadResolved(Fixture(out _, clip: ""));
        var set = MeshRestEdit.SetPropClip(mesh, "gun", "wobble");
        Assert.Equal("wobble", set.Props.Find(p => p.Name == "gun")!.Clip);
        Assert.Equal("wobble", set.PropBindings.Find(b => b.Name == "gun")!.Clip);
        Assert.Null(MeshRestEdit.SetPropClip(set, "gun", null).Props.Find(p => p.Name == "gun")!.Clip);
        Assert.Contains("no clip `nope`", Assert.Throws<RestEditException>(() => MeshRestEdit.SetPropClip(mesh, "gun", "nope")).Message);
    }
}
