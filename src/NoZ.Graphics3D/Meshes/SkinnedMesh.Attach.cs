//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a skinned mesh carries for attaching things to it (docs/MeshFormat.md, "Sockets on
//  bones" and "Props"): named sockets, each a frame on a joint, and props, other meshes it holds.
//
//  A socket's Local is its frame relative to its joint's (the joint's rest frame at import, so
//  it follows the joint however it is posed); a socket on no joint (Joint -1) is in the asset's
//  bind space and moves only with RootTransform. With the model-space joint matrices of a pose
//  (ComputeWorld, RootTransform included):
//
//      socket model = Local * world[Joint]          (Joint -1: Local * RootTransform)
//
//  Find a socket by name once at load (FindSocket gives an index) and use the index per frame:
//  SocketMatrix reads two matrices and multiplies them, nothing allocates.
//
//  A prop is another asset (a SkinnedMesh, or a static Mesh) drawn with this one: the holder's
//  skeleton has a joint for each of the prop's joints (`<prop>/<bone>`, non-deform, keyed by the
//  holder's clips), JointMap says which. Its palette is its own inverse binds times the holder's
//  posed joints, so it moves with the holder's pose (a joint the clip doesn't key stays at its
//  rest on the bind):
//
//      prop skin[k] = prop.InverseBindMatrices[k] * world[JointMap[k]]    (ComputePropSkin)
//      prop frame   = Local * world[Joint]   (Joint -1: Local * RootTransform)  (PropMatrix)
//
//  A prop placed with a scale (`scale s` in the .mesh) has it in Local (Local = S * rigid frame;
//  Scale reads it back at load, 1 for a file without one): a static prop is drawn scaled at
//  PropMatrix; a skinned prop's joints in the holder stay rigid frames (their heads where the
//  scaled prop has them), so its palette and joint matrices take the scale on the left:
//
//      prop skin[k]  = prop.InverseBindMatrices[k] * S * world[JointMap[k]]
//      prop world[k] = S * world[JointMap[k]]                              (ComputePropWorld)
//
//  A static prop is drawn at PropMatrix. Both are in the holder's model space (draw them with the
//  holder's world transform). The prop's own RootTransform (its .meta's yaw, height, origin) is
//  not used. Nested props (the rifle's magazine) are in the same list, Parent naming the prop
//  they are in. Find props by name at load (FindProp) and keep the indices.
//
//  Chunks (optional, after RGDL; older files have none, older readers stop before them):
//      "SCKT" (uint FourCC), count (int), then per socket: name (string), joint (int, -1: none),
//      local (16 floats)
//      "PROP" (uint FourCC), count (int), then per prop: name, asset (strings), skinned (byte),
//      joint, socket (ints, -1: none), local (16 floats), parent (int, -1: none),
//      joint map count (int) and the holder joints (ints)
//      "PCLP" (uint FourCC), only when a prop has a clip of its own: count (int, the props'),
//      then per prop: clip (int, -1: none) and, with one, loops (byte), the holder joints it
//      keys (count, ints) and the holder clips that key the prop themselves (count, ints)
//
//  A prop's own clip (`prop staff "staff.mesh" bone=RightHand clip=bob`) is baked onto this
//  skeleton as one of Clips (`<prop>/<clip>`, keying only the prop's joints); Clip is its index.
//  It runs on the prop's own clock: after the holder's clip was sampled into the local poses,
//  SamplePropClip writes the joints it keys at the prop's time. A holder clip that keys the
//  prop's joints itself (KeyedBy, decided at import) wins: nothing is written under it.
//

using System.Numerics;

namespace NoZ;

public readonly struct SkinnedMeshSocket(string name, int joint, Matrix4x4 local)
{
    public string Name { get; } = name;
    // The joint it follows (-1: none, the asset's bind space).
    public int Joint { get; } = joint;
    // Its frame relative to the joint's (System.Numerics row vectors: point * Local * world).
    public Matrix4x4 Local { get; } = local;
}

