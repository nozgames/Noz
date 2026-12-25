//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edit-mode selection of a polygon mesh, Blender's model (the logic only: picking is
//  MeshEditor.Select.cs, drawing MeshEditOverlay):
//
//    MeshTopology    what selection works on, from a MeshFile: its vertices, its faces (every
//                    face of the file in order, groups flattened; a face that can't be drawn is
//                    there but never selected) and the unique edge table built from the faces'
//                    loops (an edge shared by two faces is one edge), in the order the loops
//                    first meet them, with each face's edges and whether an edge is sharp.
//    MeshSelection   the selected vertices, edges and faces, the select modes (MeshSelectModes,
//                    a flag set: Shift+1/2/3 add a mode to the others) and the active element.
//
//  Flushing, as Blender's: the selection lives in the lowest mode that is on (the primary kind:
//  vertices, else edges, else faces) and the other kinds follow from it. With vertices, an edge
//  is selected when both its ends are and a face when all its corners are; with edges, a vertex
//  when an edge of it is and a face when all its edges are; with faces, an edge or a vertex when
//  a selected face has it. Selecting an element of another kind selects it through the primary
//  kind (a face in vertex mode: its corners), so selecting a face selects its edges and
//  vertices. Deselecting does the same (a face in vertex mode: its corners; in edge mode its
//  edges that no other selected face has).
//
//  Changing modes converts as Blender does: the new primary kind keeps what was selected of it
//  (vertex to edge: the edges with both ends selected; to face: the faces with every corner
//  selected), and going down keeps the vertices / edges of what was selected.
//
//  The active element is the one last clicked (drawn white); it is dropped when it is no longer
//  selected. Revision counts changes (the overlay recolours on it). Selection is editor state: it
//  is never written to the file; Bind keeps it valid when the mesh changes (edges by their ends).
//
//  Hiding, Blender's (H, Shift+H, Alt+H): Hide hides what of the primary kind is selected (or,
//  unselected, what isn't), flushed as Blender's BM_*_hide_set: a hidden vertex hides its edges
//  and faces; a hidden edge its faces, and its ends once no visible edge has them; a hidden face
//  only itself, then its edges and corners that no visible face still has. Hidden elements are
//  deselected, can't be selected (a pick, select all, invert, a mode change, a flush skip them)
//  and aren't drawn. Reveal shows everything hidden, selecting it (Blender's select=True: the
//  revealed elements of every mode that is on, then flushed). The hidden state is editor state
//  like the selection: in its undo snapshots, never written to the file, kept by Bind (edges by
//  their ends); HiddenRevision changes only when it does (the surface without the hidden faces
//  is rebuilt on it).
//
//  Select Linked (Ctrl+A, Blender's Ctrl+L): every connected island the selection touches selected
//  whole, by visible edges (vertex and edge modes) or faces sharing a visible edge (face mode);
//  hidden elements are neither crossed nor selected.
//
//  Loops, rings and rows: MeshSelectionLoops.cs.
//
//  Select history (Blender's select_history, vertices only): the selected vertices in the order
//  they were selected. A click appends what it selects (a vertex, an edge's two ends, a face's
//  corners; a click on one already selected moves it to the end), an index list (the script)
//  appends in its order, a box appends what it adds unordered (the order of a box is undefined);
//  select all and invert add nothing. A vertex deselected leaves it. FirstSelected is the first
//  vertex when its place is known (it came from a click or a list), else -1: Merge at First
//  (MeshOps.Merge) falls back to the active vertex. Topology edits carry it over (Remapped).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

[Flags]
public enum MeshSelectModes
{
    None = 0,
    Vertex = 1,
    Edge = 2,
    Face = 4,
}

public enum MeshElementKind
{
    None = 0,
    Vertex = 1,
    Edge = 2,
    Face = 3,
}

public readonly record struct MeshElement(MeshElementKind Kind, int Index)
{
    public static readonly MeshElement None = new(MeshElementKind.None, -1);
    public bool IsNone => Kind == MeshElementKind.None;
    public override string ToString() => IsNone ? "none" : $"{Kind.ToString().ToLowerInvariant()} {Index}";
}

public enum MeshSelectOp
{
    Set,        // a new selection
    Add,        // Shift: added to it
    Subtract,   // Ctrl: taken from it
}

public sealed class MeshTopology
{
    public int VertexCount { get; private init; }
    public (int A, int B)[] Edges { get; private init; } = [];
    public bool[] EdgeSharp { get; private init; } = [];
    // Each face's corners (empty for a face that can't be drawn) and edges (its loop's, in order).
    public int[][] FaceVertices { get; private init; } = [];
    public int[][] FaceEdges { get; private init; } = [];
    public Vector3[] Positions { get; private init; } = [];
    // The mesh shades by its own marks whatever the project says (MeshFile.OwnShading).
    public bool OwnShading { get; private init; }
    public int FaceCount => FaceVertices.Length;

    private Dictionary<(int, int), int>? _edgeIndex;
    private int[][]? _edgeFaces;

    public static readonly MeshTopology Empty = new();

    public static MeshTopology Build(MeshFile source)
    {
        var positions = source.Vertices.ToArray();
        var sharp = new HashSet<(int, int)>();
        foreach (var edge in source.SharpEdges)
            sharp.Add(Key(edge.A, edge.B));
        var index = new Dictionary<(int, int), int>();
        var edges = new List<(int, int)>();
        var faceVertices = new List<int[]>();
        var faceEdges = new List<int[]>();
        foreach (var face in source.Faces)
        {
            if (!MeshFile.IsFaceUsable(face, positions.Length))
            {
                faceVertices.Add([]);
                faceEdges.Add([]);
                continue;
            }
            var v = face.Vertices;
            var loop = new int[v.Length];
            for (var k = 0; k < v.Length; k++)
            {
                var key = Key(v[k], v[(k + 1) % v.Length]);
                if (!index.TryGetValue(key, out var e))
                {
                    e = edges.Count;
                    index.Add(key, e);
                    edges.Add(key);
                }
                loop[k] = e;
            }
            faceVertices.Add((int[])v.Clone());
            faceEdges.Add(loop);
        }
        var edgeSharp = new bool[edges.Count];
        for (var e = 0; e < edges.Count; e++) edgeSharp[e] = sharp.Contains(edges[e]);
        return new MeshTopology
        {
            VertexCount = positions.Length,
            Positions = positions,
            Edges = [.. edges],
            EdgeSharp = edgeSharp,
            OwnShading = source.OwnShading,
            FaceVertices = [.. faceVertices],
            FaceEdges = [.. faceEdges],
            _edgeIndex = index,
        };
    }

