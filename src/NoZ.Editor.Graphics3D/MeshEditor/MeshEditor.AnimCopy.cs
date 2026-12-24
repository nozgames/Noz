//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Animate mode's copy and paste of edits between clips (the rules: AnimEditCopy.cs).
//
//    Ctrl+C      (View3DAction.CopyEdits; the command "Copy Bone Edits") copies the selected
//                bone's edit track in the clip shown, every key; with no bone selected, every
//                bone's edits in the clip. The document doesn't change; the log says what was
//                copied ("copied 3 keys of rifle/mag from rifle_idle"). Nothing to copy leaves
//                the clipboard as it was.
//    Ctrl+V      (View3DAction.PasteEdits; "Paste Bone Edits") pastes onto the same-named bones
//                of the clip shown (another clip, or the same one; another rigged mesh too): each
//                copied bone's edits there are replaced by the copied keys at the same frames.
//                Keys past the clip's last frame are dropped (a channel with every key past it
//                keeps its last one, on the last frame); bones the rig doesn't have are skipped;
//                both are in the log. One undo step; in a variant it goes into its layer over the
//                parent's clip, as R / G (made by it when there is none yet); a take or LIVE refuses it.
//
//  Both act only in Animate (elsewhere a log line says so) and not while a transform or a
//  timeline drag runs. Script verbs: meshpose copy | paste | expect clipboard none|<bone,..|all> [keys].
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private Command[] AnimCopyCommands() =>
    [
        new("Copy Bone Edits", () => CopyBoneEdits(), View3DControls.Shortcuts(View3DAction.CopyEdits)),
        new("Paste Bone Edits", () => PasteBoneEdits(), View3DControls.Shortcuts(View3DAction.PasteEdits)),
    ];

    private bool CanCopyEdits(string what)
    {
        if (!_animating || _pose.Clip == null || IsRestEdit)
        {
            Log.Info($"{what} bone edits: Animate mode on a clip only (6; at the Bind Pose there are no edits)");
            return false;
        }
        return !View.IsTransforming && !View.IsModal && _timelineDrag == TimelineDrag.None;
    }

    private bool CopyBoneEdits()
    {
        if (!CanCopyEdits("copy") || _pose.Clip is not { } clip) return false;
        var copy = AnimEditCopy.Take(_document.Name, clip.Name, SavedEdits(clip), _animBone);
        if (copy == null)
        {
            _lastAnim = _animBone != null ? $"nothing copied: {_animBone} has no edits in {clip.Name}" : $"nothing copied: {clip.Name} has no edits";
            Log.Info("animate: " + _lastAnim);
            return false;
        }
        AnimEditCopy.Clipboard = copy;
        _lastAnim = "copied " + copy.Text;
        Log.Info("animate: " + _lastAnim);
        return true;
    }

    private bool PasteBoneEdits()
    {
        if (!CanCopyEdits("paste") || _pose.Clip is not { } clip) return false;
        if (AnimEditCopy.Clipboard is not { } copy)
        {
            _lastAnim = "nothing to paste (Ctrl+C on a bone in Animate first)";
            Log.Info("animate: " + _lastAnim);
            return false;
        }
        if (RefuseClipEdits()) return false;
        var paste = copy.PasteInto(_document, clip);
        if (paste.Refused != null || !paste.Changed)
        {
            _lastAnim = paste.Message;
            Log.Info("animate: " + paste.Message);
            return false;
        }
        if (_pose.Playing) SetAnimFrame(AnimFrame);
        _animDiamond = null;
        CommitEdits(clip, paste.Edits, paste.Message);
        Log.Info("animate: " + paste.Message);
        return true;
    }

    // ---- script verbs (meshpose) ----

    private static bool IsAnimCopyVerb(string verb, string[] args) =>
        verb is "copy" or "paste" || (verb == "expect" && args.Length > 2 && args[2].Equals("clipboard", StringComparison.OrdinalIgnoreCase));

    private string? RunAnimCopyVerb(string verb, string[] args)
    {
        if (verb == "expect") return ExpectClipboard(args);
        if (!_animating) return "meshpose: not in Animate mode (meshpose mode on)";
        if (verb == "copy") CopyBoneEdits();
        else PasteBoneEdits();
        return null;
    }

    // expect clipboard none | <bone,..> | all [keys]: the bones copied (sorted; all: every bone's
    // edits of a clip, whatever they are) and how many keys.
    private string? ExpectClipboard(string[] args)
    {
        const string usage = "meshpose: expect clipboard none | <bone,..> | all [keys]";
        if (args.Length < 4) return usage;
        var copy = AnimEditCopy.Clipboard;
        var have = copy == null ? "none" : string.Join(",", copy.Bones.Select(b => b.Name).Order(StringComparer.Ordinal));
        var shown = copy == null ? "none" : $"{have} ({copy.Text})";
        if (args[3] == "none") return copy == null ? null : $"meshpose: expected an empty clipboard, it has {shown}";
        if (copy == null) return $"meshpose: expected {args[3]} on the clipboard, it is empty";
        if (args[3] == "all")
        {
            if (copy.Bone != null) return $"meshpose: expected every bone's edits on the clipboard, it has {shown}";
        }
        else
        {
            var want = string.Join(",", args[3].Split(',').Select(b => ResolveBone(b) ?? b).Order(StringComparer.Ordinal));
            if (want != have) return $"meshpose: expected {args[3]} on the clipboard, it has {shown}";
        }
        if (args.Length > 4)
        {
            if (!int.TryParse(args[4], out var keys)) return usage;
            if (keys != copy.KeyCount) return $"meshpose: expected {keys} keys on the clipboard, it has {shown}";
        }
        return null;
    }
}
