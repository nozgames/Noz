//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint on a rigged native mesh (the model; the editor's mode is MeshEditor.Weight.cs):
//  how much the active bone moves each vertex, painted in the view as Blender's weight paint,
//  kept simpler. MeshPaint's brush machinery, per vertex instead of per corner:
//
//    brushes     Draw blends the active bone's weight toward Weight by strength x falloff (Weight 0
//                is subtract), from the weight the vertex had when the stroke began, by the
//                largest strength x falloff it got in that stroke: the dabs along a drag never
//                build up (Blender's Draw without Accumulate; a new stroke over the same place
//                moves it again), so Strength 0.1 is a tenth of the way a stroke. Smooth pulls it
//                toward the mean of its edge neighbours'. Both read the weights as they were
//                before the dab.
//    normalise   every touched vertex keeps at most 4 bones summing to 1 (Blender's auto-normalise,
//                MeshFile.WithWeight): the active bone at the value painted, the others scaled
//                to make up the rest. A vertex whose only bone is the active one gives what it
//                loses to the bone's nearest deform ancestor (the forearm's to the upper arm: what
//                a joint's skin blends with); a root bone's keeps 1 (Held counts them).
//    falloff     MeshPaint.Falloff (Soft or Hard) at the nearest point under the brush of the
//                vertex's area of a face that shows (the part of the face nearer to it than to
//                the face's other corners; MeshBrushCover), or at the vertex itself when it
//                shows under the brush, whichever is more: the brush paints wherever it is, not
//                only where a vertex is under it (inside a big face, the vertices whose areas it
//                covers; a face whose corners all hide, where it shows).
//    faces       the vertices of every face that shows and isn't outside the mask (masked: per
//                face, given; the editor's selection mask, MeshPaint.OutsideMask: with faces
//                selected, the vertices of the selected faces, those on the mask's edge too:
//                a weight is a vertex's, so the edge vertex's change shows on the face outside
//                as far as its interpolation reaches, as Blender's face selection mask); faces
//                outside the mask still show and hide what is behind them; hidden faces'
//                vertices never (unless a face that shows has them too).
//    visible     only what the view shows: vertices facing the view and not behind the surface,
//                and the areas the rays through the brush hit first (MeshRayTree over the faces that aren't hidden, at the positions given:
//                SetPositions, the posed surface when a clip is posed).
//    commit      a stroke works on its own weights, unrounded (the editor shows them live and
//                re-skins the touched vertices); it ends as the changed vertices' weights as the
//                file keeps them (to 0.001, summing to 1, MeshFile.NormaliseWeights), one undo
//                step. Non-deform bones are never painted (Refusal says why).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshWeightBrush { Draw, Smooth }

public readonly record struct MeshWeightSample(int Vertex, int Face, float Weight, string? Strongest, float StrongestWeight);

public sealed class MeshWeightPaint
{
    public const float SmoothPerRadius = MeshPaint.SmoothPerRadius;

    private readonly MeshFace[] _faces;
    private readonly bool[] _usable;
    private readonly bool[] _hidden;
    private readonly bool[] _masked;
    private readonly bool[] _paintable;
    private readonly int[] _triangleCorners;      // the rest triangulation of the faces shown
    private readonly int[] _triangleFaces;
    private readonly int[] _neighbourStart, _neighbours;
    private Vector3[] _positions;
    private readonly Vector3[] _normals;
    private MeshRayTree? _tree;
    private MeshRayTree? _occluder;
    private float _occluderSlack;
    private float _eps, _reach;
    private Vector3 _center;
    private bool[] _vertexPaintable = [];

    // The working weights (per vertex, as the file's: bone names) and the active bone's.
    private readonly MeshWeight[]?[] _weights;
    private readonly float[] _active;
    private int _activeBone = -1;
    private string? _fallback;          // the active bone's nearest deform ancestor

    // The stroke.
    private bool _inStroke;
    private MeshPaintView _view;
    private Vector2[] _pixels = [];
    private bool[] _inView = [];
    private bool[] _front = [];
    private sbyte[] _visible = [];
    private bool[] _touched = [];
    private readonly List<int> _touchedList = [];
    private float[] _vertexWeight = [];
    // Draw's per stroke: the weight a vertex had when the stroke first reached it, and the
    // largest strength x falloff it got since (_strokeSeen: reached this stroke).
    private float[] _strokeOrigin = [];
    private float[] _strokeAlpha = [];
    private bool[] _strokeSeen = [];
    private readonly List<int> _brush = [];       // the dab's vertices (their weight: _vertexWeight)
    private readonly MeshBrushCover _cover = new();
    private readonly List<(int Face, int Corner, float Weight)> _covered = [];
    private readonly List<(int Vertex, float Value)> _pending = [];
    private readonly List<int> _changed = [];

