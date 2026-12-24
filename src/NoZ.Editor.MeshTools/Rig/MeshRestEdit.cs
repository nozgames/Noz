//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Editing a rigged mesh's rig at rest (the mesh editor's Animate mode with Rest shown,
//  MeshEditor.Rest.cs; docs/MeshFormat.md "Editing the rig at rest"), with no UI so it
//  is tested. Each edit takes a resolved holder (MeshFile.ResolveProps: its props' bones and
//  sockets in) and gives a new one, resolved again with the prop files it already read
//  (PropSources), never changing the one given:
//
//    bone        its rest frame (head, rot) moved by a model-space transform, or set; its own
//                child bones follow rigidly (Blender's edit mode with the children's frames
//                carried). The vertices stay where they are (they are in model space: the
//                inverse binds the rig builds from the new rest frames keep them there), and its
//                sockets and the props bound to it come along (they are on its frame).
//    socket      its position and rotation in its bone's frame (or the model's), moved or set;
//                the props bound to it come along.
//    prop        its placement offset on its bind (`{ position; rotation }`), moved or set; added,
//                removed, bound to another bone or socket (its offset kept: it is relative to the
//                bind).
//
//    scale       a prop's uniform `scale` (above 0, kept to 0.0001): set, or multiplied (S).
//    cleared     a prop's, socket's or own effect's offset position or rotation set to 0 0 0, the
//                other kept (ClearOffset: Alt+G / Alt+R at the Bind Pose), through the same set
//                edits as its fields.
//
//  A variant (a kit too) edits its own props only (its file's `props`: added, removed, bound to
//  one of the bones or sockets it inherits, moved, turned, scaled); its bones, sockets and
//  cameras, and the props it inherits, are its parent's.
//
//  What can't be edited throws RestEditException with a sentence for the person: a held prop's
//  own bones and sockets (`rifle/mag` is rifle.mesh's: edit it there), a nested prop's placement
//  (it is declared in the prop's file), a variant's rig and inherited props (its parent's). A
//  resolve that fails (an unknown bone, a name clash, a missing file) is InvalidDataException as
//  ever.
//
//  Positions are kept to 0.01 mm (sockets are written that finely by hand) and angles to 0.0001
//  degrees; a move without a turn keeps the angles exactly as they were.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// What the rig editing selects (one at a time; MeshEditor.Rest.cs), and in View what is placed
// (MeshEditor.Placed.cs): a static mesh's parts (Part) and a kit's item or body (Item: no
// placement of its own, said in a note).
public enum MeshRestKind { None, Bone, Socket, Prop, Camera, Effect, Part, Item }

public sealed class RestEditException(string message) : Exception(message);

public static class MeshRestEdit
{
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

    // ---- frames ----

    // A bone's model-space rest frame: its rotation, then its head.
    public static Matrix4x4 BoneRest(MeshBone bone) =>
        Matrix4x4.CreateFromQuaternion(MeshFile.BoneRestRotation(bone)) * Matrix4x4.CreateTranslation(bone.Head);

    // A socket's model-space frame at rest.
    public static Matrix4x4 SocketRest(MeshFile mesh, MeshSocket socket) =>
        socket.Bone != null && mesh.FindBone(socket.Bone) is var b and >= 0 ? socket.Local * BoneRest(mesh.Bones[b]) : socket.Local;

    // A prop's bind frame at rest (without its offset): the bone's rest frame, or the socket's.
    public static Matrix4x4 PropBind(MeshFile mesh, MeshProp prop)
    {
        if (prop.Bone != null)
            return mesh.FindBone(prop.Bone) is var b and >= 0 ? BoneRest(mesh.Bones[b]) : Matrix4x4.Identity;
        var socket = mesh.Sockets.Find(s => s.Name == prop.Socket);
        return socket != null ? SocketRest(mesh, socket) : Matrix4x4.Identity;
    }

    // A prop's model frame at rest (its offset on its bind).
    public static Matrix4x4 PropRest(MeshFile mesh, MeshProp prop) => prop.Offset * PropBind(mesh, prop);

