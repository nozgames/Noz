//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ;
using NoZ.Platform;

namespace NoZ;

/// <summary>
/// A vertex of an imported mesh.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly struct MeshVertex3D : IVertex
{
    public readonly Vector3 Position;
    public readonly Vector3 Normal;
    public readonly Vector4 Tangent;
    public readonly Vector2 TexCoord0;
    public readonly Vector4 Color0;
    public readonly Vector2 TexCoord1;
    public readonly Vector2 TexCoord2;
    /// <summary>Authored surface emission multiplier; independent of vertex color and scene lights.</summary>
    public readonly float EmissionStrength;

    public MeshVertex3D(
        Vector3 position,
        Vector3 normal,
        Vector4 tangent,
        Vector2 texCoord0,
        Vector4 color0,
        Vector2 texCoord1 = default,
        Vector2 texCoord2 = default,
        float emissionStrength = 0)
    {
        Position = position;
        Normal = normal;
        Tangent = tangent;
        TexCoord0 = texCoord0;
        Color0 = color0;
        TexCoord1 = texCoord1;
        TexCoord2 = texCoord2;
        EmissionStrength = emissionStrength;
    }

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<MeshVertex3D>(),
        Attributes =
        [
            new VertexAttribute(0, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(Position))),
            new VertexAttribute(1, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(Normal))),
            new VertexAttribute(2, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(Tangent))),
            new VertexAttribute(3, 2, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(TexCoord0))),
            new VertexAttribute(4, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(Color0))),
            // Locations 5..13 belong to the standard prop instance stream.
            new VertexAttribute(14, 1, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(EmissionStrength))),
            // UV2/UV3 share one attribute, the last of the 16 locations the vertex formats use.
            new VertexAttribute(15, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<MeshVertex3D>(nameof(TexCoord1))),
        ]
    };
}

/// <summary>
/// A contiguous indexed primitive within a <see cref="Mesh"/>.
/// </summary>
public readonly record struct MeshPrimitive(
    string Name,
    string Material,
    int VertexOffset,
    int VertexCount,
    int IndexOffset,
    int IndexCount);

// The asset header's flags of a Mesh and a SkinnedMesh.
public static class MeshFlags
{
    public const ushort Shines = 1;     // Mesh.Shines, SkinnedMesh.Shines
    // A skinned mesh lit by its planes, imported with the project's `island_weights`: for the import alone, which so
    // sees an asset made with another setting. Whether it has such weights SkinnedMesh.HasNormalWeights says.
    public const ushort IslandWeights = 2;
}

/// <summary>
/// Runtime mesh data produced by the graphics3d editor extension's .mesh importer.
/// </summary>
public sealed class Mesh : Asset
{
    public static readonly AssetType Type = AssetType.FromString("MESH");
    public const ushort Version = 5;

    private const int MaxElementCount = 100_000_000;
    private RenderMesh _renderMesh;

    public MeshVertex3D[] Vertices { get; private set; } = [];
    public uint[] Indices { get; private set; } = [];
    public MeshPrimitive[] Primitives { get; private set; } = [];
    public MeshChannels Channels { get; private set; }
    /// <summary>Name of the texture the mesh's UVs sample (a palette). Empty uses the host default.</summary>
    public string Texture { get; private set; } = "";
    // It takes the palette's materials (Materials3D) where a draw asks for them (Shapes3D.Shine):
    // the import's `[mesh] shine = true` of its .meta. The one rule the game's draws and the
    // editor's mesh view both read.
    public bool Shines { get; set; }
    public Vector3 BoundsMin { get; private set; }
    public Vector3 BoundsMax { get; private set; }
    // The effects it carries (MeshEffect.cs: model space, Joint -1), none for most meshes.
    public MeshEffect[] Effects { get; private set; } = [];
    // The effect named so (a manual one's user: MeshEffect.FrameIn, then play it), null: none.
    public MeshEffect? FindEffect(string name) => MeshEffect.Find(Effects, name) is var i and >= 0 ? Effects[i] : null;
    public Vector3 BoundsCenter => (BoundsMin + BoundsMax) * 0.5f;
    public Vector3 BoundsSize => BoundsMax - BoundsMin;
    public RenderMesh RenderMesh => _renderMesh;

    public Mesh() : base(Type)
    {
    }

    private Mesh(string name) : base(Type, name)
    {
    }

    /// <summary>
    /// Registers this optional asset type with NoZ. Safe to call more than once.
    /// </summary>
    public static void RegisterDef()
    {
        var existing = Asset.GetDef(Type);
        if (existing != null)
        {
            if (existing.RuntimeType != typeof(Mesh))
                throw new InvalidOperationException($"Asset type {Type} is already registered by {existing.RuntimeType.FullName}.");
            return;
        }

        RegisterDef(new AssetDef(Type, "Mesh", typeof(Mesh), LoadAsset, Version));
    }

