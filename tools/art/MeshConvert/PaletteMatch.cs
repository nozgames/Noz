//
//  Colour cluster -> palette row -> gradient of the palette.
//
//  A row is a material role a model's colours are matched against. Without a file of rows each of the
//  palette's gradients is one. With one (art.cfg's palette_rows, a JSON) a project says more:
//
//    { "rows": [
//        { "name": "wood", "stops": [[0, "#1e1618"], [1, "#b3946f"]],     the colours matched (not drawn)
//          "gradient": "wood_brown",                                     the gradient drawn (default: the row's name)
//          "house": [0.38, 0.66], "for": ["prop", "weapon"] },            the tones it is used in; the kinds that like it
//        { "name": "fur", "stops": [...], "body": true, "for": ["character"],     never a prop's or weapon's
//          "gradient": [["fur_dark", 0.5], ["fur_light", 1]] },           split by tone
//        { "name": "brass", "stops": [...], "accent": true } ],           small parts only
//      "models": { "crate": { "wood": "wood_pale" } } }                   a model's own gradient for a row
//
//  A row named glow_* is a light: never matched on a character by its colour alone.
//

using System.Text.Json.Nodes;

namespace MeshConvert;

// The rows a match may land on: 51 (u, Lab) samples each, in file order.
public sealed class RowSamples : Dictionary<string, List<(double U, Lab C)>>
{
    public HashSet<string> Accents = [];
    public Dictionary<string, (double Lo, double Hi)> House = [];
}

public sealed class PaletteRows
{
    public int Width = 256, RowHeight = 8;
    public List<string> Names = [];
    // Rows with stops, in file order: name -> 51 (u, Lab) samples.
    public RowSamples All = [];
    public Dictionary<string, (string Gradient, double UpTo)[]> Gradients = [];
    public HashSet<string> Body = [];                                       // never a prop's or a weapon's
    public Dictionary<string, HashSet<string>> Prefer = [];                 // kind -> rows
    public Dictionary<string, Dictionary<string, string>> Models = [];      // model -> row -> gradient

    // The palette itself as rows.
    public static PaletteRows OfPalette(Palette palette)
    {
        var rows = new PaletteRows();
        foreach (var (name, stops) in palette.Stops)
        {
            rows.Names.Add(name);
            rows.Gradients[name] = [(name, 1)];
            if (name.StartsWith("glow_", StringComparison.Ordinal)) rows.All.Accents.Add(name);
            if (stops.Count > 0) rows.All[name] = [.. Enumerable.Range(0, 51).Select(i => (i / 50.0, palette.ColourAt(name, i / 50.0)))];
        }
        return rows;
    }

    public static PaletteRows Load(string path)
    {
        var root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new InvalidDataException($"{path}: empty");
        var rows = new PaletteRows
        {
            Width = (int?)root["width"] ?? 256,
            RowHeight = (int?)root["row_height"] ?? 8,
        };
        foreach (var row in root["rows"]!.AsArray())
        {
            var name = (string)row!["name"]!;
            rows.Names.Add(name);
            rows.Gradients[name] = row["gradient"] switch
            {
                null => [(name, 1)],
                JsonArray split => [.. split.Select(g => ((string)g![0]!, (double)g[1]!))],
                var one => [((string)one!, 1)],
            };
            if (row["house"] is JsonArray house) rows.All.House[name] = ((double)house[0]!, (double)house[1]!);
            if ((bool?)row["accent"] == true) rows.All.Accents.Add(name);
            if ((bool?)row["body"] == true) rows.Body.Add(name);
            foreach (var kind in row["for"] as JsonArray ?? [])
                if (!rows.Prefer.TryAdd((string)kind!, [name])) rows.Prefer[(string)kind!].Add(name);
            if (row["stops"] is not JsonArray stops || stops.Count == 0) continue;
            var pos = stops.Select(s => (double)s![0]!).ToArray();
            var lab = stops.Select(s => Colour.HexToLab((string)s![1]!)).ToArray();
            var samples = new List<(double, Lab)>(51);
            for (var i = 0; i < 51; i++)
            {
                var u = i / 50.0;
                samples.Add((u, new Lab(Interp(u, pos, lab, 0), Interp(u, pos, lab, 1), Interp(u, pos, lab, 2))));
            }
            rows.All[name] = samples;
        }
        foreach (var (model, own) in root["models"] as JsonObject ?? [])
            rows.Models[model] = own!.AsObject().ToDictionary(g => g.Key, g => (string)g.Value!);
        return rows;
    }

