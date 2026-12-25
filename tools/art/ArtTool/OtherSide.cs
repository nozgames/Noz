//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `both=on` finds over the middle and what it doesn't: named with number and place, never passed over in silence.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // The first places of these faces, three at most.
    private string Places(IEnumerable<int> faces)
    {
        var all = Mesh.Faces.ToArray();
        return string.Join(", ", Spots(faces.Select(f => all[f].Vertices[0]).Distinct(), 3).Select(s => s.Said[s.Said.IndexOf("near:", StringComparison.Ordinal)..]));
    }

    // Where the halves are cut otherwise: which of the named faces nothing over there lies on.
    private void Lonely(bool[] named, int[] without, bool[] result)
    {
        var (all, middle, across) = (Mesh.Faces.ToArray(), MeshMiddle.Of(Mesh.Vertices), new Vector3(-1f, 1f, 1f));
        var tree = Tree(all, result);
        int[] alone = [.. without.Where(f =>
        {
            var (at, way) = (Choice.Middle(Mesh, all[f]) * across + new Vector3(2f * middle, 0f, 0f), Choice.Normal(Mesh, all[f]) * across);
            return way != Vector3.Zero && !new[] { way, -way }.Any(n => tree.Raycast(at + n * 1e-4f, -n, 0.01f, out _, out var hit) && Vector3.Dot(Choice.Normal(Mesh, all[hit]), way) > 0.5f);
        })];
        if (alone.Length > 0) _besides += $"; {Of(alone.Length, "faces")} without a twin on the other side, done on this one alone: {Check.Listed(alone, 12)}, {Places(alone)}";
    }

    // For what changes planes and colours: a twin is one of the same colour and of the plane that lies opposite: the same, or
    // the one most of this plane's faces have over there. A belt or a bandage over the other arm is none.
    private bool[] OneLook(bool[] named, bool[] result)
    {
        var (all, twins, middle) = (Mesh.Faces.ToArray(), Twins(), MeshMiddle.Of(Mesh.Vertices));
        var byCorners = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var f = 0; f < all.Length; f++) byCorners.TryAdd(string.Join(' ', all[f].Vertices.Order()), f);
        int Twin(int f) => all[f].Vertices.All(v => (uint)v < (uint)twins.Length && twins[v] >= 0) && byCorners.TryGetValue(string.Join(' ', all[f].Vertices.Select(v => twins[v]).Order()), out var twin) ? twin : -1;
        // Of each plane named, the one opposite, by the faces of the whole plane.
        var planes = Numbers(named).Select(f => all[f].Plane).ToHashSet(StringComparer.Ordinal);
        var opposite = Enumerable.Range(0, all.Length).Where(f => planes.Contains(all[f].Plane)).Select(f => (f, Twin: Twin(f))).Where(p => p.Twin >= 0)
            .GroupBy(p => all[p.f].Plane, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.GroupBy(p => all[p.Twin].Plane, StringComparer.Ordinal).MaxBy(o => o.Count())!.Key, StringComparer.Ordinal);
        var kept = (bool[])result.Clone();
        var left = new List<int>();
        for (var f = 0; f < all.Length; f++)
        {
            if (!result[f] || named[f]) continue;
            var from = Twin(f);
            if (from < 0 || !named[from])
            {
                // Cut otherwise there: the named one it lies on.
                var at = Choice.Middle(Mesh, all[f]);
                from = Choice.Nearest(Mesh, all, at with { X = 2f * middle - at.X }, o => named[o]).Face;
            }
            if (from < 0 || all[f].Gradient == all[from].Gradient && (all[f].Plane == all[from].Plane || all[f].Plane == opposite.GetValueOrDefault(all[from].Plane, all[f].Plane))) continue;
            kept[f] = false;
            left.Add(f);
        }
        if (left.Count > 0)
            _besides += $"; {Of(left.Count, "faces")} on the other side {(left.Count > 1 ? "are" : "is")} of another plane or colour and {(left.Count > 1 ? "stay" : "stays")}: {Check.Listed(left, 12)} ({Look.Few([.. left.Select(f => $"{(all[f].Plane.Length > 0 ? all[f].Plane + ", " : "")}{all[f].Gradient}").Distinct()], 4)}); meant too, name them";
        return kept;
    }
}
