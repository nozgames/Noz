//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Asset files cut off, or with numbers that can't be, are refused with a line in the log: no
//  exception out of a load, and no asset that is half one.
//

using Xunit;

namespace NoZ.Engine.Tests;

[Collection("Alone")]
public class DamagedAssetTests : IDisposable
{
    private readonly Action<LogLevel, string>? _oldListener = Log.Listener;
    private readonly List<string> _said = [];

    public DamagedAssetTests()
    {
        Bin.RegisterDef();
        Log.Listener = (level, text) => { if (level == LogLevel.Error) _said.Add(text); };
    }

    public void Dispose() => Log.Listener = _oldListener;

    private static byte[] File(ushort version, int size, int bytes)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.WriteAssetHeader(AssetType.Bin, version);
        writer.Write(size);
        writer.Write(new byte[bytes]);
        writer.Flush();
        return stream.ToArray();
    }

    private static Asset? Load(byte[] file) => Asset.LoadFromStream(AssetType.Bin, new MemoryStream(file), "damaged", useRegistry: false);

    [Fact]
    public void AWholeOneLoads()
    {
        Assert.Equal(5, Assert.IsType<Bin>(Load(File(Bin.Version, 5, 5))).Data.Length);
        Assert.Empty(_said);
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(-1, 4)]
    [InlineData(int.MaxValue, 4)]
    public void ALengthTheFileDoesNotHoldIsRefused(int size, int bytes)
    {
        Assert.Null(Load(File(Bin.Version, size, bytes)));
        Assert.Contains("bin", Assert.Single(_said), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AHeaderCutOffOrOfANewerVersionIsRefused()
    {
        var whole = File(Bin.Version, 5, 5);
        for (var length = 0; length < 16; length++) Assert.Null(Load(whole[..length]));
        Assert.Null(Load(File(Bin.Version + 1, 5, 5)));
        Assert.Equal(17, _said.Count);
    }
}
