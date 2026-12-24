//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Islands: faces joined through edges that aren't sharp, and the one normal an island's corners share
//  (`island_normals`, docs/MeshFormat.md "Island normals"). Plain arrays, no references: the import
//  and the editor's surface (MeshNormals) and MeshConvert (its pictures, its list of islands) use this code.
//
//  An edge joins its two faces when it has exactly two usable faces, both smooth, is not in `sharp` (marked) and `joins`, when given, says yes (the smooth angle).
//  That is the rule of a smooth corner's fan (MeshNormals.Fans), walked over the whole mesh in place of one
//  vertex. A flat face, or one with a sharp edge all round, is an island alone.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshIslands
{
    // Each face's island, numbered as first met in face order; -1 for a face that can't be drawn.
    public static int[] Find(IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth, IReadOnlyList<bool> usable,
        HashSet<(int, int)> sharp, Func<int, int, bool>? joins, out int count)
    {
        var parent = new int[faceVertices.Count];
        for (var f = 0; f < parent.Length; f++) parent[f] = f;
        int Root(int f)
        {
            while (parent[f] != f) f = parent[f] = parent[parent[f]];
            return f;
        }
        // The first two faces of each edge, and how many it has.
        var edges = new Dictionary<(int, int), (int A, int B, int Count)>();
        for (var f = 0; f < faceVertices.Count; f++)
        {
            if (!usable[f]) continue;
            var v = faceVertices[f];
            for (var k = 0; k < v.Length; k++)
            {
                var key = Key(v[k], v[(k + 1) % v.Length]);
                edges[key] = edges.TryGetValue(key, out var e) ? (e.A, e.Count == 1 ? f : e.B, e.Count + 1) : (f, -1, 1);
            }
        }
        foreach (var (key, (a, b, faces)) in edges)
        {
            if (faces != 2 || !smooth[a] || !smooth[b] || sharp.Contains(key) || (joins != null && !joins(a, b))) continue;
            int x = Root(a), y = Root(b);
            if (x != y) parent[Math.Max(x, y)] = Math.Min(x, y);
        }
        var island = new int[parent.Length];
        count = 0;
        for (var f = 0; f < island.Length; f++)
            island[f] = !usable[f] ? -1 : Root(f) is var root && root == f ? count++ : island[root];
        return island;
    }

    // Each island's area vector: the sum of its faces' (`areas`: MeshNormals.Newell, twice the face's area long),
    // so its direction is the average of the faces' normals weighted by area; and the sum of the lengths.
    public static (Vector3 Sum, float Area)[] Sums(ReadOnlySpan<int> island, int count, ReadOnlySpan<Vector3> areas)
    {
        var sums = new (Vector3 Sum, float Area)[count];
        for (var f = 0; f < island.Length; f++)
            if (island[f] >= 0) sums[island[f]] = (sums[island[f]].Sum + areas[f], sums[island[f]].Area + areas[f].Length());
        return sums;
    }

    // An island's normal; zero when its faces cancel out (a closed form, a ring): nothing to face.
    public static Vector3 Normal((Vector3 Sum, float Area) sum) =>
        sum.Sum.Length() > 1e-4f * sum.Area ? Vector3.Normalize(sum.Sum) : Vector3.Zero;

    // A corner's normal with `strength` of its island's in it: 0 the corner's own, 1 the island's.
    public static Vector3 Blend(Vector3 corner, Vector3 island, float strength)
    {
        if (strength <= 0f || island == Vector3.Zero) return corner;
        if (strength >= 1f) return island;
        var mixed = Vector3.Lerp(corner, island, strength);
        return mixed.LengthSquared() > 1e-12f ? Vector3.Normalize(mixed) : island;
    }

    public static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
}
