//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  MeshImporter and MeshNormals' corner normals as they were before the fans were found
//  once per fan (a breadth-first walk per smooth corner, tuple dictionaries): the reference the
//  identity tests (MeshImportIdentityTests) hold the importer to, bit for bit, with the smooth
//  angle off (`smooth_angle 180`: it predates sharp edges by angle). Frozen: never changed with
//  the importer, but for the format's meaning of the flags (smooth by default since 2026-12-20:
//  MeshFile.FaceSmooth) and a fan of one face being that face's normal exactly (FanNormal).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D.Tests;

internal static class MeshImportReference
{
    private const float NonPlanarTolerance = 0.1f;

    internal static ImportedMesh Import(MeshFile mesh, MeshPalette? palette, string name, List<MeshDiagnostic> diagnostics,
        List<int>? sourceVertices = null)
    {
        var weldBySource = mesh.IsRigged;
        if (palette != null && mesh.Palette.Length > 0 && palette.Name.Length > 0 && palette.Name != mesh.Palette)
            diagnostics.Add(new MeshDiagnostic(mesh.File, 0, 0, $"palette `{mesh.Palette}` was asked for, `{palette.Name}` is used"));

        var positions = mesh.Vertices;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions);
        var faces = new List<MeshFace>();
        var smooth = new List<bool>();
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                faces.Add(face);
                smooth.Add(MeshFile.FaceSmooth(group, face));
            }

        // Face normals, usable faces, and which faces share each edge (MeshNormals: the editor's
        // surface shades with the same code).
        var faceVertices = new int[faces.Count][];
        var usable = new bool[faces.Count];
        var normals = new Vector3[faces.Count];
        for (var i = 0; i < faces.Count; i++)
        {
            var face = faces[i];
            faceVertices[i] = face.Vertices;
            if (!MeshFile.IsFaceUsable(face, positions.Count)) continue;
            var normal = MeshNormals.Newell(span, face.Vertices);
            if (normal.LengthSquared() < 1e-20f)
            {
                diagnostics.Add(new MeshDiagnostic(mesh.File, face.Line, face.Column, "face has no area (its corners are in a line or on one point); skipped"));
                continue;
            }
            normals[i] = Vector3.Normalize(normal);
            usable[i] = true;
            CheckPlanar(mesh, face, normals[i], positions, diagnostics);
        }
        var edgeFaces = EdgeFaces(faceVertices, usable);

        var sharp = SharpSet(mesh.SharpEdges);
        foreach (var edge in mesh.SharpEdges)
        {
            if (edge.A != edge.B && !edgeFaces.ContainsKey(MeshTopology.Key(edge.A, edge.B)))
                diagnostics.Add(new MeshDiagnostic(mesh.File, edge.Line, edge.Column, $"sharp edge {edge.A} {edge.B} is not an edge of any face"));
        }

        // Every corner's normal (CornerNormals, as the editor's surface).
        var faceStart = new int[faces.Count + 1];
        for (var i = 0; i < faces.Count; i++)
            faceStart[i + 1] = faceStart[i] + faceVertices[i].Length;
        var cornerNormals = new Vector3[faceStart[^1]];
        CornerNormals(span, faceVertices, smooth, sharp, usable, normals, faceStart, cornerNormals);
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        var primitives = new List<MeshPrimitive>();
        var unknownGradients = new HashSet<string>();
        var faceIndex = 0;
        foreach (var group in mesh.Groups)
        {
            var vertexStart = vertices.Count;
            var indexStart = indices.Count;
            var lookup = new Dictionary<(MeshVertex3D Vertex, int Source), uint>(VertexComparer.Instance);
            foreach (var face in group.Faces)
            {
                var f = faceIndex++;
                if (!usable[f]) continue;
                var v = face.Vertices;
                var corners = new uint[v.Length];
                for (var k = 0; k < v.Length; k++)
                {
                    var normal = cornerNormals[faceStart[f] + k];
                    var uv = CornerUv(mesh, palette, face, k, unknownGradients, diagnostics);
                    var vertex = new MeshVertex3D(positions[v[k]], normal, new Vector4(1, 0, 0, 1), uv, Vector4.One);
                    var key = (vertex, weldBySource ? v[k] : -1);
                    if (!lookup.TryGetValue(key, out var index))
                    {
                        index = (uint)(vertices.Count - vertexStart);
                        lookup.Add(key, index);
                        vertices.Add(vertex);
                        sourceVertices?.Add(v[k]);
                    }
                    corners[k] = index + (uint)vertexStart;
                }
                foreach (var (a, b, c) in Triangulate(positions, v, normals[f]))
                {
                    indices.Add(corners[a]);
                    indices.Add(corners[b]);
                    indices.Add(corners[c]);
                }
            }
            if (indices.Count == indexStart) continue;
            primitives.Add(new MeshPrimitive(group.Part ?? name, mesh.Palette, vertexStart, vertices.Count - vertexStart, indexStart, indices.Count - indexStart));
        }

        foreach (var socket in mesh.IsRigged ? [] : mesh.Sockets)
        {
            var rotation = SocketRotation(socket.Rotation);
            var up = Vector3.Transform(Vector3.UnitY, rotation);
            var right = Vector3.Transform(Vector3.UnitX, rotation);
            var vertexStart = vertices.Count;
            var indexStart = indices.Count;
            for (var k = 0; k < 3; k++)
            {
                vertices.Add(new MeshVertex3D(socket.Position, up, new Vector4(right, 1), Vector2.Zero, Vector4.One));
                sourceVertices?.Add(-1);
                indices.Add((uint)(vertexStart + k));
            }
            primitives.Add(new MeshPrimitive(socket.Name, "", vertexStart, 3, indexStart, 3));
        }

        var boundsMin = vertices.Count > 0 ? vertices[0].Position : Vector3.Zero;
        var boundsMax = boundsMin;
        foreach (var vertex in vertices)
        {
            boundsMin = Vector3.Min(boundsMin, vertex.Position);
            boundsMax = Vector3.Max(boundsMax, vertex.Position);
        }

        return new ImportedMesh
        {
            Channels = MeshChannels.Position | MeshChannels.Normal | MeshChannels.UV1,
            Texture = palette?.Name ?? mesh.Palette,
            Vertices = [.. vertices],
            Indices = [.. indices],
            Primitives = [.. primitives],
            BoundsMin = boundsMin,
            BoundsMax = boundsMax,
        };
    }

    // Every corner's normal in the export's order (faces in group order, each face's corners in
    // order), at rest.
    internal static Vector3[] CornerNormals(MeshFile mesh)
    {
        var faceVertices = new List<int[]>();
        var smooth = new List<bool>();
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                faceVertices.Add(face.Vertices);
                smooth.Add(MeshFile.FaceSmooth(group, face));
            }
        var faceStart = new int[faceVertices.Count + 1];
        for (var i = 0; i < faceVertices.Count; i++)
            faceStart[i + 1] = faceStart[i] + faceVertices[i].Length;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices);
        MeshNormals.FaceNormals(span, faceVertices, out var usable, out var normals);
        var cornerNormals = new Vector3[faceStart[^1]];
        CornerNormals(span, faceVertices, smooth, SharpSet(mesh.SharpEdges), usable, normals, faceStart, cornerNormals);
        return cornerNormals;
    }

    private static Quaternion SocketRotation(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z) *
               Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y) *
               Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X);
    }

    private static Vector2 CornerUv(MeshFile mesh, MeshPalette? palette, MeshFace face, int corner,
        HashSet<string> unknown, List<MeshDiagnostic> diagnostics)
    {
        if (palette == null) return Vector2.Zero;
        var tone = face.CornerTone(corner);
        if (face.Gradient.Length > 0 && palette.TryGetUv(face.Gradient, tone, out var uv))
            return uv;
        if (corner == 0 && (face.Gradient.Length == 0 || unknown.Add(face.Gradient)))
            diagnostics.Add(new MeshDiagnostic(mesh.File, face.Line, face.Column, face.Gradient.Length == 0
                ? "face has no gradient; it shows the palette's first slot"
                : $"palette `{palette.Name}` has no gradient `{face.Gradient}`; faces using it show the palette's first slot"));
        return palette.SlotUv(0, tone);
    }

    private static void CheckPlanar(MeshFile mesh, MeshFace face, Vector3 normal, List<Vector3> positions, List<MeshDiagnostic> diagnostics)
    {
        var v = face.Vertices;
        if (v.Length <= 3) return;
        var center = Vector3.Zero;
        var min = positions[v[0]];
        var max = min;
        foreach (var index in v)
        {
            center += positions[index];
            min = Vector3.Min(min, positions[index]);
            max = Vector3.Max(max, positions[index]);
        }
        center /= v.Length;
        var size = (max - min).Length();
        var worst = 0f;
        foreach (var index in v)
            worst = MathF.Max(worst, MathF.Abs(Vector3.Dot(positions[index] - center, normal)));
        if (worst > size * NonPlanarTolerance && worst > 1e-4f)
            diagnostics.Add(new MeshDiagnostic(mesh.File, face.Line, face.Column,
                $"face is not planar (a corner is {worst * 1000:0.#} mm off its plane, the face is {size * 1000:0} mm across)"));
    }

    // Triangles as corner indices: a fan from corner 0 for a convex polygon, ear clipping in the
    // polygon's plane otherwise (always starting from the lowest remaining corner).
    private static List<(int, int, int)> Triangulate(List<Vector3> positions, int[] polygon, Vector3 normal)
    {
        var n = polygon.Length;
        var output = new (int, int, int)[Math.Max(1, n - 2)];
        var count = Triangulate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), polygon, normal, output, new Vector2[n], new int[n]);
        return [.. output.AsSpan(0, count)];
    }

    // The same without allocating (the editor's live surface, every frame of a pose): into
    // triangles (n - 2 long), with scratch points and remaining (n long each). The count made.
    private static int Triangulate(ReadOnlySpan<Vector3> positions, ReadOnlySpan<int> polygon, Vector3 normal,
        Span<(int, int, int)> triangles, Span<Vector2> points, Span<int> remaining)
    {
        var n = polygon.Length;
        var count = 0;
        if (n == 3)
        {
            triangles[count++] = (0, 1, 2);
            return count;
        }

        // Project onto the plane with axes (u, w), u x w = normal: counter-clockwise about the
        // normal stays counter-clockwise in 2D.
        var helper = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(helper, normal));
        var w = Vector3.Cross(normal, u);
        for (var i = 0; i < n; i++)
        {
            var p = positions[polygon[i]];
            points[i] = new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, w));
        }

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
                if (Cross(points[a], points[b], points[c]) <= 0) continue;
                var inside = false;
                for (var o = 0; o < left; o++)
                {
                    var other = remaining[o];
                    if (other == a || other == b || other == c) continue;
                    if (InTriangle(points[other], points[a], points[b], points[c])) { inside = true; break; }
                }
                if (inside) continue;
                triangles[count++] = (a, b, c);
                remaining[(j + 1)..left].CopyTo(remaining[j..]);
                left--;
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (left > 3)
        {
            // Self-intersecting or degenerate in the plane: a fan, so nothing is lost.
            for (var j = 1; j + 1 < left; j++)
                triangles[count++] = (remaining[0], remaining[j], remaining[j + 1]);
        }
        else
            triangles[count++] = (remaining[0], remaining[1], remaining[2]);
        return count;
    }

    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c) =>
        Cross(a, b, p) >= 0 && Cross(b, c, p) >= 0 && Cross(c, a, p) >= 0;

    private sealed class VertexComparer : IEqualityComparer<(MeshVertex3D Vertex, int Source)>
    {
        public static readonly VertexComparer Instance = new();
        public bool Equals((MeshVertex3D Vertex, int Source) x, (MeshVertex3D Vertex, int Source) y)
        {
            ref readonly var a = ref x.Vertex;
            ref readonly var b = ref y.Vertex;
            return x.Source == y.Source && a.Position == b.Position && a.Normal == b.Normal && a.TexCoord0 == b.TexCoord0 && a.Tangent == b.Tangent &&
                   a.Color0 == b.Color0;
        }
        public int GetHashCode((MeshVertex3D Vertex, int Source) v) => HashCode.Combine(v.Vertex.Position, v.Vertex.Normal, v.Vertex.TexCoord0, v.Source);
    }

    internal static Dictionary<(int, int), List<int>> EdgeFaces(IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> usable)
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

    internal static HashSet<(int, int)> SharpSet(IEnumerable<MeshEdge> edges)
    {
        var sharp = new HashSet<(int, int)>();
        foreach (var edge in edges) sharp.Add(MeshTopology.Key(edge.A, edge.B));
        return sharp;
    }

    [ThreadStatic] private static SortedSet<int>? _visited;
    [ThreadStatic] private static Stack<int>? _pending;

    // The fan of corner `corner` of face `face` (its faces and their corner at the vertex,
    // appended in face order).
    internal static void CollectFan(int face, int corner, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        Dictionary<(int, int), List<int>> edgeFaces, HashSet<(int, int)> sharp, List<int> fanFaces, List<int> fanCorners)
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
                if (!smooth[neighbour] || !visited.Add(neighbour)) continue;
                pending.Push(neighbour);
            }
        }
        foreach (var f in visited)
        {
            fanFaces.Add(f);
            fanCorners.Add(Array.IndexOf(faceVertices[f], vertex));
        }
    }

    internal static Vector3 FanNormal(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, ReadOnlySpan<Vector3> faceNormals,
        ReadOnlySpan<int> fanFaces, ReadOnlySpan<int> fanCorners, Vector3 fallback)
    {
        if (fanFaces.Length == 1) return faceNormals[fanFaces[0]];
        var sum = Vector3.Zero;
        for (var i = 0; i < fanFaces.Length; i++)
            sum += CornerWeight(positions, faceVertices[fanFaces[i]], faceNormals[fanFaces[i]], fanCorners[i]);
        return sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : fallback;
    }

    // Every corner's normal, in face order (face f's corners at faceStart[f]..): a flat face's
    // normal, or a smooth face's fan (CollectFan, FanNormal), as the export writes them; zero
    // for a face that can't be drawn.
    internal static void CornerNormals(ReadOnlySpan<Vector3> positions, IReadOnlyList<int[]> faceVertices, IReadOnlyList<bool> smooth,
        HashSet<(int, int)> sharp, IReadOnlyList<bool> usable, ReadOnlySpan<Vector3> faceNormals, ReadOnlySpan<int> faceStart, Span<Vector3> cornerNormals)
    {
        var edgeFaces = EdgeFaces(faceVertices, usable);
        var fanFaces = new List<int>();
        var fanCorners = new List<int>();
        for (var f = 0; f < faceVertices.Count; f++)
        {
            var v = faceVertices[f];
            for (var k = 0; k < v.Length; k++)
            {
                var normal = usable[f] ? faceNormals[f] : Vector3.Zero;
                if (usable[f] && smooth[f])
                {
                    // The fan first, then its sum in face order: every corner of one fan gets
                    // the same bits, so they share one vertex.
                    fanFaces.Clear();
                    fanCorners.Clear();
                    CollectFan(f, k, faceVertices, smooth, edgeFaces, sharp, fanFaces, fanCorners);
                    normal = FanNormal(positions, faceVertices, faceNormals,
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(fanFaces),
                        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(fanCorners), faceNormals[f]);
                }
                cornerNormals[faceStart[f] + k] = normal;
            }
        }
    }

    private static Vector3 CornerWeight(ReadOnlySpan<Vector3> positions, int[] v, Vector3 faceNormal, int at) =>
        faceNormal * MeshNormals.CornerAngle(positions[v[at]], positions[v[(at + v.Length - 1) % v.Length]], positions[v[(at + 1) % v.Length]]);
}