public sealed class SkinnedMeshProp(string name, string asset, bool skinned, int joint, int socket, Matrix4x4 local, int parent, int[] jointMap)
{
    public string Name { get; } = name;             // `rifle`, a nested one `rifle/magazine`
    public string Asset { get; } = asset;           // the prop's asset (SkinnedMesh when Skinned, else Mesh)
    public bool Skinned { get; } = skinned;
    // The holder joint it is bound to (-1: the holder's model space), the socket it was bound by
    // (-1: a bone), and its model frame relative to that joint (the socket's Local, or identity).
    public int Joint { get; } = joint;
    public int Socket { get; } = socket;
    public Matrix4x4 Local { get; } = local;
    public int Parent { get; } = parent;            // the prop it is nested in, -1: none
    // Per joint of the prop's own skeleton: the holder joint that drives it (empty: static).
    public int[] JointMap { get; } = jointMap;
    public int JointCount => JointMap.Length;
    // Its uniform scale in the holder (Local's, read at load; exactly 1 when it has none).
    public float Scale { get; } = ScaleOf(local);
    public bool Scaled => Scale != 1f;
    // Its own clip on the holder's skeleton (an index into the holder's Clips; -1: none), whether
    // it loops, the holder joints it keys, and per holder clip whether that clip keys the prop's
    // joints itself (then it wins over the prop's clip; empty: none does).
    public int Clip { get; init; } = -1;
    public bool ClipLoops { get; init; }
    public int[] ClipJoints { get; init; } = [];
    public bool[] KeyedBy { get; init; } = [];
    public bool HasClip => Clip >= 0;

    public bool IsKeyedBy(int holderClip) => (uint)holderClip < (uint)KeyedBy.Length && KeyedBy[holderClip];

    // A uniform scale times a rigid frame: the length of its first row (1 within float noise: 1).
    public static float ScaleOf(in Matrix4x4 local)
    {
        var s = MathF.Sqrt(local.M11 * local.M11 + local.M12 * local.M12 + local.M13 * local.M13);
        return !float.IsFinite(s) || MathF.Abs(s - 1f) < 1e-5f ? 1f : s;
    }
}

public sealed partial class SkinnedMesh
{
    public const int MaxSockets = 1024;
    public const int MaxProps = 256;
    private const uint SocketsTag = 0x544B4353;     // "SCKT" little-endian
    private const uint PropsTag = 0x504F5250;       // "PROP" little-endian
    private const uint PropClipsTag = 0x504C4350;   // "PCLP" little-endian

    public SkinnedMeshSocket[] Sockets { get; private set; } = [];
    public SkinnedMeshProp[] Props { get; private set; } = [];
    // The effects it carries (MeshEffect.cs), its props' as `<prop>/<effect>`.
    public MeshEffect[] Effects { get; private set; } = [];
    // The effect named so (a prop's as `<prop>/<effect>`; a manual one's user: MeshEffect.FrameIn on
    // the posed joints, then play it), null: none.
    public MeshEffect? FindEffect(string name) => MeshEffect.Find(Effects, name) is var i and >= 0 ? Effects[i] : null;

    // The prop's index, or -1. Load time: compares strings; keep the index.
    public int FindProp(string name)
    {
        for (var i = 0; i < Props.Length; i++)
            if (Props[i].Name == name)
                return i;
        return -1;
    }

    // The prop's model frame in a pose (world: ComputeWorld's): where a static prop is drawn, and
    // the root its sockets on no joint are on. Allocation-free.
    public Matrix4x4 PropMatrix(int prop, ReadOnlySpan<Matrix4x4> world)
    {
        var p = Props[prop];
        return p.Joint < 0 ? p.Local * RootTransform : p.Local * world[p.Joint];
    }

    // A skinned prop's joint matrices in this mesh's model space, one per prop joint: the holder's
    // posed joints that drive them, a scaled prop's scale on the left (to pose the prop's own
    // sockets: SocketMatrix(socket, propWorld, PropMatrix)). Allocation-free.
    public void ComputePropWorld(int prop, ReadOnlySpan<Matrix4x4> world, Span<Matrix4x4> propWorld)
    {
        var p = Props[prop];
        var map = p.JointMap;
        if (!p.Scaled)
        {
            for (var k = 0; k < map.Length; k++)
                propWorld[k] = world[map[k]];
            return;
        }
        var scale = Matrix4x4.CreateScale(p.Scale);
        for (var k = 0; k < map.Length; k++)
            propWorld[k] = scale * world[map[k]];
    }

