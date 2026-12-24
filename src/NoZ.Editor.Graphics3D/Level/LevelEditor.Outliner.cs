//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's outliner, as the 2D scene editor's: an Environment row (its inspector
//  edits the level's settings), then the objects in file order, groups folded until opened
//  (or until the view selects something in them). A click selects the row's object alone and
//  makes it active, Ctrl or Shift+click adds or removes it; a double click on a placed mesh or
//  entity opens its mesh in context (as Tab, LevelEditor.Nested.cs), on any other row renames,
//  as F2 does on any (the name stays unique); a drag moves the selected rows before or after
//  another, or into a group (its middle); the eye hides an object in the view (not saved), the
//  lock keeps a group's objects from being picked in the view (saved: `locked=#true`). Every
//  change is one undo step. A row is its icon, its name, its eye and its lock: no asset or
//  marker kind words (its tooltip names them; a marker of no known kind is named in red).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId OutlinerRow { get; }
        public static partial WidgetId OutlinerFold { get; }
        public static partial WidgetId OutlinerEye { get; }
        public static partial WidgetId OutlinerLock { get; }
        public static partial WidgetId OutlinerRename { get; }
        public static partial WidgetId EnvironmentRow { get; }
        public static partial WidgetId AddButton { get; }
    }

    private enum DropZone { Before, After, Into }

    private static readonly ButtonStyle RowIconStyle = new()
    {
        Width = EditorStyle.Icon.Size,
        Height = EditorStyle.Control.Height,
        Background = Color.Transparent,
        ContentColor = EditorStyle.Palette.Content,
        IconSize = EditorStyle.Icon.Size,
        Resolve = (s, f) =>
        {
            if ((f & WidgetFlags.Hovered) != 0) s.Background = EditorStyle.Palette.Active;
            return s;
        },
    };

    private static readonly ButtonStyle RowIconDimStyle = RowIconStyle with { ContentColor = EditorStyle.Palette.SecondaryText };

    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly List<LevelObject> _rows = [];
    private bool _inspectEnvironment;
    private LevelObject? _renaming;
    private string _renameText = "";
    private bool _renameFocus;
    private double _lastRowClickTime;
    private LevelObject? _lastRowClick;

    // The drag of rows: the press, then (past the threshold) the drop target.
    private readonly List<LevelObject> _dragRows = [];
    private Vector2 _dragStart;
    private bool _dragging;
    private LevelObject? _dropRow;
    private DropZone _dropZone;
    private LevelObject? _deferredClick;

    public override void OutlinerUI()
    {
        Table();
        _rows.Clear();
        void AddButton()
        {
            if (EditorOutliner.HeaderButton(WidgetIds.AddButton, EditorAssets.Sprites.IconAdd))
            {
                _addAt = LevelTransform.SnapPlacement(View.GridCenter, Vector3.UnitY, _snapOn ? SnapMove : 0f);
                _addItems = AddItems();
                var rect = UI.GetElementWorldRect(WidgetIds.AddButton);
                AssetBrowser.OpenAt(WidgetIds.AddBrowser, rect);
            }
        }
        using (EditorOutliner.BeginSection("LEVEL", content: AddButton, collapsible: false))
        {
            ElementTree.BeginColumn();
            EnvironmentRowUI();
            foreach (var obj in Level.Objects)
                ObjectRowUI(obj, 0);
            ElementTree.EndColumn();
        }
        UpdateRowDrag();
        HandleRenameKeys();
    }

    // Groups holding the object open (the view selected it).
    private void RevealInOutliner(string? name)
    {
        if (Find(name) is not { } obj) return;
        for (var parent = LevelEdit.ParentOf(Level, obj); parent != null; parent = LevelEdit.ParentOf(Level, parent))
            _expanded.Add(parent.Name);
        if (!string.IsNullOrEmpty(name)) _inspectEnvironment = false;
        _revealName = obj.Name;
        _revealFrames = 3;      // rows are laid out a frame late, and opening groups moves them
    }

    private string? _revealName;
    private int _revealFrames;

    private void EnvironmentRowUI()
    {
        var id = WidgetIds.EnvironmentRow;
        RowBegin(id, _inspectEnvironment, false, false);
        EditorOutliner.NoEye();
        EditorOutliner.NoFold();
        EditorOutliner.Icon(EditorAssets.Sprites.IconPalette, EditorStyle.Palette.SecondaryText);
        EditorOutliner.Label(Level.Environment != null ? "Environment" : "Environment (none)", EditorOutliner.TextColor(_inspectEnvironment));
        if (UI.WasPressed(id))
        {
            SetSelection([], null);
            _inspectEnvironment = true;
        }
        RowEnd();
    }

    private void RowBegin(WidgetId id, bool chosen, bool dropBefore, bool dropAfter, bool dropInto = false) =>
        EditorOutliner.BeginRow(id, chosen, hoverFill: !_dragging,
            drop: dropInto ? EditorOutliner.RowDrop.Into : dropBefore ? EditorOutliner.RowDrop.Before : dropAfter ? EditorOutliner.RowDrop.After : EditorOutliner.RowDrop.None);

    private static void RowEnd() => EditorOutliner.EndRow();

    private static Sprite KindIcon(LevelObject obj) => obj.Kind switch
    {
        LevelObjectKind.Group => EditorAssets.Sprites.IconFolder,
        LevelObjectKind.Mesh => EditorAssets.Sprites.AssetIconMesh,
        LevelObjectKind.Entity => EditorAssets.Sprites.IconBounds,
        LevelObjectKind.Clip => EditorAssets.Sprites.IconClip,
        LevelObjectKind.Light => EditorAssets.Sprites.IconOpacity,
        _ => LevelMarkerKinds.Project.KindOf(obj) is { } kind ? MarkerIcon(kind) : EditorAssets.Sprites.IconMove,
    };

    private static Sprite MarkerIcon(LevelMarkerKind kind) => kind.Shape switch
    {
        LevelMarkerShape.UpArrow => EditorAssets.Sprites.IconPublish,
        LevelMarkerShape.Wall => EditorAssets.Sprites.IconStrokeJoinRound,
        LevelMarkerShape.Box => EditorAssets.Sprites.IconBounds,
        _ => EditorAssets.Sprites.IconMove,
    };

    private void ObjectRowUI(LevelObject obj, int depth)
    {
        var index = _rows.Count;
        _rows.Add(obj);
        var id = WidgetIds.OutlinerRow + index;
        var selected = _document.Selected.Contains(obj.Name);
        if (_revealFrames > 0 && obj.Name == _revealName)
        {
            EditorOutliner.ScrollIntoView(id);
            if (--_revealFrames == 0) _revealName = null;
        }
        var isTarget = _dragging && _dropRow == obj;
        var isSource = _dragging && _dragRows.Contains(obj);
        if (isSource) UI.BeginOpacity(0.35f);
        RowBegin(id, selected, isTarget && _dropZone == DropZone.Before, isTarget && _dropZone == DropZone.After, isTarget && _dropZone == DropZone.Into);

        // The eye at the row's left edge, before the indent (every outliner's): shown under the
        // mouse or while hidden, else its empty column.
        var hidden = IsHidden(obj);
        if (UI.IsHovered(id) || hidden)
        {
            if (UI.Button(WidgetIds.OutlinerEye + index, hidden ? EditorAssets.Sprites.IconHidden : EditorAssets.Sprites.IconPreview,
                    hidden ? RowIconStyle : RowIconDimStyle))
            {
                if (!_hidden.Remove(obj.Name)) _hidden.Add(obj.Name);
                _version++;
            }
        }
        else UI.Spacer(EditorStyle.Icon.Size);
        EditorOutliner.Indent(depth);
        var expanded = obj.IsGroup && _expanded.Contains(obj.Name);
        if (obj.IsGroup && obj.Children is { Count: > 0 })
        {
            if (EditorOutliner.Fold(WidgetIds.OutlinerFold + index, !expanded) && !_expanded.Remove(obj.Name)) _expanded.Add(obj.Name);
        }
        else EditorOutliner.NoFold();

        var active = _document.Active == obj.Name;
        var textColor = hidden ? EditorStyle.Palette.Disabled : active ? EditorStyle.Palette.Content
            : selected ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText;
        var marker = LevelMarkerKinds.Project.KindOf(obj);
        var unknown = marker == null && LevelMarkerKinds.Project.Family(obj) != null;       // a described marker, none of its kinds
        EditorOutliner.Icon(KindIcon(obj), active ? ActiveColor : selected ? SelectedColor : marker?.Color ?? (unknown ? MarkerProblemColor : EditorStyle.Palette.SecondaryText));

        if (_renaming == obj)
        {
            ElementTree.BeginFlex();
            if (_renameFocus) { UI.SetHot(WidgetIds.OutlinerRename); _renameFocus = false; }
            _renameText = EditorOutliner.RenameField(WidgetIds.OutlinerRename, _renameText);
            if (UI.HotExit()) CommitRename();
            ElementTree.EndFlex();
        }
        // The name alone (no asset or kind words on the row: the tooltip has them); a marker of
        // no known kind is named in the problem colour.
        else EditorOutliner.Label(obj.Name, unknown && !hidden ? MarkerProblemColor : textColor);
        if (_renaming != obj && obj.Kind is LevelObjectKind.Mesh or LevelObjectKind.Entity && obj.Asset.Length > 0)
            EditorInspector.Tooltip(id, $"{obj.Name}: {obj.Asset}" + (LevelTab.Opens(obj) ? " (double click or Tab: edit it here)" : ""));
        else if (_renaming != obj && (marker != null || unknown))
            EditorInspector.Tooltip(id, $"{obj.Name}: {marker?.Label ?? "a marker of no known kind"}");

        var hovered = UI.IsHovered(id);
        if (obj.IsGroup && (hovered || obj.Locked))
        {
            if (UI.Button(WidgetIds.OutlinerLock + index, obj.Locked ? EditorAssets.Sprites.IconLock : EditorAssets.Sprites.IconUnlock,
                    obj.Locked ? RowIconStyle : RowIconDimStyle))
            {
                Undo.Record(_document);
                obj.Locked = !obj.Locked;
                _document.MarkChanged();
                _version++;
            }
        }
        else UI.Spacer(EditorStyle.Icon.Size);

        if (UI.WasPressed(id) && _renaming != obj) RowPressed(obj);
        RowEnd();
        if (isSource) UI.EndOpacity();

        if (expanded)
            foreach (var child in obj.Children!)
                ObjectRowUI(child, depth + 1);
    }

    private void RowPressed(LevelObject obj)
    {
        var now = Time.TotalTime;
        if (_lastRowClick == obj && now - _lastRowClickTime < 0.35)
        {
            _lastRowClick = null;
            if (LevelTab.Opens(obj))
            {
                if (_document.Active != obj.Name) SetSelection([obj.Name], obj.Name);
                OpenPlacement(obj.Name);
            }
            else BeginRename(obj);
            return;
        }
        _lastRowClick = obj;
        _lastRowClickTime = now;
        _inspectEnvironment = false;
        if (Input.IsShiftDown(InputScope.All) || Input.IsCtrlDown(InputScope.All))
        {
            var names = new HashSet<string>(_document.Selected, StringComparer.Ordinal);
            if (names.Remove(obj.Name)) SetSelection(names, _document.Active == obj.Name ? null : _document.Active);
            else { names.Add(obj.Name); SetSelection(names, obj.Name); }
            _deferredClick = null;
        }
        else if (_document.Selected.Contains(obj.Name))
            _deferredClick = obj;          // a drag of the selection, or (released) this one alone
        else
        {
            SetSelection([obj.Name], obj.Name);
            _deferredClick = null;
        }
        _dragRows.Clear();
        if (_document.Selected.Contains(obj.Name))
            _dragRows.AddRange(SelectedRoots());
        if (_dragRows.Count == 0) _dragRows.Add(obj);
        _dragStart = Input.MousePosition;
    }

    // ---- rename ----

    private void BeginRename(LevelObject obj)
    {
        _renaming = obj;
        _renameText = obj.Name;
        _renameFocus = true;
        for (var parent = LevelEdit.ParentOf(Level, obj); parent != null; parent = LevelEdit.ParentOf(Level, parent))
            _expanded.Add(parent.Name);
    }

    private void CommitRename()
    {
        var obj = _renaming;
        _renaming = null;
        if (obj == null) return;
        if (!Rename(obj, _renameText) && _renameText.Trim() != obj.Name && _renameText.Trim().Length > 0)
            Log.Warning($"level: `{_renameText.Trim()}` is taken");
    }

    private void HandleRenameKeys()
    {
        if (_renaming == null) return;
        if (Input.WasButtonPressed(InputCode.KeyEnter, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEnter);
            CommitRename();
        }
        else if (Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            _renaming = null;
        }
    }

    // ---- drag ----

    private void UpdateRowDrag()
    {
        if (_dragRows.Count == 0)
        {
            _dragging = false;
            _dropRow = null;
            return;
        }
        if (!_dragging)
        {
            if (!Input.IsButtonDownRaw(InputCode.MouseLeft))
            {
                if (_deferredClick is { } click) SetSelection([click.Name], click.Name);
                _deferredClick = null;
                _dragRows.Clear();
                return;
            }
            if (Vector2.Distance(Input.MousePosition, _dragStart) < DragThresholdPixels) return;
            _deferredClick = null;
            _dragging = true;
        }
        if (Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All) || Input.WasButtonPressed(InputCode.MouseRight, InputScope.All))
        {
            EndRowDrag();
            return;
        }
        FindDropRow();
        if (Input.IsButtonDownRaw(InputCode.MouseLeft)) return;
        if (_dropRow != null) DropRows(_dropRow, _dropZone);
        EndRowDrag();
    }

    private void EndRowDrag()
    {
        _dragging = false;
        _dragRows.Clear();
        _dropRow = null;
        _deferredClick = null;
    }

    private void FindDropRow()
    {
        _dropRow = null;
        var mouse = UI.MouseWorldPosition;
        for (var i = 0; i < _rows.Count; i++)
        {
            var rect = UI.GetElementWorldRect(WidgetIds.OutlinerRow + i);
            if (rect.Width <= 0 || mouse.Y < rect.Y || mouse.Y >= rect.Bottom) continue;
            var row = _rows[i];
            if (_dragRows.Contains(row)) return;
            var t = (mouse.Y - rect.Y) / rect.Height;
            _dropZone = row.IsGroup ? t < 0.33f ? DropZone.Before : t > 0.67f ? DropZone.After : DropZone.Into
                : t < 0.5f ? DropZone.Before : DropZone.After;
            _dropRow = row;
            return;
        }
    }

    // The dragged rows before, after or into a row's object: one undo step.
    private void DropRows(LevelObject target, DropZone zone)
    {
        var moving = _dragRows.Where(r => r != target && !(r.IsGroup && LevelEdit.IsInside(r, target))).ToList();
        if (moving.Count == 0) return;
        List<LevelObject> into;
        LevelObject? before;
        if (zone == DropZone.Into && target.IsGroup)
        {
            into = target.Children ??= [];
            before = null;
            _expanded.Add(target.Name);
        }
        else
        {
            into = LevelEdit.ListOf(Level, target) ?? Level.Objects;
            var at = into.IndexOf(target) + (zone == DropZone.After ? 1 : 0);
            before = null;
            for (var i = at; i < into.Count; i++)
                if (!moving.Contains(into[i])) { before = into[i]; break; }
        }
        Undo.Record(_document);
        if (!LevelEdit.Move(Level, moving, into, before))
        {
            Undo.Cancel();
            return;
        }
        _document.MarkChanged();
        _version++;
    }
}
