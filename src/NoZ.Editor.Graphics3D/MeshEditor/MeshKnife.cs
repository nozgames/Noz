//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife (K in the mesh editor; the modal tool is MeshEditor.Knife.cs, applying it is
//  MeshOps.Knife): a chain of cut points across faces, checked as it is built, then written into
//  a MeshEdit as one edit. Plain logic on a MeshTopology (and the selection, for what is hidden),
//  testable without the editor.
//
//    points      each cut point is an existing vertex or a point on an edge (MeshKnifePoint: the
//                edge's ends, lower index first, and the share t of the way from the first);
//                there are no points inside faces. A point on an edge within EndTolerance of an
//                end is that vertex; one within SameTolerance of a point already placed on that
//                edge is that point (so a chain can come back to its own points).
//    segments    each point after the first is joined to the one before by a segment across a
//                face both are on (as the faces are so far: a face an earlier segment split is
//                two faces). The segment splits that face in two along it. Invalid, and refused:
//                the points are the same, they don't share a face that isn't hidden, they are
//                already joined by an edge or both lie on one edge (a split would leave a face
//                with fewer than 3 corners), or the segment would leave the face (a concave
//                n-gon). A point can't be on a hidden vertex or edge, nor only on hidden faces.
//                Two points on more than one shared face (rare): the face nearest the segment's
//                middle (its plane) is cut.
//    edge points split their edge in every face that has it, the hidden ones and those the chain
//                never crosses too (the neighbours gain the vertex, so the mesh stays watertight);
//                several points on one edge go along it in order.
//    applying    (Apply, on a MeshEdit of the same mesh) new vertices for the edge points at
//                0.1 mm (AddVertexBetween: skin weights interpolated from the edge's ends by t);
//                every face that changed takes its pieces: the piece with the face's first corner
//                keeps the face (starting at that corner), the others are new faces right after
//                it, all with its gradient, smooth flag and group; corners keep their tones, an
//                edge point's tone is its edge ends' in that face, interpolated by t (to 0.001).
//                A sharp edge split stays sharp in every part. The cut edges are selected after,
//                as Blender's knife leaves them.
//
//  Removing the last point (Backspace, Ctrl+Z while cutting) replays the chain without it.
//
//  MeshKnifeSnapper finds the point under the cursor: the nearest vertex within the vertex
//  distance, else the nearest point on an edge within the edge distance (on that edge where the
//  cursor is nearest it on screen); only what is shown (hidden elements never; without X-ray only
//  what the surface doesn't hide: a ray from the eye to the exact point hits nothing first but
//  the faces the point is on, MeshRayTree over the faces that aren't hidden). The element found
//  is held while the cursor moves on until another is nearer by the hold (Snap's holdPixels).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// A cut point: a vertex, or a point on the edge A-B (A < B) a share T of the way from A.
public readonly record struct MeshKnifePoint(int Vertex, int A, int B, float T)
{
    public static MeshKnifePoint OnVertex(int vertex) => new(vertex, -1, -1, 0f);

    public static MeshKnifePoint OnEdge(int a, int b, float t) => a <= b ? new(-1, a, b, t) : new(-1, b, a, 1f - t);

    public bool IsVertex => Vertex >= 0;

    public override string ToString() => IsVertex
        ? $"vertex {Vertex}"
        : FormattableString.Invariant($"edge {A}-{B} at {T:0.####}");
}

public sealed class MeshKnife
{
    public const float EndTolerance = 1e-4f;
    public const float SameTolerance = 1e-4f;

    private readonly record struct EdgeNode(int A, int B, float T, Vector3 Position);

    // Where a point is: an existing node (a vertex, or an edge point placed before), or a new
    // point on edge A-B at T.
    private readonly record struct Located(int Node, int A, int B, float T)
    {
        public bool IsNew => Node < 0;
    }

    // A piece holding a located point: face f's piece k, the point's index in its loop (a new
    // point: the index of the corner it goes after).
    private readonly record struct Holder(int Face, int Piece, int Index);

    private readonly MeshTopology _topology;
    private readonly MeshSelection? _selection;
    private readonly List<int>[] _vertexFaces;
    private readonly List<EdgeNode> _nodes = [];
    private readonly Dictionary<int, List<List<int>>> _pieces = [];
    private readonly List<MeshKnifePoint> _points = [];
    private readonly List<int> _chain = [];
    private readonly List<(int From, int To, int Face)> _segments = [];
    private readonly List<Holder> _holders = [];
    private readonly List<Holder> _lastHolders = [];

    public MeshKnife(MeshTopology topology, MeshSelection? selection = null)
    {
        _topology = topology;
        _selection = selection;
        _vertexFaces = new List<int>[topology.VertexCount];
        for (var v = 0; v < _vertexFaces.Length; v++) _vertexFaces[v] = [];
        for (var f = 0; f < topology.FaceCount; f++)
            foreach (var v in topology.FaceVertices[f])
                if ((uint)v < (uint)_vertexFaces.Length) _vertexFaces[v].Add(f);
    }

    public MeshTopology Topology => _topology;
    public IReadOnlyList<MeshKnifePoint> Points => _points;
    public int PointCount => _points.Count;
    public int SegmentCount => _segments.Count;
    // Changes whenever a point is added or removed (the snapper's cache).
    public int Revision { get; private set; }

    // ---- points ----