    // A skinned prop's joint palette (skin matrices) from the holder's pose: its own inverse binds
    // (the prop asset's InverseBindMatrices) times the holder's joints that drive them (a scaled
    // prop's scale between them). Keyed scale comes through (a joint scaled to 0 collapses what it
    // skins). Allocation-free.
    public void ComputePropSkin(int prop, ReadOnlySpan<Matrix4x4> world, ReadOnlySpan<Matrix4x4> propInverseBind, Span<Matrix4x4> skin)
    {
        var p = Props[prop];
        var map = p.JointMap;
        if (!p.Scaled)
        {
            for (var k = 0; k < map.Length; k++)
                skin[k] = propInverseBind[k] * world[map[k]];
            return;
        }
        var scale = Matrix4x4.CreateScale(p.Scale);
        for (var k = 0; k < map.Length; k++)
            skin[k] = propInverseBind[k] * scale * world[map[k]];
    }

    public void ComputePropSkin(int prop, ReadOnlySpan<Matrix4x4> world, SkinnedMesh propMesh, Span<Matrix4x4> skin)
    {
        if (propMesh.JointCount != Props[prop].JointCount)
            throw new InvalidOperationException($"Prop '{Props[prop].Name}' maps {Props[prop].JointCount} joints; '{propMesh.Name}' has {propMesh.JointCount}.");
        ComputePropSkin(prop, world, propMesh.InverseBindMatrices, skin);
    }

    // After the holder's clip (holderClip, an index into Clips; -1: none) was sampled into local
    // (JointCount local poses): the joints the prop's own clip keys, from that clip at propTime
    // (seconds on the prop's own clock, wrapped when it loops, else held at its end). Nothing
    // when the prop has no clip or the holder's clip keys the prop itself. True when it wrote.
    // Allocation-free.
    public bool SamplePropClip(int prop, int holderClip, float propTime, Span<JointPose> local)
    {
        if ((uint)prop >= (uint)Props.Length) return false;
        var p = Props[prop];
        if ((uint)p.Clip >= (uint)Clips.Length || p.IsKeyedBy(holderClip)) return false;
        Clips[p.Clip].Sample(propTime, p.ClipLoops, p.ClipJoints, local);
        return true;
    }

    // ---- a held prop as its own instance ----
    //
    // A skinned prop drawn from its own asset with a pose of its own (its own clips, an
    // Animator3D) rather than the holder's baked joints: its frame is PropMatrix on the holder's
    // pose, its joints are its own local pose under it (row vectors):
    //
    //      root          = PropMatrix(prop, holderWorld)
    //      propWorld[k]  = propLocal[k] * (parent < 0 ? root : propWorld[parent])
    //      skin[k]       = propMesh.InverseBindMatrices[k] * propWorld[k]
    //
    // At the prop's rest this is exactly ComputePropWorld / ComputePropSkin on the holder's rest.
    // A holder clip that keys the prop's joints (the baked `<prop>/<bone>`: a grip adjusted in the
    // holder's idle) gives them as the holder's local poses; HolderPoseToProp turns one into the
    // prop's own local pose to blend with or replace the prop's.

    // The prop's joints in this (the holder's) model space from its own local pose. Allocation-free.
    public void ComputeHeldPropWorld(int prop, ReadOnlySpan<Matrix4x4> holderWorld, SkinnedMesh propMesh, ReadOnlySpan<JointPose> propLocal,
        Span<Matrix4x4> propWorld, out Matrix4x4 root)
    {
        root = PropMatrix(prop, holderWorld);
        ComputeWorld(propMesh.Parents, root, propLocal, propWorld);
    }

    // The holder's local pose of the joint that drives the prop's joint k (JointMap[k], the
    // holder's clip sample) as the prop's own local pose of k: a child joint's is the same (a
    // scaled prop's translation in its own units); the prop's root's is relative to the bind
    // joint in the holder and becomes relative to the prop's frame (Local). Allocation-free.
    public JointPose HolderPoseToProp(int prop, int k, ReadOnlySpan<int> propParents, in JointPose holderLocal)
    {
        var p = Props[prop];
        if (propParents[k] >= 0)
        {
            if (!p.Scaled) return holderLocal;
            var q = holderLocal;
            q.Translation /= p.Scale;
            return q;
        }
        // S * holder local = prop local * Local (both relative to the bind joint's frame).
        if (!Matrix4x4.Invert(p.Local, out var inverse))
            return holderLocal;
        var m = holderLocal.ToMatrix() * inverse;
        if (p.Scaled)
            m = Matrix4x4.CreateScale(p.Scale) * m;
        if (!Matrix4x4.Decompose(m, out var scale, out var rotation, out var translation))
            return holderLocal;
        return new JointPose(translation, Quaternion.Normalize(rotation), scale);
    }

