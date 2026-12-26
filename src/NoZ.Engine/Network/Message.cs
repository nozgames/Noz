//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace NoZ;

// Bit-packed writer over a caller-owned buffer (no entropy coding).
// Bits are written LSB first. Writing past the end sets Overflowed instead of throwing.
public ref struct MessageWriter
{
    private readonly Span<byte> _data;
    private int _bit;

    public bool Overflowed;

    public MessageWriter(Span<byte> buffer)
    {
        _data = buffer;
        _bit = 0;
        Overflowed = false;
    }

    public readonly int BitPosition => _bit;
    public readonly int Length => (_bit + 7) >> 3;
    public readonly int Capacity => _data.Length;
    public readonly int RemainingBits => _data.Length * 8 - _bit;
    public readonly ReadOnlySpan<byte> Data => _data[..Length];
    public readonly Span<byte> Buffer => _data;

    public void Reset()
    {
        _bit = 0;
        Overflowed = false;
    }

    public void WriteBits(uint value, int bits)
    {
        if ((uint)(bits - 1) > 31) throw new ArgumentOutOfRangeException(nameof(bits));
        if (_bit + bits > _data.Length * 8)
        {
            Overflowed = true;
            return;
        }

        while (bits > 0)
        {
            var index = _bit >> 3;
            var offset = _bit & 7;
            var n = Math.Min(8 - offset, bits);
            if (offset == 0) _data[index] = 0;
            _data[index] |= (byte)((value & ((1u << n) - 1)) << offset);
            value >>= n;
            bits -= n;
            _bit += n;
        }
    }

    public void WriteSignedBits(int value, int bits) => WriteBits((uint)value & Mask(bits), bits);

    public void WriteBool(bool value) => WriteBits(value ? 1u : 0u, 1);
    public void WriteByte(byte value) => WriteBits(value, 8);
    public void WriteSByte(sbyte value) => WriteSignedBits(value, 8);
    public void WriteUShort(ushort value) => WriteBits(value, 16);
    public void WriteShort(short value) => WriteSignedBits(value, 16);
    public void WriteInt(int value) => WriteBits((uint)value, 32);
    public void WriteUInt(uint value) => WriteBits(value, 32);
    public void WriteFloat(float value) => WriteBits(BitConverter.SingleToUInt32Bits(value), 32);

    public void WriteLong(long value)
    {
        WriteBits((uint)value, 32);
        WriteBits((uint)(value >> 32), 32);
    }

    // Degrees -> 16 bits (a full turn is 65536).
    public void WriteAngle16(float degrees) => WriteBits(NetMath.AngleToShort(degrees), 16);

    // Floats are often whole numbers: integral values in [-4096, 4095] take 1 + 13 bits, others 1 + 32.
    public void WriteCompressedFloat(float value)
    {
        var truncated = (int)value;
        if (truncated == value && truncated + NetMath.FloatIntBias >= 0 && truncated + NetMath.FloatIntBias < (1 << NetMath.FloatIntBits))
        {
            WriteBits(0, 1);
            WriteBits((uint)(truncated + NetMath.FloatIntBias), NetMath.FloatIntBits);
        }
        else
        {
            WriteBits(1, 1);
            WriteFloat(value);
        }
    }

    // Writes 0 if value equals previous, else 1 + bits.
    public void WriteDeltaBits(uint previous, uint value, int bits)
    {
        var mask = Mask(bits);
        if ((previous & mask) == (value & mask))
        {
            WriteBits(0, 1);
            return;
        }
        WriteBits(1, 1);
        WriteBits(value & mask, bits);
    }

    public void AlignToByte()
    {
        var pad = (8 - (_bit & 7)) & 7;
        if (pad > 0) WriteBits(0, pad);
    }

    public void WriteBytes(scoped ReadOnlySpan<byte> bytes)
    {
        if ((_bit & 7) == 0)
        {
            var index = _bit >> 3;
            if (index + bytes.Length > _data.Length)
            {
                Overflowed = true;
                return;
            }
            bytes.CopyTo(_data[index..]);
            _bit += bytes.Length * 8;
            return;
        }

        for (var i = 0; i < bytes.Length; i++)
            WriteBits(bytes[i], 8);
    }

    // Length-prefixed (16 bits), then byte-aligned bytes so the reader can slice without copying.
    public void WriteBlob(scoped ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > ushort.MaxValue)
        {
            Overflowed = true;
            return;
        }
        WriteUShort((ushort)bytes.Length);
        AlignToByte();
        WriteBytes(bytes);
    }

    // UTF-8, length-prefixed (16 bits). No allocation for strings up to 512 chars.
    public void WriteString(scoped ReadOnlySpan<char> text)
    {
        var max = Encoding.UTF8.GetMaxByteCount(text.Length);
        if (max <= 1536)
        {
            Span<byte> tmp = stackalloc byte[max];
            var n = Encoding.UTF8.GetBytes(text, tmp);
            WriteBlob(tmp[..n]);
        }
        else
        {
            var tmp = Encoding.UTF8.GetBytes(text.ToString());
            WriteBlob(tmp);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint Mask(int bits) => bits >= 32 ? 0xFFFFFFFFu : (1u << bits) - 1;
}

// Bit-packed reader. Reading past the end sets Overflowed and returns zeros.
public ref struct MessageReader
{
    private readonly ReadOnlySpan<byte> _data;
    private readonly int _bitLength;
    private int _bit;

    public bool Overflowed;

    public MessageReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _bitLength = data.Length * 8;
        _bit = 0;
        Overflowed = false;
    }

    public readonly int BitPosition => _bit;
    public readonly int BytePosition => (_bit + 7) >> 3;
    public readonly int RemainingBits => _bitLength - _bit;
    public readonly int RemainingBytes => _data.Length - BytePosition;
    public readonly ReadOnlySpan<byte> Data => _data;

    public uint ReadBits(int bits)
    {
        if ((uint)(bits - 1) > 31) throw new ArgumentOutOfRangeException(nameof(bits));
        if (_bit + bits > _bitLength)
        {
            Overflowed = true;
            _bit = _bitLength;
            return 0;
        }

        uint value = 0;
        var shift = 0;
        while (bits > 0)
        {
            var index = _bit >> 3;
            var offset = _bit & 7;
            var n = Math.Min(8 - offset, bits);
            var chunk = (uint)(_data[index] >> offset) & ((1u << n) - 1);
            value |= chunk << shift;
            shift += n;
            bits -= n;
            _bit += n;
        }
        return value;
    }

    public int ReadSignedBits(int bits)
    {
        var value = ReadBits(bits);
        if (bits >= 32) return (int)value;
        var sign = 1u << (bits - 1);
        return (int)((value ^ sign) - sign);
    }

    public bool ReadBool() => ReadBits(1) != 0;
    public byte ReadByte() => (byte)ReadBits(8);
    public sbyte ReadSByte() => (sbyte)ReadSignedBits(8);
    public ushort ReadUShort() => (ushort)ReadBits(16);
    public short ReadShort() => (short)ReadSignedBits(16);
    public int ReadInt() => (int)ReadBits(32);
    public uint ReadUInt() => ReadBits(32);
    public float ReadFloat() => BitConverter.UInt32BitsToSingle(ReadBits(32));

    public long ReadLong()
    {
        var lo = ReadBits(32);
        var hi = ReadBits(32);
        return (long)(((ulong)hi << 32) | lo);
    }

    public float ReadAngle16() => NetMath.ShortToAngle((ushort)ReadBits(16));

    public float ReadCompressedFloat()
    {
        if (ReadBits(1) == 0)
            return (int)ReadBits(NetMath.FloatIntBits) - NetMath.FloatIntBias;
        return ReadFloat();
    }

    public uint ReadDeltaBits(uint previous, int bits) =>
        ReadBits(1) != 0 ? ReadBits(bits) : previous & MessageWriter.Mask(bits);

    public void AlignToByte()
    {
        var pad = (8 - (_bit & 7)) & 7;
        if (pad > 0) ReadBits(pad);
    }

    public void ReadBytes(scoped Span<byte> destination)
    {
        if ((_bit & 7) == 0)
        {
            var index = _bit >> 3;
            if (index + destination.Length > _data.Length)
            {
                Overflowed = true;
                _bit = _bitLength;
                destination.Clear();
                return;
            }
            _data.Slice(index, destination.Length).CopyTo(destination);
            _bit += destination.Length * 8;
            return;
        }

        for (var i = 0; i < destination.Length; i++)
            destination[i] = (byte)ReadBits(8);
    }

    // Reads a 16-bit length-prefixed blob into destination; returns the length or -1 if it didn't fit.
    public int ReadBlob(scoped Span<byte> destination)
    {
        var length = ReadUShort();
        AlignToByte();
        if (Overflowed) return -1;
        if (length > destination.Length || length * 8 > RemainingBits)
        {
            Overflowed = true;
            _bit = _bitLength;
            return -1;
        }
        ReadBytes(destination[..length]);
        return Overflowed ? -1 : length;
    }

    // Byte-aligned blobs can be read without copying.
    public ReadOnlySpan<byte> ReadBlobSpan()
    {
        var length = ReadUShort();
        AlignToByte();
        if (Overflowed || length * 8 > RemainingBits)
        {
            Overflowed = true;
            _bit = _bitLength;
            return default;
        }
        var span = _data.Slice(_bit >> 3, length);
        _bit += length * 8;
        return span;
    }

    // Reads a string written by WriteString into chars; returns char count or -1.
    public int ReadString(scoped Span<char> destination)
    {
        Span<byte> tmp = stackalloc byte[1536];
        var length = ReadBlob(tmp);
        if (length < 0) return -1;
        if (Encoding.UTF8.GetCharCount(tmp[..length]) > destination.Length)
            return -1;
        return Encoding.UTF8.GetChars(tmp[..length], destination);
    }

    public void SkipBytes(int count)
    {
        if ((uint)count > (uint)((_bitLength - _bit) >> 3))
        {
            Overflowed = true;
            _bit = _bitLength;
            return;
        }
        _bit += count * 8;
    }
}

