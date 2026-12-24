//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The body under an item in the mesh editor (the Body switch of a variant that is not a kit,
//  MeshEditor.Body.cs): the parent's surface drawn under the variant's own, so painting a
//  tunic's weights shows the skin it must cover. A backdrop only: it is no part of the document
//  (never selected, edited, painted, picked, counted, undone or saved).
//
//    off         nothing (the variant alone, as before)
//    full        the parent's whole surface
//    worn        the parent's surface without the faces hidden under this variant's surface
//                (MeshFile.HiddenUnder: SurfaceCover's rule at its default margin, the one a
//                kit is composed by): exactly the skin a kit of this one item would draw, so
//                skin that shows through the cloth in a pose is skin the game would show.
//
//  The surface is the parent document's import (MeshDocument.SourceImport: made when the parent
//  file changes, never here; a parent the project has no document for is imported here once),
//  with its palette. A variant resolved on its parent document's unsaved edits (an
//  editor of the parent nested over it closed: MeshDocument.TakeOpenSources) shows those:
//  imported here once per edit (MeshPropImports.Edited), the file's import again once saved. `worn` draws the same vertices with the hidden faces' triangles
//  left out of the indices (MeshSourceImport.TriangleFaces), so it needs no import of its own.
//  The hidden set is made when the view is first drawn with `worn` (on the editor thread, once)
//  and again, on a worker, when the variant's own vertices or faces change (an edit step, an
//  undo, the file read again): the last set is drawn until the new one lands. Weights don't
//  change it.
//
//  Posed: skinned on the CPU by the PARENT's own weights (its rig, RigImporter.BuildRig)
//  with the joints the view shows the variant in (the pose preview's, Animate's, Ragdoll's Play),
//  matched by bone name; at rest the import's own vertices. Only a new pose rewrites the
//  vertices (one pass over them and one buffer upload); a frame at the same pose costs the draw.
//
//  Drawn on the scene layer with the variant's surface, depth tested and written as it is (skin
//  in front of cloth shows in front): Solid in a grey a little darker and warmer than the
//  surface's (BodyColor), Material Preview with its palette, Wireframe as its triangle edges
//  dimmer than the variant's; in weight paint always the plain Solid grey, so the heat map on
//  the item stands out.
//
//  The weight brush sees it (RayTree: the triangles drawn where the pose puts them): cloth more
//  than BrushSlack behind the body is not painted through it, while cloth just under skin that
//  pokes through still is (that is the cloth to fix). MeshWeightPaint.SetOccluder.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshBodyView { Off, Full, Worn }

public static class MeshBodyViews
{
    // The .meta key ([editor] show_parent = off|full|worn).
    public const string MetaGroup = "editor";
    public const string MetaKey = "show_parent";

    public static string Name(MeshBodyView view) => view switch
    {
        MeshBodyView.Full => "full",
        MeshBodyView.Worn => "worn",
        _ => "off",
    };

    public static MeshBodyView? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "off" or "none" or "false" or "0" => MeshBodyView.Off,
        "full" or "on" or "true" or "1" => MeshBodyView.Full,
        "worn" => MeshBodyView.Worn,
        _ => null,
    };

    // The outliner's worn / full link: the other of the two (off stays off: the eye shows it).
    public static MeshBodyView Other(MeshBodyView view) => view switch
    {
        MeshBodyView.Full => MeshBodyView.Worn,
        MeshBodyView.Worn => MeshBodyView.Full,
        _ => MeshBodyView.Off,
    };

    public static MeshBodyView FromMeta(PropertySet? meta) =>
        Parse(meta?.GetString(MetaGroup, MetaKey, "")) ?? MeshBodyView.Off;

    public static void WriteTo(PropertySet meta, MeshBodyView view)
    {
        if (view == MeshBodyView.Off) meta.RemoveKey(MetaGroup, MetaKey);
        else meta.SetString(MetaGroup, MetaKey, Name(view));
    }
}

internal sealed class MeshBodyPreview : IDisposable
{
    // Solid's grey for the body: the surface's (SolidParams3D.DefaultColor, 0.8) a little darker
    // and warmer, so the item reads against it.
    public static readonly Color BodyColor = new(0.60f, 0.56f, 0.52f, 1f);
    public static readonly Color BodyWireColor = new(0.62f, 0.56f, 0.50f, 0.55f);
    private MeshFile? _parent;            // the variant's parent as resolved
    private MeshSourceImport? _import;      // its import (its document's, or made here)
    private MeshDocument? _document;
    private int _documentRevision;
    private bool _importedHere;
    private Rig? _rig;                // the parent's own rig (its weights)
    private Rig? _mapRig;             // the rig _map is made for
    private int[] _map = [];                // body joint -> the view's rig's joint
    private Matrix4x4[] _skin = [];

