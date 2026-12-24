//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Decoder for glTF EXT_meshopt_compression buffer views (the meshoptimizer codecs), written
//  from the extension's specification and checked against the MIT reference decoder
//  (zeux/meshoptimizer src/vertexcodec.cpp, src/indexcodec.cpp, src/vertexfilter.cpp).
//
//      ATTRIBUTES  vertex codec, version 0 (0xa0)
//      TRIANGLES   index buffer codec, versions 0 and 1 (0xe0, 0xe1)
//      INDICES     index sequence codec, versions 0 and 1 (0xd0, 0xd1)
//      filters     NONE, OCTAHEDRAL, QUATERNION, EXPONENTIAL (applied after ATTRIBUTES decoding)
//
//  Version 1 of the vertex codec (0xa1) belongs to KHR_meshopt_compression and is rejected.
//  Malformed input throws InvalidDataException; tool code, so it may allocate.
//

using System.Buffers.Binary;

namespace MeshConvert;

public enum MeshoptMode
{
    Attributes,
    Triangles,
    Indices,
}

public enum MeshoptFilter
{
    None,
    Octahedral,
    Quaternion,
    Exponential,
}

public static class MeshoptDecoder
{
    private const byte VertexHeader = 0xa0;
    private const byte IndexHeader = 0xe0;
    private const byte SequenceHeader = 0xd0;

    private const int VertexBlockSizeBytes = 8192;
    private const int VertexBlockMaxSize = 256;
    private const int ByteGroupSize = 16;
    private const int ByteGroupDecodeLimit = 24;
    private const int TailMinSize = 32;

    public static MeshoptMode ParseMode(string? mode) => mode switch
    {
        "ATTRIBUTES" => MeshoptMode.Attributes,
        "TRIANGLES" => MeshoptMode.Triangles,
        "INDICES" => MeshoptMode.Indices,
        _ => throw new InvalidDataException($"EXT_meshopt_compression mode '{mode}' is not valid."),
    };

    public static MeshoptFilter ParseFilter(string? filter) => filter switch
    {
        null or "NONE" => MeshoptFilter.None,
        "OCTAHEDRAL" => MeshoptFilter.Octahedral,
        "QUATERNION" => MeshoptFilter.Quaternion,
        "EXPONENTIAL" => MeshoptFilter.Exponential,
        _ => throw new InvalidDataException($"EXT_meshopt_compression filter '{filter}' is not valid."),
    };

    // One glTF buffer view: decodes count elements of byteStride bytes into destination
    // (at least count * byteStride bytes), then applies the filter.
    public static void Decode(
        Span<byte> destination,
        int count,
        int byteStride,
        ReadOnlySpan<byte> source,
        MeshoptMode mode,
        MeshoptFilter filter)
    {
        if (count < 0)
            throw new InvalidDataException("EXT_meshopt_compression count cannot be negative.");
        if (destination.Length < (long)count * byteStride)
            throw new ArgumentException("Destination is smaller than count * byteStride.", nameof(destination));
        if (mode != MeshoptMode.Attributes && filter != MeshoptFilter.None)
            throw new InvalidDataException($"EXT_meshopt_compression filter {filter} requires ATTRIBUTES mode.");

        switch (mode)
        {
            case MeshoptMode.Attributes:
                DecodeVertexBuffer(destination, count, byteStride, source);
                ApplyFilter(destination[..(count * byteStride)], count, byteStride, filter);
                break;
            case MeshoptMode.Triangles:
                RequireIndexStride(byteStride);
                DecodeIndexBuffer(destination, count, byteStride, source);
                break;
            case MeshoptMode.Indices:
                RequireIndexStride(byteStride);
                DecodeIndexSequence(destination, count, byteStride, source);
                break;
        }
    }

