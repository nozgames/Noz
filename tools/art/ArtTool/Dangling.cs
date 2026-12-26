//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A strap, a belt, a flap that ends in the air a little before what it runs at: the pack it should be sewn to, the buckle it goes through. It breaks
//  nothing, and from most sides something hides the gap. An end is told that is flat and blunt, as wide for a good way behind it, and has another
//  surface facing it straight ahead, near, but not touched. What tapers to a point (hair, an ear) and what is round (a finger) ends where it likes, and so does a
//  strap with nothing ahead of it.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// At: the middle of its end. Way: how it runs there. Gap: m to what lies ahead, Into: that. Faces: those at its end; Points: the corners.
public sealed record Dangling(string Name, string Into, Vector3 At, Vector3 Way, float Gap, float Wide, int[] Faces, int[] Points)
{
    private const float Least = 0.0025f, Most = 0.026f; // of the height, 4.5 mm and 4.7 cm: nearer it touches to the eye, farther it is meant for something else
    private const float Widest = 0.06f, Thickest = 0.55f;       // of the height, 11 cm; of its width
    private const float Blunt = 0.6f, Keeps = 1.35f;    // of its width at the very end; how much wider it may be behind
    private const float Facing = 0.45f;                 // the cosine at which what lies ahead looks back at it
    private const float Clear = 0.06f;                  // of the height, 11 cm: nothing so near lies before the gap
    private const int Round = 12, Seen = 4;             // ways out of the gap, square to the strap, and how many are clear

    private sealed record All(Dangling[] Its);

    public static IReadOnlyList<Dangling> Of(Model model) => KeptOf.Get(model, "dangling", () => new All(Find(model.Body))).Its;