    // worn: the parent's faces hidden under the variant, for these lists of the variant's.
    private bool[]? _hidden;
    private object? _hiddenVertices, _hiddenGroups;
    private Task<bool[]>? _job;
    private object? _jobVertices, _jobGroups;
    private MeshFile? _jobParent;

    private Mesh? _mesh;
    private MeshVertex3D[] _vertices = [];
    private MeshBodyView _meshState;
    private bool[]? _meshHidden;
    private MeshSourceImport? _meshImport;
    private int _revision = int.MinValue;
    private int _placements;
    private MeshRayTree? _tree;
    private int _treePlacement = -1;

    public MeshBodyView Shown => _mesh != null ? _meshState : MeshBodyView.Off;
    public string? Error { get; private set; }
    public bool Waiting { get; private set; }           // the parent document's import hasn't landed
    public bool Pending => _job != null;                // a new hidden set is being made
    public int HiddenFaces { get; private set; }
    public int ParentFaces => _parent?.FaceCount ?? 0;
    public int Triangles => _mesh != null ? _mesh.Indices.Length / 3 : 0;
    public int VertexCount => _vertices.Length;
    public int Builds { get; private set; }             // GPU meshes made
    public int HiddenSets { get; private set; }         // hidden sets made (worn)
    public int Placements => _placements;               // times the vertices were written (a new pose)
    public double LastPlaceMs { get; private set; }
    public double MeanPlaceMs => _placements > 0 ? _placeMs / _placements : 0;
    public double SlowestPlaceMs { get; private set; }
    public double LastUploadMs { get; private set; }    // the part of LastPlaceMs that was the vertex upload
    private double _placeMs;
    private bool _placed, _placedAtRest;                // the vertices are where _skin (or the rest pose) puts them
    public double LastHiddenMs { get; private set; }
    // How far behind the body's surface cloth is still painted (cloth just under skin that pokes
    // through): SurfaceCover's default margin (MarginShare of the body's height).
    public float BrushSlack => _parent != null ? SurfaceCover.DefaultMargin(_parent.Vertices) : 0f;

    public Vector3 Position(int vertex) => _vertices[vertex].Position;

