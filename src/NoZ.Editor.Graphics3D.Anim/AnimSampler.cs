//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip's pose at a frame for a rig: the one evaluation the bake (RigImporter.BakeClip,
//  every baked frame) and the mesh editor's pose preview (MeshPose, at the frame shown)
//  share, so a baked frame and the preview at its time are the same pose bit for bit.
//
//    base     the rest pose with every keyed bone at rest * (key rotation, offset, scale): the
//             generated clip (AnimFile's bones).
//    edits    each edited bone's offset at that frame (AnimEdits: the curves, held before
//             the first key and after the last, wrapped on a looping clip) applied in the bone's
//             own frame (Apply). With no edits the base comes out untouched (an offset that is
//             exactly nothing is skipped too), so a clip without edits bakes as it always did.
//    solving  OffsetFor: the offset that turns a base local pose into a wanted one, and
//             LocalFor: the local pose that puts a joint at a model-space pose under its parent:
//             together, posing a bone to P at frame f gives P at f whatever the base does there.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class AnimSampler
{
    private readonly IAnimRig _rig;
    private readonly AnimFile _anim;
    private readonly (int Joint, AnimBone Bone)[] _keyed;

    public AnimSampler(IAnimRig rig, AnimFile anim, List<MeshDiagnostic>? diagnostics = null)
    {
        _rig = rig;
        _anim = anim;
        var keyed = new List<(int, AnimBone)>();
        foreach (var bone in anim.Bones)
        {
            var joint = rig.FindJoint(bone.Name);
            if (joint < 0)
                diagnostics?.Add(new MeshDiagnostic(anim.File, bone.Line, bone.Column, $"bone `{bone.Name}` isn't in the mesh; its keys are ignored"));
            else
                keyed.Add((joint, bone));
        }
        _keyed = [.. keyed];
        BaseEdits = anim.BaseEdits;
    }

    public IAnimRig Rig => _rig;
    public AnimFile Anim => _anim;

    // The edits' loop period in frames (0: the clip doesn't loop): the file's flag, or one given
    // (the mesh editor's loop button before it is saved).
    public float Period => PeriodFor(_anim.Loop == true);
    public float PeriodFor(bool loops) => loops ? _anim.EndFrame : 0f;

    // A layer's base edits (AnimFile.BaseEdits: its parent clip's own) as the base uses them; the
    // mesh editor puts the parent document's unsaved ones here (MeshPose.BaseEditsFor).
    public AnimEdits BaseEdits { get; set; } = AnimEdits.Empty;
    // Only set on an editor sampler. The importer evaluates additive tracks on identity.
    public AnimSampler? PreviewBase { get; set; }
    public AnimEdits? PreviewEdits { get; set; }
    public bool PreviewRest { get; set; }

    // The generated clip at a frame (the clip's own fps frames); a layer's base is its parent
    // clip with that clip's own edits (BaseEdits), wrapping as `loops` says (null: the file's flag).
    public void Base(float frame, Span<JointPose> local, bool? loops = null)
    {
        if (_anim.Additive == null || PreviewRest)
            _rig.RestPose.CopyTo(local);
        else if (PreviewBase is { } preview)
        {
            var at = frame * preview.Anim.Fps / _anim.Fps;
            var end = preview.Anim.EndFrame;
            preview.Evaluate(preview.Period > 0 ? at % end : Math.Min(at, end), PreviewEdits, local);
        }
        else
            local[.._rig.JointCount].Fill(JointPose.Identity);
        foreach (var (joint, bone) in _keyed)
        {
            var (rotation, translation, scale) = AnimFile.Sample(bone, frame);
            ref readonly var rest = ref _rig.RestPose[joint];
            local[joint] = new JointPose(rest.Translation + Vector3.Transform(translation * rest.Scale, rest.Rotation),
                Quaternion.Normalize(rest.Rotation * rotation), rest.Scale * scale);
        }
        ApplyEdits(frame, BaseEdits, local, loops ?? _anim.Loop == true);
    }

    // The final clip at a frame: the base with the edits' offsets (edits null or empty: the base).
    public void Evaluate(float frame, AnimEdits? edits, Span<JointPose> local) =>
        Evaluate(frame, edits, local, _anim.Loop == true);

    // The same, the edits wrapping as `loops` says (not the file's flag).
    public void Evaluate(float frame, AnimEdits? edits, Span<JointPose> local, bool loops)
    {
        Base(frame, local, loops);
        ApplyEdits(frame, edits, local, loops);
    }

    private void ApplyEdits(float frame, AnimEdits? edits, Span<JointPose> local, bool loops)
    {
        if (edits == null || edits.IsEmpty) return;
        var period = PeriodFor(loops);
        foreach (var bone in edits.Bones)
        {
            var joint = _rig.FindJoint(bone.Name);
            if (joint < 0) continue;
            var (rotation, translation) = bone.Offset(frame, period);
            if (rotation.IsIdentity && translation == Vector3.Zero) continue;
            local[joint] = Apply(local[joint], rotation, translation);
        }
    }

    // A joint's edit offset at a frame (identity and zero without edits on it).
    public (Quaternion Rotation, Vector3 Translation) Offset(AnimEdits? edits, string bone, float frame) =>
        edits?.Find(bone) is { } b ? b.Offset(frame, Period) : (Quaternion.Identity, Vector3.Zero);

    // An offset applied in the bone's own frame: the rotation after the pose's (bone space), the
    // translation along the posed bone's axes, scaled with it.
    public static JointPose Apply(in JointPose pose, Quaternion rotation, Vector3 translation) =>
        new(pose.Translation + Vector3.Transform(translation * pose.Scale, pose.Rotation),
            Quaternion.Normalize(pose.Rotation * rotation), pose.Scale);

    // The offset that makes Apply(basePose, offset) the wanted local pose (scale as the base's).
    public static (Quaternion Rotation, Vector3 Translation) OffsetFor(in JointPose basePose, in JointPose wanted)
    {
        var inverse = Quaternion.Conjugate(basePose.Rotation);
        var rotation = Quaternion.Normalize(inverse * wanted.Rotation);
        var translation = Vector3.Transform(wanted.Translation - basePose.Translation, inverse) / NonZero(basePose.Scale);
        return (rotation, translation);
    }

    // The local pose (relative to the parent's model-space pose) that puts a joint at a
    // model-space rotation and head, its scale kept.
    public static JointPose LocalFor(in JointPose parentModel, Quaternion rotation, Vector3 head, Vector3 scale)
    {
        var inverse = Quaternion.Conjugate(parentModel.Rotation);
        return new JointPose(Vector3.Transform(head - parentModel.Translation, inverse) / NonZero(parentModel.Scale),
            Quaternion.Normalize(inverse * rotation), scale);
    }

    private static Vector3 NonZero(Vector3 scale) =>
        new(scale.X != 0f ? scale.X : 1f, scale.Y != 0f ? scale.Y : 1f, scale.Z != 0f ? scale.Z : 1f);

    // Model-space poses of every joint from local ones (root at identity), as quaternions (no
    // matrix decomposition): what OffsetFor and LocalFor work with.
    public static void ModelPoses(ReadOnlySpan<int> parents, ReadOnlySpan<JointPose> local, Span<JointPose> model)
    {
        for (var j = 0; j < local.Length; j++)
        {
            var parent = parents[j];
            if (parent < 0)
            {
                model[j] = local[j];
                continue;
            }
            ref readonly var p = ref model[parent];
            model[j] = new JointPose(p.Translation + Vector3.Transform(local[j].Translation * p.Scale, p.Rotation),
                Quaternion.Normalize(p.Rotation * local[j].Rotation), p.Scale * local[j].Scale);
        }
    }
}
