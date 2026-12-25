//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Loops, rings and rows (Shift+L, Alt+L), from what is selected, as far as the mesh's quads run on:
//
//    loop    vertex and edge modes: each selected edge followed at both ends. Along an open border it
//            is the next border edge; at a vertex with four edges the one opposite, which shares no
//            face with it; at any other a sharp edge goes on in the only other sharp one (the border
//            between two planes). Else it ends there.
//    ring    the same modes: from each selected edge over the quads to their opposite sides.
//    row     face mode: quads over their opposite sides, the way two selected neighbours point; one
//            alone, or when that adds nothing, takes the active face's longer row, and its other one
//            when the longer is what is selected. The ring key goes straight to the other one.
//
//  Hidden elements end them. Whether anything changed.
//

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshSelection
{
    public bool SelectLoop() => Primary == MeshElementKind.Face ? SelectRow(across: false) : Extend(LoopOf);

    public bool SelectRing() => Primary == MeshElementKind.Face ? SelectRow(across: true) : Extend(RingOf);

    private bool Extend(Action<int, Action<int>> walk)
    {
        var before = (bool[])_vertices.Clone();
        var added = false;
        foreach (var e in SelectedEdges().ToArray())
            walk(e, next =>
            {
                if (_edges[next]) return;
                _edges[next] = added = true;
                if (Primary == MeshElementKind.Vertex) _vertices[Topology.Edges[next].A] = _vertices[Topology.Edges[next].B] = true;
            });
        if (!added) return false;
        Flush();
        DropInactive();
        RememberNew(before, ordered: false);
        Changed();
        return true;
    }

    private List<int>[]? _around;           // each vertex's edges
    private MeshTopology? _aroundOf;

    private List<int>[] Around()
    {
        if (_around != null && ReferenceEquals(_aroundOf, Topology)) return _around;
        var around = new List<int>[Topology.VertexCount];
        for (var v = 0; v < around.Length; v++) around[v] = [];
        for (var e = 0; e < Topology.Edges.Length; e++)
        {
            around[Topology.Edges[e].A].Add(e);
            around[Topology.Edges[e].B].Add(e);
        }
        _aroundOf = Topology;
        return _around = around;
    }

    private void LoopOf(int edge, Action<int> take)
    {
        var around = Around();
        foreach (var start in (int[])[Topology.Edges[edge].A, Topology.Edges[edge].B])
        {
            var (e, v) = (edge, start);
            var walked = new HashSet<int> { edge };
            while ((e = Onward(around[v], e)) >= 0 && walked.Add(e))
            {
                take(e);
                v = Topology.Edges[e].A == v ? Topology.Edges[e].B : Topology.Edges[e].A;
            }
        }
    }

    // The edge a loop goes on in at a vertex with these edges, -1: it ends.
    private int Onward(List<int> at, int edge)
    {
        var t = Topology;
        if (t.EdgeFaces(edge).Length == 1) return Only(e => t.EdgeFaces(e).Length == 1);
        if (at.Count == 4)
        {
            var opposite = Only(e => t.EdgeFaces(e).Length == 2 && !t.EdgeFaces(e).ContainsAny(t.EdgeFaces(edge)));
            if (opposite >= 0) return opposite;
        }
        return t.EdgeSharp[edge] ? Only(e => t.EdgeSharp[e]) : -1;

        int Only(Func<int, bool> fits)
        {
            var found = -1;
            foreach (var e in at)
            {
                if (e == edge || !fits(e)) continue;
                if (found >= 0) return -1;
                found = e;
            }
            return found >= 0 && !IsEdgeHidden(found) ? found : -1;
        }
    }

    private void RingOf(int edge, Action<int> take)
    {
        foreach (var first in Topology.EdgeFaces(edge).ToArray())
        {
            var (e, f) = (edge, first);
            var walked = new HashSet<int> { edge };
            while (IsRowFace(f))
            {
                e = Topology.FaceEdges[f][(Array.IndexOf(Topology.FaceEdges[f], e) + 2) % 4];
                if (IsEdgeHidden(e) || !walked.Add(e)) break;
                take(e);
                if ((f = Beyond(f, e)) < 0) break;
            }
        }
    }

    private bool IsRowFace(int f) => Topology.FaceVertices[f].Length == 4 && !IsFaceHidden(f);

    // The face over an edge that only two have, else -1.
    private int Beyond(int face, int edge)
    {
        var faces = Topology.EdgeFaces(edge);
        return faces.Length != 2 ? -1 : faces[0] == face ? faces[1] : faces[0];
    }

    // The faces from this one over its side `way` and the opposite one.
    private List<int> RowOf(int face, int way)
    {
        var row = new List<int> { face };
        var walked = new HashSet<int> { face };
        foreach (var side in (int[])[way, way + 2])
        {
            var (f, e) = (face, Topology.FaceEdges[face][side]);
            while ((f = Beyond(f, e)) >= 0 && IsRowFace(f) && walked.Add(f))
            {
                row.Add(f);
                e = Topology.FaceEdges[f][(Array.IndexOf(Topology.FaceEdges[f], e) + 2) % 4];
            }
        }
        return row;
    }

    private bool SelectRow(bool across)
    {
        var before = (bool[])_vertices.Clone();
        var added = false;
        var quads = SelectedFaces().Where(IsRowFace).ToArray();
        if (quads.Length == 0) return false;
        if (!across)
            foreach (var f in quads)
                for (var side = 0; side < 4; side++)
                {
                    if (Beyond(f, Topology.FaceEdges[f][side]) is not (>= 0 and var g) || Array.BinarySearch(quads, g) < 0) continue;
                    foreach (var of in RowOf(f, side % 2))
                    {
                        added |= !_faces[of];
                        _faces[of] = true;
                    }
                }
        if (!added)
        {
            var from = Active.Kind == MeshElementKind.Face && Array.BinarySearch(quads, Active.Index) >= 0 ? Active.Index : quads[0];
            var (one, two) = (RowOf(from, 0), RowOf(from, 1));
            if (two.Count > one.Count) (one, two) = (two, one);
            var row = Is(one) || (across && !Is(two)) ? two : one;
            if (Is(row)) return false;
            Array.Clear(_faces);
            foreach (var f in row) _faces[f] = true;
        }
        Flush();
        DropInactive();
        RememberNew(before, ordered: false);
        Changed();
        return true;

        bool Is(List<int> row) => row.Count == FaceCount && row.TrueForAll(f => _faces[f]);
    }
}
