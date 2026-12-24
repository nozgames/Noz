using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;
using NoZ;
using Xunit;
using G3 = NoZ.Editor.Graphics3D;

namespace MeshConvert.Tests;

// A character on another's skeleton with bones of its own (a hem of two that hang from his hips): every
// tool has the parent's bones and his, as the importer joins them, and what hangs on his goes with him.
public class OwnBonesTests
{
    // The guard with a hem: a box behind his hips, its lower half on the second bone.
    private static string Runner(string name = "runner", string more = "")
    {
        var path = TestProject.Character(name);
        File.WriteAllText(path, "version 1\nparent \"guard.mesh\"\npalette palette\nbones {\n    bone hem parent=mixamorig:Hips { head 0 0.9 -0.15; length 0.15 }\n    bone hem_end parent=hem { head 0 0.75 -0.15; length 0.15 }\n" + more + "}\n" +
            TestProject.BoxText("cloth_red", v => v.Y > 0.7f ? "hem" : "hem_end", (new(-0.1f, 0.6f, -0.17f), new(0.1f, 0.9f, -0.13f))));
        return path;
    }

    [Fact]
    public void TheSkeletonIsTheImporters()
    {
        var mesh = Runner();
        var bones = RigMath.ReadBones(mesh);
        var game = G3.MeshFile.LoadResolved(mesh).Bones;
        Assert.Equal(game.Select(b => (b.Name, b.Parent)), bones.Select(b => (b.Name, b.Parent)));
        Assert.All(game.Zip(bones), b => Assert.True((b.First.Head - b.Second.Head).Length() < 1e-5f, b.Second.Name));
        Assert.Equal(RigMath.ReadBones(TestProject.Character("guard")).Count + 2, bones.Count);
        Assert.Equal("hem", bones[bones[^1].ParentIndex].Name);
        // A kit adds none; a bone his parent has already is an error, as it is to the importer.
        Assert.Equal(bones.Count - 2, RigMath.ReadBones(TestProject.Character("captain")).Count);
        Assert.Throws<InvalidDataException>(() => RigMath.ReadBones(Runner("twice", "    bone mixamorig:Hips parent=hem { head 0 0 0; length 1 }\n")));
    }

    [Fact]
    public void WhatHangsOnHisOwnBonesGoesWithHim()
    {
        var mesh = Runner();
        var rig = Rigged.Load(mesh);
        Assert.All(rig.W, w => Assert.Equal(1f, w.Sum(x => x.W), 3));
        var clip = TestProject.Clip("guard", "run");
        var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(mesh, clip));

        var game = G3.RigImporter.BuildRig(G3.MeshFile.LoadResolved(mesh), []);
        var anim = G3.AnimFile.Load(clip);
        var (local, model) = (new JointPose[game.JointCount], new JointPose[game.JointCount]);
        var moved = 0f;
        for (var f = 0; f < play.Frames; f += 3)
        {
            new G3.AnimSampler(game, anim).Evaluate(f, anim.Edits, local);
            G3.AnimSampler.ModelPoses(game.Parents, local, model);
            foreach (var b in new[] { rig.Need("hem"), rig.Need("hem_end") })
                Assert.True((play.World[f][b].Translation - model[game.FindJoint(rig.Bones[b].Name)].Translation).Length() < 1e-4f);
            // Nothing keys them: the cloth stays where it was to the hips, all of it.
            var posed = play.Skin(f);
            var hips = posed.Move[rig.Need("Hips")];
            for (var v = 0; v < posed.P.Length; v++)
            {
                Assert.True((posed.P[v] - Vector3.Transform(rig.Mesh.P[v], hips)).Length() < 1e-3f, $"frame {f} vertex {v}");
                moved = MathF.Max(moved, (posed.P[v] - rig.Mesh.P[v]).Length());
            }
        }
        Assert.True(moved > 0.02f, "a clip that moves him");
    }

    // Put on his body: one skeleton for both, so that a pose of the one moves the other.
    [Fact]
    public void HeAndWhatHeWearsAreOnOneSkeleton()
    {
        var composed = Worn.Read(Runner())!.Compose();
        var item = Assert.Single(composed.Items);
        Assert.Equal(composed.Body.Bones.Count, item.Bones.Count);
        Assert.Equal(composed.Body.Bones.Count, composed.Kit.Bones.Count);
        var posed = PoseTest.Apply(composed.Body, b => composed.Body.Short[b] == "Hips" ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f) : Quaternion.Identity, ground: false);
        var hem = PoseTest.Skin(item, posed.Move, false).P;
        Assert.All(Enumerable.Range(0, hem.Length), v => Assert.True((hem[v] - Vector3.Transform(item.Mesh.P[v], posed.Move[item.Need("Hips")])).Length() < 1e-4f));
    }

    // A clip taken over is made for his whole skeleton; his own bones hold their rest.
    [Fact]
    public void AClipIsPutOntoAllOfHisBones()
    {
        var mesh = Runner("runner_clip");
        var import = ClipPose.Import(new ClipImportOptions { Mesh = mesh, Source = TestProject.Clip("guard", "walk"), SourceMesh = TestProject.Character("guard"), Name = "walk", Feet = "fk", Write = false });
        Assert.Equal(RigMath.ReadBones(mesh).Count, import.Run.Bones.Count);
        Assert.Equal(import.Run.Bones.Count - 2, import.Run.Matched);
    }
}
