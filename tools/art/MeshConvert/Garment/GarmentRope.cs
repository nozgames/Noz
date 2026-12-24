//
//  A rope, strap or belt (`part <n> kind=rope`): a thin tube or channel laid round the body, often
//  several loops in one item. The cloth fit would squeeze it per height and crush its section;
//  here the part is moved as a string of rigid sections instead:
//
//    centre   per vertex, the middle of the part's vertices within a section's reach of it (its
//             cloud) and the rope's direction there (the cloud's longest axis);
//    out      the way the section faces off the body: the skin's normal under the centre, or for a
//             channel (a tube open along one side) the way away from its open edges, so the open
//             side ends toward the skin;
//    lay      the centre moved to the skin point under it plus the skin's normal times the gap and
//             the section's own depth on the skin side (its innermost point at the gap), the
//             section turned from (along, across, out) as placed to (along, across, the skin's
//             normal) there, carried whole: no squash, no twist against the skin. Rounds of it, the
//             moves smoothed a little along the part so a section moves as one;
//    crossings  two rope parts over each other (two loops in an X): the one that lay farther off
//             the skin as placed is stood off the other by the other's section there, eased along
//             its length.
//
//  A closed loop, an open run and a C are the same to it. The section and the open edges are
//  measured by the same code `measure section` and `measure edges` use.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class RopeCrossing
{
    public int Over, Under, Vertices;
    public Vector3 At;
    public float Lift;                      // metres the outer one was stood off
}

public sealed class RopeReport
{
    public List<string> Lines = [];
    public List<RopeCrossing> Crossings = [];
    public JsonArray Json = [];
}

public static class GarmentRope
{
    public const int Rounds = 3;            // the lay again from where the last left it: the skin's curve read near it

    // The vertices of a part, and its open (border) vertices.
    public static List<int> Members(GarmentMesh g, int part) => Enumerable.Range(0, g.Part.Length).Where(v => g.Part[v] == part).ToList();

    public static bool[] Border(RigMesh mesh)
    {
        var count = new Dictionary<(int, int), int>();
        foreach (var face in mesh.Faces)
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                var key = a < b ? (a, b) : (b, a);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        var border = new bool[mesh.P.Length];
        foreach (var ((a, b), n) in count)
            if (n == 1) border[a] = border[b] = true;
        return border;
    }

    // Each member's cloud: the members within `radius` of it (at `p`).
    public static List<int>[] Clouds(Vector3[] p, List<int> members, float radius)
    {
        var clouds = new List<int>[members.Count];
        var r2 = radius * radius;
        Parallel.For(0, members.Count, i =>
        {
            var list = new List<int>();
            for (var j = 0; j < members.Count; j++)
                if ((p[members[j]] - p[members[i]]).LengthSquared() <= r2) list.Add(j);
            clouds[i] = list;
        });
        return clouds;
    }

    // A cloud's middle and its axes, longest first, with the extents of an even spread (3.46 sigma).
    public static (Vector3 Mean, Vector3[] Axes, float[] Sizes) Shape(Vector3[] p, List<int> members, List<int> cloud)
    {
        var mean = Vector3.Zero;
        foreach (var j in cloud) mean += p[members[j]] / cloud.Count;
        var m = new double[3, 3];
        foreach (var j in cloud)
        {
            var d = p[members[j]] - mean;
            for (var a = 0; a < 3; a++)
                for (var b = 0; b < 3; b++) m[a, b] += d[a] * d[b] / cloud.Count;
        }
        var (values, vectors) = GarmentPlace.Eigen3(m);
        var order = new[] { 0, 1, 2 }.OrderByDescending(k => values[k]).ToArray();
        var axes = order.Select(k => Vector3.Normalize(new Vector3((float)vectors[0, k], (float)vectors[1, k], (float)vectors[2, k]))).ToArray();
        var sizes = order.Select(k => (float)(Math.Sqrt(Math.Max(0, values[k])) * 3.464)).ToArray();
        return (mean, axes, sizes);
    }