    // np.interp: clamped at the ends.
    private static double Interp(double x, double[] xp, Lab[] fp, int k)
    {
        if (x <= xp[0]) return fp[0][k];
        if (x >= xp[^1]) return fp[^1][k];
        for (var i = 1; i < xp.Length; i++)
            if (x <= xp[i])
            {
                var t = (x - xp[i - 1]) / (xp[i] - xp[i - 1]);
                return fp[i - 1][k] + t * (fp[i][k] - fp[i - 1][k]);
            }
        return fp[^1][k];
    }

    // The rows with stops but these, in file order.
    public RowSamples Allowed(ISet<string> excluded)
    {
        var result = new RowSamples { Accents = All.Accents, House = All.House };
        foreach (var (name, s) in All)
            if (!excluded.Contains(name)) result[name] = s;
        return result;
    }

    // The gradient a model's face on a row at tone u is drawn with; null: no such row.
    public string? GradientOf(string model, string row, double u)
    {
        if (Models.TryGetValue(model, out var over) && over.TryGetValue(row, out var g)) return g;
        if (!Gradients.TryGetValue(row, out var target)) return null;
        foreach (var (gradient, upTo) in target)
            if (u <= upTo) return gradient;
        return target[^1].Gradient;
    }
}

public static class PaletteMatch
{
    public const double NeutralChroma = 10.0;
    public const double OtherRow = 12.0;
    public const double AccentMaxShare = 0.05;
    public const double AccentCost = 200.0;

    private static (double L, double C, double H) Lch(Lab c) => (c.L, c.Chroma, Math.Atan2(c.B, c.A));

    public static double HueDistance(Lab a, Lab b)
    {
        var (la, ca, ha) = Lch(a);
        var (lb, cb, hb) = Lch(b);
        if (ca < NeutralChroma && cb < NeutralChroma)
            return Math.Sqrt(Sq(0.6 * (la - lb)) + Sq(ca - cb));
        if (Math.Min(ca, cb) < NeutralChroma)
            return Math.Sqrt(Sq(0.5 * (la - lb)) + Sq(ca - cb));
        var dh = Math.Abs(PyMod((ha - hb) * 180.0 / Math.PI + 180.0, 360.0) - 180.0);
        var trust = Math.Min(1.0, Math.Min(ca, cb) / 20.0) * Math.Min(1.0, Math.Min(la, lb) / 25.0);
        return Math.Sqrt(Sq(0.45 * (la - lb)) + Sq(0.25 * (ca - cb)) + Sq(0.8 * trust * dh));
    }

    public static double PlainDistance(Lab lab, Lab c)
    {
        if (lab.Chroma < NeutralChroma)
        {
            var (la, ca, _) = Lch(lab);
            var (lc, cc, _) = Lch(c);
            return Math.Sqrt(Sq(0.6 * (la - lc)) + Sq(ca - cc));
        }
        return Math.Sqrt(Sq(0.3 * (c.L - lab.L)) + Sq(c.A - lab.A) + Sq(c.B - lab.B));
    }

    public static IEnumerable<(double U, Lab C)> HouseSamples(string row, RowSamples samples)
    {
        var (lo, hi) = samples.House.TryGetValue(row, out var r) ? r : (0.15, 0.85);
        return samples[row].Where(s => lo - 1e-9 <= s.U && s.U <= hi + 1e-9);
    }

    public static double RowCost(Lab lab, string row, RowSamples samples, bool hinted) =>
        hinted ? HouseSamples(row, samples).Min(s => HueDistance(lab, s.C)) : samples[row].Min(s => PlainDistance(lab, s.C));

    public static (double U, double Distance) UOnRow(Lab lab, string row, RowSamples samples, bool clamp = true)
    {
        var list = samples[row];
        var best = list[0];
        var bestKey = double.MaxValue;
        foreach (var s in list)
        {
            var key = Sq(s.C.L - lab.L) + Sq(0.5 * (s.C.A - lab.A)) + Sq(0.5 * (s.C.B - lab.B));
            if (key < bestKey) { bestKey = key; best = s; }
        }
        var u = best.U;
        var c = best.C;
        if (clamp && samples.House.TryGetValue(row, out var house))
        {
            u = Math.Clamp(u, house.Lo, house.Hi);
            var nearest = list[0];
            foreach (var s in list)
                if (Math.Abs(s.U - u) < Math.Abs(nearest.U - u)) nearest = s;
            c = nearest.C;
        }
        return (u, c.Distance(lab));
    }

