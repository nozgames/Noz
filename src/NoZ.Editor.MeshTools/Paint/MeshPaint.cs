//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  UV paint on a native mesh's palette (the model; the editor's mode is MeshEditor.Paint.cs):
//  which gradient each face is on and its tone along it, painted in the view like vertex paint.
//  The rules:
//
//    brushes     Raise, Lower and Smooth only change tone, never a gradient. Raise and Lower are
//                relative: they move the tones under the brush up (lighter, toward 1) or down
//                (darker, toward 0) by strength x falloff, no target tone. A stroke moves a
//                corner at most strength x the largest falloff it got in that stroke, from where
//                it was when the stroke began (so the dabs along a drag never build up; a new
//                stroke over the same place moves it again). Smooth pulls toward the mean of the
//                edge neighbours on the same gradient. Fill and Face put faces on a gradient
//                (every corner at a tone).
//    draw        DrawDab, the editor's Hard brush: absolute, toward a tone on a gradient. A corner
//                under it already on the gradient moves from its tone at the stroke's start toward
//                the tone by strength x falloff (Hard: 1 inside the circle) of the way, at most that
//                much a stroke (weight paint's Draw toward Weight); a face under it on another
//                gradient goes onto the gradient at the tone, every corner, as a Face dab puts it
//                (its old tone means nothing on the new gradient), once a stroke. A stroke is Draw
//                dabs alone; the groups are made again after it when a face changed gradient.
//    falloff     Soft: smoothstep from 1 at the brush centre to 0 at its edge; Hard: 1 inside.
//    face        FaceDab, Fill under the brush: every face that shows under the brush circle
//                (any of it: a ray through the brush hits it, MeshBrushCover's grid and the
//                cursor, or, for a face smaller than the grid, a ray at its outline's point
//                nearest the cursor) goes onto the gradient at the tone, all its corners, one
//                flat colour; no falloff or strength. Only its own corners change: a neighbour
//                sharing a vertex (same gradient or not) keeps its tones, so the edge between
//                them is hard. A face is painted once a stroke (the first dab that covers it).
//                A stroke is Face dabs or Raise/Lower/Smooth dabs, not both. After a stroke that moved
//                faces to other gradients the groups are made again (on the new gradients). A
//                later Raise/Lower keeps such a hard tone edge (both sides move by the same
//                amount); a Smooth stroke touching a vertex where a flat face meets another face
//                on the same gradient at another tone evens those corners out (the group rule
//                below), as after a Fill: the hard tone edge blends there.
//    covers      the brush paints wherever it is, not only where a vertex is under it
//                (MeshBrushCover): a corner takes the falloff at the nearest point under the
//                brush of its area of the face (the part of the face nearer to it than to the
//                face's other corners) that shows, or at its vertex when the vertex itself shows
//                under the brush, whichever is more. So a brush inside a big face paints the
//                corners of the part it covers (all four at a quad's middle, one near a corner),
//                and a face whose corners all hide behind other faces is painted where it shows.
//                A vertex under the brush paints every corner of it; an area paints only its
//                face's gradient's corners there (a face on another gradient isn't under it).
//    groups      a vertex's corners on the same gradient (paintable: not on a face outside the
//                mask) move together: Raise and
//                Lower move each of them by the same amount (a tone edge between them stays as
//                it is), Smooth evens them out to their mean the first time a stroke touches the
//                vertex; on different gradients they stay independent (the hard material edge).
//    faces       the brushes paint every face that shows, except the faces outside the mask
//                (masked: per face, given; the editor's selection mask, MeshPaint.OutsideMask:
//                with faces selected, every other face): those still show, hide what is behind
//                them and can be sampled, but no brush, Face dab or Fill changes them. Their
//                corners are in no group, so at a vertex a selected face shares with one outside
//                the selected face's corner moves and the other's keeps its tone (the mask's edge
//                is a hard tone edge; the face outside looks the same as before). Hidden faces
//                never (nor are they picked, sampled or in the way). Fill may be limited further
//                (the editor's: the selected ones, if any); Face isn't.
//    visible     only the surface the view shows: vertices facing the view and not behind the
//                mesh (a ray from the eye to the vertex hits nothing first), and the areas the
//                rays through the brush hit first (MeshRayTree over the faces that aren't
//                hidden, at the positions given: SetPositions, the posed surface when a clip is
//                posed).
//    clamping    tones stay in 0..1 on their own gradient (a Raise past 1 stops at 1).
//    commit      a stroke works on its own tones (the editor shows them live through
//                MeshEditSurface; FaceGradient is a face's gradient as the stroke has it) and
//                ends as new faces (MeshFace.WithColour: tones to 0.001, one `tone` when a
//                face's corners are equal, else one per corner; a Face stroke's faces on their
//                new gradient), one undo step; the model keeps them (its faces, tones, groups).
//
//  Corners are numbered face by face in Source's face order (FaceFirstCorner(f) + k).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshPaintFalloff { Soft, Hard }

public enum MeshPaintBrush { Raise, Lower, Smooth }

// What the brush sees: the view's projection (View3D's, reversed-Z), its size in pixels, the
// eye, the direction toward the viewer (orthographic) and whether it is perspective.
public readonly record struct MeshPaintView(Matrix4x4 ViewProjection, Vector2 Pixels, Vector3 Eye, Vector3 Toward, bool Perspective);

