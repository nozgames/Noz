//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The same mesh with other clips: a tool that bakes a clip at a time shares the vertices and the skeleton between all of them.
//

namespace NoZ;

public sealed partial class SkinnedMesh
{
    // Of one that was read and not uploaded (Read). Every array but the clips is this one's: nobody changes them in place.
    public SkinnedMesh Playing(params AnimationClip3D[] clips)
    {
        if (_renderMesh.Handle != nuint.Zero) throw new InvalidOperationException("Playing: the mesh is uploaded, and two can't own what the device has of it");
        foreach (var clip in clips)
            if (clip.JointCount != JointCount) throw new ArgumentException($"clip `{clip.Name}` has {clip.JointCount} joints, the mesh {JointCount}", nameof(clips));
        return new SkinnedMesh(Name)
        {
            Vertices = Vertices, Indices = Indices, JointNames = JointNames, Parents = Parents, InverseBindMatrices = InverseBindMatrices, RestPose = RestPose,
            RootTransform = RootTransform, Texture = Texture, Ragdoll = Ragdoll, Swing = Swing, Shines = Shines, BoundsMin = BoundsMin, BoundsMax = BoundsMax,
            SkinJointCount = SkinJointCount, JointBoxes = JointBoxes, WholeWeights = WholeWeights, HasNormalWeights = HasNormalWeights,
            Sockets = Sockets, Props = Props, Cameras = Cameras, Effects = Effects, Clips = clips,
        };
    }
}
