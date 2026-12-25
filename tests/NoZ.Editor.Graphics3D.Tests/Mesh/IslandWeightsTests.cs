//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `[mesh] island_weights = mean` (IslandWeights): an island's corners have one normal in a bent pose too, with an
//  arm's twist shared out as well, in the import and in the editor's surface alike; two islands never share a vertex; a mesh
//  without islands, and every mesh without the setting, is what it was to the byte.
//

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class IslandWeightsTests : IDisposable
{
    public IslandWeightsTests() => IslandWeights.On = true;
    public void Dispose() => IslandWeights.Reset();

    // A limb of two bones, its middle row on both; folded a little at the middle, or flat with a sharp edge there.
    private static MeshFile Limb(string setting = "island_normals 1\n", float middle = 0.1f, string marks = "") => MeshFile.Parse(FormattableString.Invariant($$"""
        version 1
        palette palette
        smooth_angle 180
        {{setting}}bones {
            bone upper { head 0 0 0; length 1 }
            bone lower parent=upper { head 0 1 0; length 1 }
        }
        vertices {
            v 0 0 0 { w upper 1 }
            v 1 0 0 { w upper 1 }
            v 1 1 {{middle}} { w upper 0.6; w lower 0.4 }
            v 0 1 {{middle}} { w upper 0.45; w lower 0.55 }
            v 1 3 0 { w lower 1 }
            v 0 3 0 { w upper 0.1; w lower 0.9 }
        }
        faces smooth=#true {
            f 0 1 2 3 gradient=skin
            f 3 2 4 5 gradient=skin
        }
        edges {
        {{marks}}}
        """).Replace("\r\n", "\n"), "limb.mesh");

    private static ImportedSkinnedMesh Import(MeshFile mesh, bool on = true)
    {
        IslandWeights.On = on;
        return RigImporter.Import(mesh, null, "limb", 30, []);
    }

    // The lower bone bent 70 degrees at the joint.
    private static (Matrix4x4[] World, Matrix4x4[] Skin) Bent(ImportedSkinnedMesh mesh)
    {
        var pose = (JointPose[])mesh.RestPose.Clone();
        pose[1].Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 70f * MathF.PI / 180f) * pose[1].Rotation;
        Matrix4x4[] world = new Matrix4x4[2], skin = new Matrix4x4[2];
        SkinnedMesh.ComputeSkin(mesh.Parents, mesh.RootTransform, mesh.InverseBindMatrices, pose, world, skin);
        return (world, skin);
    }

    private static byte[] Written(ImportedSkinnedMesh m, bool flag = false)
    {
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, m.Vertices, m.Indices, m.JointNames, m.Parents, m.InverseBindMatrices, m.RestPose, m.RootTransform, m.Clips, m.BoundsMin, m.BoundsMax, null, islandWeights: flag);
        return stream.ToArray();
    }

    private static (uint, uint) Set(SkinnedVertex3D v) => (v.NormalJoints, v.NormalWeights);

    [Fact]
    public void AnIslandHasOneNormalInABentPose()
    {
        var mesh = Import(Limb());
        var (_, skin) = Bent(mesh);
        var way = Assert.Single(mesh.Vertices.Select(v => SkinnedMesh.SkinNormal(v, skin)).Distinct());
        Assert.True(Import(Limb(), on: false).Vertices.Select(v => SkinnedMesh.SkinNormal(v, skin)).Distinct().Count() > 1);
        // The larger, lower half decides: the way lies nearer to its own than to the upper's.
        Vector3 By(int joint) => Vector3.Normalize(Vector3.TransformNormal(mesh.Vertices[0].Normal, skin[joint]));
        Assert.True(Vector3.Dot(way, By(1)) > Vector3.Dot(way, By(0)));
    }

    [Fact]
    public void TheEditorsSurfaceHasTheSameOneNormal()
    {
        var file = Limb();
        var mesh = Import(file);
        var (world, skin) = Bent(mesh);
        var rig = RigImporter.BuildRig(file, []);
        var positions = file.Vertices.Select((p, v) => rig.SkinVertex(p, v, skin)).ToArray();
        using var surface = new MeshEditSurface(upload: false);
        var selection = new MeshSelection(MeshTopology.Build(file));
        surface.Prepare(file, selection, 0, "limb");
        surface.SetPositions(positions, rig, world);
        surface.Prepare(file, selection, 0, "limb");
        var way = Vector3.Normalize(SkinnedMesh.SkinNormal(mesh.Vertices[0], skin));
        for (var c = 0; c < surface.CornerCount; c++) Assert.InRange(Vector3.Distance(way, surface.CornerNormal(c)), 0f, 1e-4f);
    }

    [Fact]
    public void TwoIslandsInOnePlaneStayApart()
    {
        var limb = Limb(middle: 0f, marks: "    sharp 2 3\n");
        Assert.Equal(6, Import(limb, on: false).Vertices.Length);
        var mesh = Import(limb);
        Assert.Equal(8, mesh.Vertices.Length);
        Assert.Equal(2, mesh.Vertices.Select(Set).Distinct().Count());
        for (var t = 0; t < mesh.Indices.Length; t += 3)
            Assert.Single(mesh.Indices[t..(t + 3)].Select(i => Set(mesh.Vertices[i])).Distinct());
    }

    [Fact]
    public void WithoutIslandsOrTheSettingAMeshIsWhatItWas()
    {
        Assert.Equal(Written(Import(Limb(setting: ""), on: false)), Written(Import(Limb(setting: ""))));
        Assert.False(IslandWeights.For(Limb(setting: "")));
        var off = Import(Limb(), on: false);
        Assert.False(IslandWeights.For(Limb()));
        // The vertex as the asset always had it: 80 bytes, the joints plain numbers.
        Assert.Equal(80, Marshal.SizeOf<SkinnedVertex3D>());
        var bytes = MemoryMarshal.AsBytes(off.Vertices.AsSpan());
        for (var v = 0; v < off.Vertices.Length; v++)
            for (var k = 0; k < 4; k++) Assert.Equal(off.Vertices[v].GetJoint(k), BinaryPrimitives.ReadInt32LittleEndian(bytes[(v * 80 + 48 + k * 4)..]));
        Assert.DoesNotContain("NRMW", System.Text.Encoding.ASCII.GetString(Written(off)));
    }

    [Fact]
    public void AStrengthBetweenTurnsBetween()
    {
        float Lower(string strength) => Import(Limb($"island_normals {strength}\n")).Vertices.Select(v =>
        {
            var share = 0f;
            for (var k = 0; k < 4; k++) if ((v.NormalJoints >> (8 * k) & 255) == 1) share += (v.NormalWeights >> (8 * k) & 255) / 255f;
            return share;
        }).Min();
        // The first row hangs on the upper bone alone: its share of the lower grows with the strength.
        Assert.True(Lower("0.25") > 0.1f && Lower("0.25") < Lower("0.75") && Lower("0.75") < Lower("1"));
    }

    // Four walls round a limb without a mark cancel out: it is lit round, and each corner keeps its own weights.
    [Fact]
    public void AnIslandThatFacesNoWayHasNone()
    {
        var ring = MeshFile.Parse("""
            version 1
            palette palette
            smooth_angle 180
            island_normals 1
            bones {
                bone upper { head 0 0 0; length 1 }
                bone lower parent=upper { head 0 1 0; length 1 }
            }
            vertices {
                v 1 0 1 { w upper 1 }
                v 1 0 -1 { w upper 1 }
                v -1 0 -1 { w upper 1 }
                v -1 0 1 { w upper 1 }
                v 1 1 1 { w lower 1 }
                v 1 1 -1 { w lower 1 }
                v -1 1 -1 { w lower 1 }
                v -1 1 1 { w lower 1 }
            }
            faces smooth=#true {
                f 0 1 5 4 gradient=skin
                f 1 2 6 5 gradient=skin
                f 2 3 7 6 gradient=skin
                f 3 0 4 7 gradient=skin
            }
            """.Replace("\r\n", "\n"), "ring.mesh");
        Assert.All(Import(ring).Vertices, v => Assert.Equal((0u, 0u), Set(v)));
    }

    // The plane goes by the same bones as the arm after its twist is shared out (ArmTurns3D), so it stays one tone.
    [Fact]
    public void APlaneOverAnArmsTwistIsOneTone()
    {
        var file = MeshFile.Parse("""
            version 1
            palette palette
            smooth_angle 180
            island_normals 1
            bones {
                bone chest { head 0 1 0; length 0.3 }
                bone collar_l parent=chest { head 0.05 1.1 0; length 0.1 }
                bone upper_l parent=collar_l { head 0.2 1.1 0; length 0.28 }
                bone cap_l parent=upper_l { head 0.2 1.1 0; length 0.1 }
                bone fore_l parent=upper_l { head 0.48 1.1 0; length 0.25 }
                bone hand_l parent=fore_l { head 0.73 1.1 0; length 0.1 }
                bone collar_r parent=chest { head -0.05 1.1 0; length 0.1 }
                bone upper_r parent=collar_r { head -0.2 1.1 0; length 0.28 }
                bone cap_r parent=upper_r { head -0.2 1.1 0; length 0.1 }
                bone fore_r parent=upper_r { head -0.48 1.1 0; length 0.25 }
                bone hand_r parent=fore_r { head -0.73 1.1 0; length 0.1 }
            }
            vertices {
                v 0.1 1.2 0.05 { w chest 0.5; w cap_l 0.5 }
                v 0.1 1.2 -0.05 { w chest 0.6; w cap_l 0.4 }
                v 0.3 1.18 -0.05 { w cap_l 0.6; w upper_l 0.4 }
                v 0.3 1.18 0.05 { w cap_l 0.5; w upper_l 0.5 }
                v 0.5 1.15 -0.05 { w upper_l 0.5; w fore_l 0.5 }
                v 0.5 1.15 0.05 { w upper_l 0.4; w fore_l 0.6 }
            }
            faces smooth=#true {
                f 0 3 2 1 gradient=skin
                f 3 5 4 2 gradient=skin
            }
            """.Replace("\r\n", "\n"), "arm.mesh");
        var mesh = Import(file);
        int J(string name) => Array.IndexOf(mesh.JointNames, name);
        var turns = ArmTurnRig.Of(mesh.Parents, mesh.RestPose, mesh.RootTransform, new(J("upper_l"), J("fore_l"), J("hand_l"), J("cap_l")), new(J("upper_r"), J("fore_r"), J("hand_r"), J("cap_r")))!;
        var (world, before, after) = (new Matrix4x4[mesh.Parents.Length], new Matrix4x4[mesh.Parents.Length], new Matrix4x4[mesh.Parents.Length]);
        var pose = (JointPose[])mesh.RestPose.Clone();
        SkinnedMesh.ComputeWorld(mesh.Parents, mesh.RootTransform, pose, world);
        PoseLayers3D.RotateInModel(ref pose[J("upper_l")], world[J("collar_l")], Quaternion.CreateFromAxisAngle(Vector3.UnitX, 100f * MathF.PI / 180f));
        SkinnedMesh.ComputeSkin(mesh.Parents, mesh.RootTransform, mesh.InverseBindMatrices, pose, world, before);
        ArmTurns3D.Apply(turns, new ArmTurns { Cap = 0.45f, Upper = 0.78f }, pose, world);
        SkinnedMesh.ComputeSkin(mesh.Parents, mesh.RootTransform, mesh.InverseBindMatrices, pose, world, after);

        var way = Assert.Single(mesh.Vertices.Select(v => SkinnedMesh.SkinNormal(v, after)).Distinct());
        Assert.True(Vector3.Distance(Vector3.Normalize(way), Vector3.Normalize(SkinnedMesh.SkinNormal(mesh.Vertices[0], before))) > 0.05f, "the twist wasn't shared");
        Assert.True(Import(file, on: false).Vertices.Select(v => Vector3.Normalize(SkinnedMesh.SkinNormal(v, after))).Max(n => Vector3.Distance(n, Vector3.Normalize(way))) > 0.1f);
    }

    [Fact]
    public void TheyAreInTheAssetAndReadBack()
    {
        var mesh = Import(Limb());
        var bytes = Written(mesh);
        var read = SkinnedMesh.Read(new MemoryStream(bytes), "limb");
        Assert.True(read.HasNormalWeights);
        Assert.Equal(mesh.Vertices.Select(Set), read.Vertices.Select(Set));
        Assert.Equal(mesh.Vertices.Select(v => (v.Joint0, v.Joint1, v.Joint2, v.Joint3)), read.Vertices.Select(v => (v.Joint0, v.Joint1, v.Joint2, v.Joint3)));

        void Refused(int at, byte value, string why)
        {
            var broken = (byte[])bytes.Clone();
            broken[at] = value;
            Assert.Contains(why, Assert.Throws<InvalidDataException>(() => SkinnedMesh.Read(new MemoryStream(broken), "limb")).Message);
        }
        var chunk = bytes.AsSpan().LastIndexOf("NRMW"u8);
        Assert.Equal(bytes.Length - 8 - 8 * mesh.Vertices.Length, chunk);
        Refused(chunk + 4, 2, "number 2, this engine reads 1");
        Refused(chunk + 8, 200, "outside the skeleton");
        Refused(chunk + 12, 1, "of 255");
    }

    [Fact]
    public void AnotherSettingAsksForSuchAMeshAgainAndForNoOther()
    {
        var folder = Directory.CreateTempSubdirectory("islands").FullName;
        try
        {
            bool Again(MeshFile mesh, bool made, bool now)
            {
                var (source, target) = (Path.Combine(folder, "limb.mesh"), Path.Combine(folder, "limb"));
                File.WriteAllText(source, mesh.Write());
                var document = new SkinnedMeshDocument { Path = source, Name = "limb" };
                document.Load();
                Assert.Null(document.SourceError);
                File.WriteAllBytes(target, Written(Import(mesh, made), flag: IslandWeights.For(mesh)));
                IslandWeights.On = now;
                return document.IsExportIncomplete(target);
            }
            Assert.True(Again(Limb(), false, true));
            Assert.True(Again(Limb(), true, false));
            Assert.False(Again(Limb(), true, true));
            Assert.False(Again(Limb(), false, false));
            Assert.False(Again(Limb(setting: ""), false, true));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void FourLargestAsBytesThatSumTo255()
    {
        var (joints, weights) = IslandWeights.Pack([0.05f, 0.3f, 0.02f, 0.4f, 0.13f, 0.1f]);
        Assert.Equal([3u, 1u, 4u, 5u], Enumerable.Range(0, 4).Select(k => joints >> (8 * k) & 255));
        Assert.Equal(255u, (uint)Enumerable.Range(0, 4).Sum(k => (int)(weights >> (8 * k) & 255)));
        Assert.Equal((0u, 255u), IslandWeights.Pack([1f]));
        Assert.Equal((0u, 0u), IslandWeights.Pack([0f, 0f]));
    }

    [Theory]
    [InlineData("lit3d_skinned")]
    [InlineData("id_mask3d_skinned")]
    [InlineData("hidden_mask3d_skinned")]
    public void TheShadersReadTheVertexAsItIs(string shader)
    {
        foreach (var kind in new[] { "hlsl", "metal" }) Assert.Contains("& 255", File.ReadAllText(EngineFolder.File($"assets/graphics3d/shader/{shader}.{kind}")));
        Assert.Equal(VertexFormatHash.Compute(SkinnedVertex3D.GetFormatDescriptor().Attributes),
            Dxc.ComputeVertexInputHash(File.ReadAllText(EngineFolder.File($"assets/graphics3d/shader/{shader}.hlsl"))));
    }
}
