//
//  An item's place on the body, from its pictures:
//
//    MeshConvert picture-box --height <m> --front <item.png>,<body.png> [--left ...] [--back ...] [--right ...]
//                            [--json box.json] [--png check.png] [--threshold 40]
//
//  Each item has an "in place" picture: the item alone on a plain background, drawn where it sits
//  on the body in the body's picture of the same view (the same canvas). Per view the item's mask
//  and the body's are every pixel farther than --threshold (RGB distance) from the background (the
//  colour of the picture's four corners), specks under SpeckShare of the largest blob left out; the
//  body's mask spans its height (--height metres: the character's, as its .mesh is converted), so
//  a pixel is height / body pixels, and:
//
//    bottom, top     the item's lowest and highest pixel edges above the body's lowest (the floor)
//    sideways        its extents across the picture from the body's centre line (the middle of the
//                    body's box, as the converter centres a character), on the character's axis:
//                    front: the picture's right is the character's left (+X); back: its right is -X;
//                    left (the character's left side, seen from +X): the picture's left is its front
//                    (+Z); right (seen from -X): the picture's right is its front.
//
//  With a front or back view and a side view: one box in the character's frame (Y up, facing +Z,
//  its left +X): X from the front and back views, Z from the side views, Y from all, each the mean
//  of the views that see it, with a note where they disagree (separate drawings do: the helmet's
//  height is 282, 310 and 324 px in its three views). `convertHeight` is the --height to convert
//  the item with (its height on the body), `offset` where the converted item's origin (its base,
//  centred) goes on the body. Prints "RESULT {json}" (the JSON written with --json, the check
//  picture's path with --png).
//

using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert;

public sealed class PictureMask
{
    public int W, H;
    public bool[] Mask = [];
    public Rgb24 Background;
    public int Left, Top, Right, Bottom;    // pixel edges: Right and Bottom one past the last pixel
    public int Pixels, Specks, SpeckPixels;
    public bool Empty => Pixels == 0;
}

public static class PictureBox
{
    public static readonly string[] Views = ["front", "left", "back", "right"];
    public const double DefaultThreshold = 40;
    // A blob under this share of the largest is a speck (noise, a stray mark), left out.
    public const double SpeckShare = 0.01;
    // Views disagree when an extent differs by more than this share of the item's size (and 5 mm).
    public const double Disagree = 0.05;

