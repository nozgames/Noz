//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Steps that go by a line drawn in a view (Drawn.cs): faces cut along it, a border laid straight.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // ---- cut ----

    private const float Snap = 0.004f;                  // m, on a body

    private void CutLine(Words words)
    {
        if (words["across"] != null || words["at"] != null) throw new ArtException($"`{words.Text}`: line= or across= and at=, not both");
        var faces = Faces(words, alike: true);
        var one = faces;
        if (words.On("both"))
        {
            // The line itself is for the side it is drawn on: the other's faces have its mirror image.
            var its = new Words { Text = words.Text, Verb = words.Verb };
            its.What.AddRange(words.What);
            one = Faces(its);
        }
        var line = Drawn.Parse(words.Text, Places(words, words["line"]!), words["view"] ?? "front");
        // Where several cuts cross a sliver is left beside a corner, and tears when a joint turns: told nothing, a corner is near
        // by the size of the mesh and of the edge the line crosses.
        var (snap, through) = (words.Number("snap"), words.On("through"));
        var most = MathF.Min(Snap, Mesh.Vertices.Aggregate(Box.Empty, (box, v) => box.With(v)).Size.Length() * 0.002f);
        var edit = Begin();
        var chosen = Enumerable.Range(0, one.Length).Where(f => one[f]).ToHashSet();
        var (left, bends, loose, away, slid) = (new List<int>(), 0, 0, 0, 0);
        var along = new HashSet<(int, int)>();              // edges that lie on the line as they are
        Slice(line, chosen);
        if (words.On("both")) Slice(line.Mirrored(MeshMiddle.Of(Mesh.Vertices)), [.. Enumerable.Range(0, faces.Length).Where(f => faces[f]), .. left]);
        if (left.Count == 0 && along.Count > 0) left.AddRange(along.SelectMany(e => edit.VertexFaces(e.Item1).Where(f => edit.HasEdge(f, e.Item1, e.Item2))));
        if (left.Count == 0) throw new ArtException($"`{words.Text}`: the line crosses none of these faces from one edge to another{(away > 0 ? $"; {away} are turned away from that view (through=on cuts them too)" : "")}");
        Slivers(edit, left);
        Commit(edit, left.Distinct(), $"{Of(left.Distinct().Count(), "faces")} on both sides of the line{(bends > 0 ? $", {Of(bends, "corners")} of it inside a face" : "")}{(loose > 0 ? "; an end of it lies inside a face: the cut stops at that face's edge before it" : "")}{(slid > 0 ? $"; {Of(slid, "corners")} close to it moved onto it" : "")}{(along.Count > 0 ? $"; {Of(along.Count, "edges")} lay along it already" : "")}");

        void Slice(Drawn line, HashSet<int> of)
        {
            var its = new List<(int Face, int[] Corners)>();
            foreach (var f in of.Where(edit.IsFaceLive).Order())
            {
                var corners = edit.FaceVertices(f);
                var facing = Vector3.Dot(Normal(edit, corners), line.ToEye);
                if ((through ? MathF.Abs(facing) : facing) > 0.02f) its.Add((f, corners)); else away++;
            }
            // Each edge once, so that both its faces meet in the same point: a corner when it is as near as that.
            var points = new Dictionary<(int, int), List<(float S, float T, int Node)>>();
            var nodes = new List<(int A, int B, float T)>();                        // the points on edges, numbered -1, -2 ...
            var took = new Dictionary<int, (float Far, int To, float T)>();       // the corners taken for on it, and where on an edge of theirs it passes
            foreach (var (_, corners) in its)
                for (var i = 0; i < corners.Length; i++)
                {
                    var key = MeshTopology.Key(corners[i], corners[(i + 1) % corners.Length]);
                    if (points.ContainsKey(key)) continue;
                    var (a, b) = (edit.Position(key.Item1), edit.Position(key.Item2));
                    var size = Vector3.Distance(a, b);
                    var near = snap ?? MathF.Min(most, size * 0.15f);
                    points[key] = [.. line.Crosses(a, b).Select(c =>
                    {
                        if (c.T * size <= near) { Passes(key.Item1, key.Item2, c.T); return (c.S, 0f, key.Item1); }
                        if ((1f - c.T) * size <= near) { Passes(key.Item2, key.Item1, 1f - c.T); return (c.S, 1f, key.Item2); }
                        nodes.Add((key.Item1, key.Item2, c.T));
                        return (c.S, c.T, -nodes.Count);
                    })];
                }
            void Passes(int corner, int to, float t)
            {
                var far = t * Vector3.Distance(edit.Position(corner), edit.Position(to));
                if (!took.TryGetValue(corner, out var had) || far < had.Far) took[corner] = (far, to, t);
            }
            // In each face the line's ways from edge to edge.
            var ways = new List<(int Face, List<(float S, int Node)> Hits)>();
            foreach (var (f, corners) in its)
            {
                var hits = new List<(float S, int Node)>();
                for (var i = 0; i < corners.Length; i++) foreach (var (s, _, node) in points[MeshTopology.Key(corners[i], corners[(i + 1) % corners.Length])]) hits.Add((s, node));
                hits = [.. hits.OrderBy(h => h.S).ThenBy(h => h.Node)];
                for (var i = hits.Count - 1; i > 0; i--) if (hits[i].Node == hits[i - 1].Node) hits.RemoveAt(i);
                ways.Add((f, hits));
            }
            var used = new Dictionary<int, int>();                                  // a point's number and its vertex, once a cut needs it
            int Vertex(int node)
            {
                if (node >= 0) return node;
                if (used.TryGetValue(node, out var v)) return v;
                var (a, b, t) = nodes[-node - 1];
                v = edit.AddVertexBetween(a, b, t, Rounded(Vector3.Lerp(edit.Position(a), edit.Position(b), t)));
                return used[node] = v;
            }
            var cuts = new List<(int Face, int From, int To, Vector2[] Bends)>();
            foreach (var (f, hits) in ways)
            {
                Vector2[] round = [.. edit.FaceVertices(f).Select(v => line.Of(edit.Position(v)))];
                // One that goes round comes back over its beginning.
                var goesRound = line.Closed && hits.Count > 1;
                for (var i = 0; i + (goesRound ? 0 : 1) < hits.Count; i++)
                {
                    var (from, to) = (hits[i], hits[(i + 1) % hits.Count]);
                    var last = line.Points.Length - 1;
                    var between = i + 1 < hits.Count ? Enumerable.Range(0, last + 1).Where(k => k > from.S + 1e-4f && k < to.S - 1e-4f).Select(k => line.Points[k]).ToArray()
                        : [.. Enumerable.Range(1, last).Where(k => k > from.S + 1e-4f).Concat(Enumerable.Range(1, last).Where(k => k < to.S - 1e-4f)).Select(k => line.Points[k])];
                    if (between.Any(p => !Drawn.Inside(round, p)) || from.Node == to.Node) continue;
                    if (between.Length == 0 && from.Node >= 0 && to.Node >= 0 && edit.HasEdge(f, from.Node, to.Node)) { along.Add(MeshTopology.Key(from.Node, to.Node)); continue; }
                    var middle = between.Length > 0 ? between[0] : line.Along((from.S + to.S) * 0.5f);
                    if (!Drawn.Inside(round, middle)) continue;
                    cuts.Add((f, Vertex(from.Node), Vertex(to.Node), [.. between.Where(p => Far(p, from.S) && Far(p, to.S))]));
                }
                foreach (var end in new[] { line.Points[0], line.Points[^1] })
                    if (!line.Closed && Drawn.Inside(round, end)) loose++;
                bool Far(Vector2 p, float s) => Vector2.Distance(p, line.Along(s)) > (snap ?? most);
            }
            // Every face at an edge with a new point takes it, so that nothing opens.
            var on = used.GroupBy(u => (nodes[-u.Key - 1].A, nodes[-u.Key - 1].B)).ToDictionary(g => g.Key, g => g.Select(u => (nodes[-u.Key - 1].T, Vertex: u.Value)).OrderBy(u => u.T).ToArray());
            foreach (var ((a, b), own) in on)
            {
                if (!edit.IsSharp(a, b)) continue;
                int[] all = [a, .. own.Select(p => p.Vertex), b];
                for (var i = 0; i + 1 < all.Length; i++) edit.SetSharp(all[i], all[i + 1], true);
            }
            foreach (var f in on.Keys.SelectMany(e => edit.VertexFaces(e.A).Where(f => edit.HasEdge(f, e.A, e.B))).Distinct().ToArray())
            {
                var (old, corners, tones) = (edit.FaceVertices(f), new List<int>(), new List<float>());
                for (var i = 0; i < old.Length; i++)
                {
                    var (a, b) = (old[i], old[(i + 1) % old.Length]);
                    corners.Add(a);
                    tones.Add(edit.CornerTone(f, i));
                    if (!on.TryGetValue(MeshTopology.Key(a, b), out var more)) continue;
                    foreach (var (t, v) in a < b ? more : more.Reverse())
                    {
                        corners.Add(v);
                        tones.Add(MeshFile.RoundTone(edit.CornerTone(f, i) + (edit.CornerTone(f, (i + 1) % old.Length) - edit.CornerTone(f, i)) * (a < b ? t : 1f - t)));
                    }
                }
                edit.SetFace(f, [.. corners], [.. tones]);
            }
            foreach (var group in cuts.GroupBy(c => c.Face))
            {
                var f = group.Key;
                var pieces = new List<(List<int> Corners, List<float> Tones)> { ([.. edit.FaceVertices(f)], [.. edit.CornerTones(f)]) };
                var flat = pieces[0].Corners.ToArray();
                foreach (var (_, from, to, inner) in group)
                {
                    var p = pieces.FindIndex(q => q.Corners.Contains(from) && q.Corners.Contains(to) && (pieces.Count == 1 || Drawn.Inside([.. q.Corners.Select(v => line.Of(edit.Position(v)))], inner.Length > 0 ? inner[0] : (line.Of(edit.Position(from)) + line.Of(edit.Position(to))) * 0.5f)));
                    if (p < 0) continue;
                    var (corners, tones) = pieces[p];
                    var (i, j) = (corners.IndexOf(from), corners.IndexOf(to));
                    var beside = Math.Abs(i - j) == 1 || Math.Abs(i - j) == corners.Count - 1;
                    if (i == j || beside && inner.Length == 0) continue;
                    int[] bent = [.. inner.Select((b, k) =>
                    {
                        var v = edit.AddVertexBetween(from, to, (k + 1f) / (inner.Length + 1f), Rounded(On(flat, b)));
                        bends++;
                        return v;
                    })];
                    float[] own = [.. bent.Select((_, k) => MeshFile.RoundTone(tones[i] + (tones[j] - tones[i]) * (k + 1f) / (bent.Length + 1f)))];
                    if (i > j) { (i, j) = (j, i); Array.Reverse(bent); Array.Reverse(own); }
                    // bent goes from i to j now.
                    pieces[p] = ([.. corners[i..(j + 1)], .. bent.Reverse()], [.. tones[i..(j + 1)], .. own.Reverse()]);
                    pieces.Add(([.. corners[j..], .. corners[..(i + 1)], .. bent], [.. tones[j..], .. tones[..(i + 1)], .. own]));
                }
                if (pieces.Count == 1) continue;
                edit.SetFace(f, [.. pieces[0].Corners], [.. pieces[0].Tones]);
                left.Add(f);
                foreach (var (corners, tones) in pieces.Skip(1)) left.Add(edit.AddFace(f, [.. corners], [.. tones]));
            }

            // A corner taken for on the line would make it waver: inside a plane it goes along its edge onto the line. One on a border,
            // a sharp or an open edge, or with a name, stays: that is somebody's.
            foreach (var corner in cuts.SelectMany(c => new[] { c.From, c.To }).Concat(along.SelectMany(e => new[] { e.Item1, e.Item2 })).Where(took.ContainsKey).Distinct().ToArray())
            {
                var (far, to, t) = took[corner];
                if (far < 0.0001f || edit.Name(corner).Length > 0 || !Within(corner)) continue;
                var (was, around) = (edit.Position(corner), edit.VertexFaces(corner).ToArray());
                var normals = around.Select(f => Normal(edit, edit.FaceVertices(f))).ToArray();
                edit.SetPosition(corner, Rounded(Vector3.Lerp(was, edit.Position(to), t)));
                if (around.Where((f, i) => Vector3.Dot(Normal(edit, edit.FaceVertices(f)), normals[i]) < 0.9f).Any()) { edit.SetPosition(corner, was); continue; }
                edit.SetWeights(corner, MeshFile.LerpWeights(edit.Weights(corner), edit.Weights(to), t));
                slid++;
            }

            bool Within(int v)
            {
                var around = edit.VertexFaces(v);
                var (plane, gradient, tone) = (edit.FacePlane(around[0]), edit.FaceGradient(around[0]), edit.FaceTone(around[0]));
                foreach (var f in around)
                {
                    if (edit.FacePlane(f) != plane || edit.FaceGradient(f) != gradient || !edit.HasCornerTones(f) && MathF.Abs(edit.FaceTone(f) - tone) > 0.005f) return false;
                    var c = edit.FaceVertices(f);
                    var k = Array.IndexOf(c, v);
                    foreach (var other in new[] { c[(k + 1) % c.Length], c[(k + c.Length - 1) % c.Length] })
                        if (edit.IsSharp(v, other) || edit.EdgeFaceCount(v, other) != 2) return false;
                }
                return true;
            }

            // Where a point of the picture lies on a face.
            Vector3 On(int[] corners, Vector2 p)
            {
                var positions = corners.Select(edit.Position).ToList();
                var (best, far) = (Vector3.Zero, float.MaxValue);
                foreach (var (a, b, c) in MeshImporter.Triangulate(positions, [.. Enumerable.Range(0, corners.Length)], Normal(edit, corners)))
                {
                    var (x, y, z) = (line.Of(positions[a]), line.Of(positions[b]) - line.Of(positions[a]), line.Of(positions[c]) - line.Of(positions[a]));
                    var area = y.X * z.Y - y.Y * z.X;
                    if (MathF.Abs(area) < 1e-12f) continue;
                    var d = p - x;
                    var (u, w) = ((d.X * z.Y - d.Y * z.X) / area, (y.X * d.Y - y.Y * d.X) / area);
                    var out_ = MathF.Max(0f, MathF.Max(-MathF.Min(u, w), u + w - 1f));
                    if (out_ < far) (best, far) = (positions[a] + (positions[b] - positions[a]) * u + (positions[c] - positions[a]) * w, out_);
                }
                return best;
            }
        }
    }

    // ---- straight ----

    // The border of these faces, or with border= the one between two planes and no other, between places laid straight, as seen
    // from there: its points go along the surface.
    // A line's places, of which one may be a vertex by number, v12, or a named corner.
    private string Places(Words words, string text) => string.Join(':', text.Replace("corner:", "", StringComparison.OrdinalIgnoreCase).Split(':', StringSplitOptions.RemoveEmptyEntries).Select(one =>
    {
        if (one.Contains(',')) return one;
        var v = int.TryParse(one.AsSpan(one[0] is 'v' or 'V' ? 1 : 0), out var n) ? n : MeshCorners.Find(Mesh, one);
        if ((uint)v >= (uint)Mesh.Vertices.Count) throw new ArtException($"`{words.Text}`: `{one}` is {(n > 0 ? "no vertex" : NoCorner(Mesh, one))}; a line goes from place to place, each x,y,z, a vertex (v12) or a named corner");
        var p = Mesh.Vertices[v];
        return FormattableString.Invariant($"{p.X:R},{p.Y:R},{p.Z:R}");
    }));

    private void Straight(Words words)
    {
        var pairs = words["border"] is { Length: > 0 } two ? PairsOf(words, two, Mesh.Faces.Select(f => f.Plane).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal)).ToArray() : null;
        var alone = words["moves"];
        if (alone != null && (pairs == null || !pairs.Any(p => p.A == alone || p.B == alone))) throw new ArtException($"`{words.Text}`: moves= is one of the two planes of border=, whose points alone go");
        if (pairs != null && words.What.Count == 0) words.What.Add("all");
        var faces = Faces(words, alike: true);
        var text = words["corners"] ?? throw new ArtException($"`{words.Text}`: straight needs corners=x,y,z:x,y,z or v12:v40, the places between which the border is laid straight");
        var all = Mesh.Faces.ToArray();
        // By place: what lies at one place goes together.
        var at = new List<List<int>>();
        var place = Blame.Weld(Mesh, at);
        var next = new Dictionary<int, HashSet<int>>();
        var edges = new Dictionary<(int, int), (bool In, bool Out, int Count)>();
        for (var f = 0; f < all.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count)) continue;
            for (var k = 0; k < all[f].Vertices.Length; k++)
            {
                var key = MeshTopology.Key(place[all[f].Vertices[k]], place[all[f].Vertices[(k + 1) % all[f].Vertices.Length]]);
                var was = edges.GetValueOrDefault(key);
                edges[key] = (was.In || faces[f], was.Out || !faces[f], was.Count + 1);
            }
        }
        foreach (var ((a, b), (in_, out_, count)) in edges)
            if (a != b && in_ && (out_ || count == 1))
            {
                (next.TryGetValue(a, out var x) ? x : next[a] = []).Add(b);
                (next.TryGetValue(b, out var y) ? y : next[b] = []).Add(a);
            }
        if (pairs != null)
        {
            // Where a face of the one meets a face of the other, and nothing else.
            next.Clear();
            var sides = new Dictionary<(int, int), HashSet<string>>();
            for (var f = 0; f < all.Length; f++)
                if (faces[f] && MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count))
                    for (var k = 0; k < all[f].Vertices.Length; k++)
                    {
                        var key = MeshTopology.Key(place[all[f].Vertices[k]], place[all[f].Vertices[(k + 1) % all[f].Vertices.Length]]);
                        (sides.TryGetValue(key, out var its) ? its : sides[key] = []).Add(all[f].Plane);
                    }
            foreach (var ((a, b), its) in sides)
                if (a != b && pairs.Any(p => its.Contains(p.A) && its.Contains(p.B)))
                {
                    (next.TryGetValue(a, out var x) ? x : next[a] = []).Add(b);
                    (next.TryGetValue(b, out var y) ? y : next[b] = []).Add(a);
                }
            _took = [.. Enumerable.Range(0, all.Length).Where(f => pairs.Any(p => all[f].Plane == p.A || all[f].Plane == p.B) && all[f].Vertices.Any(v => next.ContainsKey(place[v])))];
        }
        if (next.Count == 0) throw new ArtException(pairs != null ? $"`{words.Text}`: {string.Join(", ", pairs.Select(p => $"{p.A} and {p.B}"))} meet at no edge: is it welded? `weld along={words["border"]} within=0.002`" : $"`{words.Text}`: these faces have no border");
        // From where it lies when nobody says: seen from the front as a line is drawn, a border at the side from the side.
        var line = Drawn.Parse(words.Text, Places(words, text), words["view"] ?? Facing());
        var tree = Tree(all);
        var moved = new Dictionary<int, (Vector3 To, int Face)>();
        var (furthest, corner) = (0f, 0f);
        const float Off = 0.02f;
        Lay(line);
        if (words.On("both")) Lay(line.Mirrored(MeshMiddle.Of(Mesh.Vertices)));
        if (moved.Count == 0) throw Idle(words, "between these places the border has no point of its own: it is straight, or a `cut` with line= gives it points", Numbers(faces));

        var own = alone == null ? null : Used([.. all.Select(f => f.Plane == alone)]);
        var edit = Begin();
        foreach (var (p, (to, face)) in moved)
        {
            var weights = WeightsAt(all[face], to);
            foreach (var v in at[p])
            {
                if (own != null && !own[v]) continue;
                if (weights != null && edit.Weights(v) != null) edit.SetWeights(v, weights);
                edit.SetPosition(v, to);
            }
        }
        var over = Enumerable.Range(0, all.Length).Count(f => edit.IsFaceLive(f) && Choice.Normal(Mesh, all[f]) is var was && was != Vector3.Zero && Vector3.Dot(Normal(edit, all[f].Vertices), was) < 0.1f);
        if (over > 0) throw new ArtException($"`{words.Text}`: that would turn {Of(over, "faces")} over, the border is too far from that line ({furthest * 1000f:0} mm): cut along it (`cut ... line=`) and name the planes again");
        Became(edit.Commit());
        _last = pairs != null ? _took : Numbers(faces);
        if (own != null && moved.Keys.Any(p => at[p].Any(v => own[v] && all.Any(f => f.Plane != alone && f.Vertices.Contains(v))))) _besides += $"; {alone} shares points with what lies beside it, so that went with them";
        Said.Add(FormattableString.Invariant($"{Of(moved.Count, "points")} of the border on straight lines, moved by {furthest * 1000f:0.#} mm at most{(corner > 0.005f ? $"; its nearest corner is {corner * 1000f:0} mm from a place you gave and stays where it is" : "")}"));

        string Facing()
        {
            var way = Vector3.Zero;
            foreach (var p in text.Split('@')[0].Split(':').Select(Three).OfType<Vector3>())
            {
                var v = next.Keys.MinBy(v => Vector3.DistanceSquared(Mesh.Vertices[at[v][0]], p));
                if (Vector3.Distance(Mesh.Vertices[at[v][0]], p) > Off) return "front";
                foreach (var f in all) if (f.Vertices.Any(c => place[c] == v)) way += Choice.Normal(Mesh, f);
            }
            if (way.LengthSquared() < 1e-6f) return "front";
            way = Vector3.Normalize(way);
            if (MathF.Abs(Vector3.Dot(way, Choice.Direction("front", "front"))) > 0.5f) return "front";
            return FormattableString.Invariant($"{MathF.Atan2(way.X, way.Z) * (180f / MathF.PI) - Model.Front:0.##}/{MathF.Asin(Math.Clamp(way.Y, -1f, 1f)) * (180f / MathF.PI):0.##}");
        }

        // The point of the border a place means. One that lies off it was written as a line is drawn, whatever its depth: then
        // it is the nearest as seen from there, of two behind one another the one in front.
        int Meant(Drawn line, Vector3 p)
        {
            var v = next.Keys.MinBy(v => Vector3.DistanceSquared(Mesh.Vertices[at[v][0]], p));
            var far = Vector3.Distance(Mesh.Vertices[at[v][0]], p);
            if (far > Off)
            {
                v = next.Keys.MinBy(v => Vector2.Distance(line.Of(Mesh.Vertices[at[v][0]]), line.Of(p)) - 0.05f * Vector3.Dot(Mesh.Vertices[at[v][0]], line.ToEye));
                far = Vector2.Distance(line.Of(Mesh.Vertices[at[v][0]]), line.Of(p));
            }
            corner = MathF.Max(corner, far);
            return v;
        }

        void Lay(Drawn line)
        {
            var corners = line.Places.Select(p => Meant(line, p)).ToArray();
            for (var i = 0; i + 1 < corners.Length; i++)
            {
                if (corners[i] == corners[i + 1]) throw new ArtException($"`{words.Text}`: corners {i + 1} and {i + 2} are nearest to one and the same point of the border");
                var (a, b) = (Mesh.Vertices[at[corners[i]][0]], Mesh.Vertices[at[corners[i + 1]][0]]);
                var path = Way(corners[i], corners[i + 1], a, b) ?? throw new ArtException($"`{words.Text}`: the border does not go from corner {i + 1} to corner {i + 2}");
                if (path.Count < 3) continue;
                // As seen: a point that lies on the line already stays, however the surface bulges below it.
                var (start, way) = (line.Of(a), line.Of(b) - line.Of(a));
                way /= MathF.Max(way.LengthSquared(), 1e-12f);
                float[] t = [.. path.Select(v => Vector2.Dot(line.Of(Mesh.Vertices[at[v][0]]) - start, way))];
                if (Enumerable.Range(1, t.Length - 1).Any(k => t[k] <= t[k - 1] + 1e-3f)) for (var k = 0; k < t.Length; k++) t[k] = k / (t.Length - 1f);
                for (var k = 1; k + 1 < path.Count; k++)
                {
                    var (here, wish) = (Mesh.Vertices[at[path[k]][0]], Vector3.Lerp(a, b, t[k]));
                    // Along the view through the wished place: the surface nearest to where it is now.
                    var (best, far, face) = (Vector3.Zero, float.MaxValue, -1);
                    var from = wish + line.ToEye * 10f;
                    var gone = 0f;
                    while (gone < 20f && tree.Raycast(from - line.ToEye * gone, -line.ToEye, 20f - gone, out var d, out var hit))
                    {
                        gone += d + 1e-5f;
                        var p = from - line.ToEye * gone;
                        if (Vector3.Distance(p, here) < far) (best, far, face) = (p, Vector3.Distance(p, here), hit);
                    }
                    if (face < 0) throw new ArtException($"`{words.Text}`: seen from there no surface lies under the line between corners {i + 1} and {i + 2}");
                    best = Rounded(best);
                    if (Vector3.Distance(best, here) < 0.00006f) continue;
                    moved[path[k]] = (best, face);
                    furthest = MathF.Max(furthest, Vector3.Distance(best, here));
                }
            }

            // The way along the border that keeps nearest to the line between the two.
            List<int>? Way(int from, int to, Vector3 a, Vector3 b)
            {
                var (cost, back, open) = (new Dictionary<int, float> { [from] = 0f }, new Dictionary<int, int>(), new PriorityQueue<int, float>());
                open.Enqueue(from, 0f);
                while (open.TryDequeue(out var v, out var its))
                {
                    if (v == to) break;
                    if (its > cost[v]) continue;
                    foreach (var n in next[v])
                    {
                        var (p, q) = (Mesh.Vertices[at[v][0]], Mesh.Vertices[at[n][0]]);
                        var sum = its + Vector3.Distance(p, q) * (1f + 10f * Vector3.Distance((p + q) * 0.5f, Choice.OnLine((p + q) * 0.5f, a, b)) / Vector3.Distance(a, b));
                        if (sum >= cost.GetValueOrDefault(n, float.MaxValue)) continue;
                        (cost[n], back[n]) = (sum, v);
                        open.Enqueue(n, sum);
                    }
                }
                if (!back.ContainsKey(to)) return null;
                var path = new List<int> { to };
                while (path[^1] != from) path.Add(back[path[^1]]);
                path.Reverse();
                return path;
            }
        }
    }
}
