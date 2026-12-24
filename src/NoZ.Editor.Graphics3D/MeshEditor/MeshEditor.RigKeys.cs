//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  G / R / S on the rig (the rules: MeshRigKeys): read before the view's own Move / Rotate /
//  Scale commands (Workspace runs PreUpdate first), in View and in Animate, so a key that would
//  do nothing says why in the view instead.
//
//    View        an effect, prop, socket or camera selected (or a static mesh's parts): G / R / S
//                start there, where it is drawn (MeshEditor.Placed.cs); a kit's item or body: a
//                note (no placement of its own). A bone highlighted in the outliner with the Bind
//                Pose shown: G / R enter Animate at the Bind Pose with it selected and start the
//                transform at once; with a clip shown, a note says bones are edited at the Bind
//                Pose. Nothing picked: nothing (quietly).
//    6           enters Animate at the Bind Pose when the Bind Pose is what the person chose
//                (its row, Escape, the Bind Pose command) and no clip has been shown since; a
//                mesh just opened (rest shown, nothing chosen) still enters on its first clip, so
//                6 then R keys a clip and never edits the rig unasked.
//    carried     entering Animate at the Bind Pose takes what was picked before (a bone's
//                highlight, a socket, an effect, a camera) as the selection, and the outliner
//                shows that one selected.
//    Alt+G / R   (MeshRigKeys.DecideClear) at the Bind Pose the selected prop's, socket's or own
//                effect's offset position (Alt+G) or rotation (Alt+R) back to 0 0 0, the other
//                kept, one undo step, through the edits its fields make (MeshRestEdit.ClearOffset);
//                the mouse may be anywhere. In View the selected prop, socket or effect is cleared
//                there (posed or not); on a clip a bone gets Animate's "no change" key (handed back
//                to MeshEditor.AnimEdit.cs's ZeroKey, as before). `meshrest clear
//                position|rotation` is the same answer.
//    the note    two lines in the view (what happened, then what to do), above the strip along
//                the bottom, for a few seconds or until a transform starts (and in the log):
//                every G / R / S that moves nothing in Animate or at the Bind Pose, every Alt+G /
//                Alt+R that clears nothing (already 0 0 0, read-only, a bone, a camera, nothing
//                selected, on a clip without a bone), and a refused rig edit (Refuse). `meshrest
//                info` shows the last; `meshrest expect note <text>|none`.
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const float KeyNoteSeconds = 4f;
    private const float KeyNoteGap = 14f;

    private string? _keyNote;
    private float _keyNoteUntil;
    private string _lastKeyNote = "none";
    // The Bind Pose is what the person chose (its row, Escape, the command, rig editing).
    private bool _bindPoseChosen;

    // What a person picked outside rig editing (View's selection, the outliner's highlight):
    // what entering the Bind Pose takes as its selection (not a part or a kit's item).
    private (MeshRestKind Kind, string? Name) PickedSelection() =>
        ViewPlaced() is var (kind, name) && kind is not (MeshRestKind.Part or MeshRestKind.Item) ? (kind, name) : (MeshRestKind.None, null);

    // On a clip: the bone the keys key, else what the outliner shows selected that only the Bind
    // Pose moves.
    private (MeshRestKind Kind, string? Name) ClipSelection() =>
        _animBone != null ? (MeshRestKind.Bone, _animBone)
        : _selectedCamera != null ? (MeshRestKind.Camera, _selectedCamera)
        : _selectedEffect != null ? (MeshRestKind.Effect, _selectedEffect)
        : _highlightSocket != null ? (MeshRestKind.Socket, _highlightSocket)
        : (MeshRestKind.None, null);

    // Entering the Bind Pose: what was picked becomes the one selected thing.
    private void CarryPicked()
    {
        var (kind, name) = PickedSelection();
        if (kind != MeshRestKind.None) SelectRest(kind, name);
    }

    private bool PressedTransformKey(out View3DTransformMode mode)
    {
        mode = View3DControls.WasKeyPressed(View3DAction.Grab) ? View3DTransformMode.Translate
            : View3DControls.WasKeyPressed(View3DAction.Rotate) ? View3DTransformMode.Rotate
            : View3DControls.WasKeyPressed(View3DAction.Scale) ? View3DTransformMode.Resize
            : (View3DTransformMode)(-1);
        return mode >= 0;
    }

    // Before the view's input (PreUpdate, View and Animate): true when a transform key was
    // answered here (it doesn't reach the view's commands).
    private bool UpdateRigKeys()
    {
        if (View.IsTransforming || View.IsModal || UI.HasHot() || UI.IsPopupMenuOpen() ||
            CommandPalette.IsOpen || AssetPalette.IsOpen || ConfirmDialog.IsVisible || AssetBrowser.IsOpen)
            return false;
        MeshRigKeyPlace place;
        // View: a static mesh's too (its effects, cameras, parts: MeshEditor.Placed.cs).
        if (IsViewing) place = MeshRigKeyPlace.View;
        else if (!IsRigged) return false;
        else if (IsRestEdit) place = MeshRigKeyPlace.BindPose;
        else if (_animating) place = MeshRigKeyPlace.Clip;
        else return false;
        // View answers only for something picked: otherwise the keys stay the view's (quiet).
        if (place == MeshRigKeyPlace.View && ViewPlaced().Kind == MeshRestKind.None) return false;
        // Alt+G / Alt+R in View and at the Bind Pose (on a clip: Animate's input, as always).
        if (place != MeshRigKeyPlace.Clip && PressedClearKey(out var rotation))
        {
            AnswerClearKey(place, rotation);
            return true;
        }
        if (!PressedTransformKey(out var mode)) return false;
        AnswerRigKey(place, mode);
        return true;
    }

    private void AnswerRigKey(MeshRigKeyPlace place, View3DTransformMode mode)
    {
        var (kind, name) = place switch
        {
            MeshRigKeyPlace.View => ViewPlaced(),
            MeshRigKeyPlace.BindPose => (RestSelected, RestSelectedName),
            _ => ClipSelection(),
        };
        var readOnly = place == MeshRigKeyPlace.View ? PlacedReadOnly(kind, name)
            : place != MeshRigKeyPlace.Clip && name != null && _document.Rig != null ? RestNote(kind, name) : null;
        var answer = MeshRigKeys.Decide(place, mode, kind, name, View.IsOverScene, bindPoseShown: !_pose.Shown, readOnly,
            place == MeshRigKeyPlace.Clip ? ClipEditsRefusal() : null, IsVariant);
        switch (answer.Action)
        {
            case MeshRigKeyAction.Start:
                _keyNote = null;
                View.BeginTransform(mode);
                break;
            case MeshRigKeyAction.EnterBindPose:
                if (!EnterRestEdit())
                {
                    KeyNote($"The rig can't be edited here{MeshRigKeys.NoteBreak}{_document.RigError ?? "Animate can't be entered (see the log)"}");
                    break;
                }
                // At the Bind Pose now, the pick carried: its own answer (it starts).
                AnswerRigKey(MeshRigKeyPlace.BindPose, mode);
                break;
            case MeshRigKeyAction.Note:
                KeyNote(answer.Note!);
                break;
        }
    }

    // Alt+G (false) / Alt+R (true).
    private static bool PressedClearKey(out bool rotation)
    {
        rotation = View3DControls.WasKeyPressed(View3DAction.ZeroRotation);
        return rotation || View3DControls.WasKeyPressed(View3DAction.ZeroTranslation);
    }

    // Alt+G / Alt+R (and `meshrest clear`): at the Bind Pose the selection's offset position or
    // rotation back to 0 0 0; from View on a picked socket or effect, the Bind Pose first; on a
    // clip the selected bone's "no change" key; a note wherever nothing changes.
    private void AnswerClearKey(MeshRigKeyPlace place, bool rotation)
    {
        var (kind, name) = place switch
        {
            MeshRigKeyPlace.View => ViewPlaced(),
            MeshRigKeyPlace.BindPose => (RestSelected, RestSelectedName),
            _ => ClipSelection(),
        };
        var source = _document.Source;
        var readOnly = place == MeshRigKeyPlace.View ? PlacedReadOnly(kind, name)
            : place != MeshRigKeyPlace.Clip && name != null && _document.Rig != null ? RestNote(kind, name) : null;
        var alreadyClear = place != MeshRigKeyPlace.Clip && name != null && MeshRestEdit.IsOffsetClear(source, kind, name, rotation);
        var answer = MeshRigKeys.DecideClear(place, rotation, kind, name, bindPoseShown: !_pose.Shown, readOnly, alreadyClear, IsVariant);
        switch (answer.Action)
        {
            case MeshRigKeyAction.Start when place == MeshRigKeyPlace.Clip:
                _keyNote = null;
                ZeroKey(rotation ? AnimChannel.Rotation : AnimChannel.Translation);
                break;
            case MeshRigKeyAction.Start:
            {
                // A note about an earlier key that did nothing is gone: this one acts.
                _keyNote = null;
                var what = $"{KindName(kind)} {name} {(rotation ? "rotation" : "offset")} cleared";
                if (TryRig(s => MeshRestEdit.ClearOffset(s, kind, name!, rotation), what))
                    Log.Info("mesh editor: " + what);
                break;
            }
            case MeshRigKeyAction.EnterBindPose:
                if (!EnterRestEdit())
                {
                    KeyNote($"The rig can't be edited here{MeshRigKeys.NoteBreak}{_document.RigError ?? "Animate can't be entered (see the log)"}");
                    break;
                }
                // At the Bind Pose now, the pick carried: its own answer (it clears).
                AnswerClearKey(MeshRigKeyPlace.BindPose, rotation);
                break;
            case MeshRigKeyAction.Note:
                KeyNote(answer.Note!);
                break;
        }
    }

    // `meshrest clear position|rotation`: the key's answer where the editor is (View, the Bind
    // Pose, a clip), without the key.
    private string? RunClear(bool rotation)
    {
        MeshRigKeyPlace place;
        if (IsViewing) place = MeshRigKeyPlace.View;
        else if (IsRestEdit) place = MeshRigKeyPlace.BindPose;
        else if (_animating) place = MeshRigKeyPlace.Clip;
        else return "meshrest: clear is a key of View and Animate (6)";
        if (place == MeshRigKeyPlace.View && ViewPlaced().Kind == MeshRestKind.None)
        {
            Log.Info($"meshrest: {MeshRigKeys.ClearKey(rotation)} in View with nothing picked does nothing");
            return null;
        }
        AnswerClearKey(place, rotation);
        return null;
    }

    // During a transform the view takes the keys; one it ignores for the selection (S on a bone)
    // is said in the view.
    private void UpdateRigKeysWhileTransforming()
    {
        if (_restXform == null && _animXform == null) return;
        if (View3DControls.WasKeyPressed(View3DAction.Scale) && !((IView3DTransformTarget)this).CanTransform(View3DTransformMode.Resize))
            KeyNote(MeshRigKeys.Decide(_restXform != null ? MeshRigKeyPlace.BindPose : MeshRigKeyPlace.Clip, View3DTransformMode.Resize,
                _restXform?.Kind ?? MeshRestKind.Bone, _restXform?.Name ?? _animBone, overView: true).Note ?? "S does nothing here");
    }

    private void KeyNote(string text)
    {
        _keyNote = text;
        _lastKeyNote = text;
        _keyNoteUntil = Time.TotalTime + KeyNoteSeconds;
        Log.Info("mesh editor: " + MeshRigKeys.OneLine(text));
    }

    // UpdateUI: the note, centred above the strip along the bottom (not a widget: clicks go
    // through to the view).
    private void KeyNoteUI()
    {
        if (_keyNote == null) return;
        // Gone with its time, or once something moves (it was about a key that didn't).
        if (Time.TotalTime >= _keyNoteUntil || View.IsTransforming)
        {
            _keyNote = null;
            return;
        }
        var strip = !_animating || IsViewing ? 0f : IsRestEdit ? TimelineRowHeight + 12f : TimelineRulerHeight + 2 * TimelineRowHeight + 8f;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Center, AlignY = Align.Max, Width = Size.Fit, Height = Size.Fit,
                   Margin = EdgeInsets.Bottom(strip + KeyNoteGap),
                   Padding = new EdgeInsets(6f, 12f, 6f, 12f), BorderRadius = 4f,
                   Background = EditorStyle.Palette.Popup.WithAlpha(0.92f),
               }))
        using (UI.BeginColumn(ContainerStyle.Default with { Spacing = 2f }))
        {
            // What happened, then what to do (dimmer).
            var lineBreak = _keyNote.IndexOf(MeshRigKeys.NoteBreak);
            UI.Text(lineBreak < 0 ? _keyNote : _keyNote[..lineBreak], EditorStyle.Text.Primary);
            if (lineBreak >= 0) UI.Text(_keyNote[(lineBreak + 1)..], EditorStyle.Text.Secondary);
        }
    }

    private string KeyNoteText() => $"note {(_keyNote != null ? "shown" : "none")}: {MeshRigKeys.OneLine(_lastKeyNote)}";

    // `meshrest expect note <text>|none`: the note shown now (none: no note in the view).
    private string? ExpectKeyNote(string[] args)
    {
        var want = string.Join(' ', args.Skip(3));
        if (want is "none" or "-")
            return _keyNote == null ? null : $"meshrest: expected no note, the view shows '{MeshRigKeys.OneLine(_keyNote)}'";
        var shown = _keyNote != null ? MeshRigKeys.OneLine(_keyNote) : null;
        return shown != null && shown.Contains(want, StringComparison.OrdinalIgnoreCase) ? null
            : $"meshrest: expected a note with '{want}', {(shown != null ? $"the view shows '{shown}'" : $"none shown (last: '{MeshRigKeys.OneLine(_lastKeyNote)}')")}";
    }
}
