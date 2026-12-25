//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The planes of a surface in the mesh editor (named groups of faces: MeshPlanes, docs/MeshFormat.md "Planes"):
//  the outliner's PLANES section, their colours over the surface, and the two keys.
//
//    PLANES      a row a plane, there when the mesh has some or lights its islands (`island_normals`). A click selects
//                its faces (Shift adds them), a double click or its menu renames it (the name of another one: the
//                two become one), the menu puts the selected faces into it or takes it away. The header's "+" makes
//                the selected faces a new plane, its eye shows every plane in a colour of its own (not in View,
//                nor in a mode that poses the mesh).
//    in the view while the colours show, a click selects the whole plane under the mouse, a click into a plane already
//                selected the one face; Shift and a box select faces as ever.
//    P           the selected faces are a new plane (its name is asked for in its row)
//    Shift+P     the selected faces go to the active face's plane: click a plane or some faces, Shift+click one of the
//                plane they should join
//
//  Each is one undo step and does all of MeshPlanes.Assign: border sharp, inside cleared, the plane's one colour.
//
//  Script verb (agents, tests; the same handlers):
//    meshplane list | show on|off | new [name] | join | select <name> [add] | put <name> | rename <name> <to> | remove <name> |
//        hover <name> (the mouse onto its row, scrolled to: then `click`) | expect faces <name> <n> | expect planes <n> | expect show on|off
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId PlanesEye { get; }
        public static partial WidgetId PlaneAdd { get; }
        public static partial WidgetId PlaneRename { get; }
        public static partial WidgetId PlaneMenu { get; }
    }

    private const string PlanesSection = "planes";
    private const float PlaneAlpha = 0.6f;

    private bool _showPlanes;
    private MeshFile? _planesOf;
    private List<MeshPlanes.Plane> _planes = [];
    private FaceMesh3D? _planeFaces;
    private (MeshFile? Source, int Hidden) _planeFacesOf;
    private string? _renamingPlane;
    private string _planeRenameText = "";
    private bool _planeRenameFocus;

    // Its own surface: a kit's is its items'.
    private bool HasPlanes => !IsKit && _document.SourceError == null && _document.Source.FaceCount > 0;
    private bool PlanesShown => _showPlanes && HasPlanes && CurrentMode == MeshEditorMode.Select;

    private List<MeshPlanes.Plane> Planes()
    {
        if (ReferenceEquals(_planesOf, _document.Source)) return _planes;
        _planesOf = _document.Source;
        return _planes = MeshPlanes.List(_document.Source);
    }

    private Command[] PlaneCommands() =>
    [
        new("Name Plane", () => NewPlane(), View3DControls.Shortcuts(View3DAction.NamePlane)),
        new("Join Plane", () => JoinPlane(), View3DControls.Shortcuts(View3DAction.JoinPlane)),
        new("Show Planes", () => _showPlanes = !_showPlanes),
    ];

    // ---- the view ----

    private void DrawPlanes(MeshSelection selection)
    {
        if (!PlanesShown || View.IsTransforming || Planes().Count == 0) return;
        if (!ReferenceEquals(_planeFacesOf.Source, _document.Source) || _planeFacesOf.Hidden != selection.HiddenRevision)
        {
            _planeFacesOf = (_document.Source, selection.HiddenRevision);
            BuildPlaneFaces(selection);
        }
        View.DrawFaces(_planeFaces, seeThrough: false, order: 1);
    }

    private void BuildPlaneFaces(MeshSelection selection)
    {
        var source = _document.Source;
        var faces = source.Faces.ToArray();
        var vertices = new List<FaceVertex3D>();
        var indices = new List<uint>();
        for (var p = 0; p < _planes.Count; p++)
        {
            var color = MeshPlanes.ColorOf(p) with { A = PlaneAlpha };
            foreach (var f in _planes[p].Faces)
            {
                var v = faces[f].Vertices;
                if (!MeshFile.IsFaceUsable(faces[f], source.Vertices.Count) || selection.IsFaceHidden(f)) continue;
                var first = (uint)vertices.Count;
                foreach (var index in v) vertices.Add(new FaceVertex3D(source.Vertices[index], f, color));
                for (var k = 1; k + 1 < v.Length; k++) indices.AddRange([first, first + (uint)k, first + (uint)k + 1]);
            }
        }
        if (_planeFaces != null && (indices.Count == 0 || vertices.Count > _planeFaces.VertexCapacity || indices.Count > _planeFaces.IndexCapacity)) DisposePlanes();
        if (indices.Count == 0) return;
        var vs = CollectionsMarshal.AsSpan(vertices);
        var ix = CollectionsMarshal.AsSpan(indices);
        if (_planeFaces == null) _planeFaces = FaceMesh3D.Create("mesh_plane_faces", vs, ix, vertices.Count * 2, indices.Count * 2, dynamic: true);
        else _planeFaces.Update(vs, ix);
    }

    private void DisposePlanes()
    {
        if (_planeFaces != null) MeshPreviewRenderer.Retire(_planeFaces);
        _planeFaces = null;
    }

    // A click on a face while the colours show: its whole plane, or the one face when that plane is selected already.
    private bool ClickPlane(MeshElement hit, bool extend)
    {
        if (!PlanesShown || extend || hit.Kind != MeshElementKind.Face) return false;
        if (Planes().Find(p => p.Faces.Contains(hit.Index)) is not { } plane || IsPlaneSelected(plane)) return false;
        SelectPlane(plane.Name, false, hit.Index);
        return true;
    }

    private bool IsPlaneSelected(MeshPlanes.Plane plane)
    {
        var selection = _document.BoundSelection();
        foreach (var f in plane.Faces)
            if (!selection.IsFaceSelected(f) && !selection.IsFaceHidden(f)) return false;
        return true;
    }

    private bool SelectPlane(string name, bool add, int active = -1)
    {
        if (Planes().Find(p => p.Name == name) is not { } plane) return false;
        if (CurrentMode != MeshEditorMode.Select || _document.Selection.Modes != MeshSelectModes.Face) SetModes(MeshSelectModes.Face);
        ChangeSelection(s =>
        {
            var last = active >= 0 ? active : plane.Faces[^1];
            s.Apply(MeshElementKind.Face, plane.Faces.Where(f => f != last).Append(last), add ? MeshSelectOp.Add : MeshSelectOp.Set, lastActive: true);
        });
        return true;
    }

    // ---- changes ----

    private List<int> SelectedFaces() => [.. _document.BoundSelection().SelectedFaces()];

    private string NewPlaneName()
    {
        for (var n = 1; ; n++)
            if (!Planes().Exists(p => p.Name == $"plane {n}")) return $"plane {n}";
    }

    private bool NewPlane(string? name = null)
    {
        if (!HasPlanes) return false;
        var its = name ?? NewPlaneName();
        if (!RunOp("plane", (m, s) => MeshPlanes.Assign(m, s, SelectedFaces(), its))) return false;
        if (name == null)
        {
            _closedSections.Remove(PlanesSection);
            BeginPlaneRename(its);
        }
        return true;
    }

    private bool JoinPlane()
    {
        if (!HasPlanes) return false;
        return RunOp("plane", (m, s) =>
        {
            if (s.Active.Kind != MeshElementKind.Face) return MeshOpResult.Refused("plane: Shift+click a face of the plane they should join (it is the active one)");
            var name = m.Faces.ElementAt(s.Active.Index).Plane;
            return name.Length == 0 ? MeshOpResult.Refused("plane: the active face is in no plane (P makes one)") : MeshPlanes.Assign(m, s, SelectedFaces(), name);
        });
    }

    private bool PutInPlane(string name) => HasPlanes && RunOp("plane", (m, s) => MeshPlanes.Assign(m, s, SelectedFaces(), name));

    private bool RemovePlane(string name) =>
        HasPlanes && RunOp("plane", (m, s) => Planes().Find(p => p.Name == name) is { } plane ? MeshPlanes.Assign(m, s, plane.Faces, "") : MeshOpResult.Refused($"plane: there is no `{name}`"));

    private bool RenamePlane(string name, string to) => HasPlanes && RunOp("plane", (m, s) => MeshPlanes.Rename(m, s, name, to));

    // ---- the outliner ----

    private void PlanesOutlinerUI()
    {
        if (!HasPlanes || (Planes().Count == 0 && !(_document.Source.IslandNormals > 0f))) return;
        if (Section(PlanesSection, () =>
        {
            if (EditorOutliner.HeaderButton(WidgetIds.PlaneAdd, EditorAssets.Sprites.IconAdd)) NewPlane();
            if (EditorOutliner.Eye(WidgetIds.PlanesEye, _showPlanes)) _showPlanes = !_showPlanes;
        }, empty: Planes().Count == 0))
        {
            var planes = Planes();
            for (var p = 0; p < planes.Count; p++) PlaneRow(planes[p], p);
        }
        EndSection();
        EditorInspector.Tooltip(WidgetIds.PlaneAdd, "The selected faces a new plane: its border sharp, inside it nothing (P)");
        EditorInspector.Tooltip(WidgetIds.PlanesEye, _showPlanes ? "Hide the planes' colours" : "Show each plane in a colour of its own; a click in the view then selects a whole plane");
        EndPlaneRename();
    }

    private void PlaneRow(MeshPlanes.Plane plane, int index)
    {
        var renaming = _renamingPlane == plane.Name;
        RevealIf(_revealKey != null && _revealKey == $"{PlanesSection}/{plane.Name}");
        if (!NextRow(out var ids, keep: renaming)) return;
        _rowIds[$"{PlanesSection}/{plane.Name}"] = ids;
        var row = EditorOutliner.BeginTreeRow(ids, 1, null, plane.Name, CurrentMode == MeshEditorMode.Select && IsPlaneSelected(plane), foldColumn: false,
            renaming: renaming, renameId: WidgetIds.PlaneRename, renameFocus: _planeRenameFocus, renameText: _planeRenameText);
        if (renaming)
        {
            _planeRenameFocus = false;
            _planeRenameText = row.RenameText ?? _planeRenameText;
        }
        if (_showPlanes) EditorOutliner.Icon(EditorAssets.Sprites.IconSelectFace, MeshPlanes.ColorOf(index));
        EditorOutliner.EndTreeRow(ref row);
        EditorInspector.Tooltip(ids.Row, FormattableString.Invariant($"{plane.Name}: {plane.Faces.Length} faces, {(plane.OneColour ? $"{plane.Gradient} {plane.Tone:0.###}" : $"several tones, {plane.Tone:0.##} on the whole")} (click: select, double click: rename)"));
        if (renaming)
        {
            if (row.RenameExited) CommitPlaneRename();
            return;
        }
        if (row.MenuRequested) PlaneMenu(plane.Name);
        else if (row.DoubleClicked) BeginPlaneRename(plane.Name);
        else if (row.Pressed) SelectPlane(plane.Name, Input.IsShiftDown(InputScope.All));
    }

    private void PlaneMenu(string name) =>
        UI.OpenPopupMenu(WidgetIds.PlaneMenu,
        [
            PopupMenuItem.Item("Put the selected faces here", () => PutInPlane(name)),
            PopupMenuItem.Item("Rename", () => BeginPlaneRename(name)),
            PopupMenuItem.Item("Remove (its faces stay)", () => RemovePlane(name), icon: EditorAssets.Sprites.IconDelete),
        ], EditorStyle.ContextMenu.Style);

    private void BeginPlaneRename(string name)
    {
        _renamingPlane = _planeRenameText = name;
        _revealKey = $"{PlanesSection}/{name}";
        _planeRenameFocus = true;
    }

    private void CommitPlaneRename()
    {
        if (_renamingPlane is not { } name) return;
        _renamingPlane = null;
        var to = _planeRenameText.Trim();
        if (to.Length > 0 && to != name) RenamePlane(name, to);
    }

    private void EndPlaneRename()
    {
        if (_renamingPlane == null) return;
        if (Input.WasButtonPressed(InputCode.KeyEnter, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEnter);
            CommitPlaneRename();
        }
        else if (Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            _renamingPlane = null;
        }
    }

    // ---- script verb ----

    private string? HoverPlane(string name, bool scrolled)
    {
        var key = $"{PlanesSection}/{name}";
        if (!Planes().Exists(p => p.Name == name)) return $"meshplane: no plane `{name}`";
        if (_rowIds.TryGetValue(key, out var ids) && EditorOutliner.IsInView(ids.Row)) EditorAutomation.MoveToUI(UI.GetElementWorldRect(ids.Row).Center);
        else if (scrolled) return $"meshplane: `{name}`'s row isn't in view";
        else
        {
            _closedSections.Remove(PlanesSection);
            _revealKey = key;
            EditorAutomation.Insert("frames 4", $"meshplane hover \"{name}\" scrolled");
        }
        return null;
    }

    private static MeshEditor? _planeEditor;
    private static bool _planeVerbRegistered;

    private void RegisterPlaneVerb()
    {
        _planeEditor = this;
        RegisterCornerVerb();
        if (_planeVerbRegistered) return;
        _planeVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshplane", RunPlaneVerb);
    }

    private const string PlaneUsage = "meshplane: list | show on|off | new [name] | join | select <name> [add] | put <name> | rename <name> <to> | remove <name> | hover <name> | expect faces <name> <n> | expect planes <n> | expect show on|off";

    private static string? RunPlaneVerb(string[] args)
    {
        var editor = _planeEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshplane: no mesh editor is open (open a .mesh)";
        var said = Say(args.Length > 1 ? args[1].ToLowerInvariant() : "");
        return said;

        string? Say(string verb)
        {
            switch (verb)
            {
                case "list":
                    Log.Info("meshplane: " + (editor.Planes().Count == 0 ? "none" : string.Join(", ", editor.Planes().Select(p => FormattableString.Invariant($"{p.Name} ({p.Faces.Length} faces, {p.Gradient} {p.Tone:0.###}{(p.OneColour ? "" : " on the whole")})")))));
                    return null;
                case "show" when args.Length > 2: editor._showPlanes = args[2] == "on"; return null;
                case "new": return editor.NewPlane(args.Length > 2 ? args[2] : null) ? null : $"meshplane: {editor._lastOp}";
                case "join": return editor.JoinPlane() ? null : $"meshplane: {editor._lastOp}";
                case "select" when args.Length > 2: return editor.SelectPlane(args[2], args.Length > 3) ? null : $"meshplane: no plane `{args[2]}`";
                case "put" when args.Length > 2: return editor.PutInPlane(args[2]) ? null : $"meshplane: {editor._lastOp}";
                case "rename" when args.Length > 3: return editor.RenamePlane(args[2], args[3]) ? null : $"meshplane: {editor._lastOp}";
                case "remove" when args.Length > 2: return editor.RemovePlane(args[2]) ? null : $"meshplane: {editor._lastOp}";
                case "hover" when args.Length > 2: return editor.HoverPlane(args[2], scrolled: args.Length > 3);
                case "expect" when args.Length > 4 && args[2] == "faces":
                    var count = editor.Planes().Find(p => p.Name == args[3])?.Faces.Length ?? 0;
                    return count.ToString() == args[4] ? null : $"meshplane: expected {args[4]} faces in `{args[3]}`, there are {count}";
                case "expect" when args.Length > 3 && args[2] == "planes":
                    return editor.Planes().Count.ToString() == args[3] ? null : $"meshplane: expected {args[3]} planes, there are {editor.Planes().Count}";
                case "expect" when args.Length > 3 && args[2] == "show":
                    return editor._showPlanes == (args[3] == "on") ? null : $"meshplane: expected show {args[3]}";
                default: return PlaneUsage;
            }
        }
    }
}
