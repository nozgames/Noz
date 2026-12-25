//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The weights a whole plane's normal turns by, in a rigged mesh lit by its islands (docs/MeshFormat.md "Island
//  normals"): the mean of its corners', each face's by its area at rest, the four largest made to sum 1. All corners
//  of an island have one normal at rest and one such set, so they have one in every pose, and the plane one tone.
//  Worked out from the islands at each import and in the mesh editor; nothing of it is in a .mesh.
//
//  A strength between 0 and 1 mixes a vertex's own weights with the island's by as much as its normal was mixed
//  (MeshIslands.Blend). An island that faces no way (a ring) is lit round, corner by corner, and has no such set.
//
//  On: the project's `[mesh] island_weights = mean` (EditorConfig.IslandWeights), off by default, or what a command or
//  a test set. Off, no mesh changes by a byte.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class IslandWeights
{
    private static bool? _on;
    public static bool On
    {
        get => _on ?? Project.Config?.IslandWeights ?? false;
        set => _on = value;
    }

    // Back to the project's setting (a test's or a command's own value dropped).
    public static void Reset() => _on = null;

    // Whether the import of this mesh asks for them: rigged, and lit by its islands.
    public static bool For(MeshFile mesh) => On && mesh.IsRigged && mesh.FaceIslands() != null;

    // Which islands have a set, and what each is the mean of. positions: at rest. Null: none has.
    public static IslandShares? Shares(MeshIslandSet? islands, ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices)
    {
        if (islands == null) return null;
        var normals = MeshNormals.IslandNormals(islands, positions, faceVertices);
        var face = new int[faceVertices.Count];
        var corners = new List<(int, int, float)>();
        for (var f = 0; f < face.Length; f++)
        {
            face[f] = islands.Face[f] is >= 0 and var island && islands.Strength[f] > 0f && normals[island] != Vector3.Zero ? island : -1;
            if (face[f] < 0) continue;
            var v = faceVertices[f];
            var area = MeshNormals.Newell(positions, v).Length() / v.Length;
            foreach (var vertex in v) corners.Add((face[f], vertex, area));
        }
        return corners.Count == 0 ? null : new IslandShares(face, islands.Count, islands.Strength, [.. corners]);
    }

    // The set of each drawn vertex, joints and weights as SkinnedVertex3D has them (0, 0: none), of one of whose faces is
    // `faces` and whose source vertex `sources` (the import, the editor's surface). joints, weights: the source vertices' (Rig).
    public static (uint Joints, uint Weights)[] Sets(IslandShares shares, IReadOnlyList<int> faces, IReadOnlyList<int> sources, int[] joints, Vector4[] weights)
    {
        var sums = new float[shares.Count][];
        foreach (var (island, vertex, area) in shares.Corners) Add(sums[island] ??= new float[SkinnedMesh.MaxJoints], joints, weights, vertex, area);
        var packed = new (uint, uint)[shares.Count];
        for (var i = 0; i < sums.Length; i++)
        {
            if (sums[i] is not { } sum) continue;
            var total = sum.Sum();
            if (total > 0f)
                for (var j = 0; j < sum.Length; j++) sum[j] /= total;
            packed[i] = Pack(sum);
        }
        var sets = new (uint, uint)[faces.Count];
        float[]? mixed = null;
        for (var i = 0; i < sets.Length; i++)
        {
            var island = faces[i] >= 0 ? shares.Face[faces[i]] : -1;
            if (island < 0) continue;
            sets[i] = packed[island];
            if (shares.Strength[faces[i]] is not (< 1f and var strength)) continue;
            Array.Clear(mixed ??= new float[SkinnedMesh.MaxJoints]);
            Add(mixed, joints, weights, sources[i], 1f - strength);
            for (var j = 0; j < mixed.Length; j++) mixed[j] += sums[island][j] * strength;
            sets[i] = Pack(mixed);
        }
        return sets;
    }

    private static void Add(float[] sum, int[] joints, Vector4[] weights, int vertex, float amount)
    {
        for (var k = 0; k < 4; k++) sum[joints[vertex * 4 + k]] += weights[vertex][k] * amount;
    }

    // The four largest as bytes that sum to 255, the largest first (0, 0: nothing weighs).
    public static (uint Joints, uint Weights) Pack(ReadOnlySpan<float> set)
    {
        Span<int> best = [-1, -1, -1, -1];
        for (var j = 0; j < set.Length; j++)
        {
            if (!(set[j] > 0f)) continue;
            for (var k = 0; k < 4; k++)
            {
                if (best[k] >= 0 && set[best[k]] >= set[j]) continue;
                for (var m = 3; m > k; m--) best[m] = best[m - 1];
                best[k] = j;
                break;
            }
        }
        if (best[0] < 0) return (0, 0);
        var total = 0f;
        foreach (var j in best) total += j >= 0 ? set[j] : 0f;
        // Rounded down, then the units left go to the largest remainders.
        Span<int> bytes = stackalloc int[4];
        Span<float> rest = stackalloc float[4];
        var left = 255;
        for (var k = 0; k < 4; k++)
        {
            var share = best[k] >= 0 ? set[best[k]] / total * 255f : 0f;
            bytes[k] = (int)share;
            rest[k] = best[k] >= 0 ? share - bytes[k] : -1f;
            left -= bytes[k];
        }
        for (; left > 0; left--)
        {
            var most = 0;
            for (var k = 1; k < 4; k++)
                if (rest[k] > rest[most]) most = k;
            bytes[most]++;
            rest[most] -= 1f;
        }
        uint joints = 0, weights = 0;
        for (var k = 0; k < 4; k++)
        {
            if (bytes[k] == 0) continue;
            joints |= (uint)best[k] << (8 * k);
            weights |= (uint)bytes[k] << (8 * k);
        }
        return (joints, weights);
    }
}

// Face: each face's island where that has a set of weights, else -1. Corners: every corner of such a face, by its source vertex.
public sealed record IslandShares(int[] Face, int Count, float[] Strength, (int Island, int Vertex, float Area)[] Corners);
