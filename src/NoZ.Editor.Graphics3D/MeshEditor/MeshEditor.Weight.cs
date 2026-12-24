//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint mode in the native mesh editor (a rigged `.mesh`): how much each bone moves each
//  vertex, painted in the view as Blender's weight paint, simpler (the model and its rules:
//  MeshWeightPaint; the file's weights: docs/MeshFormat.md, "Rig").
//
//    mode        5 (View3DControls.WeightMode, the toolbar's button beside UV paint's brush;
//                only a rigged mesh has either) enters it; 1 / 2 / 3 / 4 leave it. The selection
//                isn't drawn (the heat map alone); it is the mask, as in UV paint (MeshEditor.
//                PaintMask.cs, M, the panel's Mask): with faces selected the brushes paint only
//                their vertices (those on the mask's edge too: a weight is a vertex's) and the
//                faces outside are drawn dark and striped; none selected, every face that shows.
//                Hidden faces (H) are neither drawn nor painted. The selection is kept as it is, for 1 / 2 / 3. No transform, operator
//                or knife in it.
//    bone        the active bone, whose weights the view shows and the brush paints: picked in
//                the inspector's WEIGHT PAINT list (a search box filters it), or Ctrl+click on a
//                bone in the view (its drawn segment within a few pixels; the bones shown), or
//                Ctrl+click on the mesh: the bone that moves that vertex most, its weight there
//                becoming Weight (Blender's sample). The active bone's band is Blender's
//                `bone_pose_active`. A non-deform bone (it moves no vertex) is refused.
//    heat map    the surface shows the active bone's weights on Blender's ramp (blue 0, cyan,
//                green, yellow, red 1; the weight3d shader, the colour's x per vertex), in Solid
//                (held on entering, View3D.HoldShading; leaving goes back) or Material. The
//                Wireframe button is a toggle here, as in UV paint (MeshPaintViewButtons): the
//                wire over the heat map, its own on/off kept in the editor's settings
//                (`view_3d wire_over_mesh_weight`); Solid and Material choose as ever (not kept).
//                A dab uploads only its vertices' corners (a range).
//    brushes     left drag draws the active bone's weight toward Weight (strength squared x falloff, FeltStrength, at most that far a stroke;
//                Weight 0 takes it away), Shift+left drag smooths it with the edge neighbours;
//                dabs every 10 % of the radius along the drag; [ / ] a tenth smaller / larger radius,
//                B / Shift+B the radius / strength with the mouse (MeshBrushControl.cs).
//                Radius is UV paint's (one brush); Strength and Soft / Hard are its own (the
//                tool column's Soft / Hard, MeshEditor.Tools.cs, kept in the settings apart from
//                UV paint's tool). Every touched vertex is
//                normalised as it changes: at most 4 bones summing to 1, the active one as
//                painted, the others scaled to make up the rest (MeshWeightPaint).
//    pose        painting works in pose view (a clip chosen, playing or scrubbed, before or in the
//                mode): the brush sees the posed surface (the pose at the stroke's start), and
//                each dab re-skins the vertices it changed on the document's rig
//                (Rig.UpdateVertex, then RefreshPoseVertex), so the pose follows the stroke.
//                Space / Escape play and rest as in pose view; leaving the mode keeps the clip
//                (MeshEditorModes.ShowsPose: the select modes show rest, and the clip again after).
//    undo        one step per stroke (Undo.Record: the document is modified; the rig and pose
//                follow an undo exactly, the pose kept when only weights changed); Ctrl+S writes
//                the touched vertices' `w` children (to 0.001, summing to 1).
//    stretch     T: the stretch overlay and Up / Down: the clip's markers (MeshEditor.Stretch.cs).
//
//  Script verb (window pixels, as the script's mouse steps; the same code the mouse runs):
//    meshweight mode [on|off] | bone <name> (exact, or the part after `:`) | weight <w> |
//        radius <px> | strength <s> | falloff soft|hard
//    meshweight set <x> <y> [radius] [strength]       one dab of Draw there
//    meshweight stroke <x0> <y0> <x1> <y1> [smooth]   a drag (Draw, or Smooth)
//    meshweight smooth <x0> <y0> <x1> <y1>            the same as stroke ... smooth
//    meshweight sample <x> <y>                        Ctrl+click there (a bone, else the mesh)
//    meshweight where <v>                             logs vertex v's window pixel (posed if posed)
//    meshweight expect weight <v> <bone> <w> [tol] | expect bone <name> | expect heat <v> <w> [tol]
//    meshweight wire on|off | expect wire on|off      the Wireframe toggle: the wire over the heat map
//    meshweight mask [on|off|toggle] | expect mask on|off|active|inactive   the selection mask (M; shared with UV paint)
//    meshweight info                                  mode, wire, bone, brush, vertices painted, last stroke and its cost
//    meshweight stretch ... | marker ...              MeshEditor.Stretch.cs
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{

    // The brush's target weight (editor state, shared by every mesh editor this session).
    internal static float WeightValue = 1f;

    private bool _weighting;
    // The shading buttons while weight painting: the wire over (kept in the settings), Solid or
    // Material Preview under the heat map as before.
    private readonly MeshPaintViewButtons _weightView = MeshPaintViewButtons.WeightPaint();
    private MeshWeightPaint? _weightPaint;
    private int _weightHiddenRevision = -1;
    private int _weightMaskStamp = -1;
    private string? _weightBone;
    // PickBone's bones on screen (one a joint).
    private MeshBoneInstances.Screen[] _boneScreens = [];
    // The positions the model has: (pose revision, strokes re-skinned), (-1, -1) for rest.
    private (int Pose, int Reskins) _weightPositions = (int.MinValue, 0);
    private int _weightReskins;
    // What the surface's heat map shows.
    private (MeshWeightPaint? Model, int Bone, MeshFile? Source) _heatShown;

    // The stroke being dragged.
    private InputCode _weightButton = InputCode.None;
    private MeshWeightBrush _weightBrush;
    private Vector2 _weightLastDab;
    private int _weightStrokes, _weightDabs, _weightChanged;
    private long _weightModelTicks, _weightApplyTicks;
    private string _lastWeight = "none";
    private double _weightSetupMs;
    private int[] _lastChanged = [];

    internal bool IsWeighting => _weighting;

    private Command[] WeightCommands() =>
    [
        new("Weight Paint Mode", () => EnterWeight(), View3DControls.Shortcuts(View3DAction.WeightMode)),
    ];

    private View3DToolbarItem[] WeightModeItems() => _document.Source.IsRigged
        ?
        [
            new(WidgetIds.WeightMode, EditorAssets.Sprites.IconWeightPaint, "Weights")
            {
                OnPress = () => EnterWeight(),
                IsSelected = () => CurrentMode == MeshEditorMode.WeightPaint,
                Tooltip = "Weight paint mode (5): paint how much the active bone moves the mesh",
                Group = "selectmode",
            },
        ]
        : [];

    private bool SetWeighting(bool weighting)
    {
        if (_weighting == weighting) return true;
        if (weighting)
        {
            if (!IsRigged) return false;
            if (RefuseKit(MeshEditorMode.WeightPaint)) return false;
            if (_document.Rig == null)
            {
                Log.Info($"weight paint: the rig can't be built ({_document.RigError ?? "no bones"})");
                return false;
            }
            SetPainting(false);
            SetAnimating(false);
            SetRagdolling(false);
            if (View.IsTransforming) View.Transform.Cancel();
            View.CancelModal();
            MeshEntityPanel.StopDrag();
            CancelPicks();
            _pressButton = InputCode.None;
            _boxing = false;
            _weighting = true;
            // The weights read on the lit grey (Material's palette colours would fight the ramp);
            // the wire over as last left.
            _weightView.Enter(View);
            WeightModel();
            HoldPose();
            return true;
        }
        EndWeightStroke();
        _weighting = false;
        _weightView.Leave();
        _surface.ClearHeat();
        _heatShown = default;
        HoldPose();
        return true;
    }

    // The model on the document as it is: adopted when only weights changed (a commit, its
    // undo), made again when the polygons or what is hidden change (what is selected doesn't
    // matter to it).
    private MeshWeightPaint WeightModel()
    {
        var selection = _document.BoundSelection();
        var source = _document.Source;
        var model = _weightPaint;
        var mask = MaskStamp;
        if (model != null && !ReferenceEquals(model.Source, source) && _weightHiddenRevision == selection.HiddenRevision && _weightMaskStamp == mask && !model.InStroke &&
            ReferenceEquals(model.Source.Vertices, source.Vertices) && ReferenceEquals(model.Source.Groups, source.Groups) &&
            ReferenceEquals(model.Source.Bones, source.Bones))
            model.Adopt(source);
        if (model == null || !ReferenceEquals(model.Source, source) || _weightHiddenRevision != selection.HiddenRevision ||
            (_weightMaskStamp != mask && !model.InStroke))
        {
            model = _weightPaint = new MeshWeightPaint(source, MeshPaint.HiddenFaces(selection), MaskOutside());
            _weightHiddenRevision = selection.HiddenRevision;
            _weightMaskStamp = mask;
            _weightPositions = (int.MinValue, 0);
            if (_weightBone == null || !model.SetBone(_weightBone)) _weightBone = DefaultBone(source);
            if (_weightBone != null) model.SetBone(_weightBone);
        }
        return model;
    }

    // The first deform bone that moves a vertex (else the first deform bone).
    private static string? DefaultBone(MeshFile source)
    {
        var used = new HashSet<string>();
        foreach (var weights in source.Weights)
            foreach (var w in weights ?? [])
                if (w.Weight > 0f) used.Add(w.Bone);
        foreach (var bone in source.Bones)
            if (bone.Deform && used.Contains(bone.Name)) return bone.Name;
        foreach (var bone in source.Bones)
            if (bone.Deform) return bone.Name;
        return null;
    }

    // A bone by its name, or the part after a `:` (mixamorig:LeftForeArm as LeftForeArm).
    private string? ResolveBone(string name)
    {
        var bones = _document.Source.Bones;
        foreach (var bone in bones) if (bone.Name == name) return bone.Name;
        foreach (var bone in bones) if (bone.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return bone.Name;
        foreach (var bone in bones)
        {
            var colon = bone.Name.LastIndexOf(':');
            if (colon >= 0 && bone.Name.AsSpan(colon + 1).Equals(name, StringComparison.OrdinalIgnoreCase)) return bone.Name;
        }
        return null;
    }

    // The active bone: false (a log line says why) for no such bone or a non-deform one.
    private bool SetWeightBone(string name)
    {
        var resolved = ResolveBone(name);
        if (resolved == null)
        {
            Log.Info($"weight paint: no bone `{name}`");
            return false;
        }
        var bone = _document.Source.Bones[_document.Source.FindBone(resolved)];
        if (!bone.Deform)
        {
            Log.Info($"weight paint: `{resolved}` is not a deform bone (it moves no vertex): refused");
            return false;
        }
        EndWeightStroke();
        _weightBone = resolved;
        WeightModel().SetBone(resolved);
        return true;
    }

    // The positions the brush sees: the pose's while posed (as it is now), else rest.
    private void SyncWeightPositions(MeshWeightPaint model)
    {
        if (IsPoseView)
        {
            _pose.Evaluate();
            var key = (_pose.Revision, _weightReskins);
            if (_weightPositions == key || _pose.Positions.Length != model.VertexCount) return;
            model.SetPositions(_pose.Positions);
            _weightPositions = key;
            return;
        }
        if (_weightPositions == (-1, -1)) return;
        model.SetPositions(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_document.Source.Vertices));
        _weightPositions = (-1, -1);
    }

    // Before the surface prepares: its heat map is the active bone's weights (off outside the mode).
    private void SyncHeat()
    {
        if (!_weighting || StretchOn)
        {
            if (_surface.ShowsHeat) _surface.ClearHeat();
            _heatShown = default;
            return;
        }
        var model = WeightModel();
        var key = (model, model.ActiveBone, (MeshFile?)_document.Source);
        if (_heatShown == key && _surface.ShowsHeat) return;
        _surface.SetHeat(model.ActiveWeights);
        _heatShown = key;
    }

    // ---- input ----

    private void UpdateWeightInput()
    {
        if (_weightButton != InputCode.None)
        {
            WeightStrokeTo(View.MouseViewPixels);
            if (!Input.IsButtonDownRaw(_weightButton)) EndWeightStroke();
            return;
        }
        // B / Shift+B: the brush's radius or strength with the mouse (a modal of the view's).
        if (View.IsModal || UpdateBrushControlKeys()) return;
        // M: the selection mask (MeshEditor.PaintMask.cs).
        UpdatePaintMaskKey();
        // Pose view's keys (painting doesn't stop it): Space plays / pauses, Escape rests.
        if (IsPoseView) UpdatePoseInput();
        UpdateStretchInput();
        if (!View.IsOverScene || View.IsDragging) return;
        if (View3DControls.WasPressed(View3DAction.PaintSample, out _))
            SampleWeight(View.MouseViewPixels);
        else if (View3DControls.WasPressed(View3DAction.Paint, out var button))
            BeginWeightStroke(MeshWeightBrush.Draw, View.MouseViewPixels, button);
        else if (View3DControls.WasPressed(View3DAction.PaintSmooth, out button))
            BeginWeightStroke(MeshWeightBrush.Smooth, View.MouseViewPixels, button);
    }

    // ---- the stroke (mouse and verb) ----

    private bool BeginWeightStroke(MeshWeightBrush brush, Vector2 at, InputCode button = InputCode.None)
    {
        EndWeightStroke();
        var setup = System.Diagnostics.Stopwatch.GetTimestamp();
        var model = WeightModel();
        SyncWeightPositions(model);
        SyncWeightOccluder(model);
        model.SetMarked(StretchMarked());
        var begun = model.BeginStroke(PaintView());
        _weightSetupMs = MeasuredMs(System.Diagnostics.Stopwatch.GetTimestamp() - setup);
        if (!begun)
        {
            _lastWeight = $"stroke refused: {model.Refusal}";
            Log.Info($"weight paint: {_lastWeight}");
            return false;
        }
        _weightBrush = brush;
        _weightButton = button;
        _weightDabs = 0;
        _weightChanged = 0;
        _weightModelTicks = 0;
        _weightApplyTicks = 0;
        _weightLastDab = at;
        WeightDab(at, MeshPaint.Spacing);
        return true;
    }

    private void WeightStrokeTo(Vector2 at)
    {
        if (_weightPaint is not { InStroke: true }) return;
        var spacing = MathF.Max(1f, PaintRadius * MeshPaint.Spacing);
        var distance = Vector2.Distance(_weightLastDab, at);
        if (distance < spacing) return;
        var direction = (at - _weightLastDab) / distance;
        while (distance >= spacing)
        {
            _weightLastDab += direction * spacing;
            distance -= spacing;
            WeightDab(_weightLastDab, MeshPaint.Spacing);
        }
    }

    private void WeightDab(Vector2 at, float step)
    {
        var model = _weightPaint!;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        model.Dab(at, PaintRadius, FeltStrength(PaintStrength), WeightFalloff, _weightBrush, WeightValue, step);
        var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        ApplyWeights(model, model.Changed);
        var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        _weightModelTicks += t1 - t0;
        _weightApplyTicks += t2 - t1;
        _weightDabs++;
        _weightChanged += model.Changed.Count;
    }

    // The vertices' weights as the model has them: in the heat map, the rig and (posed) the pose.
    private void ApplyWeights(MeshWeightPaint model, IReadOnlyList<int> vertices)
    {
        var rig = _document.Rig;
        foreach (var v in vertices)
        {
            _surface.SetVertexHeat(v, model.Weight(v));
            if (rig == null) continue;
            rig.UpdateVertex(v, model.Weights(v));
            if (IsPoseView) RefreshPoseVertex(v);
        }
    }

    // One undo step, when a vertex's kept weights changed.
    private void EndWeightStroke()
    {
        _weightButton = InputCode.None;
        if (_weightPaint is not { InStroke: true } model) return;
        var changed = model.EndStroke();
        // The heat map, rig and pose show the kept (rounded) weights.
        ApplyWeights(model, model.Touched);
        _weightReskins++;
        _weightStrokes++;
        var modelMs = MeasuredMs(_weightModelTicks);
        var applyMs = MeasuredMs(_weightApplyTicks);
        var dabs = Math.Max(1, _weightDabs);
        var held = model.Held > 0 ? $" ({model.Held} kept on their only bone)" : "";
        _lastWeight = FormattableString.Invariant(
            $"{(_weightBrush == MeshWeightBrush.Draw ? "draw" : "smooth")} stroke on {model.ActiveBoneName}: {_weightDabs} dabs, {model.Touched.Count} vertices touched{held}, {changed?.Count ?? 0} changed; {(modelMs + applyMs) / dabs:0.###} ms a dab (brush {modelMs / dabs:0.###}, heat and re-skin {applyMs / dabs:0.###}){(IsPoseView ? ", posed" : "")}, {_weightSetupMs:0.##} ms to begin (positions, ray tree, projection); {(changed == null ? "no change" : "one undo step")}");
        _lastChanged = changed == null ? [] : [.. changed.Keys.Order()];
        if (changed == null) return;
        Undo.Record(_document);
        _document.SetWeights(changed);
        model.Adopt(_document.Source);
        _surface.Adopt(_document.Source);
        _heatShown = (model, model.ActiveBone, _document.Source);
    }

    // Ctrl+click: a bone drawn under the cursor, else the strongest bone of the vertex under it
    // (its weight there becomes Weight).
    private bool SampleWeight(Vector2 at)
    {
        EndWeightStroke();
        var joint = PickBone(at);
        if (joint >= 0 && _pose.Rig is { } rig)
        {
            var name = rig.BoneNames[joint];
            if (SetWeightBone(name))
            {
                _lastWeight = $"sample: bone {name} (picked in the view)";
                return true;
            }
            _lastWeight = $"sample: bone {name} refused (not a deform bone)";
            return false;
        }
        var model = WeightModel();
        SyncWeightPositions(model);
        SyncWeightOccluder(model);
        if (model.Sample(at, PaintView()) is not { } s)
        {
            _lastWeight = "sample: nothing under the cursor";
            return false;
        }
        if (s.Strongest == null)
        {
            _lastWeight = $"sample: vertex {s.Vertex} has no weights";
            return false;
        }
        if (!SetWeightBone(s.Strongest))
        {
            _lastWeight = $"sample: vertex {s.Vertex}'s strongest bone {s.Strongest} refused";
            return false;
        }
        WeightValue = MeshFile.RoundTone(s.StrongestWeight);
        _lastWeight = FormattableString.Invariant($"sample: vertex {s.Vertex}: {s.Strongest} at {WeightValue:0.###}");
        return true;
    }

    // The bone drawn under the pixel (MeshBoneInstances.Pick): the nearest dot (a bone's head, a
    // chain end's tail) within DotPickPixels, else the nearest line within LinePickPixels (a line
    // from a parent's head to a child's picks the parent), as the view shows them; a tie keeps the
    // bone first in the rig. -1: none (or the bones hidden).
    private int PickBone(Vector2 at)
    {
        if (!_showBones || _pose.Rig is not { } rig) return -1;
        _pose.Evaluate();
        if (_boneScreens.Length != rig.JointCount) _boneScreens = new MeshBoneInstances.Screen[rig.JointCount];
        var viewProjection = View.ViewProjection;
        var size = View.TargetPixels;
        for (var j = 0; j < rig.JointCount; j++)
        {
            ref var s = ref _boneScreens[j];
            s = default;
            s.Parent = -1;
            if (_bones.IsHidden(j)) continue;     // a hidden prop's
            var head = BoneHead(rig, j);
            var tail = IsPoseView ? _pose.Tail(j) : Vector3.Transform(new Vector3(0f, rig.Lengths[j], 0f), rig.RestModel[j]);
            s.Shown = true;
            s.HeadShown = View3D.Project(viewProjection, size, head, out s.Head);
            var line = rig.Lengths[j] > 0f && _bones.IsLeaf(j);
            s.LineShown = line && View3D.ProjectSegment(viewProjection, size, head, tail, out s.A, out s.B);
            s.TailShown = line && View3D.Project(viewProjection, size, tail, out s.Tail);
            var parent = rig.Parents[j];
            if (!_bones.IsLinked(j) || _bones.IsHidden(parent)) continue;
            s.Parent = parent;
            s.LinkShown = View3D.ProjectSegment(viewProjection, size, BoneHead(rig, parent), head, out s.LinkA, out s.LinkB);
        }
        var pixel = View3D.PixelSize;
        return MeshBoneInstances.Pick(_boneScreens, at, MeshBoneInstances.DotPickPixels * pixel, MeshBoneInstances.LinePickPixels * pixel);
    }

    private Vector3 BoneHead(Rig rig, int joint) => IsPoseView ? _pose.Head(joint) : rig.RestModel[joint].Translation;

    // The joint drawn as the active bone (weight paint's, Animate's, Ragdoll's selected bone;
    // elsewhere the one the outliner highlights).
    private int ActiveJoint() =>
        _pose.Rig is not { } rig || ChosenBone is not { } bone ? -1 : rig.FindJoint(bone);

    // ---- inspector ----

    private void WeightInspectorUI()
    {
        using (EditorInspector.BeginSection("WEIGHT PAINT"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            using (EditorInspector.BeginProperty("Bone"))
                UI.Text(_weightBone ?? "none (pick one)", _weightBone != null ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary);
            using (EditorInspector.BeginProperty("Weight"))
                WeightValue = EditorInspector.FloatField(WidgetIds.WeightValue, WeightValue, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.###");
            EditorInspector.Tooltip(WidgetIds.WeightValue, "Draw paints toward this (0 takes the bone away); Ctrl+click samples it");
            using (EditorInspector.BeginProperty("Radius"))
                PaintRadius = EditorInspector.FloatField(WidgetIds.WeightRadius, PaintRadius, step: 5f, fineStep: 1f, min: MinBrushRadius, max: MaxBrushRadius, format: "0");
            EditorInspector.Tooltip(WidgetIds.WeightRadius, "Brush radius in view pixels ([ / ] a tenth smaller / larger, B with the mouse)");
            using (EditorInspector.BeginProperty("Strength"))
                PaintStrength = EditorInspector.FloatField(WidgetIds.WeightStrength, PaintStrength, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.##");
            EditorInspector.Tooltip(WidgetIds.WeightStrength, "How far one stroke draws a weight toward Weight at the brush's centre, squared (0.1: 1 % of the way, 0.5: a quarter, 1: all; the dabs along a drag don't add up); Shift+B sets it with the mouse");
            // Soft / Hard: the view's tool column (MeshEditor.Tools.cs).
            PaintMaskRow(this, WidgetIds.WeightMask, _document.Selection.FaceCount);
            StretchInspectorRows();
        }
    }

    // ---- script verb ----

    private static MeshEditor? _weightEditor;
    private static bool _weightVerbRegistered;

    private void RegisterWeightVerb()
    {
        _weightEditor = this;
        if (_weightVerbRegistered) return;
        _weightVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshweight", RunWeightVerb);
    }

    private const string WeightUsage = "meshweight: mode [on|off] | brushcontrol radius|strength <x> <y> | brushcontrol move|confirm|cancel|expect … (as meshpaint) | wire on|off | mask [on|off|toggle] | bone <name> | weight <w> | radius <px> | strength <s> | falloff soft|hard | " +
        "set <x> <y> [radius] [strength] | stroke <x0> <y0> <x1> <y1> [smooth] | smooth <x0> <y0> <x1> <y1> | sample <x> <y> | where <v> | " +
        "expect wire on|off | expect mask on|off|active|inactive | expect weight <v> <bone> <w> [tolerance] | expect bone <name> | expect heat <v> <w> [tolerance] | info | stretch ... | marker ...";

    private static string? RunWeightVerb(string[] args)
    {
        var editor = _weightEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshweight: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return WeightUsage;
        if (IsMaskVerb(args)) return editor.RunMaskVerb("meshweight", args);
        if (args[1].Equals("brushcontrol", StringComparison.OrdinalIgnoreCase)) return editor.RunBrushControlVerb("meshweight", args);
        switch (args[1].ToLowerInvariant())
        {
            case "mode":
            {
                var on = args.Length < 3 || !args[2].Equals("off", StringComparison.OrdinalIgnoreCase);
                // A kit edits its body (or its active item) in weight paint (MeshEditor.KitBody.cs).
                var entered = on ? editor.EnterWeight() : editor.SetWeighting(false);
                InsertKitVerbFrames();
                if (!entered) return "meshweight: weight paint needs a rigged mesh with a rig that builds";
                return null;
            }
            case "bone" when args.Length > 2:
                return editor.SetWeightBone(args[2]) ? null : $"meshweight: bone {args[2]} refused (see the log)";
            case "weight" when args.Length > 2:
                WeightValue = Math.Clamp(Float(args[2]), 0f, 1f);
                return null;
            case "radius" when args.Length > 2:
                SetRadius(Float(args[2]));
                return null;
            case "strength" when args.Length > 2:
                PaintStrength = Math.Clamp(Float(args[2]), 0f, 1f);
                return null;
            case "falloff" when args.Length > 2:
                WeightFalloff = args[2].Equals("hard", StringComparison.OrdinalIgnoreCase) ? MeshPaintFalloff.Hard : MeshPaintFalloff.Soft;
                return null;
            case "set" when args.Length > 3:
            {
                if (!editor._weighting) return "meshweight: not in weight paint mode (meshweight mode)";
                if (args.Length > 4) SetRadius(Float(args[4]));
                if (args.Length > 5) PaintStrength = Math.Clamp(Float(args[5]), 0f, 1f);
                if (editor.BeginWeightStroke(MeshWeightBrush.Draw, editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3])))))
                    editor.EndWeightStroke();
                Log.Info($"meshweight: {editor._lastWeight}");
                return null;
            }
            case "stroke" or "smooth" when args.Length > 5:
            {
                if (!editor._weighting) return "meshweight: not in weight paint mode (meshweight mode)";
                var brush = args[1].Equals("smooth", StringComparison.OrdinalIgnoreCase) || HasOption(args, 6, "smooth") ? MeshWeightBrush.Smooth : MeshWeightBrush.Draw;
                if (editor.BeginWeightStroke(brush, editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3])))))
                {
                    editor.WeightStrokeTo(editor.View.WindowToView(new Vector2(Float(args[4]), Float(args[5]))));
                    editor.EndWeightStroke();
                }
                Log.Info($"meshweight: {editor._lastWeight}");
                return null;
            }
            case "sample" when args.Length > 3:
                if (!editor._weighting) return "meshweight: not in weight paint mode (meshweight mode)";
                editor.SampleWeight(editor.View.WindowToView(new Vector2(Float(args[2]), Float(args[3]))));
                Log.Info($"meshweight: {editor._lastWeight}");
                return null;
            case "where" when args.Length > 2:
            {
                var v = Int(args[2]);
                var source = editor._document.Source;
                if ((uint)v >= (uint)source.Vertices.Count) return $"meshweight: no vertex {args[2]}";
                if (editor.IsPoseView) editor._pose.Evaluate();
                var world = editor.IsPoseView ? editor._pose.Positions[v] : source.Vertices[v];
                if (!editor.View.Project(world, out var pixel)) return $"meshweight: vertex {v} is behind the eye";
                var window = editor.View.ViewToWindow(pixel);
                Log.Info(FormattableString.Invariant($"meshweight: vertex {v} at {window.X:0.#} {window.Y:0.#}{(editor.IsPoseView ? " (posed)" : "")}"));
                return null;
            }
            case "wire" when args.Length > 2:
                if (!TryOnOff(args[2], out var wire)) return "meshweight: wire on|off";
                editor._weightView.Wire = wire;
                return null;
            case "expect" when args.Length > 3 && args[2] == "wire":
            {
                if (!TryOnOff(args[3], out var want)) return "meshweight: expect wire on|off";
                var on = editor._weightView.Wire;
                return on == want ? null : $"meshweight: expected the wire {args[3]}, is {(on ? "on" : "off")}";
            }
            case "expect" when args.Length > 3:
                return editor.ExpectWeight(args);
            case "info":
                Log.Info("meshweight: " + editor.WeightText());
                return null;
            case "stretch":
                return editor.RunStretchVerb(args);
            case "marker":
                return editor.RunMarkerVerb(args);
        }
        return WeightUsage;
    }

    private string? ExpectWeight(string[] args)
    {
        switch (args[2].ToLowerInvariant())
        {
            case "bone":
            {
                var want = ResolveBone(args[3]) ?? args[3];
                return want == _weightBone ? null : $"meshweight: expected bone {want}, is {_weightBone ?? "none"}";
            }
            case "weight" when args.Length > 5:
            {
                var v = Int(args[3]);
                if ((uint)v >= (uint)_document.Source.Vertices.Count) return $"meshweight: no vertex {args[3]}";
                var bone = ResolveBone(args[4]) ?? args[4];
                var want = Float(args[5]);
                var tolerance = args.Length > 6 ? Float(args[6]) : 0.0005f;
                var weight = 0f;
                foreach (var w in _document.Source.WeightsOf(v) ?? []) if (w.Bone == bone) weight += w.Weight;
                return MathF.Abs(weight - want) <= tolerance ? null : FormattableString.Invariant($"meshweight: expected vertex {v} on {bone} at {want}, is {weight}");
            }
            case "heat" when args.Length > 4:
            {
                var v = Int(args[3]);
                var want = Float(args[4]);
                var tolerance = args.Length > 5 ? Float(args[5]) : 0.0005f;
                if (!_surface.ShowsHeat) return "meshweight: the surface shows no heat map";
                for (var c = 0; c < _surface.CornerCount; c++)
                {
                    if (_surface.CornerVertex(c) != v) continue;
                    var heat = _surface.Heat(c);
                    return MathF.Abs(heat - want) <= tolerance ? null : FormattableString.Invariant($"meshweight: expected vertex {v}'s heat at {want}, is {heat}");
                }
                return $"meshweight: vertex {v} isn't drawn";
            }
        }
        return WeightUsage;
    }

    private string WeightText()
    {
        var model = WeightModel();
        var text = new StringBuilder();
        text.Append(_weighting ? "weight painting" : "not weight painting");
        text.Append($"; wire {(_weightView.Wire ? "on" : "off")}");
        text.Append(FormattableString.Invariant($"; bone {_weightBone ?? "none"}, weight {WeightValue:0.###}, radius {PaintRadius:0.#} px, strength {PaintStrength:0.##}, falloff {WeightFalloff.ToString().ToLowerInvariant()}"));
        AppendMaskState(text);
        text.Append($"; brushes paint {model.PaintableVertexCount}/{model.VertexCount} vertices on {model.PaintableFaceCount} faces{(MaskActive ? " (the selected)" : " (every face shown)")}, surface mask {(_surface.ShowsMask ? "drawn" : "none")}");
        text.Append($"; {(IsPoseView ? "posed" : "rest")}; strokes {_weightStrokes}, last: {_lastWeight}");
        if (_lastChanged.Length > 0)
            text.Append($" (vertices {string.Join(' ', _lastChanged.Take(8))}{(_lastChanged.Length > 8 ? " ..." : "")})");
        text.Append($"; document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}");
        text.Append($"; surface rebuilds {_surface.Rebuilds}, ranged uploads {_surface.UvUpdates} (last {_surface.LastRangeVertices} vertices in {_surface.LastRuns} runs), heat {(_surface.ShowsHeat ? "on" : "off")}, ray trees {model.TreeBuilds}");
        return text.ToString();
    }
}
