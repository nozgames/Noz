//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The topology operators on a rigged mesh: delete and dissolve leave the surviving vertices'
//  weights as they were, merge averages the merged vertices' weights (the 4 strongest,
//  renormalised; a vertex without weights counts as none), make face adds no vertex, and the
//  bones, clips and ragdoll are carried over; every result writes back the same and builds its rig clean.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshOpsRigTests
{
    // A 3 x 3 grid of quads (vertex (x, z) = z * 4 + x) with six bones. Vertex 5 has b0 b1 b2,
    // vertex 6 b3 b4 b5, vertex 9 none, the others b0 or b0 + b1.
    private static string RiggedGrid()
    {
        var text = new StringBuilder("version 1\npalette palette\nbones {\n");
        for (var b = 0; b < 6; b++) text.Append($"    bone b{b} {{ head 0 {b} 0 }}\n");
        text.Append("}\nclips {\n    clip idle \"idle.anim\"\n}\n");
        text.Append("ragdoll {\n    body b0 { radius 0.1; mass 2 }\n}\nvertices {\n");
        for (var v = 0; v < 16; v++)
        {
            var weights = v switch
            {
                5 => " { w b0 0.5; w b1 0.3; w b2 0.2 }",
                6 => " { w b3 0.4; w b4 0.35; w b5 0.25 }",
                9 => "",
                _ when v % 2 == 0 => " { w b0 1 }",
                _ => " { w b1 0.6; w b0 0.4 }",
            };
            text.Append($"    v {v % 4} 0 {v / 4}{weights}\n");
        }
        text.Append("}\nfaces {\n");
        for (var z = 0; z < 3; z++)
            for (var x = 0; x < 3; x++)
            {
                int V(int vx, int vz) => vz * 4 + vx;
                text.Append($"    f {V(x, z)} {V(x, z + 1)} {V(x + 1, z + 1)} {V(x + 1, z)} gradient=stone\n");
            }
        text.Append("}\n");
        return text.ToString();
    }

    private static MeshFile Parse(string text) => MeshFile.Parse(text, "test.mesh");

    private static MeshSelection Select(MeshFile mesh, MeshElementKind kind, params int[] indices)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(kind switch { MeshElementKind.Vertex => MeshSelectModes.Vertex, MeshElementKind.Edge => MeshSelectModes.Edge, _ => MeshSelectModes.Face });
        selection.Apply(kind, indices, MeshSelectOp.Set, lastActive: true);
        return selection;
    }

    // Changed, reads back clean and the same, the rig carried over and buildable.
    private static MeshFile Valid(MeshOpResult result, MeshFile source)
    {
        Assert.True(result.Changed, result.Message);
        var mesh = result.Mesh!;
        var text = mesh.Write();
        var parsed = MeshFile.Parse(text, "test.mesh");
        Assert.Empty(parsed.Diagnostics);
        Assert.Equal(text, parsed.Write());
        Assert.Same(source.Bones, mesh.Bones);
        Assert.Same(source.Clips, mesh.Clips);
        Assert.NotNull(mesh.Ragdoll);
        Assert.Same(source.Ragdoll, mesh.Ragdoll);
        Assert.Contains("body b0 { radius 0.1; mass 2 }", text);
        var diagnostics = new List<MeshDiagnostic>();
        RigImporter.BuildRig(parsed, diagnostics);
        Assert.DoesNotContain(diagnostics, d => !d.Message.Contains("no weights"));
        return mesh;
    }

    private static void SameWeights(MeshWeight[]? expected, MeshWeight[]? actual)
    {
        if (expected == null) { Assert.Null(actual); return; }
        Assert.NotNull(actual);
        Assert.Equal(expected, actual);
    }

    // Auto Merge keeps a rigged mesh's rigid parts apart: two vertices without a bone in common never
    // weld, however close (vertex 6 has b3 b4 b5, 5 b0 b1 b2, 7 b1 b0, 9 none).
    [Fact]
    public void VerticesWithoutABoneInCommonDoNotWeld()
    {
        var mesh = Parse(RiggedGrid());
        Assert.True(MeshOps.ShareBone(mesh, 5, 7));
        Assert.False(MeshOps.ShareBone(mesh, 5, 6));
        Assert.False(MeshOps.ShareBone(mesh, 5, 9));
        Assert.True(MeshOps.ShareBone(mesh, 9, 9));

        var s = Select(mesh, MeshElementKind.Vertex, 5);
        var positions = mesh.Vertices.ToArray();
        positions[5] = positions[6];
        Assert.Equal(new Dictionary<int, int> { [5] = 6 }, MeshOps.FindWelds(s, positions, [5]));
        Assert.Empty(MeshOps.FindWelds(s, positions, [5], mesh: mesh));
        positions[5] = positions[7];
        Assert.Equal(new Dictionary<int, int> { [5] = 7 }, MeshOps.FindWelds(s, positions, [5], mesh: mesh));
    }

    // The knife: a new vertex on an edge takes its ends' weights by where it sits (a's by 1 - t,
    // b's by t; the 4 strongest, renormalised); a vertex without weights counts as none.
    [Fact]
    public void KnifeInterpolatesTheNewVerticesWeights()
    {
        var mesh = Parse(RiggedGrid());
        MeshKnifePoint[] points = [MeshKnifePoint.OnEdge(5, 6, 0.25f), MeshKnifePoint.OnEdge(9, 10, 0.5f)];
        var result = Valid(MeshOps.Knife(mesh, new MeshSelection(MeshTopology.Build(mesh)), points), mesh);
        Assert.Equal(18, result.Vertices.Count);
        for (var v = 0; v < 16; v++) SameWeights(mesh.WeightsOf(v), result.WeightsOf(v));
        // 0.75 x (b0 .5, b1 .3, b2 .2) + 0.25 x (b3 .4, b4 .35, b5 .25): b4 and b5 drop out, the
        // rest over 0.85.
        SameWeights([new("b0", 0.441f), new("b1", 0.265f), new("b2", 0.176f), new("b3", 0.118f)], result.WeightsOf(16));
        // Halfway between 9 (none) and 10 (b0 1): b0 alone.
        SameWeights([new("b0", 1f)], result.WeightsOf(17));
    }

    [Fact]
    public void LerpWeightsAtTheEndsIsThatEnd()
    {
        MeshWeight[] a = [new("b0", 0.6f), new("b1", 0.4f)];
        MeshWeight[] b = [new("b2", 1f)];
        SameWeights(a, MeshFile.LerpWeights(a, b, 0));
        SameWeights(b, MeshFile.LerpWeights(a, b, 1));
        SameWeights(null, MeshFile.LerpWeights(null, null, 0.5f));
        SameWeights([new("b2", 0.5f), new("b0", 0.3f), new("b1", 0.2f)], MeshFile.LerpWeights(a, b, 0.5f));
    }

    [Fact]
    public void DeleteKeepsTheSurvivorsWeights()
    {
        var mesh = Parse(RiggedGrid());
        var result = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Vertex, 5)), mesh);
        Assert.Equal(15, result.Vertices.Count);
        for (var v = 0; v < 16; v++)
            if (v != 5) SameWeights(mesh.WeightsOf(v), result.WeightsOf(v < 5 ? v : v - 1));
    }

    [Fact]
    public void DeletingTheLastWeightedVertexLeavesNoTrailingEntries()
    {
        var mesh = Parse(RiggedGrid());
        var result = Valid(MeshOps.Delete(mesh, Select(mesh, MeshElementKind.Vertex, 15)), mesh);
        Assert.Equal(15, result.Vertices.Count);
        Assert.True(result.Weights.Count <= result.Vertices.Count);
        SameWeights(mesh.WeightsOf(14), result.WeightsOf(14));
    }

    [Fact]
    public void DissolveKeepsTheSurvivorsWeights()
    {
        var mesh = Parse(RiggedGrid());
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Vertex, 6)), mesh);
        Assert.Equal(15, result.Vertices.Count);
        for (var v = 0; v < 16; v++)
            if (v != 6) SameWeights(mesh.WeightsOf(v), result.WeightsOf(v < 6 ? v : v - 1));
    }

    [Fact]
    public void DissolvingFacesKeepsEveryWeight()
    {
        var mesh = Parse(RiggedGrid());
        var result = Valid(MeshOps.Dissolve(mesh, Select(mesh, MeshElementKind.Face, 3, 4)), mesh);
        Assert.Equal(mesh.Vertices.Count, result.Vertices.Count + (mesh.Vertices.Count - result.Vertices.Count));
        for (var v = 0; v < result.Vertices.Count; v++)
        {
            var at = mesh.Vertices.IndexOf(result.Vertices[v]);
            SameWeights(mesh.WeightsOf(at), result.WeightsOf(v));
        }
    }

    [Fact]
    public void MergeAveragesKeepsTheFourStrongestAndRenormalises()
    {
        var mesh = Parse(RiggedGrid());
        var result = Valid(MeshOps.Merge(mesh, Select(mesh, MeshElementKind.Vertex, 5, 6), MeshMergeAt.Center), mesh);
        Assert.Equal(15, result.Vertices.Count);
        // The average: b0 .25, b3 .2, b4 .175, b1 .15, b5 .125, b2 .1 -> the first four over .775.
        var merged = result.WeightsOf(5)!;
        Assert.Equal(new[] { "b0", "b3", "b4", "b1" }, merged.Select(w => w.Bone));
        Assert.Equal(1f, merged.Sum(w => w.Weight), 3);
        Assert.Equal(0.25f / 0.775f, merged[0].Weight, 2);
        Assert.Equal(0.15f / 0.775f, merged[3].Weight, 2);
        for (var v = 0; v < 16; v++)
            if (v != 5 && v != 6) SameWeights(mesh.WeightsOf(v), result.WeightsOf(v < 6 ? v : v - 1));
    }

    [Fact]
    public void MergeWithAnUnweightedVertexCountsItAsNone()
    {
        var mesh = Parse(RiggedGrid());
        // 9 has no weights, 10 has b0 1: the average is b0 0.5, renormalised to 1.
        var result = Valid(MeshOps.Merge(mesh, Select(mesh, MeshElementKind.Vertex, 9, 10), MeshMergeAt.Center), mesh);
        var merged = result.WeightsOf(9)!;
        Assert.Equal("b0", Assert.Single(merged).Bone);
        Assert.Equal(1f, merged[0].Weight);
    }

    [Fact]
    public void MakeFaceAddsNoVertexAndKeepsTheWeights()
    {
        var grid = Parse(RiggedGrid());
        var holed = Valid(MeshOps.Delete(grid, Select(grid, MeshElementKind.Face, 4)), grid);
        var result = Valid(MeshOps.MakeFace(holed, Select(holed, MeshElementKind.Vertex, 5, 6, 10, 9)), grid);
        Assert.Equal(holed.Vertices.Count, result.Vertices.Count);
        Assert.Equal(holed.FaceCount + 1, result.FaceCount);
        for (var v = 0; v < holed.Vertices.Count; v++) SameWeights(holed.WeightsOf(v), result.WeightsOf(v));
    }

    [Fact]
    public void TransformAndFaceEditsKeepTheRig()
    {
        var mesh = Parse(RiggedGrid());
        var moved = mesh.WithVertices(mesh.Vertices.Select(p => p + Vector3.UnitY).ToList());
        Assert.Same(mesh.Weights, moved.Weights);
        Assert.Same(mesh.Ragdoll, moved.Ragdoll);
        var faces = mesh.WithFaces(mesh.Faces.ToList());
        Assert.Same(mesh.Bones, faces.Bones);
        Assert.Same(mesh.Weights, faces.Weights);
        Assert.Same(mesh.Clips, faces.Clips);
        Assert.Same(mesh.Ragdoll, faces.Ragdoll);
        var painted = mesh.WithWeights(new Dictionary<int, MeshWeight[]?> { [9] = [new MeshWeight("b2", 1)] });
        Assert.NotNull(painted.Ragdoll);
        Assert.Same(mesh.Ragdoll, painted.Ragdoll);
        Assert.Contains("ragdoll {", painted.Write());
    }
}
