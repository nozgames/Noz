using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Rig;
using NoZ;
using Xunit;
using G3 = NoZ.Editor.Graphics3D;

namespace MeshConvert.Tests;

// A clip posed by MeshConvert is the pose the importer bakes (Rig/GameClip.cs): its keys and its
// `edits`, through the importer's own sampler, on MeshConvert's bones. The clip
// is written here: posed from its keys alone it is centimetres off the game's pose, posed as the
// game plays it, it is the importer's pose.
public class GameClipTests
{
    private static string Body => TestProject.Character("guard");

    // Keys on his hips, spine and an arm; edits on a keyed joint, on one without keys and on his hips' place.
    private static string Anim(string header)
    {
        var path = TestPaths.Scratch("edited.anim");
        File.WriteAllText(path, $$"""
            version 1
            anim {{header}}
            bone mixamorig:Hips {
                r 0 12 -8 0
                r 12 20 6 3
                t 0 0 -0.2 0
                t 12 0.05 -0.35 0.1
            }
            bone mixamorig:Spine1 {
                r 0 5 0 0
                r 6 14 -10 4
                r 12 5 0 0
            }
            bone mixamorig:LeftArm {
                r 0 30 10 -20
                r 12 -15 25 10
            }
            edits {
                bone mixamorig:Hips {
                    t 0 0 0.03 0
                    t 12 0 0.08 0
                }
                bone mixamorig:Spine1 {
                    r 0 0 0 0
                    r 6 8 -4 2
                    r 12 0 0 0
                }
                bone mixamorig:LeftForeArm {
                    r 0 0 20 0
                    r 7 10 35 -5
                }
            }

            """);
        return path;
    }

    // The importer's model-space joint heads at a clip frame.
    private static Vector3[] ImporterHeads(G3.Rig rig, G3.AnimFile anim, float frame)
    {
        var local = new JointPose[rig.JointCount];
        var model = new JointPose[rig.JointCount];
        new G3.AnimSampler(rig, anim).Evaluate(frame, anim.Edits, local);
        G3.AnimSampler.ModelPoses(rig.Parents, local, model);
        return [.. model.Select(m => m.Translation)];
    }

    [Theory]
    [InlineData("fps=30 end=12")]
    [InlineData("fps=60 end=12 loop=#true")]
    public void MeshConvertPosesAClipAsTheImporterBakesIt(string header)
    {
        var clip = Anim(header);
        var diagnostics = new List<G3.MeshDiagnostic>();
        var rig = G3.RigImporter.BuildRig(G3.MeshFile.Load(Body), diagnostics);
        var anim = G3.AnimFile.Load(clip);
        Assert.False(anim.Edits.IsEmpty);
        var bones = RigMath.ReadBones(Body);
        var game = new GameClip(bones, clip);
        var keysOnly = new GameClip(bones, clip, keysOnly: true);
        var world = new Matrix4x4[bones.Count];
        var keyWorld = new Matrix4x4[bones.Count];
        double worst = 0, editsMoved = 0;
        for (var f = 0; f <= (int)anim.EndFrame; f++)
        {
            var heads = ImporterHeads(rig, anim, f);
            game.World(f, world);
            keysOnly.World(f, keyWorld);
            for (var j = 0; j < bones.Count; j++)
            {
                var at = rig.FindJoint(bones[j].Name);
                Assert.True(at >= 0, bones[j].Name);
                worst = Math.Max(worst, (world[j].Translation - heads[at]).Length());
                editsMoved = Math.Max(editsMoved, (keyWorld[j].Translation - heads[at]).Length());
            }
        }
        Assert.True(worst < 1e-4, $"{header}: MeshConvert's pose is {worst * 1000:0.###} mm off the importer's");
        Assert.True(editsMoved > 0.01, $"{header}: its edits move a joint only {editsMoved * 1000:0.#} mm (the test needs a clip whose edits matter)");
    }

    // ClipPlayback (what clip check, render --clip, measure --clip and the doctor pose) plays the
    // edits too.
    [Fact]
    public void ClipPlaybackPlaysTheEdits()
    {
        var rigged = Rigged.Load(Body);
        var clip = Anim("fps=30 end=12");
        var play = ClipPlayback.Load(rigged, ClipPlayback.Resolve(Body, clip));
        var diagnostics = new List<G3.MeshDiagnostic>();
        var rig = G3.RigImporter.BuildRig(G3.MeshFile.Load(Body), diagnostics);
        var anim = G3.AnimFile.Load(clip);
        var heads = ImporterHeads(rig, anim, 7);
        for (var j = 0; j < rigged.Bones.Count; j++)
            Assert.True((play.World[7][j].Translation - heads[rig.FindJoint(rigged.Bones[j].Name)]).Length() < 1e-4, rigged.Bones[j].Name);
    }
}
