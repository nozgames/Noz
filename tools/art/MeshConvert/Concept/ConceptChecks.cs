//
//  A concept laid on our body (README "Concept sheets").
//
//  over:  the painted figure against our sheet, view by view: the skin both show (the body's own
//         colour), the shift that lays the concept's best on ours, and how much of
//         the concept's skin then lies on ours.
//  parts: a part map (one flat colour a piece, the legend's) read piece by piece: each piece's box
//         per view in metres of our body, and the concept's colour under it as the nearest palette
//         gradient and tone.
//  diff:  our mesh's own parts (the body, each item) drawn on the sheet against the part map: the
//         figure's outline and each piece's overlap per view.
//

using MeshConvert.Garment;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert.Concept;

public sealed class Picture
{
    public int W, H;
    public Rgb24[] Px = [];

    public Rgb24 this[int x, int y] => Px[y * W + x];

    // A picture read and laid on the sheet's size (a concept smoothly, a part map by nearest pixel,
    // so its flat colours stay flat).
    public static Picture Load(string path, int w, int h, bool nearest)
    {
        if (!File.Exists(path)) throw new ArgumentException($"no {path}");
        using var image = Image.Load<Rgb24>(path);
        var size = (image.Width, image.Height);
        if (image.Width != w || image.Height != h) image.Mutate(c => c.Resize(w, h, nearest ? KnownResamplers.NearestNeighbor : KnownResamplers.Lanczos3));
        var p = new Picture { W = w, H = h, Px = new Rgb24[w * h], Source = size };
        image.CopyPixelDataTo(p.Px);
        return p;
    }

    public (int W, int H) Source;

    public static Picture Of(Rgb24[] px, int w, int h) => new() { W = w, H = h, Px = px, Source = (w, h) };

    public void Save(string path, int longest = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var image = Image.LoadPixelData<Rgb24>(Px, W, H);
        if (longest > 0 && Math.Max(W, H) > longest)
        {
            var s = (double)longest / Math.Max(W, H);
            image.Mutate(c => c.Resize((int)Math.Round(W * s), (int)Math.Round(H * s), KnownResamplers.Box));
        }
        image.SaveAsPng(path);
    }

    // Pictures one under the other, each with a label line over it.
    public static Picture Stack(IReadOnlyList<(string Label, Picture Picture)> rows)
    {
        const int line = 36;
        int Line(string label) => label.Length > 0 ? line : 0;
        var w = rows.Max(r => r.Picture.W);
        var h = rows.Sum(r => r.Picture.H + Line(r.Label));
        var canvas = new AutoRig.Canvas(w, h, new Rgba32(24, 24, 28));
        var y = 0;
        foreach (var (label, p) in rows)
        {
            if (label.Length > 0) canvas.Text(8, y + 6, label, new Rgba32(235, 235, 235), 4);
            y += Line(label);
            for (var j = 0; j < p.H; j++)
                for (var i = 0; i < p.W; i++)
                {
                    var c = p[i, j];
                    canvas.Pixels[(y + j) * w + i] = new Rgba32(c.R, c.G, c.B);
                }
            y += p.H;
        }
        var o = new Picture { W = w, H = h, Px = new Rgb24[w * h], Source = (w, h) };
        for (var i = 0; i < o.Px.Length; i++) o.Px[i] = new Rgb24(canvas.Pixels[i].R, canvas.Pixels[i].G, canvas.Pixels[i].B);
        return o;
    }
}

public sealed class Mask(int w, int h)
{
    public readonly int W = w, H = h;
    public readonly bool[] On = new bool[w * h];

    public bool this[int x, int y] { get => On[y * W + x]; set => On[y * W + x] = value; }
    public int Count => On.Count(b => b);

    public static Mask Where(int w, int h, Func<int, int, bool> test)
    {
        var m = new Mask(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) m[x, y] = test(x, y);
        return m;
    }

    // Rows and columns with more than two pixels on; null: none.
    public (int X0, int Y0, int X1, int Y1)? Box(int x0 = 0, int x1 = -1)
    {
        if (x1 < 0) x1 = W;
        int bx0 = int.MaxValue, bx1 = -1, by0 = int.MaxValue, by1 = -1;
        for (var y = 0; y < H; y++)
        {
            var n = 0;
            for (var x = x0; x < x1; x++) if (this[x, y]) n++;
            if (n > 2) { by0 = Math.Min(by0, y); by1 = y; }
        }
        for (var x = x0; x < x1; x++)
        {
            var n = 0;
            for (var y = 0; y < H; y++) if (this[x, y]) n++;
            if (n > 2) { bx0 = Math.Min(bx0, x); bx1 = x; }
        }
        return bx1 < 0 || by1 < 0 ? null : (bx0, by0, bx1, by1);
    }

