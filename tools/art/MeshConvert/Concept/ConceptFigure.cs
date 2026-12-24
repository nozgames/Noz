//
//  A character drawn flat from the front, his left and the back at a known scale (README "Concept
//  sheets"): the camera a concept is painted for and laid over. Each pixel keeps its colour (the
//  palette's, under one fixed light) and which part drew it (the body, or a kit's item by
//  its file), so the same drawing answers "where is the crown" as well as "what does he look like".
//

using System.Numerics;
using MeshConvert.Garment;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Concept;

public sealed class ConceptFigure
{
    public List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Colour, int Part)> Tris = [];
    public List<string> Parts = [];         // "body", then each item by its file name without .mesh

    // A mesh, a worn item or a kit (composed: the body without what its items cover, then each
    // item), at rest or posed. Faces never drawn (collision, shot) are left out.
    public static ConceptFigure Load(string path, string? pose = null, string? clip = null, string? palettePath = null)
    {
        var m = MeasureMesh.Load(path, pose, clip, null, drawnOnly: true);
        var palette = Palette.Load(palettePath ?? DefaultPalette());
        var colours = new Dictionary<(string, double), Vector3>();
        Vector3 Colour(string gradient, double tone)
        {
            var key = (gradient, Math.Round(tone, 3));
            if (colours.TryGetValue(key, out var c)) return c;
            Vector3 v;
            try
            {
                var (r, g, b) = global::MeshConvert.Colour.LabToSrgbFit(palette.ColourAt(gradient, tone));
                v = new Vector3((float)r, (float)g, (float)b) * 255;
            }
            catch (Exception e) when (e is ArgumentException or KeyNotFoundException) { v = new Vector3(200, 0, 200); }
            return colours[key] = v;
        }

        // Each source file's faces in the order DrawnSurface numbers them, for their tones.
        var files = new Dictionary<string, List<MeshFace>>(StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var worn = Worn.Read(path);
        if (worn is { IsKit: true })
        {
            var kit = worn.Compose();
            paths[System.IO.Path.GetFileName(kit.Body.Path)] = kit.Body.Path;
            foreach (var item in kit.Items) paths[System.IO.Path.GetFileName(item.Path)] = item.Path;
        }
        List<MeshFace> FacesOf(string file)
        {
            if (files.TryGetValue(file, out var list)) return list;
            var full = paths.TryGetValue(file, out var p) ? p : file.Length == 0 ? path : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, file);
            list = File.Exists(full) ? MeshText.Read(full).Groups.SelectMany(g => g.Faces).ToList() : [];
            return files[file] = list;
        }

        var figure = new ConceptFigure();
        var partOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bodyFile = worn is { IsKit: true } ? System.IO.Path.GetFileName(worn.Compose().Body.Path) : System.IO.Path.GetFileName(path);
        figure.Parts.Add("body");
        partOf[bodyFile] = 0;
        partOf[""] = 0;
        var tris = m.Tris;
        for (var t = 0; t < tris.Length; t++)
        {
            var src = m.Source(t);
            if (!partOf.TryGetValue(src.File, out var part))
            {
                part = figure.Parts.Count;
                figure.Parts.Add(System.IO.Path.GetFileNameWithoutExtension(src.File));
                partOf[src.File] = part;
            }
            var faces = FacesOf(src.File);
            var face = src.Number < faces.Count ? faces[src.Number] : null;
            var tone = face == null ? 0.5 : face.CornerTones is { Length: > 0 } ct ? ct.Average() : face.Tone;
            var gradient = face?.Gradient ?? (m.File.FaceGradients.Count > 0 ? m.File.FaceGradients[0] : "");
            var (a, b, c) = tris[t];
            figure.Tris.Add((m.P[a], m.P[b], m.P[c], Colour(gradient, tone), part));
        }
        return figure;
    }

    public static string DefaultPalette() => Project.Current.Palette;

    // ---- drawing ----

    public static readonly Dictionary<string, float> Azimuth = new() { ["front"] = 0, ["left"] = 90, ["back"] = 180, ["right"] = -90 };

    // The view's picture right and the direction toward the eye (the left view: his left side seen
    // from +x, he faces picture left; the back mirrored).
    public static (Vector3 Right, Vector3 Eye) Camera(string view)
    {
        var a = Azimuth[view] * MathF.PI / 180;
        return (new Vector3(MathF.Cos(a), 0, -MathF.Sin(a)), new Vector3(MathF.Sin(a), 0, MathF.Cos(a)));
    }

    public static readonly Rgb24 Background = new(214, 214, 218);

    // `w` x `h` metres at `px` a metre, the floor `floor` metres up from the bottom edge, the figure
    // scaled by `scale` about its origin. Drawn at twice the size and boxed down; the parts at the
    // final size by each pixel's centre.
    public (Rgb24[] Colour, int[] Part, int W, int H) Draw(string view, float px, float w, float h, float floor, float scale, bool light = true)
    {
        const int ss = 2;
        var k = px * ss;
        int W = (int)MathF.Round(w * k), H = (int)MathF.Round(h * k);
        var col = new Vector3[W * H];
        Array.Fill(col, new Vector3(Background.R, Background.G, Background.B));
        var depth = new float[W * H];
        Array.Fill(depth, float.NegativeInfinity);
        var ids = new int[W * H];
        Array.Fill(ids, -1);
        var (r, e) = Camera(view);
        var lightDir = Vector3.Normalize(r * -0.45f + new Vector3(0, 0.75f, 0) + e * 0.65f);
        foreach (var (a0, b0, c0, colour, part) in Tris)
        {
            Vector3 A = a0 * scale, B = b0 * scale, C = c0 * scale;
            var n = Vector3.Cross(B - A, C - A);
            if (n.LengthSquared() < 1e-20f) continue;
            n = Vector3.Normalize(n);
            var side = Vector3.Dot(n, e) < 0 ? -1 : 1;
            var shade = light ? 0.52f + 0.40f * Math.Clamp(Vector3.Dot(n, lightDir) * side, 0, 1) + 0.13f * Math.Clamp(n.Y * side, -0.6f, 1) : 1;
            var c = Vector3.Clamp(colour * shade, Vector3.Zero, new Vector3(255));
            float X(Vector3 p) => (Vector3.Dot(p, r) + w / 2) * k;
            float Y(Vector3 p) => H - (p.Y + floor) * k;
            float xa = X(A), xb = X(B), xc = X(C), ya = Y(A), yb = Y(B), yc = Y(C);
            float za = Vector3.Dot(A, e), zb = Vector3.Dot(B, e), zc = Vector3.Dot(C, e);
            var area = (xb - xa) * (yc - ya) - (xc - xa) * (yb - ya);
            if (MathF.Abs(area) < 1e-6f) continue;
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(xa, MathF.Min(xb, xc)))), x1 = Math.Min(W - 1, (int)MathF.Ceiling(MathF.Max(xa, MathF.Max(xb, xc))));
            int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ya, MathF.Min(yb, yc)))), y1 = Math.Min(H - 1, (int)MathF.Ceiling(MathF.Max(ya, MathF.Max(yb, yc))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px0 = x + 0.5f, py0 = y + 0.5f;
                    var u = ((xb - px0) * (yc - py0) - (xc - px0) * (yb - py0)) / area;
                    var v = ((xc - px0) * (ya - py0) - (xa - px0) * (yc - py0)) / area;
                    var t = 1 - u - v;
                    if (u < 0 || v < 0 || t < 0) continue;
                    var z = u * za + v * zb + t * zc;
                    var i = y * W + x;
                    if (z <= depth[i]) continue;
                    depth[i] = z;
                    col[i] = c;
                    ids[i] = part;
                }
        }
        int w2 = W / ss, h2 = H / ss;
        var outCol = new Rgb24[w2 * h2];
        var outIds = new int[w2 * h2];
        for (var y = 0; y < h2; y++)
            for (var x = 0; x < w2; x++)
            {
                var sum = Vector3.Zero;
                for (var dy = 0; dy < ss; dy++)
                    for (var dx = 0; dx < ss; dx++) sum += col[(y * ss + dy) * W + x * ss + dx];
                sum /= ss * ss;
                outCol[y * w2 + x] = new Rgb24((byte)MathF.Round(sum.X), (byte)MathF.Round(sum.Y), (byte)MathF.Round(sum.Z));
                outIds[y * w2 + x] = ids[(y * ss + ss / 2) * W + x * ss + ss / 2];
            }
        return (outCol, outIds, w2, h2);
    }
}

