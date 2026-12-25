//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether a thing stands out where it is, from pictures of one still moment: with the thing, the same without it,
//  and which pixels are its. What draws the eye is each place's difference to its surroundings at three sizes
//  (Itti's centre and surround).
//
//    stand   what the thing draws of what a flat figure of its shape would, over what a pixel of the ground round
//            it draws: how well it stands off, its size left out. 1 is about as well as a plain colour does on
//            ordinary ground.
//    lost    percent of its outline that differs from the ground just outside by less than the eye catches.
//    pull    what draws the eye to it, a pixel on average: to hold a thing against another of the same picture.
//    detail  fine differences of lightness within it: boards, seams, facets. High on a thing nobody has to find
//            is clutter.
//
//  Without the picture without it only the last two can be told, and its size; the others are NaN.
//
//  Which numbers are good enough is the game's to say.
//

namespace NoZ.Diagnostics;

// The first of each for everybody's eyes, Grey in lightness alone, RedGreen the worse of the two red-green blindnesses.
public readonly record struct StandOutNumbers(
    string? Skipped,            // why it wasn't judged; the rest is 0 then
    RectInt Box,                // round the thing
    float Seen,                 // the share of it that nothing hides
    float Size,                 // its height, about, in pixels of a picture 1080 high
    float Stand, float StandGrey, float StandRedGreen,
    float Lost, float LostGrey, float LostRedGreen,
    float Loud,                 // the ground round it: 1 is ordinary
    float Pull, float Detail);

public sealed class StandOutThing
{
    public required bool[] Pixels;      // what is seen of it
    public bool[]? Whole;               // all of it with nothing before it; without: it is taken as wholly seen
    public bool[]? Ground;              // what counts as the ground besides what is right behind it; without: everything round it
    public bool[]? Others;              // things that are neither: no ground, and no outline against them
    public float Fill = 0.32f;          // the share of its height squared that it fills: a standing figure's; 0.785 a ball's
    public float Colour = EyePixels.Colour;     // what colour weighs against lightness; 1 is plain OKLab
}

public static class StandOut
{
    public const float Smallest = 6f;           // pixels at 1080: under it nothing is left to measure
    public const float LeastSeen = 0.5f;        // of less than this, the numbers would be those of a hand or a hat
    public const float LostUnder = 8f;
    private const double Power = 1.5;
    private const float ClearOff = 20f;                 // a flat figure this far from its ground stands off it well
    private const double Behind = 0.5;                  // of its height: so far round it all is behind it
    private const double Quiet = 2.0, QuietGrey = 1.5;  // the pull a pixel of a ground of ordinary loudness

    // The pixels in which two pictures differ by more than `by` of 255 in any channel: what a thing painted plain
    // is, against the same picture without the paint, or painted white against painted black.
    public static bool[] Painted(CapturedFrame a, CapturedFrame b, int by = MomentPictures.Painted)
    {
        if ((a.Width, a.Height) != (b.Width, b.Height)) throw new ArgumentException($"pictures of {a.Width}x{a.Height} and {b.Width}x{b.Height}");
        var (p, q) = (a.Pixels, b.Pixels);
        var o = new bool[a.Width * a.Height];
        for (int i = 0, k = 0; i < o.Length; i++, k += 4)
            o[i] = Math.Abs(p[k] - q[k]) > by || Math.Abs(p[k + 1] - q[k + 1]) > by || Math.Abs(p[k + 2] - q[k + 2]) > by;
        return o;
    }

    public static StandOutNumbers Measure(CapturedFrame with, CapturedFrame? bare, StandOutThing thing)
    {
        int w = with.Width, h = with.Height;
        if (bare != null && (bare.Width, bare.Height) != (w, h) || thing.Pixels.Length != w * h) throw new ArgumentException("the pictures and the thing's pixels are not of one size");
        var seen = thing.Pixels;
        var whole = thing.Whole ?? seen;
        int count = 0, all = 0, x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var i = 0; i < seen.Length; i++)
        {
            if (seen[i]) count++;
            if (!whole[i]) continue;
            all++;
            (x0, y0, x1, y1) = (Math.Min(x0, i % w), Math.Min(y0, i / w), Math.Max(x1, i % w), Math.Max(y1, i / w));
        }
        if (all == 0) return default(StandOutNumbers) with { Skipped = "not in the picture" };
        var box = new RectInt(x0, y0, x1 + 1 - x0, y1 + 1 - y0);
        var scale = h / 1080.0;
        var size = Math.Sqrt(count / (double)thing.Fill);
        var o = new StandOutNumbers { Box = box, Seen = count / (float)all, Size = (float)(size / scale) };
        if (x0 < 2 || y0 < 2 || x1 >= w - 2 || y1 >= h - 2) return o with { Skipped = "cut off by the picture's edge" };
        if (o.Seen < LeastSeen) return o with { Skipped = "less than half of it seen" };
        if (o.Size < Smallest) return o with { Skipped = "too small to judge" };

