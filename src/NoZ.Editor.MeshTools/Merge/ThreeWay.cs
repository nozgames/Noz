//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the merges of two edits of one text share (Vfx3DMerge, LevelMerge): the lines put together
//  three ways, and the order of a list both sides may have added to or moved things in.
//

namespace NoZ.Editor.Graphics3D;

internal static class ThreeWay
{
    // Line by line: what one side changed is taken; lines both changed are mine, lines both put in
    // at one place are mine, then theirs. Always "\n" lines.
    public static string Lines(string from, string mine, string theirs)
    {
        string[] b = Split(from), m = Split(mine), t = Split(theirs);
        int[] toMine = Matches(b, m), toTheirs = Matches(b, t);
        var merged = new List<string>();
        int ib = 0, im = 0, it = 0;
        while (true)
        {
            // The next line of the base both still have.
            var next = ib;
            while (next < b.Length && (toMine[next] < 0 || toTheirs[next] < 0)) next++;
            int em = next < b.Length ? toMine[next] : m.Length, et = next < b.Length ? toTheirs[next] : t.Length;
            ReadOnlySpan<string> was = b.AsSpan(ib..next), my = m.AsSpan(im..em), its = t.AsSpan(it..et);
            if (my.SequenceEqual(was)) merged.AddRange(its);
            else
            {
                merged.AddRange(my);
                if (was.Length == 0 && !its.SequenceEqual(my)) merged.AddRange(its);
            }
            if (next >= b.Length) break;
            merged.Add(b[next]);
            (ib, im, it) = (next + 1, em + 1, et + 1);
        }
        return string.Join('\n', merged);
    }

    private static string[] Split(string text) => text.Replace("\r\n", "\n").Split('\n');

    // For each line of `a` the line of `b` it is (-1: none), in order: the longest common subsequence.
    private static int[] Matches(string[] a, string[] b)
    {
        var match = new int[a.Length];
        Array.Fill(match, -1);
        int start = 0, enda = a.Length, endb = b.Length;
        while (start < enda && start < endb && a[start] == b[start]) { match[start] = start; start++; }
        while (enda > start && endb > start && a[enda - 1] == b[endb - 1]) match[--enda] = --endb;
        int n = enda - start, k = endb - start;
        if (n == 0 || k == 0) return match;
        var longest = new int[n + 1, k + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = k - 1; j >= 0; j--)
                longest[i, j] = a[start + i] == b[start + j] ? longest[i + 1, j + 1] + 1 : Math.Max(longest[i + 1, j], longest[i, j + 1]);
        for (int i = 0, j = 0; i < n && j < k;)
        {
            if (a[start + i] == b[start + j]) match[start + i++] = start + j++;
            else if (longest[i + 1, j] >= longest[i, j + 1]) i++;
            else j++;
        }
        return match;
    }

    // The keys of both lists: in theirs' order (mine's when mine moved things), each one only the
    // other has after what comes before it there.
    public static List<string> Order(List<string> from, List<string> mine, List<string> theirs)
    {
        var moved = !mine.Where(from.ToHashSet().Contains).SequenceEqual(from.Where(mine.ToHashSet().Contains));
        var (first, other) = moved ? (mine, theirs) : (theirs, mine);
        var order = new List<string>(first);
        var there = first.ToHashSet();
        var at = 0;
        foreach (var key in other)
        {
            if (there.Contains(key))
            {
                at = (at < order.Count && order[at] == key ? at : order.IndexOf(key)) + 1;
                continue;
            }
            order.Insert(at++, key);
        }
        return order;
    }
}
