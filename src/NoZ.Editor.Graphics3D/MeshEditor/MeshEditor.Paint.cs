//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  UV paint mode in the native mesh editor: which palette gradient and tone the faces use,
//  painted in the view (the model and its rules: MeshPaint; the panel: MeshPaintPanel): one mode,
//  no tool settings beyond the brush.
//
//    mode        4 (View3DControls.PaintMode, the toolbar's brush button) enters it; 1 / 2 / 3
//                (or their buttons) go back to selecting. The selection isn't drawn (no tint,
//                no edge or vertex colours: the model's own colours alone); it is the mask:
//                with faces selected (in 1 / 2 / 3 before painting) the brushes paint only them
//                and the faces outside are drawn dark, with none selected every face that shows
//                (MeshEditor.PaintMask.cs: M or the panel's Mask turns it off and on, kept in
//                the settings as `view_3d paint_mask`; a corner shared with a face outside never
//                changes that face). Hidden faces (H, before or in the mode) are neither drawn
//                nor painted. The selection is kept as it is, for 1 / 2 / 3 and Fill. No
//                transform starts while painting.
//    view        the view's three shading buttons mean something else here (MeshPaintViewButtons
//                on View3D.ShadingButtons): Material (`colour`) shows the palette's colours,
//                Solid (`tone`) each corner's tone as grey, 0 black to 1 white, unlit and
//                interpolated (View3D.DrawTones: weight3d's tone view, MeshEditSurface's
//                TexCoord1.x), and Wireframe is a toggle on its own: the wire over the surface
//                (MeshEditOverlay.DrawWireOver: thin, quiet, depth-tested, posed), never in its
//                place. Shift+Z, the palette's Shading commands, the overflow menu and
//                `view3d shading` press the same buttons. Colour or tone and the wire are kept
//                in the editor's settings (`view_3d shading_mesh_paint`, `wire_over_mesh_paint`;
//                first time: colour, no wire), held on entering (View3D.HoldShading) and let go
//                on leaving, so the other modes' shading never changes.
//    brush       Soft is relative, no target tone: left drag raises the tones under it (lighter,
//                toward 1) by Strength x falloff, Ctrl+left drag lowers them (darker, toward 0;
//                Blender's brush invert). Hard is absolute (MeshPaint.DrawDab): a drag (Ctrl
//                too) takes the tones under it toward Position on the chosen gradient, Strength
//                of the way a stroke (weight paint's Draw toward Weight), and puts a face on
//                another gradient onto it at Position, as Face does. Shift+left drag smooths, S samples the gradient and
//                Position from the corner under the cursor (Blender's sample key; S never scales
//                while painting). One stroke moves a corner at most Strength x falloff from where
//                it was when the stroke began (Hard: Strength of the way to Position), clamped to 0..1 (no build-up from the dabs along
//                a drag; a new stroke over the same place moves it again). Dabs every 10 % of the
//                radius along the drag, at the cursor's pixels with the view as it was when the
//                stroke began. [ / ] make the radius a tenth smaller / larger (in view pixels), B / Shift+B set the radius / strength with the mouse (MeshBrushControl.cs; Shift+B sets
//                Position instead under the Hard, Face and Fill tools, its colour shown); the brush
//                circle follows the cursor. Strength is UV paint's own, applied squared (FeltStrength; PaintToneStrength,
//                default 0.1): weight paint's Strength is another. The brush's tool is the view's
//                tool column's (MeshEditor.Tools.cs; kept in the user's settings, for every mesh):
//                Soft | Hard | Face | Fill. Face makes the left drag (Ctrl too) Fill under the
//                brush (MeshPaint.FaceDab): every face that shows under the circle onto the chosen
//                gradient at Position, one flat colour, its neighbours untouched; Strength
//                unused. Position is Hard's, Face's and Fill's (Shift+B sets it under them).
//                Shift+drag still smooths (with the Soft or Hard chosen last), S still samples:
//                sample a face, then Face-drag, matches its colour. Face and Fill are UV paint's
//                alone: weight paint (5) has Soft / Hard of its own (WeightFalloff).
//    fill        the Fill tool: a click on a face puts its region (the faces joined to it on its
//                gradient that the brush may paint, MeshPaint.Region) on the chosen gradient at
//                Position. Shift+K (or the panel's Fill) puts the selected faces (set in 1 / 2 / 3
//                before painting), or every face that shows when none is selected, on it; it logs
//                how many. The one paint action that reads the selection, mask or not.
//    preview     a stroke's tones show live through the shaded surface (MeshEditSurface
//                SetCornerTone: only the changed corners' UVs uploaded); the document changes when
//                it ends.
//    undo        one step per stroke and per Fill (Undo.Record: the document is modified); the
//                written .mesh keeps `tone=` per face when its corners are equal and a child
//                `tone` node only when they differ, to 0.001 (MeshFace.WithColour). The
//                chosen gradient and the brush settings are the editor's (not undone, not saved).
//
//  Script verb (window pixels, as the script's mouse steps; the same code the mouse runs):
//    meshpaint mode [on|off]                          enter (default) or leave paint mode
//    meshpaint gradient <name> | position <t> | radius <px> | strength <s> | falloff soft|hard|face|fill
//                                                     (falloff: the tool column's choice, MeshEditor.Tools.cs)
//    meshpaint dab <x> <y> [radius] [strength] [raise|lower]   one dab (a click; Ctrl: lower); also `set`
//                                                     (Hard: toward Position, raise or lower alike; Face: a Face dab)
//    meshpaint stroke <x0> <y0> <x1> <y1> [raise|lower|smooth]  a drag from one point to the other (the same)
//    meshpaint sample <x> <y>                         S there
//    meshpaint fill [gradient] [tone]                 Shift+K (the chosen gradient and Position)
//    meshpaint fillat <x> <y>                         the Fill tool's click there (the face's region)
//    meshpaint where vertex|face <i>                  logs its window pixel (a face: its centre)
//    meshpaint expect tone <face> <corner> <t> [tol] | expect gradient <face> <name>
//    meshpaint expect face <face> <gradient> <t> [tol]  on that gradient, every corner at t
//    meshpaint view tone|colour | wire on|off         the Solid / Material buttons, the Wireframe toggle
//    meshpaint mask [on|off|toggle] | expect mask on|off|active|inactive   the selection mask (M)
//    meshpaint expect view tone|colour | expect wire on|off
//    meshpaint info                                   mode, view, mask, brush, faces painted, last stroke, surface
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    public const float MinBrushRadius = 2f;
    public const float MaxBrushRadius = 1000f;

    // The brush (editor state, shared by every mesh editor this session).
    internal static string PaintGradient = "";
    internal static float PaintPosition = 0.5f;
    internal static float PaintRadius = 40f;
    internal static float PaintStrength = 0.5f;          // weight paint's
    // UV paint's Strength: how far one stroke raises or lowers a tone (0..1) at full falloff.
    internal static float PaintToneStrength = 0.1f;
    // The brush's tool (Soft, Hard, Face, Fill) is the view's tool column's, kept in the user's
    // settings: PaintTool, PaintFalloff, PaintFace (MeshEditor.Tools.cs).

    private bool _painting;
    // The shading buttons while painting: the wire over, tone or colour (kept in the settings).
    private readonly MeshPaintViewButtons _paintView = MeshPaintViewButtons.UVPaint();
    private MeshPaint? _paint;
    private int _paintHiddenRevision = -1;
    private int _paintMaskStamp = -1;
    // The positions the model has: (pose revision, -1) posed, (-1, -1) rest.
    private (int Pose, int Reskins) _paintPositions = (-1, -1);

    // The stroke being dragged.
    private InputCode _strokeButton = InputCode.None;
    private MeshPaintBrush _strokeBrush;
    private bool _strokeFace;
    private bool _strokeDraw;        // the Hard tool's absolute brush (MeshPaint.DrawDab)
    private Vector2 _lastDab;
    private int _strokes, _strokeDabs, _strokeCorners, _fills;
    private long _strokeTicks;
    private string _lastPaint = "none";

    internal bool IsPainting => _painting;

    private Command[] PaintCommands() =>
    [
        new("UV Paint Mode", EnterPaint, View3DControls.Shortcuts(View3DAction.PaintMode)),
        new("Fill Gradient", () => { if (_painting) Fill(); }, View3DControls.Shortcuts(View3DAction.PaintFill)),
        new("Brush Smaller", () => { if (_painting || _weighting) SetRadius(PaintRadius * BrushStep); }, View3DControls.Shortcuts(View3DAction.BrushSmaller)),
        new("Brush Larger", () => { if (_painting || _weighting) SetRadius(PaintRadius / BrushStep); }, View3DControls.Shortcuts(View3DAction.BrushLarger)),
    ];

    private View3DToolbarItem PaintModeItem() =>
        new(WidgetIds.PaintMode, EditorAssets.Sprites.IconBrush, "Paint")
        {
            OnPress = EnterPaint,
            IsSelected = () => CurrentMode == MeshEditorMode.UVPaint,
            Tooltip = "UV paint mode (4): paint the faces' tones on their gradients",
            Group = "selectmode",
        };

    private void SetPainting(bool painting)
    {
        if (_painting == painting) return;
        if (painting && RefuseKit(MeshEditorMode.UVPaint)) return;
        // UV paint and weight paint are one mode at a time (4 leaves 5).
        if (painting)
        {
            SetWeighting(false);
            SetAnimating(false);
            SetRagdolling(false);
        }
        if (!painting)
        {
            EndStroke();
            _paintView.Leave();
        }
        _painting = painting;
        if (painting)
        {
            View.CancelModal();
            CancelPicks();
            _pressButton = InputCode.None;
            _boxing = false;
            // Colour (Material Preview) or the tones (Solid), and the wire over, as last left.
            _paintView.Enter(View);
            if (PaintGradient.Length == 0) PaintGradient = MeshPaint.PickerOrder(null, _document.Source).FirstOrDefault().Name ?? "";
        }
        HoldPose();
    }

    private static void SetRadius(float radius) => PaintRadius = Math.Clamp(radius, MinBrushRadius, MaxBrushRadius);

    // Strength as the brush applies it: squared, so the low end is fine-grained (0.1 moves 1 %
    // of the way, 0.3 9 %, 0.5 a quarter, 1 all of it); the panels and verbs keep the setting.
    internal static float FeltStrength(float strength)
    {
        strength = Math.Clamp(strength, 0f, 1f);
        return strength * strength;
    }

    // [ / ]: the radius a tenth smaller / larger (Blender's step).
    public const float BrushStep = 0.9f;

    // ---- the brush's radius and strength with the mouse (B / Shift+B, MeshBrushControl.cs) ----

    private MeshBrushControl? _brushControl;
    private MeshBrushControl BrushControl => _brushControl ??= new MeshBrushControl(View, () => _painting || _weighting);
    private bool BrushControlActive => _brushControl is { IsActive: true };

    // The mode's own strength: weight paint's or UV paint's.
    private float BrushStrength
    {
        get => _weighting ? PaintStrength : PaintToneStrength;
        set
        {
            if (_weighting) PaintStrength = Math.Clamp(value, 0f, 1f);
            else PaintToneStrength = Math.Clamp(value, 0f, 1f);
        }
    }

    // B / Shift+B over the view: the control starts at the cursor (true: it took the key).
    private bool UpdateBrushControlKeys()
    {
        if (!View.IsOverScene || View.IsDragging) return false;
        if (View3DControls.WasKeyPressed(View3DAction.BrushRadiusControl))
            return BeginBrushControl(MeshBrushControlKind.Radius, View.MouseViewPixels);
        if (View3DControls.WasKeyPressed(View3DAction.BrushStrengthControl))
            return BeginBrushControl(MeshBrushControlKind.Strength, View.MouseViewPixels);
        return false;
    }

    // What Shift+B sets here: Strength, or in UV paint with the Hard, Face or Fill tool Position
    // (the tone they put faces at, its colour shown: MeshBrushControl.cs).
    private MeshBrushControlKind ShiftBKind =>
        _painting && !_weighting && PaintTool is MeshPaintTool.Hard or MeshPaintTool.Face or MeshPaintTool.Fill
            ? MeshBrushControlKind.Position : MeshBrushControlKind.Strength;

    // kind Strength stands for Shift+B: Position where that is what it sets (ShiftBKind).
    private bool BeginBrushControl(MeshBrushControlKind kind, Vector2 at)
    {
        if (kind == MeshBrushControlKind.Radius) return BrushControl.Begin(kind, () => PaintRadius, SetRadius, at);
        if (ShiftBKind != MeshBrushControlKind.Position) return BrushControl.Begin(MeshBrushControlKind.Strength, () => BrushStrength, v => BrushStrength = v, at);
        var palette = MeshPaintPanel.Palette(_document.Source);
        var gradient = PaintGradient;
        Func<float, Color?> colourAt = t => palette != null && palette.HasStops && palette.TryGetUv(gradient, t, out var uv) ? palette.SampleTexel(uv).ToColor() : null;
        return BrushControl.Begin(MeshBrushControlKind.Position, () => PaintPosition, v => PaintPosition = MeshFile.RoundTone(Math.Clamp(v, 0f, 1f)), at, colourAt, gradient);
    }

    // Position's number by its swatch while Shift+B sets it (UI, over the view).
    private void BrushControlLabelUI()
    {
        if (_brushControl?.LabelAt is not { } at || View.ViewPixelsToParentUI(at) is not { } ui) return;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Min, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit,
                   Padding = new EdgeInsets(2f, 6f, 2f, 6f), BorderRadius = 3f,
                   Background = EditorStyle.Palette.Popup.WithAlpha(0.9f),
               } with { Margin = new EdgeInsets(MathF.Max(0f, ui.Y - 22f), MathF.Max(0f, ui.X - 20f), 0f, 0f) }))
            UI.Text(_brushControl.ValueText, EditorStyle.Text.Primary);
    }

    // The verb's part, for meshpaint and meshweight: brushcontrol radius|strength <x> <y> (strength:
    // Shift+B, so Position under UV paint's Hard / Face / Fill) | move <x> <y> [fine] [snap] |
    // confirm | cancel | expect none|radius|strength|position | expect shiftb strength|position
    // (what Shift+B sets now) | expect value <v> [tolerance] (window pixels, as the script's mouse
    // steps).
    private string? RunBrushControlVerb(string verb, string[] args)
    {
        if (!(_painting || _weighting)) return $"{verb}: not in a paint mode";
        var sub = args.Length > 2 ? args[2].ToLowerInvariant() : "";
        Vector2 At(int i) => View.WindowToView(new Vector2(Float(args[i]), Float(args[i + 1])));
        switch (sub)
        {
            case "radius" or "strength" when args.Length > 4:
                if (!BeginBrushControl(sub == "radius" ? MeshBrushControlKind.Radius : MeshBrushControlKind.Strength, At(3)))
                    return $"{verb}: brushcontrol refused (a transform or another tool is running)";
                return null;
            case "move" when args.Length > 4:
                if (!BrushControlActive) return $"{verb}: no brush control running";
                BrushControl.MoveTo(At(3), HasOption(args, 5, "fine"), HasOption(args, 5, "snap"));
                return null;
            case "confirm":
                BrushControl.Confirm();
                Log.Info($"{verb}: brush {BrushControl.Last}");
                return null;
            case "cancel":
                BrushControl.Cancel();
                Log.Info($"{verb}: brush {BrushControl.Last}");
                return null;
            case "expect" when args.Length > 3:
            {
                var now = BrushControlActive ? MeshBrushControl.KindName(BrushControl.Kind) : "none";
                var what = args[3].ToLowerInvariant();
                if (what is "none" or "radius" or "strength" or "position")
                    return now == what ? null : $"{verb}: expected brushcontrol {what}, is {now}";
                // What Shift+B sets now (running or not): strength or position.
                if (what == "shiftb" && args.Length > 4)
                {
                    var sets = MeshBrushControl.KindName(ShiftBKind);
                    return sets == args[4].ToLowerInvariant() ? null : $"{verb}: expected Shift+B to set {args[4]}, it sets {sets} (tool {PaintToolName(PaintTool)})";
                }
                if (what != "value" || args.Length < 5) return $"{verb}: brushcontrol expect none|radius|strength|position | shiftb strength|position | value <v> [tolerance]";
                var want = Float(args[4]);
                var tolerance = args.Length > 5 ? Float(args[5]) : 0.01f;
                var kind = _brushControl?.Kind ?? MeshBrushControlKind.Radius;
                var value = kind switch { MeshBrushControlKind.Radius => PaintRadius, MeshBrushControlKind.Position => PaintPosition, _ => BrushStrength };
                return MathF.Abs(value - want) <= tolerance ? null
                    : FormattableString.Invariant($"{verb}: expected brush {MeshBrushControl.KindName(kind)} {want}, is {value:0.###}");
            }
        }
        return $"{verb}: brushcontrol radius|strength <x> <y> (strength: what Shift+B sets, position under Hard / Face / Fill) | move <x> <y> [fine] [snap] | confirm | cancel | expect none|radius|strength|position | expect shiftb strength|position | expect value <v> [tolerance]";
    }

    // The model on the document as it is: made again when Source, what is hidden or the
    // selection mask changes (what is selected matters only through the mask).
    private MeshPaint Paint()
    {
        var selection = _document.BoundSelection();
        var source = _document.Source;
        var mask = MaskStamp;
        if (_paint == null || !ReferenceEquals(_paint.Source, source) || _paintHiddenRevision != selection.HiddenRevision ||
            (_paintMaskStamp != mask && !_paint.InStroke))
        {
            _paint = new MeshPaint(source, MeshPaint.HiddenFaces(selection), MaskOutside());
            _paintHiddenRevision = selection.HiddenRevision;
            _paintMaskStamp = mask;
            _paintPositions = (-1, -1);
        }
        return _paint;
    }

    // The positions the brush sees: the pose's while posed (as it is now), else rest; so a dab
    // or a sample hits the faces the view shows under the cursor.
    private MeshPaint PaintPosed()
    {
        var paint = Paint();
        if (paint.InStroke) return paint;
        if (IsPoseView)
        {
            _pose.Evaluate();
            var key = (_pose.Revision, -1);
            if (_paintPositions == key || _pose.Positions.Length != _document.Source.Vertices.Count) return paint;
            paint.SetPositions(_pose.Positions);
            _paintPositions = key;
            return paint;
        }
        if (_paintPositions == (-1, -1)) return paint;
        paint.SetPositions(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_document.Source.Vertices));
        _paintPositions = (-1, -1);
        return paint;
    }

    private MeshPaintView PaintView() =>
        new(View.ViewProjection, View.TargetPixels, View.Eye, View.Direction, View.Orbit.Perspective);

    // ---- input ----

    private void UpdatePaintInput()
    {
        if (_strokeButton != InputCode.None)
        {
            StrokeTo(View.MouseViewPixels);
            if (!Input.IsButtonDownRaw(_strokeButton)) EndStroke();
            return;
        }
        // B / Shift+B: the brush's radius or strength with the mouse (a modal of the view's).
        if (View.IsModal || UpdateBrushControlKeys()) return;
        // M: the selection mask (MeshEditor.PaintMask.cs).
        UpdatePaintMaskKey();
        // Pose view's keys (painting doesn't stop it): Space plays / pauses, Escape rests.
        if (IsPoseView) UpdatePoseInput();
        if (!View.IsOverScene || View.IsDragging) return;
        // S samples (consumed here, before the commands, so it never starts a Scale).
        if (View3DControls.WasKeyPressed(View3DAction.PaintSampleKey))
        {
            Sample(View.MouseViewPixels);
            Log.Info($"UV paint: {_lastPaint}");
        }
        // The Fill tool: a click (Ctrl too) fills the region under it (MeshEditor.Tools.cs).
        else if (PaintTool == MeshPaintTool.Fill && (View3DControls.WasPressed(View3DAction.Paint, out _) || View3DControls.WasPressed(View3DAction.PaintLower, out _)))
            FillAt(View.MouseViewPixels);
        else if (View3DControls.WasPressed(View3DAction.Paint, out var button))
            BeginStroke(MeshPaintBrush.Raise, View.MouseViewPixels, button);
        else if (View3DControls.WasPressed(View3DAction.PaintLower, out button))
            BeginStroke(MeshPaintBrush.Lower, View.MouseViewPixels, button);
        else if (View3DControls.WasPressed(View3DAction.PaintSmooth, out button))
            BeginStroke(MeshPaintBrush.Smooth, View.MouseViewPixels, button);
    }

    // ---- the stroke (mouse and verb) ----

    private void BeginStroke(MeshPaintBrush brush, Vector2 at, InputCode button = InputCode.None)
    {
        EndStroke();
        var face = brush != MeshPaintBrush.Smooth && PaintFace;
        // Hard: absolute, toward Position on the gradient (Ctrl too: no lowering).
        var draw = brush != MeshPaintBrush.Smooth && PaintTool == MeshPaintTool.Hard;
        if ((face || draw) && PaintGradient.Length == 0)
        {
            _lastPaint = $"{(face ? "face" : "draw")} stroke: no gradient chosen";
            Log.Info($"UV paint: {_lastPaint}");
            return;
        }
        var paint = PaintPosed();
        paint.BeginStroke(PaintView());
        _strokeBrush = brush;
        _strokeFace = face;
        _strokeDraw = draw;
        _strokeButton = button;
        _strokeDabs = 0;
        _strokeCorners = 0;
        _strokeTicks = 0;
        _lastDab = at;
        Dab(at, MeshPaint.Spacing);
    }

    // Dabs every Spacing x radius along the way from the last one.
    private void StrokeTo(Vector2 at)
    {
        if (_paint is not { InStroke: true }) return;
        var spacing = MathF.Max(1f, PaintRadius * MeshPaint.Spacing);
        var distance = Vector2.Distance(_lastDab, at);
        if (distance < spacing) return;
        var direction = (at - _lastDab) / distance;
        while (distance >= spacing)
        {
            _lastDab += direction * spacing;
            distance -= spacing;
            Dab(_lastDab, MeshPaint.Spacing);
        }
    }

    private void Dab(Vector2 at, float step)
    {
        var paint = _paint!;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_strokeFace) paint.FaceDab(at, PaintRadius, PaintGradient, PaintPosition);
        else if (_strokeDraw) paint.DrawDab(at, PaintRadius, FeltStrength(PaintToneStrength), PaintGradient, PaintPosition);
        else paint.Dab(at, PaintRadius, FeltStrength(PaintToneStrength), PaintFalloff, _strokeBrush, step);
        _strokeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
        _strokeDabs++;
        _strokeCorners += paint.Changed.Count;
        foreach (var c in paint.Changed)
        {
            var f = paint.CornerFace(c);
            _surface.SetCornerTone(f, paint.CornerIndex(c), paint.Tone(c), paint.FaceGradient(f));
        }
    }

    // One undo step, when a face changed.
    private void EndStroke()
    {
        _strokeButton = InputCode.None;
        if (_paint is not { InStroke: true } paint) return;
        var faces = paint.EndStroke();
        // The surface shows the kept tones (to 0.001).
        foreach (var f in paint.DirtyFaces)
            for (var k = 0; k < paint.FaceCornerCount(f); k++)
                _surface.SetCornerTone(f, k, paint.Tone(f, k), paint.FaceGradient(f));
        _strokes++;
        _lastPaint = $"{(_strokeFace ? "face" : _strokeDraw ? "draw" : _strokeBrush.ToString().ToLowerInvariant())} stroke: {_strokeDabs} dabs ({MeasuredMs(_strokeTicks):0.###} ms, {MeasuredMs(_strokeTicks) / Math.Max(1, _strokeDabs):0.###} ms a dab), {paint.DirtyFaces.Count} faces touched, {(faces == null ? "no change" : "one undo step")}";
        if (faces == null) return;
        Undo.Record(_document);
        _document.SetFaces(faces);
        paint.Adopt(_document.Source);
        _surface.Adopt(_document.Source);
    }

    private static double MeasuredMs(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

    private bool Sample(Vector2 at)
    {
        var sample = PaintPosed().Sample(at, PaintView());
        if (sample is not { } s)
        {
            _lastPaint = "sample: nothing under the cursor";
            return false;
        }
        if (s.Gradient.Length > 0) PaintGradient = s.Gradient;
        PaintPosition = MeshFile.RoundTone(s.Tone);
        _lastPaint = FormattableString.Invariant($"sample: face {s.Face} corner {s.Corner}: {s.Gradient} at {PaintPosition:0.###}");
        return true;
    }

    internal void FillFromPanel() => Fill();

    // The Fill tool's click: the region of the face under the cursor (the faces joined to it on
    // its gradient that the brush may paint, MeshPaint.Region) onto the chosen gradient at
    // Position; one undo step when one changes. Logs what it did.
    private bool FillAt(Vector2 at)
    {
        EndStroke();
        if (PaintGradient.Length == 0)
        {
            _lastPaint = "fill: no gradient chosen";
            Log.Info($"UV paint: {_lastPaint}");
            return false;
        }
        var paint = PaintPosed();
        if (paint.Sample(at, PaintView()) is not { } hit)
        {
            _lastPaint = "fill: no face under the cursor";
            Log.Info($"UV paint: {_lastPaint}");
            return false;
        }
        var region = paint.Region(_document.Topology, hit.Face, out var count);
        if (region == null)
        {
            _lastPaint = $"fill: face {hit.Face} can't be painted (hidden, or outside the mask)";
            Log.Info($"UV paint: {_lastPaint}");
            return false;
        }
        var faces = paint.Fill(PaintGradient, PaintPosition, region, out var filled);
        _fills++;
        _lastPaint = FormattableString.Invariant(
            $"filled the region of face {hit.Face} ({filled} faces on {(hit.Gradient.Length > 0 ? hit.Gradient : "no gradient")}) onto {PaintGradient} at {PaintPosition:0.###}{(faces == null ? ", no change" : "")}");
        Log.Info($"UV paint: {_lastPaint}");
        if (faces == null) return false;
        Undo.Record(_document);
        _document.SetFaces(faces);
        return true;
    }

    // The selected faces (none selected: every face that shows) on the chosen gradient at
    // Position: one undo step when one changes. Logs what it did.
    private bool Fill()
    {
        EndStroke();
        if (PaintGradient.Length == 0)
        {
            _lastPaint = "fill: no gradient chosen";
            Log.Info($"UV paint: {_lastPaint}");
            return false;
        }
        var paint = Paint();
        var selected = MeshPaint.SelectedFaces(_document.BoundSelection());
        var faces = paint.Fill(PaintGradient, PaintPosition, selected, out var filled);
        _fills++;
        _lastPaint = FormattableString.Invariant(
            $"filled {filled} faces ({(selected != null ? "the selected" : "none selected: every face shown")}) onto {PaintGradient} at {PaintPosition:0.###}{(faces == null ? ", no change" : "")}");
        Log.Info($"UV paint: {_lastPaint}");
        if (faces == null) return false;
        Undo.Record(_document);
        _document.SetFaces(faces);
        return true;
    }

    // ---- drawing ----

    private static readonly Color BrushColor = new(1f, 1f, 1f, 0.9f);
    private static readonly Color BrushShadow = new(0f, 0f, 0f, 0.55f);
    private const int BrushSegments = 64;

    // Blender's brush circle: the radius around the cursor, white over a dark outline.
    private void DrawBrush()
    {
        // The Fill tool is a click, not a brush: no circle.
        if (_painting && !_weighting && PaintTool == MeshPaintTool.Fill) return;
        if (!(_painting || _weighting) || BrushControlActive || (!View.IsOverScene && _strokeButton == InputCode.None && _weightButton == InputCode.None)) return;
        var at = View.MouseViewPixels;
        var pixel = MathF.Max(1f, View3D.PixelSize);
        for (var pass = 0; pass < 2; pass++)
        {
            var radius = PaintRadius + (pass == 0 ? pixel : 0f);
            var previous = at + new Vector2(radius, 0f);
            for (var i = 1; i <= BrushSegments; i++)
            {
                var angle = i * MathF.Tau / BrushSegments;
                var next = at + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
                View.DrawPixelLine(previous, next, pass == 0 ? 3f * pixel : pixel, pass == 0 ? BrushShadow : BrushColor);
                previous = next;
            }
        }
    }

    // ---- script verb ----

    private static MeshEditor? _paintEditor;
    private static bool _paintVerbRegistered;

    private void RegisterPaintVerb()
    {
        _paintEditor = this;
        if (_paintVerbRegistered) return;
        _paintVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshpaint", RunPaintVerb);
        EditorAutomation.RegisterState("paintMask", () => Workspace.ActiveEditor is MeshEditor editor ? editor.MaskState() : null);
    }

    private const string PaintUsage = "meshpaint: mode [on|off] | wire on|off | view tone|colour | mask [on|off|toggle] | gradient <name> | position <t> | radius <px> | strength <s> | falloff soft|hard|face|fill | " +
        "dab|set <x> <y> [radius] [strength] [raise|lower] | stroke <x0> <y0> <x1> <y1> [raise|lower|smooth] (hard: toward position, raise or lower alike; face: face dabs) | sample <x> <y> | fill [gradient] [tone] | fillat <x> <y> | " +
        "brushcontrol radius|strength <x> <y> | brushcontrol move <x> <y> [fine] [snap] | brushcontrol confirm|cancel | brushcontrol expect none|radius|strength|position|shiftb <kind>|value <v> | where vertex|face <i> | expect wire on|off | expect view tone|colour | expect mask on|off|active|inactive | expect tone <face> <corner> <t> [tolerance] | expect gradient <face> <name> | expect face <face> <gradient> <t> [tolerance] | info";

    private static string? RunPaintVerb(string[] args)
    {
        var editor = _paintEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshpaint: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return PaintUsage;
        if (IsMaskVerb(args)) return editor.RunMaskVerb("meshpaint", args);
        if (args[1].Equals("brushcontrol", StringComparison.OrdinalIgnoreCase)) return editor.RunBrushControlVerb("meshpaint", args);
        switch (args[1].ToLowerInvariant())
        {
            case "mode":
                if (args.Length < 3 || !args[2].Equals("off", StringComparison.OrdinalIgnoreCase)) editor.EnterPaint();
                else editor.SetPainting(false);
                InsertKitVerbFrames();
                return null;
            case "gradient" when args.Length > 2:
                PaintGradient = args[2];
                return null;
            case "position" or "tone" when args.Length > 2:
                PaintPosition = Math.Clamp(Float(args[2]), 0f, 1f);
                return null;
            case "radius" when args.Length > 2:
                SetRadius(Float(args[2]));
                return null;
            case "strength" when args.Length > 2:
                PaintToneStrength = Math.Clamp(Float(args[2]), 0f, 1f);
                return null;
            case "falloff" when args.Length > 2:
                // The tool column's choice (MeshEditor.Tools.cs), kept in the settings.
                switch (args[2].ToLowerInvariant())
                {
                    case "soft": PaintTool = MeshPaintTool.Soft; return null;
                    case "hard": PaintTool = MeshPaintTool.Hard; return null;
                    case "face": PaintTool = MeshPaintTool.Face; return null;
                    case "fill": PaintTool = MeshPaintTool.Fill; return null;
                }
                return "meshpaint: falloff soft|hard|face|fill";
            case "dab" or "set" when args.Length > 3:
            {
                if (!editor._painting) return "meshpaint: not in paint mode (meshpaint mode)";
                var lower = HasOption(args, 4, "lower");
                var numbers = args.Skip(4).Where(a => !a.Equals("lower", StringComparison.OrdinalIgnoreCase) && !a.Equals("raise", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (numbers.Length > 0) SetRadius(Float(numbers[0]));
                if (numbers.Length > 1) PaintToneStrength = Math.Clamp(Float(numbers[1]), 0f, 1f);
                editor.BeginStroke(lower ? MeshPaintBrush.Lower : MeshPaintBrush.Raise, editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3]))));
                editor.EndStroke();
                Log.Info($"meshpaint: {editor._lastPaint}");
                return null;
            }
            case "stroke" when args.Length > 5:
            {
                if (!editor._painting) return "meshpaint: not in paint mode (meshpaint mode)";
                var brush = HasOption(args, 6, "smooth") ? MeshPaintBrush.Smooth : HasOption(args, 6, "lower") ? MeshPaintBrush.Lower : MeshPaintBrush.Raise;
                editor.BeginStroke(brush, editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3]))));
                editor.StrokeTo(editor.View.WindowToView(new Vector2(Float(args[4]), Float(args[5]))));
                editor.EndStroke();
                Log.Info($"meshpaint: {editor._lastPaint}");
                return null;
            }
            case "sample" when args.Length > 3:
                editor.Sample(editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3]))));
                Log.Info($"meshpaint: {editor._lastPaint}");
                return null;
            case "fillat" when args.Length > 3:
                if (!editor._painting) return "meshpaint: not in paint mode (meshpaint mode)";
                editor.FillAt(editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3]))));
                return null;
            case "fill":
                if (args.Length > 2) PaintGradient = args[2];
                if (args.Length > 3) PaintPosition = Math.Clamp(Float(args[3]), 0f, 1f);
                editor.Fill();
                return null;
            case "where" when args.Length > 3:
            {
                var topology = editor._document.Topology;
                var i = Int(args[3]);
                var kind = ParseKind(args[2]);
                // Where the view shows it: posed while a clip is.
                var posed = editor.IsPoseView && editor._pose.Positions.Length == topology.VertexCount;
                if (posed) editor._pose.Evaluate();
                Vector3 world;
                if (kind == MeshElementKind.Vertex && (uint)i < (uint)topology.VertexCount) world = posed ? editor._pose.Positions[i] : topology.Positions[i];
                else if (kind == MeshElementKind.Face && (uint)i < (uint)topology.FaceCount)
                {
                    if (!posed) world = topology.FaceCenter(i);
                    else
                    {
                        world = Vector3.Zero;
                        var corners = topology.FaceVertices[i];
                        foreach (var v in corners) world += editor._pose.Positions[v];
                        world /= Math.Max(1, corners.Length);
                    }
                }
                else return $"meshpaint: no {args[2]} {args[3]}";
                if (!editor.View.Project(world, out var pixel)) return $"meshpaint: {args[2]} {i} is behind the eye";
                var window = editor.View.ViewToWindow(pixel);
                Log.Info(FormattableString.Invariant($"meshpaint: {args[2]} {i} at {window.X:0.#} {window.Y:0.#}{(posed ? " (posed)" : "")}"));
                return null;
            }
            case "wire" when args.Length > 2:
                if (!TryOnOff(args[2], out var wire)) return "meshpaint: wire on|off";
                editor._paintView.Wire = wire;
                return null;
            case "view" when args.Length > 2:
                if (!TryPaintView(args[2], out var view)) return "meshpaint: view tone|colour";
                editor._paintView.SetShading(view);
                return null;
            case "expect" when args.Length > 3 && args[2] is "wire" or "view":
                return editor.ExpectPaintView(args);
            case "expect" when args.Length > 4:
                return editor.ExpectPaint(args);
            case "info":
                Log.Info("meshpaint: " + editor.PaintText());
                return null;
        }
        return PaintUsage;
    }

    internal static bool TryOnOff(string text, out bool on)
    {
        on = text is "on" or "1";
        return text is "on" or "off" or "1" or "0";
    }

    private static bool TryPaintView(string text, out View3DShading view)
    {
        view = text.ToLowerInvariant() switch
        {
            "tone" or "tones" or "solid" => View3DShading.Solid,
            "colour" or "color" or "material" => View3DShading.Material,
            _ => View3DShading.Wireframe,
        };
        return view != View3DShading.Wireframe;
    }

    private static string PaintViewName(View3DShading view) => view == View3DShading.Solid ? "tone" : view == View3DShading.Material ? "colour" : "wireframe";

    // `expect wire on|off`, `expect view tone|colour`: paint mode's (or, outside it, what entering
    // shows).
    private string? ExpectPaintView(string[] args)
    {
        if (args[2] == "wire")
        {
            if (!TryOnOff(args[3], out var wire)) return "meshpaint: expect wire on|off";
            return _paintView.Wire == wire ? null : $"meshpaint: expected the wire {args[3]}, is {(_paintView.Wire ? "on" : "off")}";
        }
        if (!TryPaintView(args[3], out var view)) return "meshpaint: expect view tone|colour";
        return _paintView.Shown == view ? null : $"meshpaint: expected the {PaintViewName(view)} view, is {PaintViewName(_paintView.Shown)}";
    }

    private string? ExpectPaint(string[] args)
    {
        var faces = new List<MeshFace>(_document.Source.Faces);
        var f = Int(args[3]);
        if ((uint)f >= (uint)faces.Count) return $"meshpaint: no face {args[3]}";
        var face = faces[f];
        switch (args[2].ToLowerInvariant())
        {
            case "gradient":
                return face.Gradient == args[4] ? null : $"meshpaint: expected face {f} on {args[4]}, is on {face.Gradient}";
            case "face" when args.Length > 5:
            {
                if (face.Gradient != args[4]) return $"meshpaint: expected face {f} on {args[4]}, is on {face.Gradient}";
                var want = Float(args[5]);
                var tolerance = args.Length > 6 ? Float(args[6]) : 0.0005f;
                for (var k = 0; k < face.Vertices.Length; k++)
                    if (MathF.Abs(face.CornerTone(k) - want) > tolerance)
                        return FormattableString.Invariant($"meshpaint: expected face {f} flat at tone {want}, corner {k} is {face.CornerTone(k)}");
                return null;
            }
            case "tone" when args.Length > 5:
            {
                var k = Int(args[4]);
                if ((uint)k >= (uint)face.Vertices.Length) return $"meshpaint: face {f} has no corner {args[4]}";
                var want = Float(args[5]);
                var tolerance = args.Length > 6 ? Float(args[6]) : 0.0005f;
                var tone = face.CornerTone(k);
                return MathF.Abs(tone - want) <= tolerance ? null : FormattableString.Invariant($"meshpaint: expected face {f} corner {k} at tone {want}, is {tone}");
            }
        }
        return PaintUsage;
    }

    private string PaintText()
    {
        var paint = Paint();
        var text = new StringBuilder();
        text.Append(_painting ? "painting" : "selecting");
        text.Append($"; view {PaintViewName(_paintView.Shown)}, wire {(_paintView.Wire ? "on" : "off")}{(_painting ? "" : " (when painting)")}");
        text.Append(FormattableString.Invariant($"; gradient {(PaintGradient.Length > 0 ? PaintGradient : "none")}, position {PaintPosition:0.###} (hard, face and fill), radius {PaintRadius:0.#} px, strength {PaintToneStrength:0.##}, tool {PaintToolName(PaintTool)}{(PaintTool is MeshPaintTool.Face or MeshPaintTool.Fill ? $" (smooth {PaintFalloff.ToString().ToLowerInvariant()})" : "")}"));
        var selection = _document.BoundSelection();
        AppendMaskState(text);
        text.Append($"; brushes paint {paint.PaintableFaceCount}/{paint.FaceCount} faces ({(paint.MaskedFaceCount > 0 ? $"the selected; {paint.MaskedFaceCount} outside the mask" : "every face shown")}), surface mask {(_surface.ShowsMask ? "drawn" : "none")}, fill takes {(selection.FaceCount > 0 ? $"the {selection.FaceCount} selected" : "every face shown")}, {paint.GroupCount} corner groups");
        text.Append($"; strokes {_strokes}, fills {_fills}, last: {_lastPaint}");
        text.Append($"; document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}");
        text.Append($"; surface rebuilds {_surface.Rebuilds}, uv uploads {_surface.UvUpdates}");
        var used = MeshPaint.PickerOrder(null, _document.Source);
        text.Append("; gradients used");
        foreach (var entry in used) text.Append($" {entry.Name}:{entry.Uses}");
        return text.ToString();
    }
}
