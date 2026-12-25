//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two at one mesh, one of them making quads of its triangles (MeshQuads, a dissolve): faces put
//  together without anything new say nothing about how the mesh looks. So where the other side
//  painted, cut, moved or marked what lay there, the join gives way: its faces are again what they
//  were in the base, and the other's edit is merged as if the join had never been made there. Where
//  both joined the same faces otherwise, mine stay. Carried to another face of the same head (Carry), where
//  every point may have moved, a join holds as long as the faces it made still lie on what they replace.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class MeshMerge
{
    private const float Lying = 5e-4f;      // m off a face that is still on it

    // Faces of the base that a side took away, and what it put in their place.
    private sealed class Patch
    {
        public readonly List<Face> Old = [], New = [];
        public readonly HashSet<int> Gone = [];     // the vertices it needs no more
    }

    private static void GiveWay(Side b, Side m, Side t, bool carry, List<string> clashes)
    {
        GiveWay(b, t, m, carry, "theirs", "mine", clashes);
        GiveWay(b, m, t, carry, "mine", "theirs", clashes);
    }

    private static void GiveWay(Side b, Side side, Side other, bool carry, string whose, string others, List<string> clashes)
    {
        var back = Joins(b, side).Where(p => InTheWay(b, side, other, carry, p)).ToList();
        if (back.Count == 0) return;
        GiveBack(b, side, back);
        clashes.Add($"{back.Sum(p => p.New.Count)} faces that {whose} joined are apart again, where {others} changed them ({Where(b, back[0].Old[0])})");
    }

    // The patches of a side that are joins and nothing else.
    private static List<Patch> Joins(Side b, Side side)
    {
        var old = b.Faces.Where(f => !side.ByKey.ContainsKey(f.Key)).ToList();
        var made = side.Faces.Where(f => !b.ByKey.ContainsKey(f.Key)).ToList();
        if (old.Count == 0 || made.Count == 0) return [];

        // Together is what shares an edge the same way round, or a vertex that is gone.
        var root = Enumerable.Range(0, old.Count + made.Count).ToArray();
        var byEdge = new Dictionary<(int, int), int>();
        var byGone = new Dictionary<int, int>();
        var beside = new Dictionary<int, int>();            // a corner of a face with a gone vertex: that face
        for (var i = 0; i < old.Count; i++)
        {
            foreach (var edge in Edges(old[i]))
                if (!byEdge.TryAdd(edge, i)) Tie(i, byEdge[edge]);
            if (Array.TrueForAll(old[i].Corners, side.Has)) continue;
            foreach (var id in old[i].Corners)
            {
                var of = side.Has(id) ? beside : byGone;
                if (!of.TryAdd(id, i) && !side.Has(id)) Tie(i, of[id]);
            }
        }
        for (var i = 0; i < made.Count; i++)
            foreach (var edge in Edges(made[i]))
            {
                if (byEdge.TryGetValue(edge, out var its)) Tie(old.Count + i, its);
                else if (beside.TryGetValue(edge.A, out its)) Tie(old.Count + i, its);
            }

        var patches = new Dictionary<int, Patch>();
        for (var i = 0; i < root.Length; i++)
        {
            var at = Root(i);
            if (!patches.TryGetValue(at, out var patch)) patches[at] = patch = new Patch();
            if (i >= old.Count) { patch.New.Add(made[i - old.Count]); continue; }
            patch.Old.Add(old[i]);
            foreach (var id in old[i].Corners) if (!side.Has(id)) patch.Gone.Add(id);
        }
        return [.. patches.Values.Where(p => IsJoin(b, side, p))];

        int Root(int i)
        {
            while (root[i] != i) i = root[i] = root[root[i]];
            return i;
        }
        void Tie(int i, int j) => root[Root(i)] = Root(j);
    }

    // Fewer faces in the same outline, of the same paint, on vertices that are as they were.
    private static bool IsJoin(Side b, Side side, Patch patch)
    {
        if (patch.New.Count == 0 || patch.New.Count >= patch.Old.Count) return false;
        foreach (var face in patch.New)
            for (var i = 0; i < face.Corners.Length; i++)
            {
                var id = face.Corners[i];
                if (!b.Has(id) || !patch.Old.Exists(f => LooksAlike(f, face, id, i))) return false;
            }

        // A vertex that is gone lay on what is there now: dissolving a corner or a bump is a change of the shape.
        foreach (var id in patch.Gone)
            if (!patch.New.Exists(f => On(b, id, f))) return false;

        var (was, now) = (Outline(patch.Old), Outline(patch.New));
        // A line runs on over the vertices that are gone.
        foreach (var id in patch.Gone)
        {
            if (!was.Remove(id, out var next)) continue;
            foreach (var from in was.Keys.ToArray())
            {
                if (!was[from].Remove(id)) continue;
                was[from].UnionWith(next);
                was[from].Remove(from);
                if (was[from].Count == 0) was.Remove(from);
            }
        }
        return was.Count == now.Count && was.All(w => now.TryGetValue(w.Key, out var to) && to.SetEquals(w.Value));

        static bool LooksAlike(Face old, Face made, int id, int corner) =>
            Array.IndexOf(old.Corners, id) is >= 0 and var at && old.Group == made.Group && old.Gradient == made.Gradient
            && old.Smooth == made.Smooth && old.Plane == made.Plane && old.Tone(at) == made.Tone(corner);

        static Dictionary<int, HashSet<int>> Outline(List<Face> faces)
        {
            var edges = faces.SelectMany(Edges).ToHashSet();
            var outline = new Dictionary<int, HashSet<int>>();
            foreach (var (from, to) in edges)
            {
                if (edges.Contains((to, from))) continue;
                if (!outline.TryGetValue(from, out var its)) outline[from] = its = [];
                its.Add(to);
            }
            return outline;
        }
    }

    // Whether a vertex lies on a face, both as they are on one side.
    private static bool On(Side at, int id, Face face)
    {
        var c = face.Written();
        if (!at.Has(id) || !Array.TrueForAll(c, at.Has)) return false;
        for (var i = 1; i + 1 < c.Length; i++)
            if (MeshDistance.Squared(at.Position(id), at.Position(c[0]), at.Position(c[i]), at.Position(c[i + 1])) < Lying * Lying) return true;
        return false;
    }

    // Did the other side change something that the join has nothing left to carry it?
    private static bool InTheWay(Side b, Side side, Side other, bool carry, Patch patch)
    {
        if (patch.New.TrueForAll(f => other.ByKey.ContainsKey(f.Key))) return false;       // the same join
        foreach (var old in patch.Old)
            if (!other.ByKey.TryGetValue(old.Key, out var its) || !its.SameLook(old)) return true;
        foreach (var id in patch.Gone)
            if ((carry ? !patch.New.Exists(f => On(other, id, f)) : other.Position(id) != b.Position(id)) || other.Weight(id) != b.Weight(id) || other.Name(id) != b.Name(id)) return true;
        var kept = patch.New.SelectMany(Edges).Select(e => MeshTopology.Key(e.A, e.B)).ToHashSet();
        foreach (var (from, to) in patch.Old.SelectMany(Edges))
            if (MeshTopology.Key(from, to) is var edge && !kept.Contains(edge) && b.Sharp.Contains(edge) != other.Sharp.Contains(edge)) return true;
        // Triangles that were flat to one another are bent now, by a corner the other moved.
        return patch.New.Exists(f => Array.Exists(f.Corners, id => other.Position(id) != b.Position(id))
            && Bend(f, other) > MathF.Max(MeshQuadOptions.Bend, Bend(f, b) + 1f));
    }

    // Degrees between the triangles a face is drawn as.
    private static float Bend(Face face, Side at)
    {
        var (bend, last) = (0f, Vector3.Zero);
        var c = face.Written();
        for (var i = 1; i + 1 < c.Length; i++)
        {
            var normal = Vector3.Cross(at.Position(c[i]) - at.Position(c[0]), at.Position(c[i + 1]) - at.Position(c[0]));
            if (normal.LengthSquared() < 1e-16f) continue;
            normal = Vector3.Normalize(normal);
            if (last != Vector3.Zero) bend = MathF.Max(bend, MathF.Acos(Math.Clamp(Vector3.Dot(last, normal), -1f, 1f)) * (180f / MathF.PI));
            last = normal;
        }
        return bend;
    }

    private static void GiveBack(Side b, Side side, List<Patch> patches)
    {
        var had = side.Faces.SelectMany(Edges).Select(e => MeshTopology.Key(e.A, e.B)).ToHashSet();
        foreach (var patch in patches)          // in the place of the first that they became
        {
            var at = side.Faces.FindIndex(f => patch.New.Contains(f));
            side.Faces.RemoveAll(patch.New.Contains);
            side.Faces.InsertRange(at, patch.Old);
            foreach (var face in patch.New) side.ByKey.Remove(face.Key);
        }
        foreach (var face in patches.SelectMany(p => p.Old))
        {
            side.ByKey[face.Key] = face;
            foreach (var (from, to) in Edges(face))
                if (MeshTopology.Key(from, to) is var edge && !had.Contains(edge) && b.Sharp.Contains(edge)) side.Sharp.Add(edge);
        }

        // Its vertices again, each behind the one it stood behind.
        var gone = patches.SelectMany(p => p.Gone).ToHashSet();
        if (gone.Count == 0) return;
        var behind = new Dictionary<int, List<int>>();
        var before = -1;
        foreach (var id in b.Ids)
        {
            if (side.Has(id)) before = id;
            else if (gone.Contains(id))
            {
                if (!behind.TryGetValue(before, out var its)) behind[before] = its = [];
                its.Add(id);
            }
        }
        var (ids, positions, weights, names) = (new List<int>(), new List<Vector3>(), new List<string>(), new List<string>());
        Add(-1);
        for (var i = 0; i < side.Ids.Length; i++)
        {
            ids.Add(side.Ids[i]);
            positions.Add(side.Positions[i]);
            weights.Add(side.Weights[i]);
            names.Add(side.Names[i]);
            Add(side.Ids[i]);
        }
        (side.Ids, side.Positions, side.Weights, side.Names) = ([.. ids], positions, weights, names);
        for (var i = 0; i < side.Ids.Length; i++) side.IndexOf[side.Ids[i]] = i;

        void Add(int after)
        {
            foreach (var id in behind.GetValueOrDefault(after) ?? [])
            {
                ids.Add(id);
                positions.Add(b.Position(id));
                weights.Add(b.Weight(id));
                names.Add(b.Name(id));
            }
        }
    }
}
