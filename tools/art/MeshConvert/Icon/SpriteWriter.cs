//
//  Writes flat UI icons as NoZ vector sprites (.sprite, docs/SpriteFormat.md) from cubic
//  Bezier outlines.
//
//  The format has one value per segment, `curve`: the segment is the quadratic Bezier whose
//  control point is the chord's midpoint pushed `curve` units along the chord's left normal
//  (-dy, dx)/len, a parabola symmetric about the chord. Each cubic segment is split into as few of
//  those as stay within the tolerance (sprite pixels) of the cubic, measured against the polyline
//  the editor actually tessellates (SpritePath.ComputeSegmentSamples), both ways. Bezier points
//  stay anchors, so corners stay corners.
//
//  Fill: within one path the editor unions every contour, so holes are `operation subtract`
//  paths. Outlines are sorted by nesting depth (even = fill, odd = hole); one path per depth,
//  deepest first in the file, because the editor composites the last path first and a subtract
//  cuts what is below it. The canvas becomes `constrained_size` in the .meta (centred on the
//  pivot); an existing .meta's other sections are kept, a new one gets no workspace position.
//
//  SpriteRaster draws a .sprite white on black for the review
//  sheets: every contour as the editor tessellates it, paths composited last first.
//

using System.Globalization;
using System.Text;
using NoZ;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert.Icon;

public sealed record SpriteStats(int Contours, int Anchors, int Curved, int Holes, double ErrorPx, string Canvas);

public static class SpriteWriter
{
    public const int DefaultPpu = 256;
    public const double MinCurve = 0.0001;      // SpritePath.MinCurve
    private const int Dense = 48;               // samples per fitted piece when measuring

    // ---- geometry ----

    private static int SegmentSamples(double curve, double length)
    {
        if (Math.Abs(curve) < MinCurve) return 0;
        var ratio = Math.Abs(curve) / Math.Max(length, 0.001);
        return Math.Min(Math.Max((int)(ratio * 32) + 4, 4), 16);
    }

    // The points the editor tessellates the segment a -> b into, a and b included.
    public static List<Pt> EditorPolyline(Pt a, Pt b, double curve)
    {
        var d = b - a;
        var length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        var steps = SegmentSamples(curve, length);
        if (steps == 0) return [a, b];
        var n = length > 1e-5 ? new Pt(-d.Y / length, d.X / length) : new Pt(0, 1);
        var control = (a + b) * 0.5 + n * curve;
        var result = new List<Pt>(steps + 2) { a };
        for (var i = 0; i < steps; i++)
        {
            var t = (i + 1) / (double)(steps + 1);
            var u = 1 - t;
            result.Add(a * (u * u) + control * (2 * u * t) + b * (t * t));
        }
        result.Add(b);
        return result;
    }

    private static List<Pt> Densify(List<Pt> line, int per = 8)
    {
        var pts = new List<Pt>(line.Count * per);
        for (var i = 0; i + 1 < line.Count; i++)
            for (var k = 0; k < per; k++)
                pts.Add(line[i] + (line[i + 1] - line[i]) * (k / (double)per));
        pts.Add(line[^1]);
        return pts;
    }

    private static double Error(List<Pt> p, Pt a, Pt b, double cv)
    {
        var line = EditorPolyline(a, b, cv);
        return Math.Max(IconTrace.PolylineDistance(p, line), IconTrace.PolylineDistance(Densify(line), p));
    }