    // An edge point at an end is that vertex; t kept in 0..1.
    public static MeshKnifePoint Normalize(MeshKnifePoint point)
    {
        if (point.IsVertex) return point;
        if (point.T <= EndTolerance) return MeshKnifePoint.OnVertex(point.A);
        if (point.T >= 1f - EndTolerance) return MeshKnifePoint.OnVertex(point.B);
        return point;
    }

    public Vector3 Position(MeshKnifePoint point)
    {
        point = Normalize(point);
        var p = _topology.Positions;
        return point.IsVertex ? p[point.Vertex] : EdgePosition(point.A, point.B, point.T);
    }

    // On an edge, at 0.1 mm (as the file will have it).
    private Vector3 EdgePosition(int a, int b, float t)
    {
        var p = Vector3.Lerp(_topology.Positions[a], _topology.Positions[b], t);
        return new Vector3(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
    }

    private int VertexCount => _topology.VertexCount;
    private Vector3 NodePosition(int node) => node < VertexCount ? _topology.Positions[node] : _nodes[node - VertexCount].Position;

    // The placed points' positions (the last one last), and the segments between them.
    public Vector3 PointPosition(int index) => NodePosition(_chain[index]);
    public (Vector3 A, Vector3 B) SegmentPosition(int index) => (NodePosition(_segments[index].From), NodePosition(_segments[index].To));

    // The placed edge points (new vertices to be), for snapping to them like vertices.
    public int EdgePointCount => _nodes.Count;
    public MeshKnifePoint EdgePoint(int index) => MeshKnifePoint.OnEdge(_nodes[index].A, _nodes[index].B, _nodes[index].T);
    public Vector3 EdgePointPosition(int index) => _nodes[index].Position;

    // ---- checking and adding ----

    // Why a point can't come next (null: it can).
    public string? Check(MeshKnifePoint point) => Check(point, out _, out _, out _);

    public string? Add(MeshKnifePoint point)
    {
        var reason = Check(point, out var located, out var face, out var piece);
        if (reason != null) return reason;
        point = Normalize(point);
        var node = located.Node;
        if (located.IsNew)
        {
            node = VertexCount + _nodes.Count;
            _nodes.Add(new EdgeNode(located.A, located.B, located.T, EdgePosition(located.A, located.B, located.T)));
            // Into every piece that has that part of the edge: the hidden faces' too.
            Holders(located, _holders, visibleOnly: false);
            foreach (var h in _holders) Pieces(h.Face)[h.Piece].Insert(h.Index + 1, node);
        }
        if (_chain.Count > 0)
        {
            var last = _chain[^1];
            var loop = Pieces(face)[piece];
            var i = loop.IndexOf(last);
            var j = loop.IndexOf(node);
            var (lo, hi) = i < j ? (i, j) : (j, i);
            var inner = loop.GetRange(lo, hi - lo + 1);
            var outer = loop.GetRange(hi, loop.Count - hi);
            outer.AddRange(loop.GetRange(0, lo + 1));
            Pieces(face)[piece] = inner;
            Pieces(face).Add(outer);
            _segments.Add((last, node, face));
        }
        _chain.Add(node);
        _points.Add(point);
        Revision++;
        return null;
    }

    // The last point off (and its segment, and its edge point if nothing else uses it): the
    // chain without it, replayed.
    public bool RemoveLast()
    {
        if (_points.Count == 0) return false;
        var points = _points.GetRange(0, _points.Count - 1);
        Clear();
        foreach (var p in points) Add(p);
        Revision++;
        return true;
    }

    public void Clear()
    {
        _nodes.Clear();
        _pieces.Clear();
        _points.Clear();
        _chain.Clear();
        _segments.Clear();
        Revision++;
    }

    private string? Check(MeshKnifePoint point, out Located located, out int face, out int piece)
    {
        located = default;
        face = piece = -1;
        point = Normalize(point);
        var t = _topology;
        if (point.IsVertex)
        {
            if (point.Vertex >= t.VertexCount) return $"there is no vertex {point.Vertex}";
            if (_selection?.IsVertexHidden(point.Vertex) == true) return $"vertex {point.Vertex} is hidden";
            located = new Located(point.Vertex, -1, -1, 0f);
        }
        else
        {
            if (point.A < 0 || point.B >= t.VertexCount || !float.IsFinite(point.T)) return $"there is no {point}";
            var edge = t.FindEdge(point.A, point.B);
            if (edge < 0) return $"there is no edge {point.A}-{point.B}";
            if (_selection?.IsEdgeHidden(edge) == true) return $"edge {point.A}-{point.B} is hidden";
            located = Locate(point);
        }

        Holders(located, _holders, visibleOnly: true);
        if (_holders.Count == 0)
        {
            Holders(located, _holders, visibleOnly: false);
            return _holders.Count > 0 ? $"{point} is only on hidden faces" : $"{point} is on no face";
        }
        if (_chain.Count == 0) return null;

        var last = _chain[^1];
        if (!located.IsNew && located.Node == last) return "that is the last point";
        var from = NodePosition(last);
        var to = located.IsNew ? EdgePosition(located.A, located.B, located.T) : NodePosition(located.Node);
        if (Vector3.DistanceSquared(from, to) < 1e-12f) return "it is where the last point is";

        Holders(new Located(last, -1, -1, 0f), _lastHolders, visibleOnly: true);
        string? reason = null;
        var best = float.MaxValue;
        var middle = (from + to) * 0.5f;
        foreach (var h in _holders)
            foreach (var g in _lastHolders)
            {
                if (g.Face != h.Face || g.Piece != h.Piece) continue;
                var loop = Pieces(h.Face, readOnly: true)[h.Piece];
                var n = loop.Count + (located.IsNew ? 1 : 0);
                var i = g.Index;
                var j = h.Index;
                if (located.IsNew)
                {
                    j = h.Index + 1;
                    if (i > h.Index) i++;
                }
                var d = Math.Abs(i - j);
                if (d == 1 || d == n - 1)
                {
                    reason ??= located.IsNew ? "the cut would run along an edge" : "they are already joined by an edge";
                    continue;
                }
                if (!InsideFace(loop, located, h.Index, last, from, to, out var distance))
                {
                    reason ??= $"the cut would leave face {h.Face}";
                    continue;
                }
                if (distance < best || (distance == best && h.Face < face))
                {
                    best = distance;
                    face = h.Face;
                    piece = h.Piece;
                }
            }
        if (face >= 0) return null;
        if (reason != null) return reason;
        // Only a hidden face between them?
        Holders(located, _holders, visibleOnly: false);
        Holders(new Located(last, -1, -1, 0f), _lastHolders, visibleOnly: false);
        foreach (var h in _holders)
            foreach (var g in _lastHolders)
                if (g.Face == h.Face && g.Piece == h.Piece) return "the face between them is hidden";
        return "it doesn't share a face with the last point";
    }

    // An edge point: one placed there already, else a new one.
    private Located Locate(MeshKnifePoint point)
    {
        for (var i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            if (n.A == point.A && n.B == point.B && MathF.Abs(n.T - point.T) <= SameTolerance)
                return new Located(VertexCount + i, -1, -1, 0f);
        }
        return new Located(-1, point.A, point.B, point.T);
    }

    // The node's place along edge a-b (0 at a, 1 at b), or NaN when it isn't on it.
    private float Param(int node, int a, int b)
    {
        if (node == a) return 0f;
        if (node == b) return 1f;
        if (node < VertexCount) return float.NaN;
        var n = _nodes[node - VertexCount];
        return n.A == a && n.B == b ? n.T : float.NaN;
    }

    private (int A, int B) NodeEdge(int node) => node < VertexCount ? (-1, -1) : (_nodes[node - VertexCount].A, _nodes[node - VertexCount].B);

    // The faces' pieces now (an untouched face: its own loop; readOnly doesn't make it a piece).
    private List<List<int>> Pieces(int face, bool readOnly = false)
    {
        if (_pieces.TryGetValue(face, out var pieces)) return pieces;
        pieces = [[.. _topology.FaceVertices[face]]];
        if (!readOnly) _pieces[face] = pieces;
        return pieces;
    }

    private bool IsFaceHidden(int face) => _selection?.IsFaceHidden(face) == true;

    // Every piece holding a point (a node: having it; a new edge point: having the part of its
    // edge it is on).
    private void Holders(Located located, List<Holder> result, bool visibleOnly)
    {
        result.Clear();
        int a, b;
        if (!located.IsNew)
        {
            if (located.Node < VertexCount)
            {
                foreach (var f in _vertexFaces[located.Node])
                {
                    if (visibleOnly && IsFaceHidden(f)) continue;
                    var pieces = Pieces(f, readOnly: true);
                    for (var k = 0; k < pieces.Count; k++)
                        if (pieces[k].IndexOf(located.Node) is var at and >= 0) result.Add(new Holder(f, k, at));
                }
                return;
            }
            (a, b) = NodeEdge(located.Node);
        }
        else
            (a, b) = (located.A, located.B);
        var edge = _topology.FindEdge(a, b);
        if (edge < 0) return;
        foreach (var f in _topology.EdgeFaces(edge))
        {
            if (visibleOnly && IsFaceHidden(f)) continue;
            var pieces = Pieces(f, readOnly: true);
            for (var k = 0; k < pieces.Count; k++)
            {
                var loop = pieces[k];
                if (!located.IsNew)
                {
                    if (loop.IndexOf(located.Node) is var at and >= 0) result.Add(new Holder(f, k, at));
                    continue;
                }
                for (var i = 0; i < loop.Count; i++)
                {
                    var pa = Param(loop[i], a, b);
                    var pb = Param(loop[(i + 1) % loop.Count], a, b);
                    if (float.IsNaN(pa) || float.IsNaN(pb)) continue;
                    if (located.T > MathF.Min(pa, pb) && located.T < MathF.Max(pa, pb))
                    {
                        result.Add(new Holder(f, k, i));
                        break;
                    }
                }
            }
        }
    }

    // Whether the segment from..to stays inside the piece (seen in its plane: its middle inside,
    // and it crosses none of the piece's sides but at its own ends); distance: its middle's
    // distance to the piece's plane (to choose between faces).
    private bool InsideFace(List<int> loop, Located located, int insertAfter, int last, Vector3 from, Vector3 to, out float distance)
    {
        var corners = new List<(int Node, Vector3 Position)>(loop.Count + 1);
        for (var i = 0; i < loop.Count; i++)
        {
            corners.Add((loop[i], NodePosition(loop[i])));
            if (located.IsNew && i == insertAfter) corners.Add((-1, to));
        }
        var normal = Vector3.Zero;
        var centre = Vector3.Zero;
        for (var i = 0; i < corners.Count; i++)
        {
            var p = corners[i].Position;
            var q = corners[(i + 1) % corners.Count].Position;
            normal += new Vector3((p.Y - q.Y) * (p.Z + q.Z), (p.Z - q.Z) * (p.X + q.X), (p.X - q.X) * (p.Y + q.Y));
            centre += p;
        }
        centre /= corners.Count;
        var middle = (from + to) * 0.5f;
        distance = 0f;
        if (normal.LengthSquared() < 1e-24f) return true;
        normal = Vector3.Normalize(normal);
        distance = MathF.Abs(Vector3.Dot(middle - centre, normal));
        var helper = MathF.Abs(normal.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
        var u = Vector3.Normalize(Vector3.Cross(helper, normal));
        var w = Vector3.Cross(normal, u);
        Vector2 Flat(Vector3 p) => new(Vector3.Dot(p - centre, u), Vector3.Dot(p - centre, w));

        var target = located.IsNew ? -1 : located.Node;
        var a = Flat(from);
        var b = Flat(to);
        var m = (a + b) * 0.5f;
        var inside = false;
        for (var i = 0; i < corners.Count; i++)
        {
            var (pn, p3) = corners[i];
            var (qn, q3) = corners[(i + 1) % corners.Count];
            var p = Flat(p3);
            var q = Flat(q3);
            if ((p.Y > m.Y) != (q.Y > m.Y) && m.X < p.X + (m.Y - p.Y) / (q.Y - p.Y) * (q.X - p.X)) inside = !inside;
            // A side touching either end of the segment can't cross it but there.
            if (pn == last || qn == last || pn == target || qn == target) continue;
            if (Crosses(a, b, p, q)) return false;
        }
        return inside;
    }

    private static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Cross(c, d, a);
        var d2 = Cross(c, d, b);
        var d3 = Cross(a, b, c);
        var d4 = Cross(a, b, d);
        return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0)) && d1 != 0 && d2 != 0 && d3 != 0 && d4 != 0;
    }

    // ---- applying ----

    // The chain written into an edit of the same mesh (its working ids are the topology's); the
    // message for the log.
    public string Apply(MeshEdit m)
    {
        if (m.VertexCount < VertexCount || m.FaceCount < _topology.FaceCount) throw new ArgumentException("the edit isn't of the knife's mesh", nameof(m));
        var vertexOf = new int[VertexCount + _nodes.Count];
        for (var v = 0; v < VertexCount; v++) vertexOf[v] = v;
        for (var i = 0; i < _nodes.Count; i++)
        {
            var n = _nodes[i];
            vertexOf[VertexCount + i] = m.AddVertexBetween(n.A, n.B, n.T, n.Position);
        }

        var newFaces = 0;
        foreach (var face in _pieces.Keys.Order())
        {
            var pieces = _pieces[face];
            var original = _topology.FaceVertices[face];
            var tones = m.CornerTones(face);
            float Tone(int node)
            {
                if (node < VertexCount) return tones[Array.IndexOf(original, node)];
                var n = _nodes[node - VertexCount];
                var ta = tones[Array.IndexOf(original, n.A)];
                var tb = tones[Array.IndexOf(original, n.B)];
                return ta == tb ? ta : MeshFile.RoundTone(ta + (tb - ta) * n.T);
            }
            // The piece with the face's first corner keeps it, starting there.
            var keep = 0;
            for (var k = 0; k < pieces.Count; k++)
                if (pieces[k].Contains(original[0])) { keep = k; break; }
            var first = pieces[keep];
            var start = first.IndexOf(original[0]);
            List<int> rotated = [.. first.Skip(start), .. first.Take(start)];
            var ordered = new List<List<int>> { rotated };
            for (var k = 0; k < pieces.Count; k++)
                if (k != keep) ordered.Add(pieces[k]);
            (int[] Vertices, float[] Tones) Face(List<int> loop) => ([.. loop.Select(n => vertexOf[n])], [.. loop.Select(Tone)]);
            var (vertices, cornerTones) = Face(ordered[0]);
            m.SetFace(face, vertices, cornerTones);
            // AddFace puts each right after the face: last first, so they follow in order.
            for (var k = ordered.Count - 1; k >= 1; k--)
            {
                var (v, t) = Face(ordered[k]);
                m.AddFace(face, v, t);
                newFaces++;
            }
        }

        // A sharp edge split: every part sharp.
        foreach (var (a, b) in _nodes.Select(n => (n.A, n.B)).Distinct())
        {
            if (!m.IsSharp(a, b)) continue;
            m.SetSharp(a, b, false);
            var along = new List<int> { a };
            along.AddRange(Enumerable.Range(0, _nodes.Count).Where(i => _nodes[i].A == a && _nodes[i].B == b).OrderBy(i => _nodes[i].T).Select(i => vertexOf[VertexCount + i]));
            along.Add(b);
            for (var i = 0; i + 1 < along.Count; i++) m.SetSharp(along[i], along[i + 1], true);
        }

        foreach (var (from, to, _) in _segments) m.SelectEdge(vertexOf[from], vertexOf[to]);
        return $"knife: {_segments.Count} cuts, {_nodes.Count} new vertices, {newFaces} new faces";
    }
}

