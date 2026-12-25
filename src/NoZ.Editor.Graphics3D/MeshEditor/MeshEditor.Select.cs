//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Selection in the native mesh editor, Blender's edit mode (the model: MeshSelection):
//
//    input       a left press over the view (View3DControls: Select / SelectExtend for a click,
//                SelectBox / SelectBoxExtend / SelectBoxSubtract for a drag) becomes a box once
//                it moves DragThresholdPixels, else a click on release. A click picks what
//                Blender's click does (MeshPick, below: the nearest element within 75 px times
//                View3D.PixelSize, faces then edges then vertices narrowing the distance,
//                the vertex winning over the edge over the face) and replaces the selection, or
//                with Shift toggles it (an unselected element is selected and made active, a
//                selected one made active, the active one deselected); a click on nothing
//                deselects all.
//                A box (drawn dashed) makes a new selection, adds to it (Shift) or subtracts (Ctrl).
//    picking     what can be picked is what shows. Without X-ray (View3D.PickPath GpuPass; in
//                Wireframe too, X-ray off): a selection pass on the GPU (View3D.BeginSelect,
//                MeshEditOverlay.DrawSelect: the faces' depth, the edges' and vertices' ids at
//                their drawn sizes and depth offset) over the click's square or the box, read
//                back a frame or two later (a click's square is 151 x 151 px at pixel size 1);
//                elements behind the surface are not in it, nor those behind what is drawn
//                around it (the kit around an item or its body, the item's own body: as one
//                mesh; MeshEditor.KitContext.cs DrawSelectOccluders). With
//                X-ray (View3D.XRay, Blender's XRAY_FLAG_ENABLED: Alt+Z, the toolbar, Wireframe's
//                default; any alpha) every element can be picked, back ones too, by projecting
//                them on the CPU (Blender does the same: no depth buffer; a click by MeshPick's
//                same rules, plus its bias against selected elements and its cycling); a box:
//                vertices in the box; edges with both ends in it, else (none such) any crossing
//                it; faces by their centre. Without X-ray a box takes the vertices and faces whose
//                ids it holds, and the edges whose ids it holds with both ends inside (else any).
//                Picks queue and run one at a time, in order.
//    keys        A select all, Ctrl+A select linked: first the faces joined to the selection in
//                its gradient (any tone, MeshSelection.SelectLinkedWhere), again the whole
//                islands it touches (MeshSelection.SelectLinked), Shift+L the loop or row on from the selection, Alt+L the
//                ring or the row across (MeshSelectionLoops.cs), Alt+A deselect all, Ctrl+I invert, 1 / 2 / 3 the select mode
//                (Shift: added to or taken from the others), the toolbar's buttons the same
//                (Shift+click toggles); H hides the selection, Shift+H everything else, Alt+H
//                reveals everything hidden, selected (MeshSelection.Hide / Reveal: hidden
//                elements aren't drawn, picked or selected, nor their faces' surface). Every
//                change that changes something is an undo step (Undo.RecordState: the file is
//                not marked modified; hiding is editor state, never saved).
//
//  Script verb (window pixels, as the script's mouse steps):
//    meshselect mode vertex|edge|face[+...]           the select modes (toggle <mode>: one of them)
//    meshselect mode view | return                    View mode, and back (MeshEditor.View.cs)
//    meshselect expect mode|return view|select|paint|weight   the editor's mode, View's way back
//    meshselect vertex|edge|face <i,j,...> [add|sub]  by index (the last one active)
//    meshselect active vertex|edge|face <i>           the active element (it must be selected)
//    meshselect all|none|invert|linked|loop|ring
//    meshselect click <x> <y> [shift|ctrl]            a click there, as the mouse's
//    meshselect box <x0> <y0> <x1> <y1> [shift|ctrl]  a box
//    meshselect clickon vertex|edge|face <i> [shift]  a click where that element shows (edge middle,
//                                                     face centre): picks what is there, as a click
//    meshselect waitpick                              wait until queued picks are done
//    meshselect where vertex|edge|face <i>            logs its window pixel (edge middle, face centre)
//    meshselect facedots 0|1                          face dots in Solid / Material (face mode)
//    meshselect hide [unselected] | reveal            H / Shift+H / Alt+H
//    meshselect expect vertices|edges|faces|hidden<kind> <n> | expect active <kind> <i>|none   fails otherwise
//    meshselect info                                  logs modes, counts, hidden counts, the active
//                                                     element, lists, whether the document is modified,
//                                                     the click distance
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    public const float DragThresholdPixels = 4f;
    private const int MaxPickRetries = 3;

    private enum PickKind { Click, Box }

    private readonly record struct PickRequest(PickKind Kind, Vector2 A, Vector2 B, MeshSelectOp Op, bool Extend, int Retries = 0);

    private readonly List<PickRequest> _picks = [];
    private PickRequest? _inFlight;
    private readonly MeshPick.Cycle _cycle = new();
    private bool _faceDotsInSolid;
    private int _picksDone;
    private string _lastPick = "none";
    private static bool _warnedNoSelectShaders;

    // The press being followed: a click on release, a box once it moves.
    private InputCode _pressButton = InputCode.None;
    private Vector2 _pressAt;
    private bool _pressClick, _pressExtend, _pressBox;
    private MeshSelectOp _pressOp;
    private bool _boxing;

    private bool IsBoxing => _boxing;
    private bool IsPicking => _picks.Count > 0 || _inFlight != null;

    // ---- commands and toolbar ----

    private Command[] SelectCommands() =>
    [
        // On a kit A / Alt+A / H / Shift+H / Alt+H are its parts' (MeshEditor.KitParts.cs).
        new("Select All", () => { if (!KitSelectAll()) ChangeSelection(s => s.SelectAll()); }, View3DControls.Shortcuts(View3DAction.SelectAll)),
        new("Select Linked", () => SelectLinked(), View3DControls.Shortcuts(View3DAction.SelectLinked)),
        new("Select Loop", () => ChangeSelection(s => s.SelectLoop()), View3DControls.Shortcuts(View3DAction.SelectLoop)),
        new("Select Ring", () => ChangeSelection(s => s.SelectRing()), View3DControls.Shortcuts(View3DAction.SelectRing)),
        // In View also what is placed (an effect, prop, socket or camera: MeshEditor.Placed.cs).
        new("Deselect All", () => { if (IsViewing) ClearPicked(); if (!KitDeselect() && !IsViewing) ChangeSelection(s => s.DeselectAll()); }, View3DControls.Shortcuts(View3DAction.DeselectAll)),
        new("Invert Selection", () => ChangeSelection(s => s.Invert()), View3DControls.Shortcuts(View3DAction.InvertSelection)),
        new("Vertex Select Mode", () => SetModes(MeshSelectModes.Vertex), View3DControls.Shortcuts(View3DAction.SelectVertexMode)),
        new("Edge Select Mode", () => SetModes(MeshSelectModes.Edge), View3DControls.Shortcuts(View3DAction.SelectEdgeMode)),
        new("Face Select Mode", () => SetModes(MeshSelectModes.Face), View3DControls.Shortcuts(View3DAction.SelectFaceMode)),
        new("Toggle Vertex Select Mode", () => ToggleMode(MeshSelectModes.Vertex), View3DControls.Shortcuts(View3DAction.ToggleVertexMode)),
        new("Toggle Edge Select Mode", () => ToggleMode(MeshSelectModes.Edge), View3DControls.Shortcuts(View3DAction.ToggleEdgeMode)),
        new("Toggle Face Select Mode", () => ToggleMode(MeshSelectModes.Face), View3DControls.Shortcuts(View3DAction.ToggleFaceMode)),
        new("Hide Selected", () => { if (!KitHideSelected(false)) ChangeSelection(s => s.Hide(unselected: false)); }, View3DControls.Shortcuts(View3DAction.Hide)),
        new("Hide Unselected", () => { if (!KitHideSelected(true)) ChangeSelection(s => s.Hide(unselected: true)); }, View3DControls.Shortcuts(View3DAction.HideUnselected)),
        new("Reveal Hidden", () => { if (!KitShowAll()) ChangeSelection(s => s.Reveal()); }, View3DControls.Shortcuts(View3DAction.Reveal)),
    ];

    private View3DToolbarItem[] SelectModeItems() =>
    [
        ModeItem(WidgetIds.VertexMode, EditorAssets.Sprites.IconSelectVertex, "Vertex", MeshSelectModes.Vertex, "1"),
        ModeItem(WidgetIds.EdgeMode, EditorAssets.Sprites.IconSelectEdge, "Edge", MeshSelectModes.Edge, "2"),
        ModeItem(WidgetIds.FaceMode, EditorAssets.Sprites.IconSelectFace, "Face", MeshSelectModes.Face, "3"),
    ];

    private View3DToolbarItem ModeItem(WidgetId id, Sprite icon, string label, MeshSelectModes mode, string key) =>
        new(id, icon, label)
        {
            OnPress = () =>
            {
                if (Input.IsShiftDown(InputScope.All)) ToggleMode(mode);
                else SetModes(mode);
            },
            IsSelected = () => CurrentMode == MeshEditorMode.Select && (_document.Selection.Modes & mode) != 0,
            Tooltip = $"{label} select mode ({key}; Shift: add or remove)",
            Group = "selectmode",
        };

    // Ctrl+A (Blender's Select Linked, first delimited by colour): the faces joined to the
    // selection on its gradient, any tone (MeshSelection.SelectLinkedWhere with MeshColour.Same); pressed
    // again, when the colour adds nothing more, the whole islands it touches
    // (MeshSelection.SelectLinked). One undo step a press; inert in the paint modes (their keys
    // are the brush's) and where ChangeSelection is. What it did: "colour", "island" or null.
    private string? SelectLinked()
    {
        if (_painting || _weighting || View.IsTransforming || View.IsModal) return null;
        var faces = _document.Source.Faces.ToArray();
        string? did = null;
        ChangeSelection(s =>
        {
            if (faces.Length == s.Topology.FaceCount && s.SelectLinkedWhere((seed, f) => MeshColour.Same(faces[seed], faces[f])))
                did = "colour";
            else if (s.SelectLinked())
                did = "island";
        });
        if (did != null) Log.Info($"meshselect: linked by {did}: {_document.BoundSelection().FaceCount} faces selected");
        return did;
    }

    // Paint mode and View end with a select mode (1 / 2 / 3, as in Blender's edit mode).
    private void SetModes(MeshSelectModes modes)
    {
        // A kit: its body (or the active item or prop) edited in it (MeshEditor.KitBody.cs).
        if (KitEditPart(MeshEditorMode.Select, e => e.SetModes(modes))) return;
        LeaveView(MeshEditorMode.Select);
        SetPainting(false);
        SetWeighting(false);
        SetAnimating(false);
        SetRagdolling(false);
        ChangeSelection(s => s.SetModes(modes));
    }

    private void ToggleMode(MeshSelectModes mode)
    {
        if (KitEditPart(MeshEditorMode.Select, e => e.ToggleMode(mode))) return;
        LeaveView(MeshEditorMode.Select);
        SetPainting(false);
        SetWeighting(false);
        SetAnimating(false);
        SetRagdolling(false);
        ChangeSelection(s => s.ToggleMode(mode));
    }

    // A change made on a copy; when it changes something, an undo step (the state before) and
    // then the change.
    private bool ChangeSelection(Action<MeshSelection> change)
    {
        // View mode, Animate and Ragdoll select nothing (MeshEditor.View.cs, .AnimEdit.cs,
        // .Ragdoll.cs).
        if (IsViewing || _animating || _ragdolling) return false;
        var current = _document.BoundSelection();
        var next = current.Clone();
        change(next);
        if (next.SameAs(current)) return false;
        Undo.RecordState(_document);
        current.CopyFrom(next);
        return true;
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
            else if (_pressClick) _picks.Add(new PickRequest(PickKind.Click, _pressAt, _pressAt, MeshSelectOp.Set, _pressExtend));
            _pressButton = InputCode.None;
            _boxing = false;
            return;
        }
        if (!View.IsOverScene || View.IsDragging) return;

        // The Knife tool (MeshEditor.Tools.cs): a plain click starts a cut there; Shift / Ctrl
        // presses still select.
        if (KnifeToolChosen && View3DControls.WasPressed(View3DAction.Select, out _) && BeginKnifeAt(View.MouseViewPixels)) return;

        var click = View3DControls.WasPressed(View3DAction.Select, out var clickButton);
        var extend = false;
        if (!click && View3DControls.WasPressed(View3DAction.SelectExtend, out clickButton)) click = extend = true;
        var box = View3DControls.WasPressed(View3DAction.SelectBox, out var boxButton);
        var op = MeshSelectOp.Set;
        if (!box && View3DControls.WasPressed(View3DAction.SelectBoxExtend, out boxButton)) { box = true; op = MeshSelectOp.Add; }
        if (!box && View3DControls.WasPressed(View3DAction.SelectBoxSubtract, out boxButton)) { box = true; op = MeshSelectOp.Subtract; }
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
        // A pass in flight still completes (its buffer is the view's); its result is dropped.
        if (_inFlight is { } inFlight) _inFlight = inFlight with { Retries = -1 };
    }

    // ---- picking ----

    private void UpdatePicking(MeshSelection selection, View3DPickPath path)
    {
        if (_inFlight is { } inFlight)
        {
            if (!View.TryTakeSelect(out var ids)) return;
            _inFlight = null;
            if (inFlight.Retries < 0) { }
            else if (ids != null) Resolve(inFlight, ids, selection);
            else if (inFlight.Retries < MaxPickRetries) _picks.Insert(0, inFlight with { Retries = inFlight.Retries + 1 });
            else _lastPick = "failed (no read back)";
        }
        if (_picks.Count == 0) return;
        var request = _picks[0];
        _picks.RemoveAt(0);

        if (!View.PicksThrough && !View3D.CanSelect && !_warnedNoSelectShaders)
        {
            Log.Warning("Mesh selection: the select_* shaders aren't in the library (run the import); picking everything, as with X-ray");
            _warnedNoSelectShaders = true;
        }
        if (path == View3DPickPath.Projected)
        {
            ResolveProjected(request, selection);
            return;
        }

        var region = request.Kind == PickKind.Click
            ? MeshPick.Region(request.A, ClickRadius, ViewPixels)
            : BoxRegion(request.A, request.B);
        if (!View.BeginSelect(region))
        {
            // Outside the view: nothing there.
            if (request.Kind == PickKind.Click) ApplyClick(MeshElement.None, request.Extend);
            else ApplyBox([], request.Op);
            return;
        }
        DrawSelectOccluders();
        _overlay.DrawSelect(View, selection.Modes);
        View.EndSelect();
        _inFlight = request;
    }

    // Blender's ED_view3d_select_dist_px at this display and editor scale (View3D.PixelSize).
    private static float ClickRadius => MeshPick.Radius(View3D.PixelSize);
    private Vector2 ViewPixels => new(View.ViewPixels.X, View.ViewPixels.Y);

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

    // From the selection pass's ids.
    private void Resolve(PickRequest request, SelectIds3D ids, MeshSelection selection)
    {
        var modes = selection.Modes;
        if (request.Kind == PickKind.Click)
        {
            // Blender tests the cursor's motion on every click, whichever path picks.
            _cycle.Test(request.A, View3D.ScaleFactor);
            ApplyClick(MeshPick.FromIds(ids, request.A, ClickRadius, selection, View.ViewProjection, ViewPixels), request.Extend);
            return;
        }

        var found = new HashSet<uint>();
        ids.Collect(found);
        var hits = new List<MeshElement>();
        var edges = new List<int>();
        var min = Vector2.Min(request.A, request.B);
        var max = Vector2.Max(request.A, request.B);
        var topology = selection.Topology;
        var edgesInside = 0;
        foreach (var id in found)
        {
            var element = Element(id);
            if (element.Kind != MeshElementKind.Edge)
            {
                if (selection.IsPickable(element)) hits.Add(element);
                continue;
            }
            if ((uint)element.Index >= (uint)topology.Edges.Length || selection.IsEdgeHidden(element.Index)) continue;
            edges.Add(element.Index);
            if (EdgeInside(topology, element.Index, min, max)) edgesInside++;
        }
        // Blender: the edges wholly inside the box, or (none) every edge the box sees.
        foreach (var e in edges)
            if (edgesInside == 0 || EdgeInside(topology, e, min, max))
                hits.Add(new MeshElement(MeshElementKind.Edge, e));
        ApplyBox(hits, request.Op);
    }

    private bool EdgeInside(MeshTopology topology, int edge, Vector2 min, Vector2 max)
    {
        var (a, b) = topology.Edges[edge];
        return View.Project(topology.Positions[a], out var pa) && View.Project(topology.Positions[b], out var pb) &&
            Inside(pa, min, max) && Inside(pb, min, max);
    }

    private static bool Inside(Vector2 p, Vector2 min, Vector2 max) => p.X >= min.X && p.Y >= min.Y && p.X <= max.X && p.Y <= max.Y;

    private static MeshElement Element(uint id) =>
        id == 0 ? MeshElement.None : new MeshElement((MeshElementKind)SelectId3D.Kind(id), SelectId3D.Index(id));

    // Everything, by projection (X-ray).
    private void ResolveProjected(PickRequest request, MeshSelection selection)
    {
        var t = selection.Topology;
        var modes = selection.Modes;
        if (request.Kind == PickKind.Click)
        {
            var cycle = _cycle.Test(request.A, View3D.ScaleFactor);
            ApplyClick(MeshPick.Projected(selection, request.A, ClickRadius, View.ViewProjection, ViewPixels, cycle, _cycle), request.Extend);
            return;
        }

        var min = Vector2.Min(request.A, request.B);
        var max = Vector2.Max(request.A, request.B);
        var hits = new List<MeshElement>();
        if ((modes & MeshSelectModes.Vertex) != 0)
            for (var v = 0; v < t.VertexCount; v++)
                if (!selection.IsVertexHidden(v) && View.Project(t.Positions[v], out var p) && Inside(p, min, max))
                    hits.Add(new MeshElement(MeshElementKind.Vertex, v));
        if ((modes & MeshSelectModes.Edge) != 0)
        {
            var first = hits.Count;
            for (var e = 0; e < t.Edges.Length; e++)
                if (!selection.IsEdgeHidden(e) && EdgeInside(t, e, min, max))
                    hits.Add(new MeshElement(MeshElementKind.Edge, e));
            if (hits.Count == first)
            {
                for (var e = 0; e < t.Edges.Length; e++)
                {
                    var (a, b) = t.Edges[e];
                    if (!selection.IsEdgeHidden(e) && View.Project(t.Positions[a], out var pa) && View.Project(t.Positions[b], out var pb) && SegmentCrossesBox(pa, pb, min, max))
                        hits.Add(new MeshElement(MeshElementKind.Edge, e));
                }
            }
        }
        if ((modes & MeshSelectModes.Face) != 0)
            for (var f = 0; f < t.FaceCount; f++)
                if (selection.IsPickable(new MeshElement(MeshElementKind.Face, f)) && View.Project(t.FaceCenter(f), out var c) && Inside(c, min, max))
                    hits.Add(new MeshElement(MeshElementKind.Face, f));
        ApplyBox(hits, request.Op);
    }

    // Whether a segment touches a box (an end inside, or it crosses a side).
    private static bool SegmentCrossesBox(Vector2 a, Vector2 b, Vector2 min, Vector2 max)
    {
        if (Inside(a, min, max) || Inside(b, min, max)) return true;
        Span<Vector2> corners = [min, new(max.X, min.Y), max, new(min.X, max.Y)];
        for (var i = 0; i < 4; i++)
            if (SegmentsCross(a, b, corners[i], corners[(i + 1) % 4])) return true;
        return false;
    }

    private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        static float Cross(Vector2 o, Vector2 p, Vector2 q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Cross(c, d, a);
        var d2 = Cross(c, d, b);
        var d3 = Cross(a, b, c);
        var d4 = Cross(a, b, d);
        return ((d1 > 0) != (d2 > 0)) && ((d3 > 0) != (d4 > 0));
    }

    private void ApplyClick(MeshElement hit, bool extend)
    {
        if (!ClickPlane(hit, extend)) ChangeSelection(s => s.Click(hit, extend));
        _picksDone++;
        _lastPick = $"click {(extend ? "extend " : "")}-> {hit}";
    }

    private void ApplyBox(List<MeshElement> hits, MeshSelectOp op)
    {
        ChangeSelection(s => s.Apply(hits, op));
        _picksDone++;
        _lastPick = $"box {op.ToString().ToLowerInvariant()} -> {hits.Count} elements";
    }

    // ---- script verb ----

    private static MeshEditor? _selectEditor;
    private static bool _selectVerbRegistered;

    private void RegisterSelectVerb()
    {
        _selectEditor = this;
        if (_selectVerbRegistered) return;
        _selectVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshselect", RunSelectVerb);
    }

    private const string SelectUsage = "meshselect: mode <view|return|vertex|edge|face[+..]> | expect mode|return view|select|paint|weight | toggle <mode> | vertex|edge|face <i,j,..> [add|sub] | active <kind> <i> | all | none | invert | linked (colour, then island) | loop | ring | hide [unselected] | reveal | click <x> <y> [shift|ctrl] | box <x0> <y0> <x1> <y1> [shift|ctrl] | waitpick | where <kind> <i> | clickon <kind> <i> [shift] | facedots 0|1 | expect vertices|edges|faces <n> | expect active <kind> <i>|none | info";

    private static string? RunSelectVerb(string[] args)
    {
        var editor = _selectEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshselect: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return SelectUsage;
        // The editor's mode (View mode's verb, MeshEditor.View.cs).
        if (args[1].Equals("mode", StringComparison.OrdinalIgnoreCase) && args.Length > 2) return editor.RunModeVerb(args[2]);
        if (args[1].Equals("expect", StringComparison.OrdinalIgnoreCase) && args.Length > 2 && args[2] is "mode" or "return") return editor.ExpectMode(args);
        // View mode and Animate select nothing: a change is refused (logged, not a failure),
        // queries run.
        var query = args[1].ToLowerInvariant() is "info" or "expect" or "where" or "waitpick" or "facedots";
        if (editor.IsViewing && !query)
        {
            Log.Info($"meshselect: {args[1]} refused in View mode (1 / 2 / 3 to select)");
            return null;
        }
        if (editor._animating && !query)
        {
            Log.Info($"meshselect: {args[1]} refused in Animate (1 / 2 / 3 to select)");
            return null;
        }
        var selection = editor._document.BoundSelection();
        switch (args[1].ToLowerInvariant())
        {
            case "toggle" when args.Length > 2:
                if (!MeshSelection.TryParseModes(args[2], out var mode)) return $"meshselect: unknown mode '{args[2]}'";
                editor.ToggleMode(mode);
                return null;
            case "vertex" or "edge" or "face" when args.Length > 2:
            {
                var kind = ParseKind(args[1]);
                if (!TryParseIndices(args[2], out var indices)) return $"meshselect: bad index list '{args[2]}'";
                var op = args.Length > 3 ? args[3].ToLowerInvariant() switch { "add" => MeshSelectOp.Add, "sub" or "subtract" => MeshSelectOp.Subtract, _ => (MeshSelectOp)(-1) } : MeshSelectOp.Set;
                if ((int)op < 0) return $"meshselect: unknown option '{args[3]}' (add|sub)";
                foreach (var i in indices)
                {
                    if (!selection.IsValid(new MeshElement(kind, i))) return $"meshselect: no {args[1]} {i}";
                    if (selection.IsHidden(new MeshElement(kind, i))) return $"meshselect: {args[1]} {i} is hidden";
                }
                editor.ChangeSelection(s => s.Apply(kind, indices, op, lastActive: true));
                return null;
            }
            case "active" when args.Length > 3:
            {
                var element = new MeshElement(ParseKind(args[2]), Int(args[3]));
                if (!selection.IsSelected(element)) return $"meshselect: {element} isn't selected";
                editor.ChangeSelection(s => s.SetActive(element));
                return null;
            }
            case "all":
                editor.ChangeSelection(s => s.SelectAll());
                return null;
            case "none":
                editor.ChangeSelection(s => s.DeselectAll());
                return null;
            case "invert":
                editor.ChangeSelection(s => s.Invert());
                return null;
            case "linked":
                if (editor._painting || editor._weighting) return "meshselect: linked does nothing in the paint modes (1 / 2 / 3)";
                editor.SelectLinked();
                return null;
            case "loop":
                editor.ChangeSelection(s => s.SelectLoop());
                return null;
            case "ring":
                editor.ChangeSelection(s => s.SelectRing());
                return null;
            case "hide":
                if (args.Length > 2 && !args[2].Equals("unselected", StringComparison.OrdinalIgnoreCase)) return "meshselect: hide [unselected]";
                editor.ChangeSelection(s => s.Hide(unselected: args.Length > 2));
                return null;
            case "reveal":
                editor.ChangeSelection(s => s.Reveal());
                return null;
            case "click" when args.Length > 3:
            {
                var at = editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3])));
                var shift = HasOption(args, 4, "shift");
                if (HasOption(args, 4, "ctrl")) return null;    // Ctrl+click: Blender's shortest path, not here
                editor._picks.Add(new PickRequest(PickKind.Click, at, at, MeshSelectOp.Set, shift));
                return null;
            }
            case "box" when args.Length > 5:
            {
                var a = editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3])));
                var b = editor.View.WindowToView(new Vector2(Float(args[4]), Float(args[5])));
                var op = HasOption(args, 6, "shift") ? MeshSelectOp.Add : HasOption(args, 6, "ctrl") ? MeshSelectOp.Subtract : MeshSelectOp.Set;
                editor._picks.Add(new PickRequest(PickKind.Box, a, b, op, false));
                return null;
            }
            case "waitpick":
                if (editor.IsPicking || editor._pressButton != InputCode.None) EditorAutomation.Insert("frames 1", "meshselect waitpick");
                return null;
            case "where" or "clickon" when args.Length > 3:
            {
                var element = new MeshElement(ParseKind(args[2]), Int(args[3]));
                if (!selection.IsValid(element)) return $"meshselect: no {element}";
                var t = selection.Topology;
                var world = element.Kind switch
                {
                    MeshElementKind.Vertex => t.Positions[element.Index],
                    MeshElementKind.Edge => (t.Positions[t.Edges[element.Index].A] + t.Positions[t.Edges[element.Index].B]) * 0.5f,
                    _ => t.FaceCenter(element.Index),
                };
                if (!editor.View.Project(world, out var pixel)) return $"meshselect: {element} is behind the eye";
                if (args[1].Equals("clickon", StringComparison.OrdinalIgnoreCase))
                {
                    editor._picks.Add(new PickRequest(PickKind.Click, pixel, pixel, MeshSelectOp.Set, HasOption(args, 4, "shift")));
                    return null;
                }
                var window = editor.View.ViewToWindow(pixel);
                Log.Info(FormattableString.Invariant($"meshselect: {element} at {window.X:0.#} {window.Y:0.#}"));
                return null;
            }
            case "facedots" when args.Length > 2:
                editor._faceDotsInSolid = args[2] != "0";
                return null;
            case "expect" when args.Length > 3:
                return Expect(selection, args);
            case "info":
                Log.Info("meshselect: " + editor.ModeText() + ", " + SelectionText(selection, lists: true) + $", picks {editor._picksDone} (last {editor._lastPick}), click distance {ClickRadius:0.#} px (pixel size {View3D.PixelSize}), {(editor.View.PicksThrough ? "x-ray: projected" : View3D.CanSelect ? "gpu pass" : "no select shaders: projected")}, face dots in solid {(editor._faceDotsInSolid ? "on" : "off")}, document {(editor._document.IsModified ? "modified" : "not modified")}");
                return null;
        }
        return SelectUsage;
    }

    private static string? Expect(MeshSelection selection, string[] args)
    {
        if (args[2] == "active")
        {
            var want = args[3] == "none" ? MeshElement.None : args.Length > 4 ? new MeshElement(ParseKind(args[3]), Int(args[4])) : MeshElement.None;
            return selection.Active == want ? null : $"meshselect: expected active {want}, is {selection.Active}";
        }
        var count = args[2] switch
        {
            "vertices" => selection.VertexCount,
            "edges" => selection.EdgeCount,
            "faces" => selection.FaceCount,
            "hiddenvertices" => selection.HiddenVertexCount,
            "hiddenedges" => selection.HiddenEdgeCount,
            "hiddenfaces" => selection.HiddenFaceCount,
            _ => -1,
        };
        if (count < 0) return $"meshselect: expect vertices|edges|faces|hiddenvertices|hiddenedges|hiddenfaces <n> | active <kind> <i>|none";
        return count == Int(args[3]) ? null : $"meshselect: expected {args[3]} {args[2]}, are {count} ({SelectionText(selection, lists: true)})";
    }

    private static string SelectionText(MeshSelection selection, bool lists = false)
    {
        var text = new StringBuilder();
        text.Append($"select {MeshSelection.ModesText(selection.Modes)}, selected vertices {selection.VertexCount}/{selection.Topology.VertexCount}, edges {selection.EdgeCount}/{selection.Topology.Edges.Length}, faces {selection.FaceCount}/{selection.Topology.FaceCount}, active {selection.Active}, hidden vertices {selection.HiddenVertexCount}, edges {selection.HiddenEdgeCount}, faces {selection.HiddenFaceCount}");
        if (!lists) return text.ToString();
        Append(text, "vertices", selection.SelectedVertices());
        Append(text, "edges", selection.SelectedEdges());
        Append(text, "faces", selection.SelectedFaces());
        return text.ToString();
    }

    private static void Append(StringBuilder text, string name, IEnumerable<int> indices)
    {
        const int MaxListed = 48;
        var list = indices.Take(MaxListed + 1).ToList();
        if (list.Count == 0) return;
        text.Append($", {name} [{string.Join(',', list.Take(MaxListed))}{(list.Count > MaxListed ? ",.." : "")}]");
    }

    private static MeshElementKind ParseKind(string text) => text.ToLowerInvariant() switch
    {
        "vertex" or "vert" or "v" => MeshElementKind.Vertex,
        "edge" or "e" => MeshElementKind.Edge,
        "face" or "f" => MeshElementKind.Face,
        _ => MeshElementKind.None,
    };

    private static bool TryParseIndices(string text, out List<int> indices)
    {
        indices = [];
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return false;
            indices.Add(i);
        }
        return indices.Count > 0;
    }

    private static bool HasOption(string[] args, int from, string option)
    {
        for (var i = from; i < args.Length; i++)
            if (string.Equals(args[i], option, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static float Float(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN;
    private static int Int(string text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : -1;
}

// A click in edit mode, as Blender picks it (editmesh_select.cc: unified_findnearest and the
// EDBM_vert / edge / face_find_nearest_ex it calls; view3d_select.cc ED_view3d_select_dist_px;
// draw_select_buffer.cc DRW_select_buffer_find_nearest_to_point):
//
//    distance    SelectDistancePixels (75) times View3D.PixelSize (Blender's U.pixelsize);
//                manhattan distances in view pixels throughout, from the clicked pixel's centre.
//    order       faces, then edges, then vertices, of the modes on, each within the distance the
//                one before left: a face found leaves the edges (or vertices) the smaller of half
//                the distance and the distance to its centre, an edge found leaves the vertices
//                the smaller of half the distance and the distance to its middle (Blender: "since
//                edges select lines, we give dots advantage"). The vertex wins if one was found,
//                else the edge, else the face; nothing deselects (the caller's click).
//    GPU pass    (FromIds; no X-ray) the face is the one under the cursor's pixel; edges and
//                vertices the nearest id in square rings out from the cursor's pixel (Blender's
//                spiral: the first ring holding one; in it the nearest), taken when strictly
//                within the distance left. When nothing is taken, an edge the rings saw past that
//                distance is, else the face under the cursor. No bias, no cycling (as Blender).
//    projected   (Projected; X-ray) every visible element projected, those outside the view
//                left out and edges cut at the near plane and the view's sides: vertices by
//                their distance, edges by their nearest point, faces by their centre (the face
//                dot); a selected element counts SelectBiasPixels (5) farther, and a click where
//                the last one was (Cycle.Test: the cursor moved at most MoveThresholdPixels times
//                View3D.ScaleFactor, Blender's UI_SCALE_FAC) takes the first element after the last
//                one picked of its kind (by index) nearer than CycleThresholdPixels (3) with the
//                bias, so clicking again steps through elements on top of each other.
public static class MeshPick
{
    public const float SelectDistancePixels = 75f;      // ED_view3d_select_dist_px
    public const float SelectBiasPixels = 5f;           // FIND_NEAR_SELECT_BIAS
    public const float CycleThresholdPixels = 3f;       // FIND_NEAR_CYCLE_THRESHOLD_MIN
    public const float MoveThresholdPixels = 2f;        // U.move_threshold (WM_EVENT_CURSOR_MOTION_THRESHOLD: times UI_SCALE_FAC)

    public static float Radius(int pixelSize) => SelectDistancePixels * pixelSize;

    // The selection pass's square around a click: the distance in whole pixels, at most the view's
    // longer side (ED_view3d_backbuf_sample_size_clamp), each side of the clicked pixel.
    public static RectInt Region(Vector2 at, float radius, Vector2 viewPixels)
    {
        var r = RingRadius(radius, viewPixels);
        var x = (int)MathF.Floor(at.X);
        var y = (int)MathF.Floor(at.Y);
        return new RectInt(x - r, y - r, r * 2 + 1, r * 2 + 1);
    }

    private static int RingRadius(float distance, Vector2 viewPixels) =>
        (int)MathF.Min(MathF.Ceiling(distance), MathF.Max(viewPixels.X, viewPixels.Y));

    public static float Manhattan(Vector2 a, Vector2 b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y);

    // Blender's static "previous" state: where the last click was and, per kind, what it picked.
    public sealed class Cycle
    {
        private Vector2? _last;
        private readonly (MeshTopology? Topology, int Index)[] _previous = new (MeshTopology?, int)[4];

        // WM_cursor_test_motion_and_update: true (cycle) when the cursor is where the last test
        // was; remembers this one.
        public bool Test(Vector2 at, float scaleFactor)
        {
            var pixel = new Vector2(MathF.Floor(at.X), MathF.Floor(at.Y));
            var still = _last is { } last && Manhattan(pixel, last) <= MoveThresholdPixels * scaleFactor;
            _last = pixel;
            return still;
        }

        internal int Previous(MeshElementKind kind, MeshTopology topology)
        {
            var (t, index) = _previous[(int)kind];
            return ReferenceEquals(t, topology) && index >= 0 ? index : 0;
        }

        internal void Remember(MeshElementKind kind, MeshTopology topology, int index) => _previous[(int)kind] = (topology, index);
    }

    // A search of one kind (Blender's EDBM_*_find_nearest_ex): within `distance`, which it lowers
    // to what it found; `center` the distance to the found element's centre (faces) or middle
    // (edges); `seen` what the selection pass saw even past the distance (the fallback).
    private delegate int Finder(ref float distance, bool wantCenter, out float center, out int seen);

    private static MeshElement Unified(MeshSelectModes modes, float radius, Finder faces, Finder edges, Finder vertices)
    {
        var distance = radius;
        var margin = radius * 0.5f;
        int face = -1, edge = -1, vertex = -1, edgeSeen = -1, faceSeen = -1;
        if (distance > 0f && (modes & MeshSelectModes.Face) != 0)
        {
            var wantCenter = (modes & (MeshSelectModes.Edge | MeshSelectModes.Vertex)) != 0;
            face = faces(ref distance, wantCenter, out var center, out faceSeen);
            if (face >= 0 && wantCenter) distance = MathF.Min(margin, center);
        }
        if (distance > 0f && (modes & MeshSelectModes.Edge) != 0)
        {
            var wantCenter = (modes & MeshSelectModes.Vertex) != 0;
            edge = edges(ref distance, wantCenter, out var center, out edgeSeen);
            if (edge >= 0 && wantCenter) distance = MathF.Min(margin, center);
        }
        if (distance > 0f && (modes & MeshSelectModes.Vertex) != 0)
            vertex = vertices(ref distance, false, out _, out _);

        if (vertex >= 0) return new MeshElement(MeshElementKind.Vertex, vertex);
        if (edge >= 0) return new MeshElement(MeshElementKind.Edge, edge);
        if (face >= 0) return new MeshElement(MeshElementKind.Face, face);
        if (edgeSeen >= 0) return new MeshElement(MeshElementKind.Edge, edgeSeen);
        if (faceSeen >= 0) return new MeshElement(MeshElementKind.Face, faceSeen);
        return MeshElement.None;
    }

    // ---- the selection pass (no X-ray) ----

    public static MeshElement FromIds(SelectIds3D ids, Vector2 at, float radius, MeshSelection selection, Matrix4x4 viewProjection, Vector2 viewPixels)
    {
        var t = selection.Topology;
        var cx = (int)MathF.Floor(at.X);
        var cy = (int)MathF.Floor(at.Y);
        var point = new Vector2(cx + 0.5f, cy + 0.5f);

        int Faces(ref float distance, bool wantCenter, out float center, out int seen)
        {
            center = float.MaxValue;
            seen = Pickable(selection, ids.At(cx, cy), MeshElementKind.Face);
            if (seen < 0 || !(0f < distance)) return -1;
            distance = 0f;
            if (wantCenter && View3D.Project(viewProjection, viewPixels, t.FaceCenter(seen), out var c)) center = Manhattan(point, c);
            return seen;
        }

        int Edges(ref float distance, bool wantCenter, out float center, out int seen)
        {
            center = float.MaxValue;
            seen = Ring(ids, selection, cx, cy, RingRadius(distance, viewPixels), MeshElementKind.Edge, out var d);
            if (seen < 0) return -1;
            if (wantCenter)
            {
                var (a, b) = t.Edges[seen];
                if (View3D.ProjectSegment(viewProjection, viewPixels, t.Positions[a], t.Positions[b], out var pa, out var pb))
                    center = Manhattan(point, (pa + pb) * 0.5f);
            }
            if (!(d < distance)) return -1;
            distance = d;
            return seen;
        }

        int Vertices(ref float distance, bool wantCenter, out float center, out int seen)
        {
            center = float.MaxValue;
            seen = -1;
            var vertex = Ring(ids, selection, cx, cy, RingRadius(distance, viewPixels), MeshElementKind.Vertex, out var d);
            if (vertex < 0 || !(d < distance)) return -1;
            distance = d;
            return vertex;
        }

        return Unified(selection.Modes, radius, Faces, Edges, Vertices);
    }

    // The nearest id of a kind in square rings out from a pixel (the first ring holding one; in
    // it the nearest by manhattan distance), within `radius` rings; -1 when none.
    private static int Ring(SelectIds3D ids, MeshSelection selection, int cx, int cy, int radius, MeshElementKind kind, out int distance)
    {
        for (var r = 0; r <= radius; r++)
        {
            var best = -1;
            var bestDistance = int.MaxValue;
            void Test(int x, int y)
            {
                var index = Pickable(selection, ids.At(x, y), kind);
                if (index < 0) return;
                var d = Math.Abs(x - cx) + Math.Abs(y - cy);
                if (d >= bestDistance) return;
                bestDistance = d;
                best = index;
            }
            if (r == 0) Test(cx, cy);
            else
            {
                for (var x = cx - r; x <= cx + r; x++)
                {
                    Test(x, cy - r);
                    Test(x, cy + r);
                }
                for (var y = cy - r + 1; y < cy + r; y++)
                {
                    Test(cx - r, y);
                    Test(cx + r, y);
                }
            }
            if (best >= 0)
            {
                distance = bestDistance;
                return best;
            }
        }
        distance = 0;
        return -1;
    }

    private static int Pickable(MeshSelection selection, uint id, MeshElementKind kind)
    {
        if (id == 0 || SelectId3D.Kind(id) != (int)kind) return -1;
        var element = new MeshElement(kind, SelectId3D.Index(id));
        return selection.IsPickable(element) ? element.Index : -1;
    }

    // ---- projected (X-ray) ----

    private delegate bool Measure(int index, out float distance, out float center);

    public static MeshElement Projected(MeshSelection selection, Vector2 at, float radius, Matrix4x4 viewProjection, Vector2 viewPixels, bool cycle, Cycle state)
    {
        var t = selection.Topology;
        var point = new Vector2(MathF.Floor(at.X) + 0.5f, MathF.Floor(at.Y) + 0.5f);

        bool InView(Vector2 p) => p.X > 0f && p.X < viewPixels.X && p.Y > 0f && p.Y < viewPixels.Y;

        bool Vertex(int v, out float distance, out float center)
        {
            distance = center = float.MaxValue;
            if (!View3D.Project(viewProjection, viewPixels, t.Positions[v], out var p) || !InView(p)) return false;
            distance = center = Manhattan(point, p);
            return true;
        }

        bool Edge(int e, out float distance, out float center)
        {
            distance = center = float.MaxValue;
            var (a, b) = t.Edges[e];
            if (!View3D.ProjectSegment(viewProjection, viewPixels, t.Positions[a], t.Positions[b], out var pa, out var pb) ||
                !ClipToView(ref pa, ref pb, viewPixels))
                return false;
            distance = Manhattan(point, ClosestOnSegment(point, pa, pb));
            center = Manhattan(point, (pa + pb) * 0.5f);
            return true;
        }

        bool Face(int f, out float distance, out float center)
        {
            distance = center = float.MaxValue;
            if (!View3D.Project(viewProjection, viewPixels, t.FaceCenter(f), out var c) || !InView(c)) return false;
            distance = center = Manhattan(point, c);
            return true;
        }

        int Faces(ref float distance, bool wantCenter, out float center, out int seen)
        {
            seen = -1;
            return Nearest(selection, MeshElementKind.Face, t.FaceCount, Face, cycle, state, ref distance, out center);
        }

        int Edges(ref float distance, bool wantCenter, out float center, out int seen)
        {
            seen = -1;
            return Nearest(selection, MeshElementKind.Edge, t.Edges.Length, Edge, cycle, state, ref distance, out center);
        }

        int Vertices(ref float distance, bool wantCenter, out float center, out int seen)
        {
            seen = -1;
            return Nearest(selection, MeshElementKind.Vertex, t.VertexCount, Vertex, cycle, state, ref distance, out center);
        }

        return Unified(selection.Modes, radius, Faces, Edges, Vertices);
    }

    // findnearest*__doClosest over every element of a kind, then the hit or the cycle's hit.
    private static int Nearest(MeshSelection selection, MeshElementKind kind, int count, Measure measure, bool cycle, Cycle state,
        ref float distance, out float center)
    {
        var topology = selection.Topology;
        var previous = cycle ? state.Previous(kind, topology) : 0;
        (float Distance, float Biased, int Index, float Center) hit = (distance, distance, -1, float.MaxValue);
        var hitCycle = hit;
        for (var i = 0; i < count; i++)
        {
            var element = new MeshElement(kind, i);
            if (!selection.IsPickable(element) || !measure(i, out var d, out var c)) continue;
            var biased = selection.IsSelected(element) ? d + SelectBiasPixels : d;
            if (biased < hit.Biased) hit = (d, biased, i, c);
            if (cycle && hitCycle.Index < 0 && i > previous && biased < CycleThresholdPixels) hitCycle = (d, biased, i, c);
        }
        var found = cycle && hitCycle.Index >= 0 ? hitCycle : hit;
        state.Remember(kind, topology, found.Index);
        center = found.Center;
        if (found.Index < 0) return -1;
        if (found.Distance < distance) distance = found.Distance;
        return found.Index;
    }

    // line_point_factor_v2, clamped to the segment.
    private static Vector2 ClosestOnSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var length2 = ab.LengthSquared();
        var f = length2 > 1e-12f ? Math.Clamp(Vector2.Dot(p - a, ab) / length2, 0f, 1f) : 0f;
        return a + ab * f;
    }

    // A segment cut to the view's rectangle (Liang-Barsky; Blender's V3D_PROJ_TEST_CLIP_CONTENT);
    // false when none of it is inside.
    private static bool ClipToView(ref Vector2 a, ref Vector2 b, Vector2 viewPixels)
    {
        var d = b - a;
        float t0 = 0f, t1 = 1f;
        bool Edge(float p, float q)
        {
            if (MathF.Abs(p) < 1e-12f) return q >= 0f;
            var r = q / p;
            if (p < 0f)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }
        if (!Edge(-d.X, a.X) || !Edge(d.X, viewPixels.X - a.X) || !Edge(-d.Y, a.Y) || !Edge(d.Y, viewPixels.Y - a.Y)) return false;
        var start = a;
        a = start + d * t0;
        b = start + d * t1;
        return true;
    }
}
