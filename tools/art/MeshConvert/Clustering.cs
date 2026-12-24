//
//  Colour statistics for the palette step: k-means, the merge of near clusters, a colour moved from
//  one spread to another, the median over a vertex ring. k-means++ seeds come from
//  System.Random(seed), so a run gives the same clusters every time.
//

namespace MeshConvert;

public static class Clustering
{
    public const double NeutralChroma = 10.0;
    public const double Accent = 25.0;
    public const double AccentShare = 0.003;

    // Median and percentile (linear interpolation).
    public static double Median(Span<double> values)
    {
        values.Sort();
        var n = values.Length;
        return n == 0 ? double.NaN : n % 2 == 1 ? values[n / 2] : (values[n / 2 - 1] + values[n / 2]) * 0.5;
    }

    public static double Percentile(IEnumerable<double> values, double q)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0) return 0;
        var pos = q / 100.0 * (sorted.Length - 1);
        var i = (int)Math.Floor(pos);
        var j = Math.Min(i + 1, sorted.Length - 1);
        return sorted[i] + (pos - i) * (sorted[j] - sorted[i]);
    }

    public static int Nearest(Lab p, IReadOnlyList<Lab> centres)
    {
        var best = 0;
        var bestD = double.MaxValue;
        for (var j = 0; j < centres.Count; j++)
        {
            var d = p.DistanceSquared(centres[j]);
            if (d < bestD) { bestD = d; best = j; }
        }
        return best;
    }

    private static int Choose(Random rng, double[] weights)
    {
        var total = 0.0;
        foreach (var w in weights) total += w;
        var r = rng.NextDouble() * total;
        for (var i = 0; i < weights.Length; i++)
        {
            r -= weights[i];
            if (r < 0) return i;
        }
        for (var i = weights.Length - 1; i >= 0; i--)
            if (weights[i] > 0) return i;
        return 0;
    }

    // K-means++ seeding (area weighted), then up to `iterations` Lloyd steps
    // (each centre updated in turn from the labels of the step), stopping when none moves 1e-3.
    public static List<Lab> KMeans(IReadOnlyList<Lab> points, IReadOnlyList<double> weights, int k, int seed = 0, int iterations = 60)
    {
        var rng = new Random(seed);
        var n = points.Count;
        var w = weights.ToArray();
        var centres = new List<Lab> { points[Choose(rng, w)] };
        var d = new double[n];
        for (var i = 0; i < n; i++) d[i] = points[i].DistanceSquared(centres[0]);
        var q = new double[n];
        for (var c = 1; c < k; c++)
        {
            for (var i = 0; i < n; i++) q[i] = d[i] * w[i];
            var next = points[Choose(rng, q)];
            centres.Add(next);
            for (var i = 0; i < n; i++) d[i] = Math.Min(d[i], points[i].DistanceSquared(next));
        }
        var label = new int[n];
        for (var it = 0; it < iterations; it++)
        {
            for (var i = 0; i < n; i++) label[i] = Nearest(points[i], centres);
            var sum = new double[k, 3];
            var wsum = new double[k];
            for (var i = 0; i < n; i++)
            {
                var j = label[i];
                sum[j, 0] += points[i].L * w[i];
                sum[j, 1] += points[i].A * w[i];
                sum[j, 2] += points[i].B * w[i];
                wsum[j] += w[i];
            }
            var moved = 0.0;
            var any = new bool[k];
            foreach (var j in label) any[j] = true;
            for (var j = 0; j < k; j++)
            {
                if (!any[j]) continue;
                var c = new Lab(sum[j, 0] / wsum[j], sum[j, 1] / wsum[j], sum[j, 2] / wsum[j]);
                moved = Math.Max(moved, Math.Max(Math.Abs(c.L - centres[j].L), Math.Max(Math.Abs(c.A - centres[j].A), Math.Abs(c.B - centres[j].B))));
                centres[j] = c;
            }
            if (moved < 1e-3) break;
        }
        return centres;
    }

    // Area-weighted k-means with 2 x k centres (at least 10), merged down
    // to at most k: pairs closer than `merge` (near-neutral pairs up to 2.2 x that) and clusters
    // under `minShare` of the area unless a distinct accent. Centres and shares, largest first.
    public static (List<Lab> Centres, List<double> Shares) ClusterLab(IReadOnlyList<Lab> lab, IReadOnlyList<double> area, int k,
        double merge, double minShare, int seed = 0)
    {
        var n = lab.Count;
        var total = area.Sum();
        var centres = KMeans(lab, area, Math.Max(1, Math.Min(Math.Max(10, 2 * k), n)), seed);
        var label = new int[n];
        double[] Shares()
        {
            var s = new double[centres.Count];
            for (var i = 0; i < n; i++) s[label[i]] += area[i];
            for (var j = 0; j < s.Length; j++) s[j] /= total;
            return s;
        }
        while (true)
        {
            for (var i = 0; i < n; i++) label[i] = Nearest(lab[i], centres);
            var share = Shares();
            // Centres to their members' weighted means (an empty one stays).
            var sum = new double[centres.Count, 3];
            var wsum = new double[centres.Count];
            for (var i = 0; i < n; i++)
            {
                var j = label[i];
                sum[j, 0] += lab[i].L * area[i];
                sum[j, 1] += lab[i].A * area[i];
                sum[j, 2] += lab[i].B * area[i];
                wsum[j] += area[i];
            }
            var members = new bool[centres.Count];
            foreach (var j in label) members[j] = true;
            for (var j = 0; j < centres.Count; j++)
                if (members[j])
                {
                    var wj = Math.Max(wsum[j], 1e-12);
                    centres[j] = new Lab(sum[j, 0] / wj, sum[j, 1] / wj, sum[j, 2] / wj);
                }
            if (centres.Count <= 1) break;

            var m = centres.Count;
            var d = new double[m, m];
            for (var a = 0; a < m; a++)
                for (var b = 0; b < m; b++)
                    d[a, b] = centres[a].Distance(centres[b]) + (a == b ? 1e9 : 0);
            var (i0, j0) = ArgMin2(d, m, (_, _) => true);
            var chroma = centres.Select(c => c.Chroma).ToArray();
            int ci = i0, cj = j0;
            if (d[i0, j0] >= merge)
            {
                var (ni, nj) = ArgMin2(d, m, (a, b) => chroma[a] < NeutralChroma && chroma[b] < NeutralChroma);
                var dn = chroma[ni] < NeutralChroma && chroma[nj] < NeutralChroma ? d[ni, nj] : 1e9;
                if (dn < merge * 2.2) (ci, cj) = (ni, nj);
            }
            if (m > k) (ci, cj) = (i0, j0);
            var bothNeutral = chroma[ci] < NeutralChroma && chroma[cj] < NeutralChroma;
            if (m > k || d[ci, cj] < merge * (bothNeutral ? 2.2 : 1.0))
            {
                var wsh = share[ci] + share[cj];
                centres[ci] = (centres[ci] * share[ci] + centres[cj] * share[cj]) * (1.0 / Math.Max(wsh, 1e-12));
                centres.RemoveAt(cj);
                continue;
            }
            var folded = false;
            foreach (var small in Enumerable.Range(0, m).OrderBy(j => share[j]))
            {
                if (share[small] >= minShare) break;
                var nearestOther = double.MaxValue;
                for (var b = 0; b < m; b++) nearestOther = Math.Min(nearestOther, d[small, b]);
                var accent = nearestOther > Accent && share[small] >= AccentShare;
                if (!accent)
                {
                    centres.RemoveAt(small);
                    folded = true;
                    break;
                }
            }
            if (folded) continue;
            break;
        }
        for (var i = 0; i < n; i++) label[i] = Nearest(lab[i], centres);
        var final = Shares();
        var order = Enumerable.Range(0, centres.Count).OrderBy(j => -final[j]).ToList();
        return (order.Select(j => centres[j]).ToList(), order.Select(j => final[j]).ToList());
    }

    // The first minimum, row-major (np.argmin + unravel_index) among the pairs `ok` allows (the
    // diagonal holds 1e9).
    private static (int, int) ArgMin2(double[,] d, int m, Func<int, int, bool> ok)
    {
        var best = double.MaxValue;
        (int, int) at = (0, 0);
        for (var a = 0; a < m; a++)
            for (var b = 0; b < m; b++)
            {
                var v = ok(a, b) ? d[a, b] : 1e9;
                if (v < best) { best = v; at = (a, b); }
            }
        return at;
    }

    // ---- colour transfer toward the concept ----

    public static (Lab Mean, Lab Std, double Chroma) Stats(IReadOnlyList<Lab> lab, IReadOnlyList<double>? weights = null)
    {
        var n = lab.Count;
        var w = weights ?? Enumerable.Repeat(1.0, n).ToArray();
        var total = w.Sum();
        double l = 0, a = 0, b = 0, c = 0;
        for (var i = 0; i < n; i++)
        {
            l += lab[i].L * w[i];
            a += lab[i].A * w[i];
            b += lab[i].B * w[i];
            c += lab[i].Chroma * w[i];
        }
        var mean = new Lab(l / total, a / total, b / total);
        double sl = 0, sa = 0, sb = 0;
        for (var i = 0; i < n; i++)
        {
            sl += PaletteMatch.Sq(lab[i].L - mean.L) * w[i];
            sa += PaletteMatch.Sq(lab[i].A - mean.A) * w[i];
            sb += PaletteMatch.Sq(lab[i].B - mean.B) * w[i];
        }
        return (mean, new Lab(Math.Sqrt(sl / total), Math.Sqrt(sa / total), Math.Sqrt(sb / total)), c / total);
    }

    // Lightness by mean and spread, chroma by the ratio of mean chromas; hue kept.
    public static Lab Transfer(Lab lab, (Lab Mean, Lab Std, double Chroma) src, (Lab Mean, Lab Std, double Chroma) reference)
    {
        var ratio = Math.Clamp(reference.Std.L / Math.Max(src.Std.L, 1e-6), 0.6, 1.6);
        var l = Math.Clamp((lab.L - src.Mean.L) * ratio + reference.Mean.L, 0, 100);
        var gain = Math.Clamp(reference.Chroma / Math.Max(src.Chroma, 1e-6), 0.8, 1.5);
        return new Lab(l, lab.A * gain, lab.B * gain);
    }

    // Each face's colour becomes the per-channel median over its vertex
    // ring (the faces sharing a vertex with it, itself included), `passes` times.
    public static Lab[] MedianFilter(Lab[] colour, int[][] ring, int passes)
    {
        var current = colour;
        var buffer = new double[ring.Length == 0 ? 0 : ring.Max(r => r.Length)];
        for (var p = 0; p < passes; p++)
        {
            var next = new Lab[current.Length];
            for (var f = 0; f < current.Length; f++)
            {
                var r = ring[f];
                var v = buffer.AsSpan(0, r.Length);
                for (var i = 0; i < r.Length; i++) v[i] = current[r[i]].L;
                var l = Median(v);
                for (var i = 0; i < r.Length; i++) v[i] = current[r[i]].A;
                var a = Median(v);
                for (var i = 0; i < r.Length; i++) v[i] = current[r[i]].B;
                next[f] = new Lab(l, a, Median(v));
            }
            current = next;
        }
        return current;
    }
}