    public static void ApplyFilter(Span<byte> data, int count, int byteStride, MeshoptFilter filter)
    {
        switch (filter)
        {
            case MeshoptFilter.None:
                break;
            case MeshoptFilter.Octahedral:
                if (byteStride == 4) DecodeFilterOct8(data, count);
                else if (byteStride == 8) DecodeFilterOct16(data, count);
                else throw new InvalidDataException("OCTAHEDRAL filter requires byteStride 4 or 8.");
                break;
            case MeshoptFilter.Quaternion:
                if (byteStride != 8)
                    throw new InvalidDataException("QUATERNION filter requires byteStride 8.");
                DecodeFilterQuat(data, count);
                break;
            case MeshoptFilter.Exponential:
                if (byteStride % 4 != 0)
                    throw new InvalidDataException("EXPONENTIAL filter requires a byteStride divisible by 4.");
                DecodeFilterExp(data, count * byteStride / 4);
                break;
        }
    }

    private static void RequireIndexStride(int byteStride)
    {
        if (byteStride is not (2 or 4))
            throw new InvalidDataException("EXT_meshopt_compression index data requires byteStride 2 or 4.");
    }

    // ---------------------------------------------------------------------------------------
    // Vertex codec (mode ATTRIBUTES)
    //
    //   header byte 0xa0
    //   blocks of up to 256 vertices; per block, per byte k of the vertex: one byte stream of
    //   zigzag deltas against byte k of the previous vertex, in groups of 16 bytes, each group
    //   0 / 2 / 4 / 8 bits per value (2-bit header per group, 2- and 4-bit groups escape to
    //   extra bytes with an all-ones sentinel)
    //   tail: zero padding up to 32 bytes, then the first vertex verbatim (the delta baseline)
    // ---------------------------------------------------------------------------------------

    public static void DecodeVertexBuffer(Span<byte> destination, int vertexCount, int vertexSize, ReadOnlySpan<byte> source)
    {
        if (vertexSize <= 0 || vertexSize > 256 || vertexSize % 4 != 0)
            throw new InvalidDataException($"Meshopt vertex size {vertexSize} must be a multiple of 4 up to 256.");
        if (destination.Length < (long)vertexCount * vertexSize)
            throw new ArgumentException("Destination is too small.", nameof(destination));
        if (source.Length < 1 + vertexSize)
            throw Truncated("vertex");

        var header = source[0];
        if ((header & 0xf0) != VertexHeader)
            throw new InvalidDataException($"Meshopt vertex stream has an invalid header 0x{header:x2}.");
        var version = header & 0x0f;
        if (version != 0)
            throw new NotSupportedException(
                $"Meshopt vertex codec version {version} is not supported (EXT_meshopt_compression uses version 0).");

        var tailSize = vertexSize;
        var tailSizePadded = Math.Max(tailSize, TailMinSize);
        if (source.Length - 1 < tailSizePadded)
            throw Truncated("vertex");

        Span<byte> last = stackalloc byte[256];
        source.Slice(source.Length - tailSize, tailSize).CopyTo(last);
        Span<byte> buffer = stackalloc byte[VertexBlockMaxSize];

        var blockSize = Math.Min((VertexBlockSizeBytes / vertexSize) & ~(ByteGroupSize - 1), VertexBlockMaxSize);
        var position = 1;
        for (var vertexOffset = 0; vertexOffset < vertexCount; vertexOffset += blockSize)
        {
            var blockCount = Math.Min(blockSize, vertexCount - vertexOffset);
            var alignedCount = (blockCount + ByteGroupSize - 1) & ~(ByteGroupSize - 1);
            for (var k = 0; k < vertexSize; k++)
            {
                position = DecodeBytes(source, position, buffer[..alignedCount]);
                var p = last[k];
                var o = vertexOffset * vertexSize + k;
                for (var i = 0; i < blockCount; i++)
                {
                    var v = (byte)(Unzigzag8(buffer[i]) + p);
                    destination[o] = v;
                    p = v;
                    o += vertexSize;
                }
                last[k] = p;
            }
        }

        if (source.Length - position != tailSizePadded)
            throw new InvalidDataException("Meshopt vertex stream has trailing or missing data.");
    }

    private static byte Unzigzag8(byte v) => (byte)(-(v & 1) ^ (v >> 1));

