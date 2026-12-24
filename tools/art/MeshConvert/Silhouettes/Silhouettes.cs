//
//  `MeshConvert silhouettes <list>`: everyone of a list in solid black on one ground line, at true
//  size beside each other (Cast.cs: who, and how posed), and which of them are taken for each other.
//
//    big       a sheet a pose (idle, run): front, three-quarter and side, a line a metre, under each
//              its name, how tall it stands (its idle, without its arms and what it holds) and the shape's own width and height there;
//    small     the same as small as a player sees them: their pixels on a screen 1080 lines tall at
//              12 and 25 m, and the same pixels enlarged to look at;
//    pairs     for every two of them how far apart their shapes are at the furthest distance: the share
//              of the two together that only one covers, slid sideways to where they cover each other
//              best. With their size (both at that distance), and without it (one of them nearer or
//              further, to where they are most alike: at a glance nobody knows how far it stands).
//              The view and pose where they are most alike counts;
//    blind     the small shapes shuffled and only numbered, for someone who has the big sheet as the
//              key to name them: how the limits were found;
//    strip     the shapes of one pose cut out on nothing, side by side, a row a view, and where each
//              one is (for a page of its own).
//

using System.Text;
using System.Text.Json.Nodes;
using System.Numerics;
using MeshConvert.AutoRig;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Silhouettes;

public static class LineUpLimits
{
    public static readonly float[] Metres = [12, 25];
    public const int Screen = 1080;
    // How far apart two shapes are at 25 m, size and all: under Fail they were taken for each other in
    // a blind test, under Look they were told apart by guessing. Under Fail with the size
    // left out only how near he is tells them apart, and a player doesn't know that.
    public const float Fail = 0.20f, Look = 0.30f;
    public static string Level(float sized, float shape) => sized < Fail || shape < Fail ? "FAIL" : sized < Look ? "LOOK" : "PASS";
    public static float PixelsPerMetre(float metres, int screen = Screen) => OutlineLimits.PixelsPerMetreAtOne * screen / 1440 / metres;
}

// A shape in pixels: how much of each one it covers. Row 0 is the top, the last one on the floor.
public sealed class Mask
{
    public int W, H;
    public int Left;            // columns left of the hips
    public float[] A = [];
    public float Area;
}

public sealed class LineUpPair
{
    public string A = "", B = "", View = "", Pose = "", SizedView = "", SizedPose = "";
    public float Shape = 1, Sized = 1;      // apart: the size left out, with it
}

public static class LineUp
{
    public static readonly (string Name, float Yaw)[] Views = [("front", 0), ("three-quarter", 40), ("side", 90)];

    // ------------------------------------------------------------------ shapes

