//
//  The auto-rig (AutoRig/) on its known case, the generated biped: the joints land where the
//  figure was built, the bones carry the names the game looks up, the weights are normalised,
//  capped and mirror-symmetric, the polygons are the ones that went in, a run repeats to the byte
//  and a locked joint survives a refit. Then the clip rule on that character: a source standing
//  in a T-pose, with other joint names, keeps every bone direction on the A-posed character, its
//  planted feet stay planted, and an .anim source keeps its frames, markers and loop flag.
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Joints;
using MeshConvert.Rig;
using Xunit;

namespace MeshConvert.Tests;

public sealed class BipedFixture
{
    public readonly Biped Biped = BipedGen.Make();
    public readonly string Static, Mesh;
    public readonly RigResult Result;
    public readonly Rigged Rig;
    public readonly string RiggedText;

    public BipedFixture()
    {
        Static = TestPaths.Scratch("biped_static.mesh");
        Mesh = Path.Combine(Path.GetDirectoryName(Static)!, "biped.mesh");
        File.WriteAllText(Static, Biped.MeshText());
        Result = AutoRigger.Run(new RigOptions { In = Static, Out = Mesh });
        RiggedText = File.ReadAllText(Mesh);
        Rig = Rigged.Load(Mesh);
    }

    // The fixture's character on its own, for a test that writes clips into it.
    public string Copy(string name)
    {
        var mesh = TestPaths.Scratch(name + ".mesh");
        File.WriteAllText(mesh, RiggedText);
        File.Copy(AutoRigger.RecipePathFor(Mesh), AutoRigger.RecipePathFor(mesh));
        File.Copy(Mesh + ".meta", mesh + ".meta");
        return mesh;
    }
}

