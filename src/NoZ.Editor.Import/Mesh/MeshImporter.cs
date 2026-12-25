//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  MeshFile -> the runtime Mesh asset's geometry (ImportedMesh): MeshVertex3D with position, normal, UV0 on the palette, white
//  colour (alpha 1), tangent (1, 0, 0, 1); channels Position | Normal | UV1; Texture = the palette.
//
//  Parts (MeshFile.Parts.cs): only drawn groups (role render or both) are in it; a collision
//  or shot part is left out of the normals and the vertices (a level takes those
//  parts, ScenePieceLibrary.FromMesh). A part's emission is its vertices' EmissionStrength.
//  primitiveGroups, when asked for, gets each primitive's group index.
//  Faces: each face group (`faces`) is one primitive, named after its part or the mesh; polygons
//  are triangulated here (a fan from the first corner when convex, ear clipping otherwise). Faces
//  are smooth unless flagged flat (`smooth=#false`). Flat faces take the face normal. Smooth faces
//  take Blender's corner normals: the face normals around the vertex, weighted by the corner
//  angle, over the faces reachable without crossing a sharp edge (marked, or by angle: its faces'
//  normals more than the mesh's smooth angle apart, Blender's Smooth by Angle, on faces with no
//  flag: one written smooth=#true has no angle unless the mesh sets one), an edge with a
//  flat face on either side, or an edge not shared by exactly two faces (MeshNormals, shared with
//  the editor's live surface). Corners with equal position,
//  normal and UV share a vertex; in a rigged mesh only corners of the same source vertex do
//  (coincident vertices may carry different weights), and sourceVertices, when asked for, gets
//  each vertex's source vertex (-1 for a socket's).
//  A mesh with `island_normals` then turns them towards their islands' (MeshNormals.ApplyIslands); a rigged one in a
//  project with `island_weights` also says which vertices turn as one (ImportedMesh.Islands, IslandWeights).
//  Sockets: each is a primitive of one degenerate triangle named after the socket (what the game
//  reads a static mesh's sockets from), its vertices at the socket position with
//  normal = the socket's +Y and tangent = its +X. Only a static mesh's: a rigged mesh's sockets
//  are on its bones and go into the SkinnedMesh's socket chunk (RigImporter.BuildSockets).
//  Problems (an unknown gradient, a degenerate or non-planar face) are diagnostics; the face is
//  skipped only when it can't be drawn.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshImporter
{
    private const float NonPlanarTolerance = 0.1f;      // of the face's size: a fold that shows, not a modelling tool's slight twist

    // Where this thread's last Import spent its time (ms), for the profiling logs (the props'
    // preview, a slow load import).
    public struct ImportTimes
    {
        public int Faces, Corners, LargestFace;
        public double FaceNormals, Fans, Vertices, Triangulate, Total;
        public override readonly string ToString() => FormattableString.Invariant(
            $"{Faces} faces, {Corners} corners, largest {LargestFace}: faces {FaceNormals:0.0}, corner normals {Fans:0.0}, vertices {Vertices - Triangulate:0.0}, triangulate {Triangulate:0.0}, total {Total:0.0} ms");
    }

    [ThreadStatic] public static ImportTimes LastTimes;

    private static double Ms(long from, long to) => (to - from) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    // triangleFaces: the face (its index in mesh.Faces) each triangle of the indices is made
    // from, in their order (-1: a socket's marker), so a reader can leave faces out of what it
    // draws without importing again (the mesh editor's Body, MeshBodyPreview).
    public static ImportedMesh Import(MeshFile mesh, MeshPalette? palette, string name, List<MeshDiagnostic> diagnostics,
        List<int>? sourceVertices = null, List<int>? primitiveGroups = null,
        List<int>? triangleFaces = null)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var times = new ImportTimes();
        var weldBySource = mesh.IsRigged;
        if (palette != null && mesh.Palette.Length > 0 && palette.Name.Length > 0 && palette.Name != mesh.Palette)
            diagnostics.Add(new MeshDiagnostic(mesh.File, 0, 0, $"palette `{mesh.Palette}` was asked for, `{palette.Name}` is used"));

        var positions = mesh.Vertices;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions);
        var faceCount = 0;
        foreach (var group in mesh.Groups) faceCount += group.Faces.Count;
        var faces = new MeshFace[faceCount];
        var smooth = new bool[faceCount];
        var minDot = new float[faceCount];
        mesh.FaceShading(smooth, minDot);
        var faceVertices = new int[faceCount][];
        var faceStart = new int[faceCount + 1];
        // A part that is never drawn (collision, shot: MeshFile.Parts.cs) is not in the Mesh
        // asset: its faces are left out of the normals and the vertices.
        var drawn = new bool[faceCount];
        {
            var f = 0;
            foreach (var group in mesh.Groups)
                foreach (var face in group.Faces)
                {
                    faces[f] = face;
                    drawn[f] = group.Drawn;
                    faceVertices[f] = face.Vertices;
                    faceStart[f + 1] = faceStart[f] + face.Vertices.Length;
                    f++;
                }
        }

        // Face normals and usable faces (MeshNormals: the editor's surface shades with the same code).
        var usable = new bool[faceCount];
        var normals = new Vector3[faceCount];
        var largestFace = 0;
        var triangleIndices = 0;
        for (var i = 0; i < faceCount; i++)
        {
            var face = faces[i];
            if (!drawn[i] || !MeshFile.IsFaceUsable(face, positions.Count)) continue;
            var normal = MeshNormals.Newell(span, face.Vertices);
            if (normal.LengthSquared() < 1e-20f)
            {
                diagnostics.Add(new MeshDiagnostic(face.File ?? mesh.File, face.Line, face.Column, "face has no area (its corners are in a line or on one point); skipped"));
                continue;
            }
            normals[i] = Vector3.Normalize(normal);
            usable[i] = true;
            largestFace = Math.Max(largestFace, face.Vertices.Length);
            triangleIndices += 3 * (face.Vertices.Length - 2);
            CheckPlanar(mesh, face, normals[i], positions, diagnostics);
        }
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();

        // Every smooth fan once (MeshNormals.Fans), then every corner's normal from them
        // (MeshNormals.CornerNormals, as the editor's surface).
        var sharp = MeshNormals.SharpSet(mesh.SharpEdges);
        var fans = MeshNormals.Fans(positions.Count, faceVertices, smooth, sharp, usable, faceStart, normals, minDot);
        foreach (var edge in mesh.SharpEdges)
        {
            if (edge.A != edge.B && !fans.HasEdge(edge.A, edge.B, faceVertices, faceStart))
                diagnostics.Add(new MeshDiagnostic(edge.File ?? mesh.File, edge.Line, edge.Column, $"sharp edge {edge.A} {edge.B} is not an edge of any face"));
        }
        var cornerNormals = new Vector3[faceStart[^1]];
        MeshNormals.CornerNormals(span, faceVertices, smooth, usable, normals, faceStart, fans, cornerNormals);
        var islands = MeshNormals.Islands(faceVertices, smooth, usable, mesh.SharpEdges, normals, minDot, mesh.FaceIslands());
        if (islands != null) MeshNormals.ApplyIslands(islands, span, faceVertices, faceStart, cornerNormals);
        // Planes that turn as one: two islands then never share a vertex, even in one plane.
        var shares = IslandWeights.For(mesh) ? IslandWeights.Shares(islands, span, faceVertices) : null;
        var vertexFaces = shares != null ? new List<int>(faceStart[^1]) : null;
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();

        // Corners with equal position, normal and UV (and source vertex, rigged) share a
        // vertex within a group; at most a vertex per corner and the indices known in advance.
        long triangulateTicks = 0;
        var socketCount = mesh.IsRigged ? 0 : mesh.Sockets.Count;
        var vertices = new List<MeshVertex3D>(faceStart[^1] + 3 * socketCount);
        var indices = new uint[triangleIndices + 3 * socketCount];
        var indexCount = 0;
        var primitives = new List<MeshPrimitive>(mesh.Groups.Count + socketCount);
        var unknownGradients = new HashSet<string>();
        var largestGroup = 0;
        foreach (var group in mesh.Groups)
        {
            var corners = 0;
            foreach (var face in group.Faces) corners += face.Vertices.Length;
            largestGroup = Math.Max(largestGroup, corners);
        }
        var lookup = new Dictionary<WeldKey, uint>(largestGroup);
        var cornerIndex = new uint[largestFace];
        var triangles = new (int, int, int)[Math.Max(1, largestFace - 2)];
        var points = new Vector2[largestFace];
        var remaining = new int[largestFace];
        var tangent = new Vector4(1, 0, 0, 1);
        var faceIndex = 0;
        var groupIndex = -1;
        foreach (var group in mesh.Groups)
        {
            groupIndex++;
            if (!group.Drawn)
            {
                faceIndex += group.Faces.Count;
                continue;
            }
            var vertexStart = vertices.Count;
            var indexStart = indexCount;
            lookup.Clear();
            foreach (var face in group.Faces)
            {
                var f = faceIndex++;
                if (!usable[f]) continue;
                var v = face.Vertices;
                var island = shares?.Face[f] ?? -1;
                var uv = Vector2.Zero;
                for (var k = 0; k < v.Length; k++)
                {
                    var normal = cornerNormals[faceStart[f] + k];
                    // Every corner has the face's tone unless it has its own: one lookup a face.
                    if (k == 0 || face.CornerTones != null) uv = CornerUv(mesh, palette, face, k, unknownGradients, diagnostics);
                    var position = positions[v[k]];
                    var key = new WeldKey(position, normal, uv, weldBySource ? v[k] : -1, island);
                    if (!lookup.TryGetValue(key, out var index))
                    {
                        index = (uint)(vertices.Count - vertexStart);
                        lookup.Add(key, index);
                        vertices.Add(new MeshVertex3D(position, normal, tangent, uv, Vector4.One, default, default, group.Emission));
                        sourceVertices?.Add(v[k]);
                        vertexFaces?.Add(f);
                    }
                    cornerIndex[k] = index + (uint)vertexStart;
                }
                var tt = System.Diagnostics.Stopwatch.GetTimestamp();
                if (v.Length > times.LargestFace) times.LargestFace = v.Length;
                var made = Triangulate(span, v, normals[f], triangles, points, remaining);
                for (var t = 0; t < made; t++)
                {
                    var (a, b, c) = triangles[t];
                    indices[indexCount++] = cornerIndex[a];
                    indices[indexCount++] = cornerIndex[b];
                    indices[indexCount++] = cornerIndex[c];
                    triangleFaces?.Add(f);
                }
                triangulateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - tt;
            }
            if (indexCount == indexStart) continue;
            primitives.Add(new MeshPrimitive(group.Part ?? name, mesh.Palette, vertexStart, vertices.Count - vertexStart, indexStart, indexCount - indexStart));
            primitiveGroups?.Add(groupIndex);
        }

        foreach (var socket in mesh.IsRigged ? [] : mesh.Sockets)
        {
            var rotation = SocketRotation(socket.Rotation);
            var up = Vector3.Transform(Vector3.UnitY, rotation);
            var right = Vector3.Transform(Vector3.UnitX, rotation);
            var vertexStart = vertices.Count;
            var indexStart = indexCount;
            for (var k = 0; k < 3; k++)
            {
                vertices.Add(new MeshVertex3D(socket.Position, up, new Vector4(right, 1), Vector2.Zero, Vector4.One));
                sourceVertices?.Add(-1);
                indices[indexCount++] = (uint)(vertexStart + k);
            }
            triangleFaces?.Add(-1);
            primitives.Add(new MeshPrimitive(socket.Name, "", vertexStart, 3, indexStart, 3));
        }

        var t4 = System.Diagnostics.Stopwatch.GetTimestamp();
        var boundsMin = vertices.Count > 0 ? vertices[0].Position : Vector3.Zero;
        var boundsMax = boundsMin;
        foreach (var vertex in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices))
        {
            boundsMin = Vector3.Min(boundsMin, vertex.Position);
            boundsMax = Vector3.Max(boundsMax, vertex.Position);
        }
        times.Faces = faceCount;
        times.Corners = faceStart[^1];
        times.FaceNormals = Ms(t0, t1);
        times.Fans = Ms(t1, t2);
        times.Vertices = Ms(t2, t4);
        times.Triangulate = triangulateTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        times.Total = Ms(t0, System.Diagnostics.Stopwatch.GetTimestamp());
        LastTimes = times;

        return new ImportedMesh
        {
            Channels = MeshChannels.Position | MeshChannels.Normal | MeshChannels.UV1,
            Texture = palette?.Name ?? mesh.Palette,
            Vertices = [.. vertices],
            Indices = indexCount == indices.Length ? indices : indices[..indexCount],
            Primitives = [.. primitives],
            BoundsMin = boundsMin,
            BoundsMax = boundsMax,
            Islands = shares,
            VertexFaces = vertexFaces?.ToArray() ?? [],
        };
    }

    // Every corner's normal as the import makes it, in the export's corner order (faces in group
    // order, each face's corners in order), at rest; faces never drawn (collision, shot parts)
    // and, in the editor's kit composition, the body's faces under its items (MeshFile.Kit.cs)
    // shade nothing. The editor's surface draws the same (MeshEditSurface.ExportCorner).
    public static Vector3[] ExportCornerNormals(MeshFile mesh)
    {
        var faceVertices = new List<int[]>();
        var drawnList = new List<bool>();
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                faceVertices.Add(face.Vertices);
                drawnList.Add(group.Drawn);
            }
        var smooth = new bool[faceVertices.Count];
        var minDot = new float[faceVertices.Count];
        mesh.FaceShading(smooth, minDot);
        var drawn = drawnList.ToArray();
        if (mesh.Kit is { } kit)
            foreach (var f in kit.CoveredFaces)
                if ((uint)f < (uint)drawn.Length) drawn[f] = false;
        var faceStart = new int[faceVertices.Count + 1];
        for (var i = 0; i < faceVertices.Count; i++)
            faceStart[i + 1] = faceStart[i] + faceVertices[i].Length;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices);
        MeshNormals.FaceNormals(span, faceVertices, out var usable, out var normals);
        for (var f = 0; f < drawn.Length; f++)
            if (!drawn[f]) usable[f] = false;
        var cornerNormals = new Vector3[faceStart[^1]];
        MeshNormals.CornerNormals(span, faceVertices, smooth, MeshNormals.SharpSet(mesh.SharpEdges), usable, normals, faceStart, cornerNormals, minDot);
        if (MeshNormals.Islands(faceVertices, smooth, usable, mesh.SharpEdges, normals, minDot, mesh.FaceIslands()) is { } islands)
            MeshNormals.ApplyIslands(islands, span, faceVertices, faceStart, cornerNormals);
        return cornerNormals;
    }

    // Blender's XYZ Euler: about X, then Y, then Z (degrees).
    public static Quaternion SocketRotation(Vector3 degrees)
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
            diagnostics.Add(new MeshDiagnostic(face.File ?? mesh.File, face.Line, face.Column, face.Gradient.Length == 0
                ? "face has no gradient; it shows the palette's first slot"
                : $"palette `{palette.Name}` has no gradient `{face.Gradient}`; faces using it show the palette's first slot"));
        return palette.SlotUv(0, tone);
    }

    private static void CheckPlanar(MeshFile mesh, MeshFace face, Vector3 normal, List<Vector3> positions, List<MeshDiagnostic> diagnostics)
    {
        if (Bent(positions, face.Vertices, normal, out var worst, out var size))
            diagnostics.Add(new MeshDiagnostic(face.File ?? mesh.File, face.Line, face.Column,
                $"{NotPlanar} (a corner is {worst * 1000:0.#} mm off its plane, the face is {size * 1000:0} mm across)"));
    }

    public const string NotPlanar = "face is not planar";

    // Whether a face's corners lie so far off one plane that its fold shows: how far the worst does, and how large
    // the face is. normal: the face's (MeshNormals.Newell), of length 1.
    public static bool Bent(List<Vector3> positions, int[] v, Vector3 normal, out float worst, out float size)
    {
        (worst, size) = (0f, 0f);
        if (v.Length <= 3) return false;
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
        size = (max - min).Length();
        foreach (var index in v)
            worst = MathF.Max(worst, MathF.Abs(Vector3.Dot(positions[index] - center, normal)));
        return worst > size * NonPlanarTolerance && worst > 1e-4f;
    }

    // Triangles as corner indices: a fan from corner 0 for a convex polygon, ear clipping in the
    // polygon's plane otherwise (always starting from the lowest remaining corner).
    public static List<(int, int, int)> Triangulate(List<Vector3> positions, int[] polygon, Vector3 normal)
    {
        var n = polygon.Length;
        var output = new (int, int, int)[Math.Max(1, n - 2)];
        var count = Triangulate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), polygon, normal, output, new Vector2[n], new int[n]);
        return [.. output.AsSpan(0, count)];
    }

    // The same without allocating (the editor's live surface, every frame of a pose): into
    // triangles (n - 2 long), with scratch points and remaining (n long each). The count made.
    public static int Triangulate(ReadOnlySpan<Vector3> positions, ReadOnlySpan<int> polygon, Vector3 normal,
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

    // The weld's key: what differs between corners (the tangent and the colour are the same
    // for every one). Equal as the vertices' floats compare (==), so 0 and -0 weld, NaN never does.
    private readonly struct WeldKey(Vector3 position, Vector3 normal, Vector2 uv, int source, int island) : IEquatable<WeldKey>
    {
        private readonly Vector3 _position = position;
        private readonly Vector3 _normal = normal;
        private readonly Vector2 _uv = uv;
        private readonly int _source = source;
        private readonly int _island = island;

        public bool Equals(WeldKey o) => _source == o._source && _island == o._island && _position == o._position && _normal == o._normal && _uv == o._uv;
        public override bool Equals(object? obj) => obj is WeldKey o && Equals(o);

        public override int GetHashCode()
        {
            var h = (uint)_source * 0x9E3779B1u;
            h = Mix(h, _position.X); h = Mix(h, _position.Y); h = Mix(h, _position.Z);
            h = Mix(h, _normal.X); h = Mix(h, _normal.Y); h = Mix(h, _normal.Z);
            h = Mix(h, _uv.X); h = Mix(h, _uv.Y);
            return (int)(h ^ (h >> 15));
        }

        // 0 and -0 hash alike (they're equal).
        private static uint Mix(uint h, float value) =>
            (System.Numerics.BitOperations.RotateLeft(h, 5) ^ (value == 0 ? 0u : BitConverter.SingleToUInt32Bits(value))) * 0x85EBCA6Bu;
    }
}
