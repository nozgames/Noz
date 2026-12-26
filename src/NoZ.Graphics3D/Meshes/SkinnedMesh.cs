//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A skinned mesh asset: one mesh skinned to a joint hierarchy, plus the animation clips
//  authored for that skeleton. Produced by the graphics3d editor extension from a rigged .mesh
//  and its .anim clips. Everything is in the asset's model space, Y up,
//  meters, with the import options (yaw, height, origin) already applied.
//
//  Skinning (System.Numerics row vectors):
//      world(j) = local(j) * world(parent(j))       world(root) = local(root) * RootTransform
//      skin(j)  = InverseBindMatrices[j] * world(j)
//      position = sum_i weight_i * (vertex * skin(joint_i))
//  Joints are stored parents first (Parents[j] < j), so one forward pass computes them.
//
//  Binary format (SKMS, version 1), after the asset header:
//      bounds min, max (rest pose)          3 + 3 floats
//      texture name                         string
//      root transform                       16 floats
//      joint count                          int (<= MaxJoints)
//        name, parent (int), inverse bind (16 floats), rest T (3) R (4) S (3)
//      vertex count                         int
//        position 3, normal 3, uv 2, color 4, joints 4 x ushort, weights 4
//      index count                          int, then uint indices
//      clip count                           int
//        name, sample rate (float), frame count (int), root speed (float),
//        frame count x joint count poses: T (3) R (4) S (3), frame-major
//      optional chunks, at the end, each a FourCC then its data (older files stop before them;
//      a reader stops at a chunk it doesn't know, so older readers ignore newer ones; MRKS first):
//        "MRKS" (uint FourCC), then per clip: marker count (int), then name, time (float, s)
//        "RGDL" (uint FourCC), the ragdoll (RagdollData: bodies and their joints)
//        "SCKT" (uint FourCC), the sockets (SkinnedMesh.Attach.cs: name, joint, local matrix)
//        "PROP" (uint FourCC), the props (SkinnedMesh.Attach.cs: asset, bind, joint map)
//        "CMRA" (uint FourCC), the cameras (SkinnedMesh.Cameras.cs: name, joint, local, lens)
//        "PCLP" (uint FourCC), the props' own clips (SkinnedMesh.Attach.cs), only when a prop
//        has one
//        "EFCT" (uint FourCC), the effects it carries (MeshEffect.cs), only when it has one
//        "CLOP" (uint FourCC), the clips' loop flags (AnimationClip3D.Loop), last, only when a
//        clip loops: per clip a byte (1 loops)
//        "NRMW" (uint FourCC), the normals' own weights, only when a vertex has them: the chunk's own number
//        (int, 1; another is refused), then per vertex four joints and four weights, a byte each, the largest
//        first, the weights 255 together or all 0 (none of its own). A mesh without them has the bytes it always
//        had, so the asset's version says nothing of them
//        "SWNG" (uint FourCC), what swings and its numbers (SwingData.cs), only when the mesh says so; the last
//
//  A normal is turned by its vertex's weights, or by a second set where the vertex has one (NormalWeights), the same
//  for a whole plane: its corners, one normal at rest, have one in every pose. The import makes it where the project
//  asks (IslandWeights there). In a vertex it lies in the joints' unused bits, so a vertex is as large as without it.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public readonly struct SkinnedVertex3D : IVertex
{
    public readonly Vector3 Position;
    public readonly Vector3 Normal;
    public readonly Vector2 TexCoord0;
    public readonly Vector4 Color0;
    // Each: the joint in the lowest byte, then a joint and a weight (of 255) of the normal's own set, 0 without one.
    // The skinned shaders read the joint as `& 255`.
    private readonly int _joint0;
    private readonly int _joint1;
    private readonly int _joint2;
    private readonly int _joint3;
    public readonly Vector4 Weights;

    public int Joint0 => _joint0 & 255;
    public int Joint1 => _joint1 & 255;
    public int Joint2 => _joint2 & 255;
    public int Joint3 => _joint3 & 255;
    // The normal's own set, four bytes each, the first lowest: weights that sum to 255, largest first; 0: it turns by Weights.
    public uint NormalJoints => Bytes(8);
    public uint NormalWeights => Bytes(16);

    private uint Bytes(int from) =>
        ((uint)_joint0 >> from & 255) | ((uint)_joint1 >> from & 255) << 8 | ((uint)_joint2 >> from & 255) << 16 | ((uint)_joint3 >> from & 255) << 24;

    public SkinnedVertex3D(Vector3 position, Vector3 normal, Vector2 texCoord0, Vector4 color0, int joint0, int joint1, int joint2, int joint3, Vector4 weights,
        uint normalJoints = 0, uint normalWeights = 0)
    {
        if ((uint)(joint0 | joint1 | joint2 | joint3) > 255)
            throw new InvalidDataException($"A vertex references joints {joint0}, {joint1}, {joint2}, {joint3}; a skinned mesh has at most {SkinnedMesh.MaxJoints}.");
        int Packed(int joint, int k) => joint | (int)(normalJoints >> (8 * k) & 255) << 8 | (int)(normalWeights >> (8 * k) & 255) << 16;
        Position = position;
        Normal = normal;
        TexCoord0 = texCoord0;
        Color0 = color0;
        _joint0 = Packed(joint0, 0);
        _joint1 = Packed(joint1, 1);
        _joint2 = Packed(joint2, 2);
        _joint3 = Packed(joint3, 3);
        Weights = weights;
    }

    // The same vertex with a set of its own for the normal.
    public SkinnedVertex3D WithNormalWeights(uint joints, uint weights) =>
        new(Position, Normal, TexCoord0, Color0, Joint0, Joint1, Joint2, Joint3, Weights, joints, weights);

    public int GetJoint(int i) => i switch { 0 => Joint0, 1 => Joint1, 2 => Joint2, _ => Joint3 };

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<SkinnedVertex3D>(),
        Attributes =
        [
            new VertexAttribute(0, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(Position))),
            new VertexAttribute(1, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(Normal))),
            new VertexAttribute(3, 2, VertexAttribType.Float, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(TexCoord0))),
            new VertexAttribute(4, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(Color0))),
            new VertexAttribute(5, 4, VertexAttribType.Int, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(_joint0))),
            new VertexAttribute(6, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<SkinnedVertex3D>(nameof(Weights))),
        ]
    };
}

