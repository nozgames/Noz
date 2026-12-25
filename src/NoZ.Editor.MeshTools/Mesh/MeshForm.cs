//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A form out of chosen planes: each a loop of vertices with a name, a gradient and a tone. A loop may be written
//  round either way: the planes are turned so that they agree with one another and with the faces they touch, and
//  what touches none faces away from its own middle. What can't be a surface is said, all of it at once and by name.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class MeshForm
{
    public sealed record Plane(string Name, int[] Corners, string Gradient, float Tone);

    // Faces: of each plane, in the order they were given; one that is bent too much is several (MeshBent), told in Split.
    // Bent: planes whose corners don't lie in one, by how far the furthest is off.
    public sealed record Made(int[] Faces, List<(string Plane, float By, int Corner)> Bent, string Split);

    private const float Slack = 0.0015f;                // a corner this far off its plane is no fault of the hand

    // Null when something is wrong (said in `wrong`); then `m` is as it was. template: the face whose part the new
    // ones join, -1: the last part's.
    public static Made? Add(MeshEdit m, IReadOnlyList<Plane> planes, int template, List<string> wrong)
    {
        var count = wrong.Count;
        foreach (var plane in planes)
            if (Crossing(m, plane.Corners) is { } better) wrong.Add($"{plane.Name}: its corners don't go round it, two of its edges cross; in order round it they are {string.Join(',', better.Select(v => Called(m, v)))}");

        // Who has each edge: the planes, and the faces that are there.
        var edges = new Dictionary<(int, int), List<int>>();
        for (var p = 0; p < planes.Count; p++)
            foreach (var (a, b) in Edges(planes[p].Corners))
            {
                if (!edges.TryGetValue(MeshTopology.Key(a, b), out var list)) edges[MeshTopology.Key(a, b)] = list = [];
                list.Add(p);
            }
        var there = new Dictionary<(int, int), List<int>>();
        foreach (var (edge, its) in edges)
        {
            var sides = new List<int>();
            m.EdgeFaces(edge.Item1, edge.Item2, sides);
            there[edge] = sides;
            if (its.Count + sides.Count > 2)
                wrong.Add($"the edge {Called(m, edge.Item1)}-{Called(m, edge.Item2)} is in {its.Count + sides.Count} planes, an edge has two sides: {string.Join(", ", its.Select(p => planes[p].Name).Concat(sides.Select(f => Of(m, f))))}");
        }
        if (wrong.Count > count) return null;

        // Turned to agree, from the faces that are there on, then from any plane of what is left.
        var turn = new bool?[planes.Count];
        for (var p = 0; p < planes.Count; p++)
            foreach (var (a, b) in Edges(planes[p].Corners))
                if (turn[p] == null && there[MeshTopology.Key(a, b)] is [var face]) turn[p] = m.HasDirectedEdge(face, a, b);
        Spread([.. Enumerable.Range(0, planes.Count).Where(p => turn[p] != null)]);
        for (var p = 0; p < planes.Count; p++)
        {
            if (turn[p] != null) continue;
            turn[p] = false;
            var piece = Spread([p]);
            if (Outward(m, piece.Select(q => (planes[q].Corners, turn[q]!.Value))) >= 0f) continue;
            foreach (var q in piece) turn[q] = !turn[q];
        }
        foreach (var (edge, its) in edges)
        {
            var ways = its.Select(p => (planes[p].Name, Way: Along(planes[p].Corners, edge) != turn[p]!.Value)).Concat(there[edge].Select(f => (Of(m, f), m.HasDirectedEdge(f, edge.Item1, edge.Item2)))).ToArray();
            if (ways.Length == 2 && ways[0].Item2 == ways[1].Item2)
                wrong.Add($"{ways[0].Item1} and {ways[1].Item1} can't both face outward along {Called(m, edge.Item1)}-{Called(m, edge.Item2)}: a plane near them has a wrong corner");
        }
        if (wrong.Count > count) return null;

        var bent = new List<(string, float, int)>();
        var faces = new int[planes.Count];
        for (var p = 0; p < planes.Count; p++)
        {
            var plane = planes[p];
            int[] corners = turn[p]!.Value ? [.. plane.Corners.Reverse()] : plane.Corners;
            faces[p] = m.AddFace(template, corners, [.. corners.Select(_ => MeshFile.RoundTone(plane.Tone))], after: false);
            m.SetFaceColour(faces[p], plane.Gradient, MeshFile.RoundTone(plane.Tone));
            m.SetFacePlane(faces[p], "");
            var (middle, normal) = Flat(m, corners);
            var off = corners.MaxBy(v => MathF.Abs(Vector3.Dot(m.Position(v) - middle, normal)));
            var by = MathF.Abs(Vector3.Dot(m.Position(off) - middle, normal));
            if (by > Slack) bent.Add((plane.Name, by, off));
        }
        foreach (var its in Enumerable.Range(0, planes.Count).GroupBy(p => planes[p].Name)) MeshPlanes.Assign(m, its.Select(p => faces[p]), its.Key, planes[its.First()].Gradient, planes[its.First()].Tone);
        return new Made([.. MeshBent.SplitAll(m, faces, MeshMiddle.Of([.. Enumerable.Range(0, m.VertexCount).Where(m.IsVertexLive).Select(m.Position)]), out var split, out var furthest)], bent, MeshBent.Say(split, furthest));

        // Those that hang on these, turned as they ask.
        List<int> Spread(List<int> from)
        {
            for (var i = 0; i < from.Count; i++)
                foreach (var (a, b) in Edges(planes[from[i]].Corners))
                    foreach (var q in edges[MeshTopology.Key(a, b)])
                    {
                        if (turn[q] != null) continue;
                        turn[q] = Along(planes[q].Corners, (a, b)) != turn[from[i]]!.Value;
                        from.Add(q);
                    }
            return from;
        }
    }

    public static string Called(MeshEdit m, int v) => m.Name(v) is { Length: > 0 } name ? name : $"v{v}";
    private static string Of(MeshEdit m, int f) => m.FacePlane(f) is { Length: > 0 } plane ? $"{plane} (there already)" : $"face {f} (there already)";

    private static IEnumerable<(int A, int B)> Edges(int[] corners) => corners.Select((v, k) => (v, corners[(k + 1) % corners.Length]));
    private static bool Along(int[] corners, (int A, int B) edge) => Array.IndexOf(corners, edge.A) is >= 0 and var at && corners[(at + 1) % corners.Length] == edge.B;

    // The plane that lies best in a loop.
    private static (Vector3 Middle, Vector3 Normal) Flat(MeshEdit m, int[] corners)
    {
        var (middle, area) = (Vector3.Zero, Vector3.Zero);
        for (var k = 0; k < corners.Length; k++)
        {
            middle += m.Position(corners[k]) / corners.Length;
            area += Vector3.Cross(m.Position(corners[k]), m.Position(corners[(k + 1) % corners.Length]));
        }
        return (middle, area.LengthSquared() > 1e-20f ? Vector3.Normalize(area) : Vector3.Zero);
    }

    // How much a piece faces away from its middle; one that is flat, away from the mesh's.
    private static float Outward(MeshEdit m, IEnumerable<(int[] Corners, bool Turn)> piece)
    {
        var its = piece.ToArray();
        var all = its.SelectMany(p => p.Corners).Distinct().ToArray();
        var middle = all.Aggregate(Vector3.Zero, (sum, v) => sum + m.Position(v)) / all.Length;
        var size = 0f;
        var sum = Of(middle);
        if (MathF.Abs(sum) > size * 0.02f) return sum;
        var (whole, count) = (Vector3.Zero, 0);
        for (var v = 0; v < m.VertexCount; v++)
            if (m.IsVertexLive(v)) (whole, count) = (whole + m.Position(v), count + 1);
        return Of(whole / Math.Max(count, 1));

        float Of(Vector3 from)
        {
            (size, var total) = (0f, 0f);
            foreach (var (corners, turn) in its)
            {
                var area = Vector3.Zero;
                for (var k = 0; k < corners.Length; k++) area += Vector3.Cross(m.Position(corners[k]) - from, m.Position(corners[(k + 1) % corners.Length]) - from);
                var away = Flat(m, corners).Middle - from;
                total += Vector3.Dot(away, area) * (turn ? -1f : 1f);
                size += area.Length() * away.Length();
            }
            return total;
        }
    }

    // Null when no two of its edges cross; else its corners in their order round the middle.
    private static int[]? Crossing(MeshEdit m, int[] corners)
    {
        if (corners.Length < 4) return null;
        // By the triangle that is largest: the loop's own area may be nothing when it crosses.
        var normal = Vector3.Zero;
        for (var i = 0; i < corners.Length; i++)
            for (var j = i + 1; j < corners.Length; j++)
                for (var k = j + 1; k < corners.Length; k++)
                    if (Vector3.Cross(m.Position(corners[j]) - m.Position(corners[i]), m.Position(corners[k]) - m.Position(corners[i])) is var n && n.LengthSquared() > normal.LengthSquared()) normal = n;
        if (normal.LengthSquared() < 1e-20f) return null;
        normal = Vector3.Normalize(normal);
        var right = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, normal));
        var up = Vector3.Cross(normal, right);
        var flat = corners.Select(v => new Vector2(Vector3.Dot(m.Position(v), right), Vector3.Dot(m.Position(v), up))).ToArray();
        var crosses = false;
        for (var i = 0; i < flat.Length && !crosses; i++)
            for (var j = i + 2; j < flat.Length && !crosses; j++)
                if (i != 0 || j != flat.Length - 1) crosses = Cross(flat[i], flat[i + 1], flat[j], flat[(j + 1) % flat.Length]);
        if (!crosses) return null;
        var middle = flat.Aggregate(Vector2.Zero, (a, b) => a + b) / flat.Length;
        return [.. corners.Zip(flat).OrderBy(c => MathF.Atan2(c.Second.Y - middle.Y, c.Second.X - middle.X)).Select(c => c.First)];

        static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            static float Side(Vector2 a, Vector2 b, Vector2 p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            return Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;
        }
    }
}