// The point under the cursor for the knife (the editor's marker).
public readonly record struct MeshKnifeSnap(MeshKnifePoint Point, Vector3 Position, bool OnVertex)
{
    public bool IsEdge => !OnVertex;
}

// The marker's search. A mouse move on a dense mesh (a generated one being cleaned up: 50k faces)
// looks only near the cursor: the shown vertices and edges are projected once a view (a change of
// the view, its size or the edge reach rebuilds it) into a grid of CellPixels cells, each listing
// the vertices in it and the edges crossing its box (an edge over more than LongEdgeCells cells is
// looked at on every move instead). Without X-ray a candidate shows when nothing of the surface
// but its own faces is between it and the eye (a ray through MeshRayTree to its exact place: the
// 0.1 mm the cut rounds an edge point to can put it a hair behind its own faces, which a grazing
// ray would call hidden); nearest first, at most OcclusionTests rays a move: past that (the
// cursor over a part the surface hides) there is no marker.
public sealed class MeshKnifeSnapper
{
    public const float CellPixels = 32f;
    public const int LongEdgeCells = 64;
    public const int OcclusionTests = 64;

    private readonly MeshTopology _topology;
    private readonly MeshSelection? _selection;
    private readonly bool[] _onFace;
    private readonly int[] _vertexFaceStart;
    private readonly int[] _vertexFaces;
    private MeshRayTree? _tree;
    private float _eps;
    private float _reach;

