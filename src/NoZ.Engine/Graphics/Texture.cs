//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;

namespace NoZ;

public interface ITexture : IImage
{
    public nuint Handle { get; }
    public TextureFilter Filter { get; }
}

public class Texture : Asset, ITexture
{
    internal const ushort Version = 1;
    internal const int MaxSize = 65536;      // no driver takes as much

    public int Width { get; private set; }
    public int Height { get; private set; }
    public TextureFormat Format { get; private set; }
    public TextureFilter Filter { get; private set; }
    public TextureClamp Clamp { get; private set; }
    public NativeArray<byte> Data { get; private set; }
    public bool IsArray { get; private set; }
    // What the exporter put after the pixels (WriteExtra), whoever reads it knows what it is: a
    // palette's materials (graphics3d Materials3D). Empty for most textures.
    public byte[] Extra { get; private set; } = [];
    private const uint ExtraTag = 0x41525458;     // "XTRA"

    float IImage.ImageWidth => Width;
    float IImage.ImageHeight => Height;
    nuint ITexture.Handle => this.Native;

    private Texture(string name, bool isArray) : base(AssetType.Texture, name)
    {
        IsArray = isArray;
    }

    protected Texture(nuint handle, int width, int height, TextureFormat format) : base(AssetType.Texture)
    {
        Width = width;
        Height = height;
        Format = format;
        Native = handle;
    }

    public Texture() : base(AssetType.Texture) { }

    public static Texture Create(
        int width,
        int height,
        ReadOnlySpan<byte> data,
        TextureFormat format = TextureFormat.RGBA8,
        TextureFilter filter = TextureFilter.Linear,
        string name = "")
    {
        var nativeData = new NativeArray<byte>(data.Length, data.Length);
        data.CopyTo(nativeData.AsSpan());

        var texture = new Texture(name, false)
        {
            Width = width,
            Height = height,
            Format = format,
            Filter = filter,
            Clamp = TextureClamp.Clamp,
            Data = nativeData
        };
        texture.Upload();
        texture.Register();
        return texture;
    }

    public static Texture Create(
        int width,
        int height,
        TextureFormat format = TextureFormat.RGBA8,
        TextureFilter filter = TextureFilter.Linear,
        string name = "")
    {
        var bpp = GetBytesPerPixel(format);
        var size = width * height * bpp;
        var nativeData = new NativeArray<byte>(size, size);

        var texture = new Texture(name, false)
        {
            Width = width,
            Height = height,
            Format = format,
            Filter = filter,
            Clamp = TextureClamp.Clamp,
            Data = nativeData
        };
        texture.Upload();
        texture.Register();
        return texture;
    }

    protected override void Load(BinaryReader reader)
    {
        ReadData(reader);
        Upload();
    }

    // Read whole before anything of the texture there is goes: half a file throws, and the next try
    // finds it as it was.
    public override void Reload() => Reload(dispose: false);

    // Reads a whole Texture file (asset header included) without the asset registry and without
    // uploading it, e.g. for a tool or a test. Throws on a malformed file.
    public static Texture Read(Stream stream, string name)
    {
        if (!ValidateAssetHeader(stream, AssetType.Texture))
            throw new InvalidDataException($"{name} is not a Texture asset.");
        var texture = new Texture(name, false);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        texture.ReadData(reader);
        return texture;
    }

    // An optional chunk after the pixels (Extra): a file without it is as it always was.
    public static void WriteExtra(BinaryWriter writer, ReadOnlySpan<byte> extra)
    {
        if (extra.Length == 0) return;
        writer.Write(ExtraTag);
        writer.Write(extra.Length);
        writer.Write(extra);
    }