    private static int DecodeBytes(ReadOnlySpan<byte> source, int position, Span<byte> buffer)
    {
        var groupCount = buffer.Length / ByteGroupSize;
        var headerSize = (groupCount + 3) / 4;
        if (source.Length - position < headerSize)
            throw Truncated("vertex");

        var header = position;
        position += headerSize;
        for (var g = 0; g < groupCount; g++)
        {
            // The encoder pads the stream so a group never reads past the tail; this is the
            // reference decoder's bound, and keeps the group reads below in range.
            if (source.Length - position < ByteGroupDecodeLimit)
                throw Truncated("vertex");
            var bits = (source[header + g / 4] >> ((g % 4) * 2)) & 3;
            position = DecodeBytesGroup(source, position, buffer.Slice(g * ByteGroupSize, ByteGroupSize), bits);
        }
        return position;
    }

    private static int DecodeBytesGroup(ReadOnlySpan<byte> source, int position, Span<byte> group, int bits)
    {
        switch (bits)
        {
            case 0:
                group.Clear();
                return position;

            case 1:
            {
                // 2 bits per value, high bits first; 3 escapes to the next extra byte.
                var extra = position + 4;
                for (var b = 0; b < 4; b++)
                {
                    var packed = source[position + b];
                    for (var j = 0; j < 4; j++)
                    {
                        var enc = (packed >> (6 - 2 * j)) & 3;
                        group[b * 4 + j] = enc == 3 ? source[extra++] : (byte)enc;
                    }
                }
                return extra;
            }

            case 2:
            {
                // 4 bits per value, high nibble first; 15 escapes to the next extra byte.
                var extra = position + 8;
                for (var b = 0; b < 8; b++)
                {
                    var packed = source[position + b];
                    for (var j = 0; j < 2; j++)
                    {
                        var enc = (packed >> (4 - 4 * j)) & 15;
                        group[b * 2 + j] = enc == 15 ? source[extra++] : (byte)enc;
                    }
                }
                return extra;
            }

            default:
                source.Slice(position, ByteGroupSize).CopyTo(group);
                return position + ByteGroupSize;
        }
    }

    // ---------------------------------------------------------------------------------------
    // Index buffer codec (mode TRIANGLES)
    //
    //   header byte 0xe0 | version; one code byte per triangle; then extra data (aux bytes and
    //   LEB128 zigzag index deltas); then a 16-byte aux code table. Triangles reuse edges from a
    //   16-entry edge FIFO and vertices from a 16-entry vertex FIFO; "next" is the high-water
    //   mark of new vertices, "last" the baseline for explicitly coded indices.
    // ---------------------------------------------------------------------------------------

    public static void DecodeIndexBuffer(Span<byte> destination, int indexCount, int indexSize, ReadOnlySpan<byte> source)
    {
        var indices = new uint[indexCount];
        DecodeIndexBuffer(indices, source);
        WriteIndices(destination, indices, indexSize);
    }

