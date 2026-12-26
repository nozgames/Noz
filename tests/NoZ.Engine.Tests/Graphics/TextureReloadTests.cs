//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Texture files that are not whole are refused (Texture.Read, which a load and a hot reload read by).
//

using Xunit;

namespace NoZ.Engine.Tests;

public class TextureReloadTests
{
    private static byte[] File(int width, int height, int bytes)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.WriteAssetHeader(AssetType.Texture, Texture.Version);
        writer.Write((byte)TextureFormat.RGBA8);
        writer.Write((byte)TextureFilter.Linear);
        writer.Write((byte)TextureClamp.Clamp);
        writer.Write(width);
        writer.Write(height);
        writer.Write(new byte[bytes]);
        writer.Flush();
        return stream.ToArray();
    }

    private static Texture Read(byte[] file)
    {
        if (Asset.GetDef(AssetType.Texture) == null) Texture.RegisterDef();
        return Texture.Read(new MemoryStream(file), "t");
    }

    [Fact]
    public void AWholeOneIsRead() => Assert.Equal((4, 2, 32), (Read(File(4, 2, 32)).Width, Read(File(4, 2, 32)).Height, Read(File(4, 2, 32)).Data.Length));

    [Theory]
    [InlineData(4, 2, 31)]
    [InlineData(65536, 65536, 32)]
    [InlineData(-1, -1, 32)]
    public void HalfAFileIsRefused(int width, int height, int bytes) =>
        Assert.Throws<InvalidDataException>(() => Read(File(width, height, bytes)));

    // While one that is loaded is read again, it keeps what it has until the new file is read whole.
    [Fact]
    public void AFailedReadLeavesTheTextureAsItWas()
    {
        var texture = Read(File(4, 2, 32));
        var load = typeof(Texture).GetMethod("ReadData", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        using var reader = new BinaryReader(new MemoryStream(File(8, 8, 100)));
        reader.BaseStream.Position = 12;
        Assert.IsType<InvalidDataException>(Assert.Throws<System.Reflection.TargetInvocationException>(() => load.Invoke(texture, [reader])).InnerException);
        Assert.Equal((4, 2, 32), (texture.Width, texture.Height, texture.Data.Length));
    }
}