    public static float Iou(Mask a, Mask b, int x0, int x1, int dx = 0, int dy = 0, int step = 1)
    {
        long both = 0, either = 0;
        for (var y = 0; y < a.H; y += step)
            for (var x = x0; x < x1; x += step)
            {
                var p = a[x, y];
                int bx = x - dx, by = y - dy;
                var q = bx >= x0 && bx < x1 && by >= 0 && by < b.H && b[bx, by];
                if (p && q) both++;
                if (p || q) either++;
            }
        return either == 0 ? 0 : (float)both / either;
    }
}

public static class ConceptChecks
{
    // The figure: far from the picture's own background (the median of its view's top rows and
    // left columns).
    public static Mask Figure(Picture p, int x0, int x1, Mask? into = null)
    {
        var m = into ?? new Mask(p.W, p.H);
        var samples = new List<Rgb24>();
        for (var y = 0; y < Math.Min(12, p.H); y++) for (var x = x0; x < x1; x++) samples.Add(p[x, y]);
        for (var y = 0; y < p.H; y++) for (var x = x0; x < Math.Min(x0 + 6, x1); x++) samples.Add(p[x, y]);
        byte Median(Func<Rgb24, byte> of) { var v = samples.Select(of).OrderBy(b => b).ToList(); return v[v.Count / 2]; }
        var bg = new Rgb24(Median(c => c.R), Median(c => c.G), Median(c => c.B));
        for (var y = 0; y < p.H; y++)
            for (var x = x0; x < x1; x++)
            {
                var c = p[x, y];
                m[x, y] = Math.Max(Math.Abs(c.R - bg.R), Math.Max(Math.Abs(c.G - bg.G), Math.Abs(c.B - bg.B))) > 22;
            }
        return m;
    }

    // A green skin: green over red and blue.
    public static bool Green(Rgb24 c) => c.G > c.R * 1.06 && c.G > c.B * 1.5 && c.G > 40;

    public sealed record ViewOver(string View, float Kept, int Dx, int Dy, float ShiftCm, int FeetOurs, int FeetConcept, int SkinOurs, int SkinConcept);

    // How the concept lies on our sheet, view by view.
    public static List<ViewOver> Over(Picture ours, Picture concept, ConceptLayout layout, Func<Rgb24, bool> skin)
    {
        var o = new List<ViewOver>();
        var gb = Mask.Where(ours.W, ours.H, (x, y) => skin(ours[x, y]));
        var gc = Mask.Where(concept.W, concept.H, (x, y) => skin(concept[x, y]));
        foreach (var (view, x0, x1) in layout.Columns(ours.W))
        {
            // The shift (2 px steps, 12 px at most) that lays the concept's skin best on ours.
            (float Iou, int Dx, int Dy) best = (-1, 0, 0);
            for (var dy = -12; dy <= 12; dy += 2)
                for (var dx = -12; dx <= 12; dx += 2)
                {
                    var v = Mask.Iou(gb, gc, x0, x1, dx, dy, 3);
                    if (v > best.Iou) best = (v, dx, dy);
                }
            long kept = 0, all = 0;
            for (var y = 0; y < ours.H; y++)
                for (var x = x0; x < x1; x++)
                {
                    int cx = x - best.Dx, cy = y - best.Dy;
                    if (cx < x0 || cx >= x1 || cy < 0 || cy >= ours.H || !gc[cx, cy]) continue;
                    all++;
                    if (gb[x, y]) kept++;
                }
            var fb = Figure(ours, x0, x1).Box(x0, x1);
            var fc = Figure(concept, x0, x1).Box(x0, x1);
            int Count(Mask m) { var n = 0; for (var y = 0; y < m.H; y++) for (var x = x0; x < x1; x++) if (m[x, y]) n++; return n; }
            o.Add(new(view, all == 0 ? 0 : (float)kept / all, best.Dx, best.Dy, MathF.Sqrt(best.Dx * best.Dx + best.Dy * best.Dy) / (layout.Px / 100),
                fb?.Y1 ?? -1, fc?.Y1 ?? -1, Count(gb), Count(gc)));
        }
        return o;
    }

    // ---- part maps ----

    // The legend: a piece a flat colour, white the background.
    public static readonly (string Name, Rgb24 Colour)[] DefaultLegend =
    [
        ("bg", new(255, 255, 255)), ("crown", new(255, 255, 0)), ("pauldron", new(255, 0, 0)), ("pelt", new(0, 0, 255)),
        ("cuirass", new(0, 255, 255)), ("skirt", new(255, 0, 255)), ("cape", new(255, 128, 0)), ("bracers", new(128, 64, 0)),
        ("horn", new(255, 192, 192)), ("skin", new(0, 255, 0)), ("trousers", new(64, 64, 64)), ("boots", new(128, 0, 128)),
    ];