// A joint's transform relative to its parent.
[StructLayout(LayoutKind.Sequential)]
public struct JointPose
{
    public Vector3 Translation;
    public Quaternion Rotation;
    public Vector3 Scale;

    public JointPose(Vector3 translation, Quaternion rotation, Vector3 scale)
    {
        Translation = translation;
        Rotation = rotation;
        Scale = scale;
    }

    public static JointPose Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    // Scaled, turned, then moved; written out, as every joint of every figure is asked for it several times a frame.
    public readonly Matrix4x4 ToMatrix()
    {
        var m = Matrix4x4.CreateFromQuaternion(Rotation);
        m.X *= Scale.X;
        m.Y *= Scale.Y;
        m.Z *= Scale.Z;
        m.W = new Vector4(Translation, 1f);
        return m;
    }

    // Linear on translation and scale, normalized-linear on rotation (shortest arc).
    public static JointPose Lerp(in JointPose a, in JointPose b, float t)
    {
        var rb = b.Rotation;
        if (Quaternion.Dot(a.Rotation, rb) < 0) rb = -rb;
        return new JointPose(
            Vector3.Lerp(a.Translation, b.Translation, t),
            Quaternion.Normalize(Quaternion.Lerp(a.Rotation, rb, t)),
            Vector3.Lerp(a.Scale, b.Scale, t));
    }
}

public sealed partial class SkinnedMesh : Asset
{
    public static readonly AssetType Type = AssetType.FromString("SKMS");
    public const ushort Version = 2;       // 2: a loop is baked to end on its last frame (RigImporter.RateOf)
    // Joints a skinned mesh can have: the width of the GPU joint palette (Shapes3D).
    public const int MaxJoints = 128;

    private const int MaxElementCount = 100_000_000;
    private const uint MarkersTag = 0x534B524D;     // "MRKS" little-endian
    private const uint ClipLoopsTag = 0x504F4C43;   // "CLOP" little-endian
    private const uint ClipAdditiveTag = 0x44444143; // "CADD", one byte per clip
    private const uint NormalWeightsTag = 0x574D524E; // "NRMW"
    private const int NormalWeightsNumber = 1;
    private RenderMesh _renderMesh;