// The sheet: front 2.6 m, left 1.52 m, back 2.6 m on one floor line, 3.2 m high, 300 px a
// metre (2016 x 960), the floor 0.20 m up from the bottom; a concept is painted on it at the size
// the character is to be (a chief 1.30 of the body he is built on).
public sealed class ConceptLayout
{
    public float Px = 300, Height = 3.2f, Floor = 0.20f, Scale = 1;
    public (string View, float Width)[] Views = [("front", 2.6f), ("left", 1.52f), ("back", 2.6f)];

    public int W => (int)MathF.Round(Views.Sum(v => v.Width) * Px);
    public int H => (int)MathF.Round(Height * Px);

    // Each view's columns on the sheet.
    public List<(string View, int X0, int X1)> Columns(int width)
    {
        var total = Views.Sum(v => v.Width);
        var o = new List<(string, int, int)>();
        var at = 0f;
        foreach (var (view, w) in Views)
        {
            o.Add((view, (int)MathF.Round(width * at / total), (int)MathF.Round(width * (at + w) / total)));
            at += w;
        }
        return o;
    }

    // A pixel of the sheet to his model space: across (his left in the front view, forward in the
    // left view) and up, in metres, the sheet's scale taken off.
    public (float Across, float Up) ToModel(string view, int x0, int x1, float x, float y, int height)
    {
        var across = (x - (x0 + x1) / 2f) / Px / Scale;
        var up = ((height - y) / Px - Floor) / Scale;
        return (view == "front" ? across : -across, up);
    }

    public (Rgb24[] Colour, int[] Part) Draw(ConceptFigure figure, bool light = true)
    {
        var colour = new Rgb24[W * H];
        var part = new int[W * H];
        var x = 0;
        foreach (var (view, w) in Views)
        {
            var (c, p, vw, vh) = figure.Draw(view, Px, w, Height, Floor, Scale, light);
            for (var y = 0; y < Math.Min(vh, H); y++)
                for (var i = 0; i < vw && x + i < W; i++)
                {
                    colour[y * W + x + i] = c[y * vw + i];
                    part[y * W + x + i] = p[y * vw + i];
                }
            x += vw;
        }
        return (colour, part);
    }
}
