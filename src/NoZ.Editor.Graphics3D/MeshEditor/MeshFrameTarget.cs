//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What Frame Selected (F or numpad period, the `Frame Selected` command, `view3d frame selected`)
//  frames in the .mesh editor (MeshEditor), per mode, apart from the editor so it can be
//  tested. Everything is taken where the view draws it now: the bones in the pose shown (the
//  clip at its frame, rest in the modes that hold it, Ragdoll's Play while it runs), the
//  vertices where the surface has them (posed in View, 4, 5 and 6). Whether the bones are shown
//  doesn't matter: a selected bone is still the selection (the outliner shows it).
//
//    Animate (6)       the selected bone: its head and tail (Blender's View Selected on a pose
//                      bone); else the selected prop (Rest: its geometry and its nested props'
//                      where drawn, through its frame on its bind); else the selected socket
//                      (a prop's own too, `rifle/scope/aim`, where its composed frame puts it);
//                      none: the whole.
//    Ragdoll (7)       the selected bone's body (its capsule as drawn), a bone without a body
//                      the bone; nothing selected: every body; no bodies: the whole.
//    Weight paint (5)  the bone painted on (always one), with the vertices it mainly deforms
//                      (their largest weight is its): the area the brush works on.
//    View (~)          the bone or socket the outliner highlights; else the whole (the mesh
//                      selection isn't shown in View).
//    1 / 2 / 3, 4      the mesh selection; without one, the outliner's highlighted bone or
//                      socket; else the whole.
//
//  Each is framed tightly on its own size (View3D.FrameSelected, OrbitView.FrameSelection): a
//  point (a socket) or a sliver as OrbitView.MinFrameHalfSize, never a share of the whole.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshFrameKind { All, Selection, Bone, BoneAndVertices, Body, Bodies, Socket, Prop, Parts }

// What the view draws now, for MeshFrameTarget.For.
public ref struct MeshFrameScene
{
    public MeshSelection? Selection;
    // The source vertices where the surface draws them (empty: the topology's own positions).
    public ReadOnlySpan<Vector3> Positions;
    public Rig? Rig;
    // The joints' model matrices as drawn (empty: the rig's rest).
    public ReadOnlySpan<Matrix4x4> World;
    // The mode's bone (Animate's, weight paint's, Ragdoll's), else the outliner's highlighted one.
    public string? Bone;
    // The outliner's highlighted socket (Rest's selected one), where it is drawn.
    public Vector3? Socket;
    // Animate at Rest's selected prop, its geometry where drawn (MeshFrameTarget.Prop).
    public (Vector3 Min, Vector3 Max)? Prop;
    public MeshRagdoll? Ragdoll;
}

public static class MeshFrameTarget
{
    public static (Vector3 Min, Vector3 Max)? For(MeshEditorMode mode, in MeshFrameScene scene, out MeshFrameKind kind)
    {
        kind = MeshFrameKind.All;
        switch (mode)
        {
            case MeshEditorMode.Animate:
                // One of the three is selected (Rest selects a bone, a socket or a prop).
                if (Bone(scene) is { } animBone)
                {
                    kind = MeshFrameKind.Bone;
                    return animBone;
                }
                if (scene.Prop is { } prop)
                {
                    kind = MeshFrameKind.Prop;
                    return prop;
                }
                return Highlighted(scene, ref kind);
            case MeshEditorMode.Ragdoll:
            {
                if (scene.Rig is { } rig && scene.Bone is { } bone)
                {
                    if (scene.Ragdoll?.FindBody(bone) is { } body)
                        return Pick(Body(body, rig, scene.World), MeshFrameKind.Body, ref kind);
                    return Pick(Bone(scene), MeshFrameKind.Bone, ref kind);
                }
                return scene.Rig is { } all && scene.Ragdoll is { } ragdoll ? Pick(Bodies(ragdoll, all, scene.World), MeshFrameKind.Bodies, ref kind) : null;
            }
            case MeshEditorMode.WeightPaint:
            {
                if (Bone(scene) is not { } box) return null;
                var joint = scene.Rig!.FindJoint(scene.Bone!);
                if (DominantVertices(scene.Rig, joint, Positions(scene)) is { } vertices)
                {
                    kind = MeshFrameKind.BoneAndVertices;
                    return Union(box, vertices);
                }
                kind = MeshFrameKind.Bone;
                return box;
            }
            case MeshEditorMode.View:
                return Highlighted(scene, ref kind);
            default:
                if (scene.Selection != null && Selection(scene.Selection, scene.Positions) is { } selected)
                {
                    kind = MeshFrameKind.Selection;
                    return selected;
                }
                return Highlighted(scene, ref kind);
        }
    }