    public static (List<string> Rows, List<double> Costs) Assign(IReadOnlyList<Lab> colours, IReadOnlyList<double> shares,
        RowSamples samples, IEnumerable<string>? hints = null, ISet<string>? prefer = null,
        double penalty = 5.0, bool largeAccents = false)
    {
        var hintList = (hints ?? []).Where(samples.ContainsKey).ToList();
        var rowsAll = samples.Keys.ToList();
        var n = colours.Count;
        var accentRoom = hintList.Count == 0 || hintList.Any(h => !samples.Accents.Contains(h));

        double Cost(int i, string row)
        {
            var hinted = hintList.Contains(row);
            var c = RowCost(colours[i], row, samples, hinted);
            if (hintList.Count > 0 && !hinted) c += OtherRow;
            else if (hintList.Count == 0 && prefer is { Count: > 0 } && !prefer.Contains(row)) c += penalty;
            // A painted cart or a gold trophy can have a large area of a requested accent.
            // Keep the usual penalty for incidental colours, even with this option enabled.
            if (samples.Accents.Contains(row) && accentRoom && !(largeAccents && hinted) && shares[i] > AccentMaxShare)
                c += AccentCost * (shares[i] - AccentMaxShare);
            return c;
        }

        var table = new Dictionary<(int, string), double>();
        for (var i = 0; i < n; i++)
            foreach (var r in rowsAll)
                table[(i, r)] = Cost(i, r);
        string MinBy(int i, IEnumerable<string> rows)
        {
            string? best = null;
            var bestCost = double.MaxValue;
            foreach (var r in rows)
                if (table[(i, r)] < bestCost) { bestCost = table[(i, r)]; best = r; }
            return best!;
        }
        var bestOther = Enumerable.Range(0, n).Select(i => MinBy(i, rowsAll)).ToList();
        if (hintList.Count == 0)
            return (bestOther, bestOther.Select((r, i) => table[(i, r)]).ToList());
        var choice = Enumerable.Range(0, n).Select(i => MinBy(i, hintList.Append(bestOther[i]).Distinct())).ToList();
        return (choice, choice.Select((r, i) => table[(i, r)]).ToList());
    }

    // Clusters on one row become one material unless their u differ by over splitU and both
    // cover splitShare of the area. Returns a material index per cluster and the materials' rows.
    public static (int[] Material, List<string> Rows) Group(IReadOnlyList<string> rows, IReadOnlyList<double> us, IReadOnlyList<double> shares,
        int maxMaterials, double splitU = 0.3, double splitShare = 0.06)
    {
        var n = rows.Count;
        var mat = Enumerable.Repeat(-1, n).ToArray();
        var groups = new List<(string Row, List<int> Members)>();
        foreach (var i in Enumerable.Range(0, n).OrderBy(i => -shares[i]))
        {
            var placed = false;
            for (var g = 0; g < groups.Count; g++)
            {
                var (row, members) = groups[g];
                if (row != rows[i]) continue;
                var gs = members.Sum(j => shares[j]);
                var gu = members.Sum(j => us[j] * shares[j]) / Math.Max(gs, 1e-12);
                if (Math.Abs(us[i] - gu) <= splitU || shares[i] < splitShare || gs < splitShare)
                {
                    members.Add(i);
                    mat[i] = g;
                    placed = true;
                    break;
                }
            }
            if (!placed)
            {
                groups.Add((rows[i], [i]));
                mat[i] = groups.Count - 1;
            }
        }
        while (groups.Count > maxMaterials)
        {
            var share = groups.Select(g => g.Members.Sum(j => shares[j])).ToList();
            var small = ArgMin(share);
            var row = groups[small].Row;
            var same = Enumerable.Range(0, groups.Count).Where(g => g != small && groups[g].Row == row).ToList();
            int into;
            if (same.Count > 0) into = same[0];
            else
            {
                into = 0;
                var best = double.MinValue;
                for (var g = 0; g < share.Count; g++)
                {
                    var v = g != small ? share[g] : -1;
                    if (v > best) { best = v; into = g; }
                }
            }
            groups[into].Members.AddRange(groups[small].Members);
            groups.RemoveAt(small);
            for (var g = 0; g < groups.Count; g++)
                foreach (var j in groups[g].Members)
                    mat[j] = g;
        }
        return (mat, groups.Select(g => g.Row).ToList());
    }

    public static int ArgMin(IReadOnlyList<double> v)
    {
        var best = 0;
        for (var i = 1; i < v.Count; i++)
            if (v[i] < v[best]) best = i;
        return best;
    }

    public static double Sq(double x) => x * x;
    public static double PyMod(double a, double m) => a - m * Math.Floor(a / m);
}