    // The grid of one view.
    private bool _built;
    private Matrix4x4 _builtViewProjection;
    private Vector2 _builtPixels;
    private float _builtMargin;
    private int _columns;
    private int _rows;
    private readonly Vector2[] _vertexPixel;
    private int[] _vertexCellStart = [];
    private int[] _vertexCellItems = [];
    private readonly Vector2[] _edgeA;
    private readonly Vector2[] _edgeB;
    private readonly int[] _edgeStamp;
    private int _stamp;
    private int[] _edgeCellStart = [];
    private int[] _edgeCellItems = [];
    private readonly List<int> _longEdges = [];
    private readonly List<(float Distance, int Index)> _candidates = [];

    public MeshKnifeSnapper(MeshTopology topology, MeshSelection? selection)
    {
        _topology = topology;
        _selection = selection;
        _onFace = new bool[topology.VertexCount];
        _vertexFaceStart = new int[topology.VertexCount + 1];
        for (var f = 0; f < topology.FaceCount; f++)
            foreach (var v in topology.FaceVertices[f])
                if ((uint)v < (uint)_onFace.Length)
                {
                    _onFace[v] = true;
                    _vertexFaceStart[v + 1]++;
                }
        for (var v = 0; v < topology.VertexCount; v++) _vertexFaceStart[v + 1] += _vertexFaceStart[v];
        _vertexFaces = new int[_vertexFaceStart[topology.VertexCount]];
        var fill = (int[])_vertexFaceStart.Clone();
        for (var f = 0; f < topology.FaceCount; f++)
            foreach (var v in topology.FaceVertices[f])
                if ((uint)v < (uint)_onFace.Length) _vertexFaces[fill[v]++] = f;
        _vertexPixel = new Vector2[topology.VertexCount];
        _edgeA = new Vector2[topology.Edges.Length];
        _edgeB = new Vector2[topology.Edges.Length];
        _edgeStamp = new int[topology.Edges.Length];
    }

