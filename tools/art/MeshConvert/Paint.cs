//
//  --paint: gradients given by rule, where the texture's colour cannot tell (one brown for cloth,
//  belt and pouch; a yellow eye on yellowish skin). The rules run after the colour match, in
//  order, a later one over an earlier one, on the model as written (metres, Y up, the front +Z):
//
//    --paint "<gradient> <what> ...; <gradient> <what> ...; ..."
//
//  <gradient> is a gradient of the shared palette (assets/texture/palette.palette), the name a
//  face carries in the .mesh. <what> narrows the faces the rule takes; a face must pass every one:
//
//    sphere x y z r               faces whose centre is inside the sphere
//    box x0 y0 z0 x1 y1 z1        ... inside the box
//    above y | below y            ... above or below a height
//    part x y z                   the connected part whose surface is nearest the point (alone:
//                                 the whole part; with shapes: the part's faces inside them)
//    whole                        with shapes: every connected part that lies wholly inside them
//    colour #rrggbb [#rrggbb ...] only faces of those colours in the texture: of the colour
//                                 clusters the conversion found (its `cluster #...` lines), the
//                                 ones nearest the colours given
//    mirror                       the same on the other side of x = 0, so that a symmetric model
//                                 gets a symmetric pick: the places mirrored, and a face is of a
//                                 colour when its mirror twin is (the texture of a symmetric
//                                 model rarely is symmetric: a nail painted on one foot only)
//    all                          every face
//
//  A connected part is the faces joined through shared vertices after the weld (a buckle
//  modelled as its own shell; Parts lists them, largest first, each with a point `part` finds it
//  by). A face's mirror twin is the face whose centre is nearest its own mirrored, within
//  TwinReach of its size. The report says how many faces each rule took and what they were before.
//  The numbers are the written model's, so they hold for one --height and --front: a `part`
//  point that lies off every part is said with its distance, and warned about past PartReach.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert;

public sealed class MeshPart
{
    public int Index;
    public List<int> Faces = [];
    public int Vertices;
    public Vector3 Lo = new(float.MaxValue), Hi = new(float.MinValue);
    public Vector3 At;                      // a point on it: `part x y z` with it finds this part
}

public sealed class PaintRule
{
    public string Text = "";
    public string Gradient = "";
    public List<(string Kind, float[] N)> Shapes = [];      // sphere | box | above | below
    public Vector3? Part;
    public bool Whole, Mirror;
    public List<string> Colours = [];       // #rrggbb: the texture's colour clusters nearest these
}

public static class Paint
{
    // A face's mirror twin lies within this share of the face's size (its bounds' diagonal) of
    // the face's mirrored centre: the same face on the other side, or the one cut a little
    // differently there.
    public const float TwinReach = 0.25f;
    // `part x y z` takes the part nearest the point, however far: past this share of the model's
    // size (its box's diagonal) the rule is warned about, as numbers written for another size.
    public const float PartReach = 0.02f;

    public const string Usage = "--paint \"<gradient> sphere x y z r | box x0 y0 z0 x1 y1 z1 | above y | below y | part x y z | whole | colour #rrggbb ... | mirror | all; ...\"";