    // `name=#rrggbb,...` (the background named bg), or a file of such lines.
    public static (string Name, Rgb24 Colour)[] Legend(string? spec)
    {
        if (spec == null) return DefaultLegend;
        var text = File.Exists(spec) ? File.ReadAllText(spec) : spec;
        var o = new List<(string, Rgb24)>();
        foreach (var entry in text.Split([',', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var bits = entry.Split('=');
            if (bits.Length != 2 || !bits[1].StartsWith('#') || bits[1].Length != 7) throw new ArgumentException($"--legend {entry}: name=#rrggbb");
            var (r, g, b) = Colour.HexToSrgb(bits[1]);
            o.Add((bits[0].Trim(), new Rgb24((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255))));
        }
        if (!o.Any(e => e.Item1 == "bg")) o.Insert(0, ("bg", new Rgb24(255, 255, 255)));
        return [.. o];
    }

    // Each pixel of a part map as its nearest legend colour.
    public static int[] Labels(Picture map, (string Name, Rgb24 Colour)[] legend)
    {
        var o = new int[map.Px.Length];
        for (var i = 0; i < o.Length; i++)
        {
            var c = map.Px[i];
            var best = (0, int.MaxValue);
            for (var k = 0; k < legend.Length; k++)
            {
                var l = legend[k].Colour;
                var d = Math.Abs(c.R - l.R) + Math.Abs(c.G - l.G) + Math.Abs(c.B - l.B);
                if (d < best.Item2) best = (k, d);
            }
            o[i] = best.Item1;
        }
        return o;
    }

    public sealed record PieceView(string View, float Across0, float Across1, float Up0, float Up1, int Pixels);
    public sealed record Piece(string Name, List<PieceView> Views, string Gradient, double Tone, double DeltaE, string Hex);

    // Each piece's box per view in metres of our body, and the concept's colour under it.
    public static List<Piece> Parts(Picture map, Picture? concept, ConceptLayout layout, (string Name, Rgb24 Colour)[] legend, Palette palette)
    {
        var labels = Labels(map, legend);
        var o = new List<Piece>();
        var swatches = Swatches(palette);
        for (var k = 0; k < legend.Length; k++)
        {
            if (legend[k].Name == "bg") continue;
            var views = new List<PieceView>();
            // A pixel whose eight neighbours are the same piece: the blurred edges between two colours
            // (pink "horn" between white and red) are thinner than that and drop out.
            var m = Mask.Where(map.W, map.H, (x, y) =>
            {
                if (labels[y * map.W + x] != k || x == 0 || y == 0 || x == map.W - 1 || y == map.H - 1) return false;
                for (var dy = -1; dy <= 1; dy++)
                    for (var dx = -1; dx <= 1; dx++)
                        if (labels[(y + dy) * map.W + x + dx] != k) return false;
                return true;
            });
            foreach (var (view, x0, x1) in layout.Columns(map.W))
            {
                var n = KeepLarge(m, x0, x1, 0.05f);
                if (n < 60 || m.Box(x0, x1) is not { } b) continue;
                var a = layout.ToModel(view, x0, x1, b.X0, b.Y1, map.H);
                var c = layout.ToModel(view, x0, x1, b.X1, b.Y0, map.H);
                views.Add(new(view, MathF.Min(a.Across, c.Across), MathF.Max(a.Across, c.Across), a.Up, c.Up, n));
            }
            if (views.Count == 0) continue;
            // The concept's colour under the piece: the median in Lab, then the nearest swatch.
            var (gradient, tone, de, hex) = ("", 0.0, 0.0, "");
            if (concept != null)
            {
                var labs = new List<Lab>();
                for (var i = 0; i < labels.Length; i += 2)
                    if (labels[i] == k) { var px = concept.Px[i]; labs.Add(Colour.SrgbToLab(px.R / 255.0, px.G / 255.0, px.B / 255.0)); }
                if (labs.Count > 0)
                {
                    double Med(Func<Lab, double> of) { var v = labs.Select(of).OrderBy(x => x).ToList(); return v[v.Count / 2]; }
                    var lab = new Lab(Med(l => l.L), Med(l => l.A), Med(l => l.B));
                    var best = swatches.MinBy(s => s.Lab.DistanceSquared(lab));
                    (gradient, tone, de, hex) = (best.Gradient, best.Tone, best.Lab.Distance(lab), Colour.LabToHex(lab));
                }
            }
            o.Add(new(legend[k].Name, views, gradient, tone, de, hex));
        }
        return o;
    }

    // Only the connected pieces at least `share` of the largest one, within columns x0..x1 (where two
    // colours meet, their blend can be a third piece's colour for a few pixels); the pixels kept.
    public static int KeepLarge(Mask m, int x0, int x1, float share)
    {
        var region = new int[m.W * m.H];
        var sizes = new List<int> { 0 };
        var stack = new Stack<int>();
        for (var y = 0; y < m.H; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = y * m.W + x;
                if (!m.On[i] || region[i] != 0) continue;
                var id = sizes.Count;
                var size = 0;
                region[i] = id;
                stack.Push(i);
                while (stack.Count > 0)
                {
                    var p = stack.Pop();
                    size++;
                    int px = p % m.W, py = p / m.W;
                    void Visit(int qx, int qy)
                    {
                        if (qx < x0 || qx >= x1 || qy < 0 || qy >= m.H) return;
                        var q = qy * m.W + qx;
                        if (!m.On[q] || region[q] != 0) return;
                        region[q] = id;
                        stack.Push(q);
                    }
                    Visit(px - 1, py); Visit(px + 1, py); Visit(px, py - 1); Visit(px, py + 1);
                }
                sizes.Add(size);
            }
        var largest = sizes.Max();
        var kept = 0;
        for (var y = 0; y < m.H; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = y * m.W + x;
                if (!m.On[i]) continue;
                if (sizes[region[i]] < largest * share) m.On[i] = false;
                else kept++;
            }
        return kept;
    }

    private static List<(string Gradient, double Tone, Lab Lab)> Swatches(Palette palette)
    {
        var o = new List<(string, double, Lab)>();
        foreach (var g in palette.Stops.Keys)
            for (var t = 0; t <= 50; t++) o.Add((g, t / 50.0, palette.ColourAt(g, t / 50.0)));
        return o;
    }

    // ---- our mesh against the part map ----

    // A mesh's part (the body, an item by file) to the legend's piece: by `map` (`file=piece`), else
    // the piece whose name the file's contains (a plural's singular too: boots in guard_boot_left),
    // else the body and anything left: skin (the ears are skin); "" when the legend has
    // no skin.
    public static string PieceOf(string part, (string Name, Rgb24 Colour)[] legend, Dictionary<string, string> map)
    {
        if (map.TryGetValue(part, out var named)) return named;
        foreach (var (name, _) in legend.OrderByDescending(l => l.Name.Length))
        {
            if (name == "bg" || name == "skin") continue;
            var stem = name.EndsWith('s') && name.Length > 3 ? name[..^1] : name;
            if (part.Contains(name, StringComparison.OrdinalIgnoreCase) || part.Contains(stem, StringComparison.OrdinalIgnoreCase)) return name;
        }
        return legend.Any(l => l.Name == "skin") ? "skin" : "";
    }

    public sealed record PieceScore(string Piece, List<(string View, float Iou)> Views, List<string> Parts);

    public static (float Figure, List<PieceScore> Pieces, Picture Diff) Diff(int[] ours, string[] oursPieces, Picture map, ConceptLayout layout, (string Name, Rgb24 Colour)[] legend)
    {
        var labels = Labels(map, legend);
        var bg = Array.FindIndex(legend, l => l.Name == "bg");
        var w = map.W;
        var fig = Mask.Where(w, map.H, (x, y) => ours[y * w + x] >= 0);
        var theirs = Mask.Where(w, map.H, (x, y) => labels[y * w + x] != bg);
        var figure = Mask.Iou(fig, theirs, 0, w);
        var pieces = new List<PieceScore>();
        for (var k = 0; k < legend.Length; k++)
        {
            var name = legend[k].Name;
            if (name == "bg") continue;
            var a = Mask.Where(w, map.H, (x, y) => ours[y * w + x] >= 0 && oursPieces[ours[y * w + x]] == name);
            var b = Mask.Where(w, map.H, (x, y) => labels[y * w + x] == k);
            var views = new List<(string, float)>();
            foreach (var (view, x0, x1) in layout.Columns(w))
            {
                var n = 0;
                for (var y = 0; y < b.H; y++) for (var x = x0; x < x1; x++) if (b[x, y]) n++;
                if (n > 600) views.Add((view, Mask.Iou(a, b, x0, x1)));
            }
            if (views.Count > 0) pieces.Add(new(name, views, []));
            else if (a.Count > 0) pieces.Add(new(name, [], []));
        }
        // Both grey, ours alone red, the concept's alone blue.
        var diff = new Rgb24[w * map.H];
        for (var i = 0; i < diff.Length; i++)
            diff[i] = fig.On[i] && theirs.On[i] ? new Rgb24(200, 200, 205) : fig.On[i] ? new Rgb24(230, 60, 40) : theirs.On[i] ? new Rgb24(40, 90, 230) : new Rgb24(255, 255, 255);
        return (figure, pieces, Picture.Of(diff, w, map.H));
    }
}