    // Grid rebuilds so far (tests: a move doesn't rebuild, a view change does).
    public int Builds { get; private set; }
    // The last snap's outcome (vertex, edge, none, budget: past OcclusionTests) and its occlusion rays.
    public string LastOutcome { get; private set; } = "";
    public int LastTests { get; private set; }

    // The nearest shown vertex (or placed edge point) within vertexRadius view pixels, else the
    // nearest shown point on a shown edge within edgeRadius; null when there is none. seeThrough
    // (X-ray): what the surface hides counts too. holdPixels: the element the last snap found is
    // kept while it is still shown and no other is nearer by more than that (a vertex up to that
    // much past vertexRadius too), so a cursor between two candidates doesn't flip between them
    // pixel by pixel; 0 (and Forget) snaps afresh.
    public MeshKnifeSnap? Snap(MeshKnife knife, in View3DTransformView view, Vector2 cursor, float vertexRadius, float edgeRadius, bool seeThrough, float holdPixels = 0f)
    {
        var snap = SnapCore(knife, view, cursor, vertexRadius, edgeRadius, seeThrough, MathF.Max(0f, holdPixels), out var outcome, out var tests, out var held);
        LastOutcome = outcome;
        LastTests = tests;
        _held = held;
        return snap;
    }

    // The next snap starts afresh (no element held).
    public void Forget() => _held = default;

    // What a snap found, to hold on to: a vertex, a placed edge point (its edge and share), an edge.
    private readonly record struct Held(int Kind, int Index, int A, int B, float T)
    {
        public const int None = 0, Vertex = 1, EdgePoint = 2, Edge = 3;
    }

    private Held _held;