public class AutoRigTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    private static string Section(string text, string name)
    {
        var start = text.IndexOf("\n" + name, StringComparison.Ordinal) + 1;
        return text[start..(text.IndexOf("\n}", start, StringComparison.Ordinal) + 2)];
    }

    [Fact]
    public void TheGeneratedBipedIsOneClosedSymmetricSurfaceOfQuads()
    {
        var b = biped.Biped;
        Assert.All(b.Faces, f => Assert.Equal(4, f.Length));
        var edges = new Dictionary<(int, int), int>();
        foreach (var f in b.Faces)
            for (var k = 0; k < 4; k++)
            {
                var key = (Math.Min(f[k], f[(k + 1) % 4]), Math.Max(f[k], f[(k + 1) % 4]));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        Assert.All(edges.Values, n => Assert.Equal(2, n));
        Assert.Equal(0f, b.Vertices.Min(v => v.Y), 4);
        Assert.Equal(1.7f, b.Vertices.Max(v => v.Y), 1);
        // Faces counter-clockwise from outside: the volume they enclose is positive.
        double volume = 0;
        foreach (var f in b.Faces)
            for (var k = 1; k < 3; k++)
                volume += Vector3.Dot(b.Vertices[f[0]], Vector3.Cross(b.Vertices[f[k]], b.Vertices[f[k + 1]])) / 6;
        Assert.InRange(volume, 0.03, 0.12);
        Assert.NotNull(biped.Rig.Mesh.Mirror(0, biped.Rig.Mesh.MirrorTolerance));
    }

    [Fact]
    public void JointsLandWhereTheFigureWasBuilt()
    {
        var rig = biped.Rig;
        var height = rig.Mesh.H;
        foreach (var (name, built) in biped.Biped.Joints)
        {
            var off = (rig.Head[rig.Need(name)] - built).Length() / height;
            // The shoulder joint among them: it is set in the shoulder's cap, where this figure's
            // arm capsule starts (0.6 % off; the rule it replaced sat 3.8 % down the arm).
            Assert.True(off <= 0.02f, $"{name} is {off * 100:0.0} % of the height from where the figure was built (allowed 2.0 %)");
        }
        // The middle joints on the middle plane, the pairs mirror images.
        foreach (var name in new[] { "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head" }) Assert.Equal(0f, rig.Head[rig.Need(name)].X, 4);
        foreach (var name in new[] { "Shoulder", "Arm", "ForeArm", "Hand", "UpLeg", "Leg", "Foot", "ToeBase" })
        {
            Vector3 left = rig.Head[rig.Need("Left" + name)], right = rig.Head[rig.Need("Right" + name)];
            Assert.True((left - new Vector3(-right.X, right.Y, right.Z)).Length() < 1e-4f, $"{name}: left {left}, right {right}");
        }
        // Up the body in order.
        var chain = new[] { "LeftToeBase", "LeftFoot", "LeftLeg", "LeftUpLeg", "Spine", "Spine1", "Spine2", "Neck", "Head", "HeadTop_End" }.Select(n => rig.Head[rig.Need(n)].Y).ToArray();
        for (var k = 1; k < chain.Length; k++) Assert.True(chain[k] > chain[k - 1]);
    }

    [Fact]
    public void TheShoulderJointSitsInTheCapNotAtTheArmpit()
    {
        var rig = biped.Rig;
        Assert.Equal("shoulder-cap", rig.Recipe!.Joints.Find(j => j.Name == "LeftArm")!.By);
        var rows = ShoulderProbe.Run(rig);
        Assert.Equal(2, rows.Count);
        foreach (var row in rows)
        {
            Assert.True(row.Shape.Found, $"{row.Side}: the shoulder's shape was not read");
            // Between the armpit and the shoulder's top, the arm's radius under the surface, mid depth.
            Assert.InRange(row.Rise, RigFit.ShoulderRise - 0.03f, RigFit.ShoulderRise + 0.03f);
            Assert.InRange(row.Over / row.Shape.Radius, 0.9f, 1.1f);
            Assert.InRange(MathF.Abs(row.Front - row.Back) / row.Shape.Radius, 0f, 0.1f);
            Assert.InRange(row.Up / row.Shape.Radius, 0.7f, 1.6f);
        }
        // The joint this figure was built on reads as in the cap too; one put where the arm leaves
        // the torso, a radius down the arm (the old rule), reads as low.
        var built = biped.Biped.Joints["LeftArm"];
        var scan = new BodyScan(rig.Mesh);
        var shape = rows[0].Shape;
        Assert.InRange((built.Y - shape.Pit.Y) / (shape.Top - shape.Pit.Y), 0.45f, 0.7f);
        var low = shape.Start - shape.Down * (shape.Station - shape.Radius);
        Assert.True((low.Y - shape.Pit.Y) / (shape.Top - shape.Pit.Y) < 0.25f, "the armpit rule's point should read as low in the shoulder");
        Assert.True(scan.H > 0);
    }

    [Fact]
    public void BonesCarryTheNamesTheGameLooksUp()
    {
        var rig = biped.Rig;
        Assert.Single(rig.Bones, b => b.ParentIndex < 0);
        Assert.Equal("mixamorig:Hips", rig.Bones.Single(b => b.ParentIndex < 0).Name);
        Assert.All(rig.Bones, b => Assert.StartsWith("mixamorig:", b.Name));
        foreach (var name in new[] { "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head", "HeadTop_End" }) rig.Need(name);
        foreach (var side in new[] { "Left", "Right" })
            foreach (var name in new[] { "Shoulder", "Arm", "ForeArm", "Hand", "UpLeg", "Leg", "Foot", "ToeBase", "Toe_End", "HandThumb1", "HandIndex1", "HandMiddle1", "HandPinky1" })
                rig.Need(side + name);
        Assert.Equal("pass", RigCheck.Run(rig).Single(r => r.Name == "names").Status);
        // How a mesh rigged here is known: its recipe beside it and the mark in its .meta.
        Assert.True(File.Exists(AutoRigger.RecipePathFor(biped.Mesh)));
        Assert.Equal("human", AutoRigger.MarkedTemplate(biped.Mesh));
        Assert.Contains("[rig]\ntemplate = human\n", File.ReadAllText(biped.Mesh + ".meta").Replace("\r\n", "\n"));
    }

    [Fact]
    public void WeightsAreNormalisedCappedAndMirrorSymmetric()
    {
        var rig = biped.Rig;
        Assert.All(rig.W, w =>
        {
            Assert.InRange(w.Length, 1, 4);
            Assert.Equal(1f, w.Sum(x => x.W), 2);
        });
        var mirror = rig.Mesh.Mirror(0, rig.Mesh.MirrorTolerance)!;
        string Other(string name) => name.StartsWith("Left", StringComparison.Ordinal) ? "Right" + name[4..] : name.StartsWith("Right", StringComparison.Ordinal) ? "Left" + name[5..] : name;
        for (var v = 0; v < rig.W.Length; v++)
        {
            var twin = rig.W[mirror[v]].ToDictionary(w => rig.Short[w.Bone], w => w.W);
            foreach (var (bone, w) in rig.W[v])
                Assert.True(MathF.Abs(twin.GetValueOrDefault(Other(rig.Short[bone])) - w) < 2e-3f, $"vertex {v}: {rig.Short[bone]} {w}, its twin's {twin.GetValueOrDefault(Other(rig.Short[bone]))}");
        }
        // Each limb's middle is its own bone's.
        foreach (var (bone, child) in new[] { ("LeftForeArm", "LeftHand"), ("LeftLeg", "LeftFoot"), ("RightUpLeg", "RightLeg"), ("RightArm", "RightForeArm") })
        {
            var middle = (rig.Head[rig.Need(bone)] + rig.Head[rig.Need(child)]) * 0.5f;
            var nearest = rig.Mesh.Nearest(middle);
            Assert.Equal(bone, rig.Short[rig.Dominant(nearest)]);
            Assert.True(rig.W[nearest][0].W > 0.8f);
        }
    }

    [Fact]
    public void ThePolygonsThatWentInComeOutAndARunRepeatsToTheByte()
    {
        var before = File.ReadAllText(biped.Static);
        Assert.Equal(Section(before, "faces"), Section(biped.RiggedText, "faces"));
        Assert.Equal(biped.Biped.Faces.Count, biped.Rig.File.Faces.Count);
        Assert.All(biped.Rig.File.Faces, f => Assert.Equal(4, f.Length));
        for (var v = 0; v < biped.Biped.Vertices.Count; v += 97)
            Assert.True((biped.Rig.File.Vertices[v] - biped.Biped.Vertices[v]).Length() < 1e-4f);

        // Again, from the rigged file and its recipe: nothing moves.
        var mesh = biped.Copy("again");
        var recipe = File.ReadAllText(AutoRigger.RecipePathFor(mesh));
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh });
        Assert.Equal(biped.RiggedText, File.ReadAllText(mesh));
        Assert.Equal(recipe, File.ReadAllText(AutoRigger.RecipePathFor(mesh)));
    }

    [Fact]
    public void ACornersNameStaysWhenItIsRiggedAgain()
    {
        var mesh = biped.Copy("named");
        var file = NoZ.Editor.Graphics3D.MeshFile.Load(mesh);
        File.WriteAllText(mesh, file.WithNames(new Dictionary<int, string> { [3] = "crown", [40] = "jaw.L" }).Write());
        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh, Refit = true });
        var after = NoZ.Editor.Graphics3D.MeshFile.Load(mesh);
        Assert.Equal(("crown", "jaw.L"), (after.NameOf(3), after.NameOf(40)));
        Assert.Equal(2, after.VertexNames.Count(n => n.Length > 0));
        Assert.Equal(file.Vertices[40], after.Vertices[40]);
    }

    [Fact]
    public void ALockedJointSurvivesARefit()
    {
        var mesh = biped.Copy("locked");
        var path = AutoRigger.RecipePathFor(mesh);
        var recipe = Recipe.Read(path);
        var moved = recipe.Find("LeftLeg")!.P + new Vector3(0, 0.03f, 0.01f);
        recipe.Set("LeftLeg", moved, "set", locked: true);
        var ankle = recipe.Find("LeftFoot")!.P;
        recipe.Set("LeftFoot", ankle + new Vector3(0, 0.05f, 0), "set");
        File.WriteAllText(path, recipe.Write());

        AutoRigger.Run(new RigOptions { In = mesh, Out = mesh, Refit = true });
        var rig = Rigged.Load(mesh);
        Assert.True((rig.Head[rig.Need("LeftLeg")] - moved).Length() < 1e-4f);                 // locked: kept
        Assert.True((rig.Head[rig.Need("LeftFoot")] - ankle).Length() < 1e-4f);                // not locked: fitted again
        Assert.True(Recipe.Read(path).Find("LeftLeg")!.Locked);
    }

    // ---- the clip rule ----

    // A source of another make: 1.8 m, standing in a T-pose, Unreal-style joint names, every rest
    // frame the world's. It squats on planted feet (the knees solved, so its own feet do not
    // move), twists its spine, nods, and swings and bends its arms: 13 frames at 24 fps, looping,
    // with markers. Returns the .anim; its .mesh (bones only) is beside it as the clip's folder says.
    // step: on bent knees, the left foot goes 0.3 m ahead instead, 1.5 cm over the ground.
    private static (string Anim, string Mesh) Source(bool step = false)
    {
        var names = new[]
        {
            "pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head", "head_end",
            "clavicle_l", "upperarm_l", "lowerarm_l", "hand_l", "clavicle_r", "upperarm_r", "lowerarm_r", "hand_r",
            "thigh_l", "calf_l", "foot_l", "ball_l", "thigh_r", "calf_r", "foot_r", "ball_r",
        };
        var parents = new[] { -1, 0, 1, 2, 3, 4, 5, 3, 7, 8, 9, 3, 11, 12, 13, 0, 15, 16, 17, 0, 19, 20, 21 };
        var heads = new Vector3[]
        {
            new(0, 1, 0), new(0, 1.1f, 0), new(0, 1.25f, 0), new(0, 1.4f, 0), new(0, 1.55f, 0), new(0, 1.65f, 0), new(0, 1.85f, 0),
            new(0.03f, 1.5f, 0), new(0.18f, 1.5f, 0), new(0.48f, 1.5f, 0), new(0.76f, 1.5f, 0), new(-0.03f, 1.5f, 0), new(-0.18f, 1.5f, 0), new(-0.48f, 1.5f, 0), new(-0.76f, 1.5f, 0),
            new(0.1f, 0.95f, 0), new(0.1f, 0.5f, 0), new(0.1f, 0.08f, 0), new(0.1f, 0, 0.13f), new(-0.1f, 0.95f, 0), new(-0.1f, 0.5f, 0), new(-0.1f, 0.08f, 0), new(-0.1f, 0, 0.13f),
        };
        var text = new System.Text.StringBuilder("version 1\npalette palette\nbones {\n");
        for (var j = 0; j < names.Length; j++)
            text.Append(FormattableString.Invariant($"    bone {names[j]}{(parents[j] >= 0 ? " parent=" + names[parents[j]] : "")} {{ head {heads[j].X} {heads[j].Y} {heads[j].Z}; rot 0 0 0; length 0.1 }}\n"));
        text.Append("}\nvertices {\n    v 0 1 0 { w pelvis 1 }\n    v 0.1 1 0 { w pelvis 1 }\n    v 0 1.1 0 { w pelvis 1 }\n}\nfaces {\n    f 0 1 2 gradient=stone_grey\n}\n");
        var mesh = TestPaths.Scratch("mannequin.mesh");
        File.WriteAllText(mesh, text.ToString());
        var bones = RigMath.ReadBones(mesh);

        const int frames = 13;
        var poses = new Pose[frames][];
        static Quaternion Turn(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180);
        for (var f = 0; f < frames; f++)
        {
            float t = f / (frames - 1f), bump = MathF.Pow(MathF.Sin(MathF.PI * t), 2), wave = MathF.Sin(2 * MathF.PI * t);
            var local = Enumerable.Repeat(Quaternion.Identity, names.Length).ToArray();
            // The squat: the hips drop, thigh and calf turn so that the ankle stays under the hip joint.
            float drop = step ? 0.1f : 0.14f * bump, thigh = 0.45f, calf = 0.42f;
            static float Angle(float a, float b, float c) => MathF.Acos(Math.Clamp((a * a + b * b - c * c) / (2 * a * b), -1, 1));
            foreach (var side in new[] { 15, 19 })
            {
                var steps = step && side == 15;
                float down = thigh + calf - drop - (steps ? 0.015f * bump : 0), ahead = steps ? 0.3f * t * t * (3 - 2 * t) : 0;
                float reach = MathF.Sqrt(down * down + ahead * ahead), swing = MathF.Atan2(ahead, down);
                float atHip = Angle(thigh, reach, calf) + swing, atAnkle = Angle(calf, reach, thigh) - swing;
                local[side] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -atHip);
                local[side + 1] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, atHip + atAnkle);
                local[side + 2] = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -atAnkle);
            }
            local[2] = Turn(Vector3.UnitY, 20 * wave);
            local[5] = Turn(Vector3.UnitX, 15 * wave);
            local[8] = Turn(Vector3.UnitY, 20 * wave) * Turn(Vector3.UnitZ, -60 * bump);
            local[9] = Turn(Vector3.UnitY, -50 * bump);
            local[12] = Turn(Vector3.UnitZ, 35 * bump) * Turn(Vector3.UnitX, 30 * wave);
            local[13] = Turn(Vector3.UnitY, 70 * bump);
            poses[f] = new Pose[names.Length];
            for (var j = 0; j < names.Length; j++)
                poses[f][j] = new Pose(bones[j].RestLocal.Translation + (j == 0 ? new Vector3(0, -drop, 0) : Vector3.Zero), local[j], Vector3.One);
        }
        var anim = Path.Combine(Path.GetDirectoryName(mesh)!, "mannequin", "squat.anim");
        Directory.CreateDirectory(Path.GetDirectoryName(anim)!);
        RigMath.WriteClip(anim, "squat", bones, Clips.Bases(bones, poses), 24, 1.5, true, lossless: true, markers: [("windup_start", 0), ("contact", 6), ("end", 12)]);
        return (anim, mesh);
    }

    private static float Degrees(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) * 180 / MathF.PI;

    [Fact]
    public void JointNamesOfOtherMakesMeetInOneTable()
    {
        foreach (var (a, b) in new[]
                 {
                     ("mixamorig:Hips", "pelvis"), ("mixamorig:Spine2", "spine_03"), ("mixamorig:LeftShoulder", "clavicle_l"), ("mixamorig:LeftArm", "upperarm_l"),
                     ("mixamorig:RightForeArm", "lowerarm_r"), ("mixamorig:LeftUpLeg", "thigh_l"), ("mixamorig:RightLeg", "calf_r"), ("mixamorig:LeftToeBase", "ball_l"), ("mixamorig:HeadTop_End", "head_end"),
                 })
            Assert.Equal(ClipNames.Canonical(a), ClipNames.Canonical(b));
        Assert.True(ClipNames.Keeps("spine1"));
        Assert.False(ClipNames.Keeps("leftarm"));
    }

    [Fact]
    public void AThighTheSourceRolledOffItsKneeIsRolledBackAndNoJointMoves()
    {
        var bones = biped.Rig.Bones;
        var rig = BodyRig.Find(bones);
        var (thigh, shin) = (rig.Left.Thigh, rig.Left.Shin);
        // Ten frames of a knee that bends 60 degrees, about an axis 40 degrees off the one the thigh has for it.
        Pose[][] Frames() => [.. Enumerable.Range(0, 11).Select(f =>
        {
            var frame = bones.Select(b => Pose.Of(b.RestLocal)).ToArray();
            var along = Vector3.Normalize(bones[shin].Model.Translation - bones[thigh].Model.Translation);
            var hinge = Vector3.Transform(Vector3.Normalize(Vector3.Cross(along, rig.Left.KneeBack)), Quaternion.CreateFromAxisAngle(along, 40f * MathF.PI / 180f));
            var bent = Quaternion.CreateFromAxisAngle(hinge, 60f * MathF.PI / 180f * MathF.Sin(MathF.PI * f / 10f));
            frame[shin] = frame[shin] with { R = Quaternion.Normalize(Quaternion.Inverse(rig.RestTurn[thigh]) * bent * rig.RestTurn[shin]) };
            return frame;
        })];
        var (was, now) = (Frames(), Frames());
        var rolled = Assert.Single(LimbRoll.Mend(rig, now, loop: false));
        Assert.Equal("leg_l", rolled.Name);
        Assert.InRange(rolled.Before, 30f, 40f);
        Assert.InRange(rolled.After, 0f, 1.5f);
        var last = 0f;
        for (var f = 0; f < was.Length; f++)
        {
            var (a, b) = (ClipRule.Worlds(bones, was[f]), ClipRule.Worlds(bones, now[f]));
            for (var j = 0; j < bones.Count; j++)
            {
                Assert.True(Vector3.Distance(a[j].Translation, b[j].Translation) < 0.0005f, $"frame {f}: {bones[j].Name} moved");
                if (j != thigh) Assert.True(MeshConvert.Body.BodyMath.Angle(BodyRig.Turn(a[j]), BodyRig.Turn(b[j])) < 0.2f, $"frame {f}: {bones[j].Name} turned");
            }
            // It comes and goes evenly.
            var by = MeshConvert.Body.BodyMath.Angle(BodyRig.Turn(a[thigh]), BodyRig.Turn(b[thigh]));
            if (f == 5) Assert.InRange(by, 30f, 42f);
            if (f > 0) Assert.InRange(by - last, -12f, 12f);
            last = by;
        }
        // Good legs are left alone.
        Assert.Empty(LimbRoll.Mend(rig, now, loop: false));
    }

    [Theory]
    [InlineData("build")]
    [InlineData("all")]
    public void ATPoseSourceKeepsEveryBoneDirectionOnTheAPosedCharacter(string align)
    {
        var (anim, mesh) = Source();
        var source = ClipSource.FromAnim(anim, mesh);
        var bones = biped.Rig.Bones;
        var run = ClipRule.Run(bones, source.Clip, new ClipRuleOptions { Fps = source.Fps, Frames = source.Frames, Align = align, Feet = "fk" });
        Assert.Equal(13, run.Frames.Length);
        Assert.Equal(23, run.Matched);
        // Legs to legs: standing as the source stands, the character's hips are 0.81 m over its ankles, the source's 0.92 m.
        Assert.InRange(run.Unit, 0.85f, 0.9f);

        var swung = 0;
        for (var f = 0; f < run.Frames.Length; f++)
        {
            var world = ClipRule.Worlds(bones, run.Frames[f]);
            for (var j = 0; j < bones.Count; j++)
            {
                var child = run.AimChild[j];
                if (run.Mode[j] != "aim" || child < 0 || run.Source[j] < 0 || run.Source[child] < 0) continue;
                var own = world[child].Translation - world[j].Translation;
                var theirs = run.SourcePos[f][run.Source[child]] - run.SourcePos[f][run.Source[j]];
                Assert.True(Degrees(own, theirs) < 0.1f, $"frame {f}: {bones[j].Name} stands {Degrees(own, theirs):0.00} deg off the source's {source.Clip.Names[run.Source[j]]}");
                swung++;
            }
        }
        // Arms and legs are swung under either posture; the trunk, collar bones and feet only when everything is aligned.
        foreach (var name in new[] { "LeftArm", "RightForeArm", "LeftUpLeg", "RightLeg" }) Assert.Equal("aim", run.Mode[biped.Rig.Need(name)]);
        Assert.Equal(align == "all" ? "aim" : "keep", run.Mode[biped.Rig.Need("Spine1")]);
        Assert.True(swung >= 13 * 8);

        // Frame 0 is the source's rest: the character stands in a T-pose there, its arms level.
        var rest = ClipRule.Worlds(bones, run.Frames[0]);
        Assert.True(Degrees(rest[biped.Rig.Need("LeftForeArm")].Translation - rest[biped.Rig.Need("LeftArm")].Translation, Vector3.UnitX) < 0.1f);
        Assert.True(Degrees(rest[biped.Rig.Need("RightHand")].Translation - rest[biped.Rig.Need("RightForeArm")].Translation, -Vector3.UnitX) < 0.1f);
    }

    // As whoever writes it does.
    private static (ClipImported Clip, string Path) Put(string anim, string mesh, double fps = 0)
    {
        var clip = ClipPose.Import(new ClipImportOptions { Source = anim, Mesh = mesh, Fps = fps });
        var path = ClipPose.AnimPathFor(mesh, clip.Name);
        RigMath.WriteClip(path, clip.Name, clip.Run.Bones, Clips.Bases(clip.Run.Bones, clip.Run.Frames), clip.Fps, clip.RootSpeed, clip.Loop, markers: clip.Markers);
        return (clip, path);
    }

    [Fact]
    public void AStepLowOverTheGroundIsNotPressedOntoIt()
    {
        var (anim, _) = Source(step: true);
        var mesh = biped.Copy("stepper");
        var (imported, written) = Put(anim, mesh);
        var rig = Rigged.Load(mesh);
        var play = ClipPlayback.Load(rig, written);
        int left = rig.Need("LeftToeBase"), right = rig.Need("RightToeBase");
        Assert.InRange(play.Heads[6][left].Y - play.Heads[0][left].Y, 0.009f, 0.016f);
        Assert.InRange(play.Heads[12][left].Y - play.Heads[0][left].Y, -0.002f, 0.002f);
        Assert.InRange(play.Heads[12][left].Z - play.Heads[0][left].Z, 0.3f * imported.Run.Unit - 0.01f, 0.3f * imported.Run.Unit + 0.01f);
        for (var f = 0; f < play.Frames; f++) Assert.True((play.Heads[f][right] - play.Heads[0][right]).Length() < 0.003f, $"frame {f}: the foot that stands moved");
    }

    [Fact]
    public void AnAnimSourceKeepsItsFramesMarkersAndLoopAndPlantedFeetStayPlanted()
    {
        var (anim, _) = Source();
        var mesh = biped.Copy("squatter");
        var (imported, path) = Put(anim, mesh);

        // Frame for frame: the fps, the last frame, the markers at their frames, the loop flag;
        // root_speed by the legs' ratio.
        var written = RigMath.ReadAnim(path);
        Assert.Equal(24, written.Fps);
        Assert.Equal(12, written.End);
        Assert.Equal(true, written.Loop);
        Assert.Equal(1.5 * imported.Run.Unit, written.RootSpeed, 3);
        Assert.Equal([("windup_start", 0.0), ("contact", 6.0), ("end", 12.0)], ClipSource.ReadMarkers(path));

        // The clip as the game will play it: the source's feet never move, so neither do these;
        // no sole goes under the ground and the hips come down with the source's.
        var rig = Rigged.Load(mesh);
        var play = ClipPlayback.Load(rig, path);
        var ground = rig.Mesh.Min.Y;
        int ball = rig.Need("LeftToeBase"), hips = rig.Need("Hips");
        for (var f = 0; f < play.Frames; f++)
        {
            var slid = play.Heads[f][ball] - play.Heads[0][ball];
            Assert.True(new Vector2(slid.X, slid.Z).Length() < 0.003f, $"frame {f}: the left foot slid {slid.Length() * 100:0.00} cm");
            Assert.True(play.Skin(f).P.Min(p => p.Y) > ground - 0.002f, $"frame {f}: {(ground - play.Skin(f).P.Min(p => p.Y)) * 100:0.00} cm under the ground");
        }
        Assert.InRange(play.Heads[0][hips].Y - play.Heads[6][hips].Y, 0.14f * imported.Run.Unit - 0.01f, 0.14f * imported.Run.Unit + 0.01f);
        Assert.InRange(ClipCheck.Directions(play, imported.Run).Worst, 0f, 3f);

        // At another rate the markers stay at their times.
        Assert.Equal([("windup_start", 0.0), ("contact", 12.0), ("end", 24.0)], Put(anim, mesh, 48).Clip.Markers);
    }
}
