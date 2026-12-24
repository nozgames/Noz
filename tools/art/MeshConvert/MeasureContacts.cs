// A generated prop can have many unwelded pieces in perfectly good contact.
// Group by contact between surfaces to flag the few pieces worth a closer look.
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.Garment;

namespace MeshConvert;

public static class MeasureContacts
{
    public static JsonObject Find(MeasureMesh m, bool[] selected, float margin)
    {
        if (!float.IsFinite(margin) || margin < 0) throw new ArgumentException("contacts requires a finite, non-negative margin");
        var tris = Measures.TrisWithin(m.Tris, selected);
        if (tris.Length == 0) throw new ArgumentException("contacts requires at least one whole triangle");
        var points = m.P;
        var part = m.Parts.Part;
        var parent = Enumerable.Range(0, m.Parts.PartCount).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        int Group(int v) => Root(part[v]);
        void Join(int v, int w)
        {
            int i = Group(v), j = Group(w);
            parent[Math.Max(i, j)] = Math.Min(i, j);
        }

        var vertices = tris.SelectMany(t => new[] { t.Item1, t.Item2, t.Item3 }).Distinct().ToArray();
        int Count() => vertices.Select(Group).Distinct().Count();
        var parts = Count();
        if (parts > 1)
        {
            var surface = new TriSurface(points, tris);
            var edges = GarmentFit.Edges(tris);
            // Test both vertices against faces and segments through faces. After each
            // join, the same feature may still touch a third, as yet separate, part.
            var tolerance = Math.Max(1e-6f, margin);
            foreach (var v in vertices)
            {
                while (surface.Closest(points[v], tolerance, t => Group(tris[t].Item1) != Group(v)) is { Found: true } hit)
                    Join(v, tris[hit.Tri].Item1);
            }
            if (Count() > 1)
                foreach (var (a, b) in edges)
                {
                    int t;
                    while ((t = surface.Segment(points[a], points[b], k => Group(tris[k].Item1) != Group(a))) >= 0)
                        Join(a, tris[t].Item1);
                }
            // Coplanar crossings and near misses between edge interiors have no
            // vertex/face witness. Sweep on the longest axis to bound candidate pairs.
            if (Count() > 1)
            {
                var span = m.Mesh.Max - m.Mesh.Min;
                var axis = span.X > span.Y ? 0 : 1;
                if (span.Z > span[axis]) axis = 2;
                var sorted = edges.Select(e => (e.A, e.B, Lo: Vector3.Min(points[e.A], points[e.B]),
                    Hi: Vector3.Max(points[e.A], points[e.B]))).OrderBy(e => e.Lo[axis]).ToArray();
                for (var i = 0; i < sorted.Length; i++)
                {
                    var a = sorted[i];
                    for (var j = i + 1; j < sorted.Length; j++)
                    {
                        var b = sorted[j];
                        if (b.Lo[axis] > a.Hi[axis] + tolerance) break;
                        if (Group(a.A) == Group(b.A)) continue;
                        var gap = Vector3.Max(Vector3.Zero, Vector3.Max(b.Lo - a.Hi, a.Lo - b.Hi));
                        if (gap.LengthSquared() > tolerance * tolerance) continue;
                        if (InteriorsTouch(points[a.A], points[a.B], points[b.A], points[b.B], tolerance)) Join(a.A, b.A);
                    }
                }
            }
        }

        // The named parts (`faces part=`) each connected part's triangles are from.
        var names = new Dictionary<int, SortedSet<string>>();
        for (var t = 0; t < m.Tris.Length; t++)
        {
            var (a, b, c) = m.Tris[t];
            if (!selected[a] || !selected[b] || !selected[c] || m.Source(t).Part is not { Length: > 0 } name) continue;
            if (!names.TryGetValue(part[a], out var set)) names[part[a]] = set = new(StringComparer.Ordinal);
            set.Add(name);
        }
        var groups = new JsonArray();
        foreach (var group in vertices.GroupBy(Group).OrderByDescending(g => g.Count()).ThenBy(g => g.Key))
        {
            var row = Measures.Box(group.Select(v => points[v]));
            row["parts"] = new JsonArray(group.Select(v => part[v]).Distinct().Order().Select(x => (JsonNode)x).ToArray());
            row["names"] = new JsonArray(group.Select(v => part[v]).Distinct().Where(names.ContainsKey).SelectMany(p => names[p])
                .Distinct().Order(StringComparer.Ordinal).Select(x => (JsonNode)x).ToArray());
            groups.Add(row);
        }
        return new JsonObject { ["partCount"] = parts, ["marginMm"] = Measures.Mm(margin), ["groups"] = groups };
    }

    // Endpoints (including the closest points of parallel edges) were checked against faces above.
    static bool InteriorsTouch(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float tolerance)
    {
        var u = b - a;
        var v = d - c;
        var n = Vector3.Cross(u, v);
        var area = n.LengthSquared();
        if (area <= 1e-24f) return false;
        var s = Vector3.Dot(Vector3.Cross(c - a, v), n) / area;
        var t = Vector3.Dot(Vector3.Cross(c - a, u), n) / area;
        return s is >= 0 and <= 1 && t is >= 0 and <= 1 &&
            Vector3.DistanceSquared(a + s * u, c + t * v) <= tolerance * tolerance;
    }
}
