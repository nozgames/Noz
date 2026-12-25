//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's shaded surface, made from the document's Source (not the exported mesh), so
//  what the view shades is what is being edited: unsaved changes, undo and redo, a transform's
//  live preview. The shading is the importer's (MeshImporter; the normals are the same
//  code, MeshNormals): the palette's UVs, flat faces with their face normal, smooth corners with
//  Blender's corner normal (the angle-weighted face normals of the fan reachable through smooth,
//  non-sharp, two-face edges), n-gons triangulated the importer's way, one primitive per face
//  group, the palette as the texture.
//
//  A mesh with `island_normals` turns them towards its islands' normals (MeshNormals.Islands: found at
//  the build, their normals again with every pose). In a project with `island_weights` a plane's normal at rest is
//  turned by the plane's weights in place of that, as the game does it (IslandWeights; SetPositions with the pose's joints).
//
//  Unlike the export it keeps one vertex per corner (no welding), and every corner knows its
//  vertex and its fan: a transform's preview (SetPositions) writes positions and normals in place
//  and triangulates again the n-gons it moved, then updates the GPU buffers (same counts), so a
//  drag doesn't rebuild anything. A paint stroke's preview (SetCornerTone) writes the UVs of the
//  corners it changed and uploads only those vertices (runs of nearby ones, one call each); a
//  committed stroke's Source (the same polygons, new colours) is taken over without a rebuild
//  (Adopt). Every corner also carries its tone (the position along its gradient, 0..1) as the
//  second UV's x, which the material ignores and UV paint's tone view shows (View3D.DrawTones):
//  both views read the same vertices, so a stroke's preview shows in either. Weight paint's heat map (SetHeat / SetVertexHeat) puts a bone's weight on each
//  vertex in the corners' colour (x; the weight3d shader shows it on Blender's ramp), a dab's
//  vertices uploaded as a range as the tones are; ClearHeat puts the colour back to white (the
//  material shader multiplies by it). Hidden faces (MeshSelection.Hide) leave the index buffer
//  (but with showHidden, the editor's View mode: the model as it is); a change to what is hidden,
//  the Source or the palette rebuilds it (Prepare). Faces left out (SetOmitted: ranges of Source's
//  faces, a kit drawn as the context of its item leaving out that item and maybe its body) leave
//  the index buffer the same way, and from the smooth normals (a kit's body faces under shown
//  items: the body around them shades as the import's, which hasn't them); a change to them
//  rebuilds it.
//  The paint modes' selection mask (SetMasked: the faces outside it, per Source face) marks
//  their corners, every vertex of the surface composed again and uploaded once a change, no
//  rebuild: the second UV's y is 1 (the weight3d shader's tone view and heat map draw those
//  faces dark and striped) and, without a heat map, the colour's rgb is MaskShade (the material
//  multiplies by it: the colours darkened). A corner belongs to one face (no welding), so a
//  face outside the mask and its selected neighbour never blend. No mask: rgb 1 and y 0, the
//  surface exactly as without one. The colour's alpha is 1, as the import writes it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshEditSurface : IDisposable
{
    // upload false (tests): everything but the GPU mesh, so the vertices can be read.
    public MeshEditSurface(bool upload = true) => _upload = upload;

    private readonly bool _upload;
    private bool _built;
    private Mesh? _mesh;
    private MeshFile? _source;
    // What the build left out: the selection's hidden revision, or ShowsAll (nothing).
    private int _hiddenRevision = -1;
    private const int ShowsAll = int.MinValue;
    private int _paletteRevision = -1;
    private MeshPalette? _palette;
    // Faces left out (SetOmitted): pairs first, count in Source's face order; what the build left out.
    private int[] _omit = [];
    private int[] _omitBuilt = [];
    private bool[] _omitted = [];

    // Faces in Source order (every group's), with what the build kept of them.
    private MeshFace[] _faces = [];
    private bool[] _smooth = [];
    private bool[] _usable = [];
    private int[][] _faceVertices = [];
    private Vector3[] _faceNormals = [];
    private int[] _faceFirstCorner = [];        // -1: not drawn (unusable or hidden)
    private int[] _faceFirstIndex = [];

    // Per corner (drawn faces only): its vertex, and for a smooth one its fan (_cornerFan, -1
    // for a flat face's; MeshNormals.Fans: the faces and their corner at the vertex,
    // _fanFaces/_fanCorners[_fanStart[fan] .. _fanStart[fan + 1]]), each fan's sum in _fanSums.
    private int[] _cornerVertex = [];
    private int[] _cornerFan = [];
    private int[] _fanStart = [];
    private int[] _fanFaces = [];
    private int[] _fanCorners = [];
    private Vector3[] _fanSums = [];
    private MeshIslandSet? _islands;            // the source's `island_normals` (null: off)
    private IslandShares? _shares;              // its planes that turn as one (null: the project doesn't ask, or none)
    private Vector3[] _restNormals = [];        // with _shares: each corner's at rest
    private Rig? _poseRig;                      // the pose last given (null: positions alone), and its skin matrices
    private Matrix4x4[] _poseSkin = [];

    private MeshVertex3D[] _vertices = [];
    // The corners' parts (MeshVertex3D is read-only: _vertices is made again from them).
    private Vector3[] _cornerPositions = [];
    private Vector3[] _cornerNormals = [];
    private Vector2[] _cornerUvs = [];
    // Each corner's tone (its position along its gradient, 0..1): the second UV's x, which UV
    // paint's tone view shows (View3D.DrawTones); the material ignores it.
    private float[] _cornerTones = [];
    private uint[] _indices = [];
    private (int, int, int)[] _triangleScratch = [];
    private Vector2[] _pointScratch = [];
    private int[] _remainingScratch = [];
    // Each face's first corner among every face's (drawn or not), and the corners' weights.
    private int[] _faceStart = [];
    private Vector3[] _cornerWeights = [];
    // Weight paint's heat map: a weight per Source vertex (null: off), and each vertex's corners
    // (_vertexCorners[_vertexCornerStart[v] .. _vertexCornerStart[v + 1]], made on first use).
    private float[]? _heat;
    private bool _recompose;
    private int[] _vertexCornerStart = [];
    private int[] _vertexCorners = [];
    private int _vertexCornersBuild = -1;
    // Each drawn corner's export corner (the import's order: every face of every group).
    private int[] _cornerExport = [];
    private int _exportCorners;
    // Each drawn corner's Source face, and the faces outside the paint mask (null: no mask).
    private int[] _cornerFace = [];
    private bool[]? _masked;

    // The colour a face outside the paint mask is multiplied by in Material Preview.
    public const float MaskShade = 0.3f;

    public Mesh? Mesh => _mesh;
    public MeshFile? Source => _source;
    // The mesh it makes takes the palette's shine (Mesh.Shines): its document's, as the export's.
    public bool Shines { get; set; }
    public int TriangleCount => _indices.Length / 3;
    public int Rebuilds { get; private set; }
    public int Updates { get; private set; }

    // Ranges of Source's faces (first, count pairs; empty: none) left out of the next builds.
    // A change rebuilds the surface at the next Prepare.
    public void SetOmitted(ReadOnlySpan<int> ranges)
    {
        if (ranges.SequenceEqual(_omit)) return;
        _omit = ranges.ToArray();
    }

    public bool Omits => _omitBuilt.Length > 0;

    // Built with faces left out (a kit's hidden parts, hidden faces): an empty surface is then what is meant,
    // nothing to draw, not a surface still to come.
    public bool LeavesOut => _built && (_omitBuilt.Length > 0 || _hiddenRevision != ShowsAll);

    private bool IsOmitted(int face) => (uint)face < (uint)_omitted.Length && _omitted[face];

    // The built ranges as a flag a face.
    private void MarkOmitted(int faceCount)
    {
        if (_omitBuilt.Length == 0)
        {
            _omitted = [];
            return;
        }
        _omitted = new bool[faceCount];
        for (var i = 0; i + 1 < _omitBuilt.Length; i += 2)
            for (int f = Math.Max(0, _omitBuilt[i]), end = Math.Min(faceCount, _omitBuilt[i] + _omitBuilt[i + 1]); f < end; f++)
                _omitted[f] = true;
    }

    // The surface of source without the selection's hidden faces (showHidden: with them);
    // paletteRevision: a change (the palette exported again) rebuilds it.
    // A pending preview (SetPositions) is written here, in the frame's update, as the GPU
    // buffers are.
    public Mesh? Prepare(MeshFile source, MeshSelection selection, int paletteRevision, string name, bool showHidden = false)
    {
        // Nothing hidden draws the same either way: no rebuild between the two.
        var hidden = showHidden || selection.HiddenFaceCount == 0 ? ShowsAll : selection.HiddenRevision;
        if (!_built || !ReferenceEquals(_source, source) || _hiddenRevision != hidden || _paletteRevision != paletteRevision ||
            !_omit.AsSpan().SequenceEqual(_omitBuilt))
        {
            Build(source, hidden == ShowsAll ? null : selection, name);
            _paletteRevision = paletteRevision;
            // Made from the source as it is now: a preview of the one before is stale.
            _hasPending = false;
        }
        if (_hasPending && _pending.Length == source.Vertices.Count) ApplyPositions(_pending);
        _hasPending = false;
        if (_recompose && _built)
        {
            _recompose = false;
            ClearDirty();
            LastRangeVertices = LastRuns = 0;
            UploadRun(0, _vertices.Length - 1);
        }
        ApplyUvs();
        if (_mesh != null) _mesh.Shines = Shines;
        return _mesh;
    }

    private Vector3[] _pending = [];
    private bool _hasPending;

    // A transform's preview: every vertex where it shows it (as many as Source's), shown from
    // the next Prepare.
    // rig, world: the pose that put them there, joint by joint, where one did.
    public void SetPositions(ReadOnlySpan<Vector3> positions, Rig? rig = null, ReadOnlySpan<Matrix4x4> world = default)
    {
        _poseRig = rig != null && world.Length == rig.JointCount ? rig : null;
        if (_poseRig != null)
        {
            if (_poseSkin.Length != world.Length) _poseSkin = new Matrix4x4[world.Length];
            for (var j = 0; j < world.Length; j++) _poseSkin[j] = rig!.InverseBind[j] * world[j];
        }
        if (_pending.Length != positions.Length) _pending = new Vector3[positions.Length];
        positions.CopyTo(_pending);
        _hasPending = true;
    }

    // A paint stroke's preview: face f's corner k at this tone on the face's gradient, or on
    // another (a Face stroke's; Source is unchanged until the stroke ends), shown from the next
    // Prepare. Faces not drawn (hidden, unusable) are skipped.
    public void SetCornerTone(int face, int corner, float tone, string? gradient = null)
    {
        if ((uint)face >= (uint)_faceFirstCorner.Length) return;
        var first = _faceFirstCorner[face];
        if (first < 0 || (uint)corner >= (uint)_faces[face].Vertices.Length) return;
        var c = first + corner;
        _cornerUvs[c] = CornerUv(_palette, gradient ?? _faces[face].Gradient, tone);
        _cornerTones[c] = tone;
        MarkDirty(c);
    }

    // Corners whose vertices changed since the last upload (tones, heat), uploaded as runs.
    private readonly List<int> _dirty = [];
    private bool[] _dirtyFlag = [];
    // Dirty corners this close together go up as one run (a few vertices over beats a call).
    private const int RunGap = 64;

    private void MarkDirty(int c)
    {
        if (_dirtyFlag.Length != _vertices.Length) _dirtyFlag = new bool[_vertices.Length];
        if ((uint)c >= (uint)_dirtyFlag.Length || _dirtyFlag[c]) return;
        _dirtyFlag[c] = true;
        _dirty.Add(c);
    }

    private void ClearDirty()
    {
        foreach (var c in _dirty) if ((uint)c < (uint)_dirtyFlag.Length) _dirtyFlag[c] = false;
        _dirty.Clear();
    }

    // ---- the paint mask ----

    // The faces outside the paint modes' selection mask (per Source face; null: no mask), shown
    // from the next Prepare: drawn dark (see the top). A change composes every vertex again.
    public void SetMasked(bool[]? outside)
    {
        if (outside == null ? _masked == null : _masked != null && outside.AsSpan().SequenceEqual(_masked)) return;
        _masked = outside == null ? null : (bool[])outside.Clone();
        _recompose = true;
        MaskChanges++;
    }

    public bool ShowsMask => _masked != null;
    public int MaskChanges { get; private set; }

    // Whether a drawn corner is on a face outside the mask (as uploaded).
    public bool CornerMasked(int corner) => _vertices[corner].TexCoord1.Y > 0.5f;

    private bool IsMasked(int c)
    {
        if (_masked == null || (uint)c >= (uint)_cornerFace.Length) return false;
        var f = _cornerFace[c];
        return (uint)f < (uint)_masked.Length && _masked[f];
    }

    // ---- heat map (weight paint) ----

    public bool ShowsHeat => _heat != null;

    // Every vertex's weight (as many as Source's vertices), shown from the next Prepare.
    public void SetHeat(ReadOnlySpan<float> weights)
    {
        if (_heat == null || _heat.Length != weights.Length) _heat = new float[weights.Length];
        weights.CopyTo(_heat);
        _recompose = true;
    }

    // One vertex's weight (a dab's): its corners uploaded as part of the next Prepare's range.
    public void SetVertexHeat(int vertex, float weight)
    {
        if (_heat == null || (uint)vertex >= (uint)_heat.Length) return;
        _heat[vertex] = weight;
        BuildVertexCorners();
        if (vertex + 1 >= _vertexCornerStart.Length) return;
        for (var i = _vertexCornerStart[vertex]; i < _vertexCornerStart[vertex + 1]; i++)
        {
            MarkDirty(_vertexCorners[i]);
        }
    }

    // Back to the plain surface (white colour), from the next Prepare.
    public void ClearHeat()
    {
        if (_heat == null) return;
        _heat = null;
        _recompose = true;
    }

    public float Heat(int corner) => _vertices[corner].Color0.X;

    private void BuildVertexCorners()
    {
        if (_vertexCornersBuild == Rebuilds) return;
        _vertexCornersBuild = Rebuilds;
        var count = _source?.Vertices.Count ?? 0;
        _vertexCornerStart = new int[count + 1];
        foreach (var v in _cornerVertex) _vertexCornerStart[v + 1]++;
        for (var v = 0; v < count; v++) _vertexCornerStart[v + 1] += _vertexCornerStart[v];
        _vertexCorners = new int[_cornerVertex.Length];
        var fill = (int[])_vertexCornerStart.Clone();
        for (var c = 0; c < _cornerVertex.Length; c++) _vertexCorners[fill[_cornerVertex[c]]++] = c;
    }

    private Vector4 CornerColor(int c)
    {
        if (_heat == null)
        {
            var shade = IsMasked(c) ? MaskShade : 1f;
            return new Vector4(shade, shade, shade, 1f);
        }
        var v = _cornerVertex[c];
        return new Vector4((uint)v < (uint)_heat.Length ? _heat[v] : 0f, 0f, 0f, 1f);
    }

    // A drawn corner's export corner (tests: the import's corner normals against the surface's).
    public int ExportCorner(int corner) => _cornerExport[corner];
    public int ExportCornerCount => _exportCorners;

    // The Source a paint commit made from the one shown (the same polygons: each face's vertex
    // array shared, new colours): shown from now on without a rebuild. The UVs already are the
    // committed tones (SetCornerTone). False (it will rebuild) when it isn't such a Source.
    public bool Adopt(MeshFile source)
    {
        if (_source == null || ReferenceEquals(_source, source)) return _source != null;
        var faces = new MeshFace[_faces.Length];
        var at = 0;
        foreach (var face in source.Faces)
        {
            if (at >= faces.Length || !ReferenceEquals(face.Vertices, _faces[at].Vertices)) return false;
            faces[at++] = face;
        }
        if (at != faces.Length || !ReferenceEquals(source.Vertices, _source.Vertices)) return false;
        _faces = faces;
        _source = source;
        return true;
    }

    private static Vector2 CornerUv(MeshPalette? palette, string gradient, float tone) =>
        palette == null ? Vector2.Zero
        : gradient.Length > 0 && palette.TryGetUv(gradient, tone, out var found) ? found
        : palette.SlotUv(0, tone);

    // The dirty corners' vertices made again and uploaded, nearby ones as one run.
    private void ApplyUvs()
    {
        if (_dirty.Count == 0) return;
        if (!_built)
        {
            ClearDirty();
            return;
        }
        _dirty.Sort();
        LastRangeVertices = 0;
        LastRuns = 0;
        var first = _dirty[0];
        var last = first;
        for (var i = 1; i <= _dirty.Count; i++)
        {
            if (i < _dirty.Count && _dirty[i] - last <= RunGap)
            {
                last = _dirty[i];
                continue;
            }
            UploadRun(first, Math.Min(last, _vertices.Length - 1));
            if (i < _dirty.Count) first = last = _dirty[i];
        }
        ClearDirty();
        UvUpdates++;
    }

    private void UploadRun(int first, int last)
    {
        if (!_built || last < first) return;
        for (var c = first; c <= last; c++) _vertices[c] = Vertex(c);
        if (_mesh != null)
            Graphics.UpdateMeshVertices<MeshVertex3D>(_mesh.RenderMesh, first, _vertices.AsSpan(first, last - first + 1));
        LastRangeVertices += last - first + 1;
        LastRuns++;
    }

    // Ranged uploads (tones, heat): frames that uploaded some, and the last one's vertices and runs.
    public int UvUpdates { get; private set; }
    public int LastRangeVertices { get; private set; }
    public int LastRuns { get; private set; }

    // Back to Source's positions (a cancelled transform).
    public void ResetPositions()
    {
        if (_source == null) return;
        SetPositions(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_source.Vertices));
    }

    // selection: whose hidden faces are left out (null: none).
    private void Build(MeshFile source, MeshSelection? selection, string name)
    {
        Release();
        _built = true;
        _source = source;
        _hiddenRevision = selection?.HiddenRevision ?? ShowsAll;
        _omitBuilt = _omit;
        // A heat map for other vertices is dropped (the editor sets it again).
        if (_heat != null && _heat.Length != source.Vertices.Count) _heat = new float[source.Vertices.Count];
        _recompose = false;
        Rebuilds++;
        var positions = source.Vertices;
        var diagnostics = new List<MeshDiagnostic>();
        var palette = MeshDocument.ResolvePalette(source.Palette, source.File, diagnostics);
        _palette = palette;
        ClearDirty();

        var faces = new List<MeshFace>();
        // A part never drawn (collision, shot) is not in the surface: the export leaves it out
        // (MeshImporter), the collision view draws it (MeshEditor.Parts.cs).
        var drawn = new List<bool>();
        foreach (var group in source.Groups)
            foreach (var face in group.Faces)
            {
                faces.Add(face);
                drawn.Add(group.Drawn);
            }
        _faces = [.. faces];
        _smooth = new bool[_faces.Length];
        // The smooth angle's limits (sharp by angle at rest, as the import: a pose or a drag
        // moves the normals within the fans found here; the next build finds them again).
        var minDot = new float[_faces.Length];
        source.FaceShading(_smooth, minDot);
        MarkOmitted(_faces.Length);
        var exportStart = new int[_faces.Length + 1];
        for (var f = 0; f < _faces.Length; f++) exportStart[f + 1] = exportStart[f] + _faces[f].Vertices.Length;
        _exportCorners = exportStart[^1];
        var cornerExport = new List<int>();
        _usable = new bool[_faces.Length];
        _faceNormals = new Vector3[_faces.Length];

        // Usable faces (as the importer: a drawable polygon with an area), and their smooth fans
        // (MeshNormals.Fans: the importer's own code).
        _faceStart = [];
        _faceVertices = new int[_faces.Length][];
        for (var f = 0; f < _faces.Length; f++)
        {
            var v = _faces[f].Vertices;
            _faceVertices[f] = v;
            if (!drawn[f] || IsOmitted(f) || !MeshFile.IsFaceUsable(_faces[f], positions.Count)) continue;
            var normal = MeshNormals.Newell(positions, v);
            if (normal.LengthSquared() < 1e-20f) continue;
            _usable[f] = true;
            _faceNormals[f] = Vector3.Normalize(normal);
        }
        var fans = MeshNormals.Fans(positions.Count, _faceVertices, _smooth, MeshNormals.SharpSet(source.SharpEdges), _usable, exportStart, _faceNormals, minDot);
        _islands = MeshNormals.Islands(_faceVertices, _smooth, _usable, source.SharpEdges, _faceNormals, minDot, source.FaceIslands());
        _shares = IslandWeights.For(source) ? IslandWeights.Shares(_islands, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions), _faceVertices) : null;
        _poseRig = null;

        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        var primitives = new List<MeshPrimitive>();
        var cornerVertex = new List<int>();
        var cornerFace = new List<int>();
        var cornerFan = new List<int>();
        _faceFirstCorner = new int[_faces.Length];
        _faceFirstIndex = new int[_faces.Length];
        Array.Fill(_faceFirstCorner, -1);
        Array.Fill(_faceFirstIndex, -1);
        var corners = new List<Vector3>();
        var polygon = Array.Empty<int>();
        var f0 = 0;
        foreach (var group in source.Groups)
        {
            var vertexStart = vertices.Count;
            var indexStart = indices.Count;
            for (var g = 0; g < group.Faces.Count; g++)
            {
                var f = f0 + g;
                if (!_usable[f] || (selection != null && selection.IsFaceHidden(f)) || IsOmitted(f)) continue;
                var face = _faces[f];
                var v = face.Vertices;
                var first = vertices.Count;
                _faceFirstCorner[f] = first;
                for (var k = 0; k < v.Length; k++)
                {
                    cornerFan.Add(fans.CornerFan[exportStart[f] + k]);
                    cornerVertex.Add(v[k]);
                    cornerFace.Add(f);
                    cornerExport.Add(exportStart[f] + k);
                    var uv = CornerUv(palette, face.Gradient, face.CornerTone(k));
                    vertices.Add(new MeshVertex3D(positions[v[k]], _faceNormals[f], new Vector4(1, 0, 0, 1), uv, Vector4.One, new Vector2(face.CornerTone(k), 0f)));
                }
                _faceFirstIndex[f] = indices.Count;
                corners.Clear();
                foreach (var index in v) corners.Add(positions[index]);
                if (polygon.Length != v.Length) polygon = Identity(v.Length);
                foreach (var (a, b, c) in MeshImporter.Triangulate(corners, polygon, _faceNormals[f]))
                {
                    indices.Add((uint)(first + a));
                    indices.Add((uint)(first + b));
                    indices.Add((uint)(first + c));
                }
            }
            f0 += group.Faces.Count;
            if (indices.Count == indexStart) continue;
            primitives.Add(new MeshPrimitive(group.Part ?? name, source.Palette, vertexStart, vertices.Count - vertexStart, indexStart, indices.Count - indexStart));
        }
        _cornerVertex = [.. cornerVertex];
        _cornerFace = [.. cornerFace];
        _cornerExport = [.. cornerExport];
        _cornerFan = [.. cornerFan];
        _fanStart = fans.FanStart;
        _fanFaces = fans.FanFaces;
        _fanCorners = fans.FanCorners;
        _fanSums = new Vector3[fans.FanCount];
        _vertices = [.. vertices];
        _cornerPositions = new Vector3[_vertices.Length];
        _cornerNormals = new Vector3[_vertices.Length];
        _cornerUvs = new Vector2[_vertices.Length];
        _cornerTones = new float[_vertices.Length];
        for (var c = 0; c < _vertices.Length; c++)
        {
            _cornerPositions[c] = _vertices[c].Position;
            _cornerUvs[c] = _vertices[c].TexCoord0;
            _cornerTones[c] = _vertices[c].TexCoord1.X;
        }
        _indices = [.. indices];
        WriteNormals(positions);
        _restNormals = _shares != null ? [.. _cornerNormals] : [];
        ComposeVertices();
        if (_vertices.Length == 0 || _indices.Length == 0 || !_upload) return;
        _mesh = Mesh.Create($"{name}_edit", _vertices, _indices, [.. primitives], palette?.Name ?? source.Palette);
    }

    private static int[] Identity(int count)
    {
        var result = new int[count];
        for (var i = 0; i < count; i++) result[i] = i;
        return result;
    }

    // Positions and normals in place, moved n-gons triangulated again, the GPU buffers updated.
    private void ApplyPositions(ReadOnlySpan<Vector3> positions)
    {
        if (!_built || _source == null || positions.Length != _source.Vertices.Count) return;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var f = 0; f < _faces.Length; f++)
        {
            if (!_usable[f]) continue;
            var normal = MeshNormals.Newell(positions, _faces[f].Vertices);
            // A face folded flat keeps its last normal (nothing shades it anyway).
            if (normal.LengthSquared() > 1e-20f) _faceNormals[f] = Vector3.Normalize(normal);
        }
        for (var f = 0; f < _faces.Length; f++)
        {
            var first = _faceFirstCorner[f];
            if (first < 0) continue;
            var v = _faces[f].Vertices;
            var moved = false;
            for (var k = 0; k < v.Length; k++)
            {
                if (_cornerPositions[first + k] != positions[v[k]]) moved = true;
                _cornerPositions[first + k] = positions[v[k]];
            }
            if (!moved || v.Length <= 3) continue;
            if (_triangleScratch.Length < v.Length)
            {
                _triangleScratch = new (int, int, int)[v.Length];
                _pointScratch = new Vector2[v.Length];
                _remainingScratch = new int[v.Length];
            }
            var i = _faceFirstIndex[f];
            var made = MeshImporter.Triangulate(positions, v, _faceNormals[f], _triangleScratch, _pointScratch, _remainingScratch);
            for (var t = 0; t < made && t < v.Length - 2; t++)
            {
                var (a, b, c) = _triangleScratch[t];
                _indices[i++] = (uint)(first + a);
                _indices[i++] = (uint)(first + b);
                _indices[i++] = (uint)(first + c);
            }
        }
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        WriteNormals(positions);
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        ComposeVertices();
        if (_mesh != null) Graphics.UpdateMesh<MeshVertex3D>(_mesh.RenderMesh, _vertices, _indices);
        var t3 = System.Diagnostics.Stopwatch.GetTimestamp();
        LastApplyMs = (Ms(t0, t1), Ms(t1, t2), Ms(t2, t3));
        Updates++;
    }

    private static double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    // The last preview's cost: positions, face normals and n-gons again; corner normals; the
    // vertices made and uploaded (milliseconds).
    public (double Faces, double Normals, double Upload) LastApplyMs { get; private set; }

    private void WriteNormals(ReadOnlySpan<Vector3> positions)
    {
        // Every usable face's corners' weights once (a corner is in the fans of its neighbours).
        if (_faceStart.Length != _faces.Length + 1)
        {
            _faceStart = new int[_faces.Length + 1];
            for (var f = 0; f < _faces.Length; f++) _faceStart[f + 1] = _faceStart[f] + _faces[f].Vertices.Length;
            _cornerWeights = new Vector3[_faceStart[^1]];
        }
        for (var f = 0; f < _faces.Length; f++)
        {
            if (!_usable[f] || !_smooth[f]) continue;
            var v = _faceVertices[f];
            var start = _faceStart[f];
            for (var k = 0; k < v.Length; k++)
                _cornerWeights[start + k] = MeshNormals.CornerWeight(positions, v, _faceNormals[f], k);
        }
        // Each fan's sum once (MeshNormals.FanNormal's, in the same order: the same bits).
        for (var i = 0; i < _fanSums.Length; i++)
        {
            var sum = Vector3.Zero;
            for (var m = _fanStart[i]; m < _fanStart[i + 1]; m++)
                sum += _cornerWeights[_faceStart[_fanFaces[m]] + _fanCorners[m]];
            _fanSums[i] = sum;
        }
        for (var f = 0; f < _faces.Length; f++)
        {
            var first = _faceFirstCorner[f];
            if (first < 0) continue;
            var v = _faces[f].Vertices;
            for (var k = 0; k < v.Length; k++)
            {
                var corner = first + k;
                if (!_smooth[f])
                {
                    _cornerNormals[corner] = _faceNormals[f];
                    continue;
                }
                var fan = _cornerFan[corner];
                var sum = _fanSums[fan];
                // A fan of one face: the face's normal exactly (MeshNormals.FanNormal).
                _cornerNormals[corner] = _fanStart[fan + 1] - _fanStart[fan] == 1 ? _faceNormals[f]
                    : sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : _faceNormals[f];
            }
        }
        if (_islands is not { } islands) return;
        var normals = MeshNormals.IslandNormals(islands, positions, _faceVertices);
        for (var f = 0; f < _faces.Length; f++)
        {
            var first = _faceFirstCorner[f];
            if (first < 0) continue;
            for (var k = 0; k < _faceVertices[f].Length; k++)
                _cornerNormals[first + k] = MeshIslands.Blend(_cornerNormals[first + k], normals[islands.Face[f]], islands.Strength[f]);
        }
        // From the rig as it is now: a weight stroke changes it in place.
        if (_shares is not { } shares || _poseRig is not { } rig || rig.VertexWeights.Length != positions.Length) return;
        var sets = IslandWeights.Sets(shares, _cornerFace, _cornerVertex, rig.VertexJoints, rig.VertexWeights);
        for (var c = 0; c < sets.Length; c++)
            if (sets[c].Weights != 0 && SkinnedMesh.SkinNormal(_restNormals[c], sets[c].Joints, sets[c].Weights, _poseSkin) is var normal && normal.LengthSquared() > 1e-12f)
                _cornerNormals[c] = Vector3.Normalize(normal);
    }

    private void ComposeVertices()
    {
        for (var c = 0; c < _vertices.Length; c++) _vertices[c] = Vertex(c);
    }

    private MeshVertex3D Vertex(int c) =>
        new(_cornerPositions[c], _cornerNormals[c], new Vector4(1, 0, 0, 1), _cornerUvs[c], CornerColor(c), new Vector2(_cornerTones[c], IsMasked(c) ? 1f : 0f));

    private void WriteNormals(List<Vector3> positions) => WriteNormals(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(positions));

    // The vertex positions as the surface last showed them (tests).
    public Vector3 CornerPosition(int corner) => _vertices[corner].Position;
    public Vector3 CornerNormal(int corner) => _vertices[corner].Normal;
    public Vector2 CornerUv(int corner) => _vertices[corner].TexCoord0;
    public float CornerTone(int corner) => _vertices[corner].TexCoord1.X;
    public Vector4 CornerColour(int corner) => _vertices[corner].Color0;
    public Vector2 CornerUv1(int corner) => _vertices[corner].TexCoord1;
    public int CornerCount => _vertices.Length;
    public int FaceFirstCorner(int face) => _faceFirstCorner[face];
    public int CornerVertex(int corner) => _cornerVertex[corner];

    // The nearest face drawn that a ray meets, posed and hidden as last shown (-1: none).
    public int Pick(Vector3 origin, Vector3 direction, ref float distance)
    {
        var face = -1;
        for (var i = 0; i + 2 < _indices.Length; i += 3)
        {
            var (a, b, c) = (_indices[i], _indices[i + 1], _indices[i + 2]);
            if (MeshKitPart.RayTriangle(origin, direction, _cornerPositions[a], _cornerPositions[b], _cornerPositions[c]) is not { } d || d >= distance) continue;
            distance = d;
            face = _cornerFace[a];
        }
        return face;
    }

    private void Release()
    {
        if (_mesh != null) MeshPreviewRenderer.Retire(_mesh);
        _mesh = null;
        _source = null;
        _built = false;
    }

    public void Dispose() => Release();
}
