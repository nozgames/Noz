//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which islands of light became one from one version of a mesh to the next, and which fell apart, however small the
//  bend between them: an edge that lost its mark is no other shape, and nothing else tells it. Of meshes lit by their
//  islands (`island_normals`). Faces are paired by their corners' places, those cut or put together anew by where they lie.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class IslandChange
{
    public const float Shown = 15f;                     // degrees between two that are one now: that much is seen
    private const float Most = 0.5f;                    // of an island's area: where that went, it went

    // Edges: those to mark to have them apart again; Angle: degrees between the ways they looked.
    // Strips: all of them but the largest were narrower than a finger, what a cut or a crease leaves: gone into what lies beside, and hardly by mistake.
    public sealed record Joining(int[] Were, int Is, (int A, int B)[] Edges, float Angle, float Area)
    {
        public bool Strips;
    }

    private const float Narrow = 0.008f;                // of the height or length, 15 mm on a person

    public readonly List<Joining> Joined = [];
    public readonly List<Parting> Parted = [];
    private readonly Leaks _before, _after;
    private readonly int[] _was = [];                   // the earlier face each later one is, -1: new

    public IslandChange(MeshFile before, MeshFile after)
    {
        (_before, _after) = (new Leaks(before), new Leaks(after));
        if (!_after.Strength.Any(s => s > 0f) || !_before.Strength.Any(s => s > 0f)) return;
        var was = _was = Pairs(_before, _after);
        Vector3[] old = [.. _before.Faces.Select(f => Area(before, f))], now = [.. _after.Faces.Select(f => Area(after, f))];
        float[] size = [.. _before.Islands.Select(its => its.Sum(f => old[f].Length()))], sizes = [.. _after.Islands.Select(its => its.Sum(f => now[f].Length()))];
        var (low, high) = before.Vertices.Aggregate((new Vector3(float.MaxValue), new Vector3(float.MinValue)), (b, v) => (Vector3.Min(b.Item1, v), Vector3.Max(b.Item2, v)));
        var tall = MathF.Max(high.X - low.X, MathF.Max(high.Y - low.Y, high.Z - low.Z));
        // How much of each earlier island is in each later one.
        var share = new Dictionary<(int Was, int Is), float>();
        int Of(int face) => was[face] >= 0 ? _before.Of[was[face]] : -1;
        for (var f = 0; f < was.Length; f++)
            if (Of(f) >= 0 && _after.Of[f] >= 0) share[(Of(f), _after.Of[f])] = share.GetValueOrDefault((Of(f), _after.Of[f])) + now[f].Length();

        foreach (var its in share.Where(s => s.Value > size[s.Key.Was] * Most).GroupBy(s => s.Key.Is).Where(g => g.Count() > 1))
        {
            if (!(_after.Strength[its.Key] > 0f)) continue;
            int[] were = [.. its.OrderByDescending(s => s.Value).Select(s => s.Key.Was)];
            var small = were.Skip(1).ToHashSet();
            (int, int)[] edges = [.. _after.Edges.Where(e => e.Value.Count == 2 && _after.Of[e.Value[0]] == its.Key && _after.Of[e.Value[1]] == its.Key && Of(e.Value[0]) != Of(e.Value[1]) && (small.Contains(Of(e.Value[0])) || small.Contains(Of(e.Value[1])))).Select(e => e.Key)];
            if (edges.Length == 0) continue;            // two faces that are one now
            Vector3[] ways = [.. were.Select(w => MeshIslands.Normal((_before.Islands[w].Aggregate(Vector3.Zero, (s, f) => s + old[f]), size[w])))];
            Joined.Add(new Joining(were, its.Key, edges, Between(ways), were.Sum(w => size[w])) { Strips = were.OrderByDescending(w => size[w]).Skip(1).All(w => Wide(w) < Narrow * tall) });
        }
        foreach (var its in share.Where(s => s.Value > sizes[s.Key.Is] * Most).GroupBy(s => s.Key.Was).Where(g => g.Count() > 1))
            if (_before.Strength[its.Key] > 0f)
            {
                int[] are = [.. its.OrderByDescending(s => s.Value).Select(s => s.Key.Is)];
                Parted.Add(new Parting { Was = its.Key, Are = are, Area = size[its.Key], Angle = Between([.. are.Select(i => MeshIslands.Normal((_after.Islands[i].Aggregate(Vector3.Zero, (s, f) => s + now[f]), sizes[i])))]) });
            }
        Joined.Sort((a, b) => b.Area.CompareTo(a.Area));
        Parted.Sort((a, b) => b.Area.CompareTo(a.Area));
    }

    // The most that ways differ, 180 where one has none.
    private static float Between(Vector3[] ways) => ways.Any(w => w == Vector3.Zero) ? 180f : ways.Max(a => ways.Max(b => Leaks.Angle(a, b)));

    // How wide an island is that is longer than wide: its size by half the way round it, or by one of its two ways round where it is a ring.
    private float Wide(int island)
    {
        var its = _before.Islands[island].ToHashSet();
        var round = _before.Edges.Where(e => e.Value.Count(its.Contains) == 1).Sum(e => Vector3.Distance(_before.Mesh.Vertices[e.Key.A], _before.Mesh.Vertices[e.Key.B]));
        return round <= 0f ? float.MaxValue : its.Sum(f => Area(_before.Mesh, _before.Faces[f]).Length()) * 2f / round;
    }

    // Whether it goes round: its border is two ways round and no one.
    private bool Ring(int island)
    {
        var its = _before.Islands[island].ToHashSet();
        var next = new Dictionary<int, List<int>>();
        foreach (var ((a, b), sides) in _before.Edges)
            if (sides.Count(its.Contains) == 1)
                foreach (var (from, to) in new[] { (a, b), (b, a) }) if (next.TryGetValue(from, out var there)) there.Add(to); else next[from] = [to];
        var (left, loops) = (next.Keys.ToHashSet(), 0);
        while (left.Count > 0)
        {
            loops++;
            var open = new Stack<int>([left.First()]);
            while (open.TryPop(out var v)) if (left.Remove(v)) foreach (var n in next[v]) open.Push(n);
        }
        return loops == 2;
    }

    // What those were that are no more: by their size and form, so that one can tell what was taken away on purpose.
    private string Kinds(Joining one)
    {
        int[] gone = [.. one.Were.OrderByDescending(w => _before.Islands[w].Sum(f => Area(_before.Mesh, _before.Faces[f]).Length())).Skip(1)];
        return string.Join(", ", gone.Take(3).Select(w => FormattableString.Invariant($"{Name(_before, w)} was {(Ring(w) ? "a ring" : one.Strips ? "a sliver" : "a piece")} {Wide(w) * 1000f:0} mm wide, {_before.Islands[w].Sum(f => Area(_before.Mesh, _before.Faces[f]).Length()) * 1e4f:0.#} cm2"))) + (gone.Length > 3 ? $", {gone.Length - 3} more" : "");
    }

    public Vector3 At(Joining one) => one.Edges.Aggregate(Vector3.Zero, (s, e) => s + (_after.Mesh.Vertices[e.A] + _after.Mesh.Vertices[e.B]) * 0.5f) / one.Edges.Length;
    public string Names(Joining one) => And([.. one.Were.Select(w => Name(_before, w))]);
    public string Through(Joining one) => Through(_after, one.Edges);

    public string Says(Joining one) => FormattableString.Invariant($"now one island, lit as one: {Names(one)}, {one.Angle:0} degrees between them, {Through(one)}; {Kinds(one)}");
    public static string Step(Joining one, int ours) => one.Edges.All(e => e.A < ours && e.B < ours) ? $"sharp edges={EdgeLines.Write(one.Edges)}" : "";
    public int Seen => Joined.Count(j => j.Angle >= Shown && !j.Strips);

    // What the first line of a call says of those one sees, "" for nothing.
    public string Verdict() => string.Join("; ", new[] { Became(), Fell() }.Where(s => s.Length > 0));
    private string Fell() => Parted.Count(p => p.Fault) is var n && n == 0 ? "" : $"{(n == 1 ? "1 island" : $"{n} islands")} fell apart";
    private string Became() => Seen == 0 ? "" : FormattableString.Invariant($"{(Seen == 1 ? "1 island is" : $"{Seen} islands are")} one now with what lies beside, up to {Joined.Where(j => !j.Strips).Max(j => j.Angle):0} degrees apart");

    // ours: how many of the vertices are the file's own, so that its edges can be named. seen: those one sees, or the others.
    public string Describe(string mesh, int ours, int most, bool seen)
    {
        var text = new StringBuilder();
        Joining[] joined = [.. Joined.Where(j => (j.Angle >= Shown && !j.Strips) == seen)];
        foreach (var one in joined.Take(most))
        {
            text.Append(Says(one));
            if (one.Strips) text.Append(", gone into what lies beside, as when a seam is cleaned up");
            if (Step(one, ours) is { Length: > 0 } step) text.Append($"; to part them again: edit {mesh} do=\"{step}\"");
            text.Append('\n');
        }
        if (joined.Length > most) text.Append($"and {joined.Length - most} more islands that became one (all=true)\n");
        Parting[] parted = [.. Parted.Where(p => p.Fault == seen)];
        foreach (var one in parted.Take(most)) text.Append(Says(one)).Append('\n');
        if (parted.Length > most) text.Append($"and {parted.Length - most} more islands that fell apart (all=true)\n");
        return text.ToString();
    }

    internal static string And(string[] names)
    {
        var its = names.GroupBy(n => n).Select(g => (g.Count() > 1 ? $"{g.Count()} x " : "") + (g.Key.Contains(',') ? $"({g.Key})" : g.Key)).ToArray();
        return its.Length > 5 ? $"{string.Join(", ", its.Take(4))} and {its.Length - 4} more" : its.Length > 1 ? $"{string.Join(", ", its[..^1])} and {its[^1]}" : its[0];
    }

    private static string Name(Leaks its, int island) => its.Islands[island].Select(f => its.Faces[f].Plane).Where(p => p.Length > 0).GroupBy(p => p).MaxBy(g => g.Count())?.Key ?? Where.OfFaces(its.Mesh, its.Islands[island]);

    private static string Through(Leaks its, (int A, int B)[] edges)
    {
        var at = edges.Aggregate(Vector3.Zero, (s, e) => s + (its.Mesh.Vertices[e.A] + its.Mesh.Vertices[e.B]) * 0.5f) / edges.Length;
        return FormattableString.Invariant($"through {Steps.Of(edges.Length, "edges")} at {at.X:0.##},{at.Y:0.##},{at.Z:0.##}");
    }

    private static Vector3 Area(MeshFile mesh, MeshFace face) => MeshFile.IsFaceUsable(face, mesh.Vertices.Count) ? Choice.Area(mesh, face) * 0.5f : Vector3.Zero;

    // For each later face the earlier one it is, or lies on; -1: new.
    private static int[] Pairs(Leaks before, Leaks after)
    {
        var (old, now) = (before.Faces, after.Faces);
        // Only moved: every face has its number.
        if (old.Length == now.Length && Enumerable.Range(0, old.Length).All(f => old[f].Vertices.AsSpan().SequenceEqual(now[f].Vertices))) return [.. Enumerable.Range(0, now.Length)];
        // Several may lie on each other: each is the next one there.
        var by = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (var f = 0; f < old.Length; f++) if (Key(before.Mesh, old[f]) is var key && by.TryGetValue(key, out var there)) there.Enqueue(f); else by[key] = new([f]);
        var was = new int[now.Length];
        for (var f = 0; f < was.Length; f++) was[f] = !by.TryGetValue(Key(after.Mesh, now[f]), out var its) ? -1 : its.Count > 1 ? its.Dequeue() : its.Peek();
        if (!was.Contains(-1)) return was;
        const float Reach = 0.004f, Off = 1e-4f;
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < old.Length; f++)
            for (var (v, k) = (old[f].Vertices, 1); before.Of[f] >= 0 && k + 1 < v.Length; k++)
            {
                corners.AddRange([v[0], v[k], v[k + 1]]);
                of.Add(f);
            }
        if (of.Count == 0) return was;
        var tree = new MeshRayTree(before.Mesh.Vertices, corners, of);
        for (var f = 0; f < was.Length; f++)
        {
            if (was[f] >= 0 || after.Of[f] < 0) continue;
            var (at, way, nearest) = (Choice.Middle(after.Mesh, now[f]), Choice.Normal(after.Mesh, now[f]), Reach);
            foreach (var n in (Vector3[])[way, -way])
                if (tree.Raycast(at + n * Off, -n, nearest, out var far, out var face) && Vector3.Dot(Choice.Normal(before.Mesh, old[face]), way) > 0.7f) (nearest, was[f]) = (far, face);
        }
        return was;

        static string Key(MeshFile mesh, MeshFace face) =>
            string.Join(' ', face.Vertices.Where(v => (uint)v < (uint)mesh.Vertices.Count).Select(v => mesh.Vertices[v]).Select(p => (X: MathF.Round(p.X * 5000f), Y: MathF.Round(p.Y * 5000f), Z: MathF.Round(p.Z * 5000f))).Order().Select(p => FormattableString.Invariant($"{p.X},{p.Y},{p.Z}")));
    }
}
