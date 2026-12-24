//
//  `MeshConvert roundness <in.glb|in.mesh> [--json out.json]`: a diagnostic, not a pipeline step:
//  how round a prop really is in plan.
//  Per height band (0.1 .. 0.9 of the height), the mesh is cut by a level plane, a circle
//  is fitted to the cut (points standing out of it, a tap or a handle, are dropped), and rays from
//  its centre find the body's wall every degree (the first wall from the centre, so a tap outside
//  it does not count); each of 8 sectors gets the median of its rays. The spread is
//  (max - min) / mean of the sector radii; a band over Limit (3 %) is not round. Only meaningful
//  for a prop meant to be round.
//
//  Measured in the old Z-up frame so the sectors keep their numbers: x = game x, y = -game z,
//  height = game y. Sector k spans azimuth -180 + 45 k .. -135 + 45 k deg; the front (game +Z,
//  plan -y) is sectors 0-3.
//

using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert;

public static class Roundness
{
    public const int Sectors = 8;
    public static readonly double[] Bands = [0.1, 0.3, 0.5, 0.7, 0.9];
    public const double Limit = 0.03;
    public const int Rays = 360;
    public const double Outlier = 0.06;   // cut points this far from the fitted circle (share of its radius) leave the fit

    public readonly record struct Seg(double Ax, double Ay, double Bx, double By);

    // Vertices (x, y, z) with z up, triangles as index triples.
    public static JsonObject Measure(IReadOnlyList<(double X, double Y, double Z)> co, IReadOnlyList<int> tris)
    {
        double z0 = double.MaxValue, z1 = double.MinValue;
        foreach (var p in co) { z0 = Math.Min(z0, p.Z); z1 = Math.Max(z1, p.Z); }
        var bands = new JsonArray();
        var worst = double.NaN;
        foreach (var h in Bands)
        {
            var seg = CrossSection(co, tris, z0 + h * (z1 - z0));
            if (seg.Count < 8) continue;
            var mid = seg.Select(s => ((s.Ax + s.Bx) * 0.5, (s.Ay + s.By) * 0.5)).ToList();
            var length = seg.Select(s => Math.Sqrt((s.Bx - s.Ax) * (s.Bx - s.Ax) + (s.By - s.Ay) * (s.By - s.Ay))).ToList();
            var (cx, cy, r) = FitCircle(mid, length);
            var (theta, rad) = RayRadii(seg, cx, cy, Rays);
            var sec = new double[Sectors];
            for (var j = 0; j < Sectors; j++)
            {
                var inSector = Enumerable.Range(0, theta.Length).Where(i => SectorOf(theta[i]) == j && double.IsFinite(rad[i])).Select(i => rad[i]).ToList();
                sec[j] = inSector.Count > 0 ? Median(inSector) : double.NaN;
            }
            var good = sec.Where(double.IsFinite).ToList();
            var spread = good.Count == Sectors ? (good.Max() - good.Min()) / Math.Max(good.Average(), 1e-9) : 1.0;
            spread = Math.Round(spread, 4);
            worst = double.IsNaN(worst) ? spread : Math.Max(worst, spread);
            bands.Add(new JsonObject
            {
                ["h"] = h, ["centre"] = new JsonArray(Math.Round(cx, 4), Math.Round(cy, 4)), ["radius"] = Math.Round(r, 4),
                ["sectors"] = new JsonArray([.. sec.Select(s => (JsonNode?)(double.IsFinite(s) ? Math.Round(s, 4) : null))]),
                ["spread"] = spread,
            });
        }
        if (double.IsNaN(worst)) worst = 1.0;
        return new JsonObject { ["bands"] = bands, ["spread"] = Math.Round(worst, 4), ["limit"] = Limit, ["ok"] = bands.Count > 0 && worst <= Limit };
    }

    // The game frame (Y up, front +Z) to the measuring frame.
    public static List<(double X, double Y, double Z)> FromGame(IEnumerable<Vector3> positions) =>
        [.. positions.Select(p => ((double)p.X, -(double)p.Z, (double)p.Y))];

