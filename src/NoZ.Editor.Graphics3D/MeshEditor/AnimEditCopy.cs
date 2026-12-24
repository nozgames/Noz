//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Copy and paste of Animate's edit tracks between clips (the mesh editor's Ctrl+C / Ctrl+V and
//  `meshpose copy|paste`, MeshEditor.AnimCopy.cs; the edits: AnimEdits).
//
//  A copy is one bone's whole edit track in a clip (every rotation and translation key, its frame
//  and value), or every bone's (no bone selected). It lives on an in-memory clipboard for the
//  editor session (Clipboard; not the system clipboard), so it pastes into another clip of the
//  same mesh, the same clip, or a clip of another rigged mesh.
//
//  A paste puts each copied bone's track on the same-named bone of the target clip:
//
//    - the bone's edits there are replaced by the copied keys, at the same frame numbers (both
//      channels: a copied track with only rotation keys leaves the bone no translation keys);
//      bones the copy doesn't name keep their edits;
//    - keys past the target's last whole frame are dropped (counted in the message); a channel
//      whose keys all lie past it keeps its last key, moved to the last frame, so the bone still
//      ends where the copy ends;
//    - a bone the target rig doesn't have is skipped (named in the message); none left: refused;
//    - a variant's clips are its parent's: refused, as R / G are (MeshEditor.Variant.cs).
//
//  The result is a new edit set; the caller records the undo step and sets it (one step).
//

namespace NoZ.Editor.Graphics3D;

public sealed class AnimEditPaste
{
    // The target clip's edits after the paste (unchanged when refused).
    public required AnimEdits Edits { get; init; }
    // Why nothing was pasted (null: pasted).
    public string? Refused { get; init; }
    public bool Changed { get; init; }
    public string[] Pasted { get; init; } = [];
    public string[] Skipped { get; init; } = [];
    public int Keys { get; init; }
    public int Dropped { get; init; }
    public int Clamped { get; init; }
    public string Message { get; init; } = "";
}

public sealed class AnimEditCopy
{
    private readonly AnimEditBone[] _bones;

    private AnimEditCopy(string mesh, string clip, string? bone, AnimEditBone[] bones)
    {
        Mesh = mesh;
        Clip = clip;
        Bone = bone;
        _bones = bones;
    }

    // The editor session's clipboard.
    public static AnimEditCopy? Clipboard { get; set; }

    public string Mesh { get; }
    public string Clip { get; }
    // The bone copied (null: every bone's edits in the clip).
    public string? Bone { get; }
    public IReadOnlyList<AnimEditBone> Bones => _bones;
    public int KeyCount => _bones.Sum(b => b.Rotation.Length + b.Translation.Length);

    public string Text => Bone != null
        ? $"{Keys(KeyCount)} of {Bone} from {Clip}"
        : $"{Keys(KeyCount)} on {_bones.Length} bone{(_bones.Length == 1 ? "" : "s")} from {Clip}";

    private static string Keys(int n) => n == 1 ? "1 key" : $"{n} keys";

    // A bone's track (bone null: every bone's) of a clip's edits; null when there is none.
    public static AnimEditCopy? Take(string mesh, string clip, AnimEdits edits, string? bone)
    {
        if (bone != null)
            return edits.Find(bone) is { IsEmpty: false } track ? new AnimEditCopy(mesh, clip, bone, [track]) : null;
        return edits.IsEmpty ? null : new AnimEditCopy(mesh, clip, null, [.. edits.Bones.Where(b => !b.IsEmpty)]);
    }

    // The paste onto a clip's edits: lastFrame is its last whole frame, hasBone whether its rig
    // has a bone.
    public AnimEditPaste PasteOnto(AnimEdits target, string clip, int lastFrame, Func<string, bool> hasBone)
    {
        var edits = target;
        var pasted = new List<string>();
        var skipped = new List<string>();
        int keys = 0, dropped = 0, clamped = 0;
        foreach (var bone in _bones)
        {
            if (!hasBone(bone.Name))
            {
                skipped.Add(bone.Name);
                continue;
            }
            var rotation = Fit(bone.Rotation, lastFrame, ref dropped, ref clamped);
            var translation = Fit(bone.Translation, lastFrame, ref dropped, ref clamped);
            keys += rotation.Length + translation.Length;
            edits = edits.WithBone(new AnimEditBone(bone.Name, rotation, translation));
            pasted.Add(bone.Name);
        }
        var skippedText = skipped.Count > 0 ? $"; skipped (not in this rig): {string.Join(", ", skipped)}" : "";
        if (pasted.Count == 0)
            return new AnimEditPaste { Edits = target, Skipped = [.. skipped], Refused = $"none of the copied bones are in this rig ({string.Join(", ", skipped)})", Message = $"paste refused: none of the copied bones are in this rig ({string.Join(", ", skipped)})" };
        var changed = !edits.SameAs(target);
        var what = Bone != null ? $"{Keys(keys)} of {Bone}" : $"{Keys(keys)} on {pasted.Count} bone{(pasted.Count == 1 ? "" : "s")}";
        var message = $"pasted {what} from {Clip} onto {clip}" +
            (dropped > 0 ? $"; {Keys(dropped)} past frame {lastFrame} dropped" : "") +
            (clamped > 0 ? $"; {clamped} channel{(clamped == 1 ? "" : "s")} past the end keyed at frame {lastFrame}" : "") +
            skippedText + (changed ? "" : " (no change: the clip has these keys)");
        return new AnimEditPaste
        {
            Edits = edits, Changed = changed, Pasted = [.. pasted], Skipped = [.. skipped],
            Keys = keys, Dropped = dropped, Clamped = clamped, Message = message,
        };
    }

    // A document's clip: its edits as the document has them (else the file's), its last whole
    // frame and the document's rig. A variant's clip of its parent's: its layer's edits (none
    // before its first edit; the editor makes the layer when it commits).
    public AnimEditPaste PasteInto(MeshDocument document, MeshPoseClip clip)
    {
        var target = document.ClipEdits(clip.Name) ?? clip.Anim.Edits;
        var rig = document.Rig;
        var bones = document.Source.Bones;
        bool HasBone(string name) => rig != null ? rig.FindJoint(name) >= 0 : bones.Any(b => b.Name == name);
        return PasteOnto(target, clip.Name, Math.Max(0, (int)MathF.Floor(clip.EndFrame)), HasBone);
    }

    // A channel's keys up to the last frame; all past it: the last one, on the last frame.
    private static AnimKey[] Fit(AnimKey[] keys, int lastFrame, ref int dropped, ref int clamped)
    {
        var kept = keys.Where(k => k.Frame <= lastFrame).ToArray();
        if (kept.Length == keys.Length) return kept;
        if (kept.Length == 0)
        {
            dropped += keys.Length - 1;
            clamped++;
            return [new AnimKey(lastFrame, keys[^1].Value)];
        }
        dropped += keys.Length - kept.Length;
        return kept;
    }
}
