//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  G / R / S on what the mesh editor places (MeshEditor.RigKeys.cs, MeshEditor.Placed.cs), apart
//  from the editor so they can be tested: where the key is pressed, what is selected and what may
//  move decide between starting the transform, going to the Bind Pose to start it, or a note in
//  the view saying why nothing moves and what to do instead. A key never does nothing silently there.
//
//    View        a placed thing selected (an effect, a prop, a socket or a camera from its
//                outliner row or a click in the view; a static mesh's part): G / R start on it
//                there, in View, with the clip shown or the Bind Pose (the move is made where it
//                is drawn and kept as its offset on its bind: MeshPlaced); S on what scales (a
//                prop, an effect, a part). A bone picked in the outliner, the Bind Pose shown:
//                the key enters Animate at the Bind Pose and starts on it (as 6, then the Bind
//                Pose row, then the key); with a clip shown a note says bones are edited at the
//                Bind Pose. What can't move (read-only: an inherited one, a held prop's own; S on
//                what doesn't scale; a kit's item or body, which has no placement of its own)
//                gets the note instead, View kept. Nothing picked: nothing, quietly.
//    Bind Pose   Animate with the Bind Pose shown (rig editing, MeshEditor.Rest.cs): G / R
//                start on the selection, S on a prop or an effect; nothing selected, a read-only
//                selection (a prop's own socket, a variant's rig) or S on a bone, socket or
//                camera: a note.
//    Clip        Animate on a clip: G / R key the selected bone; S (edits don't scale), clips that
//                can't be edited (a take, LIVE), no bone, or a socket, prop, effect or camera
//                selected (placed in View or at the Bind Pose): a note. A variant's clip of its
//                parent's takes the key into the variant's layer over it; the first one made says
//                so (AdjustedNote).
//    the mouse   the keys act on the view under the mouse (View3D.BeginTransform); one that would
//                act, pressed with the mouse elsewhere (over the outliner after a row's click),
//                says so instead of nothing.
//
//  Alt+G / Alt+R (DecideClear) put what sits on a bind back on it: a prop's, socket's or own
//  effect's offset position (Alt+G) or rotation (Alt+R) set to 0 0 0, the other kept, one undo
//  step (what typing 0 0 0 in its field does). Nothing is dragged: the mouse may be anywhere.
//
//    View        a prop, socket or effect selected: cleared there (posed or not: the offset is
//                on its bind); read-only or already 0 0 0: the note. A bone, camera, part or kit
//                item: what the keys are for. Nothing picked: nothing, quietly.
//    Bind Pose   a prop, socket or effect: cleared; already 0 0 0: "Prop staff has no offset"
//                (no rotation); read-only: the read-only note; a bone, a camera or nothing
//                selected: what the keys are for and what to do instead.
//    Clip        a bone: the "no change" edit key at the frame (Animate's own, unchanged); no
//                bone: a note; a socket or effect: it is placed in View or at the Bind Pose; a
//                camera: what the keys are for.
//

namespace NoZ.Editor.Graphics3D;

// What the rig editing selects (one at a time; MeshEditor.Rest.cs), and in View what is placed
// (MeshEditor.Placed.cs): a static mesh's parts (Part) and a kit's item or body (Item: no
// placement of its own, said in a note).
public enum MeshRestKind { None, Bone, Socket, Prop, Camera, Effect, Part, Item }

// Where a transform key is pressed.
public enum MeshRigKeyPlace { View, BindPose, Clip }

public enum MeshRigKeyAction
{
    Quiet,          // nothing, as before (View with nothing picked)
    Start,          // the transform starts on the selection (Alt+G / Alt+R: the clear, or on a
                    // clip the bone's "no change" key)
    EnterBindPose,  // Animate at the Bind Pose, the selection carried, then the transform
    Note,           // nothing moves: the note says why
}

public readonly record struct MeshRigKeyAnswer(MeshRigKeyAction Action, string? Note = null);

public static class MeshRigKeys
{
    public static string Key(View3DTransformMode mode) => mode switch
    {
        View3DTransformMode.Translate => "G",
        View3DTransformMode.Rotate => "R",
        _ => "S",
    };

    private static string Verb(View3DTransformMode mode) => mode switch
    {
        View3DTransformMode.Translate => "moves",
        View3DTransformMode.Rotate => "rotates",
        _ => "scales",
    };

    public static string KindName(MeshRestKind kind) => kind switch
    {
        MeshRestKind.Bone => "bone",
        MeshRestKind.Socket => "socket",
        MeshRestKind.Prop => "prop",
        MeshRestKind.Camera => "camera",
        MeshRestKind.Effect => "effect",
        MeshRestKind.Part => "part",
        MeshRestKind.Item => "kit part",
        _ => "nothing",
    };

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // What S scales (a part only in View: its vertices about their centre).
    public static bool Scales(MeshRestKind kind) => kind is MeshRestKind.Prop or MeshRestKind.Effect or MeshRestKind.Part;