    private static Dangling[] Find(MeshFile mesh)
    {
        var faces = mesh.Faces.ToArray();
        if (faces.Length == 0 || mesh.Vertices.Count == 0) return [];
        var at = new List<List<int>>();
        var place = Blame.Weld(mesh, at);
        Vector3[] points = [.. at.Select(vs => mesh.Vertices[vs[0]])];
        var height = MathF.Max(points.Max(p => p.Y) - points.Min(p => p.Y), 1e-3f);
        var (near, on) = (new List<(int To, float Far)>[points.Length], new List<int>[points.Length]);
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < faces.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count)) continue;
            var v = faces[f].Vertices;
            for (var i = 0; i < v.Length; i++)
            {
                var (a, b) = (place[v[i]], place[v[(i + 1) % v.Length]]);
                (on[a] ??= []).Add(f);
                if (a == b) continue;
                var far = Vector3.Distance(points[a], points[b]);
                (near[a] ??= []).Add((b, far));
                (near[b] ??= []).Add((a, far));
            }
            for (var k = 1; k + 1 < v.Length; k++) { corners.AddRange([v[0], v[k], v[k + 1]]); of.Add(f); }
        }
        var (tree, found) = (new MeshRayTree(mesh.Vertices, corners, of), new List<Dangling>());

        // How far each place is from the first of its piece, along the edges: an end is farther than all round it.
        var from = new float[points.Length];
        Array.Fill(from, float.MaxValue);
        for (var first = 0; first < points.Length; first++)
        {
            if (from[first] < float.MaxValue || near[first] == null) continue;
            // The first of a piece may lie at an end itself: from the farthest of it, once more.
            var piece = Walk(first, float.MaxValue);
            var other = piece.MaxBy(p => p.Value).Key;
            foreach (var (p, far) in piece) from[p] = far;
            var back = Walk(other, float.MaxValue);
            foreach (var (p, far) in back) if (IsEnd(p, back)) Look(p);
            foreach (var p in piece.Keys) if (IsEnd(p, piece)) Look(p);
            bool IsEnd(int p, Dictionary<int, float> fars) => near[p].TrueForAll(n => fars[n.To] <= fars[p]);
        }
        return [.. found.OrderByDescending(d => d.Wide)];

        Dictionary<int, float> Walk(int start, float reach)
        {
            var (far, open) = (new Dictionary<int, float> { [start] = 0f }, new PriorityQueue<int, float>());
            open.Enqueue(start, 0f);
            while (open.TryDequeue(out var p, out var way))
                if (way <= far[p])
                    foreach (var (to, more) in near[p]) if (way + more is var sum && sum < reach && sum < far.GetValueOrDefault(to, float.MaxValue)) { far[to] = sum; open.Enqueue(to, sum); }
            return far;
        }

        void Look(int tip)
        {
            if (found.Exists(d => Vector3.Distance(d.At, points[tip]) < d.Wide)) return;
            var reach = Widest * height * 2f;
            var its = Walk(tip, reach);
            if (its.Count < 6) return;
            // Which way it runs: from the middle of what lies farther behind to that of what lies near the tip.
            Vector3 Mean(float low, float high) => its.Where(p => p.Value >= low * reach && p.Value <= high * reach).Select(p => points[p.Key]).ToArray() is { Length: > 0 } some ? some.Aggregate(Vector3.Zero, (s, p) => s + p) / some.Length : new(float.NaN);
            var way = Mean(0f, 0.4f) - Mean(0.4f, 0.8f);
            if (!(way.LengthSquared() > 1e-10f)) return;
            way = Vector3.Normalize(way);
            // The end: what lies foremost.
            var front = its.Keys.Max(p => Vector3.Dot(points[p], way));
            int[] Behind(float low, float high) => [.. its.Keys.Where(p => front - Vector3.Dot(points[p], way) is var back && back >= low && back <= high)];
            var end = Behind(0f, 0.006f * height);
            if (end.Length < 3) return;
            var middle = end.Aggregate(Vector3.Zero, (s, p) => s + points[p]) / end.Length;
            // Its width is the longest way across the end, its thickness what is square to that.
            var across = Vector3.Zero;
            foreach (var p in end) foreach (var q in end) if (points[p] - points[q] is var d && (d - way * Vector3.Dot(d, way)) is var flat && flat.LengthSquared() > across.LengthSquared()) across = flat;
            var wide = across.Length();
            if (wide < 0.004f * height || wide > Widest * height) return;
            across /= wide;
            var thin = Vector3.Cross(way, across);
            (float Wide, float Thick) Size(int[] some) => some.Length == 0 ? (0f, 0f) : (some.Max(p => Vector3.Dot(points[p], across)) - some.Min(p => Vector3.Dot(points[p], across)), some.Max(p => Vector3.Dot(points[p], thin)) - some.Min(p => Vector3.Dot(points[p], thin)));
            if (Size(end).Thick > Thickest * wide) return;
            // As wide for a good way behind it, and there is more of it: neither the corner of a plate nor a tooth.
            var behind = Size(Behind(0f, 1.2f * wide));
            if (behind.Wide > Keeps * wide || behind.Wide * Blunt > wide || its.Keys.Max(p => front - Vector3.Dot(points[p], way)) < 1.5f * wide) return;

            var own = its.Keys.SelectMany(p => on[p] ?? []).ToHashSet();
            var (nearest, ahead, met) = (float.MaxValue, -1, 0);
            Vector3[] starts = [middle, .. new[] { -0.3f, 0.3f }.Select(x => middle + across * wide * x)];
            foreach (var start in starts)
            {
                if (!tree.Raycast(start + way * 1e-4f, way, Most * height, out var gap, out var face, out var facing) || !facing || own.Contains(face) || -Vector3.Dot(Choice.Normal(mesh, faces[face]), way) < Facing) continue;
                met++;
                if (gap < nearest) (nearest, ahead) = (gap, face);
            }
            if (met < 2 || nearest < Least * height) return;
            // A wrist in a mitten, a sock in a shoe: covered all round, and nobody sees where it ends.
            var (inside, free) = (middle + way * (nearest * 0.5f), 0);
            for (var i = 0; i < Round; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.Tau / Round);
                if (!tree.Raycast(inside, across * cos + thin * sin, Clear * height, out _, out _, out _)) free++;
            }
            if (free < Seen) return;
            var name = faces[own.First()] is var some && some.Plane.Length > 0 ? some.Plane : some.Gradient;
            var into = faces[ahead].Plane.Length > 0 ? faces[ahead].Plane : faces[ahead].Gradient;
            found.Add(new(name, into, middle, way, nearest, wide, [.. end.SelectMany(p => on[p] ?? []).Distinct().Order()], [.. end.SelectMany(p => at[p]).Order()]));
        }
    }
}
