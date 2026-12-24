//
//  The mesh as the auto-rig reads it: positions and polygons as the .mesh has them, coincident
//  vertices welded (a seam or a hard edge is one surface to the fit and to the weights), and the
//  queries the fit and the weights ask of it:
//
//    - Slice: the mesh cut by a plane, as contours (the segments each crossed face gives, joined
//      over shared edges), each with its bounds, length-weighted centroid, perimeter and the area
//      it encloses;
//    - Inside: the generalised winding number at a point (robust on overlapping shells);
//    - Blocked: does anything stand between two points (a small triangle tree);
//    - Geodesic: distances over the surface from a set of vertices (edges and quad diagonals);
//    - Mirror: each vertex's twin across x = cx, when the mesh is mirror-symmetric.
//
//  Space: metres, Y up, the character facing +Z with its left at +X (as a placed character).
//  Nothing here knows about files or the command line.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class Contour
{
    public List<(Vector3 A, Vector3 B)> Segments = [];
    public HashSet<int> Faces = [];
    public Vector3 Min = new(float.MaxValue), Max = new(float.MinValue);
    public Vector3 Centroid;
    public float Perimeter;
    public float Area;                      // enclosed, positive for an outward-facing closed surface

    public Vector3 Centre => (Min + Max) * 0.5f;
    public Vector3 Extent => Max - Min;
    public IEnumerable<Vector3> Points => Segments.Select(s => s.A);
}

public sealed class RigMesh
{
    public Vector3[] Source = [];           // the .mesh's vertices
    public int[] Weld = [];                 // source vertex -> welded vertex
    public Vector3[] P = [];                // welded vertices
    public int[][] Faces = [];              // polygons over welded vertices (collapsed ones dropped)
    public int[] FaceSource = [];           // each one's place in the faces it was built from
    public (int A, int B, int C)[] Tris = [];
    public int[] TriFace = [];
    public List<int>[] Adj = [];            // edge neighbours
    public List<(int V, float D)>[] Near = [];   // edge neighbours and quad diagonals, with lengths
    public float[] Area = [];               // a third of the triangles around each vertex
    public Vector3[] Normal = [];           // area-weighted vertex normals
    public Vector3 Min, Max;
    public float H => Max.Y - Min.Y;

    private TriTree? _tree;

    public static RigMesh Build(IReadOnlyList<Vector3> vertices, IEnumerable<int[]> faces, float weld = 1e-5f)
    {
        var mesh = new RigMesh { Source = [.. vertices] };
        var index = new Dictionary<(long, long, long), int>();
        var welded = new List<Vector3>();
        mesh.Weld = new int[vertices.Count];
        var inv = 1.0 / Math.Max(weld, 1e-9f);
        for (var i = 0; i < vertices.Count; i++)
        {
            var v = vertices[i];
            var key = ((long)Math.Round(v.X * inv), (long)Math.Round(v.Y * inv), (long)Math.Round(v.Z * inv));
            if (!index.TryGetValue(key, out var w))
            {
                w = welded.Count;
                index[key] = w;
                welded.Add(v);
            }
            mesh.Weld[i] = w;
        }
        mesh.P = [.. welded];
        var n = mesh.P.Length;
        var polys = new List<int[]>();
        var source = new List<int>();
        var given = -1;
        foreach (var face in faces)
        {
            given++;
            var poly = new List<int>();
            var ok = true;
            foreach (var v in face)
            {
                if ((uint)v >= (uint)vertices.Count) { ok = false; break; }
                var w = mesh.Weld[v];
                if (poly.Count == 0 || poly[^1] != w) poly.Add(w);
            }
            if (ok && poly.Count > 1 && poly[0] == poly[^1]) poly.RemoveAt(poly.Count - 1);
            if (ok && poly.Count >= 3 && poly.Distinct().Count() == poly.Count) { polys.Add([.. poly]); source.Add(given); }
        }
        mesh.Faces = [.. polys];
        mesh.FaceSource = [.. source];
        var tris = new List<(int, int, int)>();
        var triFace = new List<int>();
        mesh.Adj = new List<int>[n];
        mesh.Near = new List<(int, float)>[n];
        for (var i = 0; i < n; i++) { mesh.Adj[i] = []; mesh.Near[i] = []; }
        mesh.Area = new float[n];
        mesh.Normal = new Vector3[n];
        void Link(int a, int b, bool edge)
        {
            if (edge && !mesh.Adj[a].Contains(b)) { mesh.Adj[a].Add(b); mesh.Adj[b].Add(a); }
            if (mesh.Near[a].All(x => x.V != b))
            {
                var d = (mesh.P[a] - mesh.P[b]).Length();
                mesh.Near[a].Add((b, d));
                mesh.Near[b].Add((a, d));
            }
        }
        for (var f = 0; f < mesh.Faces.Length; f++)
        {
            var poly = mesh.Faces[f];
            for (var k = 0; k < poly.Length; k++) Link(poly[k], poly[(k + 1) % poly.Length], true);
            if (poly.Length == 4) { Link(poly[0], poly[2], false); Link(poly[1], poly[3], false); }
            for (var k = 1; k + 1 < poly.Length; k++)
            {
                tris.Add((poly[0], poly[k], poly[k + 1]));
                triFace.Add(f);
                var cross = Vector3.Cross(mesh.P[poly[k]] - mesh.P[poly[0]], mesh.P[poly[k + 1]] - mesh.P[poly[0]]);
                var a = cross.Length() * 0.5f / 3f;
                mesh.Area[poly[0]] += a; mesh.Area[poly[k]] += a; mesh.Area[poly[k + 1]] += a;
                mesh.Normal[poly[0]] += cross; mesh.Normal[poly[k]] += cross; mesh.Normal[poly[k + 1]] += cross;
            }
        }
        for (var i = 0; i < n; i++)
            mesh.Normal[i] = mesh.Normal[i].LengthSquared() > 0 ? Vector3.Normalize(mesh.Normal[i]) : Vector3.UnitY;
        mesh.Tris = [.. tris];
        mesh.TriFace = [.. triFace];
        mesh.Min = new Vector3(float.MaxValue);
        mesh.Max = new Vector3(float.MinValue);
        foreach (var p in mesh.P) { mesh.Min = Vector3.Min(mesh.Min, p); mesh.Max = Vector3.Max(mesh.Max, p); }
        return mesh;
    }