    // Symmetric quadratic for the cubic seg on [ta, tb]: (curve, max error in units). The
    // least-squares curve value, refined toward the minimax one when that misses tol.
    private static (double Curve, double Error) FitPiece(Pt[] seg, double ta, double tb, double tol)
    {
        var p = new List<Pt>(Dense);
        for (var i = 0; i < Dense; i++) p.Add(IconTrace.Cubic(seg[0], seg[1], seg[2], seg[3], ta + (tb - ta) * i / (Dense - 1)));
        Pt a = p[0], b = p[^1];
        var d = b - a;
        var length2 = d.X * d.X + d.Y * d.Y;
        if (length2 < 1e-18) return (0, p.Max(q => Math.Sqrt((q.X - a.X) * (q.X - a.X) + (q.Y - a.Y) * (q.Y - a.Y))));
        var length = Math.Sqrt(length2);
        var n = new Pt(-d.Y / length, d.X / length);
        double gg = 0, gy = 0;
        foreach (var q in p)
        {
            var rel = q - a;
            var u = (rel.X * d.X + rel.Y * d.Y) / length2;
            var y = rel.X * n.X + rel.Y * n.Y;
            var g = 2 * u * (1 - u);
            gg += g * g;
            gy += g * y;
        }
        var c = gg > 1e-18 ? gy / gg : 0.0;
        if (Math.Abs(c) < MinCurve) c = 0;
        double bestC = c, bestE = Error(p, a, b, c);
        if (bestE <= tol) return (bestC, bestE);
        // A few golden-section steps toward the minimax curve value around the least-squares one.
        var span = Math.Max(Math.Max(Math.Abs(c) * 0.25, bestE * 2), 1e-6);
        double lo = c - span, hi = c + span;
        var phi = (Math.Sqrt(5) - 1) / 2;
        double x1 = hi - phi * (hi - lo), x2 = lo + phi * (hi - lo);
        double f1 = Error(p, a, b, x1), f2 = Error(p, a, b, x2);
        for (var i = 0; i < 14; i++)
        {
            if (f1 < f2)
            {
                hi = x2; x2 = x1; f2 = f1;
                x1 = hi - phi * (hi - lo);
                f1 = Error(p, a, b, x1);
            }
            else
            {
                lo = x1; x1 = x2; f1 = f2;
                x2 = lo + phi * (hi - lo);
                f2 = Error(p, a, b, x2);
            }
        }
        foreach (var (cv, ev) in new[] { (x1, f1), (x2, f2) })
            if (ev < bestE) { bestC = cv; bestE = ev; }
        if (Math.Abs(bestC) < MinCurve)
        {
            bestC = 0;
            bestE = Error(p, a, b, 0);
        }
        return (bestC, bestE);
    }

    private static bool IsStraight(Pt[] seg)
    {
        var d = seg[3] - seg[0];
        var length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (length < 1e-12) return true;
        var n = new Pt(-d.Y / length, d.X / length);
        var r1 = seg[1] - seg[0];
        var r2 = seg[2] - seg[0];
        var off = Math.Max(Math.Abs(r1.X * n.X + r1.Y * n.Y), Math.Abs(r2.X * n.X + r2.Y * n.Y));
        var along1 = (r1.X * d.X + r1.Y * d.Y) / (length * length);
        var along2 = (r2.X * d.X + r2.Y * d.Y) / (length * length);
        return off < 1e-9 && along1 is >= -1e-9 and <= 1 + 1e-9 && along2 is >= -1e-9 and <= 1 + 1e-9;
    }

    // [(t start, curve)] covering the cubic, each piece within tol units; the max error.
    private static (List<(double T, double Curve)> Pieces, double Worst) CubicToPieces(Pt[] seg, double tol)
    {
        if (IsStraight(seg)) return ([(0.0, 0.0)], 0.0);
        var pieces = new List<(double, double)>();
        var worst = 0.0;
        var ta = 0.0;
        while (ta < 1.0 - 1e-12)
        {
            var (c, e) = FitPiece(seg, ta, 1.0, tol);
            if (e <= tol)
            {
                pieces.Add((ta, c));
                worst = Math.Max(worst, e);
                break;
            }
            double lo = ta, hi = 1.0;
            (double Mid, double C, double E)? best = null;
            for (var i = 0; i < 18; i++)
            {
                var mid = (lo + hi) / 2;
                (c, e) = FitPiece(seg, ta, mid, tol);
                if (e <= tol) { lo = mid; best = (mid, c, e); }
                else hi = mid;
                if (hi - lo < 1e-4) break;
            }
            if (best == null)
            {
                var mid = ta + (hi - ta) / 2;
                (c, e) = FitPiece(seg, ta, mid, tol);
                best = (mid, c, e);
            }
            pieces.Add((ta, best.Value.C));
            worst = Math.Max(worst, best.Value.E);
            ta = best.Value.Mid;
        }
        return (pieces, worst);
    }