public readonly record struct MeshPaintSample(int Face, int Corner, string Gradient, float Tone);

public readonly record struct MeshPaintPickerEntry(string Name, int Slot, string Category, int Uses);

public sealed class MeshPaint
{
    public const float Spacing = 0.1f;              // dab spacing, a share of the radius (Blender's 10 %)
    public const float SmoothPerRadius = 0.5f;      // smoothing pull per radius of travel at strength 1 (2 was far too strong)

    private MeshFace[] _faces = [];
    private readonly int[] _faceFirst;
    private readonly int[] _cornerFace;
    private readonly int[] _cornerVertex;
    private readonly float[] _tone;
    private readonly int[] _faceGradient;
    private readonly bool[] _usable;
    private readonly bool[] _hidden;
    private readonly bool[] _masked;
    private readonly bool[] _paintable;
    private readonly Vector3[] _positions;
    private readonly Vector3[] _normals;
    private readonly int[] _triangleCorners;      // the rest triangulation of the faces shown
    private readonly int[] _triangleFaces;
    private MeshRayTree _tree;
    private float _eps;
    private float _reach;
    private Vector3 _center;

    // Groups: the paintable corners of one vertex on one gradient.
    private int[] _cornerGroup = [];
    private int _groupCount;
    private int[] _groupStart = [], _groupCorners = [];
    private int[] _vertexGroupStart = [], _vertexGroups = [];
    private int[] _neighbourStart = [], _neighbours = [];
    private bool[] _vertexPaintable = [];

    // The stroke.
    private bool _inStroke;
    private MeshPaintView _view;
    private Vector2[] _pixels = [];
    private bool[] _inView = [];
    private bool[] _front = [];
    private sbyte[] _visible = [];
    private bool[] _groupTouched = [];
    private float[] _groupWeight = [];
    // Raise / Lower: the largest falloff each group got this stroke, the tones at its start.
    private float[] _groupReach = [];
    private float[] _origin = [];
    private readonly MeshBrushCover _cover = new();
    private readonly List<(int Face, int Corner, float Weight)> _covered = [];
    private bool[] _faceDirty = [];
    private readonly List<int> _dirtyFaces = [];
    private readonly List<int> _brush = [];       // the dab's groups (their weight: _groupWeight)
    private readonly List<(int Group, float Tone)> _pending = [];
    private readonly List<int> _changed = [];
    // A Face stroke: each face's new gradient (null: not painted this stroke), the dab's faces.
    private enum StrokeKind { None, Brush, Face, Draw }
    private StrokeKind _strokeKind;
    private string?[] _strokeGradient = [];
    private bool[] _faceHit = [];
    private readonly List<int> _faceHits = [];

    public MeshFile Source { get; private set; }
    public int FaceCount => _faces.Length;
    public int CornerCount => _tone.Length;
    public int GroupCount => _groupCount;
    public bool InStroke => _inStroke;
    public int PaintableFaceCount { get; private set; }
    // Faces outside the mask that show (shown, not paintable).
    public int MaskedFaceCount { get; private set; }
    // The corners the last dab changed, and the faces the stroke has changed so far.
    public IReadOnlyList<int> Changed => _changed;
    public IReadOnlyList<int> DirtyFaces => _dirtyFaces;

    // hidden: per face (null: none hidden); masked: per face, shown but never painted (null:
    // none; the editor's selection mask, OutsideMask).
    public MeshPaint(MeshFile source, bool[]? hidden = null, bool[]? masked = null)
    {
        Source = source;
        var faces = new List<MeshFace>();
        foreach (var face in source.Faces) faces.Add(face);
        _faces = [.. faces];
        var nf = _faces.Length;
        _faceFirst = new int[nf + 1];
        for (var f = 0; f < nf; f++) _faceFirst[f + 1] = _faceFirst[f] + _faces[f].Vertices.Length;
        var nc = _faceFirst[nf];
        _cornerFace = new int[nc];
        _cornerVertex = new int[nc];
        _tone = new float[nc];
        _faceGradient = new int[nf];
        _usable = new bool[nf];
        _hidden = new bool[nf];
        _masked = new bool[nf];
        _paintable = new bool[nf];
        _positions = [.. source.Vertices];
        _normals = new Vector3[_positions.Length];

        var gradients = new Dictionary<string, int>(StringComparer.Ordinal);
        var corners = new List<int>();
        var triangleFaces = new List<int>();
        var polygon = new List<Vector3>();
        for (var f = 0; f < nf; f++)
        {
            var face = _faces[f];
            var v = face.Vertices;
            if (!gradients.TryGetValue(face.Gradient, out var id)) gradients[face.Gradient] = id = gradients.Count;
            _faceGradient[f] = id;
            for (var k = 0; k < v.Length; k++)
            {
                var c = _faceFirst[f] + k;
                _cornerFace[c] = f;
                _cornerVertex[c] = v[k];
                _tone[c] = Math.Clamp(face.CornerTone(k), 0f, 1f);
            }
            _hidden[f] = hidden != null && f < hidden.Length && hidden[f];
            _masked[f] = masked != null && f < masked.Length && masked[f];
            if (!MeshFile.IsFaceUsable(face, _positions.Length)) continue;
            var normal = Newell(_positions, v);
            if (normal.LengthSquared() < 1e-24f) continue;
            _usable[f] = true;
            foreach (var index in v) _normals[index] += normal;     // area-weighted
            if (_hidden[f]) continue;
            polygon.Clear();
            foreach (var index in v) polygon.Add(_positions[index]);
            foreach (var (a, b, c) in MeshImporter.Triangulate(polygon, Identity(v.Length), Vector3.Normalize(normal)))
            {
                corners.Add(v[a]);
                corners.Add(v[b]);
                corners.Add(v[c]);
                triangleFaces.Add(f);
            }
        }
        for (var i = 0; i < _normals.Length; i++)
            if (_normals[i].LengthSquared() > 1e-24f) _normals[i] = Vector3.Normalize(_normals[i]);
        _triangleCorners = [.. corners];
        _triangleFaces = [.. triangleFaces];
        _tree = new MeshRayTree(_positions, _triangleCorners, _triangleFaces);
        Bounds();
        BuildGroups();
    }