    // Where the drawn vertices are (null: none drawn).
    public (Vector3 Min, Vector3 Max)? Bounds()
    {
        if (_vertices.Length == 0) return null;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in _vertices)
        {
            min = Vector3.Min(min, v.Position);
            max = Vector3.Max(max, v.Position);
        }
        return (min, max);
    }

    // The body of this resolved variant in this state, where the joints given put it (world: the
    // view's rig's joints in model space; empty: at rest); revision: a change rewrites the
    // vertices. Nothing is drawn while the state is off, the variant is unresolved, or the parent
    // document's import is still coming.
    public void Prepare(MeshBodyView state, MeshFile source, Rig? rig, ReadOnlySpan<Matrix4x4> world, int revision, string name)
    {
        var parent = source.ParentMesh;
        if (state == MeshBodyView.Off || parent == null || source.IsKit)
        {
            Hide();
            return;
        }
        if (!ReferenceEquals(parent, _parent))
        {
            Release();
            _parent = parent;
        }
        if (!TakeImport(parent, name)) return;
        if (state == MeshBodyView.Worn) UpdateHidden(parent, source, name);

        var hidden = state == MeshBodyView.Worn ? _hidden : null;
        if (_mesh == null || _meshState != state || !ReferenceEquals(_meshHidden, hidden) || !ReferenceEquals(_meshImport, _import))
            Build(state, hidden, name);
        if (_mesh == null) return;
        if (!ReferenceEquals(rig, _mapRig)) MapJoints(rig);
        if (_revision == revision) return;
        Place(world);
        _revision = revision;
    }

    // The parent's import: its document's when that is of the geometry the variant resolved on
    // (asked for when it isn't current), else made here once. False while it is coming.
    private bool TakeImport(MeshFile parent, string name)
    {
        if (_import != null && (_importedHere || (_document != null && _document.SourceImportRevision == _documentRevision))) return true;
        Waiting = false;
        Error = null;
        var document = MeshPropImports.FindDocument(parent.File);
        MeshSourceImport? import = null;
        // The variant is resolved on the parent document's unsaved edits (a parent editor nested
        // over it closed, MeshDocument.TakeOpenSources): those imported here, once.
        if (document is MeshDocument { IsModified: true } edited &&
            ReferenceEquals(edited.Source.Vertices, parent.Vertices) && ReferenceEquals(edited.Source.Groups, parent.Groups))
        {
            import = MeshPropImports.Edited(edited, $"{name}: the body");
            if (import != null) document = null;
        }
        if (import == null && document != null)
        {
            if (!document.IsSourceImportCurrent)
            {
                var request = document.RequestSourceImport();
                // It can't be had (its import failed): made here instead.
                if (request.IsCompleted && request.Result == null && document.SourceImport == null) document = null;
            }
            if (document?.SourceImport is { TriangleFaces: not null } theirs && theirs.Fits(parent) &&
                theirs.TriangleFaces.Length * 3 == theirs.Mesh.Indices.Length)
                import = theirs;
        }
        if (import == null && document == null)
        {
            try { import = ImportHere(parent, name); }
            catch (Exception e) when (e is InvalidDataException or KdlException)
            {
                Error = $"the body `{Path.GetFileName(parent.File)}` doesn't import: {e.Message}";
                return false;
            }
        }
        if (import == null)
        {
            Waiting = true;
            return false;
        }
        if (!ReferenceEquals(import, _import))
        {
            _import = import;
            try { _rig = parent.IsRigged ? RigImporter.BuildRig(parent, []) : null; }
            catch (InvalidDataException e)
            {
                _rig = null;
                Error = $"the body's rig doesn't build ({e.Message}): it is shown at rest";
            }
            _skin = new Matrix4x4[_rig?.JointCount ?? 0];
            _mapRig = null;
        }
        _document = document;
        _documentRevision = document?.SourceImportRevision ?? 0;
        _importedHere = document == null;
        return true;
    }

    private static MeshSourceImport ImportHere(MeshFile parent, string name)
    {
        MeshDocument.CountSourceImport();
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var diagnostics = new List<MeshDiagnostic>();
        var palette = MeshDocument.ResolvePalette(parent.Palette, parent.File, diagnostics);
        var sources = new List<int>();
        var faces = new List<int>();
        var imported = MeshImporter.Import(parent, palette, Path.GetFileNameWithoutExtension(parent.File), diagnostics, sources, triangleFaces: faces);
        Log.Info(FormattableString.Invariant(
            $"{name}: body {Path.GetFileName(parent.File)} imported here (the project has no document for it) in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms"));
        return new MeshSourceImport { Mesh = imported, Sources = [.. sources], TriangleFaces = [.. faces], Source = parent, Diagnostics = diagnostics };
    }

    // worn's hidden set for the variant's surface as it is: the first on this thread, the next
    // ones (the variant's geometry changed) on a worker, the last one drawn meanwhile.
    private void UpdateHidden(MeshFile parent, MeshFile source, string name)
    {
        if (_job is { IsCompleted: true } done)
        {
            _job = null;
            if (done.IsCompletedSuccessfully && ReferenceEquals(_jobParent, parent))
                SetHidden(done.Result, _jobVertices!, _jobGroups!);
            else if (done.Exception != null)
                Log.Warning($"{name}: the body's hidden faces: {done.Exception.GetBaseException().Message}");
        }
        if (ReferenceEquals(_hiddenVertices, source.Vertices) && ReferenceEquals(_hiddenGroups, source.Groups)) return;
        if (_job != null) return;
        if (_hidden == null)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            SetHidden(MeshFile.HiddenUnder(parent, [source]), source.Vertices, source.Groups);
            LastHiddenMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Log.Info(FormattableString.Invariant(
                $"{name}: body worn: {HiddenFaces} of {parent.FaceCount} faces of {Path.GetFileName(parent.File)} are hidden under it ({LastHiddenMs:0} ms)"));
            return;
        }
        _jobParent = parent;
        _jobVertices = source.Vertices;
        _jobGroups = source.Groups;
        _job = Task.Run(() => MeshFile.HiddenUnder(parent, [source]));
    }

    private void SetHidden(bool[] hidden, object vertices, object groups)
    {
        _hidden = hidden;
        _hiddenVertices = vertices;
        _hiddenGroups = groups;
        HiddenFaces = hidden.Count(h => h);
        HiddenSets++;
    }

    // The GPU mesh of the state: the import's vertices (written again by a pose) and its
    // triangles, without the hidden faces' in worn.
    private void Build(MeshBodyView state, bool[]? hidden, string name)
    {
        if (_mesh != null) MeshPreviewRenderer.Retire(_mesh);
        _mesh = null;
        _tree = null;
        _revision = int.MinValue;
        _meshState = state;
        _meshHidden = hidden;
        _meshImport = _import;
        var imported = _import!.Mesh;
        var faces = _import.TriangleFaces!;
        uint[] indices;
        if (hidden == null) indices = [.. imported.Indices];
        else
        {
            var kept = new List<uint>(imported.Indices.Length);
            for (var t = 0; t < faces.Length; t++)
            {
                var face = faces[t];
                if (face >= 0 && face < hidden.Length && hidden[face]) continue;
                kept.Add(imported.Indices[t * 3]);
                kept.Add(imported.Indices[t * 3 + 1]);
                kept.Add(imported.Indices[t * 3 + 2]);
            }
            indices = [.. kept];
        }
        _vertices = [.. imported.Vertices];
        _placed = false;
        if (_vertices.Length == 0 || indices.Length == 0) return;
        var texture = imported.Texture.Length > 0 ? imported.Texture : _parent!.Palette;
        _mesh = Mesh.Create($"{name}_body", _vertices, indices,
            [new MeshPrimitive("body", texture, 0, _vertices.Length, 0, indices.Length)], texture);
        Builds++;
    }

    private void MapJoints(Rig? rig)
    {
        _mapRig = rig;
        _map = _rig == null ? [] : [.. _rig.BoneNames.Select(bone => rig?.FindJoint(bone) ?? -1)];
        _revision = int.MinValue;
        _placed = false;
    }

    // The vertices where the joints put them: each import vertex by its source vertex's weights
    // in the parent's rig (the normal by the same blend); at rest, the import's own.
    private void Place(ReadOnlySpan<Matrix4x4> world)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var rest = _import!.Mesh.Vertices;
        var sources = _import.Sources;
        var rig = _rig;
        // A revision that moved no joint (the variant's pose evaluated again, as when one of its
        // weight strokes ends): the vertices and the brush's tree stand as they are.
        var atRest = true;
        if (world.Length == 0 || rig == null || sources == null || sources.Length != rest.Length)
        {
            if (_placed && _placedAtRest) return;
            Array.Copy(rest, _vertices, rest.Length);
        }
        else
        {
            atRest = false;
            var same = _placed && !_placedAtRest;
            for (var k = 0; k < _skin.Length; k++)
            {
                var joint = k < _map.Length ? _map[k] : -1;
                var skin = rig.InverseBind[k] * (joint >= 0 && joint < world.Length ? world[joint] : rig.RestModel[k]);
                if (same && skin != _skin[k]) same = false;
                _skin[k] = skin;
            }
            if (same) return;
            var joints = rig.VertexJoints;
            var weights = rig.VertexWeights;
            for (var i = 0; i < rest.Length; i++)
            {
                ref readonly var v = ref rest[i];
                var s = sources[i];
                if ((uint)s >= (uint)weights.Length)
                {
                    _vertices[i] = v;
                    continue;
                }
                var w = weights[s];
                if (w.X + w.Y + w.Z + w.W <= 0f)
                {
                    _vertices[i] = v;
                    continue;
                }
                var j = s * 4;
                var position = Vector3.Zero;
                var normal = Vector3.Zero;
                if (w.X > 0f) { position += Vector3.Transform(v.Position, _skin[joints[j]]) * w.X; normal += Vector3.TransformNormal(v.Normal, _skin[joints[j]]) * w.X; }
                if (w.Y > 0f) { position += Vector3.Transform(v.Position, _skin[joints[j + 1]]) * w.Y; normal += Vector3.TransformNormal(v.Normal, _skin[joints[j + 1]]) * w.Y; }
                if (w.Z > 0f) { position += Vector3.Transform(v.Position, _skin[joints[j + 2]]) * w.Z; normal += Vector3.TransformNormal(v.Normal, _skin[joints[j + 2]]) * w.Z; }
                if (w.W > 0f) { position += Vector3.Transform(v.Position, _skin[joints[j + 3]]) * w.W; normal += Vector3.TransformNormal(v.Normal, _skin[joints[j + 3]]) * w.W; }
                var length = normal.Length();
                _vertices[i] = new MeshVertex3D(position, length > 1e-12f ? normal / length : v.Normal, v.Tangent, v.TexCoord0, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
            }
        }
        var skinned = System.Diagnostics.Stopwatch.GetTimestamp();
        Graphics.UpdateMesh<MeshVertex3D>(_mesh!.RenderMesh, _vertices, _mesh.Indices);
        _placements++;
        _placed = true;
        _placedAtRest = atRest;
        LastUploadMs = System.Diagnostics.Stopwatch.GetElapsedTime(skinned).TotalMilliseconds;
        LastPlaceMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        SlowestPlaceMs = Math.Max(SlowestPlaceMs, LastPlaceMs);
        _placeMs += LastPlaceMs;
    }

    // plain: weight paint (the plain Solid grey whatever the shading, so the heat map stands out).
    public void Draw(View3D view, bool plain)
    {
        if (_mesh is not { } mesh || mesh.RenderMesh.Handle == nuint.Zero) return;
        if (view.Shading == View3DShading.Wireframe && !view.IsLensDrawing)
        {
            view.DrawWireSurface(mesh.RenderMesh, mesh.Indices.Length, 0);
            view.DrawWire(this, _placements, WireEdges);
        }
        else if (plain || (view.Shading == View3DShading.Solid && !view.IsLensDrawing))
            view.DrawSolid(mesh.RenderMesh, mesh.Indices.Length, 0, BodyColor);
        else
            view.DrawMaterial(mesh);
    }

    // The selection pass's occluder (View3D.DrawSelectMesh, id 0): the body as drawn hides what
    // of the item is behind it.
    public void DrawSelect(View3D view, in Matrix4x4 model)
    {
        if (_mesh is not { } mesh || mesh.RenderMesh.Handle == nuint.Zero) return;
        view.DrawSelectMesh(mesh.RenderMesh, mesh.Indices.Length, 0, model, 0, writeId: false);
    }

    private LineSegment3D[] WireEdges()
    {
        var positions = new Vector3[_vertices.Length];
        for (var i = 0; i < positions.Length; i++) positions[i] = _vertices[i].Position;
        return View3D.TriangleEdges(positions, _mesh!.Indices, BodyWireColor);
    }

    // The nearest triangle drawn that a ray meets, within distance.
    public bool Pick(Vector3 origin, Vector3 direction, ref float distance)
    {
        if (_mesh == null) return false;
        var hit = false;
        var indices = _mesh.Indices;
        for (var i = 0; i + 2 < indices.Length; i += 3)
            if (MeshKitPart.RayTriangle(origin, direction, _vertices[indices[i]].Position, _vertices[indices[i + 1]].Position, _vertices[indices[i + 2]].Position) is { } d && d < distance)
            {
                distance = d;
                hit = true;
            }
        return hit;
    }

    // The triangles drawn where the pose puts them, for the weight brush (null: nothing drawn);
    // built once a placement, when a stroke first asks.
    public MeshRayTree? RayTree()
    {
        if (_mesh == null) return null;
        if (_tree != null && _treePlacement == _placements) return _tree;
        var positions = new Vector3[_vertices.Length];
        for (var i = 0; i < positions.Length; i++) positions[i] = _vertices[i].Position;
        var indices = _mesh.Indices;
        var corners = new int[indices.Length];
        for (var i = 0; i < corners.Length; i++) corners[i] = (int)indices[i];
        var faces = new int[indices.Length / 3];
        for (var i = 0; i < faces.Length; i++) faces[i] = i;
        _treePlacement = _placements;
        return _tree = new MeshRayTree(positions, corners, faces);
    }

    // Off: nothing is drawn; the import and the hidden set are kept for the next time it is on.
    public void Hide()
    {
        if (_mesh != null) MeshPreviewRenderer.Retire(_mesh);
        _mesh = null;
        _vertices = [];
        _placed = false;
        _tree = null;
        _meshHidden = null;
        _meshImport = null;
        _revision = int.MinValue;
    }

    public void Release()
    {
        Hide();
        _parent = null;
        _import = null;
        _document = null;
        _importedHere = false;
        _rig = null;
        _mapRig = null;
        _map = [];
        _hidden = null;
        _hiddenVertices = _hiddenGroups = null;
        _job = null;
        HiddenFaces = 0;
        Waiting = false;
        Error = null;
    }

    public void Dispose() => Release();
}
