//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Editor.Graphics3D;

/// <summary>Shared runtime texture export for palette authoring and host image importers.</summary>
public static class TextureAssetWriter
{
    /// <summary>Writes a clamped RGBA8 texture using the registered runtime Texture format.</summary>
    public static void WriteRgba8(BinaryWriter writer, int width, int height, TextureFilter filter, ReadOnlySpan<byte> pixels)
    {
        var def = Asset.GetDef(AssetType.Texture) ??
                  throw new InvalidOperationException("The runtime Texture asset type must be registered before export.");
        writer.WriteAssetHeader(AssetType.Texture, def.Version);
        writer.Write((byte)TextureFormat.RGBA8);
        writer.Write((byte)filter);
        writer.Write((byte)TextureClamp.Clamp);
        writer.Write((uint)width);
        writer.Write((uint)height);
        writer.Write(pixels);
    }

    // Decodes an encoded image (PNG, JPEG, ...), downscales it so neither side exceeds maxSize
    // (0 = no limit) and writes it as an RGBA8 texture asset at outputPath. Returns the size written.
    public static Vector2Int WriteImage(string outputPath, ReadOnlySpan<byte> encoded, int maxSize, TextureFilter filter)
    {
        using var image = Image.Load<Rgba32>(encoded);
        var largest = Math.Max(image.Width, image.Height);
        if (maxSize > 0 && largest > maxSize)
        {
            var scale = maxSize / (float)largest;
            var width = Math.Max(1, (int)MathF.Round(image.Width * scale));
            var height = Math.Max(1, (int)MathF.Round(image.Height * scale));
            image.Mutate(x => x.Resize(width, height, KnownResamplers.Lanczos3));
        }

        var pixels = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(pixels);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(outputPath)!);
        using var writer = new BinaryWriter(File.Create(outputPath));
        WriteRgba8(writer, image.Width, image.Height, filter, pixels);
        return new Vector2Int(image.Width, image.Height);
    }
}