    public static PictureMask Mask(Image<Rgb24> image, double threshold)
    {
        int w = image.Width, h = image.Height;
        var px = new byte[w * h * 3];
        image.CopyPixelDataTo(px);
        // The background: the four corners' 8 x 8 patches, each channel the median of their means.
        var corners = new[] { (0, 0), (w - 8, 0), (0, h - 8), (w - 8, h - 8) };
        var bg = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var means = corners.Select(cr =>
            {
                double sum = 0;
                for (var y = cr.Item2; y < cr.Item2 + 8; y++)
                    for (var x = cr.Item1; x < cr.Item1 + 8; x++) sum += px[(Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)) * 3 + c];
                return sum / 64;
            }).Order().ToArray();
            bg[c] = (means[1] + means[2]) * 0.5;
        }
        var mask = new bool[w * h];
        var t2 = threshold * threshold;
        for (var i = 0; i < w * h; i++)
        {
            double dr = px[i * 3] - bg[0], dg = px[i * 3 + 1] - bg[1], db = px[i * 3 + 2] - bg[2];
            mask[i] = dr * dr + dg * dg + db * db > t2;
        }
        // Blobs (4-connected); the specks go.
        var label = new int[w * h];
        var sizes = new List<int> { 0 };
        var stack = new Stack<int>();
        for (var i = 0; i < w * h; i++)
        {
            if (!mask[i] || label[i] != 0) continue;
            var id = sizes.Count;
            var size = 0;
            label[i] = id;
            stack.Push(i);
            while (stack.Count > 0)
            {
                var j = stack.Pop();
                size++;
                int x = j % w, y = j / w;
                if (x > 0 && mask[j - 1] && label[j - 1] == 0) { label[j - 1] = id; stack.Push(j - 1); }
                if (x + 1 < w && mask[j + 1] && label[j + 1] == 0) { label[j + 1] = id; stack.Push(j + 1); }
                if (y > 0 && mask[j - w] && label[j - w] == 0) { label[j - w] = id; stack.Push(j - w); }
                if (y + 1 < h && mask[j + w] && label[j + w] == 0) { label[j + w] = id; stack.Push(j + w); }
            }
            sizes.Add(size);
        }
        var largest = sizes.Max();
        var result = new PictureMask { W = w, H = h, Mask = mask, Background = new Rgb24((byte)Math.Round(bg[0]), (byte)Math.Round(bg[1]), (byte)Math.Round(bg[2])) };
        for (var id = 1; id < sizes.Count; id++)
            if (sizes[id] < SpeckShare * largest) { result.Specks++; result.SpeckPixels += sizes[id]; }
        int left = w, top = h, right = -1, bottom = -1;
        for (var i = 0; i < w * h; i++)
        {
            if (!mask[i]) continue;
            if (sizes[label[i]] < SpeckShare * largest) { mask[i] = false; continue; }
            int x = i % w, y = i / w;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            result.Pixels++;
        }
        if (result.Pixels > 0) (result.Left, result.Top, result.Right, result.Bottom) = (left, top, right + 1, bottom + 1);
        return result;
    }

    // Per view: where the item is, in pixels and in metres on the body.
    public sealed class ViewBox
    {
        public string View = "", Item = "", Body = "";
        public PictureMask ItemMask = new(), BodyMask = new();
        public double Scale;                        // metres a pixel
        public double Bottom, Top, Min, Max;        // metres: above the floor; along the sideways axis
        public string Axis => View is "front" or "back" ? "x" : "z";
        public double Centre => (BodyMask.Left + BodyMask.Right) * 0.5;
    }

    public static ViewBox Measure(string view, string itemPath, string bodyPath, double height, double threshold)
    {
        if (!Views.Contains(view)) throw new ArgumentException($"picture-box: view {view}: {string.Join(", ", Views)}");
        using var item = Image.Load<Rgb24>(itemPath);
        using var body = Image.Load<Rgb24>(bodyPath);
        if (item.Width != body.Width || item.Height != body.Height)
            throw new ArgumentException($"picture-box --{view}: {Path.GetFileName(itemPath)} is {item.Width}x{item.Height}, {Path.GetFileName(bodyPath)} {body.Width}x{body.Height}: an item's picture is drawn on its body picture's canvas");
        var b = new ViewBox { View = view, Item = Path.GetFullPath(itemPath), Body = Path.GetFullPath(bodyPath), ItemMask = Mask(item, threshold), BodyMask = Mask(body, threshold) };
        if (b.BodyMask.Empty) throw new ArgumentException($"picture-box --{view}: nothing but background in {bodyPath}");
        if (b.ItemMask.Empty) throw new ArgumentException($"picture-box --{view}: nothing but background in {itemPath}");
        b.Scale = height / (b.BodyMask.Bottom - b.BodyMask.Top);
        b.Bottom = (b.BodyMask.Bottom - b.ItemMask.Bottom) * b.Scale;
        b.Top = (b.BodyMask.Bottom - b.ItemMask.Top) * b.Scale;
        double l = (b.ItemMask.Left - b.Centre) * b.Scale, r = (b.ItemMask.Right - b.Centre) * b.Scale;
        // On the character's axis: front: right = +X; back: right = -X; left: left = +Z; right: right = +Z.
        (b.Min, b.Max) = view is "front" or "right" ? (l, r) : (-r, -l);
        return b;
    }

    public const double Partial = 0.75;     // a view under this share of the views' middle height shows only part of the item

    public static JsonObject Run(double height, IReadOnlyList<(string View, string Item, string Body)> pairs, double threshold, string? json, string? png, Action<string> info)
    {
        if (!(height > 0)) throw new ArgumentException("picture-box: --height <m>, the body's height");
        if (pairs.Count == 0) throw new ArgumentException("picture-box: at least one view (--front, --left, --back, --right <item.png>,<body.png>)");
        var boxes = pairs.Select(p => Measure(p.View, p.Item, p.Body, height, threshold)).ToList();
        var views = new JsonObject();
        foreach (var b in boxes)
        {
            var im = b.ItemMask;
            var bm = b.BodyMask;
            info($"{b.View}: item {im.Right - im.Left} x {im.Bottom - im.Top} px at ({im.Left}, {im.Top}) .. ({im.Right}, {im.Bottom}), body {bm.Bottom - bm.Top} px high " +
                 $"({bm.Top} .. {bm.Bottom}, centre line x {b.Centre:0.#}), {b.Scale * 1000:0.###} mm a pixel: " +
                 $"bottom {b.Bottom:0.000} m, top {b.Top:0.000} m (height {b.Top - b.Bottom:0.000}), {b.Axis} {b.Min:0.000} .. {b.Max:0.000} m" +
                 (im.Specks + bm.Specks > 0 ? $"; specks left out: item {im.Specks} ({im.SpeckPixels} px), body {bm.Specks} ({bm.SpeckPixels} px)" : ""));
            views[b.View] = new JsonObject
            {
                ["item"] = b.Item, ["body"] = b.Body,
                ["itemPixels"] = Px(im), ["bodyPixels"] = Px(bm), ["centreLine"] = Math.Round(b.Centre, 1),
                ["metresPerPixel"] = Math.Round(b.Scale, 7), ["bottom"] = R(b.Bottom), ["top"] = R(b.Top), ["height"] = R(b.Top - b.Bottom),
                ["axis"] = b.Axis, ["min"] = R(b.Min), ["max"] = R(b.Max),
                ["background"] = new JsonObject { ["item"] = Hex(im.Background), ["body"] = Hex(bm.Background) },
                ["specks"] = new JsonObject { ["item"] = im.Specks, ["itemPixels"] = im.SpeckPixels, ["body"] = bm.Specks, ["bodyPixels"] = bm.SpeckPixels },
            };
        }
        var notes = new List<string>();
        // A view that shows only part of the item (its height well under the others': the goggles'
        // back view, the strap alone) is left out of the means, and said so.
        var heights = boxes.Select(b => b.Top - b.Bottom).OrderBy(h => h).ToList();
        var typical = heights[heights.Count / 2];
        var partial = boxes.Count >= 3 ? boxes.Where(b => b.Top - b.Bottom < Partial * typical).ToList() : [];
        foreach (var b in partial)
        {
            notes.Add($"the {b.View} view shows only part of the item: {b.Top - b.Bottom:0.000} m high against {typical:0.000} (the views' middle): left out of the box (--skip {b.View} leaves it out by name)");
            views[b.View]!["partial"] = true;
        }
        foreach (var b in boxes) views[b.View]!["text"] = $"{b.View}: height {b.Top - b.Bottom:0.000} m ({b.Bottom:0.000} .. {b.Top:0.000}), {b.Axis} {b.Min:0.000} .. {b.Max:0.000} m{(partial.Contains(b) ? " (only part of the item: left out)" : "")}";
        var used = boxes.Except(partial).ToList();
        // Y from every view, X from front/back, Z from the sides: each extent the mean.
        (double Lo, double Hi)? Axis(IEnumerable<ViewBox> from, Func<ViewBox, double> lo, Func<ViewBox, double> hi, string what)
        {
            var list = from.ToList();
            if (list.Count == 0) return null;
            var los = list.Select(lo).ToList();
            var his = list.Select(hi).ToList();
            var size = his.Average() - los.Average();
            var limit = Math.Max(Disagree * size, 0.005);
            if (list.Count > 1 && (los.Max() - los.Min() > limit || his.Max() - his.Min() > limit))
                notes.Add($"the views disagree on {what}: " + string.Join(", ", list.Select((b, i) => $"{b.View} {los[i]:0.000} .. {his[i]:0.000} m ({(his[i] - los[i]) / b.Scale:0} px)")) +
                          $"; the box takes the mean, {los.Average():0.000} .. {his.Average():0.000} m");
            return (los.Average(), his.Average());
        }
        var y = Axis(used, b => b.Bottom, b => b.Top, "the height (bottom .. top)")!.Value;
        var x = Axis(used.Where(b => b.Axis == "x"), b => b.Min, b => b.Max, "x (the character's right .. left)");
        var z = Axis(used.Where(b => b.Axis == "z"), b => b.Min, b => b.Max, "z (the character's back .. front)");
        var result = new JsonObject
        {
            ["height"] = height, ["threshold"] = threshold, ["views"] = views, ["used"] = new JsonArray(used.Select(b => (JsonNode)b.View).ToArray()),
            ["bottom"] = R(y.Lo), ["top"] = R(y.Hi), ["convertHeight"] = R(y.Hi - y.Lo),
        };
        if (x is { } xs) result["x"] = new JsonArray(R(xs.Lo), R(xs.Hi));
        if (z is { } zs) result["z"] = new JsonArray(R(zs.Lo), R(zs.Hi));
        info($"height on the body: {y.Lo:0.000} .. {y.Hi:0.000} m: convert with --height {y.Hi - y.Lo:0.000}");
        if (x is { } bx && z is { } bz)
        {
            result["box"] = new JsonObject
            {
                ["min"] = new JsonArray(R(bx.Lo), R(y.Lo), R(bz.Lo)), ["max"] = new JsonArray(R(bx.Hi), R(y.Hi), R(bz.Hi)),
                ["size"] = new JsonArray(R(bx.Hi - bx.Lo), R(y.Hi - y.Lo), R(bz.Hi - bz.Lo)),
                ["centre"] = new JsonArray(R((bx.Lo + bx.Hi) / 2), R((y.Lo + y.Hi) / 2), R((bz.Lo + bz.Hi) / 2)),
            };
            // Where the converted item's origin goes: a prop is placed with its base at y = 0, centred on X and Z.
            result["offset"] = new JsonArray(R((bx.Lo + bx.Hi) / 2), R(y.Lo), R((bz.Lo + bz.Hi) / 2));
            info($"box on the body (Y up, facing +Z, its left +X): x {bx.Lo:0.000} .. {bx.Hi:0.000}, y {y.Lo:0.000} .. {y.Hi:0.000}, z {bz.Lo:0.000} .. {bz.Hi:0.000} m; " +
                 $"the converted item's origin goes at {(bx.Lo + bx.Hi) / 2:0.000} {y.Lo:0.000} {(bz.Lo + bz.Hi) / 2:0.000}");
        }
        else notes.Add("one 3D box needs a front or back view and a side view (left or right)");
        foreach (var note in notes) info("note: " + note);
        result["notes"] = new JsonArray(notes.Select(n => (JsonNode?)n).ToArray());
        if (png != null)
        {
            Check(boxes, png);
            result["png"] = Path.GetFullPath(png);
        }
        if (json != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(json))!);
            File.WriteAllText(json, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            result["json"] = Path.GetFullPath(json);
        }
        return result;
    }

    // The check picture: per view the body picture with the item laid over it (its mask), the
    // body's box (blue), its centre line and the item's box (red), a view a column.
    private static void Check(List<ViewBox> boxes, string path)
    {
        const int tileH = 900, gap = 6, top = 30;
        var tiles = new List<Canvas>();
        foreach (var b in boxes)
        {
            using var body = Image.Load<Rgb24>(b.Body);
            using var item = Image.Load<Rgb24>(b.Item);
            var scale = tileH / (double)body.Height;
            var tileW = (int)Math.Round(body.Width * scale);
            var canvas = new Canvas(tileW, tileH, new Rgba32(0, 0, 0));
            body.Mutate(c => c.Resize(tileW, tileH));
            // The item's own pixels over the body, sampled at the tile's resolution.
            var mask = b.ItemMask;
            for (var y = 0; y < tileH; y++)
                for (var x = 0; x < tileW; x++)
                {
                    int sx = Math.Min(mask.W - 1, (int)(x / scale)), sy = Math.Min(mask.H - 1, (int)(y / scale));
                    var p = mask.Mask[sy * mask.W + sx] ? item[sx, sy] : body[x, y];
                    canvas.Pixels[y * tileW + x] = new Rgba32(p.R, p.G, p.B);
                }
            void Box(PictureMask m, Rgba32 c)
            {
                float l = (float)(m.Left * scale), t = (float)(m.Top * scale), r = (float)(m.Right * scale), btm = (float)(m.Bottom * scale);
                canvas.Line(l, t, r, t, 2, c); canvas.Line(r, t, r, btm, 2, c); canvas.Line(r, btm, l, btm, 2, c); canvas.Line(l, btm, l, t, 2, c);
            }
            Box(b.BodyMask, new Rgba32(60, 140, 255));
            var cx = (float)(b.Centre * scale);
            canvas.Line(cx, (float)(b.BodyMask.Top * scale), cx, (float)(b.BodyMask.Bottom * scale), 1, new Rgba32(60, 140, 255));
            Box(b.ItemMask, new Rgba32(255, 60, 50));
            canvas.Text(6, 6, $"{b.View}: y {b.Bottom:0.000}..{b.Top:0.000} m", new Rgba32(255, 255, 255), 2, new Rgba32(0, 0, 0));
            canvas.Text(6, 28, $"{b.Axis} {b.Min:0.000}..{b.Max:0.000} m", new Rgba32(255, 255, 255), 2, new Rgba32(0, 0, 0));
            tiles.Add(canvas);
        }
        var sheet = new Canvas(tiles.Sum(t => t.W + gap) + gap, top + tileH + gap, new Rgba32(18, 18, 22));
        sheet.Text(8, 8, "picture-box: item over body, body box and centre line blue, item box red", new Rgba32(255, 255, 255), 2);
        var at = gap;
        foreach (var t in tiles)
        {
            sheet.Blit(t, at, top);
            at += t.W + gap;
        }
        sheet.Save(path);
    }

    private static JsonObject Px(PictureMask m) => new()
    {
        ["left"] = m.Left, ["top"] = m.Top, ["right"] = m.Right, ["bottom"] = m.Bottom,
        ["width"] = m.Right - m.Left, ["height"] = m.Bottom - m.Top, ["pixels"] = m.Pixels,
    };

    private static double R(double v) => Math.Round(v, 4);

    private static string Hex(Rgb24 c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}
