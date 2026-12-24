//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's pose preview (MeshPose; MeshEditor.Anim.cs shows it): its joints
//  at a frame are the exported asset's (SkinnedMeshDocument.ImportSkinned, sampled and posed
//  by the runtime's SkinnedMesh.ComputeWorld), its skinned vertices the exported vertices skinned,
//  rest gives the source back exactly, its clip list is the .anim files', playback loops or stops,
//  and a weight edit re-skins one vertex. Also the allocation-free paths the live surface takes
//  (Triangulate into spans, the fan normal from corner weights) give the importer's results bit for
//  bit. The fixture is RigTests' (three bones and a tip, clips lift and wave).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPoseTests
{
    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static (MeshFile Mesh, MeshPose Pose, string Path) Posed(float rate = 30)
    {
        var path = RigTests.WriteFixture();
        var mesh = MeshFile.Load(path);
        var pose = new MeshPose();
        pose.Sync(mesh, RigImporter.BuildRig(mesh, []), null, rate);
        return (mesh, pose, path);
    }

    [Fact]
    public void JointsAndVerticesAtAFrameAreTheExportedAssetsPosed()
    {
        var (mesh, pose, path) = Posed();
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        ImportedSkinnedMesh imported;
        try
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "rig" };
            imported = document.ImportSkinned(new PropertySet(), []);
        }
        finally { MeshDocument.Palettes = previous; }
        Assert.Equal(Matrix4x4.Identity, imported.RootTransform);

        foreach (var (name, frame) in new[] { ("lift", 3.5f), ("lift", 10f), ("wave", 7f), ("wave", 0f) })
        {
            Assert.True(pose.Choose(pose.FindClip(name), play: false));
            Assert.True(pose.SetFrame(frame));
            pose.Evaluate();
            var clip = imported.Clips.Single(c => c.Name == name);
            var local = new JointPose[clip.JointCount];
            clip.Sample(frame / pose.Clip!.Fps, loop: false, local);
            var world = new Matrix4x4[clip.JointCount];
            SkinnedMesh.ComputeWorld(imported.Parents, imported.RootTransform, local, world);
            for (var j = 0; j < world.Length; j++)
            {
                Assert.Equal(imported.JointNames[j], pose.Rig!.BoneNames[j]);
                Near(world[j], pose.World[j]);
                Near(world[j].Translation, pose.Head(j));
            }

            // Every exported vertex skinned is where the pose puts its source vertex.
            var skin = new Matrix4x4[world.Length];
            for (var j = 0; j < skin.Length; j++) skin[j] = imported.InverseBindMatrices[j] * world[j];
            foreach (var vertex in imported.Vertices)
            {
                var source = mesh.Vertices.FindIndex(p => p == vertex.Position);
                Assert.True(source >= 0);
                Near(SkinnedMesh.SkinPosition(vertex, skin), pose.Positions[source]);
            }
        }
    }

    [Fact]
    public void RestGivesTheSourceBackExactly()
    {
        var (mesh, pose, _) = Posed();
        pose.Choose(pose.FindClip("lift"), play: false);
        pose.SetFrame(5);
        pose.Evaluate();
        Assert.True(pose.Posed);
        Assert.NotEqual(mesh.Vertices[4], pose.Positions[4]);

        pose.Rest();
        pose.Evaluate();
        Assert.False(pose.Posed);
        Assert.False(pose.Playing);
        for (var v = 0; v < mesh.Vertices.Count; v++) Assert.Equal(mesh.Vertices[v], pose.Positions[v]);
        for (var j = 0; j < pose.Rig!.JointCount; j++) Assert.Equal(pose.Rig.RestModel[j], pose.World[j]);
        // The clip stays chosen: Space plays it again from where it was.
        Assert.Equal("lift", pose.Clip!.Name);
        Assert.Equal(5f, pose.Frame, 4);
    }

    [Fact]
    public void AHoldShowsRestAndKeepsTheClipItsFrameAndItsPlayback()
    {
        var (mesh, pose, _) = Posed();
        pose.LoopFor = _ => true;
        pose.Choose(pose.FindClip("lift"), play: true);
        pose.Advance(0.25f);
        Assert.Equal(2.5f, pose.Frame, 4);

        // A mode that edits at rest: rest shows, the clock stops, the clip is kept.
        Assert.True(pose.Hold(true));
        Assert.False(pose.Hold(true));
        Assert.True(pose.Shown);
        Assert.False(pose.Posed);
        Assert.False(pose.Playing);
        Assert.True(pose.WasPlaying);
        Assert.False(pose.Advance(0.5f));
        pose.Evaluate();
        for (var v = 0; v < mesh.Vertices.Count; v++) Assert.Equal(mesh.Vertices[v], pose.Positions[v]);
        for (var j = 0; j < pose.Rig!.JointCount; j++) Assert.Equal(pose.Rig.RestModel[j], pose.World[j]);

        // The hold ends: the clip again at its frame, playing again.
        var revision = pose.Revision;
        Assert.True(pose.Hold(false));
        Assert.NotEqual(revision, pose.Revision);
        Assert.True(pose.Posed);
        Assert.True(pose.Playing);
        Assert.Equal("lift", pose.Clip!.Name);
        Assert.Equal(2.5f, pose.Frame, 4);
        pose.Evaluate();
        Assert.NotEqual(mesh.Vertices[4], pose.Positions[4]);

        // Paused while held: paused after. A clip chosen while held shows after, not before.
        pose.Hold(true);
        pose.Pause();
        pose.Choose(pose.FindClip("wave"), play: false);
        pose.SetFrame(3);
        Assert.False(pose.Posed);
        pose.Hold(false);
        Assert.True(pose.Posed);
        Assert.False(pose.Playing);
        Assert.Equal("wave", pose.Clip!.Name);
        Assert.Equal(3f, pose.Frame, 4);

        // Rest (the person's) ends the clip shown, held or not.
        pose.Hold(true);
        pose.Rest();
        pose.Hold(false);
        Assert.False(pose.Shown);
        Assert.False(pose.Posed);
    }

    [Fact]
    public void ClipListIsTheAnimFiles()
    {
        var (mesh, pose, _) = Posed(rate: 10);
        Assert.Equal(mesh.Clips.Select(c => c.Name), pose.Clips.Select(c => c.Name));
        var baked = RigImporter.BakeClips(mesh, pose.Rig!, 10, []);
        foreach (var clip in pose.Clips)
        {
            var anim = AnimFile.Load(mesh.ClipPath(mesh.Clips.Single(c => c.Name == clip.Name)));
            Assert.Equal(anim.Fps, clip.Fps);
            Assert.Equal(anim.EndFrame, clip.EndFrame);
            Assert.Equal(anim.Markers.Select(m => (m.Name, m.Frame)), clip.Markers.Select(m => (m.Name, m.Frame)));
            Assert.False(clip.IsBaked);
            var exported = baked.Single(c => c.Name == clip.Name);
            Assert.Equal(exported.FrameCount, clip.Baked.FrameCount);
            Assert.Equal(exported.Samples, clip.Baked.Samples);
        }
        Assert.Equal(1f, pose.Clips[0].Duration);
        Assert.Equal(new[] { "start", "contact" }, pose.Clips[0].Markers.Select(m => m.Name));

        // A clip file changed on disk: read again (and nothing when nothing changed).
        Assert.False(pose.RefreshIfChanged());
        var wave = mesh.ClipPath(mesh.Clips[1]);
        File.WriteAllText(wave, File.ReadAllText(wave).Replace("end=12", "end=18"));
        File.SetLastWriteTimeUtc(wave, DateTime.UtcNow.AddSeconds(5));
        Assert.True(pose.RefreshIfChanged());
        Assert.Equal(18f, pose.Clips[1].EndFrame);
    }

    [Fact]
    public void PlaybackLoopsOrStopsAtTheEnd()
    {
        var (_, pose, _) = Posed();
        var lift = pose.FindClip("lift");
        // The clip's loop flag decides (the file doesn't say: plays once; LoopFor: as edited).
        Assert.False(pose.Loops(pose.Clips[lift]));
        var loops = (bool?)true;
        pose.LoopFor = _ => loops;
        pose.Choose(lift, play: true);
        Assert.True(pose.Loop);
        Assert.True(pose.Advance(0.25f));
        Assert.Equal(2.5f, pose.Frame, 4);
        pose.Advance(1f);
        Assert.Equal(2.5f, pose.Frame, 3);
        Assert.True(pose.Playing);
        Assert.Equal("contact", pose.Choose(lift, false) && pose.SetFrame(5.2f) ? pose.MarkerAtFrame() : null);

        loops = null;
        Assert.False(pose.Loop);
        pose.Play();
        pose.Advance(2f);
        Assert.False(pose.Playing);
        Assert.Equal(10f, pose.Frame, 4);
        // Play again at the end of a one-shot: from the start.
        pose.Play();
        Assert.Equal(0f, pose.Frame);

        // Once: this playback plays once on a looping clip.
        loops = true;
        pose.Once = true;
        pose.Choose(lift, play: true);
        pose.Advance(2f);
        Assert.False(pose.Playing);
        Assert.Equal(10f, pose.Frame, 4);
    }

    [Fact]
    public void AWeightEditReskinsOneVertex()
    {
        var (mesh, pose, _) = Posed();
        pose.Choose(pose.FindClip("lift"), play: false);
        pose.SetFrame(10);
        pose.Evaluate();
        var before = pose.Positions[1];
        mesh.Weights[1] = [new MeshWeight("spine", 1f)];
        Assert.True(pose.Rig!.UpdateVertex(mesh, 1));
        var after = pose.Reskin(1);
        Assert.NotEqual(before, after);
        Assert.Equal(pose.Rig.SkinVertex(mesh.Vertices[1], 1, pose.Skin), after);
        Assert.Equal(after, pose.Positions[1]);
    }

    [Fact]
    public void LiveSurfacePathsMatchTheImportersBitForBit()
    {
        // A concave hexagon (an ear-clipping case) and a square.
        var positions = new List<Vector3> { new(0, 0, 0), new(2, 0, 0), new(2, 2, 0), new(1, 0.5f, 0), new(0, 2, 0), new(-0.5f, 1, 0.01f) };
        foreach (var polygon in new[] { new[] { 0, 1, 2, 3, 4, 5 }, new[] { 0, 1, 2, 4 } })
        {
            var expected = MeshImporter.Triangulate(positions, polygon, Vector3.UnitZ);
            var triangles = new (int, int, int)[polygon.Length];
            var count = MeshImporter.Triangulate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), polygon, Vector3.UnitZ,
                triangles, new Vector2[polygon.Length], new int[polygon.Length]);
            Assert.Equal(expected, triangles.Take(count));
        }

        // A fan's normal from corner weights worked out once is the per-fan sum, exactly.
        int[][] faces = [[0, 1, 2], [0, 2, 4], [0, 4, 5], [1, 3, 2]];
        var normals = faces.Select(f => Vector3.Normalize(MeshNormals.Newell(positions, f))).ToArray();
        var starts = new int[faces.Length + 1];
        for (var f = 0; f < faces.Length; f++) starts[f + 1] = starts[f] + faces[f].Length;
        var weights = new Vector3[starts[^1]];
        for (var f = 0; f < faces.Length; f++)
            for (var k = 0; k < faces[f].Length; k++)
                weights[starts[f] + k] = MeshNormals.CornerWeight(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), faces[f], normals[f], k);
        int[] fanFaces = [0, 1, 2];
        int[] fanCorners = [0, 0, 0];
        Assert.Equal(
            MeshNormals.FanNormal(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), faces, normals, fanFaces, fanCorners, Vector3.UnitY),
            MeshNormals.FanNormal(weights, starts, fanFaces, fanCorners, Vector3.UnitY));
    }
}