    private MeshKnifeSnap? SnapCore(MeshKnife knife, in View3DTransformView view, Vector2 cursor, float vertexRadius, float edgeRadius, bool seeThrough,
        float hold, out string outcome, out int tests, out Held held)
    {
        outcome = "none";
        held = default;
        var t = _topology;
        Build(view, MathF.Max(vertexRadius + hold, edgeRadius));
        tests = 0;
        var candidates = _candidates;
        candidates.Clear();

        // Vertices: the cells the radius reaches (the one held a little farther).
        var holdVertex = _held.Kind == Held.Vertex ? _held.Index : -1;
        var holdPoint = -1;
        if (_held.Kind == Held.EdgePoint)
            for (var i = 0; i < knife.EdgePointCount; i++)
            {
                var p = knife.EdgePoint(i);
                if (p.A == _held.A && p.B == _held.B && MathF.Abs(p.T - _held.T) <= MeshKnife.SameTolerance) holdPoint = -1 - i;
            }
        var heldIndex = holdVertex >= 0 ? holdVertex : holdPoint;
        Cells(cursor, vertexRadius + hold, out var x0, out var y0, out var x1, out var y1);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var cell = y * _columns + x;
                for (var i = _vertexCellStart[cell]; i < _vertexCellStart[cell + 1]; i++)
                {
                    var v = _vertexCellItems[i];
                    var d = Vector2.Distance(_vertexPixel[v], cursor);
                    if (d <= vertexRadius || (v == heldIndex && d <= vertexRadius + hold)) candidates.Add((d, v));
                }
            }
        for (var i = 0; i < knife.EdgePointCount; i++)
        {
            if (!view.Project(knife.EdgePointPosition(i), out var p) || !InView(p, view.Pixels)) continue;
            var d = Vector2.Distance(p, cursor);
            if (d <= vertexRadius || (-1 - i == heldIndex && d <= vertexRadius + hold)) candidates.Add((d, -1 - i));
        }
        candidates.Sort(ByDistance);
        var pick = Pick(knife, view, candidates, heldIndex, hold, seeThrough, edges: false, ref tests);
        if (pick == PickBudget)
        {
            outcome = "budget";
            return null;
        }
        if (pick >= 0)
        {
            var index = candidates[pick].Index;
            outcome = "vertex";
            if (index >= 0)
            {
                held = new Held(Held.Vertex, index, -1, -1, 0f);
                return new MeshKnifeSnap(MeshKnifePoint.OnVertex(index), t.Positions[index], true);
            }
            var point = knife.EdgePoint(-1 - index);
            held = new Held(Held.EdgePoint, -1, point.A, point.B, point.T);
            return new MeshKnifeSnap(point, knife.EdgePointPosition(-1 - index), true);
        }

