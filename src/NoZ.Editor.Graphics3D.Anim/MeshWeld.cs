//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a mesh's vertices can be joined with another on the same spot (or within a distance),
//  and which can't: plain arrays in, a plan out, nothing changed. The mesh editor's Merge by
//  Distance (MeshOps.MergeByDistance) and MeshConvert's `weld` both follow it, so what the user
//  does by hand and what a tool does to a file is the same. Load-time code (it allocates freely).
//
//  Vertices are joined along a seam, never only because they are close:
//
//    a seam         two open edges (one face each) lying on each other, their faces wound the same
//                   way round the surface: their ends join. Where several lie together the nearest
//                   pair joins; equally near ones don't.
//    a short edge   an edge no longer than the distance closes to one vertex, and the slivers on
//                   it vanish (at distance 0 only edges with no length and faces with no area).
//
//  Refused, each with its place (MeshWeldReason): weights that differ, faces of two bodies (what
//  the caller says moves or collides on its own), an edge that would have more than two faces,
//  a face that would double another, touch itself, turn over or fall flat, faces that would lie
//  back to back, the two sides of one thin wall (where Walls asks for it), faces wound against each other, a chain of near vertices longer than the
//  distance, and surfaces that only touch there (a closed shell on another, one corner on a corner).
//
//  The lowest index of the joined ones is kept, where it is and with its own weights: no vertex
//  moves further than the distance. A seam between faces that are smooth whatever their angle
//  (Fused) was a hard edge while it was open; one over CreaseAngle is listed in Creases, to be
//  marked sharp so the surface shades as it did.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// In the order a place with several is reported by.
public enum MeshWeldReason
{
    Weights,
    Wall,
    Crowded,
    Doubled,
    Flat,
    TooFar,
    BackToBack,
    Wound,
    Bodies,
    Touching,
}

public sealed class MeshWeldInput
{
    public IReadOnlyList<Vector3> Positions = [];
    public IReadOnlyList<int[]> Faces = [];                     // corners in order, every index in range
    public IReadOnlyList<int>? Body;                            // per face; null: all one body
    public IReadOnlyList<bool>? Fused;                          // per face: smooth to marked edges only, no angle
    public IReadOnlyList<bool>? Allowed;                        // per vertex; null: all
    public Func<int, IReadOnlyList<(string Bone, float Weight)>>? Weights;
    public float Distance;                                      // metres; 0: exactly the same spot
    public bool Walls;                                          // the two sides of a wall thinner than the distance stay two
    public float WeightTolerance = MeshWeld.WeightTolerance;
}

// Two open edges joined: the kept ends, the faces either side, the angle between their normals.
public readonly record struct MeshWeldSeam(int A, int B, int Face, int Other, float Degrees);

public sealed class MeshWeldRefusal
{
    public MeshWeldReason Reason;
    public int[] Vertices = [];                                 // the source's, ascending
    public Vector3 At;
    public float WeightDifference;                              // the largest, for Weights
}

public sealed class MeshWeldPlan
{
    public int[] Into = [];                                     // per vertex: the one it becomes (itself: kept)
    public int Joined;                                          // vertices that go
    public List<MeshWeldSeam> Seams = [];
    public List<(int A, int B)> Creases = [];                   // kept vertices
    public List<int> Vanished = [];                             // faces left with fewer than 3 corners
    public List<MeshWeldRefusal> Refused = [];
    public int OpenBefore, OpenAfter;                           // edges with one face
    public int CrowdedBefore, CrowdedAfter;                     // edges with more than two
    public float Moved;                                         // metres: the furthest a joined vertex moves

    // Which of a face's corners are left once its vertices are joined (indices into `corners`).
    public List<int> KeptCorners(int[] corners)
    {
        var kept = new List<int>(corners.Length);
        for (var k = 0; k < corners.Length; k++)
            if (kept.Count == 0 || Into[corners[kept[^1]]] != Into[corners[k]]) kept.Add(k);
        while (kept.Count > 1 && Into[corners[kept[^1]]] == Into[corners[kept[0]]]) kept.RemoveAt(kept.Count - 1);
        return kept;
    }
}

