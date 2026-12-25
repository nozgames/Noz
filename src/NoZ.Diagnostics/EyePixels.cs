//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A picture as the eye tells its colours apart, for checks of what is seen in one (StandOut.cs): a plane of
//  numbers for each of lightness and the two hue axes, blurs of it, and how far a pixel is from a mask.
//  The colours are OKLab times 100 with its two hue axes doubled (the "OK2" difference of CSS Color 4):
//  plain OKLab counts a strong colour on a grey wall for less than the eye does. A game whose limits were set on
//  another weight gives its own (`colour`: 1 is plain OKLab).
//

using System.Numerics;

namespace NoZ.Diagnostics;

// Red-green blindness: without the red cones, without the green ones.
public enum Sight { Everybody, NoRed, NoGreen }

public sealed class Planes(int width, int height, int channels)
{
    public readonly int Width = width, Height = height, Channels = channels;
    public readonly float[] V = new float[width * height * channels];       // a channel after the other
    private Planes? _half;

    public int Pixels => Width * Height;
    public Planes Half => _half ??= EyePixels.Halved(this);       // every wide blur of it starts there

    // Adds a third of each pixel's difference to another picture as large.
    public void AddApart(Planes o, float[] to)
    {
        var third = new Vector<float>(3f);
        var i = 0;
        for (; i <= Pixels - Vector<float>.Count; i += Vector<float>.Count)
        {
            var sum = Vector<float>.Zero;
            for (var c = 0; c < Channels; c++)
            {
                var d = new Vector<float>(V, c * Pixels + i) - new Vector<float>(o.V, c * Pixels + i);
                sum += d * d;
            }
            (new Vector<float>(to, i) + Vector.SquareRoot(sum) / third).CopyTo(to, i);
        }
        for (; i < Pixels; i++)
        {
            var sum = 0f;
            for (var c = 0; c < Channels; c++) sum += (V[c * Pixels + i] - o.V[c * Pixels + i]) * (V[c * Pixels + i] - o.V[c * Pixels + i]);
            to[i] += MathF.Sqrt(sum) / 3f;
        }
    }
}

public static class EyePixels
{
    public const float Colour = 2f;         // what the hue axes weigh against lightness

