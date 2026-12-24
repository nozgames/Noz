//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  View mode in the native mesh editor: the model as it really is, with no edit overlay (the
//  rules: MeshEditorModes). A mesh opens in it.
//
//    key         the grave / tilde key (View3DAction.ViewMode, left of 1; the toolbar's eye
//                button, left of the select modes) enters it from any edit mode, and from View
//                goes back to the mode it came from. 1 to 7 leave it for their own mode (5 on a
//                static mesh does nothing, as elsewhere). The clip shown stays the document's
//                across every mode: the modes that edit at rest (1 / 2 / 3, Ragdoll) show rest and
//                keep it, the others show it again (MeshEditorModes.ShowsPose).
//    shows       the surface with every face, those hidden with H too (hiding is an edit aid; the
//                hidden set and the selection stay as they are for going back), in View's own
//                shading (MeshEditorModes.ViewOptions: Material Preview until one is chosen, kept
//                apart from the edit modes' choice); no vertex dots, edges, face fills, selection,
//                sharp bands or entity boxes; no X-ray; in Wireframe the polygons' edges in the
//                wire colour, those behind the surface hidden. The bones and the clips work: Space
//                plays and pauses (at rest too: the current or first clip), Escape goes back to
//                rest.
//    inert       vertex selection clicks and boxes, Ctrl+I, the operators, the knife and the
//                brushes do nothing, quietly. Undo, redo and Ctrl+S work as ever. What the mesh
//                places is picked and moved here (MeshEditor.Placed.cs): an effect, prop, socket
//                or camera (its outliner row, or a click on it in the view) and a static mesh's
//                parts or a kit's (MeshEditor.KitParts.cs); G / R / S move it where it is drawn,
//                and say why not when they can't. G / R on a bone highlighted in the outliner,
//                the Bind Pose shown, go to Animate at the Bind Pose and move it
//                (MeshEditor.RigKeys.cs).
//    memory      the editor remembers each document for the editor session (in memory, nothing
//                written): its mode and the mode View goes back to, the outliner's eyes and folds
//                (MeshEditor.Outliner.cs) and the clip shown with its frame, playing or
//                paused (or rest); View3D remembers the camera, the
//                workspace's pan and zoom and the shading and X-ray of both modes (View3D.Memory.cs).
//
//  A kit's 1 to 5 edit its body in it, and the body's View goes back to the kit
//  (MeshEditor.KitBody.cs).
//
//  Script verb: `meshselect mode view` enters View, `meshselect mode return` goes back (the key
//  from View), `meshselect mode vertex|edge|face` leaves it for selecting; `meshselect expect mode
//  view|select|paint|weight`, `meshselect expect return <mode>`. In View the other changes the
//  selection verbs make are refused with a log line (scripts aren't quiet), queries run.
//