    public void Prepare() => _tree ??= new TriTree(this);

    // The last place a ray leaves the mesh within `far` (its distance; -1: it never crosses).
    public float LastHit(Vector3 origin, Vector3 direction, float far)
    {
        var at = 0f;
        var last = -1f;
        for (var guard = 0; guard < 64 && at < far; guard++)
        {
            var (t, tri) = CastHit(origin + direction * at, direction, far - at);
            if (tri < 0) break;
            last = at + t;
            at = last + 1e-4f * H;
        }
        return last;
    }

    // How far apart a vertex and its mirror twin may be: a mesh written to 0.1 mm and centred by
    // its bounds is off by that much.
    public float MirrorTolerance => MathF.Max(2e-4f, 1e-3f * H);

    // The point, or when it is outside the mesh the middle of the mesh's wall nearest to it (a
    // thin part's centre lies in its hollow: this puts a joint back inside the shell).
    public Vector3 Inward(Vector3 p)
    {
        if (Inside(p)) return p;
        var v = Nearest(p);
        var n = Normal[v];
        var (t, tri) = CastHit(P[v] - n * 1e-4f * H, -n, 0.08f * H);
        return P[v] - n * (tri >= 0 ? t * 0.5f : 0.002f * H);
    }

    // The same surface with its vertices moved (a pose): topology shared, normals and rays its own.
    public RigMesh Moved(Vector3[] positions)
    {
        var moved = (RigMesh)MemberwiseClone();
        moved.P = positions;
        moved._tree = null;
        moved.Normal = new Vector3[positions.Length];
        foreach (var (a, b, c) in Tris)
        {
            var cross = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            moved.Normal[a] += cross; moved.Normal[b] += cross; moved.Normal[c] += cross;
        }
        for (var i = 0; i < positions.Length; i++)
            moved.Normal[i] = moved.Normal[i].LengthSquared() > 0 ? Vector3.Normalize(moved.Normal[i]) : Vector3.UnitY;
        return moved;
    }

    // The first triangle along a ray: its distance and index (-1: none within `far`).
    public (float T, int Tri) CastHit(Vector3 origin, Vector3 direction, float far)
    {
        _tree ??= new TriTree(this);
        return _tree.CastHit(origin, Vector3.Normalize(direction), far);
    }

    public Vector3 TriNormal(int tri)
    {
        var (a, b, c) = Tris[tri];
        var n = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
        return n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY;
    }

