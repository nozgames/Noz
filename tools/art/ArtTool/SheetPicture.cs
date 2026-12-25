//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A concept sheet as a picture: what is figure and what is paper, the figures on it from left to right, and
//  their outlines to a fraction of a pixel. Where the views lie on the mesh is SheetFit's.
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

// An outline that goes round, evenly spaced; N points away from the figure. In pixels, y down, or (Placed) in
// metres, y up.
public sealed record Loop(Vector2[] P, Vector2[] N)
{
    // The outlines of a mask, holes as well. blur: how many pixels the steps are smoothed over; every: from point to point.
    public static List<Loop> Of(bool[] mask, int wide, int high, int blur, int every, int least)
    {
        bool On(int x, int y) => x >= 0 && y >= 0 && x < wide && y < high && mask[y * wide + x];
        // From each corner of the grid the sides that leave it, the figure on their right: bit 0 to the right, 1 down, 2 left, 3 up.
        var across = wide + 1;
        var leave = new byte[across * (high + 1)];
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
            {
                if (!mask[y * wide + x]) continue;
                if (!On(x, y - 1)) leave[y * across + x] |= 1;
                if (!On(x + 1, y)) leave[y * across + x + 1] |= 2;
                if (!On(x, y + 1)) leave[(y + 1) * across + x + 1] |= 4;
                if (!On(x - 1, y)) leave[(y + 1) * across + x] |= 8;
            }
        int[] stepX = [1, 0, -1, 0], stepY = [0, 1, 0, -1];
        var loops = new List<Loop>();
        for (var start = 0; start < leave.Length; start++)
            while (leave[start] != 0)
            {
                var way = BitOperations.TrailingZeroCount((uint)leave[start]);
                var (at, raw) = (start, new List<Vector2>());
                while (true)
                {
                    // Two pixels that touch at a corner are two figures.
                    if ((leave[at] & 1 << ((way + 1) & 3)) != 0) way = (way + 1) & 3;
                    else if ((leave[at] & 1 << way) == 0)
                    {
                        if ((leave[at] & 1 << ((way + 3) & 3)) != 0) way = (way + 3) & 3;
                        else break;
                    }
                    leave[at] &= (byte)~(1 << way);
                    raw.Add(new Vector2(at % across + stepX[way] * 0.5f, at / across + stepY[way] * 0.5f));
                    at += stepX[way] + stepY[way] * across;
                }
                if (raw.Count >= least) loops.Add(Smooth(raw, blur, every));
            }
        return loops;
    }

    private static Loop Smooth(List<Vector2> raw, int blur, int every)
    {
        var n = raw.Count;
        var soft = new Vector2[n];
        for (var i = 0; i < n; i++)
        {
            var sum = Vector2.Zero;
            for (var k = -blur; k <= blur; k++) sum += raw[((i + k) % n + n) % n];
            soft[i] = sum / (2 * blur + 1);
        }
        var count = Math.Max(n / every, 3);
        var (p, normal) = (new Vector2[count], new Vector2[count]);
        var reach = Math.Max(blur + 1, 3);
        for (var i = 0; i < count; i++)
        {
            var at = (int)((long)i * n / count);
            var along = soft[(at + reach) % n] - soft[((at - reach) % n + n) % n];
            p[i] = soft[at];
            normal[i] = along.LengthSquared() > 1e-6f ? Vector2.Normalize(new Vector2(along.Y, -along.X)) : Vector2.UnitY;
        }
        return new Loop(p, normal);
    }
}

public sealed class SheetPicture
{
    private const float Apart = 22f;                    // of 255, the largest of three: what differs so much from the paper is figure

    public readonly string Path;
    public readonly int Wide, High;
    public readonly Rgba32[] Pixels;
    public readonly Vector3[] Lab;
    public readonly bool[] Figure;                      // what is no paper
    public readonly List<RectInt> Figures = [];         // from left to right
    public readonly List<RectInt> Drawings = [];        // the same where they stand in rows: each by itself, row by row
    private readonly Func<int, int, Vector3> _paper;

    private static (string Path, DateTime Time, SheetPicture Picture)? _last;

    public static SheetPicture Load(string path)
    {
        var time = File.GetLastWriteTimeUtc(path);
        if (_last is { } last && last.Path == path && last.Time == time) return last.Picture;
        SheetPicture picture;
        try { picture = new SheetPicture(path); }
        catch (Exception e) when (e is UnknownImageFormatException or InvalidImageContentException) { throw new ArtException($"sheet: `{path}` is no picture"); }
        _last = (path, time, picture);
        return picture;
    }