public static class MeshWeld
{
    public const float WeightTolerance = 0.02f;
    public const float CreaseAngle = 30f;
    private const float FoldCosine = 0.9995f;                   // under 1.8 degrees between two faces' insides
    private const float WallLeast = 0.0005f;                    // m: what lies nearer is one place, whatever it looks
    private const float WallCosine = -0.3f;
    private const float NoArea = 1e-12f;                        // twice a face's area, squared metres

    private readonly record struct Open(int A, int B, int Face);

    public static string Describe(MeshWeldReason reason) => reason switch
    {
        MeshWeldReason.Weights => "their weights differ",
        MeshWeldReason.Wall => "they are the two sides of one wall",
        MeshWeldReason.Crowded => "an edge would have more than two faces",
        MeshWeldReason.Doubled => "a face would double another or touch itself",
        MeshWeldReason.Flat => "a face would turn over or fall flat",
        MeshWeldReason.BackToBack => "two faces would lie back to back",
        MeshWeldReason.Wound => "the faces are wound against each other",
        MeshWeldReason.TooFar => "a chain of near vertices is longer than the distance",
        MeshWeldReason.Bodies => "they are different parts",
        _ => "two surfaces only touch there",
    };

    public static float WeightDifference(IReadOnlyList<(string Bone, float Weight)> a, IReadOnlyList<(string Bone, float Weight)> b)
    {
        static float Of(IReadOnlyList<(string Bone, float Weight)> list, string bone)
        {
            var sum = 0f;
            foreach (var (name, weight) in list)
                if (name == bone) sum += weight;
            return sum;
        }
        var worst = 0f;
        foreach (var (bone, _) in a) worst = MathF.Max(worst, MathF.Abs(Of(a, bone) - Of(b, bone)));
        foreach (var (bone, _) in b) worst = MathF.Max(worst, MathF.Abs(Of(a, bone) - Of(b, bone)));
        return worst;
    }

    public static MeshWeldPlan Plan(MeshWeldInput input) => new Planner(input).Run();

    private sealed class Planner
    {
        private readonly MeshWeldInput _in;
        private readonly IReadOnlyList<Vector3> _p;
        private readonly IReadOnlyList<int[]> _faces;
        private readonly int _count;
        private readonly Vector3[] _normals;                    // Newell, not normalised
        private readonly int[] _into;
        private readonly Dictionary<int, List<int>> _members = [];
        private readonly List<int>?[] _near;                    // the others within the distance
        private readonly Dictionary<(int, int), MeshWeldReason> _why = [];
        private readonly List<int>?[] _around;                  // each vertex's faces, for Walls

        public Planner(MeshWeldInput input)
        {
            _in = input;
            _p = input.Positions;
            _faces = input.Faces;
            _count = _p.Count;
            _normals = new Vector3[_faces.Count];
            for (var f = 0; f < _faces.Count; f++) _normals[f] = Newell(_faces[f], null);
            _into = new int[_count];
            for (var v = 0; v < _count; v++) _into[v] = v;
            _near = new List<int>?[_count];
            _around = new List<int>?[input.Walls ? _count : 0];
            for (var f = 0; input.Walls && f < _faces.Count; f++)
                foreach (var v in _faces[f]) (_around[v] ??= []).Add(f);
        }

        // Two points on either side of something thin: what goes on from the one looks the other way than what goes on from the
        // other. The faces that have both, the wall itself, say nothing of it, but where nothing goes on from one of them.
        private bool Wall(int a, int b)
        {
            if (!_in.Walls || a == b || Vector3.Distance(_p[a], _p[b]) <= WallLeast) return false;
            Vector3 from = Vector3.Zero, to = Vector3.Zero, between = Vector3.Zero;
            foreach (var f in _around[a]!) if (_faces[f].Contains(b)) between += _normals[f]; else from += _normals[f];
            foreach (var f in _around[b]!) if (!_faces[f].Contains(b) || !_faces[f].Contains(a)) to += _normals[f];
            var (one, two, wall) = (from.Length() > NoArea, to.Length() > NoArea, between.Length() > NoArea);
            if (one && two) return Vector3.Dot(from, to) < WallCosine * from.Length() * to.Length();
            // A strip by itself, or one that hangs on one side only: a wall where it stands off that side, a sliver where it goes on.
            if (!wall || _around[a]!.Count < 2 || _around[b]!.Count < 2) return false;
            var side = one ? from : to;
            return !one && !two || Vector3.Dot(side, between) < 0.5f * side.Length() * between.Length();
        }