    public static void DecodeIndexBuffer(Span<uint> destination, ReadOnlySpan<byte> source)
    {
        var indexCount = destination.Length;
        if (indexCount % 3 != 0)
            throw new InvalidDataException("Meshopt TRIANGLES count must be divisible by 3.");
        if (source.Length < 1 + indexCount / 3 + 16)
            throw Truncated("index");

        var header = source[0];
        if ((header & 0xf0) != IndexHeader)
            throw new InvalidDataException($"Meshopt index stream has an invalid header 0x{header:x2}.");
        var version = header & 0x0f;
        if (version > 1)
            throw new NotSupportedException($"Meshopt index codec version {version} is not supported.");

        Span<uint> edgeFifo = stackalloc uint[32];
        Span<uint> vertexFifo = stackalloc uint[16];
        edgeFifo.Fill(uint.MaxValue);
        vertexFifo.Fill(uint.MaxValue);
        var edgeOffset = 0;
        var vertexOffset = 0;

        uint next = 0;
        uint last = 0;
        var fecMax = version >= 1 ? 13 : 15;

        var code = 1;
        var data = 1 + indexCount / 3;
        var dataSafeEnd = source.Length - 16;
        var codeAuxTable = dataSafeEnd;

        for (var i = 0; i < indexCount; i += 3)
        {
            var codeTri = source[code++];
            uint a, b, c;

            if (codeTri < 0xf0)
            {
                // Edge from the FIFO plus one vertex: new, from the FIFO, +-1 or explicit.
                var fe = codeTri >> 4;
                var edge = (edgeOffset - 1 - fe) & 15;
                a = edgeFifo[edge * 2];
                b = edgeFifo[edge * 2 + 1];

                var fec = codeTri & 15;
                if (fec < fecMax)
                {
                    var cf = vertexFifo[(vertexOffset - 1 - fec) & 15];
                    var fec0 = fec == 0 ? 1 : 0;
                    c = fec0 != 0 ? next : cf;
                    next += (uint)fec0;
                    PushVertex(vertexFifo, ref vertexOffset, c, fec0);
                }
                else
                {
                    if (data > dataSafeEnd)
                        throw Truncated("index");
                    // Version 1: 13 and 14 are last -1 and last +1; 15 is an explicit delta.
                    c = fec != 15 ? last + (uint)(fec * 2 - 27) : DecodeIndex(source, ref data, last);
                    last = c;
                    PushVertex(vertexFifo, ref vertexOffset, c, 1);
                }

                PushEdge(edgeFifo, ref edgeOffset, c, b);
                PushEdge(edgeFifo, ref edgeOffset, a, c);
            }
            else if (codeTri < 0xfe)
            {
                // New vertex a, then b and c new or from the FIFO, per the aux table entry.
                var codeAux = source[codeAuxTable + (codeTri & 15)];
                var feb = codeAux >> 4;
                var fec = codeAux & 15;

                a = next++;
                var bf = vertexFifo[(vertexOffset - feb) & 15];
                var feb0 = feb == 0 ? 1 : 0;
                b = feb0 != 0 ? next : bf;
                next += (uint)feb0;
                var cf = vertexFifo[(vertexOffset - fec) & 15];
                var fec0 = fec == 0 ? 1 : 0;
                c = fec0 != 0 ? next : cf;
                next += (uint)fec0;

                PushVertex(vertexFifo, ref vertexOffset, a, 1);
                PushVertex(vertexFifo, ref vertexOffset, b, feb0);
                PushVertex(vertexFifo, ref vertexOffset, c, fec0);
                PushEdge(edgeFifo, ref edgeOffset, b, a);
                PushEdge(edgeFifo, ref edgeOffset, c, b);
                PushEdge(edgeFifo, ref edgeOffset, a, c);
            }
            else
            {
                // Slow path: an aux byte follows in the data; 0xff means a is explicit too.
                if (data > dataSafeEnd)
                    throw Truncated("index");
                var codeAux = source[data++];
                var fea = codeTri == 0xfe ? 0 : 15;
                var feb = codeAux >> 4;
                var fec = codeAux & 15;

                if (codeAux == 0)
                    next = 0;

                a = fea == 0 ? next++ : 0;
                b = feb == 0 ? next++ : vertexFifo[(vertexOffset - feb) & 15];
                c = fec == 0 ? next++ : vertexFifo[(vertexOffset - fec) & 15];

                if (fea == 15) last = a = DecodeIndex(source, ref data, last);
                if (feb == 15) last = b = DecodeIndex(source, ref data, last);
                if (fec == 15) last = c = DecodeIndex(source, ref data, last);

                PushVertex(vertexFifo, ref vertexOffset, a, 1);
                PushVertex(vertexFifo, ref vertexOffset, b, feb == 0 || feb == 15 ? 1 : 0);
                PushVertex(vertexFifo, ref vertexOffset, c, fec == 0 || fec == 15 ? 1 : 0);
                PushEdge(edgeFifo, ref edgeOffset, b, a);
                PushEdge(edgeFifo, ref edgeOffset, c, b);
                PushEdge(edgeFifo, ref edgeOffset, a, c);
            }

            destination[i] = a;
            destination[i + 1] = b;
            destination[i + 2] = c;
        }

        if (data != dataSafeEnd)
            throw new InvalidDataException("Meshopt index stream has trailing or missing data.");
    }

