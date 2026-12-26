//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Faces that lie among another plane than the one whose name they have: at a corner where two planes meet, a few of one dealt to the other though
//  they face its way, so that the border between them runs in and out. Between planes of one colour; what a pattern divides is meant.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed record Patch(string Of, string Among, int[] Faces, Vector3 At, float Area)
{
    private const float Clearly = 8f;                   // degrees nearer to the other's way than to its own
    private const float Few = 8f;                       // so much larger is the plane it leaves, and the one it lies among
    private const int Rounds = 3;                       // a face behind one that goes over goes over too

    public static List<Patch> Find(MeshFile mesh)
    {
        var faces = mesh.Faces.ToArray();
        var points = CollectionsMarshal.AsSpan(mesh.Vertices);
        var place = new Dictionary<(int, int, int), int>();
        var at = new int[mesh.Vertices.Count];
        for (var v = 0; v < at.Length; v++)
        {
            var key = ((int)MathF.Round(points[v].X * 1e5f), (int)MathF.Round(points[v].Y * 1e5f), (int)MathF.Round(points[v].Z * 1e5f));
            if (!place.TryGetValue(key, out at[v])) place[key] = at[v] = place.Count;
        }
        var ways = new Vector3[faces.Length];           // by twice its area
        var edges = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < faces.Length; f++)
        {
            if (faces[f].Plane.Length == 0 || !MeshFile.IsFaceUsable(faces[f], at.Length)) continue;
            ways[f] = Choice.Area(mesh, faces[f]);
            for (var i = 0; i < faces[f].Vertices.Length; i++)
            {
                var (a, b) = (at[faces[f].Vertices[i]], at[faces[f].Vertices[(i + 1) % faces[f].Vertices.Length]]);
                if (edges.TryGetValue((Math.Min(a, b), Math.Max(a, b)), out var two)) two.Add(f); else edges[(Math.Min(a, b), Math.Max(a, b))] = [f];
            }
        }
        var beside = new List<(int Face, float Long)>[faces.Length];
        foreach (var (_, two) in edges)
        {
            if (two.Count != 2) continue;
            var (f, g) = (two[0], two[1]);
            var shared = faces[f].Vertices.Where(v => faces[g].Vertices.Any(w => at[w] == at[v])).ToArray();
            if (shared.Length < 2) continue;
            var length = Vector3.Distance(mesh.Vertices[shared[0]], mesh.Vertices[shared[1]]);
            (beside[f] ??= []).Add((g, length));
            (beside[g] ??= []).Add((f, length));
        }

        // A plane may lie in several places, as one of either side does: each by itself.
        var (whole, sums, sizes) = (new int[faces.Length], new Vector3[faces.Length], new float[faces.Length]);
        Array.Fill(whole, -1);
        for (var first = 0; first < faces.Length; first++)
        {
            if (whole[first] >= 0 || ways[first] == Vector3.Zero) continue;
            var all = new List<int> { first };
            whole[first] = first;
            for (var i = 0; i < all.Count; i++)
            {
                (sums[first], sizes[first]) = (sums[first] + ways[all[i]], sizes[first] + ways[all[i]].Length());
                foreach (var (next, _) in beside[all[i]] ?? []) if (whole[next] < 0 && faces[next].Plane == faces[first].Plane) { whole[next] = first; all.Add(next); }
            }
        }
        var goes = new Dictionary<int, int>();          // a face to the plane at that place
        int Now(int f) => goes.GetValueOrDefault(f, whole[f]);
        for (var round = 0; round < Rounds; round++)
        {
            var next = new Dictionary<int, int>();
            for (var f = 0; f < faces.Length; f++)
            {
                if (beside[f] == null || goes.ContainsKey(f) || ways[f] == Vector3.Zero) continue;
                var own = beside[f].Where(b => Now(b.Face) == whole[f]).Sum(b => b.Long);
                var other = beside[f].Where(b => faces[Now(b.Face)].Plane != faces[f].Plane && faces[b.Face].Gradient == faces[f].Gradient).GroupBy(b => Now(b.Face)).Select(g => (Whole: g.Key, Long: g.Sum(b => b.Long))).OrderByDescending(g => g.Long).FirstOrDefault();
                if (other.Long <= own) continue;
                // A few of a plane, not a good part of it; nor one that is a plane by itself.
                if (sizes[whole[f]] < Few * ways[f].Length() || sizes[other.Whole] < Few * ways[f].Length()) continue;
                var rest = sums[whole[f]] - ways[f];
                if (Angle(ways[f], sums[other.Whole]) + Clearly < Angle(ways[f], rest)) next[f] = other.Whole;
            }
            if (next.Count == 0) break;
            foreach (var (f, name) in next) goes[f] = name;
        }
        // The smaller of the two is the one out of place: where what they would go to is itself but a scrap, a piece of a plane that lies elsewhere, that
        // goes to them; and one that lies nowhere else is a plane by itself, and so is the border.
        var moves = new List<(int Face, string To)>();
        foreach (var g in goes.GroupBy(g => (Of: whole[g.Key], To: g.Value)))
        {
            if (sizes[g.Key.To] >= Few * g.Sum(p => ways[p.Key].Length())) { moves.AddRange(g.Select(p => (p.Key, faces[g.Key.To].Plane))); continue; }
            if (sizes[g.Key.To] * Few > sizes[g.Key.Of]) continue;
            int[] scrap = [.. Enumerable.Range(0, faces.Length).Where(f => whole[f] == g.Key.To)];
            if (Enumerable.Range(0, faces.Length).Any(f => whole[f] == f && f != g.Key.To && faces[f].Plane == faces[g.Key.To].Plane && sizes[f] > sizes[g.Key.To])) moves.AddRange(scrap.Select(f => (f, faces[g.Key.Of].Plane)));
        }
        return [.. moves.Distinct().GroupBy(m => (Of: faces[m.Face].Plane, Among: m.To)).Select(g =>
        {
            int[] its = [.. g.Select(p => p.Face).Order()];
            return new Patch(g.Key.Of, g.Key.Among, its, its.Aggregate(Vector3.Zero, (s, f) => s + Choice.Middle(mesh, faces[f])) / its.Length, its.Sum(f => ways[f].Length()) * 0.5f);
        }).OrderByDescending(p => p.Area)];

        static float Angle(Vector3 a, Vector3 b) => a.LengthSquared() < 1e-16f || b.LengthSquared() < 1e-16f ? 180f : MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * (180f / MathF.PI);
    }
}