        private Vector3 Newell(int[] corners, List<int>? kept)
        {
            var n = kept?.Count ?? corners.Length;
            var normal = Vector3.Zero;
            // About the first corner: far from the origin the products would lose a small face.
            int At(int k) => kept == null ? corners[k] : _into[corners[kept[k]]];
            var origin = _p[At(0)];
            for (var k = 0; k < n; k++) normal += Vector3.Cross(_p[At(k)] - origin, _p[At((k + 1) % n)] - origin);
            return normal;
        }

        private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
        private int BodyOf(int f) => _in.Body?[f] ?? 0;
        private bool Near(int a, int b) => a == b || (_near[a]?.Contains(b) ?? false);

        private void Refuse(int a, int b, MeshWeldReason reason)
        {
            if (a == b) return;
            var key = Key(a, b);
            if (!_why.TryGetValue(key, out var had) || reason < had) _why[key] = reason;
        }

        private float Difference(int a, int b) => _in.Weights == null || a == b ? 0 : WeightDifference(_in.Weights(a), _in.Weights(b));

        public MeshWeldPlan Run()
        {
            var plan = new MeshWeldPlan { Into = _into };
            var used = new bool[_count];
            foreach (var face in _faces)
                foreach (var v in face) used[v] = true;
            FindNear(used);
            for (var v = 0; _in.Walls && v < _count; v++)
                foreach (var w in _near[v] ?? [])
                    if (v < w && Wall(v, w)) Refuse(v, w, MeshWeldReason.Wall);

            // Every edge with its faces, and the open ones by their ends.
            var edges = new Dictionary<(int, int), int>();
            var last = new Dictionary<(int, int), Open>();
            for (var f = 0; f < _faces.Count; f++)
            {
                var c = _faces[f];
                for (var k = 0; k < c.Length; k++)
                {
                    int a = c[k], b = c[(k + 1) % c.Length];
                    if (a == b) continue;
                    var key = Key(a, b);
                    edges[key] = edges.GetValueOrDefault(key) + 1;
                    last[key] = new Open(a, b, f);
                }
            }
            plan.OpenBefore = edges.Values.Count(n => n == 1);
            plan.CrowdedBefore = edges.Values.Count(n => n > 2);
            var open = new List<Open>();
            foreach (var (key, n) in edges)
                if (n == 1) open.Add(last[key]);
            open.Sort((x, y) => (x.Face, x.A, x.B).CompareTo((y.Face, y.A, y.B)));

            var seams = Seams(open);
            foreach (var (e, g, _) in seams)
            {
                Open x = open[e], y = open[g];
                Join((x.A, y.B), (x.B, y.A));
            }
            foreach (var (a, b) in edges.Keys.Where(k => Near(k.Item1, k.Item2)).OrderBy(k => Vector3.DistanceSquared(_p[k.Item1], _p[k.Item2])).ThenBy(k => k))
                if (Difference(a, b) > _in.WeightTolerance) Refuse(a, b, MeshWeldReason.Weights);
                else Join((a, b), (a, b));
            while (Undo(edges)) { }

            Report(plan, open, seams, edges);
            return plan;
        }