    // A model-space transform: rotation about a pivot, then a move (View3DTransformDelta.Apply's).
    public static Matrix4x4 Delta(Vector3 pivot, Quaternion rotation, Vector3 translation) =>
        Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(pivot + translation);

    public static float RoundAngle(float degrees)
    {
        var rounded = (float)(Math.Round((double)degrees * 10000.0, MidpointRounding.AwayFromZero) / 10000.0);
        return rounded == 0 ? 0f : rounded;
    }

    // To 0.01 mm: finer than a vertex (MeshFile.RoundPosition), as sockets are written by hand.
    public static float RoundPosition(float value)
    {
        var rounded = (float)(Math.Round((double)value * 100000.0, MidpointRounding.AwayFromZero) / 100000.0);
        return rounded == 0 ? 0f : rounded;
    }

    public static Vector3 RoundPosition(Vector3 v) => new(RoundPosition(v.X), RoundPosition(v.Y), RoundPosition(v.Z));
    public static Vector3 RoundAngles(Vector3 v) => new(RoundAngle(v.X), RoundAngle(v.Y), RoundAngle(v.Z));

    private static (Quaternion Rotation, Vector3 Position) Rigid(in Matrix4x4 m) =>
        (Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m)), m.Translation);

    private static bool Turns(in Matrix4x4 delta)
    {
        var (rotation, _) = Rigid(delta);
        return MathF.Abs(MathF.Abs(rotation.W) - 1f) > 1e-7f;
    }

    // ---- checks ----

    // Why the rig can't be edited here (null: it can).
    public static string? Refusal(MeshFile mesh)
    {
        if (mesh.Parent != null || mesh.IsResolvedVariant)
            return $"the rig is the parent's ({System.IO.Path.GetFileName(mesh.Parent ?? "")}): open the parent to edit its bones, sockets and props";
        if (!mesh.IsRigged) return "the mesh has no bones";
        return null;
    }

    // Why a bone, socket or prop can't be edited (null: it can).
    public static string? BoneRefusal(MeshFile mesh, string name)
    {
        if (Refusal(mesh) is { } refused) return refused;
        var index = mesh.FindBone(name);
        if (index < 0) return $"no bone `{name}`";
        var bone = mesh.Bones[index];
        return bone.Prop != null ? $"`{name}` is prop `{bone.Prop}`'s bone: edit it in {PropFile(mesh, bone.Prop)}" : null;
    }

    public static string? SocketRefusal(MeshFile mesh, string name)
    {
        if (Refusal(mesh) is { } refused) return refused;
        var socket = mesh.Sockets.Find(s => s.Name == name);
        if (socket == null) return $"no socket `{name}`";
        return socket.Prop != null ? $"`{name}` is prop `{socket.Prop}`'s socket: edit it in {PropFile(mesh, socket.Prop)}" : null;
    }

    // Why props can't be added here (null: they can): a rigged mesh, a variant or a kit included.
    public static string? PropsRefusal(MeshFile mesh) =>
        mesh.IsRigged ? null : mesh.Parent != null ? $"the parent ({System.IO.Path.GetFileName(mesh.Parent)}) isn't resolved" : "the mesh has no bones";

    public static string? PropRefusal(MeshFile mesh, string name)
    {
        if (PropsRefusal(mesh) is { } refused) return refused;
        if (mesh.Props.Exists(p => p.Name == name)) return null;
        var binding = mesh.PropBindings.Find(b => b.Name == name);
        if (binding == null) return $"no prop `{name}`";
        if (mesh.IsInheritedProp(name) && binding.Parent < 0)
            return $"prop `{name}` is the parent's: it is placed by {System.IO.Path.GetFileName(binding.DeclaredIn)}, edit it there";
        return $"prop `{name}` is placed by {System.IO.Path.GetFileName(binding.DeclaredIn)}: edit it there";
    }

    // The file a held prop's bones and sockets are edited in.
    public static string PropFile(MeshFile mesh, string prop) =>
        mesh.PropBindings.Find(b => b.Name == prop) is { } binding ? System.IO.Path.GetFileName(binding.File) : $"prop `{prop}`'s file";

    private static void Check(string? refusal)
    {
        if (refusal != null) throw new RestEditException(refusal);
    }

    // ---- the holder's own parts, and resolving them again ----

    // The mesh's own bones, sockets and props (what its file says), in new lists to change. A
    // variant's: what it inherits as it is, its own props in a new list.
    private static MeshFile Own(MeshFile mesh)
    {
        if (mesh.IsResolvedVariant)
        {
            var variant = mesh.WithoutResolvedProps().Copy();
            variant.Props = [.. variant.Props];
            return variant;
        }
        var own = mesh.WithoutResolvedProps().Copy();
        own.Bones = [.. own.Bones];
        own.Sockets = [.. own.Sockets];
        own.Cameras = [.. own.Cameras];
        own.Props = [.. own.Props];
        own.PropBindings = [];
        own.PropFiles = [];
        own.PropsResolved = false;
        return own;
    }

    // The own parts resolved again on the prop files `from` read (new ones are read).
    private static MeshFile Resolve(MeshFile own, MeshFile from) => MeshFile.ResolveProps(own, from.PropSources());

    // ---- bones ----

    // A bone's rest frame moved by a model-space transform (its rest times delta), its own child
    // bones with it.
    public static MeshFile MoveBone(MeshFile mesh, string name, in Matrix4x4 delta)
    {
        Check(BoneRefusal(mesh, name));
        var own = Own(mesh);
        MoveBones(own, own.FindBone(name), delta, null);
        return Resolve(own, mesh);
    }

    // A bone's rest frame set (head, rot as the file has them), its own child bones carried.
    public static MeshFile SetBone(MeshFile mesh, string name, Vector3 head, Vector3 rotation)
    {
        Check(BoneRefusal(mesh, name));
        var own = Own(mesh);
        var index = own.FindBone(name);
        var bone = own.Bones[index];
        var next = bone.Clone();
        next.Head = RoundPosition(head);
        next.Rotation = RoundAngles(rotation);
        next.RestRotation = null;
        var delta = Invert(BoneRest(bone)) * BoneRest(next);
        MoveBones(own, index, delta, next);
        return Resolve(own, mesh);
    }

    private static void MoveBones(MeshFile own, int index, in Matrix4x4 delta, MeshBone? exact)
    {
        var turns = Turns(delta);
        var moved = new HashSet<string>(StringComparer.Ordinal) { own.Bones[index].Name };
        // Its descendants (any file order): again until nothing more joins.
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var bone in own.Bones)
                if (bone.Prop == null && bone.Parent != null && moved.Contains(bone.Parent) && moved.Add(bone.Name)) grew = true;
        }
        for (var i = 0; i < own.Bones.Count; i++)
        {
            var bone = own.Bones[i];
            if (bone.Prop != null || !moved.Contains(bone.Name)) continue;
            if (i == index && exact != null)
            {
                own.Bones[i] = exact;
                continue;
            }
            var next = bone.Clone();
            var frame = BoneRest(bone) * delta;
            next.Head = RoundPosition(frame.Translation);
            if (turns)
            {
                var (rotation, _) = Rigid(frame);
                next.Rotation = RoundAngles(RigImporter.ToEulerXyz(rotation, bone.Rotation));
            }
            own.Bones[i] = next;
        }
    }

    private static Matrix4x4 Invert(in Matrix4x4 m) => Matrix4x4.Invert(m, out var inverse) ? inverse : Matrix4x4.Identity;

    // ---- sockets ----

    // A socket's frame moved by a model-space transform.
    public static MeshFile MoveSocket(MeshFile mesh, string name, in Matrix4x4 delta)
    {
        Check(SocketRefusal(mesh, name));
        var socket = mesh.Sockets.Find(s => s.Name == name)!;
        var bone = socket.Bone != null && mesh.FindBone(socket.Bone) is var b and >= 0 ? BoneRest(mesh.Bones[b]) : Matrix4x4.Identity;
        var local = SocketRest(mesh, socket) * delta * Invert(bone);
        var (rotation, position) = Rigid(local);
        return SetSocket(mesh, name, position, Turns(delta) ? RigImporter.ToEulerXyz(rotation, socket.Rotation) : socket.Rotation);
    }

    // A socket's position and rotation (in its bone's frame) set.
    public static MeshFile SetSocket(MeshFile mesh, string name, Vector3 position, Vector3 rotation)
    {
        Check(SocketRefusal(mesh, name));
        var own = Own(mesh);
        var index = own.Sockets.FindIndex(s => s.Name == name);
        var next = own.Sockets[index].Clone();
        next.Position = RoundPosition(position);
        next.Rotation = RoundAngles(rotation);
        next.LocalRotation = null;
        own.Sockets[index] = next;
        return Resolve(own, mesh);
    }

    // ---- cameras ----

    // A camera's model-space frame at rest (on its bone's rest frame, or the model's).
    public static Matrix4x4 CameraRest(MeshFile mesh, MeshCamera camera) =>
        camera.Bone != null && mesh.FindBone(camera.Bone) is var b and >= 0 ? camera.Local * BoneRest(mesh.Bones[b]) : camera.Local;

    // Why a camera can't be edited (null: it can). Unlike the rest of the rig a mesh without
    // bones has cameras too.
    public static string? CameraRefusal(MeshFile mesh, string name)
    {
        if (mesh.Parent != null || mesh.IsResolvedVariant)
            return $"the cameras are the parent's ({System.IO.Path.GetFileName(mesh.Parent ?? "")}): open the parent to edit them";
        return mesh.FindCamera(name) == null ? $"no camera `{name}`" : null;
    }

    // A camera's frame moved by a model-space transform.
    public static MeshFile MoveCamera(MeshFile mesh, string name, in Matrix4x4 delta)
    {
        Check(CameraRefusal(mesh, name));
        var camera = mesh.FindCamera(name)!;
        var bone = camera.Bone != null && mesh.FindBone(camera.Bone) is var b and >= 0 ? BoneRest(mesh.Bones[b]) : Matrix4x4.Identity;
        var local = CameraRest(mesh, camera) * delta * Invert(bone);
        var (rotation, position) = Rigid(local);
        return SetCamera(mesh, name, position, Turns(delta) ? RigImporter.ToEulerXyz(rotation, camera.Rotation) : camera.Rotation);
    }

    // A camera's position and rotation (in its bone's frame, or the model's) set.
    public static MeshFile SetCamera(MeshFile mesh, string name, Vector3 position, Vector3 rotation) =>
        EditCamera(mesh, name, c =>
        {
            c.Position = RoundPosition(position);
            c.Rotation = RoundAngles(rotation);
        });

    // A camera's lens set: the vertical field of view (degrees) and its planes.
    public static MeshFile SetCameraLens(MeshFile mesh, string name, float fovY, float near, float far)
    {
        if (!(fovY >= MeshCamera.MinFovY && fovY <= MeshCamera.MaxFovY))
            throw new RestEditException($"a camera's fov is {MeshCamera.MinFovY}..{MeshCamera.MaxFovY} degrees, not {fovY}");
        if (!(near > 0f) || !(far > near) || !float.IsFinite(far))
            throw new RestEditException($"a camera's near must be above 0 and its far beyond it (near {near}, far {far})");
        return EditCamera(mesh, name, c =>
        {
            c.FovY = RoundAngle(fovY);
            c.Near = RoundPosition(near);
            c.Far = RoundPosition(far);
        });
    }

    private static MeshFile EditCamera(MeshFile mesh, string name, Action<MeshCamera> edit)
    {
        Check(CameraRefusal(mesh, name));
        var own = Own(mesh);
        var index = own.Cameras.FindIndex(c => c.Name == name);
        var next = own.Cameras[index].Clone();
        edit(next);
        own.Cameras[index] = next;
        return Resolve(own, mesh);
    }

    // A new camera at the model's origin looking along -Z (Blender's camera looks down its -Z too).
    public static MeshFile AddCamera(MeshFile mesh, string name, float fovY = MeshCamera.DefaultFovY)
    {
        if (mesh.Parent != null || mesh.IsResolvedVariant)
            throw new RestEditException($"the cameras are the parent's ({System.IO.Path.GetFileName(mesh.Parent ?? "")}): open the parent to add one");
        Check(CameraNameRefusal(mesh, name));
        var own = Own(mesh);
        own.Cameras.Add(new MeshCamera { Name = name, FovY = fovY });
        var next = Resolve(own, mesh);
        return SetCameraLens(next, name, fovY, MeshCamera.DefaultNear, MeshCamera.DefaultFar);
    }

    public static MeshFile RemoveCamera(MeshFile mesh, string name)
    {
        Check(CameraRefusal(mesh, name));
        var own = Own(mesh);
        own.Cameras.RemoveAll(c => c.Name == name);
        return Resolve(own, mesh);
    }

    // Why a new camera can't have this name (null: it can).
    public static string? CameraNameRefusal(MeshFile mesh, string name)
    {
        if (name.Length == 0) return "a camera needs a name";
        if (name.Any(char.IsWhiteSpace)) return $"a camera's name has no spaces (`{name}`)";
        return mesh.FindCamera(name) != null ? $"the mesh has a camera `{name}` already" : null;
    }

    // `camera`, else `camera2`, `camera3`...
    public static string DefaultCameraName(MeshFile mesh)
    {
        if (CameraNameRefusal(mesh, "camera") == null) return "camera";
        for (var n = 2; ; n++)
            if (CameraNameRefusal(mesh, $"camera{n}") == null) return $"camera{n}";
    }

    // ---- props ----

    // A prop's placement moved by a model-space transform (its offset changes, its bind stays).
    public static MeshFile MoveProp(MeshFile mesh, string name, in Matrix4x4 delta)
    {
        Check(PropRefusal(mesh, name));
        var prop = mesh.Props.Find(p => p.Name == name)!;
        var offset = PropRest(mesh, prop) * delta * Invert(PropBind(mesh, prop));
        var (rotation, position) = Rigid(offset);
        return SetPropOffset(mesh, name, position, Turns(delta) ? RigImporter.ToEulerXyz(rotation, prop.Rotation) : prop.Rotation);
    }

    // A prop's offset on its bind set (zero: on the bind exactly).
    public static MeshFile SetPropOffset(MeshFile mesh, string name, Vector3 position, Vector3 rotation)
    {
        Check(PropRefusal(mesh, name));
        var own = Own(mesh);
        var index = own.Props.FindIndex(p => p.Name == name);
        var next = own.Props[index].Clone();
        next.Position = RoundPosition(position);
        next.Rotation = RoundAngles(rotation);
        own.Props[index] = next;
        return Resolve(own, mesh);
    }

    // ---- back on the bind (Alt+G / Alt+R at the Bind Pose) ----

    // A socket's rotation as its fields show it (the file's, or the one its quaternion gives).
    public static Vector3 SocketAngles(MeshSocket socket) =>
        socket.LocalRotation is { } q ? RigImporter.ToEulerXyz(q) : socket.Rotation;

    // A prop's, socket's or own effect's offset position (rotation: its rotation) as it is
    // (null: there is no such thing of that kind here).
    public static Vector3? Offset(MeshFile mesh, MeshRestKind kind, string name, bool rotation) => kind switch
    {
        MeshRestKind.Prop when mesh.Props.Find(p => p.Name == name) is { } prop => rotation ? prop.Rotation : prop.Position,
        MeshRestKind.Socket when mesh.Sockets.Find(s => s.Name == name) is { } socket => rotation ? SocketAngles(socket) : socket.Position,
        MeshRestKind.Effect when mesh.Effects.Find(e => e.Name == name) is { } effect => rotation ? effect.Rotation : effect.Position,
        _ => null,
    };

    // Already on its bind for that key: its offset position (rotation) 0 0 0.
    public static bool IsOffsetClear(MeshFile mesh, MeshRestKind kind, string name, bool rotation) =>
        Offset(mesh, kind, name, rotation) is { } offset && offset == Vector3.Zero;

    // Its offset position (rotation) set to 0 0 0, the other kept: the edit its fields make with
    // 0 0 0 typed (SetPropOffset, SetSocket, MeshEffectEdit.SetOffset), refused as they are.
    public static MeshFile ClearOffset(MeshFile mesh, MeshRestKind kind, string name, bool rotation)
    {
        switch (kind)
        {
            case MeshRestKind.Prop:
            {
                Check(PropRefusal(mesh, name));
                var prop = mesh.Props.Find(p => p.Name == name)!;
                return SetPropOffset(mesh, name, rotation ? prop.Position : Vector3.Zero, rotation ? Vector3.Zero : prop.Rotation);
            }
            case MeshRestKind.Socket:
            {
                Check(SocketRefusal(mesh, name));
                var socket = mesh.Sockets.Find(s => s.Name == name)!;
                return SetSocket(mesh, name, rotation ? socket.Position : Vector3.Zero, rotation ? Vector3.Zero : SocketAngles(socket));
            }
            case MeshRestKind.Effect:
            {
                Check(MeshEffectEdit.Refusal(mesh, name));
                var effect = mesh.Effects.Find(e => e.Name == name)!;
                return MeshEffectEdit.SetOffset(mesh, name, rotation ? effect.Position : Vector3.Zero, rotation ? Vector3.Zero : effect.Rotation);
            }
        }
        throw new RestEditException($"only a prop's, socket's or effect's {(rotation ? "rotation" : "offset")} is cleared (not a {KindName(kind)}'s)");
    }

    // A prop's uniform scale set (above 0; 1: as its file has it), about its own origin.
    public static MeshFile SetPropScale(MeshFile mesh, string name, float scale)
    {
        Check(PropRefusal(mesh, name));
        var rounded = RoundScale(scale);
        if (!float.IsFinite(scale) || !(rounded > 0f))
            throw new RestEditException($"a prop's scale must be above 0 (not {scale.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        var own = Own(mesh);
        var index = own.Props.FindIndex(p => p.Name == name);
        var next = own.Props[index].Clone();
        next.Scale = rounded;
        own.Props[index] = next;
        return Resolve(own, mesh);
    }

    // A prop's own clip (one of the prop file's clips; null: none) that runs while it is held.
    public static MeshFile SetPropClip(MeshFile mesh, string name, string? clip)
    {
        Check(PropRefusal(mesh, name));
        if (clip != null)
        {
            var binding = mesh.PropBindings.Find(b => b.Name == name);
            if (binding?.Rig == null)
                throw new RestEditException($"prop `{name}` is a static mesh: it has no clips");
            if (!binding.Mesh.Clips.Exists(c => c.Name == clip))
                throw new RestEditException($"prop `{name}` has no clip `{clip}` ({(binding.Mesh.Clips.Count == 0 ? "it has no clips" : "its clips: " + string.Join(", ", binding.Mesh.Clips.Select(c => c.Name)))})");
        }
        var own = Own(mesh);
        var index = own.Props.FindIndex(p => p.Name == name);
        var next = own.Props[index].Clone();
        next.Clip = clip;
        own.Props[index] = next;
        return Resolve(own, mesh);
    }

    // A prop's scale multiplied (S: the factor the transform gives).
    public static MeshFile ScaleProp(MeshFile mesh, string name, float factor)
    {
        Check(PropRefusal(mesh, name));
        return SetPropScale(mesh, name, mesh.Props.Find(p => p.Name == name)!.Scale * factor);
    }

    // A scale as the file keeps it: to 0.0001.
    public static float RoundScale(float value) =>
        (float)(Math.Round((double)value * 10000.0, MidpointRounding.AwayFromZero) / 10000.0);

    // A new prop (path as the holder's file writes it: relative to it) on a bone or a socket.
    public static MeshFile AddProp(MeshFile mesh, string name, string path, string? bone, string? socket)
    {
        Check(PropsRefusal(mesh));
        Check(NameRefusal(mesh, name));
        Check(BindRefusal(mesh, bone, socket));
        if (path.Length == 0) throw new RestEditException("the prop needs a .mesh file");
        var own = Own(mesh);
        own.Props.Add(new MeshProp { Name = name, Path = path.Replace('\\', '/'), Bone = bone, Socket = socket });
        return Resolve(own, mesh);
    }

    public static MeshFile RemoveProp(MeshFile mesh, string name)
    {
        Check(PropRefusal(mesh, name));
        var own = Own(mesh);
        own.Props.RemoveAll(p => p.Name == name);
        return Resolve(own, mesh);
    }

    // A prop bound to another bone or socket, its offset kept.
    public static MeshFile BindProp(MeshFile mesh, string name, string? bone, string? socket)
    {
        Check(PropRefusal(mesh, name));
        Check(BindRefusal(mesh, bone, socket));
        var own = Own(mesh);
        var index = own.Props.FindIndex(p => p.Name == name);
        var next = own.Props[index].Clone();
        // A prop can't be bound to its own bones or sockets (or a prop's nested in it).
        var target = bone ?? socket!;
        if (target.StartsWith(name + "/", StringComparison.Ordinal))
            throw new RestEditException($"prop `{name}` can't be bound to its own {(bone != null ? "bone" : "socket")} `{target}`");
        next.Bone = bone;
        next.Socket = socket;
        own.Props[index] = next;
        return Resolve(own, mesh);
    }

    // Why a new prop can't have this name (null: it can).
    public static string? NameRefusal(MeshFile mesh, string name)
    {
        if (name.Length == 0) return "a prop needs a name";
        if (name.Contains('/')) return $"a prop's name can't have a `/` in it (`{name}`)";
        if (mesh.Props.Exists(p => p.Name == name)) return $"the mesh has a prop `{name}` already";
        if (mesh.PropBindings.Exists(b => b.Name == name))
            return mesh.IsInheritedProp(name) ? $"the parent has a prop `{name}` already" : $"the mesh has a prop `{name}` already";
        if (mesh.FindBone(name) >= 0 || mesh.Sockets.Exists(s => s.Name == name)) return $"the mesh has a bone or socket `{name}` already";
        return null;
    }

    private static string? BindRefusal(MeshFile mesh, string? bone, string? socket)
    {
        if ((bone == null) == (socket == null)) return "a prop is bound to one bone or one socket";
        if (bone != null && mesh.FindBone(bone) < 0) return $"no bone `{bone}`";
        if (socket != null && !mesh.Sockets.Exists(s => s.Name == socket)) return $"no socket `{socket}`";
        // A prop's own parts are its file's: a prop binds to the holder's own bones and sockets.
        var part = bone != null ? mesh.Bones[mesh.FindBone(bone)].Prop : mesh.Sockets.Find(s => s.Name == socket)!.Prop;
        if (part != null) return $"`{bone ?? socket}` is prop `{part}`'s: a prop binds to this mesh's own bones and sockets{(mesh.Parent != null ? " (a variant's: its parent's)" : "")}";
        return null;
    }

    // A new prop's name from its file: the file's name without the holder's (`rifle_scope` on
    // rifle.mesh is `scope`), made unique with a number.
    public static string DefaultPropName(MeshFile mesh, string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file).Replace('/', '_');
        var holder = System.IO.Path.GetFileNameWithoutExtension(mesh.File);
        if (holder.Length > 0 && name.Length > holder.Length + 1 && name.StartsWith(holder + "_", StringComparison.OrdinalIgnoreCase))
            name = name[(holder.Length + 1)..];
        if (name.Length == 0) name = "prop";
        if (NameRefusal(mesh, name) == null) return name;
        for (var n = 2; ; n++)
            if (NameRefusal(mesh, $"{name}{n}") == null) return $"{name}{n}";
    }

    // A prop file's path as the holder writes it: relative to the holder, with forward slashes.
    public static string RelativePath(MeshFile mesh, string file)
    {
        if (mesh.File.Length == 0) return file.Replace('\\', '/');
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(mesh.File)) ?? "";
        return System.IO.Path.GetRelativePath(folder, System.IO.Path.GetFullPath(file)).Replace('\\', '/');
    }
}
