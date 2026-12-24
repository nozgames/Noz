//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public struct FontGlyph
{
    public Vector2 UVMin;
    public Vector2 UVMax;
    public Vector2 Size;
    public float Advance;
    public Vector2 Bearing;
    // The visible ink in ems, from the pen on the baseline, y down. Size and Bearing place the
    // quad, which has the distance field's margin round the ink. Both zero where nothing is drawn.
    public Vector2 InkMin;
    public Vector2 InkMax;
    internal ushort NameStart;
    internal ushort NameLength;
}

public class Font : Asset
{
    internal const ushort Version = 6;

    public int FontSize { get; private set; }
    public int AtlasWidth { get; private set; }
    public int AtlasHeight { get; private set; }
    public float Ascent { get; private set; }
    public float Descent { get; private set; }
    public float LineHeight { get; private set; }
    public float Baseline { get; private set; }
    public float InternalLeading { get; private set; }
    public string FamilyName { get; private set; } = "";

    private readonly Dictionary<int, FontGlyph> _glyphs = new();
    private readonly Dictionary<uint, float> _kerning = new();
    private Texture? _atlasTexture;
    // ASCII lookups without the dictionaries (two per glyph, and labels are measured before
    // they are drawn): what GetGlyph and GetKerning give, built once the font has loaded.
    private const int AsciiCount = 128;
    private FontGlyph[]? _asciiGlyphs;
    private float[]? _asciiKerning;     // null without kerning pairs
    private char[]? _glyphNameBuffer;

    public Texture? AtlasTexture => _atlasTexture;
    public int GlyphCount => _glyphs.Count;
    public IEnumerable<int> Glyphs => _glyphs.Keys;

    public ReadOnlySpan<char> GetGlyphName(int codepoint)
    {
        if (_glyphNameBuffer != null && _glyphs.TryGetValue(codepoint, out var glyph) && glyph.NameLength > 0)
            return _glyphNameBuffer.AsSpan(glyph.NameStart, glyph.NameLength);
        return [];
    }

    private Font(string name) : base(AssetType.Font, name)
    {
    }

    public Font() : base(AssetType.Font) { }

    public FontGlyph GetGlyph(char c)
    {
        var ascii = _asciiGlyphs;
        if (ascii != null && c < AsciiCount)
            return ascii[c];
        return LookupGlyph(c);
    }

    private FontGlyph LookupGlyph(char c)
    {
        if (_glyphs.TryGetValue((int)c, out var glyph) && glyph.Advance > 0)
            return glyph;

        // Fallback to unknown glyph (ASCII DEL)
        const int unknownChar = 0x7F;
        if (_glyphs.TryGetValue(unknownChar, out var fallback) && fallback.Advance > 0)
            return fallback;

        return default;
    }

    public float GetKerning(char first, char second)
    {
        if (_kerning.Count == 0)
            return 0f;
        var ascii = _asciiKerning;
        if (ascii != null && first < AsciiCount && second < AsciiCount)
            return ascii[first * AsciiCount + second];
        var key = ((uint)first << 16) | (uint)second;
        return _kerning.GetValueOrDefault(key, 0f);
    }

    // Reads a whole font file (asset header included) without the asset registry and without
    // uploading its atlas (AtlasTexture stays null), for tools and tests. atlas: its RGBA texels.
    public static Font Read(Stream stream, string name, out byte[] atlas)
    {
        if (GetDef(AssetType.Font) == null)
            RegisterDef();
        if (!ValidateAssetHeader(stream, AssetType.Font))
            throw new InvalidDataException($"{name} is not a Font asset.");
        var font = new Font(name);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        atlas = font.ReadData(reader);
        return font;
    }

    protected override void Load(BinaryReader reader)
    {
        var atlas = ReadData(reader);
        _atlasTexture = Texture.Create(AtlasWidth, AtlasHeight, atlas, TextureFormat.RGBA8, name: Name + "_atlas");
    }

    private byte[] ReadData(BinaryReader reader)
    {
        FontSize = (int)reader.ReadUInt32();
        AtlasWidth = (int)reader.ReadUInt32();
        AtlasHeight = (int)reader.ReadUInt32();
        Ascent = reader.ReadSingle();
        Descent = reader.ReadSingle();
        LineHeight = reader.ReadSingle();
        Baseline = reader.ReadSingle();
        InternalLeading = reader.ReadSingle();

        var familyNameLength = reader.ReadUInt16();
        FamilyName = familyNameLength > 0
            ? new string(reader.ReadChars(familyNameLength))
            : "";

        var glyphCount = reader.ReadUInt16();
        var glyphCodepoints = new int[glyphCount];
        for (var i = 0; i < glyphCount; i++)
        {
            var codepoint = reader.ReadUInt32();
            glyphCodepoints[i] = (int)codepoint;
            var uvMinX = reader.ReadSingle();
            var uvMinY = reader.ReadSingle();
            var uvMaxX = reader.ReadSingle();
            var uvMaxY = reader.ReadSingle();
            var sizeX = reader.ReadSingle();
            var sizeY = reader.ReadSingle();
            var advance = reader.ReadSingle();
            var bearingX = reader.ReadSingle();
            var bearingY = reader.ReadSingle();

            _glyphs[(int)codepoint] = new FontGlyph
            {
                UVMin = new Vector2(uvMinX, uvMinY),
                UVMax = new Vector2(uvMaxX, uvMaxY),
                Size = new Vector2(sizeX, sizeY),
                Advance = advance,
                Bearing = new Vector2(bearingX, bearingY)
            };
        }

        var kerningCount = reader.ReadUInt16();
        for (var i = 0; i < kerningCount; i++)
        {
            var first = reader.ReadUInt32();
            var second = reader.ReadUInt32();
            var amount = reader.ReadSingle();
            var key = (first << 16) | second;
            _kerning[key] = amount;
        }

        var atlasDataSize = AtlasWidth * AtlasHeight * 4;
        var rgbaData = reader.ReadBytes(atlasDataSize);
        MeasureInk(glyphCodepoints, rgbaData);

        if (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var nameBufferLength = reader.ReadUInt16();
            if (nameBufferLength > 0)
                _glyphNameBuffer = reader.ReadChars(nameBufferLength);

            for (var i = 0; i < glyphCount; i++)
            {
                var nameStart = reader.ReadUInt16();
                var nameLength = reader.ReadUInt16();
                var cp = glyphCodepoints[i];
                if (_glyphs.TryGetValue(cp, out var g))
                {
                    g.NameStart = nameStart;
                    g.NameLength = nameLength;
                    _glyphs[cp] = g;
                }
            }
        }

        BuildAsciiTables();
        return rgbaData;
    }

