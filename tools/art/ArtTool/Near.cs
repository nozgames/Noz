//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where two states of a mesh differ, at rest: the triangles only one of them has, by all that goes into them (place, light, colour,
//  weights), and what lies so near them that they may cover it, show it or draw it along. A look that is told of it goes over these
//  faces, and takes each place whole that has one of them: so it is told in the words, and with the size, it has when all is looked at.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Near
{
    public const float Reach = 0.03f;                   // of the height, 5 cm on a person: so far a cloth slides over what is under it (Under)

    public readonly bool[] Faces;                       // of the mesh, those near
    public readonly bool[] Other;                       // ... and those the other state has not
    public readonly float[] Shares;                     // of its bones, how much hangs on each of what the other has not
    public readonly string Key;

    private Near(Model model, HashSet<(int, int, int)> cells, List<int[]> changed, float cell)
    {
        var count = model.Whole.Mesh.FaceCount;
        (Faces, Other, Shares) = (new bool[count], new bool[count], new float[model.Rigged ? model.Skeleton.JointCount : 0]);
        var surfaces = model.Pose();
        for (var s = 0; s < surfaces.Count; s++)
        {
            var (vertices, indices, faces) = (surfaces[s].Vertices, surfaces[s].Indices, surfaces[s].Faces);
            for (var t = 0; t < indices.Length / 3; t++)
                if (faces != null && (uint)faces[t] < (uint)count && !Faces[faces[t]]) Faces[faces[t]] = Cells(vertices, indices, t, cell, 0).Any(cells.Contains);
            foreach (var t in changed[s]) if (faces != null && (uint)faces[t] < (uint)count) Other[faces[t]] = true;
        }
        if (Hung(model, surfaces) is { } mesh)
            foreach (var t in changed[0])
                for (var e = 0; e < 3; e++)
                {
                    ref readonly var v = ref mesh.Vertices[mesh.Indices[t * 3 + e]];
                    for (var k = 0; k < 4; k++) if (v.GetJoint(k) < Shares.Length) Shares[v.GetJoint(k)] += v.Weights[k];
                }
        Key = new KeyOf().Add(Faces).Done.ToString();
    }

    public bool Has(int face) => (uint)face < (uint)Faces.Length && Faces[face];

    public static (Near Before, Near After) Of(Model before, Model after)
    {
        var ids = new Dictionary<Corner, int>();
        var (old, now) = (Triangles(before, ids), Triangles(after, ids));
        var (gone, come) = (Without(old, now), Without(now, old));
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(after.Pose())) box = box.With(p);
        foreach (var p in Stage.PointsOf(before.Pose())) box = box.With(p);
        var cell = MathF.Max(Reach * box.Size.Y, 1e-3f);
        var cells = new HashSet<(int, int, int)>();
        foreach (var (model, changed) in new[] { (before, gone), (after, come) })
        {
            var surfaces = model.Pose();
            for (var s = 0; s < surfaces.Count; s++) foreach (var t in changed[s]) cells.UnionWith(Cells(surfaces[s].Vertices, surfaces[s].Indices, t, cell, 1));
        }
        return (new Near(before, cells, gone, cell), new Near(after, cells, come, cell));
    }

    // What lies so far round a place, at rest.
    public static Near Round(Model model, Vector3 at, float reach)
    {
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(model.Pose())) box = box.With(p);
        var (cell, cells) = (MathF.Max(Reach * box.Size.Y, 1e-3f), new HashSet<(int, int, int)>());
        var (low, high) = ((at - new Vector3(reach)) / cell, (at + new Vector3(reach)) / cell);
        for (var x = (int)MathF.Floor(low.X); x <= (int)MathF.Floor(high.X); x++)
            for (var y = (int)MathF.Floor(low.Y); y <= (int)MathF.Floor(high.Y); y++)
                for (var z = (int)MathF.Floor(low.Z); z <= (int)MathF.Floor(high.Z); z++) cells.Add((x, y, z));
        return new Near(model, cells, [.. model.Pose().Select(_ => Array.Empty<int>())], cell);
    }

    private readonly record struct Corner(Vector3 Position, Vector3 Normal, Vector2 At, Vector4 Colour, Vector4 Weights, int Joints, uint NormalJoints, uint NormalWeights);

    // The skin that the first surface is, if it is that as it stands.
    private static SkinnedMesh? Hung(Model model, List<Surface> surfaces) => model.Rigged && surfaces.Count > 0 && ReferenceEquals(surfaces[0].Indices, model.Skeleton.Indices) ? model.Skeleton : null;

    // Of each surface its triangles, each by its corners' numbers in their order round it.
    private static List<(int, int, int)[]> Triangles(Model model, Dictionary<Corner, int> ids)
    {
        var (surfaces, all) = (model.Pose(), new List<(int, int, int)[]>());
        var mesh = Hung(model, surfaces);
        for (var s = 0; s < surfaces.Count; s++)
        {
            var (vertices, indices) = (surfaces[s].Vertices, surfaces[s].Indices);
            var its = new int[vertices.Length];
            for (var i = 0; i < its.Length; i++)
            {
                ref readonly var v = ref vertices[i];
                var corner = new Corner(v.Position, v.Normal, v.TexCoord0, v.Color0, default, 0, 0, 0);
                if (s == 0 && mesh != null)
                {
                    ref readonly var h = ref mesh.Vertices[i];
                    corner = corner with { Weights = h.Weights, Joints = h.GetJoint(0) | h.GetJoint(1) << 8 | h.GetJoint(2) << 16 | h.GetJoint(3) << 24, NormalJoints = h.NormalJoints, NormalWeights = h.NormalWeights };
                }
                if (!ids.TryGetValue(corner, out its[i])) ids[corner] = its[i] = ids.Count;
            }
            var triangles = new (int, int, int)[indices.Length / 3];
            for (var t = 0; t < triangles.Length; t++)
            {
                var (a, b, c) = (its[indices[t * 3]], its[indices[t * 3 + 1]], its[indices[t * 3 + 2]]);
                triangles[t] = a <= b && a <= c ? (a, b, c) : b <= c ? (b, c, a) : (c, a, b);
            }
            all.Add(triangles);
        }
        return all;
    }

    // Of each surface those that the other has nowhere, by their numbers; of one that is there twice and once in the other, one.
    private static List<int[]> Without(List<(int, int, int)[]> of, List<(int, int, int)[]> other)
    {
        var there = new Dictionary<(int, int, int), int>();
        foreach (var t in other.SelectMany(o => o)) there[t] = there.GetValueOrDefault(t) + 1;
        var left = new List<int[]>();
        foreach (var its in of)
        {
            var some = new List<int>();
            for (var t = 0; t < its.Length; t++) if (there.GetValueOrDefault(its[t]) is > 0 and var n) there[its[t]] = n - 1; else some.Add(t);
            left.Add([.. some]);
        }
        return left;
    }

    private static IEnumerable<(int, int, int)> Cells(MeshVertex3D[] vertices, uint[] indices, int t, float cell, int round)
    {
        var (a, b, c) = (vertices[indices[t * 3]].Position, vertices[indices[t * 3 + 1]].Position, vertices[indices[t * 3 + 2]].Position);
        var (low, high) = (Vector3.Min(a, Vector3.Min(b, c)) / cell, Vector3.Max(a, Vector3.Max(b, c)) / cell);
        for (var x = (int)MathF.Floor(low.X) - round; x <= (int)MathF.Floor(high.X) + round; x++)
            for (var y = (int)MathF.Floor(low.Y) - round; y <= (int)MathF.Floor(high.Y) + round; y++)
                for (var z = (int)MathF.Floor(low.Z) - round; z <= (int)MathF.Floor(high.Z) + round; z++) yield return (x, y, z);
    }
}