public static class NetMath
{
    public const int FloatIntBits = 13;
    public const int FloatIntBias = 1 << (FloatIntBits - 1);

    public static ushort AngleToShort(float degrees) => (ushort)((int)MathF.Round(degrees * 65536.0f / 360.0f) & 0xFFFF);
    public static float ShortToAngle(ushort value) => value * (360.0f / 65536.0f);

    // Sequence comparison that survives 32-bit wrap.
    public static bool SequenceGreater(uint a, uint b) => (int)(a - b) > 0;

    // A unit direction in 16 bits: octahedral mapping, 8 bits
    // per axis on 255 levels so 0 and +-1 are exact. Axis-aligned directions round-trip exactly,
    // others within about a degree. Read back with only the low 16 bits (ShortToDir masks).
    public static ushort DirToShort(System.Numerics.Vector3 d)
    {
        var sum = MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z);
        if (sum < 1e-6f)
            return (ushort)(DirLevel(0f) | (DirLevel(0f) << 8));
        var x = d.X / sum;
        var y = d.Y / sum;
        if (d.Z < 0f)
        {
            var fx = (1f - MathF.Abs(y)) * (x >= 0f ? 1f : -1f);
            var fy = (1f - MathF.Abs(x)) * (y >= 0f ? 1f : -1f);
            x = fx;
            y = fy;
        }
        return (ushort)(DirLevel(x) | (DirLevel(y) << 8));
    }

    public static System.Numerics.Vector3 ShortToDir(int packed)
    {
        var x = Math.Min(packed & 0xFF, 254) / 127f - 1f;
        var y = Math.Min((packed >> 8) & 0xFF, 254) / 127f - 1f;
        var z = 1f - MathF.Abs(x) - MathF.Abs(y);
        if (z < 0f)
        {
            var fx = (1f - MathF.Abs(y)) * (x >= 0f ? 1f : -1f);
            var fy = (1f - MathF.Abs(x)) * (y >= 0f ? 1f : -1f);
            x = fx;
            y = fy;
        }
        return System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(x, y, z));
    }

    private static ushort DirLevel(float v) => (ushort)Math.Clamp((int)MathF.Round((v + 1f) * 127f), 0, 254);

    public static void WriteUInt32(Span<byte> dst, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(dst, value);
    public static uint ReadUInt32(ReadOnlySpan<byte> src) => BinaryPrimitives.ReadUInt32LittleEndian(src);
}
