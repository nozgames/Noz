//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The edit-mode overlay of MeshEditor, like Blender's: every edge of the polygon mesh as
//  a line (sharp edges in their own colour), every vertex as a dot (in vertex select mode), the
//  selected faces tinted and, in face select mode, a dot at each face's centre; at a constant
//  size in pixels, drawn in the view's 3D pass (View3D.DrawLines / DrawPoints / DrawFaces:
//  LineMesh3D, PointMesh3D, FaceMesh3D): depth-tested against the shaded mesh and pulled a few
//  pixels toward the eye, so what is on the surface shows and what is behind it is hidden. With
//  X-ray (View3D.XRay, Blender's edit mode: in any shading, alpha aside) the edges, vertices and
//  face dots also show where the surface hides them, at View3D.BackwireOpacity (Blender's
//  backwire_opacity), and face dots show in face mode; the selected faces' tints show through
//  only while the surface is see-through (XRayActive). In Wireframe the edges are the wireframe.
//  UV and weight paint show no selection at all (Prepare's bare: no tint, every edge, vertex and
//  face dot unselected; the editor draws only Wireframe's edges then, DrawEdges, or outside
//  Wireframe their wire over the surface, DrawWireOver: the edges alone in PaintWireColor,
//  depth-tested, nothing hidden by the surface shown).
//
//  Colours and sizes are Blender's default theme (userdef_default_theme.c, space_view3d) as its
//  edit-mesh overlay uses them (overlay_edit_mesh.bsl.hh, overlay_instance.cc): edges black
//  (wire_edit), selected ones orange (edge_select) or, in edge select mode, yellow
//  (edge_mode_select); in vertex select mode (alone or with others) an unselected edge fades
//  along its length from each end's colour, a selected vertex's end orange (edge_select, or
//  edge_mode_select with edge select mode on too) and an unselected one's black, and a selected
//  edge is that orange end to end (Blender's edge_vertex_color, smooth between the ends, flat
//  when the edge is selected; no white active edge there); in edge or face select mode an edge
//  is one colour; sharp edges a cyan band either side of the edge's own colour (sharp, an
//  edge's "outer" colour); vertices black, selected orange (vertex_select); face dots black,
//  selected face_select's orange, opaque; the active vertex, edge or face dot white
//  (editmesh_active, opaque); selected faces a translucent orange (face_select; in face select
//  mode face_mode_select, a yellower orange, and the active face halfway from it to white at the
//  same alpha: Blender's face_color), at 60 % in Wireframe. Sizes in pixels times
//  View3D.PixelSize (Blender's U.pixelsize).
//  Every edge, vertex and face dot is one GPU instance whose index is its index in the
//  topology (MeshTopology), built once per source revision; a change of selection rewrites the
//  instances' colours, not the buffers.
//
//  The same instances are the selection pass's (DrawSelect, View3D.BeginSelect: the select_*
//  shaders on SelectBuffer3D): faces first (their depth, and their ids in face mode), then the
//  edges and the vertices with their ids, at the sizes and depth offset they are drawn with, so
//  a click picks what it sees.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed class MeshEditOverlay : IDisposable
{
    // Blender's theme sizes: edge_width 1 (a line half a pixel each side of the edge, its
    // feather beyond), vertex_size 3 (drawn as a dot of 2 x 3 x sqrt(2) / 2 = 4.24 px: "at least
    // the same size of the old square"), facedot_size 3; a flagged (sharp) edge widens by
    // max(edge, 1) px each side for its band: 3 px. Times View3D.PixelSize.
    public const float EdgePixels = 1f;
    public static readonly float VertexPixels = 3f * MathF.Sqrt(2f);
    public const float FaceDotPixels = 3f;
    public const float SharpBandPixels = 3f;
    // Face tints lie on their surface: a pixel and a half of pull is enough.
    public const float FaceDepthOffsetPixels = 1.5f;

    // Blender's default theme (userdef_default_theme.c, space_view3d), as overlay_instance.cc and
    // overlay_edit_mesh.bsl.hh use it:
    //   wire_edit #000000 (edges), vertex #000000 (vertices, unselected face dots),
    //   vertex_select #FF7A00, edge_select #FF9900 (selected edges; vertex or face select mode),
    //   edge_mode_select #FFD800 (selected edges with edge select mode on), sharp #00FFFF,
    //   face_select #FFA30033 (also selected face dots: its colour, opaque),
    //   face_mode_select #FFB70033, editmesh_active #FFFFFF33 (opaque for the active vertex,
    //   edge and face dot).
    public static readonly Color EdgeColor = Color.FromRgb(0x000000);
    public static readonly Color SharpEdgeColor = Color.FromRgb(0x00FFFF);
    public static readonly Color VertexColor = Color.FromRgb(0x000000);
    public static readonly Color FaceDotColor = VertexColor;
    public static readonly Color VertexSelectColor = Color.FromRgb(0xFF7A00);
    public static readonly Color EdgeSelectColor = Color.FromRgb(0xFF9900);
    public static readonly Color EdgeModeSelectColor = Color.FromRgb(0xFFD800);
    public static readonly Color FaceDotSelectColor = Color.FromRgb(0xFFA300);
    public static readonly Color ActiveColor = Color.FromRgb(0xFFFFFF);
    // Blender's face_color() draws the active face (face mode only) as
    // mix(face_mode_select, editmesh_active, 0.5) at face_mode_select's alpha: the selection's
    // orange halfway to white, a pale beige. FaceAlpha: a little over the theme's 0x33 (0.2), as
    // our Solid shading is lighter than Blender's (the tint reads on the light faces as Blender's
    // does on its darker ones); in Wireframe Blender takes 60 % of it (WireFaceAlphaScale).
    public const float FaceAlpha = 0.22f;
    public const float WireFaceAlphaScale = 0.6f;
    public static readonly Color FaceSelectColor = new(1f, 0xA3 / 255f, 0f, FaceAlpha);
    public static readonly Color FaceModeSelectColor = new(1f, 0xB7 / 255f, 0f, FaceAlpha);
    public static readonly Color EditMeshActiveColor = Color.FromRgb(0xFFFFFF);
    // The paint modes' wire over the surface (their Wireframe button): Blender's black wire_edit,
    // half see-through, so it reads on the colours, the tones and the heat map without fighting
    // them.
    public static readonly Color PaintWireColor = new(0f, 0f, 0f, 0.45f);
    public static readonly Color FaceActiveColor = new(
        (FaceModeSelectColor.R + EditMeshActiveColor.R) * 0.5f,
        (FaceModeSelectColor.G + EditMeshActiveColor.G) * 0.5f,
        (FaceModeSelectColor.B + EditMeshActiveColor.B) * 0.5f,
        FaceModeSelectColor.A);

    private MeshTopology _topology = MeshTopology.Empty;
    private LineMesh3D? _edgeLines;
    private LineMesh3D? _sharpBands;
    private int[] _sharpEdges = [];                           // the band instances' edges
    private LineInstance3D[] _bandScratch = [];
    private PointMesh3D? _vertexDots;
    private PointMesh3D? _faceDots;
    private FaceMesh3D? _pickFaces;
    private FaceMesh3D? _tintFaces;
    private FaceVertex3D[] _faceVertices = [];
    private (int First, int Count)[] _faceTriangles = [];     // each face's range of _triangleIndices
    private uint[] _triangleIndices = [];
    private LineInstance3D[] _lineScratch = [];
    private PointInstance3D[] _pointScratch = [];
    private List<uint> _tintIndices = [];
    private List<uint> _pickIndices = [];
    private (int Revision, bool Wireframe, MeshSelectModes Modes, bool Plain, bool Bare) _colored = (-1, false, MeshSelectModes.None, false, false);
    private int _pickHiddenRevision = -1;
    // A transform's preview (SetPositions): the vertices where it shows them; null: the topology's.
    private Vector3[]? _preview;
    private bool _positionsDirty;
    private int[] _faceFirst = [];                            // each face's first corner in _faceVertices (-1: none)
    private int[] _polygonScratch = [];
    private (int, int, int)[] _triangleScratch = [];
    private Vector2[] _pointScratch2 = [];

    public int EdgeCount => _topology.Edges.Length;
    public int VertexCount => _topology.VertexCount;
    public int DrawnEdges { get; private set; }
    public int DrawnVertices { get; private set; }
    public int DrawnFaceDots { get; private set; }
    public int TintedFaces { get; private set; }
    public MeshTopology Topology => _topology;
    // Each face's range of the triangles' indices, as the importer triangulates it (in face
    // order: the exported mesh's own index order, MeshEditor's surface without hidden faces).
    public ReadOnlySpan<(int First, int Count)> FaceTriangles => _faceTriangles;
    public int TriangleIndexCount => _triangleIndices.Length;
    public Vector3 TrianglePosition(int index) => _faceVertices[_triangleIndices[index]].Position;

    // The vertices as drawn: a transform's preview, else the topology's.
    private Vector3[] Positions => _preview ?? _topology.Positions;

    private Vector3 FaceCenter(int face)
    {
        var v = _topology.FaceVertices[face];
        if (v.Length == 0) return Vector3.Zero;
        var positions = Positions;
        var sum = Vector3.Zero;
        foreach (var i in v) sum += positions[i];
        return sum / v.Length;
    }

    // A transform's live preview: every vertex where it shows it (as many as the topology's),
    // drawn from the next Prepare: edges, dots, face dots, tints and the selection pass's faces
    // (an n-gon triangulated again, as the importer would). ResetPositions goes back to the
    // topology's.
    public void SetPositions(ReadOnlySpan<Vector3> positions)
    {
        if (positions.Length != _topology.VertexCount) return;
        if (_preview == null || _preview.Length != positions.Length) _preview = new Vector3[positions.Length];
        positions.CopyTo(_preview);
        _positionsDirty = true;
    }

    public bool IsPreviewing => _preview != null;

    public void ResetPositions()
    {
        if (_preview == null) return;
        _preview = null;
        _positionsDirty = true;
    }

    // This frame's colours (before any draw of the frame: the instances can't change after; a
    // change after a draw shows the next frame). Hidden elements (MeshSelection.Hide) get the
    // instances' hidden size (neither drawn nor picked) and leave the faces' selection pass.
    // plain: the model's own wire (the editor's View mode, DrawEdges): every edge, hidden ones
    // too, in the wire colour, no selection and no sharp bands. bare: the selection not shown (UV
    // and weight paint): what is hidden stays hidden, the rest unselected, no face tint.
    public void Prepare(MeshTopology topology, MeshSelection selection, bool wireframe, bool plain = false, bool bare = false)
    {
        if (!ReferenceEquals(_topology, topology)) Build(topology);
        var key = (selection.Revision, wireframe, selection.Modes, plain, bare);
        if (_colored == key && !_positionsDirty) return;
        if (_edgeLines is { CanUpdate: false } || _sharpBands is { CanUpdate: false } || _vertexDots is { CanUpdate: false } ||
            _faceDots is { CanUpdate: false }) return;
        var moved = _positionsDirty;
        if (moved) UpdateFaceVertices();
        Recolor(selection, wireframe, moved, plain, bare);
        _colored = key;
        _positionsDirty = false;
    }

    // faceDots: in face mode, Blender draws them with X-ray and, with its Face Center overlay,
    // without it too.
    public void Draw(View3D view, MeshSelection selection, bool faceDots)
    {
        var modes = selection.Modes;
        var xray = view.XRay;
        var pixel = View3D.PixelSize;
        const float Backwire = 1f - View3D.BackwireOpacity;
        if (_tintFaces != null && _tintFaces.IndexCount > 0)
            view.DrawFaces(_tintFaces, seeThrough: view.XRayActive, depthOffsetPixels: FaceDepthOffsetPixels);
        // The sharp edges' bands first, their edges' own colour drawn over the middle.
        view.DrawLines(_sharpBands, SharpBandPixels * pixel, seeThrough: xray, behindFade: Backwire);
        view.DrawLines(_edgeLines, EdgePixels * pixel, seeThrough: xray, behindFade: Backwire);
        var vertices = (modes & MeshSelectModes.Vertex) != 0;
        if (vertices) view.DrawPoints(_vertexDots, VertexPixels * pixel, seeThrough: xray, behindFade: Backwire);
        var dots = faceDots && (modes & MeshSelectModes.Face) != 0;
        if (dots) view.DrawPoints(_faceDots, FaceDotPixels * pixel, seeThrough: xray, behindFade: Backwire);
        DrawnEdges = (_edgeLines?.SegmentCount ?? 0) - selection.HiddenEdgeCount;
        DrawnVertices = vertices ? VertexCount - selection.HiddenVertexCount : 0;
        DrawnFaceDots = dots ? (_faceDots?.PointCount ?? 0) - selection.HiddenFaceCount : 0;
    }

    // Only the edges (and sharp bands), in the wire colour the last Prepare gave them: the
    // wireframe of a posed mesh (MeshEditor.Anim.cs: pose view shows no cage), or of View
    // mode (Prepare's plain: no bands, every edge), or of UV and weight paint (Prepare's bare;
    // hiddenEdges: the selection's hidden edges, not drawn).
    public void DrawEdges(View3D view, int hiddenEdges = 0)
    {
        var pixel = View3D.PixelSize;
        const float Backwire = 1f - View3D.BackwireOpacity;
        view.DrawLines(_sharpBands, SharpBandPixels * pixel, seeThrough: view.XRay, behindFade: Backwire);
        view.DrawLines(_edgeLines, EdgePixels * pixel, seeThrough: view.XRay, behindFade: Backwire);
        DrawnEdges = (_edgeLines?.SegmentCount ?? 0) - hiddenEdges;
        DrawnVertices = DrawnFaceDots = 0;
    }

    // UV and weight paint's wire over the shaded surface (their Wireframe button outside Wireframe
    // shading; Prepare's bare gives the edges PaintWireColor): the edges alone, no sharp bands,
    // depth-tested whatever X-ray says, so the edges of the faces turned to the eye show and what
    // the surface hides doesn't (hiddenEdges: the selection's hidden edges, not drawn).
    public void DrawWireOver(View3D view, int hiddenEdges = 0)
    {
        view.DrawLines(_edgeLines, EdgePixels * View3D.PixelSize, seeThrough: false);
        DrawnEdges = (_edgeLines?.SegmentCount ?? 0) - hiddenEdges;
        DrawnVertices = DrawnFaceDots = 0;
    }

    // Nothing this frame (UV and weight paint outside Wireframe, the wire off: the selection isn't
    // shown).
    public void DrawNothing() => DrawnEdges = DrawnVertices = DrawnFaceDots = 0;

    // The selection pass (between View3D.BeginSelect and EndSelect): the faces' depth (their ids
    // in face mode), then the edges (edge mode) and the vertices (vertex mode) with their ids.
    public void DrawSelect(View3D view, MeshSelectModes modes)
    {
        var faceIds = (modes & MeshSelectModes.Face) != 0;
        var pixel = View3D.PixelSize;
        view.DrawSelectFaces(_pickFaces, faceIds ? SelectId3D.Base((int)MeshElementKind.Face) : 0u, faceIds);
        if ((modes & MeshSelectModes.Edge) != 0)
            view.DrawSelectLines(_edgeLines, EdgePixels * pixel, SelectId3D.Base((int)MeshElementKind.Edge));
        if ((modes & MeshSelectModes.Vertex) != 0)
            view.DrawSelectPoints(_vertexDots, VertexPixels * pixel, SelectId3D.Base((int)MeshElementKind.Vertex));
    }

    private void Build(MeshTopology topology)
    {
        Release();
        _topology = topology;
        _colored = (-1, false, MeshSelectModes.None, false, false);
        _preview = null;
        _positionsDirty = false;
        var positions = topology.Positions;

        var lines = new LineInstance3D[topology.Edges.Length];
        var sharp = new List<int>();
        // The project's flat switch (MeshNormals.ForceFlat): every face flat, a sharp mark shades
        // nothing, so no bands (the marks stay in the file and the topology); a mesh with
        // `shading own` shows them.
        var showSharp = !MeshNormals.ForceFlat || topology.OwnShading;
        for (var e = 0; e < lines.Length; e++)
        {
            var (a, b) = topology.Edges[e];
            lines[e] = new LineInstance3D(positions[a], positions[b], EdgeColor);
            if (showSharp && topology.EdgeSharp[e]) sharp.Add(e);
        }
        _edgeLines = LineMesh3D.Create("MeshEditOverlay edges", lines);
        _lineScratch = lines;

        _sharpEdges = [.. sharp];
        _bandScratch = new LineInstance3D[_sharpEdges.Length];
        for (var i = 0; i < _sharpEdges.Length; i++)
        {
            var (a, b) = topology.Edges[_sharpEdges[i]];
            _bandScratch[i] = new LineInstance3D(positions[a], positions[b], SharpEdgeColor);
        }
        _sharpBands = _bandScratch.Length > 0 ? LineMesh3D.Create("MeshEditOverlay sharp bands", _bandScratch) : null;

        var dots = new PointInstance3D[positions.Length];
        for (var i = 0; i < dots.Length; i++) dots[i] = new PointInstance3D(positions[i], VertexColor);
        _vertexDots = PointMesh3D.Create("MeshEditOverlay vertices", dots);
        _pointScratch = new PointInstance3D[Math.Max(positions.Length, topology.FaceCount)];

        var centers = new PointInstance3D[topology.FaceCount];
        for (var f = 0; f < centers.Length; f++)
            centers[f] = new PointInstance3D(topology.FaceCenter(f), topology.IsFaceUsable(f) ? FaceDotColor : default);
        _faceDots = PointMesh3D.Create("MeshEditOverlay face dots", centers);

        // Every usable face's corners (its own, for its own colour) and its triangles, as the
        // importer triangulates it (so the selection pass's faces are the shaded mesh's).
        var vertices = new List<FaceVertex3D>();
        var indices = new List<uint>();
        var ranges = new (int, int)[topology.FaceCount];
        var firsts = new int[topology.FaceCount];
        Array.Fill(firsts, -1);
        var corners = new List<Vector3>(positions);
        for (var f = 0; f < topology.FaceCount; f++)
        {
            var polygon = topology.FaceVertices[f];
            if (polygon.Length < 3) continue;
            var normal = NewellNormal(positions, polygon);
            if (normal.LengthSquared() < 1e-20f) continue;
            var first = vertices.Count;
            firsts[f] = first;
            foreach (var v in polygon) vertices.Add(new FaceVertex3D(positions[v], f, default));
            var start = indices.Count;
            foreach (var (a, b, c) in MeshImporter.Triangulate(corners, polygon, Vector3.Normalize(normal)))
            {
                indices.Add((uint)(first + a));
                indices.Add((uint)(first + b));
                indices.Add((uint)(first + c));
            }
            ranges[f] = (start, indices.Count - start);
        }
        _faceVertices = [.. vertices];
        _triangleIndices = [.. indices];
        _faceTriangles = ranges;
        _faceFirst = firsts;
        _pickFaces = FaceMesh3D.Create("MeshEditOverlay select faces", _faceVertices, _triangleIndices, dynamic: true);
        _pickHiddenRevision = -1;
        _tintFaces = FaceMesh3D.Create("MeshEditOverlay face tints", _faceVertices, [], _faceVertices.Length, _triangleIndices.Length, dynamic: true);
    }

    // The faces' corners at the preview's positions, an n-gon with a moved corner triangulated
    // again (the same n - 2 triangles, perhaps other ones: as the importer would).
    private void UpdateFaceVertices()
    {
        var t = _topology;
        var positions = Positions;
        var original = t.Positions;
        for (var f = 0; f < t.FaceCount; f++)
        {
            var first = _faceFirst[f];
            if (first < 0) continue;
            var polygon = t.FaceVertices[f];
            var moved = false;
            for (var k = 0; k < polygon.Length; k++)
            {
                var p = positions[polygon[k]];
                if (_faceVertices[first + k].Position != p) moved = true;
                _faceVertices[first + k].Position = p;
            }
            if (!moved || polygon.Length <= 3) continue;
            var (start, count) = _faceTriangles[f];
            var normal = NewellNormal(positions, polygon);
            if (normal.LengthSquared() < 1e-20f) normal = NewellNormal(original, polygon);
            if (normal.LengthSquared() < 1e-20f) continue;
            if (_triangleScratch.Length < polygon.Length)
            {
                _triangleScratch = new (int, int, int)[polygon.Length];
                _pointScratch2 = new Vector2[polygon.Length];
                _polygonScratch = new int[polygon.Length];
            }
            var made = MeshImporter.Triangulate(positions, polygon, Vector3.Normalize(normal), _triangleScratch, _pointScratch2, _polygonScratch);
            var i = start;
            for (var n = 0; n < made && i + 3 <= start + count; n++)
            {
                var (a, b, c) = _triangleScratch[n];
                _triangleIndices[i++] = (uint)(first + a);
                _triangleIndices[i++] = (uint)(first + b);
                _triangleIndices[i++] = (uint)(first + c);
            }
        }
    }

    private void Recolor(MeshSelection selection, bool wireframe, bool moved = false, bool plain = false, bool bare = false)
    {
        var t = _topology;
        // bare: nothing shows as selected or active (what is hidden still is).
        var active = bare ? MeshElement.None : selection.Active;
        var positions = Positions;

        if (_edgeLines != null)
        {
            // Blender's edge_color_inner: edge_mode_select with edge select mode on, else edge_select.
            var edgeSelect = (selection.Modes & MeshSelectModes.Edge) != 0 ? EdgeModeSelectColor : EdgeSelectColor;
            // bare outside Wireframe: the only edges drawn are the paint modes' wire over the surface.
            var unselected = wireframe ? View3D.WireColor : bare ? PaintWireColor : EdgeColor;
            var vertexMode = (selection.Modes & MeshSelectModes.Vertex) != 0;
            for (var e = 0; e < t.Edges.Length; e++)
            {
                var (a, b) = t.Edges[e];
                if (plain)
                {
                    _lineScratch[e] = new LineInstance3D(positions[a], positions[b], View3D.WireColor);
                    continue;
                }
                if (selection.IsEdgeHidden(e))
                {
                    _lineScratch[e] = new LineInstance3D(positions[a], positions[b], default, LineInstance3D.HiddenWidth);
                    continue;
                }
                if (vertexMode)
                {
                    // Blender's edge_vertex_color: each end its vertex's, blended along the edge;
                    // a selected edge its first end's colour throughout (select_override).
                    var selected = !bare && selection.IsEdgeSelected(e);
                    var colorA = selected || (!bare && selection.IsVertexSelected(a)) ? edgeSelect : unselected;
                    var colorB = selected || (!bare && selection.IsVertexSelected(b)) ? edgeSelect : unselected;
                    _lineScratch[e] = new LineInstance3D(positions[a], positions[b], colorA, colorB);
                    continue;
                }
                Color color;
                if (active.Kind == MeshElementKind.Edge && active.Index == e) color = ActiveColor;
                else if (!bare && selection.IsEdgeSelected(e)) color = edgeSelect;
                else color = unselected;
                _lineScratch[e] = new LineInstance3D(positions[a], positions[b], color);
            }
            _edgeLines.Update(0, _lineScratch.AsSpan(0, t.Edges.Length));
        }

        if (_sharpBands != null)
        {
            for (var i = 0; i < _sharpEdges.Length; i++)
            {
                var e = _sharpEdges[i];
                var (a, b) = t.Edges[e];
                _bandScratch[i] = new LineInstance3D(positions[a], positions[b], SharpEdgeColor,
                    plain || selection.IsEdgeHidden(e) ? LineInstance3D.HiddenWidth : 0f);
            }
            _sharpBands.Update(0, _bandScratch);
        }

        if (_vertexDots != null)
        {
            for (var v = 0; v < t.VertexCount; v++)
            {
                var color = active.Kind == MeshElementKind.Vertex && active.Index == v ? ActiveColor
                    : !bare && selection.IsVertexSelected(v) ? VertexSelectColor : VertexColor;
                _pointScratch[v] = new PointInstance3D(positions[v], color,
                    selection.IsVertexHidden(v) ? PointInstance3D.HiddenDiameter : 0f);
            }
            _vertexDots.Update(0, _pointScratch.AsSpan(0, t.VertexCount));
        }

        if (_faceDots != null)
        {
            for (var f = 0; f < t.FaceCount; f++)
            {
                var color = !t.IsFaceUsable(f) ? default
                    : active.Kind == MeshElementKind.Face && active.Index == f ? ActiveColor
                    : !bare && selection.IsFaceSelected(f) ? FaceDotSelectColor : FaceDotColor;
                _pointScratch[f] = new PointInstance3D(FaceCenter(f), color,
                    selection.IsFaceHidden(f) ? PointInstance3D.HiddenDiameter : 0f);
            }
            _faceDots.Update(0, _pointScratch.AsSpan(0, t.FaceCount));
        }

        if (_tintFaces != null)
        {
            _tintIndices.Clear();
            var faceMode = (selection.Modes & MeshSelectModes.Face) != 0;
            var selectTint = faceMode ? FaceModeSelectColor : FaceSelectColor;
            var activeTint = FaceActiveColor;
            if (wireframe)
            {
                // Blender: "lower face selection opacity for better wireframe visibility".
                selectTint.A *= WireFaceAlphaScale;
                activeTint.A *= WireFaceAlphaScale;
            }
            for (var f = 0; f < t.FaceCount; f++)
            {
                var (first, count) = _faceTriangles[f];
                if (count == 0) continue;
                var tint = faceMode && active.Kind == MeshElementKind.Face && active.Index == f && selection.IsFaceSelected(f) ? activeTint : selectTint;
                var selected = !bare && selection.IsFaceSelected(f);
                for (var i = first; i < first + count; i++)
                {
                    var index = _triangleIndices[i];
                    _faceVertices[index].Color = tint.ToVector4();
                    if (selected) _tintIndices.Add(index);
                }
            }
            TintedFaces = bare ? 0 : selection.FaceCount;
            _tintFaces.Update(_faceVertices, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_tintIndices));
        }

        // The selection pass's faces: the visible ones (a hidden face neither hides nor is picked).
        if (_pickFaces != null && (_pickHiddenRevision != selection.HiddenRevision || moved))
        {
            _pickIndices.Clear();
            for (var f = 0; f < t.FaceCount; f++)
            {
                if (selection.IsFaceHidden(f)) continue;
                var (first, count) = _faceTriangles[f];
                for (var i = first; i < first + count; i++) _pickIndices.Add(_triangleIndices[i]);
            }
            _pickFaces.Update(_faceVertices, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pickIndices));
            _pickHiddenRevision = selection.HiddenRevision;
        }
    }

    private static Vector3 NewellNormal(Vector3[] positions, int[] polygon)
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

    private void Release()
    {
        if (_edgeLines != null) MeshPreviewRenderer.Retire(_edgeLines);
        if (_sharpBands != null) MeshPreviewRenderer.Retire(_sharpBands);
        if (_vertexDots != null) MeshPreviewRenderer.Retire(_vertexDots);
        if (_faceDots != null) MeshPreviewRenderer.Retire(_faceDots);
        if (_pickFaces != null) MeshPreviewRenderer.Retire(_pickFaces);
        if (_tintFaces != null) MeshPreviewRenderer.Retire(_tintFaces);
        _edgeLines = null;
        _sharpBands = null;
        _vertexDots = null;
        _faceDots = null;
        _pickFaces = null;
        _tintFaces = null;
    }

    public void Dispose()
    {
        Release();
        _topology = MeshTopology.Empty;
    }
}
