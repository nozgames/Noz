//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `profile <faces> x=0.9:0.14,1.1:0.17,1.3:0.12`: a trunk or a leg brought onto an outline in one step: at each height so far from
//  its middle to the sides (`x`), to front and back (`z`), and between the heights told on one smooth curve. Only what is
//  named moves, so an arm beside it stays.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float OnMiddlePlane = 0.001f, Narrowest = 1e-4f, Ragged = 0.03f;

    private void Profile(Words words)
    {
        (float At, float Half)[]? Told(string name)
        {
            if (words[name] is not { } text) return null;
            var points = text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':') is [var y, var half] && Text.Number(y, out var at) && Text.Number(half, out var wide) && wide > 0f ? (At: at, Half: wide)
                : throw new ArtException($"`{words.Text}`: {name}={p} is height:half width in metres, as {name}=0.9:0.14,1.1:0.17")).OrderBy(p => p.At).ToArray();
            if (points.Length < 2 || Enumerable.Range(1, points.Length - 1).Any(i => points[i].At - points[i - 1].At < 1e-4f)) throw new ArtException($"`{words.Text}`: {name}= needs two heights or more, each once");
            return points;
        }
        var (side, front) = (Told("x"), Told("z"));
        if (side == null && front == null) throw new ArtException($"`{words.Text}`: x=<height>:<half width>,.. or z=<height>:<half depth>,.. or both");
        var faces = Faces(words, out _);
        var middle = MeshMiddle.Of(Mesh.Vertices);
        int[] its = [.. Numbers([.. Used(faces)])];
        var edges = Choice.Edges([.. Mesh.Faces.Where((_, f) => faces[f])]).Keys.ToArray();
        var places = Mesh.Vertices.ToArray();
        var said = new List<string>();
        foreach (var (axis, outline) in new[] { (0, side), (2, front) })
        {
            if (outline == null) continue;
            var fade = (outline[^1].At - outline[0].At) * 0.25f;
            var was = its.Select(v => Mesh.Vertices[v][axis]).ToArray();
            // Over the middle, or up to it: its middle is the body's. A limb has its own at each height.
            var body = axis == 0 && was.Min() < middle + OnMiddlePlane && was.Max() > middle - OnMiddlePlane;
            var (found, first, last) = (0, 0f, 0f);
            foreach (var v in its)
            {
                var (y, c) = (Mesh.Vertices[v].Y, Mesh.Vertices[v][axis]);
                if (y < outline[0].At - fade || y > outline[^1].At + fade) continue;
                var (centre, half) = Wide(axis, body, y, c);
                // At a ragged end of what is named only a tip of it is left: as wide as it is just beside that.
                foreach (var beside in new[] { y - Ragged, y + Ragged })
                    if (Wide(axis, body, beside, float.NaN) is var more && more.Half * 0.6f > half) (centre, half) = more;
                if (half < Narrowest) continue;
                // Past the heights told it goes back to what it was.
                var share = y < outline[0].At ? 1f - (outline[0].At - y) / fade : y > outline[^1].At ? 1f - (y - outline[^1].At) / fade : 1f;
                share = share * share * (3f - 2f * share);
                places[v][axis] = centre + (c - centre) * (1f + (Curve(outline, y) / half - 1f) * share);
                if (found++ == 0) (first, last) = (float.MaxValue, 0f);
                var ratio = Curve(outline, y) / half;
                if (share > 0.99f) (first, last) = (MathF.Min(first, ratio), MathF.Max(last, ratio));
            }
            if (found == 0 || last == 0f) throw new ArtException(FormattableString.Invariant($"`{words.Text}`: none of these lies between {outline[0].At:0.###} and {outline[^1].At:0.###} m up"));
            said.Add(FormattableString.Invariant($"{(axis == 0 ? "across" : "front to back")} {first:0.##} to {last:0.##} times as wide as it was"));
        }

        // How wide it is at a height, through its edges there.
        (float Centre, float Half) Wide(int axis, bool body, float y, float own)
        {
            var (low, high) = float.IsNaN(own) ? (float.MaxValue, float.MinValue) : (own, own);
            foreach (var (a, b) in edges)
            {
                var (p, q) = (Mesh.Vertices[a], Mesh.Vertices[b]);
                if (y < MathF.Min(p.Y, q.Y) || y > MathF.Max(p.Y, q.Y)) continue;
                var at = MathF.Abs(q.Y - p.Y) < 1e-6f ? p[axis] : p[axis] + (q[axis] - p[axis]) * ((y - p.Y) / (q.Y - p.Y));
                (low, high) = (MathF.Min(low, at), MathF.Max(high, at));
                if (MathF.Abs(q.Y - p.Y) < 1e-6f) (low, high) = (MathF.Min(low, q[axis]), MathF.Max(high, q[axis]));
            }
            if (low > high) return (0f, 0f);
            var centre = body ? middle : (low + high) * 0.5f;
            return (centre, MathF.Max(high - centre, centre - low));
        }

        int[] moved = [.. its.Where(v => Vector3.DistanceSquared(places[v], Mesh.Vertices[v]) > 1e-12f)];
        if (moved.Length == 0) throw Idle(words, "it has this outline already", Numbers(faces));
        var edit = Begin();
        foreach (var v in moved) edit.SetPosition(v, places[v]);
        if (words.On("both"))
        {
            var twins = Twins();
            Alone(words, [.. moved.Where(v => twins[v] < 0)], moved.Length);
            foreach (var v in moved) if (twins[v] >= 0 && !moved.Contains(twins[v])) edit.SetPosition(twins[v], places[v] with { X = 2f * middle - places[v].X });
        }
        // What isn't named and hangs on it at a corner stays, and would stand out where that went far.
        const float Much = 0.01f;
        var all = its.ToHashSet();
        var gone = moved.Where(v => Vector3.Distance(places[v], Mesh.Vertices[v]) > Much).ToHashSet();
        int[] stay = [.. Mesh.Faces.Where(f => f.Vertices.Any(gone.Contains)).SelectMany(f => f.Vertices).Where(v => !all.Contains(v)).Distinct().Order()];
        if (stay.Length > 0) Doubts.Add($"{Of(stay.Length, "vertices")} beside these were not named and stay while their neighbours went more than {Much * 100f:0} cm: vertices:{Look.Few([.. stay.Select(v => $"{v}")], 12)}, {string.Join("; ", Spots(stay, 3).Select(s => s.Said))}: name them too, or `move` them after");
        var far = moved.Max(v => Vector3.Distance(places[v], Mesh.Vertices[v]));
        Commit(edit, Numbers(faces), FormattableString.Invariant($"{Of(moved.Length, "vertices")} brought onto the outline, {string.Join(", ", said)}, at most {far * 100f:0.#} cm"));
    }

    // Through the points told, never past them between two: no waist narrower than the narrowest that is told.
    private static float Curve((float At, float Half)[] points, float y)
    {
        if (y <= points[0].At) return points[0].Half;
        if (y >= points[^1].At) return points[^1].Half;
        var i = Array.FindIndex(points, p => p.At > y) - 1;
        float Slope(int k) => (points[k + 1].Half - points[k].Half) / (points[k + 1].At - points[k].At);
        float Tangent(int k)
        {
            if (k == 0) return Slope(0);
            if (k == points.Length - 1) return Slope(k - 1);
            var (a, b) = (Slope(k - 1), Slope(k));
            return a * b <= 0f ? 0f : 2f * a * b / (a + b);
        }
        var wide = points[i + 1].At - points[i].At;
        var t = (y - points[i].At) / wide;
        var (t2, t3) = (t * t, t * t * t);
        return (2f * t3 - 3f * t2 + 1f) * points[i].Half + (t3 - 2f * t2 + t) * wide * Tangent(i) + (3f * t2 - 2f * t3) * points[i + 1].Half + (t3 - t2) * wide * Tangent(i + 1);
    }

    // ---- rows ----

    // `rows <tube> by=2 round=on`: each row of quads round it becomes so many, on a curve through the rows that are there.
    private void Rows(Words words)
    {
        var faces = Faces(words, alike: true);
        var by = (int)(words.Number("by") ?? 2f);
        if (by is < 2 or > 8) throw new ArtException($"`{words.Text}`: by= is 2 to 8, so many rows out of each");
        var round = words.On("round");
        MeshFace[] all = [.. Mesh.Faces];
        var quads = Enumerable.Range(0, all.Length).Select(f => faces[f] && all[f].Vertices.Length == 4 && MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count)).ToArray();
        if (!quads.Contains(true)) throw new ArtException($"`{words.Text}`: none of these has four corners: `quads` makes them");
        var sides = Choice.Edges(all);
        static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
        // Edges that lie opposite one another in the quads: a band goes over them, round the tube or along it. Whether it closes is seen on the
        // whole tube, however little of it is named.
        var whole = all.Select(f => f.Vertices.Length == 4 && MeshFile.IsFaceUsable(f, Mesh.Vertices.Count)).ToArray();
        var seen = new HashSet<(int, int)>();
        var bands = new List<(List<(int, int)> Edges, HashSet<int> Faces, bool Closed, float Lean)>();
        foreach (var start in Numbers(quads))
            for (var k = 0; k < 2; k++)
            {
                var first = Key(all[start].Vertices[k], all[start].Vertices[k + 1]);
                if (seen.Contains(first)) continue;
                var (band, its, closed, along, across) = (new List<(int, int)> { first }, new HashSet<int>(), false, 0f, 0f);
                seen.Add(first);
                foreach (var way in sides[first].Where(f => whole[f]).ToArray())
                {
                    var (edge, face) = (first, way);
                    while (true)
                    {
                        var v = all[face].Vertices;
                        var at = Enumerable.Range(0, 4).First(i => Key(v[i], v[(i + 1) % 4]) == edge);
                        if (quads[face] && its.Add(face))
                        {
                            var (axis, _) = FaceRow.Along(Mesh, all[face]);
                            along += MathF.Abs(Vector3.Dot(Vector3.Normalize(Mesh.Vertices[v[(at + 1) % 4]] - Mesh.Vertices[v[at]] + new Vector3(1e-9f)), axis));
                            across += MathF.Abs(Vector3.Dot(Vector3.Normalize(Mesh.Vertices[v[(at + 2) % 4]] - Mesh.Vertices[v[(at + 1) % 4]] + new Vector3(1e-9f)), axis));
                        }
                        edge = Key(v[(at + 2) % 4], v[(at + 3) % 4]);
                        if (edge == first) { closed = true; break; }
                        if (!seen.Add(edge)) break;
                        band.Add(edge);
                        var next = sides[edge].FindIndex(f => f != face && whole[f]);
                        if (next < 0) break;
                        face = sides[edge][next];
                    }
                    if (closed) break;
                }
                if (closed || along > across) bands.Add((band, its, closed, along / MathF.Max(along + across, 1e-6f)));
            }
        // One way for each quad: what goes round before what only lies across the bone. A thick sleeve closes both ways, over its hem and back
        // inside: there too the one across the bone.
        var (cut, done) = (new HashSet<(int, int)>(), new HashSet<int>());
        foreach (var band in bands.OrderByDescending(b => b.Closed).ThenByDescending(b => b.Lean))
        {
            if (band.Faces.Overlaps(done)) continue;
            done.UnionWith(band.Faces);
            cut.UnionWith(band.Edges.Where(e => sides[e].Exists(f => band.Faces.Contains(f))));
        }
        if (cut.Count == 0) throw new ArtException($"`{words.Text}`: no band of quads goes round there");

        var beside = new Dictionary<int, List<int>>();
        foreach (var (a, b) in cut) foreach (var (v, o) in new[] { (a, b), (b, a) }) (beside.TryGetValue(v, out var list) ? list : beside[v] = []).Add(o);
        var edit = Begin();
        var made = new Dictionary<(int, int), int[]>();                // from the lower number to the higher
        foreach (var (a, b) in cut.Order())
        {
            var (p, q) = (Mesh.Vertices[a], Mesh.Vertices[b]);
            var (from, to) = (Way(a, b), Way(b, a));
            var sharp = edit.IsSharp(a, b);
            var its = new int[by - 1];
            for (var i = 1; i < by; i++)
            {
                var t = i / (float)by;
                var (t2, t3) = (t * t, t * t * t);
                var place = !round || from == null && to == null ? Vector3.Lerp(p, q, t)
                    : (2f * t3 - 3f * t2 + 1f) * p + (t3 - 2f * t2 + t) * (from ?? (3f * (q - p) + to!.Value) * 0.5f) + (3f * t2 - 2f * t3) * q - (t3 - t2) * (to ?? (3f * (p - q) + from!.Value) * 0.5f);
                its[i - 1] = edit.AddVertex(Rounded(place));
                edit.SetWeights(its[i - 1], MeshFile.LerpWeights(Mesh.WeightsOf(a), Mesh.WeightsOf(b), t));
            }
            made[(a, b)] = its;
            if (sharp)
            {
                int[] line = [a, .. its, b];
                for (var i = 1; i < line.Length; i++) edit.SetSharp(line[i - 1], line[i], true);
            }
        }
        // The way the curve goes at `at` toward `to`, as long as that edge; null where it ends.
        Vector3? Way(int at, int to)
        {
            if (beside[at].Where(o => o != to).ToArray() is not [var other]) return null;
            var (ahead, back) = (Vector3.Distance(Mesh.Vertices[at], Mesh.Vertices[to]), Vector3.Distance(Mesh.Vertices[at], Mesh.Vertices[other]));
            return ahead + back < 1e-6f ? null : (Mesh.Vertices[to] - Mesh.Vertices[other]) / (ahead + back) * ahead;
        }
        int[] Line(int a, int b) => a < b ? [a, .. made[(a, b)], b] : [a, .. made[(b, a)].Reverse(), b];
        var (left, split, polygons) = (new List<int>(), 0, new List<int>());
        for (var f = 0; f < all.Length; f++)
        {
            if (!edit.IsFaceLive(f)) continue;
            var (v, tones) = (edit.FaceVertices(f), edit.CornerTones(f));
            var k = quads[f] ? cut.Contains(Key(v[0], v[1])) ? 0 : cut.Contains(Key(v[1], v[2])) ? 1 : -1 : -1;
            if (k >= 0)
            {
                int[] c = [.. Enumerable.Range(k, 4).Select(i => i % 4)];
                var (one, two) = (Line(v[c[0]], v[c[1]]), Line(v[c[3]], v[c[2]]));
                for (var i = 0; i < by; i++)
                {
                    float Tone(int a, int b, int n) => tones[a] + (tones[b] - tones[a]) * n / by;
                    int[] corners = [one[i], one[i + 1], two[i + 1], two[i]];
                    float[] shades = [Tone(c[0], c[1], i), Tone(c[0], c[1], i + 1), Tone(c[3], c[2], i + 1), Tone(c[3], c[2], i)];
                    if (i == 0) { edit.SetFace(f, corners, shades); left.Add(f); }
                    else left.Add(edit.AddFace(f, corners, shades));
                }
                split++;
                continue;
            }
            // One beside it that isn't split has the new points on its edge.
            if (!Enumerable.Range(0, v.Length).Any(i => made.ContainsKey(Key(v[i], v[(i + 1) % v.Length])))) continue;
            var (ring, light) = (new List<int>(), new List<float>());
            for (var i = 0; i < v.Length; i++)
            {
                var (a, b) = (v[i], v[(i + 1) % v.Length]);
                int[] line = made.ContainsKey(Key(a, b)) ? Line(a, b) : [a, b];
                for (var n = 0; n + 1 < line.Length; n++) { ring.Add(line[n]); light.Add(tones[i] + (tones[(i + 1) % v.Length] - tones[i]) * n / (line.Length - 1)); }
            }
            edit.SetFace(f, [.. ring], [.. light]);
            polygons.Add(f);
        }
        var bent = MeshBent.SplitAll(edit, [.. left, .. polygons], MeshMiddle.Of(Mesh.Vertices), out var parted, out var furthest);
        Commit(edit, left.Concat(bent.Except(polygons)).Distinct(), $"{Of(split, "quads")} made {split * by}, {by} rows out of each{(round ? ", on a curve through what was there" : "")}{(polygons.Count > 0 ? $"; {Of(polygons.Count, "faces")} beside them got corners on their edges" : "")}{MeshBent.Say(parted, furthest)}");
    }
}