        var room = Widened(Window(box, w, h), (int)(48 * scale), w, h);
        var (body, ground, others) = (Cut(seen, w, room)!, Cut(thing.Ground, w, room), Cut(thing.Others, w, room));
        if (bare == null)
        {
            var lab = EyePixels.Lab(with, room, colour: thing.Colour);
            var (pulls, sum) = (Pull(lab, scale).Colour, 0.0);
            for (var i = 0; i < body.Length; i++) if (body[i]) sum += pulls[i];
            const float no = float.NaN;
            return o with { Stand = no, StandGrey = no, StandRedGreen = no, Lost = no, LostGrey = no, LostRedGreen = no, Loud = no, Pull = (float)(sum / count), Detail = Detail(lab, body, scale) };
        }
        var (near, plain) = (EyePixels.Distance(body, room.Width, room.Height), Flat(body, room, scale));
        foreach (var sight in (Sight[])[Sight.Everybody, Sight.NoRed, Sight.NoGreen])
        {
            var empty = EyePixels.Lab(bare, room, sight, colour: thing.Colour);
            var own = EyePixels.Lab(with, room, sight, bare, empty, thing.Colour);
            var (stand, grey, loud, pull) = Glance(own, empty, plain, near, body, ground, others, (float)(Behind * size), scale);
            var (lost, lostGrey) = Outline(own, empty, body, others, size);
            o = sight switch
            {
                Sight.Everybody => o with { Stand = stand, StandGrey = grey, Loud = loud, Pull = pull, Detail = Detail(own, body, scale), Lost = lost, LostGrey = lostGrey },
                Sight.NoRed => o with { StandRedGreen = stand, LostRedGreen = lost },
                _ => o with { StandRedGreen = MathF.Min(o.StandRedGreen, stand), LostRedGreen = MathF.Max(o.LostRedGreen, lost) },
            };
        }
        return o;
    }

    // A thing's pull and detail alone, for which no picture without it is needed: what must not be louder than others.
    // Loud: the pull that `part` of its pixels stay under: a thin or patchy thing shouts in some places, and its mean hides it.
    public static (float Pull, float Detail, float Loud) Draws(CapturedFrame with, bool[] pixels, float colour = EyePixels.Colour, float part = 0.75f)
    {
        var lab = EyePixels.Lab(with, new RectInt(0, 0, with.Width, with.Height), colour: colour);
        var scale = with.Height / 1080.0;
        var pull = Pull(lab, scale).Colour;
        var its = pull.Where((_, i) => pixels[i]).ToArray();
        if (its.Length == 0) return default;
        Array.Sort(its);
        return (its.Average(), Detail(lab, pixels, scale), its[(int)(Math.Clamp(part, 0f, 1f) * (its.Length - 1))]);
    }

    // What is taken in at once: 800 by 450 of a picture 1080 high round it, more round a big one, never past the picture.
    public static RectInt Window(RectInt body, int width, int height)
    {
        var scale = height / 1080.0;
        var h = Math.Min(height, Math.Max(450 * scale, body.Height * 1.8));
        h = Math.Min(height, Math.Max(h, body.Width * 1.8 * 9 / 16));
        var w = Math.Min(width, h * 16 / 9);
        var x = Math.Clamp((body.Left + body.Right) / 2.0 - w / 2, 0, width - w);
        var y = Math.Clamp((body.Top + body.Bottom) / 2.0 - h / 2, 0, height - h);
        return new RectInt((int)x, (int)y, (int)(x + w) - (int)x, (int)(y + h) - (int)y);
    }

    // As far round it as the picture goes.
    public static RectInt Widened(RectInt box, int by, int width, int height)
    {
        int x = Math.Max(0, box.X - by), y = Math.Max(0, box.Y - by);
        return new RectInt(x, y, Math.Min(width, box.Right + by) - x, Math.Min(height, box.Bottom + by) - y);
    }

    // What draws the eye at every pixel, in colour and in lightness alone. scale: the picture's height over 1080.
    public static (float[] Colour, float[] Grey) Pull(Planes lab, double scale)
    {
        var n = lab.Pixels;
        var (colour, grey) = (new float[n], new float[n]);
        foreach (var sigma in (double[])[3, 7, 16])
        {
            var (near, far) = (EyePixels.Blur(lab, sigma * scale), EyePixels.Blur(lab, 3 * sigma * scale));
            near.AddApart(far, colour);
            for (var i = 0; i < n; i++) grey[i] += Math.Abs(near.V[i] - far.V[i]) / 3f;
        }
        return (colour, grey);
    }

    // How much of the eye a pixel's pull takes: a pull of twice as much counts for nearly three.
    public static double Loudness(float pull) => pull * MathF.Sqrt(pull);

    // A thing's own of the loudness where it stands: all of it before quiet ground, half when the ground drew as much
    // without it.
    public static double Credit(float with, float bare) => Loudness(with) * with * with / Math.Max(1e-9f, with * with + bare * bare);

    private static bool[]? Cut(bool[]? mask, int width, RectInt box)
    {
        if (mask == null) return null;
        var o = new bool[box.Width * box.Height];
        for (var y = 0; y < box.Height; y++) Array.Copy(mask, (y + box.Y) * width + box.X, o, y * box.Width, box.Width);
        return o;
    }

    // The same figure flat, on a flat ground: what its size and shape alone would draw, whoever looks.
    private static float[] Flat(bool[] body, RectInt room, double scale)
    {
        var flat = new Planes(room.Width, room.Height, 1);
        for (var i = 0; i < body.Length; i++) flat.V[i] = body[i] ? ClearOff : 0f;
        return Pull(flat, scale).Colour;
    }

    // plain: Flat's. near: how far each pixel is from the thing.
    private static (float Stand, float Grey, float Loud, float Pull) Glance(Planes with, Planes bare, float[] plain, float[] near, bool[] body, bool[]? ground, bool[]? others, float behind, double scale)
    {
        var halo = (float)(3 * scale);
        var (own, ownGrey) = Pull(with, scale);
        var (empty, emptyGrey) = Pull(bare, scale);
        double alone = 0, its = 0, itsGrey = 0, all = 0, allGrey = 0, pull = 0;
        int rest = 0, pixels = 0;
        for (var i = 0; i < near.Length; i++)
        {
            if (body[i]) (pull, pixels) = (pull + own[i], pixels + 1);
            if (near[i] <= halo)
            {
                alone += Loudness(plain[i]);
                its += Credit(own[i], empty[i]);
                itsGrey += Credit(ownGrey[i], emptyGrey[i]);
            }
            else if ((ground == null || ground[i] || near[i] <= behind) && (others == null || !others[i]))
            {
                all += Loudness(empty[i]);
                allGrey += Loudness(emptyGrey[i]);
                rest++;
            }
        }
        alone = Math.Max(1e-6, alone);
        // A ground quieter than a quarter of an ordinary one is no quieter to the eye.
        var loud = Math.Max(0.25, all / Math.Max(1, rest) / Math.Pow(Quiet, Power));
        var loudGrey = Math.Max(0.25, allGrey / Math.Max(1, rest) / Math.Pow(QuietGrey, Power));
        return ((float)(its / alone / loud), (float)(itsGrey / alone / loudGrey), (float)loud, (float)(pull / Math.Max(1, pixels)));
    }

    // What a blur of 2.5 pixels of 1080 takes from its lightness, three pixels within its outline and more.
    private static float Detail(Planes with, bool[] body, double scale)
    {
        int w = with.Width, h = with.Height, n = with.Pixels;
        var light = new Planes(w, h, 1);
        Array.Copy(with.V, light.V, n);
        var blurred = EyePixels.Blur(light, Math.Max(0.5, 2.5 * scale));
        var outside = new bool[n];
        for (var i = 0; i < n; i++) outside[i] = !body[i];
        var within = EyePixels.Distance(outside, w, h);
        var deep = (float)Math.Max(1, 3 * scale);
        double sum = 0;
        var count = 0;
        for (var i = 0; i < n; i++)
            if (within[i] > deep) (sum, count) = (sum + Math.Abs(light.V[i] - blurred.V[i]), count + 1);
        return count == 0 ? 0f : (float)(sum / count);
    }

    // Along its outline: its colours close by within against the ground's close by without.
    private static (float Lost, float Grey) Outline(Planes with, Planes bare, bool[] body, bool[]? others, double size)
    {
        int w = with.Width, h = with.Height, n = w * h;
        bool At(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && body[y * w + x];
        bool Any(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && (body[y * w + x] || others != null && others[y * w + x]);
        bool Within(int x, int y) => At(x - 1, y) && At(x + 1, y) && At(x, y - 1) && At(x, y + 1);
        bool Beside(int x, int y) => Any(x - 1, y) || Any(x + 1, y) || Any(x, y - 1) || Any(x, y + 1);
        var sigma = Math.Max(1.5, size * 0.05);
        var (inner, outer) = (new Planes(w, h, 4), new Planes(w, h, 4));
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                // Not the pixels the two are blended in.
                if (body[i] && (sigma <= 1.5 || Within(x, y))) Put(inner, with, i);
                else if (!Any(x, y) && !Beside(x, y)) Put(outer, bare, i);
            }
        var (a, b) = (EyePixels.Blur(inner, sigma), EyePixels.Blur(outer, sigma));
        int count = 0, lost = 0, grey = 0;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (!body[i] || Within(x, y)) continue;
                float p = a.V[3 * n + i], q = b.V[3 * n + i];
                if (p < 0.02f || q < 0.02f) continue;
                float dl = a.V[i] / p - b.V[i] / q, da = a.V[n + i] / p - b.V[n + i] / q, db = a.V[2 * n + i] / p - b.V[2 * n + i] / q;
                count++;
                if (MathF.Sqrt(dl * dl + da * da + db * db) < LostUnder) lost++;
                if (Math.Abs(dl) < LostUnder) grey++;
            }
        return count == 0 ? (100f, 100f) : (100f * lost / count, 100f * grey / count);

        void Put(Planes to, Planes from, int i)
        {
            for (var c = 0; c < 3; c++) to.V[c * n + i] = from.V[c * n + i];
            to.V[3 * n + i] = 1f;
        }
    }
}
