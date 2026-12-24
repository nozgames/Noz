//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Frame Selected in the .mesh editor (MeshFrameTarget): per mode, what it frames, taken where
//  the view draws it (the bone in the pose shown, the vertices posed). The fixture is
//  RigTests' (hips, spine, arm and a tip; clips lift and wave); Animate at Rest's sockets
//  and props use fixtures/props (MeshPropTests: arms hold a skinned gun on `weapon`, the
//  gun a static magazine with a socket `feed`).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshFrameTargetTests
{
    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static (MeshFile Mesh, Rig Rig, MeshPose Pose, MeshSelection Selection) Fixture()
    {
        var mesh = MeshFile.Load(RigTests.WriteFixture());
        var rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 30);
        return (mesh, rig, pose, new MeshSelection(MeshTopology.Build(mesh)));
    }

    // The pose shown: lift at frame 5 (the arm moves off its rest).
    private static void Posed(MeshPose pose)
    {
        Assert.True(pose.Choose(pose.FindClip("lift"), play: false));
        Assert.True(pose.SetFrame(5));
        pose.Evaluate();
    }

    private static (Vector3 Min, Vector3 Max) BoneBox(MeshPose pose, int joint) =>
        (Vector3.Min(pose.Head(joint), pose.Tail(joint)), Vector3.Max(pose.Head(joint), pose.Tail(joint)));

    [Fact]
    public void AnimateFramesTheSelectedBoneWhereThePoseDrawsIt()
    {
        var (_, rig, pose, selection) = Fixture();
        Posed(pose);
        var arm = rig.FindJoint("arm");
        // A vertex selected from the select modes doesn't steal it.
        selection.Set(new MeshElement(MeshElementKind.Vertex, 0), true);
        var scene = new MeshFrameScene { Selection = selection, Positions = pose.Positions, Rig = rig, World = pose.World, Bone = "arm" };
        var box = MeshFrameTarget.For(MeshEditorMode.Animate, scene, out var kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
        var want = BoneBox(pose, arm);
        Near(want.Min, box!.Value.Min);
        Near(want.Max, box.Value.Max);
        // Not where it rests: the posed tail, not the rest one.
        Assert.True(Vector3.Distance(pose.Tail(arm), rig.Tail(arm)) > 1e-3f, "the fixture's lift should move the arm");

        // No bone: the whole.
        scene.Bone = null;
        Assert.Null(MeshFrameTarget.For(MeshEditorMode.Animate, scene, out kind));
        Assert.Equal(MeshFrameKind.All, kind);
    }

    [Fact]
    public void ABoneIsFramedWhetherOrNotTheBonesAreShownAndAtRestWithoutAPose()
    {
        // Nothing in the rule reads the bones' switch; at rest the world is the rig's rest.
        var (_, rig, pose, selection) = Fixture();
        pose.Evaluate();
        var spine = rig.FindJoint("spine");
        var scene = new MeshFrameScene { Selection = selection, Rig = rig, World = pose.World, Bone = "spine" };
        var box = MeshFrameTarget.For(MeshEditorMode.Animate, scene, out _);
        Near(new Vector3(0, 1.5f, 0), box!.Value.Min);
        Near(new Vector3(0, 2f, 0), box.Value.Max);
        // An empty world is rest too.
        scene.World = default;
        Near(rig.Tail(spine), MeshFrameTarget.For(MeshEditorMode.Animate, scene, out _)!.Value.Max);
    }

    [Fact]
    public void SelectModesFrameTheMeshSelectionAtTheDrawnPositions()
    {
        var (mesh, rig, pose, selection) = Fixture();
        Posed(pose);
        selection.Set(new MeshElement(MeshElementKind.Vertex, 5), true);
        var scene = new MeshFrameScene { Selection = selection, Positions = pose.Positions, Rig = rig, World = pose.World, Bone = "arm" };
        // UV paint shows the pose: the vertex where it is posed.
        var box = MeshFrameTarget.For(MeshEditorMode.UVPaint, scene, out var kind);
        Assert.Equal(MeshFrameKind.Selection, kind);
        Near(pose.Positions[5], box!.Value.Min);
        Assert.True(Vector3.Distance(pose.Positions[5], mesh.Vertices[5]) > 1e-3f, "the fixture's lift should move vertex 5");
        // The select modes show rest (no positions given): the topology's own.
        scene.Positions = default;
        box = MeshFrameTarget.For(MeshEditorMode.Select, scene, out _);
        Near(mesh.Vertices[5], box!.Value.Min);
        // Without a selection: the outliner's highlighted bone, then a socket, then the whole.
        selection.Set(new MeshElement(MeshElementKind.Vertex, 5), false);
        box = MeshFrameTarget.For(MeshEditorMode.Select, scene, out kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
        Near(BoneBox(pose, rig.FindJoint("arm")).Max, box!.Value.Max);
        scene.Bone = null;
        scene.Socket = new Vector3(1, 2, 3);
        box = MeshFrameTarget.For(MeshEditorMode.Select, scene, out kind);
        Assert.Equal(MeshFrameKind.Socket, kind);
        Near(new Vector3(1, 2, 3), box!.Value.Min);
        scene.Socket = null;
        Assert.Null(MeshFrameTarget.For(MeshEditorMode.Select, scene, out kind));
        Assert.Equal(MeshFrameKind.All, kind);
    }

    [Fact]
    public void ViewFramesTheHighlightedBoneNotTheHiddenMeshSelection()
    {
        var (_, rig, pose, selection) = Fixture();
        Posed(pose);
        selection.Set(new MeshElement(MeshElementKind.Vertex, 0), true);
        var scene = new MeshFrameScene { Selection = selection, Positions = pose.Positions, Rig = rig, World = pose.World, Bone = "spine" };
        var box = MeshFrameTarget.For(MeshEditorMode.View, scene, out var kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
        var want = BoneBox(pose, rig.FindJoint("spine"));
        Near(want.Min, box!.Value.Min);
        Near(want.Max, box.Value.Max);
        scene.Bone = null;
        Assert.Null(MeshFrameTarget.For(MeshEditorMode.View, scene, out kind));
        Assert.Equal(MeshFrameKind.All, kind);
    }

    [Fact]
    public void WeightPaintFramesTheBoneAndTheVerticesItMainlyDeforms()
    {
        var (_, rig, pose, selection) = Fixture();
        pose.Evaluate();
        // Vertex 5's largest weight is the arm's (0.4); the arm runs from 0 2 0 to 0.5 2 0.
        var scene = new MeshFrameScene { Selection = selection, Rig = rig, World = pose.World, Bone = "arm" };
        var box = MeshFrameTarget.For(MeshEditorMode.WeightPaint, scene, out var kind);
        Assert.Equal(MeshFrameKind.BoneAndVertices, kind);
        Near(new Vector3(-0.1f, 2, 0), box!.Value.Min);
        Near(new Vector3(0.5f, 2, 0), box.Value.Max);
        // The tip deforms nothing: the bone alone.
        scene.Bone = "tip";
        box = MeshFrameTarget.For(MeshEditorMode.WeightPaint, scene, out kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
        Near(new Vector3(0.5f, 2, 0), box!.Value.Min);
        Near(new Vector3(0.6f, 2, 0), box.Value.Max, 1e-4f);
    }

    [Fact]
    public void RagdollFramesTheSelectedBodyElseTheBoneElseEveryBody()
    {
        var (_, rig, pose, selection) = Fixture();
        pose.Evaluate();
        var ragdoll = new MeshRagdoll();
        ragdoll.Bodies.Add(new MeshRagdollBody { Bone = "hips", Radius = 0.1f, Mass = 5 });
        ragdoll.Bodies.Add(new MeshRagdollBody { Bone = "arm", Radius = 0.05f, Mass = 1 });
        var scene = new MeshFrameScene { Selection = selection, Rig = rig, World = pose.World, Bone = "arm", Ragdoll = ragdoll };
        var box = MeshFrameTarget.For(MeshEditorMode.Ragdoll, scene, out var kind);
        Assert.Equal(MeshFrameKind.Body, kind);
        Near(new Vector3(-0.05f, 1.95f, -0.05f), box!.Value.Min, 1e-4f);
        Near(new Vector3(0.55f, 2.05f, 0.05f), box.Value.Max, 1e-4f);
        // A bone without a body: the bone.
        scene.Bone = "spine";
        box = MeshFrameTarget.For(MeshEditorMode.Ragdoll, scene, out kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
        Near(new Vector3(0, 1.5f, 0), box!.Value.Min);
        // Nothing selected: every body.
        scene.Bone = null;
        box = MeshFrameTarget.For(MeshEditorMode.Ragdoll, scene, out kind);
        Assert.Equal(MeshFrameKind.Bodies, kind);
        Near(new Vector3(-0.1f, 0.9f, -0.1f), box!.Value.Min, 1e-4f);
        Near(new Vector3(0.55f, 2.05f, 0.1f), box.Value.Max, 1e-4f);
        // The bodies where the world puts them (Ragdoll's Play): moved with it.
        var moved = new Matrix4x4[rig.JointCount];
        for (var j = 0; j < moved.Length; j++) moved[j] = rig.RestModel[j] * Matrix4x4.CreateTranslation(0, 1, 0);
        scene.World = moved;
        scene.Bone = "arm";
        box = MeshFrameTarget.For(MeshEditorMode.Ragdoll, scene, out _);
        Near(new Vector3(-0.05f, 2.95f, -0.05f), box!.Value.Min, 1e-4f);
    }

    // Rest selects a socket: framed at its point (a prop's own socket where the prop's frame puts
    // it), not the whole.
    [Fact]
    public void AnimateAtRestFramesTheSelectedSocket()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshFile.LoadResolved(MeshPropTests.WriteFixture(folder));
        var rig = RigImporter.BuildRig(arms, []);
        // The gun's muzzle (0 0.3 0 on its body, the weapon's Y along the model's +X) and the
        // magazine's feed (0.01 0 0 in the magazine on gun/mag, the gun's X the model's -Y).
        Near(new Vector3(0.8f, 1, 0), MeshFrameTarget.Socket(arms, rig, default, "gun/muzzle")!.Value, 1e-4f);
        var feed = MeshFrameTarget.Socket(arms, rig, default, "gun/magazine/feed")!.Value;
        Near(new Vector3(0.6f, 0.95f, 0), feed, 1e-4f);
        Assert.Null(MeshFrameTarget.Socket(arms, rig, default, "nothing"));
        // Posed: where the pose puts its bone.
        var moved = new Matrix4x4[rig.JointCount];
        for (var j = 0; j < moved.Length; j++) moved[j] = rig.RestModel[j] * Matrix4x4.CreateTranslation(0, 1, 0);
        Near(feed + Vector3.UnitY, MeshFrameTarget.Socket(arms, rig, moved, "gun/magazine/feed")!.Value, 1e-4f);

        var scene = new MeshFrameScene { Rig = rig, Socket = feed };
        var box = MeshFrameTarget.For(MeshEditorMode.Animate, scene, out var kind);
        Assert.Equal(MeshFrameKind.Socket, kind);
        Near(feed, box!.Value.Min);
        Near(feed, box.Value.Max);
        // A selected bone is the selection (Rest selects one thing at a time).
        scene.Bone = "weapon";
        MeshFrameTarget.For(MeshEditorMode.Animate, scene, out kind);
        Assert.Equal(MeshFrameKind.Bone, kind);
    }

    // Rest selects a prop: framed on its geometry where it is drawn, its nested props with it.
    [Fact]
    public void AnimateAtRestFramesTheSelectedProp()
    {
        var folder = MeshPropTests.NewFolder();
        var path = MeshPropTests.WriteFixture(folder);
        var arms = MeshFile.LoadResolved(path);
        var rig = RigImporter.BuildRig(arms, []);
        var gun = MeshFrameTarget.Prop(arms, rig, default, "gun")!.Value;
        // The gun's own vertices on the weapon bone (identity Local), the magazine's on gun/mag.
        var gunBinding = arms.PropBindings.First(b => b.Name == "gun");
        var magazine = arms.PropBindings.First(b => b.Name == "gun/magazine");
        var weapon = rig.RestModel[rig.FindJoint("weapon")];
        var mag = magazine.Local * rig.RestModel[rig.FindJoint(magazine.Bone!)];
        var want = (Min: new Vector3(float.MaxValue), Max: new Vector3(float.MinValue));
        foreach (var v in gunBinding.Mesh.Vertices) want = (Vector3.Min(want.Min, Vector3.Transform(v, weapon)), Vector3.Max(want.Max, Vector3.Transform(v, weapon)));
        var withoutMagazine = want;
        foreach (var v in magazine.Mesh.Vertices) want = (Vector3.Min(want.Min, Vector3.Transform(v, mag)), Vector3.Max(want.Max, Vector3.Transform(v, mag)));
        Near(want.Min, gun.Min, 1e-4f);
        Near(want.Max, gun.Max, 1e-4f);
        Assert.NotEqual(withoutMagazine, want);
        // The nested prop alone, and another prop, are their own boxes.
        var alone = MeshFrameTarget.Prop(arms, rig, default, "gun/magazine")!.Value;
        Assert.True(alone.Max.X - alone.Min.X < gun.Max.X - gun.Min.X);
        Assert.NotEqual(gun, MeshFrameTarget.Prop(arms, rig, default, "shotgun")!.Value);
        Assert.Null(MeshFrameTarget.Prop(arms, rig, default, "nothing"));

        // Its placement offset moves it (0.1 along the weapon's Y: the model's +X).
        var offset = MeshFile.LoadResolved(MeshPropTests.Write(folder, "arms_offset.mesh",
            File.ReadAllText(path).Replace("prop gun \"gun.mesh\" bone=weapon", "prop gun \"gun.mesh\" bone=weapon { position 0 0.1 0 }")));
        var placed = MeshFrameTarget.Prop(offset, RigImporter.BuildRig(offset, []), default, "gun")!.Value;
        Near(gun.Min + new Vector3(0.1f, 0, 0), placed.Min, 1e-4f);
        Near(gun.Max + new Vector3(0.1f, 0, 0), placed.Max, 1e-4f);

        // Posed, the skinned gun goes with its bones.
        var moved = new Matrix4x4[rig.JointCount];
        for (var j = 0; j < moved.Length; j++) moved[j] = rig.RestModel[j] * Matrix4x4.CreateTranslation(0, 1, 0);
        var lifted = MeshFrameTarget.Prop(arms, rig, moved, "gun")!.Value;
        Near(gun.Min + Vector3.UnitY, lifted.Min, 1e-4f);

        var scene = new MeshFrameScene { Rig = rig, Prop = gun, Socket = new Vector3(5, 5, 5) };
        var box = MeshFrameTarget.For(MeshEditorMode.Animate, scene, out var kind);
        Assert.Equal(MeshFrameKind.Prop, kind);
        Assert.Equal(gun, box!.Value);
        Assert.Equal("prop", MeshFrameTarget.Name(kind));
    }
}
