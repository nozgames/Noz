//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Edges by the numbers of their vertices, as `sharp edges=` and `soften edges=` take them: 3-4-5,8-9 is the line over
//  3, 4 and 5 and the edge from 8 to 9.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class EdgeLines
{
    public static List<(int A, int B)> Parse(string text)
    {
        var edges = new List<(int, int)>();
        foreach (var line in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = line.Split('-');
            var numbers = ends.Select(e => int.TryParse(e, System.Globalization.NumberStyles.None, null, out var n) ? n : -1).ToArray();
            if (numbers.Length < 2 || numbers.Contains(-1)) throw new ArtException($"edges={text}: `{line}` is no line of vertices, as 3-4-5");
            for (var i = 0; i + 1 < numbers.Length; i++) edges.Add((numbers[i], numbers[i + 1]));
        }
        return edges;
    }

    // As few lines as they make, one that ends somewhere from its end on.
    public static string Write(IEnumerable<(int A, int B)> edges)
    {
        var next = new SortedDictionary<int, SortedSet<int>>();
        foreach (var (a, b) in edges)
        {
            (next.TryGetValue(a, out var its) ? its : next[a] = []).Add(b);
            (next.TryGetValue(b, out its) ? its : next[b] = []).Add(a);
        }
        var lines = new List<string>();
        while (next.Count > 0)
        {
            var at = next.FirstOrDefault(n => n.Value.Count % 2 == 1, next.First()).Key;
            var line = new List<int> { at };
            while (next.TryGetValue(at, out var ways))
            {
                var to = ways.Min;
                Cut(at, to);
                line.Add(at = to);
            }
            lines.Add(string.Join('-', line));
        }
        return string.Join(',', lines);

        void Cut(int a, int b)
        {
            foreach (var (from, to) in new[] { (a, b), (b, a) })
                if (next[from].Remove(to) && next[from].Count == 0) next.Remove(from);
        }
    }
}

public sealed partial class Steps
{
    private void MarkEdges(Words words, bool sharp)
    {
        if (words.What.Count > 0) throw new ArtException($"`{words.Text}`: faces or edges=, not both");
        if (_moved) throw new ArtException($"`{words.Text}`: a step before it has changed the vertices' numbers; do this one first");
        var there = Edges();
        var edges = EdgeLines.Parse(words["edges"]!).Select(e => MeshTopology.Key(e.A, e.B)).ToHashSet();
        var without = 0;
        if (words.On("both"))
        {
            var twins = Twins();
            foreach (var (a, b) in edges.ToArray())
                if ((uint)a < (uint)twins.Length && (uint)b < (uint)twins.Length && twins[a] >= 0 && twins[b] >= 0 && there.ContainsKey(MeshTopology.Key(twins[a], twins[b]))) edges.Add(MeshTopology.Key(twins[a], twins[b]));
                else without++;
        }
        var edit = Begin();
        foreach (var (a, b) in edges)
            if (!there.ContainsKey((a, b))) throw new ArtException($"`{words.Text}`: no face has an edge from {a} to {b} (look numbers=true shows the numbers)");
        var made = edges.Count(e => edit.IsSharp(e.Item1, e.Item2) != sharp);
        foreach (var (a, b) in edges) edit.SetSharp(a, b, sharp);
        Mesh = edit.Commit().Mesh;
        _last = [.. edges.SelectMany(e => there[e]).Distinct().Order()];
        Said.Add($"{Of(made, "edges")} {(sharp ? "made sharp" : "no longer sharp")}{(edges.Count > made ? $", {edges.Count - made} {(sharp ? "were" : "were not")}" : "")}{(without > 0 ? $"; {without} without a twin on the other side" : "")}");
    }
}