        // The used, allowed vertices within the distance of each other.
        private void FindNear(bool[] used)
        {
            var distance = _in.Distance;
            void Pair(int a, int b)
            {
                (_near[a] ??= []).Add(b);
                (_near[b] ??= []).Add(a);
            }
            if (!(distance > 0))
            {
                var at = new Dictionary<Vector3, List<int>>();
                for (var v = 0; v < _count; v++)
                {
                    if (!used[v] || _in.Allowed?[v] == false) continue;
                    var p = _p[v] + Vector3.Zero;               // -0 is 0
                    if (!at.TryGetValue(p, out var list)) at[p] = list = [];
                    foreach (var other in list) Pair(other, v);
                    list.Add(v);
                }
                return;
            }
            var cells = new Dictionary<(long, long, long), List<int>>();
            for (var v = 0; v < _count; v++)
            {
                if (!used[v] || _in.Allowed?[v] == false) continue;
                var p = _p[v];
                var (x, y, z) = ((long)Math.Floor(p.X / (double)distance), (long)Math.Floor(p.Y / (double)distance), (long)Math.Floor(p.Z / (double)distance));
                for (var dx = -1; dx <= 1; dx++)
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dz = -1; dz <= 1; dz++)
                            if (cells.TryGetValue((x + dx, y + dy, z + dz), out var list))
                                foreach (var other in list)
                                    if (Vector3.Distance(_p[other], p) <= distance) Pair(other, v);
                if (!cells.TryGetValue((x, y, z), out var own)) cells[(x, y, z)] = own = [];
                own.Add(v);
            }
        }

        // Pairs of open edges to join (indices into open), the nearest first.
        private List<(int, int, float)> Seams(List<Open> open)
        {
            var at = new Dictionary<int, List<int>>();
            for (var e = 0; e < open.Count; e++)
            {
                (at.TryGetValue(open[e].A, out var a) ? a : at[open[e].A] = []).Add(e);
                (at.TryGetValue(open[e].B, out var b) ? b : at[open[e].B] = []).Add(e);
            }
            var best = new int[open.Count];
            var score = new float[open.Count];
            for (var e = 0; e < open.Count; e++)
            {
                best[e] = -1;
                score[e] = float.MaxValue;
                var (a, b, f) = open[e];
                var tied = new List<int>();
                var against = new List<int>();
                void Look(int end)
                {
                    if (!at.TryGetValue(end, out var list)) return;
                    foreach (var g in list)
                    {
                        if (g == e || BodyOf(open[g].Face) != BodyOf(f)) continue;
                        var o = open[g];
                        if (o.B == end && Near(b, o.A))
                        {
                            var s = Vector3.Distance(_p[a], _p[o.B]) + Vector3.Distance(_p[b], _p[o.A]);
                            if (s > score[e]) continue;
                            if (s < score[e]) tied.Clear();
                            score[e] = s;
                            best[e] = g;
                            tied.Add(g);
                        }
                        else if (o.A == end && Near(b, o.B)) against.Add(g);
                    }
                }
                Look(a);
                foreach (var twin in _near[a] ?? []) Look(twin);
                if (tied.Count > 1)
                {
                    foreach (var g in tied)
                    {
                        Refuse(a, open[g].B, MeshWeldReason.Crowded);
                        Refuse(b, open[g].A, MeshWeldReason.Crowded);
                    }
                    best[e] = -1;
                }
                if (tied.Count > 0) continue;
                foreach (var g in against)
                {
                    Refuse(a, open[g].A, MeshWeldReason.Wound);
                    Refuse(b, open[g].B, MeshWeldReason.Wound);
                }
            }

            var seams = new List<(int, int, float)>();
            for (var e = 0; e < open.Count; e++)
            {
                var g = best[e];
                if (g < e || best[g] != e) continue;
                Open x = open[e], y = open[g];
                if (Difference(x.A, y.B) > _in.WeightTolerance || Difference(x.B, y.A) > _in.WeightTolerance)
                {
                    if (Difference(x.A, y.B) > _in.WeightTolerance) Refuse(x.A, y.B, MeshWeldReason.Weights);
                    if (Difference(x.B, y.A) > _in.WeightTolerance) Refuse(x.B, y.A, MeshWeldReason.Weights);
                    continue;
                }
                if (Folded(x, y))
                {
                    Refuse(x.A, y.B, MeshWeldReason.BackToBack);
                    Refuse(x.B, y.A, MeshWeldReason.BackToBack);
                    continue;
                }
                seams.Add((e, g, score[e]));
            }
            seams.Sort((x, y) => (x.Item3, x.Item1).CompareTo((y.Item3, y.Item1)));
            return seams;
        }