    public static string Name(MeshFrameKind kind) => kind switch
    {
        MeshFrameKind.Selection => "selection",
        MeshFrameKind.Bone => "bone",
        MeshFrameKind.BoneAndVertices => "bone and its vertices",
        MeshFrameKind.Body => "body",
        MeshFrameKind.Bodies => "bodies",
        MeshFrameKind.Socket => "socket",
        MeshFrameKind.Prop => "prop",
        MeshFrameKind.Parts => "kit parts",
        _ => "all",
    };

    // A bone's head and tail in a pose (world: the joints' model matrices; empty: rest).
    public static (Vector3 Min, Vector3 Max)? Bone(Rig rig, ReadOnlySpan<Matrix4x4> world, int joint)
    {
        if ((uint)joint >= (uint)rig.JointCount) return null;
        var m = joint < world.Length ? world[joint] : rig.RestModel[joint];
        var head = m.Translation;
        var tail = Vector3.Transform(new Vector3(0, rig.Lengths[joint], 0), m);
        return (Vector3.Min(head, tail), Vector3.Max(head, tail));
    }

    // The selected vertices' bounds at the given positions (empty or another count: the
    // topology's own).
    public static (Vector3 Min, Vector3 Max)? Selection(MeshSelection selection, ReadOnlySpan<Vector3> positions)
    {
        if (positions.Length != selection.Topology.Positions.Length) return selection.Bounds();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        for (var v = 0; v < positions.Length; v++)
        {
            if (!selection.IsVertexSelected(v)) continue;
            min = Vector3.Min(min, positions[v]);
            max = Vector3.Max(max, positions[v]);
            any = true;
        }
        return any ? (min, max) : null;
    }

    // The vertices whose largest weight is the joint's, at the given positions.
    public static (Vector3 Min, Vector3 Max)? DominantVertices(Rig rig, int joint, ReadOnlySpan<Vector3> positions)
    {
        if (joint < 0) return null;
        var count = Math.Min(positions.Length, rig.VertexWeights.Length);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        for (var v = 0; v < count; v++)
        {
            var w = rig.VertexWeights[v];
            var best = 0;
            var weight = w.X;
            if (w.Y > weight) { best = 1; weight = w.Y; }
            if (w.Z > weight) { best = 2; weight = w.Z; }
            if (w.W > weight) { best = 3; weight = w.W; }
            if (weight <= 0f || rig.VertexJoints[v * 4 + best] != joint) continue;
            min = Vector3.Min(min, positions[v]);
            max = Vector3.Max(max, positions[v]);
            any = true;
        }
        return any ? (min, max) : null;
    }

    // A body's capsule as drawn (its radius around the segment).
    public static (Vector3 Min, Vector3 Max)? Body(MeshRagdollBody body, Rig rig, ReadOnlySpan<Matrix4x4> world)
    {
        if (RagdollCapsule.Of(body, rig, world.Length > 0 ? world : rig.RestModel) is not { } c) return null;
        var r = new Vector3(MathF.Max(c.Radius, c.EndRadius));
        return (Vector3.Min(c.Start, c.End) - r, Vector3.Max(c.Start, c.End) + r);
    }

    public static (Vector3 Min, Vector3 Max)? Bodies(MeshRagdoll ragdoll, Rig rig, ReadOnlySpan<Matrix4x4> world)
    {
        (Vector3 Min, Vector3 Max)? all = null;
        foreach (var body in ragdoll.Bodies)
            if (Body(body, rig, world) is { } box)
                all = all is { } a ? Union(a, box) : box;
        return all;
    }

    // A socket's origin where the pose puts it (world: the rig's joints, empty: rest); a prop's
    // socket (`rifle/scope/aim`) has its prop's frame composed in when the holder resolves.
    public static Vector3? Socket(MeshFile source, Rig? rig, ReadOnlySpan<Matrix4x4> world, string name)
    {
        var index = source.Sockets.FindIndex(s => s.Name == name);
        if (index < 0) return null;
        var socket = source.Sockets[index];
        var m = socket.Local;
        if (socket.Bone != null && rig?.FindJoint(socket.Bone) is { } joint and >= 0)
            m *= Joint(rig, world, joint);
        return m.Translation;
    }

