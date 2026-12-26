//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A hem with a notch: where the cloth ends, or folds back, its edge runs as that of the other side of the body does and then goes in or out for
//  a few points where that one doesn't. A step that took one side alone leaves it, a corner that was drawn along. What is cut unlike on the whole is
//  meant so, and so is a notch that both sides have. The number is how far it lies from the other's.
//  Told only against an earlier mesh that had none: some of the best bodies have a collar or a cuff that is a little unlike the other side's.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class RoughBorders
{
    private const float Folds = 0.35f;                  // the cosine between the two faces of an edge that ends the cloth
    private const float Alike = 0.0028f, Deep = 0.0065f, Deepest = 0.035f;      // of the height, 5 mm, 12 mm and 6 cm: as the other side's; a notch; more is another cut
    private const float LongHem = 0.05f, Matched = 0.35f;        // of the height, 9 cm; how much of it runs as the other side's

    private IEnumerable<Rough> Notches()
    {
        var hems = new Dictionary<int, List<int>>();
        var all = new List<(int A, int B)>();
        foreach (var ((a, b), its) in _edges)
        {
            if (its.Count > 2 || its.Count == 2 && Vector3.Dot(Unit(_areas[its[0]]), Unit(_areas[its[1]])) > Folds) continue;
            all.Add((a, b));
            foreach (var (from, to) in new[] { (a, b), (b, a) }) if (hems.TryGetValue(from, out var there)) there.Add(to); else hems[from] = [to];
        }
        if (all.Count < 8) return [];
        var (middle, cell) = (MeshMiddle.Of(_mesh.Vertices), Deepest * _height);
        (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        var grid = new Dictionary<(int, int, int), List<(int A, int B)>>();
        foreach (var e in all)
        {
            var (p, q) = (_points[e.A], _points[e.B]);
            var pieces = 1 + (int)(Vector3.Distance(p, q) / (cell * 0.5f));
            for (var i = 0; i <= pieces; i++) if (Cell(Vector3.Lerp(p, q, i / (float)pieces)) is var c && (grid.TryGetValue(c, out var there) ? there : grid[c] = []) is var list && !list.Contains(e)) list.Add(e);
        }
        // How far a place lies, mirrored, from the edges over there.
        float Off(Vector3 p)
        {
            var (at, least) = (p with { X = 2f * middle - p.X }, cell);
            var (x, y, z) = Cell(at);
            for (var i = 0; i < 27; i++)
                foreach (var (a, b) in grid.GetValueOrDefault((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1)) ?? [])
                    least = MathF.Min(least, Vector3.Distance(at, Choice.OnLine(at, _points[a], _points[b])));
            return least;
        }

        var (done, found) = (new HashSet<(int, int)>(), new List<Rough>());
        foreach (var (start, ways) in hems.OrderBy(h => h.Value.Count == 2).ThenBy(h => h.Key))
            foreach (var second in ways)
            {
                if (!done.Add(MeshTopology.Key(start, second))) continue;
                var line = new List<int> { start, second };
                while (hems[line[^1]] is { Count: 2 } two && line[^1] != start && (two[0] == line[^2] ? two[1] : two[0]) is var to && done.Add(MeshTopology.Key(line[^1], to))) line.Add(to);
                if (One(line) is { } notch) found.Add(notch);
            }
        // Both sides are unlike each other by it: the one that has the longer way round is the one with the notch.
        return [.. found.GroupBy(r => (MathF.Round(r.At.Y / (cell * 2f)), MathF.Round(MathF.Abs(r.At.X - middle) / (cell * 2f)))).Select(g => g.MaxBy(r => r.Turn)!)];

        Rough? One(List<int> line)
        {
            var round = line[0] == line[^1];
            if (round) line.RemoveAt(line.Count - 1);
            var n = line.Count;
            if (n < 6) return null;
            float Step(int i) => Vector3.Distance(_points[line[i % n]], _points[line[(i + 1) % n]]);
            var length = Enumerable.Range(0, round ? n : n - 1).Sum(Step);
            if (length < LongHem * _height) return null;
            float[] off = [.. line.Select(p => Off(_points[p]))];
            var like = Enumerable.Range(0, round ? n : n - 1).Where(i => MathF.Max(off[i], off[(i + 1) % n]) < Alike * _height).Sum(Step);
            if (like < Matched * length) return null;
            var (worst, deep) = (-1, Deep * _height);
            for (var i = 0; i < n; i++) if (off[i] > deep && off[i] < cell * 0.99f) (worst, deep) = (i, off[i]);
            if (worst < 0) return null;
            // It comes back to the other's line on both sides of it.
            var (from, to) = (worst, worst);
            while (off[(from + n) % n] >= Alike * _height && worst - from < n) { from--; if (!round && from < 0) return null; }
            while (off[to % n] >= Alike * _height && to - worst < n) { to++; if (!round && to >= n) return null; }
            var (a, b) = (_points[line[(from + n) % n]], _points[line[to % n]]);
            var (way, across) = (Enumerable.Range(from, to - from).Sum(i => Step((i + n) % n)), Vector3.Distance(a, b));
            var at = line[worst];
            var name = _edges[MeshTopology.Key(at, line[(worst + 1) % n])].Select(f => _plane[f]).FirstOrDefault(p => p.Length > 0) ?? "";
            // Turn: how much longer it is than straight across.
            return new Rough(RoughKind.Notch, name, FormattableString.Invariant($"{across * 100f:0}"), _points[at], deep, way / MathF.Max(across, 1e-4f), 1, "");
        }
    }
}
