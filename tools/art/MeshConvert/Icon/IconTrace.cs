//
//  A white-on-transparent (or white-on-black) icon PNG to a NoZ vector sprite (.sprite).
//
//    MeshConvert icon <icon.png> <name|out.sprite> [--pixels 256 | --pixels 512x238] [--ppu 256]
//        [--tolerance 0.5] [--alphamax 1.0] [--turdsize 16] [--simplify 0.25] [--fit 0.1] [--dir <folder>]
//
//  The alpha channel (luminance when the PNG has none) is thresholded at 50 %, sources smaller
//  than 1024 px upscaled first so the outline is smooth, then traced (OutlineTracer.cs). Each traced
//  outline becomes Bezier points: the tracer's corners stay corners (VECTOR handles), the midpoints
//  it puts on every straight edge go, smooth joins get ALIGNED handles; runs of smooth points
//  are merged while the outline moves less than --simplify sprite pixels (least-squares handle
//  lengths along the kept tangents). SpriteWriter.cs then writes the format's segments.
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert.Icon;

public enum Handle { Free, Vector, Aligned }

public sealed class BezierNode
{
    public Pt Co, Hl, Hr;
    public Handle Lt = Handle.Free, Rt = Handle.Free;
}

public sealed class IconOptions
{
    public string? Pixels;
    public int Ppu = SpriteWriter.DefaultPpu;
    public double Tolerance = 0.5;
    public double AlphaMax = 1.0;
    public int TurdSize = 16;
    public double Simplify = 0.25;
    public double Fit = 0.1;
}

public static class IconTrace
{
    public const int TraceSize = 1024;    // sources smaller than this are upscaled before thresholding

    public static (bool[] Mask, int W, int H, int Up) LoadMask(string path)
    {
        using var image = Image.Load<Rgba32>(path);
        // PIL's bands: an alpha channel only for RGBA / LA colour types.
        var info = Image.Identify(path);
        var colorType = info.Metadata.GetPngMetadata().ColorType;
        var hasAlpha = colorType is SixLabors.ImageSharp.Formats.Png.PngColorType.RgbWithAlpha or SixLabors.ImageSharp.Formats.Png.PngColorType.GrayscaleWithAlpha
                       || (info.Metadata.DecodedImageFormat?.Name != "PNG" && info.PixelType.AlphaRepresentation is { } a && a != PixelAlphaRepresentation.None);
        int w = image.Width, h = image.Height;
        var up = Math.Max(1, (int)Math.Ceiling(TraceSize / (double)Math.Max(w, h)));
        // The channel as an 8-bit grey image (PIL's "A" or "L"), upscaled with Lanczos when small.
        using var channel = new Image<L8>(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var p = image[x, y];
                // PIL's L: ITU-R 601-2 luma, rounded.
                var v = hasAlpha ? p.A : (byte)Math.Clamp((int)Math.Round((p.R * 299 + p.G * 587 + p.B * 114) / 1000.0), 0, 255);
                channel[x, y] = new L8(v);
            }
        if (up > 1) channel.Mutate(c => c.Resize(w * up, h * up, KnownResamplers.Lanczos3));
        var mask = new bool[channel.Width * channel.Height];
        for (var y = 0; y < channel.Height; y++)
            for (var x = 0; x < channel.Width; x++)
                mask[y * channel.Width + x] = channel[x, y].PackedValue > 127;
        return (mask, w, h, up);
    }

    public static (int W, int H) ParsePixels(string? text, int srcW, int srcH)
    {
        if (text == null)
        {
            var scale = 256.0 / Math.Max(srcW, srcH);
            return ((int)Math.Round(srcW * scale, MidpointRounding.ToEven), (int)Math.Round(srcH * scale, MidpointRounding.ToEven));
        }
        if (text.Contains('x', StringComparison.OrdinalIgnoreCase))
        {
            var parts = text.ToLowerInvariant().Split('x');
            return (int.Parse(parts[0]), int.Parse(parts[1]));
        }
        var n = int.Parse(text);
        var s = n / (double)Math.Max(srcW, srcH);
        return ((int)Math.Round(srcW * s, MidpointRounding.ToEven), (int)Math.Round(srcH * s, MidpointRounding.ToEven));
    }

