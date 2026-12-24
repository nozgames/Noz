//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ragdoll of a native `.mesh` (docs/MeshFormat.md, "Ragdoll"): the text writes back byte
//  for byte, RigImporter.BuildRagdoll resolves it (skeleton order, defaults, radians, the
//  bodies' parents, the body every bone follows, rest capsules) and reports its errors and
//  warnings, the SKMS asset carries it as its RGDL chunk and reads back exactly what was written,
//  and assets without the chunk (older files) still load.
//
//  The fixture: RigTests' bones (hips at y = 1, spine at 1.5, arm at 2 turned to point
//  along +X, a non-deform tip), bodies listed out of skeleton order.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class RagdollTests
{
    private const float Deg = MathF.PI / 180f;

    private const string Rigged = """
        version 1
        palette palette
        bones {
            bone hips { head 0 1 0; length 0.5 }
            bone spine parent=hips { head 0 1.5 0; length 0.5 }
            bone arm parent=spine { head 0 2 0; rot 0 0 -90; length 0.5 }
            bone tip parent=arm deform=#false { head 0.5 2 0; rot 0 0 -90; length 0.1 }
        }
        ragdoll {
            body hips { radius 0.2; mass 10 }
            body arm { radius 0.08 0.05; length 0.45; offset 0 0.02 0; mass 2; hinge 0 0 1 min=-10 max=120 }
            body spine { radius 0.15; mass 8; ball swing=30 min=-20 max=20 }
        }
        vertices {
            v -0.1 1 0 { w hips 1 }
            v 0.1 1 0 { w hips 1 }
            v 0.1 1.5 0 { w spine 1 }
            v -0.1 1.5 0 { w spine 1 }
            v 0.1 2 0 { w arm 1 }
            v -0.1 2 0 { w arm 1 }
        }
        faces {
            f 0 1 2 3 gradient=skin
            f 3 2 4 5 gradient=skin
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");
    private static MeshFile Parse(string text) => MeshFile.Parse(Lf(text), "rig.mesh");

    private static RagdollData? Build(string text, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = Parse(text);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.BuildRagdoll(mesh, RigImporter.BuildRig(mesh, diagnostics), diagnostics);
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    // A ragdoll for the figure, whose file has none: thirteen bodies on his bones.
    private const string FigureRagdoll = """
        ragdoll {
            body mixamorig:Hips { radius 0.068 0.075; length 0.2585; mass 7 }
            body mixamorig:Spine1 { radius 0.085 0.095; length 0.1209; offset 0 0.0992 0; mass 8; ball swing=25 min=-41 max=41 }
            body mixamorig:LeftArm { radius 0.0314 0.0253; mass 1.5; ball }
            body mixamorig:LeftForeArm { radius 0.0325 0.0221; mass 1.2; hinge 0.962 0 -0.272 min=-20.3 max=102.4 }
            body mixamorig:RightArm { radius 0.0314 0.0253; mass 1.5; ball }
            body mixamorig:RightForeArm { radius 0.0325 0.0221; mass 1.2; hinge 0.962 0 0.272 min=-20.3 max=102.4 }
            body mixamorig:Neck { radius 0.066 0.105; length 0.262; mass 3; ball 0 0.856 -0.517 swing=50 min=0 max=0 }
            body mixamorig:LeftUpLeg { radius 0.0489 0.0415; mass 2.6; ball -0.142 0.846 -0.514 swing=72 min=0 max=0 }
            body mixamorig:LeftLeg { radius 0.0423 0.0307; mass 1.6; hinge 0.991 0.133 -0.001 min=-9 max=99.6 }
            body mixamorig:LeftFoot { radius 0.045 0.028; mass 0.6; hinge -1 0 0.027 min=-13.1 max=15.7 }
            body mixamorig:RightUpLeg { radius 0.0489 0.0415; mass 2.6; ball 0.142 0.846 -0.514 swing=72 min=0 max=0 }
            body mixamorig:RightLeg { radius 0.0423 0.0307; mass 1.6; hinge 0.991 -0.133 0.001 min=-9 max=99.6 }
            body mixamorig:RightFoot { radius 0.045 0.028; mass 0.6; hinge -1 0 -0.027 min=-13.1 max=15.7 }
        }

        """;

    internal static string FigureText()
    {
        var text = File.ReadAllText(EngineFolder.Figure).Replace("\r\n", "\n");
        return text.Insert(text.IndexOf("vertices {", StringComparison.Ordinal), FigureRagdoll.Replace("\r\n", "\n"));
    }

    // The figure with that ragdoll, his settings and his clips in a folder of their own.
    internal static string CopyFigure(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "figure"));
        var path = Path.Combine(folder, "figure.mesh");
        File.WriteAllText(path, FigureText());
        File.Copy(EngineFolder.Figure + ".meta", path + ".meta");
        foreach (var anim in Directory.GetFiles(EngineFolder.FigureClips, "*.anim"))
            File.Copy(anim, Path.Combine(folder, "figure", Path.GetFileName(anim)));
        return path;
    }

    private static SkinnedMesh WriteAndRead(ImportedSkinnedMesh imported, RagdollData? ragdoll)
    {
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture, ragdoll);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, "rig");
    }

    private static ImportedSkinnedMesh Import(string text, out List<MeshDiagnostic> diagnostics)
    {
        var mesh = Parse(text);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, RigTests.Palette, "rig", 30, diagnostics);
    }

    [Fact]
    public void RagdollTextRoundTrips()
    {
        var mesh = Parse(Rigged);
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(Lf(Rigged), mesh.Write());

        var ragdoll = mesh.Ragdoll!;
        Assert.Equal(["hips", "arm", "spine"], ragdoll.Bodies.Select(b => b.Bone));
        var arm = ragdoll.FindBody("arm")!;
        Assert.Equal(0.08f, arm.Radius);
        Assert.Equal(0.05f, arm.EndRadius);
        Assert.Equal(0.45f, arm.Length);
        Assert.Equal(new Vector3(0, 0.02f, 0), arm.Offset);
        Assert.Equal(MeshJointType.Hinge, arm.Joint);
        Assert.Equal(new Vector3(0, 0, 1), arm.Axis);
        Assert.Equal(-10f, arm.Min);
        Assert.Equal(120f, arm.Max);
        Assert.Null(arm.Swing);
        var hips = ragdoll.FindBody("hips")!;
        Assert.Null(hips.EndRadius);
        Assert.Null(hips.Length);
        Assert.Equal(MeshJointType.None, hips.Joint);

        // Explicit defaults are kept as written, a ball with an axis and a bare ball too.
        var more = Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body hips { radius 0.2 0.2; length 0.5; mass 10 }")
            .Replace("ball swing=30 min=-20 max=20", "ball 0 1 0.5 swing=180 min=-180 max=180");
        Assert.Equal(more, Parse(more).Write());
        var bare = Lf(Rigged).Replace("ball swing=30 min=-20 max=20", "ball");
        Assert.Equal(bare, Parse(bare).Write());

        // Without a ragdoll nothing is written.
        var none = Lf(Rigged)[..Lf(Rigged).IndexOf("ragdoll", StringComparison.Ordinal)] + Lf(Rigged)[(Lf(Rigged).IndexOf("vertices", StringComparison.Ordinal))..];
        var parsed = Parse(none);
        Assert.Null(parsed.Ragdoll);
        Assert.Equal(none, parsed.Write());
    }

    [Fact]
    public void FigureFixtureRoundTrips()
    {
        var text = FigureText();
        var mesh = MeshFile.Parse(text, "figure.mesh");
        Assert.Equal(13, mesh.Ragdoll!.Bodies.Count);
        Assert.Equal(text, mesh.Write());
    }

    [Fact]
    public void StructureProblemsAreParseErrorsOrWarnings()
    {
        Assert.Throws<KdlException>(() => Parse(Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body hips { mass 10 }")));
        Assert.Throws<KdlException>(() => Parse(Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body hips { radius 0.2 }")));
        Assert.Throws<KdlException>(() => Parse(Lf(Rigged).Replace("hinge 0 0 1", "hinge")));
        Assert.Throws<KdlException>(() => Parse(Lf(Rigged).Replace("ball swing=30", "ball 0 1 swing=30")));

        var odd = Parse(Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body hips { radius 0.2; mass 10; colour red }")
            .Replace("min=-10 max=120 }", "min=-10 max=120; ball }"));
        Assert.Contains(odd.Diagnostics, d => d.Message.Contains("`colour`"));
        Assert.Contains(odd.Diagnostics, d => d.Message.Contains("second joint"));

        var unrigged = Parse("version 1\nragdoll {\n    body hips { radius 0.1; mass 1 }\n}\nvertices {\n    v 0 0 0\n}\n");
        Assert.Contains(unrigged.Diagnostics, d => d.Message.Contains("ragdoll but no bones"));
    }

    [Fact]
    public void BuildResolvesBodiesInSkeletonOrder()
    {
        var ragdoll = Build(Rigged, out var diagnostics)!;
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("body"));
        Assert.Equal(3, ragdoll.BodyCount);
        Assert.Equal(20f, ragdoll.TotalMass);

        // hips (joint 0), spine (1), arm (2); the tip (3) follows the arm.
        Assert.Equal([0, 1, 2], ragdoll.Bodies.Select(b => b.Bone));
        Assert.Equal([-1, 0, 1], ragdoll.Bodies.Select(b => b.Parent));
        Assert.Equal([0, 1, 2, 2], ragdoll.BoneBody);
        Assert.Equal(2, ragdoll.FindBody(2));
        Assert.Equal(-1, ragdoll.FindBody(3));

        var hips = ragdoll.Bodies[0];
        Assert.Equal(0.2f, hips.Radius);
        Assert.Equal(0.2f, hips.EndRadius);
        Assert.Equal(0.5f, hips.Length);                // the bone's
        Near(new Vector3(0, 1, 0), hips.RestStart);
        Near(new Vector3(0, 1.5f, 0), hips.RestEnd);
        Assert.Equal(RagdollJointType.None, ragdoll.Joints[0].Type);

        var spine = ragdoll.Joints[1];
        Assert.Equal(RagdollJointType.Ball, spine.Type);
        Assert.Equal(Vector3.UnitY, spine.Axis);
        Assert.Equal(30f * Deg, spine.SwingAngle);
        Assert.Equal(-20f * Deg, spine.MinAngle);
        Assert.Equal(20f * Deg, spine.MaxAngle);
        Near(new Vector3(0, 1.5f, 0), spine.RestPivot);

        // The arm points along +X: its capsule starts 0.02 along it and runs 0.45; the hinge's Z
        // stays Z.
        var arm = ragdoll.Bodies[2];
        Assert.Equal(0.05f, arm.EndRadius);
        Near(new Vector3(0.02f, 2, 0), arm.RestStart);
        Near(new Vector3(0.47f, 2, 0), arm.RestEnd);
        var hinge = ragdoll.Joints[2];
        Assert.Equal(RagdollJointType.Hinge, hinge.Type);
        Assert.Equal(-10f * Deg, hinge.MinAngle);
        Assert.Equal(120f * Deg, hinge.MaxAngle);
        Near(Vector3.UnitZ, hinge.RestAxis);
        Near(new Vector3(0, 2, 0), hinge.RestPivot);

        // No joint written: a free ball.
        var free = Build(Lf(Rigged).Replace("; ball swing=30 min=-20 max=20", ""), out _)!;
        Assert.Equal(RagdollJointType.Ball, free.Joints[1].Type);
        Assert.Equal(MathF.PI, free.Joints[1].SwingAngle);
        Assert.Equal(-MathF.PI, free.Joints[1].MinAngle);
        Assert.Equal(MathF.PI, free.Joints[1].MaxAngle);

        Assert.Null(Build(Lf(Rigged).Replace("ragdoll {", "ragdoll_off {"), out _));
    }

    [Theory]
    [InlineData("body hips { radius 0.2; mass 10 }", "body pelvis { radius 0.2; mass 10 }", "no bone `pelvis`")]
    [InlineData("body hips { radius 0.2; mass 10 }", "body spine { radius 0.2; mass 10 }", "`spine` has two bodies")]
    [InlineData("body hips { radius 0.2; mass 10 }", "body hips { radius 0; mass 10 }", "radius must be above 0")]
    [InlineData("radius 0.08 0.05", "radius 0.08 -0.05", "radius must be above 0")]
    [InlineData("body hips { radius 0.2; mass 10 }", "body hips { radius 0.2; mass 0 }", "mass must be above 0")]
    [InlineData("length 0.45", "length -0.45", "length can't be negative")]
    [InlineData("min=-10 max=120", "min=120 max=-10", "min 120 is above max -10")]
    [InlineData("ball swing=30 min=-20", "ball swing=30 min=30", "min 30 is above max 20")]
    [InlineData("hinge 0 0 1", "hinge 0 0 0", "hinge axis is zero")]
    [InlineData("ball swing=30", "ball 0 0 0 swing=30", "ball axis is zero")]
    [InlineData("ball swing=30", "ball swing=190", "swing is degrees in 0..180")]
    public void RagdollErrorsFailTheImport(string from, string to, string message)
    {
        var text = Lf(Rigged).Replace(from, to);
        Assert.NotEqual(Lf(Rigged), text);
        var error = Assert.Throws<InvalidDataException>(() => Build(text, out _));
        Assert.Contains(message, error.Message);
        Assert.StartsWith("rig.mesh(", error.Message);
        Assert.Throws<InvalidDataException>(() => Import(text, out _));
    }

    [Fact]
    public void EveryErrorIsListed()
    {
        var text = Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body pelvis { radius 0.2; mass 10 }")
            .Replace("mass 8", "mass -1").Replace("hinge 0 0 1", "hinge 0 0 0");
        var error = Assert.Throws<InvalidDataException>(() => Build(text, out _));
        Assert.Equal(3, error.Message.Split('\n').Length);
    }

    [Fact]
    public void WarningsDontStopTheImport()
    {
        // A body on the non-deform tip moves nothing; a joint on the root body is ignored.
        var text = Lf(Rigged).Replace("body hips { radius 0.2; mass 10 }", "body hips { radius 0.2; mass 10; ball swing=10 }")
            .Replace("    body spine", "    body tip { radius 0.02; mass 0.1 }\n    body spine");
        var ragdoll = Build(text, out var diagnostics)!;
        Assert.Equal(4, ragdoll.BodyCount);
        Assert.Contains(diagnostics, d => d.Message.Contains("`tip` moves no deform bone"));
        Assert.Contains(diagnostics, d => d.Message.Contains("`hips` has no parent body"));
        Assert.Equal(RagdollJointType.None, ragdoll.Joints[0].Type);
        Assert.Equal(3, ragdoll.BoneBody[3]);
    }

    [Fact]
    public void TheAssetReadsBackWhatWasWritten()
    {
        var imported = Import(Rigged, out _);
        Assert.NotNull(imported.Ragdoll);
        var asset = WriteAndRead(imported, imported.Ragdoll);
        var read = asset.Ragdoll!;
        Assert.Equal(imported.Ragdoll!.Bodies, read.Bodies);
        Assert.Equal(imported.Ragdoll.Joints, read.Joints);
        Assert.Equal(imported.Ragdoll.BoneBody, read.BoneBody);
        Assert.Equal(imported.Ragdoll.TotalMass, read.TotalMass);

        // The import options (yaw, height, origin) leave it as it is (bind space).
        var options = MeshImportOptions.FromMeta(PropertySetFrom("[mesh]\nyaw = 180\nheight = 2\norigin = base\n"));
        Assert.Same(imported.Ragdoll, options.Apply(imported).Ragdoll);
    }

    private static PropertySet PropertySetFrom(string text) => PropertySet.Load(text) ?? throw new InvalidOperationException();

    [Fact]
    public void AssetsWithoutTheChunkStillLoad()
    {
        // No ragdoll, with and without markers.
        var imported = Import(Lf(Rigged).Replace("ragdoll {", "ragdoll_off {"), out _);
        Assert.Null(imported.Ragdoll);
        Assert.Null(WriteAndRead(imported, null).Ragdoll);
        var marked = imported.WithClips([new AnimationClip3D("pose", 30, 1, imported.Parents.Length, 0, [.. imported.RestPose], [new ClipMarker("hit", 0)])]);
        var asset = WriteAndRead(marked, null);
        Assert.Null(asset.Ragdoll);
        Assert.Equal("hit", asset.Clips[0].Markers[0].Name);

        // Markers and a ragdoll: both read back.
        var withRagdoll = Import(Rigged, out _);
        var both = WriteAndRead(withRagdoll.WithClips(marked.Clips), withRagdoll.Ragdoll);
        Assert.Equal("hit", both.Clips[0].Markers[0].Name);
        Assert.Equal(3, both.Ragdoll!.BodyCount);

        // A chunk this reader doesn't know ends the read quietly.
        using (var stream = new MemoryStream())
        {
            SkinnedMesh.Write(stream, withRagdoll.Vertices, withRagdoll.Indices, withRagdoll.JointNames, withRagdoll.Parents,
                withRagdoll.InverseBindMatrices, withRagdoll.RestPose, withRagdoll.RootTransform, [], withRagdoll.BoundsMin,
                withRagdoll.BoundsMax, null, withRagdoll.Ragdoll);
            stream.Write([0x58, 0x58, 0x58, 0x58, 1, 2, 3]);
            stream.Position = 0;
            Assert.Equal(3, SkinnedMesh.Read(stream, "rig").Ragdoll!.BodyCount);
        }
    }

    [Fact]
    public void FigureExportCarriesTheRagdollAsWritten()
    {
        var path = CopyFigure(Path.Combine(Path.GetTempPath(), "noz_ragdoll_tests", Guid.NewGuid().ToString("N")));
        var mesh = MeshFile.Load(path);
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => null;
        var output = Path.Combine(Path.GetTempPath(), "noz_ragdoll_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(output);
        output = Path.Combine(output, "figure");
        try
        {
            var document = new SkinnedMeshDocument { Path = path, Name = "figure" };
            document.Export(output, PropertySet.LoadFile(path + ".meta") ?? new PropertySet());
            Assert.DoesNotContain(document.Diagnostics, d => d.Message.Contains("body") || d.Message.Contains("ragdoll"));
        }
        finally { MeshDocument.Palettes = previous; }

        using var stream = File.OpenRead(output);
        var asset = SkinnedMesh.Read(stream, "figure");
        var ragdoll = asset.Ragdoll!;
        Assert.Equal(13, ragdoll.BodyCount);
        var bones = new Dictionary<string, float>();
        foreach (var source in mesh.Ragdoll!.Bodies)
        {
            var joint = asset.FindJoint(source.Bone);
            var b = ragdoll.FindBody(joint);
            Assert.True(b >= 0, source.Bone);
            var body = ragdoll.Bodies[b];
            var bone = mesh.Bones[mesh.FindBone(source.Bone)];
            Assert.Equal(source.Radius, body.Radius);
            Assert.Equal(source.EndRadius ?? source.Radius, body.EndRadius);
            Assert.Equal(source.Length ?? bone.Length, body.Length);
            Assert.Equal(source.Offset, body.Offset);
            Assert.Equal(source.Mass, body.Mass);
            var j = ragdoll.Joints[b];
            if (source.Bone == "mixamorig:Hips")
            {
                Assert.Equal(-1, body.Parent);
                Assert.Equal(RagdollJointType.None, j.Type);
                continue;
            }
            Assert.Equal(source.Joint == MeshJointType.Hinge ? RagdollJointType.Hinge : RagdollJointType.Ball, j.Type);
            Assert.Equal(Vector3.Normalize(source.Axis ?? Vector3.UnitY), j.Axis);
            Assert.Equal(source.Joint == MeshJointType.Hinge ? 0f : (source.Swing ?? 180f) * Deg, j.SwingAngle);
            Assert.Equal((source.Min ?? -180f) * Deg, j.MinAngle);
            Assert.Equal((source.Max ?? 180f) * Deg, j.MaxAngle);
        }

        // Which body each bone follows: today's segments.
        int Follows(string bone) => ragdoll.Bodies[ragdoll.BoneBody[asset.FindJoint("mixamorig:" + bone)]].Bone;
        Assert.Equal(asset.FindJoint("mixamorig:Hips"), Follows("Spine"));
        Assert.Equal(asset.FindJoint("mixamorig:Spine1"), Follows("Spine2"));
        Assert.Equal(asset.FindJoint("mixamorig:Spine1"), Follows("LeftShoulder"));
        Assert.Equal(asset.FindJoint("mixamorig:Neck"), Follows("HeadTop_End"));
        Assert.Equal(asset.FindJoint("mixamorig:LeftForeArm"), Follows("LeftHandIndex3"));
        Assert.Equal(asset.FindJoint("mixamorig:RightFoot"), Follows("RightToe_End"));
        Assert.Equal(asset.FindJoint("mixamorig:Spine1"), ragdoll.Bodies[ragdoll.Bodies[ragdoll.FindBody(asset.FindJoint("mixamorig:LeftArm"))].Parent].Bone);
        Assert.Equal(33f, ragdoll.TotalMass, 3);
    }
}