    public static Mask? Shape(CastFigure figure, string pose, string view, float perMetre)
    {
        if (figure.Picture != null) return view == "front" ? FromPicture(figure, perMetre) : null;
        if (!figure.Surface.TryGetValue(pose, out var surface)) return null;
        const int fine = 4;
        var (sin, cos) = MathF.SinCos(Views.First(v => v.Name == view).Yaw * MathF.PI / 180);
        var flat = new Vector2[surface.Length];
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var i = 0; i < flat.Length; i++)
        {
            var p = surface[i];
            flat[i] = new Vector2(p.X * cos - p.Z * sin, p.Y) * perMetre;
            lo = Vector2.Min(lo, flat[i]);
            hi = Vector2.Max(hi, flat[i]);
        }
        int left = (int)MathF.Ceiling(-lo.X), right = (int)MathF.Ceiling(hi.X), up = (int)MathF.Ceiling(hi.Y);
        // What hangs through the floor isn't seen.
        var mask = new Mask { W = Math.Max(1, left + right), H = Math.Max(1, up), Left = left };
        int w = mask.W * fine, h = mask.H * fine;
        var on = new bool[w * h];
        for (var i = 0; i < flat.Length; i += 3) Fill(on, w, h, At(flat[i]), At(flat[i + 1]), At(flat[i + 2]));
        Vector2 At(Vector2 p) => new((p.X + left) * fine, (up - p.Y) * fine);
        mask.A = new float[mask.W * mask.H];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (on[y * w + x]) { mask.A[y / fine * mask.W + x / fine] += 1f / (fine * fine); mask.Area += 1f / (fine * fine); }
        return mask;
    }

    private static Mask FromPicture(CastFigure figure, float perMetre)
    {
        var whole = new Mask { W = figure.PictureW, H = figure.PictureH, Left = figure.PictureW / 2, A = [.. figure.Picture!.Select(on => on ? 1f : 0f)] };
        return new Resampled(whole).At(figure.Height * perMetre / figure.PictureH);
    }

    // A shape drawn once, large, and taken at any smaller size from its running sums.
    private sealed class Resampled
    {
        private readonly int _w, _h, _left;
        private readonly float[] _sum;          // of all above and left of a corner

        public Resampled(Mask large)
        {
            (_w, _h, _left) = (large.W, large.H, large.Left);
            _sum = new float[(_w + 1) * (_h + 1)];
            for (var y = 0; y < _h; y++)
            {
                var row = 0f;
                for (var x = 0; x < _w; x++) _sum[(y + 1) * (_w + 1) + x + 1] = _sum[y * (_w + 1) + x + 1] + (row += large.A[y * _w + x]);
            }
        }

        private float Sum(float x, float y)
        {
            (x, y) = (Math.Clamp(x, 0, _w), Math.Clamp(y, 0, _h));
            int x0 = Math.Min((int)x, _w - 1), y0 = Math.Min((int)y, _h - 1);
            float u = x - x0, v = y - y0;
            var at = y0 * (_w + 1) + x0;
            return (_sum[at] * (1 - u) + _sum[at + 1] * u) * (1 - v) + (_sum[at + _w + 1] * (1 - u) + _sum[at + _w + 2] * u) * v;
        }

        // scale: its pixels against the large one's.
        public Mask At(float scale)
        {
            int left = (int)MathF.Ceiling(_left * scale), right = (int)MathF.Ceiling((_w - _left) * scale), up = (int)MathF.Ceiling(_h * scale);
            var mask = new Mask { W = Math.Max(1, left + right), H = Math.Max(1, up), Left = left };
            mask.A = new float[mask.W * mask.H];
            var one = 1 / scale;
            for (var y = 0; y < mask.H; y++)
                for (var x = 0; x < mask.W; x++)
                {
                    float x0 = (x - left) * one + _left, y0 = (y - mask.H) * one + _h;
                    var a = (Sum(x0 + one, y0 + one) - Sum(x0, y0 + one) - Sum(x0 + one, y0) + Sum(x0, y0)) * scale * scale;
                    mask.Area += mask.A[y * mask.W + x] = Math.Clamp(a, 0, 1);
                }
            return mask;
        }
    }

    private static void Fill(bool[] shape, int w, int h, Vector2 a, Vector2 b, Vector2 c)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (area == 0) return;
        if (area < 0) (b, c) = (c, b);
        int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
        int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                if ((b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X) >= 0 && (c.X - b.X) * (py - b.Y) - (c.Y - b.Y) * (px - b.X) >= 0 && (a.X - c.X) * (py - c.Y) - (a.Y - c.Y) * (px - c.X) >= 0)
                    shape[y * w + x] = true;
            }
    }

    // The share of the two together that only one covers, their feet on one floor, slid sideways to its least.
    public static float Apart(Mask a, Mask b)
    {
        // b's left edge in a's columns, from its left against a's left to its right against a's right, and a little over.
        int from = Math.Min(0, a.W - b.W) - 2, to = Math.Max(0, a.W - b.W) + 2, down = a.H - b.H;
        var most = 0f;
        for (var dx = from; dx <= to; dx++)
        {
            var both = 0f;
            for (var y = Math.Max(0, down); y < a.H; y++)
                for (var x = Math.Max(0, dx); x < Math.Min(a.W, b.W + dx); x++)
                    both += MathF.Min(a.A[y * a.W + x], b.A[(y - down) * b.W + x - dx]);
            most = MathF.Max(most, both);
        }
        return 1 - most / (a.Area + b.Area - most);
    }

    // ------------------------------------------------------------------ pairs

    public static List<LineUpPair> Pairs(IReadOnlyList<CastFigure> cast, float metres, int screen)
    {
        var perMetre = LineUpLimits.PixelsPerMetre(metres, screen);
        var asked = new List<(int A, int B)>();
        for (var a = 0; a < cast.Count; a++) for (var b = a + 1; b < cast.Count; b++) asked.Add((a, b));
        const float fine = 8;           // the large ones' pixels against the screen's
        var large = new Dictionary<(int, string, string), Resampled>();
        for (var i = 0; i < cast.Count; i++)
            foreach (var pose in Cast.Poses)
                foreach (var (view, _) in Views)
                    if (Shape(cast[i], pose, view, perMetre * fine) is { Area: > 0 } mask) large[(i, pose, view)] = new Resampled(mask);
        var pairs = new LineUpPair[asked.Count];
        Parallel.For(0, asked.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, i =>
        {
            var pair = new LineUpPair { A = cast[asked[i].A].Label, B = cast[asked[i].B].Label };
            foreach (var pose in Cast.Poses)
                foreach (var (view, _) in Views)
                {
                    if (!large.TryGetValue((asked[i].A, pose, view), out var first) || !large.TryGetValue((asked[i].B, pose, view), out var second)) continue;
                    Mask a = first.At(1 / fine), b = second.At(1 / fine);
                    var sized = Apart(a, b);
                    if (sized < pair.Sized) (pair.Sized, pair.SizedView, pair.SizedPose) = (sized, view, pose);
                    // The one that covers more stays, the other is stood nearer.
                    var (stays, comes) = a.Area >= b.Area ? (a, second) : (b, first);
                    var same = MathF.Sqrt(stays.Area / MathF.Min(a.Area, b.Area));
                    for (var k = -4; k <= 4; k++)
                        if (Apart(stays, comes.At(same * (1 + 0.05f * k) / fine)) is var shape && shape < pair.Shape) (pair.Shape, pair.View, pair.Pose) = (shape, view, pose);
                }
            pairs[i] = pair;
        });
        return [.. pairs.OrderBy(p => p.Sized)];
    }

    public static string Table(IReadOnlyList<LineUpPair> pairs, float metres, int most)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormattableString.Invariant($"pairs at {metres:0} m, most alike first (how much of the two shapes only one covers):"));
        foreach (var p in pairs.Take(most))
            sb.AppendLine(FormattableString.Invariant($"  {LineUpLimits.Level(p.Sized, p.Shape)}  {p.A + " / " + p.B,-28} {p.Sized * 100,3:0}% apart ({p.SizedView}, {p.SizedPose})   {p.Shape * 100,3:0}% with the size left out ({p.View}, {p.Pose})"));
        return sb.ToString().TrimEnd();
    }

    // ------------------------------------------------------------------ sheets

    private static readonly Rgba32 Ground = new(236, 236, 232), Black = new(0, 0, 0), Tone = new(118, 128, 140), Ink = new(60, 60, 60), Faint = new(196, 196, 190), Dark = new(120, 120, 114);

    private static void Draw(Canvas canvas, Mask mask, int hips, int floor, Rgba32 colour, int times = 1)
    {
        for (var y = 0; y < mask.H * times; y++)
            for (var x = 0; x < mask.W * times; x++)
                if (mask.A[y / times * mask.W + x / times] is var a && a > 0) canvas.Blend(hips - mask.Left * times + x, floor - mask.H * times + y, colour, a);
    }

    // The player is the measure: found at once by a lighter tone (but not in the blind test).
    private static Rgba32 Of(CastFigure figure) => Project.Current.ById(figure.Id)?.Player == true ? Tone : Black;

    private static string M(float metres) => FormattableString.Invariant($"{metres:0.00}");

    // One pose, a row a view, every figure on the row's floor, a line a metre.
    public static JsonArray Big(IReadOnlyList<CastFigure> cast, string pose, string path, float perMetre)
    {
        const int left = 60, gap = 34, foot = 70, head = 36;
        var masks = Views.Select(v => cast.Select(f => Shape(f, pose, v.Name, perMetre)).ToArray()).ToArray();
        // A column holds its widest view; each view stands in its middle.
        var widths = cast.Select((f, i) => Math.Max(masks.Max(row => row[i]?.W ?? 0), Canvas.TextWidth(f.Label, 2))).ToArray();
        var tall = masks.Select(row => row.Max(m => m?.H ?? 0) + 18).ToArray();
        var canvas = new Canvas(left + widths.Sum() + gap * (cast.Count + 1), head + tall.Sum() + foot * Views.Length, Ground);
        canvas.Text(12, 10, $"{pose}: true size, metres", Black, 2);
        var rows = new JsonArray();
        var y = head;
        for (var v = 0; v < Views.Length; v++)
        {
            var floor = y + tall[v];
            for (var m = 1; m * perMetre < tall[v]; m++)
            {
                canvas.Rect(left, floor - (int)MathF.Round(m * perMetre), canvas.W - left, 1, Faint);
                canvas.Text(34, floor - (int)MathF.Round(m * perMetre) - 7, $"{m}", Ink, 2);
            }
            canvas.Rect(left, floor, canvas.W - left, 2, Dark);
            canvas.Text(8, floor + 8, Views[v].Name, Ink);
            var x = left + gap;
            for (var i = 0; i < cast.Count; i++)
            {
                var label = x + (widths[i] - Canvas.TextWidth(cast[i].Label, 2)) / 2;
                canvas.Text(label, floor + 8, cast[i].Label, Black, 2);
                if (masks[v][i] is { } mask)
                {
                    Draw(canvas, mask, x + (widths[i] - mask.W) / 2 + mask.Left, floor, Of(cast[i]));
                    string stands = $"stands {M(cast[i].Stands)} m", wide = $"shape {M(mask.W / perMetre)} x {M(mask.H / perMetre)}";
                    canvas.Text(x + (widths[i] - Canvas.TextWidth(stands)) / 2, floor + 28, stands, Ink);
                    canvas.Text(x + (widths[i] - Canvas.TextWidth(wide)) / 2, floor + 40, wide, Ink);
                    rows.Add(new JsonObject { ["id"] = cast[i].Id, ["pose"] = pose, ["clip"] = cast[i].Clip.GetValueOrDefault(pose, "picture"), ["view"] = Views[v].Name, ["width"] = Math.Round(mask.W / perMetre, 2), ["height"] = Math.Round(mask.H / perMetre, 2) });
                }
                else canvas.Text(x + widths[i] / 2 - 18, floor - 20, "no view", Ink);
                x += widths[i] + gap;
            }
            y = floor + foot;
        }
        Save(canvas, path);
        return rows;
    }

    // Every distance, pose and view as a row, in the pixels a player gets (times: each pixel this many wide).
    public static void Small(IReadOnlyList<CastFigure> cast, string path, IReadOnlyList<float> metres, int screen, int times)
    {
        const int gap = 14;
        var rows = metres.SelectMany(m => Cast.Poses.SelectMany(p => Views.Select(v => (Metres: m, Pose: p, View: v.Name, Masks: cast.Select(f => Shape(f, p, v.Name, LineUpLimits.PixelsPerMetre(m, screen))).ToArray())))).ToList();
        var left = 190;
        var widths = cast.Select((f, i) => Math.Max(rows.Max(r => r.Masks[i]?.W ?? 0) * times, Canvas.TextWidth(f.Label))).ToArray();
        var heights = rows.Select(r => r.Masks.Max(m => m?.H ?? 0) * times + gap).ToArray();
        var canvas = new Canvas(left + widths.Sum() + gap * (cast.Count + 1), 44 + heights.Sum(), Ground);
        canvas.Text(8, 6, $"as on a screen {screen} tall{(times > 1 ? $", each pixel {times} wide" : "")}", Black);
        var y = 40;
        var x = left;
        for (var i = 0; i < cast.Count; i++) { canvas.Text(x, 24, cast[i].Label, Ink); x += widths[i] + gap; }
        for (var r = 0; r < rows.Count; r++)
        {
            var up = rows[r].Masks.Max(m => m?.H ?? 0) * times;
            canvas.Text(8, y + up - 8, FormattableString.Invariant($"{rows[r].Metres:0} m {rows[r].Pose} {rows[r].View}"), Ink);
            x = left;
            for (var i = 0; i < cast.Count; i++)
            {
                if (rows[r].Masks[i] is { } mask) Draw(canvas, mask, x + (widths[i] - mask.W * times) / 2 + mask.Left * times, y + up, Of(cast[i]), times);
                x += widths[i] + gap;
            }
            y += heights[r];
        }
        Save(canvas, path);
    }

    // One distance's shapes shuffled, a number under each, their pixels enlarged; oneSize: each stood
    // as far off as makes it as tall as the smallest one there. Returns who each is.
    public static JsonArray Blind(IReadOnlyList<CastFigure> cast, string path, float metres, int screen, int seed, int times, bool oneSize)
    {
        var perMetre = LineUpLimits.PixelsPerMetre(metres, screen);
        Mask? Seen(CastFigure f, string p, string v)
        {
            var there = Shape(f, p, v, perMetre);
            return there == null || !oneSize ? there : Shape(f, p, v, perMetre * cast.Min(c => c.Stands) * perMetre / there.H);
        }
        var cells = cast.SelectMany(f => Cast.Poses.SelectMany(p => Views.Select(v => (Figure: f, Pose: p, View: v.Name, Mask: Seen(f, p, v.Name))))).Where(c => c.Mask != null).ToArray();
        new Random(seed).Shuffle(cells);
        var columns = (int)Math.Ceiling(Math.Sqrt(cells.Length * 1.4));
        int w = cells.Max(c => c.Mask!.W) * times + 16, up = cells.Max(c => c.Mask!.H) * times + 8, h = up + 26;
        var canvas = new Canvas(columns * w, (cells.Length + columns - 1) / columns * h, Ground);
        var key = new JsonArray();
        for (var i = 0; i < cells.Length; i++)
        {
            int x = i % columns * w, y = i / columns * h;
            canvas.Rect(x, y, 1, h, Faint);
            canvas.Rect(x, y + h - 1, w, 1, Faint);
            Draw(canvas, cells[i].Mask!, x + (w - cells[i].Mask!.W * times) / 2 + cells[i].Mask!.Left * times, y + up, Black, times);
            canvas.Text(x + 6, y + h - 20, $"{i + 1}", new Rgba32(170, 40, 30), 2);
            key.Add(new JsonObject { ["number"] = i + 1, ["id"] = cells[i].Figure.Id, ["label"] = cells[i].Figure.Label, ["pose"] = cells[i].Pose, ["view"] = cells[i].View });
        }
        Save(canvas, path);
        return key;
    }

    // A row a view, cut out on nothing: white, its coverage the alpha, `perMetre` px a metre. Returns
    // each row's floor (px from the top) and each one's place on it.
    public static JsonObject Strip(IReadOnlyList<CastFigure> cast, string path, string pose, IReadOnlyList<string> views, float perMetre)
    {
        const int gap = 2;
        foreach (var v in views) if (Views.All(k => k.Name != v)) throw new ArgumentException($"--view {v}: {string.Join(", ", Views.Select(k => k.Name))}");
        var rows = views.Select(v => cast.Select(f => Shape(f, pose, v, perMetre) ?? throw new ArgumentException($"{f.Label}: no {pose} from the {v}")).ToArray()).ToArray();
        int w = rows.Max(r => r.Sum(m => m.W + gap)), h = rows.Sum(r => r.Max(m => m.H) + gap);
        using var image = new Image<Rgba32>(w, h, new Rgba32(255, 255, 255, 0));
        var written = new JsonArray();
        var floor = 0;
        for (var v = 0; v < rows.Length; v++)
        {
            floor += rows[v].Max(m => m.H);
            var figures = new JsonArray();
            var x = 0;
            for (var i = 0; i < cast.Count; i++)
            {
                var m = rows[v][i];
                for (var y = 0; y < m.H; y++)
                    for (var c = 0; c < m.W; c++)
                        if (m.A[y * m.W + c] is var a && a > 0) image[x + c, floor - m.H + y] = new Rgba32(255, 255, 255, (byte)MathF.Round(MathF.Min(1, a) * 255));
                figures.Add(new JsonObject { ["id"] = cast[i].Id, ["x"] = x, ["width"] = m.W, ["height"] = m.H });
                x += m.W + gap;
            }
            written.Add(new JsonObject { ["view"] = views[v], ["floor"] = floor, ["figures"] = figures });
            floor += gap;
        }
        Folder(path);
        image.SaveAsPng(path);
        return new JsonObject { ["width"] = w, ["height"] = h, ["perMetre"] = perMetre, ["pose"] = pose, ["rows"] = written };
    }

    private static void Folder(string path) { if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder) Directory.CreateDirectory(folder); }

    private static void Save(Canvas canvas, string path) { Folder(path); canvas.Save(path); }
}
