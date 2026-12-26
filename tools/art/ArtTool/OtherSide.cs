//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What `both=on` finds over the middle and what it doesn't: named with number and place, never passed over in silence.
//

using System.Numerics;
using MeshConvert.Body;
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

    // What a copy takes the place of: where the other side's outline is the mirrored one of these faces, all that lies inside it, however
    // its faces are cut (whole); else those that lie alike, and what is left between them is named.
    private bool[] Enclosed(bool[] faces, bool[] alike, Func<int, bool> there, out bool whole)
    {
        var (all, twins, at) = (Mesh.Faces.ToArray(), Twins(), new List<List<int>>());
        var place = Blame.Weld(Mesh, at);
        var edges = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < all.Length; f++)
            foreach (var edge in Around(f)) (edges.TryGetValue(edge, out var its) ? its : edges[edge] = []).Add(f);
        var (wall, middle) = (new HashSet<(int, int)>(), MeshMiddle.Of(Mesh.Vertices));
        whole = true;
        foreach (var (edge, its) in edges)
        {
            if (its.All(f => faces[f]) || !its.Any(f => faces[f])) continue;
            var (a, b) = (twins[at[edge.Item1][0]], twins[at[edge.Item2][0]]);
            if (a < 0 || b < 0) whole = false; else wall.Add(MeshTopology.Key(place[a], place[b]));
        }
        var inside = Enumerable.Range(0, all.Length).Select(f => alike[f] && !faces[f] && there(f)).ToArray();
        // None alike: of the faces along that outline those that lie before these ones and not before what is beside them.
        if (whole && !inside.Contains(true))
            foreach (var f in wall.SelectMany(e => edges[e]).Where(there).Distinct())
                inside[f] = Choice.Nearest(Mesh, all, Choice.Middle(Mesh, all[f]) is var m ? m with { X = 2f * middle - m.X } : default, o => !there(o)).Face is >= 0 and var before && faces[before];
        var open = new Queue<int>(Numbers(inside));
        while (whole && open.TryDequeue(out var f))
            foreach (var edge in Around(f))
                if (!wall.Contains(edge)) foreach (var next in edges[edge]) if (!inside[next] && !faces[next] && there(next)) { inside[next] = true; open.Enqueue(next); }
        float Large(bool[] which) => Numbers(which).Sum(f => Choice.Area(Mesh, all[f]).Length());
        whole &= Large(inside) is var size && size > 0.5f * Large(faces) && size < 1.5f * Large(faces);
        if (whole) return inside;
        int[] left = [.. Enumerable.Range(0, all.Length).Where(f => !alike[f] && !faces[f] && there(f) && Around(f).Any(e => edges[e].Any(n => alike[n] && !faces[n]))
            && Choice.Nearest(Mesh, all, Choice.Middle(Mesh, all[f]) is var m ? m with { X = 2f * middle - m.X } : default, o => faces[o]).Distance < 0.005f)];
        if (left.Length > 0) _besides += $"; {Of(left.Length, "faces")} there that lie otherwise than these stay beside the copy: {Check.Listed(left, 12)}, {Places(left)}: `delete` what is too much";
        return alike;

        IEnumerable<(int, int)> Around(int f)
        {
            var v = all[f].Vertices;
            for (var k = 0; k < v.Length; k++) yield return MeshTopology.Key(place[v[k]], place[v[(k + 1) % v.Length]]);
        }
    }

    // Where a skeleton's two sides are no mirror images, a mirrored mitten lies beside its joints: it is laid on the other side's bones, each
    // corner as its weights say. Not where its edge joins what is there, which it would tear off, nor where the surface was the same on both
    // sides however the bones are: that is only told. bones=on, bones=off say it. there: whether a corner has its image already.
    private Func<int, Vector3, Vector3>? OntoBones(Words words, bool[] faces, Func<int, bool> there)
    {
        const float Unlike = 0.002f, Least = 0.05f;
        var middle = MeshMiddle.Of(Mesh.Vertices);
        var way = new Dictionary<string, (Vector3 From, Vector3 To, Quaternion Turn)>(StringComparer.Ordinal);
        Vector3 Across(Vector3 p) => p with { X = 2f * middle - p.X };
        int[] its = [.. Used(faces).Index().Where(u => u.Item).Select(u => u.Index)];
        var (far, worst) = (0f, "");
        foreach (var name in its.SelectMany(v => Mesh.WeightsOf(v) ?? []).Where(w => w.Weight >= Least).Select(w => w.Bone).Distinct())
        {
            if (Bones.Find(b => b.Name == name) is not { } bone || Opposite(name) is var pair && pair == name || Bones.Find(b => b.Name == pair) is not { } other) continue;
            static Vector3 Along(MeshBone b) => Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(b));
            var (from, to) = (Across(bone.Head), other.Head);
            way[name] = (from, to, BodyMath.Swing(Along(bone) * new Vector3(-1f, 1f, 1f), Along(other)));
            if (Vector3.Distance(from, to) > far) (far, worst) = (Vector3.Distance(from, to), MeshWhole.LastOf(pair));
        }
        var asked = words["bones"];
        if (asked is not (null or "on" or "off")) throw new ArtException($"`{words.Text}`: bones=on lays the copy on the other side's bones, bones=off leaves it where the mirror has it");
        if (far < Unlike || asked == "off") return null;
        var said = FormattableString.Invariant($"the bones of the two sides are no mirror images, {worst} lies {far * 100f:0.#} cm off");
        if (asked == null && (its.Count(there) is var joined && joined > 0 || Twins() is var twins && its.Count(v => twins[v] >= 0) * 2 > its.Length))
        {
            _besides += $"; {said}: the copy lies where the mirror has it, for {(joined > 0 ? "it joins what is there" : "the surface was alike on both sides")} (bones=on lays it on them)";
            return null;
        }
        _besides += $"; {said}: the copy is laid on them (bones=off: where the mirror has it)";
        return (v, p) =>
        {
            var (sum, all) = (Vector3.Zero, 0f);
            foreach (var w in Mesh.WeightsOf(v) ?? [])
            {
                sum += (way.TryGetValue(w.Bone, out var by) ? by.To + Vector3.Transform(p - by.From, by.Turn) : p) * w.Weight;
                all += w.Weight;
            }
            return all > 0f ? sum / all : p;
        };
    }
}
