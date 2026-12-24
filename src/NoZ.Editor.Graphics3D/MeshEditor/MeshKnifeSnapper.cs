//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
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