    private static void PushVertex(Span<uint> fifo, ref int offset, uint v, int advance)
    {
        fifo[offset] = v;
        offset = (offset + advance) & 15;
    }

    private static void PushEdge(Span<uint> fifo, ref int offset, uint a, uint b)
    {
        fifo[offset * 2] = a;
        fifo[offset * 2 + 1] = b;
        offset = (offset + 1) & 15;
    }

    // ---------------------------------------------------------------------------------------
    // Index sequence codec (mode INDICES)
    //
    //   header byte 0xd0 | version; per index one LEB128 value: bit 0 picks one of two
    //   baselines, the rest is a zigzag delta from it; then 4 zero bytes.
    // ---------------------------------------------------------------------------------------

    public static void DecodeIndexSequence(Span<byte> destination, int indexCount, int indexSize, ReadOnlySpan<byte> source)
    {
        var indices = new uint[indexCount];
        DecodeIndexSequence(indices, source);
        WriteIndices(destination, indices, indexSize);
    }

    public static void DecodeIndexSequence(Span<uint> destination, ReadOnlySpan<byte> source)
    {
        var indexCount = destination.Length;
        if (source.Length < 1 + indexCount + 4)
            throw Truncated("index sequence");

        var header = source[0];
        if ((header & 0xf0) != SequenceHeader)
            throw new InvalidDataException($"Meshopt index sequence has an invalid header 0x{header:x2}.");
        var version = header & 0x0f;
        if (version > 1)
            throw new NotSupportedException($"Meshopt index sequence version {version} is not supported.");

        var data = 1;
        var dataSafeEnd = source.Length - 4;
        Span<uint> last = stackalloc uint[2];
        last.Clear();

        for (var i = 0; i < indexCount; i++)
        {
            if (data >= dataSafeEnd)
                throw Truncated("index sequence");
            var v = DecodeVByte(source, ref data);
            var current = (int)(v & 1);
            v >>= 1;
            var d = (v >> 1) ^ (uint)-(int)(v & 1);
            var index = last[current] + d;
            last[current] = index;
            destination[i] = index;
        }

        if (data != dataSafeEnd)
            throw new InvalidDataException("Meshopt index sequence has trailing or missing data.");
    }

    private static uint DecodeIndex(ReadOnlySpan<byte> source, ref int position, uint last)
    {
        var v = DecodeVByte(source, ref position);
        var d = (v >> 1) ^ (uint)-(int)(v & 1);
        return last + d;
    }

    private static uint DecodeVByte(ReadOnlySpan<byte> source, ref int position)
    {
        if (position >= source.Length)
            throw Truncated("index");
        var lead = source[position++];
        if (lead < 128)
            return lead;

        // Up to four more 7-bit groups, little-endian.
        var result = (uint)(lead & 127);
        var shift = 7;
        for (var i = 0; i < 4; i++)
        {
            if (position >= source.Length)
                throw Truncated("index");
            var group = source[position++];
            result |= (uint)(group & 127) << shift;
            shift += 7;
            if (group < 128)
                break;
        }
        return result;
    }

