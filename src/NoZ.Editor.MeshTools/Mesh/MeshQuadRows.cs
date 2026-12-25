//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What MeshQuads does after the pairs, and the rows it leaves:
//
//    Thin        edges nothing needs: a line of them that runs right across flat quads of one paint, plane and part, from
//                edge to edge or round, goes as a whole, with the points it leaves in the middle of straight
//                edges; so does such a point by itself in a face of five corners or more. So six quads
//                of a flat strip become one, and never a face of many corners. A point stays that another face, a seam, a
//                sharp mark's end, a tone, a normal or a joint (weights that change along the line) needs, and one that has a name. Rows that
//                were quads before stay unless asked for: a grid somebody made, a loop somebody cut to work on.
//    Flatten     points moved onto the planes of the quads they are corners of, a little, by an asked-for limit.
//    Join        what is left of a flat patch in triangles as one polygon, when asked for.
//    RowsOf      the rows, as a loop cut or a selected ring runs: how well a mesh can be edited, in numbers.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static partial class MeshQuads
{
    private const float OnLine = 1.5e-4f;               // m off a line or a plane that is still on it: the file's rounding
    private const float SameWeight = 0.02f, SameTone = 0.01f;

    // A mesh with what the questions below need.
    private sealed class Form
    {
        public readonly MeshFile Mesh;
        public readonly MeshTopology T;
        public readonly MeshFace[] Faces;
        public readonly int[] Group;
        public readonly bool[] Chosen;
        private readonly int[] _start;
        private readonly Vector3[] _corners;                // normals
        private readonly List<int>[] _edges;                // each vertex's
        private readonly Dictionary<Vector3, int> _places = [];
        private readonly List<int>[] _across;               // each vertex's likes on the other side

        public Form(MeshFile mesh, MeshTopology topology, MeshFile whole, bool[] chosen)
        {
            (Mesh, T, Faces, Chosen) = (mesh, topology, [.. mesh.Faces], chosen);
            Group = [.. mesh.Groups.SelectMany((g, i) => g.Faces.Select(_ => i))];
            _corners = MeshImporter.ExportCornerNormals(Dressed(mesh, whole));
            _start = new int[Faces.Length + 1];
            for (var f = 0; f < Faces.Length; f++) _start[f + 1] = _start[f] + Faces[f].Vertices.Length;
            _edges = new List<int>[T.VertexCount];
            for (var v = 0; v < _edges.Length; v++) _edges[v] = [];
            for (var e = 0; e < T.Edges.Length; e++)
            {
                _edges[T.Edges[e].A].Add(e);
                _edges[T.Edges[e].B].Add(e);
            }
            _across = Across(mesh);
            foreach (var p in mesh.Vertices) _places[p] = _places.GetValueOrDefault(p) + 1;
        }

        public List<int> Edges(int v) => _edges[v];
        public int Other(int e, int v) => T.Edges[e].A == v ? T.Edges[e].B : T.Edges[e].A;
        public Vector3 At(int v) => Mesh.Vertices[v];

        // An edge's like on the other side, -1: there is none.
        public int Twin(int e)
        {
            foreach (var a in _across[T.Edges[e].A])
                foreach (var o in _edges[a])
                    if (_across[T.Edges[e].B].Contains(Other(o, a))) return o;
            return -1;
        }

        public int TwinOf(int v) => _across[v].Count > 0 ? _across[v][0] : -1;
        public bool Free(int v) => _edges[v].TrueForAll(e => { foreach (var f in T.EdgeFaces(e)) if (!Chosen[f]) return false; return true; });

        // An edge inside one flat patch of one paint.
        public bool Needless(int e)
        {
            var its = T.EdgeFaces(e);
            if (its.Length != 2 || its[0] == its[1] || T.EdgeSharp[e]) return false;
            var (f, g) = (its[0], its[1]);
            if (!Chosen[f] || !Chosen[g]) return false;
            var (x, y) = (Faces[f], Faces[g]);
            if (Group[f] != Group[g] || x.Gradient != y.Gradient || x.Smooth != y.Smooth || x.Plane != y.Plane) return false;
            var (a, b) = T.Edges[e];
            if (x.CornerTone(Of(f, a)) != y.CornerTone(Of(g, a)) || x.CornerTone(Of(f, b)) != y.CornerTone(Of(g, b))) return false;
            if (After(f, a) == b == (After(g, a) == b)) return false;               // wound against each other
            var normal = MeshNormals.Newell(Mesh.Vertices, x.Vertices);
            var other = MeshNormals.Newell(Mesh.Vertices, y.Vertices);
            if (normal.LengthSquared() < 1e-20f || other.LengthSquared() < 1e-20f || Vector3.Dot(normal, other) <= 0f) return false;
            normal = Vector3.Normalize(normal);
            foreach (var v in x.Vertices) if (MathF.Abs(Vector3.Dot(At(v) - At(a), normal)) > OnLine) return false;
            foreach (var v in y.Vertices) if (MathF.Abs(Vector3.Dot(At(v) - At(a), normal)) > OnLine) return false;
            return true;
        }

        private int Of(int f, int v) => Array.IndexOf(Faces[f].Vertices, v);
        public int After(int f, int v) => Faces[f].Vertices is var c ? c[(Of(f, v) + 1) % c.Length] : -1;

        // Whether a vertex is only a point of the straight line between two others, once these edges of it are gone.
        public bool Idle(int v, List<int> without)
        {
            if (Mesh.NameOf(v).Length > 0) return false;
            var left = _edges[v].Where(e => !without.Contains(e)).ToArray();
            if (left.Length != 2 || T.EdgeSharp[left[0]] != T.EdgeSharp[left[1]] || _places[At(v)] > 1) return false;
            var (a, b) = (Other(left[0], v), Other(left[1], v));
            var (line, to) = (At(b) - At(a), At(v) - At(a));
            var size = line.LengthSquared();
            if (size < 1e-12f) return false;
            var t = Vector3.Dot(to, line) / size;
            if (t is <= 0f or >= 1f || (to - line * t).Length() is var off && (off > OnLine || off * off > size * 1e-4f)) return false;
            foreach (var e in left)
                foreach (var f in T.EdgeFaces(e)) if (!Chosen[f]) return false;
            if (T.EdgeFaces(left[0]).Length != T.EdgeFaces(left[1]).Length || T.EdgeFaces(left[0]).Length > 2) return false;
            if (!Alike(Mesh.WeightsOf(a), Mesh.WeightsOf(v)) || !Alike(Mesh.WeightsOf(b), Mesh.WeightsOf(v))) return false;
            // On each side: the face with a's half of the line and the one with b's.
            foreach (var f in T.EdgeFaces(left[0]))
            {
                var way = After(f, a) == v;
                var g = -1;
                foreach (var o in T.EdgeFaces(left[1])) if (After(o, v) == b == way) g = o;
                if (g < 0) return false;
                if (MathF.Abs(Faces[f].CornerTone(Of(f, v)) - (Faces[f].CornerTone(Of(f, a)) * (1f - t) + Faces[g].CornerTone(Of(g, b)) * t)) > SameTone) return false;
                var normal = Vector3.Lerp(Normal(f, a), Normal(g, b), t);
                if (Normal(f, v) != Vector3.Zero && Search.Degrees(normal, Normal(f, v)) > MeshQuadOptions.Shade) return false;
            }
            return true;
        }

        private Vector3 Normal(int f, int v) => _corners[_start[f] + Of(f, v)];

        private static bool Alike(MeshWeight[]? a, MeshWeight[]? b)
        {
            foreach (var (x, y) in new[] { (a ?? [], b ?? []), (b ?? [], a ?? []) })
                foreach (var w in x) if (MathF.Abs(w.Weight - y.FirstOrDefault(o => o.Bone == w.Bone).Weight) > SameWeight) return false;
            return true;
        }
    }

    // ---- edges nothing needs ----

    private static void Thin(MeshQuadResult result, MeshFile whole, bool old, ref bool[] chosen)
    {
        for (var round = 0; round < 64; round++)
        {
            var form = new Form(result.Mesh, result.Topology, whole, chosen);
            var edit = new MeshEdit(result.Mesh, result.Selection);
            var used = new bool[form.Faces.Length];             // each face once a round
            var done = new bool[form.T.Edges.Length];
            var any = false;
            for (var e = 0; e < done.Length; e++)
            {
                if (done[e] || !Line(form, old ? null : result.Fresh, e, out var line, out var points)) continue;
                foreach (var l in line) done[l] = true;
                // Its like on the other side goes with it, or it stays. Where a face lies on both, that one follows a round later.
                if (Over(form, points) && !line.Contains(form.Twin(line[0])))
                {
                    if (form.Twin(line[0]) is not (>= 0 and var twin) || !Line(form, old ? null : result.Fresh, twin, out var other, out var there) || other.Count != line.Count) continue;
                    foreach (var l in other) done[l] = true;
                    var (here, beside) = (Around(points), Around(there));
                    if (here.Concat(beside).Any(f => used[f])) continue;
                    if (!here.Intersect(beside).Any()) Go(other, there);
                }
                if (!Around(points).Any(f => used[f])) Go(line, points);
            }
            for (var v = 0; v < form.T.VertexCount; v++)
            {
                if (form.Edges(v).Count != 2 || !form.Idle(v, [])) continue;
                if (!Spare(v)) continue;
                if (Over(form, [v]) && form.TwinOf(v) is var twin && twin != v)
                {
                    if (form.Edges(twin).Count != 2 || !form.Idle(twin, []) || !Spare(twin)) continue;
                    if (!Around([v]).Intersect(Around([twin])).Any()) Go([], [twin]);
                }
                Go([], [v]);
            }
            if (!any) return;
            Keep(edit, result.Selection);
            Take(edit.Commit(), chosen, result, out chosen);

            int[] Around(List<int> points) => [.. points.SelectMany(form.Edges).SelectMany(l => form.T.EdgeFaces(l).ToArray()).Distinct()];
            bool Spare(int v) => Around([v]).All(f => !used[f] && form.Faces[f].Vertices.Length >= 5);
            void Go(List<int> line, List<int> points)
            {
                foreach (var f in Around(points)) used[f] = true;
                foreach (var v in points) Mark(edit, form, v, line);
                foreach (var l in line) JoinOver(edit, form, l);
                foreach (var v in points) Leave(edit, v);
                result.Edges += line.Count;
                result.Points += points.Count;
                any = true;
            }
        }
    }

    // Whether the other side has all of these points as well, and they were asked for there.
    private static bool Over(Form form, List<int> points) => points.TrueForAll(v => form.TwinOf(v) is >= 0 and var twin && form.Free(twin));

    // The line of needless edges through this one, over quads alone, and its points, none of them needed.
    private static bool Line(Form form, bool[]? only, int first, out List<int> line, out List<int> points)
    {
        (line, points) = ([first], []);
        if (!Crosses(first)) return false;
        foreach (var start in (int[])[form.T.Edges[first].A, form.T.Edges[first].B])
        {
            var (e, v) = (first, start);
            while (true)
            {
                if (points.Contains(v)) return v == start && line.Count > 2;        // round
                points.Add(v);
                if (form.Edges(v).Count == 3)
                {
                    if (!form.Idle(v, [e])) return false;
                    break;
                }
                if (form.Edges(v).Count != 4) return false;
                var beside = form.T.EdgeFaces(e).ToArray();
                var on = form.Edges(v).Find(o => o != e && !form.T.EdgeFaces(o).ToArray().Intersect(beside).Any() );
                if (form.Edges(v).Count(o => o != e && !form.T.EdgeFaces(o).ToArray().Intersect(beside).Any()) != 1 || !form.Idle(v, [e, on])) return false;
                if (line.Contains(on)) return true;
                if (!Crosses(on)) return false;
                line.Add(on);
                (e, v) = (on, form.Other(on, v));
            }
        }
        return true;

        bool Crosses(int e)
        {
            if (!form.Needless(e)) return false;
            foreach (var f in form.T.EdgeFaces(e)) if (form.Faces[f].Vertices.Length != 4 || only != null && !only[f]) return false;
            return true;
        }
    }

    // The two faces of an edge as one, its ends left out.
    private static void JoinOver(MeshEdit edit, Form form, int e)
    {
        var (f, g) = (form.T.EdgeFaces(e)[0], form.T.EdgeFaces(e)[1]);
        var (a, b) = form.T.Edges[e];
        var corners = new List<int>();
        var tones = new List<float>();
        foreach (var face in (int[])[f, g])
        {
            var v = edit.FaceVertices(face);
            var from = Array.IndexOf(v, form.After(face, a) == b ? b : a);
            for (var i = 1; i < v.Length - 1; i++)
            {
                corners.Add(v[(from + i) % v.Length]);
                tones.Add(edit.CornerTone(face, (from + i) % v.Length));
            }
        }
        edit.RemoveFace(g);
        edit.SetFace(f, [.. corners], [.. tones]);
    }

    // The two halves of the straight line a point leaves are one edge: marked sharp as they were (Idle: both or none).
    // By the mesh as it was: once the faces are joined the point has no neighbours left to ask.
    private static void Mark(MeshEdit edit, Form form, int v, List<int> without)
    {
        var halves = form.Edges(v).Where(e => !without.Contains(e)).ToArray();
        if (halves.Length == 2 && form.T.EdgeSharp[halves[0]]) edit.SetSharp(form.Other(halves[0], v), form.Other(halves[1], v), true);
    }

    private static void Leave(MeshEdit edit, int v)
    {
        foreach (var f in edit.VertexFaces(v).ToArray())
        {
            var (corners, tones) = (edit.FaceVertices(f), edit.CornerTones(f));
            edit.SetFace(f, [.. corners.Where(c => c != v)], [.. tones.Where((_, i) => corners[i] != v)]);
        }
        edit.RemoveVertex(v);
    }

    // ---- points onto planes ----

    private static Vector3[] Flattened(MeshFile mesh, bool[] chosen, float reach)
    {
        // What lies on one spot moves as one.
        var spots = new Dictionary<Vector3, int>();
        var spot = new int[mesh.Vertices.Count];
        for (var v = 0; v < spot.Length; v++) spot[v] = spots.TryGetValue(mesh.Vertices[v], out var known) ? known : spots[mesh.Vertices[v]] = spots.Count;
        var from = spots.Keys.ToArray();
        var at = (Vector3[])from.Clone();
        var quads = new List<int[]>();
        var f = 0;
        foreach (var face in mesh.Faces)
            if (chosen[f++] && face.Vertices.Length == 4 && MeshFile.IsFaceUsable(face, spot.Length) && Off(Array.ConvertAll(face.Vertices, v => spot[v]), at, out _, out _) <= 2f * reach)
                quads.Add(Array.ConvertAll(face.Vertices, v => spot[v]));
        if (quads.TrueForAll(q => Off(q, at, out _, out _) < 5e-5f)) return [.. mesh.Vertices];
        var (sum, count) = (new Vector3[at.Length], new int[at.Length]);
        for (var pass = 0; pass < 60; pass++)
        {
            Array.Clear(sum);
            Array.Clear(count);
            foreach (var q in quads)
            {
                Off(q, at, out var normal, out var middle);
                foreach (var v in q) (sum[v], count[v]) = (sum[v] - normal * Vector3.Dot(at[v] - middle, normal), count[v] + 1);
            }
            for (var v = 0; v < at.Length; v++)
            {
                if (count[v] == 0) continue;
                var moved = at[v] + sum[v] / count[v] - from[v];
                at[v] = from[v] + (moved.Length() is var far && far > reach ? moved * (reach / far) : moved);
            }
        }
        for (var v = 0; v < at.Length; v++)
            if (Vector3.Distance(at[v], from[v]) > 5e-5f) at[v] = new Vector3(MeshFile.RoundPosition(at[v].X), MeshFile.RoundPosition(at[v].Y), MeshFile.RoundPosition(at[v].Z));
            else at[v] = from[v];
        return Array.ConvertAll(spot, s => at[s]);
    }

    private static float Off(int[] quad, Vector3[] at, out Vector3 normal, out Vector3 middle)
    {
        normal = MeshNormals.Newell(at, quad);
        normal = normal.LengthSquared() > 1e-20f ? Vector3.Normalize(normal) : Vector3.Zero;
        middle = (at[quad[0]] + at[quad[1]] + at[quad[2]] + at[quad[3]]) * 0.25f;
        var off = 0f;
        foreach (var v in quad) off = MathF.Max(off, MathF.Abs(Vector3.Dot(at[v] - middle, normal)));
        return off;
    }

    private static void Flatten(MeshQuadResult result, bool[] chosen, float reach)
    {
        var at = Flattened(result.Mesh, chosen, reach);
        for (var v = 0; v < at.Length; v++)
            if (Vector3.Distance(at[v], result.Mesh.Vertices[v]) is > 0f and var far) (result.Moved, result.Furthest) = (result.Moved + 1, MathF.Max(result.Furthest, far));
        if (result.Moved == 0) return;
        var edit = new MeshEdit(result.Mesh, result.Selection);
        for (var v = 0; v < at.Length; v++) edit.SetPosition(v, at[v]);
        Keep(edit, result.Selection);
        Take(edit.Commit(), chosen, result, out _);
    }

    // ---- what is left as polygons ----

    private static void Join(MeshQuadResult result, ref bool[] chosen)
    {
        var form = new Form(result.Mesh, result.Topology, result.Mesh, chosen);
        var edit = new MeshEdit(result.Mesh, result.Selection);
        var seen = new bool[form.Faces.Length];
        for (var first = 0; first < seen.Length; first++)
        {
            if (seen[first] || form.T.FaceVertices[first].Length != 3) continue;
            seen[first] = true;
            var patch = new List<int> { first };
            var inside = new HashSet<int>();
            for (var i = 0; i < patch.Count; i++)
                foreach (var e in form.T.FaceEdges[patch[i]])
                {
                    if (!form.Needless(e)) continue;
                    foreach (var g in form.T.EdgeFaces(e))
                    {
                        if (form.Faces[g].Vertices.Length != 3 || g != patch[i] && patch.Contains(g) == false && seen[g]) continue;
                        if (!seen[g]) patch.Add(g);
                        seen[g] = true;
                    }
                    if (form.T.EdgeFaces(e).ToArray().All(patch.Contains)) inside.Add(e);
                }
            if (patch.Count < 2) continue;
            // Its outline: one ring that touches itself nowhere, else it stays as it is.
            var next = new Dictionary<int, (int To, float Tone)>();
            var whole = true;
            foreach (var f in patch)
                for (var k = 0; k < 3; k++)
                    if (!inside.Contains(form.T.FaceEdges[f][k])) whole &= next.TryAdd(form.Faces[f].Vertices[k], (form.Faces[f].Vertices[(k + 1) % 3], form.Faces[f].CornerTone(k)));
            if (!whole || next.Count < 4) continue;
            var ring = new List<int>();
            for (var at = next.Keys.First(); ring.Count <= next.Count && !ring.Contains(at) && next.ContainsKey(at); at = next[at].To) ring.Add(at);
            if (ring.Count != next.Count || patch.SelectMany(f => form.Faces[f].Vertices).Any(v => !next.ContainsKey(v) && form.Mesh.NameOf(v).Length > 0)) continue;
            foreach (var f in patch) if (f != first) edit.RemoveFace(f);
            edit.SetFace(first, [.. ring], [.. ring.Select(v => next[v].Tone)]);
            foreach (var v in patch.SelectMany(f => form.Faces[f].Vertices).Distinct()) if (edit.VertexFaces(v).Count == 0) edit.RemoveVertex(v);
            result.Polygons++;
        }
        if (result.Polygons == 0) return;
        Keep(edit, result.Selection);
        Take(edit.Commit(), chosen, result, out chosen);
    }

    // ---- how it can be edited ----

    // The rows of quads: from a quad over its opposite sides on, as a loop cut runs. Each quad is in two. Longest first.
    public static List<int[]> RowsOf(MeshFile mesh)
    {
        var faces = mesh.Faces.ToArray();
        var edges = new Dictionary<(int, int), List<int>>();
        bool Quad(int f) => faces[f].Vertices.Length == 4 && MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count);
        for (var f = 0; f < faces.Length; f++)
            if (MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count))
                for (var (v, k) = (faces[f].Vertices, 0); k < v.Length; k++)
                {
                    var key = MeshTopology.Key(v[k], v[(k + 1) % v.Length]);
                    if (!edges.TryGetValue(key, out var its)) edges[key] = its = [];
                    its.Add(f);
                }
        var done = new bool[faces.Length * 2];
        var rows = new List<int[]>();
        for (var f = 0; f < faces.Length; f++)
        {
            if (!Quad(f)) continue;
            for (var way = 0; way < 2; way++)
            {
                if (done[f * 2 + way]) continue;
                done[f * 2 + way] = true;
                var row = new List<int> { f };
                foreach (var side in (int[])[way, way + 2])
                {
                    var (at, over) = (f, side);
                    while (true)
                    {
                        var key = MeshTopology.Key(faces[at].Vertices[over], faces[at].Vertices[(over + 1) % 4]);
                        if (edges[key] is not { Count: 2 } its) break;
                        at = its[0] == at ? its[1] : its[0];
                        if (!Quad(at)) break;
                        var into = Array.FindIndex(faces[at].Vertices, v => v == key.Item1);
                        if (faces[at].Vertices[(into + 1) % 4] != key.Item2) into = (into + 3) % 4;
                        if (done[at * 2 + into % 2]) break;
                        done[at * 2 + into % 2] = true;
                        row.Add(at);
                        over = (into + 2) % 4;
                    }
                }
                rows.Add([.. row]);
            }
        }
        rows.Sort((x, y) => y.Length.CompareTo(x.Length));
        return rows;
    }
}