    private static (List<(double X, double Y, double Curve)> Anchors, double Worst) SplineToContour(List<BezierNode> nodes, double tol)
    {
        var anchors = new List<(double, double, double)>();
        var worst = 0.0;
        var count = nodes.Count;
        for (var i = 0; i < count; i++)
        {
            BezierNode a = nodes[i], b = nodes[(i + 1) % count];
            Pt[] seg = [a.Co, a.Hr, b.Hl, b.Co];
            var (pieces, err) = CubicToPieces(seg, tol);
            worst = Math.Max(worst, err);
            foreach (var (t, c) in pieces)
            {
                var pos = IconTrace.Cubic(seg[0], seg[1], seg[2], seg[3], t);
                anchors.Add((pos.X, pos.Y, c));
            }
        }
        // Drop zero-length segments (coincident consecutive anchors).
        var cleaned = new List<(double X, double Y, double Curve)>();
        foreach (var anc in anchors)
        {
            if (cleaned.Count > 0 && Math.Sqrt(Sq(anc.Item1 - cleaned[^1].X) + Sq(anc.Item2 - cleaned[^1].Y)) < 1e-7) continue;
            cleaned.Add(anc);
        }
        if (cleaned.Count > 1 && Math.Sqrt(Sq(cleaned[0].X - cleaned[^1].X) + Sq(cleaned[0].Y - cleaned[^1].Y)) < 1e-7) cleaned.RemoveAt(cleaned.Count - 1);
        return (cleaned, worst);
    }

    private static double Sq(double v) => v * v;

    public static List<Pt> ContourPolygon(IReadOnlyList<(double X, double Y, double Curve)> anchors)
    {
        var pts = new List<Pt>();
        for (var i = 0; i < anchors.Count; i++)
        {
            var (x, y, c) = anchors[i];
            var next = anchors[(i + 1) % anchors.Count];
            var line = EditorPolyline(new Pt(x, y), new Pt(next.X, next.Y), c);
            pts.AddRange(line.Take(line.Count - 1));
        }
        return pts;
    }

