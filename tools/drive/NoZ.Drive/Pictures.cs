//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Drive;

// Pictures for tool results: a PNG on disk as the bytes to send, downscaled so its longer side is
// at most `maxPx` (the full file stays where it is, its path goes beside it), and pictures stacked
// into one.
public static class Pictures
{
    // The longest side sent by default: what a model reads cheaply (a picture costs about w*h/750
    // tokens: 1024x683 about 930, 1568x1045 about 2,200). max_px raises it up to 1568, the most a
    // model is shown; a larger picture only costs transfer.
    public const int DefaultMax = 1024;
    public const int MinMax = 64;
    // The most a model is shown: a larger picture only costs transfer.
    public const int MaxShown = 1568;

    public sealed record Shown(byte[] Png, string Path, int Width, int Height, int ShownWidth, int ShownHeight)
    {
        public JsonObject Json(string? label = null)
        {
            var o = new JsonObject();
            if (label != null) o["label"] = label;
            o["path"] = Path;
            o["size"] = $"{Width}x{Height}";
            if (ShownWidth != Width || ShownHeight != Height) o["shown"] = $"{ShownWidth}x{ShownHeight}";
            return o;
        }
    }

    public static int Limit(double? maxPx) => maxPx is { } m ? Math.Clamp((int)m, MinMax, 8192) : DefaultMax;

    public static Shown Load(string path, int maxPx)
    {
        var bytes = File.ReadAllBytes(path);
        var info = Image.Identify(bytes);
        var longest = Math.Max(info.Width, info.Height);
        if (longest <= maxPx) return new Shown(bytes, path, info.Width, info.Height, info.Width, info.Height);
        var scale = maxPx / (double)longest;
        int w = Math.Max(1, (int)Math.Round(info.Width * scale)), h = Math.Max(1, (int)Math.Round(info.Height * scale));
        using var image = Image.Load<Rgba32>(bytes);
        image.Mutate(x => x.Resize(w, h, KnownResamplers.Lanczos3));
        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return new Shown(ms.ToArray(), path, info.Width, info.Height, w, h);
    }

    // PNG bytes no larger than maxPx on their longer side (the same bytes when they already are).
    public static byte[] Cap(byte[] png, int maxPx, out int width, out int height)
    {
        var info = Image.Identify(png);
        (width, height) = (info.Width, info.Height);
        var longest = Math.Max(info.Width, info.Height);
        if (longest <= maxPx) return png;
        var scale = maxPx / (double)longest;
        (width, height) = (Math.Max(1, (int)Math.Round(info.Width * scale)), Math.Max(1, (int)Math.Round(info.Height * scale)));
        using var image = Image.Load<Rgba32>(png);
        var (w, h) = (width, height);
        image.Mutate(x => x.Resize(w, h, KnownResamplers.Lanczos3));
        using var ms = new MemoryStream();
        image.SaveAsPng(ms);
        return ms.ToArray();
    }

    // Adds the picture to a result (the bytes as image content) and returns its entry for the result's JSON.
    public static JsonObject Attach(ToolResult result, string path, int maxPx, string? label = null)
    {
        var shown = Load(path, maxPx);
        result.Images.Add(new ToolImage(shown.Png, "image/png", path));
        return shown.Json(label);
    }

