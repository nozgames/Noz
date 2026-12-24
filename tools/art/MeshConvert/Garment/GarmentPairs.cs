//
//  Item against item in a kit (`garment check <kit>`): each pair of items near enough to meet,
//  at rest, in every pose and every clip frame, posed by the same bone moves: how many edges of
//  one go through faces of the other (`cross`), and how near their nearest vertices come
//  (`near`, either way). Items are fitted to the skin one by one, so nothing keeps one off
//  another: two that cross at rest are one fault, two that cross in motion another. Items worn
//  over items (one hiding the other's faces) are not supported: see the README.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class PairNumbers
{
    public int A, B;
    public string Row = "";
    public int Frame = -1;
    public int Crossings, Rows;
    public float Nearest = float.MaxValue;
    public Vector3 At, Way;
    public bool Hard;
}

public static class GarmentPairs
{
    // Pairs whose items' boxes at rest are within a share of the body's height of each other: the
    // others never meet (a helmet and a foot wrap).
    public const float Near = 0.12f;

    public static List<(int A, int B)> Pairs(Composed worn)
    {
        var pairs = new List<(int, int)>();
        var h = worn.Body.Mesh.H;
        for (var a = 0; a < worn.Items.Count; a++)
            for (var b = a + 1; b < worn.Items.Count; b++)
            {
                var gap = Vector3.Max(Vector3.Max(worn.Items[a].Mesh.Min - worn.Items[b].Mesh.Max, worn.Items[b].Mesh.Min - worn.Items[a].Mesh.Max), Vector3.Zero).Length();
                if (gap < Near * h) pairs.Add((a, b));
            }
        return pairs;
    }

    public static PairNumbers Measure(Composed worn, int a, int b, Vector3[] pa, Vector3[] pb)
    {
        var m = new PairNumbers { A = a, B = b };
        var ta = worn.Items[a].Mesh.Tris;
        var tb = worn.Items[b].Mesh.Tris;
        var sa = new TriSurface(pa, ta);
        var sb = new TriSurface(pb, tb);
        var crossings = 0;
        var gate = new object();
        void Count(Vector3[] from, (int A, int B, int C)[] tris, TriSurface through)
        {
            foreach (var (i, j) in GarmentFit.Edges(tris))
            {
                var hit = through.Segment(from[i], from[j]);
                if (hit < 0) continue;
                lock (gate)
                {
                    if (crossings++ == 0)
                    {
                        m.At = (from[i] + from[j]) * 0.5f;
                        m.Way = through.FaceNormal[hit];
                    }
                }
            }
        }
        Count(pa, ta, sb);
        Count(pb, tb, sa);
        m.Crossings = crossings;
        var near = float.MaxValue;
        var nearAt = Vector3.Zero;
        foreach (var q in pa)
        {
            var hit = sb.Closest(q, near);
            if (hit.Found && hit.Distance < near) { near = hit.Distance; nearAt = q; }
        }
        foreach (var q in pb)
        {
            var hit = sa.Closest(q, near);
            if (hit.Found && hit.Distance < near) { near = hit.Distance; nearAt = q; }
        }
        m.Nearest = near;
        if (crossings == 0) { m.At = nearAt; m.Way = Vector3.UnitZ; }
        return m;
    }

    // Every near pair over rest, the poses and the clips: per pair its worst row (most crossings,
    // then nearest), and every row that crosses.
    public static List<PairNumbers> Run(Composed worn, List<PoseDef> poses, IReadOnlyList<string> clips, int step)
    {
        var tally = new PairTally(worn);
        if (!tally.Any) return tally.Result;
        tally.Add("rest", -1, false, k => worn.Items[k].Mesh.P);
        foreach (var pose in poses.Where(p => p.Name != "rest"))
        {
            var posed = PoseTest.Apply(worn.Body, pose);
            tally.Add("pose " + pose.Name, -1, pose.Hard, k => PoseTest.Skin(worn.Items[k], posed.Move, false).P);
        }
        foreach (var clip in clips)
        {
            var play = ClipPlayback.Load(worn.Body, clip);
            var name = Path.GetFileNameWithoutExtension(clip);
            for (var f = 0; f < play.Frames; f += Math.Max(1, step))
            {
                var posed = play.Skin(f);
                tally.Add(name, f, false, k => PoseTest.Skin(worn.Items[k], posed.Move, false).P);
            }
        }
        return tally.Result;
    }

    private static string Name(Composed worn, int k) => Path.GetFileNameWithoutExtension(worn.Items[k].Path);

    public static JsonObject Json(Composed worn, List<PairNumbers> rows)
    {
        var pairs = new JsonArray();
        foreach (var group in rows.GroupBy(r => (r.A, r.B)))
        {
            var judged = group.Where(r => !r.Hard).ToList();
            var worst = judged.OrderByDescending(r => r.Crossings).ThenBy(r => r.Nearest).First();
            pairs.Add(new JsonObject
            {
                ["a"] = Name(worn, group.Key.A), ["b"] = Name(worn, group.Key.B),
                ["rest"] = Row(group.First(r => r.Row == "rest")),
                ["worst"] = Row(worst),
                ["crossingRows"] = new JsonArray(judged.Where(r => r.Crossings > 0).Select(r => (JsonNode)$"{Stage(r)} {r.Crossings}").ToArray()),
                ["nearest"] = Math.Round(judged.Min(r => r.Nearest), 4),
            });
        }
        return new JsonObject { ["near"] = Near, ["pairs"] = pairs };

        static JsonObject Row(PairNumbers r) => new()
        {
            ["row"] = r.Row, ["frame"] = r.Frame, ["crossings"] = r.Crossings, ["nearest"] = r.Nearest == float.MaxValue ? null : Math.Round(r.Nearest, 4),
            ["at"] = new JsonArray(Math.Round(r.At.X, 4), Math.Round(r.At.Y, 4), Math.Round(r.At.Z, 4)),
        };
    }