    private static bool PointInPolygon(Pt pt, List<Pt> poly)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            double xi = poly[i].X, yi = poly[i].Y, xj = poly[j].X, yj = poly[j].Y;
            if ((yi > pt.Y) != (yj > pt.Y))
            {
                var den = yj - yi == 0 ? 1e-30 : yj - yi;
                if (pt.X < (xj - xi) * (pt.Y - yi) / den + xi) inside = !inside;
            }
        }
        return inside;
    }

    private static List<int> NestingDepths(List<List<Pt>> polygons)
    {
        var depths = new List<int>();
        for (var i = 0; i < polygons.Count; i++)
        {
            var poly = polygons[i];
            var probeCount = Math.Min(poly.Count, 7);
            var probes = new List<Pt>();
            for (var k = 0; k < probeCount; k++)
                probes.Add(poly[(int)(probeCount == 1 ? 0 : k * (poly.Count - 1) / (double)(probeCount - 1))]);
            var depth = 0;
            for (var j = 0; j < polygons.Count; j++)
            {
                if (i == j) continue;
                var inside = probes.Count(p => PointInPolygon(p, polygons[j]));
                if (inside * 2 > probes.Count) depth++;
            }
            depths.Add(depth);
        }
        return depths;
    }

    // ---- writing ----

    // A number as the editor writes it: the shortest plain decimal that reads back to the same float.
    public static string Fmt(double v) => KdlValue.FormatFloat((float)v);

    private static List<string> KeptMetaSections(string metaPath, string replaced)
    {
        var kept = new List<string>();
        if (!File.Exists(metaPath)) return kept;
        string? section = null;
        foreach (var line in File.ReadAllText(metaPath).TrimStart('﻿').Replace("\r\n", "\n").Split('\n'))
        {
            var stripped = line.Trim();
            if (stripped.StartsWith('[') && stripped.EndsWith(']'))
            {
                section = stripped[1..^1];
                if (section != replaced) kept.Add("");
            }
            if (section != null && section != replaced && stripped.Length > 0) kept.Add(line);
        }
        return kept;
    }

    // splines: Bezier outlines in units, y up, origin = the pivot. Writes the .sprite and its .meta.
    public static SpriteStats Write(string spritePath, List<List<BezierNode>> splines, (double W, double H) canvasUnits, int ppu = DefaultPpu, double tolerancePx = 0.1)
    {
        var tol = tolerancePx / ppu;
        var contours = new List<List<(double X, double Y, double Curve)>>();
        var worst = 0.0;
        foreach (var nodes in splines)
        {
            if (nodes.Count < 2) continue;
            // y up -> the sprite's y down.
            var flipped = nodes.Select(n => new BezierNode { Co = new Pt(n.Co.X, -n.Co.Y), Hl = new Pt(n.Hl.X, -n.Hl.Y), Hr = new Pt(n.Hr.X, -n.Hr.Y) }).ToList();
            var (anchors, err) = SplineToContour(flipped, tol);
            if (anchors.Count >= 2)
            {
                contours.Add(anchors);
                worst = Math.Max(worst, err);
            }
        }
        if (contours.Count == 0) throw new InvalidDataException($"{spritePath}: no closed outlines to fill");
        var polygons = contours.Select(ContourPolygon).ToList();
        var depths = NestingDepths(polygons);

        var sb = new StringBuilder("version 1\n");
        foreach (var depth in depths.Distinct().OrderByDescending(d => d))
        {
            sb.Append($"path {(depth % 2 == 1 ? "hole" : "fill")}{(depth > 1 ? (depth / 2).ToString(CultureInfo.InvariantCulture) : "")} {{\n");
            if (depth % 2 == 1) sb.Append("    operation subtract\n");
            sb.Append("    fill \"#FFFFFF\"\n");
            for (var c = 0; c < contours.Count; c++)
            {
                if (depths[c] != depth) continue;
                sb.Append("    contour {\n");
                foreach (var (x, y, curve) in contours[c])
                    sb.Append($"        a {Fmt(x)} {Fmt(y)}{(Math.Abs(curve) >= MinCurve ? " " + Fmt(curve) : "")}\n");
                sb.Append("    }\n");
            }
            sb.Append("}\n");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(spritePath))!);
        File.WriteAllText(spritePath, sb.ToString());

        var width = Math.Max(1, (int)Math.Round(canvasUnits.W * ppu, MidpointRounding.ToEven));
        var height = Math.Max(1, (int)Math.Round(canvasUnits.H * ppu, MidpointRounding.ToEven));
        var meta = new List<string> { "[sprite]", $"constrained_size = {width}x{height}" };
        if (ppu != DefaultPpu) meta.Add($"ppu = {ppu}");
        var metaPath = spritePath + ".meta";
        meta.AddRange(KeptMetaSections(metaPath, "sprite"));
        File.WriteAllText(metaPath, string.Join("\n", meta) + "\n");
        return new SpriteStats(contours.Count, contours.Sum(c => c.Count), contours.Sum(c => c.Count(a => Math.Abs(a.Curve) >= MinCurve)),
            depths.Count(d => d % 2 == 1), worst * ppu, $"{width}x{height}");
    }
}