    // The socket's index, or -1. Load time: compares strings; keep the index for per-frame use.
    public int FindSocket(string name)
    {
        for (var i = 0; i < Sockets.Length; i++)
            if (Sockets[i].Name == name)
                return i;
        return -1;
    }

    // The socket's model-space frame in a pose: world = ComputeWorld's joint matrices (one per
    // joint, RootTransform included). Allocation-free.
    public Matrix4x4 SocketMatrix(int socket, ReadOnlySpan<Matrix4x4> world) =>
        SocketMatrix(Sockets[socket], world, RootTransform);

    // The same at rest (the rest pose's joint matrices worked out along the parents).
    public Matrix4x4 SocketRestMatrix(int socket)
    {
        var s = Sockets[socket];
        if (s.Joint < 0) return s.Local * RootTransform;
        var m = s.Local;
        for (var j = s.Joint; j >= 0; j = Parents[j])
            m *= RestPose[j].ToMatrix();
        return m * RootTransform;
    }

    // Any socket on any skeleton: its frame from the joint matrices of a pose, root being the
    // frame a socket on no joint is in (a holder's RootTransform; for a held prop, its PropMatrix).
    public static Matrix4x4 SocketMatrix(in SkinnedMeshSocket socket, ReadOnlySpan<Matrix4x4> world, in Matrix4x4 root) =>
        socket.Joint < 0 ? socket.Local * root : socket.Local * world[socket.Joint];

    private static void WriteSockets(BinaryWriter writer, IReadOnlyList<SkinnedMeshSocket> sockets, int jointCount)
    {
        if (sockets.Count > MaxSockets)
            throw new InvalidDataException($"A skinned mesh can have {MaxSockets} sockets, not {sockets.Count}.");
        writer.Write(SocketsTag);
        writer.Write(sockets.Count);
        foreach (var socket in sockets)
        {
            if (socket.Joint < -1 || socket.Joint >= jointCount)
                throw new InvalidDataException($"Socket '{socket.Name}' is on joint {socket.Joint}; the skeleton has {jointCount}.");
            writer.Write(socket.Name ?? "");
            writer.Write(socket.Joint);
            Write(writer, socket.Local);
        }
    }

    private static void WriteProps(BinaryWriter writer, IReadOnlyList<SkinnedMeshProp> props, int jointCount, int socketCount)
    {
        if (props.Count > MaxProps)
            throw new InvalidDataException($"A skinned mesh can have {MaxProps} props, not {props.Count}.");
        writer.Write(PropsTag);
        writer.Write(props.Count);
        for (var i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            if (prop.Joint < -1 || prop.Joint >= jointCount || prop.Socket < -1 || prop.Socket >= socketCount || prop.Parent < -1 || prop.Parent >= i)
                throw new InvalidDataException($"Prop '{prop.Name}' names a joint, socket or parent prop outside the mesh.");
            writer.Write(prop.Name ?? "");
            writer.Write(prop.Asset ?? "");
            writer.Write((byte)(prop.Skinned ? 1 : 0));
            writer.Write(prop.Joint);
            writer.Write(prop.Socket);
            Write(writer, prop.Local);
            writer.Write(prop.Parent);
            writer.Write(prop.JointMap.Length);
            foreach (var joint in prop.JointMap)
            {
                if ((uint)joint >= (uint)jointCount)
                    throw new InvalidDataException($"Prop '{prop.Name}' maps to joint {joint}; the skeleton has {jointCount}.");
                writer.Write(joint);
            }
        }
    }

    private static void WritePropClips(BinaryWriter writer, IReadOnlyList<SkinnedMeshProp> props, int jointCount, int clipCount)
    {
        writer.Write(PropClipsTag);
        writer.Write(props.Count);
        foreach (var prop in props)
        {
            if (prop.Clip < -1 || prop.Clip >= clipCount)
                throw new InvalidDataException($"Prop '{prop.Name}' has clip {prop.Clip}; the mesh has {clipCount}.");
            writer.Write(prop.Clip);
            if (prop.Clip < 0) continue;
            writer.Write((byte)(prop.ClipLoops ? 1 : 0));
            writer.Write(prop.ClipJoints.Length);
            foreach (var joint in prop.ClipJoints)
            {
                if ((uint)joint >= (uint)jointCount)
                    throw new InvalidDataException($"Prop '{prop.Name}''s clip keys joint {joint}; the skeleton has {jointCount}.");
                writer.Write(joint);
            }
            var keyedBy = 0;
            for (var c = 0; c < prop.KeyedBy.Length && c < clipCount; c++)
                if (prop.KeyedBy[c]) keyedBy++;
            writer.Write(keyedBy);
            for (var c = 0; c < prop.KeyedBy.Length && c < clipCount; c++)
                if (prop.KeyedBy[c]) writer.Write(c);
        }
    }

