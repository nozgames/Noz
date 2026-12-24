//
//  The geometry clean-up, on a mesh of polygons in .mesh space (metres, Y up, the front toward +Z). A GLB's mesh is triangles; an
//  FBX's keeps its polygons (quads, n-gons), and every step here takes a face of any size:
//
//    - weld: vertices closer than 1e-5 m merge (a generated mesh splits its vertices along the
//      texture's UV seams; each corner keeps its own UV, so the texture seams stay); faces the weld
//      collapses go (a polygon that only loses corners stays, smaller: a quad with two corners on
//      one vertex is a triangle), as does one of a pair it puts on the same vertices; where it
//      joins faces wound opposite ways, those connected parts are made consistent, pointing out;
//    - placement by kind: a prop scaled to its height, centred on X/Z, base at y = 0; a weapon
//      scaled to its length along Y, origin at the grip;
//    - smooth by angle: every face smooth, edges sharper than 30 degrees (and non-manifold or
//      opposite-wound edges) sharp (smooth shading, sharp from angle).
//

using System.Numerics;

namespace MeshConvert;

public sealed class PolyMesh
{
    public List<Vector3> Positions = [];
    public List<int> Corners = [];          // the faces' vertex indices, one face after another
    public List<Vector2> CornerUvs = [];    // one per corner (glTF v: 0 at the image's top)
    public List<int> FaceStart = [];        // per face its first corner; empty: every face is a triangle (3 corners a face)
    public List<int> FaceMaterial = [];     // per face, -1 none
    public List<int> Source = [];           // per vertex: the source model's vertex it came from (weights)
    public bool Triangles => FaceStart.Count == 0;
    public int FaceCount => FaceStart.Count > 0 ? FaceStart.Count : Corners.Count / 3;

    // A face's first corner and how many it has; its k-th vertex.
    public int Start(int face) => FaceStart.Count > 0 ? FaceStart[face] : face * 3;
    public int Size(int face) => FaceStart.Count == 0 ? 3 : (face + 1 < FaceStart.Count ? FaceStart[face + 1] : Corners.Count) - FaceStart[face];
    public int V(int face, int k) => Corners[Start(face) + k];

    // A polygon of any size (a mesh of polygons: FaceStart says where each starts).
    public void AddFace(ReadOnlySpan<int> vertices, ReadOnlySpan<Vector2> uvs, int material)
    {
        if (FaceStart.Count == 0 && Corners.Count > 0) throw new InvalidOperationException("a mesh of triangles takes no polygon");
        FaceStart.Add(Corners.Count);
        for (var k = 0; k < vertices.Length; k++)
        {
            Corners.Add(vertices[k]);
            CornerUvs.Add(uvs[k]);
        }
        FaceMaterial.Add(material);
    }

    // Twice the face's vector area: a triangle's cross product, a polygon's fan of them from its
    // first corner (Newell's normal, which a face that isn't flat or convex has too).
    public Vector3 FaceNormalRaw(int f)
    {
        var s = Start(f);
        var n = Size(f);
        var a = Positions[Corners[s]];
        if (n == 3) return Vector3.Cross(Positions[Corners[s + 1]] - a, Positions[Corners[s + 2]] - a);
        var sum = Vector3.Zero;
        for (var k = 1; k + 1 < n; k++)
            sum += Vector3.Cross(Positions[Corners[s + k]] - a, Positions[Corners[s + k + 1]] - a);
        return sum;
    }

    public double FaceArea(int f) => FaceNormalRaw(f).Length() * 0.5;

    // The mean of the face's corners.
    public Vector3 FaceCentre(int f)
    {
        var s = Start(f);
        var n = Size(f);
        var sum = Positions[Corners[s]];
        for (var k = 1; k < n; k++) sum += Positions[Corners[s + k]];
        return sum / n;
    }

    // How many faces have 3, 4 and more corners.
    public (int Triangles, int Quads, int Ngons) FaceSizes()
    {
        int tris = 0, quads = 0, ngons = 0;
        for (var f = 0; f < FaceCount; f++)
        {
            var n = Size(f);
            if (n == 3) tris++;
            else if (n == 4) quads++;
            else ngons++;
        }
        return (tris, quads, ngons);
    }