    private static void WriteIndices(Span<byte> destination, ReadOnlySpan<uint> indices, int indexSize)
    {
        if (destination.Length < (long)indices.Length * indexSize)
            throw new ArgumentException("Destination is too small.", nameof(destination));
        for (var i = 0; i < indices.Length; i++)
        {
            if (indexSize == 2)
                BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(i * 2, 2), (ushort)indices[i]);
            else
                BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(i * 4, 4), indices[i]);
        }
    }

    // ---------------------------------------------------------------------------------------
    // Filters
    // ---------------------------------------------------------------------------------------

    // Octahedral unit vectors, 4 x int8: x, y in octahedral space, z holds 1.0 at the vector's
    // precision, w passes through. Output: the normalized vector at full int8 range.
    private static void DecodeFilterOct8(Span<byte> data, int count)
    {
        const float max = 127f;
        for (var i = 0; i < count; i++)
        {
            var e = data.Slice(i * 4, 4);
            DecodeOct((sbyte)e[0], (sbyte)e[1], (sbyte)e[2], max, out var xf, out var yf, out var zf);
            e[0] = (byte)(sbyte)xf;
            e[1] = (byte)(sbyte)yf;
            e[2] = (byte)(sbyte)zf;
        }
    }

    private static void DecodeFilterOct16(Span<byte> data, int count)
    {
        const float max = 32767f;
        for (var i = 0; i < count; i++)
        {
            var e = data.Slice(i * 8, 8);
            DecodeOct(
                BinaryPrimitives.ReadInt16LittleEndian(e),
                BinaryPrimitives.ReadInt16LittleEndian(e[2..]),
                BinaryPrimitives.ReadInt16LittleEndian(e[4..]),
                max, out var xf, out var yf, out var zf);
            BinaryPrimitives.WriteInt16LittleEndian(e, (short)xf);
            BinaryPrimitives.WriteInt16LittleEndian(e[2..], (short)yf);
            BinaryPrimitives.WriteInt16LittleEndian(e[4..], (short)zf);
        }
    }

    private static void DecodeOct(int xi, int yi, int zi, float max, out int xf, out int yf, out int zf)
    {
        float x = xi;
        float y = yi;
        var z = zi - MathF.Abs(x) - MathF.Abs(y);

        // Fold the lower hemisphere back (z < 0).
        var t = z < 0f ? z : 0f;
        x += x >= 0f ? t : -t;
        y += y >= 0f ? t : -t;

        var l = MathF.Sqrt(x * x + y * y + z * z);
        var s = max / l;
        xf = RoundToInt(x * s);
        yf = RoundToInt(y * s);
        zf = RoundToInt(z * s);
    }

    // Unit quaternions, 4 x int16: the three smallest components at the precision kept in the
    // high bits of the 4th, whose low 2 bits name the largest (positive, reconstructed) one.
    private static void DecodeFilterQuat(Span<byte> data, int count)
    {
        var scale = 1f / MathF.Sqrt(2f);
        Span<short> output = stackalloc short[4];
        for (var i = 0; i < count; i++)
        {
            var e = data.Slice(i * 8, 8);
            var q0 = BinaryPrimitives.ReadInt16LittleEndian(e);
            var q1 = BinaryPrimitives.ReadInt16LittleEndian(e[2..]);
            var q2 = BinaryPrimitives.ReadInt16LittleEndian(e[4..]);
            var q3 = BinaryPrimitives.ReadInt16LittleEndian(e[6..]);

            var sf = q3 | 3;
            var ss = scale / sf;
            var x = q0 * ss;
            var y = q1 * ss;
            var z = q2 * ss;
            var ww = 1f - x * x - y * y - z * z;
            var w = MathF.Sqrt(ww >= 0f ? ww : 0f);

            var qc = q3 & 3;
            output[(qc + 1) & 3] = (short)RoundToInt(x * 32767f);
            output[(qc + 2) & 3] = (short)RoundToInt(y * 32767f);
            output[(qc + 3) & 3] = (short)RoundToInt(z * 32767f);
            output[qc] = (short)RoundToInt(w * 32767f);
            for (var c = 0; c < 4; c++)
                BinaryPrimitives.WriteInt16LittleEndian(e[(c * 2)..], output[c]);
        }
    }

    // 32-bit values: 8-bit signed exponent (high byte) and 24-bit signed mantissa; out: 2^e * m.
    private static void DecodeFilterExp(Span<byte> data, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var slot = data.Slice(i * 4, 4);
            var v = BinaryPrimitives.ReadUInt32LittleEndian(slot);
            var m = (int)(v << 8) >> 8;
            var e = (int)v >> 24;
            var f = BitConverter.UInt32BitsToSingle((uint)(e + 127) << 23) * m;
            BinaryPrimitives.WriteUInt32LittleEndian(slot, BitConverter.SingleToUInt32Bits(f));
        }
    }

    // Round half away from zero, then truncate, as the reference's int(v + (v >= 0 ? 0.5 : -0.5)).
    private static int RoundToInt(float v) => (int)(v + (v >= 0f ? 0.5f : -0.5f));

    private static InvalidDataException Truncated(string stream) =>
        new($"Meshopt {stream} stream is truncated.");
}
