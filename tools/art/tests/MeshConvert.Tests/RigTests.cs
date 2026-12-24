//
//  The rigged path (Rig/): a skinned GLB with an animation becomes a rigged .mesh and .anim clips
//  the editor imports without a diagnostic, whose skinned vertices follow the GLB's own skinning
//  at every key; a clip file retargets onto that character by joint name.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using NoZ;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class RigTests
{
    // A small figure 1.8 m tall, facing +Z, the left thigh at +X, centred, feet at 0: the
    // character placement leaves it as it is (scale 1, no turn). Its spine is turned 20 degrees
    // about Z at rest (bone axes that are not the world's). axes: every joint's frame turned by
    // this too (another exporter's bone orientation), the figure and its motion unchanged.
    // armature: a scale 0.01 node above the joints (an FBX-made glTF), translations in cm.
    private static TestGlb Figure(Quaternion? axes = null, bool armature = false, bool withMesh = true)
    {
        var q = axes ?? Quaternion.Identity;
        var glb = new TestGlb();
        var spineRest = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 20 * MathF.PI / 180);
        // World frames (rotation) and positions at rest.
        var names = new[] { "mixamorig:Hips", "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:RightUpLeg", "mixamorig:RightLeg", "mixamorig:Spine" };
        var parents = new[] { -1, 0, 1, 0, 3, 0 };
        var heads = new[] { new Vector3(0, 1.0f, 0), new Vector3(0.15f, 0.9f, 0), new Vector3(0.15f, 0.45f, 0), new Vector3(-0.15f, 0.9f, 0), new Vector3(-0.15f, 0.45f, 0), new Vector3(0, 1.2f, 0) };
        var world = new[] { q, q, q, q, q, spineRest * q };
        var unit = armature ? 100f : 1f;
        if (armature) glb.Armature = Matrix4x4.CreateScale(0.01f);
        for (var j = 0; j < names.Length; j++)
        {
            var p = parents[j];
            var local = p < 0 ? world[j] : Quaternion.Inverse(world[p]) * world[j];
            var offset = p < 0 ? heads[j] : Vector3.Transform(heads[j] - heads[p], Quaternion.Inverse(world[p]));
            glb.Joints.Add(new TestGlb.Joint { Name = names[j], Parent = p, Translation = offset * unit, Rotation = local });
        }
        if (withMesh)
        {
            glb.AddBox(new Vector3(0.15f, 0.225f, 0), new Vector3(0.08f, 0.225f, 0.08f), joint: 2);
            glb.AddBox(new Vector3(-0.15f, 0.225f, 0), new Vector3(0.08f, 0.225f, 0.08f), joint: 4);
            glb.AddBox(new Vector3(0.15f, 0.675f, 0), new Vector3(0.08f, 0.225f, 0.08f), joint: 1, joint2: 0, split: 0.8f);
            glb.AddBox(new Vector3(-0.15f, 0.675f, 0), new Vector3(0.08f, 0.225f, 0.08f), joint: 3, joint2: 0, split: 0.8f);
            glb.AddBox(new Vector3(0, 1.35f, 0), new Vector3(0.23f, 0.45f, 0.12f), joint: 5, joint2: 0, split: 1.05f);
        }

        // The walk: the spine bends forward and back, the left thigh swings, the hips move
        // forward 0.4 m and dip. Each key a world turn of the joint, so `axes` doesn't change it.
        var times = new[] { 0f, 0.5f, 1f };
        Quaternion Bend(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
        var spine = new[] { 0f, 30f, 0f }.Select(d => Quaternion.Inverse(world[0]) * Bend(Vector3.UnitX, d) * world[5]).ToArray();
        var thigh = new[] { 0f, -40f, 10f }.Select(d => Quaternion.Inverse(world[0]) * Bend(Vector3.UnitX, d) * world[1]).ToArray();
        var hips = new[] { new Vector3(0, 1, 0), new Vector3(0, 0.95f, 0.2f), new Vector3(0, 1, 0.4f) };
        glb.Animations.Add(("Armature|Walk Cycle", [
            new TestGlb.Channel { Joint = 5, Path = "rotation", Times = times, Values = spine.SelectMany(r => new[] { r.X, r.Y, r.Z, r.W }).ToArray() },
            new TestGlb.Channel { Joint = 1, Path = "rotation", Times = times, Values = thigh.SelectMany(r => new[] { r.X, r.Y, r.Z, r.W }).ToArray() },
            new TestGlb.Channel { Joint = 0, Path = "translation", Times = times, Values = hips.SelectMany(h => new[] { h.X * unit, h.Y * unit, h.Z * unit }).ToArray() },
        ]));
        return glb;
    }

    // Every joint's world at `time` (a key time: the key's values).
    private static Matrix4x4[] Worlds(TestGlb glb, float time)
    {
        var posed = new TestGlb { Armature = glb.Armature };
        foreach (var j in glb.Joints) posed.Joints.Add(new TestGlb.Joint { Name = j.Name, Parent = j.Parent, Translation = j.Translation, Rotation = j.Rotation, Scale = j.Scale });
        foreach (var c in glb.Animations[0].Channels)
        {
            var k = Array.IndexOf(c.Times, time);
            if (c.Path == "rotation") posed.Joints[c.Joint].Rotation = new Quaternion(c.Values[k * 4], c.Values[k * 4 + 1], c.Values[k * 4 + 2], c.Values[k * 4 + 3]);
            else posed.Joints[c.Joint].Translation = new Vector3(c.Values[k * 3], c.Values[k * 3 + 1], c.Values[k * 3 + 2]);
        }
        return Enumerable.Range(0, glb.Joints.Count).Select(posed.JointWorld).ToArray();
    }

    private static (string Mesh, JsonObject Result) Convert(TestGlb glb, string name = "figure", bool clips = true)
    {
        var path = glb.Save(name + ".glb");
        var o = new ConvertOptions
        {
            Glb = path, Out = Path.Combine(Path.GetDirectoryName(path)!, name + ".mesh"), Name = name, Kind = "character", Height = 1.8,
            Rows = TestPaths.Rows, Palette = TestPaths.Palette, Clips = clips,
        };
        return (o.Out, Converter.Run(o));
    }

    private static ImportedSkinnedMesh Import(string mesh)
    {
        var diagnostics = new List<MeshDiagnostic>();
        var imported = RigImporter.Import(MeshFile.Load(mesh), MeshPalette.Load(TestPaths.Palette), "figure", 24, diagnostics);
        Assert.Empty(diagnostics);
        return imported;
    }

    // The imported mesh's vertices skinned at a baked frame of clip `clip`, against the GLB's own
    // skinning at `time`: the largest distance (metres).
    private static float SkinError(TestGlb glb, ImportedSkinnedMesh imported, int clip, float time, float? clipTime = null)
    {
        var rest = Enumerable.Range(0, glb.Joints.Count).Select(glb.JointWorld).ToArray();
        var now = Worlds(glb, time);
        var c = imported.Clips[clip];
        var frame = (int)MathF.Round((clipTime ?? time) * c.SampleRate);
        var local = c.Samples.AsSpan(frame * c.JointCount, c.JointCount);
        var model = new JointPose[c.JointCount];
        AnimSampler.ModelPoses(imported.Parents, local, model);
        var worst = 0f;
        foreach (var v in imported.Vertices)
        {
            // The GLB vertex at this rest position, skinned by the GLB.
            var i = Enumerable.Range(0, glb.Positions.Count).MinBy(k => (glb.Positions[k] - v.Position).LengthSquared());
            Assert.True((glb.Positions[i] - v.Position).Length() < 2e-4f);
            var (j0, j1, _, _) = glb.VertexJoints[i];
            var w = glb.VertexWeights[i];
            Vector3 Skin(int j) { Matrix4x4.Invert(rest[j], out var ibm); return Vector3.Transform(glb.Positions[i], ibm * now[j]); }
            var expected = Skin(j0) * w.X + (w.Y > 0 ? Skin(j1) * w.Y : Vector3.Zero);

            var actual = Vector3.Zero;
            var joints = new[] { v.Joint0, v.Joint1, v.Joint2, v.Joint3 };
            var weights = new[] { v.Weights.X, v.Weights.Y, v.Weights.Z, v.Weights.W };
            for (var k = 0; k < 4; k++)
                if (weights[k] > 0)
                    actual += Vector3.Transform(v.Position, imported.InverseBindMatrices[joints[k]] * model[joints[k]].ToMatrix()) * weights[k];
            worst = MathF.Max(worst, (expected - actual).Length());
        }
        return worst;
    }

    [Fact]
    public void RiggedGlbBecomesARiggedMeshTheEditorImports()
    {
        var glb = Figure();
        var (mesh, result) = Convert(glb);
        var text = File.ReadAllText(mesh);
        Assert.Equal(text, MeshFile.Parse(text, mesh).Write());
        Assert.Equal(Character.Meta, File.ReadAllText(mesh + ".meta"));
        Assert.Equal(6, (int)result["rig"]!["bones"]!);
        Assert.Contains("clip walk_cycle \"figure/walk_cycle.anim\"", text);
        Assert.Contains("bone mixamorig:Spine parent=mixamorig:Hips { head 0 1.2 0; rot 0 0 20; length 0.1803 }", text);
        var anim = File.ReadAllText(Path.Combine(Path.GetDirectoryName(mesh)!, "figure", "walk_cycle.anim"));
        Assert.Equal(anim, AnimFile.Parse(anim, "walk_cycle.anim").Write());
        Assert.StartsWith("version 1\nanim fps=24 end=24\n", anim);

        var imported = Import(mesh);
        Assert.Equal(6, imported.JointNames.Length);
        Assert.Single(imported.Clips);
        foreach (var t in new[] { 0f, 0.5f, 1f })
            Assert.True(SkinError(glb, imported, 0, t) < 1e-3f, $"skin off at {t} s");
        // The check sees motion: the pose at 0.5 s is far from the one at 0.
        Assert.True(SkinError(glb, imported, 0, 0.5f, clipTime: 0) > 0.1f);
    }

    [Fact]
    public void ArmatureScaleAndBoneAxesDontChangeTheResult()
    {
        var (plain, _) = Convert(Figure(), "plain");
        var axes = Quaternion.CreateFromYawPitchRoll(0.3f, -0.7f, 1.1f);
        var odd = Figure(axes, armature: true);
        var (mesh, _) = Convert(odd, "odd");
        var imported = Import(mesh);
        foreach (var t in new[] { 0f, 0.5f, 1f })
            Assert.True(SkinError(odd, imported, 0, t) < 1e-3f, $"skin off at {t} s");
        // The same heads; the bone frames are the GLB's.
        var a = RigMath.ReadBones(plain);
        var b = RigMath.ReadBones(mesh);
        for (var j = 0; j < a.Count; j++) Assert.True((a[j].Head - b[j].Head).Length() < 1e-4f, a[j].Name);
        Assert.NotEqual(a[1].Rot, b[1].Rot);
    }

    [Fact]
    public void StripPrefixAndWeights()
    {
        var path = Figure().Save("strip.glb");
        var o = new ConvertOptions
        {
            Glb = path, Out = Path.ChangeExtension(path, ".mesh"), Name = "strip", Kind = "character", Height = 1.8,
            Rows = TestPaths.Rows, Palette = TestPaths.Palette, StripPrefix = true, Clips = false,
        };
        var result = Converter.Run(o);
        var text = File.ReadAllText(o.Out);
        Assert.DoesNotContain("mixamorig", text);
        Assert.DoesNotContain("clips", text);
        Assert.Contains("bone LeftUpLeg parent=Hips", text);
        // The blended thigh tops: two weights of 0.5.
        Assert.Contains("{ w Hips 0.5; w LeftUpLeg 0.5 }", text);
        Assert.Equal(0, (int)result["rig"]!["weights"]!["unweighted"]!);
    }

    [Fact]
    public void ClipFileRetargetsByJointName()
    {
        // The character from the plain figure, without its own clip; the clip from a skeleton-only
        // GLB whose joints have other axes and sit under a cm armature.
        var glb = Figure();
        var (mesh, _) = Convert(glb, "target", clips: false);
        var clip = Figure(Quaternion.CreateFromYawPitchRoll(-0.4f, 0.9f, 0.2f), armature: true, withMesh: false).Save("walk.glb");
        var before = File.ReadAllText(mesh);
        var report = ClipImport.Run(clip, mesh, null, 24, inPlace: false, close: false, loop: true);
        Assert.Equal(6, (int)report["matched"]!);
        Assert.Equal(1.0, (double)report["unit"]!, 3);
        var after = File.ReadAllText(mesh);
        Assert.Equal(before.Replace("vertices {", "clips {\n    clip walk \"target/walk.anim\"\n}\nvertices {"), after);
        Assert.Equal(after, MeshFile.Parse(after, mesh).Write());
        var anim = File.ReadAllText(Path.Combine(Path.GetDirectoryName(mesh)!, "target", "walk.anim"));
        Assert.StartsWith("version 1\nanim fps=24 end=24 loop=#true\n", anim);

        var imported = Import(mesh);
        foreach (var t in new[] { 0f, 0.5f, 1f })
            Assert.True(SkinError(glb, imported, 0, t) < 1e-3f, $"skin off at {t} s");

        // Again under the same name: the clip line stays one, the file is rewritten, its loop
        // flag kept; --in-place: the hips' 0.4 m over 1 s is root_speed.
        report = ClipImport.Run(clip, mesh, "walk", 24, inPlace: true, close: false, loop: null);
        Assert.Equal(0.4, (double)report["root_speed"]!, 3);
        Assert.Equal(true, (bool?)report["loop"]);
        Assert.Single(File.ReadAllLines(mesh), l => l.Contains("clip walk"));
        var root = RigMath.ReadAnim(Path.Combine(Path.GetDirectoryName(mesh)!, "target", "walk.anim")).Bones["mixamorig:Hips"];
        Assert.All(root.T, k => Assert.True(MathF.Abs(k.V.Z) < 0.06f));
    }

    [Fact]
    public void ExistingEditsAreKept()
    {
        var (mesh, _) = Convert(Figure(), "edits", clips: false);
        var clip = Figure(withMesh: false).Save("walk.glb");
        ClipImport.Run(clip, mesh, "walk", 24, false, false, null);
        var anim = Path.Combine(Path.GetDirectoryName(mesh)!, "edits", "walk.anim");
        const string edits = "edits {\n    bone mixamorig:Spine {\n        r 0 0 0 5\n    }\n}\n";
        File.AppendAllText(anim, edits);
        ClipImport.Run(clip, mesh, "walk", 24, false, false, null);
        Assert.EndsWith(edits, File.ReadAllText(anim));
    }

    [Fact]
    public void SetClipEditsOnlyTheClipsSection()
    {
        const string text = "version 2\npalette palette\nbones {\n    bone a { head 0 0 0 }\n}\nclips {\n    clip idle \"x/idle.anim\"\n    clip \"two words\" \"x/two.anim\"\n}\nvertices {\n}\n";
        var replaced = RigMath.SetClip(text, "idle", "x/idle2.anim");
        Assert.Equal(text.Replace("x/idle.anim", "x/idle2.anim"), replaced);
        var added = RigMath.SetClip(text, "walk", "x/walk.anim");
        Assert.Contains("    clip \"two words\" \"x/two.anim\"\n    clip walk \"x/walk.anim\"\n}\n", added);
        Assert.Equal(text.Replace("x/two.anim", "x/2.anim"), RigMath.SetClip(text, "two words", "x/2.anim"));
    }
}