    public SkinnedVertex3D[] Vertices { get; private set; } = [];
    public uint[] Indices { get; private set; } = [];
    public string[] JointNames { get; private set; } = [];
    public int[] Parents { get; private set; } = [];
    public Matrix4x4[] InverseBindMatrices { get; private set; } = [];
    public JointPose[] RestPose { get; private set; } = [];
    public Matrix4x4 RootTransform { get; private set; } = Matrix4x4.Identity;
    public AnimationClip3D[] Clips { get; private set; } = [];
    public string Texture { get; private set; } = "";
    // The ragdoll authored for this skeleton, or null (RagdollData).
    public RagdollData? Ragdoll { get; private set; }
    // What swings on it, as its .mesh says (SwingRig.Authored), or null.
    public SwingData? Swing { get; private set; }
    // It takes the palette's materials (Materials3D) where a draw asks for them (Shapes3D.Shine):
    // the import's `[mesh] shine = true` of its .meta. The one rule the game's draws and the
    // editor's mesh view both read.
    public bool Shines { get; private set; }
    public Vector3 BoundsMin { get; private set; }
    public Vector3 BoundsMax { get; private set; }
    public int JointCount => Parents.Length;
    // The joints the surface is skinned by: one past the highest joint a vertex names. A variant's
    // own props' bones come after its parent's joints and no vertex names them, so a kit with a
    // prop draws with the palette its body was posed into (Shapes3D.SkinnedMesh).
    public int SkinJointCount { get; private set; }
    // Per joint of the surface (SkinJointCount) the box round the vertices that follow it, at rest: posed, the
    // surface lies in the box round all of these, each carried by its joint. Extents under 0: none follows it.
    internal (Vector3 Center, Vector3 Extents)[] JointBoxes { get; private set; } = [];
    // Every vertex' weights sum to 1; otherwise a posed one may lie nearer to the model's origin.
    internal bool WholeWeights { get; private set; }
    // Some vertex has weights of its own for its normal (the header's "NRMW").
    public bool HasNormalWeights { get; private set; }
    public RenderMesh RenderMesh => _renderMesh;

    public SkinnedMesh() : base(Type)
    {
    }

    private SkinnedMesh(string name) : base(Type, name)
    {
    }

    public static void RegisterDef() => RegisterOnce(new AssetDef(Type, "SkinnedMesh", typeof(SkinnedMesh), LoadAsset, Version));

    public override void Reload() => Reload(dispose: false);