    // The same elements at other positions (a transform's commit): shares the element arrays
    // and the lookups, so a selection bound to this one stays bound (SameShape).
    public MeshTopology WithPositions(Vector3[] positions)
    {
        if (positions.Length != VertexCount)
            throw new ArgumentException($"{positions.Length} positions for {VertexCount} vertices", nameof(positions));
        return new MeshTopology
        {
            VertexCount = VertexCount,
            Positions = positions,
            Edges = Edges,
            EdgeSharp = EdgeSharp,
            OwnShading = OwnShading,
            FaceVertices = FaceVertices,
            FaceEdges = FaceEdges,
            _edgeIndex = _edgeIndex,
            _edgeFaces = _edgeFaces,
        };
    }

    public static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    public bool IsFaceUsable(int face) => FaceVertices[face].Length >= 3;

    // The edge between two vertices, or -1.
    public int FindEdge(int a, int b)
    {
        _edgeIndex ??= BuildEdgeIndex();
        return _edgeIndex.TryGetValue(Key(a, b), out var e) ? e : -1;
    }

    private Dictionary<(int, int), int> BuildEdgeIndex()
    {
        var index = new Dictionary<(int, int), int>(Edges.Length);
        for (var e = 0; e < Edges.Length; e++) index[Edges[e]] = e;
        return index;
    }

    // The faces that have an edge.
    public ReadOnlySpan<int> EdgeFaces(int edge)
    {
        if (_edgeFaces == null)
        {
            var lists = new List<int>[Edges.Length];
            for (var e = 0; e < lists.Length; e++) lists[e] = [];
            for (var f = 0; f < FaceEdges.Length; f++)
                foreach (var e in FaceEdges[f]) lists[e].Add(f);
            _edgeFaces = Array.ConvertAll(lists, l => l.ToArray());
        }
        return _edgeFaces[edge];
    }

    public Vector3 FaceCenter(int face)
    {
        var v = FaceVertices[face];
        if (v.Length == 0) return Vector3.Zero;
        var sum = Vector3.Zero;
        foreach (var i in v) sum += Positions[i];
        return sum / v.Length;
    }

    // Same elements (counts and edges): a selection made for one stays valid on the other.
    public bool SameShape(MeshTopology other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (VertexCount != other.VertexCount || FaceVertices.Length != other.FaceVertices.Length || Edges.Length != other.Edges.Length) return false;
        if (!Edges.AsSpan().SequenceEqual(other.Edges)) return false;
        for (var f = 0; f < FaceVertices.Length; f++)
            if (!FaceVertices[f].AsSpan().SequenceEqual(other.FaceVertices[f])) return false;
        return true;
    }
}

public sealed partial class MeshSelection
{
    private bool[] _vertices = [];
    private bool[] _edges = [];
    private bool[] _faces = [];
    private bool[] _hiddenVertices = [];
    private bool[] _hiddenEdges = [];
    private bool[] _hiddenFaces = [];
    private bool[] _excludedVertices = [], _excludedEdges = [], _excludedFaces = [];
    private List<(int Vertex, bool Ordered)> _history = [];

    public MeshTopology Topology { get; private set; } = MeshTopology.Empty;
    public MeshSelectModes Modes { get; private set; } = MeshSelectModes.Vertex;
    public MeshElement Active { get; private set; } = MeshElement.None;
    public int Revision { get; private set; }
    // Changes when what is hidden does (unique across selections, as Revision).
    public int HiddenRevision { get; private set; }

    public MeshSelection() { }

    public MeshSelection(MeshTopology topology) => Bind(topology);

    // The kind the selection lives in: the lowest mode that is on.
    public MeshElementKind Primary =>
        (Modes & MeshSelectModes.Vertex) != 0 ? MeshElementKind.Vertex :
        (Modes & MeshSelectModes.Edge) != 0 ? MeshElementKind.Edge : MeshElementKind.Face;

    public int VertexCount => Count(_vertices);
    public int EdgeCount => Count(_edges);
    public int FaceCount => Count(_faces);
    public bool IsEmpty => VertexCount == 0 && EdgeCount == 0 && FaceCount == 0;

    // Hidden counts include what the view excludes (SetExcluded).
    public int HiddenVertexCount => Count(_hiddenVertices, _excludedVertices);
    public int HiddenEdgeCount => Count(_hiddenEdges, _excludedEdges);
    public int HiddenFaceCount => Count(_hiddenFaces, _excludedFaces);
    public bool AnyHidden => HiddenVertexCount > 0 || HiddenEdgeCount > 0 || HiddenFaceCount > 0;
    // Hidden by H (what Alt+H reveals), not by the view.
    private bool AnyHiddenByUser => Count(_hiddenVertices) > 0 || Count(_hiddenEdges) > 0 || Count(_hiddenFaces) > 0;

    // The selected vertices in select order (Blender's select_history).
    public IEnumerable<int> SelectHistory
    {
        get
        {
            foreach (var entry in _history) yield return entry.Vertex;
        }
    }

    public int SelectHistoryCount => _history.Count;

    // The first vertex selected, when that is known (else -1).
    public int FirstSelected => _history.Count > 0 && _history[0].Ordered ? _history[0].Vertex : -1;

    public bool IsVertexHidden(int v) => ((uint)v < (uint)_hiddenVertices.Length && _hiddenVertices[v]) || Flag(_excludedVertices, v);
    public bool IsEdgeHidden(int e) => ((uint)e < (uint)_hiddenEdges.Length && _hiddenEdges[e]) || Flag(_excludedEdges, e);
    public bool IsFaceHidden(int f) => ((uint)f < (uint)_hiddenFaces.Length && _hiddenFaces[f]) || Flag(_excludedFaces, f);

    // Hidden by H (what Alt+H reveals), not by the view.
    public bool IsFaceHiddenByUser(int f) => (uint)f < (uint)_hiddenFaces.Length && _hiddenFaces[f];

    private static bool Flag(bool[] flags, int i) => (uint)i < (uint)flags.Length && flags[i];

    // ---- excluded: what the view leaves out ----

