//
//  CIE Lab and sRGB (D65 white, the sRGB matrix to 4 decimals), in doubles.
//

namespace MeshConvert;

public readonly record struct Lab(double L, double A, double B)
{
    public double Chroma => Math.Sqrt(A * A + B * B);
    public static Lab operator +(Lab x, Lab y) => new(x.L + y.L, x.A + y.A, x.B + y.B);
    public static Lab operator -(Lab x, Lab y) => new(x.L - y.L, x.A - y.A, x.B - y.B);
    public static Lab operator *(Lab x, double s) => new(x.L * s, x.A * s, x.B * s);
    public double this[int k] => k == 0 ? L : k == 1 ? A : B;
    public double DistanceSquared(Lab o) => (L - o.L) * (L - o.L) + (A - o.A) * (A - o.A) + (B - o.B) * (B - o.B);
    public double Distance(Lab o) => Math.Sqrt(DistanceSquared(o));
}

public static class Colour
{
    private static readonly double[,] M = { { 0.4124, 0.3576, 0.1805 }, { 0.2126, 0.7152, 0.0722 }, { 0.0193, 0.1192, 0.9505 } };
    private static readonly double[] White = [0.95047, 1.0, 1.08883];
    private static readonly double[,] MInv = Invert(M);

    public static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public static double ToSrgb(double c)
    {
        c = Math.Clamp(c, 0.0, 1.0);
        return c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
    }

    public static Lab SrgbToLab(double r, double g, double b)
    {
        double lr = ToLinear(r), lg = ToLinear(g), lb = ToLinear(b);
        Span<double> f = stackalloc double[3];
        for (var k = 0; k < 3; k++)
        {
            var v = (M[k, 0] * lr + M[k, 1] * lg + M[k, 2] * lb) / White[k];
            f[k] = v > 0.008856 ? Math.Cbrt(v) : 7.787 * v + 16.0 / 116.0;
        }
        return new Lab(116 * f[1] - 16, 500 * (f[0] - f[1]), 200 * (f[1] - f[2]));
    }

    public static Lab HexToLab(string hex)
    {
        var (r, g, b) = HexToSrgb(hex);
        return SrgbToLab(r, g, b);
    }

    public static (double R, double G, double B) HexToSrgb(string hex)
    {
        hex = hex.TrimStart('#');
        return (Convert.ToInt32(hex[..2], 16) / 255.0, Convert.ToInt32(hex[2..4], 16) / 255.0, Convert.ToInt32(hex[4..6], 16) / 255.0);
    }

    // Half to even, Math.Round's default.
    public static string SrgbToHex(double r, double g, double b) =>
        $"#{Byte(r):x2}{Byte(g):x2}{Byte(b):x2}";

    private static int Byte(double c) => (int)Math.Clamp(Math.Round(c * 255), 0, 255);

    private static (double, double, double) LabToLinear(double l, double a, double b)
    {
        var fy = (l + 16) / 116;
        double[] f = [fy + a / 500, fy, fy - b / 200];
        Span<double> xyz = stackalloc double[3];
        for (var k = 0; k < 3; k++)
            xyz[k] = (f[k] > 0.206893 ? f[k] * f[k] * f[k] : (f[k] - 16.0 / 116.0) / 7.787) * White[k];
        return (MInv[0, 0] * xyz[0] + MInv[0, 1] * xyz[1] + MInv[0, 2] * xyz[2],
                MInv[1, 0] * xyz[0] + MInv[1, 1] * xyz[1] + MInv[1, 2] * xyz[2],
                MInv[2, 0] * xyz[0] + MInv[2, 1] * xyz[1] + MInv[2, 2] * xyz[2]);
    }

    private static bool Inside((double R, double G, double B) c) =>
        c.R >= -1e-4 && c.R <= 1 + 1e-4 && c.G >= -1e-4 && c.G <= 1 + 1e-4 && c.B >= -1e-4 && c.B <= 1 + 1e-4;

    // lab_to_srgb with the chroma reduced (lightness and hue kept) until the colour is inside sRGB.
    public static (double R, double G, double B) LabToSrgbFit(Lab lab)
    {
        var lin = LabToLinear(lab.L, lab.A, lab.B);
        if (!Inside(lin))
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) * 0.5;
                if (Inside(LabToLinear(lab.L, lab.A * mid, lab.B * mid))) lo = mid;
                else hi = mid;
            }
            lin = LabToLinear(lab.L, lab.A * lo, lab.B * lo);
        }
        return (ToSrgb(lin.Item1), ToSrgb(lin.Item2), ToSrgb(lin.Item3));
    }

    public static string LabToHex(Lab lab)
    {
        var (r, g, b) = LabToSrgbFit(lab);
        return SrgbToHex(r, g, b);
    }

    private static double[,] Invert(double[,] m)
    {
        double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
        var det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        return new[,]
        {
            { (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det },
            { (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det },
            { (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det },
        };
    }
}
