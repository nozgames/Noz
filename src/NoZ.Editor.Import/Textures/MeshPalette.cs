//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a gradient palette's named gradients lie in its texture, for meshes that colour faces
//  by gradient name and tone (MeshFile). The layout is MeshPaletteDocument's gradient layout
//  (a .palette, version 2): gradients of width x 8 px (`gradient_size`, 256), columns = size / width side by side, rows down
//  from the top, slot = row * columns + column; a gradient runs dark (tone 0) to light (tone 1)
//  between GradientInset px from both ends, and its UV sits on the row's centre:
//      u = (column * width + inset + tone * (width - 2 * inset)) / size
//      v = (row * 8 + 4) / size                  (v down, as the runtime samples it)
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshPalette
{
    public string Name { get; init; } = "";
    public int Size { get; init; } = 1024;
    public IReadOnlyDictionary<string, int> Slots => _slots;
    private readonly Dictionary<string, int> _slots = new(StringComparer.Ordinal);
    // Each slot's colour stops, when the palette was read with them (Load, FromDocument): what
    // Sample needs to give a texel's colour without the texture.
    private readonly Dictionary<int, MeshPaletteDocument.GradientStop[]> _stops = [];
    private readonly Dictionary<int, float> _gloss = [];        // those that have any

    public int GradientWidth { get; init; } = MeshPaletteDocument.DefaultGradientWidth;
    public int Columns => Math.Max(1, Size / GradientWidth);

    public MeshPalette() { }

    public MeshPalette(string name, int size, IEnumerable<(int Slot, string Name)> gradients)
    {
        Name = name;
        Size = size;
        foreach (var (slot, gradient) in gradients)
            _slots[gradient] = slot;
    }

    public static MeshPalette FromDocument(MeshPaletteDocument palette)
    {
        var result = new MeshPalette(palette.Name, palette.Size, palette.Gradients.Select(g => (g.Slot, g.Name))) { GradientWidth = palette.GradientWidth };
        foreach (var g in palette.Gradients)
        {
            result._stops[g.Slot] = g.Stops;
            if (g.Gloss > 0f) result._gloss[g.Slot] = g.Gloss;
        }
        return result;
    }

    // Reads only what the layout needs from a .palette (version 2) file: `size`, `gradient_size` and
    // each `gradient <slot> <name>` line. Any thread, no editor state.
    public static MeshPalette Load(string path, string? name = null)
    {
        var size = 1024;
        var width = MeshPaletteDocument.DefaultGradientWidth;
        var gradients = new List<(int, string)>();
        var stops = new Dictionary<int, List<MeshPaletteDocument.GradientStop>>();
        var gloss = new Dictionary<int, float>();
        var current = -1;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("size ", StringComparison.Ordinal))
                size = int.Parse(line.AsSpan(5).Trim(), CultureInfo.InvariantCulture);
            else if (line.StartsWith("gradient_size ", StringComparison.Ordinal))
                width = MeshPaletteDocument.ParseGradientWidth(line.AsSpan(14)) is > 0 and var w ? w : width;
            else if (line.StartsWith("gradient ", StringComparison.Ordinal))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                current = -1;
                if (fields.Length >= 3 && int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var slot))
                {
                    gradients.Add((slot, fields[2]));
                    current = slot;
                    stops[slot] = [];
                }
            }
            else if (line.StartsWith("gloss ", StringComparison.Ordinal) && current >= 0)
            {
                if (float.TryParse(line.AsSpan(6), NumberStyles.Float, CultureInfo.InvariantCulture, out var g)) gloss[current] = g;
            }
            else if (line.StartsWith("stop ", StringComparison.Ordinal) && current >= 0)
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 3 && float.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) &&
                    MeshPaletteDocument.TryParseHex(fields[2], out var color))
                    stops[current].Add(new MeshPaletteDocument.GradientStop(p, color));
            }
        }
        var palette = new MeshPalette(name ?? System.IO.Path.GetFileNameWithoutExtension(path), size, gradients) { GradientWidth = width };
        foreach (var (slot, list) in stops)
            palette._stops[slot] = [.. list.OrderBy(s => s.Position)];
        foreach (var (slot, g) in gloss) palette._gloss[slot] = g;
        return palette;
    }

    // The texel colour at a UV of this layout, as the texture has it (nearest texel; a slot
    // without a gradient is MeshPaletteDocument.UnusedColor): what a level that samples the
    // palette into vertex colours gives a face (ScenePieceLibrary.FromMesh). Needs the
    // stops (Load or FromDocument).
    public Color32 SampleTexel(Vector2 uv)
    {
        var width = GradientWidth;
        const int height = MeshPaletteDocument.GradientHeight;
        var x = Math.Clamp((int)MathF.Floor(uv.X * Size), 0, Size - 1);
        var y = Math.Clamp((int)MathF.Floor(uv.Y * Size), 0, Size - 1);
        var slot = y / height * Columns + x / width;
        if (!_stops.TryGetValue(slot, out var stops)) return MeshPaletteDocument.UnusedColor;
        return MeshPaletteDocument.SampleGradient(stops, MeshPaletteDocument.PositionOfTexel(x % width, width));
    }

    // The palette's texture with every gradient flat: each slot filled with its colour at
    // `position` (a tone), so a mesh drawn with it shows what it would with every corner at that
    // tone; a slot without a gradient stays MeshPaletteDocument.UnusedColor. Needs the stops.
    public Color32[] FlatPixels(float position = 0.5f)
    {
        var width = GradientWidth;
        const int height = MeshPaletteDocument.GradientHeight;
        var pixels = new Color32[Size * Size];
        Array.Fill(pixels, MeshPaletteDocument.UnusedColor);
        foreach (var (slot, stops) in _stops)
        {
            var x = slot % Columns * width;
            var y = slot / Columns * height;
            if (x + width > Size || y + height > Size) continue;
            var color = MeshPaletteDocument.SampleGradient(stops, position) with { A = MeshPaletteDocument.GlossAlpha(_gloss.GetValueOrDefault(slot)) };
            for (var row = 0; row < height; row++) Array.Fill(pixels, color, (y + row) * Size + x, width);
        }
        return pixels;
    }

    public bool HasStops => _stops.Count > 0;

    public bool Contains(string gradient) => _slots.ContainsKey(gradient);

    public bool TryGetUv(string gradient, float tone, out Vector2 uv)
    {
        if (!_slots.TryGetValue(gradient, out var slot))
        {
            uv = default;
            return false;
        }
        uv = SlotUv(slot, tone);
        return true;
    }

    public Vector2 SlotUv(int slot, float tone)
    {
        var width = GradientWidth;
        const int height = MeshPaletteDocument.GradientHeight;
        const int inset = MeshPaletteDocument.GradientInset;
        var column = slot % Columns;
        var row = slot / Columns;
        var t = Math.Clamp((double)tone, 0, 1);
        return new Vector2(
            (float)((column * width + inset + t * (width - 2 * inset)) / Size),
            (float)((row * height + height * 0.5) / Size));
    }

    // The gradient and tone at a UV of this layout (the inverse of TryGetUv), or false off any gradient.
    public bool TryGetGradient(Vector2 uv, out string gradient, out float tone)
    {
        var width = GradientWidth;
        const int height = MeshPaletteDocument.GradientHeight;
        const int inset = MeshPaletteDocument.GradientInset;
        var column = Math.Clamp((int)MathF.Floor(uv.X * Size / width), 0, Columns - 1);
        var row = Math.Clamp((int)MathF.Floor(uv.Y * Size / height), 0, Size / height - 1);
        var slot = row * Columns + column;
        tone = Math.Clamp((uv.X * Size - column * width - inset) / (width - 2 * inset), 0, 1);
        foreach (var (name, s) in _slots)
        {
            if (s != slot) continue;
            gradient = name;
            return true;
        }
        gradient = "";
        return false;
    }
}
