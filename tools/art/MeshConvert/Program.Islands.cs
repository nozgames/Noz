// `islands`: what island normals would light as one plane (IslandMap.cs), and the `sharp` marks that part them.
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert;

public static partial class Program
{
    private const string IslandsUsage =
        "MeshConvert islands <mesh> [--limit 40] [--least 3] [--sheet <png>] [--views ..] [--size 480] [--close ..] [--json <file>]   the islands (faces joined through edges that\n" +
        "          aren't sharp) that turn more than --limit degrees from their one normal, over --least cm2, the worst first; exit 2 when there is one. --sheet: a colour an island, and lit by it\n" +
        "MeshConvert islands <mesh> --split 1 [--at x,y,z] [--most 6] [--line 0.006] [--mirror 0]   `sharp` marks proposed for them (--at: only the island nearest it; --line: more for straighter lines): look, then correct:\n" +
        "MeshConvert islands <mesh> --mark \"a,b,c;d,e\"       sharp along these vertices; --unmark \"a,b,c\" | --unmark box:x0,y0,z0,x1,y1,z1: not sharp";

    private static int IslandsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1 || !positional[0].EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(IslandsUsage);
        var path = positional[0];
        var limit = (float)Num(opts, "limit", 40);
        var least = (float)Num(opts, "least", 3) * 1e-4f;
        var split = Num(opts, "split", 0) != 0;
        var most = (int)Num(opts, "most", 6);
        var line = (float)Num(opts, "line", IslandMap.LineCost);
        var mirror = Num(opts, "mirror", 1) != 0;
        var at = Take(opts, "at") is { } word ? Vec(word, "--at") : (Vector3?)null;
        var (mark, unmark) = (Take(opts, "mark"), Take(opts, "unmark"));
        var (sheet, json, close) = (Take(opts, "sheet"), Take(opts, "json"), Take(opts, "close"));
        var (views, size) = (Take(opts, "views") ?? "d,a,b,c", Take(opts, "size") ?? "480");
        NoMore(opts);
        var map = IslandMap.Load(path);
        if (split || mark != null || unmark != null)
        {
            if (InPlace.GitNote(path) is { } note) Log.Info(note);
            var before = map.Mesh.SharpEdges.Count;
            void Apply(Action<HashSet<(int, int)>> change)
            {
                var breaks = map.Mesh.SharpEdges.Select(e => MeshIslands.Key(e.A, e.B)).ToHashSet();
                change(breaks);
                File.WriteAllText(path, WithSharp(File.ReadAllText(path), breaks));
                map = IslandMap.Load(path);
            }
            if (unmark != null) Apply(breaks => Unmark(map, breaks, unmark));
            if (mark != null)
                Apply(breaks =>
                {
                    foreach (var pair in Paths(mark))
                        if (!map.Edges.ContainsKey(pair)) throw new ArgumentException($"--mark: {pair.Item1} {pair.Item2} is no edge of a face");
                        else breaks.Add(pair);
                });
            // Again while it helps: a form of more than --most planes goes in steps.
            for (int pass = 0, islands = -1; split && pass < 3 && islands != map.Islands.Count; pass++)
            {
                islands = map.Islands.Count;
                Apply(breaks => SplitIslands(map, breaks, limit, least, most, line, mirror, at));
                if (at != null) break;
            }
            Log.Info($"{Path.GetFileName(path)}: {before} -> {map.Mesh.SharpEdges.Count} edges marked `sharp`");
        }
        var over = map.Islands.Where(i => i.Turn > limit && i.Area >= least).OrderByDescending(i => i.Turn * i.Area).ToList();
        Log.Info($"{Path.GetFileName(path)}: {map.Islands.Count} islands, {over.Count} over {limit:0} degrees" + (over.Count > 0 ? $" ({over.Sum(i => i.Area) / map.Islands.Sum(i => i.Area):P0} of the surface)" : ""));
        foreach (var island in over) Log.Info("  " + island.Text);
        if (json != null) File.WriteAllText(json, new JsonArray([.. map.Islands.Select(i => (JsonNode)new JsonObject
        {
            ["island"] = i.Number, ["turn"] = Math.Round(i.Turn, 1), ["worst"] = Math.Round(i.Worst, 1), ["cm2"] = Math.Round(i.Area * 1e4f, 1), ["faces"] = i.Faces.Length,
            ["gradient"] = i.Gradient, ["bone"] = i.Bone, ["at"] = new JsonArray(i.At.X, i.At.Y, i.At.Z),
        })]).ToJsonString());
        if (sheet != null) RenderCommand([path, "--sheet", sheet, "--islands", "1", "--modes", "islands,textured", "--views", views, "--size", size, .. close != null ? new[] { "--close", close } : []]);
        return over.Count > 0 ? 2 : 0;
    }

    private static IEnumerable<(int, int)> Paths(string text)
    {
        foreach (var line in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var v = line.Split(',').Select(w => int.Parse(w, CultureInfo.InvariantCulture)).ToArray();
            for (var k = 0; k + 1 < v.Length; k++) yield return MeshIslands.Key(v[k], v[k + 1]);
        }
    }

    private static void Unmark(IslandMap map, HashSet<(int, int)> breaks, string what)
    {
        if (what.StartsWith("box:", StringComparison.Ordinal))
        {
            var n = Floats(what[4..], 6, "--unmark");
            var (lo, hi) = (Vector3.Min(new(n[0], n[1], n[2]), new(n[3], n[4], n[5])), Vector3.Max(new(n[0], n[1], n[2]), new(n[3], n[4], n[5])));
            bool In(int v) => map.Mesh.Vertices[v] is var p && p.X >= lo.X && p.Y >= lo.Y && p.Z >= lo.Z && p.X <= hi.X && p.Y <= hi.Y && p.Z <= hi.Z;
            breaks.RemoveWhere(e => In(e.Item1) && In(e.Item2));
        }
        else breaks.ExceptWith(Paths(what));
    }

    // mirror: what is found on his left half is marked on both (where the other half has the same edge).
    private static void SplitIslands(IslandMap map, HashSet<(int, int)> breaks, float limit, float least, int most, float line, bool mirror, Vector3? at)
    {
        IEnumerable<Island> parted = map.Islands.Where(i => i.Turn > limit && i.Area >= least);
        if (at is { } point) parted = [map.Islands.MinBy(i => i.Faces.Min(f => (map.Centre(f) - point).LengthSquared()))!];
        var added = new List<(int A, int B)>();
        foreach (var island in parted)
        {
            var plane = map.Split(island, limit, least, most, line);
            var of = island.Faces.Select((f, i) => (f, i)).ToDictionary(x => x.f, x => plane[x.i]);
            foreach (var (edge, faces) in map.Edges)
                if (faces.Count == 2 && of.TryGetValue(faces[0], out var a) && of.TryGetValue(faces[1], out var b) && a != b) added.Add(edge);
            Log.Info($"  into {plane.Max() + 1}: {island.Text}");
        }
        if (!mirror)
        {
            breaks.UnionWith(added);
            return;
        }
        static (int, int, int) Spot(Vector3 p) => ((int)MathF.Round(p.X * 2000), (int)MathF.Round(p.Y * 2000), (int)MathF.Round(p.Z * 2000));
        var spots = new Dictionary<(int, int, int), int>();
        for (var v = 0; v < map.Mesh.Vertices.Count; v++) spots.TryAdd(Spot(map.Mesh.Vertices[v]), v);
        int Other(int v) => map.Mesh.Vertices[v] is var p && spots.TryGetValue(Spot(p with { X = -p.X }), out var o) ? o : -1;
        foreach (var (a, b) in added)
        {
            var x = map.Mesh.Vertices[a].X + map.Mesh.Vertices[b].X;
            var twin = MeshIslands.Key(Other(a), Other(b));
            var paired = twin.Item1 >= 0 && map.Edges.ContainsKey(twin);
            if (x > -1e-4f || !paired) breaks.Add((a, b));
            if (x > -1e-4f && paired) breaks.Add(twin);
        }
    }

    // The text with these edges sharp: a line it has stays where it is or goes, new ones come last; every other line as it was.
    private static string WithSharp(string text, HashSet<(int A, int B)> sharp)
    {
        var line = text.Contains("\r\n") ? "\r\n" : "\n";
        var missing = new HashSet<(int A, int B)>(sharp);
        string Rows() => string.Concat(missing.Order().Select(e => string.Create(CultureInfo.InvariantCulture, $"    sharp {e.A} {e.B}{line}")));
        var spans = RigMath.TopLevelSpans(text);
        var at = spans.FindIndex(s => s.Name == "edges");
        if (at < 0)
        {
            var faces = spans.FindLast(s => s.Name == "faces");
            var next = text.IndexOf('\n', faces.End - 1) + 1;
            return missing.Count == 0 ? text : text[..next] + $"edges {{{line}{Rows()}}}{line}" + text[next..];
        }
        var block = new StringBuilder();
        foreach (var row in text[spans[at].Start..spans[at].End].Split('\n'))
        {
            if (row.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is ["sharp", var a, var b, ..])
            {
                var edge = MeshIslands.Key(int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture));
                if (!sharp.Contains(edge)) continue;
                missing.Remove(edge);
            }
            if (row.TrimStart().StartsWith('}')) block.Append(Rows());
            block.Append(row).Append('\n');
        }
        block.Length--;
        return text[..spans[at].Start] + block + text[spans[at].End..];
    }
}