public static class SpriteRaster
{
    // [(operation, contours)] in file order; points in sprite units (y down).
    public static List<(string Op, List<List<Pt>> Polygons)> Read(string path)
    {
        var document = KdlDocument.Parse(File.ReadAllText(path), path);
        var result = new List<(string, List<List<Pt>>)>();
        void Paths(IEnumerable<KdlNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Name == "group") { Paths(node.Children ?? []); continue; }
                if (node.Name != "path") continue;
                var op = "fill";
                var polygons = new List<List<Pt>>();
                foreach (var child in node.Children ?? [])
                {
                    if (child.Name == "operation") op = child.GetString(0) ?? "fill";
                    if (child.Name != "contour") continue;
                    var anchors = (child.Children ?? []).Where(a => a.Name == "a")
                        .Select(a => ((double)a.GetFloat(0), (double)a.GetFloat(1), a.ArgCount > 2 ? (double)a.GetFloat(2) : 0.0)).ToList();
                    if (anchors.Count >= 2) polygons.Add(SpriteWriter.ContourPolygon(anchors));
                }
                result.Add((op, polygons));
            }
        }
        Paths(document.Nodes);
        return result;
    }

    public static (int W, int H, int Ppu) ReadCanvas(string sprite)
    {
        int w = 256, h = 256, ppu = SpriteWriter.DefaultPpu;
        var meta = sprite + ".meta";
        if (File.Exists(meta))
        {
            foreach (var raw in File.ReadAllLines(meta))
            {
                var line = raw.Trim();
                var eq = line.IndexOf('=');
                if (eq < 0) continue;
                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim();
                if (key == "constrained_size" && value.Split('x') is [var a, var b] && int.TryParse(a, out var pw) && int.TryParse(b, out var ph)) (w, h) = (pw, ph);
                if (key == "ppu" && int.TryParse(value, out var p)) ppu = p;
            }
        }
        return (w, h, ppu);
    }

    // White on black at `size` px on the canvas' longer side, 4x supersampled (even-odd per
    // contour as PIL's polygon fill, the paths composited last first).
    public static (int W, int H) Render(string sprite, string png, int size)
    {
        var (w, h, ppu) = ReadCanvas(sprite);
        var paths = Read(sprite);
        const int ss = 4;
        var scale = size / (double)Math.Max(w, h);
        int W = (int)Math.Round(w * scale, MidpointRounding.ToEven), H = (int)Math.Round(h * scale, MidpointRounding.ToEven);
        int SW = W * ss, SH = H * ss;
        var buffer = new byte[SW * SH];
        var k = ppu * scale * ss;
        for (var pi = paths.Count - 1; pi >= 0; pi--)
        {
            var (op, polygons) = paths[pi];
            var value = op == "subtract" ? (byte)0 : (byte)255;
            foreach (var poly in polygons)
                FillPolygon(buffer, SW, SH, poly.Select(p => new Pt(p.X * k + SW / 2.0, p.Y * k + SH / 2.0)).ToList(), value);
        }
        using var big = Image.LoadPixelData<L8>(buffer, SW, SH);
        big.Mutate(c => c.Resize(W, H, KnownResamplers.Lanczos3));
        big.SaveAsPng(png);
        return (W, H);
    }

    // Even-odd scanline fill at pixel centres.
    private static void FillPolygon(byte[] buffer, int w, int h, List<Pt> poly, byte value)
    {
        var xs = new List<double>();
        for (var y = 0; y < h; y++)
        {
            var cy = y + 0.5;
            xs.Clear();
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                Pt a = poly[j], b = poly[i];
                if ((a.Y > cy) == (b.Y > cy)) continue;
                xs.Add(a.X + (cy - a.Y) * (b.X - a.X) / (b.Y - a.Y));
            }
            xs.Sort();
            for (var i = 0; i + 1 < xs.Count; i += 2)
            {
                var x0 = Math.Max(0, (int)Math.Ceiling(xs[i] - 0.5));
                var x1 = Math.Min(w - 1, (int)Math.Floor(xs[i + 1] - 0.5));
                for (var x = x0; x <= x1; x++) buffer[y * w + x] = value;
            }
        }
    }
}