    // Where each glyph's ink is, read from the atlas: the margin in a quad is the importer's own
    // choice and not the same on every side (its rows are flipped in a box of whole texels).
    private void MeasureInk(int[] codepoints, ReadOnlySpan<byte> rgba)
    {
        var columns = new byte[AtlasWidth];
        var rows = new byte[AtlasHeight];
        foreach (var codepoint in codepoints)
        {
            var glyph = _glyphs[codepoint];
            var x0 = (int)MathF.Round(glyph.UVMin.X * AtlasWidth);
            var y0 = (int)MathF.Round(glyph.UVMin.Y * AtlasHeight);
            var w = Math.Min((int)MathF.Ceiling(glyph.UVMax.X * AtlasWidth - 0.001f), AtlasWidth) - x0;
            var h = Math.Min((int)MathF.Ceiling(glyph.UVMax.Y * AtlasHeight - 0.001f), AtlasHeight) - y0;
            if (w <= 0 || h <= 0)
                continue;

            var across = columns.AsSpan(0, w);
            var down = rows.AsSpan(0, h);
            across.Clear();
            down.Clear();
            for (var y = 0; y < h; y++)
            {
                var row = rgba.Slice(((y0 + y) * AtlasWidth + x0) * 4, w * 4);
                for (var x = 0; x < w; x++)
                {
                    byte r = row[x * 4], g = row[x * 4 + 1], b = row[x * 4 + 2];
                    var distance = Math.Max(Math.Min(r, g), Math.Min(Math.Max(r, g), b));
                    across[x] = Math.Max(across[x], distance);
                    down[y] = Math.Max(down[y], distance);
                }
            }

            if (!InkSpan(across, out var left, out var right) || !InkSpan(down, out var top, out var bottom))
                continue;
            var quad = new Vector2(glyph.Bearing.X, glyph.Bearing.Y - glyph.Size.Y);
            glyph.InkMin = quad + new Vector2(left, top) / FontSize;
            glyph.InkMax = quad + new Vector2(right, bottom) / FontSize;
            _glyphs[codepoint] = glyph;
        }
    }

    // First and last crossing of the outline (half of the distance field's range), between texel
    // centres, in texels from the start of the span.
    private static bool InkSpan(ReadOnlySpan<byte> distances, out float min, out float max)
    {
        const float outline = 127.5f;
        min = max = 0f;
        var first = 0;
        while (first < distances.Length && distances[first] < outline)
            first++;
        if (first == distances.Length)
            return false;
        var last = distances.Length - 1;
        while (distances[last] < outline)
            last--;
        min = first == 0 ? 0f : first + 0.5f - Past(distances[first], distances[first - 1]);
        max = last == distances.Length - 1 ? distances.Length : last + 0.5f + Past(distances[last], distances[last + 1]);
        return true;

        static float Past(byte inside, byte outside) => (inside - outline) / (inside - outside);
    }

    private void BuildAsciiTables()
    {
        var glyphs = new FontGlyph[AsciiCount];
        for (var c = 0; c < AsciiCount; c++)
            glyphs[c] = LookupGlyph((char)c);
        float[]? kerning = null;
        if (_kerning.Count > 0)
        {
            kerning = new float[AsciiCount * AsciiCount];
            foreach (var (key, amount) in _kerning)
            {
                var first = key >> 16;
                var second = key & 0xFFFF;
                if (first < AsciiCount && second < AsciiCount)
                    kerning[first * AsciiCount + second] = amount;
            }
        }
        _asciiGlyphs = glyphs;
        _asciiKerning = kerning;
    }

    private static Font? Load(Stream stream, string name)
    {
        var font = new Font(name);
        using var reader = new BinaryReader(stream);
        font.Load(reader);
        return font;
    }

    internal static void RegisterDef()
    {
        RegisterDef(new AssetDef(AssetType.Font, "Font", typeof(Font), Load, Version));
    }

    public override void Dispose()
    {
        _atlasTexture?.Dispose();
        _atlasTexture = null;
        base.Dispose();
    }
}