    public Vector3 FaceNormal(int face)
    {
        var poly = Faces[face];
        var n = Vector3.Zero;
        for (var k = 1; k + 1 < poly.Length; k++) n += Vector3.Cross(P[poly[k]] - P[poly[0]], P[poly[k + 1]] - P[poly[0]]);
        return n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY;
    }

    // ---- slices ----

    // The mesh cut by the plane dot(p, normal) = offset. faceFilter: only these faces (null: all).
    public List<Contour> Slice(Vector3 normal, float offset, Func<int, bool>? faceFilter = null)
    {
        normal = Vector3.Normalize(normal);
        var s = new float[P.Length];
        for (var i = 0; i < P.Length; i++)
        {
            s[i] = Vector3.Dot(P[i], normal) - offset;
            if (s[i] == 0) s[i] = 1e-7f;
        }
        // The plane's axes with u x v = normal: areas come out positive for outward faces.
        var u = MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY;
        u = Vector3.Normalize(u - normal * Vector3.Dot(u, normal));
        var v = Vector3.Cross(normal, u);

        var edgeId = new Dictionary<(int, int), int>();
        var parent = new List<int>();
        int Find(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }
        int Edge(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (!edgeId.TryGetValue(key, out var id))
            {
                id = parent.Count;
                edgeId[key] = id;
                parent.Add(id);
            }
            return id;
        }
        var segments = new List<(int Edge, Vector3 A, Vector3 B, int Face)>();
        var crossings = new List<(int Edge, Vector3 Point)>();
        for (var f = 0; f < Faces.Length; f++)
        {
            if (faceFilter != null && !faceFilter(f)) continue;
            var poly = Faces[f];
            crossings.Clear();
            for (var k = 0; k < poly.Length; k++)
            {
                int a = poly[k], b = poly[(k + 1) % poly.Length];
                if (s[a] * s[b] >= 0) continue;
                var t = s[a] / (s[a] - s[b]);
                crossings.Add((Edge(a, b), P[a] + (P[b] - P[a]) * t));
            }
            if (crossings.Count < 2) continue;
            var along = Vector3.Cross(normal, FaceNormal(f));
            for (var k = 0; k + 1 < crossings.Count; k += 2)
            {
                var (e0, p0) = crossings[k];
                var (e1, p1) = crossings[k + 1];
                if (Vector3.Dot(p1 - p0, along) < 0) (p0, p1) = (p1, p0);
                segments.Add((e0, p0, p1, f));
                int r0 = Find(e0), r1 = Find(e1);
                if (r0 != r1) parent[r1] = r0;
            }
        }
        var contours = new Dictionary<int, Contour>();
        foreach (var (edge, a, b, face) in segments)
        {
            var root = Find(edge);
            if (!contours.TryGetValue(root, out var c)) contours[root] = c = new Contour();
            c.Segments.Add((a, b));
            c.Faces.Add(face);
            c.Min = Vector3.Min(c.Min, Vector3.Min(a, b));
            c.Max = Vector3.Max(c.Max, Vector3.Max(a, b));
            var length = (b - a).Length();
            c.Perimeter += length;
            c.Centroid += (a + b) * 0.5f * length;
            c.Area += 0.5f * (Vector3.Dot(a, u) * Vector3.Dot(b, v) - Vector3.Dot(b, u) * Vector3.Dot(a, v));
        }
        var result = new List<Contour>();
        foreach (var c in contours.Values)
        {
            if (c.Segments.Count < 3 || c.Perimeter <= 0) continue;
            c.Centroid /= c.Perimeter;
            result.Add(c);
        }
        return result;
    }

    public List<Contour> SliceY(float y) => Slice(Vector3.UnitY, y);

    // ---- inside ----

    // The generalised winding number: about 1 inside a closed outward-facing surface, 0 outside.
    public float Winding(Vector3 p)
    {
        double total = 0;
        foreach (var (ia, ib, ic) in Tris)
        {
            Vector3 a = P[ia] - p, b = P[ib] - p, c = P[ic] - p;
            double la = a.Length(), lb = b.Length(), lc = c.Length();
            double det = Vector3.Dot(a, Vector3.Cross(b, c));
            var den = la * lb * lc + Vector3.Dot(a, b) * lc + Vector3.Dot(b, c) * la + Vector3.Dot(c, a) * lb;
            total += 2 * Math.Atan2(det, den);
        }
        return (float)(total / (4 * Math.PI));
    }

    public bool Inside(Vector3 p) => Winding(p) > 0.5f;

    // ---- rays ----