    public override void Reload() => Reload(dispose: false);

    // Reads a whole Mesh file (asset header included) without the asset registry and without
    // uploading it (any thread; RenderMesh stays empty), e.g. for an editor thumbnail or a tool.
    // Throws on a malformed file.
    public static Mesh Read(Stream stream, string name)
    {
        RegisterDef();
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (reader.ReadUInt32() != 0x4E4F5A41 || new AssetType(reader.ReadUInt32()) != Type)  // "NOZA"
            throw new InvalidDataException($"{name} is not a Mesh asset.");
        reader.ReadUInt16();    // version (LoadData reads it again from the header)
        reader.ReadUInt16();    // flags
        var asset = new Mesh(name);
        asset.LoadData(reader);
        return asset;
    }

    // A mesh built at runtime (e.g. assembled from another mesh's primitives at level load),
    // uploaded now; not in the asset registry. texture names the texture asset it samples, as an
    // imported mesh's does. Dispose it to free the GPU buffers. Allocates; load time only.
    public static Mesh Create(string name, MeshVertex3D[] vertices, uint[] indices, MeshPrimitive[] primitives, string texture = "")
    {
        var mesh = new Mesh(name);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < vertices.Length; i++)
        {
            min = Vector3.Min(min, vertices[i].Position);
            max = Vector3.Max(max, vertices[i].Position);
        }
        if (vertices.Length == 0) min = max = Vector3.Zero;
        mesh.BoundsMin = min;
        mesh.BoundsMax = max;
        mesh.Vertices = vertices;
        mesh.Indices = indices;
        mesh.Primitives = primitives;
        mesh.Texture = texture;
        mesh.Channels = MeshChannels.Position | MeshChannels.Normal | MeshChannels.UV1 | MeshChannels.Color;
        mesh.Upload();
        return mesh;
    }

    // The texture asset Texture names (registry cached), or null when it names none or the
    // asset is missing. Load time only: it allocates on first load.
    public global::NoZ.Texture? LoadTexture() =>
        string.IsNullOrEmpty(Texture) ? null : Asset.Load(AssetType.Texture, Texture) as global::NoZ.Texture;

    protected override void Load(BinaryReader reader)
    {
        LoadData(reader);
        Upload();
    }

    private void LoadData(BinaryReader reader)
    {
        // Asset dispatch leaves the seekable stream immediately after its header.
        var payload = reader.BaseStream.Position;
        reader.BaseStream.Position = payload - 4;
        var version = reader.ReadUInt16();
        Shines = (reader.ReadUInt16() & MeshFlags.Shines) != 0;
        if (version is not (1 or 2 or 3 or 4 or 5)) throw new InvalidDataException("Unsupported mesh version.");
        var boundsMin = ReadVector3(reader);
        var boundsMax = ReadVector3(reader);

        var vertexCount = ReadCount(reader, "vertex");
        var vertices = new MeshVertex3D[vertexCount];
        for (var i = 0; i < vertices.Length; i++)
        {
            vertices[i] = new MeshVertex3D(
                ReadVector3(reader),
                ReadVector3(reader),
                ReadVector4(reader),
                ReadVector2(reader),
                ReadVector4(reader),
                version >= 2 ? ReadVector2(reader) : Vector2.Zero,
                version >= 2 ? ReadVector2(reader) : Vector2.Zero,
                version >= 3 ? reader.ReadSingle() : 0);
            ValidateEmission(vertices[i].EmissionStrength);
        }

        var indexCount = ReadCount(reader, "index");
        var indices = new uint[indexCount];
        for (var i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.ReadUInt32();
            if (indices[i] >= vertexCount)
                throw new InvalidDataException($"Mesh index {indices[i]} is outside the vertex array.");
        }

        var primitiveCount = ReadCount(reader, "primitive");
        var primitives = new MeshPrimitive[primitiveCount];
        for (var i = 0; i < primitives.Length; i++)
        {
            var primitive = new MeshPrimitive(
                reader.ReadString(),
                reader.ReadString(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32(),
                reader.ReadInt32());

            ValidatePrimitive(primitive, vertexCount, indexCount);
            primitives[i] = primitive;
        }

        Channels = version >= 4 ? (MeshChannels)reader.ReadInt32() : MeshChannels.Unknown;
        Texture = version >= 5 ? reader.ReadString() : "";
        // An optional chunk after the texture (a file without effects ends here).
        var effects = Array.Empty<MeshEffect>();
        var stream = reader.BaseStream;
        if (version >= 5 && stream.CanSeek && stream.Length - stream.Position >= 4 && reader.ReadUInt32() == MeshEffect.Tag)
            effects = MeshEffect.Read(reader, 0, 0);
        Effects = effects;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Vertices = vertices;
        Indices = indices;
        Primitives = primitives;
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

        _renderMesh = Graphics.CreateMesh<MeshVertex3D>(
            Vertices.Length,
            Indices.Length,
            BufferUsage.Static,
            Name,
            MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_renderMesh, Vertices.AsSpan(), Indices.AsSpan());
        Native = _renderMesh.Handle;
    }

    /// <summary>
    /// Writes the versioned binary representation consumed by <see cref="Load(BinaryReader)"/>.
    /// </summary>
    public static void Write(
        Stream stream,
        IReadOnlyList<MeshVertex3D> vertices,
        IReadOnlyList<uint> indices,
        IReadOnlyList<MeshPrimitive> primitives,
        Vector3 boundsMin,
        Vector3 boundsMax,
        MeshChannels channels = MeshChannels.Unknown,
        string? texture = null,
        IReadOnlyList<MeshEffect>? effects = null,
        bool shines = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(primitives);

        if (vertices.Count > MaxElementCount || indices.Count > MaxElementCount || primitives.Count > MaxElementCount)
            throw new ArgumentOutOfRangeException(nameof(vertices), "Mesh exceeds the supported element count.");

        foreach (var index in indices)
            if (index >= vertices.Count)
                throw new InvalidDataException($"Mesh index {index} is outside the vertex array.");

        foreach (var primitive in primitives)
            ValidatePrimitive(primitive, vertices.Count, indices.Count);

        foreach (var vertex in vertices) ValidateEmission(vertex.EmissionStrength);

        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.WriteAssetHeader(Type, Version, shines ? MeshFlags.Shines : (ushort)0);
        Write(writer, boundsMin);
        Write(writer, boundsMax);

        writer.Write(vertices.Count);
        foreach (var vertex in vertices)
        {
            Write(writer, vertex.Position);
            Write(writer, vertex.Normal);
            Write(writer, vertex.Tangent);
            Write(writer, vertex.TexCoord0);
            Write(writer, vertex.Color0);
            Write(writer, vertex.TexCoord1);
            Write(writer, vertex.TexCoord2);
            writer.Write(vertex.EmissionStrength);
        }

        writer.Write(indices.Count);
        foreach (var index in indices)
            writer.Write(index);

        writer.Write(primitives.Count);
        foreach (var primitive in primitives)
        {
            writer.Write(primitive.Name ?? string.Empty);
            writer.Write(primitive.Material ?? string.Empty);
            writer.Write(primitive.VertexOffset);
            writer.Write(primitive.VertexCount);
            writer.Write(primitive.IndexOffset);
            writer.Write(primitive.IndexCount);
        }
        writer.Write((int)channels);
        writer.Write(texture ?? string.Empty);
        // Only with effects: a mesh without them is written as before, byte for byte.
        if (effects is { Count: > 0 })
        {
            foreach (var e in effects)
                if (e.Joint != -1 || e.Prop != -1)
                    throw new InvalidDataException($"A static mesh's effect '{e.Name}' is in model space (joint and prop -1).");
            MeshEffect.Write(writer, effects, 0, 0);
        }
    }

    private static void ValidateEmission(float strength)
    {
        if (!float.IsFinite(strength) || strength < 0)
            throw new InvalidDataException("Mesh emission strength must be finite and nonnegative.");
    }

    private static Asset LoadAsset(Stream stream, string name)
    {
        var mesh = new Mesh(name);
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

    private static void ValidatePrimitive(MeshPrimitive primitive, int vertexCount, int indexCount)
    {
        if (primitive.VertexOffset < 0 || primitive.VertexCount < 0 ||
            primitive.VertexOffset > vertexCount - primitive.VertexCount)
            throw new InvalidDataException($"Primitive '{primitive.Name}' has an invalid vertex range.");

        if (primitive.IndexOffset < 0 || primitive.IndexCount < 0 ||
            primitive.IndexOffset > indexCount - primitive.IndexCount)
            throw new InvalidDataException($"Primitive '{primitive.Name}' has an invalid index range.");
    }

    private static Vector2 ReadVector2(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle());

    private static Vector3 ReadVector3(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Vector4 ReadVector4(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static void Write(BinaryWriter writer, Vector2 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
    }

    private static void Write(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static void Write(BinaryWriter writer, Vector4 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
        writer.Write(value.W);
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