    // Traces png into sprite (+ .meta). Returns the writer's stats and the Bezier point count.
    public static (SpriteStats Stats, int Points, int W, int H) Run(string png, string sprite, IconOptions o)
    {
        var (mask, srcW, srcH, up) = LoadMask(png);
        var (pxW, pxH) = ParsePixels(o.Pixels, srcW, srcH);
        var canvas = (pxW / (double)o.Ppu, pxH / (double)o.Ppu);
        double sx = canvas.Item1 / (srcW * up), sy = canvas.Item2 / (srcH * up);
        // Traced pixels (y down) -> units around the canvas centre (y up, as the writer takes).
        Pt Transform(Pt p) => new((p.X - srcW * up / 2.0) * sx, (srcH * up / 2.0 - p.Y) * sy);

        var traced = OutlineTracer.Trace(mask, srcW * up, srcH * up, o.TurdSize * up * up, o.AlphaMax, o.Tolerance);
        var splines = new List<List<BezierNode>>();
        foreach (var curve in traced)
        {
            var nodes = Simplify(ToNodes(curve), o.Simplify * srcW * up / pxW);
            foreach (var n in nodes)
            {
                n.Co = Transform(n.Co);
                n.Hl = Transform(n.Hl);
                n.Hr = Transform(n.Hr);
            }
            splines.Add(nodes);
        }
        if (splines.Count == 0) throw new InvalidDataException($"{png}: nothing to trace (no opaque pixels)");
        var stats = SpriteWriter.Write(sprite, splines, canvas, o.Ppu, o.Fit);
        return (stats, splines.Sum(s => s.Count), pxW, pxH);
    }

    // ---- traced segments -> Bezier points ----

