//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Minimal PNG writer (8-bit RGB, no filtering) and a box-filter downscale, so frame capture
//  needs no image library.
//

using System.Buffers.Binary;
using System.IO.Compression;

namespace NoZ.Diagnostics;

public static class DiagPng
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    // rgba: tightly packed RGBA8, top row first. Alpha is dropped (screenshots are opaque).
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (rgba.Length < width * height * 4) throw new ArgumentException("pixel buffer too small");

        var raw = new byte[(width * 3 + 1) * height];
        var o = 0;
        for (var y = 0; y < height; y++)
        {
            raw[o++] = 0; // filter: none
            var row = rgba.Slice(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                raw[o++] = row[x * 4 + 0];
                raw[o++] = row[x * 4 + 1];
                raw[o++] = row[x * 4 + 2];
            }
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            z.Write(raw);

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], height);
        ihdr[8] = 8;    // bit depth
        ihdr[9] = 2;    // color type: RGB
        ihdr[10] = 0;   // compression
        ihdr[11] = 0;   // filter
        ihdr[12] = 0;   // interlace
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(png, "IEND", default);
        return png.ToArray();
    }

    // Box-filter downscale to targetWidth, keeping aspect. Returns the input when it is
    // already that narrow or narrower.
    public static byte[] Downscale(byte[] rgba, int width, int height, int targetWidth, out int outWidth, out int outHeight)
    {
        if (targetWidth <= 0 || targetWidth >= width)
        {
            outWidth = width;
            outHeight = height;
            return rgba;
        }

        outWidth = targetWidth;
        outHeight = Math.Max(1, (int)Math.Round(height * (double)targetWidth / width));
        var result = new byte[outWidth * outHeight * 4];
        for (var dy = 0; dy < outHeight; dy++)
        {
            var sy0 = dy * height / outHeight;
            var sy1 = Math.Max(sy0 + 1, (dy + 1) * height / outHeight);
            for (var dx = 0; dx < outWidth; dx++)
            {
                var sx0 = dx * width / outWidth;
                var sx1 = Math.Max(sx0 + 1, (dx + 1) * width / outWidth);
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (var sy = sy0; sy < sy1; sy++)
                {
                    var p = (sy * width + sx0) * 4;
                    for (var sx = sx0; sx < sx1; sx++, p += 4)
                    {
                        r += rgba[p];
                        g += rgba[p + 1];
                        b += rgba[p + 2];
                        a += rgba[p + 3];
                        n++;
                    }
                }
                var d = (dy * outWidth + dx) * 4;
                result[d] = (byte)(r / n);
                result[d + 1] = (byte)(g / n);
                result[d + 2] = (byte)(b / n);
                result[d + 3] = (byte)(a / n);
            }
        }
        return result;
    }

    private static void WriteChunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        for (var i = 0; i < 4; i++) header[4 + i] = (byte)type[i];
        s.Write(header);
        s.Write(data);

        var crc = 0xFFFFFFFFu;
        crc = Crc(crc, header[4..]);
        crc = Crc(crc, data);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc ^ 0xFFFFFFFFu);
        s.Write(tail);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
