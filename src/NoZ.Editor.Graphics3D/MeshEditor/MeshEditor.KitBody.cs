//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A kit's body edited in the kit, as one of the kit's modes (Blender's Tab between object and
//  edit mode). A kit has no surface of its own (MeshEditor.Kit.cs); its body's is shared by every
//  kit that wears it, so that is the one edited:
//
//    enter       a mode that edits a surface asked of the kit (1 / 2 / 3, 4, 5: keys, the
//                toolbar's buttons, `meshselect mode vertex|edge|face`, `meshpaint mode on`,
//                `meshweight mode on`) edits the active part when it is an item or a prop
//                (opened nested as Tab opens it, in the mode asked: Blender's "edit the active
//                object"), else the body (MeshKitPart.EditTarget). Tab with the body selected,
//                the View key from the kit's View when it goes back to a surface mode, and a
//                double click on the body's outliner row edit the body in its last mode.
//    seamless    the body opens nested in the kit's `parent` context with NestedContext.Seamless
//                (SkinnedMeshDocument.OpenParent): the kit draws its items, props and effects
//                around it, posed as the body is (MeshEditor.KitContext.cs), whatever the context
//                toggle says; the breadcrumb has no crumb for it (the kit's crumb is the current
//                one; a kit opened alone shows no strip); the outliner starts with the kit's parts
//                (the body tagged `editing`, each with its eye) and then the body's own sections.
//                The body document is the active one: its undo, its inspector; Ctrl+S saves it
//                (giant.mesh) and every kit wearing it composes it again; the kit's document is
//                never edited (MeshDocument.RefuseKitEdit).
//    leave       View (its key, its button, `meshselect mode view`) and Tab go back to the kit in
//                View, the body still selected; 6 / 7 go back to the kit and enter Animate /
//                Ragdoll there (the kit's clip layers and ragdoll overrides, MeshKitPart
//                .FromBodyEdit); 1 to 5 stay on the body.
//
//  Script: `meshkit expect editing body|none|<part>` (what of the kit the active editor edits),
//  `state` meshKit.editing / meshKit.bodyEdit; `nested expect seamless on|off`, `crumbs <n>`.
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    // As a kit: a part asked to open in a mode (null action: its own last mode), the frame asked.
    private Action<MeshEditor>? _partOpenWith;
    private bool _partOpenAsked;
    private int _partOpenFrame;
    // As a kit: the mode to enter once the body edited in it has closed (6 / 7 there).
    private MeshEditorMode? _modeOnResume;
    // As a part just opened from its kit: what to do on its first frame.
    private Action<MeshEditor>? _openWith;
    private bool _openPending;

    // This editor is the kit's body edited in the kit (NestedContext.Seamless).
    private bool IsSeamless => Workspace.IsSeamless(this);

    // A surface mode asked of a kit: the active item or prop, else the body, edited in `enter`'s
    // mode. False: not a kit, or not a mode that edits a surface (the caller goes on as usual).
    private bool KitEditPart(MeshEditorMode mode, Action<MeshEditor>? enter)
    {
        if (!IsKit || !MeshEditorModes.EditsSurface(mode)) return false;
        var part = MeshKitPart.EditTarget(_kitSelection.Active);
        if (!OpenPartToEdit(part, enter))
            Log.Info($"{Document.Name}: {part} can't be opened to edit ({_document.KitEditHint()})");
        if (EditorAutomation.IsAutomated) _kitVerbFrames = true;
        return true;
    }

    // The kit in View (its object mode), then the part opened over it; its first frame runs
    // `enter` (null: the part's own last mode; the body's an edit mode, never View).
    private bool OpenPartToEdit(string part, Action<MeshEditor>? enter)
    {
        if (!IsViewing) EnterView();
        _partOpenWith = enter;
        _partOpenAsked = true;
        _partOpenFrame = Time.FrameCount;
        if (OpenKitPart(part)) return true;
        _partOpenWith = null;
        _partOpenAsked = false;
        return false;
    }

    private static Action<MeshEditor> EnterAction(MeshEditorMode mode) => mode switch
    {
        MeshEditorMode.UVPaint => e => e.EnterPaint(),
        MeshEditorMode.WeightPaint => e => e.EnterWeight(),
        _ => e => e.SetModes(e._document.Selection.Modes),
    };

    // As a child: opened from a kit asking for a mode, or as the kit's body.
    public override void OnNested()
    {
        base.OnNested();
        if (NestedParent is MeshEditor opener && opener._partOpenAsked)
        {
            _openWith = opener._partOpenWith;
            _openPending = true;
            opener._partOpenWith = null;
            opener._partOpenAsked = false;
        }
        if (!IsSeamless) return;
        _openPending = true;
        // The kit's own modes are the kit's: the body doesn't come back in Animate or Ragdoll.
        _restoreRestEdit = false;
        if (_ragdolling) SetRagdolling(false);
    }

    // PreUpdate's start: as a part just opened, its mode; as a kit, the mode asked from its body.
    private void UpdateKitBody()
    {
        if (_partOpenAsked && Time.FrameCount > _partOpenFrame + 1)
        {
            _partOpenAsked = false;
            _partOpenWith = null;
        }
        if (_modeOnResume is { } mode && !IsSuspended)
        {
            _modeOnResume = null;
            if (mode == MeshEditorMode.Animate) EnterAnimate();
            else if (mode == MeshEditorMode.Ragdoll) EnterRagdoll();
        }
        if (!_openPending) return;
        _openPending = false;
        var with = _openWith;
        _openWith = null;
        if (with != null) with(this);
        else if (IsSeamless && IsViewing) LeaveView(MeshEditorModes.EditsSurface(_modes.Return) ? _modes.Return : MeshEditorMode.Select);
        // The mode couldn't be had (weight paint without a rig that builds): back to the kit.
        if (IsSeamless && (IsViewing || !MeshEditorModes.EditsSurface(CurrentMode))) BackToKit(null);
    }

    // The body edited in the kit, leaving for the kit: View, or the kit's Animate / Ragdoll.
    private void BackToKit(MeshEditorMode? mode)
    {
        if (NestedParent is MeshEditor kit)
            kit._modeOnResume = mode is MeshEditorMode.Animate or MeshEditorMode.Ragdoll ? mode : null;
        if (View.IsTransforming) View.Transform.Cancel();
        View.CancelModal();
        Workspace.CloseNested();
        if (EditorAutomation.IsAutomated) _kitVerbFrames = true;
    }

    // Seamless: a mode asked of the body that is the kit's (View, Animate, Ragdoll) goes back to
    // it. True: it did.
    private bool LeaveBodyFor(MeshEditorMode mode)
    {
        if (!IsSeamless || MeshEditorModes.FromBodyEdit(mode) != MeshEditorModes.BodyEditAction.BackToKit) return false;
        BackToKit(mode);
        return true;
    }

    // ---- script ----

    // A verb that opened or closed a part waits for it (the open and close are the next frame's).
    private static bool _kitVerbFrames;

    private static void InsertKitVerbFrames()
    {
        if (!_kitVerbFrames) return;
        _kitVerbFrames = false;
        EditorAutomation.Insert("frames 4");
    }

    // What of the kit this editor edits: `body` (seamless), an item or a prop nested, or `none`
    // (the kit itself, or not in a kit).
    private string KitEditingText() => HasPlainParts ? PartEditText() : IsKit || KitUnder is not { } kit ? "none" : kit.KitChildPart(this) ?? "none";

    private string? ExpectKitEditing(string[] args)
    {
        if (args.Length < 4) return KitUsage;
        var have = KitEditingText();
        var want = args[3];
        if (!want.Equals("none", StringComparison.OrdinalIgnoreCase) && KitOwner is { } owner)
            want = MeshKitPart.Parse(want, owner.KitPartNames()) ?? want;
        return have.Equals(want, StringComparison.OrdinalIgnoreCase) ? null
            : $"meshkit: expected editing {args[3]}, editing {have} ({Workspace.ChainText()}{(IsSeamless ? ", seamless" : "")})";
    }
}