    // The same surface as triangles only (each polygon cut as the editor's importer cuts it,
    // Geometry.Triangulate), with the face each triangle came from: for what draws or casts rays.
    public (PolyMesh Mesh, int[] FaceOf) Triangulated()
    {
        var result = new PolyMesh { Positions = Positions, Source = Source };
        var faceOf = new List<int>();
        var cut = new List<(int, int, int)>();
        var points = new List<Vector3>();
        for (var f = 0; f < FaceCount; f++)
        {
            var s = Start(f);
            var n = Size(f);
            cut.Clear();
            if (n == 3) cut.Add((0, 1, 2));
            else
            {
                points.Clear();
                for (var k = 0; k < n; k++) points.Add(Positions[Corners[s + k]]);
                Geometry.Triangulate(points, FaceNormal(f), cut);
            }
            foreach (var (a, b, c) in cut)
            {
                result.Corners.AddRange([Corners[s + a], Corners[s + b], Corners[s + c]]);
                result.CornerUvs.AddRange([CornerUvs[s + a], CornerUvs[s + b], CornerUvs[s + c]]);
                result.FaceMaterial.Add(FaceMaterial[f]);
                faceOf.Add(f);
            }
        }
        return (result, [.. faceOf]);
    }

    public Vector3 FaceNormal(int f)
    {
        var n = FaceNormalRaw(f);
        var l = n.Length();
        return l > 0 ? n / l : Vector3.Zero;
    }

    public (Vector3 Lo, Vector3 Hi) Bounds()
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var p in Positions)
        {
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
        }
        return (lo, hi);
    }

    public static PolyMesh FromGlb(GlbModel model)
    {
        var mesh = new PolyMesh();
        // Only the vertices a triangle uses, in their order (Blender's glTF import).
        var remap = new int[model.Positions.Count];
        Array.Fill(remap, -1);
        foreach (var v in model.Triangles.Distinct().Order())
        {
            remap[v] = mesh.Positions.Count;
            mesh.Positions.Add(model.Positions[v]);
            mesh.Source.Add(v);
        }
        for (var t = 0; t < model.TriangleCount; t++)
        {
            for (var k = 0; k < 3; k++)
            {
                var v = model.Triangles[t * 3 + k];
                mesh.Corners.Add(remap[v]);
                mesh.CornerUvs.Add(model.Uvs[v]);
            }
            mesh.FaceMaterial.Add(model.TriangleMaterial[t]);
        }
        return mesh;
    }
}

// Reduced: polygons the weld left with fewer corners (still faces).
public sealed record WeldResult(int Vertices, int After, int Merged, int Faces, int FacesAfter, int Collapsed, int Duplicates, int Flipped, int Reduced = 0);

public static class Geometry
{
    public const double WeldDistance = 1e-5;
    public const double SmoothAngle = 30.0;

    // ---- weld ----

    public static WeldResult Weld(PolyMesh mesh, double distance = WeldDistance)
    {
        var n = mesh.Positions.Count;
        var target = new int[n];
        var cell = distance > 0 ? distance : 1e-9;
        var grid = new Dictionary<(long, long, long), List<int>>();
        (long, long, long) Key(Vector3 p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell), (long)Math.Floor(p.Z / cell));
        var merged = 0;
        var d2 = distance * distance;
        for (var i = 0; i < n; i++)
        {
            var p = mesh.Positions[i];
            var (kx, ky, kz) = Key(p);
            var found = -1;
            for (var dx = -1; dx <= 1 && found < 0; dx++)
                for (var dy = -1; dy <= 1 && found < 0; dy++)
                    for (var dz = -1; dz <= 1 && found < 0; dz++)
                        if (grid.TryGetValue((kx + dx, ky + dy, kz + dz), out var list))
                            foreach (var j in list)
                                if (Vector3.DistanceSquared(mesh.Positions[j], p) <= d2) { found = j; break; }
            if (found >= 0)
            {
                target[i] = found;
                merged++;
                continue;
            }
            target[i] = i;
            if (!grid.TryGetValue((kx, ky, kz), out var own)) grid[(kx, ky, kz)] = own = [];
            own.Add(i);
        }

