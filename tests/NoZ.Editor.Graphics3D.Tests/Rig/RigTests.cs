//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Rigs in the native `.mesh` and clips in `.anim` (docs/MeshFormat.md, "Rig" and "The
//  animation format"): both texts write back byte for byte, RigImporter's skeleton and
//  baked clips skin as worked out by hand, the weight rules (4 strongest, unweighted, unknown
//  bones), the rig errors, and the static importer unchanged for a mesh without bones.
//
//  The fixture: three bones up the Y axis (Blender frames: a bone's Y axis along it), hips at
//  y = 1, spine at 1.5, arm at 2 turned to point along +X; a column of quads weighted to them.
//

using System.Numerics;
using System.Security.Cryptography;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class RigTests
{
    internal static readonly MeshPalette Palette = new("palette", 1024, [(0, "skin"), (5, "wood_brown")]);

    private const string Rigged = """
        version 1
        palette palette
        bones {
            bone spine parent=hips { head 0 1.5 0; length 0.5 }
            bone hips { head 0 1 0; length 0.5 }
            bone arm parent=spine { head 0 2 0; rot 0 0 -90; length 0.5 }
            bone tip parent=arm deform=#false { head 0.5 2 0; rot 0 0 -90; length 0.1 }
        }
        clips {
            clip lift lift.anim
            clip wave "anims/wave.anim"
        }
        vertices {
            v -0.1 1 0 { w hips 1 }
            v 0.1 1 0 { w hips 1 }
            v 0.1 1.5 0 { w hips 0.5; w spine 0.5 }
            v -0.1 1.5 0 { w hips 0.5; w spine 0.5 }
            v 0.1 2 0 { w spine 1 }
            v -0.1 2 0 { w spine 0.1; w arm 0.4; w hips 0.05; w tip 0.3; w spine 0.15; w hips 0.02 }
            v 0.1 2.5 0
            v -0.1 2.5 0 { w ghost 1 }
        }
        faces smooth=#true {
            f 0 1 2 3 gradient=skin
            f 3 2 4 5 gradient=skin
            f 5 4 6 7 gradient=wood_brown
        }

        """;

    private const string Lift = """
        version 1
        anim fps=10 end=10 root_speed=1.5
        markers {
            marker start 0
            marker contact 5
        }
        bone hips {
            t 0 0 0 0
            t 10 0 0.1 0
        }
        bone spine {
            r 0 0 0 0
            r 10 90 0 0
        }
        bone nobody {
            r 0 1 2 3
        }

        """;

    private const string Wave = """
        version 1
        anim fps=24 end=12
        bone arm {
            r 0 0 0 0
            r 6 0 0 45
            r 12 0 0 0
            s 0 1
            s 12 2
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static MeshFile Parse(string text, string file = "rig.mesh") => MeshFile.Parse(Lf(text), file);

    // The fixture on disk (the clips are files beside the .mesh).
    internal static string WriteFixture()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_rig_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "anims"));
        File.WriteAllText(Path.Combine(folder, "rig.mesh"), Lf(Rigged));
        File.WriteAllText(Path.Combine(folder, "lift.anim"), Lf(Lift));
        File.WriteAllText(Path.Combine(folder, "anims", "wave.anim"), Lf(Wave));
        return Path.Combine(folder, "rig.mesh");
    }

    private static ImportedSkinnedMesh ImportFixture(out List<MeshDiagnostic> diagnostics, float rate = 10)
    {
        var path = WriteFixture();
        var mesh = MeshFile.Load(path);
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, "rig", rate, diagnostics);
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    [Fact]
    public void MeshAndAnimTextsRoundTrip()
    {
        var mesh = Parse(Rigged);
        Assert.Equal(Lf(Rigged), mesh.Write());
        var crlf = Lf(Rigged).Replace("\n", "\r\n");
        Assert.Equal(crlf, MeshFile.Parse(crlf, "crlf.mesh").Write());
        Assert.Equal(4, mesh.Bones.Count);
        Assert.Equal("hips", mesh.Bones[0].Parent);
        Assert.False(mesh.Bones[3].Deform);
        Assert.Equal(new Vector3(0, 0, -90), mesh.Bones[2].Rotation);
        Assert.Equal(["lift", "wave"], mesh.Clips.Select(c => c.Name));
        Assert.Equal(6, mesh.WeightsOf(5)!.Length);
        Assert.Null(mesh.WeightsOf(6));

        foreach (var text in (string[])[Lift, Wave])
        {
            var anim = AnimFile.Parse(Lf(text), "clip.anim");
            Assert.Equal(Lf(text), anim.Write());
        }
        var lift = AnimFile.Parse(Lf(Lift), "lift.anim");
        Assert.Equal(10, lift.Fps);
        Assert.Equal(1f, lift.Duration);
        Assert.Equal(1.5f, lift.RootSpeed);
        Assert.Equal(2, lift.Bones[1].Rotation.Count);
    }

    [Fact]
    public void RigIsParentsFirstWithBlenderFrames()
    {
        var mesh = Parse(Rigged);
        var rig = RigImporter.BuildRig(mesh, []);
        Assert.Equal(["hips", "spine", "arm", "tip"], rig.BoneNames);
        Assert.Equal([-1, 0, 1, 2], rig.Parents);
        Near(new Vector3(0, 2, 0), rig.Head(2));
        Near(new Vector3(0.5f, 2, 0), rig.Tail(2));        // the arm's Y axis points along +X
        Near(new Vector3(0, 0.5f, 0), rig.RestPose[1].Translation);
        // The tip's local rest: half a metre along the arm, which in the arm's frame is its +Y.
        Near(new Vector3(0, 0.5f, 0), rig.RestPose[3].Translation);
        // Rest: every skin matrix is the identity.
        var world = new Matrix4x4[rig.JointCount];
        var skin = new Matrix4x4[rig.JointCount];
        SkinnedMesh.ComputeSkin(rig.Parents, Matrix4x4.Identity, rig.InverseBind, rig.RestPose, world, skin);
        for (var j = 0; j < rig.JointCount; j++)
        {
            Near(Matrix4x4.Identity, skin[j]);
            Near(rig.RestModel[j], world[j]);
        }
    }

    [Fact]
    public void SkinMatricesMatchHandWorkedOnes()
    {
        var imported = ImportFixture(out _);
        var clip = imported.Clips.Single(c => c.Name == "lift");
        Assert.Equal(11, clip.FrameCount);
        var world = new Matrix4x4[imported.Parents.Length];
        var skin = new Matrix4x4[imported.Parents.Length];
        var pose = new JointPose[imported.Parents.Length];

        // At the end: hips up 0.1, spine turned 90 degrees about its X (= model X) at its head.
        clip.Sample(1f, loop: false, pose);
        SkinnedMesh.ComputeSkin(imported.Parents, imported.RootTransform, imported.InverseBindMatrices, pose, world, skin);
        var hips = Matrix4x4.CreateTranslation(0, 0.1f, 0);
        var spine = Matrix4x4.CreateTranslation(0, -1.5f, 0) * Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 1.6f, 0);
        Near(hips, skin[0]);
        Near(spine, skin[1]);
        Near(spine, skin[2]);                                  // the arm follows the spine rigidly
        Near(new Vector3(0, 1.6f, 0.5f), world[2].Translation); // the arm's head

        // Halfway: hips up 0.05, spine at 45 degrees (slerp).
        clip.Sample(0.5f, loop: false, pose);
        SkinnedMesh.ComputeSkin(imported.Parents, imported.RootTransform, imported.InverseBindMatrices, pose, world, skin);
        var half = Matrix4x4.CreateTranslation(0, -1.5f, 0) * Matrix4x4.CreateRotationX(MathF.PI / 4) * Matrix4x4.CreateTranslation(0, 1.55f, 0);
        Near(half, skin[1]);

        // A vertex split half hips, half spine, at the spine's head: both move it the same.
        var vertex = imported.Vertices.First(v => v.Position == new Vector3(0.1f, 1.5f, 0));
        Near(new Vector3(0.1f, 1.55f, 0), SkinnedMesh.SkinPosition(vertex, skin));

        // The wave (45 degrees about the arm's Z at frame 6 of 12, scale 1 to 2): at 0.25 s both
        // baked neighbours (frames 4.8 and 7.2) are at 36 degrees, scale 1.4 and 1.6.
        var wave = imported.Clips.Single(c => c.Name == "wave");
        Assert.Equal(6, wave.FrameCount);                      // 0.5 s at 10 Hz
        wave.Sample(0.25f, loop: false, pose);
        Assert.Equal(1.5f, pose[2].Scale.X, 4);
        var expected = Quaternion.Normalize(imported.RestPose[2].Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI * 0.2f));
        Assert.True(MathF.Abs(Quaternion.Dot(expected, pose[2].Rotation)) > 0.99999f);
    }

    [Fact]
    public void WeightRules()
    {
        var mesh = Parse(Rigged);
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        Assert.Contains(diagnostics, d => d.Message.Contains("`ghost`"));     // the unknown bone, said at load
        var rig = RigImporter.BuildRig(mesh, diagnostics);

        // Vertex 5: spine 0.1 + 0.15 = 0.25 (named twice), arm 0.4, hips 0.07, tip (not deform):
        // three joints, renormalised over 0.72.
        var w = rig.VertexWeights[5];
        Assert.Equal(2, rig.VertexJoints[5 * 4]);              // arm, the strongest
        Assert.Equal(0.4f / 0.72f, w.X, 5);
        Assert.Equal(1, rig.VertexJoints[5 * 4 + 1]);
        Assert.Equal(0.25f / 0.72f, w.Y, 5);
        Assert.Equal(0.07f / 0.72f, w.Z, 5);
        Assert.Equal(0f, w.W);
        Assert.Contains(diagnostics, d => d.Message.Contains("deform=#false"));
        Assert.Equal(6, rig.MaxInfluences);

        // Vertex 6 (no weights) and 7 (only the unknown bone): the first root, hips.
        foreach (var v in (int[])[6, 7])
        {
            Assert.Equal(0, rig.VertexJoints[v * 4]);
            Assert.Equal(new Vector4(1, 0, 0, 0), rig.VertexWeights[v]);
        }
        Assert.Equal(2, rig.UnweightedVertices);
        Assert.Contains(diagnostics, d => d.Message.StartsWith("2 vertices have no weights"));

        // More than four on deform bones: the four strongest.
        var five = Lf(Rigged).Replace("v 0.1 2 0 { w spine 1 }", "v 0.1 2 0 { w spine 0.3; w hips 0.1; w arm 0.25; w b4 0.2; w b5 0.15 }")
            .Replace("    bone tip parent=arm deform=#false { head 0.5 2 0; rot 0 0 -90; length 0.1 }\n",
                "    bone tip parent=arm deform=#false { head 0.5 2 0; rot 0 0 -90; length 0.1 }\n    bone b4 parent=hips { head 0 1 0 }\n    bone b5 parent=hips { head 0 1 0 }\n");
        diagnostics = [];
        rig = RigImporter.BuildRig(Parse(five), diagnostics);
        var joints = rig.VertexJoints.AsSpan(4 * 4, 4).ToArray().Select(j => rig.BoneNames[j]);
        Assert.Equal(["spine", "arm", "b4", "b5"], joints);
        Assert.Equal(1f, Vector4.Dot(rig.VertexWeights[4], Vector4.One), 5);
        Assert.Equal(0.3f / 0.9f, rig.VertexWeights[4].X, 5);
        Assert.Contains(diagnostics, d => d.Message.Contains("more than 4 weights"));

        // The GPU vertices of the import carry their source vertex's weights, and a seam between
        // coincident vertices with different weights is never welded.
        var imported = ImportFixture(out _);
        var top = imported.Vertices.Where(v => v.Position == new Vector3(0.1f, 2.5f, 0)).ToArray();
        Assert.All(top, v => Assert.Equal(new Vector4(1, 0, 0, 0), v.Weights));
    }

    [Fact]
    public void CoincidentVerticesWithDifferentWeightsStayApart()
    {
        // Two triangles sharing a position, not a vertex: static meshes weld the corners,
        // rigged ones don't.
        const string shape = """
            version 1
            palette palette
            @BONES@vertices {
                v 0 0 0@W0@
                v 1 0 0
                v 0 1 0
                v 0 0 0@W3@
                v -1 0 0
            }
            faces smooth=#true {
                f 0 1 2 gradient=skin
                f 3 2 4 gradient=skin
            }

            """;
        var staticMesh = Parse(shape.Replace("@BONES@", "").Replace("@W0@", "").Replace("@W3@", ""));
        var weld = MeshImporter.Import(staticMesh, Palette, "s", []);
        var rigged = Parse(shape.Replace("@BONES@", "bones {\n    bone a { head 0 0 0 }\n    bone b { head 0 1 0 }\n}\n")
            .Replace("@W0@", " { w a 1 }").Replace("@W3@", " { w b 1 }"));
        var sources = new List<int>();
        var apart = MeshImporter.Import(rigged, Palette, "r", [], sources);
        Assert.Equal(apart.Vertices.Length, sources.Count);
        Assert.Equal(weld.Vertices.Length + 1, apart.Vertices.Length);
        Assert.Contains(0, sources);
        Assert.Contains(3, sources);
    }

    [Fact]
    public void RigErrorsAreLocated()
    {
        var cycle = Lf(Rigged).Replace("bone hips {", "bone hips parent=arm {");
        var error = Assert.Throws<InvalidDataException>(() => RigImporter.BuildRig(Parse(cycle), []));
        Assert.Contains("cycle", error.Message);
        Assert.StartsWith("rig.mesh(", error.Message);

        var orphan = Lf(Rigged).Replace("parent=hips", "parent=pelvis");
        error = Assert.Throws<InvalidDataException>(() => RigImporter.BuildRig(Parse(orphan), []));
        Assert.Contains("`pelvis`", error.Message);
        Assert.StartsWith("rig.mesh(4,", error.Message);

        var many = new System.Text.StringBuilder("version 1\nbones {\n    bone b0 { head 0 0 0 }\n");
        for (var i = 1; i <= SkinnedMesh.MaxJoints; i++) many.Append($"    bone b{i} parent=b{i - 1} {{ head 0 {i} 0 }}\n");
        many.Append("}\nvertices {\n    v 0 0 0\n}\n");
        error = Assert.Throws<InvalidDataException>(() => RigImporter.BuildRig(Parse(many.ToString()), []));
        Assert.Contains($"{SkinnedMesh.MaxJoints + 1} bones", error.Message);

        var twice = Lf(Rigged).Replace("bone tip parent=arm", "bone hips parent=arm");
        var mesh = Parse(twice);
        Assert.Contains(mesh.Diagnostics, d => d.Message.Contains("named twice"));
        Assert.Equal(3, RigImporter.BuildRig(mesh, []).JointCount);
    }

    [Fact]
    public void MarkersAndRootSpeedReachTheClip()
    {
        var imported = ImportFixture(out var diagnostics);
        var lift = imported.Clips.Single(c => c.Name == "lift");
        Assert.Equal(1.5f, lift.RootSpeed);
        Assert.Equal(1f, lift.Duration, 5);
        Assert.Equal(["start", "contact"], lift.Markers.Select(m => m.Name));
        Assert.Equal(0.5f, lift.FindMarker("contact"), 5);
        Assert.Contains(diagnostics, d => d.Message.Contains("`nobody`"));
        // Written and read back as the asset.
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture);
        stream.Position = 0;
        var asset = SkinnedMesh.Read(stream, "rig");
        Assert.Equal(0.5f, asset.FindClip("lift")!.FindMarker("contact"), 5);
        Assert.Equal("palette", asset.Texture);
        Near(new Vector3(-0.1f, 1, 0), asset.BoundsMin);
        Near(new Vector3(0.1f, 2.5f, 0), asset.BoundsMax);
    }

    [Fact]
    public void TransformCommitKeepsTheRig()
    {
        var mesh = Parse(Rigged);
        var moved = mesh.WithVertices([.. mesh.Vertices.Select(v => v + new Vector3(0, 0, 0.25f))]);
        Assert.Same(mesh.Bones, moved.Bones);
        Assert.Same(mesh.Clips, moved.Clips);
        Assert.Equal(mesh.Weights, moved.Weights);
        var text = moved.Write();
        Assert.Contains("v 0.1 1.5 0.25 { w hips 0.5; w spine 0.5 }", text);
        Assert.Contains("bone arm parent=spine", text);
        Assert.Contains("clip lift lift.anim", text);
    }

    [Fact]
    public void WeightEditsUpdateTheRigInPlace()
    {
        var mesh = Parse(Rigged);
        var rig = RigImporter.BuildRig(mesh, []);
        Assert.Equal(0.5f, mesh.WeightOf(2, mesh.FindBone("spine")));

        // Paint vertex 0 to 0.75 spine: hips makes up the rest.
        var painted = MeshFile.WithWeight(mesh.WeightsOf(0), "spine", 0.75f)!;
        Assert.Equal([new MeshWeight("spine", 0.75f), new MeshWeight("hips", 0.25f)], painted);
        var edited = mesh.WithWeights(new Dictionary<int, MeshWeight[]?> { [0] = painted, [6] = [new("arm", 1)] });
        Assert.Same(mesh.Bones, edited.Bones);
        Assert.Equal(mesh.WeightsOf(1), edited.WeightsOf(1));
        Assert.True(rig.UpdateVertex(edited, 0));
        Assert.True(rig.UpdateVertex(edited, 6));
        Assert.Equal(1, rig.VertexJoints[0]);
        Assert.Equal(new Vector4(0.75f, 0.25f, 0, 0), rig.VertexWeights[0]);
        Assert.Equal(2, rig.VertexJoints[6 * 4]);

        // Setting a fifth bone keeps four, the painted one included.
        var five = MeshFile.WithWeight([new("a", 0.4f), new("b", 0.3f), new("c", 0.2f), new("d", 0.1f)], "e", 0.5f)!;
        Assert.Equal(4, five.Length);
        Assert.Equal(new MeshWeight("e", 0.5f), five[0]);
        Assert.Equal(1f, five.Sum(w => w.Weight), 3);
        Assert.DoesNotContain(five, w => w.Bone == "d");
        Assert.Null(MeshFile.WithWeight([new("a", 1)], "a", 0));

        // Merging vertices: the average, the four strongest, renormalised.
        var merged = MeshFile.MergeWeights([[new("a", 1)], [new("b", 0.5f), new("c", 0.5f)], null])!;
        Assert.Equal([new MeshWeight("a", 0.5f), new MeshWeight("b", 0.25f), new MeshWeight("c", 0.25f)], merged);
    }

    // The static importer's output for a mesh without bones, as main had it before rigs (a
    // SHA-256 of the written Mesh asset; any change to the static path shows here). Its shading as
    // written then: flat faces said flat, the smooth angle off (smooth by default and sharp by
    // angle since 2026-12-20).
    [Fact]
    public void StaticMeshImportsAsBefore()
    {
        const string cube = """
            version 1
            palette palette
            smooth_angle 180
            vertices {
                v -0.5 0 -0.5
                v 0.5 0 -0.5
                v 0.5 0 0.5
                v -0.5 0 0.5
                v -0.5 1 -0.5
                v 0.5 1 -0.5
                v 0.5 1 0.5
                v -0.5 1 0.5
            }
            faces {
                f 0 1 2 3 gradient=wood_brown tone=0.2 smooth=#false
                f 4 7 6 5 gradient=wood_brown tone=0.8 smooth=#false
                f 0 4 5 1 gradient=skin smooth=#false
                f 1 5 6 2 gradient=skin smooth=#false { tone 0 0.25 0.5 1 }
                f 2 6 7 3 gradient=skin smooth=#true
                f 3 7 4 0 gradient=skin smooth=#true
            }
            edges {
                sharp 2 6
            }
            sockets {
                socket top { position 0 1 0; rotation 0 0 -90 }
            }

            """;
        var imported = MeshImporter.Import(Parse(cube, "cube.mesh"), Palette, "cube", []);
        using var stream = new MemoryStream();
        Mesh.Write(stream, imported.Vertices, imported.Indices, imported.Primitives, imported.BoundsMin, imported.BoundsMax, imported.Channels, imported.Texture);
        Assert.Equal(StaticCubeHash, Convert.ToHexString(SHA256.HashData(stream.ToArray())));
    }

    private const string StaticCubeHash = "7F62C41F7981A5C9744E638568CB850F03E527E40FA9F0F80E62822FB18509DA";
}
