//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The paint modes' selection mask (UV paint 4 and weight paint 5, one toggle for both): with
//  faces selected (in 1 / 2 / 3, before painting) the brushes paint only them; with none
//  selected, every face that shows, as without the mask. Hidden faces are never painted.
//
//    toggle      M in either paint mode (MeshMerge's key in the select modes, inert while
//                painting: taken here first), the Mask toggle in the UV PAINT and WEIGHT PAINT
//                panels; on until turned off, kept in the editor's settings (`view_3d
//                paint_mask`, Editor3DViewSettings.PaintMask). Toggling logs what it means now.
//    active      on and a face selected: the faces outside it (MeshPaint.OutsideMask) go to the
//                models (MeshPaint, MeshWeightPaint) as masked: shown, in the way of what is
//                behind them, sampled, never painted.
//    shown       while active the surface draws the faces outside the mask dark
//                (MeshEditSurface.SetMasked, a flag on each of their corners): Material's colours
//                at MeshEditSurface.MaskShade, the tone view and the heat map dark and striped
//                (the weight3d shader), under the wire too; so where the brush lands is always
//                in sight. No mask (off, or nothing selected): the surface exactly as before.
//    edge        UV paint: a corner is the unit, so at a vertex shared by a selected face and one
//                outside, only the selected face's corners move (the face outside keeps its
//                tones: the mask's edge becomes a hard tone edge, nothing outside changes).
//                Weight paint: a weight is the vertex's, so the vertices of the selected faces
//                are painted, those on the mask's edge too (Blender's face selection mask); a
//                face outside sees its edge vertices' weights blend in as far as they reach.
//    fill        Shift+K takes the selected faces (or every face shown) whether the mask is on or
//                off, as before; with it on it can only ever be those.
//
//  Script verbs: `meshpaint mask on|off|toggle | expect mask on|off|active|inactive` and the same
//  for `meshweight`; `meshpaint info` / `meshweight info` and `state` say it.
//