        // Faces on the welded vertices: collapsed ones and the second of an identical pair go.
        var faces = mesh.FaceCount;
        var polygons = !mesh.Triangles;
        var corners = new List<int>(mesh.Corners.Count);
        var uvs = new List<Vector2>(mesh.CornerUvs.Count);
        var starts = new List<int>(polygons ? faces : 0);
        var materials = new List<int>(faces);
        var seen = new HashSet<(int, int, int)>();
        var seenPolygons = new HashSet<string>();
        int collapsed = 0, duplicates = 0, reduced = 0;
        var loop = new List<(int V, Vector2 Uv)>();
        var loops = new List<List<(int V, Vector2 Uv)>>();
        for (var f = 0; f < faces; f++)
        {
            var first = mesh.Start(f);
            var size = mesh.Size(f);
            if (size == 3)
            {
                int a = target[mesh.Corners[first]], b = target[mesh.Corners[first + 1]], c = target[mesh.Corners[first + 2]];
                if (a == b || b == c || a == c) { collapsed++; continue; }
                Span<int> s = [a, b, c];
                s.Sort();
                if (!seen.Add((s[0], s[1], s[2]))) { duplicates++; continue; }
                if (polygons) starts.Add(corners.Count);
                corners.Add(a); corners.Add(b); corners.Add(c);
                for (var k = 0; k < 3; k++) uvs.Add(mesh.CornerUvs[first + k]);
                materials.Add(mesh.FaceMaterial[f]);
                continue;
            }

            // A polygon: corners the weld put on one vertex are one corner (a quad may come out a
            // triangle); where it then touches itself at a vertex it is cut there, and each loop
            // that still has 3 corners is a face.
            loop.Clear();
            for (var k = 0; k < size; k++)
            {
                var v = target[mesh.Corners[first + k]];
                if (loop.Count > 0 && loop[^1].V == v) continue;
                loop.Add((v, mesh.CornerUvs[first + k]));
            }
            if (loop.Count > 1 && loop[0].V == loop[^1].V) loop.RemoveAt(loop.Count - 1);
            loops.Clear();
            Unpinch(loop, loops);
            var kept = 0;
            var smaller = loops.Count != 1 || loops[0].Count != size;
            foreach (var made in loops)
            {
                if (made.Count == 3)
                {
                    Span<int> s = [made[0].V, made[1].V, made[2].V];
                    s.Sort();
                    if (!seen.Add((s[0], s[1], s[2]))) { duplicates++; continue; }
                }
                else if (!seenPolygons.Add(string.Join(',', made.Select(c => c.V).Order()))) { duplicates++; continue; }
                starts.Add(corners.Count);
                foreach (var (v, uv) in made)
                {
                    corners.Add(v);
                    uvs.Add(uv);
                }
                materials.Add(mesh.FaceMaterial[f]);
                kept++;
            }
            if (loops.Count == 0) collapsed++;
            else if (smaller && kept > 0) reduced++;
        }