    // Does a triangle (not one around `skipVertex`) cross the segment a..b, its ends excluded?
    public bool Blocked(Vector3 a, Vector3 b, int skipVertex = -1)
    {
        _tree ??= new TriTree(this);
        return _tree.Blocked(a, b, skipVertex);
    }

    // The first surface point along a ray (null: none within `far`).
    public Vector3? Cast(Vector3 origin, Vector3 direction, float far)
    {
        _tree ??= new TriTree(this);
        var t = _tree.Cast(origin, Vector3.Normalize(direction), far);
        return t < far ? origin + Vector3.Normalize(direction) * t : null;
    }

    // ---- geodesics ----

    // Distance over the surface from the nearest source; allowed: the vertices it may pass.
    public float[] Geodesic(IEnumerable<int> sources, Func<int, bool>? allowed = null)
    {
        var d = new float[P.Length];
        Array.Fill(d, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        foreach (var s in sources)
        {
            if (allowed != null && !allowed(s)) continue;
            d[s] = 0;
            queue.Enqueue(s, 0);
        }
        while (queue.TryDequeue(out var v, out var dv))
        {
            if (dv > d[v]) continue;
            foreach (var (w, length) in Near[v])
            {
                if (allowed != null && !allowed(w)) continue;
                var nd = dv + length;
                if (nd < d[w])
                {
                    d[w] = nd;
                    queue.Enqueue(w, nd);
                }
            }
        }
        return d;
    }

    public int Nearest(Vector3 p, Func<int, bool>? allowed = null)
    {
        var best = -1;
        var bestD = float.MaxValue;
        for (var i = 0; i < P.Length; i++)
        {
            if (allowed != null && !allowed(i)) continue;
            var d = (P[i] - p).LengthSquared();
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // ---- symmetry ----

    // Each vertex's twin across the plane x = cx (itself on the plane), or null when more than
    // `allow` of the vertices have none within `tolerance`.
    public int[]? Mirror(float cx, float tolerance, float allow = 0.02f)
    {
        var inv = 1f / tolerance;
        var grid = new Dictionary<(int, int, int), List<int>>();
        for (var i = 0; i < P.Length; i++)
        {
            var key = ((int)MathF.Floor(P[i].X * inv), (int)MathF.Floor(P[i].Y * inv), (int)MathF.Floor(P[i].Z * inv));
            if (!grid.TryGetValue(key, out var list)) grid[key] = list = [];
            list.Add(i);
        }
        // Pairs, nearest first, each vertex in one pair (a vertex on the middle plane with itself):
        // the map is its own inverse, so what is averaged across it comes out the same on both sides.
        var candidates = new List<(float D, int A, int B)>();
        for (var i = 0; i < P.Length; i++)
        {
            var m = new Vector3(2 * cx - P[i].X, P[i].Y, P[i].Z);
            var (kx, ky, kz) = ((int)MathF.Floor(m.X * inv), (int)MathF.Floor(m.Y * inv), (int)MathF.Floor(m.Z * inv));
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    for (var dz = -1; dz <= 1; dz++)
                        if (grid.TryGetValue((kx + dx, ky + dy, kz + dz), out var list))
                            foreach (var j in list)
                            {
                                if (j < i) continue;
                                var d = (P[j] - m).LengthSquared();
                                if (d <= tolerance * tolerance) candidates.Add((d, i, j));
                            }
        }
        candidates.Sort((x, y) => x.D != y.D ? x.D.CompareTo(y.D) : x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));
        var twin = new int[P.Length];
        Array.Fill(twin, -1);
        foreach (var (_, a, b) in candidates)
        {
            if (twin[a] >= 0 || twin[b] >= 0) continue;
            twin[a] = b;
            twin[b] = a;
        }
        var missing = twin.Count(t => t < 0);
        if (missing > allow * P.Length) return null;
        return twin;
    }
}

// Triangles in a bounding-box tree, for the two ray questions above.
internal sealed class TriTree
{
    private readonly RigMesh _mesh;
    private readonly int[] _order;
    private readonly List<(Vector3 Lo, Vector3 Hi, int Left, int Right, int Start, int Count)> _nodes = [];

    public TriTree(RigMesh mesh)
    {
        _mesh = mesh;
        _order = Enumerable.Range(0, mesh.Tris.Length).ToArray();
        var centres = new Vector3[mesh.Tris.Length];
        for (var i = 0; i < centres.Length; i++)
        {
            var (a, b, c) = mesh.Tris[i];
            centres[i] = (mesh.P[a] + mesh.P[b] + mesh.P[c]) / 3f;
        }
        if (_order.Length > 0) Build(0, _order.Length, centres);
    }

    private int Build(int start, int count, Vector3[] centres)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = start; i < start + count; i++)
        {
            var (a, b, c) = _mesh.Tris[_order[i]];
            lo = Vector3.Min(lo, Vector3.Min(_mesh.P[a], Vector3.Min(_mesh.P[b], _mesh.P[c])));
            hi = Vector3.Max(hi, Vector3.Max(_mesh.P[a], Vector3.Max(_mesh.P[b], _mesh.P[c])));
        }
        var node = _nodes.Count;
        _nodes.Add((lo, hi, -1, -1, start, count));
        if (count <= 6) return node;
        var size = hi - lo;
        var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        Array.Sort(_order, start, count, Comparer<int>.Create((x, y) => centres[x][axis].CompareTo(centres[y][axis])));
        var half = count / 2;
        var left = Build(start, half, centres);
        var right = Build(start + half, count - half, centres);
        _nodes[node] = (lo, hi, left, right, start, 0);
        return node;
    }