    public static List<PaintRule> Parse(string text, Palette palette, PaletteRows rows)
    {
        var rules = new List<PaintRule>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var rule = new PaintRule { Text = string.Join(' ', words), Gradient = Gradient(words[0], part, palette, rows) };
            var all = ParseWhat(words, 1, rule, "--paint", part, null);
            if (!all && rule.Shapes.Count == 0 && rule.Part == null && rule.Colours.Count == 0)
                throw new ArgumentException($"--paint `{part}`: say which faces (sphere, box, above, below, part, colour) or `all`");
            rules.Add(rule);
        }
        if (rules.Count == 0) throw new ArgumentException($"--paint: no rule in `{text}` ({Usage})");
        return rules;
    }

    // The words that say which faces (sphere, box, above, below, part, whole, colour, mirror,
    // all) from words[at] on, into `rule`; `extra` takes a word of the caller's own (--cut's
    // caps) and says whether it did. Returns whether `all` was given.
    public static bool ParseWhat(string[] words, int at, PaintRule rule, string option, string text, Func<string, bool>? extra)
    {
        var all = false;
        float[] Numbers(string what, int count)
        {
            if (at + count > words.Length) throw new ArgumentException($"{option} `{text}`: {what} takes {count} number(s)");
            var numbers = new float[count];
            for (var k = 0; k < count; k++)
                if (!float.TryParse(words[at + k], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[k]))
                    throw new ArgumentException($"{option} `{text}`: {what} takes {count} number(s), `{words[at + k]}` is not one");
            at += count;
            return numbers;
        }
        while (at < words.Length)
        {
            var word = words[at++];
            switch (word)
            {
                case "sphere": rule.Shapes.Add((word, Numbers(word, 4))); break;
                case "box":
                {
                    var n = Numbers(word, 6);
                    rule.Shapes.Add((word, [Math.Min(n[0], n[3]), Math.Min(n[1], n[4]), Math.Min(n[2], n[5]), Math.Max(n[0], n[3]), Math.Max(n[1], n[4]), Math.Max(n[2], n[5])]));
                    break;
                }
                case "above" or "below": rule.Shapes.Add((word, Numbers(word, 1))); break;
                case "part":
                {
                    var n = Numbers(word, 3);
                    rule.Part = new Vector3(n[0], n[1], n[2]);
                    break;
                }
                case "whole": rule.Whole = true; break;
                case "mirror": rule.Mirror = true; break;
                case "all": all = true; break;
                case "colour" or "color":
                    while (at < words.Length && words[at].StartsWith('#'))
                    {
                        var hex = words[at++];
                        if (hex.Length != 7 || hex.AsSpan(1).ContainsAnyExcept("0123456789abcdefABCDEF"))
                            throw new ArgumentException($"{option} `{text}`: colour takes #rrggbb, not `{hex}`");
                        rule.Colours.Add(hex.ToLowerInvariant());
                    }
                    if (rule.Colours.Count == 0) throw new ArgumentException($"{option} `{text}`: colour takes one or more #rrggbb");
                    break;
                default:
                    if (extra != null && extra(word)) break;
                    throw new ArgumentException($"{option} `{text}`: `{word}` is not one of sphere, box, above, below, part, whole, colour, mirror, all" +
                                                (option == "--cut" ? ", caps, spikes, hole" : ""));
            }
        }
        if (rule.Whole && rule.Shapes.Count == 0) throw new ArgumentException($"{option} `{text}`: whole needs a sphere, a box or heights for the parts to lie in");
        if (rule.Whole && rule.Part != null) throw new ArgumentException($"{option} `{text}`: `part x y z` alone is the whole part; whole is for the parts inside a shape");
        return all;
    }

    private static string Gradient(string name, string rule, Palette palette, PaletteRows rows)
    {
        if (palette.Contains(name)) return name;
        var hint = rows.Gradients.TryGetValue(name, out var target)
            ? $" ({name} is a row of the colour match; its gradient: {string.Join(" or ", target.Select(t => t.Gradient))})" : "";
        throw new ArgumentException($"--paint `{rule}`: the palette has no gradient {name}{hint}");
    }

    // The connected parts: faces joined through shared vertices, largest first (ties: the one
    // whose first face comes first), and each face's part. Bounds on `positions` (as written).
    public static (List<MeshPart> Parts, int[] PartOf) Parts(PolyMesh mesh, IReadOnlyList<Vector3> positions)
    {
        var parent = new int[positions.Count];
        for (var i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int a)
        {
            while (parent[a] != a) a = parent[a] = parent[parent[a]];
            return a;
        }
        for (var f = 0; f < mesh.FaceCount; f++)
            for (int k = 1, size = mesh.Size(f); k < size; k++)
            {
                int a = Find(mesh.V(f, 0)), b = Find(mesh.V(f, k));
                if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        var byRoot = new Dictionary<int, MeshPart>();
        var order = new List<MeshPart>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var root = Find(mesh.V(f, 0));
            if (!byRoot.TryGetValue(root, out var part))
            {
                byRoot[root] = part = new MeshPart();
                order.Add(part);
            }
            part.Faces.Add(f);
        }
        for (var v = 0; v < positions.Count; v++)
        {
            if (!byRoot.TryGetValue(Find(v), out var part)) continue;
            part.Vertices++;
            part.Lo = Vector3.Min(part.Lo, positions[v]);
            part.Hi = Vector3.Max(part.Hi, positions[v]);
        }
        var parts = order.OrderByDescending(p => p.Faces.Count).ThenBy(p => p.Faces[0]).ToList();
        var partOf = new int[mesh.FaceCount];
        for (var i = 0; i < parts.Count; i++)
        {
            parts[i].Index = i;
            foreach (var f in parts[i].Faces) partOf[f] = i;
        }
        return (parts, partOf);
    }

    public static Vector3 Centre(PolyMesh mesh, IReadOnlyList<Vector3> positions, int f)
    {
        var sum = Vector3.Zero;
        var size = mesh.Size(f);
        for (var k = 0; k < size; k++) sum += positions[mesh.V(f, k)];
        return sum / size;
    }

    // The part whose surface is nearest a point (each face as the fan of triangles from its first corner).
    public static int NearestPart(PolyMesh mesh, IReadOnlyList<Vector3> positions, int[] partOf, Vector3 point) =>
        NearestPart(mesh, positions, partOf, point, out _);

    public static int NearestPart(PolyMesh mesh, IReadOnlyList<Vector3> positions, int[] partOf, Vector3 point, out float distance)
    {
        var best = -1;
        var bestD = float.MaxValue;
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var a = positions[mesh.V(f, 0)];
            for (int k = 1, size = mesh.Size(f); k + 1 < size; k++)
            {
                var d = Vector3.DistanceSquared(point, ClosestOnTriangle(point, a, positions[mesh.V(f, k)], positions[mesh.V(f, k + 1)]));
                if (d < bestD) { bestD = d; best = partOf[f]; }
            }
        }
        distance = best >= 0 ? MathF.Sqrt(bestD) : 0;
        return best;
    }

    // Ericson, Real-Time Collision Detection 5.1.5.
    private static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) return a;
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) return b;
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) return c;
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
        var denom = va + vb + vc;
        return denom != 0 ? a + ab * (vb / denom) + ac * (vc / denom) : a;
    }

    // A point `part x y z` finds the part by, as it will be printed (0.1 mm): the centre of the
    // face nearest the middle of the part's bounds for which the nearest part is this one.
    public static void FindAt(PolyMesh mesh, IReadOnlyList<Vector3> positions, int[] partOf, MeshPart part)
    {
        var middle = (part.Lo + part.Hi) * 0.5f;
        var tried = 0;
        foreach (var f in part.Faces.OrderBy(f => Vector3.DistanceSquared(Centre(mesh, positions, f), middle)))
        {
            var c = Centre(mesh, positions, f);
            var at = new Vector3(MeshText.RoundPosition(c.X), MeshText.RoundPosition(c.Y), MeshText.RoundPosition(c.Z));
            if (tried == 0) part.At = at;
            if (NearestPart(mesh, positions, partOf, at) == part.Index)
            {
                part.At = at;
                return;
            }
            if (++tried >= 8) return;
        }
    }

    public static bool Inside(List<(string Kind, float[] N)> shapes, Vector3 p, float side)
    {
        var x = p.X * side;
        foreach (var (kind, n) in shapes)
        {
            var inside = kind switch
            {
                "sphere" => (x - n[0]) * (x - n[0]) + (p.Y - n[1]) * (p.Y - n[1]) + (p.Z - n[2]) * (p.Z - n[2]) <= n[3] * n[3],
                "box" => x >= n[0] && x <= n[3] && p.Y >= n[1] && p.Y <= n[4] && p.Z >= n[2] && p.Z <= n[5],
                "above" => p.Y >= n[0],
                _ => p.Y <= n[0],
            };
            if (!inside) return false;
        }
        return true;
    }

    // Each face's colour cluster: the nearest centre, by the distance the faces are given their
    // materials with (Converter.Classify: lightness weighted 0.6).
    public static int NearestCluster(Lab colour, IReadOnlyList<Lab> clusters)
    {
        var best = 0;
        var bestD = double.MaxValue;
        for (var i = 0; i < clusters.Count; i++)
        {
            var d = PaletteMatch.Sq(0.6 * (colour.L - clusters[i].L)) + PaletteMatch.Sq(colour.A - clusters[i].A) + PaletteMatch.Sq(colour.B - clusters[i].B);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // Each face's mirror twin across x = 0 (-1: none within TwinReach).
    public static int[] Twins(PolyMesh mesh, IReadOnlyList<Vector3> positions)
    {
        var nf = mesh.FaceCount;
        var centres = new Vector3[nf];
        var reach = new float[nf];
        for (var f = 0; f < nf; f++)
        {
            centres[f] = Centre(mesh, positions, f);
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            for (int k = 0, size = mesh.Size(f); k < size; k++)
            {
                lo = Vector3.Min(lo, positions[mesh.V(f, k)]);
                hi = Vector3.Max(hi, positions[mesh.V(f, k)]);
            }
            reach[f] = (hi - lo).Length() * TwinReach;
        }
        // Faces by their centre's x: a face's candidates are the ones within its reach of -x.
        var order = Enumerable.Range(0, nf).OrderBy(f => centres[f].X).ThenBy(f => f).ToArray();
        var xs = order.Select(f => centres[f].X).ToArray();
        var twin = new int[nf];
        for (var f = 0; f < nf; f++)
        {
            var m = new Vector3(-centres[f].X, centres[f].Y, centres[f].Z);
            var at = Array.BinarySearch(xs, m.X - reach[f]);
            if (at < 0) at = ~at;
            while (at > 0 && xs[at - 1] >= m.X - reach[f]) at--;
            var best = -1;
            var bestD = reach[f] * reach[f];
            for (; at < nf && xs[at] <= m.X + reach[f]; at++)
            {
                var g = order[at];
                var d = Vector3.DistanceSquared(centres[g], m);
                if (d > bestD || (d == bestD && best >= 0 && g > best)) continue;
                bestD = d;
                best = g;
            }
            twin[f] = best;
        }
        return twin;
    }

    // Runs the rules over the faces' gradients. Per rule: the faces it took (of them, how many
    // only by `mirror`) and what they were on. `faceColour` and `clusters` (the cluster centres,
    // as the report prints them) are what `colour` reads.
    public static JsonArray Apply(List<PaintRule> rules, PolyMesh mesh, IReadOnlyList<Vector3> positions, List<MeshPart> parts, int[] partOf,
        string[] faceGradient, Lab[] faceColour, IReadOnlyList<string> clusters, Action<string> info)
    {
        var report = new JsonArray();
        var nf = mesh.FaceCount;
        var clusterLab = clusters.Select(Colour.HexToLab).ToList();
        var faceCluster = rules.Any(r => r.Colours.Count > 0) ? faceColour.Select(c => NearestCluster(c, clusterLab)).ToArray() : [];
        var twin = rules.Any(r => r.Colours.Count > 0 && r.Mirror) ? Twins(mesh, positions) : [];
        var centres = new Vector3[nf];
        for (var f = 0; f < nf; f++) centres[f] = Centre(mesh, positions, f);
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var position in positions) (lo, hi) = (Vector3.Min(lo, position), Vector3.Max(hi, position));
        var far = positions.Count > 0 ? (hi - lo).Length() * PartReach : 0;
        var partVertices = new List<int>[parts.Count];
        if (rules.Any(r => r.Whole))
        {
            for (var i = 0; i < parts.Count; i++) partVertices[i] = parts[i].Faces.SelectMany(f => Enumerable.Range(0, mesh.Size(f)).Select(k => mesh.V(f, k))).Distinct().ToList();
        }
        foreach (var rule in rules)
        {
            var take = new bool[nf];
            int taken = 0, mirrored = 0;
            var off = 0f;
            var partsTaken = new SortedSet<int>();
            var ofCluster = new SortedSet<int>();
            foreach (var hex in rule.Colours) ofCluster.Add(NearestCluster(Colour.HexToLab(hex), clusterLab));
            // The rule as written, then (mirror) on the other side; and on both sides a face
            // whose twin is of the colour.
            foreach (var twins in rule.Mirror && ofCluster.Count > 0 ? new[] { false, true } : [false])
                foreach (var side in rule.Mirror ? new[] { 1f, -1f } : [1f])
                {
                    var only = -1;
                    if (rule.Part is { } point)
                    {
                        only = NearestPart(mesh, positions, partOf, new Vector3(point.X * side, point.Y, point.Z), out var distance);
                        off = MathF.Max(off, distance);
                        partsTaken.Add(only);
                    }
                    bool[]? lies = null;
                    if (rule.Whole)
                    {
                        lies = new bool[parts.Count];
                        for (var i = 0; i < parts.Count; i++)
                        {
                            lies[i] = partVertices[i].All(v => Inside(rule.Shapes, positions[v], side));
                            if (lies[i]) partsTaken.Add(i);
                        }
                    }
                    for (var f = 0; f < nf; f++)
                    {
                        if (take[f]) continue;
                        if (only >= 0 && partOf[f] != only) continue;
                        if (lies != null ? !lies[partOf[f]] : !Inside(rule.Shapes, centres[f], side)) continue;
                        if (ofCluster.Count > 0 && !(twins ? twin[f] >= 0 && ofCluster.Contains(faceCluster[twin[f]]) : ofCluster.Contains(faceCluster[f]))) continue;
                        take[f] = true;
                        taken++;
                        if (side < 0 || twins) mirrored++;
                    }
                }
            var was = new Dictionary<string, int>();
            for (var f = 0; f < nf; f++)
            {
                if (!take[f]) continue;
                was[faceGradient[f]] = was.GetValueOrDefault(faceGradient[f]) + 1;
                faceGradient[f] = rule.Gradient;
            }
            var wasText = string.Join(", ", was.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}"));
            var partsText = partsTaken.Count > 0 ? $" of part{(partsTaken.Count > 1 ? "s" : "")} {string.Join(", ", partsTaken)}" : "";
            if (off > 0.001f) partsText += $" ({off.ToString("0.###", CultureInfo.InvariantCulture)} m from the point)";
            var clusterText = ofCluster.Count > 0 ? $" of cluster{(ofCluster.Count > 1 ? "s" : "")} {string.Join(", ", ofCluster.Select(i => clusters[i]))}" : "";
            info($"paint `{rule.Text}`: {taken} faces{partsText}{clusterText}" + (rule.Mirror ? $" ({taken - mirrored} + {mirrored} by mirror)" : "") + (taken > 0 ? $"; they were {wasText}" : ""));
            if (taken == 0) NoZ.Log.Warning($"[to_mesh] paint `{rule.Text}` took no face: check its numbers against the parts listed below");
            else if (off > far) NoZ.Log.Warning($"[to_mesh] paint `{rule.Text}`: its point is {off.ToString("0.###", CultureInfo.InvariantCulture)} m from the nearest part, {string.Join(", ", partsTaken)}: numbers of another size or front? Each part's own point is in the list below");
            var entry = new JsonObject { ["rule"] = rule.Text, ["gradient"] = rule.Gradient, ["faces"] = taken };
            if (rule.Mirror) entry["mirrored"] = mirrored;
            if (partsTaken.Count > 0) entry["parts"] = new JsonArray(partsTaken.Select(i => (JsonNode?)i).ToArray());
            if (rule.Part != null) entry["partDistance"] = Math.Round(off, 4);
            if (ofCluster.Count > 0) entry["clusters"] = new JsonArray(ofCluster.Select(i => (JsonNode?)clusters[i]).ToArray());
            entry["was"] = new JsonObject(was.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
            report.Add(entry);
        }
        return report;
    }
}
