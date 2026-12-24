//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The polygon mesh's normals, one place for the export (MeshImporter) and the editor's
//  live surface (MeshEditSurface), so the two can never disagree:
//
//    Newell        a polygon's normal (Newell's method: any polygon, convex or not, slightly
//                  non-planar too); its length is twice the polygon's area.
//    CornerAngle   the angle at a corner between its two edges (the smooth normal's weight).
//    EdgeFaces     which usable faces share each edge (the fan walks it).
//    CollectFan    Blender's smooth fan: the faces around a corner's vertex reachable from its
//                  face through smooth faces and edges that are neither sharp (marked, or by
//                  angle) nor shared by other than exactly two faces, in face order.
//    MinDot        a smooth angle as the least dot product of two face normals an edge between
//                  them stays smooth at (Blender's Smooth by Angle: an edge whose faces' normals
//                  are more than the angle apart is sharp, as if marked). Each face has its own
//                  (its file's angle, none for a face written smooth=#true unless the file sets
//                  one: MeshFile.FaceShading; a kit's body and items may differ); an edge
//                  between two faces of different angles is sharp (where a smooth=#true face
//                  meets one with no flag: such faces were flat, and the edge hard, before
//                  2026-12-20, so a smooth=#true face shades exactly as it did).
//    Fans          every smooth fan of a mesh at once (MeshFans): what CollectFan gives each
//                  smooth corner, found once per fan instead of once per corner.
//    FanNormal     the fan's corner-angle-weighted face normals, summed in face order and
//                  normalised (the face's own normal when they cancel). A fan of one face is that
//                  face's normal, bit for bit (not its weighted normal normalised, a last bit
//                  off): a face smooth by default but sharp all round (a box's, by angle) shades
//                  and keys (a level's bake) exactly as a flat one.
//
//  ForceFlat     the project's switch (editor.cfg `[mesh] flat_normals = true`, a style test):
//                every face shaded flat, whatever its mesh says (smooth flags, smooth angles,
//                sharp edges all ignored: MeshFile.FaceShading gives every face smooth=#false,
//                so every corner takes its face's normal, bit for bit). Read by everything that
//                takes its faces from FaceShading (the import, the editor's surface, the level
//                bake's input). A mesh that says `shading own` keeps its marks
//                (MeshFile.OwnShading). Off, nothing changes.
//
//  Islands       a mesh with `island_normals <strength>` (MeshFile.IslandNormals): every corner's normal
//                turned towards its island's, the area-weighted average of the faces joined through edges
//                that aren't sharp (MeshIslands, in .Kernel: MeshConvert reads it too). No strength: not called.
//
//  Fans: a smooth corner's fan is its connected component among the smooth corners at its
//  vertex, two corners joined when their faces are the only two usable faces of an edge at the
//  vertex, that edge isn't marked sharp and their normals are within the angle (CollectFan's walk, which is symmetric: every face it reaches
//  is smooth). So the corners at each vertex (in face order) are swept once: their edges sorted by
//  the other vertex, each edge with exactly two smooth faces and no sharp mark joins its two
//  corners (union-find). A fan's members stay in face order, so its sum is CollectFan's,
//  bit for bit.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshNormals
{
    // The project's [mesh] flat_normals (EditorConfig.FlatNormals), or what a command or test set.
    private static bool? _forceFlat;
    public static bool ForceFlat
    {
        get => _forceFlat ?? EditorApplication.Config?.FlatNormals ?? false;
        set => _forceFlat = value;
    }

    // Back to the project's setting (a test's or a command's own value dropped).
    public static void ResetForceFlat() => _forceFlat = null;

    public static Vector3 Newell(ReadOnlySpan<Vector3> positions, ReadOnlySpan<int> polygon)
    {
        var normal = Vector3.Zero;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = positions[polygon[i]];
            var b = positions[polygon[(i + 1) % polygon.Length]];
            normal.X += (a.Y - b.Y) * (a.Z + b.Z);
            normal.Y += (a.Z - b.Z) * (a.X + b.X);
            normal.Z += (a.X - b.X) * (a.Y + b.Y);
        }
        return normal;
    }

    public static Vector3 Newell(List<Vector3> positions, ReadOnlySpan<int> polygon) =>
        Newell(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), polygon);

    public static float CornerAngle(Vector3 at, Vector3 previous, Vector3 next)
    {
        var a = previous - at;
        var b = next - at;
        var lengths = a.Length() * b.Length();
        return lengths < 1e-20f ? 0 : DeterministicMath.Acos(Math.Clamp(Vector3.Dot(a, b) / lengths, -1f, 1f));
    }

    // The smooth angle (degrees) as a limit on two face normals' dot product: 180 or more joins
    // every edge (-2, under any dot), 0 only faces in one plane.
    public static float MinDot(float degrees) =>
        degrees >= 180f ? -2f : (float)Math.Cos(Math.Clamp((double)degrees, 0.0, 180.0) * Math.PI / 180.0);

    // Is the edge between faces a and b smooth by angle (no limits given: always)? Faces of two
    // different limits never join (the header's MinDot).
    public static bool WithinAngle(int a, int b, ReadOnlySpan<Vector3> faceNormals, ReadOnlySpan<float> minDot) =>
        minDot.IsEmpty || (minDot[a] == minDot[b] && Vector3.Dot(faceNormals[a], faceNormals[b]) >= minDot[a]);

    // The usable faces of each edge (MeshTopology.Key order), in face order.
    public static Dictionary<(int, int), List<int>> EdgeFaces(IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> usable)
    {
        var edgeFaces = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < faceVertices.Count; f++)
        {
            if (!usable[f]) continue;
            var v = faceVertices[f];
            for (var k = 0; k < v.Length; k++)
            {
                var key = MeshTopology.Key(v[k], v[(k + 1) % v.Length]);
                if (!edgeFaces.TryGetValue(key, out var list)) edgeFaces[key] = list = [];
                list.Add(f);
            }
        }
        return edgeFaces;
    }

    public static HashSet<(int, int)> SharpSet(IEnumerable<MeshEdge> edges)
    {
        var sharp = new HashSet<(int, int)>();
        foreach (var edge in edges) sharp.Add(MeshTopology.Key(edge.A, edge.B));
        return sharp;
    }

    // The islands of a mesh whose faces have a strength (MeshFile.FaceIslands; null: none has). Faces of
    // two strengths never join.
    public static MeshIslandSet? Islands(IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth, IReadOnlyList<bool> usable,
        IEnumerable<MeshEdge> edges, Vector3[] faceNormals, float[] minDot, float[]? strength)
    {
        if (strength == null) return null;
        var island = MeshIslands.Find(faceVertices, smooth, usable, SharpSet(edges),
            (a, b) => strength[a] == strength[b] && WithinAngle(a, b, faceNormals, minDot), out var count);
        return new MeshIslandSet(island, count, strength);
    }

    // The corners' normals (faceStart order, as CornerNormals made them) turned towards their islands'.
    public static void ApplyIslands(MeshIslandSet islands, ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices,
        ReadOnlySpan<int> faceStart, Span<Vector3> cornerNormals)
    {
        var normals = IslandNormals(islands, positions, faceVertices);
        for (var f = 0; f < faceVertices.Count; f++)
        {
            if (islands.Face[f] < 0) continue;
            foreach (ref var normal in cornerNormals.Slice(faceStart[f], faceVertices[f].Length))
                normal = MeshIslands.Blend(normal, normals[islands.Face[f]], islands.Strength[f]);
        }
    }

    // Each island's normal with the vertices at `positions` (zero: its faces cancel out).
    public static Vector3[] IslandNormals(MeshIslandSet islands, ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices)
    {
        var areas = new Vector3[faceVertices.Count];
        for (var f = 0; f < areas.Length; f++)
            if (islands.Face[f] >= 0) areas[f] = Newell(positions, faceVertices[f]);
        return Array.ConvertAll(MeshIslands.Sums(islands.Face, islands.Count, areas), MeshIslands.Normal);
    }

    [ThreadStatic] private static SortedSet<int>? _visited;
    [ThreadStatic] private static Stack<int>? _pending;

    // The fan of corner `corner` of face `face` (its faces and their corner at the vertex,
    // appended in face order).
    // faceNormals/minDot: the angle's rule (MinDot; empty: marked edges only).
    public static void CollectFan(int face, int corner, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        Dictionary<(int, int), List<int>> edgeFaces, HashSet<(int, int)> sharp, List<int> fanFaces, List<int> fanCorners,
        ReadOnlySpan<Vector3> faceNormals = default, ReadOnlySpan<float> minDot = default)
    {
        var vertex = faceVertices[face][corner];
        // One set and stack per thread, cleared (a mesh has a fan per smooth corner).
        var visited = _visited ??= [];
        var pending = _pending ??= new Stack<int>();
        visited.Clear();
        pending.Clear();
        visited.Add(face);
        pending.Push(face);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            var v = faceVertices[current];
            var at = Array.IndexOf(v, vertex);
            var previous = v[(at + v.Length - 1) % v.Length];
            var next = v[(at + 1) % v.Length];
            foreach (var other in (ReadOnlySpan<int>)[previous, next])
            {
                var key = MeshTopology.Key(vertex, other);
                if (sharp.Contains(key) || !edgeFaces.TryGetValue(key, out var shared) || shared.Count != 2) continue;
                var neighbour = shared[0] == current ? shared[1] : shared[0];
                if (!smooth[neighbour] || !WithinAngle(current, neighbour, faceNormals, minDot) || !visited.Add(neighbour)) continue;
                pending.Push(neighbour);
            }
        }
        foreach (var f in visited)
        {
            fanFaces.Add(f);
            fanCorners.Add(Array.IndexOf(faceVertices[f], vertex));
        }
    }

    public static Vector3 FanNormal(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, ReadOnlySpan<Vector3> faceNormals,
        ReadOnlySpan<int> fanFaces, ReadOnlySpan<int> fanCorners, Vector3 fallback)
    {
        if (fanFaces.Length == 1) return faceNormals[fanFaces[0]];
        var sum = Vector3.Zero;
        for (var i = 0; i < fanFaces.Length; i++)
            sum += CornerWeight(positions, faceVertices[fanFaces[i]], faceNormals[fanFaces[i]], fanCorners[i]);
        return sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : fallback;
    }

    // Which faces can be drawn (3+ corners, vertices in range and all different, some area) and
    // their unit normals (zero for the others): the export's rule (MeshImporter).
    public static void FaceNormals(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, out bool[] usable, out Vector3[] normals)
    {
        usable = new bool[faceVertices.Count];
        normals = new Vector3[faceVertices.Count];
        for (var f = 0; f < faceVertices.Count; f++)
        {
            var v = faceVertices[f];
            if (!FaceIndicesValid(v, positions.Length)) continue;
            var normal = Newell(positions, v);
            if (normal.LengthSquared() < 1e-20f) continue;
            normals[f] = Vector3.Normalize(normal);
            usable[f] = true;
        }
    }

    public static bool FaceIndicesValid(ReadOnlySpan<int> v, int vertexCount)
    {
        if (v.Length < 3) return false;
        for (var i = 0; i < v.Length; i++)
        {
            if ((uint)v[i] >= (uint)vertexCount) return false;
            for (var j = i + 1; j < v.Length; j++)
                if (v[i] == v[j]) return false;
        }
        return true;
    }

    // Every corner's normal, in face order (face f's corners at faceStart[f]..): a flat face's
    // normal, or a smooth face's fan (Fans, FanNormal), as the export writes them; zero for a
    // face that can't be drawn. One function for the export and the editor's surface, so they agree.
    // minDot: each face's smooth angle (MinDot; empty: marked edges only).
    public static void CornerNormals(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        HashSet<(int, int)> sharp, IReadOnlyList<bool> usable, ReadOnlySpan<Vector3> faceNormals, ReadOnlySpan<int> faceStart, Span<Vector3> cornerNormals,
        ReadOnlySpan<float> minDot = default)
    {
        var fans = Fans(positions.Length, faceVertices, smooth, sharp, usable, faceStart, faceNormals, minDot);
        CornerNormals(positions, faceVertices, smooth, usable, faceNormals, faceStart, fans, cornerNormals);
    }

    // The same from fans already found (Fans with the same faces).
    public static void CornerNormals(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        IReadOnlyList<bool> usable, ReadOnlySpan<Vector3> faceNormals, ReadOnlySpan<int> faceStart, MeshFans fans, Span<Vector3> cornerNormals)
    {
        // Each fan's sum once, its members in face order (every corner of one fan gets the same
        // bits, so they share one vertex).
        var sums = new Vector3[fans.FanCount];
        var fanFaces = fans.FanFaces;
        var fanCorners = fans.FanCorners;
        for (var i = 0; i < sums.Length; i++)
        {
            var sum = Vector3.Zero;
            for (var m = fans.FanStart[i]; m < fans.FanStart[i + 1]; m++)
                sum += CornerWeight(positions, faceVertices[fanFaces[m]], faceNormals[fanFaces[m]], fanCorners[m]);
            sums[i] = sum;
        }
        for (var f = 0; f < faceVertices.Count; f++)
        {
            var start = faceStart[f];
            var count = faceVertices[f].Length;
            if (!usable[f])
            {
                cornerNormals.Slice(start, count).Clear();
                continue;
            }
            var normal = faceNormals[f];
            if (!smooth[f])
            {
                cornerNormals.Slice(start, count).Fill(normal);
                continue;
            }
            for (var k = 0; k < count; k++)
            {
                var fan = fans.CornerFan[start + k];
                var sum = sums[fan];
                // A fan of one face: the face's normal exactly (FanNormal).
                cornerNormals[start + k] = fans.FanStart[fan + 1] - fans.FanStart[fan] == 1 ? normal
                    : sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : normal;
            }
        }
    }

    // Every smooth fan of the usable faces (the corners in faceStart order; vertexCount bounds
    // the faces' vertices). A smooth usable face's corner c is in fan CornerFan[c], whose members
    // (face, corner at the vertex) are FanFaces/FanCorners[FanStart[i] .. FanStart[i + 1]] in face
    // order: CollectFan's list for each of them. faceNormals/minDot: the angle's rule (each face's
    // unit normal and MinDot; empty: only marked edges are sharp).
    public static MeshFans Fans(int vertexCount, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        HashSet<(int, int)> sharp, IReadOnlyList<bool> usable, ReadOnlySpan<int> faceStart,
        ReadOnlySpan<Vector3> faceNormals = default, ReadOnlySpan<float> minDot = default)
    {
        if (!minDot.IsEmpty && (minDot.Length < faceVertices.Count || faceNormals.Length < faceVertices.Count))
            throw new ArgumentException("the angle's rule needs a normal and a limit for every face", nameof(minDot));
        var faceCount = faceVertices.Count;
        var cornerCount = faceStart[faceCount];

        // The usable faces' corners at each vertex, in face order.
        var vertexStart = new int[vertexCount + 1];
        for (var f = 0; f < faceCount; f++)
        {
            if (!usable[f]) continue;
            foreach (var v in faceVertices[f]) vertexStart[v + 1]++;
        }
        for (var v = 0; v < vertexCount; v++) vertexStart[v + 1] += vertexStart[v];
        var vertexCorners = new int[vertexStart[vertexCount]];
        var cornerFace = new int[cornerCount];
        var cursor = new int[vertexCount];
        Array.Copy(vertexStart, cursor, vertexCount);
        var widest = 0;
        for (var f = 0; f < faceCount; f++)
        {
            var fv = faceVertices[f];
            var start = faceStart[f];
            for (var k = 0; k < fv.Length; k++) cornerFace[start + k] = f;
            if (!usable[f]) continue;
            for (var k = 0; k < fv.Length; k++) vertexCorners[cursor[fv[k]]++] = start + k;
        }
        for (var v = 0; v < vertexCount; v++) widest = Math.Max(widest, vertexStart[v + 1] - vertexStart[v]);

        // Join the corners across each smooth, unsharp edge of exactly two faces, a vertex at a time.
        var parent = new int[cornerCount];
        for (var c = 0; c < cornerCount; c++) parent[c] = c;
        var edges = new long[2 * widest];
        var checkSharp = sharp.Count > 0;
        for (var v = 0; v < vertexCount; v++)
        {
            var first = vertexStart[v];
            var count = vertexStart[v + 1] - first;
            if (count < 2) continue;
            // (other vertex, corner's place in the list), two per corner: its previous and next.
            var n = 0;
            for (var i = 0; i < count; i++)
            {
                var c = vertexCorners[first + i];
                var f = cornerFace[c];
                if (!smooth[f]) continue;
                var fv = faceVertices[f];
                var k = c - faceStart[f];
                edges[n++] = ((long)fv[(k + fv.Length - 1) % fv.Length] << 32) | (uint)i;
                edges[n++] = ((long)fv[(k + 1) % fv.Length] << 32) | (uint)i;
            }
            if (n < 4) continue;
            // The list holds the smooth faces' edges only: with a flat face at the vertex, an edge
            // with two of them may have a third (flat) face, so count its faces again.
            var allSmooth = n == 2 * count;
            var list = edges.AsSpan(0, n);
            list.Sort();
            for (var a = 0; a < n;)
            {
                var other = (int)(list[a] >> 32);
                var b = a + 1;
                while (b < n && (int)(list[b] >> 32) == other) b++;
                if (b - a == 2 && (allSmooth || EdgeFaceCount(v, other, vertexStart, vertexCorners, cornerFace, faceVertices, faceStart) == 2) &&
                    !(checkSharp && sharp.Contains(MeshTopology.Key(v, other))))
                {
                    var ca = vertexCorners[first + (int)(uint)list[a]];
                    var cb = vertexCorners[first + (int)(uint)list[a + 1]];
                    if (WithinAngle(cornerFace[ca], cornerFace[cb], faceNormals, minDot)) Union(parent, ca, cb);
                }
                a = b;
            }
        }

        // Number the fans (as first met, vertex by vertex), then list each one's members.
        var cornerFan = new int[cornerCount];
        Array.Fill(cornerFan, -1);
        var fanCount = 0;
        for (var i = 0; i < vertexCorners.Length; i++)
        {
            var c = vertexCorners[i];
            if (!smooth[cornerFace[c]]) continue;
            var root = Find(parent, c);
            if (cornerFan[root] < 0) cornerFan[root] = fanCount++;
            cornerFan[c] = cornerFan[root];
        }
        var fanStart = new int[fanCount + 1];
        for (var i = 0; i < vertexCorners.Length; i++)
        {
            var fan = cornerFan[vertexCorners[i]];
            if (fan >= 0) fanStart[fan + 1]++;
        }
        for (var i = 0; i < fanCount; i++) fanStart[i + 1] += fanStart[i];
        var fanFaces = new int[fanStart[fanCount]];
        var fanCorners = new int[fanFaces.Length];
        var fill = cursor.Length >= fanCount ? cursor : new int[fanCount];
        Array.Copy(fanStart, fill, fanCount);
        for (var i = 0; i < vertexCorners.Length; i++)
        {
            var c = vertexCorners[i];
            var fan = cornerFan[c];
            if (fan < 0) continue;
            var at = fill[fan]++;
            fanFaces[at] = cornerFace[c];
            fanCorners[at] = c - faceStart[cornerFace[c]];
        }

        return new MeshFans
        {
            CornerFan = cornerFan,
            FanStart = fanStart,
            FanFaces = fanFaces,
            FanCorners = fanCorners,
            VertexStart = vertexStart,
            VertexCorners = vertexCorners,
            CornerFace = cornerFace,
        };
    }

    // How many usable faces have the edge (v, other): v's corners whose previous or next is other.
    private static int EdgeFaceCount(int v, int other, int[] vertexStart, int[] vertexCorners, int[] cornerFace,
        IReadOnlyList<int[]> faceVertices, ReadOnlySpan<int> faceStart)
    {
        var count = 0;
        for (var i = vertexStart[v]; i < vertexStart[v + 1]; i++)
        {
            var c = vertexCorners[i];
            var f = cornerFace[c];
            var fv = faceVertices[f];
            var k = c - faceStart[f];
            if (fv[(k + fv.Length - 1) % fv.Length] == other || fv[(k + 1) % fv.Length] == other) count++;
        }
        return count;
    }

    private static int Find(int[] parent, int c)
    {
        var root = c;
        while (parent[root] != root) root = parent[root];
        while (parent[c] != root)
        {
            var next = parent[c];
            parent[c] = root;
            c = next;
        }
        return root;
    }

    private static void Union(int[] parent, int a, int b)
    {
        a = Find(parent, a);
        b = Find(parent, b);
        if (a == b) return;
        if (a < b) parent[b] = a;
        else parent[a] = b;
    }

    // A corner's share of a smooth normal: its face's normal times its corner angle.
    public static Vector3 CornerWeight(ReadOnlySpan<Vector3> positions, int[] v, Vector3 faceNormal, int at) =>
        faceNormal * CornerAngle(positions[v[at]], positions[v[(at + v.Length - 1) % v.Length]], positions[v[(at + 1) % v.Length]]);

    // The same sum from every corner's weight worked out once (CornerWeight, at
    // weights[faceStart[face] + corner]): a corner is in several fans, its angle needed once
    // (the editor's live surface, every frame of a pose). Bit for bit the other's result, given
    // the face's normal as the fallback (a fan of one face is its face's normal).
    public static Vector3 FanNormal(ReadOnlySpan<Vector3> weights, ReadOnlySpan<int> faceStart,
        ReadOnlySpan<int> fanFaces, ReadOnlySpan<int> fanCorners, Vector3 fallback)
    {
        if (fanFaces.Length == 1) return fallback;
        var sum = Vector3.Zero;
        for (var i = 0; i < fanFaces.Length; i++)
            sum += weights[faceStart[fanFaces[i]] + fanCorners[i]];
        return sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : fallback;
    }
}

