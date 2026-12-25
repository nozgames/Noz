//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The two forms beside the one out of planes: a tube through rows of corners (a sleeve, a leg, a lock of hair, a
//  box, a dome), and a cloth: a surface some way off chosen faces, with an edge and a lining.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class MeshForm
{
    // A row's corners and their weights; one corner is a point.
    public sealed record Row(Vector3[] Corners, MeshWeight[]?[] Weights);

    // A row's corners round `at`: `sides` of them, `size` wide and deep from side to side, a flat side ahead. right and
    // ahead: which way its width and its depth go.
    public static Vector3[] Around(Vector3 at, Vector3 right, Vector3 ahead, Vector2 size, int sides)
    {
        if (size.X <= 0f && size.Y <= 0f) return [at];
        var corners = new Vector3[sides];
        // From one flat side to the other where there are two that face each other.
        var reach = sides % 2 == 0 ? 0.5f / MathF.Cos(MathF.PI / sides) : 0.5f;
        for (var k = 0; k < sides; k++)
        {
            var (sin, cos) = MathF.SinCos(MathF.PI * (2f * k + 1f) / sides);
            corners[k] = at + right * (sin * size.X * reach) + ahead * (cos * size.Y * reach);
        }
        return corners;
    }

    // Rows of quads through these, every column a plane of its own: names[k] is the one between the corners k-1 and k
    // (the first is ahead), tones the same. Closed ends are a face each, names[sides] and names[sides + 1].
    public static int[] Tube(MeshEdit m, IReadOnlyList<Row> rows, int template, IReadOnlyList<string> names, string gradient, IReadOnlyList<float> tones, bool first, bool last)
    {
        var sides = rows.Max(r => r.Corners.Length);
        var at = rows.Select(r =>
        {
            var its = new int[r.Corners.Length];
            for (var k = 0; k < its.Length; k++)
            {
                its[k] = m.AddVertex(r.Corners[k]);
                m.SetWeights(its[k], r.Weights[k]);
            }
            return its;
        }).ToArray();
        var made = new List<(int Face, int Column)>();
        for (var r = 0; r + 1 < at.Length; r++)
            for (var k = 0; k < sides; k++)
            {
                var (a, b) = (at[r], at[r + 1]);
                var before = (k + sides - 1) % sides;
                int[] corners = [a[a.Length == 1 ? 0 : before], a[a.Length == 1 ? 0 : k], b[b.Length == 1 ? 0 : k], b[b.Length == 1 ? 0 : before]];
                corners = [.. corners.Distinct()];
                if (corners.Length > 2) made.Add((Face(corners, k), k));
            }
        if (first && at[0].Length > 2) made.Add((Face([.. at[0].Reverse()], sides), sides));
        if (last && at[^1].Length > 2) made.Add((Face([.. at[^1]], sides + 1), sides + 1));
        // The rows run up or down, to the right or to the left: outward is away from the line they go round.
        if (Outward(m, made.Select(f => (m.FaceVertices(f.Face), false))) < 0f)
            foreach (var (f, _) in made) m.SetFace(f, [.. m.FaceVertices(f).Reverse()], [.. m.CornerTones(f).Reverse()]);
        foreach (var column in made.GroupBy(f => f.Column)) MeshPlanes.Assign(m, column.Select(f => f.Face), names[column.Key], gradient, tones[column.Key % tones.Count]);
        return [.. made.Select(f => f.Face)];

        int Face(int[] corners, int column)
        {
            var f = m.AddFace(template, corners, [.. corners.Select(_ => tones[column % tones.Count])], after: false);
            m.SetFacePlane(f, "");
            return f;
        }
    }

    // These faces once more, `off` further out and weighted as they are. edge: how thick it is, with walls where it ends
    // and the lining as its inner side; 0: a sheet. name: a face's plane there. Returns the outer faces, then the rest.
    public static (int[] Outer, int[] Inner, string Split) Cloth(MeshEdit m, IReadOnlyCollection<int> faces, float off, float edge, Func<int, string> name, string? gradient, float? tone, (string Plane, string Gradient, float Tone) lining)
    {
        var chosen = faces.Where(m.IsFaceLive).ToHashSet();
        var out_ = Offsets(m, chosen);
        var (outer, inner) = (new Dictionary<int, int>(), new Dictionary<int, int>());
        foreach (var v in out_.Keys)
        {
            outer[v] = Lifted(v, off);
            if (edge > 0f) inner[v] = Lifted(v, off - edge);
        }
        // Where it ends: an edge that no other of these has the other way round, at the same places.
        var ways = chosen.SelectMany(f => Edges(m.FaceVertices(f))).Select(e => (m.Position(e.A), m.Position(e.B))).ToHashSet();
        var rim = chosen.SelectMany(f => Edges(m.FaceVertices(f)).Where(e => !ways.Contains((m.Position(e.B), m.Position(e.A)))).Select(e => (e.A, e.B, Face: f))).ToList();
        var made = new List<(int Of, int Face)>();
        // Bent ones are split over the same corners in both layers, so that neither comes through the other.
        var middle = MeshMiddle.Of([.. Enumerable.Range(0, m.VertexCount).Where(m.IsVertexLive).Select(m.Position)]);
        var cuts = new Dictionary<int, int[][]>();
        foreach (var f in chosen)
        {
            var face = m.AddFace(f, [.. m.FaceVertices(f).Select(v => outer[v])], m.CornerTones(f), after: false);
            m.SetFacePlane(face, "");
            made.Add((f, face));
        }
        var bent = MeshBent.Find(m, made.Select(f => f.Face), middle, out var furthest);
        foreach (var (face, cut) in bent) cuts[made.Find(f => f.Face == face).Of] = cut;
        made = [.. made.SelectMany(p => cuts.TryGetValue(p.Of, out var cut) ? MeshBent.Split(m, p.Face, cut).Select(f => (p.Of, f)) : [p])];
        // The marks inside it go with it, then every plane its colour.
        foreach (var f in chosen)
            foreach (var (a, b) in Edges(m.FaceVertices(f)))
                if (m.IsSharp(a, b)) m.SetSharp(outer[a], outer[b], true);
        foreach (var plane in made.GroupBy(f => name(f.Of)))
        {
            var its = plane.Select(p => p.Face).ToArray();
            if (plane.Key.Length > 0) MeshPlanes.Assign(m, its, plane.Key, gradient, tone);
            else if (gradient != null || tone != null)
                foreach (var f in its) m.SetFaceColour(f, gradient ?? m.FaceGradient(f), tone ?? m.FaceTone(f));
        }
        var rest = new List<int>();
        if (edge > 0f)
        {
            foreach (var f in chosen)
            {
                var corners = m.FaceVertices(f);
                foreach (var piece in cuts.TryGetValue(f, out var cut) ? cut : [[.. Enumerable.Range(0, corners.Length)]]) rest.Add(Back([.. piece.Reverse().Select(k => inner[corners[k]])], f));
            }
            foreach (var (a, b, f) in rim) rest.Add(Back([outer[b], outer[a], inner[a], inner[b]], f));
            MeshPlanes.Assign(m, rest, lining.Plane, lining.Gradient, lining.Tone);
        }
        return ([.. made.Select(f => f.Face)], [.. rest], MeshBent.Say(cuts.Count, furthest));

        int Lifted(int v, float by)
        {
            var made = m.AddVertex(m.Position(v) + out_[v] * by);
            m.SetWeights(made, m.Weights(v));
            return made;
        }
        int Back(int[] corners, int like)
        {
            var f = m.AddFace(like, corners, [.. corners.Select(_ => lining.Tone)], after: false);
            m.SetFacePlane(f, "");
            return f;
        }
    }

    // A band between two open edges that go round, each in the order in which its own faces run along it: quads where both have
    // as many corners, else triangles, by the shortest lines across in all.
    public static int[] Band(MeshEdit m, int[] a, int[] b, int template, float tone)
    {
        var (n, k) = (a.Length, b.Length);
        float Far(int i, int j) => Vector3.Distance(m.Position(a[i % n]), m.Position(b[((-j) % k + k) % k]));
        var faces = new List<int>();
        if (n == k)
        {
            var turn = Enumerable.Range(0, k).MinBy(t => Enumerable.Range(0, n).Sum(i => Far(i, i + t)));
            for (var i = 0; i < n; i++) Face(a[(i + 1) % n], a[i], B(i + turn), B(i + turn + 1));
            return [.. faces];
        }
        // From the two that lie nearest round to them again.
        var (first, start) = Enumerable.Range(0, n * k).Select(x => (x / k, x % k)).MinBy(x => Far(x.Item1, x.Item2));
        var sum = new float[n + 1, k + 1];
        for (var i = 0; i <= n; i++)
            for (var j = 0; j <= k; j++)
                sum[i, j] = i + j == 0 ? 0f : Far(first + i, start + j) + MathF.Min(i > 0 ? sum[i - 1, j] : float.MaxValue, j > 0 ? sum[i, j - 1] : float.MaxValue);
        for (var (i, j) = (n, k); i + j > 0;)
            if (j == 0 || i > 0 && sum[i - 1, j] <= sum[i, j - 1])
            {
                i--;
                Face(a[(first + i + 1) % n], a[(first + i) % n], B(start + j));
            }
            else
            {
                j--;
                Face(B(start + j), B(start + j + 1), a[(first + i) % n]);
            }
        return [.. faces];

        int B(int j) => b[((-j) % k + k) % k];
        void Face(params int[] corners)
        {
            faces.Add(m.AddFace(template, corners, [.. corners.Select(_ => tone)], after: false));
            m.SetFacePlane(faces[^1], "");
        }
    }

    // Which way and how much each vertex of these goes, so that every face of its goes out by 1: further at a corner, never
    // more than twice as far. What lies at one place goes one way.
    private static Dictionary<int, Vector3> Offsets(MeshEdit m, HashSet<int> faces)
    {
        var at = new Dictionary<Vector3, List<Vector3>>();
        foreach (var f in faces)
        {
            if (m.FaceNormal(f) is var normal && normal.LengthSquared() < 1e-20f) continue;
            normal = Vector3.Normalize(normal);
            foreach (var v in m.FaceVertices(f))
            {
                if (!at.TryGetValue(m.Position(v), out var its)) at[m.Position(v)] = its = [];
                if (!its.Exists(n => Vector3.Dot(n, normal) > 0.999f)) its.Add(normal);
            }
        }
        var ways = new Dictionary<int, Vector3>();
        foreach (var v in faces.SelectMany(m.FaceVertices).Distinct())
        {
            if (!at.TryGetValue(m.Position(v), out var normals)) { ways[v] = Vector3.Zero; continue; }
            var sum = normals.Aggregate(Vector3.Zero, (a, b) => a + b);
            if (sum.LengthSquared() < 1e-8f) { ways[v] = Vector3.Zero; continue; }
            var way = Vector3.Normalize(sum);
            ways[v] = way * MathF.Min(1f / MathF.Max(normals.Min(n => Vector3.Dot(n, way)), 0.5f), 2f);
        }
        return ways;
    }
}