        // Compact: the kept vertices in their order.
        var used = new bool[n];
        foreach (var v in corners) used[v] = true;
        var remap = new int[n];
        var positions = new List<Vector3>();
        var sources = new List<int>();
        for (var i = 0; i < n; i++)
        {
            remap[i] = -1;
            if (!used[i]) continue;
            remap[i] = positions.Count;
            positions.Add(mesh.Positions[i]);
            if (mesh.Source.Count == n) sources.Add(mesh.Source[i]);
        }
        mesh.Source = sources;
        for (var i = 0; i < corners.Count; i++) corners[i] = remap[corners[i]];
        mesh.Positions = positions;
        mesh.Corners = corners;
        mesh.CornerUvs = uvs;
        mesh.FaceStart = starts;
        mesh.FaceMaterial = materials;
        var flipped = merged > 0 ? FixWinding(mesh) : 0;
        return new WeldResult(n, positions.Count, merged, faces, mesh.FaceCount, collapsed, duplicates, flipped, reduced);
    }

    // A loop of corners with no two neighbours on one vertex, cut wherever it comes back to a
    // vertex it already has: the loops of 3 or more corners that leaves, each vertex once.
    private static void Unpinch(List<(int V, Vector2 Uv)> loop, List<List<(int V, Vector2 Uv)>> into)
    {
        for (var i = 0; i < loop.Count; i++)
            for (var j = i + 1; j < loop.Count; j++)
            {
                if (loop[i].V != loop[j].V) continue;
                var inner = loop.GetRange(i, j - i);
                var outer = loop.GetRange(0, i);
                outer.AddRange(loop.GetRange(j, loop.Count - j));
                Unpinch(inner, into);
                Unpinch(outer, into);
                return;
            }
        if (loop.Count >= 3) into.Add([.. loop]);
    }

    // Directed edge -> faces, for winding checks.
    private static Dictionary<(int, int), List<int>> EdgeFaces(PolyMesh mesh)
    {
        var map = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % n);
                var key = a < b ? (a, b) : (b, a);
                if (!map.TryGetValue(key, out var list)) map[key] = list = [];
                list.Add(f);
            }
        }
        return map;
    }

    private static bool Walks(PolyMesh mesh, int f, int a, int b)
    {
        var n = mesh.Size(f);
        for (var k = 0; k < n; k++)
            if (mesh.V(f, k) == a && mesh.V(f, (k + 1) % n) == b) return true;
        return false;
    }

    // The connected parts holding an edge two faces walk the same way are
    // made consistent across manifold edges, each island pointing out (its face farthest from the
    // island's centre faces away from it). Returns the faces turned.
    public static int FixWinding(PolyMesh mesh)
    {
        var edges = EdgeFaces(mesh);
        var bad = new List<int>();
        foreach (var (key, list) in edges)
            if (list.Count == 2 && Walks(mesh, list[0], key.Item1, key.Item2) == Walks(mesh, list[1], key.Item1, key.Item2))
                bad.Add(list[0]);
        if (bad.Count == 0) return 0;

        var faceEdges = new List<(int, int)>[mesh.FaceCount];
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            faceEdges[f] = [];
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % n);
                faceEdges[f].Add(a < b ? (a, b) : (b, a));
            }
        }
        // The region: every face connected to a bad edge.
        var region = new HashSet<int>();
        var stack = new Stack<int>(bad);
        while (stack.Count > 0)
        {
            var f = stack.Pop();
            if (!region.Add(f)) continue;
            foreach (var e in faceEdges[f])
                foreach (var g in edges[e])
                    if (!region.Contains(g)) stack.Push(g);
        }
        var before = region.ToDictionary(f => f, mesh.FaceNormal);
        // Islands through manifold edges, each flood-filled consistent from its outermost face.
        var done = new HashSet<int>();
        foreach (var seed in region.Order())
        {
            if (done.Contains(seed)) continue;
            var island = new List<int>();
            var inIsland = new HashSet<int>();
            var s = new Stack<int>();
            s.Push(seed);
            done.Add(seed);
            while (s.Count > 0)
            {
                var f = s.Pop();
                island.Add(f);
                inIsland.Add(f);
                foreach (var e in faceEdges[f])
                {
                    var list = edges[e];
                    if (list.Count != 2) continue;
                    foreach (var g in list)
                        if (region.Contains(g) && done.Add(g)) s.Push(g);
                }
            }
            var centre = Vector3.Zero;
            foreach (var f in island) centre += FaceCentre(mesh, f);
            centre /= island.Count;
            var start = island.MaxBy(f => Vector3.DistanceSquared(FaceCentre(mesh, f), centre));
            if (Vector3.Dot(mesh.FaceNormal(start), FaceCentre(mesh, start) - centre) < 0) Flip(mesh, start);
            var fixedFaces = new HashSet<int> { start };
            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var f = queue.Dequeue();
                foreach (var e in faceEdges[f])
                {
                    var list = edges[e];
                    if (list.Count != 2) continue;
                    var g = list[0] == f ? list[1] : list[0];
                    if (!inIsland.Contains(g) || !fixedFaces.Add(g)) continue;
                    if (Walks(mesh, f, e.Item1, e.Item2) == Walks(mesh, g, e.Item1, e.Item2)) Flip(mesh, g);
                    queue.Enqueue(g);
                }
            }
        }
        return region.Count(f => Vector3.Dot(before[f], mesh.FaceNormal(f)) < 0);
    }

    private static Vector3 FaceCentre(PolyMesh mesh, int f) => mesh.FaceCentre(f);

    // The face wound the other way: its first corner kept, the rest in reverse.
    private static void Flip(PolyMesh mesh, int f)
    {
        var s = mesh.Start(f);
        for (int i = s + 1, j = s + mesh.Size(f) - 1; i < j; i++, j--)
        {
            (mesh.Corners[i], mesh.Corners[j]) = (mesh.Corners[j], mesh.Corners[i]);
            (mesh.CornerUvs[i], mesh.CornerUvs[j]) = (mesh.CornerUvs[j], mesh.CornerUvs[i]);
        }
    }

    // ---- placement ----

    // A prop: scaled to height (when > 0), centred on X and Z, its base at y = 0. Returns the scale.
    public static double PlaceProp(PolyMesh mesh, double height)
    {
        var (lo, hi) = mesh.Bounds();
        var scale = height > 0 ? height / (hi.Y - lo.Y) : 1.0;
        var centre = new Vector3((lo.X + hi.X) * 0.5f, lo.Y, (lo.Z + hi.Z) * 0.5f);
        for (var i = 0; i < mesh.Positions.Count; i++)
            mesh.Positions[i] = (mesh.Positions[i] - centre) * (float)scale;
        return scale;
    }

    // A weapon, placed by its longest axis (a generator lays a gun along X, whatever way the
    // concept was drawn), turned the way the game's weapons are and scaled so that axis is
    // `length` long; the origin at the grip: the centre of the cross-section `grip` of the length
    // from the butt, measured in a thin slab there.
    //
    //   gun    the barrel along -Z (the muzzle at -Z, the butt at
    //          +Z), up +Y. The muzzle is the end with the smaller cross-section (a barrel against
    //          a stock); up stays +Y when the long axis is level, else it is the wider of the
    //          other two axes.
    //   melee  the handle along +Y, the head up (the end with the larger
    //          cross-section), the blade's edge plane along Z, thin along X.
    public static double PlaceWeapon(PolyMesh mesh, double length, double grip, string orient = "gun") =>
        PlaceWeapon(mesh, length, grip, orient, out _);

    public static double PlaceWeapon(PolyMesh mesh, double length, double grip, string orient, out string how)
    {
        if (orient is not ("gun" or "melee")) throw new ArgumentException($"--orient {orient}: gun or melee");
        var (lo, hi) = mesh.Bounds();
        var size = hi - lo;
        var extent = new[] { size.X, size.Y, size.Z };
        var axis = extent[1] >= extent[0] && extent[1] >= extent[2] ? 1 : extent[0] >= extent[2] ? 0 : 2;
        var along = extent[axis];
        if (!(along > 0)) throw new InvalidDataException("the weapon has no extent");

        // Which end is which: the cross-section of a slab at each end (8 % of the length).
        int o1 = (axis + 1) % 3, o2 = (axis + 2) % 3;
        double Section(bool top)
        {
            var edge = top ? Comp(hi, axis) : Comp(lo, axis);
            var slab = mesh.Positions.Where(p => Math.Abs(Comp(p, axis) - edge) <= 0.08 * along).ToList();
            if (slab.Count == 0) return 0;
            return (slab.Max(p => Comp(p, o1)) - slab.Min(p => Comp(p, o1))) * (double)(slab.Max(p => Comp(p, o2)) - slab.Min(p => Comp(p, o2)));
        }
        double low = Section(false), high = Section(true);
        // gun: the muzzle is the thin end; melee: the head is the thick end. Ends within 10 % of
        // each other keep the generator's way: the muzzle toward -X / -Z (a left-side concept), the head up.
        var tie = Math.Abs(high - low) <= 0.1 * Math.Max(high, low);
        var pointHigh = orient == "gun" ? (tie ? axis == 1 : high < low) : (tie || high > low);
        var point = Unit(axis) * (pointHigh ? 1f : -1f);    // butt -> muzzle (gun), handle -> head (melee)

        // The second axis: up for a gun (+Y when the long axis is level), the edge plane for melee.
        int second;
        if (orient == "gun" && axis != 1) second = 1;
        else second = extent[o1] >= extent[o2] ? o1 : o2;
        var up = Unit(second);
        var side = Vector3.Cross(up, point);
        // Source basis (point, up, side) onto the target's: gun (-Z, +Y, -X), melee (+Y, -Z, -X);
        // both right-handed, so the winding stays.
        Vector3 Turn(Vector3 p) => orient == "gun"
            ? new Vector3(-Vector3.Dot(side, p), Vector3.Dot(up, p), -Vector3.Dot(point, p))
            : new Vector3(-Vector3.Dot(side, p), Vector3.Dot(point, p), -Vector3.Dot(up, p));
        for (var i = 0; i < mesh.Positions.Count; i++) mesh.Positions[i] = Turn(mesh.Positions[i]);

        // Length and grip along the target's long axis (gun: Z, the butt at +Z; melee: Y, the butt at -Y).
        (lo, hi) = mesh.Bounds();
        var longAxis = orient == "gun" ? 2 : 1;
        var butt = orient == "gun" ? Comp(hi, 2) : Comp(lo, 1);
        var toPoint = orient == "gun" ? -1f : 1f;
        var scale = length / along;
        var gripAt = butt + toPoint * (float)(grip * along);
        // The cross-section there: vertices within a thin slab and where face edges cross the plane.
        var slabHalf = 0.04 * along;
        var gripSlab = mesh.Positions.Where(p => Math.Abs(Comp(p, longAxis) - gripAt) <= slabHalf).ToList();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                Vector3 a = mesh.Positions[mesh.V(f, k)], b = mesh.Positions[mesh.V(f, (k + 1) % n)];
                float da = Comp(a, longAxis) - gripAt, db = Comp(b, longAxis) - gripAt;
                if (da * db < 0) gripSlab.Add(a + (b - a) * (da / (da - db)));
            }
        }
        if (gripSlab.Count == 0) throw new InvalidDataException($"nothing at the grip ({grip} of the length)");
        var centre = new Vector3((gripSlab.Min(p => p.X) + gripSlab.Max(p => p.X)) * 0.5f, (gripSlab.Min(p => p.Y) + gripSlab.Max(p => p.Y)) * 0.5f,
            (gripSlab.Min(p => p.Z) + gripSlab.Max(p => p.Z)) * 0.5f);
        if (longAxis == 2) centre.Z = gripAt; else centre.Y = gripAt;
        for (var i = 0; i < mesh.Positions.Count; i++)
            mesh.Positions[i] = (mesh.Positions[i] - centre) * (float)scale;
        string[] names = ["X", "Y", "Z"];
        how = $"{orient}: long axis {names[axis]} ({along:0.000} m) -> {(orient == "gun" ? "-Z muzzle" : "+Y head")} at the source's " +
              $"{(pointHigh ? "+" : "-")}{names[axis]} (end sections {low:0.0000} / {high:0.0000} m2), {names[second]} -> {(orient == "gun" ? "+Y" : "Z")}";
        return scale;
    }

    private static float Comp(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static Vector3 Unit(int axis) => axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };

    // ---- shading ----

    // Undirected edges in the order the faces first use them, with their faces.
    public static List<(int A, int B, List<int> Faces)> Edges(PolyMesh mesh)
    {
        var index = new Dictionary<(int, int), int>();
        var list = new List<(int, int, List<int>)>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % n);
                var key = a < b ? (a, b) : (b, a);
                if (!index.TryGetValue(key, out var e))
                {
                    index[key] = e = list.Count;
                    list.Add((key.Item1, key.Item2, []));
                }
                list[e].Item3.Add(f);
            }
        }
        return list;
    }

    // Blender's set_sharp_from_angle on an all-smooth mesh: an edge is sharp when more than two
    // faces share it, when its two faces walk it the same way, or when their normals are more than
    // `angle` degrees apart.
    public static List<(int A, int B)> SharpEdges(PolyMesh mesh, List<(int A, int B, List<int> Faces)> edges, double angle = SmoothAngle)
    {
        var cos = Math.Cos(angle * Math.PI / 180.0);
        var sharp = new List<(int, int)>();
        foreach (var (a, b, faces) in edges)
        {
            if (faces.Count < 2) continue;
            var isSharp = faces.Count > 2 ||
                          Walks(mesh, faces[0], a, b) == Walks(mesh, faces[1], a, b) ||
                          Vector3.Dot(mesh.FaceNormal(faces[0]), mesh.FaceNormal(faces[1])) < cos;
            if (isSharp) sharp.Add((a, b));
        }
        return sharp;
    }

    // Per vertex: the corner-angle-weighted mean of its faces' normals (Blender's vertex normals).
    public static Vector3[] VertexNormals(PolyMesh mesh)
    {
        var normals = new Vector3[mesh.Positions.Count];
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var n = mesh.FaceNormal(f);
            var size = mesh.Size(f);
            for (var k = 0; k < size; k++)
            {
                var p = mesh.Positions[mesh.V(f, k)];
                var e1 = mesh.Positions[mesh.V(f, (k + 1) % size)] - p;
                var e2 = mesh.Positions[mesh.V(f, (k + size - 1) % size)] - p;
                var l = e1.Length() * e2.Length();
                var angle = l > 0 ? MathF.Acos(Math.Clamp(Vector3.Dot(e1, e2) / l, -1f, 1f)) : 0f;
                normals[mesh.V(f, k)] += n * angle;
            }
        }
        for (var i = 0; i < normals.Length; i++)
        {
            var l = normals[i].Length();
            normals[i] = l > 0 ? normals[i] / l : Vector3.UnitY;
        }
        return normals;
    }

    // ---- polygons ----

    // A polygon's triangles, as corner numbers, the way the editor's importer cuts it
    // (MeshImporter.Triangulate, copied so a render or a ray hits what the game will draw):
    // ears clipped in the face's plane, which for a convex polygon is the fan from its first
    // corner; one that crosses itself in the plane is a fan too, so nothing is lost.
    public static void Triangulate(IReadOnlyList<Vector3> corners, Vector3 normal, List<(int, int, int)> into)
    {
        var n = corners.Count;
        if (n == 3)
        {
            into.Add((0, 1, 2));
            return;
        }
        var helper = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(helper, normal));
        var w = Vector3.Cross(normal, u);
        var points = new Vector2[n];
        for (var i = 0; i < n; i++) points[i] = new Vector2(Vector3.Dot(corners[i], u), Vector3.Dot(corners[i], w));
        var remaining = new int[n];
        for (var i = 0; i < n; i++) remaining[i] = i;
        var left = n;
        var guard = 0;
        while (left > 3 && guard++ < n * n)
        {
            var clipped = false;
            for (var j = 1; j < left; j++)
            {
                var a = remaining[j - 1];
                var b = remaining[j];
                var c = remaining[(j + 1) % left];
                if (Cross2(points[a], points[b], points[c]) <= 0) continue;
                var inside = false;
                for (var o = 0; o < left; o++)
                {
                    var other = remaining[o];
                    if (other == a || other == b || other == c) continue;
                    if (Cross2(points[a], points[b], points[other]) >= 0 && Cross2(points[b], points[c], points[other]) >= 0 &&
                        Cross2(points[c], points[a], points[other]) >= 0) { inside = true; break; }
                }
                if (inside) continue;
                into.Add((a, b, c));
                Array.Copy(remaining, j + 1, remaining, j, left - j - 1);
                left--;
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (left > 3)
        {
            for (var j = 1; j + 1 < left; j++) into.Add((remaining[0], remaining[j], remaining[j + 1]));
        }
        else into.Add((remaining[0], remaining[1], remaining[2]));
    }

    private static float Cross2(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    // A polygon's normal by Newell's method, summed as the editor's importer sums it
    // (MeshNormals.Newell), so OffPlane decides on the same numbers as the importer's check.
    // Its length is twice the polygon's area.
    public static Vector3 Newell(IReadOnlyList<Vector3> corners)
    {
        var normal = Vector3.Zero;
        for (var i = 0; i < corners.Count; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Count];
            normal.X += (a.Y - b.Y) * (a.Z + b.Z);
            normal.Y += (a.Z - b.Z) * (a.X + b.X);
            normal.Z += (a.X - b.X) * (a.Y + b.Y);
        }
        return normal;
    }

    // The editor importer's own check (MeshImporter.CheckPlanar), copied: a polygon with a
    // corner farther off the plane through its centre (along its Newell normal, normalised) than a
    // tenth of its size (its bounding box's diagonal) and 0.1 mm is imported with a "face is not
    // planar" warning. The tool references nothing of the editor, so the two are held together by
    // a test (PlanarTests: the same faces through both, at the threshold too).
    public const float NonPlanarTolerance = 0.1f;

    // The importer's verdict on a face of these corners as written (a face without area is not
    // checked there: it is skipped).
    public static bool OffPlane(IReadOnlyList<Vector3> corners)
    {
        if (corners.Count <= 3) return false;
        var normal = Newell(corners);
        return normal.LengthSquared() >= 1e-20f && OffPlane(corners, Vector3.Normalize(normal));
    }

    // A polygon the importer would report, as the faces to write in its place: cut along a
    // diagonal, and each piece again while it would still be reported. No vertex is added or
    // moved. The diagonal is the one that leaves the flattest pieces (a polygon folded along a
    // line is cut along that line, into its two flat halves), and among those the one the polygon
    // folds least along (the two pieces' normals nearest each other). So a quad, whose pieces are
    // triangles either way, comes out as two triangles on the flatter of its two diagonals; where
    // both fold alike it is the first corner's, the fan the importer draws. A diagonal counts
    // only when both pieces keep the polygon's facing and it crosses none of its edges (seen
    // along the normal), so a concave polygon is cut inside itself; one with no such diagonal (it
    // crosses itself) comes out as the importer's own triangles. A polygon the importer accepts
    // comes back as it is.
    // `face`: the polygon's vertex indices; `corners`: their positions, in the same order.
    public static void CutPlanar(IReadOnlyList<Vector3> corners, IReadOnlyList<int> face, List<int[]> into)
    {
        var n = face.Count;
        if (!OffPlane(corners))
        {
            into.Add([.. face]);
            return;
        }
        var normal = Vector3.Normalize(Newell(corners));
        var helper = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(helper, normal));
        var w = Vector3.Cross(normal, u);
        var flat = new Vector2[n];
        for (var i = 0; i < n; i++) flat[i] = new Vector2(Vector3.Dot(corners[i], u), Vector3.Dot(corners[i], w));

        int bestI = -1, bestJ = -1;
        float bestBend = float.MaxValue, bestFold = float.MinValue;
        var first = new List<Vector3>();
        var second = new List<Vector3>();
        for (var i = 0; i + 2 < n; i++)
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;         // an edge, not a diagonal
                first.Clear();
                second.Clear();
                for (var k = i; k <= j; k++) first.Add(corners[k]);
                for (var k = 0; k <= i; k++) second.Add(corners[k]);
                for (var k = j; k < n; k++) second.Add(corners[k]);
                Vector3 a = Newell(first), b = Newell(second);
                if (a.LengthSquared() < 1e-20f || b.LengthSquared() < 1e-20f) continue;
                if (Vector3.Dot(a, normal) <= 0 || Vector3.Dot(b, normal) <= 0) continue;
                var crosses = false;
                for (var k = 0; k < n && !crosses; k++)
                {
                    var l = (k + 1) % n;
                    if (k == i || k == j || l == i || l == j) continue;
                    crosses = Cross2(flat[i], flat[j], flat[k]) * Cross2(flat[i], flat[j], flat[l]) < 0 &&
                              Cross2(flat[k], flat[l], flat[i]) * Cross2(flat[k], flat[l], flat[j]) < 0;
                }
                if (crosses) continue;
                var bend = MathF.Max(Bend(first, a), Bend(second, b));
                var fold = Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b));
                if (bend < bestBend - 1e-6f || (bend <= bestBend + 1e-6f && fold > bestFold + 1e-6f))
                    (bestBend, bestFold, bestI, bestJ) = (bend, fold, i, j);
            }
        if (bestI < 0)
        {
            var cut = new List<(int, int, int)>();
            Triangulate(corners, normal, cut);
            foreach (var (a, b, c) in cut) into.Add([face[a], face[b], face[c]]);
            return;
        }
        // The piece that keeps the first corner first, so a quad cut from it reads `a b c`, `a c d`.
        var outerCorners = new List<Vector3>();
        var outerFace = new List<int>();
        for (var k = 0; k <= bestI; k++) { outerCorners.Add(corners[k]); outerFace.Add(face[k]); }
        for (var k = bestJ; k < n; k++) { outerCorners.Add(corners[k]); outerFace.Add(face[k]); }
        var innerCorners = new List<Vector3>();
        var innerFace = new List<int>();
        for (var k = bestI; k <= bestJ; k++) { innerCorners.Add(corners[k]); innerFace.Add(face[k]); }
        if (bestI == 0)
        {
            CutPlanar(innerCorners, innerFace, into);
            CutPlanar(outerCorners, outerFace, into);
        }
        else
        {
            CutPlanar(outerCorners, outerFace, into);
            CutPlanar(innerCorners, innerFace, into);
        }
    }

    // How far a piece is from flat: its worst corner off its plane over its size (OffPlane's two
    // numbers); a triangle is flat.
    private static float Bend(List<Vector3> corners, Vector3 newell)
    {
        if (corners.Count <= 3) return 0;
        var normal = Vector3.Normalize(newell);
        var centre = Vector3.Zero;
        var min = corners[0];
        var max = min;
        foreach (var c in corners)
        {
            centre += c;
            min = Vector3.Min(min, c);
            max = Vector3.Max(max, c);
        }
        centre /= corners.Count;
        var size = (max - min).Length();
        var worst = 0f;
        foreach (var c in corners) worst = MathF.Max(worst, MathF.Abs(Vector3.Dot(c - centre, normal)));
        return size > 0 ? worst / size : 0;
    }

    public static bool OffPlane(IReadOnlyList<Vector3> corners, Vector3 normal)
    {
        var n = corners.Count;
        if (n <= 3) return false;
        var centre = Vector3.Zero;
        var min = corners[0];
        var max = min;
        foreach (var c in corners)
        {
            centre += c;
            min = Vector3.Min(min, c);
            max = Vector3.Max(max, c);
        }
        centre /= n;
        var size = (max - min).Length();
        var worst = 0f;
        foreach (var c in corners) worst = MathF.Max(worst, MathF.Abs(Vector3.Dot(c - centre, normal)));
        return worst > size * NonPlanarTolerance && worst > 1e-4f;
    }
}