    private static (int, int, Rgba32[]) Read(string path)
    {
        using var image = Image.Load<Rgba32>(path);
        var pixels = new Rgba32[image.Width * image.Height];
        image.CopyPixelDataTo(pixels);
        return (image.Width, image.Height, pixels);
    }

    private SheetPicture(string path) : this(path, Read(path)) { }

    private SheetPicture(string path, (int Wide, int High, Rgba32[] Pixels) image)
    {
        (Path, Wide, High, Pixels) = (path, image.Wide, image.High, image.Pixels);
        if (Wide < 64 || High < 64 || (long)Wide * High > 64_000_000) throw new ArtException($"sheet: a picture of {Wide} x {High} is too {(Wide < 64 || High < 64 ? "small" : "large")} to compare");
        // Cut out already: on a paper no figure has.
        if (Pixels.Any(p => p.A < 16)) for (var i = 0; i < Pixels.Length; i++) Pixels[i] = Over(Pixels[i]);
        Lab = new Vector3[Pixels.Length];
        Parallel.For(0, High, y => { for (var x = 0; x < Wide; x++) Lab[y * Wide + x] = Colours.Lab(Pixels[y * Wide + x]); });
        _paper = Paper();
        Figure = Cut();
        Find();
    }

    // One drawing by itself with some paper round it; X, Y: where its corner was.
    public (SheetPicture Sheet, int X, int Y) Alone(RectInt its, int margin)
    {
        var (x0, y0, w, h) = (its.X - margin, its.Y - margin, its.Width + 2 * margin, its.Height + 2 * margin);
        var pixels = new Rgba32[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var (i, j) = (x + x0, y + y0);
                if (i >= its.X - 1 && j >= its.Y - 1 && i <= its.X + its.Width && j <= its.Y + its.Height && i >= 0 && j >= 0 && i < Wide && j < High) { pixels[y * w + x] = Pixels[j * Wide + i]; continue; }
                var c = _paper(i, j);
                pixels[y * w + x] = new Rgba32((byte)Math.Clamp(c.X, 0f, 255f), (byte)Math.Clamp(c.Y, 0f, 255f), (byte)Math.Clamp(c.Z, 0f, 255f));
            }
        return (new SheetPicture(Path, (w, h, pixels)), x0, y0);
    }

    private static Rgba32 Over(Rgba32 p)
    {
        byte Mix(byte c, int under) => (byte)((c * p.A + under * (255 - p.A)) / 255);
        return new Rgba32(Mix(p.R, 255), Mix(p.G, 0), Mix(p.B, 255));
    }

    public Vector3 Rgb(int x, int y) { var p = Pixels[y * Wide + x]; return new Vector3(p.R, p.G, p.B); }

    // The paper's colour at a place: one plane a channel through the picture's edge, what stands out from it left out.
    private Func<int, int, Vector3> Paper()
    {
        var edge = new List<(float X, float Y, Vector3 C)>();
        for (var x = 0; x < Wide; x += 3) { edge.Add((x, 1, Rgb(x, 1))); edge.Add((x, High - 2, Rgb(x, High - 2))); }
        for (var y = 0; y < High; y += 3) { edge.Add((1, y, Rgb(1, y))); edge.Add((Wide - 2, y, Rgb(Wide - 2, y))); }
        float Median(Func<Vector3, float> of) { var v = edge.Select(e => of(e.C)).Order().ToArray(); return v[v.Length / 2]; }
        var flat = new Vector3(Median(c => c.X), Median(c => c.Y), Median(c => c.Z));
        var (origin, right, down) = (flat, Vector3.Zero, Vector3.Zero);
        for (var pass = 0; pass < 4; pass++)
        {
            var most = pass == 0 ? 40f : 14f;
            var near = edge.Where(e => Largest(e.C - At(e.X, e.Y)) < most).ToArray();
            if (near.Length < edge.Count / 3) return (_, _) => flat;
            float n = near.Length, mx = near.Average(e => e.X), my = near.Average(e => e.Y);
            var mean = near.Aggregate(Vector3.Zero, (s, e) => s + e.C) / n;
            float xx = 0, yy = 0, xy = 0;
            var (cx, cy) = (Vector3.Zero, Vector3.Zero);
            foreach (var (x, y, c) in near) { var (dx, dy) = (x - mx, y - my); xx += dx * dx; yy += dy * dy; xy += dx * dy; cx += (c - mean) * dx; cy += (c - mean) * dy; }
            var det = xx * yy - xy * xy;
            if (det < 1f) return (_, _) => flat;
            (right, down) = ((cx * yy - cy * xy) / det, (cy * xx - cx * xy) / det);
            origin = mean - right * mx - down * my;
        }
        return (x, y) => At(x, y);
        Vector3 At(float x, float y) => origin + right * x + down * y;
    }