    private static readonly float[] Linear = [.. Enumerable.Range(0, 256).Select(i => i / 255.0).Select(c => (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)))];

    public static (float L, float A, float B) Lab(byte red, byte green, byte blue, Sight sight = Sight.Everybody, float colour = Colour)
    {
        float r = Linear[red], g = Linear[green], b = Linear[blue];
        // Machado, Oliveira and Fernandes 2009, the whole of the blindness.
        if (sight == Sight.NoRed)
            (r, g, b) = (Math.Clamp(0.152286f * r + 1.052583f * g - 0.204868f * b, 0f, 1f), Math.Clamp(0.114503f * r + 0.786281f * g + 0.099216f * b, 0f, 1f), Math.Clamp(-0.003882f * r - 0.048116f * g + 1.051998f * b, 0f, 1f));
        else if (sight == Sight.NoGreen)
            (r, g, b) = (Math.Clamp(0.367322f * r + 0.860646f * g - 0.227968f * b, 0f, 1f), Math.Clamp(0.280085f * r + 0.672501f * g + 0.047413f * b, 0f, 1f), Math.Clamp(-0.011820f * r + 0.042940f * g + 0.968881f * b, 0f, 1f));
        var l = MathF.Cbrt(r * 0.4122214708f + g * 0.5363325363f + b * 0.0514459929f);
        var m = MathF.Cbrt(r * 0.2119034982f + g * 0.6806995451f + b * 0.1073969566f);
        var s = MathF.Cbrt(r * 0.0883024619f + g * 0.2817188376f + b * 0.6299787005f);
        return (100f * (l * 0.2104542553f + m * 0.7936177850f + s * -0.0040720468f),
            100f * colour * (l * 1.9779984951f + m * -2.4285922050f + s * 0.4505937099f),
            100f * colour * (l * 0.0259040371f + m * 0.7827717662f + s * -0.8086757660f));
    }

    // The colours of a part of a picture. `like`, of `its`: another picture's same part, whose colours are taken
    // where the two are alike.
    public static Planes Lab(CapturedFrame picture, RectInt part, Sight sight = Sight.Everybody, CapturedFrame? its = null, Planes? like = null, float colour = Colour)
    {
        var o = new Planes(part.Width, part.Height, 3);
        var n = o.Pixels;
        var p = picture.Pixels;
        like?.V.CopyTo(o.V, 0);
        for (var y = 0; y < o.Height; y++)
            for (var x = 0; x < o.Width; x++)
            {
                var i = y * o.Width + x;
                var at = ((y + part.Y) * picture.Width + x + part.X) * 4;
                if (like != null && its != null && its.Pixels[at] == p[at] && its.Pixels[at + 1] == p[at + 1] && its.Pixels[at + 2] == p[at + 2]) continue;
                (o.V[i], o.V[n + i], o.V[2 * n + i]) = Lab(p[at], p[at + 1], p[at + 2], sight, colour);
            }
        return o;
    }

    // ---- blur ----

    // A gaussian; a wide one on the picture made smaller, which looks the same and costs a fraction.
    public static Planes Blur(Planes g, double sigma)
    {
        if (sigma <= 4 || g.Width < 16 || g.Height < 16) return Gauss(g, sigma);
        // What halving blurs by itself (a box of two, and the way back up) is left out of the rest.
        return Grown(Blur(g.Half, Math.Sqrt(Math.Max(0.25, sigma * sigma - 0.75)) / 2), g.Width, g.Height);
    }

    public static Planes Halved(Planes g)
    {
        var o = new Planes((g.Width + 1) / 2, (g.Height + 1) / 2, g.Channels);
        for (var c = 0; c < g.Channels; c++)
            for (var y = 0; y < o.Height; y++)
            {
                int y0 = c * g.Pixels + 2 * y * g.Width, y1 = c * g.Pixels + Math.Min(2 * y + 1, g.Height - 1) * g.Width;
                for (var x = 0; x < o.Width; x++)
                {
                    int x0 = 2 * x, x1 = Math.Min(2 * x + 1, g.Width - 1);
                    o.V[c * o.Pixels + y * o.Width + x] = 0.25f * (g.V[y0 + x0] + g.V[y0 + x1] + g.V[y1 + x0] + g.V[y1 + x1]);
                }
            }
        return o;
    }

    private static Planes Grown(Planes g, int width, int height)
    {
        var o = new Planes(width, height, g.Channels);
        // Where each column is in between, and the two rows a row is in between, each grown across once.
        var (left, right, part) = (new int[width], new int[width], new float[width]);
        for (var x = 0; x < width; x++)
        {
            var u = Math.Clamp((x + 0.5f) / 2 - 0.5f, 0, g.Width - 1);
            left[x] = (int)u;
            right[x] = Math.Min(left[x] + 1, g.Width - 1);
            part[x] = u - left[x];
        }
        var (upper, lower) = (new float[width], new float[width]);
        for (var c = 0; c < g.Channels; c++)
        {
            var (inUpper, inLower) = (-1, -1);
            for (var y = 0; y < height; y++)
            {
                var v = Math.Clamp((y + 0.5f) / 2 - 0.5f, 0, g.Height - 1);
                int y0 = (int)v, y1 = Math.Min(y0 + 1, g.Height - 1);
                var fy = v - y0;
                if (inUpper != y0 && inLower == y0) (upper, lower, inUpper, inLower) = (lower, upper, inLower, inUpper);
                if (inUpper != y0) Across(y0, upper);
                if (inLower != y1) Across(y1, lower);
                (inUpper, inLower) = (y0, y1);
                var to = o.V.AsSpan(c * o.Pixels + y * width, width);
                var (vy, vz) = (new Vector<float>(fy), new Vector<float>(1 - fy));
                var x = 0;
                for (; x <= width - Vector<float>.Count; x += Vector<float>.Count) (new Vector<float>(upper, x) * vz + new Vector<float>(lower, x) * vy).CopyTo(to[x..]);
                for (; x < width; x++) to[x] = upper[x] * (1 - fy) + lower[x] * fy;
            }

            void Across(int row, float[] to)
            {
                var from = g.V.AsSpan(c * g.Pixels + row * g.Width, g.Width);
                for (var x = 0; x < to.Length; x++) to[x] = from[left[x]] * (1 - part[x]) + from[right[x]] * part[x];
            }
        }
        return o;
    }

    private static Planes Gauss(Planes g, double sigma)
    {
        var r = (int)(4.0 * sigma + 0.5);
        var w = new float[2 * r + 1];
        for (var i = -r; i <= r; i++) w[i + r] = (float)Math.Exp(-0.5 / (sigma * sigma) * i * i);
        var sum = w.Sum();
        for (var i = 0; i < w.Length; i++) w[i] /= sum;
        var o = new Planes(g.Width, g.Height, g.Channels);
        var across = new float[g.Pixels];
        var line = new float[g.Width + 2 * r];
        for (var c = 0; c < g.Channels; c++)
        {
            for (var y = 0; y < g.Height; y++)
            {
                var row = g.V.AsSpan(c * g.Pixels + y * g.Width, g.Width);
                for (var i = 0; i < line.Length; i++) line[i] = row[Mirror(i - r, g.Width)];
                var to = across.AsSpan(y * g.Width, g.Width);
                to.Clear();
                for (var k = 0; k < w.Length; k++) Add(to, line.AsSpan(k, g.Width), w[k]);
            }
            for (var y = 0; y < g.Height; y++)
            {
                var to = o.V.AsSpan(c * g.Pixels + y * g.Width, g.Width);
                for (var k = 0; k < w.Length; k++) Add(to, across.AsSpan(Mirror(y + k - r, g.Height) * g.Width, g.Width), w[k]);
            }
        }
        return o;
    }

    private static void Add(Span<float> to, ReadOnlySpan<float> from, float times)
    {
        var i = 0;
        var v = new Vector<float>(times);
        for (; i <= to.Length - Vector<float>.Count; i += Vector<float>.Count) (new Vector<float>(to[i..]) + v * new Vector<float>(from[i..])).CopyTo(to[i..]);
        for (; i < to.Length; i++) to[i] += times * from[i];
    }

    // d c b a | a b c d | d c b a
    private static int Mirror(int i, int n)
    {
        i = (i % (2 * n) + 2 * n) % (2 * n);
        return i < n ? i : 2 * n - 1 - i;
    }

    // ---- masks ----

    // How far each pixel is from the nearest one of the mask, near enough (steps of 1 and 1.41).
    public static float[] Distance(bool[] mask, int width, int height)
    {
        const float far = 1e6f, across = 1.41421356f;
        var d = new float[mask.Length];
        for (var i = 0; i < d.Length; i++) d[i] = mask[i] ? 0f : far;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x;
                if (x > 0) d[i] = Math.Min(d[i], d[i - 1] + 1f);
                if (y == 0) continue;
                d[i] = Math.Min(d[i], d[i - width] + 1f);
                if (x > 0) d[i] = Math.Min(d[i], d[i - width - 1] + across);
                if (x < width - 1) d[i] = Math.Min(d[i], d[i - width + 1] + across);
            }
        for (var y = height - 1; y >= 0; y--)
            for (var x = width - 1; x >= 0; x--)
            {
                var i = y * width + x;
                if (x < width - 1) d[i] = Math.Min(d[i], d[i + 1] + 1f);
                if (y == height - 1) continue;
                d[i] = Math.Min(d[i], d[i + width] + 1f);
                if (x < width - 1) d[i] = Math.Min(d[i], d[i + width + 1] + across);
                if (x > 0) d[i] = Math.Min(d[i], d[i + width - 1] + across);
            }
        return d;
    }
}
