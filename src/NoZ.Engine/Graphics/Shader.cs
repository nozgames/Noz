//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

[Flags]
public enum ShaderFlags : byte
{
    None = 0,
    Blend = 1 << 0,
    Depth = 1 << 1,
    DepthLess = 1 << 2,         // strict test: only nearer passes (Greater under reversed-Z)
    PremultipliedAlpha = 1 << 3,
    /// <summary>Test against scene depth without writing particle/translucent depth.</summary>
    DepthReadOnly = 1 << 4,
}

public enum ShaderBindingType : byte
{
    UniformBuffer = 0,
    Texture2D = 1,
    Texture2DArray = 2,
    Sampler = 3,
    Texture2DUnfilterable = 4,  // For RGBA32F textures that use textureLoad, and integer ones (NOZ_TEXTURE2D_UINT)
    TextureDepth = 5,
    // A comparison sampler (less-equal, bilinear, outside the texture = 1) for the depth
    // texture declared before it: SampleCmp gives a filtered shadow test.
    SamplerComparison = 6,
}

public struct ShaderBinding
{
    public uint Binding;
    public ShaderBindingType Type;
    public string Name;
}

public class Shader : Asset
{
    // 4: the code is the driver's compiled container (D3D12: DXIL), not shader source.
    // 5: after the vertex hash, the Metal Shading Language source (the sibling .metal with its
    //    includes inlined) for the Metal driver. A version 4 asset has none and still loads on
    //    Direct3D 12.
    // 6: the binding table read by an importer that knows every NOZ_ declaration of noz.hlsli
    //    and refuses one it doesn't (Dxc.ParseBindings). Same layout as 5; a 5 still loads, but
    //    is exported again: one from an importer before NOZ_TEXTURE2D_UINT has no binding for its
    //    integer texture, and a draw with it reads whatever texture the binding last held.
    internal const byte Version = 6;

    public ShaderFlags Flags { get; private set; }
    public List<ShaderBinding> Bindings { get; private set; } = new();
    public uint VertexFormatHash { get; private set; }

    private Shader(string name) : base(AssetType.Shader, name)
    {
    }

    public Shader() : base(AssetType.Shader) { }

    protected override void Load(BinaryReader reader)
    {
        var codeLength = reader.ReadUInt32();
        var code = reader.ReadBytes((int)codeLength);
        var flags = (ShaderFlags)reader.ReadByte();
        var bindingCount = (int)reader.ReadByte();
        var bindings = new List<ShaderBinding>(bindingCount);
        for (uint i = 0; i < bindingCount; i++)
        {
            var binding = new ShaderBinding
            {
                Binding = reader.ReadByte(),
                Type = (ShaderBindingType)reader.ReadByte(),
                Name = reader.ReadString()
            };
            bindings.Add(binding);
        }
        var vertexFormatHash = reader.ReadUInt32();
        var msl = Array.Empty<byte>();
        var stream = reader.BaseStream;
        if (stream.CanSeek && stream.Position + 4 <= stream.Length)
            msl = reader.ReadBytes((int)reader.ReadUInt32());

        Flags = flags;
        Bindings = bindings;
        VertexFormatHash = vertexFormatHash;
        var driver = Graphics.Driver;
        Native = driver.CreateShader(Name, driver.ShaderCodeFormat == NoZ.Platform.ShaderCodeFormat.MetalSource ? msl : code, bindings, flags);
    }

    private static Asset? Load(Stream stream, string name)
    {
        var shader = new Shader(name);
        using var reader = new BinaryReader(stream);
        shader.Load(reader);
        return shader;
    }

    public override void Dispose()
    {
        if (Native != nuint.Zero)
        {
            Graphics.Driver.DestroyShader(Native);
            Native = nuint.Zero;
        }

        base.Dispose();
    }

    internal static void RegisterDef()
    {
        RegisterDef(new AssetDef(AssetType.Shader, "Shader", typeof(Shader), Load, Version));
    }
}