    private static float Largest(Vector3 d) { d = Vector3.Abs(d); return MathF.Max(d.X, MathF.Max(d.Y, d.Z)); }

    // Paper is what is reached from the edge over the paper's colour, and what is enclosed and exactly that colour
    // and no speck: between an arm and the side, in a horn's curl. A white shirt is neither.
    private bool[] Cut()
    {
        var like = new bool[Pixels.Length];
        var same = new bool[Pixels.Length];
        Parallel.For(0, High, y =>
        {
            for (var x = 0; x < Wide; x++)
            {
                var far = Largest(Rgb(x, y) - _paper(x, y));
                (like[y * Wide + x], same[y * Wide + x]) = (far <= Apart, far <= 6f);
            }
        });
        var paper = new bool[Pixels.Length];
        var stack = new Stack<int>();
        void Reach(int i) { if (like[i] && !paper[i]) { paper[i] = true; stack.Push(i); } }
        List<int> Fill()
        {
            var all = new List<int>();
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                all.Add(i);
                var x = i % Wide;
                if (x > 0) Reach(i - 1);
                if (x < Wide - 1) Reach(i + 1);
                if (i >= Wide) Reach(i - Wide);
                if (i < Pixels.Length - Wide) Reach(i + Wide);
            }
            return all;
        }
        for (var x = 0; x < Wide; x++) { Reach(x); Reach((High - 1) * Wide + x); }
        for (var y = 0; y < High; y++) { Reach(y * Wide); Reach(y * Wide + Wide - 1); }
        Fill();
        var speck = High * High / 10000;                // a hundredth of its height squared
        for (var i = 0; i < Pixels.Length; i++)
        {
            if (paper[i] || !like[i]) continue;
            Reach(i);
            var hole = Fill();
            if (hole.Count >= speck && hole.Count(h => same[h]) > hole.Count * 0.6f) continue;
            foreach (var h in hole) { paper[h] = false; like[h] = false; }
        }
        return Array.ConvertAll(paper, p => !p);
    }

    // Pieces that lie over each other's columns, or close beside a figure, are one figure; dust and lines are none and go.
    private void Find()
    {
        var piece = new int[Pixels.Length];
        var boxes = new List<(RectInt Box, int Count, List<int> Its)>();
        var stack = new Stack<int>();
        for (var i = 0; i < Pixels.Length; i++)
        {
            if (!Figure[i] || piece[i] != 0) continue;
            var all = new List<int>();
            piece[i] = 1;
            stack.Push(i);
            int x0 = Wide, x1 = 0, y0 = High, y1 = 0;
            while (stack.Count > 0)
            {
                var p = stack.Pop();
                all.Add(p);
                var (x, y) = (p % Wide, p / Wide);
                (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), Math.Max(y1, y));
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        if (x + dx >= 0 && x + dx < Wide && y + dy >= 0 && y + dy < High && p + dy * Wide + dx is var q && Figure[q] && piece[q] == 0) { piece[q] = 1; stack.Push(q); }
            }
            boxes.Add((new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1), all.Count, all));
        }
        var tall = boxes.Count == 0 ? 0 : boxes.Max(b => b.Box.Height);
        var dust = Math.Max(High * High / 20000, 12);
        var apart = new List<RectInt>();
        // Row by row from the left, as one reads; a loose piece is of the drawing nearest to it.
        var drawings = boxes.Where(b => b.Box.Height >= tall * 0.4f).Select(b => b.Box).ToList();
        foreach (var b in boxes.Where(b => b.Count >= dust && b.Box.Height < tall * 0.4f))
        {
            float Gap(RectInt f) => MathF.Max(MathF.Max(b.Box.X - f.X - f.Width, f.X - b.Box.X - b.Box.Width), MathF.Max(b.Box.Y - f.Y - f.Height, f.Y - b.Box.Y - b.Box.Height));
            var beside = Enumerable.Range(0, drawings.Count).MinBy(i => Gap(drawings[i]));
            if (Gap(drawings[beside]) < tall * 0.12f) drawings[beside] = Sheet.Both(drawings[beside], b.Box);
        }
        while (drawings.Count > 0)
        {
            var top = drawings.MinBy(f => f.Y + f.Height / 2);
            var row = drawings.Where(f => MathF.Abs(f.Y + f.Height * 0.5f - top.Y - top.Height * 0.5f) < tall * 0.5f).OrderBy(f => f.X).ToArray();
            Drawings.AddRange(row);
            drawings.RemoveAll(row.Contains);
        }
        foreach (var b in boxes)
            if (b.Count < dust || b.Box.Height < 5 || b.Box.Width < 5) foreach (var p in b.Its) Figure[p] = false;
        foreach (var b in boxes.Where(b => b.Count >= dust && b.Box is { Height: >= 5, Width: >= 5 }).OrderByDescending(b => b.Box.Height))
        {
            var over = Figures.FindIndex(f => b.Box.X < f.X + f.Width && f.X < b.Box.X + b.Box.Width);
            if (over >= 0) Figures[over] = Sheet.Both(Figures[over], b.Box);
            else if (b.Box.Height >= tall * 0.4f) Figures.Add(b.Box);
            else apart.Add(b.Box);
        }
        // An arm that hangs free, a ball in the air: of the figure beside it.
        foreach (var box in apart)
        {
            int Gap(RectInt f) => Math.Max(Math.Max(box.X - f.X - f.Width, f.X - box.X - box.Width), 0);
            var beside = Enumerable.Range(0, Figures.Count).MinBy(i => Gap(Figures[i]));
            if (Gap(Figures[beside]) < tall * 0.12f) Figures[beside] = Sheet.Both(Figures[beside], box);
        }
        Figures.Sort((a, b) => a.X.CompareTo(b.X));
    }

    // The outlines within a part of it, in its pixels, each point where the figure's colour is half the paper's.
    public List<Loop> Outlines(RectInt part)
    {
        var (x0, y0) = (Math.Max(part.X - 4, 0), Math.Max(part.Y - 4, 0));
        var (w, h) = (Math.Min(part.X + part.Width + 4, Wide) - x0, Math.Min(part.Y + part.Height + 4, High) - y0);
        var mask = new bool[w * h];
        for (var y = 0; y < h; y++) Array.Copy(Figure, (y + y0) * Wide + x0, mask, y * w, w);
        var loops = Loop.Of(mask, w, h, 2, 1, Math.Max(High / 80, 12));
        var from = new Vector2(x0, y0);
        foreach (var loop in loops)
            Parallel.For(0, loop.P.Length, i => loop.P[i] = Edge(loop.P[i] + from, loop.N[i]));
        // At the picture's own edge the figure is cut off: that is no outline.
        return [.. loops.SelectMany(Whole)];

        IEnumerable<Loop> Whole(Loop loop)
        {
            var kept = Enumerable.Range(0, loop.P.Length).Where(i => loop.P[i] is { X: > 1.5f, Y: > 1.5f } p && p.X < Wide - 1.5f && p.Y < High - 1.5f).ToArray();
            if (kept.Length == loop.P.Length) yield return loop;
            else if (kept.Length > 8) yield return new Loop([.. kept.Select(i => loop.P[i])], [.. kept.Select(i => loop.N[i])]);
        }
    }

    private Vector2 Edge(Vector2 at, Vector2 normal)
    {
        const float Step = 0.25f;
        Span<float> share = stackalloc float[21];       // from 2.5 pixels inside to 2.5 outside
        var paper = _paper((int)at.X, (int)at.Y);
        var ink = Rgb(at - normal * 3f) - paper;
        var full = ink.LengthSquared();
        if (full < 100f) return at;
        for (var i = 0; i < share.Length; i++) share[i] = Vector3.Dot(Rgb(at + normal * ((i - 10) * Step)) - paper, ink) / full;
        // The crossing nearest to where the mask has it.
        for (var k = 0; k < 10; k++)
            foreach (var i in (ReadOnlySpan<int>)[10 + k, 9 - k])
                if (share[i] >= 0.5f && share[i + 1] < 0.5f) return at + normal * ((i - 10 + (share[i] - 0.5f) / (share[i] - share[i + 1])) * Step);
        return at;
    }

    // Between its pixels, whose middles are at a half.
    public Vector3 Rgb(Vector2 at) => Blend(at, Rgb);
    public Vector3 LabAt(Vector2 at) => Blend(at, (x, y) => Lab[y * Wide + x]);

    private Vector3 Blend(Vector2 at, Func<int, int, Vector3> of)
    {
        var (x, y) = (Math.Clamp(at.X - 0.5f, 0f, Wide - 1.001f), Math.Clamp(at.Y - 0.5f, 0f, High - 1.001f));
        var (i, j) = ((int)x, (int)y);
        return Vector3.Lerp(Vector3.Lerp(of(i, j), of(i + 1, j), x - i), Vector3.Lerp(of(i, j + 1), of(i + 1, j + 1), x - i), y - j);
    }
}

public static class Colours
{
    public static Vector3 Lab(Rgba32 c)
    {
        var lab = global::MeshConvert.Colour.SrgbToLab(c.R / 255.0, c.G / 255.0, c.B / 255.0);
        return new Vector3((float)lab.L, (float)lab.A, (float)lab.B);
    }
}