    private static string Stage(PairNumbers r) => r.Frame >= 0 ? $"{r.Row}:{r.Frame}" : r.Row.StartsWith("pose ", StringComparison.Ordinal) ? r.Row[5..] : r.Row;

    public static string Text(Composed worn, List<PairNumbers> rows)
    {
        var sb = new StringBuilder("items against items (pairs whose boxes at rest are within " + (Near * 100).ToString("0") + "% of the body's height; cross: edges of one through faces of the other; near: their nearest vertices):\n");
        if (rows.Count == 0) return sb.Append("  no two items near enough to meet\n").ToString();
        foreach (var group in rows.GroupBy(r => (r.A, r.B)))
        {
            var rest = group.First(r => r.Row == "rest");
            var judged = group.Where(r => !r.Hard).ToList();
            var crossing = judged.Where(r => r.Crossings > 0).ToList();
            var nearest = judged.OrderBy(r => r.Nearest).First();
            sb.Append($"  {Name(worn, group.Key.A)} / {Name(worn, group.Key.B)}: rest cross {rest.Crossings}, near {rest.Nearest * 1000:0.0} mm; nearest in motion {nearest.Nearest * 1000:0.0} mm ({Stage(nearest)}); ");
            sb.Append(crossing.Count == 0 ? "no row crosses\n" : $"{crossing.Count} rows cross: {string.Join(", ", crossing.OrderByDescending(r => r.Crossings).Take(6).Select(r => $"{Stage(r)} {r.Crossings}"))}\n");
        }
        return sb.ToString();
    }

    // One fault a pair: crossing at rest (the fit), or in motion (the items' weights or the clip).
    public static List<Fault> Faults(Composed worn, List<PairNumbers> rows, string kitName)
    {
        var faults = new List<Fault>();
        foreach (var group in rows.GroupBy(r => (r.A, r.B)))
        {
            var (a, b) = (Name(worn, group.Key.A), Name(worn, group.Key.B));
            var rest = group.First(r => r.Row == "rest");
            if (rest.Crossings > 0)
                faults.Add(new Fault
                {
                    Kind = "items", Key = $"items|rest|{a}|{b}", Row = "rest", Value = rest.Crossings, Limit = 0, Unit = "edges", Whose = "garment",
                    What = $"{a} and {b} cross at rest: {rest.Crossings} edges of one through the other", Where = $"{a} / {b}",
                    Why = "each item is fitted to the skin alone: nothing keeps one off the other where they lie on the same skin",
                    Fix = $"move one off the other: MeshConvert garment place {a}.mesh nudge <dx> <dy> <dz> (or lay ... --at), or the outer one's fit gap larger (garment fit {b}.mesh gap <m>); one item over another is not supported",
                    At = rest.At, Way = rest.Way,
                });
            var moving = group.Where(r => !r.Hard && r.Row != "rest" && r.Crossings > 0).OrderByDescending(r => r.Crossings).ToList();
            if (moving.Count > 0)
            {
                var worst = moving[0];
                faults.Add(new Fault
                {
                    Kind = "items", Key = $"items|motion|{a}|{b}", Row = worst.Row, Frame = worst.Frame, Value = worst.Crossings, Limit = 0, Unit = "edges", Whose = "garment",
                    What = $"{a} and {b} cross in {Stage(worst)}: {worst.Crossings} edges", Where = $"{a} / {b}",
                    Why = "the two follow different bones there and meet (a wrist past a hem, a band over a band)",
                    Fix = $"where they meet: the outer one's fit gap, or its weights toward the inner one's bones (garment weight {b}.mesh assign ... --where \"sphere {worst.At.X:0.###} {worst.At.Y:0.###} {worst.At.Z:0.###} 0.04\")",
                    Also = moving.Skip(1).Take(5).Select(r => $"{Stage(r)} {r.Crossings} edges").ToList(),
                    At = worst.At, Way = worst.Way,
                });
            }
        }
        return [.. faults.OrderByDescending(f => f.Value)];
    }
}

// The item-against-item rows as the stances come (GarmentPairs.Run's, or a check's shared stances:
// GarmentCheck.Rows' `stance`): per pair and row the worst stance.
public sealed class PairTally(Composed worn)
{
    private readonly List<(int A, int B)> _pairs = GarmentPairs.Pairs(worn);
    public readonly List<PairNumbers> Result = [];
    public bool Any => _pairs.Count > 0;

    public void Add(string row, int frame, bool hard, Func<int, Vector3[]> at)
    {
        if (_pairs.Count == 0) return;
        var positions = new Dictionary<int, Vector3[]>();
        Vector3[] P(int k) => positions.TryGetValue(k, out var p) ? p : positions[k] = at(k);
        foreach (var (a, b) in _pairs)
        {
            var m = GarmentPairs.Measure(worn, a, b, P(a), P(b));
            m.Row = row;
            m.Frame = frame;
            m.Hard = hard;
            m.Rows = 1;
            var worst = Result.FindIndex(r => r.A == a && r.B == b && r.Row == row);
            if (worst < 0) Result.Add(m);
            else if ((m.Crossings, -m.Nearest).CompareTo((Result[worst].Crossings, -Result[worst].Nearest)) > 0) Result[worst] = m;
        }
    }
}