    // Reads a whole SkinnedMesh file (asset header included) without the asset registry and without
    // uploading it (any thread; RenderMesh stays empty), e.g. for an editor thumbnail or a tool.
    // Throws on a malformed file.
    public static SkinnedMesh Read(Stream stream, string name)
    {
        RegisterDef();
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != 0x4E4F5A41 || new AssetType(reader.ReadUInt32()) != Type)  // "NOZA"
            throw new InvalidDataException($"{name} is not a SkinnedMesh asset.");
        reader.ReadUInt16();    // version (LoadData reads it again from the header)
        reader.ReadUInt16();    // flags
        var asset = new SkinnedMesh(name);
        asset.LoadData(reader);
        return asset;
    }

    public global::NoZ.Texture? LoadTexture() =>
        string.IsNullOrEmpty(Texture) ? null : Asset.Load(AssetType.Texture, Texture) as global::NoZ.Texture;

    // The clip with this name, or null. Load time: compares strings.
    public AnimationClip3D? FindClip(string name)
    {
        foreach (var clip in Clips)
            if (clip.Name == name)
                return clip;
        return null;
    }

    // Its index in Clips, or -1 (what SamplePropClip takes as the holder's clip).
    public int FindClipIndex(string name)
    {
        for (var i = 0; i < Clips.Length; i++)
            if (Clips[i].Name == name)
                return i;
        return -1;
    }

    public int FindJoint(string name) => Array.IndexOf(JointNames, name);

    protected override void Load(BinaryReader reader)
    {
        LoadData(reader);
        Upload();
    }

    private void LoadData(BinaryReader reader)
    {
        // The header's flags, just read past (Mesh.LoadData).
        reader.BaseStream.Position -= 2;
        Shines = (reader.ReadUInt16() & MeshFlags.Shines) != 0;
        var boundsMin = ReadVector3(reader);
        var boundsMax = ReadVector3(reader);
        var texture = reader.ReadString();
        var root = ReadMatrix(reader);

        var jointCount = reader.ReadInt32();
        if (jointCount is < 1 or > MaxJoints)
            throw new InvalidDataException($"Skinned mesh joint count {jointCount} is outside 1..{MaxJoints}.");
        var names = new string[jointCount];
        var parents = new int[jointCount];
        var inverseBind = new Matrix4x4[jointCount];
        var rest = new JointPose[jointCount];
        for (var j = 0; j < jointCount; j++)
        {
            names[j] = reader.ReadString();
            parents[j] = reader.ReadInt32();
            if (parents[j] < -1 || parents[j] >= j)
                throw new InvalidDataException($"Joint {j} has parent {parents[j]}; joints must be stored parents first.");
            inverseBind[j] = ReadMatrix(reader);
            rest[j] = ReadPose(reader);
        }

        var vertexCount = ReadCount(reader, "vertex");
        var vertices = new SkinnedVertex3D[vertexCount];
        for (var i = 0; i < vertexCount; i++)
        {
            var position = ReadVector3(reader);
            var normal = ReadVector3(reader);
            var uv = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            var color = ReadVector4(reader);
            int j0 = reader.ReadUInt16(), j1 = reader.ReadUInt16(), j2 = reader.ReadUInt16(), j3 = reader.ReadUInt16();
            if (j0 >= jointCount || j1 >= jointCount || j2 >= jointCount || j3 >= jointCount)
                throw new InvalidDataException($"Vertex {i} references a joint outside the skeleton.");
            vertices[i] = new SkinnedVertex3D(position, normal, uv, color, j0, j1, j2, j3, ReadVector4(reader));
        }

        var indexCount = ReadCount(reader, "index");
        var indices = new uint[indexCount];
        for (var i = 0; i < indexCount; i++)
        {
            indices[i] = reader.ReadUInt32();
            if (indices[i] >= vertexCount)
                throw new InvalidDataException($"Index {indices[i]} is outside the vertex array.");
        }

        var clipCount = ReadCount(reader, "clip");
        var clips = new AnimationClip3D[clipCount];
        for (var c = 0; c < clipCount; c++)
        {
            var name = reader.ReadString();
            var rate = reader.ReadSingle();
            var frames = reader.ReadInt32();
            var rootSpeed = reader.ReadSingle();
            if (!(rate > 0) || frames < 1 || (long)frames * jointCount > MaxElementCount)
                throw new InvalidDataException($"Clip '{name}' has an invalid sample rate or frame count.");
            var samples = new JointPose[frames * jointCount];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = ReadPose(reader);
            clips[c] = new AnimationClip3D(name, rate, frames, jointCount, rootSpeed, samples);
        }
        var stream = reader.BaseStream;
        RagdollData? ragdoll = null;
        SwingData? swing = null;
        SkinnedMeshSocket[] sockets = [];
        SkinnedMeshProp[] props = [];
        SkinnedMeshCamera[] cameras = [];
        MeshEffect[] effects = [];
        var normalWeights = false;
        while (stream.CanSeek && stream.Length - stream.Position >= 4)
        {
            var tag = reader.ReadUInt32();
            if (RagdollData.IsTag(tag))
            {
                ragdoll = RagdollData.Read(reader, parents, inverseBind);
                continue;
            }
            if (tag == SwingData.Tag)
            {
                swing = SwingData.Read(reader, jointCount);
                continue;
            }
            if (tag == SocketsTag)
            {
                sockets = ReadSockets(reader, jointCount);
                continue;
            }
            if (tag == PropsTag)
            {
                props = ReadProps(reader, jointCount, sockets.Length);
                continue;
            }
            if (tag == CamerasTag)
            {
                cameras = ReadCameras(reader, jointCount);
                continue;
            }
            if (tag == PropClipsTag)
            {
                ReadPropClips(reader, props, jointCount, clipCount);
                continue;
            }
            if (tag == MeshEffect.Tag)
            {
                effects = MeshEffect.Read(reader, jointCount, props.Length);
                continue;
            }
            if (tag == ClipAdditiveTag)
            {
                for (var c = 0; c < clipCount; c++)
                    clips[c].Additive = reader.ReadByte() != 0;
                continue;
            }
            if (tag == NormalWeightsTag)
            {
                ReadNormalWeights(reader, vertices, jointCount);
                normalWeights = true;
                continue;
            }
            if (tag == ClipLoopsTag)
            {
                for (var c = 0; c < clipCount; c++)
                    clips[c].Loop = reader.ReadByte() != 0;
                continue;
            }
            if (tag != MarkersTag)
                break;      // a chunk this reader doesn't know: the rest is ignored
            for (var c = 0; c < clipCount; c++)
            {
                var count = reader.ReadInt32();
                if (count is < 0 or > 1024)
                    throw new InvalidDataException($"Clip '{clips[c].Name}' has an invalid marker count {count}.");
                var markers = new ClipMarker[count];
                for (var m = 0; m < count; m++)
                    markers[m] = new ClipMarker(reader.ReadString(), reader.ReadSingle());
                var clip = clips[c];
                clips[c] = new AnimationClip3D(clip.Name, clip.SampleRate, clip.FrameCount, clip.JointCount, clip.RootSpeed, clip.Samples, markers) { Loop = clip.Loop, Additive = clip.Additive };
            }
        }

        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Texture = texture;
        RootTransform = root;
        JointNames = names;
        Parents = parents;
        InverseBindMatrices = inverseBind;
        RestPose = rest;
        Vertices = vertices;
        var skinJoints = 0;
        foreach (ref readonly var v in vertices.AsSpan())
            skinJoints = Math.Max(skinJoints, Math.Max(Math.Max(v.Joint0, v.Joint1), Math.Max(v.Joint2, v.Joint3)) + 1);
        SkinJointCount = skinJoints;
        (JointBoxes, WholeWeights) = MakeJointBoxes(vertices, skinJoints);
        HasNormalWeights = normalWeights;
        Indices = indices;
        Clips = clips;
        Ragdoll = ragdoll;
        Swing = swing;
        Sockets = sockets;
        Props = props;
        Cameras = cameras;
        Effects = effects;
    }

    internal static ((Vector3 Center, Vector3 Extents)[] Boxes, bool Whole) MakeJointBoxes(ReadOnlySpan<SkinnedVertex3D> vertices, int joints)
    {
        var min = new Vector3[joints];
        var max = new Vector3[joints];
        Array.Fill(min, new Vector3(float.MaxValue));
        Array.Fill(max, new Vector3(float.MinValue));
        var whole = true;
        foreach (ref readonly var v in vertices)
        {
            var sum = 0f;
            for (var i = 0; i < 4; i++)
            {
                var weight = v.Weights[i];
                sum += weight;
                if (weight <= 0f) continue;
                var joint = v.GetJoint(i);
                min[joint] = Vector3.Min(min[joint], v.Position);
                max[joint] = Vector3.Max(max[joint], v.Position);
            }
            whole &= MathF.Abs(sum - 1f) < 0.002f;
        }
        var boxes = new (Vector3, Vector3)[joints];
        for (var j = 0; j < joints; j++)
            boxes[j] = min[j].X > max[j].X ? (default, new Vector3(-1f)) : ((min[j] + max[j]) * 0.5f, (max[j] - min[j]) * 0.5f);
        return (boxes, whole);
    }

    private static void ReadNormalWeights(BinaryReader reader, SkinnedVertex3D[] vertices, int jointCount)
    {
        var number = reader.ReadInt32();
        if (number != NormalWeightsNumber)
            throw new InvalidDataException($"The mesh's normal weights (NRMW) are number {number}, this engine reads {NormalWeightsNumber}: import it again with this engine, or update the engine.");
        for (var i = 0; i < vertices.Length; i++)
        {
            uint joints = reader.ReadUInt32(), weights = reader.ReadUInt32();
            var sum = 0u;
            for (var k = 0; k < 32; k += 8)
            {
                if ((joints >> k & 255) >= jointCount)
                    throw new InvalidDataException($"Vertex {i}'s normal references a joint outside the skeleton.");
                sum += weights >> k & 255;
            }
            if (sum is not (0 or 255))
                throw new InvalidDataException($"Vertex {i}'s normal has weights that sum to {sum} of 255.");
            if (sum > 0) vertices[i] = vertices[i].WithNormalWeights(joints, weights);
        }
    }

    // Puts the triangles that follow nothing but these joints first and says how many indices they are, to draw that
    // part alone (Shapes3D.SkinnedMesh, indexCount). Load time: it allocates, and uploads the mesh again. A Reload
    // brings a new Indices array in the file's order. Where they are first already it changes nothing.
    public int PutFirst(ReadOnlySpan<bool> joints)
    {
        var follows = new bool[Vertices.Length];
        for (var v = 0; v < follows.Length; v++)
        {
            ref readonly var vertex = ref Vertices[v];
            follows[v] = true;
            for (var i = 0; i < 4; i++)
                follows[v] &= vertex.Weights[i] <= 0f || joints[vertex.GetJoint(i)];
        }
        var ordered = new uint[Indices.Length];
        var (first, count) = (0, 0);
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i + 2 < Indices.Length; i += 3)
            {
                if ((follows[Indices[i]] && follows[Indices[i + 1]] && follows[Indices[i + 2]]) != (pass == 0))
                    continue;
                Indices.AsSpan(i, 3).CopyTo(ordered.AsSpan(count));
                count += 3;
            }
            if (pass == 0)
                first = count;
        }
        if (Indices.AsSpan().SequenceEqual(ordered))
            return first;
        Indices = ordered;
        if (_renderMesh.Handle != nuint.Zero)
            Upload();
        return first;
    }

    private void Upload()
    {
        if (_renderMesh.Handle != nuint.Zero)
            Graphics.DestroyMesh(_renderMesh);
        if (Vertices.Length == 0 || Indices.Length == 0)
        {
            _renderMesh = default;
            Native = nuint.Zero;
            return;
        }

        _renderMesh = Graphics.CreateMesh<SkinnedVertex3D>(Vertices.Length, Indices.Length, BufferUsage.Static, Name, MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_renderMesh, Vertices.AsSpan(), Indices.AsSpan());
        Native = _renderMesh.Handle;
    }

    // Model-space joint matrices for a local pose (one per joint).
    public void ComputeWorld(ReadOnlySpan<JointPose> local, Span<Matrix4x4> world) =>
        ComputeWorld(Parents, RootTransform, local, world);

    // Skin matrices (InverseBindMatrices[j] * world(j)) for a local pose. world is scratch
    // space of JointCount matrices.
    public void ComputeSkin(ReadOnlySpan<JointPose> local, Span<Matrix4x4> world, Span<Matrix4x4> skin) =>
        ComputeSkin(Parents, RootTransform, InverseBindMatrices, local, world, skin);

    // The same for any skeleton (parents first; e.g. an editor posing a source before it is
    // exported): world(j) = local(j) * world(parent), a root's parent being root.
    public static void ComputeWorld(ReadOnlySpan<int> parents, in Matrix4x4 root, ReadOnlySpan<JointPose> local, Span<Matrix4x4> world)
    {
        for (var j = 0; j < parents.Length; j++)
        {
            var parent = parents[j];
            world[j] = local[j].ToMatrix() * (parent < 0 ? root : world[parent]);
        }
    }

    public static void ComputeSkin(ReadOnlySpan<int> parents, in Matrix4x4 root, ReadOnlySpan<Matrix4x4> inverseBind,
        ReadOnlySpan<JointPose> local, Span<Matrix4x4> world, Span<Matrix4x4> skin)
    {
        ComputeWorld(parents, root, local, world);
        for (var j = 0; j < parents.Length; j++)
            skin[j] = inverseBind[j] * world[j];
    }

    // A point skinned by up to 4 joints (weights summing to 1; a zero weight is skipped).
    public static Vector3 SkinPosition(Vector3 position, int joint0, int joint1, int joint2, int joint3, Vector4 weights, ReadOnlySpan<Matrix4x4> skin)
    {
        var p = Vector3.Zero;
        if (weights.X > 0) p += Vector3.Transform(position, skin[joint0]) * weights.X;
        if (weights.Y > 0) p += Vector3.Transform(position, skin[joint1]) * weights.Y;
        if (weights.Z > 0) p += Vector3.Transform(position, skin[joint2]) * weights.Z;
        if (weights.W > 0) p += Vector3.Transform(position, skin[joint3]) * weights.W;
        return p;
    }

    public static Vector3 SkinPosition(in SkinnedVertex3D vertex, ReadOnlySpan<Matrix4x4> skin) =>
        SkinPosition(vertex.Position, vertex.Joint0, vertex.Joint1, vertex.Joint2, vertex.Joint3, vertex.Weights, skin);

    // A vertex's normal turned as lit3d_skinned turns it, not normalised: by its own set of weights where it has one,
    // else by the position's.
    public static Vector3 SkinNormal(in SkinnedVertex3D vertex, ReadOnlySpan<Matrix4x4> skin)
    {
        if (vertex.NormalWeights is > 0 and var own) return SkinNormal(vertex.Normal, vertex.NormalJoints, own, skin);
        var n = Vector3.Zero;
        for (var i = 0; i < 4; i++)
            if (vertex.Weights[i] is > 0f and var weight) n += Vector3.TransformNormal(vertex.Normal, skin[vertex.GetJoint(i)]) * weight;
        return n;
    }

    // By a set of bytes (SkinnedVertex3D.NormalJoints, NormalWeights).
    public static Vector3 SkinNormal(Vector3 normal, uint joints, uint weights, ReadOnlySpan<Matrix4x4> skin)
    {
        var n = Vector3.Zero;
        for (; weights != 0; joints >>= 8, weights >>= 8)
            n += Vector3.TransformNormal(normal, skin[(int)(joints & 255)]) * ((weights & 255) * (1f / 255f));
        return n;
    }

    public static void Write(
        Stream stream,
        IReadOnlyList<SkinnedVertex3D> vertices,
        IReadOnlyList<uint> indices,
        IReadOnlyList<string> jointNames,
        IReadOnlyList<int> parents,
        IReadOnlyList<Matrix4x4> inverseBindMatrices,
        IReadOnlyList<JointPose> restPose,
        in Matrix4x4 rootTransform,
        IReadOnlyList<AnimationClip3D> clips,
        Vector3 boundsMin,
        Vector3 boundsMax,
        string? texture,
        RagdollData? ragdoll = null,
        IReadOnlyList<SkinnedMeshSocket>? sockets = null,
        IReadOnlyList<SkinnedMeshProp>? props = null,
        IReadOnlyList<SkinnedMeshCamera>? cameras = null,
        IReadOnlyList<MeshEffect>? effects = null,
        bool shines = false,
        bool islandWeights = false,     // MeshFlags.IslandWeights
        SwingData? swing = null)
    {
        var jointCount = parents.Count;
        if (jointCount is < 1 or > MaxJoints)
            throw new InvalidDataException($"A skinned mesh needs 1..{MaxJoints} joints, not {jointCount}.");
        if (jointNames.Count != jointCount || inverseBindMatrices.Count != jointCount || restPose.Count != jointCount)
            throw new ArgumentException("Joint arrays differ in length.");
        for (var j = 0; j < jointCount; j++)
            if (parents[j] < -1 || parents[j] >= j)
                throw new InvalidDataException($"Joint {j} has parent {parents[j]}; joints must be stored parents first.");
        foreach (var index in indices)
            if (index >= vertices.Count)
                throw new InvalidDataException($"Index {index} is outside the vertex array.");
        foreach (var clip in clips)
            if (clip.JointCount != jointCount)
                throw new InvalidDataException($"Clip '{clip.Name}' animates {clip.JointCount} joints, the skeleton has {jointCount}.");

        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.WriteAssetHeader(Type, Version, (ushort)((shines ? MeshFlags.Shines : 0) | (islandWeights ? MeshFlags.IslandWeights : 0)));
        Write(writer, boundsMin);
        Write(writer, boundsMax);
        writer.Write(texture ?? "");
        Write(writer, rootTransform);

        writer.Write(jointCount);
        for (var j = 0; j < jointCount; j++)
        {
            writer.Write(jointNames[j] ?? "");
            writer.Write(parents[j]);
            Write(writer, inverseBindMatrices[j]);
            Write(writer, restPose[j]);
        }

        writer.Write(vertices.Count);
        foreach (var v in vertices)
        {
            Write(writer, v.Position);
            Write(writer, v.Normal);
            writer.Write(v.TexCoord0.X);
            writer.Write(v.TexCoord0.Y);
            Write(writer, v.Color0);
            for (var i = 0; i < 4; i++)
            {
                var joint = v.GetJoint(i);
                if ((uint)joint >= (uint)jointCount)
                    throw new InvalidDataException($"A vertex references joint {joint}; the skeleton has {jointCount}.");
                writer.Write((ushort)joint);
            }
            Write(writer, v.Weights);
        }

        writer.Write(indices.Count);
        foreach (var index in indices)
            writer.Write(index);

        writer.Write(clips.Count);
        foreach (var clip in clips)
        {
            writer.Write(clip.Name);
            writer.Write(clip.SampleRate);
            writer.Write(clip.FrameCount);
            writer.Write(clip.RootSpeed);
            foreach (var pose in clip.Samples)
                Write(writer, pose);
        }

        if (clips.Any(c => c.Markers.Length > 0))
        {
            writer.Write(MarkersTag);
            foreach (var clip in clips)
            {
                writer.Write(clip.Markers.Length);
                foreach (var marker in clip.Markers)
                {
                    writer.Write(marker.Name);
                    writer.Write(marker.Time);
                }
            }
        }

        if (ragdoll != null)
        {
            if (ragdoll.BoneBody.Length != jointCount)
                throw new InvalidDataException($"The ragdoll is for {ragdoll.BoneBody.Length} joints, the skeleton has {jointCount}.");
            RagdollData.Write(writer, ragdoll);
        }

        if (sockets is { Count: > 0 })
            WriteSockets(writer, sockets, jointCount);
        if (props is { Count: > 0 })
            WriteProps(writer, props, jointCount, sockets?.Count ?? 0);
        if (cameras is { Count: > 0 })
            WriteCameras(writer, cameras, jointCount);
        if (props != null && props.Any(p => p.HasClip))
            WritePropClips(writer, props, jointCount, clips.Count);
        if (effects is { Count: > 0 })
            MeshEffect.Write(writer, effects, jointCount, props?.Count ?? 0);
        if (clips.Any(c => c.Additive))
        {
            writer.Write(ClipAdditiveTag);
            foreach (var clip in clips)
                writer.Write((byte)(clip.Additive ? 1 : 0));
        }
        if (clips.Any(c => c.Loop))
        {
            writer.Write(ClipLoopsTag);
            foreach (var clip in clips)
                writer.Write((byte)(clip.Loop ? 1 : 0));
        }
        if (vertices.Any(v => v.NormalWeights != 0))
        {
            writer.Write(NormalWeightsTag);
            writer.Write(NormalWeightsNumber);
            foreach (var v in vertices)
            {
                writer.Write(v.NormalJoints);
                writer.Write(v.NormalWeights);
            }
        }
        if (swing != null)
            SwingData.Write(writer, swing, jointCount);
    }

    private static Asset LoadAsset(Stream stream, string name)
    {
        var mesh = new SkinnedMesh(name);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        mesh.Load(reader);
        return mesh;
    }

    private static int ReadCount(BinaryReader reader, string elementName)
    {
        var count = reader.ReadInt32();
        if (count is < 0 or > MaxElementCount)
            throw new InvalidDataException($"Invalid {elementName} count: {count}.");
        return count;
    }

    private static Vector3 ReadVector3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    private static Vector4 ReadVector4(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    private static Matrix4x4 ReadMatrix(BinaryReader r) => new(
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    private static JointPose ReadPose(BinaryReader r) => new(
        ReadVector3(r),
        new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
        ReadVector3(r));

    private static void Write(BinaryWriter w, Vector3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    private static void Write(BinaryWriter w, Vector4 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }

    private static void Write(BinaryWriter w, in Matrix4x4 m)
    {
        w.Write(m.M11); w.Write(m.M12); w.Write(m.M13); w.Write(m.M14);
        w.Write(m.M21); w.Write(m.M22); w.Write(m.M23); w.Write(m.M24);
        w.Write(m.M31); w.Write(m.M32); w.Write(m.M33); w.Write(m.M34);
        w.Write(m.M41); w.Write(m.M42); w.Write(m.M43); w.Write(m.M44);
    }

    private static void Write(BinaryWriter w, in JointPose p)
    {
        Write(w, p.Translation);
        w.Write(p.Rotation.X); w.Write(p.Rotation.Y); w.Write(p.Rotation.Z); w.Write(p.Rotation.W);
        Write(w, p.Scale);
    }

    public override void Dispose()
    {
        if (_renderMesh.Handle != nuint.Zero)
        {
            Graphics.DestroyMesh(_renderMesh);
            _renderMesh = default;
            Native = nuint.Zero;
        }
        base.Dispose();
    }
}