    private static Pt Lerp(Pt a, Pt b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

    public static List<BezierNode> ToNodes(TraceCurve curve)
    {
        var start = curve.Start;
        var nodes = new List<BezierNode> { new() { Co = start, Hl = start, Hr = start } };
        var current = start;
        foreach (var seg in curve.Segments)
        {
            var end = seg.End;
            if (seg.Corner)
            {
                var corner = seg.C2;
                nodes[^1].Hr = Lerp(current, corner, 1 / 3.0);
                nodes[^1].Rt = Handle.Vector;
                nodes.Add(new BezierNode { Co = corner, Hl = Lerp(corner, current, 1 / 3.0), Hr = Lerp(corner, end, 1 / 3.0), Lt = Handle.Vector, Rt = Handle.Vector });
                nodes.Add(new BezierNode { Co = end, Hl = Lerp(end, corner, 1 / 3.0), Hr = end, Lt = Handle.Vector, Rt = Handle.Free });
            }
            else
            {
                nodes[^1].Hr = seg.C1;
                nodes.Add(new BezierNode { Co = end, Hl = seg.C2, Hr = end });
            }
            current = end;
        }

        // Closed: the last node is the start point again.
        var last = nodes[^1];
        nodes.RemoveAt(nodes.Count - 1);
        nodes[0].Hl = last.Hl;
        nodes[0].Lt = last.Lt;

        // The tracer splits every straight edge at its midpoint; drop those points so a straight edge
        // is one segment between its two corners.
        var sin2 = Math.Sin(2 * Math.PI / 180);
        var i = 0;
        while (nodes.Count > 3 && i < nodes.Count)
        {
            var node = nodes[i];
            var prev = nodes[(i - 1 + nodes.Count) % nodes.Count];
            var next = nodes[(i + 1) % nodes.Count];
            if (node.Lt == Handle.Vector && node.Rt == Handle.Vector)
            {
                double ax = node.Co.X - prev.Co.X, ay = node.Co.Y - prev.Co.Y;
                double bx = next.Co.X - node.Co.X, by = next.Co.Y - node.Co.Y;
                double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
                if (la > 1e-9 && lb > 1e-9 && Math.Abs(ax * by - ay * bx) / (la * lb) < sin2 && ax * bx + ay * by > 0)
                {
                    nodes.RemoveAt(i);
                    continue;
                }
            }
            i++;
        }

        var cos8 = Math.Cos(8 * Math.PI / 180);
        foreach (var node in nodes)
        {
            // Smooth joins (the tracer's are tangent-continuous) keep their handles aligned when edited.
            if (node.Lt == Handle.Vector || node.Rt == Handle.Vector) continue;
            double ax = node.Co.X - node.Hl.X, ay = node.Co.Y - node.Hl.Y;
            double bx = node.Hr.X - node.Co.X, by = node.Hr.Y - node.Co.Y;
            double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
            if (la > 1e-9 && lb > 1e-9 && (ax * bx + ay * by) / (la * lb) > cos8)
                node.Lt = node.Rt = Handle.Aligned;
        }
        return nodes;
    }

    // ---- simplification ----

    public static Pt Cubic(Pt p0, Pt p1, Pt p2, Pt p3, double t)
    {
        var u = 1 - t;
        return p0 * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + p3 * (t * t * t);
    }

    private static List<Pt> SegmentPoints(BezierNode a, BezierNode b, int samples = 24)
    {
        var pts = new List<Pt>(samples);
        for (var s = 0; s < samples; s++) pts.Add(Cubic(a.Co, a.Hr, b.Hl, b.Co, s / (double)(samples - 1)));
        return pts;
    }

    // Largest distance from points to the polyline through line's points.
    public static double PolylineDistance(IReadOnlyList<Pt> points, IReadOnlyList<Pt> line)
    {
        var worst = 0.0;
        foreach (var p in points)
        {
            var best = double.MaxValue;
            for (var i = 0; i + 1 < line.Count; i++)
            {
                var a = line[i];
                var ab = line[i + 1] - a;
                var len2 = Math.Max(ab.X * ab.X + ab.Y * ab.Y, 1e-12);
                var t = Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / len2, 0, 1);
                double dx = p.X - (a.X + ab.X * t), dy = p.Y - (a.Y + ab.Y * t);
                best = Math.Min(best, dx * dx + dy * dy);
            }
            worst = Math.Max(worst, best);
        }
        return Math.Sqrt(worst);
    }

    private static Pt? Unit(Pt v)
    {
        var n = Math.Sqrt(v.X * v.X + v.Y * v.Y);
        return n > 1e-9 ? new Pt(v.X / n, v.Y / n) : null;
    }

    private static double Dot(Pt a, Pt b) => a.X * b.X + a.Y * b.Y;