    // Columns for n pictures laid out near square (4: 2x2, 6: 3x2, 9: 3x3).
    public static int Columns(int n) => Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Max(1, n))));

    // The pictures in one sheet no larger than maxPx on its longer side: near square (or `columns`),
    // each fitted into an equal cell (a whole sheet beside a crop shrinks to the cell, so the crops
    // stay readable), written to `outPath`. One picture is downscaled to the limit and written too.
    public static string Sheet(IReadOnlyList<string> paths, string outPath, int maxPx, int? columns = null)
    {
        var images = paths.Select(p => Image.Load<Rgba32>(p)).ToList();
        try { return Sheet(images, outPath, maxPx, columns); }
        finally { foreach (var image in images) image.Dispose(); }
    }

    public static string Sheet(IReadOnlyList<Image<Rgba32>> images, string outPath, int maxPx, int? columns = null)
    {
        if (images.Count == 0) throw new ArgumentException("no pictures");
        var cols = Math.Clamp(columns ?? Columns(images.Count), 1, images.Count);
        var rows = (images.Count + cols - 1) / cols;
        int cw = images.Max(i => i.Width), ch = images.Max(i => i.Height);
        var scale = Math.Min(1.0, Math.Min(maxPx / (double)(cw * cols), maxPx / (double)(ch * rows)));
        int cellW = Math.Max(1, (int)(cw * scale)), cellH = Math.Max(1, (int)(ch * scale));
        using var sheet = new Image<Rgba32>(cellW * cols, cellH * rows, new Rgba32(24, 24, 28));
        for (var k = 0; k < images.Count; k++)
        {
            var image = images[k];
            var s = Math.Min(cellW / (double)image.Width, cellH / (double)image.Height);
            int w = Math.Max(1, (int)Math.Round(image.Width * s)), h = Math.Max(1, (int)Math.Round(image.Height * s));
            using var fitted = image.Clone(x => { if (w != image.Width || h != image.Height) x.Resize(w, h, KnownResamplers.Lanczos3); });
            var at = new Point(k % cols * cellW + (cellW - w) / 2, k / cols * cellH + (cellH - h) / 2);
            sheet.Mutate(x => x.DrawImage(fitted, at, 1f));
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outPath))!);
        sheet.SaveAsPng(outPath);
        return outPath;
    }

    // The pictures in rows of `columns` (each cell as large as the largest picture), written to `outPath`.
    public static string Grid(IReadOnlyList<string> paths, int columns, string outPath)
    {
        if (paths.Count == 1)
        {
            File.Copy(paths[0], outPath, overwrite: true);
            return outPath;
        }
        columns = Math.Clamp(columns, 1, paths.Count);
        var images = paths.Select(p => Image.Load<Rgba32>(p)).ToList();
        try
        {
            int cw = images.Max(i => i.Width), ch = images.Max(i => i.Height), rows = (images.Count + columns - 1) / columns;
            using var sheet = new Image<Rgba32>(cw * columns, ch * rows, new Rgba32(24, 24, 28));
            for (var k = 0; k < images.Count; k++)
            {
                var image = images[k];
                var at = new Point(k % columns * cw, k / columns * ch);
                sheet.Mutate(x => x.DrawImage(image, at, 1f));
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outPath))!);
            sheet.SaveAsPng(outPath);
        }
        finally
        {
            foreach (var image in images) image.Dispose();
        }
        return outPath;
    }

    // The pictures one under the other (left-aligned on a dark ground), written to `outPath`.
    // A montage of `rows` x `columns` square cells under a title strip `top` high, cut into pieces
    // each within maxPx on its longer side (as many rows and columns as fit, at least one), each
    // with the title strip: a montage of any number of columns shown at its own cell size.
    // Pieces are written beside it as <name>_r<first row>c<first column>.png; one piece: the montage.
    public static List<string> Montage(string path, int top, int cell, int rows, int columns, int maxPx)
    {
        int perColumns = Math.Max(1, maxPx / cell), perRows = Math.Max(1, (maxPx - top) / cell);
        if (perColumns >= columns && perRows >= rows) return [path];
        using var whole = Image.Load<Rgba32>(path);
        var pieces = new List<string>();
        for (var r0 = 0; r0 < rows; r0 += perRows)
            for (var c0 = 0; c0 < columns; c0 += perColumns)
            {
                int nr = Math.Min(perRows, rows - r0), nc = Math.Min(perColumns, columns - c0);
                using var piece = new Image<Rgba32>(nc * cell, top + nr * cell, new Rgba32(18, 18, 22));
                var titleWidth = Math.Min(whole.Width, nc * cell);
                using (var title = whole.Clone(x => x.Crop(new Rectangle(0, 0, titleWidth, Math.Min(top, whole.Height)))))
                    piece.Mutate(x => x.DrawImage(title, new Point(0, 0), 1f));
                using (var cells = whole.Clone(x => x.Crop(new Rectangle(c0 * cell, top + r0 * cell, Math.Min(nc * cell, whole.Width - c0 * cell), Math.Min(nr * cell, whole.Height - top - r0 * cell)))))
                    piece.Mutate(x => x.DrawImage(cells, new Point(0, top), 1f));
                var to = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, $"{System.IO.Path.GetFileNameWithoutExtension(path)}_r{r0}c{c0}.png");
                piece.SaveAsPng(to);
                pieces.Add(to);
            }
        return pieces;
    }

    public static string Stack(IReadOnlyList<string> paths, string outPath)
    {
        if (paths.Count == 1)
        {
            File.Copy(paths[0], outPath, overwrite: true);
            return outPath;
        }
        var images = paths.Select(p => Image.Load<Rgba32>(p)).ToList();
        try
        {
            using var sheet = new Image<Rgba32>(images.Max(i => i.Width), images.Sum(i => i.Height), new Rgba32(24, 24, 28));
            var y = 0;
            foreach (var image in images)
            {
                var at = new Point(0, y);
                sheet.Mutate(x => x.DrawImage(image, at, 1f));
                y += image.Height;
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outPath))!);
            sheet.SaveAsPng(outPath);
        }
        finally
        {
            foreach (var image in images) image.Dispose();
        }
        return outPath;
    }
}