    // Faces the view leaves out (the mesh editor's collision view off: the parts never drawn,
    // MeshEditor.Parts.cs): hidden as H hides them, with their vertices and edges no other
    // face has, and never selected; not what Alt+H reveals, not undo state. null: none. A new
    // topology drops them (the view sets them again).
    public bool[] ExcludedFaces => _excludedFaces;

    public void SetExcluded(bool[]? faces)
    {
        var t = Topology;
        if (faces == null || faces.Length != t.FaceCount || Array.IndexOf(faces, true) < 0)
        {
            if (_excludedFaces.Length == 0) return;
            _excludedFaces = [];
            _excludedEdges = [];
            _excludedVertices = [];
            HiddenChanged();
            Changed();
            return;
        }
        if (_excludedFaces.AsSpan().SequenceEqual(faces)) return;
        _excludedFaces = (bool[])faces.Clone();
        var keptVertices = new bool[t.VertexCount];
        var keptEdges = new bool[t.Edges.Length];
        var usedVertices = new bool[t.VertexCount];
        var usedEdges = new bool[t.Edges.Length];
        for (var f = 0; f < t.FaceCount; f++)
        {
            foreach (var v in t.FaceVertices[f]) { usedVertices[v] = true; keptVertices[v] |= !faces[f]; }
            foreach (var e in t.FaceEdges[f]) { usedEdges[e] = true; keptEdges[e] |= !faces[f]; }
        }
        _excludedVertices = new bool[t.VertexCount];
        _excludedEdges = new bool[t.Edges.Length];
        for (var v = 0; v < t.VertexCount; v++) _excludedVertices[v] = usedVertices[v] && !keptVertices[v];
        for (var e = 0; e < t.Edges.Length; e++) _excludedEdges[e] = usedEdges[e] && !keptEdges[e];
        HiddenChanged();
        Changed();
    }

    private void DeselectExcluded()
    {
        if (_excludedFaces.Length == 0) return;
        for (var v = 0; v < _vertices.Length && v < _excludedVertices.Length; v++) _vertices[v] &= !_excludedVertices[v];
        for (var e = 0; e < _edges.Length && e < _excludedEdges.Length; e++) _edges[e] &= !_excludedEdges[e];
        for (var f = 0; f < _faces.Length && f < _excludedFaces.Length; f++) _faces[f] &= !_excludedFaces[f];
        if (!IsValid(Active) || IsHidden(Active)) Active = MeshElement.None;
        _history.RemoveAll(entry => Flag(_excludedVertices, entry.Vertex));
    }

    public bool IsHidden(MeshElement element) => element.Kind switch
    {
        MeshElementKind.Vertex => IsVertexHidden(element.Index),
        MeshElementKind.Edge => IsEdgeHidden(element.Index),
        MeshElementKind.Face => IsFaceHidden(element.Index),
        _ => false,
    };

    // What a pick, a box or the script may select: valid and not hidden.
    public bool IsPickable(MeshElement element) => IsValid(element) && !IsHidden(element);

    public bool IsVertexSelected(int v) => (uint)v < (uint)_vertices.Length && _vertices[v];
    public bool IsEdgeSelected(int e) => (uint)e < (uint)_edges.Length && _edges[e];
    public bool IsFaceSelected(int f) => (uint)f < (uint)_faces.Length && _faces[f];

    public bool IsSelected(MeshElement element) => element.Kind switch
    {
        MeshElementKind.Vertex => IsVertexSelected(element.Index),
        MeshElementKind.Edge => IsEdgeSelected(element.Index),
        MeshElementKind.Face => IsFaceSelected(element.Index),
        _ => false,
    };

    public bool IsValid(MeshElement element) => element.Kind switch
    {
        MeshElementKind.Vertex => (uint)element.Index < (uint)Topology.VertexCount,
        MeshElementKind.Edge => (uint)element.Index < (uint)Topology.Edges.Length,
        MeshElementKind.Face => (uint)element.Index < (uint)Topology.FaceCount && Topology.IsFaceUsable(element.Index),
        _ => false,
    };

    public IEnumerable<int> SelectedVertices() => Indices(_vertices);
    public IEnumerable<int> SelectedEdges() => Indices(_edges);
    public IEnumerable<int> SelectedFaces() => Indices(_faces);

    private static IEnumerable<int> Indices(bool[] flags)
    {
        for (var i = 0; i < flags.Length; i++)
            if (flags[i]) yield return i;
    }

    private static int Count(bool[] flags)
    {
        var n = 0;
        foreach (var f in flags) if (f) n++;
        return n;
    }

    private static int Count(bool[] flags, bool[] more)
    {
        if (more.Length == 0) return Count(flags);
        var n = 0;
        for (var i = 0; i < Math.Max(flags.Length, more.Length); i++)
            if (Flag(flags, i) || Flag(more, i)) n++;
        return n;
    }

    // ---- keeping it valid ----

    // Onto a topology: the same shape keeps everything; another keeps the vertices and faces
    // still in range and the edges whose ends are still an edge, then flushes again.
    public void Bind(MeshTopology topology)
    {
        if (ReferenceEquals(Topology, topology)) return;
        if (Topology.SameShape(topology))
        {
            Topology = topology;
            return;
        }
        var old = Topology;
        var hadHidden = AnyHidden;
        _excludedFaces = [];
        _excludedEdges = [];
        _excludedVertices = [];
        _vertices = Rebind(_vertices, old, topology, MeshElementKind.Vertex);
        _edges = Rebind(_edges, old, topology, MeshElementKind.Edge);
        _faces = Rebind(_faces, old, topology, MeshElementKind.Face);
        _hiddenVertices = Rebind(_hiddenVertices, old, topology, MeshElementKind.Vertex);
        _hiddenEdges = Rebind(_hiddenEdges, old, topology, MeshElementKind.Edge);
        _hiddenFaces = Rebind(_hiddenFaces, old, topology, MeshElementKind.Face);
        Topology = topology;
        // What a hidden vertex leaves on the new mesh is hidden with it (its edges and faces).
        for (var e = 0; e < _hiddenEdges.Length; e++)
            _hiddenEdges[e] |= _hiddenVertices[topology.Edges[e].A] || _hiddenVertices[topology.Edges[e].B];
        for (var f = 0; f < _hiddenFaces.Length; f++)
        {
            foreach (var v in topology.FaceVertices[f]) _hiddenFaces[f] |= _hiddenVertices[v];
            // A hidden edge has every face of it hidden (however it was hidden).
            foreach (var e in topology.FaceEdges[f]) _hiddenFaces[f] |= _hiddenEdges[e];
        }
        if (!IsValid(Active)) Active = MeshElement.None;
        _history.RemoveAll(entry => entry.Vertex >= topology.VertexCount);
        DeselectHidden();
        Flush();
        DropInactive();
        if (hadHidden || AnyHidden) HiddenChanged();
        Changed();
    }

