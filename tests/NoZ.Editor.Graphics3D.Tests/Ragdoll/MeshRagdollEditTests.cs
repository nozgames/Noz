//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's Ragdoll mode edits (MeshRagdollEdit.cs, MeshRagdollAuto.cs): bone partners
//  by name, mirroring across X = 0 (offsets, cone and hinge axes, twist limits: the mirrored joint
//  moves the mirrored bone as the mirror image of the original), field-level symmetry, auto-
//  generate on a synthetic rig (by name and by hierarchy alone) and on figure (compared
//  with its hand-written block), copy by bone name, the total mass rescale, and the document:
//  undo exact, Ctrl+S rewriting only the ragdoll block's lines.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshRagdollEditTests(ITestOutputHelper output)
{
    private const float Deg = MathF.PI / 180f;
    private static readonly MeshPalette Palette = new("palette", 1024, [(0, "skin")]);

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    // ---- a synthetic humanoid (Y up, facing +Z, its left on +X) ----

    private sealed record BoneSpec(string Name, string? Parent, Vector3 Head, Vector3 Rot, float Length, float Radius);

    private static List<BoneSpec> Humanoid()
    {
        var down = new Vector3(0, 0, 180);
        var bones = new List<BoneSpec>
        {
            new("Hips", null, new(0, 1, 0), Vector3.Zero, 0.1f, 0.12f),
            new("Spine", "Hips", new(0, 1.1f, 0), Vector3.Zero, 0.15f, 0.11f),
            new("Chest", "Spine", new(0, 1.25f, 0), Vector3.Zero, 0.2f, 0.13f),
            new("Neck", "Chest", new(0, 1.45f, 0), Vector3.Zero, 0.08f, 0.05f),
            new("Head", "Neck", new(0, 1.53f, 0), Vector3.Zero, 0.2f, 0.09f),
        };
        foreach (var (side, sign) in new[] { ("Left", 1f), ("Right", -1f) })
        {
            var arm = new Vector3(0, 0, -90 * sign);
            bones.Add(new($"{side}Shoulder", "Chest", new(0.05f * sign, 1.4f, 0), arm, 0.1f, 0f));
            bones.Add(new($"{side}Arm", $"{side}Shoulder", new(0.15f * sign, 1.4f, 0), arm, 0.28f, 0.045f));
            bones.Add(new($"{side}ForeArm", $"{side}Arm", new(0.43f * sign, 1.4f, 0), arm, 0.25f, 0.035f));
            bones.Add(new($"{side}Hand", $"{side}ForeArm", new(0.68f * sign, 1.4f, 0), arm, 0.08f, 0.03f));
            bones.Add(new($"{side}UpLeg", "Hips", new(0.1f * sign, 0.95f, 0), down, 0.42f, 0.07f));
            bones.Add(new($"{side}Leg", $"{side}UpLeg", new(0.1f * sign, 0.53f, 0), down, 0.42f, 0.05f));
            bones.Add(new($"{side}Foot", $"{side}Leg", new(0.1f * sign, 0.08f, 0), new(90, 0, 0), 0.15f, 0.035f));
        }
        return bones;
    }

    // Rings of vertices round each bone with a radius (8 round, 5 along), weighted to it.
    private static string HumanoidText(Func<string, string>? rename = null, string? ragdoll = null)
    {
        rename ??= n => n;
        var bones = Humanoid();
        var text = new StringBuilder("version 1\npalette palette\nbones {\n");
        foreach (var b in bones)
            text.Append(CultureInfo.InvariantCulture, $"    bone {rename(b.Name)}{(b.Parent != null ? $" parent={rename(b.Parent)}" : "")} {{ head {F(b.Head.X)} {F(b.Head.Y)} {F(b.Head.Z)}; rot {F(b.Rot.X)} {F(b.Rot.Y)} {F(b.Rot.Z)}; length {F(b.Length)} }}\n");
        text.Append("}\n");
        if (ragdoll != null) text.Append(ragdoll);
        text.Append("vertices {\n");
        var count = 0;
        foreach (var b in bones)
        {
            if (b.Radius <= 0) continue;
            var m = Matrix4x4.CreateRotationX(b.Rot.X * Deg) * Matrix4x4.CreateRotationY(b.Rot.Y * Deg) * Matrix4x4.CreateRotationZ(b.Rot.Z * Deg);
            var y = Vector3.TransformNormal(Vector3.UnitY, m);
            var x = Vector3.TransformNormal(Vector3.UnitX, m);
            var z = Vector3.TransformNormal(Vector3.UnitZ, m);
            foreach (var t in new[] { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f })
                for (var a = 0; a < 8; a++)
                {
                    var angle = a * MathF.Tau / 8;
                    var p = b.Head + y * (b.Length * t) + b.Radius * (MathF.Cos(angle) * x + MathF.Sin(angle) * z);
                    text.Append(CultureInfo.InvariantCulture, $"    v {F(p.X)} {F(p.Y)} {F(p.Z)} {{ w {rename(b.Name)} 1 }}\n");
                    count++;
                }
        }
        text.Append("}\nfaces {\n    f 0 1 2 gradient=skin\n}\n");
        return text.ToString();
    }

    private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    private static (MeshFile Mesh, Rig Rig) Load(string text)
    {
        var mesh = MeshFile.Parse(Lf(text), "humanoid.mesh");
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        var rig = RigImporter.BuildRig(mesh, diagnostics);
        Assert.NotNull(rig);
        return (mesh, rig!);
    }

    private static (MeshFile Mesh, Rig Rig, string Text, string Path) Figure()
    {
        var text = RagdollTests.FigureText();
        const string path = "figure.mesh";
        var mesh = MeshFile.Parse(text, path);
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        return (mesh, RigImporter.BuildRig(mesh, diagnostics)!, text, path);
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static Vector3 MirrorX(Vector3 v) => new(-v.X, v.Y, v.Z);

    // ---- symmetry by name ----

    [Theory]
    [InlineData("mixamorig:LeftArm", "mixamorig:RightArm")]
    [InlineData("mixamorig:RightUpLeg", "mixamorig:LeftUpLeg")]
    [InlineData("upper_arm.L", "upper_arm.R")]
    [InlineData("thigh.r", "thigh.l")]
    [InlineData("calf_l", "calf_r")]
    [InlineData("foot-R", "foot-L")]
    [InlineData("L_hand", "R_hand")]
    [InlineData("rig:r_hand", "rig:l_hand")]
    [InlineData("LEFT_FOOT", "RIGHT_FOOT")]
    [InlineData("hand_left", "hand_right")]
    public void PartnersByName(string bone, string partner)
    {
        Assert.Equal(partner, RagdollSymmetry.Flip(bone));
        Assert.Equal(bone, RagdollSymmetry.Flip(partner));
        Assert.NotEqual(0, RagdollSymmetry.Side(bone));
        Assert.Equal(-RagdollSymmetry.Side(bone), RagdollSymmetry.Side(partner));
    }

    [Theory]
    [InlineData("mixamorig:Hips")]
    [InlineData("Spine1")]
    [InlineData("Neck")]
    [InlineData("Lower")]
    [InlineData("Shoulder")]
    public void NoSideNoPartner(string bone)
    {
        Assert.Null(RagdollSymmetry.Flip(bone));
        Assert.Equal(0, RagdollSymmetry.Side(bone));
    }

    [Fact]
    public void UnpairedBonesAreListed()
    {
        var (mesh, _) = Load(HumanoidText(n => n == "RightHand" ? "RightPalm" : n));
        var unpaired = RagdollSymmetry.Unpaired(mesh);
        Assert.Equal(["LeftHand", "RightPalm"], unpaired.Order(StringComparer.Ordinal));
        Assert.Equal("mixamorig:RightArm", RagdollEdit.MatchBone("mixamorig:RightArm", Figure().Mesh));
    }

    // ---- mirroring ----

    // A rig whose left arm is turned every which way and whose right arm is its mirror image with
    // another roll: the mirrored body is the mirror image in model space, and its joint turns the
    // mirrored bone as the mirror image of the original's turn.
    [Fact]
    public void MirrorIsTheMirrorImage()
    {
        const string text = """
            version 1
            palette palette
            bones {
                bone hips { head 0 1 0; length 0.2 }
                bone arm_l parent=hips { head 0.2 1.4 0.05; rot 20 35 -70; length 0.3 }
                bone arm_r parent=hips { head -0.2 1.4 0.05; rot 20 -35 70; length 0.3 }
                bone leg_l parent=hips { head 0.1 0.9 0; rot 160 10 15; length 0.4 }
                bone leg_r parent=hips { head -0.1 0.9 0; rot 160 -10 -15; length 0.4 }
            }
            vertices {
                v 0 1 0 { w hips 1 }
                v 0.1 1 0 { w hips 1 }
                v 0 1.1 0 { w hips 1 }
            }
            faces {
                f 0 1 2 gradient=skin
            }

            """;
        var (_, rig) = Load(text);
        // The right bones as built are the left's mirror (up to roll): their Y axes mirror.
        foreach (var (l, r) in new[] { ("arm_l", "arm_r"), ("leg_l", "leg_r") })
            Near(MirrorX(RagdollEdit.Axes(rig.RestModel[rig.FindJoint(l)]).Y), RagdollEdit.Axes(rig.RestModel[rig.FindJoint(r)]).Y, 1e-4f);

        var hinge = new MeshRagdollBody
        {
            Bone = "arm_l", Radius = 0.04f, EndRadius = 0.03f, Length = 0.28f, Offset = new(0.01f, 0.02f, -0.015f), Mass = 1.5f,
            Joint = MeshJointType.Hinge, Axis = Vector3.Normalize(new(0.3f, 0.1f, 0.9f)), Min = -20f, Max = 110f,
        };
        var ball = new MeshRagdollBody
        {
            Bone = "leg_l", Radius = 0.06f, Mass = 3f, Offset = new(0f, 0.01f, 0.02f),
            Joint = MeshJointType.Ball, Axis = Vector3.Normalize(new(0.2f, 0.9f, -0.3f)), Swing = 60f, Min = -10f, Max = 35f,
        };
        foreach (var (body, to) in new[] { (hinge, "arm_r"), (ball, "leg_r") })
        {
            var m = RagdollEdit.Mirror(body, rig, to);
            var from = rig.RestModel[rig.FindJoint(body.Bone)];
            var dest = rig.RestModel[rig.FindJoint(to)];
            Assert.Equal(to, m.Bone);
            Assert.Equal(body.Radius, m.Radius);
            Assert.Equal(body.EndRadius, m.EndRadius);
            Assert.Equal(body.Length, m.Length);
            Assert.Equal(body.Mass, m.Mass);
            Assert.Equal(body.Joint, m.Joint);
            // Offsets: a point (the capsule's start) mirrors.
            Near(MirrorX(Vector3.Transform(body.Offset, from)), Vector3.Transform(m.Offset, dest), 2e-4f);
            var axisFrom = Vector3.TransformNormal(body.Axis!.Value, from);
            var axisTo = Vector3.TransformNormal(m.Axis!.Value, dest);
            if (body.Joint == MeshJointType.Hinge)
            {
                // A rotation axis is a pseudo-vector: -M a. Same min / max.
                Near(-MirrorX(axisFrom), axisTo, 2e-3f);
                Assert.Equal(body.Min, m.Min);
                Assert.Equal(body.Max, m.Max);
                // The turn: the left tip turned +t about its axis, mirrored, is the right tip
                // turned +t about the mirrored axis.
                var dirL = RagdollEdit.Axes(from).Y;
                var dirR = RagdollEdit.Axes(dest).Y;
                foreach (var t in new[] { 30f, 90f })
                {
                    var left = Vector3.Transform(dirL, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axisFrom), t * Deg));
                    var right = Vector3.Transform(dirR, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axisTo), t * Deg));
                    Near(MirrorX(left), right, 3e-3f);
                }
            }
            else
            {
                // A cone axis is a direction: M a; the twist turns the other way.
                Near(MirrorX(axisFrom), axisTo, 2e-3f);
                Assert.Equal(-body.Max, m.Min);
                Assert.Equal(-body.Min, m.Max);
                Assert.Equal(body.Swing, m.Swing);
            }
            // Mirrored twice: the body back (to the file's rounding).
            var back = RagdollEdit.Mirror(m, rig, body.Bone);
            Near(body.Offset, back.Offset, 2e-4f);
            Near(body.Axis!.Value, back.Axis!.Value, 3e-3f);
            Assert.Equal(body.Min, back.Min);
            Assert.Equal(body.Max, back.Max);
        }

        // A ball on the bone's own Y keeps no axis.
        var plain = new MeshRagdollBody { Bone = "arm_l", Radius = 0.04f, Mass = 1f, Joint = MeshJointType.Ball, Swing = 40f };
        Assert.Null(RagdollEdit.Mirror(plain, rig, "arm_r").Axis);
    }

    // On figure the hand-written left and right bodies (made by a person, not mirrored)
    // are close to each other's mirror: the maths agrees with the rig.
    [Fact]
    public void FigureHandWrittenSidesMirrorEachOther()
    {
        var (mesh, rig, _, _) = Figure();
        foreach (var bone in new[] { "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftForeArm" })
        {
            var left = mesh.Ragdoll!.FindBody(bone)!;
            var right = mesh.Ragdoll.FindBody(RagdollSymmetry.Flip(bone)!)!;
            var m = RagdollEdit.Mirror(left, rig, right.Bone);
            var dest = rig.RestModel[rig.FindJoint(right.Bone)];
            var angle = MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(Vector3.TransformNormal(m.Axis!.Value, dest)),
                Vector3.Normalize(Vector3.TransformNormal(right.Axis!.Value, dest))), -1f, 1f)) / Deg;
            output.WriteLine(FormattableString.Invariant($"{bone}: mirrored axis {m.Axis} vs hand-written {right.Axis}: {angle:0.#} degrees apart"));
            Assert.True(angle < 30f, $"{bone}: {angle} degrees");
        }
    }

    // ---- field-level symmetry ----

    [Fact]
    public void EditsMirrorOnlyWhatChanged()
    {
        var (mesh, rig, _, _) = Figure();
        var ragdoll = mesh.Ragdoll!;
        var left = ragdoll.FindBody("mixamorig:LeftLeg")!;
        var right = ragdoll.FindBody("mixamorig:RightLeg")!;

        var edited = left.Clone();
        edited.Radius = 0.05f;
        var next = RagdollEdit.Edit(ragdoll, edited, RagdollField.Radius, mesh, rig, symmetry: true, out var partner);
        Assert.Equal("mixamorig:RightLeg", partner);
        Assert.Equal(0.05f, next.FindBody("mixamorig:RightLeg")!.Radius);
        // The rest of the partner as it was (its own hand-written axis, mass, limits).
        var r = next.FindBody("mixamorig:RightLeg")!;
        Assert.Equal(right.Axis, r.Axis);
        Assert.Equal(right.Mass, r.Mass);
        Assert.Equal(right.Min, r.Min);
        Assert.Equal(right.EndRadius, r.EndRadius);
        // Bodies stay where they were in the list, the originals untouched.
        Assert.Equal(ragdoll.Bodies.Select(b => b.Bone), next.Bodies.Select(b => b.Bone));
        Assert.Equal(0.0423f, left.Radius);

        // Off: only the edited body.
        var alone = RagdollEdit.Edit(ragdoll, edited, RagdollField.Radius, mesh, rig, symmetry: false, out partner);
        Assert.Null(partner);
        Assert.Same(right, alone.FindBody("mixamorig:RightLeg"));

        // A ball's twist min is the partner's max (mirrored).
        var thigh = ragdoll.FindBody("mixamorig:LeftUpLeg")!.Clone();
        thigh.Min = -25f;
        var twisted = RagdollEdit.Edit(ragdoll, thigh, RagdollField.Min, mesh, rig, true, out _);
        Assert.Equal(25f, twisted.FindBody("mixamorig:RightUpLeg")!.Max);
        Assert.Equal(0f, twisted.FindBody("mixamorig:RightUpLeg")!.Min);

        // A body with no partner body: the whole mirror is added.
        var noRight = ragdoll.WithoutBody("mixamorig:RightFoot");
        var foot = noRight.FindBody("mixamorig:LeftFoot")!.Clone();
        foot.Mass = 1.3f;
        var added = RagdollEdit.Edit(noRight, foot, RagdollField.Mass, mesh, rig, true, out _);
        var mirrored = added.FindBody("mixamorig:RightFoot")!;
        Assert.Equal(1.3f, mirrored.Mass);
        Assert.Equal(foot.Radius, mirrored.Radius);

        // Delete takes both.
        var deleted = RagdollEdit.Delete(ragdoll, "mixamorig:LeftArm", mesh, true, out partner);
        Assert.Equal("mixamorig:RightArm", partner);
        Assert.Equal(11, deleted.Bodies.Count);
    }

    // ---- auto-generate ----

    private static void CheckHumanoid(RagdollAuto.Result result, Rig rig, MeshFile mesh, Func<string, string> name)
    {
        var ragdoll = result.Ragdoll;
        var want = new Dictionary<string, (RagdollPart Part, MeshJointType Joint, float Radius)>
        {
            ["Hips"] = (RagdollPart.Hips, MeshJointType.None, 0.12f),
            ["Spine"] = (RagdollPart.Spine, MeshJointType.Ball, 0.11f),
            ["Chest"] = (RagdollPart.Chest, MeshJointType.Ball, 0.13f),
            ["Neck"] = (RagdollPart.Head, MeshJointType.Ball, 0.05f),
        };
        foreach (var side in new[] { "Left", "Right" })
        {
            want[$"{side}Arm"] = (RagdollPart.UpperArm, MeshJointType.Ball, 0.045f);
            want[$"{side}ForeArm"] = (RagdollPart.Forearm, MeshJointType.Ball, 0.035f);
            want[$"{side}UpLeg"] = (RagdollPart.Thigh, MeshJointType.Ball, 0.07f);
            want[$"{side}Leg"] = (RagdollPart.Shin, MeshJointType.Hinge, 0.05f);
            want[$"{side}Foot"] = (RagdollPart.Foot, MeshJointType.Ball, 0.035f);
        }
        Assert.Equal(want.Keys.Select(name).Order(StringComparer.Ordinal), ragdoll.Bodies.Select(b => b.Bone).Order(StringComparer.Ordinal));
        foreach (var (bone, (part, joint, radius)) in want)
        {
            var body = ragdoll.FindBody(name(bone))!;
            Assert.Equal(part, result.Parts[name(bone)]);
            Assert.Equal(joint, body.Joint);
            // The rings are exactly at the radius.
            Assert.True(MathF.Abs(body.Radius - radius) <= 0.002f, $"{bone}: radius {body.Radius}, wanted {radius}");
            // The shin runs to the ankle, 0.08 above the floor (the foot's lowest vertex, 0.045):
            // its end radius is its height above it, 0.035.
            var end = bone.EndsWith("Leg") && !bone.EndsWith("UpLeg") ? 0.035f : radius;
            Assert.True(MathF.Abs((body.EndRadius ?? body.Radius) - end) <= 0.002f, $"{bone}: end radius {body.EndRadius}, wanted {end}");
        }
        // The neck's body carries the head: it runs to the skull's top.
        Assert.InRange(ragdoll.FindBody(name("Neck"))!.Length!.Value, 0.279f, 0.281f);
        // The forearm runs to the hand's tip, the hips to the spine.
        Assert.InRange(ragdoll.FindBody(name("LeftForeArm"))!.Length!.Value, 0.329f, 0.331f);
        Assert.Null(ragdoll.FindBody(name("Hips"))!.Length);

        // Mass: the built-in humanoid table (33 kg; the spine takes 3 of the pelvis's 7).
        var height = mesh.Vertices.Max(v => v.Y) - mesh.Vertices.Min(v => v.Y);
        Assert.Equal(height, result.Height, 4);
        Assert.Equal(33f, ragdoll.TotalMass, 3);
        foreach (var (bone, kg) in new[] { ("Hips", 4f), ("Spine", 3f), ("Chest", 8f), ("Neck", 3f), ("LeftArm", 1.5f), ("LeftForeArm", 1.2f),
                     ("LeftUpLeg", 2.6f), ("LeftLeg", 1.6f), ("LeftFoot", 0.6f) })
            Assert.Equal(kg, ragdoll.FindBody(name(bone))!.Mass);

        // Joints: the knees hinges bending back (0..130), the thigh's cone leaning forward.
        Near(Vector3.UnitZ, result.Forward, 1e-4f);
        TipMoves(ragdoll.FindBody(name("LeftLeg"))!, rig, -Vector3.UnitZ);
        TipMoves(ragdoll.FindBody(name("RightLeg"))!, rig, -Vector3.UnitZ);
        Assert.Equal((0f, 130f), (ragdoll.FindBody(name("LeftLeg"))!.Min!.Value, ragdoll.FindBody(name("LeftLeg"))!.Max!.Value));
        Assert.Equal((135f, -80f, 80f), (ragdoll.FindBody(name("LeftForeArm"))!.Swing!.Value, ragdoll.FindBody(name("LeftForeArm"))!.Min!.Value, ragdoll.FindBody(name("LeftForeArm"))!.Max!.Value));
        var thigh = ragdoll.FindBody(name("LeftUpLeg"))!;
        var cone = Vector3.TransformNormal(thigh.Axis!.Value, rig.RestModel[rig.FindJoint(thigh.Bone)]);
        Assert.True(cone.Z > 0.55f && cone.Y < -0.75f, $"thigh cone {cone}");
        // Left and right are each other's mirror.
        foreach (var side in new[] { "Arm", "ForeArm", "UpLeg", "Leg", "Foot" })
        {
            var l = ragdoll.FindBody(name("Left" + side))!;
            var mirrored = RagdollEdit.Mirror(l, rig, name("Right" + side));
            var r = ragdoll.FindBody(name("Right" + side))!;
            Assert.Equal(mirrored.Radius, r.Radius, 3);
            Assert.Equal(mirrored.Mass, r.Mass, 2);
            if (r.Axis is { } a) Near(mirrored.Axis!.Value, a, 3e-3f);
            Assert.Equal(mirrored.Min, r.Min);
            Assert.Equal(mirrored.Max, r.Max);
        }
    }

    // A hinge's positive turn moves the bone's tip toward `toward` (its part across the bone).
    private static void TipMoves(MeshRagdollBody body, Rig rig, Vector3 toward)
    {
        Assert.Equal(MeshJointType.Hinge, body.Joint);
        var m = rig.RestModel[rig.FindJoint(body.Bone)];
        var dir = RagdollEdit.Axes(m).Y;
        var axis = Vector3.Normalize(Vector3.TransformNormal(body.Axis!.Value, m));
        var turned = Vector3.Transform(dir, Quaternion.CreateFromAxisAngle(axis, 30f * Deg));
        var across = Vector3.Normalize(toward - dir * Vector3.Dot(toward, dir));
        Assert.True(Vector3.Dot(turned - dir, across) > 0.3f, $"{body.Bone}: {dir} -> {turned}, wanted toward {across}");
    }

    [Fact]
    public void AutoGeneratesFromNames()
    {
        var (mesh, rig) = Load(HumanoidText());
        CheckHumanoid(RagdollAuto.Generate(mesh, rig), rig, mesh, n => n);
    }

    [Fact]
    public void AutoGeneratesFromHierarchyAlone()
    {
        var names = Humanoid().Select((b, i) => (b.Name, i)).ToDictionary(p => p.Name, p => $"b{p.i}");
        var (mesh, rig) = Load(HumanoidText(n => names[n]));
        var result = RagdollAuto.Generate(mesh, rig);
        foreach (var note in result.Notes) output.WriteLine(note);
        // No sides in the names: the hierarchy's shape finds the same bodies.
        CheckHumanoid(result, rig, mesh, n => names[n]);
    }

    [Fact]
    public void FitOneTakesItsPartsMassElseTheRagdollsDensity()
    {
        var (mesh, rig) = Load(HumanoidText());
        var full = RagdollAuto.Generate(mesh, rig).Ragdoll;
        var without = full.WithoutBody("LeftForeArm");
        var body = RagdollAuto.FitOne(mesh, rig, rig.FindJoint("LeftForeArm"), without);
        var original = full.FindBody("LeftForeArm")!;
        Assert.Equal(original.Radius, body.Radius);
        Assert.Equal(original.Length, body.Length);
        Assert.Equal(original.Joint, body.Joint);
        Assert.Equal(original.Axis, body.Axis);
        Assert.Equal(1.2f, body.Mass);
        // A bone of no part (the hand): its capsule at the ragdoll's density, alone at 1000 kg/m^3.
        var hand = RagdollAuto.FitOne(mesh, rig, rig.FindJoint("LeftHand"), full);
        var density = full.TotalMass / full.Bodies.Sum(b => RagdollEdit.Volume(b, rig));
        Assert.InRange(hand.Mass, density * RagdollEdit.Volume(hand, rig) * 0.97f, density * RagdollEdit.Volume(hand, rig) * 1.03f + 0.001f);
        var alone = RagdollAuto.FitOne(mesh, rig, rig.FindJoint("LeftHand"), null);
        Assert.InRange(alone.Mass, 1000f * RagdollEdit.Volume(alone, rig) - 0.001f, 1000f * RagdollEdit.Volume(alone, rig) + 0.001f);
        // A root body has no joint.
        Assert.Equal(MeshJointType.None, RagdollAuto.FitOne(mesh, rig, rig.FindJoint("Hips"), null).Joint);
    }

    // figure: the auto ragdoll next to the hand-written one, part by part (the report's
    // table); both must build.
    [Fact]
    public void AutoOnFigureComparesWithTheHandWrittenBlock()
    {
        var (mesh, rig, _, _) = Figure();
        var result = RagdollAuto.Generate(mesh, rig);
        foreach (var note in result.Notes) output.WriteLine(note);
        var auto = result.Ragdoll;
        Assert.Equal(14, auto.Bodies.Count);
        Assert.Equal(RagdollPart.Spine, result.Parts["mixamorig:Spine"]);
        Assert.Equal(RagdollPart.Chest, result.Parts["mixamorig:Spine2"]);
        Assert.Equal(RagdollPart.Head, result.Parts["mixamorig:Neck"]);
        Assert.InRange(result.Height, 1.6f, 1.9f);
        Assert.Equal(33f, auto.TotalMass, 3);
        Assert.Equal(33f, mesh.Ragdoll!.TotalMass, 3);

        var hand = mesh.Ragdoll!;
        output.WriteLine("| part | hand-written | auto |");
        output.WriteLine("|---|---|---|");
        foreach (var body in auto.Bodies)
        {
            var written = hand.FindBody(body.Bone) ?? (result.Parts[body.Bone] == RagdollPart.Chest ? hand.FindBody("mixamorig:Spine1") : null);
            var apart = written is { Axis: { } wa } && body.Axis is { } ba && written.Joint == body.Joint
                ? FormattableString.Invariant($" ({MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(wa), Vector3.Normalize(ba)), -1f, 1f)) / Deg:0} degrees from the hand-written axis)") : "";
            output.WriteLine($"| {body.Bone} ({result.Parts[body.Bone]}) | {(written != null ? Describe(written, rig) : "none")} | {Describe(body, rig)}{apart} |");
        }
        output.WriteLine(FormattableString.Invariant($"| total | {hand.TotalMass:0.###} kg | {auto.TotalMass:0.###} kg |"));

        // The knees bend back, as the hand-written ones do.
        foreach (var bone in new[] { "mixamorig:LeftLeg", "mixamorig:RightLeg" })
        {
            TipMoves(auto.FindBody(bone)!, rig, -result.Forward);
            TipMoves(hand.FindBody(bone)!, rig, -result.Forward);
        }
        // Radii near the hand-written ones on the limbs (the figure's are thin, well inside him).
        foreach (var bone in new[] { "mixamorig:LeftArm", "mixamorig:LeftForeArm", "mixamorig:LeftUpLeg", "mixamorig:LeftLeg", "mixamorig:LeftFoot" })
            Assert.InRange(auto.FindBody(bone)!.Radius / hand.FindBody(bone)!.Radius, 0.5f, 3f);

        // It builds (no errors) and writes.
        var withAuto = mesh.WithRagdoll(auto);
        var diagnostics = new List<MeshDiagnostic>();
        var data = RigImporter.BuildRagdoll(withAuto, rig, diagnostics);
        Assert.Empty(diagnostics);
        Assert.NotNull(data);
        Assert.Equal(14, data!.Bodies.Length);
        Assert.True(MeshRagdoll.Same(auto, MeshFile.Parse(withAuto.Write(), "g.mesh").Ragdoll));
    }

    private static string Describe(MeshRagdollBody b, Rig rig)
    {
        var joint = b.Joint switch
        {
            MeshJointType.Ball => FormattableString.Invariant($"ball swing {b.Swing ?? 180} twist {b.Min ?? -180}..{b.Max ?? 180}"),
            MeshJointType.Hinge => FormattableString.Invariant($"hinge {b.Min ?? -180}..{b.Max ?? 180}"),
            _ => "root",
        };
        var length = b.Length ?? rig.Lengths[rig.FindJoint(b.Bone)];
        return FormattableString.Invariant($"r {b.Radius:0.####}{(b.EndRadius is { } e ? $"-{e:0.####}" : "")}, len {length:0.####}, {b.Mass:0.###} kg, {joint}");
    }

    // ---- copy, mass ----

    [Fact]
    public void CopiesByBoneName()
    {
        var (figure, _, _, _) = Figure();
        // Bones without the namespace, no feet, and an extra bone.
        var (mesh, _) = Load(HumanoidText(n => n switch { "LeftFoot" => "LeftAnkle", "RightFoot" => "RightAnkle", _ => n }));
        var copied = RagdollEdit.CopyByName(figure.Ragdoll!, mesh, out var missing);
        Assert.Equal(["mixamorig:LeftFoot", "mixamorig:RightFoot", "mixamorig:Spine1"], missing.Order(StringComparer.Ordinal));
        Assert.Equal(10, copied.Bodies.Count);
        var arm = copied.FindBody("LeftForeArm")!;
        var source = figure.Ragdoll!.FindBody("mixamorig:LeftForeArm")!;
        Assert.Equal(source.Radius, arm.Radius);
        Assert.Equal(source.Axis, arm.Axis);
        Assert.Equal(source.Min, arm.Min);
        // The figure's own block is untouched.
        Assert.Equal("mixamorig:LeftForeArm", source.Bone);
    }

    [Fact]
    public void TotalMassRescalesInProportion()
    {
        var (figure, _, _, _) = Figure();
        var ragdoll = figure.Ragdoll!;
        Assert.Equal(33f, ragdoll.TotalMass, 3);
        var scaled = RagdollEdit.WithTotalMass(ragdoll, 40f);
        Assert.InRange(scaled.TotalMass, 40f - 0.01f, 40f + 0.01f);
        for (var i = 0; i < ragdoll.Bodies.Count; i++)
            Assert.InRange(scaled.Bodies[i].Mass / ragdoll.Bodies[i].Mass, 40f / 33f - 0.001f, 40f / 33f + 0.001f);
        Assert.Equal(33f, ragdoll.TotalMass, 3);
    }

    // ---- the document: undo and save ----

    private static string WriteFigureCopy(out string folder)
    {
        var (_, _, text, _) = Figure();
        folder = Path.Combine(Path.GetTempPath(), "noz_ragdoll_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "figure_copy.mesh");
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(text));
        return path;
    }

    [Fact]
    public void UndoIsExactAndSaveChangesOnlyTheRagdollLines()
    {
        var path = WriteFigureCopy(out var folder);
        var original = File.ReadAllBytes(path);
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "figure_copy" };
            document.Load();
            var rig = document.Rig!;
            var source = document.Source;
            var written = MeshFile.RagdollText(source.Ragdoll);

            // Steps as the editor makes them (Undo.Record snapshots: a clone before each change).
            var snapshots = new List<SkinnedMeshDocument>();
            void Step(MeshRagdoll? next)
            {
                var snapshot = new SkinnedMeshDocument();
                snapshot.Clone(document);
                snapshots.Add(snapshot);
                document.SetRagdoll(next);
            }
            var knee = document.Source.Ragdoll!.FindBody("mixamorig:LeftLeg")!.Clone();
            knee.Radius = 0.05f;
            Step(RagdollEdit.Edit(document.Source.Ragdoll!, knee, RagdollField.Radius, document.Source, rig, true, out _));
            Step(RagdollEdit.WithTotalMass(document.Source.Ragdoll!, 30f));
            Step(RagdollAuto.Generate(document.Source, rig).Ragdoll);
            Step(RagdollEdit.Delete(document.Source.Ragdoll!, "mixamorig:LeftArm", document.Source, true, out _));
            // The rig and topology were kept (only the ragdoll changed).
            Assert.Same(rig, document.Rig);
            Assert.Same(source.Vertices, document.Source.Vertices);
            Assert.Equal(12, document.Source.Ragdoll!.Bodies.Count);

            // Undo all: the very ragdoll the file had, the same Source object.
            for (var i = snapshots.Count - 1; i >= 0; i--) document.Clone(snapshots[i]);
            Assert.Same(source, document.Source);
            Assert.Equal(written, MeshFile.RagdollText(document.Source.Ragdoll));
            document.Save();
            Assert.Equal(original, File.ReadAllBytes(path));

            // Redo one step and save: only the ragdoll block's lines differ.
            document.Clone(snapshots[1]);
            Assert.Equal(0.05f, document.Source.Ragdoll!.FindBody("mixamorig:RightLeg")!.Radius);
            document.Save();
            var saved = File.ReadAllText(path);
            var before = Encoding.UTF8.GetString(original).Split('\n');
            var after = saved.Split('\n');
            Assert.Equal(before.Length, after.Length);
            var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i]).ToList();
            Assert.Equal(2, changed.Count);
            Assert.All(changed, i => Assert.Contains("mixamorig:", after[i]));
            Assert.Contains("body mixamorig:LeftLeg { radius 0.05 0.0307;", after[changed[0]]);
            Assert.Contains("body mixamorig:RightLeg { radius 0.05 0.0307;", after[changed[1]]);
            // It reads back as edited, and saving again changes nothing.
            var reread = MeshFile.Parse(saved, path);
            Assert.True(MeshRagdoll.Same(document.Source.Ragdoll, reread.Ragdoll));
            var first = File.ReadAllBytes(path);
            document.Save();
            Assert.Equal(first, File.ReadAllBytes(path));
        }
        finally
        {
            MeshDocument.Palettes = previous;
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void RagdollTextSplicesInRemovesAndKeepsTheRest()
    {
        var (figure, _, text, _) = Figure();
        var lines = Lf(text).Split('\n');
        // Removed: exactly the block's lines go.
        var removed = MeshFile.WithRagdollText(Lf(text), null, "g.mesh");
        var start = Array.FindIndex(lines, l => l.StartsWith("ragdoll {"));
        var end = Array.FindIndex(lines, start, l => l == "}");
        Assert.Equal(string.Join('\n', lines.Take(start).Concat(lines.Skip(end + 1))), removed);
        // Added to a mesh without one: before the vertices, and parsing gives it back.
        var added = MeshFile.WithRagdollText(removed, figure.Ragdoll, "g.mesh");
        Assert.Equal(Lf(text), added);
        // A comment and a brace in a string inside the block don't confuse it.
        const string hips = "body mixamorig:Hips { radius 0.068 0.075; length 0.2585; mass 7 }";
        Assert.Contains(hips, Lf(text));
        var odd = Lf(text).Replace(hips, hips + " // a } here\n    /* { */");
        Assert.Equal(removed, MeshFile.WithRagdollText(odd, null, "g.mesh"));
    }
}
