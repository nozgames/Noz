//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit drawn around the item or body nested over it (MeshEditor.KitContext.cs): its pose follows
//  the other editor's joints by name (a joint the other rig lacks, a kit's prop bone, on its parent
//  by its rest), rest when the other is at rest, and gives its own clip back as it was; its surface
//  leaves out the faces the nested editor draws itself; the chain names the editor over each one
//  and which are drawn as the backdrop.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKitContextTests
{
    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static MeshPose Pose(MeshFile mesh, out Rig rig)
    {
        rig = RigImporter.BuildRig(mesh, []);
        var pose = new MeshPose();
        pose.Sync(mesh, rig, null, 30);
        return pose;
    }

    [Fact]
    public void AFollowingPoseTakesTheOtherJointsByNameAndGivesItsOwnClipBack()
    {
        var path = RigTests.WriteFixture();
        var item = MeshFile.Load(path);
        // The "kit": the same body with its tip bone under another name (a bone the item lacks).
        var kitPath = Path.Combine(Path.GetDirectoryName(path)!, "kit.mesh");
        File.WriteAllText(kitPath, File.ReadAllText(path).Replace("bone tip ", "bone kittip ").Replace("w tip ", "w kittip "));
        var kit = MeshFile.Load(kitPath);

        var shown = Pose(item, out var itemRig);
        Assert.True(shown.Choose(shown.FindClip("wave"), play: false));
        Assert.True(shown.SetFrame(6));
        shown.Evaluate();

        var follower = Pose(kit, out var kitRig);
        Assert.True(follower.Choose(follower.FindClip("lift"), play: true));
        follower.Advance(0.25f);
        var ownTime = follower.Time;

        follower.Follow(itemRig, shown.World, shown, shown.Evaluated);
        Assert.True(follower.Following);
        Assert.True(follower.Posed);
        Assert.False(follower.Playing);
        Assert.Equal(3, follower.FollowedJoints);
        follower.Evaluate();
        for (var j = 0; j < kitRig.JointCount; j++)
        {
            var name = kitRig.BoneNames[j];
            Near(shown.World[itemRig.FindJoint(name == "kittip" ? "tip" : name)], follower.World[j]);
        }
        for (var v = 0; v < kit.Vertices.Count; v++) Near(shown.Positions[v], follower.Positions[v]);

        // Its own clip doesn't run meanwhile; the same joints again evaluate nothing new.
        var revision = follower.Revision;
        follower.Advance(0.5f);
        follower.Follow(itemRig, shown.World, shown, shown.Evaluated);
        Assert.Equal(revision, follower.Revision);
        Assert.Equal(ownTime, follower.Time);

        // The other at rest: rest, the source's own positions exactly.
        follower.Follow(itemRig, default, shown, -1);
        Assert.False(follower.Posed);
        follower.Evaluate();
        Assert.Equal(kit.Vertices, follower.Positions);

        // Unfollowed: its own clip at its own time, playing again.
        follower.Unfollow();
        Assert.False(follower.Following);
        Assert.True(follower.Playing);
        Assert.Equal("lift", follower.Clip!.Name);
        Assert.Equal(ownTime, follower.Time);
        follower.Evaluate();
        var own = Pose(kit, out _);
        own.Choose(own.FindClip("lift"), play: false);
        own.SetTime(ownTime);
        own.Evaluate();
        for (var j = 0; j < kitRig.JointCount; j++) Near(own.World[j], follower.World[j]);
    }

    [Fact]
    public void FacesLeftOutLeaveTheSurfaceAndComeBack()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        try
        {
            var source = MeshFile.Load(RigTests.WriteFixture());
            using var surface = new MeshEditSurface(upload: false);
            var selection = new MeshSelection(MeshTopology.Build(source));
            surface.Prepare(source, selection, 0, "rig", showHidden: true);
            var all = surface.TriangleCount;
            var rebuilds = surface.Rebuilds;
            Assert.Equal(6, all);

            // The middle face and the last left out: one quad's two triangles stay.
            surface.SetOmitted([1, 1, 2, 1]);
            surface.Prepare(source, selection, 0, "rig", showHidden: true);
            Assert.Equal(rebuilds + 1, surface.Rebuilds);
            Assert.True(surface.Omits);
            Assert.Equal(2, surface.TriangleCount);
            Assert.True(surface.FaceFirstCorner(0) >= 0);
            Assert.Equal(-1, surface.FaceFirstCorner(1));
            Assert.Equal(-1, surface.FaceFirstCorner(2));

            // The same ranges again: nothing rebuilt; none: every face back.
            surface.SetOmitted([1, 1, 2, 1]);
            surface.Prepare(source, selection, 0, "rig", showHidden: true);
            Assert.Equal(rebuilds + 1, surface.Rebuilds);
            surface.SetOmitted([]);
            surface.Prepare(source, selection, 0, "rig", showHidden: true);
            Assert.False(surface.Omits);
            Assert.Equal(all, surface.TriangleCount);
        }
        finally { MeshDocument.Palettes = previous; }
    }
}