    private static bool[] Rebind(bool[] flags, MeshTopology old, MeshTopology topology, MeshElementKind kind)
    {
        switch (kind)
        {
            case MeshElementKind.Vertex:
            {
                var result = new bool[topology.VertexCount];
                Array.Copy(flags, result, Math.Min(result.Length, flags.Length));
                return result;
            }
            case MeshElementKind.Face:
            {
                var result = new bool[topology.FaceCount];
                for (var f = 0; f < Math.Min(result.Length, flags.Length); f++) result[f] = flags[f] && topology.IsFaceUsable(f);
                return result;
            }
            default:
            {
                var result = new bool[topology.Edges.Length];
                for (var e = 0; e < flags.Length; e++)
                {
                    if (!flags[e]) continue;
                    var (a, b) = old.Edges[e];
                    var at = topology.FindEdge(a, b);
                    if (at >= 0) result[at] = true;
                }
                return result;
            }
        }
    }

    // The selection on a mesh a topology edit made (MeshEdit.Commit): the modes; the hidden state
    // carried over through the maps (old index -> new, -1 gone; vertices and faces by index,
    // edges by their ends) and flushed as Bind does; selected what `select` names on the new mesh
    // (through the primary kind, then flushed), `active` when it is selected; the select history
    // carried over for what stays selected, then the rest selected appended unordered.
    internal static MeshSelection Remapped(MeshSelection old, MeshTopology topology, int[] vertexMap, int[] faceMap,
        IEnumerable<MeshElement> select, MeshElement active)
    {
        var s = new MeshSelection
        {
            Topology = topology,
            Modes = old.Modes,
            _vertices = new bool[topology.VertexCount],
            _edges = new bool[topology.Edges.Length],
            _faces = new bool[topology.FaceCount],
            _hiddenVertices = new bool[topology.VertexCount],
            _hiddenEdges = new bool[topology.Edges.Length],
            _hiddenFaces = new bool[topology.FaceCount],
        };
        int Vertex(int v) => (uint)v < (uint)vertexMap.Length ? vertexMap[v] : -1;
        for (var v = 0; v < old._hiddenVertices.Length; v++)
            if (old._hiddenVertices[v] && Vertex(v) >= 0) s._hiddenVertices[Vertex(v)] = true;
        for (var f = 0; f < old._hiddenFaces.Length; f++)
            if (old._hiddenFaces[f] && f < faceMap.Length && faceMap[f] >= 0 && topology.IsFaceUsable(faceMap[f])) s._hiddenFaces[faceMap[f]] = true;
        for (var e = 0; e < old._hiddenEdges.Length; e++)
        {
            if (!old._hiddenEdges[e]) continue;
            var (a, b) = old.Topology.Edges[e];
            var at = Vertex(a) >= 0 && Vertex(b) >= 0 ? topology.FindEdge(Vertex(a), Vertex(b)) : -1;
            if (at >= 0) s._hiddenEdges[at] = true;
        }
        for (var e = 0; e < s._hiddenEdges.Length; e++)
            s._hiddenEdges[e] |= s._hiddenVertices[topology.Edges[e].A] || s._hiddenVertices[topology.Edges[e].B];
        for (var f = 0; f < s._hiddenFaces.Length; f++)
        {
            foreach (var v in topology.FaceVertices[f]) s._hiddenFaces[f] |= s._hiddenVertices[v];
            foreach (var e in topology.FaceEdges[f]) s._hiddenFaces[f] |= s._hiddenEdges[e];
        }
        foreach (var element in select)
            if (s.IsPickable(element)) s.SetPrimary(element, true, null);
        s.Flush();
        s.Active = s.IsSelected(active) ? active : MeshElement.None;
        foreach (var (vertex, ordered) in old._history)
        {
            var at = Vertex(vertex);
            if (at >= 0 && s._vertices[at]) s.RememberVertex(at, ordered, move: false);
        }
        s.RememberNew([], ordered: false);
        s.HiddenChanged();
        s.Changed();
        return s;
    }

    // On the mesh as another program's change of its file left it: the vertices matched by place
    // and order (MeshMatch.Match), the faces by their corners.
    public MeshSelection Follow(MeshTopology topology)
    {
        if (Topology.SameShape(topology))
        {
            var same = Clone();
            same.Bind(topology);
            return same;
        }
        var from = MeshMatch.Match(Topology.Positions, topology.Positions);
        var vertexMap = new int[Topology.VertexCount];
        Array.Fill(vertexMap, -1);
        for (var v = 0; v < from.Length; v++)
            if (from[v] >= 0) vertexMap[from[v]] = v;
        var faces = new Dictionary<string, int>();
        for (var f = 0; f < topology.FaceCount; f++) faces.TryAdd(string.Join(' ', topology.FaceVertices[f].Order()), f);
        var faceMap = new int[Topology.FaceCount];
        for (var f = 0; f < faceMap.Length; f++)
            faceMap[f] = faces.GetValueOrDefault(string.Join(' ', Topology.FaceVertices[f].Select(v => vertexMap[v]).Order()), -1);

        var select = Modes.HasFlag(MeshSelectModes.Vertex) ? SelectedVertices().Select(v => new MeshElement(MeshElementKind.Vertex, v))
            : Modes.HasFlag(MeshSelectModes.Edge) ? SelectedEdges().Select(e => new MeshElement(MeshElementKind.Edge, e))
            : SelectedFaces().Select(f => new MeshElement(MeshElementKind.Face, f));
        return Remapped(this, topology, vertexMap, faceMap, select.Select(To).Where(e => !e.IsNone), To(Active));

        MeshElement To(MeshElement element)
        {
            var at = element.Kind switch
            {
                MeshElementKind.Vertex => vertexMap[element.Index],
                MeshElementKind.Edge => Edge(Topology.Edges[element.Index]),
                MeshElementKind.Face => faceMap[element.Index],
                _ => -1,
            };
            return at < 0 ? MeshElement.None : new MeshElement(element.Kind, at);
        }
        int Edge((int A, int B) edge) => vertexMap[edge.A] < 0 || vertexMap[edge.B] < 0 ? -1 : topology.FindEdge(vertexMap[edge.A], vertexMap[edge.B]);
    }