using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    // The mask as last worked out: for which selection state and toggle, and the faces outside
    // it (null: no mask), MaskStamp moving on whenever that set changes.
    private int _maskSelectionRevision = int.MinValue;
    private int _maskFaceCount = -1;
    private bool _maskOn;
    private bool[]? _maskOutside;
    private int _maskStamp;
    private int _maskToggles;

    internal static bool PaintMaskOn => Editor3DViewSettings.PaintMask;

    // The faces outside the mask now (null: none, so every face that shows is painted).
    private bool[]? MaskOutside()
    {
        var selection = _document.BoundSelection();
        var on = Editor3DViewSettings.PaintMask;
        var faces = selection.Topology.FaceCount;
        if (on == _maskOn && selection.Revision == _maskSelectionRevision && faces == _maskFaceCount) return _maskOutside;
        _maskOn = on;
        _maskSelectionRevision = selection.Revision;
        _maskFaceCount = faces;
        var outside = on ? MeshPaint.OutsideMask(selection) : null;
        if (outside == null ? _maskOutside != null : _maskOutside == null || !outside.AsSpan().SequenceEqual(_maskOutside))
        {
            _maskOutside = outside;
            _maskStamp++;
        }
        return _maskOutside;
    }

    private int MaskStamp
    {
        get
        {
            MaskOutside();
            return _maskStamp;
        }
    }

    // On and a face selected.
    private bool MaskActive => MaskOutside() != null;

    // Before the surface prepares: the faces outside the mask drawn dark in either paint mode
    // (and not in the select modes, View, Animate or Ragdoll).
    private void SyncPaintMask() => _surface.SetMasked(IsPaintMode ? MaskOutside() : null);

    internal void SetPaintMask(bool on)
    {
        if (Editor3DViewSettings.PaintMask == on) return;
        EndStroke();
        EndWeightStroke();
        Editor3DViewSettings.PaintMask = on;
        _maskToggles++;
        Log.Info($"paint mask: {MaskText()}");
    }

    internal void TogglePaintMask() => SetPaintMask(!Editor3DViewSettings.PaintMask);

    // M in a paint mode (before the commands: M is Merge's key in the select modes).
    private void UpdatePaintMaskKey()
    {
        if (View3DControls.WasKeyPressed(View3DAction.PaintMask)) TogglePaintMask();
    }

    private string MaskText()
    {
        var selection = _document.BoundSelection();
        if (!Editor3DViewSettings.PaintMask) return "off (the brushes paint every face shown)";
        var outside = MaskOutside();
        if (outside == null) return "on, inactive (no face selected: the brushes paint every face shown)";
        var count = 0;
        foreach (var o in outside) if (o) count++;
        return $"on, active ({selection.FaceCount} selected faces painted, {count} shown outside it drawn dark)";
    }

    // The panels' row (UV PAINT and WEIGHT PAINT).
    private static void PaintMaskRow(MeshEditor editor, WidgetId id, int selected)
    {
        using (EditorInspector.BeginProperty("Mask"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            var on = Editor3DViewSettings.PaintMask;
            if (UI.Toggle(id, on, EditorStyle.Inspector.Toggle) != on) editor.TogglePaintMask();
            UI.Text(!on ? "off: every face" : selected > 0 ? $"{selected} selected faces" : "no selection: every face",
                on && selected > 0 ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary);
        }
        EditorInspector.Tooltip(id, "Selection mask (M): with faces selected (1 / 2 / 3 before painting) the brush paints only them; the faces outside are drawn dark. Off, or nothing selected: every face shown");
    }

    internal void PaintMaskInspectorRow() => PaintMaskRow(this, WidgetIds.PaintMask, _document.Selection.FaceCount);

    // `<verb> mask on|off|toggle`, `<verb> expect mask on|off|active|inactive`.
    private string? RunMaskVerb(string verb, string[] args)
    {
        if (args[1].Equals("mask", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 3)
            {
                Log.Info($"{verb}: mask {MaskText()}");
                return null;
            }
            switch (args[2].ToLowerInvariant())
            {
                case "toggle": TogglePaintMask(); return null;
                case var text when TryOnOff(text, out var on): SetPaintMask(on); return null;
            }
            return $"{verb}: mask on|off|toggle";
        }
        // expect mask ...
        var want = args[3].ToLowerInvariant();
        var isOn = Editor3DViewSettings.PaintMask;
        var active = MaskActive;
        return want switch
        {
            "on" or "1" => isOn ? null : $"{verb}: expected the mask on, is off",
            "off" or "0" => !isOn ? null : $"{verb}: expected the mask off, is on",
            "active" => active ? null : $"{verb}: expected the mask active, is {MaskText()}",
            "inactive" => !active ? null : $"{verb}: expected the mask inactive, is {MaskText()}",
            _ => $"{verb}: expect mask on|off|active|inactive",
        };
    }

    private static bool IsMaskVerb(string[] args) =>
        args.Length > 1 && (args[1].Equals("mask", StringComparison.OrdinalIgnoreCase) ||
            (args.Length > 3 && args[1].Equals("expect", StringComparison.OrdinalIgnoreCase) && args[2].Equals("mask", StringComparison.OrdinalIgnoreCase)));

    private void AppendMaskState(StringBuilder text) => text.Append($"; mask {MaskText()}");

    // `state`'s paintMask: the toggle, whether it applies, the faces either side, what is drawn.
    private System.Text.Json.Nodes.JsonObject MaskState()
    {
        var outside = MaskOutside();
        var count = 0;
        if (outside != null) foreach (var o in outside) if (o) count++;
        return new System.Text.Json.Nodes.JsonObject
        {
            ["on"] = Editor3DViewSettings.PaintMask,
            ["active"] = outside != null,
            ["selectedFaces"] = _document.Selection.FaceCount,
            ["outsideFaces"] = count,
            ["painting"] = _painting ? "uv" : _weighting ? "weight" : "none",
            ["drawn"] = _surface.ShowsMask,
            ["toggles"] = _maskToggles,
        };
    }
}
