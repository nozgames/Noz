//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip mirrored left to right (load time; allocates). Joints pair by name (Left.../Right..., after any
//  "prefix:"); one without a partner is its own. A skeleton is seldom the same on both sides to the last
//  digit and its bones' axes needn't be, so what is mirrored is each joint's turn from its rest in model
//  space, across the plane X = 0, laid onto the partner's own rest; places are mirrored the same way, as
//  the offset from the rest.
//

using System.Numerics;

namespace NoZ;

public static class ClipMirror3D
{
    public static int[] Partners(SkinnedMesh mesh)
    {
        var partners = new int[mesh.JointCount];
        for (var j = 0; j < partners.Length; j++)
        {
            partners[j] = j;
            var name = mesh.JointNames[j];
            var from = name.LastIndexOf(':') + 1;
            var other = name.AsSpan(from).StartsWith("Left") ? string.Concat(name.AsSpan(0, from), "Right", name.AsSpan(from + 4))
                : name.AsSpan(from).StartsWith("Right") ? string.Concat(name.AsSpan(0, from), "Left", name.AsSpan(from + 5))
                : null;
            if (other != null && mesh.FindJoint(other) is var partner && partner >= 0)
                partners[j] = partner;
        }
        return partners;
    }

    public static AnimationClip3D Mirror(SkinnedMesh mesh, AnimationClip3D clip, string name)
    {
        var count = mesh.JointCount;
        var partners = Partners(mesh);
        var root = PoseLayers3D.RotationOf(mesh.RootTransform);
        var rest = Model(mesh, mesh.RestPose, root);
        var samples = new JointPose[clip.FrameCount * clip.JointCount];
        var turned = new Quaternion[count];
        for (var f = 0; f < clip.FrameCount; f++)
        {
            var frame = clip.GetFrame(f);
            var to = samples.AsSpan(f * clip.JointCount, clip.JointCount);
            var model = Model(mesh, frame, root);
            for (var j = 0; j < count; j++)
            {
                var p = partners[j];
                var parent = mesh.Parents[j];
                var turn = Quaternion.Concatenate(Quaternion.Conjugate(rest[p]), model[p]);
                turned[j] = Quaternion.Normalize(Quaternion.Concatenate(rest[j], new Quaternion(turn.X, -turn.Y, -turn.Z, turn.W)));
                var above = parent < 0 ? root : turned[parent];
                // The offset from the rest, in the model's space as it hangs on the parent at rest.
                var pp = mesh.Parents[p];
                var off = Vector3.Transform(frame[p].Translation - mesh.RestPose[p].Translation, pp < 0 ? root : rest[pp]);
                off.X = -off.X;
                to[j] = new JointPose(
                    mesh.RestPose[j].Translation + Vector3.Transform(off, Quaternion.Conjugate(parent < 0 ? root : rest[parent])),
                    Quaternion.Normalize(Quaternion.Concatenate(turned[j], Quaternion.Conjugate(above))),
                    frame[p].Scale);
            }
        }
        return new AnimationClip3D(name, clip.SampleRate, clip.FrameCount, clip.JointCount, clip.RootSpeed, samples, clip.Markers) { Loop = clip.Loop };
    }

    private static Quaternion[] Model(SkinnedMesh mesh, ReadOnlySpan<JointPose> pose, Quaternion root)
    {
        var model = new Quaternion[mesh.JointCount];
        for (var j = 0; j < model.Length; j++)
            model[j] = Quaternion.Normalize(Quaternion.Concatenate(pose[j].Rotation, mesh.Parents[j] < 0 ? root : model[mesh.Parents[j]]));
        return model;
    }
}