    private void ReadData(BinaryReader reader)
    {
        var format = (TextureFormat)reader.ReadByte();
        var filter = (TextureFilter)reader.ReadByte();
        var clamp = (TextureClamp)reader.ReadByte();
        long width = reader.ReadUInt32(), height = reader.ReadUInt32();
        if (width > MaxSize || height > MaxSize) throw new InvalidDataException($"Damaged asset: a texture of {width} x {height}.");
        var bytes = reader.ReadExactly(width * height * GetBytesPerPixel(format));
        var stream = reader.BaseStream;
        var extra = stream.CanSeek && stream.Length - stream.Position >= 8 && reader.ReadUInt32() == ExtraTag
            ? reader.ReadExactly(reader.ReadInt32()) : [];

        (Format, Filter, Clamp, Width, Height, Extra) = (format, filter, clamp, (int)width, (int)height, extra);
        Data.Dispose();
        Data = new NativeArray<byte>(bytes.Length, bytes.Length);
        bytes.AsSpan().CopyTo(Data.AsSpan());
    }

    private static Texture? Load(Stream stream, string name)
    {
        var texture = new Texture(name, false);
        using var reader = new BinaryReader(stream);
        texture.Load(reader);
        return texture;
    }

    public void Upload()
    {
        if (Native != nuint.Zero)
            Graphics.Driver.DestroyTexture(Native);
        Native = Graphics.Driver.CreateTexture(Width, Height, Data, Format, Filter, name: Name);
    }

    public static Texture? CreateArray(string name, int width, int height, byte[][] layerData,
        TextureFormat format = TextureFormat.RGBA8, TextureFilter filter = TextureFilter.Linear)
    {
        if (layerData.Length == 0)
            return null;

        var handle = Graphics.Driver.CreateTextureArray(width, height, layerData, format, filter, name);

        var texture = new Texture(name, true)
        {
            Width = width,
            Height = height,
            Format = format,
            Filter = filter,
            Clamp = TextureClamp.Clamp,
            Native = handle
        };

        texture.Register();
        return texture;
    }

    public void Update(ReadOnlySpan<byte> data)
    {
        if (Native == nuint.Zero)
            return;
        Graphics.Driver.UpdateTexture(Native, new Vector2Int(Width, Height), data);
    }

    public void Update(ReadOnlySpan<byte> data, in RectInt region, int srcWidth = -1)
    {
        if (Native == nuint.Zero)
            return;
        Graphics.Driver.UpdateTextureRegion(Native, region, data, srcWidth);
    }

    public void Update(in RectInt region)
    {
        if (Native == nuint.Zero)
            return;
        Graphics.Driver.UpdateTextureRegion(Native, region, Data, Width);
    }

    public void UpdateLayer(int layer, ReadOnlySpan<byte> data)
    {
        if (Native == nuint.Zero)
            return;
        Graphics.Driver.UpdateTextureLayer(Native, layer, data);
    }

    internal static void RegisterDef()
    {
        RegisterDef(new AssetDef(AssetType.Texture, "Texture", typeof(Texture), Load, Version));
    }

    public unsafe Color32 GetPixel(int x, int y)
    {
        if (!Data.IsCreated || (uint)x >= (uint)Width || (uint)y >= (uint)Height)
            return default;

        var bpp = GetBytesPerPixel(Format);
        var ptr = Data.Ptr + (y * Width + x) * bpp;
        return bpp switch
        {
            4 => Unsafe.ReadUnaligned<Color32>(ptr),
            3 => new Color32(ptr[0], ptr[1], ptr[2], 255),
            2 => new Color32(ptr[0], ptr[1], 0, 255),
            1 => new Color32(ptr[0], ptr[0], ptr[0], 255),
            _ => default
        };
    }

    public override void Dispose()
    {
        GC.SuppressFinalize(this);
        Unregister();

        Data.Dispose();

        if (Native != nuint.Zero)
        {
            Graphics.Driver.DestroyTexture(Native);
            Native = nuint.Zero;
        }

        base.Dispose();
    }

    private static int GetBytesPerPixel(TextureFormat format) => format switch
    {
        TextureFormat.RGBA32F => 16,
        TextureFormat.RGBA16F => 8,
        TextureFormat.RG32F => 8,
        TextureFormat.RGBA8 => 4,
        TextureFormat.RGB8 => 3,
        TextureFormat.RG8 => 2,
        TextureFormat.R8 => 1,
        _ => 4
    };
}
