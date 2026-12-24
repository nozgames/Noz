//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The .mesh editor's modes (MeshEditor) and View mode's rules, apart from the editor so
//  they can be tested:
//
//    modes       Select (1 / 2 / 3, the select modes), UVPaint (4), WeightPaint (5, a rigged mesh),
//                Animate (6, a rigged mesh with clips), Ragdoll (7, a rigged mesh) are the edit modes;
//                View (the grave / tilde key, left of 1) shows the model as it is, with no edit
//                overlay. A mesh opens in View.
//    toggle      the View key from an edit mode enters View and remembers that mode; from View it
//                goes back to it. 1 to 7 leave View for their own mode.
//    edits       nothing edits in View: selection, G / R / S, the operators, the knife and paint
//                do nothing there (quietly); undo, redo and saving still work.
//    pose        the clip shown (MeshPose) is one per document, kept across modes; each mode
//                either shows it or shows rest (ShowsPose). View, UV paint, weight paint and
//                Animate show it (UV and weight paint's brushes see the posed surface); the
//                select modes edit positions and Ragdoll edits bodies on the rest bones, so they
//                show rest and keep the clip for the next mode that shows it.
//    bones       one switch per document shows or hides the bones (the toolbar's bone button and
//                the outliner's SKELETON eye; MeshEditor.Anim.cs), the only thing deciding
//                whether they draw, in every mode. Entering Animate or Ragdoll turns it on
//                (ShowsBonesOnEntry: a bone is what they edit); no mode ever turns it off, and the
//                person's toggle holds until then.
//    view        View's 3D view options (ViewOptions): its own shading kind (Editor3DViewSettings.
//                MeshViewShadingKind, Material Preview until one is chosen), so a shading chosen
//                in View doesn't change the edit modes' and the reverse; no X-ray; not an
//                edit-mode view (Blender's object mode: the arrow cursor).
//

namespace NoZ.Editor.Graphics3D;

public enum MeshEditorMode { Select, UVPaint, WeightPaint, View, Animate, Ragdoll }

public sealed class MeshEditorModes
{
    // A mesh opens in View, going back to selecting.
    public bool InView { get; private set; } = true;
    // The edit mode View goes back to.
    public MeshEditorMode Return { get; private set; } = MeshEditorMode.Select;

    public static bool Edits(MeshEditorMode mode) => mode != MeshEditorMode.View;

    // Whether the mode shows the clip shown (else rest, the clip kept).
    public static bool ShowsPose(MeshEditorMode mode) => mode switch
    {
        MeshEditorMode.View => true,
        MeshEditorMode.UVPaint => true,
        MeshEditorMode.WeightPaint => true,
        MeshEditorMode.Animate => true,
        MeshEditorMode.Select => false,
        MeshEditorMode.Ragdoll => false,
        _ => false,
    };

    // Whether entering the mode turns the bones on (the switch stays as it is otherwise).
    public static bool ShowsBonesOnEntry(MeshEditorMode mode) => mode is MeshEditorMode.Animate or MeshEditorMode.Ragdoll;

    // The mode the View key goes to from `current` (the editor's mode now).
    public MeshEditorMode Toggled(MeshEditorMode current) => current == MeshEditorMode.View ? Return : MeshEditorMode.View;

    // View entered from an edit mode (from View: nothing changes).
    public void Enter(MeshEditorMode from)
    {
        if (from == MeshEditorMode.View) return;
        Return = from;
        InView = true;
    }

    // View left (for `to`, or the mode it came from): the mode to go to.
    public MeshEditorMode Leave(MeshEditorMode? to = null)
    {
        InView = false;
        var mode = to ?? Return;
        return mode == MeshEditorMode.View ? MeshEditorMode.Select : mode;
    }

    // Back to a remembered state (MeshEditor.View.cs: the editor session's memory).
    public void Restore(bool inView, MeshEditorMode returnTo)
    {
        InView = inView;
        Return = returnTo == MeshEditorMode.View ? MeshEditorMode.Select : returnTo;
    }

    // The modes that edit a surface (a kit has none of its own).
    public static bool EditsSurface(MeshEditorMode mode) =>
        mode is MeshEditorMode.Select or MeshEditorMode.UVPaint or MeshEditorMode.WeightPaint;

    public enum BodyEditAction { Stay, BackToKit }

    // A mode asked while a kit's body is edited in it: the surface modes stay on the body,
    // View and the kit's own modes (Animate, Ragdoll) go back to the kit (in that mode).
    public static BodyEditAction FromBodyEdit(MeshEditorMode mode) => EditsSurface(mode) ? BodyEditAction.Stay : BodyEditAction.BackToKit;

    // View's 3D view options from the edit modes'.
    public static View3DOptions ViewOptions(View3DOptions edit) => edit with
    {
        ShadingKind = Editor3DViewSettings.MeshViewShadingKind,
        DefaultShading = View3DShading.Material,
        XRay = false,
        EditMode = false,
        CrosshairCursor = false,
    };
}
