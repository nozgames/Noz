//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What moves the joints in a take, as one number: its samples, the skeleton they are on and what the game makes of the arms. What is
//  worked out of a clip for a part of a mesh is kept by it (Kept), so a clip that changed is another one, wherever it came from.
//

using System.Runtime.CompilerServices;

namespace NoZ.Art;

public static class TakeKey
{
    private static readonly ConditionalWeakTable<AnimationClip3D, object> Clips = [];
    private static readonly ConditionalWeakTable<Take, object> Takes = [];

    public static UInt128 Of(Take take) => (UInt128)Takes.GetValue(take, t => (t.Swung is { } swung ? Bones(t.Mesh, t.Turns).Add(swung.Turns) : Bones(t.Mesh, t.Turns)).Add(t.Fps).Done);

    // All that a mesh is before a clip is put on it: its skin too.
    public static UInt128 Of(SkinnedMesh mesh, Turns? turns) => Bones(mesh, turns).Add(mesh.Vertices).Add(mesh.Indices).Done;

    private static KeyOf Bones(SkinnedMesh mesh, Turns? turns)
    {
        var key = new KeyOf().Add(string.Join('\n', mesh.JointNames)).Add(mesh.Parents).Add(mesh.InverseBindMatrices).Add(mesh.RestPose).Add<System.Numerics.Matrix4x4>([mesh.RootTransform]).Add(turns?.Said ?? "");
        foreach (var clip in mesh.Clips) key.Add(Of(clip));
        // Props move joints of their own by their clips.
        foreach (var prop in mesh.Props) key.Add(prop.Joint).Add<System.Numerics.Matrix4x4>([prop.Local]).Add(prop.JointMap).Add(prop.Clip).Add(prop.ClipLoops ? 1 : 0).Add(prop.ClipJoints).Add(prop.KeyedBy);
        return key;
    }

    private static UInt128 Of(AnimationClip3D clip) => (UInt128)Clips.GetValue(clip, c =>
        new KeyOf().Add(c.SampleRate).Add(c.FrameCount).Add(c.JointCount).Add(c.Additive ? 1 : 0).Add(c.Samples).Done);
}
