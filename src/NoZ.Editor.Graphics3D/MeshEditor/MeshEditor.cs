//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The editor of a native `.mesh` (MeshDocument): Blender's edit mode, selection,
//  Grab / Rotate / Scale and the topology operators so far. It shows the mesh as it is being edited (MeshEditSurface: made
//  from the document's Source, the importer's shading) in the view's shading (Solid, or the
//  preview material as the mesh preview and thumbnails do) and over it the polygon mesh as it is
//  in the text (MeshEditOverlay: every edge a line, sharp edges cyan, vertices as dots in vertex mode,
//  face dots in face mode, the selection orange and the active element white), depth-tested
//  against the surface on the GPU, in the shared 3D view (View3D: Blender's controls, floor grid
//  and toolbar, the workspace isolated). With X-ray (Alt+Z, the toolbar's button; always in
//  Wireframe) the overlay shows what the surface hides, dimmer, and picking reaches it: Blender's
//  edit mode (View3DOptions.EditMode). H / Shift+H / Alt+H hide and reveal (MeshSelection.Hide:
//  hidden elements leave the overlay, picking and the shaded surface, Surface). An [entity]
//  mesh shows its boxes and handles (MeshEntityPanel; a press on a handle drags it).
//
//  Selection (MeshEditor.Select.cs; the model is MeshSelection) is Blender's: select
//  modes 1 / 2 / 3 (Shift adds or removes one; the toolbar's three buttons too), click (Shift:
//  toggle / make active), box (a left drag; Shift adds, Ctrl subtracts), A / Alt+A / Ctrl+I,
//  Frame Selected (F, numpad period; per mode, MeshFrameTarget.cs: the bone, body, prop, socket, a kit's selected parts in View or vertices where
//  the view draws them; `view3d info` says what it frames). Picking sees what the view shows: without X-ray a
//  selection pass on the GPU (only visible elements), with X-ray every element.
//  Selection changes are undo steps that never mark the file modified; it is never saved.
//  G / R / S move, rotate and scale the selected vertices (MeshEditor.Transform.cs: the
//  editor is the view's transform target, View3D.Transform.cs Blender's modal transform), live
//  in the surface and the overlay; a confirmed one is one undo step that marks the file modified,
//  and Ctrl+S writes the moved positions. Ctrl held during G snaps onto the vertex under the
//  cursor, and a confirmed G / R / S welds moved vertices that landed on others (Auto Merge,
//  always on: MeshEditor.AutoMerge.cs). The topology operators (MeshEditor.Ops.cs,
//  MeshOps: X delete, Shift+X dissolve, M / Shift+M merge, Ctrl+E rotate edge, Shift+F make face) are
//  one undo step each too. Ctrl+A selects every island the selection touches. K starts the knife
//  (MeshEditor.Knife.cs, MeshKnife: cut points on
//  vertices and edges, a chain of segments splitting the faces they cross; the view's modal
//  tool, View3D.Modal.cs), applied as one undo step.
//  View mode (MeshEditor.View.cs; the grave / tilde key, the toolbar's eye; a mesh opens
//  in it) shows the model as it is: every face, no edit overlay, its own shading, nothing edits;
//  the key again goes back to the edit mode it came from. The editor and its view remember each
//  document for the editor session (mode, camera, shading, bones, clip).
//  A mesh variant (a `parent`) shows its parent's rig, clips and ragdoll read-only, its ragdoll
//  bodies editable as overrides (MeshEditor.Variant.cs); with Body on, its parent's surface
//  under its own (MeshEditor.Body.cs). A kit (a variant with `items`) shows the composed
//  surface and edits none of it (MeshEditor.Kit.cs).
//  Script verbs: `view3d` / `meshview` (View3D; `view3d info` adds the overlay and the
//  selection), `meshselect` (MeshEditor.Select.cs), `meshxform`
//  (MeshEditor.Transform.cs), `meshop` (MeshEditor.Ops.cs), `meshknife`
//  (MeshEditor.Knife.cs) and `meshvariant` (MeshEditor.Variant.cs).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor : View3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId VertexMode { get; }
        public static partial WidgetId EdgeMode { get; }
        public static partial WidgetId FaceMode { get; }
        public static partial WidgetId PaintMode { get; }
        public static partial WidgetId PlayClip { get; }
        public static partial WidgetId AdditiveBase { get; }
        public static partial WidgetId LoopClip { get; }
        public static partial WidgetId BonesInFront { get; }
        public static partial WidgetId BonesToggle { get; }
        public static partial WidgetId AutoMergeToggle { get; }
        public static partial WidgetId Scrub { get; }
        public static partial WidgetId AnimRotation { get; }
        public static partial WidgetId AnimMove { get; }
        public static partial WidgetId WeightMode { get; }
        public static partial WidgetId WeightValue { get; }
        public static partial WidgetId WeightMask { get; }
        public static partial WidgetId PaintMask { get; }
        public static partial WidgetId WeightRadius { get; }
        public static partial WidgetId WeightStrength { get; }
        public static partial WidgetId ViewMode { get; }
        public static partial WidgetId AnimateMode { get; }
        public static partial WidgetId AnimateCompare { get; }
        public static partial WidgetId TimelineTrack { get; }
        public static partial WidgetId TimelineRuler { get; }
        public static partial WidgetId TimelineSummary { get; }
        public static partial WidgetId TimelineBone { get; }
        public static partial WidgetId RagdollMode { get; }
        public static partial WidgetId RagdollSymmetry { get; }
        public static partial WidgetId RagdollTotal { get; }
        public static partial WidgetId RagdollRadius { get; }
        public static partial WidgetId RagdollEndRadius { get; }
        public static partial WidgetId RagdollLength { get; }
        public static partial WidgetId RagdollOffset { get; }
        public static partial WidgetId RagdollMass { get; }
        public static partial WidgetId RagdollJointNone { get; }
        public static partial WidgetId RagdollJointBall { get; }
        public static partial WidgetId RagdollJointHinge { get; }
        public static partial WidgetId RagdollAxis { get; }
        public static partial WidgetId RagdollSwing { get; }
        public static partial WidgetId RagdollMin { get; }
        public static partial WidgetId RagdollMax { get; }
        public static partial WidgetId RagdollAdd { get; }
        public static partial WidgetId RagdollDelete { get; }
        public static partial WidgetId RagdollAuto { get; }
        public static partial WidgetId RagdollCopy { get; }
        public static partial WidgetId RagdollCopyBrowser { get; }
    }

    private readonly MeshDocument _document;
    private readonly MeshEditOverlay _overlay = new();
    // What the view shades: Source as edited, without the hidden faces (MeshSelection.Hide).
    private readonly MeshEditSurface _surface = new();
    private int _exports;                       // the document's exports: the palette may have changed
    private bool _framed;
    private int _framedEyes;        // the eyes (_hiddenRevision) the view's frame is of
    private bool _drawn;

    public override bool HasInspector => true;

    public MeshEditor(MeshDocument document) : base(document, new View3DOptions { FrameLabel = "Frame Mesh", EditMode = true, RememberView = true, Gradients = true, Shine = true })
    {
        _document = document;
        document.InHand = () => View.IsTransforming || View.IsModal || _strokeButton != InputCode.None || _weightButton != InputCode.None ||
            _timelineDrag != TimelineDrag.None || MeshEntityPanel.IsDragging;
        View.TransformTarget = this;
        // Tab (the view's Exit Edit Mode): into a kit's selected part first (MeshEditor.KitParts.cs).
        Commands = [.. View.Commands().Select(c => c.Name == "Exit Edit Mode" ? new Command(c.Name, TabKey, c.Shortcuts, c.Icon) : c), .. ViewCommands(), .. SelectCommands(), .. OpCommands(), .. PlaneCommands(), .. KnifeCommands(), .. PaintCommands(), .. WeightCommands(), .. StretchCommands(), .. AnimCommands(), .. AnimEditCommands(), .. RagdollCommands()];
        View.ToolbarLeft = [ViewModeItem(), .. SelectModeItems(), PaintModeItem(), .. WeightModeItems(), .. AnimateModeItems(), .. RagdollModeItems()];
        View.ToolbarRight = [View.OrientationToolbarItem, .. BonesItems(), View.ShineToolbarItem, View.GradientsToolbarItem, View.GridToolbarItem];
        View.ShinePalette = () => MeshDocument.FindPaletteDocument(_document.Source.Palette);
        View.FrameSelection = () => FrameTarget(out _);
        View.Describe = Describe;
        Project.OnExported += OnDocumentExported;
        RegisterSelectVerb();
        RegisterTransformVerb();
        RegisterPlacedVerb();
        RegisterOpVerb();
        RegisterPaintVerb();
        RegisterShineVerb();
        RegisterKnifeVerb();
        RegisterAnimVerbs();
        RegisterWeightVerb();
        RegisterRagdollVerb();
        RegisterVariantVerb();
        RegisterKitVerb();
        RegisterOutlinerVerb();
        RegisterRestVerbs();
        RegisterEffectsVerb();
        RegisterCameraVerb();
        RegisterPartVerb();
        RegisterPlaneVerb();
        RegisterLiveVerb();
        RegisterKitState();
        RegisterAnnotateState();
        InitAnimEdit();
        InitModes();
        InitTools();
    }

    // What applies to the mode and its selection (what the mesh holds is the outliner's): the
    // mode's own panel (4 the paint brush, 5 the weight brush, 6 the bone's key, 7 the body), the
    // clip transport, how its colours shine (a gun, MeshShinePanel), the entity panel (View and select modes), then DETAILS, folded.
    public override void InspectorUI()
    {
        KitInspectorUI();
        if (_painting) MeshPaintPanel.InspectorUI(this, _document);
        if (_weighting) WeightInspectorUI();
        if (_animating) AnimateInspectorUI();
        if (_animating) LiveInspectorUI();
        TakeRenameUI();
        if (_ragdolling) RagdollInspectorUI();
        CornerInspectorUI();
        SocketInspectorUI();
        EffectInspectorUI();
        PartInspectorUI();
        AnimationInspectorUI();
        CameraInspectorUI();
        // How its colours shine, the mesh in view (a gun's); under UV paint's brush.
        if (_document.Shines && !_weighting && !_animating && !_ragdolling) MeshShinePanel.InspectorUI(this, _document);
        if (!_painting && !_weighting && !_animating && !_ragdolling) MeshEntityPanel.InspectorUI(_document);
        _document.DetailsInspectorUI(BodyDetailsText());
    }

    public override void PreUpdate()
    {
        // The file another program wrote while something was dragged or painted here.
        _document.TakeWaitingReload();
        // A variant's parent and a kit's items as their open documents have them (unsaved edits).
        _document.TakeOpenSources();
        // A part opened from its kit enters the mode asked; a kit its own from the body.
        UpdateKitBody();
        HoldKitMode();
        SyncKitHidden();
        // A transform takes every key, click and drag but the wheel (View3D.Transform.cs).
        if (View.IsTransforming)
        {
            UpdateRigKeysWhileTransforming();
            View.UpdateInput();
            return;
        }
        // The knife takes every key and click but the view's navigation (View3D.Modal.cs).
        if (View.IsModal)
        {
            View.UpdateInput();
            return;
        }
        // View mode (MeshEditor.View.cs): the view's own input, the clips' keys, and what the
        // mesh places: picked and moved (MeshEditor.Placed.cs); nothing else is selected,
        // dragged or painted.
        if (IsViewing)
        {
            // G / R / S on what is selected (an effect, prop, socket, camera, parts; a bone
            // highlighted goes to the Bind Pose: RigKeys.cs).
            if (UpdateRigKeys() && View.IsTransforming)
            {
                View.UpdateInput();
                return;
            }
            // A click: a socket, camera, effect or prop (MeshEditor.Placed.cs), else a kit's or a
            // static mesh's parts (MeshEditor.KitParts.cs).
            if (!UpdatePlacedPick()) UpdateKitPick();
            UpdateViewInput();
            View.UpdateInput();
            return;
        }
        // Ragdoll (MeshEditor.Ragdoll.cs): its keys, clicks on a handle, a bone or a body;
        // S is the view's command on its transform target.
        if (_ragdolling)
        {
            UpdateRagdollInput();
            View.UpdateInput();
            return;
        }
        // Animate (MeshEditor.AnimEdit.cs): its keys and a click on a bone; G / R are the
        // view's commands on its transform target, the timeline strip is UI.
        if (_animating)
        {
            // G / R / S answered before the view's commands: a note where they move nothing.
            if (UpdateRigKeys() && View.IsTransforming)
            {
                View.UpdateInput();
                return;
            }
            UpdateAnimateInput();
            View.UpdateInput();
            return;
        }
        // Weight paint (MeshEditor.Weight.cs): the left button paints, at rest or posed
        // (pose view's Space / Escape too), the view still orbits.
        if (_weighting)
        {
            UpdateWeightInput();
            View.UpdateInput();
            return;
        }
        // Paint mode: the left button paints (MeshEditor.Paint.cs), at rest or posed (Space /
        // Escape play and rest), the view still orbits. The select modes hold the clip shown at
        // rest (MeshEditorModes.ShowsPose): their edits work on rest positions.
        if (_painting)
        {
            UpdatePaintInput();
            View.UpdateInput();
            return;
        }
        if (MeshEntityPanel.IsDragging)
        {
            MeshEntityPanel.UpdateDrag(Workspace.MouseWorldPosition, Input.IsButtonDownRaw(InputCode.MouseLeft));
            MeshEntityPanel.UpdateCursor(_document, Workspace.MouseWorldPosition, View.IsOverScene);
            return;
        }
        // While Edit bounds is on, a plain left press on an entity box's handle drags it (before
        // selection).
        if (View.IsOverScene && !View.IsDragging && !IsBoxing && Input.WasButtonPressed(InputCode.MouseLeft) &&
            !Input.IsAltDown(InputScope.All) && !Input.IsShiftDown(InputScope.All) && !Input.IsCtrlDown(InputScope.All) &&
            MeshEntityPanel.TryBeginDrag(_document, Workspace.MouseWorldPosition))
            return;
        UpdateSelectInput();
        View.UpdateInput();
        MeshEntityPanel.UpdateCursor(_document, Workspace.MouseWorldPosition, View.IsOverScene && !View.IsDragging && !IsBoxing);
        // The selection pass is a render texture pass of its own: here, outside the scene's pass
        // (Update draws inside it), on what the view showed last frame (what was clicked).
        if (_drawn)
        {
            var selection = _document.BoundSelection();
            _overlay.Prepare(_document.Topology, selection, View.Shading == View3DShading.Wireframe);
            UpdatePicking(selection, View.PickPath);
        }
    }

    public override void Update()
    {
        var opening = !_drawn;
        var open = System.Diagnostics.Stopwatch.StartNew();
        if (!_framed) FitView();
        else if (_framedEyes != _hiddenRevision) FrameShown();
        _selectEditor = this;
        HoldKitMode();
        SyncChosenPart();

        var selection = _document.BoundSelection();
        ApplyCollisionView(selection);
        var wireframe = View.Shading == View3DShading.Wireframe;
        // The overlay's edges follow the pose where they show: Wireframe, or a paint mode's wire.
        var edgesShown = wireframe || PaintWireShown;
        // Only weights or the rig changed (a weight stroke's undo or redo, a rest edit): the surface
        // keeps its buffers.
        if (_surface.Source is { } shown && !ReferenceEquals(shown, _document.Source) && SameShape(shown, _document.Source))
            _surface.Adopt(_document.Source);
        var topologyMs = open.Elapsed.TotalMilliseconds;
        RestorePose();
        UpdateAnimEdit();
        UpdateRestEdit();
        UpdatePose(edgesShown);
        UpdateRagdollPlay(wireframe);
        var poseMs = open.Elapsed.TotalMilliseconds;
        _overlay.Prepare(_document.Topology, selection, wireframe, plain: IsViewing || _ragdolling, bare: IsPaintMode);
        var overlayMs = open.Elapsed.TotalMilliseconds;

        UpdateCameras();
        var camerasMs = open.Elapsed.TotalMilliseconds;
        // A kit's selection outline: its mask, a pass of its own before the view draws.
        PrepareKitOutline();
        SyncShine();
        View.Begin();
        SyncHeat();
        SyncPaintMask();
        var beginMs = open.Elapsed.TotalMilliseconds;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // A kit without its hidden parts (MeshEditor.KitParts.cs).
        if (IsKit)
        {
            SyncKitHidden();
            ApplyKitOmits();
        }
        // A static mesh without its hidden parts; editing one part, the others drawn
        // (MeshEditor.PartEdit.cs).
        else ApplyPartOmits(selection);
        var showHidden = IsViewing || (_partEdit != null && HasPlainParts);
        var surface = _surface.Prepare(_document.Source, selection, _exports, Document.Name, showHidden: showHidden);
        // The first frame builds everything the view shows: what it took (a big mesh's open).
        if (opening)
            Log.Info(FormattableString.Invariant(
                $"{Document.Name}: editor built in {open.Elapsed.TotalMilliseconds:0} ms (topology and fit {topologyMs:0}, rig and clips {poseMs - topologyMs:0}, overlay {overlayMs - poseMs:0}, cameras {camerasMs - overlayMs:0}, view begin {beginMs - camerasMs:0}, surface {clock.Elapsed.TotalMilliseconds:0})"));
        // A surface or overlay made again this frame dropped the pose: again, at once.
        if (RepushPose(edgesShown))
        {
            _overlay.Prepare(_document.Topology, selection, wireframe, plain: IsViewing || _ragdolling, bare: IsPaintMode);
            surface = _surface.Prepare(_document.Source, selection, _exports, Document.Name, showHidden: showHidden);
        }
        NotePoseFrame(clock.Elapsed.TotalMilliseconds);
        // What the camera inset draws (View3D.Lens.cs, after this Update).
        _lensSurface = surface;
        _lensSurfaceRevision = _surface.Rebuilds;
        // In Wireframe the overlay's edges are the wireframe (the selection's colours), over the
        // surface's faint tint and its depth (what the surface hides, dimmed).
        if (wireframe)
        {
            if (surface != null && surface.RenderMesh.Handle != nuint.Zero)
                View.DrawWireSurface(surface.RenderMesh, surface.Indices.Length, 0);
        }
        else
        {
            // Not built yet: the imported mesh meanwhile. Every part hidden, or only props: nothing.
            if (_document.Source.FaceCount == 0 && _document.Source.PropBindings.Count > 0) { }
            else if ((surface == null || surface.RenderMesh.Handle == nuint.Zero) && !_surface.LeavesOut)
            {
                using var state = Graphics.PushState();
                Graphics.SetTransform(Document.Transform);
                Document.Draw();
            }
            else if (surface == null || surface.RenderMesh.Handle == nuint.Zero) { }
            else if (_weighting && !StretchOn)
                View.DrawWeights(surface.RenderMesh, surface.Indices.Length, 0);
            // UV paint's Solid: the tones, no colour (MeshPaintViewButtons).
            else if (_painting && View.Shading == View3DShading.Solid)
                View.DrawTones(surface.RenderMesh, surface.Indices.Length, 0);
            else
                View.DrawMesh(surface, _surface.Rebuilds);
        }
        // Weight paint's stretch overlay (T) over the lit surface (MeshEditor.Stretch.cs).
        DrawStretch(surface);

        DrawBody();
        var propsFrom = open.Elapsed.TotalMilliseconds;
        DrawProps();
        var propsMs = open.Elapsed.TotalMilliseconds - propsFrom;
        DrawKitSelection();
        View.DrawGrid();
        DrawEffects();          // the mesh's effects, playing (MeshEditor.Effects.cs)
        // View mode, Ragdoll mode and Animate show the mesh, not its cage: only Wireframe's wire
        // (View's plain: every edge in the wire colour).
        if (IsViewing || _animating || _ragdolling)
        {
            if (wireframe) _overlay.DrawEdges(View);
        }
        // UV and weight paint show no selection (no tint, no selected or active colours): the
        // model's own colours, its tones or the heat map, with their wire over it when on, and in
        // Wireframe the plain wire.
        else if (IsPaintMode)
        {
            if (wireframe) _overlay.DrawEdges(View, selection.HiddenEdgeCount);
            else if (PaintWireShown) _overlay.DrawWireOver(View, selection.HiddenEdgeCount);
            else _overlay.DrawNothing();
        }
        else
            _overlay.Draw(View, selection, faceDots: View.XRay || _faceDotsInSolid);
        DrawBones();
        DrawRestGizmo();
        DrawPlacedGizmo();
        DrawCameras();
        DrawRagdoll();
        DrawCollision();
        DrawPlanes(selection);
        if (!IsViewing && !_ragdolling) MeshEntityPanel.DrawOverlay(_document, View.ToWorkspace);
        View.DrawTransform();
        DrawVertexSnap();
        View.DrawModal();
        DrawBox();
        DrawBrush();
        if (opening)
            Log.Info(FormattableString.Invariant(
                $"{Document.Name}: first Update {open.Elapsed.TotalMilliseconds:0} ms (props {propsMs:0}, the rest after the props {open.Elapsed.TotalMilliseconds - propsFrom - propsMs:0})"));
        _drawn = true;
    }

    // The view's toolbar, and Animate's timeline along the bottom.
    public override void UpdateUI()
    {
        View.ToolbarUI();
        if (_animating && !IsViewing) TimelineUI();
        RagdollUI();
        PropAddUI();
        LiveOverlayUI();
        EffectAddUI();
        KeyNoteUI();
        BrushControlLabelUI();
    }

    public override void OnUndoRedo()
    {
        base.OnUndoRedo();
        // Animate keeps its pose (GoRest is refused there) and shows the edits undone to.
        if (_animating)
        {
            EndTimelineDrag(commit: false);
            _previewEdits = null;
            _animXform = null;
            _restXform = null;
            _restPreview = null;
            _pose.Invalidate();
        }
        // Ragdoll: a handle drag or a scale running (a script's undo) ends; the selection stays.
        if (_ragdolling) EndRagdollEdits();
        // A weight stroke running (a script's undo) ends on the state undone to.
        if (_weightPaint is { InStroke: true }) _weightPaint.EndStroke();
        _weightButton = InputCode.None;
        // The clip shown stays (it is never an undo step): the pose follows the state undone to.
        CancelPicks();
        // An undo can't land mid-transform (the transform takes Ctrl+Z), but a script's can.
        if (View.IsTransforming) View.Transform.Cancel();
        // Nor the knife's (its keys are its own): the mesh it cut on is gone.
        View.CancelModal();
        // Undo during a drag (a script's): the stroke ends on the state undone to.
        if (_paint is { InStroke: true }) _paint.EndStroke();
        _strokeButton = InputCode.None;
    }

    public override void Dispose()
    {
        RememberModes();
        DisposeLive();
        Project.OnExported -= OnDocumentExported;
        if (_selectEditor == this) _selectEditor = null;
        if (_transformEditor == this) _transformEditor = null;
        if (_opEditor == this) _opEditor = null;
        if (_planeEditor == this) _planeEditor = null;
        if (_paintEditor == this) _paintEditor = null;
        if (_shineEditor == this) _shineEditor = null;
        if (_knifeEditor == this) _knifeEditor = null;
        if (_weightEditor == this) _weightEditor = null;
        View.Transform.Cancel();
        _document.InHand = null;
        _document.TakeWaitingReload();
        View.CancelModal();
        DisposeKnife();
        DisposeVertexSnap();
        View.TransformTarget = null;
        if (_animEditor == this) _animEditor = null;
        if (_ragdollEditor == this) _ragdollEditor = null;
        if (_variantEditor == this) _variantEditor = null;
        if (_outlinerEditor == this) _outlinerEditor = null;
        if (_cameraEditor == this) _cameraEditor = null;
        DisposeCameras();
        _ragdollOverlay.Dispose();
        _overlay.Dispose();
        _body.Dispose();
        _stretchOverlay.Dispose();
        _surface.Dispose();
        DisposeCollision();
        DisposePlanes();
        _bones.Dispose();
        _socketOverlay.Dispose();
        _propPreview.Dispose();
        DisposeEffects();
        DisposeKitParts();
        if (_placedAxesMesh != null) MeshPreviewRenderer.Retire(_placedAxesMesh);
        _placedAxesMesh = null;
        base.Dispose();
    }

    private string Describe()
    {
        var selection = _document.BoundSelection();
        var pose = IsRigged ? $"; {(IsPoseView ? "pose view" : _pose.Shown ? $"rest (clip {_pose.Clip?.Name} held by the mode)" : "rest")}, bones {(_showBones ? "shown" : "hidden")}{(_weighting ? $", weight paint on {_weightBone}" : "")}{(_animating ? $", animate: {AnimateText()}" : "")}{(_ragdolling ? $", ragdoll: {RagdollText()}" : "")}" : "";
        if (IsViewing)
            return $"{ModeText()}: no edit overlay{(View.Shading == View3DShading.Wireframe ? $", wire {_overlay.DrawnEdges} edges" : "")}, surface {_surface.TriangleCount} triangles" +
                (selection.HiddenFaceCount > 0 ? $" (with {selection.HiddenFaceCount} hidden faces)" : "") + $"; {SelectionText(selection)}{pose}; {FrameTargetText()}";
        var overlay = $"overlay: edges {_overlay.DrawnEdges}, vertices {_overlay.DrawnVertices}, face dots {_overlay.DrawnFaceDots}, " +
            (View.XRay ? "see-through (what the surface hides dimmed)" : "depth-tested") +
            $", surface {_surface.TriangleCount} triangles" + (selection.AnyHidden ? $" (without {selection.HiddenFaceCount} hidden faces)" : "");
        return $"{ModeText()}, {overlay}; {SelectionText(selection)}; {MeshEntityPanel.Describe(_document)}{pose}; {FrameTargetText()}";
    }

    // What Frame Selected frames (MeshFrameTarget: the mode's rule), where the view draws it now:
    // the bones in the pose shown (Ragdoll's Play: the simulation's), the vertices posed or not.
    private (Vector3 Min, Vector3 Max)? FrameTarget(out MeshFrameKind kind)
    {
        var scene = new MeshFrameScene { Selection = _document.BoundSelection(), Bone = ChosenBone };
        if (IsRigged)
        {
            SyncPose();
            _pose.Evaluate();
            scene.Rig = _pose.Rig;
            scene.World = RagdollPlayWorld(out var playWorld, out _) ? playWorld : _pose.World;
            if (_pose.Posed) scene.Positions = _pose.Positions;
            if (_ragdolling) scene.Ragdoll = ShownRagdoll;
            // Rest's selected prop where the view draws it (a running G / R's preview included).
            if ((IsRestEdit || IsViewing) && _restProp != null)
                scene.Prop = RestPreviewWorld(out var restWorld, out _, out var restSource)
                    ? MeshFrameTarget.Prop(restSource, _pose.Rig, restWorld, _restProp)
                    : MeshFrameTarget.Prop(_document.Source, _pose.Rig, scene.World, _restProp);
        }
        if (_highlightSocket != null) scene.Socket = SocketWhereShown(_highlightSocket);
        // A selected camera: its eye and frustum (MeshEditor.Cameras.cs).
        if (CameraFrameBox() is { } camera)
        {
            kind = MeshFrameKind.Socket;
            return camera;
        }
        // A kit's parts selected in View (MeshEditor.KitParts.cs): those parts as drawn.
        if (KitSelectionBounds() is { } parts)
        {
            kind = MeshFrameKind.Parts;
            return parts;
        }
        return MeshFrameTarget.For(CurrentMode, scene, out kind);
    }

    private string FrameTargetText()
    {
        if (FrameTarget(out var kind) is not { } box) return "frame selected: all";
        var c = (box.Min + box.Max) * 0.5f;
        var size = box.Max - box.Min;
        return FormattableString.Invariant($"frame selected: {MeshFrameTarget.Name(kind)} centre {c.X:0.####} {c.Y:0.####} {c.Z:0.####} size {size.X:0.####} {size.Y:0.####} {size.Z:0.####}");
    }

    // UV paint or weight paint: the selection isn't drawn as one (it is the mask, drawn by the surface: MeshEditor.PaintMask.cs).
    private bool IsPaintMode => _painting || _weighting;

    // A paint mode's wire over the surface (its Wireframe button, MeshPaintViewButtons), outside
    // Wireframe shading (there the wire is the wireframe).
    private bool PaintWireShown =>
        (_painting ? _paintView.Wire : _weighting && _weightView.Wire) && View.Shading != View3DShading.Wireframe;

    // The same vertices and polygons (weights, the rig edited at rest may differ: the surface
    // draws neither).
    private static bool SameShape(MeshFile a, MeshFile b) =>
        ReferenceEquals(a.Vertices, b.Vertices) && ReferenceEquals(a.Groups, b.Groups);

    private void FitView()
    {
        FrameShown();
        View.FitOrbit();
        _framed = true;
    }

    // What Frame fits (the camera stays): its surface and the props shown, at rest, as the thumbnail.
    private void FrameShown()
    {
        _framedEyes = _hiddenRevision;
        var box = MeshFrameTarget.Props(_document.Source, _document.Rig, _hiddenProps);
        foreach (var v in _document.Source.Vertices)
            box = box is { } b ? MeshFrameTarget.Union(b, (v, v)) : (v, v);
        if (box is { } all) View.SetFrame(all.Min, all.Max);
    }

    // An export (the mesh's, after its palette changed too): the surface takes the palette's UVs
    // again; the view's framing stays as the person left it.
    private void OnDocumentExported(Document document)
    {
        if (document == Document) _exports++;
    }
}