        // Edges: the cells the radius reaches, each edge once, and the long ones.
        candidates.Clear();
        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_edgeStamp);
            _stamp = 1;
        }
        Cells(cursor, edgeRadius, out x0, out y0, out x1, out y1);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var cell = y * _columns + x;
                for (var i = _edgeCellStart[cell]; i < _edgeCellStart[cell + 1]; i++)
                    AddEdge(_edgeCellItems[i], cursor, edgeRadius);
            }
        foreach (var e in _longEdges) AddEdge(e, cursor, edgeRadius);
        candidates.Sort(ByDistance);
        _cursor = cursor;
        pick = Pick(knife, view, candidates, _held.Kind == Held.Edge ? _held.Index : int.MinValue, hold, seeThrough, edges: true, ref tests);
        if (pick == PickBudget)
        {
            outcome = "budget";
            return null;
        }
        if (pick < 0) return null;
        var edge = candidates[pick].Index;
        var found = _edgePoint;
        outcome = found.IsVertex ? "edgeend" : "edge";
        held = new Held(Held.Edge, edge, -1, -1, 0f);
        return new MeshKnifeSnap(found, knife.Position(found), found.IsVertex);
    }

    private const int PickBudget = -2;
    private Vector2 _cursor;
    private MeshKnifePoint _edgePoint;

    // The candidate a snap takes (an index into the sorted candidates; -1 none, PickBudget past
    // OcclusionTests): the nearest shown, unless the held one is shown and none is nearer than it
    // by more than hold.
    private int Pick(MeshKnife knife, in View3DTransformView view, List<(float Distance, int Index)> sorted, int heldIndex, float hold, bool seeThrough, bool edges, ref int tests)
    {
        var heldAt = -1;
        for (var i = 0; i < sorted.Count; i++)
            if (sorted[i].Index == heldIndex)
            {
                heldAt = i;
                break;
            }
        if (heldAt >= 0)
        {
            // Only one nearer by more than hold takes it from the held one.
            var limit = sorted[heldAt].Distance - hold;
            for (var i = 0; i < heldAt && sorted[i].Distance < limit; i++)
            {
                var shown = Shown(knife, view, sorted[i].Index, seeThrough, edges, ref tests);
                if (shown < 0) return PickBudget;
                if (shown > 0) return i;
            }
            var heldShown = Shown(knife, view, sorted[heldAt].Index, seeThrough, edges, ref tests);
            if (heldShown < 0) return PickBudget;
            if (heldShown > 0) return heldAt;
        }
        for (var i = 0; i < sorted.Count; i++)
        {
            if (i == heldAt) continue;
            if (heldAt >= 0 && i < heldAt && sorted[i].Distance < sorted[heldAt].Distance - hold) continue;     // tested above
            var shown = Shown(knife, view, sorted[i].Index, seeThrough, edges, ref tests);
            if (shown < 0) return PickBudget;
            if (shown > 0) return i;
        }
        return -1;
    }

    // Whether a candidate shows: 1 yes, 0 no, -1 past the occlusion budget. An edge's point under
    // the cursor is found here (_edgePoint): where the cursor is nearest the edge on screen, the
    // ray through that pixel meeting the edge (so the marker sits where the edge shows, in
    // perspective too).
    private int Shown(MeshKnife knife, in View3DTransformView view, int index, bool seeThrough, bool edges, ref int tests)
    {
        var t = _topology;
        Vector3 exact;
        ReadOnlySpan<int> own;
        if (edges)
        {
            var (a, b) = t.Edges[index];
            var pa = t.Positions[a];
            var axis = t.Positions[b] - pa;
            var length = axis.Length();
            if (length < 1e-9f) return 0;
            var (origin, direction) = view.Ray(Closest(_cursor, _edgeA[index], _edgeB[index]));
            if (!View3DTransformMath.RayRay(pa, axis / length, origin, direction, out var along)) along = 0f;
            var share = Math.Clamp(along / length, 0f, 1f);
            _edgePoint = MeshKnife.Normalize(MeshKnifePoint.OnEdge(a, b, share));
            exact = pa + axis * share;
            own = t.EdgeFaces(index);
        }
        else if (index >= 0)
        {
            exact = t.Positions[index];
            own = VertexFaces(index);
        }
        else
        {
            var point = knife.EdgePoint(-1 - index);
            exact = Vector3.Lerp(t.Positions[point.A], t.Positions[point.B], point.T);
            var edge = t.FindEdge(point.A, point.B);
            own = edge >= 0 ? t.EdgeFaces(edge) : [];
        }
        if (seeThrough) return 1;
        if (++tests > OcclusionTests) return -1;
        return IsShown(exact, own, view) ? 1 : 0;
    }

    private ReadOnlySpan<int> VertexFaces(int v) => _vertexFaces.AsSpan(_vertexFaceStart[v], _vertexFaceStart[v + 1] - _vertexFaceStart[v]);

    private static int ByDistance((float Distance, int Index) x, (float Distance, int Index) y) =>
        x.Distance != y.Distance ? x.Distance.CompareTo(y.Distance) : x.Index.CompareTo(y.Index);

    private void AddEdge(int e, Vector2 cursor, float radius)
    {
        if (_edgeStamp[e] == _stamp) return;
        _edgeStamp[e] = _stamp;
        var d = Vector2.Distance(cursor, Closest(cursor, _edgeA[e], _edgeB[e]));
        if (d <= radius) _candidates.Add((d, e));
    }

    // The grid cells a box of radius r round p covers (clamped to the grid).
    private void Cells(Vector2 p, float r, out int x0, out int y0, out int x1, out int y1)
    {
        x0 = Math.Clamp((int)MathF.Floor((p.X - r) / CellPixels), 0, _columns - 1);
        y0 = Math.Clamp((int)MathF.Floor((p.Y - r) / CellPixels), 0, _rows - 1);
        x1 = Math.Clamp((int)MathF.Floor((p.X + r) / CellPixels), 0, _columns - 1);
        y1 = Math.Clamp((int)MathF.Floor((p.Y + r) / CellPixels), 0, _rows - 1);
    }

    // The grid for this view (nothing when it is the one built). margin: how far outside the view
    // an edge can be and still be within reach of a cursor inside it.
    private void Build(in View3DTransformView view, float margin)
    {
        if (_built && _builtViewProjection == view.ViewProjection && _builtPixels == view.Pixels && _builtMargin >= margin) return;
        _built = true;
        _builtViewProjection = view.ViewProjection;
        _builtPixels = view.Pixels;
        _builtMargin = margin;
        Builds++;
        var t = _topology;
        _columns = Math.Max(1, (int)MathF.Ceiling(view.Pixels.X / CellPixels));
        _rows = Math.Max(1, (int)MathF.Ceiling(view.Pixels.Y / CellPixels));
        var cells = _columns * _rows;

        // Vertices: shown ones in the view, a cell each (counted, then placed).
        var vertexCell = new int[t.VertexCount];
        _vertexCellStart = new int[cells + 1];
        for (var v = 0; v < t.VertexCount; v++)
        {
            vertexCell[v] = -1;
            if (!_onFace[v] || _selection?.IsVertexHidden(v) == true) continue;
            if (!view.Project(t.Positions[v], out var p) || !InView(p, view.Pixels)) continue;
            _vertexPixel[v] = p;
            var cell = Math.Min((int)(p.Y / CellPixels), _rows - 1) * _columns + Math.Min((int)(p.X / CellPixels), _columns - 1);
            vertexCell[v] = cell;
            _vertexCellStart[cell + 1]++;
        }
        for (var c = 0; c < cells; c++) _vertexCellStart[c + 1] += _vertexCellStart[c];
        _vertexCellItems = new int[_vertexCellStart[cells]];
        var fill = (int[])_vertexCellStart.Clone();
        for (var v = 0; v < t.VertexCount; v++)
            if (vertexCell[v] >= 0) _vertexCellItems[fill[vertexCell[v]]++] = v;

        // Edges: shown ones that come within margin of the view, in every cell their box covers.
        _longEdges.Clear();
        var boxes = new (int X0, int Y0, int X1, int Y1)[t.Edges.Length];
        _edgeCellStart = new int[cells + 1];
        for (var e = 0; e < t.Edges.Length; e++)
        {
            boxes[e] = (0, 0, -1, -1);
            if (_selection?.IsEdgeHidden(e) == true) continue;
            var (a, b) = t.Edges[e];
            if (!View3D.ProjectSegment(view.ViewProjection, view.Pixels, t.Positions[a], t.Positions[b], out var pa, out var pb)) continue;
            _edgeA[e] = pa;
            _edgeB[e] = pb;
            var min = Vector2.Min(pa, pb);
            var max = Vector2.Max(pa, pb);
            if (max.X < -margin || max.Y < -margin || min.X > view.Pixels.X + margin || min.Y > view.Pixels.Y + margin) continue;
            var box = (
                Math.Clamp((int)MathF.Floor(min.X / CellPixels), 0, _columns - 1),
                Math.Clamp((int)MathF.Floor(min.Y / CellPixels), 0, _rows - 1),
                Math.Clamp((int)MathF.Floor(max.X / CellPixels), 0, _columns - 1),
                Math.Clamp((int)MathF.Floor(max.Y / CellPixels), 0, _rows - 1));
            if ((box.Item3 - box.Item1 + 1) * (box.Item4 - box.Item2 + 1) > LongEdgeCells)
            {
                _longEdges.Add(e);
                continue;
            }
            boxes[e] = box;
            for (var y = box.Item2; y <= box.Item4; y++)
                for (var x = box.Item1; x <= box.Item3; x++)
                    _edgeCellStart[y * _columns + x + 1]++;
        }
        for (var c = 0; c < cells; c++) _edgeCellStart[c + 1] += _edgeCellStart[c];
        _edgeCellItems = new int[_edgeCellStart[cells]];
        fill = (int[])_edgeCellStart.Clone();
        for (var e = 0; e < t.Edges.Length; e++)
        {
            var (bx0, by0, bx1, by1) = boxes[e];
            for (var y = by0; y <= by1; y++)
                for (var x = bx0; x <= bx1; x++)
                    _edgeCellItems[fill[y * _columns + x]++] = e;
        }
    }

    private static bool InView(Vector2 p, Vector2 pixels) => p.X >= 0f && p.Y >= 0f && p.X <= pixels.X && p.Y <= pixels.Y;

    private static Vector2 Closest(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var length2 = ab.LengthSquared();
        var f = length2 > 1e-12f ? Math.Clamp(Vector2.Dot(p - a, ab) / length2, 0f, 1f) : 0f;
        return a + ab * f;
    }

    // Nothing of the surface (the faces that aren't hidden) between the eye and the point, but the
    // faces the point is on (own): a point on the surface is never hidden by its own faces, however
    // the ray grazes them (an edge seen nearly edge-on, a groove's floor).
    private bool IsShown(Vector3 point, ReadOnlySpan<int> own, in View3DTransformView view)
    {
        var tree = Tree();
        return IsShown(tree, point, view, _eps, _reach, own);
    }

    // Nothing of a surface's tree between the eye and the point (eps: what counts as on it,
    // reach: farther than anything in it; SurfaceTree's).
    public static bool IsShown(MeshRayTree tree, Vector3 point, in View3DTransformView view, float eps, float reach) =>
        IsShown(tree, point, view, eps, reach, []);

    // The same, the faces in own never hiding it (a hit on one is passed through).
    public static bool IsShown(MeshRayTree tree, Vector3 point, in View3DTransformView view, float eps, float reach, ReadOnlySpan<int> own)
    {
        Vector3 start, direction;
        float length;
        if (view.Perspective)
        {
            direction = point - view.Eye;
            length = direction.Length();
            if (length < 1e-12f) return true;
            direction /= length;
            start = view.Eye;
        }
        else
        {
            length = reach * 2f;
            start = point + view.ToEye * length;
            direction = -view.ToEye;
        }
        // Past own faces' hits (a face is a few triangles; a ray may graze several).
        var from = 0f;
        for (var pass = 0; pass < 16; pass++)
        {
            if (!tree.Raycast(start + direction * from, direction, length - eps - from, out var distance, out var face)) return true;
            if (!own.Contains(face)) return false;
            from += distance + eps * 0.01f;
            if (from >= length - eps) return true;
        }
        return true;
    }

    private MeshRayTree Tree() => _tree ??= SurfaceTree(_topology, f => _selection?.IsFaceHidden(f) != true, out _eps, out _reach);

    // The faces `include` takes, triangulated into a ray tree (an occlusion test's surface); eps
    // and reach for IsShown.
    public static MeshRayTree SurfaceTree(MeshTopology t, Func<int, bool> include, out float eps, out float reach)
    {
        var positions = new List<Vector3>(t.Positions);
        var corners = new List<int>();
        var faces = new List<int>();
        var polygon = new List<Vector3>();
        for (var f = 0; f < t.FaceCount; f++)
        {
            var v = t.FaceVertices[f];
            if (v.Length < 3 || !include(f)) continue;
            var normal = MeshNormals.Newell(positions, v);
            if (normal.LengthSquared() < 1e-24f) continue;
            polygon.Clear();
            foreach (var index in v) polygon.Add(positions[index]);
            var local = new int[v.Length];
            for (var i = 0; i < local.Length; i++) local[i] = i;
            foreach (var (a, b, c) in MeshImporter.Triangulate(polygon, local, Vector3.Normalize(normal)))
            {
                corners.Add(v[a]);
                corners.Add(v[b]);
                corners.Add(v[c]);
                faces.Add(f);
            }
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var diagonal = positions.Count > 0 ? (max - min).Length() : 1f;
        eps = MathF.Max(1e-6f, diagonal * 1e-4f);
        reach = diagonal + 1f + (positions.Count > 0 ? ((min + max) * 0.5f).Length() : 0f);
        return new MeshRayTree(positions, corners, faces);
    }
}