// A mesh's islands (MeshNormals.Islands): each face's (-1: not drawn), how many, each face's strength.
public sealed record MeshIslandSet(int[] Face, int Count, float[] Strength);

// Every smooth fan of a mesh (MeshNormals.Fans), and the usable faces' corners at each vertex.
public sealed class MeshFans
{
    public int[] CornerFan = [];        // per corner (faceStart order): its fan, -1 for a flat or unusable face's
    public int[] FanStart = [];         // fan i's members: FanFaces/FanCorners[FanStart[i] .. FanStart[i + 1]], in face order
    public int[] FanFaces = [];
    public int[] FanCorners = [];
    public int[] VertexStart = [];      // the usable faces' corners at vertex v: VertexCorners[VertexStart[v] .. VertexStart[v + 1]], in face order
    public int[] VertexCorners = [];
    public int[] CornerFace = [];       // each corner's face

    public int FanCount => FanStart.Length - 1;

    // Whether a usable face has the edge (a, b).
    public bool HasEdge(int a, int b, IReadOnlyList<int[]> faceVertices, ReadOnlySpan<int> faceStart)
    {
        if ((uint)a >= (uint)(VertexStart.Length - 1) || a == b) return false;
        for (var i = VertexStart[a]; i < VertexStart[a + 1]; i++)
        {
            var c = VertexCorners[i];
            var fv = faceVertices[CornerFace[c]];
            var k = c - faceStart[CornerFace[c]];
            if (fv[(k + fv.Length - 1) % fv.Length] == b || fv[(k + 1) % fv.Length] == b) return true;
        }
        return false;
    }
}