    // A prop's geometry where the pose puts it, with the props nested in it (`<name>/...`):
    // source, the resolved holder (its PropBindings); world, the holder rig's joints in model
    // space (empty: rest). A static prop's vertices go through its frame on its bind (Local times
    // the bind bone's: the engine's PropMatrix), a skinned prop's are skinned on the holder's
    // bones, as MeshPropPreview draws them. hidden: the props left out (MeshPropPreview.IsHidden).
    public static (Vector3 Min, Vector3 Max)? Prop(MeshFile source, Rig? rig, ReadOnlySpan<Matrix4x4> world, string name, IReadOnlySet<string>? hidden = null)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var any = false;
        var nested = name + "/";
        foreach (var binding in source.PropBindings)
        {
            if (binding.Name != name && !binding.Name.StartsWith(nested, StringComparison.Ordinal)) continue;
            if (hidden != null && MeshPropPreview.IsHidden(binding.Name, hidden)) continue;
            var vertices = binding.Mesh.Vertices;
            if (binding.Rig is { } propRig)
            {
                if (rig == null || binding.JointNames.Length != propRig.JointCount) continue;
                var skin = new Matrix4x4[propRig.JointCount];
                var bound = true;
                for (var k = 0; k < skin.Length && bound; k++)
                {
                    var j = rig.FindJoint(binding.JointNames[k]);
                    bound = j >= 0;
                    if (bound) skin[k] = binding.Scale != 1f
                        ? propRig.InverseBind[k] * Matrix4x4.CreateScale(binding.Scale) * Joint(rig, world, j)
                        : propRig.InverseBind[k] * Joint(rig, world, j);
                }
                if (!bound) continue;
                for (var i = 0; i < vertices.Count; i++)
                {
                    var p = propRig.SkinVertex(vertices[i], i, skin);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                    any = true;
                }
                continue;
            }
            var joint = binding.Bone != null && rig != null ? rig.FindJoint(binding.Bone) : -1;
            var model = joint >= 0 ? binding.Local * Joint(rig!, world, joint) : binding.Local;
            for (var i = 0; i < vertices.Count; i++)
            {
                var p = Vector3.Transform(vertices[i], model);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                any = true;
            }
        }
        return any ? (min, max) : null;
    }

    // The props' geometry at rest, without the hidden ones.
    public static (Vector3 Min, Vector3 Max)? Props(MeshFile source, Rig? rig, IReadOnlySet<string>? hidden = null)
    {
        (Vector3 Min, Vector3 Max)? all = null;
        foreach (var binding in source.PropBindings)
            if (binding.Parent < 0 && Prop(source, rig, default, binding.Name, hidden) is { } box)
                all = all is { } a ? Union(a, box) : box;
        return all;
    }

    private static Matrix4x4 Joint(Rig rig, ReadOnlySpan<Matrix4x4> world, int joint) =>
        joint < world.Length ? world[joint] : rig.RestModel[joint];

    public static (Vector3 Min, Vector3 Max) Union((Vector3 Min, Vector3 Max) a, (Vector3 Min, Vector3 Max) b) =>
        (Vector3.Min(a.Min, b.Min), Vector3.Max(a.Max, b.Max));

    private static (Vector3 Min, Vector3 Max)? Bone(in MeshFrameScene scene) =>
        scene.Rig is { } rig && scene.Bone is { } bone ? Bone(rig, scene.World, rig.FindJoint(bone)) : null;

    private static ReadOnlySpan<Vector3> Positions(in MeshFrameScene scene)
    {
        if (scene.Positions.Length > 0 || scene.Selection == null) return scene.Positions;
        return scene.Selection.Topology.Positions;
    }

    private static (Vector3 Min, Vector3 Max)? Highlighted(in MeshFrameScene scene, ref MeshFrameKind kind)
    {
        if (Bone(scene) is { } bone)
        {
            kind = MeshFrameKind.Bone;
            return bone;
        }
        if (scene.Socket is { } socket)
        {
            kind = MeshFrameKind.Socket;
            return (socket, socket);
        }
        return null;
    }

    private static (Vector3 Min, Vector3 Max)? Pick((Vector3 Min, Vector3 Max)? box, MeshFrameKind found, ref MeshFrameKind kind)
    {
        if (box != null) kind = found;
        return box;
    }
}
