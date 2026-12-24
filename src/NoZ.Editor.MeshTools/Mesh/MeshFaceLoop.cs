//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Make Face's corner order (MeshOps.MakeFace, Shift+F): the selected vertices as one loop that
//  follows the mesh, never a plane fitted through them.
//
//    sides     every edge between two selected vertices that has one face (a boundary edge) is a
//              side of the new face, run against its face's direction (so the new face winds as
//              the faces beside it). An edge with two faces can't be a side. A vertex with two such
//              sides leaving it (or two arriving: two holes touching at it, or faces wound both
//              ways) keeps none of those.
//    pieces    the sides join end to end into chains; a vertex on no side is a piece of its own.
//              A chain that closes is the face when it holds every selected vertex (a hole's
//              ring), else refused (those vertices go round a hole, or the outline of faces, by
//              themselves: one face over them and the others would lie over or under faces).
//    closing   the pieces are joined end to start in the order whose closing sides are shortest
//              in all (exact up to ExactPieces pieces, else a greedy tour improved by moves), each
//              chain run the way its sides say, the lengths measured seen along a view: the
//              surface's normal at the vertices, then the vertices' own axes (least spread first).
//              Of the loops that are faces the one opening widest wins (the earlier view's on a
//              near tie). Loose vertices so go round their outline, a concave one too (a shortest
//              tour in a plane never crosses itself), and a strip on a curved shell keeps its two
//              sides facing each other, where a plane fitted through it would fold it flat.
//    checks    a side that already has two faces: refused (a third would make it non-manifold).
//              The loop crossing itself seen along its own normal (Newell's): the chains run the
//              other way round are tried (faces wound both ways), else refused, unless no vertex
//              was placed by its position alone (every piece a chain, or two pieces at most): then
//              the sides' loop is made, a strip folded over the shell's edge or wrapped round a
//              nose. A ring made only of sides isn't checked: the mesh says its order.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal static class MeshFaceLoop
{
    private const int ExactPieces = 12;
    private const int MaxFlippedChains = 4;

    // The loop, or null and why not.
    public static int[]? Order(MeshEdit m, List<int> vertices, out string reason)
    {
        reason = "";
        var set = new HashSet<int>(vertices);

        // Sides: boundary edges between selected vertices, run against their face.
        var next = new Dictionary<int, int>();
        var prev = new Dictionary<int, int>();
        var arcs = new List<(int From, int To)>();
        foreach (var a in vertices)
            foreach (var f in m.VertexFaces(a))
            {
                var corners = m.FaceVertices(f);
                var at = Array.IndexOf(corners, a);
                if (at < 0) continue;
                var b = corners[(at + 1) % corners.Length];
                if (b == a || !set.Contains(b) || m.EdgeFaceCount(a, b) != 1) continue;
                arcs.Add((b, a));
            }
        var leaving = new Dictionary<int, int>();
        var arriving = new Dictionary<int, int>();
        foreach (var (from, to) in arcs)
        {
            leaving[from] = leaving.GetValueOrDefault(from) + 1;
            arriving[to] = arriving.GetValueOrDefault(to) + 1;
        }
        foreach (var (from, to) in arcs)
        {
            if (leaving[from] > 1 || arriving[to] > 1) continue;
            next[from] = to;
            prev[to] = from;
        }

        // Pieces: open chains from their first vertex, then what is left on a side is a ring.
        var pieces = new List<int[]>();
        var placed = new HashSet<int>();
        foreach (var v in vertices)
        {
            if (prev.ContainsKey(v)) continue;
            var chain = new List<int> { v };
            placed.Add(v);
            for (var at = v; next.TryGetValue(at, out var to); at = to)
            {
                chain.Add(to);
                placed.Add(to);
            }
            pieces.Add([.. chain]);
        }
        foreach (var v in vertices)
        {
            if (placed.Contains(v)) continue;
            var ring = new List<int> { v };
            placed.Add(v);
            for (var at = next[v]; at != v; at = next[at])
            {
                ring.Add(at);
                placed.Add(at);
            }
            if (ring.Count == vertices.Count) return [.. ring];
            reason = $"face: vertices {string.Join(' ', ring)} close a loop of open edges by themselves (a hole, or the outline of faces), so one face can't take the other {vertices.Count - ring.Count} selected too; select a hole's vertices alone to fill it";
            return null;
        }

        // Closing: the pieces in their shortest order seen along each view (Views), as the sides
        // run; the loop that is a face and opens widest wins (the first view's on a near tie).
        // None: the same with chains turned round (faces wound both ways). Still none, when no
        // vertex was placed by its position alone (every piece a chain of sides, or two pieces at
        // most: one order only): the sides' own loop that only crosses itself seen flat, a strip
        // folded over an edge of the shell or wrapped round a nose, not a crossed order.
        var chains = new List<int>();
        for (var i = 0; i < pieces.Count; i++)
            if (pieces[i].Length > 1) chains.Add(i);
        var views = Views(m, vertices);
        var bySides = pieces.Count <= 2 || chains.Count == pieces.Count;
        var flips = chains.Count > MaxFlippedChains ? 1 : 1 << chains.Count;
        string? first = null;
        int[]? folded = null;
        var tried = new HashSet<string>();
        for (var pass = 0; pass < 2; pass++)
        {
            var found = new List<(int[] Loop, float Area)>();
            for (var mask = pass == 0 ? 0 : 1; mask < (pass == 0 ? 1 : flips); mask++)
            {
                var flip = new bool[pieces.Count];
                for (var c = 0; c < chains.Count; c++) flip[chains[c]] = (mask & (1 << c)) != 0;
                foreach (var view in views)
                {
                    var loop = new List<int>();
                    foreach (var p in Tour(m, pieces, flip, view))
                    {
                        if (flip[p]) for (var k = pieces[p].Length - 1; k >= 0; k--) loop.Add(pieces[p][k]);
                        else loop.AddRange(pieces[p]);
                    }
                    if (!tried.Add(string.Join(' ', loop))) continue;
                    var why = Check(m, [.. loop], out var area, out var crossing);
                    if (why == null) found.Add(([.. loop], area));
                    else
                    {
                        first ??= why;
                        if (crossing && mask == 0 && bySides) folded ??= [.. loop];
                    }
                }
            }
            if (found.Count == 0) continue;
            var widest = found.Max(f => f.Area);
            return found.First(f => f.Area >= widest * 0.99f).Loop;
        }
        if (folded != null) return folded;
        reason = first!;
        return null;
    }

    // The directions to look at the vertices along, to order them in that view: the surface's
    // (the faces at them, when they have some), then the vertices' own axes, least spread first
    // (a flat ring's plane first; a strip bent round a cylinder seen square on by another).
    private static List<Vector3> Views(MeshEdit m, List<int> vertices)
    {
        var views = new List<Vector3>();
        var surface = Vector3.Zero;
        foreach (var v in vertices)
            foreach (var f in m.VertexFaces(v))
                if (m.FaceNormal(f) is var n && n.LengthSquared() > 1e-20f) surface += Vector3.Normalize(n);
        if (surface.LengthSquared() > 1e-6f) views.Add(Vector3.Normalize(surface));
        var centre = Vector3.Zero;
        foreach (var v in vertices) centre += m.Position(v);
        centre /= vertices.Count;
        var c = new double[3, 3];
        foreach (var v in vertices)
        {
            var d = m.Position(v) - centre;
            double[] x = [d.X, d.Y, d.Z];
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++) c[i, j] += x[i] * x[j];
        }
        foreach (var axis in Axes(c))
            if (views.TrueForAll(view => MathF.Abs(Vector3.Dot(view, axis)) < 0.9999f)) views.Add(axis);
        return views;
    }

    // A symmetric 3 x 3 matrix's eigenvectors, smallest eigenvalue first (Jacobi rotations).
    private static Vector3[] Axes(double[,] a)
    {
        var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        for (var sweep = 0; sweep < 32; sweep++)
        {
            var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
            if (off < 1e-30) break;
            for (var p = 0; p < 2; p++)
                for (var q = p + 1; q < 3; q++)
                {
                    if (Math.Abs(a[p, q]) < 1e-30) continue;
                    var theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                    var t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                    if (theta == 0) t = 1;
                    var cos = 1 / Math.Sqrt(t * t + 1);
                    var sin = t * cos;
                    for (var k = 0; k < 3; k++)
                    {
                        var akp = a[k, p];
                        var akq = a[k, q];
                        a[k, p] = cos * akp - sin * akq;
                        a[k, q] = sin * akp + cos * akq;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        var apk = a[p, k];
                        var aqk = a[q, k];
                        a[p, k] = cos * apk - sin * aqk;
                        a[q, k] = sin * apk + cos * aqk;
                    }
                    for (var k = 0; k < 3; k++)
                    {
                        var vkp = v[k, p];
                        var vkq = v[k, q];
                        v[k, p] = cos * vkp - sin * vkq;
                        v[k, q] = sin * vkp + cos * vkq;
                    }
                }
        }
        int[] order = [0, 1, 2];
        Array.Sort(order, (x, y) => a[x, x].CompareTo(a[y, y]) is var r && r != 0 ? r : x.CompareTo(y));
        var axes = new Vector3[3];
        for (var i = 0; i < 3; i++)
        {
            var k = order[i];
            axes[i] = Vector3.Normalize(new Vector3((float)v[0, k], (float)v[1, k], (float)v[2, k]));
        }
        return axes;
    }

    // Why a loop can't be a face: a side with two faces already, no area, or crossing itself seen
    // along its normal (crossing). Else its area.
    private static string? Check(MeshEdit m, int[] loop, out float area, out bool crossing)
    {
        area = 0f;
        crossing = false;
        for (var i = 0; i < loop.Length; i++)
        {
            var a = loop[i];
            var b = loop[(i + 1) % loop.Length];
            if (m.EdgeFaceCount(a, b) >= 2)
                return $"face: the side {a}-{b} already has two faces; a third would make it non-manifold";
        }
        var positions = new Vector3[loop.Length];
        var indices = new int[loop.Length];
        for (var i = 0; i < loop.Length; i++)
        {
            positions[i] = m.Position(loop[i]);
            indices[i] = i;
        }
        var normal = MeshNormals.Newell(positions, indices);
        if (normal.LengthSquared() < 1e-14f)
        {
            if (OnALine(positions)) return "face: the vertices lie on a line; the face would have no area";
            crossing = true;
            return $"face: no order of these {loop.Length} vertices makes a face that doesn't cross itself (its halves turn opposite ways); select vertices round one opening";
        }
        area = normal.Length() * 0.5f;
        if (loop.Length < 4) return null;
        normal = Vector3.Normalize(normal);
        var helper = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(helper, normal));
        var w = Vector3.Cross(normal, u);
        var flat = new Vector2[loop.Length];
        var size = 0f;
        for (var i = 0; i < loop.Length; i++)
        {
            flat[i] = new Vector2(Vector3.Dot(positions[i], u), Vector3.Dot(positions[i], w));
            size = MathF.Max(size, Vector2.Distance(flat[i], flat[0]));
        }
        var epsilon = size * size * 1e-6f;
        var n = loop.Length;
        for (var i = 0; i < n; i++)
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;
                if (!Crosses(flat[i], flat[(i + 1) % n], flat[j], flat[(j + 1) % n], epsilon)) continue;
                crossing = true;
                return $"face: no order of these {n} vertices makes a face that doesn't cross itself (its sides {loop[i]}-{loop[(i + 1) % n]} and {loop[j]}-{loop[(j + 1) % n]} cross); select vertices round one opening";
            }
        return null;
    }

    private static bool OnALine(Vector3[] positions)
    {
        var far = positions[0];
        foreach (var p in positions)
            if (Vector3.DistanceSquared(p, positions[0]) > Vector3.DistanceSquared(far, positions[0])) far = p;
        var along = far - positions[0];
        var length = along.Length();
        if (length < 1e-7f) return true;
        along /= length;
        foreach (var p in positions)
            if (Vector3.Cross(p - positions[0], along).Length() > length * 1e-4f) return false;
        return true;
    }

    private static float Orient(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    // Two segments crossing, or one touching the other's inside (no shared end here).
    private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float epsilon)
    {
        var d1 = Orient(c, d, a);
        var d2 = Orient(c, d, b);
        var d3 = Orient(a, b, c);
        var d4 = Orient(a, b, d);
        static int Side(float x, float e) => x > e ? 1 : x < -e ? -1 : 0;
        var s1 = Side(d1, epsilon);
        var s2 = Side(d2, epsilon);
        var s3 = Side(d3, epsilon);
        var s4 = Side(d4, epsilon);
        if (s1 * s2 < 0 && s3 * s4 < 0) return true;
        // On the line of the other segment and inside it.
        static bool Within(Vector2 p, Vector2 q, Vector2 r) =>
            MathF.Min(p.X, q.X) <= r.X && r.X <= MathF.Max(p.X, q.X) && MathF.Min(p.Y, q.Y) <= r.Y && r.Y <= MathF.Max(p.Y, q.Y);
        return (s1 == 0 && Within(c, d, a)) || (s2 == 0 && Within(c, d, b)) || (s3 == 0 && Within(a, b, c)) || (s4 == 0 && Within(a, b, d));
    }

    // The pieces' order (the first piece first) whose closing sides, each piece's end to the next
    // one's start, are shortest in all, seen along the view (the lengths across it).
    private static int[] Tour(MeshEdit m, List<int[]> pieces, bool[] flip, Vector3 view)
    {
        var k = pieces.Count;
        var cost = new float[k, k];
        for (var i = 0; i < k; i++)
        {
            var end = m.Position(flip[i] ? pieces[i][0] : pieces[i][^1]);
            for (var j = 0; j < k; j++)
            {
                var d = m.Position(flip[j] ? pieces[j][^1] : pieces[j][0]) - end;
                cost[i, j] = (d - Vector3.Dot(d, view) * view).Length();
            }
        }
        return k <= ExactPieces ? Exact(cost, k) : Improved(cost, k, pieces);
    }

    // Held-Karp over the pieces after the first.
    private static int[] Exact(float[,] cost, int k)
    {
        if (k <= 2) return k == 1 ? [0] : [0, 1];
        var others = k - 1;
        var full = (1 << others) - 1;
        var best = new float[1 << others, others];
        var from = new int[1 << others, others];
        for (var mask = 0; mask <= full; mask++)
            for (var j = 0; j < others; j++) best[mask, j] = float.MaxValue;
        for (var j = 0; j < others; j++)
        {
            best[1 << j, j] = cost[0, j + 1];
            from[1 << j, j] = -1;
        }
        for (var mask = 1; mask <= full; mask++)
            for (var j = 0; j < others; j++)
            {
                if ((mask & (1 << j)) == 0 || best[mask, j] == float.MaxValue) continue;
                for (var n = 0; n < others; n++)
                {
                    if ((mask & (1 << n)) != 0) continue;
                    var to = mask | (1 << n);
                    var value = best[mask, j] + cost[j + 1, n + 1];
                    if (value < best[to, n])
                    {
                        best[to, n] = value;
                        from[to, n] = j;
                    }
                }
            }
        var last = 0;
        var shortest = float.MaxValue;
        for (var j = 0; j < others; j++)
        {
            var value = best[full, j] + cost[j + 1, 0];
            if (value < shortest)
            {
                shortest = value;
                last = j;
            }
        }
        var order = new int[k];
        var at = full;
        for (var i = k - 1; i >= 1; i--)
        {
            order[i] = last + 1;
            var before = from[at, last];
            at &= ~(1 << last);
            last = before;
        }
        order[0] = 0;
        return order;
    }

    // Many pieces: nearest next from the first, then moves that shorten it (a piece moved
    // elsewhere; a run of loose vertices turned round) until none does.
    private static int[] Improved(float[,] cost, int k, List<int[]> pieces)
    {
        var order = new List<int> { 0 };
        var left = new SortedSet<int>(Enumerable.Range(1, k - 1));
        while (left.Count > 0)
        {
            var at = order[^1];
            var pick = left.Min;
            foreach (var j in left)
                if (cost[at, j] < cost[at, pick]) pick = j;
            order.Add(pick);
            left.Remove(pick);
        }
        float Length(List<int> o)
        {
            var sum = 0f;
            for (var i = 0; i < o.Count; i++) sum += cost[o[i], o[(i + 1) % o.Count]];
            return sum;
        }
        var length = Length(order);
        for (var pass = 0; pass < 64; pass++)
        {
            var better = false;
            for (var i = 1; i < k; i++)
                for (var j = 1; j < k; j++)
                {
                    if (i == j) continue;
                    var trial = new List<int>(order);
                    var piece = trial[i];
                    trial.RemoveAt(i);
                    trial.Insert(j, piece);
                    var value = Length(trial);
                    if (value < length - 1e-7f)
                    {
                        order = trial;
                        length = value;
                        better = true;
                    }
                }
            for (var i = 1; i < k; i++)
                for (var j = i + 1; j < k; j++)
                {
                    var loose = true;
                    for (var p = i; p <= j && loose; p++) loose = pieces[order[p]].Length == 1;
                    if (!loose) break;
                    var trial = new List<int>(order);
                    trial.Reverse(i, j - i + 1);
                    var value = Length(trial);
                    if (value < length - 1e-7f)
                    {
                        order = trial;
                        length = value;
                        better = true;
                    }
                }
            if (!better) break;
        }
        return [.. order];
    }
}