    // Schneider's least-squares handle lengths along fixed end tangents, chord-length parameters,
    // three Newton steps on the parameters.
    public static (Pt H1, Pt H2)? FitCubic(List<Pt> points, Pt p0, Pt p3, Pt t1, Pt t2)
    {
        var n = points.Count;
        var u = new double[n];
        for (var i = 1; i < n; i++) u[i] = u[i - 1] + Math.Sqrt(Dot(points[i] - points[i - 1], points[i] - points[i - 1]));
        if (u[^1] <= 1e-9) return null;
        var total = u[^1];
        for (var i = 0; i < n; i++) u[i] /= total;
        Pt h1 = p0, h2 = p3;
        var chord = Math.Sqrt(Dot(p3 - p0, p3 - p0));
        for (var iter = 0; iter < 3; iter++)
        {
            double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
            for (var i = 0; i < n; i++)
            {
                var v = u[i];
                double b0 = (1 - v) * (1 - v) * (1 - v), b1 = 3 * v * (1 - v) * (1 - v), b2 = 3 * v * v * (1 - v), b3 = v * v * v;
                var a1 = t1 * b1;
                var a2 = t2 * b2;
                c00 += Dot(a1, a1);
                c01 += Dot(a1, a2);
                c11 += Dot(a2, a2);
                var rest = points[i] - p0 * (b0 + b1) - p3 * (b2 + b3);
                x0 += Dot(a1, rest);
                x1 += Dot(a2, rest);
            }
            var det = c00 * c11 - c01 * c01;
            double l1, l2;
            if (Math.Abs(det) < 1e-12) l1 = l2 = chord / 3;
            else
            {
                l1 = (x0 * c11 - x1 * c01) / det;
                l2 = (c00 * x1 - c01 * x0) / det;
            }
            if (l1 < chord * 1e-3 || l2 < chord * 1e-3) l1 = l2 = chord / 3;
            h1 = p0 + t1 * l1;
            h2 = p3 + t2 * l2;
            // Newton step on the parameters toward the closest points.
            var next = new double[n];
            for (var i = 0; i < n; i++)
            {
                var v = u[i];
                var q = Cubic(p0, h1, h2, p3, v);
                var q1 = (h1 - p0) * (3 * (1 - v) * (1 - v)) + (h2 - h1) * (6 * (1 - v) * v) + (p3 - h2) * (3 * v * v);
                var q2 = (h2 - h1 * 2 + p0) * (6 * (1 - v)) + (p3 - h2 * 2 + h1) * (6 * v);
                var num = Dot(q - points[i], q1);
                var den = Dot(q1, q1) + Dot(q - points[i], q2);
                next[i] = Math.Clamp(v - (Math.Abs(den) > 1e-12 ? num / den : 0), 0, 1);
            }
            next[0] = 0;
            next[^1] = 1;
            u = next;
        }
        return (h1, h2);
    }

    // Merges runs of smooth (ALIGNED) points into as few cubics as stay within tolerance pixels of
    // the traced outline. Corners and the tangent directions at kept points are unchanged.
    public static List<BezierNode> Simplify(List<BezierNode> nodes, double tolerance)
    {
        if (nodes.Count < 3) return nodes;
        var count = nodes.Count;
        var breaks = Enumerable.Range(0, count).Where(i => nodes[i].Lt != Handle.Aligned || nodes[i].Rt != Handle.Aligned).ToList();
        if (breaks.Count == 0) breaks.Add(0);
        var keep = new HashSet<int>(breaks);
        var handles = new Dictionary<(int, int), (Pt, Pt)>();
        for (var bi = 0; bi < breaks.Count; bi++)
        {
            var start = breaks[bi];
            var stop = breaks[(bi + 1) % breaks.Count];
            var run = new List<int>();
            var k = start;
            while (true)
            {
                run.Add(k);
                if (run.Count > 1 && k == stop) break;
                k = (k + 1) % count;
            }
            var i = 0;
            while (i < run.Count - 1)
            {
                var best = i + 1;
                for (var j = i + 2; j < run.Count; j++)
                {
                    var a = nodes[run[i]];
                    var b = nodes[run[j]];
                    var original = new List<Pt>();
                    for (var m = i; m < j; m++) original.AddRange(SegmentPoints(nodes[run[m]], nodes[run[m + 1]]));
                    var t1 = Unit(a.Hr - a.Co);
                    var t2 = Unit(b.Hl - b.Co);
                    if (t1 == null || t2 == null) break;
                    var fit = FitCubic(original, a.Co, b.Co, t1.Value, t2.Value);
                    if (fit == null) break;
                    var samples = 8 * (j - i) + 16;
                    var curve = new List<Pt>(samples);
                    for (var s = 0; s < samples; s++) curve.Add(Cubic(a.Co, fit.Value.H1, fit.Value.H2, b.Co, s / (double)(samples - 1)));
                    if (PolylineDistance(original, curve) > tolerance || PolylineDistance(curve, original) > tolerance) break;
                    best = j;
                    handles[(run[i], run[j])] = fit.Value;
                }
                if (best > i + 1)
                {
                    var (h1, h2) = handles[(run[i], run[best])];
                    nodes[run[i]].Hr = h1;
                    nodes[run[best]].Hl = h2;
                }
                keep.Add(run[best]);
                i = best;
            }
        }
        return keep.OrderBy(x => x).Select(x => nodes[x]).ToList();
    }
}
