//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a mesh places on a bind (a prop, a socket, a camera, an own effect), moved where the view
//  draws it (MeshEditor.Placed.cs: View's G / R / S), with no UI so it is tested. Each thing is
//  an offset on its bind (a bone, a socket, or the model), and its frame at rest is
//  offset * bind (MeshRestEdit.PropRest, SocketRest, CameraRest, MeshEffectEdit.Rest). A clip
//  shown moves the bind with its bone: drawn = rest * pose, where pose is the bone's rest frame
//  undone and its posed frame applied (Pose; the identity at rest and in model space). A move
//  made where it is drawn (delta, model space) is the move pose * delta * pose^-1 at rest
//  (AtRest), which the rest edits keep on the bind: the same offset the Bind Pose's G / R give.
//  S scales a prop or an effect uniformly about its origin, posed or not.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshPlaced
{
    // The bone whose pose moves its bind (null: model space, or a socket on none).
    public static string? BindBone(MeshFile mesh, MeshRestKind kind, string name)
    {
        string? SocketBone(string? socket) => socket != null ? mesh.Sockets.Find(s => s.Name == socket)?.Bone : null;
        return kind switch
        {
            MeshRestKind.Socket => mesh.Sockets.Find(s => s.Name == name)?.Bone,
            MeshRestKind.Camera => mesh.FindCamera(name)?.Bone,
            MeshRestKind.Effect when mesh.Effects.Find(e => e.Name == name) is { } effect => effect.Bone ?? SocketBone(effect.Socket),
            MeshRestKind.Prop when mesh.Props.Find(p => p.Name == name) is { } prop => prop.Bone ?? SocketBone(prop.Socket),
            _ => null,
        };
    }

    // Its frame at rest, without its scale (null: no own thing of that kind and name).
    public static Matrix4x4? Rest(MeshFile mesh, MeshRestKind kind, string name) => kind switch
    {
        MeshRestKind.Socket when mesh.Sockets.Find(s => s.Name == name) is { } socket => MeshRestEdit.SocketRest(mesh, socket),
        MeshRestKind.Camera when mesh.FindCamera(name) is { } camera => MeshRestEdit.CameraRest(mesh, camera),
        MeshRestKind.Effect when mesh.Effects.Find(e => e.Name == name) is { } effect => MeshEffectEdit.Rest(mesh, effect),
        MeshRestKind.Prop when mesh.Props.Find(p => p.Name == name) is { } prop => MeshRestEdit.PropRest(mesh, prop),
        _ => null,
    };

    // How the pose shown moves a bind on a joint: its rest frame undone, its posed frame applied.
    public static Matrix4x4 Pose(in Matrix4x4 restJoint, in Matrix4x4 posedJoint) =>
        Matrix4x4.Invert(restJoint, out var unrest) ? unrest * posedJoint : Matrix4x4.Identity;

    // A move made where the pose draws it, as the move at rest.
    public static Matrix4x4 AtRest(in Matrix4x4 drawnDelta, in Matrix4x4 pose) =>
        pose.IsIdentity || !Matrix4x4.Invert(pose, out var unpose) ? drawnDelta : pose * drawnDelta * unpose;

    // Why it can't be moved here (null: it can), as the Bind Pose refuses it.
    public static string? Refusal(MeshFile mesh, MeshRestKind kind, string name) => kind switch
    {
        MeshRestKind.Socket => MeshRestEdit.SocketRefusal(mesh, name),
        MeshRestKind.Camera => MeshRestEdit.CameraRefusal(mesh, name),
        MeshRestKind.Effect => MeshEffectEdit.Refusal(mesh, name),
        MeshRestKind.Prop => MeshRestEdit.PropRefusal(mesh, name),
        _ => $"a {MeshRestEdit.KindName(kind)} isn't placed on a bind",
    };

    // G / R where it is drawn: its offset on its bind changes, its bind stays.
    public static MeshFile Move(MeshFile mesh, MeshRestKind kind, string name, in Matrix4x4 drawnDelta, in Matrix4x4 pose)
    {
        var delta = AtRest(drawnDelta, pose);
        return kind switch
        {
            MeshRestKind.Socket => MeshRestEdit.MoveSocket(mesh, name, delta),
            MeshRestKind.Camera => MeshRestEdit.MoveCamera(mesh, name, delta),
            MeshRestKind.Effect => MeshEffectEdit.Move(mesh, name, delta),
            MeshRestKind.Prop => MeshRestEdit.MoveProp(mesh, name, delta),
            _ => throw new RestEditException(Refusal(mesh, kind, name)!),
        };
    }

    // S: a prop's or an effect's uniform scale times a factor (the pose doesn't change it).
    public static MeshFile Scale(MeshFile mesh, MeshRestKind kind, string name, float factor) => kind switch
    {
        MeshRestKind.Effect => MeshEffectEdit.Scale(mesh, name, factor),
        MeshRestKind.Prop => MeshRestEdit.ScaleProp(mesh, name, factor),
        _ => throw new RestEditException($"S scales a prop or an effect, not a {MeshRestEdit.KindName(kind)}"),
    };
}