    public MeshFile Source { get; private set; }
    public int VertexCount => _positions.Length;
    public int PaintableVertexCount { get; private set; }
    public int PaintableFaceCount { get; private set; }
    public bool InStroke => _inStroke;
    public int ActiveBone => _activeBone;
    public string? ActiveBoneName => _activeBone >= 0 ? Source.Bones[_activeBone].Name : null;
    // The vertices the last dab changed, every vertex the stroke touched so far, and the
    // vertices kept on their only bone this stroke.
    public IReadOnlyList<int> Changed => _changed;
    public IReadOnlyList<int> Touched => _touchedList;
    public int Held { get; private set; }
    public string? Refusal { get; private set; }
    public int TreeBuilds { get; private set; }

    // hidden: per face (null: none hidden; MeshPaint.HiddenFaces makes it from the selection);
    // masked: per face, shown but its vertices not painted unless a painted face has them too
    // (null: none; MeshPaint.OutsideMask).
    public MeshWeightPaint(MeshFile source, bool[]? hidden = null, bool[]? masked = null)
    {
        Source = source;
        _faces = [.. source.Faces];
        var nf = _faces.Length;
        var nv = source.Vertices.Count;
        _usable = new bool[nf];
        _hidden = new bool[nf];
        _masked = new bool[nf];
        _paintable = new bool[nf];
        _positions = [.. source.Vertices];
        _normals = new Vector3[nv];
        _weights = new MeshWeight[]?[nv];
        for (var v = 0; v < nv; v++) _weights[v] = source.WeightsOf(v);
        _active = new float[nv];

        var corners = new List<int>();
        var triangleFaces = new List<int>();
        var polygon = new List<Vector3>();
        var pairs = new HashSet<long>();
        for (var f = 0; f < nf; f++)
        {
            var v = _faces[f].Vertices;
            _hidden[f] = hidden != null && f < hidden.Length && hidden[f];
            _masked[f] = masked != null && f < masked.Length && masked[f];
            if (!MeshFile.IsFaceUsable(_faces[f], nv)) continue;
            var normal = MeshNormals.Newell(_positions, v);
            if (normal.LengthSquared() < 1e-24f) continue;
            _usable[f] = true;
            for (var k = 0; k < v.Length; k++)
            {
                var a = v[k];
                var b = v[(k + 1) % v.Length];
                if (a == b) continue;
                pairs.Add((long)a * nv + b);
                pairs.Add((long)b * nv + a);
            }
            if (_hidden[f]) continue;
            polygon.Clear();
            foreach (var index in v) polygon.Add(_positions[index]);
            var identity = new int[v.Length];
            for (var k = 0; k < identity.Length; k++) identity[k] = k;
            foreach (var (a, b, c) in MeshImporter.Triangulate(polygon, identity, Vector3.Normalize(normal)))
            {
                corners.Add(v[a]);
                corners.Add(v[b]);
                corners.Add(v[c]);
                triangleFaces.Add(f);
            }
        }
        _triangleCorners = [.. corners];
        _triangleFaces = [.. triangleFaces];

        // Edge neighbours (every usable face's edges: a vertex beside a hidden face still reads
        // its neighbours there).
        _neighbourStart = new int[nv + 1];
        foreach (var pair in pairs) _neighbourStart[(int)(pair / nv) + 1]++;
        for (var v = 0; v < nv; v++) _neighbourStart[v + 1] += _neighbourStart[v];
        _neighbours = new int[pairs.Count];
        var fill = (int[])_neighbourStart.Clone();
        foreach (var pair in pairs) _neighbours[fill[(int)(pair / nv)]++] = (int)(pair % nv);

        SetPositions(_positions);
        FindPaintable();
    }

    // ---- positions (the posed surface) ----

