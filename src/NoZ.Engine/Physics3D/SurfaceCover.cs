//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Which faces of a surface lie hidden under other surfaces worn over it: a body's skin under a
// tunic. A kit (docs/MeshFormat.md, "Kits") leaves those faces out, so skin can't come
// through the cloth in motion and its triangles aren't drawn twice. One rule, used by the
// editor's importer and by the tools that check and draw a kit (so they agree on what the
// game draws).
//
// The rule, per face of the base surface:
//
//   - Sample points: the face's centre and each corner pulled 15% toward it, lifted off the
//     face along its normal by 1e-4 of the base's size.
//   - From each, Rays directions spread evenly (a Fibonacci spiral) over the cone of ConeDegrees
//     around the face's normal. The base itself is not in the way (an arm in front of an
//     armhole is somewhere else in the next pose); only the cover's triangles stop a ray, from
//     either side. Directions flatter than the cone don't count: skin under cloth that hugs is
//     seen that flat only along the gap between the two, a sliver from far down a hem or a
//     collar. (At 75 degrees a tunic hid a third fewer faces of its wearer's trunk than at 60:
//     single rays running 20 cm down between back and cloth to the hem.)
//   - A ray is stopped only by cover within ReachShare of the base's height above the face's
//     plane: cloth farther than that from the skin (a skirt standing off a thigh) is not on
//     it, and the next pose has it somewhere else. Leaving that skin out put a hole in a leg
//     that strode out of its skirt.
//   - The face shows when any ray gets away. A face with a corner within `margin` (over the
//     base's surface, along its edges) of a face that shows is kept too, so at the least the
//     ring of faces around what shows: a pose slides the skin at an opening out from under
//     the cloth by a little.
//   - Every other face is hidden.
//
// Which covers hide a face (Touched): the editor shows a kit's body faces again when the items
// over them are hidden (src/NoZ.Editor.Graphics3D MeshFile.Kit.cs, "The editor's
// composition"). The same rays: a face touches a cover when any of them meets it.
//
// Import and tool time only: it allocates and runs on the thread pool.
public static class SurfaceCover
{
    public const int Rays = 64;
    public const float ConeDegrees = 60f;
    public const float CornerPull = 0.15f;
    public const float LiftShare = 1e-4f;
    public const float MarginShare = 0.0125f;
    public const float ReachShare = 0.03f;

