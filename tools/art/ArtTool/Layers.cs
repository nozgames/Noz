//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  layer:outer, layer:lining, layer:2: what of a limb or the trunk is seen, and what lies under it, where all of it is one part and no plane has a name.
//  From the middle of a face away from its bone: how many sheets lie over it. The first from outside is `outer`, the next that looks out
//  is 2, and so on; what looks in is the lining of the sheet right over it; `inner` is all that has one over it.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Layers
{
    private const float Reach = 0.08f;                  // m: what lies farther out is no cloth over it but another limb

    private static readonly ConditionalWeakTable<MeshFile, Layers> Known = [];
    private readonly int[] _of;                         // of a face: 0 not known, 1 the outermost, 2 under it ..; below 0 the lining of that one

    public static Layers Of(MeshFile mesh) => Known.GetValue(mesh, m => new Layers(m));

    public Func<int, bool> Means(string term, string value)
    {
        var all = value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(one => one.ToLowerInvariant() switch
        {
            "outer" => (Func<int, bool>)(f => _of[f] is 0 or 1),
            "inner" => f => _of[f] is < 0 or > 1,
            "lining" => f => _of[f] < 0,
            var n when int.TryParse(n, out var k) && k is >= 1 and <= 9 => f => _of[f] == k || k == 1 && _of[f] == 0,
            _ => throw new ArtException($"`{term}`: a layer is outer, inner (all that has another over it), lining (what looks in), or its number from outside, 2"),
        }).ToArray();
        return all.Length > 0 ? f => all.Any(a => a(f)) : throw new ArtException($"`{term}`: which? layer:outer, layer:inner, layer:lining, layer:2");
    }

    // Of each bone with more than one, in the words that name them. "": nothing lies over anything.
    public static string Said(MeshFile mesh)
    {
        var (its, faces) = (Of(mesh)._of, mesh.Faces.ToArray());
        var said = Enumerable.Range(0, faces.Length).GroupBy(f => Most(mesh, faces[f]) ?? "").Where(g => g.Key.Length > 0).Select(g =>
        {
            var (lining, deep) = (g.Count(f => its[f] < 0), g.Where(f => its[f] > 1).GroupBy(f => its[f]).OrderBy(d => d.Key).ToArray());
            return (Bone: MeshWhole.LastOf(g.Key), Under: lining + deep.Sum(d => d.Count()), Says: $"{MeshWhole.LastOf(g.Key)} outer {g.Count(f => its[f] is 0 or 1)}{(lining > 0 ? $", lining {lining}" : "")}{string.Concat(deep.Select(d => $", {d.Key} {d.Count()}"))}");
        }).Where(b => b.Under >= 12).OrderByDescending(b => b.Under).ToArray();
        return said.Length == 0 ? "" : $"layers, in faces by the bone they hang on: {string.Join("; ", said.Take(12).Select(s => s.Says))}{(said.Length > 12 ? $" and {said.Length - 12} bones more" : "")}. In a step: `island:x,y,z` or `box:..` with `layer:lining`, `layer:outer`, `layer:2`";
    }

    // Where a last bone ends: the way it points, or straight on where that is back up its own limb.
    public static Vector3 Tip(MeshBone bone, MeshBone? above)
    {
        var on = Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone));
        if (above != null && Vector3.Distance(bone.Head, above.Head) > 1e-4f && Vector3.Normalize(bone.Head - above.Head) is var way && Vector3.Dot(on, way) < -0.5f) on = way;
        return bone.Head + on * bone.Length;
    }

    private static string? Most(MeshFile mesh, MeshFace face) => face.Vertices.SelectMany(v => mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).MaxBy(g => g.Sum(w => w.Weight))?.Key;

    private Layers(MeshFile mesh)
    {
        MeshFace[] all = [.. mesh.Faces];
        _of = new int[all.Length];
        if (mesh.Bones.Count == 0 || all.Length == 0) return;
        var bones = mesh.Bones.ToDictionary(b => b.Name, StringComparer.Ordinal);
        // To the next joint, whichever way the bone itself points.
        var next = mesh.Bones.Where(b => b.Parent != null).ToLookup(b => b.Parent!, StringComparer.Ordinal);
        var ends = bones.Values.ToDictionary(b => b.Name, b => next[b.Name].Count() == 1 ? next[b.Name].First().Head : Tip(b, b.Parent != null ? bones.GetValueOrDefault(b.Parent) : null), StringComparer.Ordinal);
        var most = all.Select(f => Most(mesh, f) is { } name && bones.ContainsKey(name) ? name : null).ToArray();
        var (middles, normals) = (all.Select(f => Choice.Middle(mesh, f)).ToArray(), all.Select(f => MeshFile.IsFaceUsable(f, mesh.Vertices.Count) ? Choice.Normal(mesh, f) : Vector3.Zero).ToArray());
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < all.Length; f++)
            if (normals[f] != Vector3.Zero)
                for (var (v, k) = (all[f].Vertices, 1); k + 1 < v.Length; k++) { corners.AddRange([v[0], v[k], v[k + 1]]); of.Add(f); }
        var tree = new MeshRayTree(mesh.Vertices, corners, of);
        // One limb: the bone above or below, or one beside it from the same.
        bool Beside(string a, string b) => a == b || bones[a].Parent == b || bones[b].Parent == a || bones[a].Parent != null && bones[a].Parent == bones[b].Parent || bones[a].Parent is { } up && bones.TryGetValue(up, out var u) && u.Parent == b || bones[b].Parent is { } over && bones.TryGetValue(over, out var o) && o.Parent == a;
        Parallel.For(0, all.Length, f =>
        {
            if (most[f] is not { } bone || normals[f] == Vector3.Zero) return;
            var (from, along) = (bones[bone].Head, ends[bone] - bones[bone].Head);
            var on = from + along * Math.Clamp(Vector3.Dot(middles[f] - from, along) / MathF.Max(along.LengthSquared(), 1e-8f), 0f, 1f);
            var way = middles[f] - on;
            // What lies flat on the line has no outside but its own.
            way = way.LengthSquared() > 1e-8f ? Vector3.Normalize(way) : normals[f];
            var looks = Vector3.Dot(normals[f], way);
            var (over, d) = (0, 2e-4f);
            for (var n = 0; n < 24 && d < Reach && tree.Raycast(middles[f] + way * d, way, Reach - d, out var hit, out var face, out var front); n++)
            {
                d += hit + 1e-4f;
                if (!front && face != f && most[face] is { } its && Beside(bone, its)) over++;
            }
            _of[f] = looks < -0.2f && over > 0 ? -over : over + 1;
        });
        // A face alone among others is of theirs.
        var edges = Choice.Edges(all);
        for (var pass = 0; pass < 2; pass++)
        {
            var now = (int[])_of.Clone();
            for (var f = 0; f < all.Length; f++)
            {
                if (normals[f] == Vector3.Zero) continue;
                var beside = Enumerable.Range(0, all[f].Vertices.Length).SelectMany(k => edges[MeshTopology.Key(all[f].Vertices[k], all[f].Vertices[(k + 1) % all[f].Vertices.Length])]).Where(o => o != f && Vector3.Dot(normals[o], normals[f]) > 0.3f).Select(o => _of[o]).ToArray();
                if (beside.Length >= 2 && beside.GroupBy(o => o).MaxBy(g => g.Count()) is { } many && many.Key != _of[f] && many.Count() * 3 > beside.Length * 2) now[f] = many.Key;
            }
            Array.Copy(now, _of, now.Length);
        }
    }
}