    public MeshSelection Clone()
    {
        var copy = new MeshSelection
        {
            Topology = Topology,
            Modes = Modes,
            Active = Active,
            Revision = Revision,
            _vertices = (bool[])_vertices.Clone(),
            _edges = (bool[])_edges.Clone(),
            _faces = (bool[])_faces.Clone(),
            HiddenRevision = HiddenRevision,
            _hiddenVertices = (bool[])_hiddenVertices.Clone(),
            _hiddenEdges = (bool[])_hiddenEdges.Clone(),
            _hiddenFaces = (bool[])_hiddenFaces.Clone(),
            _history = [.. _history],
        };
        return copy;
    }

    // Takes another's state (an undo snapshot's), bound to this one's topology afterwards.
    public void CopyFrom(MeshSelection other)
    {
        Topology = other.Topology;
        if (_excludedFaces.Length != 0 && _excludedFaces.Length != Topology.FaceCount)
        {
            _excludedFaces = [];
            _excludedEdges = [];
            _excludedVertices = [];
            HiddenChanged();
        }
        Modes = other.Modes;
        Active = other.Active;
        _vertices = (bool[])other._vertices.Clone();
        _edges = (bool[])other._edges.Clone();
        _faces = (bool[])other._faces.Clone();
        _history = [.. other._history];
        if (!SameHidden(other))
        {
            _hiddenVertices = (bool[])other._hiddenVertices.Clone();
            _hiddenEdges = (bool[])other._hiddenEdges.Clone();
            _hiddenFaces = (bool[])other._hiddenFaces.Clone();
            HiddenChanged();
        }
        Changed();
    }

    public bool SameAs(MeshSelection other) =>
        Modes == other.Modes && Active == other.Active &&
        _vertices.AsSpan().SequenceEqual(other._vertices) &&
        _edges.AsSpan().SequenceEqual(other._edges) &&
        _faces.AsSpan().SequenceEqual(other._faces) &&
        _history.SequenceEqual(other._history) &&
        SameHidden(other);

    private bool SameHidden(MeshSelection other) =>
        _hiddenVertices.AsSpan().SequenceEqual(other._hiddenVertices) &&
        _hiddenEdges.AsSpan().SequenceEqual(other._hiddenEdges) &&
        _hiddenFaces.AsSpan().SequenceEqual(other._hiddenFaces);

    // Revisions are unique across selections (an undo snapshot's state never shares one with
    // another state), so a revision seen once always means the same state.
    private static int s_revisions;
    private void Changed()
    {
        DeselectExcluded();
        PruneHistory();
        Revision = Interlocked.Increment(ref s_revisions);
    }

    // ---- select history ----

    private void PruneHistory()
    {
        if (_history.Count == 0) return;
        var vertices = _vertices;
        _history.RemoveAll(entry => (uint)entry.Vertex >= (uint)vertices.Length || !vertices[entry.Vertex]);
    }

    // An element's vertices appended (moved to the end when there), in their order.
    private void Remember(MeshElement element, bool ordered)
    {
        switch (element.Kind)
        {
            case MeshElementKind.Vertex:
                RememberVertex(element.Index, ordered, move: true);
                break;
            case MeshElementKind.Edge:
                var (a, b) = Topology.Edges[element.Index];
                RememberVertex(a, ordered, move: true);
                RememberVertex(b, ordered, move: true);
                break;
            case MeshElementKind.Face:
                foreach (var v in Topology.FaceVertices[element.Index]) RememberVertex(v, ordered, move: true);
                break;
        }
    }

    private void RememberVertex(int vertex, bool ordered, bool move)
    {
        var at = _history.FindIndex(entry => entry.Vertex == vertex);
        if (at >= 0)
        {
            if (!move) return;
            ordered |= _history[at].Ordered;
            _history.RemoveAt(at);
        }
        _history.Add((vertex, ordered));
    }

    // The vertices a change selected that the history doesn't have yet, appended (a box: unordered).
    private void RememberNew(bool[] before, bool ordered)
    {
        for (var v = 0; v < _vertices.Length; v++)
            if (_vertices[v] && (v >= before.Length || !before[v]))
                RememberVertex(v, ordered, move: false);
    }
    private void HiddenChanged() => HiddenRevision = Interlocked.Increment(ref s_revisions);

    // ---- modes ----

    // Blender's select mode switch: the new primary kind keeps what of it was selected.
    public void SetModes(MeshSelectModes modes)
    {
        modes &= MeshSelectModes.Vertex | MeshSelectModes.Edge | MeshSelectModes.Face;
        if (modes == MeshSelectModes.None || modes == Modes) return;
        Modes = modes;
        Flush();
        DropInactive();
        Changed();
    }

    // Shift+1/2/3: a mode on top of the others, or off (never the last one).
    public void ToggleMode(MeshSelectModes mode)
    {
        var modes = Modes ^ mode;
        if (modes != MeshSelectModes.None) SetModes(modes);
    }

    // ---- selecting ----

    // An element selected or deselected through the primary kind, then flushed.
    public void Set(MeshElement element, bool select)
    {
        if (!IsPickable(element)) return;
        SetPrimary(element, select, null);
        Flush();
        DropInactive();
        Changed();
    }

    // A click, as Blender's: nothing deselects all (unless extending); a new selection is the
    // element, made active; extending (Shift) selects an unselected element and makes it active,
    // makes a selected one active, and deselects the active one.
    public void Click(MeshElement hit, bool extend)
    {
        if (hit.IsNone || !IsPickable(hit))
        {
            if (!extend) DeselectAll();
            return;
        }
        if (!extend)
        {
            Clear();
            SetPrimary(hit, true, null);
            Flush();
            Active = hit;
            Remember(hit, ordered: true);
            Changed();
            return;
        }
        if (!IsSelected(hit))
        {
            SetPrimary(hit, true, null);
            Flush();
            Active = hit;
            Remember(hit, ordered: true);
        }
        else if (Active != hit)
        {
            Active = hit;
            Remember(hit, ordered: true);
        }
        else
        {
            SetPrimary(hit, false, null);
            Flush();
            Active = MeshElement.None;
        }
        DropInactive();
        Changed();
    }