    // The cloud radius a part's section wants: about its width (a first look with a wide cloud).
    public static float Radius(Vector3[] p, List<int> members, RigMesh mesh)
    {
        var edges = new List<float>();
        var on = new HashSet<int>(members);
        foreach (var v in members)
            foreach (var w in mesh.Adj[v])
                if (w > v && on.Contains(w)) edges.Add((p[w] - p[v]).Length());
        edges.Sort();
        var edge = edges.Count > 0 ? edges[edges.Count / 2] : 0.005f;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var v in members) { lo = Vector3.Min(lo, p[v]); hi = Vector3.Max(hi, p[v]); }
        var wide = MathF.Max(4 * edge, 0.05f * (hi - lo).Length());
        var clouds = Clouds(p, members, wide);
        var across = Enumerable.Range(0, members.Count).Where(i => clouds[i].Count >= 8).Select(i => Shape(p, members, clouds[i]).Sizes[1]).OrderBy(x => x).ToList();
        var width = across.Count > 0 ? across[across.Count / 2] : wide;
        return Math.Clamp(width, 2 * edge, wide);
    }

    // The rope parts of `recipe` laid on the skin; `p` (welded) changed in place.
    public static RopeReport Lay(GarmentMesh g, Vector3[] placed, Vector3[] p, TriSurface skin, bool[]? ignored, GarmentRecipe recipe, float h)
    {
        var report = new RopeReport();
        if (recipe.Ropes.Count == 0) return report;
        var mesh = g.Mesh;
        var border = Border(mesh);
        Func<int, bool>? accept = ignored == null ? null : t => !ignored[t];
        var laid = new Dictionary<int, (List<int> Members, List<int>[] Clouds, float[] Inner, Vector3[] Out, float Width)>();
        foreach (var part in recipe.Ropes)
        {
            if ((uint)part >= (uint)g.PartCount) throw new ArgumentException($"part {part} kind=rope: the item has parts 0..{g.PartCount - 1}");
            var members = Members(g, part);
            if (members.Count < 8) { report.Lines.Add($"rope part {part}: {members.Count} vertices, too few to lay: left to the cloth fit"); continue; }
            var gap = recipe.GapOf(part);
            var radius = Radius(placed, members, mesh);
            var clouds = Clouds(placed, members, radius);
            var n = members.Count;
            // A channel: open along its length (border vertices in most clouds).
            var openClouds = Enumerable.Range(0, n).Count(i => clouds[i].Any(j => border[members[j]]));
            var channel = openClouds > 0.6f * n;
            var inner = new float[n];
            var outs = new Vector3[n];
            var widths = new float[n];
            for (var round = 0; round < Rounds; round++)
            {
                var c = new Vector3[n];
                var t = new Vector3[n];
                var o = new Vector3[n];
                var hits = new SurfaceHit[n];
                var normal = new Vector3[n];
                Parallel.For(0, n, i =>
                {
                    var (mean, axes, sizes) = Shape(p, members, clouds[i]);
                    c[i] = mean;
                    t[i] = axes[0];
                    widths[i] = sizes[1];
                    hits[i] = skin.Closest(mean, float.MaxValue, accept);
                    normal[i] = hits[i].Found ? skin.NormalAt(hits[i]) : Vector3.UnitZ;
                    var up = normal[i];
                    if (channel)
                    {
                        // Away from the open edges in the cloud: the crest.
                        var edge = Vector3.Zero;
                        var count = 0;
                        foreach (var j in clouds[i])
                            if (border[members[j]]) { edge += p[members[j]]; count++; }
                        if (count > 0)
                        {
                            var away = mean - edge / count;
                            away -= t[i] * Vector3.Dot(away, t[i]);
                            if (away.LengthSquared() > 1e-10f) up = Vector3.Normalize(away);
                        }
                    }
                    up -= t[i] * Vector3.Dot(up, t[i]);
                    o[i] = up.LengthSquared() > 1e-10f ? Vector3.Normalize(up) : Vector3.Normalize(Vector3.Cross(t[i], MathF.Abs(t[i].Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                });
                // Consistent directions along the part (a sign flip between neighbours would turn a section over).
                for (var i = 0; i < n; i++)
                    foreach (var j in clouds[i])
                        if (j < i && Vector3.Dot(t[i], t[j]) < 0) { t[i] = -t[i]; break; }
                var target = new Vector3[n];
                // From the second round, near the skin: each vertex's own distance off it (the skin's
                // curve under a section is read, not its tangent plane).
                var off = new float[n];
                if (round > 0) Parallel.For(0, n, j => off[j] = skin.Signed(p[members[j]], out _, float.MaxValue, accept));
                for (var i = 0; i < n; i++)
                {
                    // How far the section reaches from its centre toward the skin, along the skin's normal.
                    var reach = 0f;
                    foreach (var j in clouds[i]) reach = MathF.Max(reach, -Vector3.Dot(p[members[j]] - c[i], normal[i]));
                    inner[i] = reach;
                    if (round > 0)
                    {
                        // The cloud's nearest point to the gap: the centre moved along the normal by what is missing.
                        var nearest = float.MaxValue;
                        foreach (var j in clouds[i]) nearest = MathF.Min(nearest, off[j]);
                        target[i] = c[i] + normal[i] * (gap - nearest);
                    }
                    else target[i] = hits[i].Found ? hits[i].Point + normal[i] * (gap + reach) : c[i];
                }
                // Each vertex's own turn (as placed -> laid) and the cloud's centre before and after.
                var turn = new Quaternion[n];
                Parallel.For(0, n, i =>
                {
                    // The direction along the rope where it is laid: the laid centres of the cloud.
                    var mean = Vector3.Zero;
                    foreach (var j in clouds[i]) mean += target[j] / clouds[i].Count;
                    var m = new double[3, 3];
                    foreach (var j in clouds[i])
                    {
                        var d = target[j] - mean;
                        for (var a = 0; a < 3; a++)
                            for (var b = 0; b < 3; b++) m[a, b] += d[a] * d[b];
                    }
                    var (values, vectors) = GarmentPlace.Eigen3(m);
                    var k = values[0] >= values[1] && values[0] >= values[2] ? 0 : values[1] >= values[2] ? 1 : 2;
                    var t2 = Vector3.Normalize(new Vector3((float)vectors[0, k], (float)vectors[1, k], (float)vectors[2, k]));
                    if (Vector3.Dot(t2, t[i]) < 0) t2 = -t2;
                    var up2 = normal[i] - t2 * Vector3.Dot(normal[i], t2);
                    up2 = up2.LengthSquared() > 1e-10f ? Vector3.Normalize(up2) : o[i];
                    turn[i] = Quaternion.Normalize(Frame(t2, up2) * Quaternion.Inverse(Frame(t[i], o[i])));
                    outs[i] = up2;
                });
                // The map (centre before, centre after, turn) averaged over each cloud, so the
                // vertices of one section share it: the section moves as one piece.
                var next = new Vector3[n];
                Parallel.For(0, n, i =>
                {
                    Vector3 from = Vector3.Zero, to = Vector3.Zero;
                    var q = new Vector4();
                    foreach (var j in clouds[i])
                    {
                        from += c[j] / clouds[i].Count;
                        to += target[j] / clouds[i].Count;
                        var qj = new Vector4(turn[j].X, turn[j].Y, turn[j].Z, turn[j].W);
                        var qi = new Vector4(turn[i].X, turn[i].Y, turn[i].Z, turn[i].W);
                        q += Vector4.Dot(qj, qi) < 0 ? -qj : qj;
                    }
                    var mean = Quaternion.Normalize(new Quaternion(q.X, q.Y, q.Z, q.W));
                    next[i] = to + Vector3.Transform(p[members[i]] - from, mean);
                });
                for (var i = 0; i < n; i++) p[members[i]] = next[i];
            }
            var w = widths.OrderBy(x => x).ToArray();
            laid[part] = (members, clouds, inner, outs, w[w.Length / 2]);
            report.Lines.Add($"rope part {part}: {(channel ? "a channel (open along one side: laid open side to the skin)" : g.PartClosed[part] ? "a closed tube" : "a tube open at its ends")}, " +
                             $"{n} vertices, section {w[w.Length / 2] * 1000:0.0} mm across, its inner side {gap * 1000:0.0} mm off the skin (gap{(recipe.PartGap.ContainsKey(part) ? " of the part" : "")}), cloud {radius * 1000:0} mm");
        }

        // ---- crossings: rope over rope ----
        var parts = laid.Keys.ToList();
        for (var x = 0; x < parts.Count; x++)
            for (var y = x + 1; y < parts.Count; y++)
            {
                var (a, b) = (parts[x], parts[y]);
                var A = laid[a];
                var B = laid[b];
                // Which lay farther off the skin as placed where they meet.
                var pairs = new List<(int I, int J)>();
                var reach = 0.5f * (A.Width + B.Width);
                for (var i = 0; i < A.Members.Count; i++)
                {
                    var best = -1;
                    var bestD = float.MaxValue;
                    for (var j = 0; j < B.Members.Count; j++)
                    {
                        var d = (p[A.Members[i]] - p[B.Members[j]]).LengthSquared();
                        if (d < bestD) { bestD = d; best = j; }
                    }
                    if (best >= 0 && MathF.Sqrt(bestD) < reach) pairs.Add((i, best));
                }
                if (pairs.Count == 0) continue;
                // Clusters of the meeting (a loop pair meets in front and behind).
                var clusters = new List<List<(int I, int J)>>();
                foreach (var pair in pairs)
                {
                    var home = clusters.Find(cl => cl.Any(q => (p[A.Members[q.I]] - p[A.Members[pair.I]]).Length() < 3 * reach));
                    if (home == null) clusters.Add([pair]);
                    else home.Add(pair);
                }
                foreach (var cluster in clusters)
                {
                    float Off(Vector3 q) => skin.Signed(q, out _, float.MaxValue, accept);
                    var offA = cluster.Average(q => Off(placed[A.Members[q.I]]));
                    var offB = cluster.Average(q => Off(placed[B.Members[q.J]]));
                    var (over, under, overPart, underPart) = offA >= offB ? (A, B, a, b) : (B, A, b, a);
                    var overIndex = overPart == a ? cluster.Select(q => q.I).ToList() : cluster.Select(q => q.J).ToList();
                    var lift = new float[over.Members.Count];
                    var minGap = recipe.Min;
                    foreach (var i in overIndex.Distinct())
                    {
                        // The under one's section height there plus its own inner reach plus `min`.
                        var v = over.Members[i];
                        var nearest = under.Members.OrderBy(w => (p[w] - p[v]).LengthSquared()).First();
                        var hit = skin.Closest(p[v], float.MaxValue, accept);
                        var n = hit.Found ? skin.NormalAt(hit) : Vector3.UnitZ;
                        // Under rope's outer surface over the skin near there.
                        var top = under.Members.Where(w => (p[w] - p[nearest]).Length() < reach).Max(w => Vector3.Dot(p[w] - hit.Point, n));
                        var bottom = over.Members.Where(w => (p[w] - p[v]).Length() < reach).Min(w => Vector3.Dot(p[w] - hit.Point, n));
                        lift[i] = MathF.Max(lift[i], top + minGap - bottom);
                    }
                    // Eased along the over rope's length.
                    var ease = 3 * reach;
                    var spread = new float[over.Members.Count];
                    var peaks = Enumerable.Range(0, lift.Length).Where(i => lift[i] > 0).ToList();
                    if (peaks.Count == 0) continue;
                    // By the sections' centres (each vertex's cloud), so a section is lifted as one.
                    var centre = new Vector3[over.Members.Count];
                    for (var i = 0; i < centre.Length; i++)
                    {
                        foreach (var j in over.Clouds[i]) centre[i] += p[over.Members[j]];
                        centre[i] /= over.Clouds[i].Count;
                    }
                    var peak = peaks.Max(i => lift[i]);
                    for (var i = 0; i < spread.Length; i++)
                    {
                        var d = peaks.Min(k => (centre[i] - centre[k]).Length());
                        spread[i] = peak * (1 - GarmentFit.Smoothstep(d / ease));
                    }
                    var way = new Vector3[spread.Length];
                    for (var i = 0; i < spread.Length; i++)
                    {
                        if (spread[i] <= 0) continue;
                        var hit = skin.Closest(centre[i], float.MaxValue, accept);
                        way[i] = hit.Found ? skin.NormalAt(hit) : Vector3.UnitZ;
                    }
                    for (var i = 0; i < spread.Length; i++)
                    {
                        if (spread[i] <= 0) continue;
                        var w = Vector3.Zero;
                        foreach (var j in over.Clouds[i]) w += way[j] * spread[j];
                        p[over.Members[i]] += w / over.Clouds[i].Count;
                    }
                    var at = Vector3.Zero;
                    foreach (var i in overIndex) at += p[over.Members[i]] / overIndex.Count;
                    var crossing = new RopeCrossing { Over = overPart, Under = underPart, Vertices = overIndex.Distinct().Count(), At = at, Lift = peaks.Max(i => lift[i]) };
                    report.Crossings.Add(crossing);
                    report.Lines.Add($"rope crossing: part {overPart} over part {underPart} at {at.X:0.###} {at.Y:0.###} {at.Z:0.###}: stood off by {crossing.Lift * 1000:0.0} mm (eased over {ease * 1000:0} mm of its length)");
                }
            }
        foreach (var part in laid.Keys)
            report.Json.Add(new JsonObject { ["part"] = part, ["gap"] = Math.Round(recipe.GapOf(part), 4), ["widthMm"] = Math.Round(laid[part].Width * 1000, 1) });
        foreach (var c in report.Crossings)
            report.Json.Add(new JsonObject { ["crossing"] = true, ["over"] = c.Over, ["under"] = c.Under, ["at"] = Measures.J(c.At, 3), ["liftMm"] = Math.Round(c.Lift * 1000, 1), ["vertices"] = c.Vertices });
        return report;
    }

    // A frame (along, across, out) as a turn from (x, y, z).
    private static Quaternion Frame(Vector3 along, Vector3 up)
    {
        var across = Vector3.Normalize(Vector3.Cross(up, along));
        up = Vector3.Cross(along, across);
        var m = new Matrix4x4(along.X, along.Y, along.Z, 0, across.X, across.Y, across.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    // ---- measures (also `measure section`, `measure edges`) ----

    // A tube's (or channel's) section along its length, vertex for vertex between two states of the
    // same vertices: per vertex the cloud of its part within `radius` (in `before`), its across and
    // height sizes there and the same vertices' in `after`; the girth: the part's edges round the
    // section (within 55 degrees of across), summed before and after; along: those within 35 degrees
    // of the rope. Ratios are after / before.
    public static JsonObject Section(Vector3[] before, Vector3[] after, List<int> members, RigMesh mesh, float radius = 0)
    {
        if (radius <= 0) radius = Radius(before, members, mesh);
        var clouds = Clouds(before, members, radius);
        var rows = new List<(float A0, float H0, float A1, float H1, Vector3 At)>();
        for (var i = 0; i < members.Count; i++)
        {
            if (clouds[i].Count < 8) continue;
            var s0 = Shape(before, members, clouds[i]);
            var s1 = Shape(after, members, clouds[i]);
            rows.Add((s0.Sizes[1], s0.Sizes[2], s1.Sizes[1], s1.Sizes[2], after[members[i]]));
        }
        var result = new JsonObject { ["vertices"] = members.Count, ["clouds"] = rows.Count, ["radiusMm"] = Math.Round(radius * 1000, 1) };
        if (rows.Count == 0) return result;
        static double Q(IEnumerable<float> xs, float at) { var s = xs.OrderBy(x => x).ToArray(); return Math.Round(s[(int)(at * (s.Length - 1))], 3); }
        JsonObject Stat(Func<(float A0, float H0, float A1, float H1, Vector3 At), float> f, int digits = 1, float k = 1000)
        {
            var xs = rows.Select(f).Select(x => x * k).ToArray();
            return new JsonObject { ["median"] = Math.Round(Q(xs, 0.5f), digits), ["p10"] = Math.Round(Q(xs, 0.1f), digits), ["p90"] = Math.Round(Q(xs, 0.9f), digits) };
        }
        result["acrossMm"] = new JsonObject { ["before"] = Stat(r => r.A0), ["after"] = Stat(r => r.A1) };
        result["heightMm"] = new JsonObject { ["before"] = Stat(r => r.H0), ["after"] = Stat(r => r.H1) };
        result["acrossRatio"] = Stat(r => r.A1 / MathF.Max(1e-9f, r.A0), 2, 1);
        result["heightRatio"] = Stat(r => r.H1 / MathF.Max(1e-9f, r.H0), 2, 1);
        var worst = rows.OrderBy(r => r.H1 / MathF.Max(1e-9f, r.H0)).First();
        result["flattestAt"] = Measures.J(worst.At, 3);
        // Edges along the rope and round its section.
        var on = new HashSet<int>(members);
        var index = new Dictionary<int, int>();
        for (var i = 0; i < members.Count; i++) index[members[i]] = i;
        float along0 = 0, along1 = 0, round0 = 0, round1 = 0;
        var roundRatios = new List<float>();
        foreach (var v in members)
            foreach (var w in mesh.Adj[v])
            {
                if (w <= v || !on.Contains(w)) continue;
                var l0 = (before[w] - before[v]).Length();
                if (l0 < 1e-6f) continue;
                var mid = 0.5f * (before[v] + before[w]);
                var cloud = Enumerable.Range(0, members.Count).Where(j => (before[members[j]] - mid).LengthSquared() <= radius * radius).ToList();
                if (cloud.Count < 8) continue;
                var axis = Shape(before, members, cloud).Axes[0];
                var cos = MathF.Abs(Vector3.Dot(before[w] - before[v], axis)) / l0;
                var l1 = (after[w] - after[v]).Length();
                if (cos > 0.82f) { along0 += l0; along1 += l1; }
                else if (cos < 0.57f) { round0 += l0; round1 += l1; roundRatios.Add(l1 / l0); }
            }
        result["lengthRatio"] = along0 > 0 ? Math.Round(along1 / along0, 3) : null;
        result["girthRatio"] = round0 > 0 ? Math.Round(round1 / round0, 3) : null;
        result["girthRatioP10"] = roundRatios.Count > 0 ? Q(roundRatios, 0.1f) : null;
        result["text"] = $"height {result["heightMm"]!["before"]!["median"]} -> {result["heightMm"]!["after"]!["median"]} mm (x{result["heightRatio"]!["median"]}, one cloud in ten under x{result["heightRatio"]!["p10"]}), " +
                         $"across {result["acrossMm"]!["before"]!["median"]} -> {result["acrossMm"]!["after"]!["median"]} mm (x{result["acrossRatio"]!["median"]}), girth x{result["girthRatio"]}, length x{result["lengthRatio"]}";
        return result;
    }

    // The open (border) vertices of some vertices: their distance off a body's skin, signed (below 0
    // under it), with where the farthest is and a row per place (the item vertex's bone, which way
    // the skin faces there).
    public static JsonObject OpenEdges(Vector3[] item, List<int> members, bool[] border, TriSurface skin, Func<int, string> bone, float over = 0.006f, Func<int, bool>? accept = null)
    {
        var open = members.Where(v => border[v]).ToList();
        var result = new JsonObject { ["openVertices"] = open.Count, ["ofVertices"] = members.Count };
        if (open.Count == 0) return result;
        var d = new float[open.Count];
        var facing = new string[open.Count];
        Parallel.For(0, open.Count, i =>
        {
            d[i] = skin.Signed(item[open[i]], out var hit, float.MaxValue, accept);
            var n = hit.Found ? skin.NormalAt(hit) : Vector3.Zero;
            facing[i] = n.Z > 0.4f ? "front" : n.Z < -0.4f ? "back" : n.X > 0 ? "left side" : "right side";
        });
        double Mm(float x) => Math.Round(x * 1000, 1);
        JsonObject Row(List<int> idx)
        {
            var s = idx.Select(i => d[i]).OrderBy(x => x).ToArray();
            var far = idx.OrderByDescending(i => d[i]).First();
            return new JsonObject
            {
                ["n"] = idx.Count, ["medianMm"] = Mm(s[s.Length / 2]), ["p90Mm"] = Mm(s[(int)(0.9f * (s.Length - 1))]), ["mostMm"] = Mm(s[^1]), ["nearestMm"] = Mm(s[0]),
                ["mostAt"] = Measures.J(item[open[far]], 3), ["over"] = idx.Count(i => d[i] > over), ["under"] = idx.Count(i => d[i] < 0),
            };
        }
        var all = Enumerable.Range(0, open.Count).ToList();
        result["all"] = Row(all);
        result["overMm"] = Mm(over);
        result["places"] = new JsonArray(all.GroupBy(i => $"{bone(open[i])}, {facing[i]}").Select(g => (g.Key, Row: Row(g.ToList())))
            .OrderByDescending(x => x.Row["p90Mm"]!.GetValue<double>()).Select(x => { var o = new JsonObject { ["place"] = x.Key }; foreach (var (k, v) in x.Row) o[k] = v!.DeepClone(); return (JsonNode)o; }).ToArray());
        var a = result["all"]!;
        result["text"] = $"{open.Count} open-edge vertices: median {a["medianMm"]}, 90% under {a["p90Mm"]}, most {a["mostMm"]} mm at {a["mostAt"]!.ToJsonString()}; {a["over"]} over {Mm(over)} mm off the skin, {a["under"]} under it";
        return result;
    }
}

// A part that hangs from another (`part <n> ride=<m>`: a cloth strip from a belt, not joined to it in
// the model). Its top edge, the vertices nearest the carrier as placed, follows the carrier's move
// in the fit vertex for vertex; the whole part goes with the carrier where it is attached (the mean
// move there), so the rest keeps its hang; the share eases from 1 at the top to 0 over 3% of the
// body's height below. In motion the skin gives that top the carrier's weights by the same share.
public static class GarmentRide
{
    public const float Band = 0.03f;        // a share of the body's height

    public static void Follow(Fitted fit, GarmentRecipe recipe, Vector3[] p, float h, IEnumerable<int> riders)
    {
        var g = fit.Garment;
        var n = p.Length;
        if (fit.RideNear.Length != n)
        {
            fit.RideNear = Enumerable.Repeat(-1, n).ToArray();
            fit.RideShare = new float[n];
        }
        foreach (var part in riders)
        {
            var carrier = recipe.PartRide[part];
            if ((uint)part >= (uint)g.PartCount || (uint)carrier >= (uint)g.PartCount) throw new ArgumentException($"part {part} ride={carrier}: the item has parts 0..{g.PartCount - 1}");
            var own = GarmentRope.Members(g, part);
            var by = GarmentRope.Members(g, carrier);
            var near = new int[own.Count];
            var d = new float[own.Count];
            for (var i = 0; i < own.Count; i++)
            {
                var best = -1;
                var bestD = float.MaxValue;
                foreach (var w in by)
                {
                    var x = (fit.Placed[own[i]] - fit.Placed[w]).LengthSquared();
                    if (x < bestD) { bestD = x; best = w; }
                }
                near[i] = best;
                d[i] = MathF.Sqrt(bestD);
            }
            var d0 = d.Min();
            var band = Band * h;
            var share = d.Select(x => 1 - GarmentFit.Smoothstep((x - d0) / band)).ToArray();
            Vector3 Moved(int w) => p[w] - fit.Placed[w];
            var top = Enumerable.Range(0, own.Count).Where(i => share[i] > 0.5f).ToList();
            var whole = Vector3.Zero;
            foreach (var i in top) whole += Moved(near[i]) / top.Count;
            for (var i = 0; i < own.Count; i++)
            {
                var v = own[i];
                p[v] = fit.Placed[v] + whole + share[i] * (Moved(near[i]) - whole);
                fit.RideNear[v] = near[i];
                fit.RideShare[v] = share[i];
            }
            fit.RideLines.Add($"part {part} hangs from part {carrier}: {top.Count} vertices of its top edge follow it (as placed {d0 * 1000:0.0} mm from it), the whole part moved {whole.Length() * 1000:0.0} mm with it " +
                              $"({whole.X * 1000:0.0} {whole.Y * 1000:0.0} {whole.Z * 1000:0.0} mm); the share eases to 0 over {band * 1000:0} mm below");
        }
    }
}
