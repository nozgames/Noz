//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Several pictures in one file: rows of cells, each with its name on it, small enough to be seen
//  whole (an agent's eyes shrink what is wider than about 1560 pixels).
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

public sealed class Cell(string label, Shot shot, bool above = false)
{
    public readonly bool Above = above;                 // its name over the picture, not in it
    public readonly string Label = label;
    public readonly Shot Shot = shot;
    public string Note = "";                            // under the picture, as long as the row has room: a row's own words
}

public static class Sheet
{
    public const int Side = 1560;
    public const int Band = 20;                         // a name over the picture
    private const int Gap = 4;
    private const int LabelScale = 2;
    private static readonly Rgba32 Ground = new(0x2B, 0x2D, 0x31), Ink = new(0xFF, 0xFF, 0xFF), Under = new(0x2B, 0x2D, 0x31);

    // ---- parts of a picture, in pixels ----

    public static RectInt Both(RectInt a, RectInt b)
    {
        var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        return new RectInt(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
    }

    public static RectInt Grown(RectInt a, int by) => new(a.X - by, a.Y - by, a.Width + 2 * by, a.Height + 2 * by);

    public static RectInt Inside(RectInt a, int width, int height) => new(Math.Clamp(a.X, 0, Math.Max(width - a.Width, 0)), Math.Clamp(a.Y, 0, Math.Max(height - a.Height, 0)), a.Width, a.Height);

    // Where these points are in a game's picture; empty: none is in it.
    public static RectInt Around(GameView view, IReadOnlyList<Vector3> points)
    {
        var right = Vector3.Normalize(Vector3.Cross(view.Forward, MathF.Abs(view.Forward.Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY));
        var up = Vector3.Cross(right, view.Forward);
        var scale = view.Height * 0.5f / MathF.Tan(view.FieldOfView * (MathF.PI / 360f));
        float x0 = view.Width, y0 = view.Height, x1 = 0f, y1 = 0f;
        foreach (var p in points)
        {
            var at = p - view.Eye;
            var depth = Vector3.Dot(at, view.Forward);
            if (depth < 0.05f) continue;
            var (x, y) = (view.Width * 0.5f + Vector3.Dot(at, right) * scale / depth, view.Height * 0.5f - Vector3.Dot(at, up) * scale / depth);
            (x0, y0, x1, y1) = (MathF.Min(x0, x), MathF.Min(y0, y), MathF.Max(x1, x), MathF.Max(y1, y));
        }
        (x0, y0, x1, y1) = (MathF.Max(x0, 0f), MathF.Max(y0, 0f), MathF.Min(x1, view.Width), MathF.Min(y1, view.Height));
        return x1 > x0 && y1 > y0 ? new RectInt((int)x0, (int)y0, (int)(x1 - x0) + 1, (int)(y1 - y0) + 1) : default;
    }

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
        foreach (var (cell, box, foot) in Laid(rows))
        {
            sheet.Mutate(s => s.DrawImage(cell.Shot.Image!, new Point(box.X, box.Y), 1f));
            Label(sheet, box.X, box.Y - (cell.Above ? Band : 0), cell.Shot.Width, cell.Label);
            if (cell.Note.Length > 0) Label(sheet, box.X, foot - Band, width - box.X, cell.Note);
        }
        return sheet;
    }

    // Where each cell's picture lies in it, and where its row ends.
    public static IEnumerable<(Cell Cell, RectInt Box, int Foot)> Laid(IReadOnlyList<IReadOnlyList<Cell>> rows)
    {
        var y = Gap;
        foreach (var row in rows)
        {
            var x = Gap;
            foreach (var cell in row)
            {
                yield return (cell, new RectInt(x, y + (cell.Above ? Band : 0), cell.Shot.Width, cell.Shot.Height), y + High(row));
                x += cell.Shot.Width + Gap;
            }
            y += High(row) + Gap;
        }
    }

    private static int High(IReadOnlyList<Cell> row) => row.Max(c => c.Shot.Height + (c.Above ? Band : 0)) + (row.Any(c => c.Note.Length > 0) ? Band : 0);

    public static void Label(Image<Rgba32> sheet, int x, int y, int width, string text)
    {
        if (text.Length == 0) return;
        var scale = Letters.Width(text, LabelScale) + 8 <= width ? LabelScale : 1;
        var most = Math.Max(1, (width - 8) / (Letters.Wide * scale));
        if (text.Length > most) text = text[..most];
        Letters.Fill(sheet, x, y, Letters.Width(text, scale) + 6, Letters.High * scale + 4, Under);
        Letters.Draw(sheet, x + 4, y + 3, text, scale, Ink);
    }
}