        // Two faces on one edge whose insides lie on each other: a sheet's front and its back.
        private bool Folded(Open x, Open y)
        {
            var a = Vector3.Cross(_normals[x.Face], _p[x.B] - _p[x.A]);
            var b = Vector3.Cross(_normals[y.Face], _p[y.B] - _p[y.A]);
            var lengths = a.Length() * b.Length();
            return lengths > 0 && Vector3.Dot(a, b) / lengths > FoldCosine;
        }

        // Both pairs joined, or neither (a set longer than the distance).
        private void Join((int A, int B) first, (int A, int B) second)
        {
            var sets = new List<List<int>>();
            foreach (var (a, b) in new[] { first, second })
            {
                var set = Set(a).Concat(Set(b)).ToHashSet();
                foreach (var other in sets.Where(s => s.Any(set.Contains)).ToList())
                {
                    set.UnionWith(other);
                    sets.Remove(other);
                }
                sets.Add([.. set]);
            }
            foreach (var set in sets)
            {
                if (_in.Walls && set.Any(v => set.Any(w => v < w && _why.TryGetValue((v, w), out var why) && why == MeshWeldReason.Wall)))
                {
                    Refuse(first.A, first.B, MeshWeldReason.Wall);
                    Refuse(second.A, second.B, MeshWeldReason.Wall);
                    return;
                }
                var kept = set.Min();
                foreach (var v in set)
                    if (Vector3.Distance(_p[v], _p[kept]) > _in.Distance || Difference(v, kept) > _in.WeightTolerance)
                    {
                        var reason = Difference(v, kept) > _in.WeightTolerance ? MeshWeldReason.Weights : MeshWeldReason.TooFar;
                        Refuse(first.A, first.B, reason);
                        Refuse(second.A, second.B, reason);
                        return;
                    }
            }
            foreach (var set in sets)
            {
                if (set.Count < 2) continue;
                var kept = set.Min();
                foreach (var v in set)
                {
                    _members.Remove(v);
                    _into[v] = kept;
                }
                _members[kept] = set;
            }
        }

        private List<int> Set(int v) => _members.TryGetValue(_into[v], out var set) ? set : [v];

        // A joined set apart again, for good.
        private void Part(int v, MeshWeldReason reason)
        {
            if (!_members.Remove(_into[v], out var set)) return;
            for (var i = 0; i < set.Count; i++)
                for (var j = i + 1; j < set.Count; j++) Refuse(set[i], set[j], reason);
            foreach (var m in set) _into[m] = m;
        }

        // The joins that would leave the surface wrong taken back; true when any was.
        private bool Undo(Dictionary<(int, int), int> source)
        {
            if (_members.Count == 0) return false;
            var plan = new MeshWeldPlan { Into = _into };
            var had = new Dictionary<(int, int), int>();
            foreach (var ((a, b), n) in source)
            {
                var key = Key(_into[a], _into[b]);
                had[key] = Math.Max(had.GetValueOrDefault(key), n);
            }
            var bad = new List<(int V, MeshWeldReason Reason)>();
            var edges = new Dictionary<(int, int), int>();
            var seen = new Dictionary<string, int>();
            for (var f = 0; f < _faces.Count; f++)
            {
                var corners = _faces[f];
                var kept = plan.KeptCorners(corners);
                if (kept.Count < 3) continue;
                var touched = corners.Any(v => _members.ContainsKey(_into[v]));
                var loop = kept.Select(k => _into[corners[k]]).ToArray();
                for (var k = 0; k < loop.Length; k++)
                {
                    var key = Key(loop[k], loop[(k + 1) % loop.Length]);
                    edges[key] = edges.GetValueOrDefault(key) + 1;
                }
                var twice = loop.Distinct().Count() < loop.Length && corners.Distinct().Count() == corners.Length;
                var name = string.Join(',', loop.Order());
                if (seen.TryGetValue(name, out var other))
                {
                    if (!corners.Order().SequenceEqual(_faces[other].Order())) twice = true;
                }
                else seen[name] = f;
                if (twice)
                    foreach (var v in loop) bad.Add((v, MeshWeldReason.Doubled));
                if (!touched || !(_in.Distance > 0) || _normals[f].Length() <= NoArea) continue;
                var normal = Newell(corners, kept);
                if (normal.Length() <= NoArea || Vector3.Dot(normal, _normals[f]) <= 0)
                    foreach (var v in loop) bad.Add((v, MeshWeldReason.Flat));
            }
            foreach (var (key, n) in edges)
            {
                if (n <= 2 || n <= had.GetValueOrDefault(key)) continue;
                bad.Add((key.Item1, MeshWeldReason.Crowded));
                bad.Add((key.Item2, MeshWeldReason.Crowded));
            }
            var any = false;
            foreach (var (v, reason) in bad)
            {
                if (!_members.ContainsKey(_into[v])) continue;
                Part(v, reason);
                any = true;
            }
            return any;
        }

