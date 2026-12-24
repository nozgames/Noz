//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Selection in the level editor, Blender's object mode. The model is the document's: object
//  names (a group's name selects what it holds) and the active one; every change is an undo
//  step that doesn't mark the file modified (Undo.RecordState).
//
//    click       picks the object under the cursor, else the nearest line or dot within
//                PickRadius: it alone is selected and active; on nothing, everything is
//                deselected. Shift: an unselected object is added and made active, a selected
//                one made active, the active one deselected.
//    box         a left drag: what it holds replaces the selection, Shift adds, Ctrl subtracts.
//    picking     a GPU pass (View3D.BeginSelect) of object ids: each visible placed mesh and
//                entity mesh as one id (View3D.DrawSelectMesh, select_mesh3d), the clip, marker,
//                placeholder and entity box lines, the light and marker dots and the described
//                markers' filled shapes as theirs (SelectId3D kinds 1 to 4; a line's or dot's
//                object from the overlay's owner list). Objects of a locked group aren't drawn into it: picking goes through
//                them. With X-ray (or without the select shaders) objects are picked by their
//                origins on the CPU (a box: the origins inside it).
//    keys        A all, Alt+A none, Ctrl+I invert; H hides the selection, Shift+H the rest,
//                Alt+H shows everything hidden, selected (hiding is editor state: not saved, not
//                undone).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    public const float DragThresholdPixels = 4f;
    public const float PickRadiusPixels = 12f;
    public const float NearLinePixels = 5f;
    private const int MaxPickRetries = 3;
    private const int MeshKind = 1, LineKind = 2, PointKind = 3, FaceKind = 4;

    private enum PickKind { Click, Box }
    private enum BoxOp { Set, Add, Subtract }

    private readonly record struct PickRequest(PickKind Kind, Vector2 A, Vector2 B, BoxOp Op, bool Extend, int Retries = 0);

    private readonly List<PickRequest> _picks = [];
    private PickRequest? _inFlight;
    private int _picksDone;
    private string _lastPick = "none";

    private InputCode _pressButton = InputCode.None;
    private Vector2 _pressAt;
    private bool _pressClick, _pressExtend, _pressBox, _boxing;
    private BoxOp _pressOp;

    private bool IsPicking => _picks.Count > 0 || _inFlight != null;
    private static float PickRadius => PickRadiusPixels * View3D.PixelSize;

    private Command[] SelectCommands() =>
    [
        new("Select All", SelectAll, View3DControls.Shortcuts(View3DAction.SelectAll)),
        new("Deselect All", () => SetSelection([], null), View3DControls.Shortcuts(View3DAction.DeselectAll)),
        new("Invert Selection", InvertSelection, View3DControls.Shortcuts(View3DAction.InvertSelection)),
        new("Hide Selected", () => Hide(unselected: false), View3DControls.Shortcuts(View3DAction.Hide)),
        new("Hide Unselected", () => Hide(unselected: true), View3DControls.Shortcuts(View3DAction.HideUnselected)),
        new("Reveal Hidden", Reveal, View3DControls.Shortcuts(View3DAction.Reveal)),
    ];

    // ---- the model ----

    // A new selection (names) and active object; an undo step when it changes anything.
    private bool SetSelection(IEnumerable<string> names, string? active)
    {
        var next = new HashSet<string>(names, StringComparer.Ordinal);
        if (active != null && !next.Contains(active)) active = null;
        if (next.SetEquals(_document.Selected) && active == _document.Active) return false;
        Undo.RecordState(_document);
        _document.Selected.Clear();
        _document.Selected.UnionWith(next);
        _document.Active = active;
        _version++;
        RevealInOutliner(active);
        return true;
    }

    // Everything that can be picked: visible, not locked; placed objects (no groups).
    private IEnumerable<LevelObject> Pickable() => _objects.Where(o => !o.IsGroup && !IsHidden(o) && !IsLocked(o));

    private void SelectAll() => SetSelection(Pickable().Select(o => o.Name), _document.Active ?? Pickable().FirstOrDefault()?.Name);

    private void InvertSelection()
    {
        var next = Pickable().Where(o => !IsSelected(o)).Select(o => o.Name).ToList();
        SetSelection(next, next.Contains(_document.Active ?? "") ? _document.Active : null);
    }

    private void Hide(bool unselected)
    {
        var changed = false;
        foreach (var obj in _objects)
        {
            if (obj.IsGroup || IsHidden(obj)) continue;
            if (IsSelected(obj) != unselected && _hidden.Add(obj.Name)) changed = true;
        }
        if (!changed) return;
        _version++;
        if (!unselected) SetSelection([], null);
    }

    private void Reveal()
    {
        if (_hidden.Count == 0) return;
        var shown = _hidden.Where(n => Find(n) != null).ToList();
        _hidden.Clear();
        _version++;
        SetSelection(_document.Selected.Concat(shown), _document.Active);
    }

    // Blender's click: replace, or (extend) add / make active / deselect the active one.
    private void ApplyClick(LevelObject? hit, bool extend)
    {
        _picksDone++;
        _lastPick = $"click{(extend ? " shift" : "")} -> {hit?.Name ?? "nothing"}";
        if (!extend)
        {
            if (hit == null) SetSelection([], null);
            else SetSelection([hit.Name], hit.Name);
            return;
        }
        if (hit == null) return;
        var names = new HashSet<string>(_document.Selected, StringComparer.Ordinal);
        if (!IsSelected(hit))
        {
            names.Add(hit.Name);
            SetSelection(names, hit.Name);
        }
        else if (_document.Active != hit.Name)
        {
            names.Add(hit.Name);
            SetSelection(names, hit.Name);
        }
        else
        {
            names.Remove(hit.Name);
            SetSelection(names, null);
        }
    }

    private void ApplyBox(IEnumerable<LevelObject> hits, BoxOp op)
    {
        var list = hits.Distinct().ToList();
        _picksDone++;
        _lastPick = $"box {op.ToString().ToLowerInvariant()} -> {list.Count} objects";
        var names = op == BoxOp.Set ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(_document.Selected, StringComparer.Ordinal);
        foreach (var obj in list)
        {
            if (op == BoxOp.Subtract) names.Remove(obj.Name);
            else names.Add(obj.Name);
        }
        var active = _document.Active;
        if (active == null || !names.Contains(active)) active = op == BoxOp.Subtract ? null : list.FirstOrDefault()?.Name ?? null;
        SetSelection(names, active);
    }

    // ---- input ----

    private void UpdateSelectInput()
    {
        if (_pressButton != InputCode.None)
        {
            var mouse = View.MouseViewPixels;
            if (!_boxing && _pressBox && Vector2.Distance(mouse, _pressAt) >= DragThresholdPixels) _boxing = true;
            if (Input.IsButtonDownRaw(_pressButton)) return;
            if (_boxing) _picks.Add(new PickRequest(PickKind.Box, _pressAt, mouse, _pressOp, false));
            else if (_pressClick) _picks.Add(new PickRequest(PickKind.Click, _pressAt, _pressAt, BoxOp.Set, _pressExtend));
            _pressButton = InputCode.None;
            _boxing = false;
            return;
        }
        if (!View.IsOverScene || View.IsDragging || AssetBrowser.IsOpen) return;

        var click = View3DControls.WasPressed(View3DAction.Select, out var clickButton);
        var extend = false;
        if (!click && View3DControls.WasPressed(View3DAction.SelectExtend, out clickButton)) click = extend = true;
        var box = View3DControls.WasPressed(View3DAction.SelectBox, out var boxButton);
        var op = BoxOp.Set;
        if (!box && View3DControls.WasPressed(View3DAction.SelectBoxExtend, out boxButton)) { box = true; op = BoxOp.Add; }
        if (!box && View3DControls.WasPressed(View3DAction.SelectBoxSubtract, out boxButton)) { box = true; op = BoxOp.Subtract; }
        if (!click && !box) return;
        _pressButton = click ? clickButton : boxButton;
        _pressAt = View.MouseViewPixels;
        _pressClick = click;
        _pressExtend = extend;
        _pressBox = box;
        _pressOp = op;
        _boxing = false;
    }

    private void DrawBox()
    {
        if (_boxing) View.DrawSelectBox(_pressAt, View.MouseViewPixels);
    }

    private void CancelPicks()
    {
        _picks.Clear();
        if (_inFlight is { } inFlight) _inFlight = inFlight with { Retries = -1 };
    }

    // ---- picking ----

    private bool PicksOnGpu => !View.PicksThrough && View3D.CanSelectMeshes;
    private Vector2 ViewPixelSize => new(View.ViewPixels.X, View.ViewPixels.Y);

    private void UpdatePicking()
    {
        if (_inFlight is { } inFlight)
        {
            if (!View.TryTakeSelect(out var ids)) return;
            _inFlight = null;
            if (inFlight.Retries < 0) { }
            else if (ids != null) Resolve(inFlight, ids);
            else if (inFlight.Retries < MaxPickRetries) _picks.Insert(0, inFlight with { Retries = inFlight.Retries + 1 });
            else _lastPick = "failed (no read back)";
        }
        if (_picks.Count == 0) return;
        var request = _picks[0];
        _picks.RemoveAt(0);

        if (!PicksOnGpu)
        {
            ResolveProjected(request);
            return;
        }
        var region = request.Kind == PickKind.Click
            ? MeshPick.Region(request.A, PickRadius, ViewPixelSize)
            : BoxRegion(request.A, request.B);
        if (!View.BeginSelect(region))
        {
            if (request.Kind == PickKind.Click) ApplyClick(null, request.Extend);
            else ApplyBox([], request.Op);
            return;
        }
        DrawSelectPass();
        View.EndSelect();
        _inFlight = request;
    }

    private void DrawSelectPass()
    {
        for (var index = 0; index < _objects.Count; index++)
        {
            var obj = _objects[index];
            if (obj.IsGroup || IsHidden(obj) || IsLocked(obj)) continue;
            if (MeshOf(obj) is not { } mesh) continue;
            View.DrawSelectMesh(mesh.RenderMesh, mesh.Indices.Length, 0, obj.Matrix, SelectId3D.Make(MeshKind, index));
        }
        View.DrawSelectFaces(_pickFaces, SelectId3D.Base(FaceKind), writeIds: true);
        View.DrawSelectLines(_pickLines, PickLineWidth, SelectId3D.Base(LineKind));
        View.DrawSelectPoints(_pickPoints, PickDot, SelectId3D.Base(PointKind));
    }

    private static RectInt BoxRegion(Vector2 a, Vector2 b)
    {
        var min = Vector2.Min(a, b);
        var max = Vector2.Max(a, b);
        var x0 = (int)MathF.Floor(min.X);
        var y0 = (int)MathF.Floor(min.Y);
        var x1 = Math.Max((int)MathF.Ceiling(max.X), x0 + 1);
        var y1 = Math.Max((int)MathF.Ceiling(max.Y), y0 + 1);
        return new RectInt(x0, y0, x1 - x0, y1 - y0);
    }

    private LevelObject? Owner(uint id)
    {
        if (id == 0) return null;
        var index = SelectId3D.Index(id);
        var objectIndex = SelectId3D.Kind(id) switch
        {
            MeshKind or FaceKind => index,
            LineKind => (uint)index < (uint)_pickLineOwners.Length ? _pickLineOwners[index] : -1,
            PointKind => (uint)index < (uint)_pickPointOwners.Length ? _pickPointOwners[index] : -1,
            _ => -1,
        };
        return (uint)objectIndex < (uint)_objects.Count ? _objects[objectIndex] : null;
    }

    private void Resolve(PickRequest request, SelectIds3D ids)
    {
        if (request.Kind == PickKind.Click)
        {
            // A line or a dot close to the cursor wins over the surface under it (an empty in
            // front of a wall), then the surface, then anything within the pick radius.
            var id = ids.Nearest(request.A, NearLinePixels * View3D.PixelSize, (1 << LineKind) | (1 << PointKind));
            if (id == 0) id = ids.At((int)request.A.X, (int)request.A.Y);
            if (id == 0) id = ids.Nearest(request.A, PickRadius, (1 << MeshKind) | (1 << LineKind) | (1 << PointKind) | (1 << FaceKind));
            ApplyClick(Owner(id), request.Extend);
            return;
        }
        var found = new HashSet<uint>();
        ids.Collect(found);
        var hits = new List<LevelObject>();
        foreach (var id in found)
            if (Owner(id) is { } obj) hits.Add(obj);
        ApplyBox(hits.OrderBy(o => _indexOf.GetValueOrDefault(o)), request.Op);
    }

    // X-ray: by origins.
    private void ResolveProjected(PickRequest request)
    {
        if (request.Kind == PickKind.Click)
        {
            LevelObject? best = null;
            var bestDistance = PickRadius * PickRadius;
            foreach (var obj in Pickable())
            {
                if (!View.Project(obj.Position, out var p)) continue;
                var d = Vector2.DistanceSquared(p, request.A);
                if (d > bestDistance) continue;
                bestDistance = d;
                best = obj;
            }
            best ??= RayPick(request.A);
            ApplyClick(best, request.Extend);
            return;
        }
        var min = Vector2.Min(request.A, request.B);
        var max = Vector2.Max(request.A, request.B);
        var hits = new List<LevelObject>();
        foreach (var obj in Pickable())
            if (View.Project(obj.Position, out var p) && p.X >= min.X && p.Y >= min.Y && p.X <= max.X && p.Y <= max.Y)
                hits.Add(obj);
        ApplyBox(hits, request.Op);
    }

    // The nearest placed mesh or entity a ray from a view pixel hits (its triangles), else null.
    private LevelObject? RayPick(Vector2 pixel) => RayHit(pixel, out _, out _, pickableOnly: true);

    // The nearest hit of the ray through a view pixel on the placed meshes and entities.
    private LevelObject? RayHit(Vector2 pixel, out Vector3 point, out Vector3 normal, bool pickableOnly = false)
    {
        var (origin, direction) = View.TransformView.Ray(pixel);
        return RayHit(origin, Vector3.Normalize(direction), out point, out normal, pickableOnly);
    }

    private LevelObject? RayHit(Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 normal, bool pickableOnly)
    {
        LevelObject? best = null;
        var bestDistance = float.MaxValue;
        point = default;
        normal = Vector3.UnitY;
        foreach (var obj in _objects)
        {
            if (obj.IsGroup || IsHidden(obj) || obj.Name == _omitObject || pickableOnly && IsLocked(obj)) continue;
            if (RenderGeometry(obj) is not { } mesh) continue;
            var (positions, indices, min, max) = mesh;
            var matrix = obj.Matrix;
            var (worldMin, worldMax) = LevelEdit.Bounds(min, max, matrix);
            if (!LevelEdit.RayBox(origin, direction, worldMin, worldMax, out var enter) || enter > bestDistance) continue;
            if (!Matrix4x4.Invert(matrix, out var inverse)) continue;
            // In the piece's own space: the ray moved by the inverse, its length kept as the scale.
            var localOrigin = Vector3.Transform(origin, inverse);
            var localDirection = Vector3.TransformNormal(direction, inverse);
            var scale = localDirection.Length();
            if (scale < 1e-9f) continue;
            if (!LevelEdit.RayTriangles(localOrigin, localDirection / scale, positions, indices, out var localDistance, out var localNormal)) continue;
            var distance = localDistance / scale;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = obj;
            point = origin + direction * distance;
            Matrix4x4.Invert(matrix, out var inv);
            normal = Vector3.Normalize(Vector3.TransformNormal(localNormal, Matrix4x4.Transpose(inv)));
        }
        return best;
    }
}
