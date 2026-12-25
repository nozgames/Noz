//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Corners that hang on a bone of the other side: the left sleeve on the right shoulder's cap. `edit` says it of what its
//  steps weighted so. Near the middle both sides rightly have a share, and there each corner still has as much on its
//  own side's bone: held to that, no approved character has one.
//

using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Astray
{
    private const float More = 0.1f;            // of a corner's weight: how much more on the other side's bone than on its pair
    private const float Middle = 0.005f;        // of the height: nearer to the middle a corner is of neither side

    // A vertex a place, and the bone.
    public static List<(int Vertex, string Bone)> Of(MeshFile mesh, Sides sides)
    {
        var found = new List<(int Vertex, string Bone)>();
        if (mesh.Vertices.Count == 0) return found;
        var middle = MeshMiddle.Of(mesh.Vertices);
        var off = Middle * (mesh.Vertices.Max(p => p.Y) - mesh.Vertices.Min(p => p.Y));
        var seen = new HashSet<Vector3>();
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            var x = mesh.Vertices[v].X - middle;
            if (MathF.Abs(x) <= off || mesh.WeightsOf(v) is not { Length: > 0 } weights) continue;
            var sum = weights.Sum(w => w.Weight);
            foreach (var (bone, weight) in weights.OrderByDescending(w => w.Weight).Select(w => (w.Bone, w.Weight)))
            {
                if (sides.Find(bone) is not (>= 0 and var b) || sides.Side(b) * x >= 0f) continue;
                var pair = sides.Other(bone);
                if (weight - weights.Where(w => w.Bone == pair).Sum(w => w.Weight) <= More * sum) continue;
                if (seen.Add(mesh.Vertices[v])) found.Add((v, bone));
                break;
            }
        }
        return found;
    }

    // Of what the steps made of it, what wasn't so before them. Null: nothing.
    public static string? Told(MeshFile before, MeshFile now, Sides sides)
    {
        if (Alike(before, now) || Of(now, sides) is not { Count: > 0 } all) return null;
        var had = Of(before, sides).Select(f => (before.Vertices[f.Vertex], f.Bone)).ToHashSet();
        var found = all.Where(f => !had.Contains((now.Vertices[f.Vertex], f.Bone))).ToArray();
        if (found.Length == 0) return null;
        var bones = found.GroupBy(f => f.Bone).OrderByDescending(g => g.Count()).ToArray();
        return $"{found.Length} {(found.Length == 1 ? "corner now hangs" : "corners now hang")} on a bone of the other side: "
            + string.Join(", ", bones.Take(5).Select(g => FormattableString.Invariant($"{g.Count()} on {MeshWhole.LastOf(g.Key)} (instead of {MeshWhole.LastOf(sides.Other(g.Key)!)}) about {Middling(now, g.Select(f => f.Vertex))}")))
            + (bones.Length > 5 ? $" and {bones.Length - 5} more bones" : "");
    }

    // The one of them nearest to their mean: a place that is on the mesh.
    private static string Middling(MeshFile mesh, IEnumerable<int> vertices)
    {
        Vector3[] at = [.. vertices.Select(v => mesh.Vertices[v])];
        var mean = at.Aggregate(Vector3.Zero, (a, b) => a + b) / at.Length;
        var p = at.MinBy(a => Vector3.DistanceSquared(a, mean));
        return FormattableString.Invariant($"{p.X:0.###},{p.Y:0.###},{p.Z:0.###}");
    }

    private static bool Alike(MeshFile a, MeshFile b)
    {
        if (a.Vertices.Count != b.Vertices.Count) return false;
        for (var v = 0; v < a.Vertices.Count; v++)
            if (!(a.WeightsOf(v) ?? []).SequenceEqual(b.WeightsOf(v) ?? [])) return false;
        return true;
    }
}