        private void Report(MeshWeldPlan plan, List<Open> open, List<(int, int, float)> seams, Dictionary<(int, int), int> source)
        {
            for (var v = 0; v < _count; v++)
            {
                if (_into[v] == v) continue;
                plan.Joined++;
                plan.Moved = MathF.Max(plan.Moved, Vector3.Distance(_p[v], _p[_into[v]]));
            }

            var edges = new Dictionary<(int, int), int>();
            for (var f = 0; f < _faces.Count; f++)
            {
                var kept = plan.KeptCorners(_faces[f]);
                if (kept.Count < 3)
                {
                    plan.Vanished.Add(f);
                    continue;
                }
                for (var k = 0; k < kept.Count; k++)
                {
                    var key = Key(_into[_faces[f][kept[k]]], _into[_faces[f][kept[(k + 1) % kept.Count]]]);
                    edges[key] = edges.GetValueOrDefault(key) + 1;
                }
            }
            plan.OpenAfter = edges.Values.Count(n => n == 1);
            plan.CrowdedAfter = edges.Values.Count(n => n > 2);

            foreach (var (e, g, _) in seams)
            {
                Open x = open[e], y = open[g];
                int a = _into[x.A], b = _into[x.B];
                if (a != _into[y.B] || b != _into[y.A] || !edges.ContainsKey(Key(a, b))) continue;
                Vector3 n = _normals[x.Face], m = _normals[y.Face];
                var lengths = n.Length() * m.Length();
                var degrees = lengths > 0 ? MathF.Acos(Math.Clamp(Vector3.Dot(n, m) / lengths, -1f, 1f)) * (180f / MathF.PI) : 0f;
                plan.Seams.Add(new MeshWeldSeam(a, b, x.Face, y.Face, degrees));
                if (_in.Fused != null && _in.Fused[x.Face] && _in.Fused[y.Face] && degrees > CreaseAngle) plan.Creases.Add(Key(a, b));
            }
            plan.Creases.Sort();

            // The places left with several vertices, one entry a place.
            var bodies = new HashSet<int>?[_count];
            for (var f = 0; f < _faces.Count; f++)
                foreach (var v in _faces[f]) (bodies[v] ??= []).Add(BodyOf(f));
            var done = new bool[_count];
            for (var v = 0; v < _count; v++)
            {
                if (done[v] || _near[v] == null) continue;
                var place = new List<int> { v };
                done[v] = true;
                for (var i = 0; i < place.Count; i++)
                    foreach (var w in _near[place[i]]!)
                        if (!done[w])
                        {
                            done[w] = true;
                            place.Add(w);
                        }
                if (place.All(w => _into[w] == _into[v])) continue;
                place.Sort();
                var reason = MeshWeldReason.Touching;
                var difference = 0f;
                foreach (var a in place)
                    foreach (var b in _near[a]!)
                    {
                        if (b < a || _into[a] == _into[b]) continue;
                        var why = _why.TryGetValue((a, b), out var said) ? said : bodies[a]!.Overlaps(bodies[b]!) ? MeshWeldReason.Touching : MeshWeldReason.Bodies;
                        if (why < reason) reason = why;
                        if (why == MeshWeldReason.Weights) difference = MathF.Max(difference, Difference(a, b));
                    }
                plan.Refused.Add(new MeshWeldRefusal { Reason = reason, Vertices = [.. place], At = _p[v], WeightDifference = difference });
            }
        }
    }
}