    // ---- positions (the posed surface) ----

    // Where the brush sees the vertices (as many as Source's): the rest positions, or a pose's
    // (the editor's UV paint on a posed clip), so what it hits is what the view shows.
    public void SetPositions(ReadOnlySpan<Vector3> positions)
    {
        if (_inStroke) throw new InvalidOperationException("the positions can't change during a stroke");
        if (positions.Length != _positions.Length) throw new ArgumentException("one position a vertex", nameof(positions));
        if (!positions.Overlaps(_positions)) positions.CopyTo(_positions);
        Array.Clear(_normals);
        for (var f = 0; f < _faces.Length; f++)
        {
            if (!_usable[f]) continue;
            var v = _faces[f].Vertices;
            var normal = Newell(_positions, v);     // area-weighted
            foreach (var index in v) _normals[index] += normal;
        }
        for (var i = 0; i < _normals.Length; i++)
            if (_normals[i].LengthSquared() > 1e-24f) _normals[i] = Vector3.Normalize(_normals[i]);
        _tree = new MeshRayTree(_positions, _triangleCorners, _triangleFaces);
        Bounds();
    }

    public Vector3 Position(int vertex) => _positions[vertex];

    private void Bounds()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in _positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        var diagonal = _positions.Length > 0 ? (max - min).Length() : 1f;
        _eps = MathF.Max(1e-6f, diagonal * 1e-4f);
        _reach = diagonal + 1f;
        _center = _positions.Length > 0 ? (min + max) * 0.5f : Vector3.Zero;
    }

    private static int[] Identity(int count)
    {
        var result = new int[count];
        for (var i = 0; i < count; i++) result[i] = i;
        return result;
    }

    // ---- what it paints, and groups ----

    public bool IsPaintable(int face) => _paintable[face];
    public bool IsMasked(int face) => _masked[face];

    // The Fill tool's region (MeshEditor.Tools.cs): the faces joined to `seed` through shared
    // edges on its gradient (any tone), the paint bucket's same-colour area, among the faces the
    // brushes may paint (shown, inside the mask); null when the seed isn't one of them. The
    // topology is the document's, its faces Source's.
    public bool[]? Region(MeshTopology topology, int seed, out int count)
    {
        count = 0;
        if ((uint)seed >= (uint)_faces.Length || seed >= topology.FaceCount || !_paintable[seed]) return null;
        var gradient = _faces[seed].Gradient;
        var region = new bool[_faces.Length];
        var queue = new Queue<int>();
        region[seed] = true;
        queue.Enqueue(seed);
        while (queue.Count > 0)
        {
            var f = queue.Dequeue();
            count++;
            foreach (var e in topology.FaceEdges[f])
                foreach (var g in topology.EdgeFaces(e))
                {
                    if ((uint)g >= (uint)_faces.Length || region[g] || !_paintable[g] ||
                        !string.Equals(_faces[g].Gradient, gradient, StringComparison.Ordinal)) continue;
                    region[g] = true;
                    queue.Enqueue(g);
                }
        }
        return region;
    }

    // The editor's selection as the model takes it: its hidden faces (per face).
    public static bool[] HiddenFaces(MeshSelection selection)
    {
        var hidden = new bool[selection.Topology.FaceCount];
        for (var f = 0; f < hidden.Length; f++) hidden[f] = selection.IsFaceHidden(f);
        return hidden;
    }

    // The paint modes' selection mask (UV and weight paint, the editor's toggle on): with faces
    // selected, the faces outside it (per face: every face that isn't selected and isn't hidden),
    // shown but never painted; null when no face is selected (no mask: every face that shows).
    public static bool[]? OutsideMask(MeshSelection selection)
    {
        if (selection.FaceCount == 0) return null;
        var outside = new bool[selection.Topology.FaceCount];
        for (var f = 0; f < outside.Length; f++) outside[f] = !selection.IsFaceSelected(f) && !selection.IsFaceHidden(f);
        return outside;
    }

    // Fill's faces: the selected ones (per face), or null when none is (every face that shows).
    public static bool[]? SelectedFaces(MeshSelection selection)
    {
        if (selection.FaceCount == 0) return null;
        var selected = new bool[selection.Topology.FaceCount];
        foreach (var f in selection.SelectedFaces()) selected[f] = true;
        return selected;
    }

    private void BuildGroups()
    {
        var nf = _faces.Length;
        PaintableFaceCount = 0;
        MaskedFaceCount = 0;
        for (var f = 0; f < nf; f++)
        {
            _paintable[f] = _usable[f] && !_hidden[f] && !_masked[f];
            if (_paintable[f]) PaintableFaceCount++;
            else if (_usable[f] && !_hidden[f]) MaskedFaceCount++;
        }

        var nc = _tone.Length;
        var nv = _positions.Length;
        _cornerGroup = new int[nc];
        Array.Fill(_cornerGroup, -1);
        var keys = new Dictionary<long, int>();
        var groupVertex = new List<int>();
        var gradientCount = 1L;
        foreach (var g in _faceGradient) gradientCount = Math.Max(gradientCount, g + 1);
        for (var c = 0; c < nc; c++)
        {
            var f = _cornerFace[c];
            if (!_paintable[f]) continue;
            var key = _cornerVertex[c] * gradientCount + _faceGradient[f];
            if (!keys.TryGetValue(key, out var g))
            {
                keys[key] = g = groupVertex.Count;
                groupVertex.Add(_cornerVertex[c]);
            }
            _cornerGroup[c] = g;
        }
        _groupCount = groupVertex.Count;

        _groupStart = new int[_groupCount + 1];
        for (var c = 0; c < nc; c++)
            if (_cornerGroup[c] >= 0) _groupStart[_cornerGroup[c] + 1]++;
        for (var g = 0; g < _groupCount; g++) _groupStart[g + 1] += _groupStart[g];
        _groupCorners = new int[_groupStart[_groupCount]];
        var fill = (int[])_groupStart.Clone();
        for (var c = 0; c < nc; c++)
            if (_cornerGroup[c] >= 0) _groupCorners[fill[_cornerGroup[c]]++] = c;

        _vertexPaintable = new bool[nv];
        _vertexGroupStart = new int[nv + 1];
        foreach (var v in groupVertex)
        {
            _vertexGroupStart[v + 1]++;
            _vertexPaintable[v] = true;
        }
        for (var v = 0; v < nv; v++) _vertexGroupStart[v + 1] += _vertexGroupStart[v];
        _vertexGroups = new int[_groupCount];
        fill = (int[])_vertexGroupStart.Clone();
        for (var g = 0; g < _groupCount; g++) _vertexGroups[fill[groupVertex[g]]++] = g;

        // Neighbours: the groups at the other end of each edge of a paintable face (the face's
        // corners share its gradient), once each.
        var pairs = new HashSet<long>();
        for (var f = 0; f < nf; f++)
        {
            if (!_paintable[f]) continue;
            var n = _faces[f].Vertices.Length;
            for (var k = 0; k < n; k++)
            {
                var a = _cornerGroup[_faceFirst[f] + k];
                var b = _cornerGroup[_faceFirst[f] + (k + 1) % n];
                if (a == b) continue;
                pairs.Add((long)a * _groupCount + b);
                pairs.Add((long)b * _groupCount + a);
            }
        }
        _neighbourStart = new int[_groupCount + 1];
        foreach (var pair in pairs) _neighbourStart[(int)(pair / Math.Max(1, _groupCount)) + 1]++;
        for (var g = 0; g < _groupCount; g++) _neighbourStart[g + 1] += _neighbourStart[g];
        _neighbours = new int[pairs.Count];
        fill = (int[])_neighbourStart.Clone();
        foreach (var pair in pairs) _neighbours[fill[(int)(pair / _groupCount)]++] = (int)(pair % _groupCount);
    }

    // ---- reading ----

    public int FaceFirstCorner(int face) => _faceFirst[face];
    public int FaceCornerCount(int face) => _faceFirst[face + 1] - _faceFirst[face];
    public int CornerFace(int corner) => _cornerFace[corner];
    public int CornerIndex(int corner) => corner - _faceFirst[_cornerFace[corner]];
    public float Tone(int corner) => _tone[corner];
    public float Tone(int face, int corner) => _tone[_faceFirst[face] + corner];
    // The face's gradient as it shows: during a Face stroke the one it was painted onto.
    public string FaceGradient(int face) =>
        face < _strokeGradient.Length && _strokeGradient[face] is { } painted ? painted : _faces[face].Gradient;

    // ---- the stroke ----

    public void BeginStroke(in MeshPaintView view)
    {
        _inStroke = true;
        _view = view;
        var nv = _positions.Length;
        if (_pixels.Length != nv)
        {
            _pixels = new Vector2[nv];
            _inView = new bool[nv];
            _front = new bool[nv];
            _visible = new sbyte[nv];
        }
        if (_groupTouched.Length != _groupCount)
        {
            _groupTouched = new bool[_groupCount];
            _groupWeight = new float[_groupCount];
            _groupReach = new float[_groupCount];
        }
        if (_origin.Length != _tone.Length) _origin = new float[_tone.Length];
        Array.Copy(_tone, _origin, _tone.Length);
        Array.Fill(_visible, (sbyte)-1);
        Array.Clear(_groupTouched);
        Array.Clear(_groupReach);
        _cover.Begin(_tree, _positions, _faces, view, _center, _reach);
        if (_faceDirty.Length != _faces.Length) _faceDirty = new bool[_faces.Length];
        else Array.Clear(_faceDirty);
        if (_strokeGradient.Length != _faces.Length)
        {
            _strokeGradient = new string?[_faces.Length];
            _faceHit = new bool[_faces.Length];
        }
        else Array.Clear(_strokeGradient);
        _strokeKind = StrokeKind.None;
        _dirtyFaces.Clear();
        _changed.Clear();
        for (var v = 0; v < nv; v++)
        {
            _inView[v] = ViewProjection3D.Project(view.ViewProjection, view.Pixels, _positions[v], out _pixels[v]);
            var toward = view.Perspective ? view.Eye - _positions[v] : view.Toward;
            _front[v] = Vector3.Dot(toward, _normals[v]) > 0f;
        }
    }

    // One dab at a point in view pixels. Raise / Lower: each corner under it ends at most
    // strength x falloff above / below its tone when the stroke began (the largest falloff it
    // got in the stroke; clamped to 0..1). step: the stroke's travel since the last dab as a
    // share of the radius (Smooth's rate doesn't depend on the spacing). Returns how many
    // corners changed (Changed lists them).
    public int Dab(Vector2 at, float radius, float strength, MeshPaintFalloff falloff, MeshPaintBrush brush, float step = Spacing)
    {
        if (!_inStroke) throw new InvalidOperationException("a dab needs a stroke (BeginStroke)");
        if (_strokeKind is StrokeKind.Face or StrokeKind.Draw) throw new InvalidOperationException($"a {_strokeKind} stroke takes {_strokeKind} dabs only");
        _strokeKind = StrokeKind.Brush;
        _changed.Clear();
        radius = MathF.Max(1f, radius);
        strength = Math.Clamp(strength, 0f, 1f);

        // The vertices under the brush that show: every corner of them.
        _brush.Clear();
        for (var v = 0; v < _positions.Length; v++)
        {
            if (!_vertexPaintable[v] || !_inView[v] || !_front[v]) continue;
            var d = Vector2.Distance(_pixels[v], at);
            if (d >= radius || !IsVisible(v)) continue;
            var w = Falloff(d / radius, falloff);
            if (w <= 0f) continue;
            for (var i = _vertexGroupStart[v]; i < _vertexGroupStart[v + 1]; i++) Raise(_vertexGroups[i], w);
        }
        // The corners' areas under the brush that show: their corners.
        _cover.Cover(at, radius, falloff, _covered);
        foreach (var (f, k, w) in _covered)
        {
            if (!_paintable[f]) continue;
            var g = _cornerGroup[_faceFirst[f] + k];
            if (g >= 0) Raise(g, w);
        }

        if (brush != MeshPaintBrush.Smooth)
        {
            // Relative: every corner of a group from its tone at the stroke's start, by strength
            // x the largest falloff the group has had this stroke (so a drag's dabs don't add up).
            var sign = brush == MeshPaintBrush.Raise ? 1f : -1f;
            foreach (var g in _brush)
            {
                var w = _groupWeight[g];
                _groupWeight[g] = 0f;
                if (w <= _groupReach[g]) continue;
                _groupReach[g] = w;
                var delta = sign * strength * w;
                for (var i = _groupStart[g]; i < _groupStart[g + 1]; i++)
                {
                    var c = _groupCorners[i];
                    WriteCorner(c, Math.Clamp(_origin[c] + delta, 0f, 1f));
                }
            }
            return _changed.Count;
        }

        // Smooth. First touch: a group (a vertex's corners on one gradient) takes its mean.
        foreach (var g in _brush)
        {
            if (_groupTouched[g]) continue;
            _groupTouched[g] = true;
            WriteGroup(g, GroupMean(g));
        }

        _pending.Clear();
        foreach (var g in _brush)
        {
            var w = _groupWeight[g];
            var mean = GroupMean(g);
            var count = _neighbourStart[g + 1] - _neighbourStart[g];
            if (count == 0) continue;
            var sum = 0f;
            for (var j = _neighbourStart[g]; j < _neighbourStart[g + 1]; j++) sum += GroupMean(_neighbours[j]);
            var pull = Math.Clamp(MathF.Min(1f, SmoothPerRadius * step) * strength * w, 0f, 1f);
            _pending.Add((g, mean + (sum / count - mean) * pull));
        }
        foreach (var g in _brush) _groupWeight[g] = 0f;
        // All at once (Smooth reads the neighbours as they were before this dab).
        foreach (var (g, tone) in _pending) WriteGroup(g, Math.Clamp(tone, 0f, 1f));
        return _changed.Count;
    }

    // One Face dab (Fill under the brush): every face that shows under the circle onto the
    // gradient at the tone, all its corners (no falloff, no strength). Returns how many corners
    // changed (Changed lists them; FaceGradient tells their face's new gradient).
    public int FaceDab(Vector2 at, float radius, string gradient, float tone)
    {
        if (!_inStroke) throw new InvalidOperationException("a dab needs a stroke (BeginStroke)");
        if (_strokeKind is StrokeKind.Brush or StrokeKind.Draw) throw new InvalidOperationException("a Face stroke takes Face dabs only");
        _strokeKind = StrokeKind.Face;
        _changed.Clear();
        radius = MathF.Max(1f, radius);
        tone = Math.Clamp(tone, 0f, 1f);

        // What the rays through the brush hit (the grid and the cursor), from the front.
        _faceHits.Clear();
        _cover.Cover(at, radius, MeshPaintFalloff.Hard, _covered);
        foreach (var (f, _, _) in _covered) HitFace(f);
        // Faces the grid steps over (smaller than its spacing, or slivers): their outline's
        // point nearest the cursor, if inside the circle, tried with a ray of its own.
        for (var f = 0; f < _faces.Length; f++)
            if (_paintable[f] && _strokeGradient[f] == null && !_faceHit[f] && ShowsNear(f, at, radius)) HitFace(f);

        foreach (var f in _faceHits)
        {
            _faceHit[f] = false;
            PaintFace(f, gradient, tone);
        }
        return _changed.Count;
    }

    // One Draw dab (the Hard brush): the corners under the circle toward the tone on the
    // gradient, strength of the way from their tone at the stroke's start (at most that much a
    // stroke: the dabs along a drag don't build up); a face under it on another gradient onto
    // the gradient at the tone, flat. Returns how many corners changed (Changed lists them;
    // FaceGradient tells a moved face's new gradient).
    public int DrawDab(Vector2 at, float radius, float strength, string gradient, float tone)
    {
        if (!_inStroke) throw new InvalidOperationException("a dab needs a stroke (BeginStroke)");
        if (_strokeKind is StrokeKind.Brush or StrokeKind.Face) throw new InvalidOperationException("a Draw stroke takes Draw dabs only");
        _strokeKind = StrokeKind.Draw;
        _changed.Clear();
        radius = MathF.Max(1f, radius);
        strength = Math.Clamp(strength, 0f, 1f);
        tone = Math.Clamp(tone, 0f, 1f);

        // What is under the brush, as a Raise dab finds it (Hard: weight 1 inside).
        _brush.Clear();
        for (var v = 0; v < _positions.Length; v++)
        {
            if (!_vertexPaintable[v] || !_inView[v] || !_front[v]) continue;
            if (Vector2.Distance(_pixels[v], at) >= radius || !IsVisible(v)) continue;
            for (var i = _vertexGroupStart[v]; i < _vertexGroupStart[v + 1]; i++) Raise(_vertexGroups[i], 1f);
        }
        _cover.Cover(at, radius, MeshPaintFalloff.Hard, _covered);
        foreach (var (f, k, w) in _covered)
        {
            if (!_paintable[f]) continue;
            var g = _cornerGroup[_faceFirst[f] + k];
            if (g >= 0) Raise(g, w);
        }

        foreach (var g in _brush)
        {
            var w = _groupWeight[g];
            _groupWeight[g] = 0f;
            var further = w > _groupReach[g];
            if (further) _groupReach[g] = w;
            var share = strength * w;
            for (var i = _groupStart[g]; i < _groupStart[g + 1]; i++)
            {
                var c = _groupCorners[i];
                var f = _cornerFace[c];
                // Moved onto the gradient this stroke: at the tone already.
                if (_strokeGradient[f] != null) continue;
                if (!string.Equals(_faces[f].Gradient, gradient, StringComparison.Ordinal))
                {
                    PaintFace(f, gradient, tone);
                    continue;
                }
                if (further) WriteCorner(c, Math.Clamp(_origin[c] + (tone - _origin[c]) * share, 0f, 1f));
            }
        }
        return _changed.Count;
    }

    private void HitFace(int f)
    {
        if (!_paintable[f] || _strokeGradient[f] != null || _faceHit[f]) return;
        _faceHit[f] = true;
        _faceHits.Add(f);
    }

    // Whether face f shows under the circle where its outline (in view pixels) comes nearest
    // the cursor (a point nudged half a pixel inside the face, so the ray doesn't land on the
    // neighbour across the edge). A cursor inside the outline: the cursor's own ray decided.
    private bool ShowsNear(int f, Vector2 at, float radius)
    {
        var v = _faces[f].Vertices;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        var centroid = Vector2.Zero;
        foreach (var index in v)
        {
            if (!_inView[index]) return false;
            var p = _pixels[index];
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
            centroid += p;
        }
        if (at.X + radius <= min.X || at.X - radius >= max.X || at.Y + radius <= min.Y || at.Y - radius >= max.Y) return false;
        centroid /= v.Length;
        var inside = false;
        var nearest = float.MaxValue;
        var point = Vector2.Zero;
        for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
        {
            var a = _pixels[v[j]];
            var b = _pixels[v[i]];
            if ((a.Y > at.Y) != (b.Y > at.Y) && at.X < (b.X - a.X) * (at.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            var ab = b - a;
            var length = ab.LengthSquared();
            var t = length > 1e-12f ? Math.Clamp(Vector2.Dot(at - a, ab) / length, 0f, 1f) : 0f;
            var q = a + ab * t;
            var d = Vector2.DistanceSquared(q, at);
            if (d >= nearest) continue;
            nearest = d;
            point = q;
        }
        if (inside || nearest >= radius * radius) return false;
        var toward = centroid - point;
        var distance = toward.Length();
        point = distance > 1e-4f ? point + toward / distance * MathF.Min(0.5f, distance * 0.5f) : centroid;
        return _cover.FaceAt(point) == f;
    }

    private void PaintFace(int f, string gradient, float tone)
    {
        _strokeGradient[f] = gradient;
        var regradient = !string.Equals(gradient, _faces[f].Gradient, StringComparison.Ordinal);
        var changed = false;
        for (var c = _faceFirst[f]; c < _faceFirst[f + 1]; c++)
        {
            if (!regradient && MathF.Abs(_tone[c] - tone) <= 1e-7f) continue;
            _tone[c] = tone;
            _changed.Add(c);
            changed = true;
        }
        if (!changed || _faceDirty[f]) return;
        _faceDirty[f] = true;
        _dirtyFaces.Add(f);
    }

    // A group under the dab, at the largest weight it gets.
    private void Raise(int g, float w)
    {
        if (_groupWeight[g] <= 0f) _brush.Add(g);
        if (w > _groupWeight[g]) _groupWeight[g] = w;
    }

    // Ends the stroke: the faces it changed as the file keeps them (indexed as Source's faces,
    // the rest Source's own), or null when no face changed. The model takes the kept tones
    // (Adopt the new Source once the document has it).
    public MeshFace[]? EndStroke()
    {
        if (!_inStroke) return null;
        _inStroke = false;
        MeshFace[]? faces = null;
        foreach (var f in _dirtyFaces)
        {
            var face = _faces[f];
            var first = _faceFirst[f];
            var n = face.Vertices.Length;
            var colour = face.WithColour(FaceGradient(f), _tone.AsSpan(first, n));
            for (var k = 0; k < n; k++) _tone[first + k] = colour.CornerTone(k);
            if (SameColour(face, colour)) continue;
            faces ??= [.. _faces];
            faces[f] = colour;
        }
        // The model keeps what it returns (a Face stroke's gradients: the groups on them).
        if (faces != null)
            foreach (var f in _dirtyFaces) _faces[f] = faces[f];
        Array.Clear(_strokeGradient);
        if ((_strokeKind is StrokeKind.Face or StrokeKind.Draw) && faces != null) RefreshGradients();
        _strokeKind = StrokeKind.None;
        return faces;
    }

    // The faces' gradients again (as the constructor numbers them); the groups made again when
    // a face's gradient changed.
    private void RefreshGradients()
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var changed = false;
        for (var f = 0; f < _faces.Length; f++)
        {
            if (!ids.TryGetValue(_faces[f].Gradient, out var id)) ids[_faces[f].Gradient] = id = ids.Count;
            if (_faceGradient[f] == id) continue;
            _faceGradient[f] = id;
            changed = true;
        }
        if (changed) BuildGroups();
    }

    // The document's Source after a commit of this model's (the same polygons): its faces
    // become this model's, the tones read from them.
    public void Adopt(MeshFile source)
    {
        var at = 0;
        foreach (var face in source.Faces)
        {
            if (at >= _faces.Length || !ReferenceEquals(face.Vertices, _faces[at].Vertices))
                throw new ArgumentException("not the same polygons", nameof(source));
            _faces[at] = face;
            for (var k = 0; k < face.Vertices.Length; k++) _tone[_faceFirst[at] + k] = Math.Clamp(face.CornerTone(k), 0f, 1f);
            at++;
        }
        if (at != _faces.Length) throw new ArgumentException("not the same polygons", nameof(source));
        Source = source;
        RefreshGradients();
    }

    private static bool SameColour(MeshFace a, MeshFace b)
    {
        if (a.Gradient != b.Gradient || a.Vertices.Length != b.Vertices.Length) return false;
        for (var k = 0; k < a.Vertices.Length; k++)
            if (a.CornerTone(k) != b.CornerTone(k)) return false;
        return true;
    }

    private float GroupMean(int g)
    {
        var sum = 0f;
        var start = _groupStart[g];
        var end = _groupStart[g + 1];
        for (var i = start; i < end; i++) sum += _tone[_groupCorners[i]];
        return end > start ? sum / (end - start) : 0f;
    }

    private void WriteGroup(int g, float tone)
    {
        for (var i = _groupStart[g]; i < _groupStart[g + 1]; i++) WriteCorner(_groupCorners[i], tone);
    }

    private void WriteCorner(int c, float tone)
    {
        if (MathF.Abs(_tone[c] - tone) <= 1e-7f) return;
        _tone[c] = tone;
        _changed.Add(c);
        var f = _cornerFace[c];
        if (_faceDirty[f]) return;
        _faceDirty[f] = true;
        _dirtyFaces.Add(f);
    }

    public static float Falloff(float t, MeshPaintFalloff falloff)
    {
        if (t >= 1f) return 0f;
        if (falloff == MeshPaintFalloff.Hard) return 1f;
        var s = Math.Clamp(1f - t, 0f, 1f);
        return s * s * (3f - 2f * s);
    }

    // Facing aside: nothing of the visible surface between the eye and the vertex.
    private bool IsVisible(int v)
    {
        if (_visible[v] >= 0) return _visible[v] > 0;
        var visible = IsUnoccluded(_positions[v], _view);
        _visible[v] = (sbyte)(visible ? 1 : 0);
        return visible;
    }

    private bool IsUnoccluded(Vector3 p, in MeshPaintView view)
    {
        Vector3 start, direction;
        float length;
        if (view.Perspective)
        {
            direction = p - view.Eye;
            length = direction.Length();
            if (length < 1e-12f) return true;
            direction /= length;
            start = view.Eye;
        }
        else
        {
            var toward = Vector3.Normalize(view.Toward);
            length = _reach * 2f;
            start = p + toward * length;
            direction = -toward;
        }
        return !_tree.Raycast(start, direction, length - _eps, out _, out _);
    }

    // Whether the brush could paint vertex v in this view (tests, the verb's info).
    public bool CanReach(int v, in MeshPaintView view)
    {
        if (!_vertexPaintable[v] || !ViewProjection3D.Project(view.ViewProjection, view.Pixels, _positions[v], out _)) return false;
        var toward = view.Perspective ? view.Eye - _positions[v] : view.Toward;
        return Vector3.Dot(toward, _normals[v]) > 0f && IsUnoccluded(_positions[v], view);
    }

    // ---- sample ----

    // The corner nearest the surface point under a view pixel (faces that aren't hidden).
    public MeshPaintSample? Sample(Vector2 at, in MeshPaintView view)
    {
        if (!Matrix4x4.Invert(view.ViewProjection, out var inverse) ||
            !MeshBrushCover.Ray(view, inverse, at, _center, _reach, out var origin, out var direction)) return null;
        if (!_tree.Raycast(origin, direction, float.MaxValue, out var t, out var face)) return null;
        var hit = origin + direction * t;
        var v = _faces[face].Vertices;
        var best = 0;
        for (var k = 1; k < v.Length; k++)
            if (Vector3.DistanceSquared(_positions[v[k]], hit) < Vector3.DistanceSquared(_positions[v[best]], hit)) best = k;
        return new MeshPaintSample(face, best, _faces[face].Gradient, _tone[_faceFirst[face] + best]);
    }

    // ---- fill ----

    // The faces that show (only: those of them it marks, null every one) on a gradient at one
    // tone, as the file keeps them (indexed as Source's faces), or null when none changes.
    public MeshFace[]? Fill(string gradient, float tone, bool[]? only = null) => Fill(gradient, tone, only, out _);

    // filled: the faces put on the gradient (changed or already so).
    public MeshFace[]? Fill(string gradient, float tone, bool[]? only, out int filled)
    {
        MeshFace[]? faces = null;
        filled = 0;
        Span<float> tones = stackalloc float[64];
        for (var f = 0; f < _faces.Length; f++)
        {
            if (!_paintable[f] || (only != null && (f >= only.Length || !only[f]))) continue;
            filled++;
            var face = _faces[f];
            var n = face.Vertices.Length;
            Span<float> buffer = n <= tones.Length ? tones[..n] : new float[n];
            buffer.Fill(tone);
            var colour = face.WithColour(gradient, buffer);
            if (SameColour(face, colour)) continue;
            faces ??= [.. _faces];
            faces[f] = colour;
        }
        return faces;
    }

    // ---- the gradient picker ----

    // The order the add-on lists them in: first the gradients the mesh uses (most faces first),
    // then the palette's by category (the name's prefix before the first '_'): the categories
    // below first, then any other in palette order, names without a prefix last ("Other");
    // palette order inside a category.
    public static readonly string[] CategoryOrder =
        ["skin", "flesh", "fur", "hair", "eye", "bone", "leather", "cloth", "metal", "wood", "stone", "rock", "earth", "plant", "glass", "polymer", "glow"];

    public static string Category(string gradient)
    {
        var cut = gradient.IndexOf('_');
        if (cut <= 0) return "Other";
        return char.ToUpperInvariant(gradient[0]) + gradient[1..cut].ToLowerInvariant();
    }

    public static List<MeshPaintPickerEntry> PickerOrder(MeshPalette? palette, MeshFile mesh)
    {
        var uses = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var face in mesh.Faces)
            if (face.Gradient.Length > 0) uses[face.Gradient] = uses.GetValueOrDefault(face.Gradient) + 1;
        int SlotOf(string name) => palette != null && palette.Slots.TryGetValue(name, out var slot) ? slot : -1;

        var result = new List<MeshPaintPickerEntry>();
        foreach (var (name, count) in uses.OrderByDescending(u => u.Value).ThenBy(u => u.Key, StringComparer.Ordinal))
            result.Add(new MeshPaintPickerEntry(name, SlotOf(name), Category(name), count));
        if (palette == null) return result;

        var rest = palette.Slots.Where(s => !uses.ContainsKey(s.Key)).OrderBy(s => s.Value).ToList();
        int Rank(string name)
        {
            var cut = name.IndexOf('_');
            if (cut <= 0) return int.MaxValue;
            var i = Array.IndexOf(CategoryOrder, name[..cut].ToLowerInvariant());
            return i >= 0 ? i : CategoryOrder.Length;
        }
        // Other categories keep the palette order of their first gradient.
        var firstSlot = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, slot) in rest)
        {
            var category = Category(name);
            if (!firstSlot.ContainsKey(category)) firstSlot[category] = slot;
        }
        foreach (var (name, slot) in rest.OrderBy(s => Rank(s.Key)).ThenBy(s => firstSlot[Category(s.Key)]).ThenBy(s => s.Value))
            result.Add(new MeshPaintPickerEntry(name, slot, Category(name), 0));
        return result;
    }

    private static Vector3 Newell(IReadOnlyList<Vector3> positions, int[] polygon)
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
}