    // What G / R / S move where it is, in View (MeshEditor.Placed.cs); a bone goes to the Bind Pose.
    public static bool MovesInView(MeshRestKind kind) =>
        kind is MeshRestKind.Socket or MeshRestKind.Prop or MeshRestKind.Camera or MeshRestKind.Effect or MeshRestKind.Part;

    // A note is what happened, then what to do (NoteBreak between: two lines in the view).
    public const char NoteBreak = '\n';

    public static string MouseNote(View3DTransformMode mode, MeshRestKind kind, string? name) =>
        $"{Key(mode)} {Verb(mode)} the {KindName(kind)} {name}{NoteBreak}with the mouse over the view";

    public static string AtBindPoseNote(View3DTransformMode mode, MeshRestKind kind, string? name) =>
        kind == MeshRestKind.Bone
            ? $"{Capital(KindName(kind))} {name} is moved at the Bind Pose{NoteBreak}click Bind Pose under ANIMATIONS, then {Key(mode)}"
            : $"{Capital(KindName(kind))} {name} is moved in View{NoteBreak}click its row (it goes to View), then {Key(mode)}";

    private static string ReadOnlyNote(MeshRestKind kind, string? name, string readOnly) =>
        $"{Capital(KindName(kind))} {name} is read-only here{NoteBreak}{readOnly}";

    private static string ScaleNote(MeshRestKind kind) => $"S scales a prop, an effect or a part{NoteBreak}G moves, R rotates the {KindName(kind)}";

    // A kit's item or its body: skinned to the body, nothing to place.
    public static string ItemNote(View3DTransformMode mode, string? name) =>
        $"Kit part {name ?? "-"} has no placement of its own{NoteBreak}it is skinned to the body: Tab edits its surface";

    // A variant's first edit of its parent's clip made the variant's layer over it: what that
    // means, then where the parent's own clip is changed.
    public static string AdjustedNote(string clip, string variant, string parent) =>
        $"{clip} is now adjusted for {variant} only{NoteBreak}{parent}'s own {clip} unchanged; Open parent for every {parent}";

    // The note on one line (the log, `expect note`).
    public static string OneLine(string note) => note.Replace(NoteBreak.ToString(), "; ");

    // kind / name: the selection (on a clip, Bone is the bone the keys key; a socket, effect or
    // camera the outliner shows selected). bindPoseShown: View's pose (else a clip). readOnly:
    // why the selection can't move at the Bind Pose (null: it can). clipRefusal: why the clip
    // shown can't take keys (null: it can). variant: the rig is a parent's (its own props move).
    public static MeshRigKeyAnswer Decide(MeshRigKeyPlace place, View3DTransformMode mode, MeshRestKind kind, string? name,
        bool overView, bool bindPoseShown = true, string? readOnly = null, string? clipRefusal = null, bool variant = false)
    {
        switch (place)
        {
            case MeshRigKeyPlace.View:
                if (kind == MeshRestKind.None) return new(MeshRigKeyAction.Quiet);
                if (kind == MeshRestKind.Item) return Note(ItemNote(mode, name));
                // A bone is moved at the Bind Pose; the rest where it is drawn, in View.
                if (kind == MeshRestKind.Bone && !bindPoseShown) return Note(AtBindPoseNote(mode, kind, name));
                if (readOnly != null) return Note(ReadOnlyNote(kind, name, readOnly));
                if (mode == View3DTransformMode.Resize && !Scales(kind)) return Note(ScaleNote(kind));
                if (!overView) return Note(MouseNote(mode, kind, name));
                return new(MovesInView(kind) ? MeshRigKeyAction.Start : MeshRigKeyAction.EnterBindPose);

            case MeshRigKeyPlace.BindPose:
                if (kind == MeshRestKind.None)
                    return Note(variant ? $"Nothing selected{NoteBreak}click one of its own props, then {Key(mode)}" : $"Nothing selected{NoteBreak}click a bone, socket, prop or camera, then {Key(mode)}");
                if (readOnly != null) return Note(ReadOnlyNote(kind, name, readOnly));
                if (mode == View3DTransformMode.Resize && !Scales(kind)) return Note(ScaleNote(kind));
                if (!overView) return Note(MouseNote(mode, kind, name));
                return new(MeshRigKeyAction.Start);

            default:
                if (kind == MeshRestKind.Bone)
                {
                    if (mode == View3DTransformMode.Resize) return Note($"S does nothing on a clip (edits don't scale){NoteBreak}G moves, R rotates the bone");
                    if (clipRefusal != null) return Note(clipRefusal);
                    if (!overView) return Note(MouseNote(mode, kind, name));
                    return new(MeshRigKeyAction.Start);
                }
                if (kind == MeshRestKind.None) return Note($"No bone selected{NoteBreak}click one in the view or under SKELETON, then {Key(mode)}");
                return Note(AtBindPoseNote(mode, kind, name));
        }
    }

    private static MeshRigKeyAnswer Note(string text) => new(MeshRigKeyAction.Note, text);

    // ---- Alt+G / Alt+R: back on the bind ----

    public static string ClearKey(bool rotation) => rotation ? "Alt+R" : "Alt+G";

