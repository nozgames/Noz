//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Several pictures in one file: rows of cells, each with its name on it, small enough to be seen
//  whole (an agent's eyes shrink what is wider than about 1560 pixels).
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

public sealed class Cell(string label, Shot shot, bool above = false)
{
    public readonly bool Above = above;                 // its name over the picture, not in it
    public readonly string Label = label;
    public readonly Shot Shot = shot;
}

public static class Sheet
{
    public const int Side = 1560;
    public const int Band = 20;                         // a name over the picture
    private const int Gap = 4;
    private const int LabelScale = 2;
    private static readonly Rgba32 Ground = new(0x2B, 0x2D, 0x31), Ink = new(0xFF, 0xFF, 0xFF), Under = new(0x2B, 0x2D, 0x31);

    // The height in pixels at which rows of these aspects (width over height) fit the sheet, so many
    // pixels of its height taken by something else.
    public static int CellHeight(IReadOnlyList<IReadOnlyList<float>> rows, int wanted, int taken = 0)
    {
        var height = (float)wanted;
        foreach (var row in rows) height = MathF.Min(height, (Side - Gap * (row.Count + 1)) / row.Sum());
        height = MathF.Min(height, (Side - taken - Gap * (rows.Count + 1)) / (float)rows.Count);
        return Math.Max((int)height, 16);
    }

    // Cells of these aspects in as few rows as leave each at least `least` high.
    public static List<List<int>> Flow(IReadOnlyList<float> aspects, int wanted)
    {
        List<List<int>>? best = null;
        var bestHeight = 0;
        for (var rows = 1; rows <= aspects.Count; rows++)
        {
            var most = (aspects.Count + rows - 1) / rows;
            var split = Enumerable.Range(0, aspects.Count).Chunk(most).Select(c => c.ToList()).ToList();
            var height = CellHeight([.. split.Select(r => (IReadOnlyList<float>)[.. r.Select(i => aspects[i])])], wanted);
            if (best != null && height <= bestHeight * 1.15f) continue;
            (best, bestHeight) = (split, height);
        }
        return best!;
    }

    public static Image<Rgba32> Compose(IReadOnlyList<IReadOnlyList<Cell>> rows, Func<int, Image<Rgba32>>? under = null)
    {
        var width = rows.Max(r => r.Sum(c => c.Shot.Width + Gap)) + Gap;
        var height = rows.Sum(r => High(r) + Gap) + Gap;
        using var strip = under?.Invoke(width);
        var sheet = new Image<Rgba32>(Math.Max(width, strip?.Width ?? 0), height + (strip?.Height ?? 0), Ground);
        if (strip != null) sheet.Mutate(s => s.DrawImage(strip, new Point(0, height), 1f));
        var y = Gap;
        foreach (var row in rows)
        {
            var x = Gap;
            foreach (var cell in row)
            {
                var at = new Point(x, y + (cell.Above ? Band : 0));
                sheet.Mutate(s => s.DrawImage(cell.Shot.Image!, at, 1f));
                Label(sheet, x, y, cell.Shot.Width, cell.Label);
                x += cell.Shot.Width + Gap;
            }
            y += High(row) + Gap;
        }
        return sheet;
    }

    private static int High(IReadOnlyList<Cell> row) => row.Max(c => c.Shot.Height + (c.Above ? Band : 0));

    private static void Label(Image<Rgba32> sheet, int x, int y, int width, string text)
    {
        if (text.Length == 0) return;
        var scale = Letters.Width(text, LabelScale) + 8 <= width ? LabelScale : 1;
        var most = Math.Max(1, (width - 8) / (Letters.Wide * scale));
        if (text.Length > most) text = text[..most];
        Letters.Fill(sheet, x, y, Letters.Width(text, scale) + 6, Letters.High * scale + 4, Under);
        Letters.Draw(sheet, x + 4, y + 3, text, scale, Ink);
    }
}