    // A box (or any set of hits): a new selection, added to it or taken from it. The active
    // element stays only when it is still selected (a new selection has none).
    public void Apply(IReadOnlyCollection<MeshElement> hits, MeshSelectOp op) => Apply(hits, op, ordered: false);

    private void Apply(IReadOnlyCollection<MeshElement> hits, MeshSelectOp op, bool ordered)
    {
        if (op == MeshSelectOp.Set) Clear();
        var before = (bool[])_vertices.Clone();
        var select = op != MeshSelectOp.Subtract;
        HashSet<int>? faces = null;
        if (!select && Primary == MeshElementKind.Edge)
        {
            faces = [];
            foreach (var hit in hits)
                if (hit.Kind == MeshElementKind.Face && IsPickable(hit)) faces.Add(hit.Index);
        }
        foreach (var hit in hits)
            if (IsPickable(hit)) SetPrimary(hit, select, faces);
        Flush();
        DropInactive();
        if (select)
        {
            // A list keeps its order; a box's is undefined.
            if (ordered)
                foreach (var hit in hits)
                    if (IsPickable(hit) && IsSelected(hit)) Remember(hit, ordered: true);
            RememberNew(before, ordered: false);
        }
        Changed();
    }

    // A list of elements of one kind (the script verb): a new selection, or added / taken.
    public void Apply(MeshElementKind kind, IEnumerable<int> indices, MeshSelectOp op, bool lastActive = false)
    {
        var hits = new List<MeshElement>();
        foreach (var i in indices) hits.Add(new MeshElement(kind, i));
        Apply(hits, op, ordered: true);
        if (lastActive && op != MeshSelectOp.Subtract && hits.Count > 0 && IsSelected(hits[^1]))
            Active = hits[^1];
    }

    public void SelectAll()
    {
        var flags = PrimaryFlags;
        var hidden = PrimaryHidden;
        for (var i = 0; i < flags.Length; i++)
            flags[i] = !hidden[i] && (Primary != MeshElementKind.Face || Topology.IsFaceUsable(i));
        Flush();
        Changed();
    }

    public void DeselectAll()
    {
        Clear();
        Changed();
    }

    // Ctrl+I: the primary kind inverted, then flushed.
    public void Invert()
    {
        var flags = PrimaryFlags;
        var hidden = PrimaryHidden;
        for (var i = 0; i < flags.Length; i++)
            flags[i] = !flags[i] && !hidden[i] && (Primary != MeshElementKind.Face || Topology.IsFaceUsable(i));
        Flush();
        DropInactive();
        Changed();
    }