    // What Alt+G / Alt+R clear: a prop's, socket's or effect's offset on its bind.
    public static bool Clears(MeshRestKind kind) => kind is MeshRestKind.Prop or MeshRestKind.Socket or MeshRestKind.Effect;

    private static string OffsetWord(bool rotation) => rotation ? "rotation" : "offset";

    public static string AlreadyClearNote(bool rotation, MeshRestKind kind, string? name) =>
        $"{Capital(KindName(kind))} {name} has no {OffsetWord(rotation)}{NoteBreak}" +
        (rotation ? "it is turned as its bind already" : "it sits on its bind already");

    private static string ClearAtBindPoseNote(bool rotation, MeshRestKind kind, string? name) =>
        $"{Capital(KindName(kind))} {name} is placed in View or at the Bind Pose{NoteBreak}click its row (View), then {ClearKey(rotation)}";

    // A bone or a camera: nothing to clear; what the key is for, and what moves this one (or
    // that nothing does here: a variant's bones, a held prop's).
    private static string ClearKindNote(bool rotation, MeshRestKind kind, bool atBindPose, string? readOnly = null)
    {
        var mode = rotation ? View3DTransformMode.Rotate : View3DTransformMode.Translate;
        // Short: the view may be narrow, and a bone's name long.
        var instead = readOnly != null ? $"the {KindName(kind)} is read-only here: {readOnly}"
            : kind == MeshRestKind.Bone
            ? $"{Key(mode)} {Verb(mode)} the bone (on a clip, {ClearKey(rotation)} keys it \"no change\")"
            : kind == MeshRestKind.Item ? "it is skinned to the body: nothing to put back"
            : $"{Key(mode)} {Verb(mode)} the {KindName(kind)}";
        return $"{ClearKey(rotation)} clears a prop's, socket's or effect's {OffsetWord(rotation)}, not a {KindName(kind)}'s{NoteBreak}{instead}";
    }

    // Alt+G (rotation false) / Alt+R (true). kind / name: the selection as Decide's. readOnly:
    // why it can't change (null: it can). alreadyClear: its offset position (rotation) is 0 0 0
    // already. variant: the rig is a parent's (its own props and effects change).
    public static MeshRigKeyAnswer DecideClear(MeshRigKeyPlace place, bool rotation, MeshRestKind kind, string? name,
        bool bindPoseShown = true, string? readOnly = null, bool alreadyClear = false, bool variant = false)
    {
        switch (place)
        {
            case MeshRigKeyPlace.View:
                // Cleared where it is: the offset is on its bind, the clip shown or not.
                if (kind == MeshRestKind.None) return new(MeshRigKeyAction.Quiet);
                if (!Clears(kind)) return Note(ClearKindNote(rotation, kind, atBindPose: false, kind == MeshRestKind.Bone && !bindPoseShown ? null : readOnly));
                if (readOnly != null) return Note(ReadOnlyNote(kind, name, readOnly));
                if (alreadyClear) return Note(AlreadyClearNote(rotation, kind, name));
                return new(MeshRigKeyAction.Start);

            case MeshRigKeyPlace.BindPose:
                if (kind == MeshRestKind.None)
                    return Note(variant ? $"Nothing selected{NoteBreak}click one of its own props or effects, then {ClearKey(rotation)}"
                        : $"Nothing selected{NoteBreak}click a prop, socket or effect, then {ClearKey(rotation)}");
                if (!Clears(kind)) return Note(ClearKindNote(rotation, kind, atBindPose: true, readOnly));
                if (readOnly != null) return Note(ReadOnlyNote(kind, name, readOnly));
                if (alreadyClear) return Note(AlreadyClearNote(rotation, kind, name));
                return new(MeshRigKeyAction.Start);

            default:
                // A bone: Animate's "no change" key, as it always was (its own refusals included).
                if (kind == MeshRestKind.Bone) return new(MeshRigKeyAction.Start);
                if (kind == MeshRestKind.None) return Note($"No bone selected{NoteBreak}click one in the view or under SKELETON, then {ClearKey(rotation)}");
                if (!Clears(kind)) return Note(ClearKindNote(rotation, kind, atBindPose: false));
                return Note(ClearAtBindPoseNote(rotation, kind, name));
        }
    }

    // 6: Animate enters at the Bind Pose (editing the rig) when the mesh has no clips, or when
    // the Bind Pose is the person's choice and still shown; else on the clip shown (or the first:
    // a mesh just opened shows rest without a choice, and 6 then R keys a clip, never the rig).
    public static bool EntersAtBindPose(int clips, bool bindPoseChosen, bool clipShown, bool live) =>
        clips == 0 || (bindPoseChosen && !clipShown && !live);

    // A click on an outliner row (a socket, prop, effect or camera): what is selected after it
    // (null: nothing). At the Bind Pose a row selects, a second click too (as a bone's row and a
    // click in the view; a click on nothing in the view or Escape clears); elsewhere it is a
    // highlight, and a second click takes it off.
    public static string? RowPick(bool bindPose, string? selected, string row) =>
        bindPose || selected != row ? row : null;
}