    // Where the brush sees the vertices (as many as Source's): the rest positions, or a pose's.
    // The tree is made again on the next stroke or sample.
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
            var normal = MeshNormals.Newell(_positions, v);     // area-weighted
            foreach (var index in v) _normals[index] += normal;
        }
        for (var i = 0; i < _normals.Length; i++)
            if (_normals[i].LengthSquared() > 1e-24f) _normals[i] = Vector3.Normalize(_normals[i]);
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
        _tree = null;
    }

    public Vector3 Position(int vertex) => _positions[vertex];

    // What else hides the surface from the brush (the body drawn under an item, MeshBodyPreview.
    // RayTree, where the pose puts it): a vertex, or a point of a face, more than slack behind it
    // is not painted through it; one just under it (cloth under skin that pokes through) still
    // is. Set before a stroke begins or a sample; null: nothing.
    public void SetOccluder(MeshRayTree? occluder, float slack)
    {
        _occluder = occluder;
        _occluderSlack = MathF.Max(0f, slack);
    }

    public bool HasOccluder => _occluder != null;

    private bool BehindOccluder(Vector3 start, Vector3 direction, float length) =>
        _occluder != null && length - _occluderSlack > 0f && _occluder.Raycast(start, direction, length - _occluderSlack, out _, out _);

    private MeshRayTree Tree()
    {
        if (_tree != null) return _tree;
        TreeBuilds++;
        return _tree = new MeshRayTree(_positions, _triangleCorners, _triangleFaces);
    }

    // ---- what it paints ----

    public bool IsPaintable(int vertex) => _vertexPaintable[vertex];
    public bool IsFaceMasked(int face) => _masked[face];

    private void FindPaintable()
    {
        _vertexPaintable = new bool[_positions.Length];
        PaintableFaceCount = 0;
        for (var f = 0; f < _faces.Length; f++)
        {
            _paintable[f] = _usable[f] && !_hidden[f] && !_masked[f];
            if (!_paintable[f]) continue;
            PaintableFaceCount++;
            foreach (var v in _faces[f].Vertices) _vertexPaintable[v] = true;
        }
        PaintableVertexCount = 0;
        foreach (var p in _vertexPaintable) if (p) PaintableVertexCount++;
    }

    // ---- the active bone ----

    // A bone of Source by name (false: no such bone). Its weights are what Draw and Smooth change.
    public bool SetBone(string name)
    {
        var bone = Source.FindBone(name);
        if (bone < 0) return false;
        _activeBone = bone;
        _fallback = DeformAncestor(bone);
        for (var v = 0; v < _active.Length; v++) _active[v] = WeightOn(_weights[v], name);
        return true;
    }

    // The bone that takes what a vertex on the active bone alone loses: its nearest deform
    // ancestor (null for a root).
    public string? FallbackBone => _fallback;

    private string? DeformAncestor(int bone)
    {
        var seen = 0;
        var parent = Source.Bones[bone].Parent;
        while (parent != null && seen++ < Source.Bones.Count)
        {
            var index = Source.FindBone(parent);
            if (index < 0) return null;
            if (Source.Bones[index].Deform) return parent;
            parent = Source.Bones[index].Parent;
        }
        return null;
    }

    // The active bone's weight on each vertex (the heat map).
    public ReadOnlySpan<float> ActiveWeights => _active;
    public float Weight(int vertex) => _active[vertex];
    public MeshWeight[]? Weights(int vertex) => _weights[vertex];

    private static float WeightOn(MeshWeight[]? weights, string bone)
    {
        var sum = 0f;
        foreach (var w in weights ?? []) if (w.Bone == bone) sum += w.Weight;
        return sum;
    }

    // ---- the stroke ----

    // False (Refusal says why) without a deform bone to paint.
    public bool BeginStroke(in MeshPaintView view)
    {
        Refusal = null;
        if (_activeBone < 0) { Refusal = "no bone chosen"; return false; }
        if (!Source.Bones[_activeBone].Deform) { Refusal = $"`{Source.Bones[_activeBone].Name}` is not a deform bone (it moves no vertex)"; return false; }
        Tree();
        _inStroke = true;
        _view = view;
        var nv = _positions.Length;
        if (_pixels.Length != nv)
        {
            _pixels = new Vector2[nv];
            _inView = new bool[nv];
            _front = new bool[nv];
            _visible = new sbyte[nv];
            _touched = new bool[nv];
            _vertexWeight = new float[nv];
            _strokeOrigin = new float[nv];
            _strokeAlpha = new float[nv];
            _strokeSeen = new bool[nv];
        }
        Array.Clear(_strokeSeen);
        Array.Fill(_visible, (sbyte)-1);
        Array.Clear(_touched);
        _touchedList.Clear();
        _changed.Clear();
        Held = 0;
        _cover.Begin(_tree!, _positions, _faces, view, _center, _reach, _occluder, _occluderSlack);
        for (var v = 0; v < nv; v++)
        {
            _inView[v] = ViewProjection3D.Project(view.ViewProjection, view.Pixels, _positions[v], out _pixels[v]);
            var toward = view.Perspective ? view.Eye - _positions[v] : view.Toward;
            _front[v] = Vector3.Dot(toward, _normals[v]) > 0f;
        }
        return true;
    }

    // One dab at a point in view pixels; step: the travel since the last dab as a share of the
    // radius (Smooth's rate doesn't depend on the spacing). Returns how many vertices changed
    // (Changed lists them).
    public int Dab(Vector2 at, float radius, float strength, MeshPaintFalloff falloff, MeshWeightBrush brush, float target, float step = MeshPaint.Spacing)
    {
        if (!_inStroke) throw new InvalidOperationException("a dab needs a stroke (BeginStroke)");
        _changed.Clear();
        radius = MathF.Max(1f, radius);
        strength = Math.Clamp(strength, 0f, 1f);
        target = Math.Clamp(target, 0f, 1f);

        // The vertices under the brush that show, and those whose areas it covers where they show.
        _brush.Clear();
        for (var v = 0; v < _positions.Length; v++)
        {
            if (!_vertexPaintable[v] || !_inView[v] || !(_front[v] || IsMarked(v))) continue;
            var d = Vector2.Distance(_pixels[v], at);
            if (d >= radius || !IsVisible(v)) continue;
            Raise(v, MeshPaint.Falloff(d / radius, falloff));
        }
        _cover.Cover(at, radius, falloff, _covered);
        foreach (var (f, k, w) in _covered)
            if (_paintable[f]) Raise(_faces[f].Vertices[k], w);

        _pending.Clear();
        foreach (var v in _brush)
        {
            var w = _vertexWeight[v];
            _vertexWeight[v] = 0f;
            var current = _active[v];
            if (brush == MeshWeightBrush.Draw)
            {
                var alpha = Math.Clamp(strength * w, 0f, 1f);
                if (!_strokeSeen[v])
                {
                    _strokeSeen[v] = true;
                    _strokeOrigin[v] = current;
                    _strokeAlpha[v] = 0f;
                }
                if (alpha <= _strokeAlpha[v]) continue;
                _strokeAlpha[v] = alpha;
                var origin = _strokeOrigin[v];
                _pending.Add((v, origin + (target - origin) * alpha));
                continue;
            }
            var count = _neighbourStart[v + 1] - _neighbourStart[v];
            if (count == 0) continue;
            var sum = 0f;
            for (var j = _neighbourStart[v]; j < _neighbourStart[v + 1]; j++) sum += _active[_neighbours[j]];
            var pull = Math.Clamp((IsMarked(v) ? 1f : MathF.Min(1f, SmoothPerRadius * step)) * strength * w, 0f, 1f);
            _pending.Add((v, current + (sum / count - current) * pull));
        }
        // All at once (Smooth reads the neighbours as they were before this dab).
        var bone = Source.Bones[_activeBone].Name;
        foreach (var (v, value) in _pending)
        {
            var clamped = Math.Clamp(value, 0f, 1f);
            if (MathF.Abs(clamped - _active[v]) <= 1e-7f) continue;
            var next = MeshFile.WithWeight(_weights[v], bone, clamped, round: false);
            var weight = WeightOn(next, bone);
            // Its only bone, lowered: the rest to the bone's deform ancestor.
            if ((next == null || MathF.Abs(weight - _active[v]) <= 1e-7f) && clamped < _active[v] && _fallback != null)
            {
                next = clamped > 0f ? [new MeshWeight(bone, clamped), new MeshWeight(_fallback, 1f - clamped)] : [new MeshWeight(_fallback, 1f)];
                weight = clamped;
            }
            if (next == null || MathF.Abs(weight - _active[v]) <= 1e-7f)
            {
                // Its only bone: it stays on it (taking it off, or part of it, would leave the
                // vertex moving by less than all of it, with nothing to make up the rest).
                if (!_touched[v]) Held++;
                Touch(v);
                continue;
            }
            _weights[v] = next;
            _active[v] = weight;
            Touch(v);
            _changed.Add(v);
        }
        return _changed.Count;
    }

    // A vertex under the dab, at the largest weight it gets.
    private void Raise(int v, float w)
    {
        if (w <= 0f) return;
        if (_vertexWeight[v] <= 0f) _brush.Add(v);
        if (w > _vertexWeight[v]) _vertexWeight[v] = w;
    }

    private void Touch(int v)
    {
        if (_touched[v]) return;
        _touched[v] = true;
        _touchedList.Add(v);
    }

    // Ends the stroke: the touched vertices whose weights the file would now keep differently,
    // as the file keeps them (to 0.001, summing to 1), or null when none. The model keeps those
    // rounded weights (Adopt the new Source once the document has it).
    public Dictionary<int, MeshWeight[]?>? EndStroke()
    {
        if (!_inStroke) return null;
        _inStroke = false;
        Dictionary<int, MeshWeight[]?>? changed = null;
        var bone = _activeBone >= 0 ? Source.Bones[_activeBone].Name : "";
        foreach (var v in _touchedList)
        {
            var working = _weights[v];
            var rounded = working is { Length: > 0 } ? MeshFile.NormaliseWeights(working, bone) : null;
            var original = Source.WeightsOf(v);
            if (SameWeights(original, rounded))
                _weights[v] = original;
            else
            {
                _weights[v] = rounded;
                changed ??= [];
                changed[v] = rounded;
            }
            _active[v] = WeightOn(_weights[v], bone);
        }
        return changed;
    }

    // The document's Source after a commit of this model's (the same vertices and polygons).
    public void Adopt(MeshFile source)
    {
        if (source.Vertices.Count != _positions.Length) throw new ArgumentException("not the same vertices", nameof(source));
        Source = source;
        for (var v = 0; v < _weights.Length; v++) _weights[v] = source.WeightsOf(v);
        if (_activeBone >= 0) SetBone(source.Bones[_activeBone].Name);
    }

    public static bool SameWeights(MeshWeight[]? a, MeshWeight[]? b)
    {
        if ((a?.Length ?? 0) == 0 && (b?.Length ?? 0) == 0) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        foreach (var w in a)
        {
            var found = false;
            foreach (var o in b)
                if (o.Bone == w.Bone && o.Weight == w.Weight) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    // ---- visibility and sampling ----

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
        return !Tree().Raycast(start, direction, length - _eps, out _, out _) && !BehindOccluder(start, direction, length - _eps);
    }

    // Whether the brush could paint vertex v in this view (tests, the verb's info).
    public bool CanReach(int v, in MeshPaintView view)
    {
        if (!_vertexPaintable[v] || !ViewProjection3D.Project(view.ViewProjection, view.Pixels, _positions[v], out _)) return false;
        var toward = view.Perspective ? view.Eye - _positions[v] : view.Toward;
        return Vector3.Dot(toward, _normals[v]) > 0f && IsUnoccluded(_positions[v], view);
    }

    // The vertex nearest the surface point under a view pixel (faces that aren't hidden): the
    // active bone's weight there and its strongest bone.
    public MeshWeightSample? Sample(Vector2 at, in MeshPaintView view)
    {
        if (!Matrix4x4.Invert(view.ViewProjection, out var inverse) ||
            !MeshBrushCover.Ray(view, inverse, at, _center, _reach, out var origin, out var direction)) return null;
        if (!Tree().Raycast(origin, direction, float.MaxValue, out var t, out var face)) return null;
        if (BehindOccluder(origin, direction, t)) return null;
        var hit = origin + direction * t;
        var v = _faces[face].Vertices;
        var best = v[0];
        foreach (var index in v)
            if (Vector3.DistanceSquared(_positions[index], hit) < Vector3.DistanceSquared(_positions[best], hit)) best = index;
        string? strongest = null;
        var strongestWeight = 0f;
        foreach (var w in _weights[best] ?? [])
            if (w.Weight > strongestWeight) (strongest, strongestWeight) = (w.Bone, w.Weight);
        return new MeshWeightSample(best, face, _active[best], strongest, strongestWeight);
    }

    // ---- marked vertices (weight paint's stretch overlay) ----

    // The vertices the stretch overlay colours (null: none; MeshEditor.Stretch.cs): the
    // brushes take them under the brush even facing away (still only where nothing hides them: a
    // collapse folds skin over and shows its back), and Smooth pulls them all the way to their
    // neighbours' mean at strength 1 (times the falloff), not by the travel's share.
    private bool[]? _marked;

    public void SetMarked(bool[]? vertices) => _marked = vertices != null && vertices.Length == _positions.Length ? vertices : null;

    private bool IsMarked(int v) => _marked != null && _marked[v];
}
