//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using Xunit;

namespace NoZ.Network.Tests;

public class MessageTests
{
    [Fact]
    public void Bits_RoundTrip_RandomWidths()
    {
        var buffer = new byte[8192];
        var random = new NetRandom(1234);
        var widths = new int[2000];
        var values = new uint[2000];

        var writer = new MessageWriter(buffer);
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] = 1 + (int)(random.NextUInt() % 32);
            values[i] = random.NextUInt() & MaskOf(widths[i]);
            writer.WriteBits(values[i], widths[i]);
        }
        Assert.False(writer.Overflowed);

        var reader = new MessageReader(buffer.AsSpan(0, writer.Length));
        for (var i = 0; i < widths.Length; i++)
            Assert.Equal(values[i], reader.ReadBits(widths[i]));
        Assert.False(reader.Overflowed);
    }

    [Fact]
    public void Primitives_RoundTrip()
    {
        var buffer = new byte[256];
        var w = new MessageWriter(buffer);
        w.WriteBool(true);
        w.WriteSignedBits(-5, 7);
        w.WriteByte(200);
        w.WriteSByte(-100);
        w.WriteShort(-12345);
        w.WriteUShort(54321);
        w.WriteInt(int.MinValue);
        w.WriteUInt(uint.MaxValue);
        w.WriteLong(-1234567890123L);
        w.WriteFloat(3.14159f);
        w.WriteFloat(float.NaN);

        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        Assert.True(r.ReadBool());
        Assert.Equal(-5, r.ReadSignedBits(7));
        Assert.Equal(200, r.ReadByte());
        Assert.Equal(-100, r.ReadSByte());
        Assert.Equal(-12345, r.ReadShort());
        Assert.Equal(54321, r.ReadUShort());
        Assert.Equal(int.MinValue, r.ReadInt());
        Assert.Equal(uint.MaxValue, r.ReadUInt());
        Assert.Equal(-1234567890123L, r.ReadLong());
        Assert.Equal(3.14159f, r.ReadFloat());
        Assert.True(float.IsNaN(r.ReadFloat()));
        Assert.False(r.Overflowed);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    [InlineData(-4096f)]
    [InlineData(4095f)]
    [InlineData(4096f)]
    [InlineData(-4097f)]
    [InlineData(0.5f)]
    [InlineData(-123.456f)]
    [InlineData(1e20f)]
    public void CompressedFloat_IsExact(float value)
    {
        var buffer = new byte[16];
        var w = new MessageWriter(buffer);
        w.WriteCompressedFloat(value);
        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        Assert.Equal(value, r.ReadCompressedFloat());
    }

    [Fact]
    public void CompressedFloat_SmallIntegersUse14Bits()
    {
        var buffer = new byte[16];
        var w = new MessageWriter(buffer);
        w.WriteCompressedFloat(100f);
        Assert.Equal(14, w.BitPosition);
    }

    [Fact]
    public void Angle_QuantizesTo16Bits()
    {
        var buffer = new byte[16];
        var w = new MessageWriter(buffer);
        w.WriteAngle16(90f);
        w.WriteAngle16(-90f);
        w.WriteAngle16(359.99f);
        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        Assert.Equal(90f, r.ReadAngle16(), 0.01f);
        Assert.Equal(270f, r.ReadAngle16(), 0.01f);
        var last = r.ReadAngle16();
        Assert.True(last > 359.9f || last < 0.01f);
    }

    [Fact]
    public void Blobs_And_Strings_RoundTrip_Unaligned()
    {
        var buffer = new byte[512];
        var w = new MessageWriter(buffer);
        w.WriteBits(5, 3);
        w.WriteBlob([1, 2, 3, 4, 5]);
        w.WriteBits(1, 1);
        w.WriteString("héllo wörld");
        w.WriteBits(3, 2);

        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        Assert.Equal(5u, r.ReadBits(3));
        var blob = new byte[16];
        Assert.Equal(5, r.ReadBlob(blob));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, blob[..5]);
        Assert.Equal(1u, r.ReadBits(1));
        var chars = new char[32];
        var n = r.ReadString(chars);
        Assert.Equal("héllo wörld", new string(chars, 0, n));
        Assert.Equal(3u, r.ReadBits(2));
        Assert.False(r.Overflowed);
    }

    [Fact]
    public void BlobSpan_ReadsWithoutCopy()
    {
        var buffer = new byte[64];
        var w = new MessageWriter(buffer);
        w.WriteBits(1, 5);
        w.WriteBlob([9, 8, 7]);
        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        r.ReadBits(5);
        Assert.Equal(new byte[] { 9, 8, 7 }, r.ReadBlobSpan().ToArray());
    }

    [Fact]
    public void Writer_Overflow_SetsFlag()
    {
        var buffer = new byte[2];
        var w = new MessageWriter(buffer);
        w.WriteBits(0xFFFF, 16);
        Assert.False(w.Overflowed);
        w.WriteBits(1, 1);
        Assert.True(w.Overflowed);
    }

    [Fact]
    public void Reader_Overflow_ReturnsZero()
    {
        var r = new MessageReader(new byte[] { 0xFF });
        Assert.Equal(0xFFu, r.ReadBits(8));
        Assert.Equal(0u, r.ReadBits(4));
        Assert.True(r.Overflowed);
    }

    [Fact]
    public void DeltaBits_WritesOneBitWhenSame()
    {
        var buffer = new byte[16];
        var w = new MessageWriter(buffer);
        w.WriteDeltaBits(42, 42, 16);
        Assert.Equal(1, w.BitPosition);
        w.WriteDeltaBits(42, 43, 16);
        Assert.Equal(18, w.BitPosition);
        var r = new MessageReader(buffer.AsSpan(0, w.Length));
        Assert.Equal(42u, r.ReadDeltaBits(42, 16));
        Assert.Equal(43u, r.ReadDeltaBits(42, 16));
    }

    private static uint MaskOf(int bits) => bits >= 32 ? uint.MaxValue : (1u << bits) - 1;
}
