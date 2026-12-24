//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh selection's normal frame (the transform's Normal orientation, View3D.Transform.cs
//  "orientation"; Blender's, with our Y up: Y is the normal where Blender's is Z). In the mesh's
//  own space, from the visible selection, by what it holds:
//
//    faces     Y = the selected faces' area-weighted average normal (the sum of their Newell
//              normals); X = the longest edge of the active face (else the largest), laid into
//              the plane across Y.
//    edges     (no face selected) Y = the average of the unit normals of the faces beside the
//              selected edges; X = the active edge (else the longest), laid into the plane.
//    vertices  (no edge selected) Y = the average of the unit normals of the faces round them;
//              X = the longest edge from the active vertex (else any selected one), laid in.
//
//  Z completes a right-handed frame (X x Y). Where the normals cancel (their sum under a tenth of
//  their lengths: opposite faces, a closed ring; a loose edge or vertex with no face) there is none: null, and the transform takes Global and says so.
//  Where X has no direction in the plane (an edge along the normal) it is the engine's X laid in
//  (else its Z). The origin is the selected vertices' median, where a transform pivots.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshNormalFrame
{
    // The share of the normals' lengths their sum must keep to count as a direction: under it the
    // selection faces every way about equally (two sides of a plank, a closed ring of faces) and
    // what is left of the sum is noise, not a normal.
    public const float CancelRatio = 0.1f;

    public static View3DFrame? Of(MeshSelection selection)
    {
        var topology = selection.Topology;
        var positions = topology.Positions;
        var origin = Vector3.Zero;
        var count = 0;
        foreach (var v in selection.SelectedVertices())
        {
            if (selection.IsVertexHidden(v)) continue;
            origin += positions[v];
            count++;
        }
        if (count == 0) return null;
        origin /= count;

        var faces = Visible(selection.SelectedFaces(), selection.IsFaceHidden, topology.IsFaceUsable);
        Vector3 normal;
        Vector3 along;
        if (faces.Count > 0)
        {
            var sum = Vector3.Zero;
            var lengths = 0f;
            var largest = -1;
            var largestArea = -1f;
            foreach (var f in faces)
            {
                var n = MeshNormals.Newell(positions, topology.FaceVertices[f]);
                sum += n;
                var area = n.Length();
                lengths += area;
                if (area > largestArea)
                {
                    largestArea = area;
                    largest = f;
                }
            }
            if (!Direction(sum, lengths, out normal)) return null;
            var face = selection.Active is { Kind: MeshElementKind.Face } active && faces.Contains(active.Index) ? active.Index : largest;
            along = LongestEdge(positions, topology.FaceVertices[face], normal);
        }
        else
        {
            var edges = Visible(selection.SelectedEdges(), selection.IsEdgeHidden, _ => true);
            var around = new HashSet<int>();
            if (edges.Count > 0)
            {
                foreach (var e in edges)
                    foreach (var f in topology.EdgeFaces(e))
                        if (!selection.IsFaceHidden(f) && topology.IsFaceUsable(f)) around.Add(f);
            }
            else
            {
                var vertices = new HashSet<int>();
                foreach (var v in selection.SelectedVertices())
                    if (!selection.IsVertexHidden(v)) vertices.Add(v);
                for (var f = 0; f < topology.FaceCount; f++)
                {
                    if (selection.IsFaceHidden(f) || !topology.IsFaceUsable(f)) continue;
                    foreach (var v in topology.FaceVertices[f])
                        if (vertices.Contains(v))
                        {
                            around.Add(f);
                            break;
                        }
                }
            }
            if (!Direction(UnitSum(positions, topology, around, out var lengths), lengths, out normal)) return null;
            if (edges.Count > 0)
            {
                var edge = selection.Active is { Kind: MeshElementKind.Edge } active && edges.Contains(active.Index)
                    ? active.Index
                    : edges.MaxBy(e => Vector3.DistanceSquared(positions[topology.Edges[e].A], positions[topology.Edges[e].B]));
                var (a, b) = topology.Edges[edge];
                along = positions[b] - positions[a];
            }
            else
                along = VertexEdge(selection, positions);
        }
        return new View3DFrame(origin, Frame(normal, along));
    }

    // The rotation whose Y is normal and whose X is `along` laid into the plane across it (unit
    // normal; any along).
    public static Quaternion Frame(Vector3 normal, Vector3 along)
    {
        var x = Lay(along, normal);
        if (x == null) x = Lay(Vector3.UnitX, normal) ?? Lay(Vector3.UnitZ, normal);
        var axisX = x!.Value;
        var axisZ = Vector3.Normalize(Vector3.Cross(axisX, normal));
        var m = new Matrix4x4(
            axisX.X, axisX.Y, axisX.Z, 0f,
            normal.X, normal.Y, normal.Z, 0f,
            axisZ.X, axisZ.Y, axisZ.Z, 0f,
            0f, 0f, 0f, 1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // A vector laid into the plane across a unit normal, unit; null: (nearly) along the normal.
    private static Vector3? Lay(Vector3 v, Vector3 normal)
    {
        var length = v.Length();
        if (!(length > 1e-9f)) return null;
        var laid = v - normal * Vector3.Dot(v, normal);
        return laid.Length() > length * 1e-3f ? Vector3.Normalize(laid) : null;
    }

    private static bool Direction(Vector3 sum, float lengths, out Vector3 normal)
    {
        var length = sum.Length();
        normal = length > 0f ? sum / length : Vector3.Zero;
        return lengths > 0f && length > lengths * CancelRatio && float.IsFinite(length);
    }

    private static Vector3 UnitSum(Vector3[] positions, MeshTopology topology, IEnumerable<int> faces, out float lengths)
    {
        var sum = Vector3.Zero;
        lengths = 0f;
        foreach (var f in faces)
        {
            var n = MeshNormals.Newell(positions, topology.FaceVertices[f]);
            var length = n.Length();
            if (!(length > 0f)) continue;
            sum += n / length;
            lengths += 1f;
        }
        return sum;
    }

    // The face's longest edge that has a direction in the plane.
    private static Vector3 LongestEdge(Vector3[] positions, int[] face, Vector3 normal)
    {
        var best = Vector3.Zero;
        var bestLength = -1f;
        for (var i = 0; i < face.Length; i++)
        {
            var d = positions[face[(i + 1) % face.Length]] - positions[face[i]];
            var laid = d - normal * Vector3.Dot(d, normal);
            var length = laid.LengthSquared();
            if (length > bestLength)
            {
                bestLength = length;
                best = d;
            }
        }
        return best;
    }

    // The longest edge from the active vertex (else the first selected one).
    private static Vector3 VertexEdge(MeshSelection selection, Vector3[] positions)
    {
        var topology = selection.Topology;
        var from = selection.Active is { Kind: MeshElementKind.Vertex } active && selection.IsVertexSelected(active.Index) ? active.Index : -1;
        if (from < 0)
            foreach (var v in selection.SelectedVertices())
                if (!selection.IsVertexHidden(v))
                {
                    from = v;
                    break;
                }
        var best = Vector3.Zero;
        var bestLength = -1f;
        foreach (var (a, b) in topology.Edges)
        {
            if (a != from && b != from) continue;
            var d = a == from ? positions[b] - positions[a] : positions[a] - positions[b];
            if (d.LengthSquared() > bestLength)
            {
                bestLength = d.LengthSquared();
                best = d;
            }
        }
        return best;
    }

    private static List<int> Visible(IEnumerable<int> indices, Func<int, bool> hidden, Func<int, bool> usable)
    {
        var list = new List<int>();
        foreach (var i in indices)
            if (!hidden(i) && usable(i)) list.Add(i);
        return list;
    }
}