    public static JsonObject MeasureFile(string path)
    {
        List<Vector3> positions;
        var tris = new List<int>();
        if (path.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase))
        {
            var text = MeshText.Read(path);
            positions = text.Vertices;
            foreach (var g in text.Groups)
                foreach (var f in g.Faces)
                    for (var k = 1; k + 1 < f.Vertices.Length; k++) tris.AddRange([f.Vertices[0], f.Vertices[k], f.Vertices[k + 1]]);
        }
        else
        {
            var mesh = PolyMesh.FromGlb(Glb.Load(path));
            positions = mesh.Positions;
            tris.AddRange(mesh.Corners);
        }
        return Measure(FromGame(positions), tris);
    }

    public static string Describe(JsonObject r)
    {
        var lines = new List<string> { $"roundness: spread {r["spread"]!.GetValue<double>():P1} (limit {Limit:P0}) -> {(r["ok"]!.GetValue<bool>() ? "ok" : "NOT ROUND")}" };
        foreach (var b in r["bands"]!.AsArray())
        {
            var s = b!["sectors"]!.AsArray().Select(x => x == null ? "  nan" : x.GetValue<double>().ToString("0.000")).ToList();
            lines.Add($"  h={b["h"]!.GetValue<double>():0.0} r {b["radius"]!.GetValue<double>():0.000}: {string.Join(' ', s.Take(4))} | {string.Join(' ', s.Skip(4))}  spread {b["spread"]!.GetValue<double>():P1}");
        }
        return string.Join('\n', lines);
    }

    // The segments where the triangles cross the level plane at z.
    public static List<Seg> CrossSection(IReadOnlyList<(double X, double Y, double Z)> co, IReadOnlyList<int> tris, double z)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var p in co) { lo = Math.Min(lo, p.Z); hi = Math.Max(hi, p.Z); }
        z += 1e-7 * Math.Max(hi - lo, 1e-9);   // never exactly through a vertex
        var result = new List<Seg>();
        Span<double> px = stackalloc double[2], py = stackalloc double[2];
        for (var t = 0; t + 2 < tris.Count; t += 3)
        {
            var n = 0;
            for (var e = 0; e < 3 && n <= 2; e++)
            {
                var a = co[tris[t + e]];
                var b = co[tris[t + (e + 1) % 3]];
                double da = a.Z - z, db = b.Z - z;
                if (!(da * db < 0)) continue;
                if (n == 2) { n = 3; break; }
                var s = da / (da - db);
                px[n] = a.X + (b.X - a.X) * s;
                py[n] = a.Y + (b.Y - a.Y) * s;
                n++;
            }
            if (n == 2) result.Add(new Seg(px[0], py[0], px[1], py[1]));
        }
        return result;
    }

    // Weighted algebraic (Kasa) circle fit, refitted without the points over Outlier from the circle.
    public static (double Cx, double Cy, double R) FitCircle(IReadOnlyList<(double X, double Y)> pts, IReadOnlyList<double>? weights = null, int rounds = 4)
    {
        var use = Enumerable.Repeat(true, pts.Count).ToArray();
        double cx = 0, cy = 0, r = 0;
        for (var round = 0; round < rounds; round++)
        {
            if (use.Count(u => u) < 3) break;
            // Normal equations of min sum w (x a + y b + c - (x^2 + y^2))^2.
            var m = new double[3, 3];
            var v = new double[3];
            for (var i = 0; i < pts.Count; i++)
            {
                if (!use[i]) continue;
                var w = weights?[i] ?? 1.0;
                var (x, y) = pts[i];
                double[] row = [x, y, 1];
                var rhs = x * x + y * y;
                for (var p = 0; p < 3; p++)
                {
                    v[p] += w * row[p] * rhs;
                    for (var q = 0; q < 3; q++) m[p, q] += w * row[p] * row[q];
                }
            }
            var sol = Solve3(m, v);
            cx = sol[0] / 2;
            cy = sol[1] / 2;
            r = Math.Sqrt(Math.Max(sol[2] + cx * cx + cy * cy, 1e-18));
            var next = new bool[pts.Count];
            for (var i = 0; i < pts.Count; i++)
            {
                var rho = Math.Sqrt((pts[i].X - cx) * (pts[i].X - cx) + (pts[i].Y - cy) * (pts[i].Y - cy));
                next[i] = Math.Abs(rho - r) <= Outlier * r;
            }
            if (next.Count(u => u) < 3 || next.SequenceEqual(use)) break;
            use = next;
        }
        return (cx, cy, r);
    }

    // Per azimuth (rays evenly from -180 deg) the distance from the centre to the first segment
    // beyond near x the median hit (inner junk near the axis skipped); NaN where nothing is hit.
    public static (double[] Theta, double[] Radius) RayRadii(IReadOnlyList<Seg> seg, double cx, double cy, int rays = Rays, double near = 0.5)
    {
        var theta = new double[rays];
        var hits = new List<double>[rays];
        var first = new double[rays];
        for (var k = 0; k < rays; k++)
        {
            theta[k] = -Math.PI + (k + 0.5) * 2 * Math.PI / rays;
            double dx = Math.Cos(theta[k]), dy = Math.Sin(theta[k]);
            hits[k] = [];
            first[k] = double.PositiveInfinity;
            foreach (var s in seg)
            {
                double ax = s.Ax - cx, ay = s.Ay - cy, ex = s.Bx - s.Ax, ey = s.By - s.Ay;
                var den = dx * -ey - dy * -ex;
                if (Math.Abs(den) <= 1e-15) continue;
                var t = (ax * -ey - ay * -ex) / den;
                var u = (dx * ay - dy * ax) / den;
                if (t > 0 && u >= 0 && u <= 1)
                {
                    hits[k].Add(t);
                    first[k] = Math.Min(first[k], t);
                }
            }
        }
        var finite = first.Where(double.IsFinite).ToList();
        var med = finite.Count > 0 ? Median(finite) : 0.0;
        var radius = new double[rays];
        for (var k = 0; k < rays; k++)
        {
            var best = double.PositiveInfinity;
            foreach (var t in hits[k]) if (t > near * med) best = Math.Min(best, t);
            radius[k] = double.IsFinite(best) ? best : double.NaN;
        }
        return (theta, radius);
    }

    public static int SectorOf(double theta) => ((int)Math.Floor((theta + Math.PI) / (2 * Math.PI) * Sectors) % Sectors + Sectors) % Sectors;

    static double Median(List<double> values)
    {
        values.Sort();
        var n = values.Count;
        return n % 2 == 1 ? values[n / 2] : 0.5 * (values[n / 2 - 1] + values[n / 2]);
    }

    static double[] Solve3(double[,] m, double[] v)
    {
        var a = (double[,])m.Clone();
        var b = (double[])v.Clone();
        for (var c = 0; c < 3; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < 3; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c])) pivot = r;
            if (Math.Abs(a[pivot, c]) < 1e-300) return [0, 0, 0];
            if (pivot != c)
            {
                for (var k = 0; k < 3; k++) (a[c, k], a[pivot, k]) = (a[pivot, k], a[c, k]);
                (b[c], b[pivot]) = (b[pivot], b[c]);
            }
            for (var r = c + 1; r < 3; r++)
            {
                var f = a[r, c] / a[c, c];
                for (var k = c; k < 3; k++) a[r, k] -= f * a[c, k];
                b[r] -= f * b[c];
            }
        }
        var x = new double[3];
        for (var r = 2; r >= 0; r--)
        {
            var s = b[r];
            for (var k = r + 1; k < 3; k++) s -= a[r, k] * x[k];
            x[r] = s / a[r, r];
        }
        return x;
    }
}