    private static bool BoxHit(Vector3 lo, Vector3 hi, Vector3 origin, Vector3 inverse, float far)
    {
        float t0 = 0, t1 = far;
        for (var k = 0; k < 3; k++)
        {
            var a = (lo[k] - origin[k]) * inverse[k];
            var b = (hi[k] - origin[k]) * inverse[k];
            if (a > b) (a, b) = (b, a);
            t0 = MathF.Max(t0, a);
            t1 = MathF.Min(t1, b);
            if (t0 > t1) return false;
        }
        return true;
    }

    // Moller-Trumbore: the distance along the ray, or -1.
    private float Hit(int tri, Vector3 origin, Vector3 direction)
    {
        var (ia, ib, ic) = _mesh.Tris[tri];
        Vector3 a = _mesh.P[ia], e1 = _mesh.P[ib] - a, e2 = _mesh.P[ic] - a;
        var p = Vector3.Cross(direction, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return -1;
        var inv = 1f / det;
        var s = origin - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0 || u > 1) return -1;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(direction, q) * inv;
        if (v < 0 || u + v > 1) return -1;
        return Vector3.Dot(e2, q) * inv;
    }

    private static Vector3 Inverse(Vector3 d) => new(
        MathF.Abs(d.X) > 1e-12f ? 1f / d.X : float.MaxValue, MathF.Abs(d.Y) > 1e-12f ? 1f / d.Y : float.MaxValue, MathF.Abs(d.Z) > 1e-12f ? 1f / d.Z : float.MaxValue);

    public bool Blocked(Vector3 from, Vector3 to, int skipVertex)
    {
        var d = to - from;
        var length = d.Length();
        if (length < 1e-9f || _nodes.Count == 0) return false;
        d /= length;
        var inverse = Inverse(d);
        var margin = MathF.Max(1e-6f, length * 1e-4f);
        Span<int> stack = stackalloc int[64];
        var top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            var (lo, hi, left, right, start, count) = _nodes[stack[--top]];
            if (!BoxHit(lo, hi, from, inverse, length)) continue;
            if (left >= 0)
            {
                stack[top++] = left;
                stack[top++] = right;
                continue;
            }
            for (var i = start; i < start + count; i++)
            {
                var tri = _order[i];
                var (a, b, c) = _mesh.Tris[tri];
                if (a == skipVertex || b == skipVertex || c == skipVertex) continue;
                var t = Hit(tri, from, d);
                if (t > margin && t < length - margin) return true;
            }
        }
        return false;
    }

    public float Cast(Vector3 origin, Vector3 direction, float far) => CastHit(origin, direction, far).T;

    public (float T, int Tri) CastHit(Vector3 origin, Vector3 direction, float far)
    {
        if (_nodes.Count == 0) return (far, -1);
        var hit = -1;
        var inverse = Inverse(direction);
        var best = far;
        Span<int> stack = stackalloc int[64];
        var top = 0;
        stack[top++] = 0;
        while (top > 0)
        {
            var (lo, hi, left, right, start, count) = _nodes[stack[--top]];
            if (!BoxHit(lo, hi, origin, inverse, best)) continue;
            if (left >= 0)
            {
                stack[top++] = left;
                stack[top++] = right;
                continue;
            }
            for (var i = start; i < start + count; i++)
            {
                var t = Hit(_order[i], origin, direction);
                if (t > 1e-6f && t < best) { best = t; hit = _order[i]; }
            }
        }
        return (best, hit);
    }
}
