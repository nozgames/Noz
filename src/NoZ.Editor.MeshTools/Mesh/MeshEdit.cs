//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A topology edit of a MeshFile (the mesh operators, MeshOps.cs, are written on it): a working
//  copy of the mesh that vertices and faces are removed from and added to by index, then
//  committed as a new MeshFile, its MeshTopology and a MeshSelection on it. The source mesh and
//  its selection are never changed, so a refused operator just drops the edit, and an undo
//  snapshot holding them stays exact.
//
//    working ids     vertices and faces keep their source index while the edit runs (the source's
//                    faces flattened, groups in order, as MeshTopology counts them); added ones
//                    take the next ids. Removed ones stay as gaps until Commit.
//    faces           each keeps its attributes through any change of its corners: gradient,
//                    tone (one for the face, or one per corner that follows its corner), smooth, plane,
//                    group (part) and its place in the group; the line it was read from.
//                    SetFace takes the new corners with a tone each (per-corner tones collapse
//                    to one when they are all the same). Faces the file couldn't use (a bad index,
//                    a repeated vertex) are carried over untouched unless a vertex they use goes.
//    vertices        RemoveVertex needs the vertex to have no face left (operators remove the
//                    faces first); merged into another (mergeInto), what named it (sharp edges,
//                    the hidden state, the select history) names that one. AddVertexBetween adds
//                    one on an edge (the knife) and remembers where (VertexBetween); its skin
//                    weights are its two ends' interpolated (MeshFile.LerpWeights).
//    weights         a rigged mesh's skin weights follow their vertex: one that is removed takes
//                    its weights with it, the others keep theirs; vertices merged into one give it
//                    their average (MeshFile.MergeWeights: the 4 strongest, renormalised; a
//                    vertex without weights counts as none). Bones and clips are carried over.
//    names           a vertex keeps its name (MeshCorners); one it is merged into takes it if it has none of its own.
//    sharp edges     carried over by their ends; one whose end goes, or whose ends meet, or that
//                    was a face edge and no longer is, goes; duplicates made by a merge become one.
//                    SetSharp marks or clears one (an edge rotate moves the mark).
//
//  Commit renumbers: vertices in their order without the removed ones (so the file's indices
//  change only where they must), faces in group order, empty groups dropped. The selection after
//  is what the operator names (SelectVertex / SelectEdge / SelectFace, Active*), in the source
//  selection's modes and flushed; the hidden state and select history are carried over
//  (MeshSelection.Remapped).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshEdit
{
    private sealed class Face
    {
        public int Group;
        public int[] Vertices = [];
        public float[]? Tones;          // one per corner, or null: Tone
        public float Tone;
        public string Gradient = "";
        public bool? Smooth;
        public string Plane = "";
        public int Line;
        public int Column;
        public bool Removed;
        public bool Usable;             // the file's face could be used (MeshTopology has it)
        public MeshFace? Original;
        public bool Changed;
    }

    private readonly MeshFile _source;
    private readonly MeshSelection _selection;
    private readonly int _sourceVertexCount;
    private readonly int _sourceFaceCount;
    private readonly List<Vector3> _positions;
    private readonly List<int> _lines;
    private readonly List<MeshWeight[]?> _weights;
    private readonly List<string> _names;
    private readonly List<int> _merged = [];            // -1 kept, -2 removed, else the vertex it merged into
    private readonly Dictionary<int, (int A, int B, float T)> _between = [];
    private readonly List<List<int>> _vertexFaces = [];
    private readonly List<Face> _faces = [];
    private readonly List<List<int>> _groupOrder = [];
    private readonly List<MeshFaceGroup> _groups = [];
    private readonly HashSet<(int, int)> _sharpAdded = [];
    private readonly HashSet<(int, int)> _sharpRemoved = [];
    private readonly HashSet<(int, int)> _sharp = [];

    private readonly List<int> _selectVertices = [];
    private readonly List<int> _selectFaces = [];
    private readonly List<(int, int)> _selectEdges = [];
    private (MeshElementKind Kind, int A, int B) _active = (MeshElementKind.None, -1, -1);

    public MeshFile Source => _source;
    public MeshSelection Selection => _selection;
    public MeshTopology Topology => _selection.Topology;

    // An edit of `source`; `selection` must be bound to its topology (the document's BoundSelection).
    public MeshEdit(MeshFile source, MeshSelection selection)
    {
        _source = source;
        _selection = selection;
        _sourceVertexCount = source.Vertices.Count;
        _positions = [.. source.Vertices];
        _lines = [.. source.VertexLines];
        while (_lines.Count < _positions.Count) _lines.Add(0);
        _weights = new List<MeshWeight[]?>(_positions.Count);
        for (var v = 0; v < _positions.Count; v++) _weights.Add(source.WeightsOf(v));
        _names = [.. Enumerable.Range(0, _positions.Count).Select(source.NameOf)];
        for (var v = 0; v < _positions.Count; v++)
        {
            _merged.Add(-1);
            _vertexFaces.Add([]);
        }
        foreach (var group in source.Groups)
        {
            var order = new List<int>(group.Faces.Count);
            foreach (var face in group.Faces)
            {
                var id = _faces.Count;
                var usable = MeshFile.IsFaceUsable(face, _sourceVertexCount);
                _faces.Add(new Face
                {
                    Group = _groups.Count,
                    Vertices = face.Vertices,
                    Tones = face.CornerTones,
                    Tone = face.Tone,
                    Gradient = face.Gradient,
                    Smooth = face.Smooth,
                    Plane = face.Plane,
                    Line = face.Line,
                    Column = face.Column,
                    Usable = usable,
                    Original = face,
                });
                if (usable)
                    foreach (var v in face.Vertices) _vertexFaces[v].Add(id);
                order.Add(id);
            }
            _groupOrder.Add(order);
            _groups.Add(group);
        }
        _sourceFaceCount = _faces.Count;
        foreach (var edge in source.SharpEdges) _sharp.Add(MeshTopology.Key(edge.A, edge.B));
    }

    // ---- vertices ----

    public int VertexCount => _positions.Count;
    public bool IsVertexLive(int v) => (uint)v < (uint)_merged.Count && _merged[v] == -1;
    public Vector3 Position(int v) => _positions[v];
    public void SetPosition(int v, Vector3 position) => _positions[v] = position;

    // A vertex's skin weights (null: none), and setting them (an added vertex has none).
    public MeshWeight[]? Weights(int v) => _weights[v];
    public void SetWeights(int v, MeshWeight[]? weights) => _weights[v] = weights;

    // Its name ("": none).
    public string Name(int v) => _names[v];
    public void SetName(int v, string name) => _names[v] = name;

    public int AddVertex(Vector3 position)
    {
        _positions.Add(position);
        _names.Add("");
        _lines.Add(0);
        _weights.Add(null);
        _merged.Add(-1);
        _vertexFaces.Add([]);
        return _positions.Count - 1;
    }

    // A new vertex at `position` that lies a share t of the way from a to b (an edge split): what
    // a vertex carries besides its position comes from a and b by t (skin weights:
    // MeshFile.LerpWeights); VertexBetween remembers where it came from.
    public int AddVertexBetween(int a, int b, float t, Vector3 position)
    {
        var weights = MeshFile.LerpWeights(_weights[a], _weights[b], t);
        var v = AddVertex(position);
        _weights[v] = weights;
        _between[v] = (a, b, t);
        return v;
    }

    // Where an added vertex came from (AddVertexBetween), or null.
    public (int A, int B, float T)? VertexBetween(int v) => _between.TryGetValue(v, out var between) ? between : null;

    // A vertex with no face left goes; mergeInto: what named it names that vertex.
    public void RemoveVertex(int v, int mergeInto = -1)
    {
        if (!IsVertexLive(v)) return;
        if (_vertexFaces[v].Count > 0) throw new InvalidOperationException($"vertex {v} still has {_vertexFaces[v].Count} faces");
        if (mergeInto == v || (mergeInto >= 0 && !IsVertexLive(mergeInto))) throw new ArgumentException($"can't merge vertex {v} into {mergeInto}", nameof(mergeInto));
        _merged[v] = mergeInto >= 0 ? mergeInto : -2;
    }

    // The live faces using a vertex (ids ascending as they were added; don't keep across changes).
    public IReadOnlyList<int> VertexFaces(int v) => _vertexFaces[v];

    // The vertices sharing an edge with v.
    public void Neighbours(int v, HashSet<int> result)
    {
        result.Clear();
        foreach (var f in _vertexFaces[v])
        {
            var corners = _faces[f].Vertices;
            var at = Array.IndexOf(corners, v);
            result.Add(corners[(at + 1) % corners.Length]);
            result.Add(corners[(at + corners.Length - 1) % corners.Length]);
        }
    }

    // ---- faces ----

    public int FaceCount => _faces.Count;
    // Not removed, and a polygon the operators work on (the file's unusable faces are left alone).
    public bool IsFaceLive(int f) => (uint)f < (uint)_faces.Count && !_faces[f].Removed && _faces[f].Usable;
    public int[] FaceVertices(int f) => _faces[f].Vertices;
    public float CornerTone(int f, int corner) => _faces[f].Tones is { } tones ? tones[corner] : _faces[f].Tone;
    public bool HasCornerTones(int f) => _faces[f].Tones != null;
    public float FaceTone(int f) => _faces[f].Tone;
    public string FaceGradient(int f) => _faces[f].Gradient;
    public int FaceGroup(int f) => _faces[f].Group;
    public string FacePlane(int f) => _faces[f].Plane;

    public void SetFacePlane(int f, string plane)
    {
        _faces[f].Changed |= _faces[f].Plane != plane;
        _faces[f].Plane = plane;
    }

    public void SetFaceSmooth(int f, bool? smooth)
    {
        _faces[f].Changed |= _faces[f].Smooth != smooth;
        _faces[f].Smooth = smooth;
    }

    // Whether its corners are smooth up to the marked edges, with no angle but the mesh's own.
    public bool IsFaceSmoothToMarks(int f) => (_faces[f].Smooth ?? _groups[_faces[f].Group].Smooth) == true;

    // Whether an edge between these faces, unmarked, joins them as the import sees it (MeshIslands, MeshNormals.Fans).
    public bool Joins(IReadOnlyList<int> sides)
    {
        if (sides.Count != 2) return false;
        var (x, y) = (Angle(sides[0]), Angle(sides[1]));
        if (x < 0f || x != y) return false;
        if (x >= 180f) return true;
        var (a, b) = (FaceNormal(sides[0]), FaceNormal(sides[1]));
        var length = a.Length() * b.Length();
        return length > 0f && Vector3.Dot(a, b) / length >= MeshNormals.MinDot(x);

        float Angle(int f)
        {
            var group = _groups[_faces[f].Group];
            var flag = _faces[f].Smooth ?? group.Smooth;
            return flag == false ? -1f : flag == true ? _source.GroupMarkedSmoothAngle(group) : _source.GroupSmoothAngle(group);
        }
    }

    public void SetFaceGradient(int f, string gradient)
    {
        _faces[f].Changed |= _faces[f].Gradient != gradient;
        _faces[f].Gradient = gradient;
    }

    // One colour for the whole face.
    public void SetFaceColour(int f, string gradient, float tone)
    {
        var face = _faces[f];
        face.Changed |= face.Tones != null || face.Gradient != gradient || face.Tone != tone;
        (face.Gradient, face.Tone, face.Tones) = (gradient, tone, null);
    }

    // The colour another face has, corner by corner.
    public void SetFaceLook(int f, MeshFace of)
    {
        if (of.CornerTones is not { } tones) { SetFaceColour(f, of.Gradient, of.Tone); return; }
        var face = _faces[f];
        face.Changed |= face.Gradient != of.Gradient || face.Tones == null || !face.Tones.AsSpan().SequenceEqual(tones);
        (face.Gradient, face.Tones) = (of.Gradient, [.. tones]);
    }

    public float[] CornerTones(int f)
    {
        var face = _faces[f];
        var tones = new float[face.Vertices.Length];
        for (var k = 0; k < tones.Length; k++) tones[k] = CornerTone(f, k);
        return tones;
    }

    public Vector3 FaceNormal(int f) => MeshNormals.Newell(_positions, _faces[f].Vertices);
    public float FaceArea(int f) => FaceNormal(f).Length() * 0.5f;

    public Vector3 FaceCenter(int f)
    {
        var sum = Vector3.Zero;
        foreach (var v in _faces[f].Vertices) sum += _positions[v];
        return _faces[f].Vertices.Length > 0 ? sum / _faces[f].Vertices.Length : sum;
    }

    public void RemoveFace(int f)
    {
        var face = _faces[f];
        if (face.Removed) return;
        if (face.Usable) Unlink(f);
        face.Removed = true;
    }

    // New corners for a face, a tone each; it keeps everything else.
    public void SetFace(int f, int[] vertices, float[] tones)
    {
        var face = _faces[f];
        if (face.Removed || !face.Usable) throw new InvalidOperationException($"face {f} can't be changed");
        CheckPolygon(vertices, tones);
        Unlink(f);
        face.Vertices = vertices;
        SetTones(face, tones);
        face.Changed = true;
        Link(f);
    }

    // A new face with a template's attributes (gradient, smooth, group, line), placed right
    // after it in its group (after: false, at the group's end). template -1: the last group,
    // no gradient.
    public int AddFace(int template, int[] vertices, float[] tones, bool after = true)
    {
        CheckPolygon(vertices, tones);
        var face = new Face { Usable = true, Changed = true, Vertices = vertices, Tone = MeshFile.DefaultTone };
        if (template >= 0)
        {
            var t = _faces[template];
            face.Group = t.Group;
            face.Gradient = t.Gradient;
            face.Smooth = t.Smooth;
            face.Plane = t.Plane;
            face.Tone = t.Tone;
            face.Line = t.Line;
            face.Column = t.Column;
        }
        else
        {
            if (_groups.Count == 0)
            {
                _groups.Add(new MeshFaceGroup());
                _groupOrder.Add([]);
            }
            face.Group = _groups.Count - 1;
        }
        SetTones(face, tones);
        var id = _faces.Count;
        _faces.Add(face);
        var order = _groupOrder[face.Group];
        var at = template >= 0 && after ? order.IndexOf(template) : -1;
        if (at >= 0) order.Insert(at + 1, id);
        else order.Add(id);
        Link(id);
        return id;
    }

    private void CheckPolygon(int[] vertices, float[] tones)
    {
        if (vertices.Length < 3) throw new ArgumentException($"a face needs 3 corners, not {vertices.Length}");
        if (tones.Length != vertices.Length) throw new ArgumentException($"{tones.Length} tones for {vertices.Length} corners");
        for (var i = 0; i < vertices.Length; i++)
        {
            if (!IsVertexLive(vertices[i])) throw new ArgumentException($"vertex {vertices[i]} isn't in the mesh");
            for (var j = i + 1; j < vertices.Length; j++)
                if (vertices[i] == vertices[j]) throw new ArgumentException($"vertex {vertices[i]} twice in a face");
        }
    }

    // Per-corner tones, or one tone when they are all the same.
    private static void SetTones(Face face, float[] tones)
    {
        var same = true;
        for (var k = 1; k < tones.Length; k++) same &= tones[k] == tones[0];
        if (same)
        {
            face.Tone = tones[0];
            face.Tones = null;
        }
        else
            face.Tones = tones;
    }

    private void Link(int f)
    {
        foreach (var v in _faces[f].Vertices) _vertexFaces[v].Add(f);
    }

    private void Unlink(int f)
    {
        foreach (var v in _faces[f].Vertices) _vertexFaces[v].Remove(f);
    }

    // ---- edges ----

    // The live faces having the edge a-b (either way round).
    public void EdgeFaces(int a, int b, List<int> result)
    {
        result.Clear();
        foreach (var f in _vertexFaces[a])
            if (HasEdge(f, a, b)) result.Add(f);
    }

    public int EdgeFaceCount(int a, int b)
    {
        var count = 0;
        foreach (var f in _vertexFaces[a])
            if (HasEdge(f, a, b)) count++;
        return count;
    }

    public bool HasEdge(int f, int a, int b) => HasDirectedEdge(f, a, b) || HasDirectedEdge(f, b, a);

    // Whether face f's loop goes from a straight to b.
    public bool HasDirectedEdge(int f, int a, int b)
    {
        var v = _faces[f].Vertices;
        var at = Array.IndexOf(v, a);
        return at >= 0 && v[(at + 1) % v.Length] == b;
    }

    public bool IsSharp(int a, int b)
    {
        var key = MeshTopology.Key(a, b);
        return _sharpAdded.Contains(key) || (_sharp.Contains(key) && !_sharpRemoved.Contains(key));
    }

    public void SetSharp(int a, int b, bool sharp)
    {
        var key = MeshTopology.Key(a, b);
        if (sharp)
        {
            _sharpRemoved.Remove(key);
            if (!_sharp.Contains(key)) _sharpAdded.Add(key);
        }
        else
        {
            _sharpAdded.Remove(key);
            if (_sharp.Contains(key)) _sharpRemoved.Add(key);
        }
    }

    // ---- the selection after ----

    public void SelectVertex(int v) => _selectVertices.Add(v);
    public void SelectFace(int f) => _selectFaces.Add(f);
    public void SelectEdge(int a, int b) => _selectEdges.Add((a, b));
    public void SetActiveVertex(int v) => _active = (MeshElementKind.Vertex, v, -1);
    public void SetActiveEdge(int a, int b) => _active = (MeshElementKind.Edge, a, b);
    public void SetActiveFace(int f) => _active = (MeshElementKind.Face, f, -1);

    // ---- commit ----

    public readonly record struct Result(MeshFile Mesh, MeshTopology Topology, MeshSelection Selection, int[] VertexMap, int[] FaceMap);

    public Result Commit()
    {
        // Vertices: the kept ones in order; a merged one takes what it merged into.
        var vertexMap = new int[_positions.Count];
        var vertices = new List<Vector3>(_positions.Count);
        var lines = new List<int>(_positions.Count);
        var names = new List<string>(_positions.Count);
        for (var v = 0; v < _positions.Count; v++)
        {
            if (_merged[v] != -1)
            {
                vertexMap[v] = -1;
                continue;
            }
            vertexMap[v] = vertices.Count;
            vertices.Add(_positions[v]);
            lines.Add(_lines[v]);
            names.Add(_names[v]);
        }
        Dictionary<int, List<MeshWeight[]?>>? mergedWeights = null;
        for (var v = 0; v < _positions.Count; v++)
        {
            if (_merged[v] < 0) continue;
            var root = v;
            for (var guard = 0; _merged[root] >= 0 && guard < _merged.Count; guard++) root = _merged[root];
            vertexMap[v] = _merged[root] == -1 ? vertexMap[root] : -1;
            if (_merged[root] != -1) continue;
            if (names[vertexMap[root]].Length == 0) names[vertexMap[root]] = _names[v];
            mergedWeights ??= [];
            if (!mergedWeights.TryGetValue(root, out var into)) mergedWeights[root] = into = [_weights[root]];
            into.Add(_weights[v]);
        }

        // Weights: each kept vertex's, merges averaged; none at all stays none.
        List<MeshWeight[]?> weights = [];
        for (var v = 0; v < _positions.Count; v++)
        {
            if (_merged[v] != -1) continue;
            weights.Add(mergedWeights != null && mergedWeights.TryGetValue(v, out var merged)
                ? MeshFile.MergeWeights(merged)
                : _weights[v]);
        }
        var lastWeighted = weights.FindLastIndex(w => w != null);
        weights.RemoveRange(lastWeighted + 1, weights.Count - lastWeighted - 1);

        // Faces in group order; the file's unusable faces keep their out-of-range indices out of
        // range by as much.
        var groups = new List<MeshFaceGroup>();
        var faceMap = new int[_faces.Count];
        Array.Fill(faceMap, -1);
        var faceEdges = new HashSet<(int, int)>();
        var flat = 0;
        for (var g = 0; g < _groups.Count; g++)
        {
            var source = _groups[g];
            var group = source.CloneShallow();
            group.Faces = [];
            foreach (var id in _groupOrder[g])
            {
                var face = _faces[id];
                if (face.Removed) continue;
                var corners = new int[face.Vertices.Length];
                var dropped = false;
                for (var k = 0; k < corners.Length; k++)
                {
                    var v = face.Vertices[k];
                    if (v < 0) corners[k] = v;
                    else if (!face.Usable && v >= _sourceVertexCount) corners[k] = v - _sourceVertexCount + vertices.Count;
                    else if (vertexMap[v] < 0) dropped = true;
                    else corners[k] = vertexMap[v];
                }
                if (dropped) continue;
                faceMap[id] = flat++;
                if (face.Usable)
                    for (var k = 0; k < corners.Length; k++)
                        faceEdges.Add(MeshTopology.Key(corners[k], corners[(k + 1) % corners.Length]));
                if (!face.Changed && face.Original != null && corners.AsSpan().SequenceEqual(face.Original.Vertices))
                {
                    group.Faces.Add(face.Original);
                    continue;
                }
                group.Faces.Add(new MeshFace
                {
                    Vertices = corners,
                    Gradient = face.Gradient,
                    Tone = face.Tone,
                    CornerTones = face.Tones == null ? null : (float[])face.Tones.Clone(),
                    Smooth = face.Smooth,
                    Plane = face.Plane,
                    Line = face.Line,
                    Column = face.Column,
                });
            }
            if (group.Faces.Count > 0) groups.Add(group);
        }

        // Sharp edges by their ends.
        var sharp = new List<MeshEdge>();
        var sharpSeen = new HashSet<(int, int)>();
        var topology = _selection.Topology;
        foreach (var edge in _source.SharpEdges)
        {
            var valid = edge.A >= 0 && edge.B >= 0 && edge.A < _sourceVertexCount && edge.B < _sourceVertexCount && edge.A != edge.B;
            if (!valid)
            {
                // Never an edge: carried as it was (the importer reports it), its out-of-range
                // ends kept out of range.
                sharp.Add(edge with { A = Offset(edge.A, vertices.Count), B = Offset(edge.B, vertices.Count) });
                continue;
            }
            if (_sharpRemoved.Contains(MeshTopology.Key(edge.A, edge.B))) continue;
            var a = vertexMap[edge.A];
            var b = vertexMap[edge.B];
            if (a < 0 || b < 0 || a == b) continue;
            var key = MeshTopology.Key(a, b);
            var wasEdge = topology.VertexCount == _sourceVertexCount && topology.FindEdge(edge.A, edge.B) >= 0;
            if (wasEdge && !faceEdges.Contains(key)) continue;
            if (!sharpSeen.Add(key)) continue;
            sharp.Add(edge with { A = a, B = b });
        }
        foreach (var (ea, eb) in _sharpAdded)
        {
            var a = vertexMap[ea];
            var b = vertexMap[eb];
            if (a < 0 || b < 0 || a == b) continue;
            var key = MeshTopology.Key(a, b);
            if (!faceEdges.Contains(key) || !sharpSeen.Add(key)) continue;
            sharp.Add(new MeshEdge(key.Item1, key.Item2, 0, 0));
        }

        // Everything but the topology is the source's (a variant's parent and overrides too).
        var mesh = _source.Copy();
        mesh.Vertices = vertices;
        mesh.VertexLines = lines;
        mesh.VertexNames = MeshFile.Trimmed(names);
        mesh.Groups = groups;
        mesh.SharpEdges = sharp;
        mesh.Weights = weights;
        mesh.Diagnostics = [];
        var built = MeshTopology.Build(mesh);

        // The selection: the operator's elements on the new mesh.
        var select = new List<MeshElement>();
        foreach (var v in _selectVertices)
            if (vertexMap[v] >= 0) select.Add(new MeshElement(MeshElementKind.Vertex, vertexMap[v]));
        foreach (var (a, b) in _selectEdges)
            if (EdgeOf(built, vertexMap, a, b) is var e and >= 0) select.Add(new MeshElement(MeshElementKind.Edge, e));
        foreach (var f in _selectFaces)
            if (faceMap[f] >= 0) select.Add(new MeshElement(MeshElementKind.Face, faceMap[f]));
        var active = _active.Kind switch
        {
            MeshElementKind.Vertex when vertexMap[_active.A] >= 0 => new MeshElement(MeshElementKind.Vertex, vertexMap[_active.A]),
            MeshElementKind.Edge when EdgeOf(built, vertexMap, _active.A, _active.B) is var e and >= 0 => new MeshElement(MeshElementKind.Edge, e),
            MeshElementKind.Face when faceMap[_active.A] >= 0 => new MeshElement(MeshElementKind.Face, faceMap[_active.A]),
            _ => MeshElement.None,
        };
        var sourceVertexMap = vertexMap.AsSpan(0, _sourceVertexCount).ToArray();
        var sourceFaceMap = faceMap.AsSpan(0, _sourceFaceCount).ToArray();
        var selection = MeshSelection.Remapped(_selection, built, sourceVertexMap, sourceFaceMap, select, active);
        return new Result(mesh, built, selection, vertexMap, faceMap);
    }

    private static int EdgeOf(MeshTopology topology, int[] vertexMap, int a, int b)
    {
        if ((uint)a >= (uint)vertexMap.Length || (uint)b >= (uint)vertexMap.Length) return -1;
        var ma = vertexMap[a];
        var mb = vertexMap[b];
        return ma >= 0 && mb >= 0 && ma != mb ? topology.FindEdge(ma, mb) : -1;
    }

    private int Offset(int index, int vertexCount) => index >= _sourceVertexCount ? index - _sourceVertexCount + vertexCount : index;
}
