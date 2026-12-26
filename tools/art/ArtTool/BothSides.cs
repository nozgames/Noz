//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether what a step is for lies on the other side too, in the same place and hanging the same: then the step is for both, or it makes the two unlike.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class BothSides
{
    private const float Place = 0.0015f, Hangs = 0.9f, Most = 0.9f;   // m; of the weights; of the points

    public static bool Are(MeshFile mesh, IEnumerable<int> vertices)
    {
        int[] its = [.. vertices.Distinct()];
        if (its.Length == 0 || mesh.Bones.Count == 0) return false;
        var (sides, across) = (MeshBone.SidesOf(mesh.Bones), 2f * MeshMiddle.Of(mesh.Vertices));
        bool Alike(int v, int other)
        {
            var theirs = mesh.WeightsOf(other) ?? [];
            return (mesh.WeightsOf(v) ?? []).Sum(w => sides.Find(w.Bone) is >= 0 and var at && sides.Turn(at) is >= 0 and var turned ? MathF.Min(w.Weight, theirs.Where(o => o.Bone == mesh.Bones[turned].Name).Sum(o => o.Weight)) : 0f) >= Hangs;
        }
        var found = its.Count(v =>
        {
            var there = mesh.Vertices[v] with { X = across - mesh.Vertices[v].X };
            for (var o = 0; o < mesh.Vertices.Count; o++) if (Vector3.DistanceSquared(mesh.Vertices[o], there) < Place * Place && Alike(v, o)) return true;
            return false;
        });
        return found >= its.Length * Most;
    }
}