    // After the tag: the props read again with their clips.
    private static void ReadPropClips(BinaryReader reader, SkinnedMeshProp[] props, int jointCount, int clipCount)
    {
        var count = reader.ReadInt32();
        if (count != props.Length)
            throw new InvalidDataException($"The prop clips are for {count} props, the mesh has {props.Length}.");
        for (var i = 0; i < count; i++)
        {
            var p = props[i];
            var clip = reader.ReadInt32();
            if (clip < -1 || clip >= clipCount)
                throw new InvalidDataException($"Prop '{p.Name}' has clip {clip}; the mesh has {clipCount}.");
            if (clip < 0) continue;
            var loops = reader.ReadByte() != 0;
            var jointsCount = reader.ReadInt32();
            if (jointsCount is < 0 or > MaxJoints)
                throw new InvalidDataException($"Prop '{p.Name}''s clip keys {jointsCount} joints.");
            var joints = new int[jointsCount];
            for (var k = 0; k < jointsCount; k++)
                if ((uint)(joints[k] = reader.ReadInt32()) >= (uint)jointCount)
                    throw new InvalidDataException($"Prop '{p.Name}''s clip keys joint {joints[k]}; the skeleton has {jointCount}.");
            var keyedCount = reader.ReadInt32();
            if (keyedCount < 0 || keyedCount > clipCount)
                throw new InvalidDataException($"Prop '{p.Name}' is keyed by {keyedCount} clips; the mesh has {clipCount}.");
            var keyedBy = new bool[clipCount];
            for (var k = 0; k < keyedCount; k++)
            {
                var c = reader.ReadInt32();
                if ((uint)c >= (uint)clipCount)
                    throw new InvalidDataException($"Prop '{p.Name}' is keyed by clip {c}; the mesh has {clipCount}.");
                keyedBy[c] = true;
            }
            props[i] = new SkinnedMeshProp(p.Name, p.Asset, p.Skinned, p.Joint, p.Socket, p.Local, p.Parent, p.JointMap)
            {
                Clip = clip,
                ClipLoops = loops,
                ClipJoints = joints,
                KeyedBy = keyedBy,
            };
        }
    }

    // After the tag.
    private static SkinnedMeshProp[] ReadProps(BinaryReader reader, int jointCount, int socketCount)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxProps)
            throw new InvalidDataException($"Invalid prop count: {count}.");
        var props = new SkinnedMeshProp[count];
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var asset = reader.ReadString();
            var skinned = reader.ReadByte() != 0;
            var joint = reader.ReadInt32();
            var socket = reader.ReadInt32();
            var local = ReadMatrix(reader);
            var parent = reader.ReadInt32();
            var mapCount = reader.ReadInt32();
            if (joint < -1 || joint >= jointCount || socket < -1 || socket >= socketCount || parent < -1 || parent >= i || mapCount is < 0 or > MaxJoints)
                throw new InvalidDataException($"Prop '{name}' names a joint, socket or parent prop outside the mesh.");
            var map = new int[mapCount];
            for (var k = 0; k < mapCount; k++)
            {
                map[k] = reader.ReadInt32();
                if ((uint)map[k] >= (uint)jointCount)
                    throw new InvalidDataException($"Prop '{name}' maps to joint {map[k]}; the skeleton has {jointCount}.");
            }
            props[i] = new SkinnedMeshProp(name, asset, skinned, joint, socket, local, parent, map);
        }
        return props;
    }

    // After the tag.
    private static SkinnedMeshSocket[] ReadSockets(BinaryReader reader, int jointCount)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxSockets)
            throw new InvalidDataException($"Invalid socket count: {count}.");
        var sockets = new SkinnedMeshSocket[count];
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            var joint = reader.ReadInt32();
            if (joint < -1 || joint >= jointCount)
                throw new InvalidDataException($"Socket '{name}' is on joint {joint}; the skeleton has {jointCount}.");
            sockets[i] = new SkinnedMeshSocket(name, joint, ReadMatrix(reader));
        }
        return sockets;
    }
}