    // Ctrl+A (Blender's Select Linked, Ctrl+L, without delimits): every island the selection
    // touches selected whole. Vertex and edge modes walk from the selected vertices along visible
    // edges (a hidden edge or vertex is never crossed nor selected); face mode walks from the
    // selected faces to the visible faces sharing a visible edge with them. The primary kind of
    // what was reached is selected, then flushed; the active element stays, the vertices it adds
    // go to the select history unordered. Whether anything was added.
    public bool SelectLinked()
    {
        var t = Topology;
        var before = (bool[])_vertices.Clone();
        var added = false;
        if (Primary == MeshElementKind.Face)
        {
            var queue = new Queue<int>();
            for (var f = 0; f < _faces.Length; f++)
                if (_faces[f]) queue.Enqueue(f);
            while (queue.Count > 0)
            {
                var f = queue.Dequeue();
                foreach (var e in t.FaceEdges[f])
                {
                    if (_hiddenEdges[e]) continue;
                    foreach (var g in t.EdgeFaces(e))
                    {
                        if (_faces[g] || _hiddenFaces[g] || !t.IsFaceUsable(g)) continue;
                        _faces[g] = true;
                        added = true;
                        queue.Enqueue(g);
                    }
                }
            }
        }
        else
        {
            // Each vertex's visible edges, then a walk over them from the selected vertices.
            var start = new int[t.VertexCount + 1];
            for (var e = 0; e < t.Edges.Length; e++)
            {
                if (_hiddenEdges[e]) continue;
                start[t.Edges[e].A + 1]++;
                start[t.Edges[e].B + 1]++;
            }
            for (var v = 0; v < t.VertexCount; v++) start[v + 1] += start[v];
            var items = new int[start[t.VertexCount]];
            var fill = (int[])start.Clone();
            for (var e = 0; e < t.Edges.Length; e++)
            {
                if (_hiddenEdges[e]) continue;
                items[fill[t.Edges[e].A]++] = e;
                items[fill[t.Edges[e].B]++] = e;
            }
            var reached = new bool[t.VertexCount];
            var queue = new Queue<int>();
            for (var v = 0; v < t.VertexCount; v++)
                if (_vertices[v] && !_hiddenVertices[v])
                {
                    reached[v] = true;
                    queue.Enqueue(v);
                }
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                for (var i = start[v]; i < start[v + 1]; i++)
                {
                    var e = items[i];
                    var (a, b) = t.Edges[e];
                    var other = a == v ? b : a;
                    if (Primary == MeshElementKind.Edge && !_edges[e])
                    {
                        _edges[e] = true;
                        added = true;
                    }
                    if (reached[other] || _hiddenVertices[other]) continue;
                    reached[other] = true;
                    queue.Enqueue(other);
                }
            }
            if (Primary == MeshElementKind.Vertex)
                for (var v = 0; v < reached.Length; v++)
                {
                    if (!reached[v] || _vertices[v]) continue;
                    _vertices[v] = true;
                    added = true;
                }
        }
        if (!added) return false;
        Flush();
        DropInactive();
        RememberNew(before, ordered: false);
        Changed();
        return true;
    }

    // Ctrl+A's first step (Blender's Select Linked delimited by material): from the selected faces
    // (none: the shown faces round the selected vertices) across visible edges to the shown faces
    // `same` takes with the face the walk started from (the editor's: the same colour), so one
    // patch of a colour, never through another; added in the select mode (SelectFaces). Whether
    // anything was added.
    public bool SelectLinkedWhere(Func<int, int, bool> same)
    {
        var t = Topology;
        var seed = new int[t.FaceCount];
        Array.Fill(seed, -1);
        var queue = new Queue<int>();
        void Seed(int f)
        {
            if (seed[f] >= 0 || _hiddenFaces[f] || Flag(_excludedFaces, f) || !t.IsFaceUsable(f)) return;
            seed[f] = f;
            queue.Enqueue(f);
        }
        for (var f = 0; f < t.FaceCount; f++)
            if (_faces[f]) Seed(f);
        if (queue.Count == 0)
            for (var f = 0; f < t.FaceCount; f++)
                foreach (var v in t.FaceVertices[f])
                    if (_vertices[v] && !_hiddenVertices[v])
                    {
                        Seed(f);
                        break;
                    }
        while (queue.Count > 0)
        {
            var f = queue.Dequeue();
            foreach (var e in t.FaceEdges[f])
            {
                if (_hiddenEdges[e]) continue;
                foreach (var g in t.EdgeFaces(e))
                {
                    if (seed[g] >= 0 || _hiddenFaces[g] || Flag(_excludedFaces, g) || !t.IsFaceUsable(g) || !same(seed[f], g)) continue;
                    seed[g] = seed[f];
                    queue.Enqueue(g);
                }
            }
        }
        return SelectFaces(f => seed[f] >= 0);
    }

    // The faces `want` names added to the selection (shown, usable ones only), in the select mode:
    // the faces themselves, their edges or their vertices, then flushed. Whether anything was
    // added.
    public bool SelectFaces(Func<int, bool> want)
    {
        var t = Topology;
        var before = (bool[])_vertices.Clone();
        var added = false;
        for (var f = 0; f < t.FaceCount; f++)
        {
            if (_hiddenFaces[f] || Flag(_excludedFaces, f) || !t.IsFaceUsable(f) || !want(f)) continue;
            switch (Primary)
            {
                case MeshElementKind.Face:
                    if (!_faces[f]) added = _faces[f] = true;
                    break;
                case MeshElementKind.Edge:
                    foreach (var e in t.FaceEdges[f])
                        if (!_edges[e] && !_hiddenEdges[e]) added = _edges[e] = true;
                    break;
                default:
                    foreach (var v in t.FaceVertices[f])
                        if (!_vertices[v] && !_hiddenVertices[v]) added = _vertices[v] = true;
                    break;
            }
        }
        if (!added) return false;
        Flush();
        DropInactive();
        RememberNew(before, ordered: false);
        Changed();
        return true;
    }

    public void SetActive(MeshElement element)
    {
        Active = IsSelected(element) ? element : MeshElement.None;
        Changed();
    }

    private bool[] PrimaryFlags => Primary switch
    {
        MeshElementKind.Vertex => _vertices,
        MeshElementKind.Edge => _edges,
        _ => _faces,
    };

    private bool[] PrimaryHidden => Primary switch
    {
        MeshElementKind.Vertex => _hiddenVertices,
        MeshElementKind.Edge => _hiddenEdges,
        _ => _hiddenFaces,
    };

    // ---- hiding ----

    // H (unselected false) / Shift+H (true): the primary kind's selected (unselected) visible
    // elements hidden, flushed as Blender's; whether anything was hidden.
    public bool Hide(bool unselected)
    {
        var t = Topology;
        var flags = PrimaryFlags;
        var hidden = PrimaryHidden;
        var chosen = new List<int>();
        for (var i = 0; i < flags.Length; i++)
        {
            if (hidden[i] || flags[i] == unselected) continue;
            if (Primary == MeshElementKind.Face && !t.IsFaceUsable(i)) continue;
            chosen.Add(i);
        }
        if (chosen.Count == 0) return false;
        switch (Primary)
        {
            case MeshElementKind.Vertex:
                // BM_vert_hide_set: the vertex, its edges and its faces.
                foreach (var v in chosen) _hiddenVertices[v] = true;
                for (var e = 0; e < _hiddenEdges.Length; e++)
                    _hiddenEdges[e] |= _hiddenVertices[t.Edges[e].A] || _hiddenVertices[t.Edges[e].B];
                for (var f = 0; f < _hiddenFaces.Length; f++)
                    foreach (var v in t.FaceVertices[f]) _hiddenFaces[f] |= _hiddenVertices[v];
                break;
            case MeshElementKind.Edge:
            {
                // BM_edge_hide_set: the edge and its faces, then its ends once all their edges are.
                foreach (var e in chosen)
                {
                    _hiddenEdges[e] = true;
                    foreach (var f in t.EdgeFaces(e)) _hiddenFaces[f] = true;
                }
                var visibleEdges = new int[t.VertexCount];
                for (var e = 0; e < _hiddenEdges.Length; e++)
                {
                    if (_hiddenEdges[e]) continue;
                    visibleEdges[t.Edges[e].A]++;
                    visibleEdges[t.Edges[e].B]++;
                }
                foreach (var e in chosen)
                {
                    if (visibleEdges[t.Edges[e].A] == 0) _hiddenVertices[t.Edges[e].A] = true;
                    if (visibleEdges[t.Edges[e].B] == 0) _hiddenVertices[t.Edges[e].B] = true;
                }
                break;
            }
            default:
            {
                // BM_face_hide_set: the face, then its edges and corners no visible face has.
                foreach (var f in chosen) _hiddenFaces[f] = true;
                var visibleFaces = new int[t.VertexCount];
                for (var f = 0; f < _hiddenFaces.Length; f++)
                    if (!_hiddenFaces[f])
                        foreach (var v in t.FaceVertices[f]) visibleFaces[v]++;
                foreach (var f in chosen)
                {
                    foreach (var e in t.FaceEdges[f])
                    {
                        var seen = false;
                        foreach (var g in t.EdgeFaces(e)) seen |= !_hiddenFaces[g];
                        if (!seen) _hiddenEdges[e] = true;
                    }
                    foreach (var v in t.FaceVertices[f])
                        if (visibleFaces[v] == 0) _hiddenVertices[v] = true;
                }
                break;
            }
        }
        DeselectHidden();
        Flush();
        DropInactive();
        HiddenChanged();
        Changed();
        return true;
    }

    // Alt+H: everything hidden shown again and (select, Blender's default) selected: the revealed
    // elements of every mode that is on, then flushed. Whether anything was hidden.
    public bool Reveal(bool select = true)
    {
        if (!AnyHiddenByUser) return false;
        var vertices = _hiddenVertices;
        var edges = _hiddenEdges;
        var faces = _hiddenFaces;
        _hiddenVertices = new bool[vertices.Length];
        _hiddenEdges = new bool[edges.Length];
        _hiddenFaces = new bool[faces.Length];
        if (select)
        {
            if ((Modes & MeshSelectModes.Vertex) != 0)
                for (var v = 0; v < vertices.Length; v++)
                    if (vertices[v]) SetPrimary(new MeshElement(MeshElementKind.Vertex, v), true, null);
            if ((Modes & MeshSelectModes.Edge) != 0)
                for (var e = 0; e < edges.Length; e++)
                    if (edges[e]) SetPrimary(new MeshElement(MeshElementKind.Edge, e), true, null);
            if ((Modes & MeshSelectModes.Face) != 0)
                for (var f = 0; f < faces.Length; f++)
                    if (faces[f] && Topology.IsFaceUsable(f)) SetPrimary(new MeshElement(MeshElementKind.Face, f), true, null);
            Flush();
        }
        HiddenChanged();
        Changed();
        return true;
    }

    private void DeselectHidden()
    {
        for (var v = 0; v < _vertices.Length; v++) _vertices[v] &= !_hiddenVertices[v];
        for (var e = 0; e < _edges.Length; e++) _edges[e] &= !_hiddenEdges[e];
        for (var f = 0; f < _faces.Length; f++) _faces[f] &= !_hiddenFaces[f];
    }

    private void Clear()
    {
        Array.Clear(_vertices);
        Array.Clear(_edges);
        Array.Clear(_faces);
        _history.Clear();
        Active = MeshElement.None;
    }

    private void DropInactive()
    {
        if (!Active.IsNone && !IsSelected(Active)) Active = MeshElement.None;
    }

    // An element onto the primary kind. deselectingFaces: in edge mode, the faces being
    // deselected together (a face's edge stays while another selected face, not among them, has it).
    private void SetPrimary(MeshElement element, bool select, HashSet<int>? deselectingFaces)
    {
        var t = Topology;
        switch (Primary)
        {
            case MeshElementKind.Vertex:
                switch (element.Kind)
                {
                    case MeshElementKind.Vertex: _vertices[element.Index] = select; break;
                    case MeshElementKind.Edge:
                        var (a, b) = t.Edges[element.Index];
                        _vertices[a] = select;
                        _vertices[b] = select;
                        break;
                    case MeshElementKind.Face:
                        foreach (var v in t.FaceVertices[element.Index]) _vertices[v] = select;
                        break;
                }
                break;
            case MeshElementKind.Edge:
                switch (element.Kind)
                {
                    case MeshElementKind.Edge: _edges[element.Index] = select; break;
                    case MeshElementKind.Face:
                        foreach (var e in t.FaceEdges[element.Index])
                        {
                            if (select)
                            {
                                _edges[e] = true;
                                continue;
                            }
                            var kept = false;
                            foreach (var f in t.EdgeFaces(e))
                                if (f != element.Index && _faces[f] && (deselectingFaces == null || !deselectingFaces.Contains(f)))
                                    kept = true;
                            if (!kept) _edges[e] = false;
                        }
                        break;
                    case MeshElementKind.Vertex:
                        // Not pickable without vertex mode: its edges, as Blender's flush down.
                        break;
                }
                break;
            default:
                if (element.Kind == MeshElementKind.Face) _faces[element.Index] = select;
                break;
        }
    }

    // The other kinds from the primary one.
    private void Flush()
    {
        var t = Topology;
        switch (Primary)
        {
            case MeshElementKind.Vertex:
                for (var e = 0; e < _edges.Length; e++)
                    _edges[e] = !_hiddenEdges[e] && _vertices[t.Edges[e].A] && _vertices[t.Edges[e].B];
                for (var f = 0; f < _faces.Length; f++)
                {
                    var corners = t.FaceVertices[f];
                    var all = corners.Length >= 3 && !_hiddenFaces[f];
                    foreach (var v in corners) all &= _vertices[v];
                    _faces[f] = all;
                }
                break;
            case MeshElementKind.Edge:
                Array.Clear(_vertices);
                for (var e = 0; e < _edges.Length; e++)
                {
                    if (!_edges[e]) continue;
                    _vertices[t.Edges[e].A] = true;
                    _vertices[t.Edges[e].B] = true;
                }
                for (var f = 0; f < _faces.Length; f++)
                {
                    var loop = t.FaceEdges[f];
                    var all = loop.Length >= 3 && !_hiddenFaces[f];
                    foreach (var e in loop) all &= _edges[e];
                    _faces[f] = all;
                }
                break;
            default:
                Array.Clear(_vertices);
                Array.Clear(_edges);
                for (var f = 0; f < _faces.Length; f++)
                {
                    if (!_faces[f]) continue;
                    foreach (var v in t.FaceVertices[f]) _vertices[v] = true;
                    foreach (var e in t.FaceEdges[f]) _edges[e] = true;
                }
                break;
        }
    }

    // The bounds of what is selected (null: nothing), for Frame Selected.
    public (Vector3 Min, Vector3 Max)? Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        for (var v = 0; v < _vertices.Length; v++)
        {
            if (!_vertices[v]) continue;
            min = Vector3.Min(min, Topology.Positions[v]);
            max = Vector3.Max(max, Topology.Positions[v]);
            any = true;
        }
        return any ? (min, max) : null;
    }

    public static string ModesText(MeshSelectModes modes)
    {
        var parts = new List<string>();
        if ((modes & MeshSelectModes.Vertex) != 0) parts.Add("vertex");
        if ((modes & MeshSelectModes.Edge) != 0) parts.Add("edge");
        if ((modes & MeshSelectModes.Face) != 0) parts.Add("face");
        return string.Join('+', parts);
    }

    public static bool TryParseModes(string text, out MeshSelectModes modes)
    {
        modes = MeshSelectModes.None;
        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "vertex": case "vert": case "v": modes |= MeshSelectModes.Vertex; break;
                case "edge": case "e": modes |= MeshSelectModes.Edge; break;
                case "face": case "f": modes |= MeshSelectModes.Face; break;
                default: return false;
            }
        }
        return modes != MeshSelectModes.None;
    }
}

// Two faces' colour for Ctrl+A's first step (MeshEditor.Select.cs): the same gradient, whatever
// its tone (the shade along the gradient is light and wear, not another colour).
public static class MeshColour
{
    public static bool Same(MeshFace a, MeshFace b) =>
        string.Equals(a.Gradient, b.Gradient, StringComparison.Ordinal);
}