    // The margin a kit uses when it gives none: MarginShare of the base's height (Y up).
    public static float DefaultMargin(IReadOnlyList<Vector3> positions)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        for (var i = 0; i < positions.Count; i++)
        {
            lo = MathF.Min(lo, positions[i].Y);
            hi = MathF.Max(hi, positions[i].Y);
        }
        return positions.Count > 0 ? MarginShare * (hi - lo) : 0;
    }

    // Per base face: hidden under the cover. faces: polygons as vertex indices (3 or more);
    // coverTriangles: three indices into coverPositions per triangle. `only`: the faces asked
    // about (the rest come back as showing): a tool asks which of a kit's hidden faces a pose
    // brings out from under the cover, with the positions of that pose and margin 0.
    public static bool[] HiddenFaces(IReadOnlyList<Vector3> positions, IReadOnlyList<int[]> faces, IReadOnlyList<Vector3> coverPositions, IReadOnlyList<int> coverTriangles, float margin, bool[]? only = null)
    {
        var hidden = Probe(positions, faces, coverPositions, coverTriangles, only, touch: false);
        if (margin > 0) KeepNearShown(positions, faces, hidden, margin);
        return hidden;
    }

    // Per base face: some ray of the rule's meets the cover (the faces asked about; the rest
    // come back false). A face HiddenFaces hides touches every cover that hides it.
    public static bool[] Touched(IReadOnlyList<Vector3> positions, IReadOnlyList<int[]> faces, IReadOnlyList<Vector3> coverPositions, IReadOnlyList<int> coverTriangles, bool[]? only = null) =>
        Probe(positions, faces, coverPositions, coverTriangles, only, touch: true);

    // touch false: every ray stopped (hidden, before the margin); true: any ray stopped.
    private static bool[] Probe(IReadOnlyList<Vector3> positions, IReadOnlyList<int[]> faces, IReadOnlyList<Vector3> coverPositions, IReadOnlyList<int> coverTriangles, bool[]? only, bool touch)
    {
        var hidden = new bool[faces.Count];
        if (faces.Count == 0 || coverTriangles.Count < 3) return hidden;
        var tree = new Tree(coverPositions, coverTriangles);
        if (tree.Count == 0) return hidden;

        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var i = 0; i < positions.Count; i++)
        {
            lo = Vector3.Min(lo, positions[i]);
            hi = Vector3.Max(hi, positions[i]);
        }
        var lift = LiftShare * (hi - lo).Length();
        var reach = ReachShare * (hi.Y - lo.Y);
        var cosCone = MathF.Cos(ConeDegrees * MathF.PI / 180f);
        const float golden = 2.39996323f;

        Parallel.For(0, faces.Count, f =>
        {
            var face = faces[f];
            if (face.Length < 3 || (only != null && !only[f])) return;
            // A face naming a vertex that isn't there is never hidden (every index is checked
            // before any is read: the loop below reads the next corner's too).
            for (var k = 0; k < face.Length; k++)
                if ((uint)face[k] >= (uint)positions.Count) return;
            var centre = Vector3.Zero;
            var normal = Vector3.Zero;
            for (var k = 0; k < face.Length; k++)
            {
                Vector3 a = positions[face[k]], b = positions[face[(k + 1) % face.Length]];
                centre += a;
                normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }
            if (normal.LengthSquared() < 1e-20f) return;
            normal = Vector3.Normalize(normal);
            centre /= face.Length;
            // The whole cover behind the face's plane: every ray leaves without meeting it.
            var radius = 0f;
            for (var k = 0; k < face.Length; k++) radius = MathF.Max(radius, (positions[face[k]] - centre).Length());
            if (tree.Behind(centre, normal, radius)) return;
            var axis = MathF.Abs(normal.X) <= MathF.Abs(normal.Y) && MathF.Abs(normal.X) <= MathF.Abs(normal.Z) ? Vector3.UnitX
                : MathF.Abs(normal.Y) <= MathF.Abs(normal.Z) ? Vector3.UnitY : Vector3.UnitZ;
            var t = Vector3.Normalize(Vector3.Cross(normal, axis));
            var b2 = Vector3.Cross(normal, t);
            for (var s = 0; s <= face.Length; s++)
            {
                var point = s == 0 ? centre : positions[face[s - 1]] + (centre - positions[face[s - 1]]) * CornerPull;
                var origin = point + normal * lift;
                for (var i = 0; i < Rays; i++)
                {
                    var z = 1f - (i + 0.5f) / Rays * (1f - cosCone);
                    var r = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
                    var phi = i * golden;
                    var direction = normal * z + t * (r * MathF.Cos(phi)) + b2 * (r * MathF.Sin(phi));
                    var hit = tree.AnyHit(origin, direction, reach / z);
                    if (touch && hit)
                    {
                        hidden[f] = true;
                        return;
                    }
                    if (!touch && !hit) return;
                }
            }
            hidden[f] = !touch;
        });
        return hidden;
    }

    // Hidden faces with a corner within `margin` of a face that shows, over the base's edges
    // (vertices at one place are one vertex: a seam doesn't stop it), show too.
    private static void KeepNearShown(IReadOnlyList<Vector3> positions, IReadOnlyList<int[]> faces, bool[] hidden, float margin)
    {
        var weld = new int[positions.Count];
        var index = new Dictionary<(long, long, long), int>();
        var welded = 0;
        for (var i = 0; i < positions.Count; i++)
        {
            var p = positions[i];
            var key = ((long)MathF.Round(p.X * 1e5f), (long)MathF.Round(p.Y * 1e5f), (long)MathF.Round(p.Z * 1e5f));
            if (!index.TryGetValue(key, out var w)) index[key] = w = welded++;
            weld[i] = w;
        }
        var near = new List<(int V, float D)>[welded];
        var at = new Vector3[welded];
        for (var i = 0; i < positions.Count; i++) at[weld[i]] = positions[i];
        var distance = new float[welded];
        Array.Fill(distance, float.PositiveInfinity);
        var queue = new PriorityQueue<int, float>();
        for (var f = 0; f < faces.Count; f++)
        {
            var face = faces[f];
            for (var k = 0; k < face.Length; k++)
            {
                if ((uint)face[k] >= (uint)positions.Count || (uint)face[(k + 1) % face.Length] >= (uint)positions.Count) continue;
                int a = weld[face[k]], b = weld[face[(k + 1) % face.Length]];
                if (a == b) continue;
                var d = (at[a] - at[b]).Length();
                (near[a] ??= []).Add((b, d));
                (near[b] ??= []).Add((a, d));
                if (!hidden[f] && distance[a] != 0)
                {
                    distance[a] = 0;
                    queue.Enqueue(a, 0);
                }
            }
        }
        while (queue.TryDequeue(out var v, out var dv))
        {
            if (dv > distance[v] || near[v] == null) continue;
            foreach (var (w, length) in near[v])
            {
                var nd = dv + length;
                if (nd > margin || nd >= distance[w]) continue;
                distance[w] = nd;
                queue.Enqueue(w, nd);
            }
        }
        for (var f = 0; f < faces.Count; f++)
        {
            if (!hidden[f]) continue;
            foreach (var v in faces[f])
                if ((uint)v < (uint)positions.Count && distance[weld[v]] <= margin)
                {
                    hidden[f] = false;
                    break;
                }
        }
    }

    // The cover's triangles in a box tree, for one question: does a ray meet any of them.
    private sealed class Tree
    {
        private readonly Vector3[] _a, _e1, _e2;
        private readonly int[] _order;
        private readonly List<(Vector3 Lo, Vector3 Hi, int Left, int Right, int Start, int Count)> _nodes = [];

        public int Count => _a.Length;

        public Tree(IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangles)
        {
            var a = new List<Vector3>();
            var e1 = new List<Vector3>();
            var e2 = new List<Vector3>();
            for (var k = 0; k + 2 < triangles.Count; k += 3)
            {
                int ia = triangles[k], ib = triangles[k + 1], ic = triangles[k + 2];
                if ((uint)ia >= (uint)positions.Count || (uint)ib >= (uint)positions.Count || (uint)ic >= (uint)positions.Count) continue;
                Vector3 u = positions[ib] - positions[ia], v = positions[ic] - positions[ia];
                if (Vector3.Cross(u, v).LengthSquared() < 1e-24f) continue;
                a.Add(positions[ia]);
                e1.Add(u);
                e2.Add(v);
            }
            _a = [.. a];
            _e1 = [.. e1];
            _e2 = [.. e2];
            _order = new int[_a.Length];
            for (var i = 0; i < _order.Length; i++) _order[i] = i;
            if (_order.Length == 0) return;
            var centres = new Vector3[_a.Length];
            for (var i = 0; i < centres.Length; i++) centres[i] = _a[i] + (_e1[i] + _e2[i]) / 3f;
            Build(0, _order.Length, centres);
        }

        private int Build(int start, int count, Vector3[] centres)
        {
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            for (var i = start; i < start + count; i++)
            {
                var k = _order[i];
                Vector3 a = _a[k], b = a + _e1[k], c = a + _e2[k];
                lo = Vector3.Min(lo, Vector3.Min(a, Vector3.Min(b, c)));
                hi = Vector3.Max(hi, Vector3.Max(a, Vector3.Max(b, c)));
            }
            var node = _nodes.Count;
            _nodes.Add((lo, hi, -1, -1, start, count));
            if (count <= 4) return node;
            var size = hi - lo;
            var axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            Array.Sort(_order, start, count, Comparer<int>.Create((x, y) =>
            {
                var c = centres[x][axis].CompareTo(centres[y][axis]);
                return c != 0 ? c : x.CompareTo(y);
            }));
            var half = count / 2;
            var left = Build(start, half, centres);
            var right = Build(start + half, count - half, centres);
            _nodes[node] = (lo, hi, left, right, start, 0);
            return node;
        }

        // Is the cover's box wholly behind the plane through `point` with this normal, by more
        // than `slack` (rays within the cone only go to the plane's front).
        public bool Behind(Vector3 point, Vector3 normal, float slack)
        {
            var (lo, hi, _, _, _, _) = _nodes[0];
            var far = new Vector3(normal.X >= 0 ? hi.X : lo.X, normal.Y >= 0 ? hi.Y : lo.Y, normal.Z >= 0 ? hi.Z : lo.Z);
            return Vector3.Dot(far - point, normal) < -slack;
        }

        // direction: unit length; a hit farther than `reach` along it is none.
        public bool AnyHit(Vector3 origin, Vector3 direction, float reach)
        {
            var inverse = new Vector3(
                MathF.Abs(direction.X) > 1e-12f ? 1f / direction.X : float.MaxValue,
                MathF.Abs(direction.Y) > 1e-12f ? 1f / direction.Y : float.MaxValue,
                MathF.Abs(direction.Z) > 1e-12f ? 1f / direction.Z : float.MaxValue);
            Span<int> stack = stackalloc int[64];
            var top = 0;
            stack[top++] = 0;
            while (top > 0)
            {
                var (lo, hi, left, right, start, count) = _nodes[stack[--top]];
                if (!BoxHit(lo, hi, origin, inverse)) continue;
                if (left >= 0)
                {
                    stack[top++] = left;
                    stack[top++] = right;
                    continue;
                }
                for (var i = start; i < start + count; i++)
                    if (Hit(_order[i], origin, direction, reach)) return true;
            }
            return false;
        }

        private static bool BoxHit(Vector3 lo, Vector3 hi, Vector3 origin, Vector3 inverse)
        {
            float t0 = 0, t1 = float.MaxValue;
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

        // Moller-Trumbore, either side, anywhere ahead of the origin.
        private bool Hit(int tri, Vector3 origin, Vector3 direction, float reach)
        {
            Vector3 e1 = _e1[tri], e2 = _e2[tri];
            var p = Vector3.Cross(direction, e2);
            var det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-14f) return false;
            var inv = 1f / det;
            var s = origin - _a[tri];
            var u = Vector3.Dot(s, p) * inv;
            if (u < 0 || u > 1) return false;
            var q = Vector3.Cross(s, e1);
            var v = Vector3.Dot(direction, q) * inv;
            if (v < 0 || u + v > 1) return false;
            var t = Vector3.Dot(e2, q) * inv;
            return t > 0 && t <= reach;
        }
    }
}
