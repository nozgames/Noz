//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A font whose last glyphs share one advance (hmtx's end run; a monospaced one may hold a single
//  metric): the editor's own Roboto with its metrics cut down to one.
//

using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class FontMetricsTests
{
    [Fact]
    public void GlyphsPastTheLastMetricHaveItsAdvance()
    {
        var bytes = File.ReadAllBytes(EngineFolder.File("assets/editor/fonts/roboto_regular.ttf"));
        var proportional = Load(bytes);
        Assert.NotEqual(proportional.GetGlyph('i')!.advance, proportional.GetGlyph('W')!.advance);

        // hhea's last field: how many metrics hmtx holds.
        var (hhea, length, checksum) = Table(bytes, "hhea");
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(hhea + 34), 1);
        var sum = 0u;
        for (var at = hhea; at < hhea + length; at += 4) sum += BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(checksum), sum);
        var one = Load(bytes);
        Assert.True(one.GetGlyph('i')!.advance > 0);
        Assert.Equal(one.GetGlyph('i')!.advance, one.GetGlyph('W')!.advance);
    }

    private static TrueTypeFont Load(byte[] bytes) => TrueTypeFont.Load(new MemoryStream(bytes), 32, "iW");

    // Where a table is, how long, and where its checksum stands.
    private static (int At, int Length, int Checksum) Table(byte[] font, string tag)
    {
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var entry = font.AsSpan(12 + i * 16, 16);
            if (Encoding.ASCII.GetString(entry[..4]) == tag)
                return ((int)BinaryPrimitives.ReadUInt32BigEndian(entry[8..]), (int)BinaryPrimitives.ReadUInt32BigEndian(entry[12..]), 12 + i * 16 + 4);
        }
        throw new InvalidDataException(tag);
    }
}
