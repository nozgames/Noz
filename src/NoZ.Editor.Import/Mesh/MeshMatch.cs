//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which vertex of one version of a mesh is which of another's (a vertex has mostly no name, only its place
//  in the list): for the merge of two edits (MeshMerge) and for the selection when the file changed.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class MeshMatch
{
    // InvalidDataException when the two have nothing in common.
    // For each of `b` the index in `a` it is, or -1: new. Order is kept: an edit takes vertices out
    // and puts new ones in, it doesn't shuffle them.
    // namesA, namesB: the vertices' names (MeshFile.NameOf), where they have some: what has one name in both is
    // one vertex however far it moved, unless one of them stands at the very place of another.
    public static int[] Match(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b, Func<int, string>? namesA = null, Func<int, string>? namesB = null)
    {
        var match = new int[b.Count];
        Array.Fill(match, -1);

        // The ones that stand alone at their place in both, as the longest run in the same order.
        var placeA = Single(a);
        var pairs = Single(b).Where(p => p.Value >= 0 && placeA.GetValueOrDefault(p.Key, -1) >= 0)
            .Select(p => (A: placeA[p.Key], B: p.Value)).ToList();
        var named = namesA == null || namesB == null ? [] : Named(a.Count, b.Count, namesA, namesB);
        var (takenA, takenB) = (pairs.Select(p => p.A).ToHashSet(), pairs.Select(p => p.B).ToHashSet());
        named.RemoveAll(p => takenA.Contains(p.A) || takenB.Contains(p.B));
        var anchors = LongestRising([.. pairs.Concat(named).OrderBy(p => p.B)]);

        var (fromA, fromB) = (0, 0);
        foreach (var (toA, toB) in anchors.Append((A: a.Count, B: b.Count)))
        {
            MatchGap(a, b, match, fromA, toA, fromB, toB);
            if (toB < b.Count) match[toB] = toA;
            (fromA, fromB) = (toA + 1, toB + 1);
        }

        // A named one out of its order: whoever was taken for it is let go.
        foreach (var (inA, inB) in named)
        {
            if (match[inB] == inA) continue;
            if (Array.IndexOf(match, inA) is >= 0 and var other) match[other] = -1;
            match[inB] = inA;
        }
        return match;
    }

    private static List<(int A, int B)> Named(int countA, int countB, Func<int, string> namesA, Func<int, string> namesB)
    {
        var (inA, inB) = (Once(countA, namesA), Once(countB, namesB));
        return [.. inA.Where(n => n.Value >= 0 && inB.GetValueOrDefault(n.Key, -1) >= 0).Select(n => (n.Value, inB[n.Key]))];

        static Dictionary<string, int> Once(int count, Func<int, string> names)
        {
            var once = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
                if (names(i) is { Length: > 0 } name && !once.TryAdd(name, i)) once[name] = -1;
            return once;
        }
    }

    private static Dictionary<Vector3, int> Single(IReadOnlyList<Vector3> positions)
    {
        var single = new Dictionary<Vector3, int>();
        for (var i = 0; i < positions.Count; i++)
            if (!single.TryAdd(positions[i], i)) single[positions[i]] = -1;
        return single;
    }

    private static List<(int A, int B)> LongestRising(List<(int A, int B)> pairs)
    {
        var tails = new List<int>();
        var before = new int[pairs.Count];
        for (var i = 0; i < pairs.Count; i++)
        {
            var (lo, hi) = (0, tails.Count);
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (pairs[tails[mid]].A < pairs[i].A) lo = mid + 1; else hi = mid;
            }
            before[i] = lo > 0 ? tails[lo - 1] : -1;
            if (lo == tails.Count) tails.Add(i); else tails[lo] = i;
        }
        var run = new List<(int, int)>();
        for (var i = tails.Count > 0 ? tails[^1] : -1; i >= 0; i = before[i]) run.Add(pairs[i]);
        run.Reverse();
        return run;
    }

    // Between two anchors: as many on both sides are each other, moved. Else the cheapest way in
    // order, where a pair costs its distance and one left alone a fixed share of the gap's size.
    private static void MatchGap(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b, int[] match, int a0, int a1, int b0, int b1)
    {
        var (n, m) = (a1 - a0, b1 - b0);
        if (n <= 0 || m <= 0) return;
        if (n == m)
        {
            for (var i = 0; i < n; i++) match[b0 + i] = a0 + i;
            return;
        }
        if ((long)n * m > 40_000_000) throw new InvalidDataException($"{n} vertices against {m} have nothing in common");
        var (min, max) = (a[a0], a[a0]);
        for (var i = a0; i < a1; i++) (min, max) = (Vector3.Min(min, a[i]), Vector3.Max(max, a[i]));
        for (var i = b0; i < b1; i++) (min, max) = (Vector3.Min(min, b[i]), Vector3.Max(max, b[i]));
        var alone = MathF.Max((max - min).Length() * 0.1f, 1e-6f);

        var cost = new float[n + 1, m + 1];
        for (var i = 0; i <= n; i++)
            for (var j = 0; j <= m; j++)
            {
                if (i == 0 || j == 0) { cost[i, j] = (i + j) * alone; continue; }
                var both = cost[i - 1, j - 1] + Vector3.Distance(a[a0 + i - 1], b[b0 + j - 1]);
                cost[i, j] = MathF.Min(both, MathF.Min(cost[i - 1, j], cost[i, j - 1]) + alone);
            }
        for (var (i, j) = (n, m); i > 0 && j > 0;)
        {
            if (cost[i, j] == cost[i - 1, j - 1] + Vector3.Distance(a[a0 + i - 1], b[b0 + j - 1])) { match[b0 + --j] = a0 + --i; continue; }
            if (cost[i, j] == cost[i - 1, j] + alone) i--; else j--;
        }
    }
}