using System.Runtime.CompilerServices;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private sealed class Memory
    {
        public bool InView;
        public MeshEditorMode Return;
        public MeshEditorMode Mode;
        public bool ShowBones;
        public string? Clip;
        public float Frame;
        public bool Shown;
        public bool Playing;
        public string? Bone;
        public bool EditsOn = true;
        public string? RagdollBone;
        // Animate at Rest (editing the rig: MeshEditor.Rest.cs) and its selection.
        public string? RestProp;
        public string? RestSocket;
        // The Bind Pose was the person's choice (6 enters it: MeshEditor.RigKeys.cs).
        public bool BindPoseChosen;
        // The outliner (MeshEditor.Outliner.cs): eyes (the props' are kept per user), folds, the bone filter.
        public bool ShowSockets = true;
        public string[] HiddenSockets = [];
        public string[] OpenRows = [];
        public string[] ClosedSections = [];
        public bool FoldsSet;
        public float OutlinerScroll;
        // The cameras (MeshEditor.Cameras.cs): the active one, the last, the hidden frustums.
        public string? ActiveCamera;
        public string? LastActiveCamera;
        public string[] HiddenCameras = [];
        // A kit's parts selected (MeshEditor.KitParts.cs; the hidden ones are kept per user).
        public string[] KitSelected = [];
        public string? KitActive;
        // A static mesh's part edited (MeshEditor.PartEdit.cs).
        public string? PartEdit;
    }

    private static readonly ConditionalWeakTable<Document, Memory> _memory = new();

    private readonly MeshEditorModes _modes = new();
    private View3DOptions _editOptions = null!;
    private View3DOptions _viewOptions = null!;
    // A remembered clip to show again once the clips are read (the first Update).
    private Memory? _restorePose;

    internal bool IsViewing => _modes.InView;

    private MeshEditorMode CurrentMode =>
        _modes.InView ? MeshEditorMode.View : _ragdolling ? MeshEditorMode.Ragdoll : _animating ? MeshEditorMode.Animate : _weighting ? MeshEditorMode.WeightPaint : _painting ? MeshEditorMode.UVPaint : MeshEditorMode.Select;

    private Command[] ViewCommands() =>
    [
        new("View Mode", ToggleView, View3DControls.Shortcuts(View3DAction.ViewMode)),
    ];

    private View3DToolbarItem ViewModeItem() =>
        new(WidgetIds.ViewMode, EditorAssets.Sprites.IconPreview, "View")
        {
            OnPress = ToggleView,
            IsSelected = () => IsViewing,
            Tooltip = "View mode (`): the model as it is, no edit overlay; again: back to the mode before",
            Group = "selectmode",
        };

    // The constructor's: the two modes' view options, then the document's remembered state (or
    // View, the default).
    private void InitModes()
    {
        _editOptions = View.Options;
        _viewOptions = MeshEditorModes.ViewOptions(_editOptions);
        // Both kinds are the view's (remembered with it), whichever shows first.
        View.Options = _viewOptions;
        SyncKitHidden();
        if (_memory.TryGetValue(Document, out var memory))
        {
            RestoreOutliner(memory);
            RestoreCameras(memory);
            _kitSelection.Restore(memory.KitSelected, memory.KitActive);
            _modes.Restore(memory.InView, memory.Return);
            _partEdit = memory.InView ? null : memory.PartEdit;
            ApplyModeView();
            if (!memory.InView)
            {
                if (memory.Mode == MeshEditorMode.UVPaint) SetPainting(true);
                else if (memory.Mode == MeshEditorMode.WeightPaint) SetWeighting(true);
                else if (memory.Mode == MeshEditorMode.Ragdoll) SetRagdolling(true);
            }
            // The bones as they were left (entering Ragdoll above turns them on).
            _showBones = memory.ShowBones;
            _animBone = memory.Bone;
            _ragdollBone = memory.RagdollBone;
            _pose.SetEditsOn(memory.EditsOn);
            _bindPoseChosen = memory.BindPoseChosen;
            if (memory.Shown && memory.Clip != null) _restorePose = memory;
            else if (memory.Mode == MeshEditorMode.Animate && !memory.InView)
            {
                _restoreRestEdit = true;
                _restProp = memory.RestProp;
                _highlightSocket = memory.RestSocket;
            }
            return;
        }
        ApplyModeView();
    }

    private void RememberModes()
    {
        var clip = _pose.Clip;
        var memory = new Memory
        {
            InView = _modes.InView,
            Return = _modes.Return,
            Mode = CurrentMode,
            Clip = clip?.Name,
            Frame = _pose.Frame,
            Shown = _pose.Shown,
            Playing = _pose.WasPlaying,
            Bone = _animBone,
            EditsOn = _pose.EditsOn,
            RagdollBone = _ragdollBone,
            RestProp = IsRestEdit ? _restProp : null,
            RestSocket = IsRestEdit ? _highlightSocket : null,
            BindPoseChosen = _bindPoseChosen,
            KitSelected = [.. _kitSelection.Parts],
            KitActive = _kitSelection.Active,
            PartEdit = _partEdit,
        };
        RememberOutliner(memory);
        RememberCameras(memory);
        _memory.AddOrUpdate(Document, memory);
    }

    // The remembered clip at its frame, playing or paused: once the surface is built (a pose
    // pushed before it would be lost with the first build), so from the second Update.
    private void RestorePose()
    {
        if (_restorePose is not { } memory || _surface.Rebuilds == 0) return;
        _restorePose = null;
        if (!IsRigged) return;
        SyncPose();
        var clip = _pose.FindClip(memory.Clip!);
        if (clip < 0 || !ChooseClip(clip, play: false)) return;
        _pose.SetFrame(memory.Frame);
        if (memory.Playing) _pose.Play();
        // Animate needs the clip shown first (it is entered on it); the body edited in a kit
        // leaves Animate to the kit (MeshEditor.KitBody.cs).
        if (memory.Mode == MeshEditorMode.Animate && !IsViewing && !IsSeamless)
        {
            SetAnimating(true);
            _showBones = memory.ShowBones;      // as they were left (entering turns them on)
        }
    }

    private void ApplyModeView()
    {
        View.Options = IsViewing ? _viewOptions : _editOptions;
        // G / R / S: in View on what is placed (MeshEditor.Placed.cs), nothing else.
        View.TransformTarget = this;
    }

    private void ToggleView()
    {
        // The body edited in its kit: View is the kit's (MeshEditor.KitBody.cs).
        if (LeaveBodyFor(MeshEditorMode.View)) return;
        if (IsViewing) LeaveView(null);
        else EnterView();
    }

    private void EnterView()
    {
        if (IsViewing) return;
        var from = CurrentMode;
        if (View.IsTransforming) View.Transform.Cancel();
        View.CancelModal();
        MeshEntityPanel.StopDrag();
        CancelPicks();
        _pressButton = InputCode.None;
        _boxing = false;
        SetPainting(false);
        SetWeighting(false);
        SetAnimating(false);
        SetRagdolling(false);
        _modes.Enter(from);
        // A part edited: back to the mesh, the part still selected (MeshEditor.PartEdit.cs).
        _partEdit = null;
        ApplyModeView();
        HoldPose();
    }

    // Leaves View for `to` (null: the mode it came from); false where that mode can't be had
    // (weight paint without a rig that builds: View stays).
    private bool LeaveView(MeshEditorMode? to)
    {
        if (!IsViewing) return true;
        var target = to ?? _modes.Return;
        // A kit's surface is its parts' (MeshEditor.KitBody.cs): the body or the active part is
        // edited, the kit stays in View; the body edited in a kit leaves the kit's modes to it.
        if (IsKit && MeshEditorModes.EditsSurface(target))
        {
            KitEditPart(target, to == null ? null : EnterAction(target));
            return false;
        }
        if (LeaveBodyFor(target)) return false;
        if (target is MeshEditorMode.WeightPaint or MeshEditorMode.Animate or MeshEditorMode.Ragdoll && (!IsRigged || _document.Rig == null))
        {
            if (IsRigged) Log.Info($"weight paint: the rig can't be built ({_document.RigError ?? "no bones"})");
            return false;
        }
        NotePartEdit(target);
        var mode = _modes.Leave(target);
        ApplyModeView();
        HoldPose();
        switch (mode)
        {
            case MeshEditorMode.UVPaint:
                SetPainting(true);
                break;
            case MeshEditorMode.WeightPaint:
                SetWeighting(true);
                break;
            case MeshEditorMode.Animate:
                SetAnimating(true);
                break;
            case MeshEditorMode.Ragdoll:
                SetRagdolling(true);
                break;
        }
        return true;
    }

    // 4 and 5 (keys, buttons, verbs): from View too.
    private void EnterPaint()
    {
        if (KitEditPart(MeshEditorMode.UVPaint, e => e.EnterPaint())) return;
        if (IsViewing) LeaveView(MeshEditorMode.UVPaint);
        else SetPainting(true);
    }

    private bool EnterWeight()
    {
        if (KitEditPart(MeshEditorMode.WeightPaint, e => e.EnterWeight())) return true;
        return IsViewing ? LeaveView(MeshEditorMode.WeightPaint) : SetWeighting(true);
    }

    // View's keys: the clips' (Space plays at rest too, the natural thing to do here).
    private void UpdateViewInput()
    {
        if (DeleteSelectedCamera() || DeletePickedProp()) return;
        if (!IsRigged) return;
        if (IsPoseView) UpdatePoseInput();
        else if (View3DControls.WasKeyPressed(View3DAction.PosePlay)) TogglePlay();
    }

    // X / Delete in View: the prop picked removed (one undo step); an inherited one is its parent's.
    private bool DeletePickedProp()
    {
        if (ViewPlaced() is not (MeshRestKind.Prop, { } name) || !View3DControls.WasKeyPressed(View3DAction.Delete)) return false;
        if (PlacedReadOnly(MeshRestKind.Prop, name) is { } readOnly) KeyNote($"Prop {name} is read-only here{MeshRigKeys.NoteBreak}{readOnly}");
        else RemovePropFromEditor(name);
        return true;
    }

    private static string ModeName(MeshEditorMode mode) => mode switch
    {
        MeshEditorMode.View => "view",
        MeshEditorMode.UVPaint => "paint",
        MeshEditorMode.WeightPaint => "weight",
        MeshEditorMode.Animate => "animate",
        MeshEditorMode.Ragdoll => "ragdoll",
        _ => "select",
    };

    private static bool TryParseMode(string text, out MeshEditorMode mode)
    {
        switch (text.ToLowerInvariant())
        {
            case "view": mode = MeshEditorMode.View; return true;
            case "select": case "edit": mode = MeshEditorMode.Select; return true;
            case "paint": case "uvpaint": mode = MeshEditorMode.UVPaint; return true;
            case "weight": case "weightpaint": mode = MeshEditorMode.WeightPaint; return true;
            case "animate": case "anim": mode = MeshEditorMode.Animate; return true;
            case "ragdoll": mode = MeshEditorMode.Ragdoll; return true;
        }
        mode = default;
        return false;
    }

    private string ModeText() => $"mode {ModeName(CurrentMode)}" + (IsViewing ? $" (back to {ModeName(_modes.Return)})" : "");

    // `meshselect mode view|return|<select modes>`.
    private string? RunModeVerb(string text)
    {
        switch (text.ToLowerInvariant())
        {
            case "view":
                if (!LeaveBodyFor(MeshEditorMode.View)) EnterView();
                InsertKitVerbFrames();
                return null;
            case "return" or "back":
                if (IsViewing) LeaveView(null);
                InsertKitVerbFrames();
                return null;
        }
        if (!MeshSelection.TryParseModes(text, out var modes)) return $"meshselect: unknown mode '{text}' (view|return|vertex|edge|face[+..])";
        SetModes(modes);
        InsertKitVerbFrames();
        return null;
    }

    private string? ExpectMode(string[] args)
    {
        if (args.Length < 4 || !TryParseMode(args[3], out var want)) return "meshselect: expect mode|return view|select|paint|weight|animate|ragdoll";
        var have = args[2].Equals("return", StringComparison.OrdinalIgnoreCase) ? _modes.Return : CurrentMode;
        return have == want ? null : $"meshselect: expected {args[2]} {ModeName(want)}, is {ModeName(have)} ({ModeText()})";
    }
}
