//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's object edits, each one undo step (LevelEdit does the model's part):
//
//    add         Shift+A over the view opens the asset browser at the mouse (AssetBrowser.OpenAt):
//                the project's kit pieces (Level documents not exported themselves: one file
//                a piece, a library's pieces as file/piece), entity assets ([entity] in their
//                .meta) and a clip box of each kind, a marker, a light; before them the marker kinds
//                the project describes (editor.cfg [markers], LevelMarkerKinds), each by its name,
//                one that wants something solid ahead turned to what is nearest. The pick is placed where
//                the mouse was: on the placed meshes it points at (the ray in each piece's own
//                space, boxes culled first), else on the y = 0 plane; snapped (X and Z to the
//                grid; Y kept on a floor, snapped on anything else); selected and active.
//    duplicate   Shift+D (Ctrl+D): copies right after their sources with the next free names
//                (`tower` -> `tower_2`, LevelEdit.UniqueName), selected, straight into a move (one undo step with
//                it; a cancelled move leaves them in place).
//    copy        Ctrl+C: the selection as .level text on the clipboard (the system's, so it
//                pastes into another level or a text editor), remembering the active object.
//                Ctrl+V pastes it with that object's origin at the snapped point under the
//                mouse (the layout kept), Ctrl+Shift+V where it was; into the active object's
//                group; renamed to free names.
//    delete      X / Delete: the selection (a group with what it holds).
//    group       Ctrl+G: the selection into a new group, where its first object was.
//    rename      F2: the active object's name in the outliner.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId AddBrowser { get; }
    }

    private const string PiecePrefix = "piece:";
    private const string EntityPrefix = "entity:";
    private const string ClipPrefix = "clip:";
    private const string MarkerPrefix = "marker:";     // a described kind (LevelMarkerKinds)
    private const string MarkerItem = "marker";
    private const string LightItem = "light";

    private string[] _addItems = [];
    private Vector3 _addAt;
    private bool _addOpenPending;

    // The text Ctrl+C put on the clipboard and its active object (the paste's anchor).
    private static string? _copiedText;
    private static string? _copiedAnchor;

    private Command[] EditCommands() =>
    [
        new("Delete", DeleteSelected, View3DControls.Shortcuts(View3DAction.Delete)),
        new("Duplicate", Duplicate, View3DControls.Shortcuts(View3DAction.Duplicate)),
        new("Add", OpenAdd, View3DControls.Shortcuts(View3DAction.AddObject)),
        new("Copy", CopySelected, View3DControls.Shortcuts(View3DAction.CopyObjects)),
        new("Paste", () => Paste(inPlace: false), View3DControls.Shortcuts(View3DAction.PasteObjects)),
        new("Paste in Place", () => Paste(inPlace: true), View3DControls.Shortcuts(View3DAction.PasteInPlace)),
        new("Group", GroupSelected, View3DControls.Shortcuts(View3DAction.GroupObjects)),
        new("Rename", RenameActive, View3DControls.Shortcuts(View3DAction.RenameObject)),
        new("Toggle Snapping", ToggleSnap, [new KeyBinding(InputCode.KeyTab, shift: true)]),
    ];

    // ---- where things go ----

    // The point under a view pixel: on the placed meshes, else on the y = 0 plane (else in
    // front of the eye); the face's normal there.
    private Vector3 PointUnder(Vector2 pixel, out Vector3 normal)
    {
        if (RayHit(pixel, out var hit, out normal) != null) return hit;
        normal = Vector3.UnitY;
        var (origin, direction) = View.TransformView.Ray(pixel);
        if (MathF.Abs(direction.Y) > 1e-6f)
        {
            var t = -origin.Y / direction.Y;
            if (t > 0) return origin + direction * t;
        }
        return origin + Vector3.Normalize(direction) * 10f;
    }

    private Vector3 PlacementUnder(Vector2 pixel)
    {
        var point = PointUnder(pixel, out var normal);
        return LevelEdit.SnapPlacement(point, normal, _snapOn ? SnapMove : 0f);
    }

    // ---- add ----

    private void OpenAdd()
    {
        if (!View.IsOverScene) return;
        _addAt = PlacementUnder(View.MouseViewPixels);
        _addItems = AddItems();
        _addOpenPending = true;
    }

    // Shift+A arrives as a command (outside the UI pass): the browser opens in the next one.
    private void AddBrowserUI()
    {
        if (_addOpenPending)
        {
            _addOpenPending = false;
            var mouse = UI.MouseWorldPosition;
            AssetBrowser.OpenAt(WidgetIds.AddBrowser, new Rect(mouse.X, mouse.Y, 0f, 0f));
        }
        var picked = AssetBrowser.Popup(WidgetIds.AddBrowser, _addItems, AddThumbnail, AddItemName);
        if (picked != null) AddObject(picked, _addAt);
    }

    public static string[] AddItems()
    {
        var items = LevelMarkerKinds.Project.Kinds.Select(k => MarkerPrefix + k.Id).ToList();
        foreach (var document in Project.Documents.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (document.Def.Type != Level3D.Type && EntityMeta.LoadFile(document.Path + ".meta") != null)
                items.Add(EntityPrefix + document.Name);
            // A kit piece: a static .mesh not exported on its own (export = false).
            else if (document is MeshDocument mesh && !mesh.ShouldExport && LevelDocument.IsPieceMesh(mesh))
                items.Add(PiecePrefix + mesh.Name);
        }
        foreach (var kind in new[] { "solid", "clip", "playerclip", "monsterclip", "slideclip" })
            items.Add(ClipPrefix + kind);
        items.Add(MarkerItem);
        items.Add(LightItem);
        return [.. items];
    }

    private static string AddItemName(string item)
    {
        if (item.StartsWith(PiecePrefix, StringComparison.Ordinal)) return item[PiecePrefix.Length..];
        if (item.StartsWith(EntityPrefix, StringComparison.Ordinal)) return item[EntityPrefix.Length..] + "  (entity)";
        if (item.StartsWith(ClipPrefix, StringComparison.Ordinal)) return "Clip box: " + item[ClipPrefix.Length..];
        if (DescribedKind(item) is { } kind) return kind.Label;
        return item == MarkerItem ? "Marker" : item == LightItem ? "Light" : item;
    }

    private static bool AddThumbnail(string item)
    {
        if (item.StartsWith(PiecePrefix, StringComparison.Ordinal))
        {
            var asset = item[PiecePrefix.Length..];
            return Project.Find(Mesh.Type, asset)?.DrawThumbnail() == true;
        }
        if (item.StartsWith(EntityPrefix, StringComparison.Ordinal))
            return Project.Find(Mesh.Type, item[EntityPrefix.Length..])?.DrawThumbnail() == true;
        if (DescribedKind(item) is { } kind)
        {
            UI.Image(MarkerIcon(kind), EditorStyle.Control.Icon with { Color = kind.Color });
            return true;
        }
        return false;
    }

    // The project's marker kind an add item is, null for the others.
    private static LevelMarkerKind? DescribedKind(string item) =>
        item.StartsWith(MarkerPrefix, StringComparison.Ordinal) ? LevelMarkerKinds.Project.Find(item[MarkerPrefix.Length..]) : null;

    // A new object of an add item at a point (snapped already): one undo step, selected, active.
    // No yaw given: 0, or what FacingOf finds.
    private LevelObject? AddObject(string item, Vector3 at, float? yaw = null, IEnumerable<KdlProperty>? props = null)
    {
        var obj = NewObject(item);
        if (obj == null)
        {
            Log.Warning($"level: nothing to add for '{item}'");
            return null;
        }
        obj.Position = LevelEdit.RoundPosition(at);
        obj.Yaw = LevelEdit.NormalizeDegrees(yaw ?? (DescribedKind(item) is { } kind ? FacingOf(kind, obj.Position) : 0f));
        foreach (var prop in props ?? [])
        {
            obj.Props.RemoveAll(p => p.Name == prop.Name);
            obj.Props.Add(prop);
        }
        obj.Name = LevelEdit.UniqueName(obj.Name, LevelEdit.Names(Level));
        Undo.Record(_document);
        var parent = Find(_document.Active) is { } active ? LevelEdit.ParentOf(Level, active) : null;
        (parent?.Children ?? Level.Objects).Add(obj);
        _document.Selected.Clear();
        _document.Selected.Add(obj.Name);
        _document.Active = obj.Name;
        _document.MarkChanged();
        _version++;
        RevealInOutliner(obj.Name);
        Log.Info($"level: added {obj.Name} at {Vec(obj.Position)}");
        return obj;
    }

    // The yaw a new marker of a kind gets: square to the nearest solid thing in its reach when it
    // wants one ahead (LevelMarkerKind.Ahead), else 0.
    private float FacingOf(LevelMarkerKind kind, Vector3 at)
    {
        if (kind.Ahead <= 0f) return 0f;
        const int directions = 16;
        var from = at + new Vector3(0f, kind.Size.Y * 0.5f, 0f);
        var best = kind.Ahead;
        var yaw = 0f;
        for (var i = 0; i < directions; i++)
        {
            var direction = Vector3.TransformNormal(-Vector3.UnitZ, LevelFile.RotationMatrix(i * 360f / directions, null));
            if (RayHit(from, direction, out var hit, out var normal, false) == null) continue;
            var distance = Vector3.Distance(from, hit);
            if (distance >= best - 1e-3f) continue;
            best = distance;
            var into = new Vector3(normal.X, 0f, normal.Z);
            if (into.LengthSquared() < 0.25f) into = -direction;
            if (Vector3.Dot(into, direction) > 0f) into = -into;
            yaw = MathF.Round(MathF.Atan2(into.X, into.Z) * (180f / MathF.PI));        // -Z turned onto -into
        }
        return yaw;
    }

    private static LevelObject? NewObject(string item)
    {
        if (DescribedKind(item) is { } described)
            return described.NewMarker();
        if (item.StartsWith(PiecePrefix, StringComparison.Ordinal))
        {
            var asset = item[PiecePrefix.Length..];
            return new LevelObject { Kind = LevelObjectKind.Mesh, Asset = asset, Name = BaseName(asset) };
        }
        if (item.StartsWith(EntityPrefix, StringComparison.Ordinal))
        {
            var asset = item[EntityPrefix.Length..];
            return new LevelObject { Kind = LevelObjectKind.Entity, Asset = asset, Name = BaseName(asset) };
        }
        if (item.StartsWith(ClipPrefix, StringComparison.Ordinal) && LevelFile.ParseClipKind(item[ClipPrefix.Length..]) is { } kind)
            return new LevelObject { Kind = LevelObjectKind.Clip, ClipKind = kind, Name = LevelFile.ClipKindName(kind), Size = Vector3.One };
        if (item == MarkerItem)
            return new LevelObject { Kind = LevelObjectKind.Marker, Name = "marker", Size = new Vector3(0.5f) };
        if (item == LightItem)
            return new LevelObject { Kind = LevelObjectKind.Light, Name = "light", Position = Vector3.Zero };
        return null;
    }

    // A placed piece's name from its asset: without the kit's `fort_` style prefix it stays as is.
    private static string BaseName(string asset) => asset.Replace('/', '_').Replace('.', '_');

    // ---- duplicate ----

    private void Duplicate()
    {
        if (View.IsTransforming) return;
        var roots = SelectedRoots();
        if (roots.Count == 0) return;
        Undo.Record(_document);
        var copies = LevelEdit.Duplicate(Level, roots);
        var activeIndex = roots.FindIndex(r => r.Name == _document.Active);
        _document.Selected.Clear();
        foreach (var copy in copies) _document.Selected.Add(copy.Name);
        _document.Active = activeIndex >= 0 ? copies[activeIndex].Name : copies[0].Name;
        _document.MarkChanged();
        _version++;
        Table();
        Log.Info($"level: duplicated {string.Join(", ", roots.Select(r => r.Name))} as {string.Join(", ", copies.Select(c => c.Name))}");
        // Straight into a move (Blender's duplicate_move), part of this undo step.
        _xformDuplicate = true;
        if (!View.Transform.Begin(this, View3DTransformMode.Translate)) _xformDuplicate = false;
    }

    // ---- delete, group, rename ----

    private void DeleteSelected()
    {
        var roots = SelectedRoots();
        if (roots.Count == 0) return;
        Undo.Record(_document);
        LevelEdit.Remove(Level, roots);
        _document.Selected.Clear();
        _document.Active = null;
        _document.MarkChanged();
        _version++;
        Log.Info($"level: deleted {string.Join(", ", roots.Select(r => r.Name))}");
    }

    private void GroupSelected()
    {
        var roots = SelectedRoots();
        if (roots.Count == 0) return;
        Undo.Record(_document);
        var group = LevelEdit.Group(Level, roots);
        _document.Selected.Clear();
        _document.Selected.Add(group.Name);
        _document.Active = group.Name;
        _expanded.Add(group.Name);
        _document.MarkChanged();
        _version++;
    }

    private void RenameActive()
    {
        if (Find(_document.Active) is { } obj) BeginRename(obj);
    }

    // A new name (unique, not empty) for an object: one undo step unless `recorded`.
    private bool Rename(LevelObject obj, string name, bool recorded = false)
    {
        name = name.Trim();
        if (name.Length == 0 || name == obj.Name || Find(name) != null) return false;
        if (!recorded) Undo.Record(_document);
        var old = obj.Name;
        obj.Name = name;
        if (_document.Selected.Remove(old)) _document.Selected.Add(name);
        if (_document.Active == old) _document.Active = name;
        if (_hidden.Remove(old)) _hidden.Add(name);
        if (_expanded.Remove(old)) _expanded.Add(name);
        _document.MarkChanged();
        _version++;
        return true;
    }

    // ---- copy and paste ----

    private void CopySelected()
    {
        var roots = SelectedRoots();
        if (roots.Count == 0) return;
        var text = LevelEdit.CopyText(roots, Level.NewLine);
        _copiedText = text;
        _copiedAnchor = _document.Active;
        Application.Platform.SetClipboardText(text);
        Log.Info($"level: copied {roots.Count} object(s)");
    }

    private void Paste(bool inPlace)
    {
        var text = Application.Platform.GetClipboardText();
        if (string.IsNullOrWhiteSpace(text)) text = _copiedText;
        if (string.IsNullOrWhiteSpace(text)) return;
        var anchorName = text == _copiedText ? _copiedAnchor : null;
        var target = inPlace || !View.IsOverScene ? (Vector3?)null : PlacementUnder(View.MouseViewPixels);
        PasteText(text, anchorName, target);
    }

    // Pasted text: its anchor object (anchorName, else its first) at `target` (null: in place).
    private List<LevelObject>? PasteText(string text, string? anchorName, Vector3? target)
    {
        var anchor = LevelEdit.PasteAnchor(text, anchorName);
        if (anchor == null)
        {
            Log.Warning("level: the clipboard holds no level objects");
            return null;
        }
        var offset = target is { } t ? t - anchor.Position : Vector3.Zero;
        Undo.Record(_document);
        var into = Find(_document.Active) is { } active ? LevelEdit.ListOf(Level, active) ?? Level.Objects : Level.Objects;
        List<LevelObject> roots;
        LevelObject? pastedAnchor;
        try
        {
            roots = LevelEdit.Paste(Level, text, into, offset, anchor.Name, out pastedAnchor);
        }
        catch (KdlException e)
        {
            Undo.Cancel();
            Log.Warning($"level: can't paste: {e.Message}");
            return null;
        }
        _document.Selected.Clear();
        foreach (var root in roots) _document.Selected.Add(root.Name);
        _document.Active = pastedAnchor != null && roots.Contains(pastedAnchor) ? pastedAnchor.Name : roots.FirstOrDefault()?.Name;
        _document.MarkChanged();
        _version++;
        Log.Info($"level: pasted {string.Join(", ", roots.Select(r => r.Name))}{(target is { } p ? $" with {pastedAnchor?.Name} at {Vec(p)}" : " in place")}");
        return roots;
    }
}
